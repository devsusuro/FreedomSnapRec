using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
namespace FreedomSnapRec;

// Reuse narrow strip buffers instead of allocating/copying a desktop-sized back buffer.
internal sealed class PickerPaintBuffers:IDisposable
{
    readonly Size size;Bitmap? horizontal,vertical,tile;
    internal PickerPaintBuffers(Size size)=>this.size=size;
    internal void Paint(Graphics target,Region damage,Action<Graphics,Rectangle> render)
    {
        using var matrix=new Matrix();
        foreach(var scan in damage.GetRegionScans(matrix))
        {
            var rect=Rectangle.Ceiling(scan);if(rect.IsEmpty)continue;
            var buffer=rect.Height<=8?horizontal??=new(size.Width,8,PixelFormat.Format32bppRgb):rect.Width<=8?vertical??=new(8,size.Height,PixelFormat.Format32bppRgb):tile??=new(384,384,PixelFormat.Format32bppRgb);
            for(int y=rect.Top;y<rect.Bottom;y+=buffer.Height)for(int x=rect.Left;x<rect.Right;x+=buffer.Width)
            {
                var part=new Rectangle(x,y,Math.Min(buffer.Width,rect.Right-x),Math.Min(buffer.Height,rect.Bottom-y));
                using(var g=Graphics.FromImage(buffer))
                {
                    g.SetClip(new Rectangle(0,0,part.Width,part.Height));g.TranslateTransform(-part.X,-part.Y);g.CompositingMode=CompositingMode.SourceCopy;g.InterpolationMode=InterpolationMode.NearestNeighbor;g.PixelOffsetMode=PixelOffsetMode.Half;render(g,part);
                }
                target.DrawImage(buffer,part,0,0,part.Width,part.Height,GraphicsUnit.Pixel);
            }
        }
    }
    public void Dispose(){horizontal?.Dispose();vertical?.Dispose();tile?.Dispose();}
}
