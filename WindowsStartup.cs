using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;
using System.Buffers.Binary;
namespace FreedomSnapRec;
internal sealed class WindowsStartup
{
    internal const string DefaultRoot=@"Software\Microsoft\Windows\CurrentVersion";
    readonly string root;
    internal string Name{get;}
    internal string Command{get;}
    string Run=>root+@"\Run";
    string[] Approved=>[root+@"\Explorer\StartupApproved\Run",root+@"\Explorer\StartupApproved\Run32"];
    internal WindowsStartup(string profile,string? executable=null,string root=DefaultRoot)
    {
        this.root=root;Name="FreedomSnapRec_"+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(profile).ToUpperInvariant())))[..16];
        string exe=executable??Path.Combine(AppContext.BaseDirectory,"FreedomSnapRec.exe");Command="\""+Path.GetFullPath(exe)+"\" --config \""+Path.GetFullPath(profile)+"\"";
    }
    internal static bool IsDisabled(object? value)
    {
        // Windows 10 also writes state 1 when disabled in Settings > Startup apps.
        if(value is not byte[] data||data.Length<4)return false;
        uint state=BinaryPrimitives.ReadUInt32LittleEndian(data);return state is 1 or 3 or 7;
    }
    internal bool IsEnabled()
    {
        using var key=Registry.CurrentUser.OpenSubKey(Run);if(key?.GetValue(Name) is not string command||!string.Equals(command,Command,StringComparison.OrdinalIgnoreCase))return false;
        foreach(string path in Approved){using var approved=Registry.CurrentUser.OpenSubKey(path);if(IsDisabled(approved?.GetValue(Name)))return false;}return true;
    }
    internal void SetEnabled(bool enabled)
    {
        using(var key=Registry.CurrentUser.CreateSubKey(Run)){if(enabled)key.SetValue(Name,Command,RegistryValueKind.String);else key.DeleteValue(Name,false);}
        foreach(string path in Approved){using var key=Registry.CurrentUser.OpenSubKey(path,true);key?.DeleteValue(Name,false);}
    }
    internal Action CaptureRestore()
    {
        var saved=new List<(string Path,object? Value,RegistryValueKind Kind)>();
        foreach(string path in new[]{Run}.Concat(Approved))
        {
            using var key=Registry.CurrentUser.OpenSubKey(path);var value=key?.GetValue(Name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);saved.Add((path,value,value is null?RegistryValueKind.None:key!.GetValueKind(Name)));
        }
        return ()=>{foreach(var item in saved){if(item.Value is null){using var key=Registry.CurrentUser.OpenSubKey(item.Path,true);key?.DeleteValue(Name,false);}else{using var key=Registry.CurrentUser.CreateSubKey(item.Path);key.SetValue(Name,item.Value,item.Kind);}}};
    }
}
