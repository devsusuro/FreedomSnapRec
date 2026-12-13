namespace FreedomSnapRec;

public sealed partial class AreaForm : Form
{
    const int Border=4, Bar=30;
    Point dragStart; Rectangle initial;
    int resizeCorner;
    bool dragging,resolutionPressed;
    internal int ArrowInitialDelayMs=200,ArrowRepeatDelayMs=10;
    readonly System.Windows.Forms.Timer moveTimer=new(){Interval=200};
    readonly System.Windows.Forms.Timer screenshotTimer=new(){Interval=100};
    bool screenshotFlash;
    Keys direction;readonly HashSet<Keys> moveKeys=new();
    readonly System.Diagnostics.Stopwatch held=new();
    bool resizeWithKeys;
    Rectangle lastNotifiedArea;
    Size visualSize;
    Color visualColor;
    string? visualText;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool CaptionAtBottom{get;private set;}
    internal int CaptionTop=>CaptionAtBottom?Height-Bar:0;
    int CaptureTop=>CaptionAtBottom?Border:Bar+Border;
    int FrameTop=>CaptionAtBottom?0:Bar;
    int FrameBottom=>FrameTop+Height-Bar;
    internal Rectangle CaptionBarBounds=>new(0,CaptionTop,ClientSize.Width,Bar);
    public bool Locked;
    internal bool DrawingMode;
    public bool MovementLocked;
    public Rectangle? MovementBounds;
    public bool Paused;
    public bool Saving;
    public bool FixedArea;
    public string? FixedAreaLabel;
    public string RecordingTime="";
    internal string RecordingSizeNotice="";
    internal string AreaDescription=>AreaPresets.Describe(CaptureArea);
    internal Rectangle ResolutionBounds=>new(CaptionTextBounds.Left,CaptionTop,Math.Max(0,Math.Min(CaptionTextBounds.Width,TextRenderer.MeasureText($"{CaptureArea.Width}×{CaptureArea.Height}",Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width)),Bar);
    internal Rectangle PresetMenuBounds=>new(0,CaptionTop,Math.Min(CaptionTextBounds.Right,TextRenderer.MeasureText(AreaDescription,Font).Width+16),Bar);
    internal string BarText=>$"{AreaDescription}   {(Locked?(RecordingTime.Length>0?RecordingTime+"  ":"")+RecordingSizeNotice+(DrawingMode?"  "+L.T("area.drawingHint"):""):DrawingMode?L.T("area.drawingHint"):FixedArea?FixedAreaLabel??L.T("area.full"):L.T("area.idle"))}";
    internal AreaBorderColors BorderColors=AreaBorderColors.Default;
    public Color BorderColor=>Saving?BorderColors.Saving:screenshotFlash?BorderColors.Screenshot:Locked?(Paused?Color.DarkOrange:BorderColors.Recording):BorderColors.Idle;
    internal void FlashScreenshot(){if(!Visible)return;screenshotFlash=true;screenshotTimer.Stop();screenshotTimer.Start();RefreshVisual();}
    internal void EndScreenshotFlash(){screenshotTimer.Stop();screenshotFlash=false;RefreshVisual();}
    public event Action<Rectangle>? AreaChanged;
    public event Action? RecordRequested;
    public event Action<Point>? PresetMenuRequested;
    internal event Action? ResolutionRequested;
    public Rectangle CaptureArea => new(Left+Border,Top+CaptureTop,Width-2*Border,Height-Bar-2*Border);
    public AreaForm(Rectangle area)
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.Manual; FormBorderStyle=FormBorderStyle.None; TopMost=true;
        BackColor=Color.Magenta; TransparencyKey=Color.Magenta; KeyPreview=true; ShowInTaskbar=false;
        MinimumSize=new Size(24,54); SetArea(area);
        MouseDown+=(s,e)=> { if(e.Button==MouseButtons.Left&&!Locked&&ResolutionBounds.Contains(e.Location)){resolutionPressed=true;dragStart=Cursor.Position;initial=Bounds;Capture=true;return;}if(CaptionActionBounds.Contains(e.Location)||MovementLocked || FixedArea || e.Button!=MouseButtons.Left) return; initial=Bounds; dragStart=Cursor.Position;
            resizeCorner=CornerAt(e.Location);dragging=resizeCorner==0;Capture=true; };
        MouseMove+=(s,e)=>
        {
            if(resolutionPressed)
            {
                if(MovementLocked||FixedArea)return;
                var threshold=SystemInformation.DragSize;
                var clickBox=new Rectangle(dragStart.X-threshold.Width/2,dragStart.Y-threshold.Height/2,threshold.Width,threshold.Height);
                if(clickBox.Contains(Cursor.Position))return;
                resolutionPressed=false;dragging=true;resizeCorner=0;
            }
            if(!dragging&&resizeCorner==0&&!Locked&&ResolutionBounds.Contains(e.Location)){Cursor=Cursors.Hand;return;}
            if(MovementLocked||FixedArea){Cursor=Cursors.Default;return;}
            if(!dragging && resizeCorner==0){UpdateCursor(e.Location);return;}
            if(resizeCorner!=0&&Locked)return;
            var d=new Size(Cursor.Position.X-dragStart.X,Cursor.Position.Y-dragStart.Y);
            if(resizeCorner!=0)Bounds=ResizeFrom(initial,resizeCorner,d);
            else MoveWindowTo(initial.Location+d); Notify();
        };
        MouseUp+=(s,e)=> { if(e.Button==MouseButtons.Right){if(PresetMenuBounds.Contains(e.Location))PresetMenuRequested?.Invoke(PointToScreen(e.Location));return;}if(e.Button!=MouseButtons.Left)return;if(resolutionPressed){bool open=!Locked&&ResolutionBounds.Contains(e.Location);resolutionPressed=false;Capture=false;if(open)ResolutionRequested?.Invoke();return;}dragging=false;resizeCorner=0;Capture=false;UpdateCursor(e.Location);Notify(); };
        MouseCaptureChanged+=(s,e)=>{if(!Capture){dragging=false;resizeCorner=0;resolutionPressed=false;}};
        MouseLeave+=(s,e)=>{if(!dragging&&resizeCorner==0)Cursor=Cursors.Default;};
        MouseDoubleClick+=(s,e)=>{if(e.Button==MouseButtons.Left&&!CaptionActionBounds.Contains(e.Location)&&!ResolutionBounds.Contains(e.Location)&&CornerAt(e.Location)==0)RecordRequested?.Invoke();};
        moveTimer.Tick+=(s,e)=>
        {
            if(direction==Keys.None||MovementLocked||FixedArea)return;
            ApplyArrow(ArrowStep(held.ElapsedMilliseconds,ArrowInitialDelayMs));moveTimer.Interval=ArrowRepeatDelayMs;
        };
        KeyDown+=(s,e)=>
        {
            if(e.KeyCode is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
            {
                resizeWithKeys=e.Shift;
                if(!MovementLocked&&!FixedArea&&moveKeys.Add(e.KeyCode))
                {
                    direction=e.KeyCode;if(moveKeys.Count==1)held.Restart();ApplyArrow(1,e.KeyCode);moveTimer.Interval=ArrowInitialDelayMs;moveTimer.Start();
                }
                e.Handled=true;e.SuppressKeyPress=true;
            }
            else if(e.KeyCode is Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey)resizeWithKeys=true;
        };
        KeyUp+=(s,e)=> { if(moveKeys.Remove(e.KeyCode)){if(moveKeys.Count==0)StopMove();else direction=moveKeys.Last();}else if(e.KeyCode is Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey)resizeWithKeys=false; };
        Deactivate+=(s,e)=>StopMove();
        screenshotTimer.Tick+=(s,e)=>EndScreenshotFlash();
        VisibleChanged+=(s,e)=>{if(!Visible){CancelInteraction();EndScreenshotFlash();}};
        InitializeCaptionActions();
    }
    protected override bool IsInputKey(Keys keyData)=> (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);
    internal int CornerAt(Point point)
    {
        if(Locked||MovementLocked||FixedArea||point.Y<FrameTop||point.Y>=FrameBottom||point.X<0||point.X>=Width)return 0;
        int topCornerEnd=Math.Min(CaptureTop+18,FrameTop+(FrameBottom-FrameTop)/2);
        if(point.Y<topCornerEnd)
        {
            bool topEdge=point.Y<CaptureTop;
            int cornerWidth=topEdge?Math.Min(18,Width/3):Border;
            if(point.X<cornerWidth)return -4;
            if(point.X>=Width-cornerWidth)return 4;
            if(topEdge)return 5;
        }
        if(point.Y>=FrameBottom-18){if(point.X<18)return -1;if(point.X>=Width-18)return 1;}
        if(point.X<Border)return -2;if(point.X>=Width-Border)return 2;
        return point.Y>=FrameBottom-Border?3:0;
    }
    void UpdateCursor(Point point){Cursor=CornerAt(point) switch{-1 or 4=>Cursors.SizeNESW,1 or -4=>Cursors.SizeNWSE,-2 or 2=>Cursors.SizeWE,3 or 5=>Cursors.SizeNS,_=>Locked&&!MovementLocked&&!FixedArea?Cursors.SizeAll:Cursors.Default};}
    internal static Rectangle ResizeFrom(Rectangle initial,int corner,Size delta)
    {
        bool left=corner is -1 or -2 or -4,horizontal=corner is -1 or 1 or -2 or 2 or -4 or 4;
        bool top=corner is -4 or 4 or 5,vertical=top||corner is -1 or 1 or 3;
        int width=Math.Max(24,initial.Width+(horizontal?(left?-delta.Width:delta.Width):0));
        int height=Math.Max(54,initial.Height+(vertical?(top?-delta.Height:delta.Height):0));
        return new Rectangle(left?initial.Right-width:initial.Left,top?initial.Bottom-height:initial.Top,width,height);
    }
    void MoveWindowTo(Point location)
    {
        var capture=new Rectangle(location.X+Border,location.Y+CaptureTop,CaptureArea.Width,CaptureArea.Height);
        if(MovementBounds is Rectangle bounds)capture=CaptureMovement.Clamp(capture,bounds);
        Location=new Point(capture.X-Border,capture.Y-CaptureTop);
    }
    internal static int ArrowStep(long milliseconds,int initialDelayMs=200)
    {
        long repeats=Math.Max(0,milliseconds-initialDelayMs)/25;
        return repeats<16?1:(int)Math.Min(20,2+(repeats-16)/8);
    }
    Size ArrowDelta(int step,Keys? added=null)
    {
        int x=(moveKeys.Contains(Keys.Right)?1:0)-(moveKeys.Contains(Keys.Left)?1:0),y=(moveKeys.Contains(Keys.Down)?1:0)-(moveKeys.Contains(Keys.Up)?1:0);
        if(added is Keys.Left or Keys.Right)y=0;else if(added is Keys.Up or Keys.Down)x=0;
        return new Size(x*step,y*step);
    }
    void ApplyArrow(int step,Keys? added=null)
    {
        if(MovementLocked||FixedArea)return;var delta=ArrowDelta(step,added);
        if(!resizeWithKeys){MoveWindowTo(Location+delta);Notify();return;}
        if(Locked)return;Bounds=ResizeFrom(Bounds,1,delta);Notify();
    }
    internal void CancelInteraction(){StopMove();dragging=false;resolutionPressed=false;resizeCorner=0;Capture=false;}
    void StopMove(){moveKeys.Clear();direction=Keys.None;resizeWithKeys=false;moveTimer.Stop();held.Reset();}
    void Notify()
    {
        var current=CaptureArea;
        // Complete the small header repaint before the next drag event; otherwise
        // continuous mouse traffic can defer WM_PAINT until dragging stops.
        RefreshVisual(dragging||resizeCorner!=0||direction!=Keys.None);
        if(current==lastNotifiedArea)return;
        lastNotifiedArea=current;AreaChanged?.Invoke(current);
    }
    internal void RefreshVisual(bool immediate=false)
    {
        var text=BarText;var color=BorderColor;var size=ClientSize;bool changed=false;
        if(size!=visualSize||color!=visualColor){Invalidate();changed=true;}
        else if(text!=visualText){Invalidate(CaptionBarBounds);changed=true;}
        visualSize=size;visualColor=color;visualText=text;
        if(immediate&&changed&&Visible&&IsHandleCreated)Update();
    }
    internal void RecoverCaption()
    {
        var bar=CaptionBarBounds;
        bar.Offset(Location);
        var monitors=Screen.AllScreens.Select(s=>s.Bounds).ToArray();
        var delta=CaptionRecovery(bar,CaptureArea,monitors);
        if(delta!=Size.Empty){Location+=delta;Notify();}
    }

    internal static Size CaptionRecovery(Rectangle bar,Rectangle capture,Rectangle[] monitors)
    {
        if(monitors.Length==0)return Size.Empty;
        // A bar spanning adjacent screens can still be dragged on either one.
        var usable=monitors.Where(m=>bar.Top>=m.Top-1&&bar.Bottom<=m.Bottom+1)
            .Select(m=>Rectangle.Intersect(bar,m)).Where(r=>r.Width>0).OrderBy(r=>r.Left);
        int visible=0,right=bar.Left;
        foreach(var part in usable)
        {
            visible+=Math.Max(0,part.Right-Math.Max(right,part.Left));
            right=Math.Max(right,part.Right);
        }
        if((long)visible*4>bar.Width)return Size.Empty;
        var monitor=monitors.OrderByDescending(m=>{
            var overlap=Rectangle.Intersect(capture,m);
            return (long)overlap.Width*overlap.Height;
        }).ThenBy(m=>{
            double dx=Math.Max(0,Math.Max(m.Left-bar.Right,bar.Left-m.Right));
            double dy=Math.Max(0,Math.Max(m.Top-bar.Bottom,bar.Top-m.Bottom));
            return dx*dx+dy*dy;
        }).First();
        int width=Math.Max(0,Math.Min(bar.Right,monitor.Right)-Math.Max(bar.Left,monitor.Left));
        int required=Math.Min(monitor.Width,(bar.Width*3+3)/4);
        int x=(long)width*4<=bar.Width?Math.Clamp(bar.Left,monitor.Left+required-bar.Width,monitor.Right-required):bar.Left;
        int y=bar.Top<monitor.Top-1?monitor.Top:bar.Bottom>monitor.Bottom+1?monitor.Bottom-bar.Height:bar.Top;
        return new Size(x-bar.Left,y-bar.Top);
    }
    public void SetArea(Rectangle area)
    {
        Bounds=new Rectangle(area.X-Border,area.Y-CaptureTop,area.Width+2*Border,area.Height+Bar+2*Border);
        lastNotifiedArea=CaptureArea;RefreshVisual();
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.SetWindowDisplayAffinity(Handle,0x11);
    }

    internal void IncludeInScreenshot(Rectangle screenshotBounds,byte[] pixels)
    {
        if(!CaptureArea.Contains(screenshotBounds))
            ScreenshotService.CompositeWindow(this,screenshotBounds,pixels);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        using var p=new Pen(BorderColor,Border);
        e.Graphics.DrawRectangle(p,Border/2,FrameTop+Border/2,Width-Border,Height-Bar-Border);
        using var b=new SolidBrush(Color.FromArgb(35,45,58));e.Graphics.FillRectangle(b,CaptionBarBounds);
        TextRenderer.DrawText(e.Graphics,BarText,Font,CaptionTextBounds,Color.White,TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
    }
    protected override void Dispose(bool disposing){if(disposing){moveTimer.Dispose();screenshotTimer.Dispose();captionTips.Dispose();}base.Dispose(disposing);}
}

public sealed class SelectionForm : Form
{
    Point start,end; bool selecting;
    public Rectangle? SelectedArea;
    public SelectionForm()
    {
        AutoScaleMode=AutoScaleMode.None;Bounds=SystemInformation.VirtualScreen;FormBorderStyle=FormBorderStyle.None;
        BackColor=Color.Black;Opacity=.35;TopMost=true;Cursor=Cursors.Cross;KeyPreview=true;
        MouseDown+=(s,e)=>{start=end=e.Location;selecting=true;Capture=true;};
        MouseMove+=(s,e)=>{if(selecting){end=e.Location;Invalidate();}};
        MouseUp+=(s,e)=>{end=e.Location;var r=GetRect(); if(r.Width>=16&&r.Height>=16){r.Offset(Left,Top);SelectedArea=r;}Close();};
        KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)Close();};
    }
    Rectangle GetRect()=>Rectangle.FromLTRB(Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),Math.Max(start.X,end.X),Math.Max(start.Y,end.Y));
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using var p=new Pen(Color.Cyan,3);e.Graphics.DrawRectangle(p,GetRect());}
}
