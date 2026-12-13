namespace FreedomSnapRec;
internal sealed record ThemeControlColors(Color TabBackground,Color TabText,Color SelectedTabBackground,Color SelectedTabText,Color PageBackground,Color UnassignedHotkeyText,Color InputBackground,Color InputText,Color DisabledInputBackground,Color DisabledInputText,Color HelpBackground)
{
    internal static ThemeControlColors Read(Func<string,string?> get,Color? background=null,Color? text=null)
    {
        Color C(string key,Color fallback)=>ThemeFiles.ParseColor(get(key))??fallback;
        Color bg=background??SystemColors.Control,ink=text??SystemColors.ControlText;
        Color input=C("InputBackground",SystemColors.Window), foreground=C("InputText",SystemColors.WindowText);
        Color muted=Color.FromArgb((input.R*2+foreground.R*3)/5,(input.G*2+foreground.G*3)/5,(input.B*2+foreground.B*3)/5);
        return new(C("TabBackground",bg),C("TabText",ink),C("SelectedTabBackground",SystemColors.Window),C("SelectedTabText",SystemColors.WindowText),C("PageBackground",bg),C("UnassignedHotkeyText",muted),input,foreground,C("DisabledInputBackground",SystemColors.Control),C("DisabledInputText",SystemColors.GrayText),C("HelpBackground",SystemColors.Control));
    }
    internal Dictionary<string,string> Entries()=>new(){["TabBackground"]=AreaBorderColors.Hex(TabBackground),["TabText"]=AreaBorderColors.Hex(TabText),["SelectedTabBackground"]=AreaBorderColors.Hex(SelectedTabBackground),["SelectedTabText"]=AreaBorderColors.Hex(SelectedTabText),["PageBackground"]=AreaBorderColors.Hex(PageBackground),["UnassignedHotkeyText"]=AreaBorderColors.Hex(UnassignedHotkeyText),["InputBackground"]=AreaBorderColors.Hex(InputBackground),["InputText"]=AreaBorderColors.Hex(InputText),["DisabledInputBackground"]=AreaBorderColors.Hex(DisabledInputBackground),["DisabledInputText"]=AreaBorderColors.Hex(DisabledInputText),["HelpBackground"]=AreaBorderColors.Hex(HelpBackground)};
}
internal sealed record ToolbarColors(Color OffBackground,Color OffText,Color OnBackground,Color OnText,Color DisabledBackground,Color DisabledText)
{
    internal bool UseOriginal{get;init;}
    internal static ToolbarColors Read(Func<string,string?> get)
    {
        Color C(string key,Color fallback)=>ThemeFiles.ParseColor(get(key))??fallback;
        return new(C("OffBackground",SystemColors.Control),C("OffText",SystemColors.ControlText),C("OnBackground",Color.FromArgb(215,235,255)),C("OnText",Color.FromArgb(25,75,120)),C("DisabledBackground",SystemColors.Control),C("DisabledText",SystemColors.GrayText)){UseOriginal=string.Equals(get("UseOriginalColors"),"true",StringComparison.OrdinalIgnoreCase)};
    }
    internal Dictionary<string,string> Entries()=>new(){["OffBackground"]=AreaBorderColors.Hex(OffBackground),["OffText"]=AreaBorderColors.Hex(OffText),["OnBackground"]=AreaBorderColors.Hex(OnBackground),["OnText"]=AreaBorderColors.Hex(OnText),["DisabledBackground"]=AreaBorderColors.Hex(DisabledBackground),["DisabledText"]=AreaBorderColors.Hex(DisabledText)};
}
