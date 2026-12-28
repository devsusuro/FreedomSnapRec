using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;
using System.Text;
using System.Text.Json;
namespace FreedomSnapRec;

internal sealed record RecoveryCandidate(string Stem,string[] Files)
{
    internal string? Hdr10PlusVideoPath{get;init;}
    internal IEnumerable<string> OriginalPaths
        =>Hdr10PlusVideoPath is {} path?Files.Append(path):Files;
    public override string ToString()=>Path.GetFileName(Stem)+$" ({Files.Length})";
}
internal enum RecoveryVideoStatus { NotApplicable, Verified, Damaged, Unverified }
[Flags]
internal enum RecoveryOmissions { None=0, Video=1, Audio=2 }
internal sealed record RecoveryResult(string Path,string[] Notes,RecoveryVideoStatus VideoStatus=RecoveryVideoStatus.NotApplicable,
    bool AudioLayoutWarning=false,RecoveryOmissions Omitted=RecoveryOmissions.None,bool AudioTimingWarning=false,bool AudioDamaged=false,bool SourceEndedEarly=false,bool Hdr10PlusWarning=false)
{
    internal string? Hdr10PlusVideoPath{get;init;}
    internal bool VideoTimingDamaged{get;init;}
    internal bool IsPartial=>Omitted!=RecoveryOmissions.None||AudioDamaged||SourceEndedEarly||Hdr10PlusWarning||
        VideoTimingDamaged||VideoStatus==RecoveryVideoStatus.Damaged;
    internal string StatusKey=>VideoStatus switch
    {
        RecoveryVideoStatus.Damaged=>"recovery.videoDamaged",
        _ when Omitted!=RecoveryOmissions.None=>"recovery.tracksOmitted",
        _ when VideoTimingDamaged=>"recovery.videoTimingDamaged",
        _ when AudioDamaged=>"recovery.audioDamaged",
        _ when SourceEndedEarly=>"recovery.sourceEndedEarly",
        _ when Hdr10PlusWarning=>"recovery.hdr10plusMissing",
        RecoveryVideoStatus.Unverified=>"recovery.videoUnverified",
        _ when AudioTimingWarning=>"recovery.audioTimingWarning",
        _=>AudioLayoutWarning?"recovery.audioLayoutWarning":"recovery.success"
    };
}
internal static class RecordingRecovery
{
    const int RecoveryAacKbps=192;
    static readonly string[] Suffixes={".video.source.mkv",".source.mp4",".source.system.wav",".source.mic.wav",".source.audio.mka",".source.audio.wav",RecordingAudioInfo.Suffix,WebcamRecoveryTimeline.Suffix,Hdr10PlusRecovery.Suffix};
    internal static string? SourceSuffix(ReadOnlySpan<char> name)
    {
        if(!name.Contains(".source",StringComparison.OrdinalIgnoreCase))return null;
        foreach(string suffix in Suffixes)
            if(name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))return suffix;
        return null;
    }
    internal sealed class SourceLease : IDisposable
    {
        readonly List<FileStream> held=new();
        internal SourceLease(RecoveryCandidate c)
        {
            try
            {
                // Same reservation as the recording engine, including other INI instances.
                held.Add(new FileStream(c.Stem+".rrlock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose));
                foreach(string file in c.Files)held.Add(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read));
            }
            catch{Dispose();throw;}
        }
        internal Stream StreamFor(string path)
        {
            string fullPath=Path.GetFullPath(path);
            var stream=held.Single(f=>string.Equals(f.Name,fullPath,StringComparison.OrdinalIgnoreCase));
            stream.Position=0;
            return stream;
        }
        public void Dispose(){foreach(var f in held.AsEnumerable().Reverse())f.Dispose();held.Clear();}
    }
    internal static List<RecoveryCandidate> Scan(Settings settings)=>Scan(settings,CancellationToken.None);
    internal static List<RecoveryCandidate> Scan(Settings settings,CancellationToken ct)
    {
        string main=Path.TrimEndingDirectorySeparator(Path.GetFullPath(settings.OutputFolder));
        var found=Scan(main,ct);
        if(!settings.WebcamSeparateFolder||string.IsNullOrWhiteSpace(settings.WebcamOutputFolder))return found;

        // The webcam drive can be disconnected independently of the main folder.
        try
        {
            string webcam=WebcamRecording.Folder(settings);
            if(Directory.Exists(webcam)&&!SameFolder(main,webcam))found.AddRange(Scan(webcam,ct));
        }
        catch(Exception error)when(error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
        return found;
    }
    static bool SameFolder(string first,string second)
    {
        static string Identity(DirectoryInfo folder)
        {
            if(folder.Exists&&(folder.Attributes&FileAttributes.ReparsePoint)!=0&&
                folder.ResolveLinkTarget(returnFinalTarget:true) is {} target)
                return Path.TrimEndingDirectorySeparator(target.FullName);
            return folder.Parent is {} parent?Path.Combine(Identity(parent),folder.Name):folder.FullName;
        }
        return first.Equals(Path.TrimEndingDirectorySeparator(second),StringComparison.OrdinalIgnoreCase)||
            Identity(new(first)).Equals(Identity(new(second)),StringComparison.OrdinalIgnoreCase);
    }
    internal static List<RecoveryCandidate> Scan(string folder)=>Scan(folder,CancellationToken.None);
    internal static List<RecoveryCandidate> Scan(string folder,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var result=new List<RecoveryCandidate>();if(!Directory.Exists(folder))return result;
        var groups=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
        var entries=new FileSystemEnumerable<string>(Path.GetFullPath(folder),
            static (ref FileSystemEntry entry)=>entry.ToFullPath(),
            new EnumerationOptions{AttributesToSkip=0,IgnoreInaccessible=false});
        entries.ShouldIncludePredicate=(ref FileSystemEntry entry)=>
        {
            ct.ThrowIfCancellationRequested();
            return !entry.IsDirectory&&SourceSuffix(entry.FileName) is not null;
        };
        foreach(var file in entries)
        {
            string suffix=SourceSuffix(Path.GetFileName(file))!;
            string stem=file[..^suffix.Length];if(string.IsNullOrWhiteSpace(Path.GetFileName(stem)))continue;
            if(!groups.TryGetValue(stem,out var list))groups[stem]=list=new();list.Add(file);
        }
        foreach(var pair in groups.OrderBy(x=>x.Key,StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var c=new RecoveryCandidate(pair.Key,pair.Value.OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray());
            try
            {
                using var held=new SourceLease(c);
                bool hasMedia=c.Files.Any(f=>!f.EndsWith(RecordingAudioInfo.Suffix,StringComparison.OrdinalIgnoreCase)&&
                    !f.EndsWith(WebcamRecoveryTimeline.Suffix,StringComparison.OrdinalIgnoreCase)&&
                    !f.EndsWith(Hdr10PlusRecovery.Suffix,StringComparison.OrdinalIgnoreCase)&&new FileInfo(f).Length>0);
                using var hdrVideo=ReadHdr10PlusCompletion(c,held)?.OpenVideo();
                if(hasMedia||hdrVideo is not null)result.Add(c with{Hdr10PlusVideoPath=hdrVideo?.Name});
            }
            catch(IOException){}catch(UnauthorizedAccessException){}
        }
        ct.ThrowIfCancellationRequested();
        return result;
    }
    static Hdr10PlusRecovery.Completion? ReadHdr10PlusCompletion(RecoveryCandidate candidate,SourceLease held)
    {
        string? state=candidate.Files.FirstOrDefault(f=>f.EndsWith(Hdr10PlusRecovery.Suffix,StringComparison.OrdinalIgnoreCase));
        if(state is null)return null;
        try{return Hdr10PlusRecovery.ReadCompletion(state,held.StreamFor(state));}
        catch(Exception error)when(error is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine(error);
            return null;
        }
    }
    static bool OnlyPrematureEnd(string log)
        =>log.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .All(line=>line.Contains("File ended prematurely at pos.",StringComparison.OrdinalIgnoreCase));

    static async Task<(long? Count,bool Clean)> MeasureVideo(string path,CancellationToken ct,bool decoded=false,bool allowPrematureEnd=false)
    {
        var probe=await Run(ToolPaths.Ffprobe,["-v","error","-fflags","+discardcorrupt","-select_streams","v:0",
            decoded?"-count_frames":"-count_packets","-show_entries",decoded?"stream=nb_read_frames":"stream=nb_read_packets",
            "-of","default=noprint_wrappers=1:nokey=1",path],ct).ConfigureAwait(false);
        long? available=long.TryParse(probe.Output.AsSpan().Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out long count)&&count>0?count:null;
        return (available,probe.Code==0&&(string.IsNullOrWhiteSpace(probe.Error)||allowPrematureEnd&&OnlyPrematureEnd(probe.Error)));
    }
    static async Task<(int Count,bool Clean,bool? Cadence)> MeasureFixedVideo(string path,CancellationToken ct,bool allowPrematureEnd=false)
    {
        var times=new List<double>();
        int packets=0;
        double? averagePeriod=null,nominalPeriod=null;
        static double? Period(ReadOnlySpan<char> rate)
        {
            int slash=rate.IndexOf('/');
            if(slash<=0||!int.TryParse(rate[..slash],NumberStyles.None,CultureInfo.InvariantCulture,out int numerator)||
                !int.TryParse(rate[(slash+1)..],NumberStyles.None,CultureInfo.InvariantCulture,out int denominator)||
                denominator==0)return null;
            double fps=(double)numerator/denominator;
            return fps is >=1 and <=240?1/fps:null;
        }
        void ReadLine(string line)
        {
            var text=line.AsSpan();
            if(text.StartsWith("packet|",StringComparison.Ordinal))
            {
                packets++;
                foreach(var range in text[7..].Split('|'))
                {
                    var field=text[7..][range];
                    if(field.StartsWith("pts_time=",StringComparison.Ordinal)&&
                        double.TryParse(field[9..],NumberStyles.Float,CultureInfo.InvariantCulture,out double pts)&&double.IsFinite(pts))
                    {
                        times.Add(pts);
                        break;
                    }
                }
            }
            else if(text.StartsWith("stream|",StringComparison.Ordinal))
                foreach(var range in text[7..].Split('|'))
                {
                    var field=text[7..][range];
                    if(field.StartsWith("avg_frame_rate=",StringComparison.Ordinal))averagePeriod=Period(field[15..]);
                    else if(field.StartsWith("r_frame_rate=",StringComparison.Ordinal))nominalPeriod=Period(field[13..]);
                }
        }
        var probe=await Run(ToolPaths.Ffprobe,["-v","error","-fflags","+discardcorrupt","-select_streams","v:0",
            "-show_entries","packet=pts_time:stream=avg_frame_rate,r_frame_rate","-of","compact=p=1:nk=0",path],ct,ReadLine).ConfigureAwait(false);
        bool clean=probe.Code==0&&string.IsNullOrWhiteSpace(probe.Error);
        if((!clean&&!(allowPrematureEnd&&probe.Code==0&&OnlyPrematureEnd(probe.Error)))||
            times.Count==0||times.Count!=packets||(averagePeriod??nominalPeriod) is not double period)
            return (packets,clean,null);
        // Packet order can differ from presentation order with B-frames.
        times.Sort();
        const double timestampTolerance=.002; // Matroska rounds frame times to milliseconds.
        for(int i=1;i<times.Count;i++)
            if(Math.Abs(times[i]-times[0]-i*period)>timestampTolerance)
                return (packets,clean,false);
        return (packets,clean,true);
    }
    static async Task<string> Tail(StreamReader reader)
    {
        var b=new char[4096];var text=new StringBuilder();int n;
        while((n=await reader.ReadAsync(b))>0){text.Append(b,0,n);if(text.Length>65536)text.Remove(0,text.Length-65536);}return text.ToString();
    }
    internal static async Task<(int Code,string Output,string Error)> Run(string exe,IEnumerable<string> args,CancellationToken ct,Action<string>? readLine=null)
    {
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in args)info.ArgumentList.Add(a);
        using var process=Process.Start(info)??throw new IOException(L.T("recovery.process"));
        var output=readLine is null?Tail(process.StandardOutput):ReadLines(process.StandardOutput,readLine);var error=Tail(process.StandardError);
        try{await process.WaitForExitAsync(ct).ConfigureAwait(false);}
        catch(OperationCanceledException){try{process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}await process.WaitForExitAsync();await Task.WhenAll(output,error);throw;}
        return(process.ExitCode,await output,await error);
    }
    static async Task<string> ReadLines(StreamReader reader,Action<string> readLine)
    {
        while(await reader.ReadLineAsync().ConfigureAwait(false) is {} line)readLine(line);
        return "";
    }
    static async Task<(double LastPts,double End)?> ReadTimeline(string file,string stream,CancellationToken ct)
        =>(await ProbeTimeline(file,stream,ct).ConfigureAwait(false)).Timing;

    // Keep diagnostics even if no packet has a usable timestamp.
    static async Task<((double LastPts,double End)? Timing,string Error)> ProbeTimeline(string file,string stream,CancellationToken ct)
    {
        double first=double.PositiveInfinity,last=double.NegativeInfinity,end=double.NegativeInfinity;
        double? origin=null;
        static double? Number(ReadOnlySpan<char> field)
            =>double.TryParse(field[(field.IndexOf('=')+1)..],NumberStyles.Float,CultureInfo.InvariantCulture,out double value)
                &&double.IsFinite(value)?value:null;
        void ReadLine(string line)
        {
            var text=line.AsSpan();
            var fields=text.Split('|');
            if(!fields.MoveNext())return;
            var kind=text[fields.Current];
            if(kind.SequenceEqual("format"))
            {
                while(fields.MoveNext())
                {
                    var field=text[fields.Current];
                    if(field.StartsWith("start_time=",StringComparison.Ordinal))origin=Number(field);
                }
                return;
            }
            if(!kind.SequenceEqual("packet"))return;
            double? pts=null,duration=null;
            while(fields.MoveNext())
            {
                var field=text[fields.Current];
                if(field.StartsWith("pts_time=",StringComparison.Ordinal))pts=Number(field);
                else if(field.StartsWith("duration_time=",StringComparison.Ordinal))duration=Number(field);
            }
            if(pts is not {} time)return;
            first=Math.Min(first,time);
            last=Math.Max(last,time);
            end=Math.Max(end,time+Math.Max(0,duration??0));
        }
        var probe=await Run(ToolPaths.Ffprobe,["-v","error",..VideoInputOptions(file),"-select_streams",stream,"-show_entries",
            "packet=pts_time,duration_time:format=start_time","-of","compact=p=1:nk=0",file],ct,ReadLine).ConfigureAwait(false);
        if(probe.Code!=0||!double.IsFinite(end))return(null,probe.Error);
        double start=origin??first;
        return((last-start,end-start),probe.Error);
    }
    static async Task RestoreWebcamBlackTail(string source,string file,double lastPts,double blank,CancellationToken ct)
    {
        // The last packet will hold this black frame to the recovery endpoint.
        double start=Math.Max(blank,lastPts+.001);
        string limit=Seconds(lastPts+.0005);
        string filter="setpts=PTS-STARTPTS,tpad=stop_mode=add:stop=1:color=black,settb=AVTB,"+
            $"setpts='if(lte(PTS,{limit}/TB),PTS,{Seconds(start)}/TB)'";
        var result=await Run(RecordingSession.Ffmpeg,["-hide_banner","-nostdin","-v","error","-y","-i",source,
            "-map","0:v:0","-an","-vf",filter,"-fps_mode","passthrough","-enc_time_base","filter",
            "-c:v","ffv1","-threads","0","-f","matroska",file],ct).ConfigureAwait(false);
        if(result.Code!=0)throw new IOException(L.T("recovery.failed")+"\n"+result.Error);
        await RequirePacket(file,"v:0",ct).ConfigureAwait(false);
    }

    sealed record H264SpliceSpec(int Width,int Height,string Rate,int Fps,string Encoder,string Extra,string Range,string Space,string Transfer,string Primaries);
    static async Task<H264SpliceSpec?> ReadH264SpliceSpec(string file,CancellationToken ct,bool singleFrame=false)
    {
        var probe=await Run(ToolPaths.Ffprobe,["-v","error","-select_streams","v:0","-show_entries",
            "stream=codec_name,pix_fmt,width,height,has_b_frames,r_frame_rate,time_base,extradata_hash,color_range,color_space,color_transfer,color_primaries:stream_tags=ENCODER:format=start_time",
            "-show_data_hash","sha256","-of","json",file],ct).ConfigureAwait(false);
        if(probe.Code!=0||!string.IsNullOrWhiteSpace(probe.Error))return null;
        using var json=JsonDocument.Parse(probe.Output);
        if(!json.RootElement.TryGetProperty("streams",out var streams)||streams.GetArrayLength()!=1||
            !json.RootElement.TryGetProperty("format",out var format))return null;
        var stream=streams[0];
        string Value(string key)=>stream.TryGetProperty(key,out var value)?value.ToString():"";
        if((!singleFrame&&(!format.TryGetProperty("start_time",out var first)||first.GetString()!="0.000000"))||
            Value("codec_name")!="h264"||Value("pix_fmt")!="yuv420p"||Value("has_b_frames")!="0"||
            Value("time_base")!="1/1000"||Value("extradata_hash").Length==0)return null;
        string rate=Value("r_frame_rate");
        var parts=rate.Split('/');
        if(parts.Length!=2||!int.TryParse(parts[0],out int numerator)||!int.TryParse(parts[1],out int denominator)||
            denominator<=0||numerator<=0||numerator/(double)denominator>240||
            !int.TryParse(Value("width"),out int width)||!int.TryParse(Value("height"),out int height)||
            width<=0||height<=0||(width|height)%2!=0)return null;
        string encoder=stream.TryGetProperty("tags",out var tags)&&tags.TryGetProperty("ENCODER",out var name)&&
            name.GetString()?.EndsWith(" libopenh264",StringComparison.Ordinal)==true?"libopenh264":"libx264";
        return new(width,height,rate,Math.Max(1,(int)Math.Round(numerator/(double)denominator)),encoder,
            Value("extradata_hash"),Value("color_range"),Value("color_space"),Value("color_transfer"),Value("color_primaries"));
    }

    static async Task<string?> PrepareWebcamSplice(string source,string folder,double at,List<string> temporary,CancellationToken ct)
    {
        if(!source.EndsWith(".mkv",StringComparison.OrdinalIgnoreCase)||source.IndexOfAny(['\r','\n'])>=0)return null;
        var spec=await ReadH264SpliceSpec(source,ct).ConfigureAwait(false);
        if(spec is null)return null;
        using var black=CreateTemporaryFile(folder,".black.mkv");
        temporary.Add(black.Name);
        var args=new List<string>{"-hide_banner","-nostdin","-v","error","-y","-f","lavfi","-i",
            $"color=black:s={spec.Width}x{spec.Height}:r={spec.Rate}"+(spec.Encoder=="libopenh264"?",format=bgra":""),
            "-frames:v","1","-an"};
        if(spec.Encoder=="libopenh264")
        {
            var settings=new Settings(black.Name+".ini"){CaptureTarget="Webcam",Codec="H264",DirectEncoder="CPU",
                EncodingMode="Direct",Container="mkv",Area=new Rectangle(0,0,spec.Width,spec.Height),Fps=spec.Fps,
                FixedFps=false,KeyframeInterval=0};
            args.AddRange(DirectEncoderOptions.Build(settings));
        }
        else args.AddRange(["-pix_fmt","yuv420p","-c:v","libx264","-preset","veryfast","-crf","22","-threads","3","-bf","0"]);
        args.AddRange(["-f","matroska",black.Name]);
        var encoded=await Run(RecordingSession.Ffmpeg,args,ct).ConfigureAwait(false);
        // Identical extradata includes SPS/PPS. Keep the original packets and
        // start the independent black clip at a keyframe only under that match.
        if(encoded.Code!=0||spec!=await ReadH264SpliceSpec(black.Name,ct,singleFrame:true).ConfigureAwait(false))return null;
        using var manifest=CreateTemporaryFile(folder,".ffconcat");
        temporary.Add(manifest.Name);
        static string Quote(string path)=>"'"+path.Replace('\\','/').Replace("'","'\\''",StringComparison.Ordinal)+"'";
        string list=$"ffconcat version 1.0\nfile {Quote(source)}\nduration {Seconds(at)}\nfile {Quote(black.Name)}\n";
        await manifest.WriteAsync(Encoding.UTF8.GetBytes(list),ct).ConfigureAwait(false);
        await manifest.FlushAsync(ct).ConfigureAwait(false);
        return manifest.Name;
    }

    static string Seconds(double value)=>value.ToString("0.0000000",CultureInfo.InvariantCulture);
    static void HoldLastFrame(List<string> args,double pts,double audioEnd,bool exact=false)
    {
        string last=pts.ToString("0.0000000",CultureInfo.InvariantCulture);
        string end=audioEnd.ToString("0.0000000",CultureInfo.InvariantCulture);
        string length=exact?$"max(1,round({end}/TB)-PTS)":$"max(DURATION,round({end}/TB)-PTS)";
        args.AddRange(["-bsf:v","setts=pts=PTS:dts=DTS:duration='"+
            $"if(eq(PTS,round({last}/TB)),{length},DURATION)'"]);
    }
    // A temporary container can have a stream header before its first packet is written.
    internal static async Task RequirePacket(string file,string stream,CancellationToken ct,string emptyMessage="recovery.empty")
    {
        var probe=await Run(ToolPaths.Ffprobe,["-v","error","-fflags","+discardcorrupt","-select_streams",stream,"-read_intervals","%+#1",
            "-show_entries","packet=size","-of","default=noprint_wrappers=1:nokey=1",file],ct).ConfigureAwait(false);
        if(probe.Code!=0)throw new IOException(probe.Error);
        if(!long.TryParse(probe.Output.Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out long bytes)||bytes<=0)
            throw new IOException(L.T(emptyMessage));
    }
    internal static async Task<JsonElement?> VerifyOutputPackets(string file,bool video,bool audio,CancellationToken ct)
        =>(await InspectPackets(file,video,audio,ct).ConfigureAwait(false)).Audio;
    static async Task<(JsonElement? Audio,bool HasAudio)> InspectPackets(string file,bool video,bool audio,CancellationToken ct,bool firstOnly=false)
    {
        string[] args=["-v","error","-fflags","+discardcorrupt","-read_intervals",firstOnly?"%+#1":"%+#32",
            "-show_entries","packet=stream_index,size:stream=index,codec_type,channels,channel_layout","-of","json",file];
        var result=await Run(ToolPaths.Ffprobe,args,ct).ConfigureAwait(false);
        if(result.Code!=0)throw new IOException(result.Error);
        using var json=JsonDocument.Parse(result.Output);
        var root=json.RootElement;
        var streams=root.GetProperty("streams").EnumerateArray().ToArray();
        var found=new HashSet<int>();
        if(root.TryGetProperty("packets",out var packets))
            foreach(var packet in packets.EnumerateArray())
                if(packet.TryGetProperty("size",out var size)&&long.TryParse(size.GetString(),out long length)&&length>0)
                    found.Add(packet.GetProperty("stream_index").GetInt32());

        async Task<JsonElement> Verify(string kind,string selector)
        {
            var stream=streams.FirstOrDefault(s=>s.GetProperty("codec_type").GetString()==kind);
            if(stream.ValueKind==JsonValueKind.Undefined)throw new IOException(L.T("recovery.empty"));
            // A delayed track may begin after the initial packet sample.
            if(!found.Contains(stream.GetProperty("index").GetInt32()))
                await RequirePacket(file,selector,ct).ConfigureAwait(false);
            return stream;
        }

        if(video)await Verify("video","v:0").ConfigureAwait(false);
        return (audio?(await Verify("audio","a:0").ConfigureAwait(false)).Clone():null,
            streams.Any(s=>s.GetProperty("codec_type").GetString()=="audio"));
    }
    static AudioChannelLayout? ProbeLayout(JsonElement stream)
    {
        if(!stream.TryGetProperty("channels",out var count))return null;
        int channels=count.GetInt32();
        if(stream.TryGetProperty("channel_layout",out var layout))
            return AudioChannelLayout.FromProbe(layout.GetString(),channels);
        return channels is 1 or 2?AudioChannelLayout.Explicit(channels):null;
    }
    static async Task<(AudioChannelLayout? Layout,int SampleRate,bool CanCopyAac,(long Frames,int Rate)? Timing,string? LosslessCodec)> InspectAudio(string file,CancellationToken ct)
    {
        var probe=await Run(ToolPaths.Ffprobe,["-v","error","-fflags","+discardcorrupt","-select_streams","a:0",
            "-read_intervals","%+#1","-show_entries",
            $"packet=pts_time,size:packet_side_data=skip_samples:stream=codec_name,channels,channel_layout,bit_rate,start_time,sample_rate:stream_tags={RecordingAudioInfo.AacBitrateTag},{RecordingAudioInfo.OffsetTag},{RecordingAudioInfo.ClockRateTag}",
            "-of","json",file],ct).ConfigureAwait(false);
        if(probe.Code!=0)throw new IOException(probe.Error);
        using var json=JsonDocument.Parse(probe.Output);
        var root=json.RootElement;
        var stream=root.GetProperty("streams").EnumerateArray().FirstOrDefault();
        var packet=root.TryGetProperty("packets",out var packets)?packets.EnumerateArray().FirstOrDefault():default;
        if(stream.ValueKind!=JsonValueKind.Object||packet.ValueKind!=JsonValueKind.Object||
            !packet.TryGetProperty("size",out var size)||!long.TryParse(size.GetString(),out long bytes)||bytes<=0)
            throw new IOException(L.T("recovery.empty"));

        bool startsAtZero=StartsAtZero(stream,packet);
        var layout=ProbeLayout(stream);
        int sampleRate=stream.TryGetProperty("sample_rate",out var sampleRateValue)&&
            int.TryParse(sampleRateValue.GetString(),out int parsedRate)?parsedRate:0;
        bool copy=layout is not null&&startsAtZero&&stream.TryGetProperty("codec_name",out var codec)&&
            codec.GetString()=="aac"&&HasRecoveryBitrate(stream);
        (long Frames,int Rate)? timing=null;
        if(stream.TryGetProperty("tags",out var tags)&&
            tags.TryGetProperty(RecordingAudioInfo.OffsetTag,out var offset)&&long.TryParse(offset.GetString(),out long frames)&&
            frames>=0&&frames<=long.MaxValue/TimeSpan.TicksPerSecond&&
            tags.TryGetProperty(RecordingAudioInfo.ClockRateTag,out var clock)&&int.TryParse(clock.GetString(),out int rate)&&rate is >=22050 and <=48000)
            timing=(frames,rate);
        string? lossless=stream.TryGetProperty("codec_name",out var name)?name.GetString() switch{"flac"=>"FLAC","pcm_s16le"=>"PCM",_=>null}:null;
        return(layout,sampleRate,copy,timing,lossless);

        static bool StartsAtZero(JsonElement stream,JsonElement packet)
        {
            static decimal? Time(JsonElement value,string key)=>value.TryGetProperty(key,out var time)&&
                decimal.TryParse(time.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out decimal seconds)?seconds:null;
            if(Time(stream,"start_time")!=0||Time(packet,"pts_time") is not decimal pts)return false;
            if(pts==0)return true;
            if(pts>0||!packet.TryGetProperty("side_data_list",out var data)||
                !stream.TryGetProperty("sample_rate",out var rate)||!int.TryParse(rate.GetString(),out int samplesPerSecond)||samplesPerSecond<=0)
                return false;
            // Matroska rounds timestamps to milliseconds. AAC priming can
            // start before zero while its first playable sample is at zero.
            foreach(var side in data.EnumerateArray())
                if(side.TryGetProperty("skip_samples",out var count)&&count.TryGetInt32(out int samples)&&samples>0&&
                    Math.Abs(pts+samples/(decimal)samplesPerSecond)<=0.0005m)return true;
            return false;
        }

        static bool HasRecoveryBitrate(JsonElement stream)
        {
            if(stream.TryGetProperty("bit_rate",out var bitRate)&&int.TryParse(bitRate.GetString(),out int bits))
                return bits==RecoveryAacKbps*1000;
            // Matroska does not normally report AAC's nominal bitrate. The
            // recording encoder writes it as a stream tag for future recovery.
            return stream.TryGetProperty("tags",out var tags)&&tags.TryGetProperty(RecordingAudioInfo.AacBitrateTag,out var tag)&&
                int.TryParse(tag.GetString(),out int kbps)&&kbps==RecoveryAacKbps;
        }
    }
    // PCM has no decoder errors, so packets lost to a damaged container would go
    // unnoticed. Read the track alone: video container errors must not count here.
    static async Task<bool> AudioContainerDamaged(string file,CancellationToken ct)
    {
        var probe=await Run(ToolPaths.Ffprobe,["-v","error","-select_streams","a:0","-count_packets",
            "-show_entries","stream=nb_read_packets","-of","default=nw=1:nk=1",file],ct).ConfigureAwait(false);
        return ContainerErrors(probe.Error);
    }
    static bool ContainerErrors(string log)
    {
        return log.Split('\n').Any(line=>line.TrimStart().StartsWith("[matroska,webm @",StringComparison.Ordinal)&&
            !SourceEndedPrematurely(line));
    }
    static bool AudioInputDamaged(string log)
        =>log.Contains("Error submitting packet to decoder",StringComparison.OrdinalIgnoreCase)||
          log.Contains("Error while decoding",StringComparison.OrdinalIgnoreCase);
    static bool SourceEndedPrematurely(string log)=>log.Contains("File ended prematurely",StringComparison.OrdinalIgnoreCase)||
        log.Contains(": partial file",StringComparison.OrdinalIgnoreCase)||
        log.Split('\n').Any(line=>line.Contains("Packet corrupt",StringComparison.OrdinalIgnoreCase)&&
            line.Contains("dropping it",StringComparison.OrdinalIgnoreCase));

    static string[] VideoInputOptions(string path)=>Path.GetExtension(path).Equals(".ffconcat",StringComparison.OrdinalIgnoreCase)
        ?["-f","concat","-safe","0","-auto_convert","0"]
        :Path.GetExtension(path).Equals(".mp4",StringComparison.OrdinalIgnoreCase)
        ?["-fflags","+discardcorrupt"]:[];
    // Rebuild only a private RF64 copy, never patch the user's WAV in place.
    // RF64's 64-bit lengths also work for large PCM/float recordings.
    internal static void RepairWave(Stream input,string output,CancellationToken ct)
    {
        var header=ReadWave(input,ct);
        using var dest=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        WriteRepairedWave(input,dest,header,ct);
    }
    internal sealed record WaveHeader(byte[] Format,long DataStart,long Length,int Align,int SampleRate,long OffsetFrames,bool Complete,bool Truncated)
    {
        internal long Frames=>Length/Align;
    }
    internal static WaveHeader ReadWave(Stream input,CancellationToken ct)
    {
        input.Position=0;using var reader=new BinaryReader(input,Encoding.ASCII,leaveOpen:true);
        string Four()=>Encoding.ASCII.GetString(reader.ReadBytes(4));
        if(input.Length<12)throw new InvalidDataException(L.T("recovery.wave"));
        string riff=Four();uint riff32=reader.ReadUInt32();if(riff is not ("RIFF" or "RF64")||Four()!="WAVE")throw new InvalidDataException(L.T("recovery.wave"));
        byte[]? format=null;long dataAt=0,length=0,offsetFrames=0;
        ulong? rf64Riff=null,rf64Length=null,rf64Frames=null;
        ulong declared=0;
        while(input.Position+8<=input.Length)
        {
            ct.ThrowIfCancellationRequested();string id=Four();uint size=reader.ReadUInt32();long start=input.Position;
            if(id=="data")
            {
                dataAt=start;long available=input.Length-start;
                declared=size==uint.MaxValue?rf64Length??0:size;
                length=declared==0?available:(long)Math.Min((ulong)available,declared);break;
            }
            if(size>input.Length-start)throw new InvalidDataException(L.T("recovery.wave"));
            if(id=="fmt "){if(size<16||size>65536)throw new InvalidDataException(L.T("recovery.wave"));format=reader.ReadBytes((int)size);}
            if(id=="ds64"&&size>=28){rf64Riff=reader.ReadUInt64();rf64Length=reader.ReadUInt64();rf64Frames=reader.ReadUInt64();}
            if(id==RecordingAudioTrack.OffsetChunk&&size==8)
            {
                offsetFrames=reader.ReadInt64();
                if(offsetFrames<0)throw new InvalidDataException(L.T("recovery.wave"));
            }
            input.Position=start+size+(size&1);
        }
        if(format is null||dataAt==0)throw new InvalidDataException(L.T("recovery.wave"));
        ushort U16(int n)=>BitConverter.ToUInt16(format,n);
        int code=U16(0),channels=U16(2),align=U16(12),bits=U16(14);uint rate=BitConverter.ToUInt32(format,4);
        if(code==65534)
        {
            if(format.Length<40||U16(16)<22)throw new InvalidDataException(L.T("recovery.wave"));
            var guid=new Guid(format.AsSpan(24,16));
            if(guid==new Guid("00000001-0000-0010-8000-00aa00389b71"))code=1;
            else if(guid==new Guid("00000003-0000-0010-8000-00aa00389b71"))code=3;else code=0;
        }
        if(code is not (1 or 3)||channels<1||channels>64||rate<1||rate>768000||bits is not (8 or 16 or 24 or 32 or 64)||align!=channels*((bits+7)/8)||(code==3&&bits is not (32 or 64)))throw new InvalidDataException(L.T("recovery.wave"));
        length-=length%align;if(length==0)throw new InvalidDataException(L.T("recovery.empty"));
        bool sizeMatches=riff=="RIFF"?riff32==(ulong)(input.Length-8):
            riff32==uint.MaxValue&&rf64Riff==(ulong)(input.Length-8)&&rf64Length==declared&&rf64Frames==(ulong)(length/align);
        bool complete=sizeMatches&&declared==(ulong)length&&input.Length-dataAt==length+(length&1);
        return new(format,dataAt,length,align,(int)rate,offsetFrames,complete,declared>(ulong)length);
    }
    static void WriteRepairedWave(Stream input,Stream dest,WaveHeader wave,CancellationToken ct)
    {
        var (format,dataAt,length,align,_,_,_,_)=wave;
        using var writer=new BinaryWriter(dest,Encoding.ASCII,leaveOpen:true);
        void Tag(string text)=>writer.Write(Encoding.ASCII.GetBytes(text));
        long header=12+36+8+format.Length+(format.Length&1)+8;
        Tag("RF64");writer.Write(uint.MaxValue);Tag("WAVE");Tag("ds64");writer.Write(28u);writer.Write((ulong)(header+length+(length&1)-8));writer.Write((ulong)length);writer.Write((ulong)(length/align));writer.Write(0u);
        Tag("fmt ");writer.Write((uint)format.Length);writer.Write(format);if((format.Length&1)!=0)writer.Write((byte)0);
        Tag("data");writer.Write(uint.MaxValue);writer.Flush();input.Position=dataAt;
        var source=input as FileStream;
        var sparse=OperatingSystem.IsWindows()&&source is not null&&dest is FileStream target&&
            File.GetAttributes(source.Name).HasFlag(FileAttributes.SparseFile)?new SparseFileWriter(target):null;
        var ranges=sparse is null?null:SparseFileWriter.AllocatedRanges(source!,dataAt,length,ct);
        byte[] buffer=new byte[sparse is null?1024*1024:64*1024];
        if(ranges is null)Copy(length);
        else
        {
            long position=dataAt;
            foreach(var (start,end) in ranges)
            {
                AppendZeros(start-position);
                input.Position=start;
                Copy(end-start);
                position=end;
            }
            AppendZeros(dataAt+length-position);
        }
        if((length&1)!=0)dest.WriteByte(0);

        void Copy(long remaining)
        {
            while(remaining>0)
            {
                ct.ThrowIfCancellationRequested();
                int count=(int)Math.Min(buffer.Length,remaining);
                var block=buffer.AsSpan(0,count);
                input.ReadExactly(block);
                if(sparse is null||block.ContainsAnyExcept((byte)0)||!sparse.TryAppendZeros(count))
                    dest.Write(block);
                remaining-=count;
            }
        }

        void AppendZeros(long remaining)
        {
            ct.ThrowIfCancellationRequested();
            if(remaining==0||sparse!.TryAppendZeros(remaining))return;
            Array.Clear(buffer);
            while(remaining>0)
            {
                ct.ThrowIfCancellationRequested();
                int count=(int)Math.Min(buffer.Length,remaining);
                dest.Write(buffer,0,count);
                remaining-=count;
            }
        }
    }
    static FileStream CreateTemporaryFile(string folder,string suffix)
        =>RecordingTemporaryFiles.Create(folder,".snaprec-recovery-",suffix);
    static async Task<RecoveryVideoStatus> VerifyVideo(string path,List<string> notes,CancellationToken ct,TimeSpan? idleLimit)
    {
        try
        {
            var result=await FinalRecordingMux.Run(["-hide_banner","-nostdin","-v","error","-xerror","-err_detect","explode",
                "-abort_on","empty_output","-i",path,"-map","0:v:0","-fps_mode","passthrough","-enc_time_base","demux","-f","null","-"],idleLimit,ct).ConfigureAwait(false);
            if(result.Code==0&&string.IsNullOrWhiteSpace(result.Log))return RecoveryVideoStatus.Verified;
            if(!string.IsNullOrWhiteSpace(result.Log))notes.Add(result.Log.Trim());
            const int InvalidData=-1094995529; // FFmpeg AVERROR_INVALIDDATA.
            return result.Code==InvalidData
                ||result.Log.Contains("corrupt decoded frame",StringComparison.OrdinalIgnoreCase)
                ||result.Log.Contains("Error while decoding",StringComparison.OrdinalIgnoreCase)
                ||result.Log.Contains("Error submitting packet to decoder",StringComparison.OrdinalIgnoreCase)
                ?RecoveryVideoStatus.Damaged:RecoveryVideoStatus.Unverified;
        }
        catch(TimeoutException){notes.Add(L.T("recovery.videoCheckTimeout"));return RecoveryVideoStatus.Unverified;}
        catch(Exception e)when(e is IOException or System.ComponentModel.Win32Exception)
        {notes.Add(e.Message);return RecoveryVideoStatus.Unverified;}
    }
    internal static async Task<RecoveryResult> Recover(RecoveryCandidate c,IProgress<string>? progress,CancellationToken ct,Settings? toolsSettings=null,TimeSpan? videoCheckIdleLimit=null,string? destinationFolder=null)
    {
        using var tools=toolsSettings is null?null:ToolPaths.Use(toolsSettings);
        if(!File.Exists(RecordingSession.Ffmpeg)||!File.Exists(ToolPaths.Ffprobe))throw new FileNotFoundException(L.T("recovery.tools"));
        using var held=new SourceLease(c);
        string folder=destinationFolder is null?Path.GetDirectoryName(c.Stem)!:Path.GetFullPath(destinationFolder);
        var completion=ReadHdr10PlusCompletion(c,held);
        return await RecoverCore(c,held,completion,folder,progress,ct,videoCheckIdleLimit).ConfigureAwait(false);
    }
    static async Task<RecoveryResult> RecoverCore(RecoveryCandidate c,SourceLease held,Hdr10PlusRecovery.Completion? completion,
        string folder,IProgress<string>? progress,CancellationToken ct,TimeSpan? videoCheckIdleLimit,
        OutputName? fallbackOutput=null,int fallbackPackets=0)
    {
        bool retryRaw=fallbackOutput is not null;
        var notes=new List<string>();var privateFiles=new List<string>();
        try
        {
            ct.ThrowIfCancellationRequested();progress?.Report(L.T("recovery.preparing"));
            RecordingAudioInfo? info=null;
            bool layoutWarning=false;
            bool timingWarning=false;
            bool audioDamaged=false;
            bool sourceEndedEarly=false;
            RecoveryOmissions omitted=RecoveryOmissions.None;
            string? manifest=c.Files.FirstOrDefault(f=>f.EndsWith(RecordingAudioInfo.Suffix,StringComparison.OrdinalIgnoreCase));
            if(manifest is not null)
                try{info=RecordingAudioInfo.Read(held.StreamFor(manifest));}
                catch(Exception e)when(e is InvalidDataException or IOException){notes.Add(L.T("recovery.audioLayoutInvalid"));layoutWarning=true;}
            string[] videos=c.Files.Where(f=>f.EndsWith(".mkv",StringComparison.OrdinalIgnoreCase)||f.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(videos.Length>1)throw new IOException(L.T("recovery.ambiguous"));
            using var tagged=retryRaw?null:completion?.OpenVideo();
            async Task<string?> ReadableVideo(string? path)
            {
                if(path is null)return null;
                bool hasAudio;
                try{hasAudio=(await InspectPackets(path,true,false,ct,firstOnly:true).ConfigureAwait(false)).HasAudio;}
                catch(Exception e)when(e is IOException or InvalidDataException or JsonException)
                {
                    notes.Add(L.T("recovery.videoUnavailable",Path.GetFileName(path))+"\n"+e.Message);
                    return null;
                }
                if(hasAudio)throw new IOException(L.T("recovery.embeddedAudio"));
                return path;
            }
            string? rawPath=videos.FirstOrDefault();
            string? preferred=await ReadableVideo(tagged?.Name).ConfigureAwait(false);
            string? video=preferred;
            long? expectedVideoPackets=null;
            if(preferred is not null)
            {
                long recordedPackets=completion!.Value.Packets;
                var taggedPackets=await MeasureVideo(preferred,ct).ConfigureAwait(false);
                expectedVideoPackets=taggedPackets.Count;
                if(!taggedPackets.Clean||expectedVideoPackets!=recordedPackets)
                {
                    var taggedFrames=await MeasureVideo(preferred,ct,decoded:true).ConfigureAwait(false);
                    long? taggedLength=taggedFrames.Count??taggedPackets.Count;
                    sourceEndedEarly=taggedLength!=recordedPackets;
                    if(sourceEndedEarly)notes.Add(L.T("recovery.hdr10plusIncomplete"));
                    string? raw=await ReadableVideo(rawPath).ConfigureAwait(false);
                    if(raw is not null)
                    {
                        var rawPackets=await MeasureVideo(raw,ct).ConfigureAwait(false);
                        var rawFrames=await MeasureVideo(raw,ct,decoded:true).ConfigureAwait(false);
                        long? rawLength=rawFrames.Count??rawPackets.Count;
                        if(rawLength is long available&&(taggedLength is null||available>taggedLength||
                            available==taggedLength&&available!=recordedPackets&&rawFrames.Clean&&!taggedFrames.Clean&&
                            (await MeasureFixedVideo(raw,ct).ConfigureAwait(false)).Cadence==true))
                        {
                            video=raw;
                            expectedVideoPackets=rawPackets.Count;
                            sourceEndedEarly=!rawFrames.Clean||available!=recordedPackets;
                        }
                    }
                }
            }
            else
            {
                video=await ReadableVideo(rawPath).ConfigureAwait(false);
                if(!retryRaw&&video is not null&&completion is {} complete)
                {
                    var rawPackets=await MeasureVideo(video,ct).ConfigureAwait(false);
                    expectedVideoPackets=rawPackets.Count;
                    sourceEndedEarly=expectedVideoPackets!=complete.Packets;
                }
            }
            if(retryRaw)
            {
                if(video is null)throw new IOException(L.T("recovery.failed"));
                expectedVideoPackets=fallbackPackets;
                sourceEndedEarly=expectedVideoPackets!=completion!.Value.Packets;
                notes.Add(L.T("recovery.hdr10plusFallback"));
            }
            if(video is null&&(videos.Length>0||completion is not null))omitted|=RecoveryOmissions.Video;
            bool usingTagged=preferred is not null&&video==preferred;
            bool restoreMastering=video is not null&&completion is {NeedsMasteringDisplay:true};
            bool hdr10PlusWarning=!usingTagged&&c.Files.Any(f=>f.EndsWith(Hdr10PlusRecovery.Suffix,StringComparison.OrdinalIgnoreCase));
            if(hdr10PlusWarning)notes.Add(L.T("recovery.hdr10plusMissing"));
            var audio=new List<RecordingAudioTrack>();
            var audioEnds=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
            var audioOriginals=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var audioRates=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            string? copyableAudio=null;
            // Device WAV files do not show which codec was selected, so use the
            // saved choice. A live track identifies its own codec.
            string? losslessCodec=info?.LosslessCodec;
            foreach(string wave in c.Files.Where(f=>f.EndsWith(".wav",StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f=>f.EndsWith(".system.wav",StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    var input=held.StreamFor(wave);
                    var timing=ReadWave(input,ct);
                    string readable=wave;
                    if(!timing.Complete)
                    {
                        using var copy=CreateTemporaryFile(folder,".repair.wav");
                        readable=copy.Name;
                        privateFiles.Add(readable);
                        WriteRepairedWave(input,copy,timing,ct);
                    }
                    var (probedLayout,_,_,_,_)=await InspectAudio(readable,ct);
                    var waveLayout=AudioChannelLayout.FromWaveFormatChunk(timing.Format)??probedLayout;
                    bool liveWave=wave.EndsWith(".source.audio.wav",StringComparison.OrdinalIgnoreCase);
                    long offset=liveWave&&info is {} liveInfo
                        ?(long)Math.Round((double)liveInfo.LiveOffsetFrames/liveInfo.SampleRate*timing.SampleRate)
                        :timing.OffsetFrames;
                    if(liveWave)losslessCodec="PCM"; // Only live multichannel PCM uses this file.
                    audio.Add(new(readable,offset,timing.SampleRate,waveLayout));
                    audioDamaged|=timing.Truncated;
                    audioRates[readable]=timing.SampleRate;
                    audioEnds[readable]=(offset+(double)timing.Frames)/timing.SampleRate;
                    audioOriginals[readable]=wave;
                    if(liveWave&&info is null)WarnTiming(wave);
                }
                catch(Exception e)when(e is IOException or InvalidDataException or JsonException){ExcludeAudio(wave,e);}
            }
            foreach(string compressed in c.Files.Where(f=>f.EndsWith(".source.audio.mka",StringComparison.OrdinalIgnoreCase)))
            {
                try
                {
                    var (sourceLayout,sampleRate,canCopy,streamTiming,trackCodec)=await InspectAudio(compressed,ct);
                    var manifestTiming=info is {} known?(known.LiveOffsetFrames,known.SampleRate):((long,int)?)null;
                    if(manifestTiming is null&&streamTiming is null||manifestTiming is not null&&streamTiming is not null&&manifestTiming!=streamTiming)
                        WarnTiming(compressed);
                    var (offset,rate)=manifestTiming??streamTiming??(0L,0);
                    if(video is not null)
                    {
                        var probe=await ProbeTimeline(compressed,"a:0",ct);
                        audioDamaged|=ContainerErrors(probe.Error);
                        if(probe.Timing is {} source)
                            audioEnds[compressed]=source.End+(offset==0?0:offset/(double)rate);
                    }
                    else audioDamaged|=await AudioContainerDamaged(compressed,ct);
                    losslessCodec=trackCodec;
                    audio.Add(new(compressed,offset,rate,sourceLayout));
                    audioRates[compressed]=sampleRate;
                    audioOriginals[compressed]=compressed;
                    if(canCopy&&!timingWarning)copyableAudio=compressed;
                }
                catch(Exception e)when(e is IOException or InvalidDataException or JsonException){ExcludeAudio(compressed,e);}
            }
            if(info is not null&&audio.Count==0&&(omitted&RecoveryOmissions.Audio)==0)
            {
                notes.Add(L.T("recovery.audioExpectedMissing"));
                omitted|=RecoveryOmissions.Audio;
            }
            void WarnTiming(string path)
            {
                notes.Add(L.T("recovery.audioTimingUncertain",Path.GetFileName(path)));
                timingWarning=true;
            }
            void ExcludeAudio(string path,Exception reason)
            {
                notes.Add(L.T("recovery.audioUnavailable",Path.GetFileName(path))+"\n"+reason.Message);
                omitted|=RecoveryOmissions.Audio;
            }
            if(video is null&&audio.Count==0)throw new IOException(L.T("recovery.unreadable")+"\n"+string.Join("\n",notes));
            var layout=info?.Layout??audio.Where(track=>track.Layout is not null)
                .OrderByDescending(track=>track.Layout!.Value.Channels).Select(track=>track.Layout).FirstOrDefault();
            if(info is null&&audio.Where(track=>track.Layout.HasValue).Select(track=>track.Layout).Distinct().Skip(1).Any())
            {
                notes.Add(L.T("recovery.audioLayoutEstimated"));
                layoutWarning=true;
            }
            if(losslessCodec is not null&&(layout is not {} chosen||!AudioChannelLayout.Supports(losslessCodec,chosen)))losslessCodec=null;
            // MKV does not keep PCM speaker positions beyond stereo. FLAC does.
            if(losslessCodec=="PCM"&&video is not null&&layout is {NeedsRouting:true})losslessCodec="FLAC";
            bool lossless=losslessCodec is not null||layout is {} expected&&!AudioChannelLayout.Supports("AAC",expected);
            string extension=video is not null?".mkv":losslessCodec=="FLAC"?".flac":lossless?".wav":".m4a";
            using var newOutput=retryRaw?null:OutputNames.Reserve(folder,"recovered_","yyyyMMdd_HHmmss",3,extension);
            var output=fallbackOutput??newOutput!;
            using var staged=new StagedRecordingOutput(output,CreateTemporaryFile(folder,extension+".partial"));
            // FFmpeg writes only to the file created above. Keep a handle that
            // permits its I/O but prevents a rename or deletion before verification.
            string? webcamTimeline=c.Files.FirstOrDefault(file=>file.EndsWith(WebcamRecoveryTimeline.Suffix,StringComparison.OrdinalIgnoreCase));
            (double LastPts,double End)? videoTiming=video is not null&&(audioEnds.Count>0||webcamTimeline is not null)
                ?await ReadTimeline(video,"v:0",ct):null;
            double webcamEnd=0;
            bool webcamTimingInvalid=false,restoredBlackTail=false;
            (string Video,double LastPts,double Blank)? spliceFallback=null;
            if(video is not null&&videoTiming is {} videoSource&&webcamTimeline is not null)
            {
                double? blackAt=null;
                try
                {
                    (webcamEnd,blackAt,bool incomplete)=WebcamRecoveryTimeline.Read(held.StreamFor(webcamTimeline),videoSource.LastPts,ct);
                    if(incomplete)
                    {
                        notes.Add(L.T("recovery.webcamTimelineInvalid"));
                        webcamTimingInvalid=blackAt is null;
                        sourceEndedEarly=true;
                    }
                }
                catch(InvalidDataException error)
                {
                    notes.Add(error.Message);webcamTimingInvalid=true;sourceEndedEarly=true;
                }
                if(blackAt is null&&webcamTimingInvalid&&Math.Max(webcamEnd,audioEnds.Values.DefaultIfEmpty().Max())>videoSource.End)
                    blackAt=videoSource.End;
                if(blackAt is double blank)
                {
                    double at=Math.Max(blank,videoSource.LastPts+.001);
                    var spliceList=await PrepareWebcamSplice(video,folder,at,privateFiles,ct);
                    var timing=spliceList is null?null:await ReadTimeline(spliceList,"v:0",ct);
                    if(spliceList is not null&&timing is {} spliceTiming&&Math.Abs(spliceTiming.LastPts-at)<=.001)
                    {
                        spliceFallback=(video,videoSource.LastPts,blank);
                        video=spliceList;videoTiming=spliceTiming;
                    }
                    else await RebuildWebcamVideo(video,videoSource.LastPts,blank);
                    restoredBlackTail=true;
                    if(!webcamTimingInvalid)notes.Add(L.T("recovery.webcamBlackTail"));
                    sourceEndedEarly=true;
                }
            }
            bool copyAudio=video is not null&&!lossless&&layout is not null&&audio.Count==1&&
                audio[0].Path==copyableAudio&&audio[0].OffsetFrames==0&&audio[0].Layout==layout;
            bool videoTailWarning=false;
            progress?.Report(L.T("recovery.saving"));
            (int Code,string Output,string Error) run=await Mux(copyAudio).ConfigureAwait(false);
            if(copyAudio&&(run.Code!=0||!string.IsNullOrWhiteSpace(run.Error)))
            {
                audioDamaged|=AudioInputDamaged(run.Error);
                notes.Add(L.T("recovery.audioCopyFallback"));
                run=await Mux(false).ConfigureAwait(false);
            }
            bool videoOnlyFallback=false;
            progress?.Report(L.T("recovery.verifying"));
            JsonElement? audioStream;
            try
            {
                // A mixed output can contain good samples even when one
                // source supplied none. Check those sources individually.
                if(audio.Count>1&&AudioInputDamaged(run.Error))
                    throw new IOException(run.Error);
                audioStream=await VerifyMux(run).ConfigureAwait(false);
            }
            catch(Exception firstError)when(audio.Count>0&&firstError is (IOException or JsonException))
            {
                // Confirm which sources fail to decode before changing the
                // track set. A mux or disk error alone cannot discard audio.
                foreach(var track in audio.ToArray())
                {
                    var decoded=await Run(RecordingSession.Ffmpeg,["-hide_banner","-nostdin","-v","error",
                        "-max_error_rate","1","-abort_on","empty_output_stream","-i",track.Path,
                        "-map","0:a:0","-f","null","-"],ct).ConfigureAwait(false);
                    if(decoded.Code==0)
                    {
                        sourceEndedEarly|=SourceEndedPrematurely(decoded.Error);
                        audioDamaged|=AudioInputDamaged(decoded.Error);
                        continue;
                    }
                    if(string.IsNullOrWhiteSpace(decoded.Error))throw;
                    ExcludeAudio(audioOriginals[track.Path],new IOException(decoded.Error));
                    audio.Remove(track);
                    audioEnds.Remove(track.Path);
                    audioRates.Remove(track.Path);
                }
                if(audio.Count==0&&video is null)throw;
                videoOnlyFallback=audio.Count==0;
                run=await Mux(false,tolerateAudioErrors:audio.Count>0).ConfigureAwait(false);
                audioStream=await VerifyMux(run).ConfigureAwait(false);
            }
            if(audioStream is {} stream)
            {
                var resultLayout=ProbeLayout(stream);
                if(layout is {} wanted&&resultLayout!=wanted)
                {
                    notes.Add(L.T("recovery.audioLayoutChanged",wanted.Argument,resultLayout?.Argument??"?"));
                    layoutWarning=true;
                }
                if(audio.Any(track=>track.Layout is null))
                {
                    notes.Add(L.T("recovery.audioLayoutUnverified"));
                    layoutWarning=true;
                }
            }
            audioDamaged|=audio.Count>0&&AudioInputDamaged(run.Error);
            if(audioDamaged)notes.Add(L.T("recovery.audioDecodeDamage"));
            using var corrected=(!webcamTimingInvalid||restoredBlackTail)&&audioDamaged&&audioStream is not null&&video is not null&&
                videoTiming is {} original&&audioEnds.Values.DefaultIfEmpty().Max()>original.End
                ?await CorrectVideoTail(video,original):null;
            var final=corrected??staged;
            if(video is not null)progress?.Report(L.T("recovery.verifyingVideo"));
            var videoStatus=video is null?RecoveryVideoStatus.NotApplicable:await VerifyVideo(final.Path,notes,ct,videoCheckIdleLimit);
            var fixedVideo=video is not null&&completion is not null
                ?await MeasureFixedVideo(final.Path,ct).ConfigureAwait(false):((int Count,bool Clean,bool? Cadence)?)null;
            bool timingDamaged=fixedVideo?.Cadence==false;
            if(usingTagged&&(videoStatus==RecoveryVideoStatus.Damaged||timingDamaged)&&rawPath is not null)
            {
                try
                {
                    var rawVideo=await MeasureFixedVideo(rawPath,ct,allowPrematureEnd:true).ConfigureAwait(false);
                    if(rawVideo.Cadence==true&&fixedVideo is {} taggedOutput)
                    {
                        long available=taggedOutput.Count;
                        if(videoStatus==RecoveryVideoStatus.Damaged)
                            available=(await MeasureVideo(final.Path,ct,decoded:true).ConfigureAwait(false)).Count??available;
                        if(rawVideo.Count>=available)
                        {
                            var rawFrames=await MeasureVideo(rawPath,ct,decoded:true,allowPrematureEnd:true).ConfigureAwait(false);
                            if(rawFrames.Clean&&rawFrames.Count==rawVideo.Count)
                                return await RecoverCore(c,held,completion,folder,progress,ct,videoCheckIdleLimit,
                                    fallbackOutput:output,fallbackPackets:rawVideo.Count).ConfigureAwait(false);
                        }
                    }
                }
                catch(Exception error)when(error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
                {
                    Debug.WriteLine(error);
                }
            }
            bool lengthVerified=true;
            if(expectedVideoPackets is {} expectedCount)
            {
                lengthVerified=fixedVideo is {} finalPackets&&finalPackets.Clean&&finalPackets.Count==expectedCount;
                if(!lengthVerified)
                {
                    sourceEndedEarly=true;
                    notes.Add(L.T("recovery.videoLengthMismatch"));
                }
            }
            if(timingDamaged)notes.Add(L.T("recovery.videoTimingDamaged"));
            else if(fixedVideo is {Cadence:null}&&videoStatus==RecoveryVideoStatus.Verified)
            {
                notes.Add(L.T("recovery.videoTimingUnverified"));
                videoStatus=RecoveryVideoStatus.Unverified;
            }
            if(videoTailWarning&&(videoStatus!=RecoveryVideoStatus.Verified||!lengthVerified||
                expectedVideoPackets is null||expectedVideoPackets!=completion?.Packets))
                sourceEndedEarly=true;
            if(sourceEndedEarly)notes.Add(L.T("recovery.partial"));
            if(((videoOnlyFallback||retryRaw)&&videoStatus!=RecoveryVideoStatus.Verified)||
                (retryRaw&&(!lengthVerified||timingDamaged)))
                throw new IOException(L.T("recovery.failed")+"\n"+string.Join("\n",notes));
            ct.ThrowIfCancellationRequested();
            return new(final.Commit(),notes.ToArray(),videoStatus,layoutWarning,omitted,timingWarning,audioDamaged,sourceEndedEarly,hdr10PlusWarning)
            {Hdr10PlusVideoPath=usingTagged?preferred:null,VideoTimingDamaged=timingDamaged};

            async Task<StagedRecordingOutput?> CorrectVideoTail(string source,(double LastPts,double End) original)
            {
                var recovered=await ReadTimeline(staged.Path,"a:0",ct).ConfigureAwait(false);
                if(recovered is null)throw new IOException(L.T("recovery.failed"));
                if(recovered.Value.End>=audioEnds.Values.Max()-.002)return null;
                var corrected=new StagedRecordingOutput(output,CreateTemporaryFile(folder,extension+".partial"));
                try
                {
                    var args=new List<string>{"-hide_banner","-nostdin","-v","error","-y"};
                    if(restoreMastering)HdrRecordingOptions.AddHdr10PlusMasteringDisplay(args);
                    args.AddRange([..VideoInputOptions(source),"-i",source,"-i",staged.Path,
                        "-map","0:v:0","-map","1:a:0","-c","copy"]);
                    double end=Math.Max(webcamEnd,recovered.Value.End);
                    if(restoredBlackTail||end>original.End)HoldLastFrame(args,original.LastPts,end,exact:restoredBlackTail);
                    args.AddRange(["-f","matroska",corrected.Path]);
                    var result=await Run(RecordingSession.Ffmpeg,args,ct).ConfigureAwait(false);
                    if(result.Code!=0)throw new IOException(L.T("recovery.failed")+"\n"+result.Error);
                    await VerifyOutputPackets(corrected.Path,video:true,audio:true,ct).ConfigureAwait(false);
                    return corrected;
                }
                catch{corrected.Dispose();throw;}
            }

            Task<JsonElement?> VerifyMux((int Code,string Output,string Error) result)
            {
                if(result.Code!=0)throw new IOException(L.T("recovery.failed")+"\n"+result.Error);
                return VerifyOutputPackets(staged.Path,video is not null,audio.Count>0,ct);
            }
            async Task RebuildWebcamVideo(string source,double lastPts,double blank)
            {
                using var writer=CreateTemporaryFile(folder,".webcam-video.mkv");
                string rebuilt=writer.Name;
                privateFiles.Add(rebuilt);
                await RestoreWebcamBlackTail(source,rebuilt,lastPts,blank,ct);
                video=rebuilt;videoTiming=await ReadTimeline(rebuilt,"v:0",ct);
            }

            async Task<(int Code,string Output,string Error)> Mux(bool copy,bool tolerateAudioErrors=false)
            {
                var result=await MuxTracks(copy,tolerateAudioErrors);
                if(spliceFallback is not {} fallback||AudioInputDamaged(result.Error))return result;
                // Validate the splice time after the final container applies its
                // timestamp rules. Retry from the original if joining failed.
                var saved=result.Code==0?await ReadTimeline(staged.Path,"v:0",ct):null;
                double end=Math.Max(webcamEnd,audioEnds.Values.DefaultIfEmpty().Max());
                if(saved is {} actual&&videoTiming is {} expected&&
                    Math.Abs(actual.LastPts-expected.LastPts)<=.002&&
                    Math.Abs(actual.End-Math.Max(end,expected.LastPts+.001))<=.002)return result;
                spliceFallback=null;
                await RebuildWebcamVideo(fallback.Video,fallback.LastPts,fallback.Blank);
                return await MuxTracks(copy,tolerateAudioErrors);
            }

            async Task<(int Code,string Output,string Error)> MuxTracks(bool copy,bool tolerateAudioErrors)
            {
                var args=new List<string>{"-hide_banner","-nostdin","-v","warning","-y"};
                if(copy)args.AddRange(["-xerror","-abort_on","empty_output_stream"]);
                if(tolerateAudioErrors)args.AddRange(["-max_error_rate","1"]);
                if(restoreMastering)HdrRecordingOptions.AddHdr10PlusMasteringDisplay(args);
                if(video is not null)args.AddRange([..VideoInputOptions(video),"-i",video]);
                if(copy)args.AddRange(["-err_detect","explode"]);
                RecordingAudioTrack.AddInputs(args,audio);
                if(video is not null)
                {
                    args.AddRange(["-map","0:v:0","-c:v","copy"]);
                    double end=Math.Max(webcamEnd,audioEnds.Values.DefaultIfEmpty().Max());
                    if(videoTiming is {} timing&&(restoredBlackTail||!webcamTimingInvalid&&end>timing.End))
                        HoldLastFrame(args,timing.LastPts,end,exact:restoredBlackTail);
                }
                if(audio.Count==0)args.Add("-an");
                else if(copy)args.AddRange(["-map","1:a:0","-c:a","copy"]);
                else
                {
                    int rate=audioRates.Values.Where(rate=>rate>0).DefaultIfEmpty(48000).Max();
                    if(!lossless)
                    {
                        int[] aacRates=[7350,8000,11025,12000,16000,22050,24000,32000,44100,48000,64000,88200,96000];
                        rate=Array.Find(aacRates,legal=>legal>=rate) is >0 and var supported?supported:aacRates[^1];
                    }
                    RecordingAudioTrack.MapPcm(args,audio,first:video is null?0:1,output:layout,allowLayoutGuess:true,sampleRate:rate);
                    args.AddRange(["-ar",rate.ToString(CultureInfo.InvariantCulture)]);
                    if(losslessCodec=="FLAC")args.AddRange(["-c:a","flac","-sample_fmt","s16"]);
                    else if(losslessCodec=="PCM")args.AddRange(["-c:a","pcm_s16le"]);
                    else if(lossless)
                    {
                        string codec=video is null?"pcm_s24le":layout?.Channels>8?"wavpack":"flac";
                        args.AddRange(["-c:a",codec]);
                    }
                    else
                    {
                        int channels=layout?.Channels??1;
                        int bitrate=(int)Math.Min(RecoveryAacKbps,6L*rate*channels/1000);
                        args.AddRange(["-c:a","aac","-b:a",Math.Max(1,bitrate)+"k"]);
                    }
                    if(layout is {} outputLayout)args.AddRange(["-ch_layout",outputLayout.Argument]);
                    if(extension==".wav")args.AddRange(["-rf64","auto"]);
                }
                args.AddRange(["-f",video is not null?"matroska":extension switch{".wav"=>"wav",".flac"=>"flac",_=>"mp4"},staged.Path]);
                // Decode the source audio in the same demux pass that copies
                // its packets. Only publish the copy after strict decoding succeeds.
                if(copy)args.AddRange(["-map","1:a:0","-c:a","pcm_f32le","-f","null","-"]);
                var result=await Run(RecordingSession.Ffmpeg,args,ct).ConfigureAwait(false);
                if(SourceEndedPrematurely(result.Error))
                {
                    // A truncated MKV seek index can trigger EOF even when all
                    // expected frames survive the remux. Check the output length.
                    if(video is not null&&audio.Count==0&&completion is not null)videoTailWarning=true;
                    else sourceEndedEarly=true;
                }
                return result;
            }
        }
        finally
        {
            foreach(string path in privateFiles)try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
