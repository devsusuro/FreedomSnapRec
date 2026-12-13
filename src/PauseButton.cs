using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
internal sealed class PauseButton : Button
{
    readonly ToolTip hint=new(){AutoPopDelay=12000,ShowAlways=true};
    Control? hintHost;
    readonly System.Windows.Forms.Timer hoverTimer=new(){Interval=25};
    long hoverSince;
    bool hoverShown;
    Point hoverPoint;
    internal bool IsPaused;
    internal string HintText="";
    internal void AttachHintHost(Control host)
    {
        hintHost=host;hint.SetToolTip(host,HintText);
        hoverTimer.Tick+=(s,e)=>PollDisabledHint();hoverTimer.Start();
    }
    void PollDisabledHint()
    {
        if(hintHost is null||hintHost.IsDisposed)return;
        var point=Cursor.Position;
        UpdateDisabledHint(point,DelayedControlHint.IsPointerOver(hintHost,point),Environment.TickCount64);
    }
    internal void UpdateDisabledHint(Point point,bool pointerOverHost,long now)
    {
        if(hintHost is null||hintHost.IsDisposed)return;
        bool inside=!Enabled&&Visible&&hintHost.Visible&&pointerOverHost&&hintHost.RectangleToScreen(hintHost.ClientRectangle).Contains(point);
        if(!inside||point!=hoverPoint)
        {
            if(hoverShown)hint.Hide(hintHost);
            hoverShown=false;hoverSince=inside?now:0;hoverPoint=point;return;
        }
        if(hoverSince==0)hoverSince=now;
        if(!hoverShown&&now-hoverSince>=ToolTip.HoverDelay)
        {
            hint.Show(HintText,hintHost,hintHost.PointToClient(new Point(point.X+12,point.Y+20)),12000);hoverShown=true;
        }
    }
    internal PauseButton(){Size=new Size(48,48);Enabled=false;SetState(false,"");}
    internal void SetState(bool paused,string shortcut)
    {
        IsPaused=paused;Text="";AccessibleName=L.T(paused?"ui.086":"ui.004");HintText=(paused?L.T("ui.086"):L.T("pause.hint"))+"\n"+ShortcutHints.Global(shortcut);AccessibleDescription=HintText;hint.SetToolTip(this,HintText);if(hintHost is not null)hint.SetToolTip(hintHost,HintText);Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using var brush=new SolidBrush(ThemeControlStyling.ToolbarInk(this));
        float x=Width/2f,y=Height/2f;
        if(IsPaused)e.Graphics.FillPolygon(brush,[new PointF(x-6,y-10),new PointF(x+9,y),new PointF(x-6,y+10)]);
        else{e.Graphics.FillRectangle(brush,x-9,y-10,6,20);e.Graphics.FillRectangle(brush,x+3,y-10,6,20);}
    }
    protected override void Dispose(bool disposing){if(disposing){hoverTimer.Dispose();hint.Dispose();}base.Dispose(disposing);}
}
