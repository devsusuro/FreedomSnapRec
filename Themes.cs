using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
namespace FreedomSnapRec;

internal sealed record AppTheme(string FileName,string Name,Color? Background,Color? Text)
{
    internal string KoreanName{get;init;}="";
    internal string EnglishName{get;init;}="";
    internal TrialButtonColors StartMinimizedButton{get;init;}=TrialButtonColors.Default;
    internal ComboBoxColors ComboColors{get;init;}=ComboBoxColors.Default;
    internal ThemeControlColors ControlColors{get;init;}=ThemeControlColors.Read(_=>null);
    internal ToolbarColors TopButtons{get;init;}=ToolbarColors.Read(_=>null);
    internal CaptureButtonColors CaptureButtons{get;init;}=CaptureButtonColors.Default;
    internal Color SeparatorColor{get;init;}=SystemColors.ControlDark;
    internal TitleBarColors? CaptionColors{get;init;}
    internal TitleBarColors TitleBar=>CaptionColors??new(Background??SystemColors.Control,Text??SystemColors.ControlText);
    internal AreaBorderColors AreaColors{get;init;}=AreaBorderColors.Default;
    public override string ToString()=>Name;
    internal static AppTheme Default=>new("00_Default.ini",L.T("theme.default"),null,null){TopButtons=ToolbarColors.Read(_=>null) with{UseOriginal=true}};
}
internal static partial class ThemeFiles
{
    internal static string DirectoryPath=>Path.Combine(AppContext.BaseDirectory,"Themes");
    internal static string SafeName(string name)=>!string.IsNullOrWhiteSpace(name)&&name==Path.GetFileName(name)&&!name.Contains('/')&&!name.Contains('\\')&&name.EndsWith(".ini",StringComparison.OrdinalIgnoreCase)&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0?name:"00_Default.ini";
    internal static Color? ParseColor(string? value)
    {
        if(value is {Length:7}&&value[0]=='#'&&int.TryParse(value.AsSpan(1),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out int rgb))return Color.FromArgb((rgb>>16)&255,(rgb>>8)&255,rgb&255);
        return null;
    }
    internal static AppTheme Read(string name,string? directory=null)
    {
        name=SafeName(name);var fallback=name.Equals("00_Default.ini",StringComparison.OrdinalIgnoreCase)?AppTheme.Default:new AppTheme(name,Path.GetFileNameWithoutExtension(name),null,null);
        try
        {
            if(IsBuiltin(name)&&!File.Exists(Path.Combine(directory??DirectoryPath,name)))EnsureBuiltins(directory);
            string section="";var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(string raw in File.ReadLines(Path.Combine(directory??DirectoryPath,name)))
            {
                string line=raw.Trim();if(line.Length==0||line.StartsWith(';')||line.StartsWith('#'))continue;
                if(line.StartsWith('[')&&line.EndsWith(']')){section=line[1..^1];continue;}int at=line.IndexOf('=');if(at>0)values[section+"."+line[..at].Trim()]=line[(at+1)..].Trim();
            }
            if(values.GetValueOrDefault("Theme.Version","1")!="1")return fallback;
            string title=values.GetValueOrDefault(L.Language=="en-US"?"Theme.NameEnglish":"Theme.Name",fallback.Name);
            return fallback with{CaptionColors=new TitleBarColors(ParseColor(values.GetValueOrDefault("TitleBar.Background"))??ParseColor(values.GetValueOrDefault("Colors.Background"))??SystemColors.Control,ParseColor(values.GetValueOrDefault("TitleBar.Text"))??ParseColor(values.GetValueOrDefault("Colors.Text"))??SystemColors.ControlText),KoreanName=values.GetValueOrDefault("Theme.Name",Path.GetFileNameWithoutExtension(name)),EnglishName=values.GetValueOrDefault("Theme.NameEnglish",Path.GetFileNameWithoutExtension(name)),SeparatorColor=ParseColor(values.GetValueOrDefault("Colors.Separator"))??ParseColor(values.GetValueOrDefault("Colors.Text"))??SystemColors.ControlDark,Name=title,Background=ParseColor(values.GetValueOrDefault("Colors.Background")),Text=ParseColor(values.GetValueOrDefault("Colors.Text")),AreaColors=AreaBorderColors.Load((key,def)=>values.GetValueOrDefault("Colors."+key,def)),StartMinimizedButton=TrialButtonColors.Read(key=>values.GetValueOrDefault("StartMinimizedButton."+key)),ComboColors=ComboBoxColors.Read(key=>values.GetValueOrDefault("ComboBox."+key)),ControlColors=ThemeControlColors.Read(key=>values.GetValueOrDefault("Controls."+key),ParseColor(values.GetValueOrDefault("Colors.Background")),ParseColor(values.GetValueOrDefault("Colors.Text"))),CaptureButtons=CaptureButtonColors.Read(key=>values.GetValueOrDefault("CaptureButtons."+key)),TopButtons=ToolbarColors.Read(key=>values.GetValueOrDefault("Toolbar."+key,key=="UseOriginalColors"&&name.Equals("00_Default.ini",StringComparison.OrdinalIgnoreCase)?"true":""))};
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException){return fallback;}
    }
    internal static IReadOnlyList<AppTheme> List(string? directory=null)
    {
        var result=new List<AppTheme>{Read("00_Default.ini",directory)};
        try{EnsureBuiltins(directory);foreach(string path in Directory.EnumerateFiles(directory??DirectoryPath,"*.ini").OrderBy(x=>x,StringComparer.OrdinalIgnoreCase)){string name=Path.GetFileName(path);if(!name.Equals("00_Default.ini",StringComparison.OrdinalIgnoreCase))result.Add(Read(name,directory));}}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        return result;
    }
    internal static Action SaveAreaColors(string name,AreaBorderColors colors,string? directory=null)
    {
        string folder=directory??DirectoryPath,path=Path.Combine(folder,SafeName(name));Directory.CreateDirectory(folder);if(IsBuiltin(SafeName(name))&&!File.Exists(path))EnsureBuiltins(directory);byte[]? original=File.Exists(path)?File.ReadAllBytes(path):null;
        string text=original is null?"[Colors]\n":File.ReadAllText(path);string newline=text.Contains("\r\n")?"\r\n":"\n";var lines=text.ReplaceLineEndings("\n").Split('\n').ToList();
        int start=lines.FindIndex(l=>l.Trim().Equals("[Colors]",StringComparison.OrdinalIgnoreCase));
        if(start<0){lines.Add("");lines.Add("[Colors]");start=lines.Count-1;}
        int end=start+1;while(end<lines.Count&&!(lines[end].Trim().StartsWith('[')&&lines[end].Trim().EndsWith(']')))end++;
        var entries=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);colors.Save((key,value)=>entries[key]=value.ToString()!);
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=start+1;i<end;i++){int at=lines[i].IndexOf('=');if(at>0&&entries.TryGetValue(lines[i][..at].Trim(),out var value)){string key=lines[i][..at].Trim();lines[i]=key+"="+value;seen.Add(key);}}
        foreach(var (key,value) in entries)if(!seen.Contains(key))lines.Insert(end++,key+"="+value);
        void Write(byte[] bytes){string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(temporary,bytes);File.Move(temporary,path,true);}finally{if(File.Exists(temporary))File.Delete(temporary);}}
        Write(new System.Text.UTF8Encoding(true).GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(string.Join(newline,lines))).ToArray());
        return ()=>{if(original is null)File.Delete(path);else Write(original);};
    }
}
internal sealed class ThemeStyler
{
    sealed record Original(Color Background,Color Text,Color EffectiveBackground,Color EffectiveText,bool Surface,bool Label,bool Native,bool NormalText,bool NormalBack,bool? VisualStyleBackground);
    readonly ConditionalWeakTable<Control,Original> originals=new();readonly Control root;
    AppTheme current=AppTheme.Default;
    internal ThemeStyler(Control root){this.root=root;}
    internal void ApplySettingsDefaults(){AppButtonDrawing.SetDrawingMode(root,false);Apply(ThemeFiles.Read("00_Default.ini"));}
    internal void Apply(AppTheme theme)
    {
        ThemeControlStyling.SetRoot(root,theme);AppButtonDrawing.SetRoot(root,theme.StartMinimizedButton);ComboBoxTheme.SetRoot(root,theme.ComboColors);Capture(root);current=theme;root.SuspendLayout();try{Visit(root);}finally{root.ResumeLayout(true);}root.Invalidate(true);if(root is Form form)WindowTitleTheme.Apply(form,theme);
    }
    void Capture(Control c)
    {
        if(!originals.TryGetValue(c,out _))
        {
            bool surface=c is Form or Panel or GroupBox or TabPage;
            bool label=c is Label or CheckBox{Appearance:Appearance.Normal} or RadioButton{Appearance:Appearance.Normal};
            bool native=!label&&c is ButtonBase or TextBoxBase or ComboBox or NumericUpDown or TabControl or TrackBar;
            bool ownBack=(surface||label||native)&&TypeDescriptor.GetProperties(c)["BackColor"]?.ShouldSerializeValue(c)==true;
            bool ownText=(label||native)&&TypeDescriptor.GetProperties(c)["ForeColor"]?.ShouldSerializeValue(c)==true;
            Color effectiveBackground=c.BackColor,effectiveText=c.ForeColor;
            if(native&&!ownBack&&current.Background is Color inherited&&effectiveBackground==inherited)effectiveBackground=c is TextBoxBase or NumericUpDown?SystemColors.Window:SystemColors.Control;
            var original=new Original(ownBack?c.BackColor:Color.Empty,ownText?c.ForeColor:Color.Empty,effectiveBackground,effectiveText,surface,label,native,!ownText||c.ForeColor.ToArgb()==SystemColors.ControlText.ToArgb()||c.ForeColor.ToArgb()==Color.Black.ToArgb(),!ownBack||c.BackColor==Color.Transparent||c.BackColor.ToArgb()==SystemColors.Control.ToArgb(),c is ButtonBase button?button.UseVisualStyleBackColor:null);
            originals.Add(c,original);
            c.ControlAdded+=(_,e)=>{if(e.Control is not null){Capture(e.Control);Visit(e.Control);}};
        }
        foreach(Control child in c.Controls)Capture(child);
    }
    void Visit(Control c)
    {
        // RGB editors own this live color; never restore an old baseline or theme face.
        if(c is ColorSwatchButton or ThemeCaptionStrip)return;
        if(c is ThemeSectionLine){c.BackColor=current.SeparatorColor;return;}
        var original=originals.GetValue(c,_=>throw new InvalidOperationException("Theme baseline missing"));
        if(original.Surface)c.BackColor=ThemeControlStyling.InTab(c)?current.ControlColors.PageBackground:current.Background??original.Background;
        else if(original.Label&&original.NormalBack)c.BackColor=current.Background is null?original.Background:Color.Transparent;
        if(original.Label&&original.NormalText)c.ForeColor=current.Text??original.Text;
        // Freeze the original native colors so they do not inherit a dark panel
        // while retaining black text; native control theming is outside this scope.
        if(original.Native){c.BackColor=current.Background is null?original.Background:original.EffectiveBackground;c.ForeColor=current.Text is null?original.Text:original.EffectiveText;}
        // Setting BackColor turns off themed button backgrounds. Restore this
        // flag after every color assignment so checked toggle fills stay native.
        if(c is ButtonBase button&&original.VisualStyleBackground is bool themed)button.UseVisualStyleBackColor=themed;
        if(c is AppComboBox combo)combo.RefreshThemeColors();
        ThemeControlStyling.Apply(c);
        AppButtonDrawing.Attach(c);
        if(c is TrialStartMinimizedButton trial)trial.Colors=current.StartMinimizedButton;
        foreach(Control child in c.Controls)Visit(child);
    }
}
