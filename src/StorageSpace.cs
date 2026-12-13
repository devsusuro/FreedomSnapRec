using System.ComponentModel;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal static class StorageSpace
{
    internal const long MB=1024L*1024;
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool GetDiskFreeSpaceEx(string path,out ulong available,out ulong total,out ulong free);
    internal static long AvailableBytes(string folder)
    {
        string path=Path.GetFullPath(folder);
        while(!Directory.Exists(path))path=Directory.GetParent(path)?.FullName??throw new DirectoryNotFoundException(folder);
        if(!GetDiskFreeSpaceEx(Path.EndsInDirectorySeparator(path)?path:path+Path.DirectorySeparatorChar,out var available,out _,out _))throw new Win32Exception(Marshal.GetLastWin32Error());
        return available>long.MaxValue?long.MaxValue:(long)available;
    }
    internal static bool AtLimit(long bytes,int limitMB)=>bytes<=(long)limitMB*MB;
}
