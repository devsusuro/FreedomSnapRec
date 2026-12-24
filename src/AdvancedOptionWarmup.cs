namespace FreedomSnapRec;

internal static class AdvancedOptionWarmup
{
    internal readonly record struct Target(string Codec,string Mode,string Encoder,string Variant);
    internal sealed record Work(Target Target,Func<Task> Check);

    internal static Task<T>? Completed<T>(System.Collections.Concurrent.ConcurrentDictionary<string,Task<T>> cache,string key)
    {
        return cache.TryGetValue(key,out var task)&&
            (task.IsCompletedSuccessfully||task.Exception?.GetBaseException() is InvalidOperationException)?task:null;
    }

    internal static Target Identify(Settings s)
    {
        string variant=s.DirectEncoder=="Vulkan"?s.Ffv1VulkanDevice:s.DirectEncoder=="CPU"||s.EncodingMode=="Automatic"?s.Codec switch
        {
            "H264"=>H264SoftwareOptions.Normalize(s.H264SoftwareEncoder),
            "HEVC"=>H265SoftwareOptions.Normalize(s.H265SoftwareEncoder),
            "AV1"=>Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder),
            _=>""
        }:s.DirectGpuDevice;
        return new(s.Codec,s.EncodingMode,s.DirectEncoder,variant);
    }

    internal static Queue<Work> Build(Settings current,IEnumerable<GpuInventory.Adapter> cards,
        IEnumerable<Ffv1VulkanDevices.Device> devices,Func<Ffv1VulkanDevices.Device,Task<bool>> checkVulkanDevice)
    {
        if(current.CaptureTarget is "NoRecording" or "Audio" or "Webcam"||current.Mode=="소리만")return new();
        if(current.Codec=="FFV1")return new(VulkanChecks(current,devices,checkVulkanDevice));
        var priority=Identify(current);
        var alternates=OtherEncoders(current,cards).Where(probe=>
            Identify(probe)!=priority||HdrRecordingOptions.Enabled(current));
        var candidates=new[]{current}.Concat(alternates);
        return new(candidates.OrderByDescending(probe=>Identify(probe)==priority)
            .SelectMany(probe=>Current(probe).Select(check=>new Work(Identify(probe),Guard(probe,check)))));
    }

    static Func<Task> Guard(Settings s,Func<Task> check)
    {
        if(!X265Availability.Needed(s))return check;
        return async ()=>
        {
            var flags=await X265Availability.Inspect(s).ConfigureAwait(false);
            if(X265Availability.Available(flags,s.H265SoftwareEncoder))await check().ConfigureAwait(false);
        };
    }

    static IEnumerable<Settings> OtherEncoders(Settings current,IEnumerable<GpuInventory.Adapter> cards)
    {
        string codec=current.Codec;
        string[] software=codec switch
        {
            "H264"=>["x264","Windows"],"HEVC"=>["x265","Kvazaar"],
            "AV1"=>["SVT-AV1","libaom-av1","rav1e"],_=>[]
        };
        if(software.Length==0)yield break;
        var baseline=current.Snapshot();
        baseline.EncodingMode="Direct";
        if(!ContainerCodecPolicy.Supports(codec,baseline.Container))baseline.Container="mkv";
        // The HDR paths have separate apply-time checks.
        baseline.H264Hdr=baseline.H265Hdr=baseline.Av1Hdr=false;
        baseline.DirectEncoder="CPU";baseline.DirectGpuDevice="";
        foreach(string name in software)
        {
            var probe=baseline.Snapshot();
            if(codec=="H264")probe.H264SoftwareEncoder=name;
            else if(codec=="HEVC")probe.H265SoftwareEncoder=name;
            else probe.Av1SoftwareEncoder=name;
            yield return probe;
        }
        foreach(var card in cards)
        {
            var probe=baseline.Snapshot();
            probe.DirectEncoder=card.Encoder;probe.DirectGpuDevice=card.Id;
            yield return probe;
        }
    }

    internal static Settings H264Format(Settings settings,string chroma,int depth)
    {
        var probe=settings.Snapshot();
        probe.H264Profile="Auto";
        probe.H264Chroma=chroma;
        probe.H264BitDepth=depth;
        probe.H264BFrames=0;
        probe.Area=new(0,0,320,240);
        probe.Fps=30;
        if(probe.DirectEncoder=="NVIDIA")probe.VideoLossless=false;
        return probe;
    }

    internal static IEnumerable<Settings> HevcFormats(Settings settings)
    {
        var initial=settings.Snapshot();
        initial.H265BFrames=0;initial.H265Hdr=false;initial.VideoLossless=false;
        initial.Area=new(0,0,320,240);initial.Fps=30;
        var formats=new List<(string Chroma,int Depth)>{("420",10)};
        if(H265AdvancedOptions.CanChangeFormat(initial))formats.AddRange([("422",8),("422",10),("444",8),("444",10)]);
        foreach(var (chroma,depth) in formats)
        {
            var probe=initial.Snapshot();
            probe.H265Chroma=chroma;probe.H265BitDepth=depth;
            yield return probe;
        }
    }

    internal static IEnumerable<Func<Task>> Current(Settings s)
    {
        if(s.CaptureTarget is "NoRecording" or "Audio" or "Webcam"||s.Mode=="소리만"||HdrRecordingOptions.Enabled(s))yield break;
        switch(s.Codec)
        {
            case "H264":
                yield return ()=>H264BFrames.Supported(s);
                var h264=s.Snapshot();h264.H264Profile="Auto";
                yield return ()=>H264Inspection.Inspect(h264);
                if(H264AdvancedOptions.CanRequest444(s))yield return ()=>H264Inspection.Inspect(H264Format(s,"444",8));
                if(H264AdvancedOptions.CanRequest422(s))
                {
                    yield return ()=>H264Inspection.Inspect(H264Format(s,"422",8));
                    yield return ()=>H264Inspection.Inspect(H264Format(s,"422",10));
                }
                if(H264AdvancedOptions.CanRequest10(s))
                {
                    yield return ()=>H264Inspection.Inspect(H264Format(s,"420",10));
                    if(H264AdvancedOptions.CanRequest444(s))yield return ()=>H264Inspection.Inspect(H264Format(s,"444",10));
                }
                if(H264AdvancedOptions.CanRequest444(s))
                    foreach(string chroma in new[]{"420","422","444"})
                    foreach(int depth in new[]{8,10})
                    {
                        if(chroma==s.H264Chroma&&depth==s.H264BitDepth||chroma=="422"&&!H264AdvancedOptions.CanRequest422(s))continue;
                        var probe=H264Format(s,chroma,depth);
                        if(H264BFrames.CanChange(probe))yield return ()=>H264BFrames.Supported(probe);
                    }
                if(H264BFrames.CanChange(s))
                    foreach(string profile in new[]{"Auto","Main","High"}.Where(profile=>profile!=s.H264Profile))
                    {
                        var probe=s.Snapshot();probe.H264Profile=profile;
                        yield return ()=>H264BFrames.Supported(probe);
                    }
                break;
            case "HEVC":
                yield return ()=>H265BFrames.Supported(s);
                var hevc=s.Snapshot();hevc.H265Profile="Auto";
                yield return ()=>H265Inspection.Inspect(hevc);
                if(H265AdvancedOptions.CanChangeDepth(s))
                {
                    var main8=s.Snapshot();main8.H265Chroma="420";main8.H265BitDepth=8;
                    if(H265BFrames.CanChange(main8))yield return ()=>H265BFrames.Supported(main8);
                    foreach(var probe in HevcFormats(s))
                    {
                        if(s.DirectEncoder is "AMD" or "NVIDIA")yield return ()=>H265Inspection.Inspect(probe);
                        if(H265BFrames.CanChange(probe))
                        {
                            var bframes=s.Snapshot();bframes.H265Chroma=probe.H265Chroma;bframes.H265BitDepth=probe.H265BitDepth;
                            yield return ()=>H265BFrames.Supported(bframes);
                        }
                    }
                }
                break;
            case "AV1":
                yield return ()=>Av1Inspection.Inspect(s);
                if(Av1AdvancedOptions.CanChange(s))
                    foreach(string chroma in Av1AdvancedOptions.CanChangeChroma(s)?new[]{"420","422","444"}:new[]{"420"})
                    foreach(int depth in new[]{8,10})
                    {
                        if(chroma==s.Av1Chroma&&depth==s.Av1BitDepth)continue;
                        var probe=s.Snapshot();probe.Av1Chroma=chroma;probe.Av1BitDepth=depth;
                        yield return ()=>Av1Inspection.Inspect(probe);
                    }
                break;
        }
    }

    static IEnumerable<Work> VulkanChecks(Settings s,IEnumerable<Ffv1VulkanDevices.Device> devices,
        Func<Ffv1VulkanDevices.Device,Task<bool>> checkDevice)
    {
        foreach(var device in devices.OrderByDescending(device=>s.DirectEncoder=="Vulkan"&&device.Key==s.Ffv1VulkanDevice))
        {
            var probe=s.Snapshot();
            probe.EncodingMode="Direct";probe.DirectEncoder="Vulkan";
            probe.Container="mkv";probe.CaptureTarget="Rectangle";probe.CaptureApi="WindowsGraphicsCapture";
            probe.Area=new(0,0,32,24);probe.Ffv1VulkanDevice=device.Key;probe.Ffv1Hdr=probe.Ffv1PreserveScRgb=true;
            var target=Identify(probe);
            yield return new(target,()=>checkDevice(device));
            if(device.Name.StartsWith("NVIDIA ",StringComparison.OrdinalIgnoreCase))
                yield return new(target,async()=>
                {
                    if(await checkDevice(device))await HdrFfv1Options.Check(probe);
                });
        }
    }
}
