using System.Drawing.Imaging;
namespace FreedomSnapRec;
internal sealed class GpuOverlayComposer:IDisposable
{
 readonly GpuVideoEncoder gpu;readonly Settings settings;TextOverlayRenderer? text;readonly DrawingFrameRenderer drawing=new();readonly HdrOverlayComposer white;
 internal GpuOverlayComposer(GpuVideoEncoder gpu,Settings settings,Func<Point,double>? whiteOverride=null):this(gpu,settings,whiteOverride,IntPtr.Zero){}
 internal GpuOverlayComposer(GpuVideoEncoder gpu,Settings settings,Func<Point,double>? whiteOverride,IntPtr windowMonitor){this.gpu=gpu;this.settings=settings;white=new(whiteOverride,windowMonitor);}
 internal double ReferenceWhite(Point origin)=>white.ReferenceWhite(origin);
 void Raster(int id,byte[] pixels,Size size,Point p,double nits,int opacity=255,long version=0)=>gpu.Layer(id,pixels,size,new(Point.Empty,size),p,nits,opacity,version);
 internal bool Composite(Point origin,LiveWebcamCompanion? webcam,MouseEffectFrame frame,StationaryMouseHighlight? mouse,bool textEnabled,TextOverlayRenderer? fps)
 {
  var size=settings.Area.Size;double nits=white.ReferenceWhite(origin);
  bool hasWebcam=settings.WebcamSaveMode=="Overlay"&&
   webcam?.UseGpuRaster((pixels,bounds,version)=>Raster(0,pixels,bounds.Size,bounds.Location,nits,version:version))==true;
  white.DrawEffectRasters(size,new Rectangle(origin,size),settings.MouseEffects,frame,
      (pixels,bounds,version)=>Raster(1,pixels,bounds.Size,bounds.Location,nits,version:version));
  if(mouse?.CursorLayer is {} pointer)
  {
   // Sampling alternates buffers. The sampler's version identifies the pixels in both textures.
   var bounds=new Rectangle(Point.Empty,pointer.Size);
   gpu.Layer(3,pointer.White,pointer.Size,bounds,pointer.Position,nits,version:mouse.CursorShapeVersion,cursor:2,source:mouse);
   gpu.Layer(2,pointer.Black,pointer.Size,bounds,pointer.Position,nits,version:mouse.CursorShapeVersion,cursor:1,source:mouse);
  }
  if(textEnabled&&settings.TextOverlay.HasVisibleLayers)
  {
   var renderer=text??=new TextOverlayRenderer(settings.TextOverlay);
   Point p=renderer.Position(size);
   if(renderer.BackgroundRaster is {} background)Raster(7,background,renderer.Image.Size,p,nits,renderer.BackgroundAlpha);
   if(renderer.Options.HasText)Raster(4,renderer.Raster,renderer.Image.Size,p,nits,(100-renderer.Options.Transparency)*255/100);
  }
  var snap=settings.Drawing.Snapshot;if(drawing.GpuRaster(size,snap) is {} ink)gpu.Layer(5,ink.Pixels,size,ink.Bounds,ink.Bounds.Location,nits,version:snap.Version);
  if(fps?.Options.HasText==true)Raster(6,fps.Raster,fps.Image.Size,fps.Position(size),nits,(100-fps.Options.Transparency)*255/100);
  return hasWebcam;
 }
 public void Dispose(){text?.Dispose();drawing.Dispose();white.Dispose();}
}
