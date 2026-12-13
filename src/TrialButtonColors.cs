namespace FreedomSnapRec;
internal sealed record TrialButtonColors(Color Shadow,Color OffBackground,Color OnBackground,Color Border,Color OffText,Color OnText)
{
    internal Color DisabledShadow{get;init;}=Color.Gray;
    internal Color DisabledBackground{get;init;}=Color.FromArgb(215,229,237);
    internal Color DisabledText{get;init;}=Color.Gray;
    internal Color DisabledBorder{get;init;}=Color.Gray;
    internal static TrialButtonColors Default=>new(Color.Black,Color.FromArgb(196,229,247),Color.FromArgb(121,189,228),Color.FromArgb(70,118,143),Color.Black,Color.Black);
    internal static TrialButtonColors Read(Func<string,string?> get)
    {
        var d=Default;Color C(string key,Color fallback)=>ThemeFiles.ParseColor(get(key))??fallback;
        return new(C("Shadow",d.Shadow),C("OffBackground",d.OffBackground),C("OnBackground",d.OnBackground),C("Border",d.Border),C("OffText",d.OffText),C("OnText",d.OnText)){DisabledShadow=C("DisabledShadow",d.DisabledShadow),DisabledBackground=C("DisabledBackground",d.DisabledBackground),DisabledText=C("DisabledText",d.DisabledText),DisabledBorder=C("DisabledBorder",d.DisabledBorder)};
    }
    internal Dictionary<string,string> Entries()=>new(){["Shadow"]=AreaBorderColors.Hex(Shadow),["OffBackground"]=AreaBorderColors.Hex(OffBackground),["OnBackground"]=AreaBorderColors.Hex(OnBackground),["Border"]=AreaBorderColors.Hex(Border),["OffText"]=AreaBorderColors.Hex(OffText),["OnText"]=AreaBorderColors.Hex(OnText),["DisabledShadow"]=AreaBorderColors.Hex(DisabledShadow),["DisabledBackground"]=AreaBorderColors.Hex(DisabledBackground),["DisabledText"]=AreaBorderColors.Hex(DisabledText),["DisabledBorder"]=AreaBorderColors.Hex(DisabledBorder)};
}
// Retains native CheckBox keyboard/accessibility/AutoCheck and existing save events.
// Original trial control retains native CheckBox behavior and the shared theme palette.
internal sealed class TrialStartMinimizedButton:CheckBox
{
    TrialButtonColors colors=TrialButtonColors.Default;bool mousePressed,keyPressed;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal TrialButtonColors Colors{get=>colors;set{colors=value;Invalidate();}}
    internal TrialStartMinimizedButton(){Appearance=Appearance.Button;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
    protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);if(!Enabled)mousePressed=keyPressed=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){if(Enabled&&e.Button==MouseButtons.Left)mousePressed=true;base.OnMouseDown(e);Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){mousePressed=false;base.OnMouseUp(e);Invalidate();}
    protected override void OnMouseLeave(EventArgs e){mousePressed=false;base.OnMouseLeave(e);Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){if(!Capture)mousePressed=false;base.OnMouseCaptureChanged(e);Invalidate();}
    protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Space)keyPressed=true;base.OnKeyDown(e);Invalidate();}
    protected override void OnKeyUp(KeyEventArgs e){if(e.KeyCode==Keys.Space)keyPressed=false;base.OnKeyUp(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){mousePressed=keyPressed=false;base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        if(!AppButtonDrawing.UseCustom(this)){base.OnPaint(e);if(!Enabled)AppButtonDrawing.PaintNativeDisabledContent(this,e.Graphics,colors.DisabledBackground,colors.DisabledText);return;}
        var g=e.Graphics;var c=colors;Color parent=Parent?.BackColor??SystemColors.Control;g.Clear(parent);if(Width<6||Height<6)return;
        bool inset=Checked||mousePressed||keyPressed;
        Color body=Checked?c.OnBackground:c.OffBackground,ink=Checked?c.OnText:c.OffText,shade=c.Shadow,edge=c.Border;
        if(!Enabled){body=c.DisabledBackground;ink=c.DisabledText;shade=c.DisabledShadow;edge=c.DisabledBorder;}
        using var fill=new SolidBrush(body);using var shadow=new SolidBrush(shade);using var border=new Pen(edge);
        if(!inset)
        {
            // One-pixel drop shadow, down/right from the raised face.
            g.FillRectangle(shadow,1,1,Width-1,Height-1);g.FillRectangle(fill,0,0,Width-1,Height-1);g.DrawRectangle(border,0,0,Width-2,Height-2);
        }
        else
        {
            g.FillRectangle(fill,ClientRectangle);g.DrawRectangle(border,0,0,Width-1,Height-1);
            // Recessed shadow is one pixel thick inside the top/left edges.
            g.FillRectangle(shadow,1,1,Width-2,1);g.FillRectangle(shadow,1,1,1,Height-2);
        }
        var text=new Rectangle(5+(inset?1:0),3+(inset?1:0),Math.Max(0,Width-10),Math.Max(0,Height-6));
        TextRenderer.DrawText(g,Text,Font,text,ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,new Rectangle(5,5,Width-12,Height-12),ink,body);
    }
}
