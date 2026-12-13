namespace FreedomSnapRec;

internal readonly record struct RecordingAudioInfo(AudioChannelLayout Layout,long LiveOffsetFrames,int SampleRate)
{
    internal const string Extension=".audio-layout";
    internal const string Suffix=".source"+Extension;
    internal const string AacBitrateTag="SNAPREC_AAC_KBPS";
    internal const string OffsetTag="SNAPREC_AUDIO_START_FRAME";
    internal const string ClockRateTag="SNAPREC_AUDIO_CLOCK_RATE";

    internal void Write(string path)
    {
        using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read);
        using var writer=new BinaryWriter(file);
        writer.Write("SRA1"u8);
        writer.Write(Layout.Mask);
        writer.Write(LiveOffsetFrames);
        writer.Write(SampleRate);
    }

    internal static RecordingAudioInfo Read(Stream file)
    {
        using var reader=new BinaryReader(file,System.Text.Encoding.UTF8,leaveOpen:true);
        if(file.Length!=20||!reader.ReadBytes(4).AsSpan().SequenceEqual("SRA1"u8))
            throw new InvalidDataException(L.T("recovery.audioLayoutInvalid"));
        var info=new RecordingAudioInfo(new(reader.ReadUInt32()),reader.ReadInt64(),reader.ReadInt32());
        if(!AudioChannelLayout.Supports("PCM",info.Layout)||info.SampleRate is <22050 or >48000||
            info.LiveOffsetFrames<0||info.LiveOffsetFrames>long.MaxValue/TimeSpan.TicksPerSecond)
            throw new InvalidDataException(L.T("recovery.audioLayoutInvalid"));
        return info;
    }
}
