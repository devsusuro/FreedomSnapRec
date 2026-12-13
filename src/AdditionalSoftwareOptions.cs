namespace FreedomSnapRec;
internal static class UtVideoOptions
{
    internal static string Predictor(string value)=>value is "none" or "median"?value:"left";
    internal static int Slices(int value)=>value is >=0 and <=256?value:0;
    internal static List<string> Build(Settings s)
    {
        int slices=Slices(s.UtVideoSlices);if(slices>RecordingPadding.EncodedSize(s.Area.Size).Height)throw new InvalidOperationException(L.T("utvideo.sliceHeight"));
        var args=new List<string>{"-c:v","utvideo","-pred",Predictor(s.UtVideoPredictor),"-pix_fmt","gbrp"};if(slices>0)args.AddRange(["-slices",slices.ToString()]);return args;
    }
}
internal static class Vp9Options
{
    internal static string Deadline(string value)=>value=="good"?"good":"realtime";
    internal static int Speed(int value)=>value is >=0 and <=8?value:6;
    internal static int EffectiveSpeed(Settings s)=>Math.Min(Speed(s.Vp9Speed),Deadline(s.Vp9Deadline)=="good"?5:8);
    internal static int Lookahead(Settings s)=>Deadline(s.Vp9Deadline)=="good"?Math.Clamp(s.Vp9Lookahead,0,25):0;
    // VP9 columns require at least four 64px superblocks; rows use up to four partitions.
    internal static int Columns(Settings s){if(s.Vp9TileColumns<0)return -1;int max=0;int blocks=(RecordingPadding.EncodedSize(s.Area.Size).Width+63)/64;while(max<6&&(1<<(max+1))*4<=blocks)max++;return Math.Min(Math.Clamp(s.Vp9TileColumns,0,6),max);}
    internal static int Rows(Settings s){if(s.Vp9TileRows<0)return -1;int max=0;int blocks=(RecordingPadding.EncodedSize(s.Area.Size).Height+63)/64;while(max<2&&(1<<(max+1))<=blocks)max++;return Math.Min(Math.Clamp(s.Vp9TileRows,0,2),max);}
    internal static void Validate(Settings s)
    {
        if(s.Codec=="VP9"&&s.Mode!="소리만"&&s.CaptureTarget is not ("Audio" or "Webcam")&&(s.EncodingMode!="Direct"||s.DirectEncoder!="CPU"||s.Container is not ("mp4" or "mkv" or "webm")))throw new InvalidOperationException(L.T("vp9.required"));
    }
    internal static List<string> Build(Settings s)
    {
        Validate(s);int crf=Math.Clamp(63-Math.Clamp(s.Quality,0,100)*60/100,0,63);
        var args=new List<string>{"-c:v","libvpx-vp9","-b:v","0","-crf",crf.ToString(),"-deadline",Deadline(s.Vp9Deadline),"-cpu-used",EffectiveSpeed(s).ToString(),"-row-mt",s.Vp9RowMt?"1":"0","-lag-in-frames",Lookahead(s).ToString(),"-auto-alt-ref",Lookahead(s)>0?"1":"0","-vf","scale=in_range=full:out_range=tv:out_color_matrix=bt709","-colorspace","bt709","-color_primaries","bt709","-color_trc","bt709","-color_range","tv","-pix_fmt","yuv420p","-profile:v","0"};
        if(s.Vp9Hdr)
        {
            int filter=args.IndexOf("-vf");args.RemoveRange(filter,2);
            foreach(var pair in new[]{("-colorspace","bt2020nc"),("-color_primaries","bt2020"),("-color_trc","smpte2084"),("-pix_fmt",HdrChromaOptions.Planar(s)),("-profile:v",HdrChromaOptions.Effective(s)=="420"?"2":"3")})args[args.IndexOf(pair.Item1)+1]=pair.Item2;
        }
        if(LosslessOptions.UsesVideoLossless(s))
        {
            args[args.IndexOf("-crf")+1]="0";
            args.AddRange(["-lossless","1"]);
        }
        else if(QpRangeOptions.Requested(s))
        {
            var (min,max)=QpRangeOptions.Bounds(s);
            args[args.IndexOf("-crf")+1]=Math.Clamp(crf,min,max).ToString();
            args.AddRange(QpRangeOptions.Limits(min,max));
        }
        if(Columns(s)>=0)args.AddRange(["-tile-columns",Columns(s).ToString()]);if(Rows(s)>=0)args.AddRange(["-tile-rows",Rows(s).ToString()]);
        if(s.KeyframeInterval>0)KeyframeOptions.Add(args,s);
        args.AddRange(s.FixedFps?new[]{"-fps_mode","cfr","-r",s.Fps.ToString(),"-enc_time_base:v","1:"+s.Fps}:new[]{"-fps_mode","passthrough","-enc_time_base:v","1:10000"});return args;
    }
}
internal static class AdditionalSoftwareOptions
{
    internal static string Identity(Settings s)=>$"{UtVideoOptions.Predictor(s.UtVideoPredictor)}|{UtVideoOptions.Slices(s.UtVideoSlices)}|{Vp9Options.Deadline(s.Vp9Deadline)}|{Vp9Options.Speed(s.Vp9Speed)}|{s.Vp9RowMt}|{s.Vp9TileColumns}|{s.Vp9TileRows}|{s.Vp9Lookahead}|{s.Vp9Hdr}|{s.Vp9HdrChroma}";
    internal static void Copy(Settings from,Settings to){to.UtVideoPredictor=UtVideoOptions.Predictor(from.UtVideoPredictor);to.UtVideoSlices=UtVideoOptions.Slices(from.UtVideoSlices);to.Vp9Hdr=from.Vp9Hdr;to.Vp9HdrChroma=from.Vp9HdrChroma;if(from.Codec=="VP9")to.HdrConversionGpu=from.HdrConversionGpu;to.Vp9Deadline=Vp9Options.Deadline(from.Vp9Deadline);to.Vp9Speed=Vp9Options.Speed(from.Vp9Speed);to.Vp9RowMt=from.Vp9RowMt;to.Vp9TileColumns=Math.Clamp(from.Vp9TileColumns,-1,6);to.Vp9TileRows=Math.Clamp(from.Vp9TileRows,-1,2);to.Vp9Lookahead=Math.Clamp(from.Vp9Lookahead,0,25);}
}
