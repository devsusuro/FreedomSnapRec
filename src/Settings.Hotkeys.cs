using System.Reflection;
using System.Text;
namespace FreedomSnapRec;
public sealed partial class Settings
{
    internal static readonly string[] HotkeyOptions=[nameof(AllowOverlappingHotkeys),nameof(PassGlobalHotkeys)];
    internal static readonly string[] GlobalHotkeyFields=[nameof(StartKey),nameof(PauseKey),nameof(HideKey),nameof(ScreenshotKey),nameof(DirectXScreenshotKey),nameof(FullScreenScreenshotKey),nameof(ActiveWindowScreenshotKey),nameof(RegionScreenshotKey),nameof(RegionCropScreenshotKey),nameof(ClientScreenshotKey),nameof(SelectAreaKey),nameof(RectangleAreaKey),nameof(DisplayMenuKey),nameof(WindowMenuKey),nameof(WebcamOnlyKey),nameof(AudioM4aKey),nameof(AudioMp3Key),nameof(AudioOpusKey),nameof(AudioFlacKey),nameof(AudioWavKey),nameof(WindowClientMenuKey),nameof(GameWindowMenuKey),nameof(PointerDisplayKey),nameof(ActiveWindowTargetKey),nameof(ActiveWindowClientTargetKey),nameof(NoRecordingKey),nameof(FpsDisplayKey),nameof(SystemAudioToggleKey),nameof(MicrophoneToggleKey),nameof(WebcamToggleKey),nameof(CursorToggleKey),nameof(TextOverlayToggleKey),nameof(DrawingToggleKey),nameof(WebcamPreviewKey),nameof(MousePreviewKey),nameof(TextPreviewKey)];
    internal static readonly string[] CaptureHotkeyFields=[nameof(CaptureLockXKey),nameof(CaptureLockYKey),nameof(CaptureCopyKey)];
    internal static string[] LocalHotkeyFields=>[nameof(MenuKey),nameof(MinimizeKey),nameof(CaptionPositionKey),nameof(CompactKey),nameof(DrawingClearKey),..LocalTargetKeyFields];
    static readonly HashSet<string> hotkeyNames=new(typeof(Settings).GetFields(BindingFlags.Public|BindingFlags.Instance).Where(f=>f.FieldType==typeof(string)&&f.Name.EndsWith("Key",StringComparison.Ordinal)).Select(f=>f.Name).Concat(HotkeyOptions),StringComparer.OrdinalIgnoreCase);
    internal static bool IsHotkeySetting(string name)=>hotkeyNames.Contains(name);
    static void AppendHotkeys(StringBuilder builder,IReadOnlyDictionary<string,string> values)
    {
        builder.Append("\n[Hotkeys]\n");var written=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Group(string title,IEnumerable<string> fields)
        {
            builder.Append("; ").Append(title).Append('\n');
            foreach(string key in fields)if(values.TryGetValue(key,out string? value)&&written.Add(key))builder.Append(key).Append('=').Append(value).Append('\n');
            builder.Append('\n');
        }
        Group("단축키 동작 설정 / Hotkey behavior",HotkeyOptions);
        Group("전역 단축키 / Global hotkeys",GlobalHotkeyFields);
        Group("로컬·그리기 단축키 / Local and drawing hotkeys",LocalHotkeyFields);
        Group("영역 지정 중 단축키 / During region selection",CaptureHotkeyFields);
        var remaining=values.Keys.Where(k=>!written.Contains(k)).OrderBy(k=>k,StringComparer.OrdinalIgnoreCase).ToArray();
        if(remaining.Length>0)Group("기타 단축키 / Other hotkeys",remaining);
    }
}
