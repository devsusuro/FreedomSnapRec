using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Diagnostics;
namespace FreedomSnapRec;
internal sealed class AudioTestHarness : Form
{
    readonly string directory;
    public AudioTestHarness(string directory)
    {
        this.directory=Path.GetFullPath(directory); Directory.CreateDirectory(this.directory);
        Text="오디오 회귀 검사"; StartPosition=FormStartPosition.Manual;Location=new Point(150,180);ClientSize=new Size(640,360);
        Shown+=async(s,e)=>await Run();
    }
    async Task Run()
    {
        var results=new List<object>();
        foreach(var (mode,codec,channels,rate,microphone) in new[]{("화면+소리","AAC",2,48000,false),("소리만","AAC",2,44100,false),("소리만","MP3",1,22050,false),("화면+소리","AAC",2,48000,true)})
        {
            var settings=new Settings(Path.Combine(directory,"test.ini")){Mode=mode,Area=new Rectangle(PointToScreen(Point.Empty),ClientSize),OutputFolder=directory,Hardware=false,Bitrate=128,Channels=channels,SampleRate=rate,AudioCodec=codec,Microphone=microphone,CaptureApi="DesktopDuplication",KeyframeUnit="Frames",KeyframeInterval=mode!="소리만"&&!microphone?30:0};
            using var session=new RecordingSession(settings);
            var finished=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Completed+=(ok,path)=>finished.TrySetResult((ok,path));
            try
            {
                using var enumerator=new MMDeviceEnumerator();
                using var output=enumerator.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
                using var playback=new WasapiOut(output,AudioClientShareMode.Shared,true,100);
                playback.Init(new SignalGenerator(48000,2){Gain=.08,Frequency=440,Type=SignalGeneratorType.Sin}.ToWaveProvider());
                session.Start();await Task.Delay(500);playback.Play();await Task.Delay(800);playback.Stop();
                session.TogglePause();await Task.Delay(400);session.TogglePause();await Task.Delay(500);session.Stop();
                var outcome=await finished.Task.WaitAsync(TimeSpan.FromSeconds(20));
                if(!outcome.Ok)throw new Exception(outcome.Path);
                var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe")){RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
                foreach(var arg in new[]{"-v","error","-show_streams","-of","json",outcome.Path})info.ArgumentList.Add(arg);
                using var probe=Process.Start(info)!;var json=await probe.StandardOutput.ReadToEndAsync();await probe.WaitForExitAsync();
                using var doc=JsonDocument.Parse(json);var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();var stream=streams.Single(s=>s.GetProperty("codec_type").GetString()=="audio");
                if(stream.GetProperty("sample_rate").GetString()!=rate.ToString()||stream.GetProperty("channels").GetInt32()!=channels)throw new Exception("오디오 출력 형식 불일치");
                if(mode=="소리만"&&streams.Length!=1)throw new Exception("소리만 출력에 불필요한 영상 트랙 존재");
                double audioDuration=double.Parse(stream.GetProperty("duration").GetString()!,System.Globalization.CultureInfo.InvariantCulture);
                if(mode!="소리만")
                {
                    double videoDuration=double.Parse(streams.Single(s=>s.GetProperty("codec_type").GetString()=="video").GetProperty("duration").GetString()!,System.Globalization.CultureInfo.InvariantCulture);
                    if(Math.Abs(audioDuration-videoDuration)>.12)throw new Exception("영상/음성 길이 차이가 120ms 초과합니다.");
                }
                else if(audioDuration<1.5||audioDuration>2.3)throw new Exception("일시정지 구간 제외 길이 검사 실패");
                var tone=await RecordingSession.RunFfmpeg(new[]{"-hide_banner","-i",outcome.Path,"-vn","-af","volumedetect","-f","null","-"});
                if(tone.Code!=0||!System.Text.RegularExpressions.Regex.IsMatch(tone.Log,@"max_volume: -?\d+(\.\d+)? dB"))throw new Exception("테스트음이 녹음되지 않았습니다: "+tone.Log);
                var volume=System.Text.RegularExpressions.Regex.Match(tone.Log,@"max_volume: (-?\d+(\.\d+)?) dB");
                if(double.Parse(volume.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)<-45)throw new Exception("테스트음 레벨이 너무 낮습니다.");
                results.Add(new{mode,codec,channels,rate,microphone,passed=true,result=outcome.Path,maxVolume=volume.Groups[1].Value,audioDuration});
            }
            catch(Exception e){results.Add(new{mode,codec,channels,rate,microphone,passed=false,result=e.ToString()});}
        }
        File.WriteAllText(Path.Combine(directory,"audio-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        Close();
    }
}
