using System.Reflection;
using System.Text;
using System.Text.Json;
namespace FreedomSnapRec;

// Deliberate allow-list: profiles never replace shortcuts, paths, areas or appearance.
internal sealed record RecordingPreset(string Name,Dictionary<string,string> Values)
{
    internal static readonly string[] Fields=("CaptureTarget RecordingTargetPolicy GameWindowAutoDetect CaptureDisplay CaptureWindowTitle CaptureWindowProcess CaptureWindowClientOnly Mode Container Codec EncodingMode DirectEncoder DirectGpuDevice Hardware " +
        "H264HdrChroma H265HdrChroma Av1HdrChroma Vp9HdrChroma H264SoftwareEncoder H264Profile H264Chroma H264BitDepth H264BFrames H264Hdr X264Preset H265SoftwareEncoder H265Profile H265Chroma H265BitDepth H265BFrames H265Hdr H265Hlg H265Hdr10Plus H264Hlg H264Hdr10Plus Av1Hlg Av1Hdr10Plus Vp9Hlg Vp9Hdr10Plus Ffv1Hlg Ffv1Hdr10Plus Hdr10PlusTiming HdrConversionGpu X265Preset KvazaarPreset " +
        "Av1SoftwareEncoder Av1Chroma Av1BitDepth Av1Hdr Av1NvidiaBFrames SvtAv1Preset Rav1eSpeed AomCpuUsed SvtAv1Tuning Rav1eTuning AomTuning " +
        "Av1AmdQuality Av1AmdUsage Av1AmdAsyncDepth H264AmdPreset H265AmdPreset H264NvidiaPreset H265NvidiaPreset Av1NvidiaPreset H264IntelPreset H265IntelPreset Av1IntelPreset " +
        "Ffv1Encoder Ffv1VulkanDevice Ffv1Hdr Ffv1PreserveScRgb Ffv1HdrChroma Ffv1Slices Ffv1Coder Ffv1Context Ffv1Crc Ffv1GpuAsyncDepth UtVideoPredictor UtVideoSlices Vp9Hdr Vp9Deadline Vp9Speed Vp9RowMt Vp9TileColumns Vp9TileRows Vp9Lookahead " +
        "CaptureApi Quality VideoLossless QpMode QpOverrides Fps FixedFps FixedFpsBeforeAvi KeyframeInterval KeyframeUnit Cursor Webcam WebcamDevice WebcamFormat WebcamSaveMode " +
        "AudioCodec Bitrate SampleRate Channels SystemAudio Microphone OutputDevice InputDevice SystemAudioGain MicrophoneGain AudioCompressionTiming Mp4FastStart EncoderQueueFrames EncoderQueueMemoryMB " +
        "DrawingEnabled TextOverlayEnabled FpsDisplayMode RecordingDelaySeconds").Split(' ',StringSplitOptions.RemoveEmptyEntries);
    static readonly Dictionary<string,FieldInfo> Members=Fields.ToDictionary(n=>n,n=>typeof(Settings).GetField(n)!);
    static readonly JsonSerializerOptions JsonOptions=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    internal static string SuggestedName(Settings settings)
    {
        var culture=System.Globalization.CultureInfo.InvariantCulture;
        string codec=settings.Codec=="HEVC"?"H265":settings.Codec;
        string encoder=settings.EncodingMode=="Automatic"?"Windows":settings.DirectEncoder=="CPU"?"SW":settings.DirectEncoder;
        var parts=new List<string>{codec+"_"+encoder+"("+settings.Quality.ToString(culture)+")"};
        parts.Add(settings.Fps.ToString(culture)+(settings.FixedFps||settings.Container=="avi"?"fps":"vfps"));
        parts.Add("key"+settings.KeyframeInterval.ToString("0.############################",culture));
        parts.Add(settings.AudioCodec);
        parts.Add(settings.Bitrate.ToString(culture)+"k");
        parts.Add(settings.SampleRate.ToString(culture)+"Hz");
        parts.Add(settings.Channels switch{0=>"input",1=>"mono",2=>"stereo",4=>"quad",6=>"5.1",8=>"7.1",_=>"stereo"});
        return string.Join("_",parts);
    }
    internal static RecordingPreset Capture(string name,Settings settings)=>new(name,Members.ToDictionary(x=>x.Key,x=>JsonSerializer.Serialize(x.Value.GetValue(settings),x.Value.FieldType,JsonOptions)));
    internal Settings Draft(Settings current)
    {
        var copy=current.Snapshot();
        foreach(var (key,field) in Members)
        {
            if(!Values.TryGetValue(key,out string? value))
                throw new InvalidDataException(L.T("recPresets.incomplete"));
            object? parsed;
            try{parsed=JsonSerializer.Deserialize(value,field.FieldType);}catch(JsonException e){throw new InvalidDataException(L.T("recPresets.invalid"),e);}
            int minimum=key==nameof(Settings.Ffv1Coder)?-2:-1;
            if(parsed is null||parsed is string text&&text.Length>8192||parsed is int number&&(number < minimum||number>1000000))throw new InvalidDataException(L.T("recPresets.invalid"));
            field.SetValue(copy,parsed);
        }
        if(copy.RecordingTargetPolicy is not ("" or "PointerDisplay" or "ActiveWindow" or "ActiveWindowClient")||copy.CaptureTarget is not ("Rectangle" or "Display" or "Window" or "GameWindow" or "Audio" or "Webcam")||!ContainerCodecPolicy.Formats.Contains(copy.Container)||
            !new[]{"H264","HEVC","VP9","AV1","FFV1","UtVideo","MPEG4"}.Contains(copy.Codec)||copy.Fps is <1 or >240||copy.Quality is <0 or >100||
            copy.KeyframeInterval is <0 or >100000||copy.KeyframeUnit is not ("Seconds" or "Frames")||copy.EncodingMode is not ("Direct" or "Automatic")||
            copy.FpsDisplayMode is <0 or >2||copy.RecordingDelaySeconds is <0 or >15||HdrOutputOptions.Timing(copy.Hdr10PlusTiming)!=copy.Hdr10PlusTiming||
            copy.DirectEncoder is not ("CPU" or "AMD" or "NVIDIA" or "Intel" or "Vulkan")||copy.SystemAudioGain is <0 or >300||copy.MicrophoneGain is <0 or >300||
            !AudioEncodingOptions.Codecs.Contains(copy.AudioCodec)||!new[]{22050,24000,32000,44100,48000}.Contains(copy.SampleRate)||
            !AudioChannelLayout.CanSelect(copy.AudioCodec,copy.Channels,copy.Container,AudioEncodingOptions.AudioOnly(copy))||
            !AudioEncodingOptions.BitrateChoices(copy.AudioCodec).Contains(copy.Bitrate.ToString())||copy.QpMode is not ("Fixed" or "Range")||
            copy.CaptureApi is not ("DesktopDuplication" or "WindowsGraphicsCapture")||copy.Ffv1Coder is not (-2 or 0 or 1))throw new InvalidDataException(L.T("recPresets.invalid"));
        if(copy.CaptureTarget is not ("Audio" or "Webcam")&&!ContainerCodecPolicy.Supports(copy.Codec,copy.Container))throw new InvalidDataException(L.T("recPresets.invalid"));
        copy.CaptureWindowHandle=0;copy.CaptureWindowProcessId=0;
        return copy;
    }
    internal static void Copy(Settings source,Settings destination){foreach(var field in Members.Values)field.SetValue(destination,field.GetValue(source));}
    internal string Description=>string.Join(" · ",new[]{"Codec","Container","DirectEncoder","Fps"}.Where(Values.ContainsKey).Select(k=>JsonSerializer.Deserialize<JsonElement>(Values[k]).ToString()));
}

