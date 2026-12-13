using System.Runtime.InteropServices;
using System.Text;
namespace FreedomSnapRec;
internal sealed partial class GpuVideoEncoder:IDisposable
{
 [StructLayout(LayoutKind.Sequential)]internal struct Config{internal int Width,Height,Fps,Codec,Depth,Hdr,Hlg,Preset,Qp,Gop,Profile;internal uint Low;internal int High;}
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_open(ref Config config,out IntPtr result);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_open_b(ref Config config,int bFrames,out IntPtr result);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_submit_b(IntPtr handle,long timestamp,int force,int repeat);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_finish_b(IntPtr handle);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_read_b(IntPtr handle,[Out]byte[] output,int capacity,out int length,out int key,out long timestamp);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern void rr_gpu_video_close(IntPtr handle);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode)]static extern int rr_gpu_video_error(StringBuilder text,int capacity);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_upload(IntPtr handle,byte[] input,int length);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_upload_region(IntPtr handle,byte[] input,int length,int width,int height);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_encode(IntPtr handle,long timestamp,int force,[Out]byte[] output,int capacity,out int length,out int key);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_packet(IntPtr handle,[Out]byte[] output,int capacity);
 internal readonly Config Options;internal IntPtr Handle{get;private set;}byte[] packet=new byte[1024*1024];
 internal int BFrames{get;}
 internal static void Check(int hr){if(hr>=0)return;var text=new StringBuilder(1024);rr_gpu_video_error(text,text.Capacity);throw new IOException("GPU video pipeline: "+text+" (0x"+unchecked((uint)hr).ToString("X8")+")",Marshal.GetExceptionForHR(hr));}
 internal GpuVideoEncoder(Config options){Options=options;Check(rr_gpu_video_open(ref options,out var handle));Handle=handle;}
 internal GpuVideoEncoder(Config options,int bFrames)
 {
  Options=options;Check(rr_gpu_video_open_b(ref options,bFrames,out var handle));Handle=handle;BFrames=bFrames;
 }
 internal void Submit(TimeSpan time,bool force,bool repeat)=>Check(rr_gpu_video_submit_b(Handle,time.Ticks/1000,force?1:0,repeat?1:0));
 internal void Finish()=>Check(rr_gpu_video_finish_b(Handle));
 internal (ReadOnlyMemory<byte> Packet,TimeSpan Time,bool Key)? ReadDelayed()
 {
  int hr=rr_gpu_video_read_b(Handle,packet,packet.Length,out int length,out int key,out long timestamp);
  if(hr==1)return null;
  if(hr==unchecked((int)0x8007007a)){packet=new byte[length];Check(rr_gpu_video_packet(Handle,packet,packet.Length));}
  else Check(hr);
  return(packet.AsMemory(0,length),TimeSpan.FromTicks(checked(timestamp*1000)),key!=0);
 }
 internal void Upload(byte[] pixels)=>Check(rr_gpu_video_upload(Handle,pixels,pixels.Length));
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_retain_upload(IntPtr handle);
 [DllImport("FreedomSnapRec.Capture.dll",CallingConvention=CallingConvention.Cdecl)]static extern int rr_gpu_video_restore_upload(IntPtr handle);
 bool cleanUploadedScene,savedUpload,uploadCacheUnavailable;
 internal void UploadCapture(byte[] pixels,Size size)
 {
  if(size.Width==Options.Width&&size.Height==Options.Height)Upload(pixels);
  else Check(rr_gpu_video_upload_region(Handle,pixels,pixels.Length,size.Width,size.Height));
  cleanUploadedScene=true;savedUpload=false;
 }
 internal bool TryRestoreUpload()
 {
  if(cleanUploadedScene)return true;
  if(!savedUpload)return false;
  Check(rr_gpu_video_restore_upload(Handle));cleanUploadedScene=true;return true;
 }
 void BeforeLayerDraw()
 {
  if(!cleanUploadedScene)return;
  // Save the clean input only when a layer will overwrite it. lastScene
  // contains the previously encoded picture, including any overlays.
  if(!savedUpload&&!uploadCacheUnavailable)
  {
   int result=rr_gpu_video_retain_upload(Handle);Check(result);
   savedUpload=result==0;uploadCacheUnavailable=!savedUpload;
  }
  cleanUploadedScene=false;
 }
 internal (ReadOnlyMemory<byte> Packet,bool Key) Encode(TimeSpan time,bool force=false){int hr=rr_gpu_video_encode(Handle,time.Ticks/1000,force?1:0,packet,packet.Length,out int length,out int key);if(hr==unchecked((int)0x8007007a)){packet=new byte[length];Check(rr_gpu_video_packet(Handle,packet,packet.Length));}else Check(hr);return(packet.AsMemory(0,length),key!=0);}
 public void Dispose(){if(Handle==IntPtr.Zero)return;rr_gpu_video_close(Handle);Handle=IntPtr.Zero;}
}
