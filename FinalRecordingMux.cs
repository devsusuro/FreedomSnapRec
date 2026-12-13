using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FreedomSnapRec;

internal sealed class FinalRecordingMux
{
    static readonly TimeSpan DefaultIdleLimit=TimeSpan.FromSeconds(60);
    long lastProgress=Stopwatch.GetTimestamp();

    internal static async Task RequireVideo(string path)
    {
        // A stream header alone does not prove the muxer wrote a video packet.
        using var timeout=new CancellationTokenSource(DefaultIdleLimit);
        try{await RecordingRecovery.RequirePacket(path,"v:0",timeout.Token,"recording.noVideoPackets").ConfigureAwait(false);}
        catch(OperationCanceledException)when(timeout.IsCancellationRequested)
        {throw new TimeoutException(L.T("recording.muxTimeout"));}
    }

    internal static async Task<(int Code,string Log)> Run(IEnumerable<string> arguments,TimeSpan? idleLimit=null,CancellationToken cancellationToken=default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var info=new ProcessStartInfo(RecordingSession.Ffmpeg)
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true
        };
        info.ArgumentList.Add("-progress");
        info.ArgumentList.Add("pipe:1");
        foreach(string argument in arguments)info.ArgumentList.Add(argument);
        int flags=info.ArgumentList.IndexOf("-movflags");
        bool fastStart=flags>=0&&flags+1<info.ArgumentList.Count&&info.ArgumentList[flags+1].Contains("+faststart",StringComparison.Ordinal);
        using var process=Process.Start(info)??throw new IOException(L.T("ui.137"));
        var mux=new FinalRecordingMux();
        var log=process.StandardError.ReadToEndAsync();
        var progress=mux.ReadProgress(process.StandardOutput);
        await mux.WaitForExit(process,fastStart,idleLimit??DefaultIdleLimit,cancellationToken);
        await progress;
        return (process.ExitCode,await log);
    }

    async Task ReadProgress(StreamReader output)
    {
        long frames=-1,position=long.MinValue,size=-1;
        while(await output.ReadLineAsync() is string line)
        {
            int equals=line.IndexOf('=');
            if(equals<0||!long.TryParse(line.AsSpan(equals+1),NumberStyles.Integer,CultureInfo.InvariantCulture,out long value))continue;
            ReadOnlySpan<char> key=line.AsSpan(0,equals);
            if(key.SequenceEqual("frame"))Advance(ref frames,value);
            else if(key.SequenceEqual("out_time_us"))Advance(ref position,value);
            else if(key.SequenceEqual("total_size"))Advance(ref size,value);
        }
    }

    void Advance(ref long highWater,long value)
    {
        if(value<=highWater)return;
        highWater=value;
        MarkProgress();
    }

    void MarkProgress()=>Volatile.Write(ref lastProgress,Stopwatch.GetTimestamp());

    async Task WaitForExit(Process process,bool fastStart,TimeSpan idleLimit,CancellationToken cancellationToken)
    {
        var exit=process.WaitForExitAsync();
        // During MP4 faststart the muxer can be relocating data in-place with
        // unchanged FFmpeg frame, position and size counters.
        ulong bytesRead=fastStart?ReadBytes(process):0;
        TimeSpan poll=idleLimit<TimeSpan.FromSeconds(1)?idleLimit:TimeSpan.FromSeconds(1);
        while(!exit.IsCompleted)
        {
            if(await Task.WhenAny(exit,Task.Delay(poll,cancellationToken))==exit)break;
            if(cancellationToken.IsCancellationRequested)
            {
                try{await Stop(process,exit);}
                finally{cancellationToken.ThrowIfCancellationRequested();}
            }
            if(fastStart)
            {
                ulong current=ReadBytes(process);
                if(current>bytesRead){bytesRead=current;MarkProgress();}
            }
            if(Stopwatch.GetElapsedTime(Volatile.Read(ref lastProgress))<idleLimit||exit.IsCompleted)continue;
            if(!await Stop(process,exit))break;
            throw new TimeoutException(L.T("recording.muxTimeout"));
        }
        await exit;
    }

    static async Task<bool> Stop(Process process,Task exit)
    {
        try{process.Kill();}
        catch(InvalidOperationException)when(process.HasExited){return false;}
        await exit.WaitAsync(TimeSpan.FromSeconds(5));
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IoCounters
    {
        public ulong ReadOperations,WriteOperations,OtherOperations,ReadBytes,WriteBytes,OtherBytes;
    }

    [DllImport("kernel32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetProcessIoCounters(SafeProcessHandle process,out IoCounters counters);

    static ulong ReadBytes(Process process)
    {
        try{return GetProcessIoCounters(process.SafeHandle,out var counters)?counters.ReadBytes:0;}
        catch(Exception error)when(error is InvalidOperationException or System.ComponentModel.Win32Exception){return 0;}
    }
}
