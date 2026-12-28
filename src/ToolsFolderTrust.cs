using System.Security.Cryptography;
using System.Text;
namespace FreedomSnapRec;
// A settings file from someone else can name any tools folder, and the program runs
// ffmpeg.exe from it during startup. A network location is therefore confirmed once.
// The consent is stored in the settings file, protected for this Windows account, so a
// settings file made elsewhere cannot carry a valid one.
internal static class ToolsFolderTrust
{
    static readonly byte[] Purpose=Encoding.UTF8.GetBytes("FreedomSnapRec.ToolsFolder.v1");
    // Text checks first: asking the file system about a UNC path already contacts that server.
    internal static bool IsNetwork(string fullPath)
    {
        string path=fullPath;
        if(path.StartsWith(@"\\?\",StringComparison.Ordinal)||path.StartsWith(@"\\.\",StringComparison.Ordinal))
        {
            path=path[4..];
            if(path.Length<3||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2]!='\\')return true;
        }
        else if(path.StartsWith(@"\\",StringComparison.Ordinal))return true;
        if(path.Length<3||!char.IsAsciiLetter(path[0])||path[1]!=':')return true;
        try{return new DriveInfo(path[..3]).DriveType==DriveType.Network;}
        catch(ArgumentException){return true;}
    }
    // Tools beside the program are as trustworthy as the program itself, also when it runs from a share.
    static bool IsWithin(string path,string root)
    {
        path=Path.TrimEndingDirectorySeparator(path);root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if(path.Equals(root,StringComparison.OrdinalIgnoreCase))return true;
        if(!Path.EndsInDirectorySeparator(root))root+=Path.DirectorySeparatorChar;
        return path.StartsWith(root,StringComparison.OrdinalIgnoreCase);
    }
    // The network folder the tools would run from, or null for a local folder or one inside the program folder.
    internal static string? NetworkLocation(string toolsFolder,string root)
    {
        string path=ToolPaths.Normalize(toolsFolder,root);
        if(IsNetwork(path)&&!IsWithin(path,root))return path;
        if(Directory.Exists(path))return null;
        string? target=ToolPaths.ShortcutTarget(path);
        if(target is null)return null;
        target=Path.GetFullPath(target);
        return IsNetwork(target)&&!IsWithin(target,root)?target:null;
    }
    static string Identity(string location)=>Path.TrimEndingDirectorySeparator(location).ToUpperInvariant();
    internal static string Approve(string location)
    {
        try{return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(Identity(location)),Purpose,DataProtectionScope.CurrentUser));}
        catch(CryptographicException){return "";}
    }
    internal static bool IsApproved(string location,string approval)
    {
        if(approval.Length is 0 or >8192)return false;
        try{return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(approval),Purpose,DataProtectionScope.CurrentUser))==Identity(location);}
        catch(Exception error)when(error is CryptographicException or FormatException){return false;}
    }
    // Called where the user picks the folder in this program: that choice is the consent.
    internal static void Record(Settings settings)
    {
        string? location=NetworkLocation(settings.ToolsFolder,AppContext.BaseDirectory);
        settings.ToolsFolderApproval=location is null?"":Approve(location);
    }
    internal static void ConfirmAtStartup(Settings settings)=>Confirm(settings,Ask);
    internal static void Confirm(Settings settings,Func<string,bool> ask,string? root=null)
    {
        string? location;
        try{location=NetworkLocation(settings.ToolsFolder,root??AppContext.BaseDirectory);}
        catch(Exception error)when(error is ArgumentException or NotSupportedException or IOException){location=settings.ToolsFolder;}
        if(location is null||IsApproved(location,settings.ToolsFolderApproval))return;
        if(ask(location)){settings.ToolsFolderApproval=Approve(location);return;}
        settings.ToolsFolder=ToolPaths.DefaultFolder;settings.ToolsFolderApproval="";
    }
    internal static Form CreateDialog(string location)
    {
        var dialog=HelpService.CreateConfirmationDialog(L.T("tools.networkTitle"),L.T("tools.networkQuestion",location));
        dialog.Size=new Size(640,340);dialog.ShowInTaskbar=true;
        return dialog;
    }
    static bool Ask(string location)
    {
        using var dialog=CreateDialog(location);WindowPlacement.PlaceWarning(dialog,null);
        return dialog.ShowDialog()==DialogResult.Yes;
    }
}
