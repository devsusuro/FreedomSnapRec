using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed partial class GpuVideoEncoder
{
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_capture_open(IntPtr p,int x,int y,int w,int h,int method,IntPtr window,int client,int diagnostic);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_capture_read(IntPtr p);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_gpu_video_capture_accept(IntPtr p);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_capture_composite_cursor(IntPtr p);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_capture_discard_before(IntPtr p,long timestamp,int keepPrevious);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_capture_restore(IntPtr p);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_capture_move(IntPtr p,int x,int y);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_gpu_video_capture_close(IntPtr p);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_layer(IntPtr p,int id,byte[]? input,int length,int stride,int left,int top,int w,int h,int x,int y,int opacity,double nits,int cursor);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_repeat(IntPtr p,long timestamp,int force,[Out]byte[] output,int capacity,out int length,out int key);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_scene_read(IntPtr p,[Out]byte[] output,int capacity);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_area_supported(IntPtr p,int x,int y,int w,int h,IntPtr window);
 internal bool SupportsArea(Settings s){var r=s.Area;int result=rr_gpu_video_area_supported(Handle,r.X,r.Y,r.Width,r.Height,s.CaptureTarget=="Window"?new IntPtr(s.CaptureWindowHandle):IntPtr.Zero);Check(result);return result==0;}
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_changed(IntPtr p);
 internal bool Changed(){int result=rr_gpu_video_changed(Handle);Check(result);return result!=0;}
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_yuv_read(IntPtr p,[Out]byte[] output,int capacity);
 internal byte[] ReadYuvForTest(){byte[] pixels=new byte[Options.Width*Options.Height*3/2*(Options.Depth==10?2:1)];Check(rr_gpu_video_yuv_read(Handle,pixels,pixels.Length));return pixels;}
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_stats(IntPtr p,[Out]long[] values,int count);
 internal sealed record Metrics(long RawUploadBytes,long RawDownloadBytes,long OverlayUploadBytes,long EncodedBytes,long DifferenceReadBytes,long EncodedFrames);
 internal Metrics Stats(){long[] values=new long[6];Check(rr_gpu_video_stats(Handle,values,6));return new(values[0],values[1],values[2],values[3],values[4],values[5]);}
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_wait(IntPtr p,double seconds);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_pattern(IntPtr p,int frame);
 internal void WaitForFrame(double seconds)=>Check(rr_gpu_video_wait(Handle,seconds));
 internal void PatternForTest(int frame)=>Check(rr_gpu_video_pattern(Handle,frame));
 internal void ReadSceneIntoForTest(byte[] pixels)=>Check(rr_gpu_video_scene_read(Handle,pixels,pixels.Length));
 readonly Dictionary<int,(object Source,long Version,Rectangle Bounds)> layers=new();
 internal void BeginCapture(Settings s,bool diagnostic=false){cleanUploadedScene=savedUpload=false;var r=s.Area;Check(rr_gpu_video_capture_open(Handle,r.X,r.Y,r.Width,r.Height,s.CaptureApi=="DesktopDuplication"?1:0,s.CaptureTarget=="Window"?new IntPtr(s.CaptureWindowHandle):IntPtr.Zero,s.CaptureWindowClientOnly?1:0,diagnostic?1:0));}
    [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_window_clipped(IntPtr capture);
 internal bool WindowClipped=>rr_gpu_window_clipped(Handle)!=0;
 internal int ReadCapture(){int result=rr_gpu_video_capture_read(Handle);Check(result);return result;}
 internal void AcceptCapture()=>rr_gpu_video_capture_accept(Handle);
 internal bool CaptureNeedsCursor=>rr_gpu_video_capture_composite_cursor(Handle)!=0;
 internal void DiscardCaptureBefore(long timestamp,bool keepPrevious=false)=>Check(rr_gpu_video_capture_discard_before(Handle,timestamp,keepPrevious?1:0));
 internal void RestoreCapture()=>Check(rr_gpu_video_capture_restore(Handle));
 internal void MoveCapture(Point location)=>Check(rr_gpu_video_capture_move(Handle,location.X,location.Y));
 internal void EndCapture()=>rr_gpu_video_capture_close(Handle);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern IntPtr rr_gpu_video_window_monitor(IntPtr handle);
 internal IntPtr WindowMonitor=>rr_gpu_video_window_monitor(Handle);
 internal void Layer(int id,byte[] pixels,Size image,Rectangle bounds,Point position,double white,int opacity=255,long version=0,int cursor=0,object? source=null)
 {
  source??=pixels;
  bool same=layers.TryGetValue(id,out var held)&&ReferenceEquals(held.Source,source)&&held.Version==version&&held.Bounds==bounds;
  if(cursor!=2)BeforeLayerDraw(); // Layer 3 only stages the cursor on white.
  Check(rr_gpu_video_layer(Handle,id,same?null:pixels,pixels.Length,image.Width*4,bounds.X,bounds.Y,bounds.Width,bounds.Height,position.X,position.Y,opacity,white,cursor));
  layers[id]=(source,version,bounds);
 }
 internal (ReadOnlyMemory<byte> Packet,bool Key) Repeat(TimeSpan time,bool force=false){int hr=rr_gpu_video_repeat(Handle,time.Ticks/1000,force?1:0,packet,packet.Length,out int length,out int key);if(hr==unchecked((int)0x8007007a)){packet=new byte[length];Check(rr_gpu_video_packet(Handle,packet,packet.Length));}else Check(hr);return(packet.AsMemory(0,length),key!=0);}
 internal byte[] ReadSceneForTest(){byte[] pixels=new byte[Options.Width*Options.Height*(Options.Hdr!=0?8:4)];Check(rr_gpu_video_scene_read(Handle,pixels,pixels.Length));return pixels;}
}
