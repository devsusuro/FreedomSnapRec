using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using NAudio.Wave;

namespace FreedomSnapRec;
internal static class LiveAudioTests
{
    static readonly WaveFormat[] Formats={WaveFormat.CreateIeeeFloatWaveFormat(48000,2),new WaveFormat(44100,16,1)};
    static WaveFormat RearStereoTestFormat()
    {
        using var fields=new MemoryStream(40);
        using var writer=new BinaryWriter(fields);
        writer.Write((ushort)0xfffe);writer.Write((ushort)4);writer.Write(48000);writer.Write(48000*16);
        writer.Write((ushort)16);writer.Write((ushort)32);writer.Write((ushort)22);writer.Write((ushort)32);
        writer.Write(0x33u); // FL, FR, BL, BR
        writer.Write(new Guid("00000003-0000-0010-8000-00aa00389b71").ToByteArray());
        var pin=System.Runtime.InteropServices.GCHandle.Alloc(fields.GetBuffer(),System.Runtime.InteropServices.GCHandleType.Pinned);
        try{return WaveFormat.MarshalFromPtr(pin.AddrOfPinnedObject());}
        finally{pin.Free();}
    }
    static byte[] Tone(WaveFormat format,double frequency,int packet)
    {
        int frames=format.SampleRate/100;byte[] data=new byte[frames*format.BlockAlign];
        for(int n=0;n<frames;n++)for(int c=0;c<format.Channels;c++)
        {
            double value=.12*Math.Sin(2*Math.PI*frequency*(packet*frames+n)/format.SampleRate);
            if(format.BitsPerSample==32)BitConverter.TryWriteBytes(data.AsSpan((n*format.Channels+c)*4,4),(float)value);
            else BitConverter.TryWriteBytes(data.AsSpan((n*format.Channels+c)*2,2),(short)(value*32767));
        }
        return data;
    }
    static async Task Feed(AudioCaptureSession audio,int count,CancellationToken ct)
    {
        var time=Stopwatch.StartNew();int n=0;
        while(!ct.IsCancellationRequested)
        {
            for(int i=0;i<count;i++)audio.FeedForTest(i,Tone(Formats[i],i==0?440:880,n));n++;
            double wait=n*10-time.Elapsed.TotalMilliseconds;if(wait>0)try{await Task.Delay(TimeSpan.FromMilliseconds(wait),ct);}catch(OperationCanceledException){break;}
        }
    }
    static async Task<JsonElement[]> Streams(string path)
    {
        var p=await RecordingRecovery.Run(System.IO.Path.Combine(AppContext.BaseDirectory,"tools","ffprobe.exe"),new[]{"-v","error","-show_streams","-show_format","-of","json",path},CancellationToken.None);
        if(p.Code!=0)throw new Exception(p.Error);using var j=JsonDocument.Parse(p.Output);return j.RootElement.GetProperty("streams").EnumerateArray().Select(s=>s.Clone()).ToArray();
    }
    static async Task<float[]> Decode(string path)
    {
        string output=path+".pcm";
        var p=await RecordingSession.RunFfmpeg(new[]{"-v","error","-n","-i",path,"-vn","-ac","1","-ar","48000","-f","f32le",output},20);
        if(p.Code!=0)throw new Exception(p.Log);byte[] data=File.ReadAllBytes(output);File.Delete(output);var values=new float[data.Length/4];Buffer.BlockCopy(data,0,values,0,data.Length);return values;
    }
    static void HasTone(float[] data,double frequency)
    {
        int start=Math.Min(12000,data.Length/5),count=Math.Min(24000,data.Length-start);double x=0,y=0;
        for(int n=0;n<count;n++){x+=data[start+n]*Math.Cos(2*Math.PI*frequency*n/48000);y+=data[start+n]*Math.Sin(2*Math.PI*frequency*n/48000);}
        if(count==0||2*Math.Sqrt(x*x+y*y)/count<.035)throw new Exception("Missing tone: "+frequency);
    }
    static void Pump(Task task,int seconds=90)
    {
        var end=DateTime.UtcNow.AddSeconds(seconds);while(!task.IsCompleted&&DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException("Test timeout");task.GetAwaiter().GetResult();
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action)
        {
            try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});Environment.ExitCode=1;}
            File.WriteAllText(Path.Combine(directory,"live-audio-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        Settings Config(string name)=>new(Path.Combine(directory,name+".ini")){OutputFolder=Path.Combine(directory,name),AudioCompressionTiming="During",SystemAudio=true,Microphone=false,Mode="화면+소리",Container="mp4",Codec="H264",DirectEncoder="CPU",EncodingMode="Direct",Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(160,120)),Fps=30,FixedFps=true};
        Check("INI: new/legacy/invalid defaults During; both choices persist independently",()=>
        {
            string path=Path.Combine(directory,"ini.ini");var s=new Settings(path);if(s.AudioCompressionTiming!="During")throw new Exception("New default");
            foreach(string text in new[]{"[Recorder]\nQuality=83\n","[Recorder]\nAudioCompressionTiming=Invalid\n"}){File.WriteAllText(path,text);if(new Settings(path).AudioCompressionTiming!="During")throw new Exception("Legacy/invalid");}
            foreach(string choice in new[]{"During","After"}){s.AudioCompressionTiming=choice;s.Save();if(new Settings(path).AudioCompressionTiming!=choice)throw new Exception("Round trip");}
        });
        foreach(string language in new[]{"ko-KR","en-US"})Check(language+": UI order, bold spaced storage, help, Apply/Cancel, minimum size",()=>
        {
            L.Load(language);var s=Config("ui-"+language);s.AudioCompressionTiming="After";
            using(var f=new EncoderSettingsForm(s))
            {
                f.Show();Application.DoEvents();if(!f.AudioAfter.Checked||f.AudioDuring.Text!=L.T("audio.timingDuring"))throw new Exception("Controls");
                var page=f.Pages[0];var storage=page.Controls.OfType<Label>().Single(l=>l.Name=="storageHeading");var timing=page.Controls.Cast<Control>().Single(c=>c.Name=="audioTimingRow");
                int audioIndex=page.Controls.GetChildIndex(timing);
                if(!storage.Font.Bold||storage.Margin.Top<f.Font.Height||
                    page.Controls.GetChildIndex(f.HdrPlusTiming)!=audioIndex+1||
                    page.Controls.GetChildIndex(storage)!=audioIndex+2)throw new Exception("Audio, HDR10 metadata and storage order");
                using var help=new HelpService();string text=help.Read("audio_compression","");if(!text.Contains("64")||!text.Contains("AudioCompressionTiming")||!text.Contains("**"))throw new Exception("Help");
                foreach(var size in new[]{new Size(660,550),new Size(570,420)}){f.Size=size;Application.DoEvents();page.ScrollControlIntoView(timing);Application.DoEvents();foreach(var b in new[]{f.AudioAfter,f.AudioDuring})if(!b.Parent!.ClientRectangle.Contains(b.Bounds))throw new Exception("Button clipped");using var image=new Bitmap(f.Width,f.Height);f.DrawToBitmap(image,new Rectangle(Point.Empty,f.Size));image.Save(Path.Combine(directory,language+"-audio-"+size.Width+".png"));}
                f.AudioDuring.Checked=true;f.Close();
            }
            if(s.AudioCompressionTiming!="After"||File.Exists(s.ConfigPath))throw new Exception("Cancel saved");
            using(var f=new EncoderSettingsForm(s)){f.AudioDuring.Checked=true;f.SaveValues();}
            if(s.AudioCompressionTiming!="During"||File.Exists(s.ConfigPath))
                throw new Exception("Apply should change only the in-memory settings");
        });
        L.Load("ko-KR");
        Check("Main window INI save failure preserves the old file and pending audio choice; retry persists it",()=>
        {
            var s=Config("save-audio-timing");
            s.AudioCompressionTiming="After";
            s.Save();
            byte[] before=File.ReadAllBytes(s.ConfigPath);
            using var main=new MainForm(s,preview:true){ShowInTaskbar=false};
            main.Show();Application.DoEvents();
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            typeof(MainForm).GetMethod("OpenAdvancedSettings",flags,null,[typeof(int)],null)!.Invoke(main,[0]);
            var form=(EncoderSettingsForm)typeof(MainForm).GetField("activeEncoderSettings",flags)!.GetValue(main)!;
            form.AudioDuring.Checked=true;
            form.SaveValues();
            var deadline=DateTime.UtcNow.AddSeconds(5);
            while(!main.HasPendingSettings&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}
            var save=(Button)typeof(MainForm).GetField("saveButton",flags)!.GetValue(main)!;
            if(s.AudioCompressionTiming!="During"||!save.Enabled||!main.HasPendingSettings||
                !File.ReadAllBytes(s.ConfigPath).SequenceEqual(before))
                throw new Exception("Settings confirmation should leave an unsaved audio timing choice");
            using(File.Open(s.ConfigPath,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                save.PerformClick();
                if(Directory.EnumerateFiles(Path.GetDirectoryName(s.ConfigPath)!,".snaprec-*.tmp").Any()||!File.ReadAllBytes(s.ConfigPath).SequenceEqual(before)||
                    s.AudioCompressionTiming!="During"||!main.HasPendingSettings)
                    throw new Exception("A failed INI write should preserve the previous file and pending choice");
            }
            save.PerformClick();
            if(new Settings(s.ConfigPath).AudioCompressionTiming!="During"||main.HasPendingSettings||File.Exists(s.ConfigPath+".tmp"))
                throw new Exception("Retry did not persist the audio timing choice and clear the pending change");
            main.Close();
        });
        foreach(var test in new[]{("aac-single","AAC",1), ("aac-mix","AAC",2),("mp3-mix","MP3",2)})Check(test.Item1+": live encode, different device formats/rates, both tones, duration and output format",()=>Pump(Task.Run(async()=>
        {
            var s=Config(test.Item1);s.AudioCodec=test.Item2;Directory.CreateDirectory(s.OutputFolder);
            using var audio=new AudioCaptureSession(s,Path.Combine(s.OutputFolder,"rec.source"),Formats.Take(test.Item3).ToArray());audio.Start();using var ct=new CancellationTokenSource();var feed=Feed(audio,test.Item3,ct.Token);await Task.Delay(1400);ct.Cancel();await feed;await Task.WhenAll(audio.StopAsync(),audio.StopAsync());
            var streams=await Streams(audio.Paths.Single());var a=streams.Single();if(a.GetProperty("codec_name").GetString()!=(s.AudioCodec=="MP3"?"mp3":"aac")||a.GetProperty("sample_rate").GetString()!="44100"||a.GetProperty("channels").GetInt32()!=2)throw new Exception("Format");
            var data=await Decode(audio.Paths.Single());double duration=data.Length/48000.0;if(duration<1.3||duration>1.6)throw new Exception("Duration "+duration);HasTone(data,440);if(test.Item3==2)HasTone(data,880);
            if(Directory.GetFiles(s.OutputFolder,"*.wav").Length!=0)throw new Exception("WAV created in live mode");
        })));
        foreach(string timing in new[]{"During","After"})Check(timing+": quad rear-left stays left when saved as stereo",()=>Pump(Task.Run(async()=>
        {
            var s=Config("quad-"+timing);s.AudioCompressionTiming=timing;s.AudioCodec="AAC";s.SampleRate=48000;
            Directory.CreateDirectory(s.OutputFolder);
            AudioCaptureSession? audio=null;
            using var session=new DirectRecordingSession(s,()=>new VideoSource(),(cfg,prefix)=>audio=new(cfg,prefix,[RearStereoTestFormat()]));
            var done=new TaskCompletionSource<(bool Ok,string Path)>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Completed+=(ok,path)=>done.TrySetResult((ok,path));session.Start();
            var packet=new byte[480*16];
            for(int i=0;i<480;i++)BitConverter.TryWriteBytes(packet.AsSpan(i*16+8),(float)(.3*Math.Sin(2*Math.PI*440*i/48000)));
            for(int i=0;i<65;i++){audio!.FeedForTest(0,packet);await Task.Delay(10);}
            session.Stop();
            var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(25));
            if(!result.Ok)throw new Exception(result.Path);
            string pcm=Path.Combine(s.OutputFolder,"stereo.pcm");
            var decode=await RecordingSession.RunFfmpeg(["-v","error","-xerror","-i",result.Path.Split('\n')[0],
                "-map","0:a:0","-ss","0.15","-t","0.3","-f","f32le",pcm],20);
            if(decode.Code!=0)throw new Exception(decode.Log);
            byte[] bytes=File.ReadAllBytes(pcm);
            var samples=new float[bytes.Length/4];Buffer.BlockCopy(bytes,0,samples,0,bytes.Length);
            if(samples.Length<9600||samples.Where((_,i)=>i%2==0).Max(Math.Abs)<.06||
                samples.Where((_,i)=>i%2==1).Max(Math.Abs)>.005)throw new Exception("Rear-left tone moved to the wrong channel");
        })));
        foreach(var scenario in new[]{"paused","mic-off","resume","surround","deferred","deferred-same","tone"})
        Check("Short live input: "+scenario,()=>Pump(Task.Run(async()=>
        {
            var s=Config("short-"+scenario);
            Directory.CreateDirectory(s.OutputFolder);
            bool deferred=scenario.StartsWith("deferred",StringComparison.Ordinal);
            s.SystemAudio=deferred;s.Microphone=false;
            s.AudioCodec=scenario=="tone"?"PCM":"AAC";
            s.SampleRate=scenario=="deferred-same"?48000:44100;
            s.Channels=scenario=="surround"?6:2;
            var format=WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
            using var audio=new AudioCaptureSession(s,Path.Combine(s.OutputFolder,"rec.source"),
                [format,format],honorInputStates:true);
            audio.Start(waitForVideo:deferred);
            await Task.Delay(180);
            if(!deferred)
            {
                audio.SetPaused(true);
                bool mic=scenario=="mic-off";
                audio.SetInputEnabled(mic,true);
                if(mic)audio.SetInputEnabled(true,false);
                if(scenario is "resume" or "tone")audio.SetPaused(false);
                if(scenario=="tone")audio.FeedForTest(0,Tone(format,1000,0)[..(48*format.BlockAlign)]);
            }
            var stop=audio.StopAsync();
            if(deferred)audio.BeginVideo(); // A late video status must not restart the clock.
            await stop;
            var track=audio.Tracks.Single();
            if(deferred?track.OffsetFrames!=0:track.OffsetFrames<track.SampleRate/10)
                throw new Exception("Unexpected audio offset "+track.OffsetFrames);
            var stream=(await Streams(track.Path)).Single();
            if(stream.GetProperty("channels").GetInt32()!=s.Channels)throw new Exception("Channel count");
            float[] samples=await Decode(track.Path);
            if(samples.Length==0||deferred&&samples.Length>4800)throw new Exception("Decoded samples "+samples.Length);
            if((samples.Max(Math.Abs)>.01)!=(scenario=="tone"))throw new Exception("Unexpected audio content");
        })));
        foreach(int bits in new[]{8,24})Check($"Live PCM silence: {bits}-bit stereo, high rate and partial blocks",()=>Pump(Task.Run(async()=>
        {
            var s=Config("silent-"+bits);
            s.AudioCodec="PCM";s.SampleRate=48000;s.Channels=2;
            Directory.CreateDirectory(s.OutputFolder);
            using var audio=new AudioCaptureSession(s,Path.Combine(s.OutputFolder,"rec.source"),[new WaveFormat(192000,bits,2)]);
            audio.Start();
            await Task.Delay(475);
            await audio.StopAsync();
            var data=await Decode(audio.Paths.Single());
            if(data.Length<19200||data.Any(x=>!float.IsFinite(x)||Math.Abs(x)>.001))
                throw new Exception("Invalid live PCM silence");
        })));
        foreach(bool disconnect in new[]{false,true})Check("Audio only: "+(disconnect?"input failure":"immediate stop"),()=>Pump(Task.Run(async()=>
        {
            var s=Config("audio-source-"+disconnect);
            s.Mode="소리만";s.CaptureTarget="Audio";s.AudioCompressionTiming="After";
            s.AudioCodec="AAC";s.SampleRate=44100;s.Channels=2;
            AudioCaptureSession? audio=null;
            using var session=new RecordingSession(s,(settings,prefix)=>audio=new AudioCaptureSession(settings,prefix,[Formats[0]],true));
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Completed+=(ok,text)=>done.TrySetResult((ok,text));
            session.Start();
            if(disconnect)audio!.FailSourceForTest(0,new IOException("Disconnected"));
            else session.Stop();
            var (ok,text)=await done.Task.WaitAsync(TimeSpan.FromSeconds(20));
            if(ok)
            {
                string path=Directory.GetFiles(s.OutputFolder,"*.m4a").Single();
                if(disconnect||(await Decode(path)).Length==0)throw new Exception("Invalid audio-only success");
            }
            else
            {
                var paths=audio!.TemporaryPaths;
                if(paths.Count==0||paths.Any(p=>!File.Exists(p)||!text.Contains(p))||text.Contains(".source.mp4")||
                    Directory.GetFiles(s.OutputFolder,"*.m4a").Length!=0)throw new Exception(text);
                if(!disconnect&&!session.FinalizationLog.Contains("empty",StringComparison.OrdinalIgnoreCase))
                    throw new Exception(text);
            }
        })));
        Check("Silent loopback and microphone: both pipe inputs progress without any callbacks",()=>Pump(Task.Run(async()=>
        {
            var s=Config("silence");Directory.CreateDirectory(s.OutputFolder);using var audio=new AudioCaptureSession(s,Path.Combine(s.OutputFolder,"rec.source"),Formats);audio.Start();await Task.Delay(1200);await audio.StopAsync();var data=await Decode(audio.Paths.Single());if(data.Length<48000||data.Any(x=>Math.Abs(x)>.001))throw new Exception("Silence length/content");
        })));
        Check("Pause excludes elapsed time and paused packets; MF deferred start discards initialization audio",()=>Pump(Task.Run(async()=>
        {
            var s=Config("pause");Directory.CreateDirectory(s.OutputFolder);using var audio=new AudioCaptureSession(s,Path.Combine(s.OutputFolder,"rec.source"),Formats.Take(1).ToArray());audio.Start(waitForVideo:true);using var ct=new CancellationTokenSource();var feed=Feed(audio,1,ct.Token);await Task.Delay(350);audio.BeginVideo();await Task.Delay(600);audio.SetPaused(true);await Task.Delay(500);audio.SetPaused(false);await Task.Delay(600);ct.Cancel();await feed;await audio.StopAsync();double duration=(await Decode(audio.Paths.Single())).Length/48000.0;if(duration<1.1||duration>1.4)throw new Exception("Paused/deferred time leaked "+duration);
        })));
        Check("64 MB queue bound fails explicitly and asynchronously; unsupported raw formats rejected",()=>Pump(Task.Run(async()=>
        {
            var s=Config("bound");Directory.CreateDirectory(s.OutputFolder);using var live=new LiveAudioEncoder(s,Path.Combine(s.OutputFolder,"rec.source.audio.mka"),Formats);var failed=new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);live.Failed+=e=>failed.TrySetResult(e);
            try{live.Enqueue(0,Array.Empty<byte>(),(int)LiveAudioEncoder.MemoryLimit+1);throw new Exception("No queue bound");}catch(IOException e)when(e.Message.Contains("64")){}
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(2));try{LiveAudioEncoder.RawFormat(new WaveFormat(48000,20,2));throw new Exception("Accepted format");}catch(NotSupportedException){}
        })));
        foreach(string timing in new[]{"After","During"})Check("Direct CPU + mixed audio + pause: "+timing,()=>Pump(Task.Run(async()=>
        {
            var s=Config("direct-"+timing);s.AudioCompressionTiming=timing;s.Microphone=true;AudioCaptureSession? captured=null;
            using var session=new DirectRecordingSession(s,()=>new VideoSource(),(settings,prefix)=>captured=new AudioCaptureSession(settings,prefix,Formats));var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var ct=new CancellationTokenSource();var feed=Feed(captured!,2,ct.Token);await Task.Delay(650);session.TogglePause();await Task.Delay(300);session.TogglePause();await Task.Delay(650);ct.Cancel();await feed;session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.Item1)throw new Exception(result.Item2);string file=Directory.GetFiles(s.OutputFolder,"*.mp4").Single();await VerifyAv(file);var data=await Decode(file);HasTone(data,440);HasTone(data,880);
            if(timing=="During"&&(!session.FinalizationLog.Contains("(copy)")||session.FinalizationLog.Contains("aac (native) -> aac")))throw new Exception("Audio re-encoded after stop");
            if(Directory.GetFiles(s.OutputFolder).Any(f=>f.Contains(".source.")))throw new Exception("Temporary sources not removed");
        })));
        foreach(string codec in new[]{"AAC","MP3"})Check("Audio-only finalization copies live compressed "+codec,()=>Pump(Task.Run(async()=>
        {
            var s=Config("audio-only-"+codec);s.Mode="소리만";s.AudioCodec=codec;s.CaptureTarget="Audio";AudioCaptureSession? captured=null;using var session=new RecordingSession(s,(settings,prefix)=>captured=new AudioCaptureSession(settings,prefix,Formats.Take(1).ToArray()));var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var ct=new CancellationTokenSource();var feed=Feed(captured!,1,ct.Token);await Task.Delay(1100);ct.Cancel();await feed;session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(20));if(!result.Item1)throw new Exception(result.Item2);string file=Directory.GetFiles(s.OutputFolder,codec=="AAC"?"*.m4a":"*.mp3").Single();if((await Streams(file)).Length!=1||!session.FinalizationLog.Contains("(copy)"))throw new Exception("Not audio stream copy");HasTone(await Decode(file),440);
        })));
        foreach(string container in new[]{"mkv","avi"})Check("Live audio copied into "+container+" with direct CPU video",()=>Pump(Task.Run(async()=>
        {
            var s=Config("container-"+container);s.Container=container;AudioCaptureSession? captured=null;
            using var session=new DirectRecordingSession(s,()=>new VideoSource(),(settings,prefix)=>captured=new AudioCaptureSession(settings,prefix,Formats.Take(1).ToArray()));
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var ct=new CancellationTokenSource();var feed=Feed(captured!,1,ct.Token);await Task.Delay(1100);ct.Cancel();await feed;session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(25));if(!result.Item1)throw new Exception(result.Item2);
            string file=Directory.GetFiles(s.OutputFolder,"*."+container).Single(f=>!f.Contains(".source."));if((await Streams(file)).Length!=2)throw new Exception("Missing streams");HasTone(await Decode(file),440);if(!session.FinalizationLog.Contains("(copy)"))throw new Exception("Audio re-encoded");
        })));
        Check("Live audio pipes admit only this Windows account and FFmpeg still connects to both",()=>Pump(Task.Run(async()=>
        {
            var s=Config("pipe-security");Directory.CreateDirectory(s.OutputFolder);string output=Path.Combine(s.OutputFolder,"rec.source.audio.mka");
            using var live=new LiveAudioEncoder(s,output,Formats);
            var pipes=(System.IO.Pipes.NamedPipeServerStream[])typeof(LiveAudioEncoder).GetField("pipes",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(live)!;
            var owner=System.Security.Principal.WindowsIdentity.GetCurrent().Owner!;
            foreach(var pipe in pipes)
            {
                var security=System.IO.Pipes.PipesAclExtensions.GetAccessControl(pipe);
                var rules=security.GetAccessRules(true,false,typeof(System.Security.Principal.SecurityIdentifier));
                if(rules.Count!=1||rules[0]?.IdentityReference.Equals(owner)!=true)
                    throw new Exception("Pipe access: "+security.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access));
            }
            for(int n=0;n<50;n++){for(int i=0;i<Formats.Length;i++){byte[] tone=Tone(Formats[i],i==0?440:880,n);live.Enqueue(i,tone,tone.Length);}await Task.Delay(10);}
            await live.CompleteAsync();HasTone(await Decode(output),440);
        })));
        Check("Failed live encoder automatically stops direct video and retains source files",()=>Pump(Task.Run(async()=>
        {
            var s=Config("encoder-failure");AudioCaptureSession? captured=null;
            using var session=new DirectRecordingSession(s,()=>new VideoSource(),(settings,prefix)=>captured=new AudioCaptureSession(settings,prefix,Formats.Take(1).ToArray()));
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();using var ct=new CancellationTokenSource();var feed=Feed(captured!,1,ct.Token);await Task.Delay(1000);
            var live=(LiveAudioEncoder)typeof(AudioCaptureSession).GetField("live",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(captured)!;
            var process=(Process)typeof(LiveAudioEncoder).GetField("process",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(live)!;
            process.Kill(true);var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(12));ct.Cancel();await feed;
            if(result.Item1||session.Active||!Directory.GetFiles(s.OutputFolder,"*.video.source.mkv").Any(f=>new FileInfo(f).Length>0)||!Directory.GetFiles(s.OutputFolder,"*.source.audio.mka").Any())throw new Exception("No explicit stop/source retention");
        })));
        Check("Real default loopback: live audio capture, silence padding and clean stop",()=>Pump(Task.Run(async()=>
        {
            var s=Config("real-loopback");Directory.CreateDirectory(s.OutputFolder);using var audio=new AudioCaptureSession(s,Path.Combine(s.OutputFolder,"rec.source"));audio.Start();await Task.Delay(1300);await audio.StopAsync();if((await Streams(audio.Paths.Single())).Length!=1||(await Decode(audio.Paths.Single())).Length<48000)throw new Exception("Device capture");
        })));
        Check("Killed live-audio process: active files excluded, written compressed audio recovered, originals unchanged",()=>Pump(Task.Run(async()=>
        {
            string folder=Path.Combine(directory,"crash");Directory.CreateDirectory(folder);var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"FreedomSnapRec.exe")){UseShellExecute=false,CreateNoWindow=true};info.ArgumentList.Add("--live-audio-crash-child");info.ArgumentList.Add(folder);using var child=Process.Start(info)!;
            try
            {
                var limit=Stopwatch.StartNew();while(!File.Exists(Path.Combine(folder,"ready"))&&limit.Elapsed.TotalSeconds<15){if(child.HasExited)throw new Exception("Child exited");await Task.Delay(100);}if(!File.Exists(Path.Combine(folder,"ready")))throw new TimeoutException("Child ready");if(RecordingRecovery.Scan(folder).Count!=0)throw new Exception("Active listed");child.Kill(true);await child.WaitForExitAsync();var candidate=RecordingRecovery.Scan(folder).Single();var hashes=candidate.Files.ToDictionary(f=>f,f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));var result=await RecordingRecovery.Recover(candidate,null,CancellationToken.None);if((await Decode(result.Path)).Length<48000)throw new Exception("Recovery too short");foreach(var pair in hashes)if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(pair.Key)))!=pair.Value)throw new Exception("Original changed");
            }
            finally{if(!child.HasExited){child.Kill(true);await child.WaitForExitAsync();}}
        })));
        L.Load("ko-KR");
    }
    internal static async Task WindowsVideo(Settings s)
    {
        s.EncodingMode="Automatic";s.Hardware=true;AudioCaptureSession? captured=null;
        using var session=new RecordingSession(s,(settings,prefix)=>captured=new AudioCaptureSession(settings,prefix,Formats.Take(1).ToArray()));
        var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));
        session.Start();using var ct=new CancellationTokenSource();var feed=Feed(captured!,1,ct.Token);
        await Task.Delay(1600);ct.Cancel();await feed;session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!result.Item1)throw new Exception(result.Item2);
        string file=Directory.GetFiles(s.OutputFolder,"*.mp4").Single();await VerifyAv(file);HasTone(await Decode(file),440);if(!session.FinalizationLog.Contains("(copy)"))throw new Exception("Missing audio copy");
    }
    static async Task VerifyAv(string file)
    {
        var streams=await Streams(file);var v=streams.Single(x=>x.GetProperty("codec_type").GetString()=="video");var a=streams.Single(x=>x.GetProperty("codec_type").GetString()=="audio");
        double Number(JsonElement x,string name)=>double.Parse(x.GetProperty(name).GetString()!,CultureInfo.InvariantCulture);
        if(Math.Abs(Number(v,"duration")-Number(a,"duration"))>.12||Math.Abs(Number(v,"start_time")-Number(a,"start_time"))>.06)throw new Exception("A/V duration/start skew");
        var decoded=await RecordingSession.RunFfmpeg(new[]{"-v","error","-i",file,"-f","null","-"},20);if(decoded.Code!=0)throw new Exception(decoded.Log);
    }
    internal static void CrashChild(string directory)
    {
        Directory.CreateDirectory(directory);var s=new Settings(Path.Combine(directory,"crash.ini")){OutputFolder=directory,AudioCompressionTiming="During"};using var name=OutputNames.Reserve(directory,"rec_","None",3,".m4a");using var audio=new AudioCaptureSession(s,name.Stem+".source",Formats);audio.Start();using var ct=new CancellationTokenSource();var feed=Feed(audio,2,ct.Token);Thread.Sleep(3000);File.WriteAllText(Path.Combine(directory,"ready"),"ready");Thread.Sleep(30000);
    }
    sealed class VideoSource:DirectRecordingSession.IFrameSource
    {
        readonly Stopwatch clock=Stopwatch.StartNew();long last;byte n;
        public int Read(byte[] p){if(clock.ElapsedMilliseconds-last<30)return 0;last=clock.ElapsedMilliseconds;n++;for(int i=0;i<p.Length;i+=4){p[i]=n;p[i+1]=100;p[i+2]=170;p[i+3]=255;}return 1;}
        public void MoveTo(Point p){}public void Dispose(){}
    }
}
