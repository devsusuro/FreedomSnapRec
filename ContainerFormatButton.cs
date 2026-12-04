namespace FreedomSnapRec;
// Same radio-button interaction and frame, with a tighter one-line format caption.
internal sealed class ContainerFormatButton:RadioButton
{
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if(AppButtonDrawing.UseCustom(this))return;
        AppButtonDrawing.PaintNativeFormatContent(this,e.Graphics);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-4,-4),ForeColor,BackColor);
    }
}
