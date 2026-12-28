using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace FreedomSnapRec;

internal sealed class FinalRecordingMux
{
    static readonly TimeSpan DefaultIdleLimit=TimeSpan.FromSeconds(60);
    long lastProgress=Stopwatch.GetTimestamp();

    // A demuxer can report a premature end at error level and still return 0,
    // even with -xerror. Match only a log prefix, never a title or message body.
    static readonly Regex ErrorLevel=new(
        @"(?:^|[\r\n])[ \t]*(?:\[[^\]\r\n]* @ (?:0x)?[0-9a-f]+\][ \t]*)*\[(?:error|fatal|panic)\](?:[ \t\r\n]|$)",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    // FLAC has no native number for layouts such as 2.1. FFmpeg reports that as
    // an error, then stores the correct speaker mask in a tag of the finished file.
    // Runs that log errors only have no level tag. Repeats follow on their own line.
    static readonly Regex FlacLayoutNotice=new(
        @"(?:^|[\r\n])[ \t]*\[flac @ (?:0x)?[0-9a-f]+\][ \t]*(?:\[error\][ \t]*)?Channel layout not supported by Flac, output stream will have incorrect channel layout\.(?:\r?\n[ \t]*Last message repeated [0-9]+ times)?",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant|RegexOptions.NonBacktracking);

    static string WithoutFlacNotice(string log)=>FlacLayoutNotice.Replace(log,"\n");
    internal static bool ReportedFailure(string log)=>ErrorLevel.IsMatch(WithoutFlacNotice(log));

    // For -v error probes, even untagged stderr is significant.
    internal static bool FailedErrorOnly(int code,string log)=>code!=0||!string.IsNullOrWhiteSpace(log);

    // Recovery intentionally keeps its own policy for salvageable partial files.
    internal static async Task RunForSave(IEnumerable<string> arguments,Action<string>? recordLog=null)
    {
        bool errorsOnly=recordLog is null;
        var result=await Run(["-loglevel",errorsOnly?"error":"level+info","-xerror",..arguments]).ConfigureAwait(false);
        recordLog?.Invoke(result.Log);
        if(errorsOnly?FailedErrorOnly(result.Code,WithoutFlacNotice(result.Log)):result.Code!=0||ReportedFailure(result.Log))
            throw new IOException(result.Log);
    }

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
        // Keep severity tags readable even if the launching console forces ANSI colors.
        info.Environment.Remove("AV_LOG_FORCE_COLOR");
        info.Environment["AV_LOG_FORCE_NOCOLOR"]="1";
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
