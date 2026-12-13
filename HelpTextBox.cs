using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// RichEdit's default wheel path can animate/queue intermediate scrolls.
// Apply one native line scroll per wheel message, keeping partial wheel deltas.
internal class HelpTextBox : RichTextBox
{
    int wheelRemainder;
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SetNativeBackground();}
    protected override void OnBackColorChanged(EventArgs e){base.OnBackColorChanged(e);SetNativeBackground();}
    void SetNativeBackground()
    {
        if(IsHandleCreated)SendMessage(Handle,0x0443,IntPtr.Zero,(IntPtr)ColorTranslator.ToWin32(BackColor)); // EM_SETBKGNDCOLOR
    }
    internal void ScrollWheel(int delta)
    {
        int setting=SystemInformation.MouseWheelScrollLines;
        if(setting==0)return;
        wheelRemainder+=delta;int ticks=wheelRemainder/120;wheelRemainder%=120;
        if(ticks==0)return;
        int lines=setting<0?Math.Max(1,ClientSize.Height/Font.Height-1):setting;
        SendMessage(Handle,0x00B6,IntPtr.Zero,new IntPtr(-ticks*lines)); // EM_LINESCROLL
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x020A && ((long)m.WParam&0x000C)==0) // Preserve Ctrl/Shift wheel behavior.
        {
            ScrollWheel(unchecked((short)(((long)m.WParam>>16)&0xffff)));m.Result=IntPtr.Zero;return;
        }
        base.WndProc(ref m);
    }
}

internal sealed class NoticeTextBox:HelpTextBox
{
    internal NoticeTextBox()=>DetectUrls=false;
    internal bool HideInputCaret;
    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        public int Size,Flags;
        public IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;
        public int Left,Top,Right,Bottom;
    }
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref GuiThreadInfo info);
    [DllImport("user32.dll")]static extern bool HideCaret(IntPtr window);
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if(!HideInputCaret || !IsHandleCreated || !Focused)return;
        // RichEdit recreates the caret after clicks and layout changes. Avoid stacking HideCaret calls.
        const int GUI_CARETBLINKING=1;
        var info=new GuiThreadInfo{Size=Marshal.SizeOf<GuiThreadInfo>()};
        if(GetGUIThreadInfo(GetCurrentThreadId(),ref info) && info.Caret==Handle && (info.Flags&GUI_CARETBLINKING)!=0)
            HideCaret(Handle);
    }
}
