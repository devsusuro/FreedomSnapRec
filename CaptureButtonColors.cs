namespace FreedomSnapRec;
internal sealed record CaptureButtonColors(Color RecordReadyBackground,Color RecordReadyText,Color RecordActiveBackground,Color RecordActiveText,Color RecordDisabledBackground,Color RecordDisabledText,Color ScreenshotBackground,Color ScreenshotInk,Color ScreenshotDisabledBackground,Color ScreenshotDisabledInk)
{
    // Recording defaults deliberately do not inherit the ordinary toolbar palette.
    internal static CaptureButtonColors Default=>new(Color.Firebrick,Color.White,Color.Red,Color.White,SystemColors.Control,SystemColors.GrayText,Color.FromArgb(35,100,160),Color.White,SystemColors.Control,SystemColors.GrayText);
    internal static CaptureButtonColors Read(Func<string,string?> get)
    {
        var d=Default;Color C(string key,Color fallback)=>ThemeFiles.ParseColor(get(key))??fallback;
        return new(C("RecordReadyBackground",d.RecordReadyBackground),C("RecordReadyText",d.RecordReadyText),C("RecordActiveBackground",d.RecordActiveBackground),C("RecordActiveText",d.RecordActiveText),C("RecordDisabledBackground",d.RecordDisabledBackground),C("RecordDisabledText",d.RecordDisabledText),C("ScreenshotBackground",d.ScreenshotBackground),C("ScreenshotInk",d.ScreenshotInk),C("ScreenshotDisabledBackground",d.ScreenshotDisabledBackground),C("ScreenshotDisabledInk",d.ScreenshotDisabledInk));
    }
    internal Dictionary<string,string> Entries()=>new(){["RecordReadyBackground"]=AreaBorderColors.Hex(RecordReadyBackground),["RecordReadyText"]=AreaBorderColors.Hex(RecordReadyText),["RecordActiveBackground"]=AreaBorderColors.Hex(RecordActiveBackground),["RecordActiveText"]=AreaBorderColors.Hex(RecordActiveText),["RecordDisabledBackground"]=AreaBorderColors.Hex(RecordDisabledBackground),["RecordDisabledText"]=AreaBorderColors.Hex(RecordDisabledText),["ScreenshotBackground"]=AreaBorderColors.Hex(ScreenshotBackground),["ScreenshotInk"]=AreaBorderColors.Hex(ScreenshotInk),["ScreenshotDisabledBackground"]=AreaBorderColors.Hex(ScreenshotDisabledBackground),["ScreenshotDisabledInk"]=AreaBorderColors.Hex(ScreenshotDisabledInk)};
}
