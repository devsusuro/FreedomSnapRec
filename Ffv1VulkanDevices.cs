using System.Text.RegularExpressions;

namespace FreedomSnapRec;

internal static class Ffv1VulkanDevices
{
    internal sealed record Device(string Key, string Name, string Index);

    static readonly object Gate = new();
    static (string File,long Stamp) cachedTool;
    static Task<Device[]>? cachedDevices;

    static (string File,long Stamp) ToolIdentity(Settings s)
    {
        var file = new FileInfo(ToolPaths.For(s, "ffmpeg.exe"));
        return (file.FullName,file.Exists?file.LastWriteTimeUtc.Ticks:0);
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
            if (!force && tool == cachedTool && cachedDevices is not null) return cachedDevices;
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

    internal static string Resolve(Settings s)
    {
        if (s.Ffv1VulkanDevice.Length == 0) return "0";
        var devices = Discover(s).GetAwaiter().GetResult();
        return devices.FirstOrDefault(device => device.Key == s.Ffv1VulkanDevice)?.Index
            ?? throw new IOException(L.T("ffv1.vulkanMissing", s.Ffv1VulkanDevice.Split('|')[0]));
    }
}
