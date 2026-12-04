using System.Globalization;
using System.Diagnostics;
using System.Text.Json;

namespace FreedomSnapRec;

internal static class HdrNvidiaOptions
{
    static readonly string[] Colors=["-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv","-chroma_sample_location","center"];

    internal static List<string> Arguments(Settings settings,string output)
    {
        var size=RecordingPadding.EncodedSize(settings.Area.Size);
        HdrColorPipeline.FrameBytes(size);
        bool av1=settings.Codec=="AV1";
        int qp=av1?Math.Clamp(51-settings.Quality*49/100,2,49):QualityOptions.Qp(settings.Quality);
        bool zero=!av1&&QpRangeOptions.FixedZero(settings);
        int bframes=av1?Av1AdvancedOptions.BFrames(settings):H265BFrames.Value(settings);
        string fps=settings.Fps.ToString(CultureInfo.InvariantCulture);
        var metadata=HdrRecordingOptions.Metadata;
        var args=new List<string>{"-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format",HdrChromaOptions.Input(settings),"-video_size",$"{size.Width}x{size.Height}","-framerate",fps};
        args.AddRange(Colors);
        args.AddRange(["-mastering_display",metadata.MasterDisplay,"-content_light",metadata.ContentLight,"-i","pipe:0","-map","0:v:0","-an",
            "-c:v",av1?"av1_nvenc":"hevc_nvenc","-pix_fmt",HdrChromaOptions.Effective(settings)=="444"?"yuv444p10msble":HdrChromaOptions.Input(settings),"-preset",GpuEncodingSpeed.GetFor(settings,settings.Codec,"NVIDIA")]);
        if(!av1&&QpRangeOptions.Requested(settings))args.AddRange(QpRangeOptions.NvencOptions(settings,qp));
        else args.AddRange(["-rc","constqp","-qp",zero?"0":qp.ToString(CultureInfo.InvariantCulture)]);
        if(zero)
        {
            args.AddRange(["-init_qpI","0","-init_qpP","0"]);
            if(bframes>0)args.AddRange(["-init_qpB","0"]);
        }
        args.AddRange(["-bf",bframes.ToString(CultureInfo.InvariantCulture)]);
        if(!av1)args.AddRange(["-profile:v",HdrChromaOptions.Effective(settings)=="420"?"main10":"rext"]);
        args.AddRange(Colors);
        if(settings.KeyframeInterval>0)KeyframeOptions.Add(args,settings);
        else args.AddRange(["-g",(settings.Fps*2).ToString(CultureInfo.InvariantCulture)]);
        args.AddRange(["-forced-idr","1","-fps_mode","cfr","-r",fps,"-enc_time_base:v","1:"+fps]);
        if(av1)args.AddRange(["-metadata_header_padding",HdrMatroskaMetadata.Padding.ToString(CultureInfo.InvariantCulture)]);
        args.Add(output);
        return DirectGpuSelection.Apply(args,settings);
    }

    internal static Task Check(Settings settings)=>HdrEncoderProbe.Check(settings);
}

