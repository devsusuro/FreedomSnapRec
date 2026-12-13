using System.Diagnostics;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class FastStartTests
{
    static void Pump(Task task){var end=DateTime.UtcNow.AddSeconds(25);while(!task.IsCompleted&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new Exception("Timeout");task.GetAwaiter().GetResult();}
    internal static Dictionary<string,long> Atoms(string path)
    {
        var result=new Dictionary<string,long>();using var file=File.OpenRead(path);using var reader=new BinaryReader(file);
        while(file.Position+8<=file.Length){long start=file.Position;byte[] b=reader.ReadBytes(4);long size=System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b);string name=System.Text.Encoding.ASCII.GetString(reader.ReadBytes(4));if(size==1)size=(long)System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(reader.ReadBytes(8));if(size==0)size=file.Length-start;if(size<8||start+size>file.Length)throw new Exception("Invalid MP4 atom");result.TryAdd(name,start);file.Position=start+size;}return result;
    }
    sealed class Source:DirectRecordingSession.IFrameSource
    {
        readonly Stopwatch clock=Stopwatch.StartNew();long last;int n;
        public int Read(byte[] p){if(clock.ElapsedMilliseconds-last<33)return 0;last=clock.ElapsedMilliseconds;n++;for(int i=0;i<p.Length;i+=4){p[i]=(byte)(n%250);p[i+1]=90;p[i+2]=180;p[i+3]=255;}return 1;}
        public void MoveTo(Point p){}public void Dispose(){}
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"faststart-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Check("Off default for new/legacy INI; explicit On and Off persisted",()=>
        {
            string path=Path.Combine(directory,"defaults.ini");var settings=new Settings(path);if(settings.Mp4FastStart)throw new Exception("New default");File.WriteAllText(path,"[Recorder]\nEncodingMode=Automatic\nQuality=87\n");settings=new Settings(path);if(settings.Mp4FastStart||settings.Quality!=87||settings.EncodingMode!="Automatic")throw new Exception("Legacy default");foreach(bool value in new[]{true,false}){settings.Mp4FastStart=value;settings.Save();if(new Settings(path).Mp4FastStart!=value)throw new Exception("INI roundtrip");}
        });
        Check("Final-output flags gated by setting, video mode and MP4 container, in both encoder modes",()=>
        {
            foreach(string mode in new[]{"Direct","Automatic"})foreach(string container in new[]{"mp4","mkv","avi"})foreach(bool value in new[]{false,true})foreach(bool audio in new[]{false,true})
            {
                var s=new Settings(Path.Combine(directory,"options.ini")){EncodingMode=mode,Container=container,Mp4FastStart=value,Mode=audio?"소리만":"화면만",CaptureTarget=audio?"Audio":"Rectangle"};var args=new List<string>{"-c:v","copy"};Mp4OutputOptions.Add(args,s);bool expected=value&&container=="mp4"&&!audio;if(args.Contains("+faststart")!=expected||args.Take(2).SequenceEqual(new[]{"-c:v","copy"})==false)throw new Exception("Wrong gate");
            }
        });
        Check("Main window option is included in recording presets",()=>
        {
            var settings=new Settings(Path.Combine(directory,"save.ini")){OutputFolder=directory};
            using var main=new MainForm(settings,preview:true);
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(main)!;
            ((CheckBox)inputs["Mp4FastStart"]).Checked=true;
            if(!main.CaptureRecordingPreset("faststart").Draft(settings).Mp4FastStart)throw new Exception("Main option not captured");
        });
        foreach(string lang in new[]{"ko-KR","en-US"})Check(lang+": setting/help and fully visible recovery/help buttons at scroll bottom",()=>
        {
            L.Load(lang);var settings=new Settings(Path.Combine(directory,lang+".ini")){Language=lang,OutputFolder=directory};using var form=new EncoderSettingsForm(settings);form.Show();Application.DoEvents();using var help=new HelpService();string text=help.Read("mp4_faststart","");if(!text.Contains("MP4")||!text.Contains("M4A")||!text.Contains("Mp4FastStart"))throw new Exception("Help");
            var page=form.Pages[0];
            if(page.Controls.Find("postRecordingHeading",true).Length!=0)throw new Exception("Obsolete heading");
            var row=page.Controls.OfType<FlowLayoutPanel>().Single(r=>r.Controls.OfType<Button>().Any(b=>b.Text==L.T("recovery.title")));
            foreach(var size in new[]{new Size(660,550),new Size(570,420)})
            {
                form.Size=size;Application.DoEvents();page.AutoScrollPosition=new Point(0,page.VerticalScroll.Maximum);Application.DoEvents();var visible=new Rectangle(Point.Empty,new Size(page.ClientSize.Width-(page.VerticalScroll.Visible?SystemInformation.VerticalScrollBarWidth:0),page.ClientSize.Height-(page.HorizontalScroll.Visible?SystemInformation.HorizontalScrollBarHeight:0)));
                foreach(var button in row.Controls.OfType<Button>()){var bounds=page.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));if(!visible.Contains(bounds))throw new Exception("Recovery button clipped "+bounds+" "+visible);}
                if(page.Controls[page.Controls.Count-1].Name!="recordingEndSpacer")throw new Exception("Missing bottom space");using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,lang+"-"+size.Width+".png"));
            }
            form.Close();
        });
        L.Load("ko-KR");
        Check("Real direct CPU recordings obey On/Off moov order and keep finalization healthy",()=>
        {
            Task.Run(async()=>
            {
                foreach(bool on in new[]{false,true})
                {
                    string folder=Path.Combine(directory,on?"actual-on":"actual-off");var s=new Settings(Path.Combine(directory,"actual"+on+".ini")){OutputFolder=folder,Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(160,120)),Mode="화면만",Codec="H264",Container="mp4",Fps=30,FixedFps=true,EncodingMode="Direct",DirectEncoder="CPU",Mp4FastStart=on};
                    var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);using var recorder=new DirectRecordingSession(s,()=>new Source());recorder.Completed+=(ok,text)=>done.TrySetResult((ok,text));recorder.Start();await Task.Delay(1000);recorder.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(15));if(!result.Item1)throw new Exception(result.Item2);var file=Directory.GetFiles(folder,"*.mp4").Single();var atoms=Atoms(file);if((atoms["moov"]<atoms["mdat"])!=on)throw new Exception("Wrong moov order");
                    var p=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",file,"-map","0:v:0","-an","-f","null","-"});if(p.Code!=0)throw new Exception(p.Log);
                }
            }).GetAwaiter().GetResult();
        });
    }
}
