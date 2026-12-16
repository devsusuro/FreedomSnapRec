using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading.Channels;

namespace FreedomSnapRec;

internal static class Hdr10PlusOutput
{
    static readonly byte[] StartCode=[0,0,0,1];

    internal static void WriteMetadata(BinaryWriter writer,byte[] data)
    {
        writer.Write((byte)data.Length);
        writer.Write(data);
    }

    internal static async Task AnalyzeRecording(string video,string metadata,Size size)
    {
        string chroma=await ProbeChroma(video,size);
        using var decoder=Start(["-v","error","-xerror","-i",video,"-map","0:v:0","-an","-c:v","rawvideo",
            "-pix_fmt",$"yuv{chroma}p10le","-fps_mode","passthrough","-f","rawvideo","pipe:1"],stdout:true);
        var errors=decoder.StandardError.ReadToEndAsync();
        try
        {
            var analysis=new Hdr10PlusMetadata();
            byte[] frame=new byte[HdrColorPipeline.FrameBytes(size,chroma)];
            using var writer=new BinaryWriter(new FileStream(metadata,FileMode.Truncate,FileAccess.Write,FileShare.ReadWrite));
            Stream raw=decoder.StandardOutput.BaseStream;
            while(await raw.ReadAsync(frame.AsMemory(0,1))!=0)
            {
                await raw.ReadExactlyAsync(frame.AsMemory(1));
                WriteMetadata(writer,analysis.Analyze(frame,size,chroma:chroma));
            }
            await Check(decoder,errors);
        }
        finally{Stop(decoder);}
    }

    static async Task<string> ProbeChroma(string video,Size size)
    {
        using var probe=Start(["-v","error","-select_streams","v:0","-show_entries",
            "stream=width,height,pix_fmt","-of","json",video],stdout:true,executable:ToolPaths.Ffprobe);
        var output=probe.StandardOutput.ReadToEndAsync();
        await Check(probe,probe.StandardError.ReadToEndAsync());
        using var properties=JsonDocument.Parse(await output);
        var streams=properties.RootElement.GetProperty("streams");
        if(streams.GetArrayLength()!=1)throw new InvalidDataException("Missing HDR10+ analysis video stream.");
        var stream=streams[0];
        if(stream.GetProperty("width").GetInt32()!=size.Width||stream.GetProperty("height").GetInt32()!=size.Height)
            throw new InvalidDataException("HDR10+ analysis dimensions do not match the video stream.");
        string format=stream.GetProperty("pix_fmt").GetString()??"";
        return format switch
        {
            _ when format.StartsWith("yuv444",StringComparison.Ordinal)||format.StartsWith("yuvj444",StringComparison.Ordinal)||
                format.StartsWith("gbr",StringComparison.Ordinal)||format is "p410le" or "p412le" or "p416le"=>"444",
            _ when format.StartsWith("yuv422",StringComparison.Ordinal)||format.StartsWith("yuvj422",StringComparison.Ordinal)||
                format is "p210le" or "p212le" or "p216le"=>"422",
            _ when format.StartsWith("yuv420",StringComparison.Ordinal)||format.StartsWith("yuvj420",StringComparison.Ordinal)||
                format is "p010le" or "p012le" or "p016le"=>"420",
            _=>throw new InvalidDataException($"Unsupported HDR10+ analysis pixel format: {format}.")
        };
    }

    internal static async Task<long> InsertRecorded(string video,string metadata,string output,Settings settings)
    {
        if(settings.Codec!="HEVC"||H265BFrames.Value(settings)>0)
        {
            return await Task.Run(()=>
            {
                using var frames=new Hdr10PlusFrameMetadata(metadata);
                using var input=File.OpenRead(video);
                using var destination=new FileStream(output,FileMode.Truncate,FileAccess.Write,FileShare.ReadWrite);
                InsertMatroska(input,destination,settings.Codec,settings.Fps,frames);
                return frames.Used;
            });
        }
        using var reader=new BinaryReader(new FileStream(metadata,FileMode.Open,FileAccess.Read,FileShare.ReadWrite));
        byte[]? Next()
        {
            if(reader.BaseStream.Position==reader.BaseStream.Length)return null;
            var data=reader.ReadBytes(reader.ReadByte());
            if(data.Length!=49)throw new InvalidDataException("Invalid HDR10+ frame metadata.");
            return data;
        }
        using var extractor=Start(["-v","error","-xerror","-i",video,"-map","0:v:0","-an","-c:v","copy",
            "-bsf:v","hevc_mp4toannexb","-f","hevc","pipe:1"],stdout:true);
        var errors=extractor.StandardError.ReadToEndAsync();
        try
        {
            long packets=await Mux(extractor.StandardOutput.BaseStream,output,settings.Fps,Next);
            await Check(extractor,errors);
            return packets;
        }
        finally{Stop(extractor);}
    }

    internal static async Task<long> InsertLive(Stream encoded,string output,int fps,ChannelReader<byte[]> metadata)
    {
        using(encoded)return await Mux(encoded,output,fps,()=>
        {
            if(!metadata.WaitToReadAsync().AsTask().GetAwaiter().GetResult())return null;
            return metadata.TryRead(out var data)?data:null;
        });
    }