internal static class HdrEncoderProbe
{
    internal static async Task Check(Settings settings)
    {
        HdrRecordingOptions.Validate(settings);
        var test=settings.Snapshot();
        test.Area=new(0,0,320,192);
        test.Hdr10PlusTiming=HdrOutputOptions.After;
        string folder=Path.Combine(Path.GetTempPath(),"FreedomSnapRec-HDR-Encoder-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string video=Path.Combine(folder,"probe.mkv");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        try
        {
            string chroma=HdrChromaOptions.Effective(test);
            bool checkB=test.Codec=="H264"?H264BFrames.Value(test)>0:test.Codec=="AV1"&&Av1AdvancedOptions.BFrames(test)>0;
            var pixels=new float[test.Area.Width*test.Area.Height*4];
            for(int i=0;i<pixels.Length;i+=4){pixels[i]=4;pixels[i+1]=pixels[i+2]=pixels[i+3]=1;}
            var frame=HdrColorPipeline.FromScRgb(pixels,test.Area.Size,chroma,HdrOutputOptions.Hlg(test));
            await using(var writer=new ProbeWriter(ToolPaths.For(test,"ffmpeg.exe"),video,test))
            {
                for(int i=0;i<(checkB?24:4);i++)
                {
                    if(checkB)
                    {
                        for(int y=0;y<test.Area.Height;y++)for(int x=0;x<test.Area.Width;x++)
                        {
                            int p=(y*test.Area.Width+x)*4;pixels[p]=.3f+((x+i*3)%64)/12f;pixels[p+1]=.2f+(y%32)/16f;pixels[p+2]=.4f+(x%17)/15f;
                        }
                        frame=HdrColorPipeline.FromScRgb(pixels,test.Area.Size,chroma,HdrOutputOptions.Hlg(test));
                    }
                    await writer.WriteFrameAsync(frame,timeout.Token).ConfigureAwait(false);
                }
                await writer.CompleteAsync(timeout.Token).ConfigureAwait(false);
            }
            var info=new ProcessStartInfo(ToolPaths.For(test,"ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            foreach(string arg in new[]{"-v","error","-select_streams","v:0","-read_intervals","%+#1","-show_frames","-show_streams","-of","json",video})info.ArgumentList.Add(arg);
            using var process=Process.Start(info)??throw new IOException("Could not start ffprobe.");
            var output=process.StandardOutput.ReadToEndAsync();
            var errors=process.StandardError.ReadToEndAsync();
            try{await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);}
            finally{if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync().ConfigureAwait(false);}}
            if(process.ExitCode!=0)throw new IOException(await errors.ConfigureAwait(false));
            using var result=JsonDocument.Parse(await output.ConfigureAwait(false));
            var stream=result.RootElement.GetProperty("streams")[0];
            bool Matches(string name,string expected)=>stream.TryGetProperty(name,out var value)&&value.GetString()==expected;
            bool HasMastering(JsonElement item)=>item.TryGetProperty("side_data_list",out var data)&&data.EnumerateArray().Any(side=>side.GetProperty("side_data_type").GetString()=="Mastering display metadata");
            string profile=test.Codec switch{"H264"=>HdrH264Options.ProfileName(test),"AV1"=>HdrChromaOptions.Effective(test) switch{"444"=>"High","422"=>"Professional",_=>"Main"},_=>chroma=="420"?"Main 10":"Rext"};
            if(!Matches("profile",profile)||
               !Matches("pix_fmt",HdrChromaOptions.Planar(test))||!Matches("color_primaries","bt2020")||
               !Matches("color_transfer",HdrOutputOptions.Transfer(test))||!Matches("color_space","bt2020nc")||!Matches("color_range","tv")||
               (!HdrOutputOptions.Hlg(test)&&!(HasMastering(stream)||result.RootElement.GetProperty("frames").EnumerateArray().Any(HasMastering))))
                throw new IOException(L.T(test.Codec=="H264"?"hdr.h264ProbeFailed":"hdr.nvidiaProbeFailed"));
            if(test.Codec=="H264"&&QpRangeOptions.FixedZero(test))
            {
                using var tools=ToolPaths.Use(test);
                var trace=await RecordingSession.RunFfmpeg(["-hide_banner","-i",video,"-map","0:v:0","-c:v","copy",
                    "-bsf:v","trace_headers","-f","null","-"],15).ConfigureAwait(false);
                if(trace.Code!=0||H264AdvancedOptions.Field(trace.Log,"qpprime_y_zero_transform_bypass_flag")!=1)
                    throw new IOException(L.T("qp.fixedZeroMismatch"));
                QpRangeOptions.VerifyFixedZero(test,trace.Log);
            }
            if(checkB)
            {
                using var tools=ToolPaths.Use(test);
                var trace=await RecordingSession.RunFfmpeg(["-hide_banner","-i",video,"-map","0:v:0","-c:v","copy","-bsf:v","trace_headers","-f","null","-"],15).ConfigureAwait(false);
                if(trace.Code!=0)throw new IOException(trace.Log);
                if(test.Codec=="H264")H264BFrames.Verify(test,trace.Log);
                else if(!System.Text.RegularExpressions.Regex.IsMatch(trace.Log,@"\bshow_frame\s+[^\r\n]*= 0\s*$",System.Text.RegularExpressions.RegexOptions.Multiline))
                    throw new IOException(L.T("av1.bframesMismatch"));
            }
        }
        finally{Directory.Delete(folder,recursive:true);}
    }

    sealed class ProbeWriter(string ffmpeg,string output,Settings settings):
        HdrFrameWriter(ffmpeg,output,settings.Area.Size,DirectEncoderOptions.Name(settings),
            path=>HdrRecordingOptions.Arguments(settings,path),packP010:HdrRecordingOptions.PacksP010(settings),
            chroma:HdrChromaOptions.Effective(settings),pack422:HdrChromaOptions.Packed422(settings),hlg:HdrOutputOptions.Hlg(settings));
}
