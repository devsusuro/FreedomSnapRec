using System.Diagnostics;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class HdrAv1Probe
{
    internal static async Task Check(Settings settings)
    {
        HdrRecordingOptions.Validate(settings);var s=settings.Snapshot();s.Area=s.DirectEncoder=="AMD"?new(0,0,256,128):new(0,0,128,72);s.Fps=10;
        string root=Path.Combine(Path.GetTempPath(),"FreedomSnapRec-AV1-HDR-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string file=Path.Combine(root,"probe."+s.Container);
        try
        {
            byte[] frame=HdrColorPipeline.FromScRgb(Enumerable.Range(0,s.Area.Width*s.Area.Height*4).Select(i=>i%4==3?1f:i%4==0?4f:1f).ToArray(),s.Area.Size,HdrChromaOptions.Effective(s),hlg:HdrOutputOptions.Hlg(s));
            await using(var writer=new HdrAv1Writer(ToolPaths.For(s,"ffmpeg.exe"),file,s)){for(int i=0;i<4;i++)await writer.WriteFrameAsync(frame);await writer.CompleteAsync();}
            var info=new ProcessStartInfo(ToolPaths.For(s,"ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string a in new[]{"-v","error","-select_streams","v:0","-show_streams","-of","json",file})info.ArgumentList.Add(a);
            using var process=Process.Start(info)??throw new IOException("Cannot inspect AV1 HDR output.");var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));}finally{if(!process.HasExited){process.Kill(true);await process.WaitForExitAsync();}}
            if(process.ExitCode!=0)throw new IOException(await error);using var data=JsonDocument.Parse(await output);var stream=data.RootElement.GetProperty("streams")[0];if(stream.GetProperty("profile").GetString()!=(HdrChromaOptions.Effective(s) switch{"444"=>"High","422"=>"Professional",_=>"Main"})||stream.GetProperty("pix_fmt").GetString()!=HdrChromaOptions.Planar(s)||stream.GetProperty("color_transfer").GetString()!=HdrOutputOptions.Transfer(s)||(!HdrOutputOptions.Hlg(s)&&(!stream.TryGetProperty("side_data_list",out var list)||!list.EnumerateArray().Any(x=>x.GetProperty("side_data_type").GetString()=="Mastering display metadata"))))throw new IOException("AV1 HDR profile or mastering metadata was not preserved.");
        }
        finally{foreach(var path in Directory.EnumerateFiles(root))File.Delete(path);Directory.Delete(root);}
    }
}
