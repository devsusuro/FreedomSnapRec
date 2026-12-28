using System.Buffers;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;
using NAudio.Wave;

namespace FreedomSnapRec;

// WASAPI callbacks only enqueue PCM. Dedicated pipe writers feed an independent
// FFmpeg process, which resamples/mixes the devices and compresses a single track.
internal sealed class LiveAudioEncoder : IDisposable
{
    internal const long MemoryLimit = 64L * 1024 * 1024;
    static readonly Guid PcmSubtype=new("00000001-0000-0010-8000-00aa00389b71");
    static readonly Guid FloatSubtype=new("00000003-0000-0010-8000-00aa00389b71");
    readonly CancellationTokenSource cancellation = new();
    readonly NamedPipeServerStream[] pipes;
    readonly record struct PcmPacket(byte[] Buffer,int Count,bool Pooled);
    readonly Channel<PcmPacket>[] queues;
    readonly Task[] writers;
    readonly Process process;
    readonly Task<string> errors;
    readonly object failureGate = new();
    Exception? failure;
    long pendingBytes;
    bool disposed;
    internal string Path { get; }
    internal event Action<Exception>? Failed;

    internal LiveAudioEncoder(Settings settings, string path, IReadOnlyList<WaveFormat> formats)
        : this(settings,path,formats,AudioChannelLayout.Explicit(settings.Channels)) {}

