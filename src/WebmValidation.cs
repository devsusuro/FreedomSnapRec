using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class WebmValidation
{
    internal sealed record Result(string Directory,bool Passed);
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),directory=Path.Combine(Path.GetFullPath(outputRoot),"WEBM-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(directory);
        var tests=new List<object>();var errors=new List<string>();var recover=new List<(string Video,string Audio)>();
        async Task Case(string name,Func<Task<object>> run){try{var detail=await run();tests.Add(new{name,passed=true,detail});}catch(Exception e){errors.Add(name+": "+e.Message);tests.Add(new{name,passed=false,error=e.ToString()});}}
        foreach(string video in new[]{"VP9","SVT-AV1","rav1e","libaom-av1"})foreach(string codec in new[]{"Opus"})foreach(string timing in new[]{"During","After"})
        {
            string name=video+"-"+codec+"-"+timing;await Case(name,()=>Record(directory,tools,name,video,codec,timing,"webm",false));
        }
        foreach(var test in new[]{("VP9","Opus","mp4"),("VP9","Opus","mkv"),("VP9","AAC","mp4"),("VP9","MP3","mkv")})
            await Case(string.Join('-',test.Item1,test.Item2,test.Item3),()=>Record(directory,tools,test.Item2+test.Item3,test.Item1,test.Item2,"During",test.Item3,false));
        await Case("Windows automatic AV1 WebM",()=>Record(directory,tools,"automatic-av1","SVT-AV1","Opus","After","webm",true));
        await Case("WebM video without audio",()=>Record(directory,tools,"silent","VP9","Opus","During","webm",false,silent:true));
        await Case("WebM with live audio toggle",()=>Record(directory,tools,"toggle","VP9","Opus","During","webm",false,toggle:true));
        await Case("MP4 copy retains the first 4 ms of 24 kHz Opus",()=>OpusStart(directory,tools));
        await Case("MKV late live Opus keeps video at zero",()=>LateOpus(directory,tools));
        await Case("Opus 24kHz mono",()=>Record(directory,tools,"opus24mono","VP9","Opus","During","webm",false,rate:24000,channels:1));
        foreach(string codec in new[]{"Opus"})await Case("two input mix "+codec,()=>Record(directory,tools,"mix"+codec,"VP9",codec,"During","webm",false,mixed:true));
        foreach(string timing in new[]{"During","After"})await Case("webcam-only Opus "+timing,()=>Independent(directory,tools,"webcam-"+timing,"Opus",timing,true));
        foreach(string codec in new[]{"AAC","MP3"})foreach(string timing in new[]{"During","After"})await Case("existing audio-only "+codec+timing,()=>Independent(directory,tools,"audio-"+codec+timing,codec,timing,false));
        foreach(string codec in new[]{"Opus"})await Case("recovery "+codec,async()=>
        {
            string folder=Path.Combine(directory,"recovery-"+codec);Directory.CreateDirectory(folder);string stem=Path.Combine(folder,"interrupted"),video=stem+".video.source.mkv",audio=stem+".source.audio.mka";
            await Run(tools,folder,"make-video","ffmpeg.exe",["-v","error","-f","lavfi","-i","testsrc2=size=192x128:rate=20","-t","1","-an","-c:v","libvpx-vp9","-deadline","realtime","-cpu-used","8",video]);
            await Run(tools,folder,"make-audio","ffmpeg.exe",["-v","error","-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-t","1","-c:a",AudioEncodingOptions.Encoder(codec),audio]);
            var before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(video));var settings=new Settings(Path.Combine(folder,"unused.ini")){ToolsFolder=tools};var candidate=RecordingRecovery.Scan(folder).Single();var result=await RecordingRecovery.Recover(candidate,null,CancellationToken.None,settings);if(!File.Exists(result.Path)||!before.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(video))))throw new IOException("Recovery altered source or produced no output");await Run(tools,folder,"decode","ffmpeg.exe",["-v","error","-xerror","-i",result.Path,"-f","null","-"]);return new{result.Path};
        });
        File.WriteAllText(Path.Combine(directory,"result.json"),JsonSerializer.Serialize(new{passed=errors.Count==0,tests,errors,uiTestsRun=false,actualScreenCaptureRun=false,audioOnlyTargetsAdded=false},new JsonSerializerOptions{WriteIndented=true}));return new(directory,errors.Count==0);
    }
    static async Task<object> OpusStart(string directory,string tools)
    {
        var settings=new Settings(Path.Combine(directory,"onset.ini"))
        {
            ToolsFolder=tools,AudioCodec="Opus",AudioCompressionTiming="During",SampleRate=24000,Container="mp4"
        };
        using var scope=ToolPaths.Use(settings);
        string mka=Path.Combine(directory,"onset.mka"),mp4=Path.Combine(directory,"onset.mp4"),raw=Path.Combine(directory,"onset.f32");
        await Run(tools,directory,"onset-source","ffmpeg.exe",["-v","error","-f","lavfi","-i",
            "sine=frequency=640:sample_rate=48000:duration=0.004","-af","apad=whole_dur=0.4","-ar","24000","-c:a","libopus",mka]);
        var args=new List<string>{"-nostdin","-n","-f","lavfi","-i","color=size=160x120:rate=20:duration=0.4"};
        await RecordingAudioTrack.AddRecordingInputs(args,[new(mka,SampleRate:48000,Encoded:true)],settings,settings.Container);
        args.AddRange(["-map","0:v:0","-map","1:a:0","-c:v","libx264","-c:a","copy",mp4]);
        await FinalRecordingMux.RunForSave(args);
        await Run(tools,directory,"onset-decode","ffmpeg.exe",["-v","error","-xerror","-i",mp4,"-map","0:a:0",
            "-af","aresample=48000:async=1:first_pts=0","-ac","1","-f","f32le",raw]);
        var samples=MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(raw).AsSpan());
        if(samples.Length<48000/3)throw new IOException("Truncated Opus audio");
        float peak=0;
        foreach(float sample in samples[..192])peak=Math.Max(peak,Math.Abs(sample));
        if(!float.IsFinite(peak)||peak<.05f)throw new IOException("Missing initial Opus signal");
        return new{peak};
    }
    static async Task<object> LateOpus(string directory,string tools)
    {
        var settings=new Settings(Path.Combine(directory,"late.ini"))
        {
            ToolsFolder=tools,AudioCodec="Opus",AudioCompressionTiming="During",SampleRate=24000,Container="mkv"
        };
        using var scope=ToolPaths.Use(settings);
        string source=Path.Combine(directory,"late.mka"),file=Path.Combine(directory,"late.mkv");
        await Run(tools,directory,"late-source","ffmpeg.exe",["-v","error","-f","lavfi","-i",
            "sine=frequency=640:sample_rate=48000:duration=0.3","-ar","24000","-c:a","libopus",source]);
        var mono=AudioChannelLayout.Explicit(1);
        RecordingAudioTrack[] tracks=[new(source,7200,48000,mono,Encoded:true)];
        var args=new List<string>{"-nostdin","-n","-f","lavfi","-i","color=size=160x120:rate=20:duration=0.5"};
        await RecordingAudioTrack.AddRecordingInputs(args,tracks,settings,settings.Container);
        args.AddRange(["-map","0:v:0","-c:v","libx264","-bf","0"]);
        RecordingAudioTrack.MapRecordingPcm(args,tracks,1,settings,settings.Container,mono);
        args.AddRange(["-ar","24000","-c:a","libopus",file]);
        await FinalRecordingMux.RunForSave(args);
        string first=await Run(tools,directory,"late-start","ffprobe.exe",["-v","error","-select_streams","v:0",
            "-read_intervals","%+#1","-show_entries","packet=pts","-of","csv=p=0",file]);
        if(first.Trim()!="0")throw new IOException("Late Opus shifted video PTS: "+first);
        string raw=Path.Combine(directory,"late.f32");
        await Run(tools,directory,"late-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,
            "-map","0:a:0","-ar","48000","-ac","1","-f","f32le",raw]);
        var samples=MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(raw).AsSpan());
        int onset=0;
        while(onset<samples.Length&&Math.Abs(samples[onset])<.05f)onset++;
        if(onset==samples.Length||Math.Abs(onset-7200)>96)throw new IOException("Wrong audio onset: "+onset);
        return new{first=first.Trim(),onset};
    }
    static async Task<object> Record(string directory,string tools,string name,string video,string codec,string timing,string container,bool automatic,bool silent=false,bool toggle=false,int rate=48000,int channels=2,int bitrate=128,bool mixed=false)
    {
        var s=new Settings(Path.Combine(directory,name+".ini")){ToolsFolder=tools,OutputFolder=Path.Combine(directory,name),Codec=video is "VP9" or "H264"?video:"AV1",Av1SoftwareEncoder=video,EncodingMode=automatic?"Automatic":"Direct",DirectEncoder="CPU",Container=container,Mode=silent?"화면만":"화면+소리",CaptureTarget="Rectangle",Area=new(0,0,192,128),Cursor=false,Webcam=false,SystemAudio=!silent,Microphone=mixed,AudioCodec=codec,AudioCompressionTiming=timing,SampleRate=rate,Channels=channels,Bitrate=bitrate,Fps=20,FixedFps=true,Quality=70};
        AudioCaptureSession? captured=null;using var session=new DirectRecordingSession(s,()=>new Pattern(s.Area.Size),(ss,p)=>captured=new AudioCaptureSession(ss,p,mixed?[WaveFormat.CreateIeeeFloatWaveFormat(48000,2),new WaveFormat(44100,16,1)]:[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)],honorInputStates:true));var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,path)=>done.TrySetResult((ok,path));session.Start();using var cancel=new CancellationTokenSource();Task feed=Feed(captured!,cancel.Token,mixed);
        try
        {
            await Task.Delay(400);session.TogglePause();double paused=session.Elapsed.TotalSeconds;await Task.Delay(180);if(Math.Abs(session.Elapsed.TotalSeconds-paused)>.025)throw new IOException("Pause time leaked");session.TogglePause();
            if(toggle){session.SetAudioInput(false,false);await Task.Delay(160);session.SetAudioInput(false,true);}
            await Task.Delay(450);session.Stop();cancel.Cancel();await feed;var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(60));if(!result.Item1)throw new IOException(result.Item2);
            string file=Directory.GetFiles(s.OutputFolder,"*."+container).Single();string json=await Run(tools,directory,name+"-probe","ffprobe.exe",["-v","error","-show_streams","-show_format","-count_frames","-of","json",file]);using var data=JsonDocument.Parse(json);var streams=data.RootElement.GetProperty("streams").EnumerateArray().ToArray();var v=streams.Single(x=>x.GetProperty("codec_type").GetString()=="video");if(v.GetProperty("codec_name").GetString()!=s.Codec.ToLowerInvariant()||int.Parse(v.GetProperty("nb_read_frames").GetString()!)<12)throw new IOException("Wrong video codec/frame count");
            var audio=streams.Where(x=>x.GetProperty("codec_type").GetString()=="audio").ToArray();if(audio.Length!=(silent?0:1)||!silent&&audio[0].GetProperty("codec_name").GetString()!=(codec=="PCM"?"pcm_s16le":codec.ToLowerInvariant()))throw new IOException("Wrong audio codec/count");
            if(!silent&&(audio[0].GetProperty("sample_rate").GetString()!=(codec=="Opus"?"48000":rate.ToString())||audio[0].GetProperty("channels").GetInt32()!=channels))throw new IOException("Wrong audio rate/channels");
            bool copied=System.Text.RegularExpressions.Regex.IsMatch(session.FinalizationLog,@"Stream #1:0 -> #0:1.*\(copy\)");if(timing=="During"&&!silent&&!copied)throw new IOException("Live audio was re-encoded during finalization");
            if(container=="webm"){var bytes=File.ReadAllBytes(file);if(!System.Text.Encoding.ASCII.GetString(bytes.AsSpan(0,Math.Min(bytes.Length,1024))).Contains("webm"))throw new IOException("Not a WebM document");}
            await Run(tools,directory,name+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);await Run(tools,directory,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.35","-i",file,"-frames:v","1","-f","null","-"]);
            double rms=0,duration=0;if(!silent){string raw=Path.Combine(directory,name+".f32");await Run(tools,directory,name+"-audio","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",raw]);var bytes=File.ReadAllBytes(raw);var samples=MemoryMarshal.Cast<byte,float>(bytes.AsSpan());foreach(float sample in samples)rms+=sample*sample;rms=Math.Sqrt(rms/Math.Max(1,samples.Length));duration=samples.Length/48000.0;if(rms<.015||Math.Abs(duration-session.Elapsed.TotalSeconds)>.16)throw new IOException("Audio missing or out of sync: "+duration+" vs "+session.Elapsed.TotalSeconds);}
            return new{file,codec,timing,container,elapsed=session.Elapsed.TotalSeconds,audioDuration=duration,audioRms=rms,sourceAudioCopied=copied};
        }
        finally{cancel.Cancel();await feed;}
    }
    internal static async Task<Result> RunAudioOnlyAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),directory=Path.Combine(Path.GetFullPath(outputRoot),"AUDIO-ONLY-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(directory);var tests=new List<object>();
        async Task Case(string name,Func<Task<object>> action){try{tests.Add(new{name,passed=true,detail=await action()});}catch(Exception error){tests.Add(new{name,passed=false,error=error.ToString()});}}
        foreach(string codec in AudioEncodingOptions.Codecs)foreach(string timing in new[]{"During","After"})await Case(codec+timing,()=>Independent(directory,tools,codec+timing,codec,timing,false));
        foreach(string codec in new[]{"Opus"})foreach(string timing in new[]{"During","After"})await Case("mixed"+codec+timing,()=>Independent(directory,tools,"mixed"+codec+timing,codec,timing,false,mixed:true));
        await Case("Opus24mono",()=>Independent(directory,tools,"Opus24mono","Opus","During",false,rate:24000,channels:1));
        bool passed=tests.All(x=>(bool)x.GetType().GetProperty("passed")!.GetValue(x)!);File.WriteAllText(Path.Combine(directory,"result.json"),JsonSerializer.Serialize(new{passed,tests,uiTestsRun=false,physicalDevicesUsed=false},new JsonSerializerOptions{WriteIndented=true}));return new(directory,passed);
    }
    static async Task<object> Independent(string directory,string tools,string name,string codec,string timing,bool webcam,bool mixed=false,int rate=48000,int channels=2,int bitrate=128,string webcamContainer="mp4")
    {
        var s=new Settings(Path.Combine(directory,name+".ini")){ToolsFolder=tools,OutputFolder=Path.Combine(directory,name),CaptureTarget=webcam?"Webcam":"Audio",Container=webcam?webcamContainer:"webm",Mode="소리만",SystemAudio=true,Microphone=mixed,Webcam=webcam,AudioCodec=codec,AudioCompressionTiming=timing,SampleRate=rate,Channels=channels,Bitrate=bitrate,TextOverlayEnabled=false};AudioCaptureSession? audio=null;
        AudioCaptureSession Audio(Settings ss,string prefix)=>audio=new AudioCaptureSession(ss,prefix,mixed?[WaveFormat.CreateIeeeFloatWaveFormat(48000,2),new WaveFormat(44100,16,1)]:[WaveFormat.CreateIeeeFloatWaveFormat(48000,2)]);
        using IRecordingSession session=webcam?new WebcamOnlySession(s,_=>new Camera(),Audio):new RecordingSession(s,Audio);var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var cancel=new CancellationTokenSource();var feed=Feed(audio!,cancel.Token,mixed);
        try
        {
            await Task.Delay(350);session.TogglePause();double paused=session.Elapsed.TotalSeconds;await Task.Delay(180);if(Math.Abs(paused-session.Elapsed.TotalSeconds)>.025)throw new IOException("Audio-only pause time leaked");session.TogglePause();await Task.Delay(450);session.Stop();cancel.Cancel();await feed;
            var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(45));if(!result.Item1)throw new IOException(result.Item2);string extension=webcam?"."+webcamContainer:AudioEncodingOptions.AudioOnlyExtension(codec);string file=Directory.GetFiles(s.OutputFolder,"*"+extension).Single();
            string json=await Run(tools,directory,name+"-probe","ffprobe.exe",["-v","error","-show_streams","-show_format","-of","json",file]);using var doc=JsonDocument.Parse(json);var streams=doc.RootElement.GetProperty("streams").EnumerateArray().ToArray();var a=streams.Single(x=>x.GetProperty("codec_type").GetString()=="audio");if(a.GetProperty("codec_name").GetString()!=(codec=="PCM"?"pcm_s16le":codec.ToLowerInvariant())||a.GetProperty("channels").GetInt32()!=channels||a.GetProperty("sample_rate").GetString()!=(codec=="Opus"?"48000":rate.ToString()))throw new IOException("Independent target audio mismatch");if(!webcam&&streams.Length!=1)throw new IOException("Unexpected video stream");
            if(extension==".ogg"&&(!File.ReadAllBytes(file).AsSpan(0,4).SequenceEqual("OggS"u8)||doc.RootElement.GetProperty("format").GetProperty("format_name").GetString()!="ogg"))throw new IOException("Not an Ogg container");
            await Run(tools,directory,name+"-decode","ffmpeg.exe",["-v","error","-xerror","-i",file,"-f","null","-"]);await Run(tools,directory,name+"-seek","ffmpeg.exe",["-v","error","-ss","0.3","-i",file,"-t","0.2","-f","null","-"]);
            string raw=Path.Combine(directory,name+".f32");await Run(tools,directory,name+"-signal","ffmpeg.exe",["-v","error","-i",file,"-map","0:a:0","-ac","1","-ar","48000","-f","f32le",raw]);var bytes=File.ReadAllBytes(raw);var samples=MemoryMarshal.Cast<byte,float>(bytes.AsSpan());double rms=0;foreach(float sample in samples)rms+=sample*sample;rms=Math.Sqrt(rms/Math.Max(1,samples.Length));double duration=samples.Length/48000.0;if(rms<.015||Math.Abs(duration-session.Elapsed.TotalSeconds)>.17)throw new IOException("Audio-only signal/timing mismatch");
            bool copied=session is RecordingSession recording&&System.Text.RegularExpressions.Regex.IsMatch(recording.FinalizationLog,@"Stream #0:0 -> #0:0.*\(copy\)");if(!webcam&&timing=="During"&&!copied)throw new IOException("Audio-only live output re-encoded");return new{file,codec,timing,mixed,rate,channels,bitrate,sourceAudioCopied=copied,audioDuration=duration,audioRms=rms};
        }
        finally{cancel.Cancel();await feed;}
    }
    sealed class Camera:IWebcamFrames{int n;public int Width=>64;public int Height=>48;public int Fps=>30;public async Task Read(byte[] pixels,CancellationToken ct){await Task.Delay(30,ct);n++;for(int i=0;i<pixels.Length;i+=4){pixels[i]=(byte)n;pixels[i+1]=160;pixels[i+2]=70;pixels[i+3]=255;}}public void Dispose(){}}
    static async Task Feed(AudioCaptureSession audio,CancellationToken cancellation,bool mixed=false)
    {int n=0,m=0;while(!cancellation.IsCancellationRequested){var samples=new float[960*2];for(int i=0;i<960;i++,n++)samples[i*2]=samples[i*2+1]=(float)(.1*Math.Sin(2*Math.PI*440*n/48000));audio.FeedForTest(0,MemoryMarshal.AsBytes(samples.AsSpan()).ToArray());if(mixed){var pcm=new short[882];for(int i=0;i<pcm.Length;i++,m++)pcm[i]=(short)(3276*Math.Sin(2*Math.PI*880*m/44100));audio.FeedForTest(1,MemoryMarshal.AsBytes(pcm.AsSpan()).ToArray());}await Task.Delay(20);}}
    static Task<string> Run(string tools,string folder,string name,string executable,IEnumerable<string> args)=>HdrAmdValidation.Run(tools,folder,name,executable,args);
    sealed class Pattern(Size size):DirectRecordingSession.IFrameSource{int frame;public int Read(byte[] pixels){frame++;for(int y=0;y<size.Height;y++)for(int x=0;x<size.Width;x++){int i=(y*size.Width+x)*4;pixels[i]=(byte)(x+frame);pixels[i+1]=(byte)(y+frame);pixels[i+2]=(byte)(x^y);pixels[i+3]=255;}Thread.Sleep(3);return 1;}public void MoveTo(Point p){}public void Dispose(){}}
}
