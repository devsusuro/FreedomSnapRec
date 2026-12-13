using System.Runtime.InteropServices;
namespace FreedomSnapRec;
// A consumed Alt chord otherwise looks like a lone Alt press to the foreground window.
// Keep the real Alt release balanced; cancel its menu action with an unassigned key.
internal static class ShortcutMenuMask
{
    [StructLayout(LayoutKind.Explicit,Size=40)]internal struct Input
    {
        [FieldOffset(0)]public uint Type;
        [FieldOffset(8)]public ushort Key;
        [FieldOffset(10)]public ushort Scan;
        [FieldOffset(12)]public uint Flags;
        [FieldOffset(24)]public UIntPtr Extra;
    }
    [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint count,Input[] inputs,int size);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    internal static bool NeedsAltMask(uint modifiers)=>(modifiers&3)==1;
    internal static bool SuppressAlt(uint modifiers)
    {
        if(!NeedsAltMask(modifiers)||(GetAsyncKeyState(0x12)&0x8000)==0)return false;
        // VK_E8 is unassigned. Never synthesize Ctrl or consume the physical Alt release.
        Input[] inputs=[new(){Type=1,Key=0xE8},new(){Type=1,Key=0xE8,Flags=2}];
        uint sent=SendInput(2,inputs,Marshal.SizeOf<Input>());
        if(sent!=2)System.Diagnostics.Debug.WriteLine("Alt menu mask was not delivered: "+Marshal.GetLastWin32Error());
        return sent==2;
    }
}
