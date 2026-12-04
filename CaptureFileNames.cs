using System.Text.Json;
namespace FreedomSnapRec;

internal enum CaptureNameKind{DirectXRecording,Region,RegionCrop,FullScreen,DirectXScreenshot,ActiveWindowFrame,ActiveWindowClient}
internal sealed record CaptureNameRule(string Prefix,string DateFormat=OutputNames.DefaultDateFormat,int Digits=3,bool UseBase=true,string Separator=OutputNames.DefaultSeparator)
{
    internal void Validate(){if(Prefix is null||DateFormat is null||Separator is null||!OutputNames.ValidPrefix(Separator))throw new ArgumentException(L.T("names.invalid"));OutputNames.Validate(Prefix,DateFormat,Digits);}
}
internal static class CaptureFileNames
{
    internal static CaptureNameRule Default(CaptureNameKind kind)=>new(kind switch{CaptureNameKind.DirectXRecording or CaptureNameKind.DirectXScreenshot=>"dx",CaptureNameKind.Region=>"reg",CaptureNameKind.RegionCrop=>"rcut",CaptureNameKind.FullScreen=>"ful",CaptureNameKind.ActiveWindowFrame=>"act",_=>"acti"});
    internal static Dictionary<CaptureNameKind,CaptureNameRule> Read(string json)
    {
        var result=Enum.GetValues<CaptureNameKind>().ToDictionary(k=>k,Default);
        try{var data=JsonSerializer.Deserialize<Dictionary<string,CaptureNameRule>>(json);if(data is not null)foreach(var pair in data){if(!Enum.TryParse<CaptureNameKind>(pair.Key,out var kind)||!result.ContainsKey(kind)||pair.Value is null)continue;try{pair.Value.Validate();result[kind]=pair.Value;}catch(ArgumentException){}}}catch(JsonException){}
        return result;
    }
    internal static string Write(IReadOnlyDictionary<CaptureNameKind,CaptureNameRule> rules)
    {
        foreach(var rule in rules.Values)rule.Validate();return JsonSerializer.Serialize(rules.ToDictionary(p=>p.Key.ToString(),p=>p.Value));
    }
    internal static CaptureNameRule BaseRecording(Settings s)=>new(s.RecordingPrefix,s.RecordingDateFormat,s.RecordingNumberDigits,Separator:s.RecordingNumberSeparator);
    internal static CaptureNameRule BaseScreenshot(Settings s)=>new(s.ScreenshotPrefix,s.ScreenshotDateFormat,s.ScreenshotNumberDigits,Separator:s.ScreenshotNumberSeparator);
    internal static CaptureNameRule Effective(Settings s,CaptureNameKind kind)
    {
        var rule=Read(s.FileNameProfiles)[kind];return !rule.UseBase?rule:kind==CaptureNameKind.DirectXRecording?BaseRecording(s):BaseScreenshot(s);
    }
    internal static CaptureNameRule Recording(Settings s)=>s.CaptureTarget=="GameWindow"&&s.Mode!="소리만"?Effective(s,CaptureNameKind.DirectXRecording):BaseRecording(s);
    internal static OutputName ReserveRecording(Settings s,string extension,string? folder=null,string suffix="")
    {
        var rule=Recording(s);
        return OutputNames.Reserve(folder??s.OutputFolder,rule.Prefix,rule.DateFormat,rule.Digits,extension,onlyOnCollision:s.SequenceOnCollisionOnly,
            suffix:suffix,separator:rule.Separator,sequence:s.UseIncreasingFileNumber?s.FileNumbers:null);
    }
    internal static ScreenshotRequest Apply(ScreenshotRequest request,Settings s,CaptureNameKind kind)=>ApplyNames(JpegOptions.Apply(request,s),s,kind);
    internal static ScreenshotRequest ApplyNames(ScreenshotRequest request,Settings s,CaptureNameKind? kind)
    {
        var rule=kind.HasValue?Effective(s,kind.Value):BaseScreenshot(s);
        return request with{Prefix=rule.Prefix,DateFormat=rule.DateFormat,NumberDigits=rule.Digits,SequenceOnCollisionOnly=s.SequenceOnCollisionOnly,
            NumberSeparator=rule.Separator,NumberSequence=s.UseIncreasingFileNumber?s.FileNumbers:null};
    }
}
