using System.Diagnostics;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class OutputNameTests
{
    internal static readonly DateTime Time=new(2026,10,16,21,30,45,123);
    internal static void Child(string folder,bool hold)
    {
        using var name=OutputNames.Reserve(folder,"rec_","yyyyMMdd_HHmmss",3,".bin",Time);
        if(hold){File.WriteAllText(Path.Combine(folder,"child-ready"),name.Stem);Thread.Sleep(60000);}
        else{Thread.Sleep(100);File.WriteAllText(name.Path,Environment.ProcessId.ToString());}
    }
    static Process ChildProcess(string folder,bool hold)
    {
        var info=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true};
        info.ArgumentList.Add(hold?"--name-lock-child":"--name-reservation-child");info.ArgumentList.Add(folder);return Process.Start(info)!;
    }
    sealed class Frames : DirectRecordingSession.IFrameSource
    {
        int phase;public int Read(byte[] pixels){Array.Fill(pixels,(byte)(++phase%200));return 1;}
        public void MoveTo(Point p){}public void Dispose(){}
    }
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Save()=>File.WriteAllText(Path.Combine(directory,"output-names-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",OutputFolder=Path.Combine(directory,name),SequenceOnCollisionOnly=false};
        Check("Defaults / six INI fields / invalid path and format fallback / preview date formats",()=>
        {
            var s=Config("defaults");if(s.RecordingPrefix!="rec"||s.ScreenshotPrefix!="scr"||s.RecordingNumberDigits!=3)throw new Exception("Defaults");
            s.RecordingPrefix="video_";s.ScreenshotPrefix="画像_";s.RecordingDateFormat=OutputNames.DateFormats[1];s.ScreenshotDateFormat=OutputNames.DateFormats[2];s.RecordingNumberDigits=4;s.ScreenshotNumberDigits=6;s.Save();
            var loaded=new Settings(s.ConfigPath);if(loaded.RecordingPrefix!="video_"||loaded.ScreenshotPrefix!="画像_"||loaded.RecordingDateFormat!=s.RecordingDateFormat||loaded.ScreenshotDateFormat!=s.ScreenshotDateFormat||loaded.RecordingNumberDigits!=4||loaded.ScreenshotNumberDigits!=6)throw new Exception("Roundtrip");
            if(OutputNames.Base("rec_",OutputNames.DateFormats[0],3,Time,1)!="rec_261016_213045_001"||OutputNames.Base("",OutputNames.DateFormats[1],4,Time,12)!="26-10-16_21-30-45_0012")throw new Exception("Format");
            File.WriteAllText(s.ConfigPath,"[Recorder]\nRecordingPrefix=../bad\nScreenshotDateFormat=../bad\nRecordingNumberDigits=1\n");loaded=new Settings(s.ConfigPath);if(loaded.RecordingPrefix!="rec"||loaded.ScreenshotDateFormat!=OutputNames.DateFormats[0]||loaded.RecordingNumberDigits!=3)throw new Exception("Validation fallback");
        });
        Check("Existing final, partial and recovery source preserved / concurrent tasks / minimum digits past 999",()=>
        {
            string folder=Path.Combine(directory,"collision");Directory.CreateDirectory(folder);string stem=Path.Combine(folder,"rec_261016_213045_");
            File.WriteAllText(stem+"001.mp4","final");File.WriteAllText(stem+"002.png.partial","partial");File.WriteAllText(stem+"003.video.source.mkv","recovery");
            string journal=stem+"004"+WebcamRecoveryTimeline.Suffix;File.WriteAllText(journal,"timeline");
            var tasks=Enumerable.Range(0,16).Select(_=>Task.Run(()=>{using var n=OutputNames.Reserve(folder,"rec_",OutputNames.DateFormats[0],3,".mp4",Time);File.WriteAllText(n.Path,"new");return n.Path;})).ToArray();Task.WaitAll(tasks);
            if(tasks.Select(x=>x.Result).Distinct().Count()!=16||
                tasks.Any(x=>new[]{"001","003","004"}.Any(n=>x.Result==stem+n+".mp4"))||
                File.ReadAllText(stem+"001.mp4")!="final"||File.ReadAllText(stem+"002.png.partial")!="partial"||
                File.ReadAllText(stem+"003.video.source.mkv")!="recovery"||File.ReadAllText(journal)!="timeline"||
                Directory.GetFiles(folder,"*.rrlock").Length!=0)throw new Exception("Collision or reservation leak");
            if(!OutputNames.Base("rec_",OutputNames.DateFormats[0],3,Time,1000).EndsWith("_1000"))throw new Exception("Minimum digits");
        });
        Check("Independent processes reserve unique names / process termination releases reservation",()=>
        {
            string folder=Path.Combine(directory,"processes");Directory.CreateDirectory(folder);var children=Enumerable.Range(0,4).Select(_=>ChildProcess(folder,false)).ToArray();
            try{foreach(var child in children)if(!child.WaitForExit(15000)||child.ExitCode!=0)throw new Exception("Child failed");}finally{foreach(var child in children){if(!child.HasExited)child.Kill();child.Dispose();}}
            if(Directory.GetFiles(folder,"*.bin").Length!=4||Directory.GetFiles(folder,"*.rrlock").Length!=0)throw new Exception("Cross-process collision");
            string crash=Path.Combine(directory,"terminated");Directory.CreateDirectory(crash);using var hold=ChildProcess(crash,true);
            try{var deadline=DateTime.UtcNow.AddSeconds(10);while(!File.Exists(Path.Combine(crash,"child-ready"))&&DateTime.UtcNow<deadline)Thread.Sleep(20);if(!File.Exists(Path.Combine(crash,"child-ready")))throw new Exception("Child not ready");}
            finally{if(!hold.HasExited)hold.Kill();hold.WaitForExit();}
            using var recovered=OutputNames.Reserve(crash,"rec_",OutputNames.DateFormats[0],3,".bin",Time);if(!recovered.Path.EndsWith("_001.bin"))throw new Exception("Reservation survived process termination");
        });
        Check("Configured screenshot request and real PNG/JPG saving / prefix, timestamp and digits",()=>
        {
            var s=Config("images");s.ScreenshotPrefix="shot_";s.ScreenshotDateFormat=OutputNames.DateFormats[1];s.ScreenshotNumberDigits=4;
            var request=ScreenshotService.Prepare(s,new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(16,16)),s.OutputFolder,false,"WindowsGraphicsCapture");
            if(request.Prefix!="shot_"||request.DateFormat!=s.ScreenshotDateFormat||request.NumberDigits!=4)throw new Exception("Screenshot snapshot");
            var pixels=new byte[16*16*4];for(int i=0;i<pixels.Length;i+=4){pixels[i]=170;pixels[i+1]=90;pixels[i+2]=30;pixels[i+3]=255;}
            string png=ScreenshotService.Save(request,pixels,Time);using(var image=new Bitmap(png))if(image.GetPixel(8,8).ToArgb()!=Color.FromArgb(30,90,170).ToArgb())throw new Exception("PNG pixels");
            string jpg=ScreenshotService.Save(request with{Format="JPG"},pixels,Time);
            if(!png.EndsWith("shot_26-10-16_21-30-45_0001.png")||!jpg.EndsWith("shot_26-10-16_21-30-45_0001.jpg")||Directory.GetFiles(s.OutputFolder,"*.rrlock").Length!=0||Directory.GetFiles(s.OutputFolder,"*.partial").Length!=0)throw new Exception("Screenshot names/cleanup");
        });
        foreach(string language in new[]{"ko-KR","en-US"})Check("File-name UI / preview / validation / cancel and save "+language,()=>
        {
            L.Load(language);var s=Config("ui-"+language);s.Language=language;
            using(var dialog=new EncoderSettingsForm(s))
            {
                dialog.Show();Application.DoEvents();dialog.RecordingPrefix.Text="bad/";if(dialog.Save.Enabled)throw new Exception("Invalid prefix accepted");
                dialog.RecordingPrefix.Text="movie_";dialog.RecordingDateFormat.SelectedIndex=1;dialog.RecordingDigits.Value=4;dialog.ScreenshotPrefix.Text="pic_";
                if(!dialog.Save.Enabled||!dialog.RecordingNamePreview.Text.Contains("movie_")||!dialog.ScreenshotNamePreview.Text.Contains("pic_"))throw new Exception("Preview");
                dialog.Tabs.SelectedTab=(TabPage)dialog.Pages[2].Parent!;var panel=dialog.Pages[2];panel.AutoScrollPosition=new Point(0,int.MaxValue);Application.DoEvents();
                using(var image=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(directory,language+"-names.png"));}
                dialog.Close();
            }
            if(s.RecordingPrefix!="rec"||s.ScreenshotPrefix!="scr"||File.Exists(s.ConfigPath))throw new Exception("Cancel changed preferences");
            using(var dialog=new EncoderSettingsForm(s)){dialog.RecordingPrefix.Text="video_";dialog.ScreenshotPrefix.Text="image_";dialog.RecordingDigits.Value=5;dialog.SaveValues();}
            if(s.RecordingPrefix!="video_"||s.ScreenshotPrefix!="image_"||s.RecordingNumberDigits!=5||File.Exists(s.ConfigPath))throw new Exception("Apply must update only the active preferences");
            s.Save();
            var loaded=new Settings(s.ConfigPath);if(loaded.RecordingPrefix!="video_"||loaded.ScreenshotPrefix!="image_"||loaded.RecordingNumberDigits!=5)throw new Exception("Save");
        });
        L.Load("ko-KR");SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var s=Config("direct-recording");s.RecordingPrefix="movie_";s.RecordingDateFormat=OutputNames.DateFormats[1];s.RecordingNumberDigits=4;s.Mode="화면만";s.EncodingMode="Direct";s.DirectEncoder="CPU";s.Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(64,48));s.Fps=30;
            using var session=new DirectRecordingSession(s,()=>new Frames());var done=new TaskCompletionSource<(bool ok,string message)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,message)=>done.TrySetResult((ok,message));session.Start();await Task.Delay(300);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));string path=result.message.Split('\n')[0];
            if(!result.ok||!File.Exists(path)||!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),@"^movie_\d{2}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}_\d{4}\.mp4$"))throw new Exception(result.message);
            var decode=await RecordingSession.RunFfmpeg(new[]{"-v","error","-xerror","-i",path,"-f","null","-"},15);if(decode.Code!=0)throw new Exception(decode.Log);session.Dispose();if(Directory.GetFiles(s.OutputFolder,"*.rrlock").Length!=0)throw new Exception("Recording lock leak");results.Add(new{name="Actual CPU recording: custom file name / final decode / reservation cleanup",passed=true});
        }
        catch(Exception e){results.Add(new{name="Actual CPU recording: custom file name / final decode / reservation cleanup",passed=false,error=e.ToString()});}
        Save();
    }
}
