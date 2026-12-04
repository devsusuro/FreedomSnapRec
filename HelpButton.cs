using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
// Rectangular native Button hit target; only the painted face is circular.
internal sealed class HelpButton:Button
{
    bool pressed;Control? colorParent;
    internal HelpButton(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);}
    protected override void OnMouseEnter(EventArgs e){Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){pressed=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)pressed=true;Invalidate();base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e){pressed=false;Invalidate();base.OnMouseUp(e);}
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    void ParentColorChanged(object? s,EventArgs e)=>Invalidate();
    protected override void OnParentChanged(EventArgs e){if(colorParent is not null)colorParent.BackColorChanged-=ParentColorChanged;base.OnParentChanged(e);colorParent=Parent;if(colorParent is not null)colorParent.BackColorChanged+=ParentColorChanged;}
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;g.Clear(Parent?.BackColor??SystemColors.Control);g.SmoothingMode=SmoothingMode.AntiAlias;int d=Math.Max(1,Math.Min(ClientSize.Width,ClientSize.Height)-4);var circle=new Rectangle((Width-d)/2,(Height-d)/2,d-1,d-1);var colors=AppButtonDrawing.Colors(this);Color fill=!Enabled?colors.DisabledBackground:pressed?colors.OnBackground:colors.OffBackground;Color ink=!Enabled?colors.DisabledText:pressed?colors.OnText:colors.OffText;using var brush=new SolidBrush(fill);using var border=new Pen(Enabled?colors.Border:colors.DisabledBorder,1);g.FillEllipse(brush,circle);g.DrawEllipse(border,circle);TextRenderer.DrawText(g,Text,Font,ClientRectangle,ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);if(Focused&&ShowFocusCues){var focus=Rectangle.Inflate(circle,-3,-3);using var pen=new Pen(ink){DashStyle=DashStyle.Dot};g.DrawEllipse(pen,focus);}
    }
    protected override void Dispose(bool disposing){if(disposing&&colorParent is not null)colorParent.BackColorChanged-=ParentColorChanged;base.Dispose(disposing);}
}
