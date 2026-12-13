namespace FreedomSnapRec;
internal sealed class MainSettingsPanel : FlowLayoutPanel
{
    internal bool PreserveFocusScroll;
    protected override Point ScrollToControl(Control activeControl)=>PreserveFocusScroll?AutoScrollPosition:base.ScrollToControl(activeControl);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct ScrollInfo
    {
        internal int Size,Mask,Min,Max,Page,Position,TrackPosition;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool GetScrollInfo(IntPtr window,int bar,ref ScrollInfo info);
    internal void TrackVerticalScroll(int position)
    {
        int old=-AutoScrollPosition.Y;
        AutoScrollPosition=new Point(-AutoScrollPosition.X,Math.Max(0,position));
        OnScroll(new ScrollEventArgs(ScrollEventType.ThumbTrack,old,-AutoScrollPosition.Y,ScrollOrientation.VerticalScroll));
        Update();
    }
    protected override void WndProc(ref Message message)
    {
        // WinForms can defer thumb tracking until release. Read the full 32-bit
        // track position instead of the truncated high word of WM_VSCROLL.
        if(message.Msg==0x115&&((long)message.WParam&0xffff)==5)
        {
            var info=new ScrollInfo{Size=System.Runtime.InteropServices.Marshal.SizeOf<ScrollInfo>(),Mask=0x10};
            if(GetScrollInfo(Handle,1,ref info)){TrackVerticalScroll(info.TrackPosition);message.Result=IntPtr.Zero;return;}
        }
        base.WndProc(ref message);
    }
}
public sealed partial class MainForm
{
    int activationGeneration;
    protected override void OnDeactivate(EventArgs e)
    {
        activationGeneration++;
        panel.PreserveFocusScroll=true;
        base.OnDeactivate(e);
    }
    protected override void OnActivated(EventArgs e)
    {
        // The guard is already active before Windows restores the previous child focus.
        base.OnActivated(e);
        if(!panel.PreserveFocusScroll||!IsHandleCreated)return;
        int generation=activationGeneration;
        BeginInvoke(new Action(()=>{if(!IsDisposed&&activationGeneration==generation)panel.PreserveFocusScroll=false;}));
    }
}
