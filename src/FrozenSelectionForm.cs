using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// Owns the immutable desktop pixels. Selection decorations never enter saved pixels.
internal sealed class FrozenDesktop : IDisposable
{
    internal readonly Rectangle Bounds;
    internal readonly byte[] Pixels;
    internal readonly Bitmap Image;
    GCHandle pinnedPixels;PickerContrastTiles? contrastTiles;
    internal FrozenDesktop(Rectangle bounds,byte[] pixels)
    {
        Bounds=bounds;Pixels=pixels;if(pixels.Length!=checked(bounds.Width*bounds.Height*4))throw new ArgumentException(nameof(pixels));
        pinnedPixels=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try{Image=new Bitmap(bounds.Width,bounds.Height,checked(bounds.Width*4),PixelFormat.Format32bppRgb,pinnedPixels.AddrOfPinnedObject());}
        catch{pinnedPixels.Free();throw;}
    }
    internal Point Clamp(Point p)=>new(Math.Clamp(p.X,Bounds.Left,Bounds.Right-1),Math.Clamp(p.Y,Bounds.Top,Bounds.Bottom-1));
    Bitmap? contrastImage;
    PickerBitmapCopy? backgroundCopy,contrastCopy;
    internal PickerBitmapCopy BackgroundCopy=>backgroundCopy??=new(Image);
    internal PickerBitmapCopy ContrastCopy=>contrastCopy??=new(ContrastImage);
    internal void CopyContrast(IntPtr target,Point destination,Rectangle source)=>(contrastTiles??=new(Pixels,Bounds.Size)).Copy(target,destination,source);
    internal Bitmap ContrastImage
    {
        get
        {
            if(contrastImage is not null)return contrastImage;
            var image=new Bitmap(Bounds.Width,Bounds.Height,PixelFormat.Format1bppIndexed);
            var palette=image.Palette;palette.Entries[0]=Color.Black;palette.Entries[1]=Color.White;image.Palette=palette;
            var data=image.LockBits(new Rectangle(Point.Empty,Bounds.Size),ImageLockMode.WriteOnly,PixelFormat.Format1bppIndexed);
            try
            {
                var row=new byte[Math.Abs(data.Stride)];
                for(int y=0;y<Bounds.Height;y++)
                {
                    Array.Clear(row);
                    for(int x=0;x<Bounds.Width;x++){int i=(y*Bounds.Width+x)*4;if(Pixels[i+2]*299+Pixels[i+1]*587+Pixels[i]*114<128000)row[x>>3]|=(byte)(0x80>>(x&7));}
                    Marshal.Copy(row,0,data.Scan0+y*data.Stride,row.Length);
                }
            }
            finally{image.UnlockBits(data);}
            return contrastImage=image;
        }
    }
    internal Color ColorAt(Point p){p=Clamp(p);int i=((p.Y-Bounds.Top)*Bounds.Width+p.X-Bounds.Left)*4;return Color.FromArgb(Pixels[i+2],Pixels[i+1],Pixels[i]);}
    internal byte[] Crop(Rectangle rectangle)=>ScreenshotService.Crop(Pixels,Bounds.Size,new Rectangle(rectangle.X-Bounds.X,rectangle.Y-Bounds.Y,rectangle.Width,rectangle.Height));
    internal byte[] PixelsForSave(Rectangle selection,bool ownsPixels)
        =>ownsPixels&&selection==Bounds?Pixels:Crop(selection);
    public void Dispose(){backgroundCopy?.Dispose();contrastCopy?.Dispose();contrastTiles?.Dispose();contrastImage?.Dispose();Image.Dispose();if(pinnedPixels.IsAllocated)pinnedPixels.Free();}
}
internal sealed partial class FrozenSelectionForm : Form
{
    readonly FrozenDesktop desktop;readonly Settings settings;readonly List<CaptureWindow>? windows;
    static readonly Font selectionFont=new("맑은 고딕",12);
    static readonly Font selectionBoldFont=new("맑은 고딕",12,FontStyle.Bold);
    readonly System.Windows.Forms.Timer repeat=new(){Interval=200};
    readonly System.Windows.Forms.Timer previewTimer=new(){Interval=16};
    internal Func<long> MotionClock=()=>Environment.TickCount64;
    readonly Dictionary<Keys,(long Started,long Processed)> arrows=new();
    Size preferredInfoSize;
    long? inputTime;long lastCursorWarp=long.MinValue,lastMouseSampleTime=long.MinValue;bool keyboardCursorPending;
    long inputStamp,lastWarpStamp;
    bool visualDirty=true,infoDirty=true;long lastInfoRefresh;
    PreviewState? infoPreview;Bitmap? infoImage;readonly PickerPaintBuffers paintBuffers;
    PreviewState? pendingPreview,paintedPreview;
    sealed record PreviewState(Point Pointer,Rectangle Monitor,Rectangle Selection,Rectangle Panel,bool LockX,bool LockY,bool Crosshair);
    Point pointer,mousePosition;Point? anchor;bool lockX,lockY,cursorHidden,finishing,printScreenDown;Keys direction;
    internal Rectangle SelectedArea;
    internal CaptureWindow? SelectedWindow;
    internal bool CopiedColor,CopyColorFailed;
    internal bool PassiveInput;
    RegionCaptureInput? captureInput;
    bool drainingInput;
    [DllImport("user32.dll",SetLastError=true)]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    protected override bool ShowWithoutActivation=>PassiveInput||base.ShowWithoutActivation;
    protected override CreateParams CreateParams{get{var p=base.CreateParams;if(PassiveInput)p.ExStyle|=0x08000000;return p;}}
    internal async Task<DialogResult> ShowPassiveAsync()
    {
        PassiveInput=true;var finished=new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        FormClosedEventHandler closed=(_,_)=>finished.TrySetResult(DialogResult);FormClosed+=closed;
        // Form.SetVisibleCore explicitly focuses TopMost forms even with ShowWithoutActivation.
        // Raise the HWND natively only after the managed Show has finished, with SWP_NOACTIVATE.
        try{TopMost=false;captureInput=new(Handle,settings);Show();if(!SetWindowPos(Handle,(IntPtr)(-1),0,0,0,0,0x213))throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());return await finished.Task;}
        finally{captureInput?.End();FormClosed-=closed;}
    }
    internal void ApplyCapturedInput(RegionInputPacket packet)
    {
        if(finishing||IsDisposed)return;
        var previous=(inputTime,inputStamp);
        inputTime=packet.Time;inputStamp=packet.SampleStamp;
        try
        {
            if(packet.Button!=MouseButtons.None)
            {
                var local=PointToClient(packet.Position);var e=new MouseEventArgs(packet.Button,1,local.X,local.Y,0);
                if(packet.Down)OnMouseDown(e);else OnMouseUp(e);
            }
            else if(packet.Down)
            {
                if((packet.Key&Keys.KeyCode)!=Keys.Escape)UpdateMouse(packet.Position,button:true);
                if((packet.Key&Keys.KeyCode)==Keys.PrintScreen)printScreenDown=true;
                bool handled=HandleKey(packet.Key);
                if(handled&&!finishing){SynchronizeCursor();FlushPreview(true);}
            }
            else OnKeyUp(new KeyEventArgs(packet.Key));
        }
        finally{(inputTime,inputStamp)=previous;}
    }
    readonly bool showBackgroundCropNotice;
    internal FrozenSelectionForm(FrozenDesktop desktop,Settings settings,bool clientOnly,bool showBackgroundCropNotice=false)
    {
        this.desktop=desktop;this.settings=settings;this.showBackgroundCropNotice=showBackgroundCropNotice;paintBuffers=new(desktop.Bounds.Size);
        if(clientOnly)windows=WindowCapture.Enumerate(true).Where(w=>!settings.ExcludeMainWindowFromCapture||w.ProcessId!=Environment.ProcessId).ToList();
        AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;Bounds=desktop.Bounds;KeyPreview=true;SetStyle(ControlStyles.Opaque|ControlStyles.AllPaintingInWmPaint,true);DoubleBuffered=false;Font=selectionFont;
        preferredInfoSize=MeasureInfoSize();
        // Measure deltas in the same bounds as the logical pointer, even after a display change.
        mousePosition=pointer=desktop.Clamp(Cursor.Position);
        repeat.Tick+=(s,e)=>{repeat.Stop();SynchronizeMotion(MotionClock());};
        previewTimer.Tick+=(s,e)=>RefreshPreview(false);
        Shown+=(s,e)=>{StartupBenchmarks.Probe?.Invoke("picker-before-affinity");Native.SetWindowDisplayAffinity(Handle,0x11);StartupBenchmarks.Probe?.Invoke("picker-affinity-ready");Cursor.Hide();cursorHidden=true;previewTimer.Start();if(!PassiveInput)Activate();};
        Deactivate+=(s,e)=>{if(Visible&&!PassiveInput)Finish(false);};
        FormClosed+=(s,e)=>RestoreCursor();
    }
    Point Local(Point p)=>PointToClient(p);
    internal void SetPointer(Point p)
    {
        var next=desktop.Clamp(new Point(lockX?pointer.X:p.X,lockY?pointer.Y:p.Y));
        if(pointer==next)return;pointer=next;visualDirty=true;
    }
    internal Rectangle Selection=>anchor is Point a?Rectangle.FromLTRB(Math.Min(a.X,pointer.X),Math.Min(a.Y,pointer.Y),Math.Max(a.X,pointer.X)+1,Math.Max(a.Y,pointer.Y)+1):Rectangle.Empty;
    CaptureWindow? HoverWindow()=>windows?.FirstOrDefault(w=>w.Bounds.Contains(pointer));
    void Finish(bool accept)
    {
        if(finishing)return;
        SynchronizeMotion(inputTime??MotionClock());
        if(accept)
        {
            if(windows!=null){SelectedWindow=HoverWindow();if(SelectedWindow==null||!WindowCapture.TryClientBounds(SelectedWindow.Handle,out var bounds))return;SelectedArea=bounds;}
            else{if(anchor==null)return;SelectedArea=Selection;}
        }
        repeat.Stop();previewTimer.Stop();arrows.Clear();direction=Keys.None;
        if(accept){keyboardCursorPending=true;SynchronizeCursor(final:true);}
        finishing=true;captureInput?.End();DialogResult=accept?DialogResult.OK:DialogResult.Cancel;Close();
    }
    void PollPhysicalMouse()
    {
        if(!Visible||finishing)return;var position=desktop.Clamp(Cursor.Position);
        if(position!=mousePosition)UpdateMouse(position,polled:true);
    }
    void UpdateMouse(Point position,bool button=false,bool polled=false)
    {
        long time=polled?MotionClock():inputTime??MotionClock();
        // A new press can share the same system tick as a completed keyboard warp.
        if(button&&inputStamp!=0)
        {
            if(inputStamp<=lastWarpStamp)return;
        }
        else if(!CapturePointerPolicy.AcceptSample(time,lastMouseSampleTime,lastCursorWarp,button))return;
        // Polling covers windows that receive mouse-move messages instead of our overlay.
        // Delta tracking retains a keyboard correction even when Windows rejects a warp.
        SynchronizeMotion(time);
        position=desktop.Clamp(position);
        var next=CapturePointerPolicy.Move(pointer,mousePosition,position,desktop.Bounds,lockX,lockY);
        mousePosition=position;lastMouseSampleTime=Math.Max(lastMouseSampleTime,time);SetPointer(next);
    }
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);UpdateMouse(PointToScreen(e.Location));FlushPreview(true);}
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);if(e.Button==MouseButtons.Right){Finish(false);return;}if(e.Button!=MouseButtons.Left)return;
        UpdateMouse(PointToScreen(e.Location),button:true);if(windows!=null){Finish(true);return;}if(anchor==null){anchor=pointer;visualDirty=true;FlushPreview(true);}else Finish(true);
    }
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);}
    static bool Matches(Keys data,string configured)
    {
        if(string.IsNullOrWhiteSpace(configured))return false;(uint Mod,uint Key) p;try{p=Native.ParseKey(configured);}catch(ArgumentException){return false;}
        uint modifiers=((data&Keys.Alt)!=0?1u:0)|((data&Keys.Control)!=0?2u:0)|((data&Keys.Shift)!=0?4u:0);
        return (p.Mod&7)==modifiers&&p.Key==(uint)(data&Keys.KeyCode);
    }
    // Operate on the logical pointer set by the input source, including explicit test coordinates.
    internal bool HandleKey(Keys data)
    {
        SynchronizeMotion(inputTime??MotionClock());
        var key=data&Keys.KeyCode;
        if(key==Keys.Escape){Finish(false);return true;}
        if(Matches(data,settings.CaptureLockXKey)){lockX=!lockX;keyboardCursorPending=true;visualDirty=true;return true;}
        if(Matches(data,settings.CaptureLockYKey)){lockY=!lockY;keyboardCursorPending=true;visualDirty=true;return true;}
        if(Matches(data,settings.CaptureCopyKey)){var c=desktop.ColorAt(pointer);try{Clipboard.SetText($"{c.R}, {c.G}, {c.B}");CopiedColor=true;}catch(ExternalException){CopyColorFailed=true;}Finish(false);return true;}
        if(key is Keys.Enter or Keys.Space){if(windows!=null||anchor!=null)Finish(true);else{anchor=pointer;visualDirty=true;}return true;}
        if(key is Keys.Left or Keys.Right or Keys.Up or Keys.Down){if(!arrows.ContainsKey(key)){arrows[key]=(inputTime??MotionClock(),0);direction=key;MoveArrow(key,1);repeat.Interval=settings.RegionArrowInitialDelayMs;repeat.Start();}return true;}
        return false;
    }
    [DllImport("user32.dll")]static extern int GetMessageTime();
    [DllImport("user32.dll")]static extern uint GetMessagePos();
    void SampleKeyMessage()
    {
        if(!Visible||finishing)return;
        var pos=GetMessagePos();
        UpdateMouse(new Point(unchecked((short)pos),unchecked((short)(pos>>16))),button:true);
    }
    long MessageTime()
    {
        // Input queued during a slow paint must stop movement at the input time,
        // rather than extending the hold until that paint finally returns.
        uint age=unchecked((uint)Environment.TickCount-(uint)GetMessageTime());
        return age<10000?MotionClock()-age:MotionClock();
    }
    internal void DrainCapturedInput(System.Collections.Concurrent.ConcurrentQueue<RegionInputPacket> packets)
    {
        if(drainingInput||!packets.TryDequeue(out var packet))return;
        // Warping between queued keys would invalidate the later packets' physical coordinates.
        drainingInput=true;
        try
        {
            do
            {
                ApplyCapturedInput(packet);
                if(finishing||IsDisposed)return;
            }while(packets.TryDequeue(out packet));
        }
        finally{drainingInput=false;}
        SynchronizeCursor();
    }
    protected override void WndProc(ref Message m)
    {
        if(PassiveInput&&m.Msg==0x21){m.Result=(IntPtr)3;return;}
        if(m.Msg==RegionCaptureInput.MessageId){if(captureInput!=null)DrainCapturedInput(captureInput.Packets);return;}
        long? previous=inputTime;
        var previousPaint=nativePaintRegion;using var update=m.Msg==0xF?ReadUpdateRegion():null;if(update is not null)nativePaintRegion=update;
        if(m.Msg is 0x101 or 0x105 or 0x200 or 0x201 or 0x204)inputTime=MessageTime();
        try{base.WndProc(ref m);}finally{inputTime=previous;nativePaintRegion=previousPaint;}
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        long? previous=inputTime;if(msg.Msg is 0x100 or 0x104)inputTime=MessageTime();
        try
        {
            if((keyData&Keys.KeyCode)==Keys.PrintScreen)
            {
                if(printScreenDown)return true;
                printScreenDown=true;
                if(Native.WindowsKeyDown())return base.ProcessCmdKey(ref msg,keyData);
            }
            if(msg.Msg is 0x100 or 0x104)SampleKeyMessage();
            else PollPhysicalMouse();
            bool handled=HandleKey(keyData);
            if(handled&&!finishing){SynchronizeCursor();FlushPreview(true);}return handled||base.ProcessCmdKey(ref msg,keyData);
        }
        finally{inputTime=previous;}
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        SynchronizeMotion(inputTime??MotionClock());
        if(e.KeyCode==Keys.PrintScreen)
        {
            bool releaseOnly=!printScreenDown;
            printScreenDown=false;
            if(releaseOnly&&!Native.WindowsKeyDown()){SampleKeyMessage();HandleKey(e.KeyData);}
        }
        base.OnKeyUp(e);
        if(arrows.Remove(e.KeyCode)){direction=arrows.Keys.LastOrDefault();if(arrows.Count==0)repeat.Stop();SynchronizeCursor();FlushPreview(true);}
    }
    internal static long RepeatsDue(long elapsedMilliseconds,int initialDelayMs=200,int repeatDelayMs=10)=>elapsedMilliseconds<initialDelayMs?0:1+(elapsedMilliseconds-initialDelayMs)/repeatDelayMs;
    internal void SynchronizeMotion(long now)
    {
        if(arrows.Count==0||finishing)return;
        long dx=0,dy=0;
        foreach(var key in arrows.Keys.ToArray())
        {
            var state=arrows[key];long due=RepeatsDue(now-state.Started,settings.RegionArrowInitialDelayMs,settings.RegionArrowRepeatDelayMs),steps=due-state.Processed;
            if(steps<=0)continue;arrows[key]=(state.Started,due);var delta=ArrowDelta(key,steps);dx+=delta.X;dy+=delta.Y;
        }
        if(dx==0&&dy==0)return;repeat.Stop();MovePointer(dx,dy);
    }
    (long X,long Y) ArrowDelta(Keys key,long steps)
    {
        bool cancelX=arrows.ContainsKey(Keys.Left)&&arrows.ContainsKey(Keys.Right),cancelY=arrows.ContainsKey(Keys.Up)&&arrows.ContainsKey(Keys.Down);
        return (cancelX?0:key==Keys.Left?-steps:key==Keys.Right?steps:0,cancelY?0:key==Keys.Up?-steps:key==Keys.Down?steps:0);
    }
    void MoveArrow(Keys key,long steps){var delta=ArrowDelta(key,steps);MovePointer(delta.X,delta.Y);}
    void MovePointer(long dx,long dy){SetPointer(new Point((int)Math.Clamp(pointer.X+dx,desktop.Bounds.Left,desktop.Bounds.Right-1),(int)Math.Clamp(pointer.Y+dy,desktop.Bounds.Top,desktop.Bounds.Bottom-1)));keyboardCursorPending=true;}
    void SynchronizeCursor(bool final=false)
    {
        if(drainingInput&&!final)return;
        if(!Visible||!CapturePointerPolicy.NeedsWarp(keyboardCursorPending,lockX,lockY,direction!=Keys.None))return;
        var before=Cursor.Position;
        if(before!=pointer)
        {
            Cursor.Position=pointer;
            var after=Cursor.Position;
            // If Windows denied the warp, keep the last processed physical sample as the delta origin.
            if(after!=before)
            {
                lastWarpStamp=System.Diagnostics.Stopwatch.GetTimestamp();
                mousePosition=desktop.Clamp(after);lastCursorWarp=MotionClock();lastMouseSampleTime=Math.Max(lastMouseSampleTime,lastCursorWarp);
            }
        }
        keyboardCursorPending=false;
    }
    PreviewState CurrentPreview()
    {
        var monitor=Rectangle.Intersect(Screen.FromPoint(pointer).Bounds,desktop.Bounds);if(monitor.IsEmpty)monitor=desktop.Bounds;
        var selection=Selection;
        if(windows!=null){var window=HoverWindow();selection=window!=null&&WindowCapture.TryClientBounds(window.Handle,out var rect)?rect:Rectangle.Empty;}
        var m=new Rectangle(Local(monitor.Location),monitor.Size);int width=Math.Min(preferredInfoSize.Width,m.Width-16),height=Math.Min(preferredInfoSize.Height,m.Height-16);
        int x=pointer.X<monitor.Left+monitor.Width/2?m.Right-width-8:m.Left+8,y=pointer.Y<monitor.Top+monitor.Height/2?m.Bottom-height-8:m.Top+8;
        return new(pointer,monitor,selection,new Rectangle(x,y,width,height),lockX,lockY,anchor is null);
    }
    void AddDamage(Region damage,PreviewState state)
    {
        var p=Local(state.Pointer);var m=new Rectangle(Point.Empty,desktop.Bounds.Size);
        if(state.Crosshair){damage.Union(new Rectangle(m.Left,p.Y,m.Width,1));damage.Union(new Rectangle(p.X,m.Top,1,m.Height));}
        if(state.Selection.IsEmpty)return;
        var r=new Rectangle(Local(state.Selection.Location),state.Selection.Size);
        damage.Union(new Rectangle(r.Left,r.Top,r.Width,1));damage.Union(new Rectangle(r.Left,r.Bottom-1,r.Width,1));
        damage.Union(new Rectangle(r.Left,r.Top,1,r.Height));damage.Union(new Rectangle(r.Right-1,r.Top,1,r.Height));
    }
    internal Region PreviewDamage()=>BuildDamage(true);
    Region BuildDamage(bool includePanel)
    {
        if(paintedPreview is null)return new Region(ClientRectangle);
        var current=CurrentPreview();var damage=new Region();damage.MakeEmpty();AddDamage(damage,paintedPreview);AddDamage(damage,current);
        if(includePanel||paintedPreview.Panel!=current.Panel){damage.Union(paintedPreview.Panel);damage.Union(current.Panel);}
        damage.Intersect(ClientRectangle);return damage;
    }
    void FlushPreview(bool immediate=false)
    {
        if(!visualDirty||finishing)return;
        using var damage=BuildDamage(infoDirty);pendingPreview=CurrentPreview();visualDirty=false;Invalidate(damage);
        if(immediate&&Visible&&!painting)Update();
    }
    internal void RefreshPreview()=>RefreshPreview(true);
    void RefreshPreview(bool forceInfo)
    {
        PollPhysicalMouse();SynchronizeMotion(MotionClock());SynchronizeCursor();MaintainSelectionZOrder();
        long now=Environment.TickCount64;var current=CurrentPreview();
        if((forceInfo||now-lastInfoRefresh>=33)&&infoPreview!=current){infoDirty=true;visualDirty=true;infoPreview=current;lastInfoRefresh=now;}
        FlushPreview();
    }
    void RestoreCursor(){if(cursorHidden){Cursor.Show();cursorHidden=false;}}
    protected override void Dispose(bool disposing){if(disposing){captureInput?.End();repeat.Dispose();previewTimer.Dispose();paintBuffers.Dispose();infoImage?.Dispose();RestoreCursor();}base.Dispose(disposing);}
}

