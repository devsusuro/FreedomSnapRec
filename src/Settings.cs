using System.Globalization;
using System.Text;

namespace FreedomSnapRec;

public sealed partial class Settings
{
    public string ConfigPath { get; }
    internal DrawingDocument Drawing=new();
    public bool DrawingEnabled;
    public bool AllowOverlappingHotkeys=true;
    public bool PassGlobalHotkeys;
    public string DrawingToggleKey="",LocalDrawingToggleKey="F8";
    public TextOverlayOptions TextOverlay=new();
    public static TextOverlayOptions DefaultFpsOverlay=>new(Text:"",Color:Color.Yellow.ToArgb(),Shadow:0,X:1,Y:0);
    public TextOverlayOptions FpsOverlay=DefaultFpsOverlay;
    public bool FpsShowSuffix;
    public volatile int FpsDisplayMode;
    public bool UseRecordingCountdown;
    public int RecordingDelaySeconds;
    public bool TextOverlayEnabled,TextOverlayShowPreview=true;
    public string TextPreviewKey="",TextOverlayToggleKey="",LocalTextOverlayToggleKey="F7";
    public MouseEffectOptions MouseEffects=new();
    internal const string DefaultOverlayPreviewKey="Ctrl+Tab";
    public string MousePreviewKey=DefaultOverlayPreviewKey;
    public bool MouseShowEffects=true;
    public string Language="ko-KR";
    public string MenuKey="",MinimizeKey="",CaptionPositionKey="Tab",CompactKey="Escape";
    public string ThemeFile="00_Default.ini";
    public bool ThemeTitleBar;
    public bool CustomButtonDrawing=false;
    public AreaBorderColors CaptureBorderColors=AreaBorderColors.Default;
    public bool AreaHidden;
    public Rectangle Area = new(100, 150, 600, 448);
    public Rectangle? RectangleArea;
    public string ToolsFolder=ToolPaths.DefaultFolder;
    // Consent to run tools from a network folder; see ToolsFolderTrust.
    public string ToolsFolderApproval="";
    public string H264HdrChroma="420",H265HdrChroma="420",Av1HdrChroma="420",Vp9HdrChroma="420";
    public bool SequenceOnCollisionOnly=true,UseIncreasingFileNumber;
    internal FileNumberSequence FileNumbers=new();
    public string RecordingNumberSeparator=OutputNames.DefaultSeparator,ScreenshotNumberSeparator=OutputNames.DefaultSeparator;
    public string OutputFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"Videos\");
    public string Mode = "화면+소리", Container = "mp4", Codec = "H264", AudioCodec = "AAC";
    public string WebcamDevice="",WebcamFormat="",WebcamSaveMode="Overlay",WebcamPosition="BottomRight",WebcamPreviewKey=DefaultOverlayPreviewKey;
    public bool Webcam,WebcamSeparateFolder;
    public string WebcamOutputFolder="";
    public int WebcamBlur,WebcamMosaic;
    public RectangleF WebcamBlurRegion=new(0,0,1,1),WebcamMosaicRegion=new(0,0,1,1);
    public float WebcamX=1,WebcamY=1;
    public int WebcamSize=30,WebcamHeightSize=30;
    public bool WebcamKeepAspect=true;
    public RectangleF WebcamCropRegion=new(0,0,1,1);
    public bool WebcamShowPreview=true;
    public int SystemAudioGain=100, MicrophoneGain=100;
    public bool VideoLossless;
    public int Fps = 60, Quality = 60, Bitrate = 128, SampleRate = 44100, Channels = 2;
    public decimal KeyframeInterval=2;
    public string KeyframeUnit="Seconds";
    public string QpMode="Fixed";
    public string QpOverrides="{}";
    public string FileNameProfiles="{}";
    public string RecordingPrefix=OutputNames.DefaultRecordingPrefix,ScreenshotPrefix=OutputNames.DefaultScreenshotPrefix;
    public string WebcamSuffix="_wcam";
    public string RecordingDateFormat=OutputNames.DefaultDateFormat,ScreenshotDateFormat=OutputNames.DefaultDateFormat;
    public int RecordingNumberDigits=3,ScreenshotNumberDigits=3;
    public string ScreenshotFormat="PNG";
    public string ScreenshotProcessingMode="Normal";
    const int DefaultScreenshotQueueMemoryMB=256;
    public int ScreenshotQueueMemoryMB=DefaultScreenshotQueueMemoryMB;
    public int ScreenshotQuality=90,ScreenshotSubsampling=444;
    public bool ScreenshotJpegli=true;public int ScreenshotDct=0,ScreenshotSmoothing=0;
    public string ScreenshotKey="Alt+2";
    public int AutoCropColorTolerance=12,AutoCropMinimumPercent=50;
    public bool ScreenshotSoundEnabled,ScreenshotCursor;
    public string ScreenshotSoundFile=@".\sound\shutter2.wav";
    public string RegionCropScreenshotKey="Ctrl+Shift+F";
    public string RegionScreenshotKey="Ctrl+Shift+R",ClientScreenshotKey="PrintScreen";
    public string DirectXScreenshotKey="",FullScreenScreenshotKey="";
    public string NoRecordingKey="",LocalNoRecordingKey="",AudioFlacKey="",LocalAudioFlacKey="";
    public string ActiveWindowScreenshotKey="",SelectAreaKey="";
    internal static readonly string[] LocalTargetKeyFields=["LocalSelectAreaKey","LocalRectangleAreaKey","LocalDisplayMenuKey","LocalWindowMenuKey","LocalAudioMp3Key","LocalSystemAudioToggleKey","LocalMicrophoneToggleKey","LocalWebcamToggleKey","LocalCursorToggleKey","LocalAudioM4aKey","LocalWebcamOnlyKey","LocalTextOverlayToggleKey","LocalDrawingToggleKey","LocalAudioOpusKey","LocalAudioWavKey","LocalWindowClientMenuKey","LocalFpsDisplayKey","LocalGameWindowMenuKey","LocalPointerDisplayKey","LocalActiveWindowTargetKey","LocalActiveWindowClientTargetKey","LocalNoRecordingKey","LocalAudioFlacKey"];
    public string LocalSelectAreaKey="F1",LocalRectangleAreaKey="F2",LocalDisplayMenuKey="F3",LocalWindowMenuKey="",LocalAudioMp3Key="",LocalSystemAudioToggleKey="F9",LocalMicrophoneToggleKey="F10",LocalWebcamToggleKey="F11",LocalCursorToggleKey="F12",LocalAudioM4aKey="F6",LocalWebcamOnlyKey="",LocalAudioOpusKey="",LocalAudioWavKey="",LocalWindowClientMenuKey="",LocalFpsDisplayKey="",LocalGameWindowMenuKey="F5";
    public string LocalPointerDisplayKey="",LocalActiveWindowTargetKey="",LocalActiveWindowClientTargetKey="F4";
    public string RectangleAreaKey="",DisplayMenuKey="",WindowMenuKey="",AudioMp3Key="",SystemAudioToggleKey="",MicrophoneToggleKey="",WebcamToggleKey="",CursorToggleKey="",AudioM4aKey="",WebcamOnlyKey="",AudioOpusKey="",AudioWavKey="",WindowClientMenuKey="",FpsDisplayKey="",GameWindowMenuKey="";
    public string PointerDisplayKey="",ActiveWindowTargetKey="",ActiveWindowClientTargetKey="";
    public int AreaArrowInitialDelayMs=200,AreaArrowRepeatDelayMs=10,RegionArrowInitialDelayMs=200,RegionArrowRepeatDelayMs=10;
    public string CaptureLockXKey="X",CaptureLockYKey="Y",CaptureCopyKey="C";
    public int EncoderQueueFrames, EncoderQueueMemoryMB=128;
    public int StopFreeSpaceMB=500;
    public bool ExcludeMainWindowFromCapture, IncludeAreaWindowInScreenshots;
    public int WindowMenuFontPoints=11;
    public bool ShowWindowsAutomaticEncoding;
    public bool Mp4FastStart;
    public string AudioCompressionTiming="During";
    public string EncodingMode="Direct", DirectEncoder="CPU",DirectGpuDevice="";
    public string H264SoftwareEncoder="x264";
    public int H264BitDepth=8;
    public string H264Profile="Auto";
    public string H265Profile="Auto";
    public string H265SoftwareEncoder="x265",H265Chroma="420";
    public int H265BitDepth=8;
    public int H265BFrames;
    public string HdrConversionGpu="";
    public bool H264Hdr;
    public bool H265Hdr;
    public bool H265Hlg,H265Hdr10Plus;
    public bool H264Hlg,H264Hdr10Plus,Av1Hlg,Av1Hdr10Plus,Vp9Hlg,Vp9Hdr10Plus,Ffv1Hlg,Ffv1Hdr10Plus;
    public string Hdr10PlusTiming=HdrOutputOptions.After;
    public bool Vp9Hdr;
    public bool Av1Hdr;
    public string Av1SoftwareEncoder="SVT-AV1",Av1Chroma="420";
    public int Av1BitDepth=8,Av1NvidiaBFrames;
    public string H264Chroma="420";
    public int H264BFrames;
    public int Ffv1Slices,Ffv1Coder=1,Ffv1Context;
    public bool Ffv1Crc=true,Ffv1Hdr,Ffv1PreserveScRgb;
    public string Ffv1Encoder="CPU",Ffv1HdrChroma="420",Ffv1VulkanDevice="";
    public string UtVideoPredictor="left",Vp9Deadline="realtime";
    public int UtVideoSlices,Vp9Speed=6;
    public bool Vp9RowMt=true;
    public int Ffv1GpuAsyncDepth=2,Av1AmdAsyncDepth=16;
    public string Av1AmdQuality="balanced",Av1AmdUsage="Default";
    public string H264AmdPreset="balanced",H265AmdPreset="balanced",H264NvidiaPreset="p4",H265NvidiaPreset="p4",Av1NvidiaPreset="p4",H264IntelPreset="medium",H265IntelPreset="medium",Av1IntelPreset="medium";
    public int Vp9TileColumns=-1,Vp9TileRows=-1,Vp9Lookahead;
    public string SvtAv1Tuning="",Rav1eTuning="",AomTuning="";
    public string X264Preset="veryfast",X265Preset="veryfast",KvazaarPreset="Default",SvtAv1Preset="Default",Rav1eSpeed="10",AomCpuUsed="8";
    public int SettingsWindowHeight=830;
    public int WindowWidth=635, WindowHeight=838;
    public Point? WindowLocation;
    public bool CompactWindow;
    public bool StartMinimized,MinimizeToTray;
    public bool AlwaysOnTop;
    public bool SystemAudio = true, Microphone, Cursor = false, Hardware = true, FixedFps;
    public bool FixedFpsBeforeAvi;
    public string CaptureApi = "DesktopDuplication";
    public string CaptureDisplay = "";
    public string RecordingTargetPolicy="";
    public string CaptureTarget="Rectangle",CaptureWindowTitle="",CaptureWindowProcess="";
    public bool CaptureWindowClientOnly;
    public bool GameWindowAutoDetect;
    public long CaptureWindowHandle;
    public int CaptureWindowProcessId;
    public string OutputDevice = "", InputDevice = "";
    public string StartKey = "Alt+1", PauseKey = "", HideKey = "Ctrl+Alt+Shift+X";
    public Dictionary<string, Rectangle> Presets = new();
    public List<Size> SizePresets=ResolutionPresets.Defaults();
    public Settings(string path) { ConfigPath = ProfilePaths.MainConfigPath(path); Load();LoadSeparateAreas();CaptureBorderColors=ThemeFiles.Read(ThemeFile).AreaColors; }
    internal event Action? Saved;
    internal Settings Snapshot(){var clone=(Settings)MemberwiseClone();clone.Saved=null;return clone;}
    void Load()
    {
        if (!File.Exists(ConfigPath)) return;
        string section = "";
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in File.ReadLines(ConfigPath))
        {
            string line = raw.Trim();
            if (line.StartsWith(';') || line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1].Trim(); continue; }
            int at = line.IndexOf('='); if (at < 1) continue;
            var key = line[..at].Trim(); var value = line[(at+1)..].Trim();
            if(IsHotkeySetting(key)){if(section.Equals("Hotkeys",StringComparison.OrdinalIgnoreCase))values[key]=value;}
            else if(section.Equals("Recorder",StringComparison.OrdinalIgnoreCase))values[key]=value;
        }
        string Get(string k, string fallback) => values.GetValueOrDefault(k, fallback);
        try{ToolsFolder=ToolPaths.Store(Get("ToolsFolder",ToolPaths.DefaultFolder),AppContext.BaseDirectory);}catch(Exception e)when(e is ArgumentException or NotSupportedException or IOException){ToolsFolder=ToolPaths.DefaultFolder;}
        ToolsFolderApproval=Get("ToolsFolderApproval","");
        LoadAdjustments(values);
        AutoCropColorTolerance=Num("AutoCropColorTolerance",12,0,100);AutoCropMinimumPercent=Num("AutoCropMinimumPercent",50,10,100);
        ThemeFile=ThemeFiles.SafeName(Get("ThemeFile","00_Default.ini"));CustomButtonDrawing=Flag("CustomButtonDrawing",false);ThemeTitleBar=Flag("ThemeTitleBar",false);
        SequenceOnCollisionOnly=Flag("SequenceOnCollisionOnly",true);
        UseIncreasingFileNumber=!SequenceOnCollisionOnly&&Flag("UseIncreasingFileNumber",false);
        FileNumbers.Load(Get("NextFileNumber","1"));
        string NamePart(string key,string fallback)
        {
            string value=Get(key,fallback);
            if(value.StartsWith('"'))
            {
                try{value=System.Text.Json.JsonSerializer.Deserialize<string>(value)??fallback;}
                catch(System.Text.Json.JsonException){value=fallback;}
            }
            return OutputNames.ValidPrefix(value)?value:fallback;
        }
        RecordingNumberSeparator=NamePart("RecordingNumberSeparator",OutputNames.DefaultSeparator);ScreenshotNumberSeparator=NamePart("ScreenshotNumberSeparator",OutputNames.DefaultSeparator);
        MinimizeToTray=Flag("MinimizeToTray",false);
        MenuKey=Get("MenuKey",MenuKey);
        MinimizeKey=Get("MinimizeKey",MinimizeKey);CaptionPositionKey=Get("CaptionPositionKey",CaptionPositionKey);
        if(!values.ContainsKey("CompactKey")&&values.Any(entry=>IsHotkeySetting(entry.Key)&&
            (entry.Value.Equals("Escape",StringComparison.OrdinalIgnoreCase)||entry.Value.Equals("Esc",StringComparison.OrdinalIgnoreCase))))CompactKey="";
        CompactKey=Get("CompactKey",CompactKey);Language=Get("Language","ko-KR");if(Language is not ("ko-KR" or "en-US"))Language="ko-KR";
        int Num(string k, int fallback, int min, int max) => int.TryParse(Get(k,""), out int n) ? Math.Clamp(n,min,max) : fallback;
        bool Flag(string k, bool fallback) => bool.TryParse(Get(k,""),out bool b) ? b : fallback;
        AllowOverlappingHotkeys=Flag("AllowOverlappingHotkeys",true);PassGlobalHotkeys=Flag("PassGlobalHotkeys",false);DrawingToggleKey=Get("DrawingToggleKey","");DrawingEnabled=Flag("DrawingEnabled",false);Drawing.SetEnabled(DrawingEnabled);
        string fpsStyle=Get("FpsOverlay","");
        FpsOverlay=string.IsNullOrEmpty(fpsStyle)?DefaultFpsOverlay:TextOverlayOptions.Parse(fpsStyle);
        UseRecordingCountdown=Flag("UseRecordingCountdown",false);
        RecordingDelaySeconds=Num("RecordingDelaySeconds",0,0,15);FpsDisplayMode=Num("FpsDisplayMode",0,0,2);FpsShowSuffix=Flag("FpsShowSuffix",false);
        TextOverlay=TextOverlayOptions.Parse(Get("TextOverlay",""));TextOverlayEnabled=Flag("TextOverlayEnabled",false);TextOverlayShowPreview=Flag("TextOverlayShowPreview",true);TextOverlayToggleKey=Get("TextOverlayToggleKey","");
        MouseEffects=MouseEffectOptions.Parse(Get("MouseEffects",""));MousePreviewKey=Get("MousePreviewKey",DefaultOverlayPreviewKey);MouseShowEffects=Flag("MouseShowEffects",true);
        Webcam=Flag("Webcam",false);WebcamSeparateFolder=Flag("WebcamSeparateFolder",false);WebcamOutputFolder=Get("WebcamOutputFolder","");
        WebcamBlur=Num("WebcamBlur",0,0,30);WebcamMosaic=Num("WebcamMosaic",0,0,60);
        WebcamBlurRegion=WebcamEffects.ParseRegion(Get("WebcamBlurRegion",""));WebcamMosaicRegion=WebcamEffects.ParseRegion(Get("WebcamMosaicRegion",""));
        WebcamX=float.TryParse(Get("WebcamX","1"),NumberStyles.Float,CultureInfo.InvariantCulture,out var wx)&&float.IsFinite(wx)?Math.Clamp(wx,0,1):1;
        WebcamY=float.TryParse(Get("WebcamY","1"),NumberStyles.Float,CultureInfo.InvariantCulture,out var wy)&&float.IsFinite(wy)?Math.Clamp(wy,0,1):1;
        WebcamDevice=Get("WebcamDevice","");WebcamFormat=Get("WebcamFormat","");
        WebcamSaveMode=Get("WebcamSaveMode","Overlay");if(WebcamSaveMode is not ("Overlay" or "Separate"))WebcamSaveMode="Overlay";
        WebcamPosition=Get("WebcamPosition","BottomRight");if(WebcamPosition is not ("TopLeft" or "TopRight" or "BottomLeft" or "BottomRight" or "Full" or "Custom"))WebcamPosition="BottomRight";
        WebcamSize=Num("WebcamSize",30,5,150);WebcamHeightSize=Num("WebcamHeightSize",30,5,150);WebcamKeepAspect=Flag("WebcamKeepAspect",true);if(WebcamKeepAspect)WebcamHeightSize=WebcamSize;WebcamCropRegion=WebcamEffects.ParseRegion(Get("WebcamCropRegion",""));WebcamShowPreview=Flag("WebcamShowPreview",true);WebcamPreviewKey=Get("WebcamPreviewKey",DefaultOverlayPreviewKey);
        AreaHidden=Flag("AreaHidden",false);
        Area = ParseArea(Get("Area","")) ?? Area;
        RectangleArea=ParseArea(Get("RectangleArea",""));
        OutputFolder = Get("OutputFolder",OutputFolder); Mode=Get("Mode",Mode); Container=Get("Container",Container);
        Codec=Get("Codec",Codec); AudioCodec=Get("AudioCodec",AudioCodec);if(!AudioEncodingOptions.Codecs.Contains(AudioCodec))AudioCodec="AAC";
        H264HdrChroma=HdrChromaOptions.Normalize(Get("H264HdrChroma","420"));H265HdrChroma=HdrChromaOptions.Normalize(Get("H265HdrChroma","420"));Av1HdrChroma=HdrChromaOptions.Normalize(Get("Av1HdrChroma","420"));Vp9HdrChroma=HdrChromaOptions.Normalize(Get("Vp9HdrChroma","420"));
        Fps=Num("Fps",60,1,240); Quality=Num("Quality",Quality,0,100);VideoLossless=Flag("VideoLossless",false); Bitrate=Num("Bitrate",128,32,320);
        KeyframeInterval=decimal.TryParse(Get("KeyframeInterval","2"),NumberStyles.Number,CultureInfo.InvariantCulture,out var interval)?Math.Clamp(interval,0,100000):2;
        KeyframeUnit=Get("KeyframeUnit","Seconds")=="Frames"?"Frames":"Seconds";
        if(KeyframeUnit=="Frames")KeyframeInterval=decimal.Truncate(KeyframeInterval);
        EncoderQueueFrames=Num("EncoderQueueFrames",0,0,64);
        if(!EncoderQueuePlan.SupportsFrameCount(EncoderQueueFrames))EncoderQueueFrames=0;
        EncoderQueueMemoryMB=Num("EncoderQueueMemoryMB",128,EncoderQueuePlan.MinimumMemoryMB,EncoderQueuePlan.MaximumMemoryMB);
        ExcludeMainWindowFromCapture=Flag("ExcludeMainWindowFromCapture",false);
        IncludeAreaWindowInScreenshots=Flag("IncludeAreaWindowInScreenshots",false);
        WindowMenuFontPoints=Num("WindowMenuFontPoints",11,6,48);
        StopFreeSpaceMB=Num("StopFreeSpaceMB",500,1,1048576);
        Mp4FastStart=Flag("Mp4FastStart",false);
        AudioCompressionTiming=Get("AudioCompressionTiming","During")=="After"?"After":"During";
        QpMode=Get("QpMode","Fixed")=="Range"?"Range":"Fixed";
        QpOverrides=Get("QpOverrides","{}");
        WebcamSuffix=NamePart("WebcamSuffix","_wcam");
        FileNameProfiles=CaptureFileNames.Write(CaptureFileNames.Read(Get("FileNameProfiles","{}")));
        RecordingPrefix=NamePart("RecordingPrefix",OutputNames.DefaultRecordingPrefix);
        ScreenshotPrefix=NamePart("ScreenshotPrefix",OutputNames.DefaultScreenshotPrefix);
        RecordingDateFormat=Get("RecordingDateFormat",OutputNames.DefaultDateFormat);if(!OutputNames.DateFormats.Contains(RecordingDateFormat))RecordingDateFormat=OutputNames.DefaultDateFormat;
        ScreenshotDateFormat=Get("ScreenshotDateFormat",OutputNames.DefaultDateFormat);if(!OutputNames.DateFormats.Contains(ScreenshotDateFormat))ScreenshotDateFormat=OutputNames.DefaultDateFormat;
        RecordingNumberDigits=Num("RecordingNumberDigits",3,3,6);ScreenshotNumberDigits=Num("ScreenshotNumberDigits",3,3,6);
        ScreenshotJpegli=Flag("ScreenshotJpegli",true);ScreenshotDct=Num("ScreenshotDct",0,0,2);ScreenshotSmoothing=Num("ScreenshotSmoothing",0,0,100);
        ScreenshotFormat=Get("ScreenshotFormat","PNG")=="JPG"?"JPG":"PNG";ScreenshotQuality=Num("ScreenshotQuality",90,1,100);ScreenshotSubsampling=Get("ScreenshotSubsampling","444") switch{"420"=>420,"422"=>422,_=>444};ScreenshotKey=Get("ScreenshotKey",ScreenshotKey);
        ScreenshotProcessingMode=Get("ScreenshotProcessingMode","Normal")=="Speed"?"Speed":"Normal";
        ScreenshotQueueMemoryMB=Num("ScreenshotQueueMemoryMB",DefaultScreenshotQueueMemoryMB,16,4096);
        ScreenshotCursor=Flag("ScreenshotCursor",false);ScreenshotSoundEnabled=Flag("ScreenshotSoundEnabled",false);ScreenshotSoundFile=Get("ScreenshotSoundFile",ScreenshotSoundFile);
        RegionScreenshotKey=Get("RegionScreenshotKey",RegionScreenshotKey);ClientScreenshotKey=Get("ClientScreenshotKey",ClientScreenshotKey);
        RegionCropScreenshotKey=Get("RegionCropScreenshotKey",RegionCropScreenshotKey);
        FullScreenScreenshotKey=Get("FullScreenScreenshotKey",FullScreenScreenshotKey);DirectXScreenshotKey=Get("DirectXScreenshotKey",DirectXScreenshotKey);ActiveWindowScreenshotKey=Get("ActiveWindowScreenshotKey",ActiveWindowScreenshotKey);SelectAreaKey=Get("SelectAreaKey",SelectAreaKey);
        RectangleAreaKey=Get("RectangleAreaKey",RectangleAreaKey); DisplayMenuKey=Get("DisplayMenuKey",DisplayMenuKey); WindowMenuKey=Get("WindowMenuKey",WindowMenuKey); AudioMp3Key=Get("AudioMp3Key",AudioMp3Key); SystemAudioToggleKey=Get("SystemAudioToggleKey",SystemAudioToggleKey); MicrophoneToggleKey=Get("MicrophoneToggleKey",MicrophoneToggleKey); WebcamToggleKey=Get("WebcamToggleKey",WebcamToggleKey); CursorToggleKey=Get("CursorToggleKey",CursorToggleKey); AudioM4aKey=Get("AudioM4aKey",AudioM4aKey);WebcamOnlyKey=Get("WebcamOnlyKey",WebcamOnlyKey);AudioOpusKey=Get("AudioOpusKey",AudioOpusKey);AudioWavKey=Get("AudioWavKey",AudioWavKey);AudioFlacKey=Get("AudioFlacKey",AudioFlacKey);WindowClientMenuKey=Get("WindowClientMenuKey","");FpsDisplayKey=Get("FpsDisplayKey","");GameWindowMenuKey=Get("GameWindowMenuKey","");PointerDisplayKey=Get("PointerDisplayKey","");ActiveWindowTargetKey=Get("ActiveWindowTargetKey","");NoRecordingKey=Get("NoRecordingKey","");ActiveWindowClientTargetKey=Get("ActiveWindowClientTargetKey","");
        AreaArrowInitialDelayMs=Num("AreaArrowInitialDelayMs",200,1,5000);AreaArrowRepeatDelayMs=Num("AreaArrowRepeatDelayMs",10,1,1000);
        RegionArrowInitialDelayMs=Num("RegionArrowInitialDelayMs",200,1,5000);RegionArrowRepeatDelayMs=Num("RegionArrowRepeatDelayMs",10,1,1000);
        CaptureLockXKey=Get("CaptureLockXKey",CaptureLockXKey);CaptureLockYKey=Get("CaptureLockYKey",CaptureLockYKey);CaptureCopyKey=Get("CaptureCopyKey",CaptureCopyKey);
        Ffv1GpuAsyncDepth=Num("Ffv1GpuAsyncDepth",2,1,16);Av1AmdAsyncDepth=Num("Av1AmdAsyncDepth",16,1,42);Av1AmdQuality=Av1AmdOptions.Quality(Get("Av1AmdQuality","balanced"));Av1AmdUsage=Av1AmdOptions.Usage(Get("Av1AmdUsage","Default"));
        Vp9TileColumns=Num("Vp9TileColumns",-1,-1,6);Vp9TileRows=Num("Vp9TileRows",-1,-1,2);Vp9Lookahead=Num("Vp9Lookahead",0,0,25);
        foreach(string field in Av1Tuning.Fields)typeof(Settings).GetField(field)!.SetValue(this,Get(field,""));
        UtVideoPredictor=UtVideoOptions.Predictor(Get("UtVideoPredictor","left"));UtVideoSlices=UtVideoOptions.Slices(Num("UtVideoSlices",0,0,256));Vp9Deadline=Vp9Options.Deadline(Get("Vp9Deadline","realtime"));Vp9Speed=Vp9Options.Speed(Num("Vp9Speed",6,0,8));Vp9Hdr=Flag("Vp9Hdr",false);HdrConversionGpu=Get("HdrConversionGpu","");Vp9RowMt=!bool.TryParse(Get("Vp9RowMt","True"),out bool rowMt)||rowMt;
        Ffv1Encoder=Ffv1VulkanOptions.NormalizeEncoder(Get("Ffv1Encoder","CPU"));Ffv1VulkanDevice=Get("Ffv1VulkanDevice","");Ffv1Hdr=Flag("Ffv1Hdr",false);Ffv1PreserveScRgb=Flag("Ffv1PreserveScRgb",false);Ffv1HdrChroma=HdrFfv1Options.Chroma(Get("Ffv1HdrChroma","420"));
        Ffv1Slices=Ffv1AdvancedOptions.Slices(int.TryParse(Get("Ffv1Slices","0"),out int fs)?fs:0);Ffv1Coder=Ffv1AdvancedOptions.Coder(int.TryParse(Get("Ffv1Coder","1"),out int fc)?fc:1);Ffv1Context=Ffv1AdvancedOptions.Context(int.TryParse(Get("Ffv1Context","0"),out int fx)?fx:0);Ffv1Crc=!bool.TryParse(Get("Ffv1Crc","True"),out bool crc)||crc;
        foreach(string field in EncodingSpeed.Fields)EncodingSpeed.Set(this,field,Get(field,EncodingSpeed.Default(field)));
        ShowWindowsAutomaticEncoding=Flag("ShowWindowsAutomaticEncoding",false);
        EncodingMode=ShowWindowsAutomaticEncoding&&Get("EncodingMode","Direct")=="Automatic"?"Automatic":"Direct";DirectEncoder=Get("DirectEncoder","CPU");DirectGpuDevice=Get("DirectGpuDevice","");H264SoftwareEncoder=H264SoftwareOptions.Normalize(Get("H264SoftwareEncoder","x264"));H264BitDepth=Get("H264BitDepth","8")=="10"?10:8;H264Profile=H264AdvancedOptions.Normalize(Get("H264Profile","Auto"));H264Chroma=H264AdvancedOptions.NormalizeChroma(Get("H264Chroma","420"));Av1SoftwareEncoder=Av1SoftwareOptions.Normalize(Get("Av1SoftwareEncoder","SVT-AV1"));Av1Chroma=Av1AdvancedOptions.NormalizeChroma(Get("Av1Chroma","420"));Av1BitDepth=Get("Av1BitDepth","8")=="10"?10:8;Av1Hdr=Flag("Av1Hdr",false);Av1NvidiaBFrames=Num("Av1NvidiaBFrames",0,0,3);H265SoftwareEncoder=H265SoftwareOptions.Normalize(Get("H265SoftwareEncoder","x265"));H265Chroma=H265AdvancedOptions.NormalizeChroma(Get("H265Chroma","420"));H265BitDepth=Get("H265BitDepth","8")=="10"?10:8;H265Hdr=Get("H265Hdr","False").Equals("True",StringComparison.OrdinalIgnoreCase);H265BFrames=int.TryParse(Get("H265BFrames","0"),out int hbf)?FreedomSnapRec.H265BFrames.Normalize(hbf):0;H265Profile=H265AdvancedOptions.Normalize(Get("H265Profile","Auto"));H264BFrames=int.TryParse(Get("H264BFrames","0"),out int bf)?FreedomSnapRec.H264BFrames.Normalize(bf):0;
        H264Hdr=Flag("H264Hdr",false);
        H264Hlg=Flag("H264Hlg",false);H264Hdr10Plus=Flag("H264Hdr10Plus",false);Av1Hlg=Flag("Av1Hlg",false);Av1Hdr10Plus=Flag("Av1Hdr10Plus",false);Vp9Hlg=Flag("Vp9Hlg",false);Vp9Hdr10Plus=Flag("Vp9Hdr10Plus",false);Ffv1Hlg=Flag("Ffv1Hlg",false);Ffv1Hdr10Plus=Flag("Ffv1Hdr10Plus",false);
        H265Hlg=Flag("H265Hlg",false);H265Hdr10Plus=Flag("H265Hdr10Plus",false);
        Hdr10PlusTiming=HdrOutputOptions.Timing(Get("Hdr10PlusTiming",HdrOutputOptions.After));
        SettingsWindowHeight=Num("SettingsWindowHeight",SettingsWindowHeight,420,4096);
        WindowWidth=Num("WindowWidth",635,635,4096);WindowHeight=Num("WindowHeight",WindowHeight,420,4096);CompactWindow=Flag("CompactWindow",false);StartMinimized=Flag("StartMinimized",false);AlwaysOnTop=Flag("AlwaysOnTop",false);
        if(int.TryParse(Get("WindowX",""),out int windowX)&&int.TryParse(Get("WindowY",""),out int windowY)&&Math.Abs((long)windowX)<=1000000&&Math.Abs((long)windowY)<=1000000)WindowLocation=new Point(windowX,windowY);
        SystemAudioGain=Num("SystemAudioGain",100,0,300);MicrophoneGain=Num("MicrophoneGain",100,0,300);
        SampleRate=Num("SampleRate",44100,22050,48000);
        Channels=int.TryParse(Get("Channels","2"),out int channelChoice)&&AudioChannelLayout.IsChoice(channelChoice)?channelChoice:2;
        SystemAudio=Flag("SystemAudio",true); Microphone=Flag("Microphone",false); Cursor=Flag("Cursor",false);
        Hardware=Flag("Hardware",true); FixedFps=Flag("FixedFps",false);FixedFpsBeforeAvi=Flag("FixedFpsBeforeAvi",false);
        CaptureApi=Get("CaptureApi",CaptureApi);
        CaptureDisplay=Get("CaptureDisplay","");
        RecordingTargetPolicy=Get("RecordingTargetPolicy","");if(RecordingTargetPolicy is not ("" or "PointerDisplay" or "ActiveWindow" or "ActiveWindowClient"))RecordingTargetPolicy="";
        CaptureTarget=Get("CaptureTarget","Rectangle");
        if(CaptureTarget=="NoRecording")RecordingTargetPolicy="";
        if(CaptureTarget is not ("NoRecording" or "Rectangle" or "Display" or "Window" or "GameWindow" or "Audio" or "Webcam"))CaptureTarget="Rectangle";
        GameWindowAutoDetect=Flag("GameWindowAutoDetect",false);CaptureWindowClientOnly=Flag("CaptureWindowClientOnly",false);CaptureWindowTitle=Get("CaptureWindowTitle","");CaptureWindowProcess=Get("CaptureWindowProcess","");
        OutputDevice=Get("OutputDevice",""); InputDevice=Get("InputDevice","");
        StartKey=Get("StartKey",StartKey); PauseKey=Get("PauseKey",PauseKey); HideKey=Get("HideKey",HideKey);
        foreach(string field in LocalTargetKeyFields)
        {
            var info=typeof(Settings).GetField(field)!;string fallback=(string)info.GetValue(this)!;
            info.SetValue(this,Get(field,fallback));
        }
    }
    internal void ResetToDefaults()
    {
        var defaults=new Settings(Path.Combine(Path.GetDirectoryName(ConfigPath)!,Guid.NewGuid().ToString("N")+".defaults.ini"));
        foreach(var field in typeof(Settings).GetFields(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Instance))if(field.Name is not (nameof(Presets) or nameof(SizePresets)))field.SetValue(this,field.GetValue(defaults));
        FileNumbers.Next=defaults.FileNumbers.Next;
        Drawing.Clear();Drawing.SetEnabled(false);
    }
    public static Rectangle? ParseArea(string text)
    {
        var parts=text.Split(','); if(parts.Length!=4) return null;
        var n=new int[4]; for(int i=0;i<4;i++) if(!int.TryParse(parts[i],out n[i])) return null;
        if(n[2]<16 || n[3]<16 || n[2]>16384 || n[3]>16384) return null;
        return new Rectangle(n[0],n[1],n[2],n[3]);
    }
    public static string RectText(Rectangle r) => $"{r.X},{r.Y},{r.Width},{r.Height}";
    public void Save()
    {
        var b=new StringBuilder("; FreedomSnapRec - physical pixels, independent profile\n[Recorder]\n");
        var hotkeyValues=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Put(string k,object v){if(IsHotkeySetting(k))hotkeyValues[k]=v.ToString()??"";else b.Append(k).Append('=').Append(v).Append('\n');}
        AutoCropMinimumPercent=Math.Clamp(AutoCropMinimumPercent,10,100);ThemeFile=ThemeFiles.SafeName(ThemeFile);Put("ThemeFile",ThemeFile);Put("CustomButtonDrawing",CustomButtonDrawing);Put("ThemeTitleBar",ThemeTitleBar);
        SaveAdjustments(Put);Put("AutoCropColorTolerance",AutoCropColorTolerance);Put("AutoCropMinimumPercent",AutoCropMinimumPercent);
        Put("AllowOverlappingHotkeys",AllowOverlappingHotkeys);Put("PassGlobalHotkeys",PassGlobalHotkeys);Put("DrawingToggleKey",DrawingToggleKey);Put("DrawingEnabled",DrawingEnabled);
        Put("FpsOverlay",System.Text.Json.JsonSerializer.Serialize(FpsOverlay));Put("FpsDisplayMode",FpsDisplayMode);Put("UseRecordingCountdown",UseRecordingCountdown);Put("RecordingDelaySeconds",RecordingDelaySeconds);Put("FpsShowSuffix",FpsShowSuffix);
        Put("TextOverlay",System.Text.Json.JsonSerializer.Serialize(TextOverlay));Put("TextOverlayEnabled",TextOverlayEnabled);Put("TextOverlayShowPreview",TextOverlayShowPreview);Put("TextOverlayToggleKey",TextOverlayToggleKey);
        Put("MouseEffects",System.Text.Json.JsonSerializer.Serialize(MouseEffects));Put("MousePreviewKey",MousePreviewKey);Put("MouseShowEffects",MouseShowEffects);
        Put("ToolsFolder",ToolPaths.Store(ToolsFolder,AppContext.BaseDirectory));if(ToolsFolderApproval.Length>0)Put("ToolsFolderApproval",ToolsFolderApproval);Put("SequenceOnCollisionOnly",SequenceOnCollisionOnly);Put("UseIncreasingFileNumber",UseIncreasingFileNumber);Put("NextFileNumber",FileNumbers.NextText);
        Put("RecordingNumberSeparator",System.Text.Json.JsonSerializer.Serialize(RecordingNumberSeparator));Put("ScreenshotNumberSeparator",System.Text.Json.JsonSerializer.Serialize(ScreenshotNumberSeparator));
        Put("MenuKey",MenuKey);Put("MinimizeKey",MinimizeKey);Put("CaptionPositionKey",CaptionPositionKey);Put("CompactKey",CompactKey);Put("Language",Language);Put("StartMinimized",StartMinimized);Put("MinimizeToTray",MinimizeToTray);Put("AlwaysOnTop",AlwaysOnTop);
        Put("AreaHidden",AreaHidden);Put("Area",RectText(Area)); if(RectangleArea is Rectangle rectangle)Put("RectangleArea",RectText(rectangle)); Put("OutputFolder",OutputFolder); Put("Mode",Mode); Put("Container",Container);
        Put("H264HdrChroma",H264HdrChroma);Put("H265HdrChroma",H265HdrChroma);Put("Av1HdrChroma",Av1HdrChroma);Put("Vp9HdrChroma",Vp9HdrChroma);
        Put("Codec",Codec); Put("AudioCodec",AudioCodec); Put("Fps",Fps); Put("Quality",Quality);Put("VideoLossless",VideoLossless);
        Put("KeyframeInterval",KeyframeInterval.ToString(CultureInfo.InvariantCulture));
        Put("KeyframeUnit",KeyframeUnit);
        Put("EncoderQueueFrames",EncoderQueueFrames);Put("EncoderQueueMemoryMB",EncoderQueueMemoryMB);
        Put("WindowMenuFontPoints",WindowMenuFontPoints);Put("ExcludeMainWindowFromCapture",ExcludeMainWindowFromCapture);Put("IncludeAreaWindowInScreenshots",IncludeAreaWindowInScreenshots);Put("StopFreeSpaceMB",StopFreeSpaceMB);Put("Mp4FastStart",Mp4FastStart);Put("AudioCompressionTiming",AudioCompressionTiming);Put("QpMode",QpMode);Put("QpOverrides",QpOverrides);
        // Loading trims each value, so quote names that begin or end with spaces.
        // Valid names contain no quotes, backslashes or control characters to escape.
        static string Quoted(string value)=>value==value.Trim()?value:'"'+value+'"';
        Put("WebcamSuffix",Quoted(WebcamSuffix));
        Put("FileNameProfiles",FileNameProfiles);Put("RecordingPrefix",Quoted(RecordingPrefix));Put("ScreenshotPrefix",Quoted(ScreenshotPrefix));Put("RecordingDateFormat",RecordingDateFormat);Put("ScreenshotDateFormat",ScreenshotDateFormat);Put("RecordingNumberDigits",RecordingNumberDigits);Put("ScreenshotNumberDigits",ScreenshotNumberDigits);
        Put("ScreenshotCursor",ScreenshotCursor);Put("ScreenshotSoundEnabled",ScreenshotSoundEnabled);Put("ScreenshotSoundFile",ScreenshotSoundFile);
        Put("ScreenshotProcessingMode",ScreenshotProcessingMode);Put("ScreenshotQueueMemoryMB",ScreenshotQueueMemoryMB);Put("ScreenshotJpegli",ScreenshotJpegli);Put("ScreenshotDct",ScreenshotDct);Put("ScreenshotSmoothing",ScreenshotSmoothing);Put("ScreenshotFormat",ScreenshotFormat);Put("ScreenshotQuality",ScreenshotQuality);Put("ScreenshotSubsampling",ScreenshotSubsampling);Put("ScreenshotKey",ScreenshotKey);
        foreach(string key in LocalTargetKeyFields)Put(key,(string)typeof(Settings).GetField(key)!.GetValue(this)!);
        Put("FullScreenScreenshotKey",FullScreenScreenshotKey);Put("DirectXScreenshotKey",DirectXScreenshotKey);Put("ActiveWindowScreenshotKey",ActiveWindowScreenshotKey);Put("SelectAreaKey",SelectAreaKey);
        Put("RectangleAreaKey",RectangleAreaKey); Put("DisplayMenuKey",DisplayMenuKey); Put("WindowMenuKey",WindowMenuKey); Put("AudioMp3Key",AudioMp3Key); Put("SystemAudioToggleKey",SystemAudioToggleKey); Put("MicrophoneToggleKey",MicrophoneToggleKey); Put("WebcamToggleKey",WebcamToggleKey); Put("CursorToggleKey",CursorToggleKey); Put("AudioM4aKey",AudioM4aKey);Put("WebcamOnlyKey",WebcamOnlyKey);Put("AudioOpusKey",AudioOpusKey);Put("AudioWavKey",AudioWavKey);Put("AudioFlacKey",AudioFlacKey);Put("WindowClientMenuKey",WindowClientMenuKey);Put("FpsDisplayKey",FpsDisplayKey);Put("GameWindowMenuKey",GameWindowMenuKey);Put("PointerDisplayKey",PointerDisplayKey);Put("ActiveWindowTargetKey",ActiveWindowTargetKey);Put("NoRecordingKey",NoRecordingKey);Put("ActiveWindowClientTargetKey",ActiveWindowClientTargetKey);
        Put("AreaArrowInitialDelayMs",AreaArrowInitialDelayMs);Put("AreaArrowRepeatDelayMs",AreaArrowRepeatDelayMs);Put("RegionArrowInitialDelayMs",RegionArrowInitialDelayMs);Put("RegionArrowRepeatDelayMs",RegionArrowRepeatDelayMs);
        Put("RegionScreenshotKey",RegionScreenshotKey);Put("RegionCropScreenshotKey",RegionCropScreenshotKey);Put("ClientScreenshotKey",ClientScreenshotKey);Put("CaptureLockXKey",CaptureLockXKey);Put("CaptureLockYKey",CaptureLockYKey);Put("CaptureCopyKey",CaptureCopyKey);
        Put("Ffv1GpuAsyncDepth",Ffv1VulkanOptions.Depth(Ffv1GpuAsyncDepth));Put("Av1AmdAsyncDepth",Av1AmdOptions.Depth(Av1AmdAsyncDepth));Put("Av1AmdQuality",Av1AmdOptions.Quality(Av1AmdQuality));Put("Av1AmdUsage",Av1AmdOptions.Usage(Av1AmdUsage));
        Put("Vp9TileColumns",Math.Clamp(Vp9TileColumns,-1,6));Put("Vp9TileRows",Math.Clamp(Vp9TileRows,-1,2));Put("Vp9Lookahead",Math.Clamp(Vp9Lookahead,0,25));
        foreach(string field in Av1Tuning.Fields)Put(field,(string)typeof(Settings).GetField(field)!.GetValue(this)!);
        Put("UtVideoPredictor",UtVideoOptions.Predictor(UtVideoPredictor));Put("UtVideoSlices",UtVideoOptions.Slices(UtVideoSlices));Put("Vp9Deadline",Vp9Options.Deadline(Vp9Deadline));Put("Vp9Speed",Vp9Options.Speed(Vp9Speed));Put("Vp9RowMt",Vp9RowMt);Put("Vp9Hdr",Vp9Hdr);Put("HdrConversionGpu",HdrConversionGpu);
        Put("Ffv1Encoder",Ffv1VulkanOptions.NormalizeEncoder(Ffv1Encoder));Put("Ffv1VulkanDevice",Ffv1VulkanDevice);Put("Ffv1Hdr",Ffv1Hdr);Put("Ffv1PreserveScRgb",Ffv1PreserveScRgb);Put("Ffv1HdrChroma",HdrFfv1Options.Chroma(Ffv1HdrChroma));
        Put("Ffv1Slices",Ffv1AdvancedOptions.Slices(Ffv1Slices));Put("Ffv1Coder",Ffv1AdvancedOptions.Coder(Ffv1Coder));Put("Ffv1Context",Ffv1AdvancedOptions.Context(Ffv1Context));Put("Ffv1Crc",Ffv1Crc);
        foreach(string field in EncodingSpeed.Fields)Put(field,EncodingSpeed.Get(this,field));
        Put("EncodingMode",EncodingMode);Put("ShowWindowsAutomaticEncoding",ShowWindowsAutomaticEncoding);Put("DirectEncoder",DirectEncoder);Put("DirectGpuDevice",DirectGpuDevice);Put("H264SoftwareEncoder",H264SoftwareEncoder);Put("H264BitDepth",H264BitDepth==10?10:8);Put("H264Profile",H264AdvancedOptions.Normalize(H264Profile));Put("Av1SoftwareEncoder",Av1SoftwareOptions.Normalize(Av1SoftwareEncoder));Put("Av1Chroma",Av1AdvancedOptions.NormalizeChroma(Av1Chroma));Put("Av1BitDepth",Av1BitDepth==10?10:8);Put("Av1Hdr",Av1Hdr);Put("Av1NvidiaBFrames",Math.Clamp(Av1NvidiaBFrames,0,3));Put("H265SoftwareEncoder",H265SoftwareOptions.Normalize(H265SoftwareEncoder));Put("H265Chroma",H265AdvancedOptions.NormalizeChroma(H265Chroma));Put("H265BitDepth",H265BitDepth==10?10:8);Put("H265BFrames",FreedomSnapRec.H265BFrames.Normalize(H265BFrames));Put("H265Hdr",H265Hdr);Put("H265Profile",H265AdvancedOptions.Normalize(H265Profile));Put("H264Chroma",H264AdvancedOptions.NormalizeChroma(H264Chroma));Put("H264BFrames",FreedomSnapRec.H264BFrames.Normalize(H264BFrames));
        Put("H264Hdr",H264Hdr);
        Put("H264Hlg",H264Hlg);Put("H264Hdr10Plus",H264Hdr10Plus);Put("Av1Hlg",Av1Hlg);Put("Av1Hdr10Plus",Av1Hdr10Plus);Put("Vp9Hlg",Vp9Hlg);Put("Vp9Hdr10Plus",Vp9Hdr10Plus);Put("Ffv1Hlg",Ffv1Hlg);Put("Ffv1Hdr10Plus",Ffv1Hdr10Plus);
        Put("H265Hlg",H265Hlg);Put("H265Hdr10Plus",H265Hdr10Plus);
        Put("Hdr10PlusTiming",HdrOutputOptions.Timing(Hdr10PlusTiming));
        Put("SettingsWindowHeight",SettingsWindowHeight);Put("WindowWidth",WindowWidth);Put("WindowHeight",WindowHeight);Put("CompactWindow",CompactWindow);
        if(WindowLocation is Point location){Put("WindowX",location.X);Put("WindowY",location.Y);}
        Put("Webcam",Webcam);Put("WebcamSeparateFolder",WebcamSeparateFolder);Put("WebcamOutputFolder",WebcamOutputFolder);
        Put("WebcamBlur",WebcamBlur);Put("WebcamMosaic",WebcamMosaic);Put("WebcamBlurRegion",WebcamEffects.Store(WebcamBlurRegion));Put("WebcamMosaicRegion",WebcamEffects.Store(WebcamMosaicRegion));Put("WebcamX",WebcamX.ToString(CultureInfo.InvariantCulture));Put("WebcamY",WebcamY.ToString(CultureInfo.InvariantCulture));
        Put("WebcamDevice",WebcamDevice);Put("WebcamFormat",WebcamFormat);Put("WebcamSaveMode",WebcamSaveMode);Put("WebcamPosition",WebcamPosition);Put("WebcamSize",WebcamSize);Put("WebcamHeightSize",WebcamHeightSize);Put("WebcamKeepAspect",WebcamKeepAspect);Put("WebcamCropRegion",WebcamEffects.Store(WebcamCropRegion));Put("WebcamShowPreview",WebcamShowPreview);Put("WebcamPreviewKey",WebcamPreviewKey);
        Put("SystemAudioGain",SystemAudioGain);Put("MicrophoneGain",MicrophoneGain);
        Put("Bitrate",Bitrate); Put("SampleRate",SampleRate); Put("Channels",Channels);
        Put("SystemAudio",SystemAudio); Put("Microphone",Microphone); Put("Cursor",Cursor); Put("Hardware",Hardware); Put("FixedFps",FixedFps);Put("FixedFpsBeforeAvi",Container=="avi"?FixedFpsBeforeAvi:FixedFps);
        Put("CaptureApi",CaptureApi);
        Put("CaptureDisplay",CaptureDisplay);
        Put("RecordingTargetPolicy",RecordingTargetPolicy);Put("GameWindowAutoDetect",GameWindowAutoDetect);Put("CaptureTarget",CaptureTarget);Put("CaptureWindowClientOnly",CaptureWindowClientOnly);Put("CaptureWindowTitle",CaptureWindowTitle);Put("CaptureWindowProcess",CaptureWindowProcess);
        Put("OutputDevice",OutputDevice); Put("InputDevice",InputDevice);
        Put("StartKey",StartKey); Put("PauseKey",PauseKey); Put("HideKey",HideKey);
        AppendHotkeys(b,hotkeyValues);
        // Saved areas and resolution presets belong only to the independent area file.
        SaveSeparateAreas();
        ProfileFileStorage.WriteText(ConfigPath,b.ToString());
        Saved?.Invoke();
    }
}
