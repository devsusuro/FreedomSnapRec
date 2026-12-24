using System.Reflection;
using System.Text;
using System.Text.Json;
namespace FreedomSnapRec;

// Deliberate allow-list: profiles never replace shortcuts, paths, areas or appearance.
internal sealed record RecordingPreset(string Name,Dictionary<string,string> Values)
{
    internal string? DamagedSection { get; init; }
    internal static readonly string[] Fields=("CaptureTarget RecordingTargetPolicy GameWindowAutoDetect CaptureDisplay CaptureWindowTitle CaptureWindowProcess CaptureWindowClientOnly Mode Container Codec EncodingMode DirectEncoder DirectGpuDevice Hardware " +
        "H264HdrChroma H265HdrChroma Av1HdrChroma Vp9HdrChroma H264SoftwareEncoder H264Profile H264Chroma H264BitDepth H264BFrames H264Hdr X264Preset H265SoftwareEncoder H265Profile H265Chroma H265BitDepth H265BFrames H265Hdr H265Hlg H265Hdr10Plus H264Hlg H264Hdr10Plus Av1Hlg Av1Hdr10Plus Vp9Hlg Vp9Hdr10Plus Ffv1Hlg Ffv1Hdr10Plus Hdr10PlusTiming HdrConversionGpu X265Preset KvazaarPreset " +
        "Av1SoftwareEncoder Av1Chroma Av1BitDepth Av1Hdr Av1NvidiaBFrames SvtAv1Preset Rav1eSpeed AomCpuUsed SvtAv1Tuning Rav1eTuning AomTuning " +
        "Av1AmdQuality Av1AmdUsage Av1AmdAsyncDepth H264AmdPreset H265AmdPreset H264NvidiaPreset H265NvidiaPreset Av1NvidiaPreset H264IntelPreset H265IntelPreset Av1IntelPreset " +
        "Ffv1Encoder Ffv1VulkanDevice Ffv1Hdr Ffv1PreserveScRgb Ffv1HdrChroma Ffv1Slices Ffv1Coder Ffv1Context Ffv1Crc Ffv1GpuAsyncDepth UtVideoPredictor UtVideoSlices Vp9Hdr Vp9Deadline Vp9Speed Vp9RowMt Vp9TileColumns Vp9TileRows Vp9Lookahead " +
        "CaptureApi Quality VideoLossless QpMode QpOverrides Fps FixedFps FixedFpsBeforeAvi KeyframeInterval KeyframeUnit Cursor Webcam WebcamDevice WebcamFormat WebcamSaveMode " +
        "AudioCodec Bitrate SampleRate Channels SystemAudio Microphone OutputDevice InputDevice SystemAudioGain MicrophoneGain AudioCompressionTiming Mp4FastStart EncoderQueueFrames EncoderQueueMemoryMB " +
        "DrawingEnabled TextOverlayEnabled FpsDisplayMode RecordingDelaySeconds").Split(' ',StringSplitOptions.RemoveEmptyEntries);
    static readonly Dictionary<string,FieldInfo> Members=Fields.ToDictionary(n=>n,n=>typeof(Settings).GetField(n)!);
    internal static string? FieldKey(ReadOnlySpan<char> name)
        =>Members.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name,out var key,out _)?key:null;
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
        if(DamagedSection is not null)throw new InvalidDataException(L.T("recPresets.invalid"));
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
        if(copy.RecordingTargetPolicy is not ("" or "PointerDisplay" or "ActiveWindow" or "ActiveWindowClient")||(copy.CaptureTarget=="NoRecording"&&copy.RecordingTargetPolicy.Length>0)||copy.CaptureTarget is not ("NoRecording" or "Rectangle" or "Display" or "Window" or "GameWindow" or "Audio" or "Webcam")||!ContainerCodecPolicy.Formats.Contains(copy.Container)||
            !new[]{"H264","HEVC","VP9","AV1","FFV1","UtVideo","MPEG4"}.Contains(copy.Codec)||copy.Fps is <1 or >240||copy.Quality is <0 or >100||
            copy.KeyframeInterval is <0 or >100000||copy.KeyframeUnit is not ("Seconds" or "Frames")||copy.EncodingMode is not ("Direct" or "Automatic")||
            copy.FpsDisplayMode is <0 or >2||copy.RecordingDelaySeconds is <0 or >15||HdrOutputOptions.Timing(copy.Hdr10PlusTiming)!=copy.Hdr10PlusTiming||
            copy.DirectEncoder is not ("CPU" or "AMD" or "NVIDIA" or "Intel" or "Vulkan")||copy.SystemAudioGain is <0 or >300||copy.MicrophoneGain is <0 or >300||
            !AudioEncodingOptions.Codecs.Contains(copy.AudioCodec)||!new[]{22050,24000,32000,44100,48000}.Contains(copy.SampleRate)||
            !AudioChannelLayout.CanSelect(copy.AudioCodec,copy.Channels,copy.Container,AudioEncodingOptions.AudioOnly(copy))||
            !AudioEncodingOptions.BitrateChoices(copy.AudioCodec).Contains(copy.Bitrate.ToString())||copy.QpMode is not ("Fixed" or "Range")||
            copy.CaptureApi is not ("DesktopDuplication" or "WindowsGraphicsCapture")||copy.Ffv1Coder is not (-2 or 0 or 1))throw new InvalidDataException(L.T("recPresets.invalid"));
        if(!EncoderQueuePlan.SupportsFrameCount(copy.EncoderQueueFrames)||
            copy.EncoderQueueMemoryMB is <EncoderQueuePlan.MinimumMemoryMB or >EncoderQueuePlan.MaximumMemoryMB||
            copy.AudioCompressionTiming is not ("During" or "After")||copy.WebcamSaveMode is not ("Overlay" or "Separate"))
            throw new InvalidDataException(L.T("recPresets.invalid"));
        if(copy.CaptureTarget is not ("Audio" or "Webcam")&&!ContainerCodecPolicy.Supports(copy.Codec,copy.Container))throw new InvalidDataException(L.T("recPresets.invalid"));
        if(copy.Mode!="화면만"||copy.CaptureTarget=="Audio"||copy.SystemAudio||copy.Microphone)
        {
            try{AudioEncodingOptions.Validate(copy);}
            catch(InvalidOperationException error){throw new InvalidDataException(error.Message,error);}
        }
        copy.CaptureWindowHandle=0;copy.CaptureWindowProcessId=0;
        return copy;
    }
    internal static void Copy(Settings source,Settings destination){foreach(var field in Members.Values)field.SetValue(destination,field.GetValue(source));}
    internal string Describe(Settings current)
    {
        var draft=Draft(current);
        return string.Join(" · ",draft.Codec,draft.Container,draft.DirectEncoder,
            draft.Fps.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}

internal static class RecordingPresetFile
{
    internal static string PathFor(Settings settings)=>Path.Combine(Path.GetDirectoryName(settings.ConfigPath)!,ProfilePaths.RecordingPresetsName);
    const int MaximumBytes=8*1024*1024;
    const string DamagedMarker="; FreedomSnapRec preserved damaged preset";
    internal static List<RecordingPreset> Read(string path,out string? original)
    {
        original=ProfileFileStorage.ReadText(path,MaximumBytes);
        var result=new List<RecordingPreset>();
        if(original is not string text)return result;
        var names=new HashSet<string>(StringComparer.Ordinal);
        int sectionStart=-1,offset=0;
        Dictionary<string,string> values=new();
        string? name=null;
        bool invalid=false,readName=false,preserved=false;
        void Finish(int end)
        {
            if(sectionStart<0)return;
            if(!invalid&&name is not null)
            {
                try{AreaPresets.ValidateName(name,Array.Empty<string>());invalid=!names.Add(name);}
                catch(ArgumentException){invalid=true;}
                if(!invalid)
                {
                    result.Add(new(name,values));
                    return;
                }
            }
            result.Add(new(L.T("recPresets.damagedSection",result.Count+1),new())
                {DamagedSection=text[sectionStart..end]});
        }
        using var reader=new StringReader(text);
        while(reader.ReadLine() is {} raw)
        {
            int start=offset;
            offset+=raw.Length;
            if(offset<text.Length&&text[offset]=='\r')offset++;
            if(offset<text.Length&&text[offset]=='\n')offset++;
            var line=raw.AsSpan().Trim();
            if(line.SequenceEqual(DamagedMarker))
            {
                Finish(start);
                sectionStart=-1;
                preserved=true;
                continue;
            }
            bool isPreset=line.StartsWith("[Preset.",StringComparison.Ordinal);
            if(isPreset||(line.Length>=2&&line[0]=='['&&line[^1]==']'))
            {
                Finish(start);
                sectionStart=isPreset?start:-1;
                name=null;
                values=new();
                invalid=preserved||line[^1]!=']';
                preserved=false;
                readName=false;
                continue;
            }
            if(sectionStart<0||invalid||line.IsEmpty||line[0]==';')continue;
            int at=line.IndexOf('=');
            if(at<1){invalid=true;continue;}
            var key=line[..at].Trim();
            var value=line[(at+1)..].Trim();
            if(key.SequenceEqual("Name"))
            {
                if(readName){invalid=true;continue;}
                readName=true;
                try{name=JsonSerializer.Deserialize<string>(value.ToString());}
                catch(JsonException){invalid=true;}
            }
            else if(RecordingPreset.FieldKey(key) is string field)
            {
                if(values.Count==17)values.EnsureCapacity(RecordingPreset.Fields.Length);
                if(!values.TryAdd(field,value.ToString()))invalid=true;
            }
        }
        Finish(text.Length);
        return result;
    }
    internal static void Write(string path,IReadOnlyList<RecordingPreset> presets,string? original)
    {
        var text=new StringBuilder("; FreedomSnapRec recording presets - UTF-8; values use JSON literals\n[RecordingPresets]\nVersion=1\n");var names=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<presets.Count;i++)
        {
            var preset=presets[i];
            if(preset.DamagedSection is string damaged)
            {
                if(text[^1]!='\r'&&text[^1]!='\n')text.Append('\n');
                text.Append(DamagedMarker).Append('\n').Append(damaged);
                continue;
            }
            AreaPresets.ValidateName(preset.Name,Array.Empty<string>());
            if(!names.Add(preset.Name))throw new ArgumentException(L.T("presets.duplicate"));
            text.Append("\n[Preset.").Append(i.ToString("D4")).Append("]\nName=").Append(JsonSerializer.Serialize(preset.Name,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})).Append('\n');
            foreach(string key in RecordingPreset.Fields)
                if(preset.Values.TryGetValue(key,out string? value))
                {
                    // Keep an existing invalid literal editable and removable.
                    if(value is null||value.AsSpan().ContainsAny('\r','\n'))throw new InvalidDataException(L.T("recPresets.invalid"));
                    text.Append(key).Append('=').Append(value).Append('\n');
                }
        }
        ProfileFileStorage.WriteShared(path,text.ToString(),original,MaximumBytes);
    }
}
