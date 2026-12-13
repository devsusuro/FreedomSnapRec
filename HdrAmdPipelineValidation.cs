using System.Diagnostics;
using System.Text.Json;
namespace FreedomSnapRec;

internal static class HdrAmdPipelineValidation
{
    internal sealed record CaseResult(string Name,bool Passed,int FramesWritten,double? Psnr,int? MaximumSampleError,decimal? MasteringCoordinateError,double? EncodeAndFinalizeMs,string? Error,string? Output);
    internal sealed record Baseline(string Name,bool Passed,int MaximumSampleError,string Output);
    internal static async Task<HdrAmdValidation.Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),directory=Path.Combine(Path.GetFullPath(outputRoot),"HDR-AMD-PIPELINE-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(directory);
        var cases=new List<CaseResult>();var baselines=new List<Baseline>();string? error=null;const int frames=12;
        try
        {
            await HdrAmdValidation.Run(tools,directory,"ffmpeg-version","ffmpeg.exe",["-version"]);
            foreach(var data in new[]{(Name:"fp32-320x180",Size:new Size(320,180),Half:false,Meta:new Hdr10Metadata(1000,.0001m,1000,400)),(Name:"fp16-320x180",Size:new Size(320,180),Half:true,Meta:new Hdr10Metadata(1000,.0001m,1000,400)),(Name:"fp16-1280x720-custom-metadata",Size:new Size(1280,720),Half:true,Meta:new Hdr10Metadata(2000,.0001m,2000,700))})
            {
                string expectedFile=Path.Combine(directory,data.Name+"-reference.yuv");
                using(var raw=File.Create(expectedFile))for(int n=0;n<frames;n++)
                {
                    float[] rgba=HdrX265Validation.Fixture(data.Size,n);byte[] converted=data.Half?HdrColorPipeline.FromScRgbHalf(Array.ConvertAll(rgba,x=>(Half)x),data.Size):HdrColorPipeline.FromScRgb(rgba,data.Size);raw.Write(converted);
                }
                byte[] expected=await File.ReadAllBytesAsync(expectedFile);
                string baseline=Path.Combine(directory,data.Name+"-x265-lossless.mp4");
                await using(var writer=new HdrX265Writer(Path.Combine(tools,"ffmpeg.exe"),baseline,new HdrX265Options(data.Size,30,data.Meta,20,"ultrafast",true,2)))
                {
                    for(int n=0;n<frames;n++)await WriteSource(writer,data.Size,n,data.Half);
                    await writer.CompleteAsync();await File.WriteAllTextAsync(Path.Combine(directory,data.Name+"-x265.log"),writer.Log);
                }
                await Inspect(tools,directory,data.Name+"-x265",baseline,data.Meta,data.Size,frames);
                string baselineRaw=Path.Combine(directory,data.Name+"-x265-decoded.yuv");await Decode(tools,directory,data.Name+"-x265",baseline,baselineRaw);
                var baselineDifference=HdrX265Validation.Compare(expected,await File.ReadAllBytesAsync(baselineRaw));if(baselineDifference.Maximum!=0)throw new InvalidDataException("The x265 baseline is not sample-exact.");baselines.Add(new(data.Name,true,0,baseline));
                string[] presets=data.Size.Width==320?["speed","balanced","quality"]:["balanced"];
                foreach(string preset in presets)foreach(string extension in new[]{"mp4","mkv"})
                {
                    string name=data.Name+"-"+preset+"-"+extension,output=Path.Combine(directory,name+"."+extension);int written=0;var clock=Stopwatch.StartNew();
                    try
                    {
                        await using(var writer=new HdrAmdWriter(Path.Combine(tools,"ffmpeg.exe"),output,new HdrAmdOptions(data.Size,30,data.Meta,18,preset)))
                        {
                            try
                            {
                                await File.WriteAllTextAsync(Path.Combine(directory,name+"-encode-command.json"),JsonSerializer.Serialize(writer.Arguments));
                                await File.WriteAllTextAsync(Path.Combine(directory,name+"-finalize-command.json"),JsonSerializer.Serialize(writer.FinalizationArguments));
                                for(int n=0;n<frames;n++)await WriteSource(writer,data.Size,n,data.Half);
                                await writer.CompleteAsync();written=writer.FramesWritten;clock.Stop();
                            }
                            finally{await File.WriteAllTextAsync(Path.Combine(directory,name+"-encode.log"),writer.Log);}
                        }
                        if(written!=frames)throw new InvalidDataException("AMF writer frame count differs.");
                        var observation=await Inspect(tools,directory,name,output,data.Meta,data.Size,frames);
                        string decoded=Path.Combine(directory,name+"-decoded.yuv");await Decode(tools,directory,name,output,decoded);
                        var comparison=HdrX265Validation.Compare(expected,await File.ReadAllBytesAsync(decoded));if(comparison.Psnr<40)throw new InvalidDataException("HDR samples differ too much: "+JsonSerializer.Serialize(comparison));
                        string seek=Path.Combine(directory,name+"-seek.yuv");
                        await HdrAmdValidation.Run(tools,directory,name+"-seek","ffmpeg.exe",["-hide_banner","-nostdin","-n","-ss","0.2","-i",output,"-frames:v","1","-an","-pix_fmt","yuv420p10le","-f","rawvideo",seek]);
                        if(new FileInfo(seek).Length!=HdrColorPipeline.FrameBytes(data.Size))throw new InvalidDataException("HDR seek did not produce one frame.");
                        cases.Add(new(name,true,written,double.IsFinite(comparison.Psnr)?comparison.Psnr:null,comparison.Maximum,observation.MasteringMaxChromaticityError,clock.Elapsed.TotalMilliseconds,null,output));
                        File.Delete(decoded);File.Delete(seek);
                    }
                    catch(Exception e){cases.Add(new(name,false,written,null,null,null,null,e.ToString(),output));}
                }
                File.Delete(expectedFile);File.Delete(baselineRaw);
            }
        }
        catch(Exception e){error=e.ToString();}
        bool passed=error is null&&baselines.Count==3&&cases.Count==14&&cases.All(c=>c.Passed);
        var report=new{Version=AppVersion.Display,Stage=3,Passed=passed,Input="Same FP32/FP16 scRGB fixtures as the common stage2 path",ColorConversion="Common CPU scRGB->PQ/BT.2020 centered420 conversion",Packing="Planar low-bit YUV420P10 -> high-bit interleaved P010",VideoEncoder="hevc_amf (AMD hardware)",SoftwareFallback=false,Finalization="Matroska parameter-set normalization; stream-copy HEVC VUI chroma-center correction; no video re-encode",BaselineEncoder="libx265 lossless",Baselines=baselines,Cases=cases,Error=error,MasteringCoordinateTolerance=.00002m,MinimumDecodedPsnr=40,HdrDisplayCaptureValidated=false,HdrDisplayVisualValidated=false,ProductionCaptureConnected=false,OverlaysValidated=false,TimingsAreSyntheticNotRealtimeBenchmarks=true,CompletedUtc=DateTime.UtcNow};
        await File.WriteAllTextAsync(Path.Combine(directory,"report.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        await File.WriteAllTextAsync(Path.Combine(directory,"README.txt"),$"HDR AMD stage3: {(passed?"PASS":"FAIL")}\n"+string.Join('\n',cases.Select(c=>$"{c.Name}: {(c.Passed?"PASS":"FAIL")}, frames={c.FramesWritten}, PSNR={c.Psnr}, mastering coordinate error={c.MasteringCoordinateError}"))+"\n\n공통 HDR 변환 결과를 AMD 하드웨어 인코더에 연결해 검증했습니다. CPU 색상 변환/포장과 GPU 영상 압축을 사용합니다. 저장 마무리는 영상 재압축 없는 스트림 복사입니다. HDR 모니터 캡처·표시, 실제 녹화 연결 및 오버레이는 검증하지 않았습니다.\n");
        return new(passed,directory);
    }
    static Task WriteSource(HdrFrameWriter writer,Size size,int frame,bool half)
    {
        float[] rgba=HdrX265Validation.Fixture(size,frame);return half?writer.WriteScRgbHalfAsync(Array.ConvertAll(rgba,x=>(Half)x)):writer.WriteScRgbAsync(rgba);
    }
    static Task<string> Decode(string tools,string directory,string name,string input,string output)=>HdrAmdValidation.Run(tools,directory,name+"-decode","ffmpeg.exe",["-hide_banner","-nostdin","-n","-i",input,"-an","-pix_fmt","yuv420p10le","-f","rawvideo",output]);
    internal static async Task<HdrAmdValidation.Observation> Inspect(string tools,string directory,string name,string file,Hdr10Metadata metadata,Size size,int frames)
    {
        var observation=await HdrAmdValidation.InspectWithMetadata(tools,directory,name,file,metadata);HdrAmdValidation.RequireValid(observation,size,frames);
        foreach(string kind in new[]{"streams","first-frame"})
        {
            using var json=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(directory,name+"-"+kind+".log")));var entries=json.RootElement.GetProperty(kind=="streams"?"streams":"frames");
            if(!entries[0].TryGetProperty("chroma_location",out var location)||location.GetString()!="center")throw new InvalidDataException("HDR chroma location does not match the centered source samples.");
        }
        return observation;
    }
}