    internal LiveAudioEncoder(Settings settings, string path, IReadOnlyList<WaveFormat> formats,AudioChannelLayout layout,
        long offsetFrames=0,int clockRate=0)
    {
        Path = path;AudioEncodingOptions.Validate(settings,false);
        if(formats.Count is < 1 or > 2) throw new ArgumentException(nameof(formats));
        pipes = new NamedPipeServerStream[formats.Count];
        queues = new Channel<PcmPacket>[formats.Count];
        writers = new Task[formats.Count];
        var args = new List<string>{"-hide_banner","-nostdin","-v","warning","-n"};
        Process? opened = null;
        try
        {
            var layouts=formats.Select(AudioChannelLayout.FromDevice).ToArray();
            for(int i=0;i<formats.Count;i++)
            {
                string name="FreedomSnapRecAudio_"+Guid.NewGuid().ToString("N");
                // The default pipe security lets every local account read; only this user's FFmpeg may connect.
                pipes[i]=new NamedPipeServerStream(name,PipeDirection.Out,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,0,65536);
                queues[i]=Channel.CreateUnbounded<PcmPacket>(new UnboundedChannelOptions{SingleReader=true,SingleWriter=false,AllowSynchronousContinuations=false});
                var format=formats[i];
                args.AddRange(["-thread_queue_size","32","-probesize","32","-analyzeduration","0","-f",RawFormat(format),
                    "-ar",format.SampleRate.ToString(),"-ac",format.Channels.ToString()]);
                if(layouts[i] is {} input)args.AddRange(["-ch_layout",input.Argument]);
                args.AddRange(["-i",@"\\.\pipe\"+name]);
            }
            RecordingAudioTrack.Map(args,layouts,first:0,layout,sampleRate:settings.SampleRate);
            args.Add("-vn");args.AddRange(AudioEncodingOptions.Build(settings,layout));
            if(settings.AudioCodec=="AAC")args.AddRange(["-metadata:s:a:0",$"{RecordingAudioInfo.AacBitrateTag}={settings.Bitrate}"]);
            if(settings.AudioCodec=="PCM"&&layout.NeedsRouting)
                args.AddRange(["-f","wav","-rf64","always","-flush_packets","1",path]);
            else
            {
                int rate=clockRate>0?clockRate:settings.AudioCodec=="Opus"?48000:settings.SampleRate;
                args.AddRange(["-metadata:s:a:0",$"{RecordingAudioInfo.OffsetTag}={offsetFrames}",
                    "-metadata:s:a:0",$"{RecordingAudioInfo.ClockRateTag}={rate}",
                    "-f","matroska","-cluster_time_limit","250","-flush_packets","1",path]);
            }
            using var tools=ToolPaths.Use(settings);
            var info=new ProcessStartInfo(RecordingSession.Ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
            foreach(string arg in args)info.ArgumentList.Add(arg);
            process=opened=Process.Start(info)??throw new IOException(L.T("audio.liveFailed"));
            errors=ReadTail(process.StandardError);_ = ReadTail(process.StandardOutput);
            for(int i=0;i<formats.Count;i++){int index=i;writers[i]=Task.Run(()=>Write(index));}
            _=MonitorExit();
        }
        catch
        {
            cancellation.Cancel();foreach(var pipe in pipes)pipe?.Dispose();
            try{if(opened is not null&&!opened.HasExited)opened.Kill(true);}catch(InvalidOperationException){}
            opened?.Dispose();cancellation.Dispose();throw;
        }
    }
    internal static string RawFormat(WaveFormat format)
    {
        var encoding=format.Encoding;
        if(format is WaveFormatExtensible extensible)
        {
            if(extensible.SubFormat==PcmSubtype)encoding=WaveFormatEncoding.Pcm;
            else if(extensible.SubFormat==FloatSubtype)encoding=WaveFormatEncoding.IeeeFloat;
        }
        if(encoding==WaveFormatEncoding.IeeeFloat&&format.BitsPerSample is 32 or 64)return format.BitsPerSample==32?"f32le":"f64le";
        if(encoding==WaveFormatEncoding.Pcm)return format.BitsPerSample switch{8=>"u8",16=>"s16le",24=>"s24le",32=>"s32le",_=>throw new NotSupportedException(L.T("audio.liveFormat",format.ToString()))};
        throw new NotSupportedException(L.T("audio.liveFormat",format.ToString()));
    }
    internal void Enqueue(int index,byte[] buffer,int count,int offset=0)
        =>EnqueueCore(index,buffer,count,offset,pooled:true);

    // This entry point only accepts initialized, immutable silence from Source.
    internal void EnqueueSilence(int index,byte[] silence,int count)
        =>EnqueueCore(index,silence,count,0,pooled:false);

    void EnqueueCore(int index,byte[] buffer,int count,int offset,bool pooled)
    {
        ThrowIfFailed();if(count==0)return;
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if(Interlocked.Add(ref pendingBytes,count)>MemoryLimit)
        {
            Interlocked.Add(ref pendingBytes,-count);
            var error=new IOException(L.T("audio.liveQueueFull"));Fail(error);throw error;
        }
        byte[]? copy=null;
        try
        {
            var data=buffer.AsSpan(offset,count);
            if(pooled)
            {
                copy=ArrayPool<byte>.Shared.Rent(count);
                data.CopyTo(copy);
            }
            if(!queues[index].Writer.TryWrite(new PcmPacket(copy??buffer,count,pooled)))throw new IOException(L.T("audio.liveFailed"));
            // Ownership passes to the pipe writer only after successful submission.
        }
        catch
        {
            if(copy is not null)ArrayPool<byte>.Shared.Return(copy);
            Interlocked.Add(ref pendingBytes,-count);
            throw;
        }
    }
    void Release(PcmPacket packet)
    {
        if(packet.Pooled)ArrayPool<byte>.Shared.Return(packet.Buffer);
        Interlocked.Add(ref pendingBytes,-packet.Count);
    }
    async Task Write(int index)
    {
        var queue=queues[index];
        try
        {
            await pipes[index].WaitForConnectionAsync(cancellation.Token).ConfigureAwait(false);
            await foreach(var packet in queue.Reader.ReadAllAsync(cancellation.Token).ConfigureAwait(false))
            {
                try{await pipes[index].WriteAsync(packet.Buffer.AsMemory(0,packet.Count),cancellation.Token).ConfigureAwait(false);}
                finally{Release(packet);}
            }
            await pipes[index].FlushAsync(cancellation.Token).ConfigureAwait(false);
        }
        catch(Exception e)when(e is IOException or OperationCanceledException or ObjectDisposedException)
        {if(!cancellation.IsCancellationRequested)Fail(e);}
        finally
        {
            queue.Writer.TryComplete();
            while(queue.Reader.TryRead(out var packet))Release(packet);
            pipes[index].Dispose();
        }
    }
    async Task MonitorExit()
    {
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            if(!cancellation.IsCancellationRequested&&(process.ExitCode!=0||queues.Any(q=>!q.Reader.Completion.IsCompleted)))
                Fail(new IOException(L.T("audio.liveFailed")+"\n"+await errors.ConfigureAwait(false)));
        }
        catch(Exception e)when(e is InvalidOperationException or ObjectDisposedException){}
    }
    void Fail(Exception error)
    {
        lock(failureGate){if(failure is not null)return;failure=error;}
        // A dead encoder must not leave a pipe waiting for a connection or a read.
        // Keep already written Matroska clusters for recovery and stop explicitly.
        cancellation.Cancel();
        foreach(var queue in queues)queue.Writer.TryComplete();
        foreach(var pipe in pipes)pipe.Dispose();
        try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}
        _=Task.Run(()=>Failed?.Invoke(error));
    }
    internal void ThrowIfFailed(){lock(failureGate){if(failure is not null)throw new IOException(L.T("audio.liveFailed"),failure);}}
    internal async Task CompleteAsync()
    {
        foreach(var queue in queues)queue.Writer.TryComplete();
        try
        {
            await Task.WhenAll(writers).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
            if(process.ExitCode!=0)throw new IOException(L.T("audio.liveFailed")+"\n"+await errors.ConfigureAwait(false));
            ThrowIfFailed();
        }
        catch{Dispose();throw;}
    }
    static async Task<string> ReadTail(StreamReader reader)
    {
        var result=new StringBuilder();char[] b=new char[4096];int n;
        while((n=await reader.ReadAsync(b))>0){result.Append(b,0,n);if(result.Length>65536)result.Remove(0,result.Length-65536);}return result.ToString();
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;cancellation.Cancel();
        foreach(var queue in queues)queue?.Writer.TryComplete();foreach(var pipe in pipes)pipe?.Dispose();
        try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}
        // Leave the cancellation source/process alive until their asynchronous readers finish.
        _=Task.Run(async()=>{try{await Task.WhenAll(writers);await process.WaitForExitAsync();await errors;}catch{}finally{process.Dispose();cancellation.Dispose();}});
    }
}
