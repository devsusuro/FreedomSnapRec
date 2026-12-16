using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class AudioToggleTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static readonly WaveFormat[] Formats=[WaveFormat.CreateIeeeFloatWaveFormat(48000,2),new WaveFormat(44100,16,1)];
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static void Set(object o,string name,object? value)=>o.GetType().GetField(name,Flags)!.SetValue(o,value);
    static void Call(object o,string name)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,null);
    static void Pump(Task task){var end=DateTime.UtcNow.AddSeconds(65);while(!task.IsCompleted&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException("Audio test timeout");task.GetAwaiter().GetResult();}
    static async Task Feed(AudioCaptureSession audio,CancellationToken token)
    {
        var time=Stopwatch.StartNew();int packet=0;
        while(!token.IsCancellationRequested)
        {
            for(int i=0;i<2;i++)
            {
                var format=Formats[i];int frames=format.SampleRate/100;var bytes=new byte[frames*format.BlockAlign];
                for(int f=0;f<frames;f++)for(int c=0;c<format.Channels;c++)
                {
                    double value=.12*Math.Sin(2*Math.PI*(i==0?440:880)*(packet*frames+f)/format.SampleRate);
                    if(i==0)BitConverter.TryWriteBytes(bytes.AsSpan((f*format.Channels+c)*4,4),(float)value);
                    else BitConverter.TryWriteBytes(bytes.AsSpan(f*2,2),(short)(value*32767));
                }
                audio.FeedForTest(i,bytes);
            }
            packet++;double delay=packet*10-time.Elapsed.TotalMilliseconds;
            if(delay>0)try{await Task.Delay(TimeSpan.FromMilliseconds(delay),token);}catch(OperationCanceledException){break;}
        }
    }
    static async Task Pattern(Action<bool,bool> toggle,Action pause)
    {
        await Task.Delay(600);toggle(false,true);
        await Task.Delay(600);toggle(false,false);toggle(true,true);
        await Task.Delay(600);toggle(false,true);
        await Task.Delay(600);pause();toggle(false,false);toggle(true,false);await Task.Delay(300);pause();
        await Task.Delay(600);
    }
    static Task<float[]> Decode(IReadOnlyList<string> paths,string output)=>
        Decode(paths.Select(path=>new RecordingAudioTrack(path)).ToArray(),output,alignMuxedAudio:paths.Count==1&&Path.GetExtension(paths[0])==".mp4");
    static async Task<float[]> Decode(IReadOnlyList<RecordingAudioTrack> tracks,string output,bool alignMuxedAudio=false)
    {
        var args=new List<string>{"-hide_banner","-v","error","-n"};
        RecordingAudioTrack.AddInputs(args,tracks);
        RecordingAudioTrack.MapPcm(args,tracks,first:0);
        if(alignMuxedAudio)args.AddRange(["-af","aresample=48000:async=1:first_pts=0"]);
        args.AddRange(["-vn","-ac","1","-ar","48000","-f","f32le",output]);var result=await RecordingSession.RunFfmpeg(args,20);if(result.Code!=0)throw new Exception(result.Log);
        byte[] bytes=File.ReadAllBytes(output);var values=new float[bytes.Length/4];Buffer.BlockCopy(bytes,0,values,0,bytes.Length);return values;
    }
    static void Verify(float[] data)
    {
        double duration=data.Length/48000.0;if(duration<2.85||duration>3.3)throw new Exception("Pause/time changed: "+duration);
        for(int phase=0;phase<5;phase++)
        {
            int start=(int)((phase*.6+.2)*48000),count=9600;
            double Amplitude(int hz){double a=0,b=0;for(int n=0;n<count;n++){a+=data[start+n]*Math.Cos(2*Math.PI*hz*n/48000);b+=data[start+n]*Math.Sin(2*Math.PI*hz*n/48000);}return 2*Math.Sqrt(a*a+b*b)/count;}
            bool system=phase is 1 or 3,mic=phase is 2 or 3;double sys=Amplitude(440),m=Amplitude(880);
            if((system?sys<.05:sys>.007)||(mic?m<.05:m>.007))throw new Exception($"Phase {phase}: system {sys}, mic {m}");
        }
    }
    static async Task<JsonElement[]> Streams(string path)
    {
        var result=await RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_streams","-of","json",path],CancellationToken.None);if(result.Code!=0)throw new Exception(result.Error);
        using var doc=JsonDocument.Parse(result.Output);return doc.RootElement.GetProperty("streams").EnumerateArray().Select(s=>s.Clone()).ToArray();
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"audio-toggle-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){OutputFolder=Path.Combine(directory,name),Mode="화면만",SystemAudio=false,Microphone=false,AudioCompressionTiming="During",AudioCodec="AAC",Container="mp4",Codec="H264",EncodingMode="Direct",DirectEncoder="CPU",Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location+new Size(20,20),new Size(160,120)),Fps=30,FixedFps=true,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",KeyframeInterval=0};
        Check("Never enabled input does not create or expose a WAV",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("never-enabled");settings.AudioCompressionTiming="After";Directory.CreateDirectory(settings.OutputFolder);
            using var audio=new AudioCaptureSession(settings,Path.Combine(settings.OutputFolder,"rec"),Formats,honorInputStates:true);
            audio.Start();
            audio.FeedForTest(0,new byte[960*8]);audio.FeedForTest(1,new byte[882*2]);
            await Task.Delay(250);await audio.StopAsync();
            if(audio.HasRecordedInput||audio.Paths.Count!=0||Directory.GetFiles(settings.OutputFolder,"*.wav").Length!=0)
                throw new Exception("An unused input wrote a WAV");
        })));
        Check("Unsigned PCM8 mute is midpoint silence / original input not mutated",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("pcm8");await X265Availability.ForRecording(settings);settings.AudioCompressionTiming="After";Directory.CreateDirectory(settings.OutputFolder);
            using var audio=new AudioCaptureSession(settings,Path.Combine(settings.OutputFolder,"rec"),[new WaveFormat(48000,8,1)],honorInputStates:true);
            audio.Start();audio.SetInputEnabled(false,true);audio.SetInputEnabled(false,false);
            await Task.Delay(5);
            long capturedAt=(long)(Stopwatch.GetTimestamp()*(double)TimeSpan.TicksPerSecond/Stopwatch.Frequency);
            await Task.Delay(20);
            var input=Enumerable.Repeat((byte)255,480).ToArray();audio.FeedForTest(0,input,capturedAt);await audio.StopAsync();
            using var wave=new WaveFileReader(audio.Paths.Single());byte[] bytes=new byte[480];
            if(wave.Read(bytes,0,480)!=480||bytes.Any(b=>b!=128)||input.Any(b=>b!=255)||!audio.HasRecordedInput)throw new Exception("Mute PCM8");
        })));
        foreach(bool mic in new[]{false,true})
            Check("After compression: first enable during pause, stop without resuming / "+(mic?"mic":"system"),()=>Pump(Task.Run(async()=>
            {
                var settings=Config(mic?"late-stop-mic":"late-stop-system");
                settings.AudioCompressionTiming="After";
                settings.SampleRate=mic?48000:44100;
                Directory.CreateDirectory(settings.OutputFolder);
                await X265Availability.ForRecording(settings);
                using var audio=new AudioCaptureSession(settings,Path.Combine(settings.OutputFolder,"rec"),Formats,honorInputStates:true);
                audio.Start();
                await Task.Delay(150);
                audio.SetPaused(true);
                audio.SetInputEnabled(mic,true);
                if(mic)audio.SetInputEnabled(true,false);
                await audio.StopAsync();
                var track=audio.Tracks.Single();
                int rate=Formats[mic?1:0].SampleRate;
                if(track.SampleRate!=rate||track.OffsetFrames<=0||Math.Abs(track.OffsetFrames-audio.ElapsedSeconds*rate)>1.01)
                    throw new Exception("Late input offset moved");
                using(var wav=new WaveFileReader(track.Path))
                    if(wav.SampleCount!=(rate+199L)/200)throw new Exception("Unexpected resampling tail length");

                var args=new List<string>{"-hide_banner","-nostdin","-n","-abort_on","empty_output_stream"};
                RecordingAudioTrack.AddInputs(args,audio.Tracks);
                RecordingAudioTrack.MapPcm(args,audio.Tracks,0,output:audio.OutputLayout,sampleRate:settings.SampleRate);
                args.AddRange(AudioEncodingOptions.Build(settings,audio.OutputLayout));
                string output=Path.Combine(settings.OutputFolder,"late.m4a");
                args.Add(output);
                await FinalRecordingMux.RunForSave(args);
                double seconds=(await Decode([output],Path.Combine(settings.OutputFolder,"late.pcm"))).Length/48000.0;
                if(seconds<audio.ElapsedSeconds-.01||seconds>audio.ElapsedSeconds+.04)
                    throw new Exception("Late audio duration: "+seconds);
            })));
        Check("A late input cannot overwrite a file occupying its WAV path",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("late-collision");await X265Availability.ForRecording(settings);settings.AudioCompressionTiming="After";Directory.CreateDirectory(settings.OutputFolder);
            string prefix=Path.Combine(settings.OutputFolder,"rec");
            using var audio=new AudioCaptureSession(settings,prefix,Formats,honorInputStates:true);
            audio.Start();
            string collision=prefix+".mic.wav";
            File.WriteAllText(collision,"keep");
            try{audio.SetInputEnabled(true,true);throw new Exception("Late input reused an existing path");}
            catch(IOException){}
            await audio.StopAsync();
            if(audio.HasRecordedInput||audio.Paths.Count!=0||File.ReadAllText(collision)!="keep")throw new Exception("Collision changed the source");
        })));
        foreach(string mode in new[]{"system","mic","late-mic"})
            Check("After compression WAVs and final timeline: "+mode,()=>Pump(Task.Run(async()=>
            {
                bool late=mode=="late-mic";
                var settings=Config("lazy-"+mode);
                settings.Mode="소리만";settings.CaptureTarget="Audio";settings.AudioCompressionTiming="After";settings.AudioCodec="PCM";
                settings.SystemAudio=mode!="mic";settings.Microphone=mode=="mic";settings.SampleRate=48000;settings.Channels=1;
                Directory.CreateDirectory(settings.OutputFolder);
                WaveFormat format=new WaveFormat(48000,16,1);
                AudioCaptureSession? audio=null;
                using var session=new RecordingSession(settings,(s,p)=>audio=new AudioCaptureSession(s,p,[format,format],honorInputStates:true));
                var complete=new TaskCompletionSource<(bool Ok,string Text)>(TaskCreationOptions.RunContinuationsAsynchronously);
                session.Completed+=(ok,text)=>complete.TrySetResult((ok,text));
                session.Start();
                string expected=mode=="mic"?".mic.wav":".system.wav";
                if(audio!.Paths.Count!=1||!audio.Paths[0].EndsWith(expected)||Directory.GetFiles(settings.OutputFolder,"*.wav").Length!=1)
                    throw new Exception("Unused input wrote a WAV");
                await Task.Delay(late?450:120);
                if(late)
                {
                    session.SetAudioInput(true,true);
                    if(audio.Paths.Count!=2||Directory.GetFiles(settings.OutputFolder,"*.wav").Length!=2)
                        throw new Exception("Late input did not open a WAV");
                }
                long tick=(long)(Stopwatch.GetTimestamp()*(double)TimeSpan.TicksPerSecond/Stopwatch.Frequency);
                double markerTime=audio.ElapsedSeconds;
                byte[] tone=new byte[2400*2];
                for(int i=0;i<2400;i++)BitConverter.TryWriteBytes(tone.AsSpan(i*2),(short)12000);
                await Task.Delay(85);
                audio.FeedForTest(mode=="system"?0:1,tone,tick);
                session.Stop();
                var result=await complete.Task.WaitAsync(TimeSpan.FromSeconds(20));
                if(!result.Ok)throw new Exception(result.Text);
                string file=Directory.GetFiles(settings.OutputFolder,"*.wav").Single();
                using var tools=ToolPaths.Use(settings);
                var samples=await Decode([file],Path.Combine(settings.OutputFolder,"decode.pcm"));
                int first=Array.FindIndex(samples,value=>value>.25f);
                if(first<0||Math.Abs(first/48000.0-markerTime)>.02||samples.Take(first).Any(value=>Math.Abs(value)>.001f))
                    throw new Exception($"First samples at {first/48000.0:F4}s, expected {markerTime:F4}s");
                if(session.FinalizationLog.Contains("amix",StringComparison.Ordinal)!=late)
                    throw new Exception("Final mixer did not use exactly the inputs that were enabled");
            })));
        Check("Video lead trimming preserves the late input sample position",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("late-trim");Directory.CreateDirectory(settings.OutputFolder);
            string source=Path.Combine(settings.OutputFolder,"late.wav");
            var pcm=new byte[9600];
            for(int i=2400;i<4800;i++)BitConverter.TryWriteBytes(pcm.AsSpan(i*2),(short)12000);
            using(var writer=new RecordingWaveWriter(source,new WaveFormat(48000,16,1),48000))writer.Write(pcm,0,pcm.Length);
            RecordingAudioTrack[] tracks=[new(source,48000,48000)];
            using var tools=ToolPaths.Use(settings);
            foreach(var (trim,expected) in new[]{(.25,38400),(1.025,1200)})
            {
                string decoded=Path.Combine(settings.OutputFolder,expected+".f32");
                var args=new List<string>{"-v","error","-n"};
                RecordingAudioTrack.AddInputs(args,tracks,trim);
                RecordingAudioTrack.MapPcm(args,tracks,first:0,trimSeconds:trim);
                args.AddRange(["-f","f32le",decoded]);
                var conversion=await RecordingSession.RunFfmpeg(args,10);
                if(conversion.Code!=0)throw new Exception(conversion.Log);
                var samples=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(decoded)).ToArray();
                int first=Array.FindIndex(samples,x=>x>.25f);
                if(Math.Abs(first-expected)>1)throw new Exception($"Trim gave sample {first}, expected {expected}");
            }
        })));
        foreach(string timing in new[]{"After","During"})
            Check(timing+": delayed audio crossing pause retains only the earlier half",()=>Pump(Task.Run(async()=>
            {
                var settings=Config("paused-packet-"+timing);
                settings.AudioCompressionTiming=timing;settings.AudioCodec="PCM";settings.SampleRate=48000;settings.Channels=1;
                Directory.CreateDirectory(settings.OutputFolder);
                using var audio=new AudioCaptureSession(settings,Path.Combine(settings.OutputFolder,"rec"),[new WaveFormat(48000,16,1)]);
                audio.Start();await Field<System.Threading.Timer>(audio,"silenceTimer").DisposeAsync();
                var clock=Field<Stopwatch>(audio,"clock");clock.Stop();
                typeof(Stopwatch).GetField("_elapsed",Flags)!.SetValue(clock,Stopwatch.Frequency*300/1000);
                long start=Field<long>(audio,"segmentStart");
                audio.SetPaused(true);
                var packet=new byte[960*2];
                for(int i=0;i<960;i++)BitConverter.TryWriteBytes(packet.AsSpan(i*2),(short)(i<480?12000:-20000));
                audio.FeedForTest(0,packet,start+TimeSpan.TicksPerMillisecond*290);
                await audio.StopAsync();
                var samples=await Decode(audio.Tracks,Path.Combine(settings.OutputFolder,"decode.pcm"));
                if(samples.Length!=14400||samples.Take(13920).Any(x=>Math.Abs(x)>.001f)||samples.Skip(13920).Any(x=>x<.35f))
                    throw new Exception("The pause boundary altered the pre-pause samples or recorded paused audio");
            })));
        foreach(var (timing,codec) in new[]{("During","AAC"),("During","MP3"),("After","AAC")})Check(timing+" / "+codec+": initially OFF, separate and combined tones, both OFF, pause and timeline",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("standalone-"+timing+codec);settings.AudioCompressionTiming=timing;settings.AudioCodec=codec;Directory.CreateDirectory(settings.OutputFolder);
            using var audio=new AudioCaptureSession(settings,Path.Combine(settings.OutputFolder,"rec"),Formats,honorInputStates:true);audio.Start();using var token=new CancellationTokenSource();var feed=Feed(audio,token.Token);bool paused=false;
            await Pattern(audio.SetInputEnabled,()=>{paused=!paused;audio.SetPaused(paused);});token.Cancel();await feed;await audio.StopAsync();if(!audio.HasRecordedInput)throw new Exception("History lost");Verify(await Decode(audio.Tracks,Path.Combine(settings.OutputFolder,"decode.pcm")));
        })));
        foreach(string timing in new[]{"During","After"})Check("Direct CPU MP4 / "+timing+": audio can be added after video-only start, toggled and muxed",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("direct-"+timing);settings.AudioCompressionTiming=timing;Directory.CreateDirectory(settings.OutputFolder);AudioCaptureSession? audio=null;
            using var session=new DirectRecordingSession(settings,()=>new Frames(),(s,p)=>audio=new AudioCaptureSession(s,p,Formats,honorInputStates:true));var complete=new TaskCompletionSource<(bool ok,string text)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>complete.TrySetResult((ok,text));
            session.Start();if(!session.CanSetAudioInput(false)||!session.CanSetAudioInput(true))throw new Exception("Prepared input unavailable");using var token=new CancellationTokenSource();var feed=Feed(audio!,token.Token);
            await Pattern(session.SetAudioInput,session.TogglePause);session.Stop();token.Cancel();await feed;var finished=await complete.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!finished.ok)throw new Exception(finished.text);
            string output=Directory.GetFiles(settings.OutputFolder,"*.mp4").Single();var streams=await Streams(output);if(streams.Count(s=>s.GetProperty("codec_type").GetString()=="video")!=1||streams.Count(s=>s.GetProperty("codec_type").GetString()=="audio")!=1)throw new Exception("Mux streams");Verify(await Decode([output],Path.Combine(settings.OutputFolder,"decode.pcm")));if(session.CanSetAudioInput(false))throw new Exception("Stopped control enabled");
        })));
        foreach(var (timing,codec) in new[]{("During","AAC"),("After","MP3")})Check("Shared Windows/audio-only session / "+timing+codec+": source switching and final audio",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("audio-only-"+timing);settings.Mode="소리만";settings.SystemAudio=true;settings.AudioCompressionTiming=timing;settings.AudioCodec=codec;Directory.CreateDirectory(settings.OutputFolder);AudioCaptureSession? audio=null;
            using var session=new RecordingSession(settings,(s,p)=>audio=new AudioCaptureSession(s,p,Formats,honorInputStates:true));var complete=new TaskCompletionSource<(bool ok,string text)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>complete.TrySetResult((ok,text));session.Start();session.SetAudioInput(false,false);
            using var token=new CancellationTokenSource();var feed=Feed(audio!,token.Token);await Pattern(session.SetAudioInput,session.TogglePause);session.Stop();token.Cancel();await feed;var finished=await complete.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!finished.ok)throw new Exception(finished.text);
            string output=Directory.GetFiles(settings.OutputFolder,codec=="MP3"?"*.mp3":"*.m4a").Single();Verify(await Decode([output],Path.Combine(settings.OutputFolder,"decode.pcm")));
        })));
        Check("Never ON remains video-only / no available input / enabled missing device fails explicitly",()=>Pump(Task.Run(async()=>
        {
            var settings=Config("never-on");Directory.CreateDirectory(settings.OutputFolder);
            var invalid=Config("invalid-audio");invalid.AudioCodec="MP3";invalid.SampleRate=22050;invalid.Bitrate=192;bool formatRejected=false,opened=false;
            using(var badSession=new DirectRecordingSession(invalid,()=>{opened=true;return new Frames();})){try{badSession.Start();}catch(InvalidOperationException){formatRejected=true;}}
            if(!formatRejected||opened)throw new Exception("Invalid prepared audio format was not rejected before capture");

            using(var unavailable=new AudioCaptureSession(new Settings(settings.ConfigPath){Mode="화면만",SystemAudio=false,Microphone=false,OutputDevice="not-a-device",InputDevice="not-a-device"},Path.Combine(settings.OutputFolder,"unavailable")))
            {if(unavailable.CanSetInput(false)||unavailable.CanSetInput(true))throw new Exception("Missing optional input");}
            bool rejected=false;try{using var bad=new AudioCaptureSession(new Settings(settings.ConfigPath){Mode="화면+소리",SystemAudio=true,OutputDevice="not-a-device"},Path.Combine(settings.OutputFolder,"required"));}catch{rejected=true;}if(!rejected)throw new Exception("Required input silently ignored");
            using var session=new DirectRecordingSession(settings,()=>new Frames(),(s,p)=>new AudioCaptureSession(s,p,Formats,honorInputStates:true));var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult(ok);session.Start();await Task.Delay(700);session.Stop();if(!await done.Task.WaitAsync(TimeSpan.FromSeconds(30)))throw new Exception("Never-on recording failed");var streams=await Streams(Directory.GetFiles(settings.OutputFolder,"*.mp4").Single());if(streams.Any(s=>s.GetProperty("codec_type").GetString()=="audio"))throw new Exception("Unrequested silent track");
        })));
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": recording buttons / local and global F9 F10 / unavailable and saving guards / rollback / no target shortcut help",()=>
        {
            var settings=Config("ui-"+code);settings.Language=code;using var main=new MainForm(settings,preview:true);main.Show();Application.DoEvents();var fake=new AudioSession();Set(main,"session",fake);Call(main,"UpdateRecordingVisual");var inputs=Field<Dictionary<string,Control>>(main,"inputs");
            if(!inputs["SystemAudio"].Enabled||!inputs["Microphone"].Enabled||inputs["Cursor"].Enabled||inputs["Webcam"].Enabled)throw new Exception("Recording control states");main.HandleFunctionKey(Keys.F9);main.HandleFunctionKey(Keys.F10);if(!fake.System||!fake.Mic)throw new Exception("Local keys");
            foreach(int id in new[]{13,14}){var message=Message.Create(main.Handle,0x312,(IntPtr)id,IntPtr.Zero);typeof(MainForm).GetMethod("WndProc",Flags)!.Invoke(main,new object[]{message});}if(fake.System||fake.Mic)throw new Exception("Global keys");
            fake.FailNext=true;((CheckBox)inputs["SystemAudio"]).Checked=true;if(((CheckBox)inputs["SystemAudio"]).Checked||fake.System)throw new Exception("Failed toggle rollback");
            fake.MicAvailable=false;Call(main,"UpdateRecordingVisual");main.HandleFunctionKey(Keys.F10);if(inputs["Microphone"].Enabled||fake.Mic)throw new Exception("Unavailable guard");fake.Finalizing=true;fake.Active=false;Call(main,"UpdateRecordingVisual");if(inputs["SystemAudio"].Enabled||inputs["Microphone"].Enabled)throw new Exception("Saving guard");
            using(var image=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size));image.Save(Path.Combine(directory,code+"-audio-controls.png"));}
            Set(main,"session",null);Call(main,"UpdateRecordingVisual");using(var dialog=main.CreateTargetShortcutDialog()){if(dialog.Controls.OfType<FlowLayoutPanel>().SelectMany(p=>p.Controls.OfType<Button>()).Any(b=>b.Text=="?"))throw new Exception("Target shortcut help remains");}
            main.Close();
        });
    }
    sealed class Frames:DirectRecordingSession.IFrameSource
    {
        int count;public int Read(byte[] pixels){Array.Fill(pixels,(byte)(count++%240));return 1;}public void MoveTo(Point p){}public void Dispose(){}
    }
    sealed class AudioSession:IRecordingSession,IAudioInputControl
    {
        public bool Active{get;set;}=true;public bool Paused=>false;public bool Finalizing{get;set;}public int Frames=>1;public TimeSpan Elapsed=>TimeSpan.FromSeconds(1);
        public bool System,Mic,MicAvailable=true,FailNext;
        public bool CanSetAudioInput(bool microphone)=>Active&&!Finalizing&&(!microphone||MicAvailable);
        public void SetAudioInput(bool microphone,bool enabled){if(FailNext){FailNext=false;throw new IOException("test start failure");}if(!CanSetAudioInput(microphone))throw new InvalidOperationException();if(microphone)Mic=enabled;else System=enabled;}
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed{add{}remove{}}
        public void Start(){}public void Stop(){}public void TogglePause(){}public void MoveArea(Rectangle r){}public void Dispose(){}
    }
}
