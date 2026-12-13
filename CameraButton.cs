using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
internal sealed class CameraButton : Button
{
    readonly ToolTip hint=new(){AutoPopDelay=12000,ShowAlways=true};
    internal CameraButton(){Text="";Size=new Size(48,48);FlatStyle=FlatStyle.Flat;BackColor=Color.FromArgb(35,100,160);ForeColor=Color.White;UseVisualStyleBackColor=false;}
    internal void RefreshHint(string key){AccessibleName=L.T("screenshot.capture");AccessibleDescription=AccessibleName+"\n"+ShortcutHints.Global(key);hint.SetToolTip(this,AccessibleDescription);}
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using var pen=new Pen(ThemeControlStyling.ToolbarInk(this),2);
        float x=(Width-30)/2f,y=(Height-22)/2f;e.Graphics.DrawRectangle(pen,x,y+4,30,18);e.Graphics.DrawLines(pen,[new PointF(x+6,y+4),new PointF(x+10,y),new PointF(x+20,y),new PointF(x+24,y+4)]);e.Graphics.DrawEllipse(pen,x+10,y+7,11,11);
    }
    protected override void Dispose(bool disposing){if(disposing)hint.Dispose();base.Dispose(disposing);}
}
