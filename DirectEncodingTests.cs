using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class DirectEncodingTests
{
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        try
        {
            var s=new Settings(Path.Combine(directory,"direct.ini")){EncodingMode="Direct",DirectEncoder="AMD"};s.Save();var loaded=new Settings(s.ConfigPath);
            if(loaded.EncodingMode!="Direct"||loaded.DirectEncoder!="AMD")throw new Exception("INI persistence");
            using var main=new MainForm(loaded,preview:true);main.ShowInTaskbar=false;main.Opacity=0;main.Show();main.PerformLayout();
            var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(main)!;
            if(!inputs["DirectEncoder"].Enabled||inputs["Hardware"].Enabled)throw new Exception("Direct selector state");
            var automatic=(RadioButton)inputs["AutomaticMode"];automatic.Checked=true;
            if(inputs["DirectEncoder"].Enabled||!inputs["Hardware"].Enabled)throw new Exception("Automatic selector state");
            main.SelectAudioOnly();
            if(inputs["DirectEncoder"].Enabled||inputs["Hardware"].Enabled)throw new Exception("Audio only disables video encoder options");
            typeof(MainForm).GetMethod("UseCustomArea",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(main,null);
            using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"automatic-ui.png"));}
            ((RadioButton)inputs["DirectMode"]).Checked=true;
            using(var bitmap=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(bitmap,new Rectangle(Point.Empty,main.Size));bitmap.Save(Path.Combine(directory,"direct-ui.png"));}
            main.Close();results.Add(new{name="Direct/automatic UI and INI",passed=true});
        }
        catch(Exception e){results.Add(new{name="Direct/automatic UI and INI",passed=false,error=e.ToString()});}
        SynchronizationContext.SetSynchronizationContext(null);
        foreach(var vendor in new[]{"CPU","AMD","NVIDIA","Intel"})
        foreach(var codec in vendor=="CPU"?new[]{"H264","HEVC","AV1","MPEG4"}:new[]{"H264","HEVC","AV1"})
        {
            var settings=new Settings(Path.Combine(directory,"video.ini")){EncodingMode="Direct",DirectEncoder=vendor,Codec=codec,Area=new Rectangle(0,0,320,240),Fps=30,Quality=80,KeyframeUnit="Frames",KeyframeInterval=30};
            try{await DirectEncoderOptions.Check(settings);}
            catch(Exception e){results.Add(new{name=vendor+" "+codec,available=false,passed=vendor!="CPU",error=e.Message});continue;}
            try
            {
                var path=Path.Combine(directory,vendor+"-"+codec+".mkv");
                var info=new ProcessStartInfo(RecordingSession.Ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true};
                var args=new List<string>{"-hide_banner","-nostdin","-y","-probesize","32768","-analyzeduration","0","-f","matroska","-i","pipe:0","-an"};args.AddRange(DirectEncoderOptions.Build(settings));args.Add(path);foreach(var a in args)info.ArgumentList.Add(a);
                using var process=Process.Start(info)!;var log=process.StandardError.ReadToEndAsync();
                await Task.Run(()=>
                {
                    var pipe=new RawVideoPipe(process.StandardInput.BaseStream,320,240,30);
                    for(int n=0;n<90;n++)
                    {
                        var pixels=new byte[320*240*4];
                        for(int y=0;y<240;y++)for(int x=0;x<320;x++){int at=(y*320+x)*4;pixels[at]=(byte)(n*2);pixels[at+1]=(byte)(y<120?20:220);pixels[at+2]=(byte)(y<120?220:20);pixels[at+3]=255;}
                        pipe.Frame(pixels,TimeSpan.FromSeconds(n/30.0+(n>=30?.5:0)));
                    }
                    process.StandardInput.Close();
                });
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));if(process.ExitCode!=0)throw new Exception(await log);
                using var probe=await Probe(path);var frames=probe.RootElement.GetProperty("frames").EnumerateArray().ToArray();
                if(frames.Length!=90)throw new Exception("Frame count "+frames.Length);
                var keys=frames.Select((f,i)=>(f,i)).Where(x=>x.f.GetProperty("key_frame").GetInt32()==1).Select(x=>x.i).ToArray();
                if(!new[]{0,30,60}.All(keys.Contains))throw new Exception("Keyframes "+string.Join(',',keys));
                double Pts(int i)=>double.Parse(frames[i].GetProperty("best_effort_timestamp_time").GetString()!,System.Globalization.CultureInfo.InvariantCulture);
                if(Math.Abs((Pts(30)-Pts(29))-(.5+1.0/30))>.002)throw new Exception("VFR timestamp gap lost");
                var decode=await RecordingSession.RunFfmpeg(new[]{"-v","error","-xerror","-i",path,"-vf","settb=1/30,setpts=N","-enc_time_base:v","1:30","-fps_mode","passthrough","-f","null","-"});
                if(decode.Code!=0)throw new Exception(decode.Log);
                var color=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-i",path,"-vf","crop=320:120:0:0,signalstats,metadata=print","-frames:v","1","-an","-f","null","-"});
                var v=System.Text.RegularExpressions.Regex.Match(color.Log,@"VAVG=(\d+(\.\d+)?)");
                if(!v.Success||double.Parse(v.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)<150)throw new Exception("Top red / BGRA orientation failed");
                results.Add(new{name=vendor+" "+codec,available=true,passed=true,frames=frames.Length,keyframes=keys,path});
            }
            catch(Exception e){results.Add(new{name=vendor+" "+codec,available=true,passed=false,error=e.ToString()});}
        }
        File.WriteAllText(Path.Combine(directory,"direct-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
    static async Task<JsonDocument> Probe(string path)
    {
        var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in new[]{"-v","error","-select_streams","v:0","-show_frames","-show_entries","frame=key_frame,best_effort_timestamp_time","-of","json",path})info.ArgumentList.Add(a);
        using var p=Process.Start(info)!;var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();await p.WaitForExitAsync();if(p.ExitCode!=0)throw new Exception(await stderr);return JsonDocument.Parse(await stdout);
    }
}
