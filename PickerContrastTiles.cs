using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// The first crosshair needs a few narrow strips, not a full-desktop contrast map.
// Cache only tiles actually visited, including a bounded number of native GDI objects.
internal sealed class PickerContrastTiles(byte[] pixels,Size size):IDisposable
{
    const int Side=128,Capacity=128;
    readonly Dictionary<long,PickerBitmapCopy> tiles=new();readonly Queue<long> order=new();
    PickerBitmapCopy Tile(int tx,int ty)
    {
        long key=((long)ty<<32)|(uint)tx;if(tiles.TryGetValue(key,out var cached))return cached;
        var bounds=new Rectangle(tx*Side,ty*Side,Math.Min(Side,size.Width-tx*Side),Math.Min(Side,size.Height-ty*Side));
        using var image=new Bitmap(bounds.Width,bounds.Height,PixelFormat.Format1bppIndexed);var palette=image.Palette;palette.Entries[0]=Color.Black;palette.Entries[1]=Color.White;image.Palette=palette;
        var data=image.LockBits(new Rectangle(Point.Empty,bounds.Size),ImageLockMode.WriteOnly,PixelFormat.Format1bppIndexed);
        try
        {
            var row=new byte[Math.Abs(data.Stride)];
            for(int y=0;y<bounds.Height;y++)
            {
                Array.Clear(row);
                for(int x=0;x<bounds.Width;x++){int i=((bounds.Y+y)*size.Width+bounds.X+x)*4;if(pixels[i+2]*299+pixels[i+1]*587+pixels[i]*114<128000)row[x>>3]|=(byte)(0x80>>(x&7));}
                Marshal.Copy(row,0,data.Scan0+y*data.Stride,row.Length);
            }
        }
        finally{image.UnlockBits(data);}
        var copy=new PickerBitmapCopy(image);
        if(tiles.Count==Capacity){long oldest=order.Dequeue();tiles[oldest].Dispose();tiles.Remove(oldest);}
        tiles.Add(key,copy);order.Enqueue(key);return copy;
    }
    internal void Copy(IntPtr target,Point destination,Rectangle source)
    {
        if(source.IsEmpty)return;
        for(int ty=source.Top/Side;ty<=(source.Bottom-1)/Side;ty++)for(int tx=source.Left/Side;tx<=(source.Right-1)/Side;tx++)
        {
            var part=Rectangle.Intersect(source,new Rectangle(tx*Side,ty*Side,Side,Side));
            Tile(tx,ty).Copy(target,new Point(destination.X+part.X-source.X,destination.Y+part.Y-source.Y),new Rectangle(part.X-tx*Side,part.Y-ty*Side,part.Width,part.Height));
        }
    }
    public void Dispose(){foreach(var copy in tiles.Values)copy.Dispose();tiles.Clear();order.Clear();}
}
