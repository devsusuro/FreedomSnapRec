namespace FreedomSnapRec;

internal readonly record struct RecordingAudioInfo(AudioChannelLayout Layout,long LiveOffsetFrames,int SampleRate,string? LosslessCodec=null)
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
        // Lossy recordings keep the original format so older versions can still recover them.
        writer.Write(LosslessCodec is null?"SRA1"u8:"SRA2"u8);
        writer.Write(Layout.Mask);
        writer.Write(LiveOffsetFrames);
        writer.Write(SampleRate);
        if(LosslessCodec is not null)writer.Write((byte)(LosslessCodec=="FLAC"?2:1));
    }

    internal static RecordingAudioInfo Read(Stream file)
    {
        using var reader=new BinaryReader(file,System.Text.Encoding.UTF8,leaveOpen:true);
        var header=reader.ReadBytes(4).AsSpan();
        bool lossless=file.Length==21&&header.SequenceEqual("SRA2"u8);
        if(!lossless&&(file.Length!=20||!header.SequenceEqual("SRA1"u8)))
            throw new InvalidDataException(L.T("recovery.audioLayoutInvalid"));
        var info=new RecordingAudioInfo(new(reader.ReadUInt32()),reader.ReadInt64(),reader.ReadInt32());
        if(lossless)info=info with{LosslessCodec=reader.ReadByte() switch{1=>"PCM",2=>"FLAC",_=>throw new InvalidDataException(L.T("recovery.audioLayoutInvalid"))}};
        if(!AudioChannelLayout.Supports("PCM",info.Layout)||info.SampleRate is <22050 or >48000||
            info.LiveOffsetFrames<0||info.LiveOffsetFrames>long.MaxValue/TimeSpan.TicksPerSecond)
            throw new InvalidDataException(L.T("recovery.audioLayoutInvalid"));
        return info;
    }
}
