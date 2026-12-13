using System.Buffers.Binary;
using System.Text.Json;
namespace FreedomSnapRec;

internal static class HdrX265Validation
{
    internal sealed record Difference(int Maximum,double Psnr,int Samples);
    internal sealed record CaseResult(string Name,bool Passed,bool Lossless,int IndependentReferenceMaxError,int? DecodedMaxError,double? DecodedPsnr,string? Error,string? Output);
    internal static async Task<HdrAmdValidation.Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),root=Path.GetFullPath(outputRoot);
        string directory=Path.Combine(root,"HDR-X265-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(directory);
        Size size=new(320,180);const int frames=12;var metadata=new Hdr10Metadata(1000,.0001m,1000,400);var cases=new List<CaseResult>();string? error=null;
        try
        {
            foreach(bool half in new[]{false,true})
            {
                string format=half?"fp16":"fp32";string source=Path.Combine(directory,format+"-scRGB.gbrpf32le"),expectedPath=Path.Combine(directory,format+"-converted.yuv"),referencePath=Path.Combine(directory,format+"-zscale.yuv");
                using(var gbr=new BinaryWriter(File.Create(source)))using(var expected=File.Create(expectedPath))
                {
                    for(int n=0;n<frames;n++)
                    {
                        float[] rgba=Fixture(size,n);byte[] converted;
                        if(half){Half[] input=Array.ConvertAll(rgba,x=>(Half)x);rgba=Array.ConvertAll(input,x=>(float)x);converted=HdrColorPipeline.FromScRgbHalf(input,size);}else converted=HdrColorPipeline.FromScRgb(rgba,size);
                        foreach(int channel in new[]{1,2,0})for(int i=0;i<size.Width*size.Height;i++)gbr.Write(rgba[i*4+channel]);expected.Write(converted);
                    }
                }
                // Independent libzimg reference. Point sampling matches our 2x2-constant patches;
                // mixed-color 2x2 averaging is separately covered by numeric checks.
                await HdrAmdValidation.Run(tools,directory,format+"-zscale-reference","ffmpeg.exe",["-hide_banner","-nostdin","-n","-f","rawvideo","-pixel_format","gbrpf32le","-video_size","320x180","-framerate","30","-i",source,"-vf","zscale=primariesin=709:transferin=linear:matrixin=gbr:rangein=full:primaries=2020:transfer=smpte2084:matrix=2020_ncl:range=limited:npl=80:chromal=center:filter=point,format=yuv420p10le","-f","rawvideo",referencePath]);
                byte[] expectedBytes=await File.ReadAllBytesAsync(expectedPath);var independent=Compare(expectedBytes,await File.ReadAllBytesAsync(referencePath));
                if(independent.Maximum>2)throw new InvalidDataException("Independent zscale comparison exceeds 2/1023: "+JsonSerializer.Serialize(independent));
                foreach(bool lossless in new[]{true,false})foreach(string extension in new[]{"mp4","mkv"})
                {
                    string name=format+"-"+(lossless?"lossless":"crf20")+"-"+extension;string output=Path.Combine(directory,name+"."+extension);
                    try
                    {
                        var options=new HdrX265Options(size,30,metadata,20,"ultrafast",lossless,2);
                        await using(var writer=new HdrX265Writer(Path.Combine(tools,"ffmpeg.exe"),output,options))
                        {
                            try
                            {
                                await File.WriteAllTextAsync(Path.Combine(directory,name+"-encode-command.json"),JsonSerializer.Serialize(writer.Arguments));
                                for(int n=0;n<frames;n++){var rgba=Fixture(size,n);if(half)await writer.WriteScRgbHalfAsync(Array.ConvertAll(rgba,x=>(Half)x));else await writer.WriteScRgbAsync(rgba);}
                                await writer.CompleteAsync();if(writer.FramesWritten!=frames)throw new InvalidDataException("Writer frame count differs.");
                            }
                            finally{await File.WriteAllTextAsync(Path.Combine(directory,name+"-encode.log"),writer.Log);}
                        }
                        var observation=await HdrAmdValidation.Inspect(tools,directory,name,output);HdrAmdValidation.RequireValid(observation,size,frames);
                        if(observation.MasteringMaxChromaticityError!=0)throw new InvalidDataException("x265 mastering metadata was not preserved exactly.");
                        string decoded=Path.Combine(directory,name+"-decoded.yuv");
                        await HdrAmdValidation.Run(tools,directory,name+"-decode","ffmpeg.exe",["-hide_banner","-nostdin","-n","-i",output,"-an","-pix_fmt","yuv420p10le","-f","rawvideo",decoded]);
                        var difference=Compare(expectedBytes,await File.ReadAllBytesAsync(decoded));
                        if(lossless&&difference.Maximum!=0||!lossless&&difference.Psnr<40)throw new InvalidDataException("Decoded HDR samples failed comparison: "+JsonSerializer.Serialize(difference));
                        string seek=Path.Combine(directory,name+"-seek.yuv");
                        await HdrAmdValidation.Run(tools,directory,name+"-seek","ffmpeg.exe",["-hide_banner","-nostdin","-n","-ss","0.2","-i",output,"-frames:v","1","-an","-pix_fmt","yuv420p10le","-f","rawvideo",seek]);
                        if(new FileInfo(seek).Length!=HdrColorPipeline.FrameBytes(size))throw new InvalidDataException("Seek did not decode one complete frame.");
                        cases.Add(new(name,true,lossless,independent.Maximum,difference.Maximum,double.IsFinite(difference.Psnr)?difference.Psnr:null,null,output));
                    }
                    catch(Exception e){cases.Add(new(name,false,lossless,independent.Maximum,null,null,e.ToString(),null));}
                }
            }
        }
        catch(Exception e){error=e.ToString();}
        bool passed=error is null&&cases.Count==8&&cases.All(c=>c.Passed);
        var report=new{Version=AppVersion.Display,Passed=passed,Stage=2,Input="Opaque linear scRGB RGBA, FP32/FP16; 1.0=80 nits",Conversion="Linear Rec.709 -> linear BT.2020 -> PQ -> centered limited-range YUV420P10",IndependentReference="FFmpeg zscale/libzimg, npl=80",MaximumReferenceSampleError=2,Encoder="libx265 Main10",Metadata=metadata,Cases=cases,Error=error,HdrDisplayCaptureValidated=false,HdrDisplayVisualValidated=false,ProductionCaptureConnected=false,OverlaysValidated=false,CompletedUtc=DateTime.UtcNow};
        await File.WriteAllTextAsync(Path.Combine(directory,"report.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        await File.WriteAllTextAsync(Path.Combine(directory,"README.txt"),$"HDR stage2 x265: {(passed?"PASS":"FAIL")}\n"+string.Join('\n',cases.Select(c=>$"{c.Name}: {(c.Passed?"PASS":"FAIL")}, independent error={c.IndependentReferenceMaxError}, decoded error={c.DecodedMaxError}, PSNR={c.DecodedPsnr}"))+"\n\nHDR 모니터에서 실제 화면 캡처·녹화는 검증하지 않았습니다. 합성 scRGB 입력의 색상 변환과 x265 HDR10 파일 저장만 검사했습니다. 실제 HDR 화면 녹화 연결은 다음 단계의 작업입니다.\n");
        return new(passed,directory);
    }
    internal static float[] Fixture(Size size,int frame)
    {
        float[] rgba=new float[size.Width*size.Height*4];
        (double R,double G,double B) Wide(double r,double g,double b)=>(1.660491002108434*r-.587641138788549*g-.072849863319884*b,-.124550474521591*r+1.132899897125960*g-.008349422604369*b,-.018150763354905*r-.100578898008007*g+1.118729661362912*b);
        (double R,double G,double B)[] palette=[(0,0,0),(1,1,1),(1.25,1.25,1.25),(2.5375,2.5375,2.5375),(5,5,5),(12.5,12.5,12.5),(2,0,0),(0,2,0),(0,0,2),(5,2,1),(1,4,6),(8,6,2),Wide(12.5,0,0),Wide(0,12.5,0),Wide(0,0,12.5),(8,8,8)];
        for(int y=0;y<size.Height;y++)for(int x=0;x<size.Width;x++)
        {
            int tile=(x/(size.Width/8)+(y/(size.Height/2))*8+frame/3)%16;var color=palette[tile];
            if(tile==15){double v=12.5*((x/2+frame)%(size.Width/2))/(size.Width/2-1);color=(v,v,v);}
            int offset=(y*size.Width+x)*4;rgba[offset]=(float)color.R;rgba[offset+1]=(float)color.G;rgba[offset+2]=(float)color.B;rgba[offset+3]=1;
        }
        return rgba;
    }
    internal static Difference Compare(byte[] expected,byte[] actual)
    {
        if(expected.Length==0||expected.Length!=actual.Length||(expected.Length&1)!=0)throw new InvalidDataException("Raw HDR sample lengths differ.");
        int maximum=0;double squared=0;
        for(int i=0;i<expected.Length;i+=2){int a=BinaryPrimitives.ReadUInt16LittleEndian(expected.AsSpan(i,2)),b=BinaryPrimitives.ReadUInt16LittleEndian(actual.AsSpan(i,2));if(a>1023||b>1023)throw new InvalidDataException("Invalid 10-bit sample.");int d=Math.Abs(a-b);maximum=Math.Max(maximum,d);squared+=(double)d*d;}
        int samples=expected.Length/2;return new(maximum,squared==0?double.PositiveInfinity:10*Math.Log10(1023d*1023/(squared/samples)),samples);
    }
}
