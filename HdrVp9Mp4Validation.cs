using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
// Stage 5 checks which do not require an HDR display. Never opens a real device.
internal static class HdrVp9Mp4Validation
{
    internal sealed record Result(string Directory,bool Passed);
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),root=Path.Combine(Path.GetFullPath(outputRoot),"VP9-HDR-MP4-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(root);var tests=new List<object>();
        foreach(string codec in new[]{"AAC","MP3","Opus"})foreach(string timing in new[]{"During","After"})foreach(bool fast in new[]{false,true})
        {
            string name=codec+timing+fast;
            try
            {
                var s=new Settings(Path.Combine(root,name+".ini")){Vp9Hdr=true,Codec="VP9",DirectEncoder="CPU",EncodingMode="Direct",Container="mp4",CaptureTarget="Rectangle",CaptureApi="DesktopDuplication",Area=new(0,0,160,96),Fps=20,FixedFps=true,Quality=90,ToolsFolder=tools,OutputFolder=Path.Combine(root,name),SystemAudio=true,Microphone=false,Mode="화면+소리",AudioCodec=codec,AudioCompressionTiming=timing,SampleRate=48000,Mp4FastStart=fast,Cursor=false,Webcam=false,TextOverlayEnabled=false};
                AudioCaptureSession? audio=null;using var session=new DirectRecordingSession(s,()=>new Source(s.Area.Size),(ss,p)=>audio=new AudioCaptureSession(ss,p,[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)]),validateHdrMonitor:false);session.HdrWhiteForTest=_=>80;
                var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var cancel=new CancellationTokenSource();var feed=Feed(audio!,cancel.Token);
                string file;
                try
                {
                    await Task.Delay(350);session.TogglePause();double paused=session.Elapsed.TotalSeconds;await Task.Delay(150);if(Math.Abs(session.Elapsed.TotalSeconds-paused)>.025)throw new IOException("MP4 pause leaked.");session.TogglePause();await Task.Delay(350);session.Stop();cancel.Cancel();await feed;var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(60));if(!result.Item1)throw new IOException(result.Item2);file=Directory.GetFiles(s.OutputFolder,"*.mp4").Single();
                    string probe=await Run(tools,root,name+"-probe","ffprobe.exe",["-v","error","-show_streams","-show_format","-of","json",file]);using var doc=JsonDocument.Parse(probe);var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();var v=streams.Single(x=>x.GetProperty("codec_type").GetString()=="video");var a=streams.Single(x=>x.GetProperty("codec_type").GetString()=="audio");
                    HdrVp9Validation.CheckMastering(v);if(v.GetProperty("codec_tag_string").GetString()!="vp09"||v.GetProperty("profile").GetString()!="Profile 2"||v.GetProperty("pix_fmt").GetString()!="yuv420p10le"||v.GetProperty("color_transfer").GetString()!="smpte2084"||v.GetProperty("color_primaries").GetString()!="bt2020"||a.GetProperty("codec_name").GetString()!=codec.ToLowerInvariant())throw new IOException("MP4 stream properties mismatch.");
                    await Run(tools,root,name+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);await Run(tools,root,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.3","-i",file,"-frames:v","1","-f","null","-"]);
                    string raw=Path.Combine(root,name+".f32");await Run(tools,root,name+"-audio","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",raw]);var wave=MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(raw));double sum=0;foreach(var sample in wave)sum+=sample*sample;double duration=wave.Length/48000.0;if(Math.Sqrt(sum/Math.Max(1,wave.Length))<.02||Math.Abs(duration-session.Elapsed.TotalSeconds)>.18)throw new IOException("MP4 audio signal/timing mismatch.");
                    bool copy=System.Text.RegularExpressions.Regex.IsMatch(session.FinalizationLog,@"Stream #1:0 -> #0:1.*\(copy\)");if(timing=="During"&&!copy)throw new IOException("Compressed audio was re-encoded during finishing.");
                    tests.Add(new{name,passed=true,detail=new{file,codec,timing,fastStart=fast,audioDuration=duration,elapsed=session.Elapsed.TotalSeconds,sourceAudioCopied=copy}});
                }
                finally{cancel.Cancel();await feed;}
            }
            catch(Exception error){tests.Add(new{name,passed=false,error=error.ToString()});}
        }
        bool passed=tests.All(x=>(bool)x.GetType().GetProperty("passed")!.GetValue(x)!);File.WriteAllText(Path.Combine(root,"result.json"),JsonSerializer.Serialize(new{passed,tests,actualHdrMonitorVerified=false,actualCaptureApisVerified=false,playerUiVerified=false,uiTestsRun=false},new JsonSerializerOptions{WriteIndented=true}));return new(root,passed);
    }
    static Task<string> Run(string tools,string root,string name,string exe,IEnumerable<string> args)=>HdrAmdValidation.Run(tools,root,name,exe,args);
    static async Task Feed(AudioCaptureSession audio,CancellationToken cancellation){int n=0;while(!cancellation.IsCancellationRequested){float[] wave=new float[1920];for(int i=0;i<960;i++,n++)wave[i*2]=wave[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*440*n/48000));audio.FeedForTest(0,MemoryMarshal.AsBytes(wave.AsSpan()).ToArray());await Task.Delay(20);}}
    sealed class Source(Size size):DirectRecordingSession.IFrameSource{readonly byte[] data=HdrOverlayValidation.Solid(size);public int Read(byte[] pixels){data.CopyTo(pixels,0);Thread.Sleep(3);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
}
