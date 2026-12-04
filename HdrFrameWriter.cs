using System.Diagnostics;
namespace FreedomSnapRec;

// Shared HDR-only streaming/file lifecycle. Existing SDR sessions do not use it.
internal class HdrFrameWriter:IAsyncDisposable
{
    readonly Process process;readonly Task<string> stdout,stderr;readonly SemaphoreSlim gate=new(1,1);
    readonly string pending,encoded,output,ffmpeg,encoder;readonly Size size;readonly bool packP010,pack422,hlg;readonly string chroma;
    bool finishing,completed,failed,disposed;string finalizationLog="";
    internal int FramesWritten{get;private set;}
    internal string Log{get;private set;}="";
    internal IReadOnlyList<string> Arguments{get;}
    internal IReadOnlyList<string>? FinalizationArguments{get;}
    protected HdrFrameWriter(string ffmpeg,string output,Size size,string encoder,Func<string,List<string>> arguments,bool packP010=false,Func<string,string,List<string>>? finalize=null,bool fullChroma=false,string chroma="420",bool pack422=false,bool hlg=false)
    {
        chroma=fullChroma?"444":chroma;HdrColorPipeline.FrameBytes(size,chroma);this.size=size;this.encoder=encoder;this.packP010=packP010;this.chroma=chroma;this.pack422=pack422;this.hlg=hlg;this.ffmpeg=Path.GetFullPath(ffmpeg);this.output=Path.GetFullPath(output);
        if(File.Exists(this.output))throw new IOException("Output already exists: "+this.output);
        pending=Path.Combine(Path.GetDirectoryName(this.output)!,"."+Path.GetFileNameWithoutExtension(this.output)+".hdr-"+Guid.NewGuid().ToString("N")+Path.GetExtension(this.output));
        // AMF first writes Matroska to normalize its out-of-order parameter sets.
        // The optional finishing pass copies the video; it never re-encodes it.
        encoded=finalize is null?pending:pending+".encode.mkv";
        Arguments=arguments(encoded);FinalizationArguments=finalize?.Invoke(encoded,pending);
        Directory.CreateDirectory(Path.GetDirectoryName(this.output)!);
        var info=StartInfo(Arguments);process=Process.Start(info)??throw new IOException("Could not start the HDR encoder: "+encoder);stdout=process.StandardOutput.ReadToEndAsync();stderr=process.StandardError.ReadToEndAsync();
    }
    ProcessStartInfo StartInfo(IEnumerable<string> args)
    {
        var info=new ProcessStartInfo(ffmpeg){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string arg in args)info.ArgumentList.Add(arg);return info;
    }
    internal Task WriteScRgbAsync(ReadOnlyMemory<float> rgba,CancellationToken cancellation=default)=>WriteFrameAsync(HdrColorPipeline.FromScRgb(rgba.Span,size,chroma,hlg),cancellation);
    internal Task WriteScRgbHalfAsync(ReadOnlyMemory<Half> rgba,CancellationToken cancellation=default)=>WriteFrameAsync(HdrColorPipeline.FromScRgbHalf(rgba.Span,size,chroma,hlg),cancellation);
    internal async Task WriteFrameAsync(ReadOnlyMemory<byte> frame,CancellationToken cancellation=default)
    {
        if(frame.Length!=HdrColorPipeline.FrameBytes(size,chroma))throw new ArgumentException("Invalid HDR frame size.");
        ReadOnlyMemory<byte> input=pack422?HdrP010.Pack422(frame.Span,size):packP010?HdrP010.Pack(frame.Span,size):frame;
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            if(disposed||finishing||failed)throw new InvalidOperationException("The HDR encoder is no longer accepting frames.");
            try{await process.StandardInput.BaseStream.WriteAsync(input,cancellation).ConfigureAwait(false);FramesWritten++;}
            catch(Exception error)
            {
                failed=true;await StopAsync().ConfigureAwait(false);if(error is OperationCanceledException)throw;
                throw new IOException("Writing the HDR encoder input failed ("+encoder+").\n"+Log,error);
            }
        }
        finally{gate.Release();}
    }
    internal async Task CompleteAsync(CancellationToken cancellation=default)
    {
        await gate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            if(completed)return;if(disposed||finishing||failed)throw new InvalidOperationException("The HDR encoder cannot complete this stream.");finishing=true;
            try
            {
                await process.StandardInput.BaseStream.DisposeAsync().ConfigureAwait(false);
                await process.WaitForExitAsync(cancellation).WaitAsync(TimeSpan.FromSeconds(90),cancellation).ConfigureAwait(false);
                Log=await stdout.ConfigureAwait(false)+await stderr.ConfigureAwait(false);
                if(process.ExitCode!=0||FramesWritten==0||!File.Exists(encoded)||new FileInfo(encoded).Length==0)throw new IOException("HDR encoding failed ("+encoder+").\n"+Log);
                UpdateMetadata(encoded);
                if(FinalizationArguments is not null)
                {
                    await FinalizeAsync(cancellation).ConfigureAwait(false);
                    if(!File.Exists(pending)||new FileInfo(pending).Length==0)throw new IOException("HDR finalization produced no output.");
                    File.Delete(encoded);
                }
                File.Move(pending,output,false);completed=true;
            }
            catch{failed=true;await StopAsync().ConfigureAwait(false);throw;}
        }
        finally{gate.Release();}
    }
    protected virtual void UpdateMetadata(string path){}
    async Task FinalizeAsync(CancellationToken cancellation)
    {
        var info=StartInfo(FinalizationArguments!);info.RedirectStandardInput=false;
        using var mux=Process.Start(info)??throw new IOException("Could not start HDR stream-copy finalization.");var output=mux.StandardOutput.ReadToEndAsync();var error=mux.StandardError.ReadToEndAsync();
        try{await mux.WaitForExitAsync(cancellation).WaitAsync(TimeSpan.FromSeconds(90),cancellation).ConfigureAwait(false);}
        finally
        {
            if(!mux.HasExited){mux.Kill(entireProcessTree:true);await mux.WaitForExitAsync().ConfigureAwait(false);}
            finalizationLog="\nHDR stream-copy finalization:\n"+await output.ConfigureAwait(false)+await error.ConfigureAwait(false);Log=await stdout.ConfigureAwait(false)+await stderr.ConfigureAwait(false)+finalizationLog;
        }
        if(mux.ExitCode!=0)throw new IOException("HDR stream-copy finalization failed.\n"+finalizationLog);
    }
    async Task StopAsync()
    {
        if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync().ConfigureAwait(false);}
        Log=await stdout.ConfigureAwait(false)+await stderr.ConfigureAwait(false)+finalizationLog;
        if(File.Exists(pending))File.Delete(pending);if(encoded!=pending&&File.Exists(encoded))File.Delete(encoded);
    }
    public async ValueTask DisposeAsync()
    {
        if(disposed)return;await gate.WaitAsync().ConfigureAwait(false);
        try{if(disposed)return;disposed=true;try{if(!completed)await StopAsync().ConfigureAwait(false);}finally{process.Dispose();}}
        finally{gate.Release();}
    }
}
