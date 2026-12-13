namespace FreedomSnapRec;
internal static class Mp4OutputOptions
{
    // This setting affects final video MP4 files only, not recording sources or audio-only M4A.
    internal static void Add(List<string> args,Settings settings)
    {
        if(settings.Mp4FastStart&&settings.Container=="mp4"&&settings.Mode!="소리만"&&settings.CaptureTarget!="Audio")
            args.AddRange(new[]{"-movflags","+faststart"});
    }
}
