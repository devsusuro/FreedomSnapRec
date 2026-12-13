using System.Globalization;

namespace FreedomSnapRec;

internal readonly record struct RecordingAudioTrack(string Path,long OffsetFrames=0,int SampleRate=0,AudioChannelLayout? Layout=null,bool Encoded=false)
{
    internal const string OffsetChunk="srOf";

    // AVI and some Matroska readers need audio starting at zero to play
    // the leading video interval correctly, especially for sparse VFR video.
    internal bool CanCopy(string? videoContainer)=>Encoded&&(OffsetFrames==0||videoContainer is "mp4" or "webm");
    double OffsetSeconds=>OffsetFrames==0?0:OffsetFrames/(double)SampleRate;

    internal static void AddInputs(List<string> args,IReadOnlyList<RecordingAudioTrack> tracks,double trimSeconds=0,string? videoContainer=null)
    {
        foreach(var track in tracks)
        {
            double trim=trimSeconds-track.OffsetSeconds;
            if(trim>0)args.AddRange(["-ss",trim.ToString("F6",CultureInfo.InvariantCulture)]);
            if(trim<0&&track.CanCopy(videoContainer))
                args.AddRange(["-itsoffset",(-trim).ToString("F6",CultureInfo.InvariantCulture)]);
            args.AddRange(["-i",track.Path]);
        }
    }

    internal static void MapPcm(List<string> args,IReadOnlyList<RecordingAudioTrack> tracks,int first,
        double trimSeconds=0,AudioChannelLayout? output=null,bool allowLayoutGuess=false,int sampleRate=0)
    {
        var delays=tracks.Select(track=>
        {
            // FFmpeg may resample before adelay. Use time so the offset does
            // not depend on the rate negotiated for this filter.
            double milliseconds=(track.OffsetSeconds-trimSeconds)*1000;
            return milliseconds>0?$"adelay={milliseconds.ToString("F6",CultureInfo.InvariantCulture)}:all=1":"";
        }).ToArray();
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
