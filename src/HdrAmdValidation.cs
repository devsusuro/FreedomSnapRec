using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;

// Stage 1 diagnostic only. Never captures a display or changes live recorder settings.
internal static class HdrAmdValidation
{
    const string Master="G(8500,39850)B(6550,2300)R(35400,14600)WP(15635,16450)L(10000000,1)";
    static readonly string[] ColorOptions=["-color_primaries","bt2020","-color_trc","smpte2084","-colorspace","bt2020nc","-color_range","tv"];
    internal sealed record Observation(bool Main10,bool FrameHdrTags,bool StreamHdrTags,bool MasteringWithinTolerance,decimal? MasteringMaxChromaticityError,bool ContentLightMatches,int Width,int Height,int Frames);
    internal sealed record CaseResult(string Name,bool Passed,string? Error,bool DirectStreamHdrTags,bool ContainerTagRepairUsed,double? Psnr,string? Output,Observation? Verified);
    internal sealed record Result(bool Passed,string Directory);
    internal static async Task<Result> RunAsync(string toolsFolder,string outputRoot)
    {
        string tools=Path.GetFullPath(toolsFolder),root=Path.GetFullPath(outputRoot);
        string directory=Path.Combine(root,"HDR-AMD-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N")[..8]);Directory.CreateDirectory(directory);
        var cases=new List<CaseResult>();string? error=null;bool sourceVerified=false;
        try
        {
            await Run(tools,directory,"ffmpeg-version","ffmpeg.exe",["-version"]);
            await Run(tools,directory,"amf-options","ffmpeg.exe",["-hide_banner","-h","encoder=hevc_amf"]);
            foreach(var size in new[]{new Size(320,180),new Size(1280,720)})
            {
                string prefix=$"{size.Width}x{size.Height}";int frames=60;
                string source=Path.Combine(directory,prefix+"-reference.mp4");
                // Moving 10-bit PQ luma and independent chroma ramps exercise all three planes.
                string filter=$"nullsrc=s={prefix}:r=30,format=yuv420p10le,geq=lum=64+659*mod(X+N*3\\,W)/(W-1):cb=512+80*sin(2*PI*X/W+N/10):cr=512+64*cos(2*PI*Y/H+N/13)";
                var generate=new List<string>{"-hide_banner","-nostdin","-n","-f","lavfi","-i",filter,"-frames:v",frames.ToString(),"-an","-c:v","libx265","-preset","ultrafast","-pix_fmt","yuv420p10le","-x265-params","lossless=1:repeat-headers=1:hdr10=1:colorprim=9:transfer=16:colormatrix=9:range=limited:pools=2:frame-threads=2:bframes=0:master-display="+Master+":max-cll=1000,400"};
                generate.AddRange(ColorOptions);generate.Add(source);await Run(tools,directory,prefix+"-reference-encode","ffmpeg.exe",generate);
                var reference=await Inspect(tools,directory,prefix+"-reference",source);RequireValid(reference,size,frames);if(reference.MasteringMaxChromaticityError!=0)throw new InvalidDataException("The generated reference metadata is not exact.");
                string raw=Path.Combine(directory,prefix+"-reference-frame.yuv");
                await Run(tools,directory,prefix+"-reference-depth","ffmpeg.exe",["-hide_banner","-nostdin","-n","-i",source,"-frames:v","1","-pix_fmt","yuv420p10le","-f","rawvideo",raw]);
                byte[] samples=await File.ReadAllBytesAsync(raw);int fineValues=0;
                for(int i=0;i<size.Width*size.Height;i++)if((samples[i*2]&3)!=0)fineValues++;
                if(fineValues<size.Width*size.Height/10)throw new InvalidDataException("The test source does not contain sufficient genuine 10-bit luma steps.");
                File.Delete(raw);sourceVerified=true;
                foreach(string container in new[]{"mp4","mkv"})
                {
                    string name=prefix+"-"+container;bool directTags=false,repair=false;
                    try
                    {
                        string direct=Path.Combine(directory,name+"-amd-direct."+container),final=Path.Combine(directory,name+"-amd-hdr10."+container);
                        var encode=new List<string>{"-hide_banner","-nostdin","-n","-i",source,"-map","0:v:0","-an","-c:v","hevc_amf","-pix_fmt","p010le","-bitdepth","10","-profile:v","main10","-usage","transcoding","-quality","balanced","-preanalysis","false","-rc","cqp","-qp_i","18","-qp_p","18","-g","30"};
                        encode.AddRange(ColorOptions);encode.Add(direct);await Run(tools,directory,name+"-amd-encode","ffmpeg.exe",encode);
                        var first=await Inspect(tools,directory,name+"-direct",direct);
                        // Missing container tags are reported separately, not hidden as a direct-encode pass.
                        RequireValid(first,size,frames,requireStreamTags:false);directTags=first.StreamHdrTags;repair=!directTags;
                        var mux=new List<string>{"-hide_banner","-nostdin","-n","-i",direct,"-map","0:v:0","-c:v","copy"};mux.AddRange(ColorOptions);mux.Add(final);
                        await Run(tools,directory,name+"-container-normalize","ffmpeg.exe",mux);
                        var verified=await Inspect(tools,directory,name+"-final",final);RequireValid(verified,size,frames);
                        string psnr=await Run(tools,directory,name+"-decode-compare","ffmpeg.exe",["-hide_banner","-nostdin","-i",source,"-i",final,"-filter_complex","[0:v]settb=AVTB,setpts=N/(30*TB),format=yuv420p10le[r];[1:v]settb=AVTB,setpts=N/(30*TB),format=yuv420p10le[d];[r][d]psnr","-an","-f","null","-"]);
                        var match=Regex.Matches(psnr,@"average:([0-9.]+|inf)").LastOrDefault()??throw new InvalidDataException("Missing decoded PSNR result.");
                        double quality=match.Groups[1].Value=="inf"?double.PositiveInfinity:double.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture);
                        if(quality<40)throw new InvalidDataException("Decoded samples differ too much from the known HDR source: PSNR="+quality);
                        await Run(tools,directory,name+"-seek-decode","ffmpeg.exe",["-hide_banner","-nostdin","-ss","0.7","-i",final,"-frames:v","1","-an","-f","null","-"]);
                        cases.Add(new(name,true,null,directTags,repair,double.IsFinite(quality)?quality:null,final,verified));
                    }
                    catch(Exception e){cases.Add(new(name,false,e.ToString(),directTags,repair,null,null,null));}
                }
            }
        }
        catch(Exception e){error=e.ToString();}
        bool passed=sourceVerified&&error is null&&cases.Count==4&&cases.All(c=>c.Passed);
        var report=new{Version=AppVersion.Display,Passed=passed,Stage=1,Encoder="hevc_amf (AMD hardware; no CPU fallback)",SourceVerified=sourceVerified,Error=error,Cases=cases,HdrDisplayCaptureValidated=false,HdrDisplayVisualValidated=false,OverlaysValidated=false,MasteringChromaticityTolerance=.00002m,MinimumDecodedPsnr=40,Scope="Synthetic HDR10 input -> AMD HEVC Main10 -> file tags/metadata -> decoded samples. No screen capture, live recording or physical HDR-display verification.",CompletedUtc=DateTime.UtcNow};
        await File.WriteAllTextAsync(Path.Combine(directory,"report.json"),JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}));
        string summary=$"HDR AMD stage 1: {(passed?"PASS":"FAIL")}\n"+string.Join('\n',cases.Select(c=>$"{c.Name}: {(c.Passed?"PASS":"FAIL")}, direct container HDR tags={c.DirectStreamHdrTags}, container tag repair={c.ContainerTagRepairUsed}, PSNR={c.Psnr}"))+"\n\nHDR 모니터에서 실제 화면 캡처·녹화는 검증하지 않았습니다.\nHDR 테스트 영상을 이용한 AMD GPU 인코딩·파일 저장만 검사했습니다.\nThis is an internal synthetic-source diagnostic, not HDR screen-recording support.\n";
        await File.WriteAllTextAsync(Path.Combine(directory,"README.txt"),summary);
        return new(passed,directory);
    }
    internal static Observation Analyze(string streamJson,string frameJson)=>AnalyzeWithMetadata(streamJson,frameJson,new Hdr10Metadata(1000,.0001m,1000,400));
    internal static Observation AnalyzeWithMetadata(string streamJson,string frameJson,Hdr10Metadata metadata)
    {
        metadata.Validate();
        using var streams=JsonDocument.Parse(streamJson);using var frames=JsonDocument.Parse(frameJson);
        var s=streams.RootElement.GetProperty("streams")[0];var f=frames.RootElement.GetProperty("frames")[0];
        string Text(JsonElement e,string key)=>e.TryGetProperty(key,out var v)?v.ToString():"";
        bool Tags(JsonElement e)=>Text(e,"pix_fmt")=="yuv420p10le"&&Text(e,"color_range")=="tv"&&Text(e,"color_space")=="bt2020nc"&&Text(e,"color_primaries")=="bt2020"&&Text(e,"color_transfer")=="smpte2084";
        JsonElement Side(string name)=>f.TryGetProperty("side_data_list",out var data)?data.EnumerateArray().FirstOrDefault(x=>Text(x,"side_data_type")==name):default;
        var master=Side("Mastering display metadata");var light=Side("Content light level metadata");
        var expected=new Dictionary<string,decimal>{{"red_x",.708m},{"red_y",.292m},{"green_x",.170m},{"green_y",.797m},{"blue_x",.131m},{"blue_y",.046m},{"white_point_x",.3127m},{"white_point_y",.329m},{"min_luminance",metadata.MasteringMinNits},{"max_luminance",metadata.MasteringMaxNits}};
        decimal? chromaticityError=null;
        if(master.ValueKind==JsonValueKind.Object&&expected.Keys.Where(k=>!k.EndsWith("luminance")).All(k=>Fraction(Text(master,k)).HasValue))
            chromaticityError=expected.Where(p=>!p.Key.EndsWith("luminance")).Max(p=>Math.Abs(Fraction(Text(master,p.Key))!.Value-p.Value));
        // AMF/FFmpeg may round coordinates by one representable HDR10 unit (1/50000).
        // Keep luminance exact, bound coordinate drift, and expose the measured error in reports.
        bool masteringMatches=chromaticityError is <=.00002m&&Fraction(Text(master,"min_luminance"))==metadata.MasteringMinNits&&Fraction(Text(master,"max_luminance"))==metadata.MasteringMaxNits;
        bool content=light.ValueKind==JsonValueKind.Object&&Text(light,"max_content")==metadata.MaxContentLightLevel.ToString(CultureInfo.InvariantCulture)&&Text(light,"max_average")==metadata.MaxFrameAverageLightLevel.ToString(CultureInfo.InvariantCulture);
        return new(Text(s,"codec_name")=="hevc"&&Text(s,"profile")=="Main 10",Tags(f),Tags(s),masteringMatches,chromaticityError,content,int.Parse(Text(s,"width"),CultureInfo.InvariantCulture),int.Parse(Text(s,"height"),CultureInfo.InvariantCulture),int.TryParse(Text(s,"nb_read_frames"),out int count)?count:0);
    }
    static decimal? Fraction(string value)
    {
        string[] pieces=value.Split('/');if(!decimal.TryParse(pieces[0],NumberStyles.Number,CultureInfo.InvariantCulture,out var n))return null;
        if(pieces.Length==1)return n;
        return pieces.Length==2&&decimal.TryParse(pieces[1],NumberStyles.Number,CultureInfo.InvariantCulture,out var d)&&d!=0?n/d:null;
    }
    internal static void RequireValid(Observation value,Size size,int frames,bool requireStreamTags=true)
    {
        if(!value.Main10||!value.FrameHdrTags||requireStreamTags&&!value.StreamHdrTags||!value.MasteringWithinTolerance||!value.ContentLightMatches||value.Width!=size.Width||value.Height!=size.Height||value.Frames!=frames)
            throw new InvalidDataException("HDR validation failed: "+JsonSerializer.Serialize(value));
    }
    internal static Task<Observation> Inspect(string tools,string directory,string name,string file)=>InspectWithMetadata(tools,directory,name,file,new Hdr10Metadata(1000,.0001m,1000,400));
    internal static async Task<Observation> InspectWithMetadata(string tools,string directory,string name,string file,Hdr10Metadata metadata)
    {
        string stream=await Run(tools,directory,name+"-streams","ffprobe.exe",["-v","error","-select_streams","v:0","-show_streams","-count_frames","-of","json",file]);
        string frame=await Run(tools,directory,name+"-first-frame","ffprobe.exe",["-v","error","-select_streams","v:0","-read_intervals","%+#1","-show_frames","-of","json",file]);
        return AnalyzeWithMetadata(stream,frame,metadata);
    }
    internal static async Task<string> Run(string tools,string directory,string name,string executable,IEnumerable<string> arguments)
    {
        var args=arguments.ToArray();await File.WriteAllTextAsync(Path.Combine(directory,name+"-command.json"),JsonSerializer.Serialize(new{Executable=Path.Combine(tools,executable),Arguments=args}));
        var info=new ProcessStartInfo(Path.Combine(tools,executable)){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new IOException("Could not start "+executable);var output=process.StandardOutput.ReadToEndAsync();var error=process.StandardError.ReadToEndAsync();
        try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(90));}
        catch{if(!process.HasExited){process.Kill(entireProcessTree:true);await process.WaitForExitAsync();}throw;}
        finally{await Task.WhenAll(output,error);await File.WriteAllTextAsync(Path.Combine(directory,name+".log"),await output+await error);}
        if(process.ExitCode!=0)throw new IOException(executable+" failed ("+process.ExitCode+"): "+await error);
        return await output+await error;
    }
}

