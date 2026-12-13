using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
internal sealed class SettingsButton : Button
{
    internal SettingsButton()
    {
        Size=new Size(130,32);
        TextImageRelation=TextImageRelation.ImageBeforeText;
        ImageAlign=ContentAlignment.MiddleLeft;
        TextAlign=ContentAlignment.MiddleCenter;
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);RefreshGear();}
    protected override void OnDpiChangedAfterParent(EventArgs e){base.OnDpiChangedAfterParent(e);RefreshGear();}
    protected override void OnForeColorChanged(EventArgs e){base.OnForeColorChanged(e);if(IsHandleCreated)RefreshGear();}
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);if(IsHandleCreated)RefreshGear();}
    void RefreshGear()
    {
        int size=Math.Max(16,(int)Math.Round(20*DeviceDpi/96f));
        var image=new Bitmap(size,size);
        using(var graphics=Graphics.FromImage(image))
        using(var gear=new GraphicsPath(FillMode.Alternate))
        using(var brush=new SolidBrush(ThemeControlStyling.ToolbarInk(this)))
        {
            graphics.SmoothingMode=SmoothingMode.AntiAlias;graphics.ScaleTransform(size/20f,size/20f);
            var points=new PointF[32];
            for(int i=0;i<points.Length;i++)
            {
                double angle=(i-.5)*Math.PI/16;float radius=i%4 is 0 or 3?6.8f:9.3f;
                points[i]=new PointF(10+radius*(float)Math.Cos(angle),10+radius*(float)Math.Sin(angle));
            }
            gear.AddPolygon(points);gear.AddEllipse(6.9f,6.9f,6.2f,6.2f);graphics.FillPath(brush,gear);
        }
        var previous=Image;Image=image;previous?.Dispose();
    }
    protected override void Dispose(bool disposing){if(disposing){var image=Image;Image=null;image?.Dispose();}base.Dispose(disposing);}
}
