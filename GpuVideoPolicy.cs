namespace FreedomSnapRec;
internal static class GpuVideoPolicy
{
 internal static GpuVideoEncoder? TryCreate(Settings s,bool synthetic=false)
 {
  if(s.EncodingMode!="Direct"||s.DirectEncoder!="NVIDIA"||s.Codec is not ("H264" or "HEVC" or "AV1")||s.CaptureTarget is not ("Rectangle" or "Display" or "Window")||s.CaptureApi is not ("WindowsGraphicsCapture" or "DesktopDuplication")||LosslessOptions.UsesVideoLossless(s)||QpRangeOptions.FixedZero(s)||QpRangeOptions.Requested(s)||HdrOutputOptions.Plus(s)&&HdrOutputOptions.EffectiveTiming(s)!=HdrOutputOptions.After)return null;
  bool hdr=HdrRecordingOptions.Enabled(s);
  bool automaticH264Gop=!hdr&&s.Codec=="H264"&&s.KeyframeInterval==0;
  if(!hdr&&s.KeyframeInterval<=0&&!automaticH264Gop)return null;
  string chroma=hdr?HdrChromaOptions.Effective(s):s.Codec switch{"H264"=>H264AdvancedOptions.EffectiveChroma(s),"HEVC"=>H265AdvancedOptions.EffectiveChroma(s),_=>Av1AdvancedOptions.EffectiveChroma(s)};
  int b=s.Codec switch{"H264"=>H264BFrames.Value(s),"HEVC"=>H265BFrames.Value(s),_=>Av1AdvancedOptions.BFrames(s)};
  if(chroma!="420"||b>0&&(hdr||s.Codec!="H264"))return null;
  int depth=hdr?10:s.Codec switch{"H264"=>H264AdvancedOptions.EffectiveDepth(s),"HEVC"=>H265AdvancedOptions.EffectiveDepth(s),_=>Av1AdvancedOptions.EffectiveDepth(s)};
  var inventory=GpuInventory.Enumerate();var adapter=inventory.Adapters.FirstOrDefault(a=>a.Encoder=="NVIDIA"&&(s.DirectGpuDevice.Length==0||a.Id==s.DirectGpuDevice));if(adapter is null||hdr&&(s.HdrConversionGpu.Length>0?s.HdrConversionGpu!=adapter.Id:adapter.Index!=0))return null;
  var options=hdr?HdrRecordingOptions.Arguments(s,"gpu-source.mkv"):DirectEncoderOptions.Build(s);int i=options.IndexOf("-qp");if(i<0||!int.TryParse(options[i+1],out int qp)||qp<1)return null;string speed=GpuEncodingSpeed.GetFor(s,s.Codec,"NVIDIA");int preset=speed.Length==2&&int.TryParse(speed[1..],out int p)?p:4;string profile=!hdr&&s.Codec=="H264"?H264AdvancedOptions.EncodingProfile(s):"";
  int gop=0;
  if(!automaticH264Gop)
  {
   int gopIndex=options.IndexOf("-g");
   if(gopIndex<0||!int.TryParse(options[gopIndex+1],out gop)||gop<=0)return null;
  }
  var size=RecordingPadding.EncodedSize(s.Area.Size);GpuVideoEncoder? gpu=null;
  try
  {
   var config=new GpuVideoEncoder.Config{Width=size.Width,Height=size.Height,Fps=s.Fps,Codec=s.Codec=="H264"?0:s.Codec=="HEVC"?1:2,Depth=depth,Hdr=hdr?1:0,Hlg=HdrOutputOptions.Hlg(s)?1:0,Preset=preset,Qp=qp,Gop=gop,Profile=profile=="Baseline"?1:profile=="Main"?2:3,Low=unchecked((uint)adapter.Luid),High=(int)(adapter.Luid>>32)};
   gpu=b==0?new(config):new(config,b);
   if(!synthetic&&!gpu.SupportsArea(s)){gpu.Dispose();return null;}
   return gpu;
  }
  catch(Exception e)when(e is IOException or System.Runtime.InteropServices.COMException or DllNotFoundException or EntryPointNotFoundException or NotSupportedException){System.Diagnostics.Debug.WriteLine(e);gpu?.Dispose();return null;}
 }
}
