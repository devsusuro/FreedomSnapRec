using System.Text.Json;
using System.Runtime.ExceptionServices;
namespace FreedomSnapRec;

// Process-local only: restarting the app always checks the encoder again.
internal sealed class EncoderPreflight
{
    internal sealed record Prepared(Exception? Error);
    internal static readonly EncoderPreflight Shared=new();
    readonly object gate=new();
    readonly Dictionary<string,Task<Prepared>> entries=new();
    readonly SemaphoreSlim serial=new(1,1);
    readonly Func<Settings,Task> check;
    internal EncoderPreflight(Func<Settings,Task>? check=null)
    {this.check=check??DirectEncoderOptions.Check;}

    internal static string Identity(Settings s)=>Identity(s,true);
    internal static string Identity(Settings s,bool includeLibraries)
    {
        KeyframeOptions.Validate(s);
        var tool=new FileInfo(ToolPaths.For(s,"ffmpeg.exe"));
        // Derive identity from actual encoder options, not a manually maintained subset.
        return JsonSerializer.Serialize(new{Tool=includeLibraries?X265Availability.Identity(tool.FullName):tool.FullName,Length=tool.Exists?tool.Length:0,Stamp=tool.Exists?tool.LastWriteTimeUtc.Ticks:0,
            s.Area.Width,s.Area.Height,s.Fps,s.Container,s.Codec,s.DirectEncoder,s.DirectGpuDevice,
            Normal=DirectEncoderOptions.Build(s)});
    }
    internal Task<Prepared> Get(Settings settings)
    {
        var snapshot=settings.Snapshot();string key=Identity(snapshot);
        lock(gate)
        {
            if(entries.TryGetValue(key,out var existing))return existing;
            // Keep recent completed choices, while never duplicating an in-flight check.
            foreach(var old in entries.Where(x=>x.Value.IsCompleted).Select(x=>x.Key).ToArray())
            {if(entries.Count<8)break;entries.Remove(old);}
            var task=Task.Run(async()=>
            {
                using var tools=ToolPaths.Use(snapshot);
                await serial.WaitAsync().ConfigureAwait(false);
                try
                {
                    await AmdQpRange.CheckWithFallback(snapshot,check).ConfigureAwait(false);
                    return new Prepared(null);
                }
                catch(Exception e){return new Prepared(e);}
                finally{serial.Release();}
            });
            entries.Add(key,task);return task;
        }
    }
    internal async Task Resolve(Settings settings)
    {
        string key=Identity(settings);var task=Get(settings);var result=await task.ConfigureAwait(false);
        if(result.Error is not null)
        {
            // Report a background failure only when recording is requested; allow a later retry.
            lock(gate){if(entries.TryGetValue(key,out var current)&&ReferenceEquals(current,task))entries.Remove(key);}
            ExceptionDispatchInfo.Capture(result.Error).Throw();
        }
    }
    internal void Invalidate(Settings settings)
    {
        string key=Identity(settings);lock(gate)entries.Remove(key);
    }
}
