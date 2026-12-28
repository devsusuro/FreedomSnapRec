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

    // Only compare UI edits on the 200 ms tick. Never use this key to reuse a probe.
    internal static string PollKey(Settings s)
    {
        if(!Ffv1VulkanOptions.Uses(s))return BuildKey(s,checkFiles:false);
        // Building the real command resolves a runtime index and may launch FFmpeg.
        // Compare the saved key and normalized FFV1 controls only, including default GPU.
        return JsonSerializer.Serialize(new{s.ToolsFolder,s.Area.Width,s.Area.Height,s.Fps,s.FixedFps,
            s.Container,s.Codec,s.DirectEncoder,s.Ffv1VulkanDevice,Options=Ffv1AdvancedOptions.Identity(s)});
    }
    internal static string Identity(Settings s)=>BuildKey(s,checkFiles:true);
    static string BuildKey(Settings s,bool checkFiles)
    {
        KeyframeOptions.Validate(s);
        var tool=checkFiles?new FileInfo(ToolPaths.For(s,"ffmpeg.exe")):null;
        // Derive identity from actual encoder options, not a manually maintained subset.
        return JsonSerializer.Serialize(new{Tool=tool is null?s.ToolsFolder:X265Availability.Identity(tool.FullName),
            Length=tool?.Exists==true?tool.Length:0,Stamp=tool?.Exists==true?tool.LastWriteTimeUtc.Ticks:0,
            s.Area.Width,s.Area.Height,s.Fps,s.Container,s.Codec,s.DirectEncoder,s.DirectGpuDevice,
            VulkanKey=Ffv1VulkanOptions.Uses(s)?s.Ffv1VulkanDevice:null,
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
