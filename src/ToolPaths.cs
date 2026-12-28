using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal static class ToolPaths
{
    internal const string DefaultFolder=@".\tools\";
    static string folder=Resolve(DefaultFolder,AppContext.BaseDirectory);
    static readonly AsyncLocal<string?> operationFolder=new();
    internal static string Normalize(string text,string root)
    {
        if(string.IsNullOrWhiteSpace(text))throw new ArgumentException(L.T("tools.invalid"));
        return Path.GetFullPath(text.Trim(),root);
    }
    internal static string Resolve(string text,string root)
    {
        string path=Normalize(text,root);
        if(Directory.Exists(path))return path;
        string? target=ShortcutTarget(path);
        return target is not null&&Directory.Exists(target)?target:path;
    }
    // Reads the shortcut file only. The target is not opened, so ToolsFolderTrust can
    // inspect it before anything touches a network location.
    internal static string? ShortcutTarget(string path)
    {
        string shortcut=Path.TrimEndingDirectorySeparator(path);
        if(!shortcut.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))shortcut+=".lnk";
        if(!File.Exists(shortcut))return null;

        object? shell=null,link=null;
        try
        {
            shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",throwOnError:true)!);
            link=((dynamic)shell!).CreateShortcut(shortcut);
            string target=((dynamic)link).TargetPath;
            return string.IsNullOrWhiteSpace(target)?null:target;
        }
        catch(COMException){return null;}
        finally
        {
            if(link is not null)Marshal.FinalReleaseComObject(link);
            if(shell is not null)Marshal.FinalReleaseComObject(shell);
        }
    }
    internal static string Store(string text,string root)
    {
        string full=Normalize(text,root),relative=Path.GetRelativePath(root,full);
        string value=Path.IsPathRooted(relative)||relative==".."||relative.StartsWith(".."+Path.DirectorySeparatorChar,StringComparison.Ordinal)?full:relative=="."?".\\":".\\"+relative;
        return Path.EndsInDirectorySeparator(value)?value:value+Path.DirectorySeparatorChar;
    }
    internal static string For(Settings settings,string executable)=>Path.Combine(Resolve(settings.ToolsFolder,AppContext.BaseDirectory),executable);
    internal static string Ffmpeg=>Path.Combine(operationFolder.Value??Volatile.Read(ref folder),"ffmpeg.exe");
    internal static string Ffprobe=>Path.Combine(operationFolder.Value??Volatile.Read(ref folder),"ffprobe.exe");
    internal static void Configure(Settings settings)=>Volatile.Write(ref folder,Resolve(settings.ToolsFolder,AppContext.BaseDirectory));
    internal static IDisposable Use(Settings settings)
    {
        string? previous=operationFolder.Value;operationFolder.Value=Resolve(settings.ToolsFolder,AppContext.BaseDirectory);
        return new Scope(()=>operationFolder.Value=previous);
    }
    sealed class Scope(Action restore):IDisposable{public void Dispose()=>restore();}
    internal sealed class MissingToolsException(string message) : FileNotFoundException(message) { }
    internal static void EnsureAvailable(Settings settings)
    {
        string[] missing=new[]{"ffmpeg.exe","ffprobe.exe"}.Select(n=>For(settings,n)).Where(p=>!File.Exists(p)).ToArray();
        if(missing.Length>0)throw new MissingToolsException(L.T("tools.missing",string.Join(Environment.NewLine,missing)));
    }
}