internal static class RecordingPresetFile
{
    internal static string PathFor(Settings settings)=>Path.Combine(Path.GetDirectoryName(settings.ConfigPath)!,ProfilePaths.RecordingPresetsName);
    const int MaximumBytes=8*1024*1024;
    internal static List<RecordingPreset> Read(string path,out string? original)
    {
        original=ProfileFileStorage.ReadText(path,MaximumBytes);
        var result=new List<RecordingPreset>();if(original is null)return result;
        Dictionary<string,string>? values=null;string? name=null;
        void Finish(){if(values is null)return;if(name is null)throw new InvalidDataException(L.T("recPresets.invalid"));AreaPresets.ValidateName(name,result.Select(p=>p.Name));result.Add(new(name,values));}
        using var reader=new StringReader(original);
        while(reader.ReadLine() is {} raw)
        {
            string line=raw.Trim();if(line.Length==0||line.StartsWith(';'))continue;
            if(line.StartsWith('[')&&line.EndsWith(']')){Finish();name=null;values=line.StartsWith("[Preset.",StringComparison.Ordinal)?new():null;continue;}
            if(values is null)continue;int at=line.IndexOf('=');if(at<1)throw new InvalidDataException(L.T("recPresets.invalid"));string key=line[..at].Trim(),value=line[(at+1)..].Trim();
            if(key=="Name"){try{name=JsonSerializer.Deserialize<string>(value);}catch(JsonException e){throw new InvalidDataException(L.T("recPresets.invalid"),e);}}
            else if(RecordingPreset.Fields.Contains(key)){if(!values.TryAdd(key,value))throw new InvalidDataException(L.T("recPresets.invalid"));}
        }
        Finish();return result;
    }
    internal static void Write(string path,IReadOnlyList<RecordingPreset> presets,string? original)
    {
        var text=new StringBuilder("; FreedomSnapRec recording presets - UTF-8; values use JSON literals\n[RecordingPresets]\nVersion=1\n");var names=new List<string>();
        for(int i=0;i<presets.Count;i++)
        {
            var preset=presets[i];AreaPresets.ValidateName(preset.Name,names);names.Add(preset.Name);
            text.Append("\n[Preset.").Append(i.ToString("D4")).Append("]\nName=").Append(JsonSerializer.Serialize(preset.Name,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})).Append('\n');
            foreach(string key in RecordingPreset.Fields)if(preset.Values.TryGetValue(key,out string? value)){using var _=JsonDocument.Parse(value);text.Append(key).Append('=').Append(value).Append('\n');}
        }
        ProfileFileStorage.WriteShared(path,text.ToString(),original,MaximumBytes);
    }
}
