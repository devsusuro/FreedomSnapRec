using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class RecoveryTests
{
    static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    static async Task Ff(params string[] args){var p=await RecordingRecovery.Run(RecordingSession.Ffmpeg,new[]{"-hide_banner","-nostdin","-v","error","-y"}.Concat(args),CancellationToken.None);if(p.Code!=0)throw new Exception(p.Error);}
    static async Task<JsonElement[]> Streams(string file){var p=await RecordingRecovery.Run(Path.Combine(AppContext.BaseDirectory,"tools/ffprobe.exe"),new[]{"-v","error","-show_streams","-of","json",file},CancellationToken.None);if(p.Code!=0)throw new Exception(p.Error);using var j=JsonDocument.Parse(p.Output);return j.RootElement.GetProperty("streams").EnumerateArray().Select(x=>x.Clone()).ToArray();}
    static async Task<string[]> Frames(string file){var p=await RecordingRecovery.Run(RecordingSession.Ffmpeg,new[]{"-v","error","-i",file,"-map","0:v:0","-an","-fps_mode","passthrough","-enc_time_base","1:90000","-f","framemd5","-"},CancellationToken.None);if(p.Code!=0||p.Error.Contains("Error submitting"))throw new Exception(p.Error);return p.Output.Split('\n').Where(x=>x.Length>0&&!x.StartsWith('#')).Select(x=>x.Split(',').Last().Trim()).ToArray();}
    static void BreakWave(string path){using var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite);using var r=new BinaryReader(f,Encoding.ASCII,true);using var w=new BinaryWriter(f,Encoding.ASCII,true);f.Position=4;w.Write(0u);f.Position=12;while(f.Position+8<=f.Length){string id=Encoding.ASCII.GetString(r.ReadBytes(4));uint n=r.ReadUInt32();if(id=="data"){f.Position-=4;w.Write(0u);return;}f.Position+=n+(n&1);}throw new Exception("No data chunk");}
    sealed class Progress(Action<string> action):IProgress<string>{public void Report(string value)=>action(value);}
    internal static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);L.Load("ko-KR");var results=new List<object>();
        async Task Check(string name,Func<Task> action){try{await action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"recovery-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        string Folder(string name){var path=Path.Combine(directory,name);Directory.CreateDirectory(path);return path;}
        async Task<string> Video(string folder,string ext="mkv"){string p=Path.Combine(folder,"rec"+(ext=="mkv"?".video.source.mkv":".source.mp4"));await Ff("-f","lavfi","-i","testsrc2=size=160x120:rate=30:duration=1.6","-c:v","libopenh264","-b:v","700000","-g","15","-an",p);return p;}
        async Task<string> Wave(string folder,string type="system",bool broken=true){string p=Path.Combine(folder,"rec.source."+type+".wav");await Ff("-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=1.6","-ac","2","-c:a",type=="mic"?"pcm_s16le":"pcm_f32le",p);if(broken)BreakWave(p);return p;}
        async Task RecoverAndVerify(string folder,bool video,bool audio,string? destination=null)
        {
            var candidates=RecordingRecovery.Scan(folder);if(candidates.Count!=1)throw new Exception("Grouping");var original=candidates[0].Files.ToDictionary(x=>x,Hash);string[] expected=video?await Frames(candidates[0].Files.First(x=>!x.EndsWith(".wav"))):Array.Empty<string>();
            var stages=new List<string>();
            var result=await RecordingRecovery.Recover(candidates[0],new Progress(stages.Add),CancellationToken.None,destinationFolder:destination);if(!File.Exists(result.Path))throw new Exception("Missing output");
            if(stages.Contains(L.T("recovery.verifyingVideo"))!=video)throw new Exception("Wrong full-video decode notice");
            if(destination!=null && (Path.GetDirectoryName(result.Path)!=destination || Directory.GetFiles(destination).Length!=1 || Directory.GetFiles(folder).Length!=original.Count))throw new Exception("Unexpected recovery file location");
            if(result.VideoStatus!=(video?RecoveryVideoStatus.Verified:RecoveryVideoStatus.NotApplicable))throw new Exception("Unexpected video verification status");
            var streams=await Streams(result.Path);if(streams.Any(x=>x.GetProperty("codec_type").GetString()=="video")!=video||streams.Any(x=>x.GetProperty("codec_type").GetString()=="audio")!=audio)throw new Exception("Wrong streams");
            if(video&&!Enumerable.SequenceEqual(expected,await Frames(result.Path)))throw new Exception("Re-encoded or lost frames");foreach(var p in original)if(Hash(p.Key)!=p.Value)throw new Exception("Source modified");
            if(Directory.GetFiles(folder).Any(x=>x.EndsWith(".partial")||x.Contains(".repair-")||x.EndsWith(".rrlock")))throw new Exception("Temporary resources leaked");
        }
        await Check("MKV and unfinished WAV from a separate source folder recover into the selected destination",async()=>
        {
            var source=Directory.CreateTempSubdirectory("SnapRec-RecoveryTest-");
            try
            {
                await Video(source.FullName);await Wave(source.FullName);
                await RecoverAndVerify(source.FullName,true,true,Folder("recovered elsewhere"));
            }
            finally{source.Delete(true);}
        });
        await Check("Readable MP4 + WAV recovers to MKV with original video frames",async()=>{string f=Folder("mp4-audio");await Video(f,"mp4");await Wave(f);await RecoverAndVerify(f,true,true);});
        await Check("Audio beyond the last picture is recovered and the picture holds to its end",async()=>
        {
            string f=Folder("audio-tail");
            string video=await Video(f);
            string audio=Path.Combine(f,"rec.source.audio.mka");
            await Ff("-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=3.5","-c:a","aac",audio);
            string videoHash=Hash(video),audioHash=Hash(audio);
            var result=await RecordingRecovery.Recover(RecordingRecovery.Scan(f).Single(),null,CancellationToken.None);
            if(result.VideoStatus!=RecoveryVideoStatus.Verified||Hash(video)!=videoHash||Hash(audio)!=audioHash||
                !Enumerable.SequenceEqual(await Frames(video),await Frames(result.Path)))throw new Exception("Recovery lost video or modified a source");
            string marker=Path.Combine(f,"tail.pcm");
            await Ff("-ss","3","-i",result.Path,"-t","0.2","-map","0:a:0","-c:a","pcm_s16le","-f","s16le",marker);
            byte[] samples=File.ReadAllBytes(marker);
            if(samples.Length!=19200||!samples.Any(value=>value!=0))throw new Exception("Audio tail missing");
            var stream=(await Streams(result.Path)).Single(s=>s.GetProperty("codec_type").GetString()=="video");
            string? duration=stream.GetProperty("tags").GetProperty("DURATION").GetString();
            if(duration is not null&&duration.IndexOf('.') is int point&&point>=0&&duration.Length>point+8)duration=duration[..(point+8)];
            if(!TimeSpan.TryParse(duration,System.Globalization.CultureInfo.InvariantCulture,out var hold)||
                hold.TotalSeconds<3.49)throw new Exception("Final picture does not cover the recovered audio");
        });
        await Check("Final save distinguishes error headers from warnings, titles and progress",()=>
        {
            string[] bad=["[error] File ended prematurely","frame=18\r[matroska @ 000001abc] [error] short read",
                "[in#0 @ 0xAB] [decoder @ f1] [fatal] invalid packet","[info] start\r\n[panic] stop"];
            string[] good=["","[warning] Guessed channel layout: stereo","[info] title : [error] example",
                "[mp4 @ 0xabc] [warning] [fatal] is part of a file name","frame=11\r[info] muxed"];
            if(!bad.All(FinalRecordingMux.ReportedFailure)||good.Any(FinalRecordingMux.ReportedFailure)||
                !FinalRecordingMux.FailedErrorOnly(0,"short read")||FinalRecordingMux.FailedErrorOnly(0,"\r\n")||
                !FinalRecordingMux.FailedErrorOnly(1,""))throw new Exception("FFmpeg severity or status");
            return Task.CompletedTask;
        });
        await Check("A truncated recording cannot pass normal remuxing but its source remains recoverable",async()=>
        {
            string folder=Folder("normal-save-cut"),video=await Video(folder);
            using(var file=File.OpenWrite(video))file.SetLength(file.Length*3/5);
            string hash=Hash(video),target=Path.Combine(folder,"staged.mp4");
            bool failed=false;
            try{await FinalRecordingMux.RunForSave(["-hide_banner","-nostdin","-n","-i",video,"-map","0:v:0","-c:v","copy",target],_=>{});}
            catch(IOException){failed=true;}
            if(!failed||!File.Exists(video)||Hash(video)!=hash||RecordingRecovery.Scan(folder).Count!=1)
                throw new Exception("Truncated input accepted or original unavailable");
        });
        await Check("Final video guard rejects an audio-only MP4 and accepts an MP4 with video",async()=>
        {
            string f=Folder("require-final-video"),audio=Path.Combine(f,"no-video.mp4");
            await Ff("-f","lavfi","-i","sine=frequency=440:duration=0.3","-c:a","aac",audio);
            try{await FinalRecordingMux.RequireVideo(audio);throw new Exception("Audio-only MP4 accepted as a video recording");}
            catch(IOException error)when(error.Message==L.T("recording.noVideoPackets")){}
            await FinalRecordingMux.RequireVideo(await Video(f,"mp4"));
        });
        await Check("System/microphone PCM + float WAVs recover and mix to audio-only AAC",async()=>{string f=Folder("mixed-audio");await Wave(f);await Wave(f,"mic");await RecoverAndVerify(f,false,true);});
        await Check("Decode timeout keeps the source and recovered file without reporting video damage",async()=>
        {
            string f=Folder("verification-timeout");string path=await Video(f);string hash=Hash(path);
            var result=await RecordingRecovery.Recover(RecordingRecovery.Scan(f).Single(),null,CancellationToken.None,videoCheckIdleLimit:TimeSpan.FromMilliseconds(1));
            if(result.VideoStatus!=RecoveryVideoStatus.Unverified||!result.Notes.Contains(L.T("recovery.videoCheckTimeout"))||!File.Exists(result.Path)||Hash(path)!=hash)
                throw new Exception("Unverified file state or preservation");
        });
        await Check("An unfinished late-input WAV recovers at its original sample offset",async()=>
        {
            string folder=Folder("late-wave");
            string path=Path.Combine(folder,"rec.source.mic.wav");
            var format=new NAudio.Wave.WaveFormat(48000,16,1);
            var tone=new byte[4800*format.BlockAlign];
            for(int i=0;i<4800;i++)BitConverter.TryWriteBytes(tone.AsSpan(i*2),(short)12000);
            using(var writer=new RecordingWaveWriter(path,format,offsetFrames:96000))writer.Write(tone,0,tone.Length);
            BreakWave(path);
            string original=Hash(path);
            var result=await RecordingRecovery.Recover(RecordingRecovery.Scan(folder).Single(),null,CancellationToken.None);
            string decoded=Path.Combine(folder,"decode.pcm");
            await Ff("-i",result.Path,"-ar","48000","-ac","1","-f","f32le",decoded);
            var samples=System.Runtime.InteropServices.MemoryMarshal.Cast<byte,float>(File.ReadAllBytes(decoded)).ToArray();
            int first=Array.FindIndex(samples,sample=>sample>.18f);
            if(Hash(path)!=original||first<0||Math.Abs(first-96000)>1440||new FileInfo(path).Length>=11000)
                throw new Exception("Late input recovery changed PCM position, original, or compact source size");
        });
        await Check("Video-only and incomplete trailing MKV recover without touching source",async()=>
        {
            string f=Folder("truncated");string path=await Video(f);using(var file=new FileStream(path,FileMode.Open,FileAccess.ReadWrite))file.SetLength(file.Length-1000);
            var c=RecordingRecovery.Scan(f).Single();string hash=Hash(path);var recovered=await RecordingRecovery.Recover(c,null,CancellationToken.None);if((await Frames(recovered.Path)).Length<1||Hash(path)!=hash)throw new Exception("No partial recovery");
        });
        await Check("Missing-moov MP4 is explained, unchanged; independent audio still recovered",async()=>
        {
            string f=Folder("missing-moov");string path=await Video(f,"mp4");byte[] data=File.ReadAllBytes(path);int at=0;while(at+8<=data.Length){int n=(int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at,4));if(Encoding.ASCII.GetString(data,at+4,4)=="moov"){File.WriteAllBytes(path,data[..at]);break;}if(n<8)throw new Exception("Boxes");at+=n;}
            var c=RecordingRecovery.Scan(f).Single();string hash=Hash(path);try{await RecordingRecovery.Recover(c,null,CancellationToken.None);throw new Exception("Missing moov accepted");}catch(IOException e)when(e.Message.Contains(L.T("recovery.unreadable"))){}
            if(hash!=Hash(path))throw new Exception("MP4 changed");await Wave(f);var result=await RecordingRecovery.Recover(RecordingRecovery.Scan(f).Single(),null,CancellationToken.None);if(!result.Path.EndsWith(".m4a")||result.Notes.Length==0||hash!=Hash(path))throw new Exception("Audio-only recovery not explained");
        });
        await Check("Bad WAV excluded with explanation; remaining video preserved",async()=>{string f=Folder("bad-wav");await Video(f);File.WriteAllText(Path.Combine(f,"rec.source.system.wav"),"bad");var result=await RecordingRecovery.Recover(RecordingRecovery.Scan(f).Single(),null,CancellationToken.None);if(result.Notes.Length==0||(await Streams(result.Path)).Length!=1)throw new Exception("Bad WAV silent");});
        foreach(bool truncateVideo in new[]{false,true})
            await Check($"Incomplete first {(truncateVideo?"video":"audio")} packet leaves the other stream recoverable",async()=>
            {
                string folder=Folder(truncateVideo?"first-video":"first-audio");
                string video=await Video(folder);
                string audio=Path.Combine(folder,"rec.source.audio.mka");
                await Ff("-f","lavfi","-i","sine=frequency=440:sample_rate=48000:duration=1.6","-c:a","aac",audio);
                string truncated=truncateVideo?video:audio;
                var probe=await RecordingRecovery.Run(ToolPaths.Ffprobe,
                    ["-v","error","-read_intervals","%+#1","-show_entries","packet=pos","-of","json",truncated],CancellationToken.None);
                using var json=JsonDocument.Parse(probe.Output);
                long offset=long.Parse(json.RootElement.GetProperty("packets")[0].GetProperty("pos").GetString()!);
                using(var file=File.OpenWrite(truncated))file.SetLength(offset+8);
                string missing=truncateVideo?"video":"audio";
                if(!(await Streams(truncated)).Any(stream=>stream.GetProperty("codec_type").GetString()==missing))
                    throw new Exception("The truncated stream header must still be readable");
                var candidate=RecordingRecovery.Scan(folder).Single();
                var before=candidate.Files.ToDictionary(path=>path,Hash);
                var result=await RecordingRecovery.Recover(candidate,null,CancellationToken.None);
                string remaining=truncateVideo?"audio":"video";
                var streams=await Streams(result.Path);
                if(streams.Length!=1||streams[0].GetProperty("codec_type").GetString()!=remaining||
                    !result.Notes.Any(note=>note.Contains(Path.GetFileName(truncated)))||
                    before.Any(item=>Hash(item.Key)!=item.Value))
                    throw new Exception("Wrong stream, missing warning or changed source");
                if(truncateVideo)
                {
                    string pcm=Path.Combine(folder,"recovered.pcm");
                    await Ff("-i",result.Path,"-map","0:a:0","-f","s16le",pcm);
                    if(new FileInfo(pcm).Length<48000*2*1.5||!File.ReadAllBytes(pcm).Any(value=>value!=0))
                        throw new Exception("Remaining audio is silent or incomplete");
                }
                else if(!Enumerable.SequenceEqual(await Frames(video),await Frames(result.Path)))
                    throw new Exception("Remaining video changed");
            });
        await Check("MP4 with a readable header and a flagged partial packet leaves WAV recoverable",async()=>
        {
            string folder=Folder("partial-mp4-packet");
            string video=Path.Combine(folder,"rec.source.mp4");
            await Ff("-f","lavfi","-i","testsrc2=size=160x120:rate=30:duration=1.6",
                "-c:v","libx264","-movflags","+faststart","-an",video);
            string wave=await Wave(folder);
            var probe=await RecordingRecovery.Run(ToolPaths.Ffprobe,
                ["-v","error","-read_intervals","%+#1","-show_entries","packet=pos","-of","json",video],CancellationToken.None);
            using var json=JsonDocument.Parse(probe.Output);
            long offset=long.Parse(json.RootElement.GetProperty("packets")[0].GetProperty("pos").GetString()!);
            using(var file=File.OpenWrite(video))file.SetLength(offset+150);
            var partial=await RecordingRecovery.Run(ToolPaths.Ffprobe,
                ["-v","error","-read_intervals","%+#1","-show_entries","packet=flags","-of","csv=p=0",video],CancellationToken.None);
            if(!partial.Output.Contains('C'))throw new Exception("Expected a packet flagged corrupt");
            string hash=Hash(video),audioHash=Hash(wave);
            var result=await RecordingRecovery.Recover(RecordingRecovery.Scan(folder).Single(),null,CancellationToken.None);
            if(!result.Path.EndsWith(".m4a")||result.Notes.Length==0||Hash(video)!=hash||Hash(wave)!=audioHash||
                (await Streams(result.Path)).Single().GetProperty("codec_type").GetString()!="audio")
                throw new Exception("MP4 recovery lost audio or modified a source");
        });
        await Check("Active rrlock/source writers excluded; race rechecked on recovery; independent scans ignore unrelated files",async()=>
        {
            string f=Folder("locks");string path=await Video(f);File.WriteAllText(Path.Combine(f,"normal.mp4"),"keep");var c=RecordingRecovery.Scan(f).Single();
            using(var lease=new RecordingRecovery.SourceLease(c)){if(RecordingRecovery.Scan(f).Count!=0)throw new Exception("Active listed");try{await RecordingRecovery.Recover(c,null,CancellationToken.None);throw new Exception("Race ignored");}catch(IOException){}}
            using(var writer=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite)){if(RecordingRecovery.Scan(f).Count!=0)throw new Exception("Writer included");}
            if(RecordingRecovery.Scan(f).Count!=1||File.ReadAllText(Path.Combine(f,"normal.mp4"))!="keep")throw new Exception("Scan");
        });
        await Check("Repeated recovery never overwrites outputs or sources",async()=>{string f=Folder("repeat");string path=await Video(f);var c=RecordingRecovery.Scan(f).Single();var a=await RecordingRecovery.Recover(c,null,CancellationToken.None);string h=Hash(a.Path);var b=await RecordingRecovery.Recover(c,null,CancellationToken.None);if(a.Path==b.Path||Hash(a.Path)!=h||!File.Exists(path))throw new Exception("Overwrite");});
        await Check("Configured recovery folders deduplicate paths and keep main results when webcam storage is unavailable",async()=>
        {
            string main=Folder("configured-main"),webcam=Folder("configured-camera");
            string mainSource=await Wave(main),webcamSource=await Wave(webcam);
            var settings=new Settings(Path.Combine(directory,"configured.ini")){OutputFolder=main,WebcamOutputFolder=webcam};
            if(RecordingRecovery.Scan(settings).Single().Files.Single()!=mainSource)throw new Exception("Disabled webcam folder scanned");
            settings.WebcamSeparateFolder=true;
            var found=RecordingRecovery.Scan(settings).SelectMany(candidate=>candidate.Files).ToArray();
            if(!found.SequenceEqual(new[]{mainSource,webcamSource}))throw new Exception("Separate webcam source missing");
            settings.WebcamOutputFolder=Path.Combine(main,".");
            if(RecordingRecovery.Scan(settings).Count!=1)throw new Exception("Same path listed twice");
            settings.WebcamOutputFolder=Path.Combine(directory,"camera-drive-missing");
            if(RecordingRecovery.Scan(settings).Single().Files.Single()!=mainSource)throw new Exception("Main folder results lost");
        });
        foreach(bool video in new[]{false,true})
            await Check($"Existing {(video?".mkv":".m4a")} partial and WAV copy are preserved",async()=>
            {
                string f=Folder(video?"collision-video":"collision-audio");
                if(video)await Video(f);
                await Wave(f);
                var candidate=RecordingRecovery.Scan(f).Single();
                var hashes=candidate.Files.ToDictionary(path=>path,Hash);
                DateTime now=DateTime.Now;
                string extension=video?".mkv":".m4a";
                for(int second=-2;second<=12;second++)
                {
                    string stem=OutputNames.Candidate("recovered_","yyyyMMdd_HHmmss",3,now.AddSeconds(second),1,false);
                    foreach(string suffix in new[]{extension+".partial",".repair-0.wav"})
                    {
                        string path=Path.Combine(f,stem+suffix);
                        File.WriteAllText(path,path);
                        hashes.Add(path,Hash(path));
                    }
                }
                var result=await RecordingRecovery.Recover(candidate,null,CancellationToken.None);
                if(!File.Exists(result.Path)||hashes.ContainsKey(result.Path+".partial"))throw new Exception("Conflicting name was used");
                if(hashes.Any(pair=>!File.Exists(pair.Key)||Hash(pair.Key)!=pair.Value))throw new Exception("Existing file changed");
                var streams=await Streams(result.Path);
                if(!streams.Any(stream=>stream.GetProperty("codec_type").GetString()=="audio")||streams.Length!=(video?2:1))throw new Exception("Recovered streams missing");
                if(Directory.GetFiles(f,".snaprec-recovery-*").Length!=0)throw new Exception("Owned files left behind");
            });
        await Check("A final name occupied during verification is preserved",async()=>
        {
            string f=Folder("late-final");await Wave(f);
            string? collision=null;
            var result=await RecordingRecovery.Recover(RecordingRecovery.Scan(f).Single(),new Progress(state=>
            {
                if(state!=L.T("recovery.verifying"))return;
                string reservation=Directory.GetFiles(f,"recovered_*.rrlock").Single();
                collision=Path.ChangeExtension(reservation,".m4a");
                File.WriteAllText(collision,"keep");
                string working=Directory.GetFiles(f,".snaprec-recovery-*.partial").Single();
                try{File.Move(working,working+".renamed");throw new Exception("Temporary file could be replaced");}
                catch(IOException){}
            }),CancellationToken.None);
            if(collision is null||result.Path==collision||File.ReadAllText(collision)!="keep"||!File.Exists(result.Path))
                throw new Exception("Late collision lost a file");
        });
        await Check("Cancellation during saving cleans only owned temporary copies and preserves originals",async()=>
        {
            string f=Folder("cancel");await Video(f);await Wave(f);var c=RecordingRecovery.Scan(f).Single();var hashes=c.Files.ToDictionary(x=>x,Hash);using var ct=new CancellationTokenSource();
            string unrelated=Path.Combine(f,".snaprec-recovery-existing.mkv.partial");File.WriteAllText(unrelated,"keep");hashes.Add(unrelated,Hash(unrelated));
            try{await RecordingRecovery.Recover(c,new Progress(s=>{if(s==L.T("recovery.saving"))ct.Cancel();}),ct.Token);throw new Exception("Not cancelled");}catch(OperationCanceledException){}
            foreach(var p in hashes)if(Hash(p.Key)!=p.Value)throw new Exception("Existing file changed");if(Directory.GetFiles(f).Length!=hashes.Count)throw new Exception("Private files left");
        });
        await Check("Real recorder child killed: live recording excluded, leftover MKV recovers",async()=>
        {
            string folder=Folder("killed-child");var info=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"FreedomSnapRec.exe")){UseShellExecute=false,CreateNoWindow=true};info.ArgumentList.Add("--recovery-crash-child");info.ArgumentList.Add(folder);
            using var child=Process.Start(info)!;string? path=null;
            try
            {
                var limit=Stopwatch.StartNew();while(limit.ElapsedMilliseconds<15000){path=Directory.GetFiles(folder,"*.video.source.mkv").FirstOrDefault();if(path is not null&&new FileInfo(path).Length>10000)break;await Task.Delay(100);}
                if(path is null||new FileInfo(path).Length<10000)throw new Exception("Child did not record");if(RecordingRecovery.Scan(folder).Count!=0)throw new Exception("Live child source listed");
            }
            finally{if(!child.HasExited)child.Kill(entireProcessTree:true);await child.WaitForExitAsync();}
            var c=RecordingRecovery.Scan(folder).Single();var h=Hash(c.Files[0]);var result=await RecordingRecovery.Recover(c,null,CancellationToken.None);if((await Frames(result.Path)).Length<1||Hash(c.Files[0])!=h)throw new Exception("Crash recovery failed");
        });
        foreach(string codec in new[]{"ffv1","utvideo"})await Check(codec+" RGB lossless recovery preserves decoded samples",async()=>
        {
            string folder=Folder(codec);string path=Path.Combine(folder,"rec.video.source.mkv");
            await Ff("-f","lavfi","-i","testsrc=size=160x120:rate=15:duration=1","-c:v",codec,"-pix_fmt",codec=="ffv1"?"bgr0":"gbrp","-color_range","pc","-colorspace","rgb",path);
            await RecoverAndVerify(folder,true,false);
        });
        await Check("PCM length correction keeps all complete samples and trims partial final sample",async()=>
        {
            string f=Folder("samples");string path=await Wave(f,"mic");using(var file=new FileStream(path,FileMode.Append,FileAccess.Write))file.WriteByte(1);string repaired=Path.Combine(f,"fixed.wav");using(var file=File.OpenRead(path))RecordingRecovery.RepairWave(file,repaired,CancellationToken.None);
            var stream=(await Streams(repaired)).Single();if(stream.GetProperty("sample_rate").GetString()!="48000"||stream.GetProperty("duration_ts").GetInt64()!=76800)throw new Exception("Sample count changed");
        });
    }
    sealed class Source:DirectRecordingSession.IFrameSource
    {
        readonly Stopwatch clock=Stopwatch.StartNew();long last;int n;
        public int Read(byte[] p){if(clock.ElapsedMilliseconds-last<33)return 0;last=clock.ElapsedMilliseconds;n++;for(int i=0;i<p.Length;i+=4){p[i]=(byte)((i/4+n)%251);p[i+1]=90;p[i+2]=180;p[i+3]=255;}return 1;}
        public void MoveTo(Point p){}public void Dispose(){}
    }
    internal static void CrashChild(string folder)
    {
        var s=new Settings(Path.Combine(folder,"child.ini")){Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(160,120)),Mode="화면만",Codec="H264",EncodingMode="Direct",DirectEncoder="CPU",Fps=30,FixedFps=true,Quality=80,OutputFolder=folder,KeyframeInterval=.2m};
        using var recorder=new DirectRecordingSession(s,()=>new Source());recorder.Start();Thread.Sleep(Timeout.Infinite);
    }
}
