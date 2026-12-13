using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal static class JpegOptions
{
    [DllImport("FreedomSnapRec.Imaging.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]
    static extern int rr_save_jpeg(string path,byte[] pixels,int width,int height,int length,int quality,int sampling,int jpegli,int dct,int smoothing);
    internal static ScreenshotRequest Apply(ScreenshotRequest request,Settings settings)=>request with{UseJpegli=settings.ScreenshotJpegli,Dct=settings.ScreenshotDct,Smoothing=settings.ScreenshotSmoothing};
    internal static int Save(string path,byte[] pixels,Size size,ScreenshotRequest request)=>rr_save_jpeg(path,pixels,size.Width,size.Height,pixels.Length,request.Quality,request.Subsampling,request.UseJpegli?1:0,request.Dct,request.Smoothing);
}
