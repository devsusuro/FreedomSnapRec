using System.Text.RegularExpressions;

namespace FreedomSnapRec;

internal static class Ffv1VulkanDevices
{
    internal sealed record Device(string Key, string Name, string Index);

    static readonly object Gate = new();
    static (string File,long Stamp,long Length,long Created) cachedTool;
    static Task<Device[]>? cachedDevices;

    static (string File,long Stamp,long Length,long Created) ToolIdentity(Settings s)
    {
        var file = new FileInfo(ToolPaths.For(s, "ffmpeg.exe"));
        return file.Exists?(file.FullName,file.LastWriteTimeUtc.Ticks,file.Length,file.CreationTimeUtc.Ticks)
            :(file.FullName,0,0,0);
    }

    internal static void InvalidateDeviceList()
    {
        lock(Gate)cachedDevices=null;
    }

    // Polling must not restart an empty or failed discovery for the same executable.
    internal static bool IsCurrent(Settings s,Task<Device[]>? discovery)
    {
        var tool=ToolIdentity(s);
        lock(Gate)return discovery is not null&&discovery==cachedDevices&&tool==cachedTool;
    }

    internal static string? Resolved(Settings s)
    {
        var tool=ToolIdentity(s);
        lock(Gate)
        {
            return cachedTool==tool&&cachedDevices?.IsCompletedSuccessfully==true
                ? cachedDevices.Result.FirstOrDefault(device=>device.Key==s.Ffv1VulkanDevice)?.Index
                : null;
        }
    }

    internal static Task<Device[]> Discover(Settings s,bool force=false)
    {
        var tool=ToolIdentity(s);
        lock (Gate)
        {
            // Do not keep returning a failed query, such as a startup timeout. FFmpeg can
            // also fail without an exception, which leaves an empty list.
            if (!force && tool == cachedTool && cachedDevices is {IsFaulted:false,IsCanceled:false} &&
                !(cachedDevices.IsCompletedSuccessfully && cachedDevices.Result.Length == 0)) return cachedDevices;
            cachedTool = tool;
            var snapshot=s.Snapshot();
            return cachedDevices = Task.Run(()=>Read(snapshot));
        }
    }

    static async Task<Device[]> Read(Settings s)
    {
        using var tools = ToolPaths.Use(s);
        var (_, log) = await RecordingSession.RunFfmpeg(
            ["-hide_banner", "-loglevel", "verbose", "-init_hw_device", "vulkan=rrlist:0",
             "-f", "lavfi", "-i", "color=s=16x16", "-frames:v", "1", "-f", "null", "-"], 8).ConfigureAwait(false);
        var devices = new List<Device>();
        foreach (Match match in Regex.Matches(log, @"(?m)^\[Vulkan @ [^\]]+\]\s+(\d+): (.+?) \([^
()]+\) \(0x([0-9a-fA-F]+)\)[ 	]*?$"))
        {
            string name = match.Groups[2].Value;
            string prefix = name + "|" + match.Groups[3].Value.ToLowerInvariant() + "|";
            int ordinal = devices.Count(item => item.Key.StartsWith(prefix, StringComparison.Ordinal));
            devices.Add(new(prefix + ordinal, name, match.Groups[1].Value));
        }
        return devices.ToArray();
    }

    internal static string Resolve(Settings s)=>ResolveAsync(s).GetAwaiter().GetResult();

    internal static async Task<string> ResolveAsync(Settings s)
    {
        if (s.Ffv1VulkanDevice.Length == 0) return "0";
        var discovery=Discover(s);
        var devices=await discovery.ConfigureAwait(false);
        // An older query can complete after an adapter or tool change.
        if(!IsCurrent(s,discovery))throw new IOException(L.T("encoder.deviceDetecting"));
        return devices.FirstOrDefault(device => device.Key == s.Ffv1VulkanDevice)?.Index
            ?? throw new IOException(L.T("ffv1.vulkanMissing", s.Ffv1VulkanDevice.Split('|')[0]));
    }
}