    internal static async Task<long> InsertLiveReordered(Stream encoded,string output,Settings settings,ChannelReader<byte[]> metadata)
    {
        using(encoded)
        {
            Task<long> Insert(Stream input)=>Task.Run(()=>
            {
                using var frames=new Hdr10PlusFrameMetadata(metadata);
                using var destination=new FileStream(output,FileMode.Truncate,FileAccess.Write,FileShare.ReadWrite);
                InsertMatroska(input,destination,settings.Codec,settings.Fps,frames);
                return frames.Used;
            });
            if(!HdrRecordingOptions.LiveUsesNut(settings))return await Insert(encoded);

            // libaom's stream parameters must be demuxed before the non-seekable
            // Matroska muxer can write all of its AV1 packets.
            using var remux=Start(["-v","error","-xerror","-probesize","4096","-analyzeduration","1","-fpsprobesize","0",
                "-f","nut","-i","pipe:0","-map","0:v:0","-c:v","copy",
                "-f","matroska","-live","1","-cluster_time_limit","250","-cluster_size_limit","8388608","-flush_packets","1","pipe:1"],stdin:true,stdout:true);
            var errors=remux.StandardError.ReadToEndAsync();
            async Task Feed()
            {
                using var input=remux.StandardInput.BaseStream;
                await encoded.CopyToAsync(input);
            }
            var feed=Feed();
            try
            {
                long packets=await Insert(remux.StandardOutput.BaseStream);
                await feed;
                await Check(remux,errors);
                return packets;
            }
            finally
            {
                Stop(remux);
                encoded.Dispose();
                try{await feed;}catch(Exception error)when(error is IOException or ObjectDisposedException){ }
            }
        }
    }

    static void InsertMatroska(Stream encoded,Stream output,string codec,int fps,Hdr10PlusFrameMetadata frames)
    {
        if(codec=="HEVC")HdrMatroskaMetadata.InsertHevcPlus(encoded,output,fps,frames.Get,frames.Complete);
        else HdrMatroskaMetadata.InsertHdr10Plus(encoded,output,codec,fps,frames.Get,frames.Complete);
    }

    static string[] MuxArgs(string output,int fps)=>
        ["-v","error","-xerror","-y","-fflags","+genpts","-r",fps.ToString(System.Globalization.CultureInfo.InvariantCulture),
         "-probesize","32768","-analyzeduration","1","-fpsprobesize","0",
         "-f","hevc","-i","pipe:0","-map","0:v:0","-c:v","copy","-cluster_time_limit","250","-flush_packets","1",output];

    static async Task<long> Mux(Stream input,string output,int fps,Func<byte[]?> next)
    {
        using var muxer=Start(MuxArgs(output,fps),stdin:true);
        var errors=muxer.StandardError.ReadToEndAsync();
        try
        {
            Exception? transferFailure=null;
            long packets=0;
            try
            {
                packets=await Task.Run(()=>
                {
                    using var bufferedInput=new BufferedStream(input,64*1024);
                    using var outputPipe=muxer.StandardInput.BaseStream;
                    return Insert(bufferedInput,outputPipe,next);
                });
            }
            catch(Exception error){transferFailure=error;}
            await Check(muxer,errors);
            if(transferFailure is not null)ExceptionDispatchInfo.Throw(transferFailure);
            return packets;
        }
        finally{Stop(muxer);}
    }

    // The HEVC HDR10+ path uses no B-frames, so first slices follow presentation order.
    static long Insert(Stream input,Stream output,Func<byte[]?> next)
    {
        using var unit=new MemoryStream();
        bool seenStart=false;
        int zeros=0;long frames=0;
        void FlushNal()
        {
            if(unit.Length<2)throw new InvalidDataException("Invalid HEVC NAL unit.");
            var nal=unit.GetBuffer().AsSpan(0,(int)unit.Length);
            int type=(nal[0]>>1)&63;
            if(type<32&&nal.Length>=3&&(nal[2]&128)!=0)
            {
                byte[] metadata=next()??throw new InvalidDataException("Missing HDR10+ frame metadata.");
                output.Write(Hdr10PlusMetadata.HevcNal(metadata));
                frames++;
            }
            output.Write(StartCode);
            output.Write(nal);
            unit.SetLength(0);
        }
        byte[] block=new byte[64*1024],zeroBlock=new byte[256];
        int count;
        while((count=input.Read(block))!=0)
        {
            int offset=0;
            while(offset<count)
            {
                byte value=block[offset];
                if(value==0){zeros++;offset++;continue;}
                // A start code may span reads. Keep its zeros until the
                // following byte establishes whether they belong to the NAL.
                if(value==1&&zeros>=2)
                {
                    if(seenStart)FlushNal();
                    seenStart=true;zeros=0;offset++;continue;
                }
                if(!seenStart)throw new InvalidDataException("Missing HEVC Annex B start code.");
                while(zeros>0)
                {
                    int length=Math.Min(zeros,zeroBlock.Length);
                    unit.Write(zeroBlock.AsSpan(0,length));zeros-=length;
                }
                var remaining=block.AsSpan(offset,count-offset);
                int nextZero=remaining.IndexOf((byte)0);
                int dataLength=nextZero<0?remaining.Length:nextZero;
                unit.Write(remaining[..dataLength]);offset+=dataLength;
            }
        }
        if(seenStart)FlushNal();
        if(frames==0||next() is not null)throw new InvalidDataException("HDR10+ frame count does not match the video stream.");
        return frames;
    }

    static Process Start(IEnumerable<string> arguments,bool stdin=false,bool stdout=false,string? executable=null)
    {
        var info=new ProcessStartInfo(executable??RecordingSession.Ffmpeg)
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,
            RedirectStandardInput=stdin,RedirectStandardOutput=stdout
        };
        foreach(string arg in arguments)info.ArgumentList.Add(arg);
        return Process.Start(info)??throw new IOException(L.T("ui.147"));
    }

    static async Task Check(Process process,Task<string> errors)
    {
        await process.WaitForExitAsync();
        string log=await errors.ConfigureAwait(false);
        if(FinalRecordingMux.FailedErrorOnly(process.ExitCode,log))throw new IOException(log);
    }

    static void Stop(Process process)
    {
        if(!process.HasExited)process.Kill();
    }
}
