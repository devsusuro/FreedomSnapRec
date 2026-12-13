using System.Runtime.CompilerServices;
namespace FreedomSnapRec;
internal sealed record ComboBoxColors(Color Background,Color Text,Color DisabledBackground,Color DisabledText,Color ListBackground,Color ListText,Color SelectionBackground,Color SelectionText)
{
    internal static ComboBoxColors Default=>new(SystemColors.Window,SystemColors.WindowText,Color.FromArgb(128,128,128),Color.FromArgb(32,32,32),SystemColors.Window,SystemColors.WindowText,SystemColors.Highlight,SystemColors.HighlightText);
    internal static ComboBoxColors Read(Func<string,string?> get)
    {
        var d=Default;Color C(string key,Color fallback)=>ThemeFiles.ParseColor(get(key))??fallback;
        return new(C("Background",d.Background),C("Text",d.Text),C("DisabledBackground",d.DisabledBackground),C("DisabledText",d.DisabledText),C("ListBackground",d.ListBackground),C("ListText",d.ListText),C("SelectionBackground",d.SelectionBackground),C("SelectionText",d.SelectionText));
    }
    internal Dictionary<string,string> Entries()=>new(){["Background"]=AreaBorderColors.Hex(Background),["Text"]=AreaBorderColors.Hex(Text),["DisabledBackground"]=AreaBorderColors.Hex(DisabledBackground),["DisabledText"]=AreaBorderColors.Hex(DisabledText),["ListBackground"]=AreaBorderColors.Hex(ListBackground),["ListText"]=AreaBorderColors.Hex(ListText),["SelectionBackground"]=AreaBorderColors.Hex(SelectionBackground),["SelectionText"]=AreaBorderColors.Hex(SelectionText)};
}
internal static class ComboBoxTheme
{
    sealed class Palette {internal ComboBoxColors Colors=ComboBoxColors.Default;}
    static readonly ConditionalWeakTable<Control,Palette> roots=new();
    static ComboBoxColors current=ComboBoxColors.Default;
    internal static void SetRoot(Control root,ComboBoxColors colors)=>roots.GetOrCreateValue(root).Colors=colors;
    internal static void SetCurrent(ComboBoxColors colors)
    {
        current=colors;
        foreach(Form form in Application.OpenForms)foreach(var combo in NumericInputBehavior.Descendants(form).OfType<AppComboBox>())combo.RefreshThemeColors();
    }
    internal static ComboBoxColors Colors(Control control)
    {
        for(Control? c=control;c is not null;c=c.Parent)if(roots.TryGetValue(c,out var palette))return palette.Colors;
        for(var owner=control.FindForm()?.Owner;owner is not null;owner=owner.Owner)if(roots.TryGetValue(owner,out var palette))return palette.Colors;
        return current;
    }
}
