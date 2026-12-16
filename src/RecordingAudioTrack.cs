using System.Globalization;

namespace FreedomSnapRec;

internal readonly record struct RecordingAudioTrack(string Path,long OffsetFrames=0,int SampleRate=0,AudioChannelLayout? Layout=null,bool Encoded=false)
{
    internal const string OffsetChunk="srOf";

    // AVI and some Matroska readers need audio starting at zero to play
    // the leading video interval correctly, especially for sparse VFR video.
    internal bool CanCopy(string? videoContainer)=>Encoded&&(OffsetFrames==0||videoContainer is "mp4" or "webm");
    double OffsetSeconds=>OffsetFrames==0?0:OffsetFrames/(double)SampleRate;

    // An offset live track is decoded instead of copied for MKV. Its first
    // decoded timestamp can be negative and shift the entire mux by 6 ms.
    static bool NormalizeLateOpus(IReadOnlyList<RecordingAudioTrack> tracks,Settings settings,string? videoContainer)=>
        videoContainer=="mkv"&&settings.AudioCodec=="Opus"&&settings.SampleRate==24000&&
        settings.AudioCompressionTiming=="During"&&tracks.Count==1&&tracks[0].Encoded&&tracks[0].OffsetFrames>0;

    internal static async Task AddRecordingInputs(List<string> args,IReadOnlyList<RecordingAudioTrack> tracks,
        Settings settings,string? videoContainer,double trimSeconds=0)
    {
        // A 24 kHz Opus MKA can report a positive start time even though its
        // first packet already includes codec pre-roll. FFmpeg subtracts that
        // start on copy. Undo it for this input only, never the video clock.
        double correction=0;
        if(videoContainer is "mp4" or "webm" or "mkv" && settings.AudioCodec=="Opus" && settings.SampleRate==24000 &&
            tracks.Count==1 && tracks[0].CanCopy(videoContainer))
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                var probe=await RecordingRecovery.Run(ToolPaths.Ffprobe,["-v","error","-show_entries","format=start_time",
                    "-of","default=noprint_wrappers=1:nokey=1",tracks[0].Path],timeout.Token).ConfigureAwait(false);
                if(FinalRecordingMux.FailedErrorOnly(probe.Code,probe.Error))throw new IOException(probe.Error);
                if(double.TryParse(probe.Output.Trim(),NumberStyles.Float,CultureInfo.InvariantCulture,out double start)
                    &&double.IsFinite(start)&&start>0)correction=start;
            }
            catch(OperationCanceledException)when(timeout.IsCancellationRequested)
            {throw new TimeoutException(L.T("recording.muxTimeout"));}
        }
        // In this path trim decoded audio relative to its own origin. Seeking
        // the MKA first would already discard samples using its container start.
        AddInputs(args,tracks,NormalizeLateOpus(tracks,settings,videoContainer)?0:trimSeconds,videoContainer,correction);
    }

    internal static void AddInputs(List<string> args,IReadOnlyList<RecordingAudioTrack> tracks,double trimSeconds=0,
        string? videoContainer=null,double copyCorrection=0)
    {
        foreach(var track in tracks)
        {
            double trim=trimSeconds-track.OffsetSeconds;
            if(trim>0)args.AddRange(["-ss",trim.ToString("F6",CultureInfo.InvariantCulture)]);
            double delay=Math.Max(0,-trim)+copyCorrection;
            if(delay>0&&track.CanCopy(videoContainer))
                args.AddRange(["-itsoffset",delay.ToString("F6",CultureInfo.InvariantCulture)]);
            args.AddRange(["-i",track.Path]);
        }
    }

    internal static void MapRecordingPcm(List<string> args,IReadOnlyList<RecordingAudioTrack> tracks,int first,
        Settings settings,string? videoContainer,AudioChannelLayout output,double trimSeconds=0)
    {
        if(!NormalizeLateOpus(tracks,settings,videoContainer))
        {
            MapPcm(args,tracks,first,trimSeconds,output,sampleRate:settings.SampleRate);
            return;
        }
        double delay=tracks[0].OffsetSeconds-trimSeconds;
        const string origin="asetpts=PTS-STARTPTS";
        string timing=origin;
        if(delay>0)timing+=","+DelayFilter(delay);
        else if(delay<0)timing+=",atrim=start="+(-delay).ToString("F6",CultureInfo.InvariantCulture)+","+origin;
        Map(args,[tracks[0].Layout],first,output,[timing]);
    }

    // FFmpeg may resample before adelay. Use time so the offset does not
    // depend on the rate negotiated for this filter.
    static string DelayFilter(double seconds)=>seconds>0?
        $"adelay={(seconds*1000).ToString("F6",CultureInfo.InvariantCulture)}:all=1":"";

    internal static void MapPcm(List<string> args,IReadOnlyList<RecordingAudioTrack> tracks,int first,
        double trimSeconds=0,AudioChannelLayout? output=null,bool allowLayoutGuess=false,int sampleRate=0)
    {
        var delays=tracks.Select(track=>DelayFilter(track.OffsetSeconds-trimSeconds)).ToArray();
        Map(args,tracks.Select(track=>track.Layout).ToArray(),first,output,delays,allowLayoutGuess,sampleRate);
    }

    internal static void Map(List<string> args,IReadOnlyList<AudioChannelLayout?> inputs,int first,
        AudioChannelLayout? output,string[]? delays=null,bool allowLayoutGuess=false,int sampleRate=0)
    {
        var graph=new System.Text.StringBuilder();
        var labels=new string[inputs.Count];
        for(int index=0;index<inputs.Count;index++)
        {
            string input=$"{first+index}:a:0";
            string delay=delays?[index]??"";
            string routing=output is {} layout?layout.RoutingFilter(inputs[index],allowLayoutGuess):"";
            string filter=delay.Length==0?routing:routing.Length==0?delay:routing+","+delay;
            // amix otherwise negotiates its rate from the first input.
            if(inputs.Count>1&&sampleRate>0)
                filter=$"aresample={sampleRate}"+(filter.Length==0?"":","+filter);
            if(inputs.Count==1)
            {
                args.AddRange(["-map",input]);
                if(filter.Length>0)args.AddRange(["-af",filter]);
                return;
            }
            labels[index]=$"[{input}]";
            if(filter.Length==0)continue;
            graph.Append($"{labels[index]}{filter}[audio{index}];");
            labels[index]=$"[audio{index}]";
        }
        foreach(string label in labels)graph.Append(label);
        graph.Append($"amix=inputs={inputs.Count}:duration=longest:normalize=0[mixed]");
        args.AddRange(["-filter_complex",graph.ToString(),"-map","[mixed]"]);
    }
}
