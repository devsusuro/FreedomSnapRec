using System.Drawing.Drawing2D;

namespace FreedomSnapRec;

// A CheckBox keeps keyboard and accessibility behavior while drawing a font-independent icon.
internal sealed class SourceToggle : CheckBox
{
    readonly string kind,titleKey;
    readonly ToolTip hint=new(){AutoPopDelay=12000,ShowAlways=true};

    bool hovering;
    internal string? DetailHint;
    internal Func<string>? ShortcutHint;
    internal Func<string>? GlobalShortcutHint;
    internal string HintText="";
    internal SourceToggle(string kind,string titleKey,bool value)
    {
        this.kind=kind;this.titleKey=titleKey;
        AutoSize=false;Size=new Size(44,42);Appearance=Appearance.Button;Text="";
        Cursor=Cursors.Hand;Checked=value;AccessibleRole=AccessibleRole.CheckButton;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        CheckedChanged+=(s,e)=>{RefreshLanguage();Invalidate();};
        MouseEnter+=(s,e)=>{hovering=true;RefreshLanguage();Invalidate();};
        MouseLeave+=(s,e)=>{hovering=false;Invalidate();};
        RefreshLanguage();
    }
    internal static string DisplayTitle(string kind,string titleKey)=>
        (kind is "Cursor" or "TextOverlay" or "Drawing"?L.T("toggle.recordingPrefix"):"")+L.T(titleKey);
    internal void RefreshLanguage()
    {
        AccessibleName=DisplayTitle(kind,titleKey);
        string key=ShortcutHint?.Invoke()??(kind switch{"SystemAudio"=>"F9","Microphone"=>"F10","Webcam"=>"F11","Cursor"=>"F12",_=>""});
        string previous=HintText;
        HintText=AccessibleName+" ("+ShortcutHints.Local(key)+")\r\n"+(DetailHint??L.T(Checked?"toggle.on":"toggle.off"));
        if(kind=="Drawing")HintText+="\r\n"+ShortcutHints.Global(GlobalShortcutHint?.Invoke());
        else HintText+=(kind is "SystemAudio" or "Microphone"?"\r\n\r\n":"\r\n")+L.T("toggle.globalShortcutHint");
        if(kind is "SystemAudio" or "Microphone")HintText+="\r\n"+L.T("audio.controls.rightClickHint");
        if(kind=="TextOverlay")HintText+="\r\n"+L.T("text.menu");
        if(previous!=HintText){AccessibleDescription=HintText;hint.SetToolTip(this,HintText);Invalidate();}
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
        g.Clear(ThemeControlStyling.Theme(this).TopButtons.UseOriginal?(!Enabled?SystemColors.Control:Checked?Color.FromArgb(215,235,255):hovering?Color.FromArgb(238,244,250):SystemColors.ControlLightLight):ThemeControlStyling.ToolbarBackground(this));
        using(var border=new Pen(!Enabled?SystemColors.GrayText:Checked?Color.SteelBlue:Color.Gray,Checked?2:1))g.DrawRectangle(border,1,1,Width-3,Height-3);
        var state=g.Save();g.ScaleTransform(Width/44f,Height/42f);
        var color=ThemeControlStyling.ToolbarInk(this);
        DrawGlyph(g,kind,color);
        if(!Checked){using var slash=new Pen(Enabled?Color.Firebrick:SystemColors.GrayText,2);g.DrawLine(slash,8,34,35,7);}
        g.Restore(state);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(4,4,Width-8,Height-8));
    }
    internal static void DrawGlyph(Graphics g,string kind,Color color)
    {
        using var pen=new Pen(color,2){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        using var brush=new SolidBrush(color);
        if(kind=="Cursor")
        {
            PointF[] points=[new(13,7),new(13,29),new(19,23),new(24,34),new(29,31),new(24,21),new(33,21)];
            g.FillPolygon(brush,points);
        }
        else if(kind=="Drawing"){var state=g.Save();g.TranslateTransform(6,5);DrawingToolButton.Glyph(g,DrawingTool.Pencil,color);g.Restore(state);}
        else if(kind=="TextOverlay"){using var thick=new Pen(color,4);g.DrawLine(thick,10,10,34,10);g.DrawLine(thick,10,10,10,15);g.DrawLine(thick,34,10,34,15);g.DrawLine(thick,22,10,22,33);}
        else if(kind=="SystemAudio")
        {
            PointF[] points=[new(7,17),new(13,17),new(22,10),new(22,31),new(13,24),new(7,24)];
            g.FillPolygon(brush,points);g.DrawArc(pen,18,12,15,18,-65,130);g.DrawArc(pen,18,7,23,28,-60,120);
        }
        else if(kind=="Webcam")
        {
            g.DrawEllipse(pen,8,7,28,22);g.DrawEllipse(pen,17,12,10,10);
            g.FillEllipse(brush,28,12,3,3);g.DrawLine(pen,22,29,22,34);
            g.DrawLine(pen,12,35,32,35);
        }
        else
        {
            using var capsule=new GraphicsPath();capsule.AddArc(17,7,10,10,180,180);capsule.AddArc(17,17,10,10,0,180);capsule.CloseFigure();g.FillPath(brush,capsule);
            g.DrawArc(pen,12,12,20,20,0,180);g.DrawLine(pen,12,19,12,22);g.DrawLine(pen,32,19,32,22);g.DrawLine(pen,22,32,22,36);g.DrawLine(pen,16,36,28,36);
        }
    }
    protected override void Dispose(bool disposing){if(disposing)hint.Dispose();base.Dispose(disposing);}
}
