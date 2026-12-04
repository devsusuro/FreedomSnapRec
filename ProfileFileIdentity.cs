using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FreedomSnapRec;

internal static class ProfileFileIdentity
{
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, StringBuilder buffer, uint capacity, uint flags);

    // A first save must share the same lock as later atomic replacements.
    internal static string Resolve(string path)
    {
        const uint openExisting=3, backupSemantics=0x02000000;
        using var handle=CreateFileW(path,0,FileShare.ReadWrite|FileShare.Delete,IntPtr.Zero,openExisting,backupSemantics,IntPtr.Zero);
        if(handle.IsInvalid)
        {
            int error=Marshal.GetLastWin32Error();
            if(error is 2 or 3 && Path.GetDirectoryName(path) is {} parent)
                return Path.Combine(Resolve(parent),Path.GetFileName(path));
            throw new Win32Exception(error);
        }
        var buffer=new StringBuilder(512);
        for(;;)
        {
            uint length=GetFinalPathNameByHandleW(handle,buffer,(uint)buffer.Capacity,0);
            if(length==0)throw new Win32Exception(Marshal.GetLastWin32Error());
            if(length<buffer.Capacity)break;
            buffer.EnsureCapacity(checked((int)length+1));
        }
        string result=buffer.ToString();
        if(result.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))return @"\\"+result[8..];
        return result.StartsWith(@"\\?\",StringComparison.Ordinal)?result[4..]:result;
    }

    internal static string LockKey(string path)
    {
        string full=Path.GetFullPath(path);
        string parent=Resolve(Path.GetDirectoryName(full)!);
        string name=Path.GetFileName(full).TrimEnd(' ','.');
        if(name.Contains('~'))name=Path.GetFileName(Resolve(full));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.Combine(parent,name).ToUpperInvariant())));
    }
}
