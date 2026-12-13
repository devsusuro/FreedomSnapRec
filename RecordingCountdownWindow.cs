using System.Drawing.Drawing2D;
using System.Globalization;

namespace FreedomSnapRec;

internal sealed class RecordingCountdownWindow : Form
{
    GraphicsPath? glyph;
    int displayedNumber;
    Size targetSize;

    internal RecordingCountdownWindow()
    {
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        TopMost=true;
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        DoubleBuffered=true;
        BackColor=Color.Black;
    }

    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams
    {
        get{var options=base.CreateParams;options.ExStyle|=0x20|0x80|0x8000000;return options;}
    }

    protected override void WndProc(ref Message message)
    {
        if(message.Msg==0x84){message.Result=(IntPtr)(-1);return;}
        base.WndProc(ref message);
    }

    internal void UpdateNumber(int number,Rectangle target,double progress)
    {
        if(number<=0||target.Width<8||target.Height<8){Hide();return;}
        if(number!=displayedNumber||target.Size!=targetSize)
        {
            RebuildGlyph(number,target.Size);
            displayedNumber=number;targetSize=target.Size;
        }
        Location=new Point(target.Left+(target.Width-Width)/2,target.Top+(target.Height-Height)/2);
        Opacity=Math.Clamp(1-progress,0,1);
        if(!Visible)
        {
            Native.SetWindowDisplayAffinity(Handle,0x11);
            Show();
        }
    }

    void RebuildGlyph(int number,Size target)
    {
        var next=new GraphicsPath();
        next.AddString(number.ToString(CultureInfo.InvariantCulture),FontFamily.GenericSansSerif,(int)FontStyle.Bold,100,PointF.Empty,StringFormat.GenericTypographic);
        var bounds=next.GetBounds();
        float scale=Math.Min(target.Height*.5f/bounds.Height,(target.Width-6)/bounds.Width);
        using var transform=new Matrix(scale,0,0,scale,3-bounds.Left*scale,3-bounds.Top*scale);
        next.Transform(transform);
        Size=new Size((int)Math.Ceiling(bounds.Width*scale)+6,(int)Math.Ceiling(bounds.Height*scale)+6);
        using var border=(GraphicsPath)next.Clone();
        using var stroke=new Pen(Color.Black,4){LineJoin=LineJoin.Round};
        border.Widen(stroke);
        var region=new Region(next);region.Union(border);
        var previous=Region;Region=region;previous?.Dispose();
        glyph?.Dispose();glyph=next;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if(glyph is null)return;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        e.Graphics.FillPath(Brushes.White,glyph);
    }

    protected override void Dispose(bool disposing)
    {
        if(disposing){glyph?.Dispose();var previous=Region;Region=null;previous?.Dispose();}
        base.Dispose(disposing);
    }
}

