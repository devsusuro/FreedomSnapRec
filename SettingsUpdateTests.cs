using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class SettingsUpdateTests
{
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Save()=>File.WriteAllText(Path.Combine(directory,"settings-update-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();}
        async Task CheckAsync(string name,Func<Task> test){try{await test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}Save();}
        Check("Current output default and explicit seconds/frame INI roundtrip without conversion",()=>
        {
            string path=Path.Combine(directory,"current.ini");var fresh=new Settings(path);
            if(fresh.OutputFolder!=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),@"Videos\")||fresh.KeyframeUnit!="Seconds")throw new Exception("Current defaults");
            File.WriteAllText(path,"[Recorder]\nKeyframeInterval=60\n");var value=new Settings(path);
            if(value.KeyframeUnit!="Seconds"||value.KeyframeInterval!=60)throw new Exception("Unexpected historical frame conversion");
            value.KeyframeUnit="Frames";value.KeyframeInterval=60;value.Save();
            if(new Settings(path).KeyframeUnit!="Frames"||new Settings(path).KeyframeInterval!=60)throw new Exception("Frame roundtrip");
            value.KeyframeUnit="Seconds";value.KeyframeInterval=2;value.Save();
            if(new Settings(path).KeyframeUnit!="Seconds"||new Settings(path).KeyframeInterval!=2)throw new Exception("Seconds roundtrip");
        });
        Check("Removed coordinate/apply controls / folder moved up / bilingual unit / area persistence",()=>
        {
            foreach(var language in new[]{"ko-KR","en-US"})
            {
                var settings=new Settings(Path.Combine(directory,"ui-"+language+".ini")){Language=language,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};using var main=new MainForm(settings,preview:true);
                main.ShowInTaskbar=false;main.Opacity=0;main.Show();Application.DoEvents();
                var flags=BindingFlags.NonPublic|BindingFlags.Instance;var inputs=(Dictionary<string,Control>)typeof(MainForm).GetField("inputs",flags)!.GetValue(main)!;
                if(new[]{"X","Y","W","H"}.Any(inputs.ContainsKey))throw new Exception("Coordinates still exist");
                var folder=inputs["OutputFolder"];var panel=folder.Parent!.Parent!;
                if(panel.Controls.GetChildIndex(folder.Parent)>=panel.Controls.GetChildIndex(inputs["Container"].Parent!))throw new Exception("Folder still below settings");
                IEnumerable<Control> All(Control c)=>c.Controls.Cast<Control>().SelectMany(v=>new[]{v}.Concat(All(v)));
                if(All(main).Any(c=>c.Text==L.T("ui.012")||c.Text==L.T("ui.013")))throw new Exception("Removed labels/buttons still visible");
                var unit=(ComboBox)inputs["KeyframeUnit"];if(unit.SelectedIndex!=0||unit.Items[0]!.ToString()!=(language=="ko-KR"?"초 단위":"Seconds"))throw new Exception("Unit label/default");
                if(language=="ko-KR"&&!All(main).Any(c=>c.Text=="0 : 자동 / 가변 프레임에서는 예를들어 60fps로 녹화해도 키프레임 간격 60프레임이 1초를 보장하지 않습니다."))throw new Exception("Requested note missing");
                unit.SelectedIndex=1;((NumericUpDown)inputs["KeyframeInterval"]).Value=15;
                var area=(AreaForm)typeof(MainForm).GetField("area",flags)!.GetValue(main)!;area.SetArea(new Rectangle(120,180,640,480));
                typeof(MainForm).GetMethod("ReadSettings",flags)!.Invoke(main,null);
                if(settings.Area!=area.CaptureArea||settings.KeyframeUnit!="Frames"||settings.KeyframeInterval!=15)throw new Exception("ReadSettings lost values");
                main.Close();if(new Settings(settings.ConfigPath).Area!=settings.Area)throw new Exception("Region persistence");
            }
            L.Load("ko-KR");
        });
        Check("CPU HEVC VFR time forcing rejected / fixed FPS and frame mode supported",()=>
        {
            var s=new Settings(Path.Combine(directory,"hevc.ini")){Codec="HEVC",Mode="화면만",KeyframeInterval=1};
            try{KeyframeOptions.Validate(s);throw new Exception("Unsupported mode silently accepted");}catch(InvalidOperationException){}
            s.FixedFps=true;KeyframeOptions.Validate(s);s.FixedFps=false;s.KeyframeUnit="Frames";KeyframeOptions.Validate(s);
        });
        SynchronizationContext.SetSynchronizationContext(null);
        await CheckAsync("Automatic H264 seconds",async()=>
        {
            var s=new Settings(Path.Combine(directory,"auto.ini")){Mode="화면만",Area=new Rectangle(0,0,320,240),Fps=30,KeyframeUnit="Seconds",KeyframeInterval=1};
            var path=Path.Combine(directory,"auto-seconds.mp4");var args=new List<string>{"-hide_banner","-y","-f","lavfi","-i","testsrc2=size=320x240:rate=10:duration=3.4"};args.AddRange(VideoEncodingOptions.Build(s));args.Add(path);
            var result=await RecordingSession.RunFfmpeg(args,30);if(result.Code!=0)throw new Exception(result.Log);
            var keys=await KeyTimes(path);if(new[]{0d,1d,2d,3d}.Any(t=>!keys.Any(k=>Math.Abs(k-t)<.002)))throw new Exception("Seconds not honored: "+string.Join(',',keys));
        });
        foreach(var (vendor,codec) in new[]{("CPU","H264"),("CPU","HEVC"),("CPU","AV1"),("CPU","MPEG4"),("AMD","H264"),("AMD","HEVC"),("AMD","AV1")})
        foreach(var unit in new[]{"Seconds","Frames"})await CheckAsync(vendor+" "+codec+" "+unit+" actual keyframe timestamps",async()=>
        {
            bool fixedRate=codec=="HEVC"&&vendor=="CPU"&&unit=="Seconds";
            var s=new Settings(Path.Combine(directory,"encoding.ini")){EncodingMode="Direct",DirectEncoder=vendor,Codec=codec,Mode="화면만",Area=new Rectangle(0,0,320,240),Fps=30,FixedFps=fixedRate,KeyframeUnit=unit,KeyframeInterval=unit=="Seconds"?1:30};
            var path=Path.Combine(directory,vendor+"-"+codec+"-"+unit+".mkv");var args=new List<string>{"-hide_banner","-y","-f","lavfi","-i","testsrc2=size=320x240:rate="+(fixedRate?"30":"10")+":duration=3.4"};args.AddRange(DirectEncoderOptions.Build(s));args.Add(path);
            var result=await RecordingSession.RunFfmpeg(args,60);if(result.Code!=0)throw new Exception(result.Log);
            var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(var a in new[]{"-v","error","-select_streams","v:0","-show_frames","-show_entries","frame=key_frame,best_effort_timestamp_time","-of","json",path})info.ArgumentList.Add(a);
            using var probe=Process.Start(info)!;var output=await probe.StandardOutput.ReadToEndAsync();await probe.WaitForExitAsync();using var doc=JsonDocument.Parse(output);
            var frames=doc.RootElement.GetProperty("frames").EnumerateArray().ToArray();var keys=frames.Where(f=>f.GetProperty("key_frame").GetInt32()==1).Select(f=>double.Parse(f.GetProperty("best_effort_timestamp_time").GetString()!,CultureInfo.InvariantCulture)).ToArray();
            var expected=unit=="Seconds"?new[]{0d,1d,2d,3d}:new[]{0d,3d};
            if(expected.Any(t=>!keys.Any(k=>Math.Abs(k-t)<.002)))throw new Exception("Missing keyframe times; got "+string.Join(',',keys));
            if(!fixedRate&&frames.Length!=34)throw new Exception("VFR frames added/dropped");
            File.WriteAllText(Path.ChangeExtension(path,".keyframes.json"),JsonSerializer.Serialize(keys));
        });
    }
    static async Task<double[]> KeyTimes(string path)
    {
        var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in new[]{"-v","error","-select_streams","v:0","-show_frames","-show_entries","frame=key_frame,best_effort_timestamp_time","-of","json",path})info.ArgumentList.Add(a);
        using var process=Process.Start(info)!;var output=await process.StandardOutput.ReadToEndAsync();await process.WaitForExitAsync();using var doc=JsonDocument.Parse(output);
        return doc.RootElement.GetProperty("frames").EnumerateArray().Where(f=>f.GetProperty("key_frame").GetInt32()==1).Select(f=>double.Parse(f.GetProperty("best_effort_timestamp_time").GetString()!,CultureInfo.InvariantCulture)).ToArray();
    }
}
