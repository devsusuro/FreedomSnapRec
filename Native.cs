using System.Runtime.InteropServices;

namespace FreedomSnapRec;
internal static class Native
{
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr window,int id);
    [DllImport("user32.dll",SetLastError=true)] internal static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
    internal static (uint Mod,uint Key) ParseKey(string text)
    {
        uint mod=0x4000; Keys key=Keys.None;
        foreach(var part in text.Split('+',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries))
        {
            switch(part.ToUpperInvariant()) { case "CTRL": mod|=2; break; case "ALT": mod|=1; break; case "SHIFT": mod|=4; break;
            default:
                if(int.TryParse(part,out int digit)&&digit>=0&&digit<=9)key=Keys.D0+digit;
                else if(!Enum.TryParse(part,true,out key) || key==Keys.None || (int)key>255 || (int)key<8)throw new ArgumentException(L.T("ui.115")+text);
                break; }
        }
        if(key==Keys.None) throw new ArgumentException(L.T("ui.116"));
        return (mod,(uint)key);
    }
}
