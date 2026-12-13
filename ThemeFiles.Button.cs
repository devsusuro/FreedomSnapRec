namespace FreedomSnapRec;
internal static partial class ThemeFiles
{
    static string UpdateThemeSection(string text,string section,IReadOnlyDictionary<string,string> entries)
    {
        string newline=text.Contains("\r\n")?"\r\n":"\n";var lines=text.ReplaceLineEndings("\n").Split('\n').ToList();string header="["+section+"]";
        int start=lines.FindIndex(l=>l.Trim().Equals(header,StringComparison.OrdinalIgnoreCase));if(start<0){lines.Add("");lines.Add(header);start=lines.Count-1;}
        int end=start+1;while(end<lines.Count&&!(lines[end].Trim().StartsWith('[')&&lines[end].Trim().EndsWith(']')))end++;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=start+1;i<end;i++){int at=lines[i].IndexOf('=');if(at>0){string key=lines[i][..at].Trim();string? actual=entries.Keys.FirstOrDefault(k=>k.Equals(key,StringComparison.OrdinalIgnoreCase));if(actual is not null){lines[i]=actual+"="+entries[actual];seen.Add(actual);}}}
        foreach(var (key,value) in entries)if(!seen.Contains(key))lines.Insert(end++,key+"="+value);
        return string.Join(newline,lines);
    }
    static string EditedThemeText(string text,TrialButtonColors buttons,ComboBoxColors? combo,ThemeControlColors? controls,ToolbarColors? toolbar,CaptureButtonColors? capture=null,Color? background=null,Color? separator=null,TitleBarColors? titleBar=null)
    {
        text=UpdateThemeSection(text,"StartMinimizedButton",buttons.Entries());
        if(combo is not null)text=UpdateThemeSection(text,"ComboBox",combo.Entries());
        if(controls is not null)text=UpdateThemeSection(text,"Controls",controls.Entries());
        if(toolbar is not null){text=UpdateThemeSection(text,"Toolbar",toolbar.Entries());text=UpdateThemeSection(text,"Toolbar",new Dictionary<string,string>{{"UseOriginalColors",toolbar.UseOriginal?"true":"false"}});}
        if(capture is not null)text=UpdateThemeSection(text,"CaptureButtons",capture.Entries());
        if(titleBar is not null)text=UpdateThemeSection(text,"TitleBar",titleBar.Entries());
        var mainColors=new Dictionary<string,string>();
        if(background is Color bg)mainColors["Background"]=AreaBorderColors.Hex(bg);
        if(separator is Color line)mainColors["Separator"]=AreaBorderColors.Hex(line);
        if(mainColors.Count>0)text=UpdateThemeSection(text,"Colors",mainColors);
        return text;
    }
    static byte[] ThemeBytes(string text)=>new System.Text.UTF8Encoding(true).GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(text)).ToArray();
    static void WriteThemeBytes(string path,byte[] bytes)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";try{File.WriteAllBytes(temp,bytes);File.Move(temp,path,true);}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static Action SaveButtonColors(string name,TrialButtonColors colors,string? directory=null,ComboBoxColors? comboColors=null,ThemeControlColors? controlColors=null,ToolbarColors? toolbarColors=null,CaptureButtonColors? captureColors=null,Color? background=null,Color? separator=null,string? title=null,string? englishTitle=null,TitleBarColors? titleBar=null)
    {
        if(title is not null)title=ValidateThemeName(title);
        if(englishTitle is not null)englishTitle=ValidateThemeName(englishTitle);
        string folder=directory??DirectoryPath,path=Path.Combine(folder,SafeName(name));Directory.CreateDirectory(folder);if(IsBuiltin(SafeName(name))&&!File.Exists(path))EnsureBuiltins(directory);byte[]? original=File.Exists(path)?File.ReadAllBytes(path):null;
        string text=EditedThemeText(original is null?"":File.ReadAllText(path),colors,comboColors,controlColors,toolbarColors,captureColors,background,separator,titleBar);
        var names=new Dictionary<string,string>();
        if(title is not null)names["Name"]=title;
        if(englishTitle is not null)names["NameEnglish"]=englishTitle;
        if(names.Count>0)text=UpdateThemeSection(text,"Theme",names);
        WriteThemeBytes(path,ThemeBytes(text));
        return ()=>{if(original is null)File.Delete(path);else WriteThemeBytes(path,original);};
    }
    internal static bool IsPreservedTheme(string name)=>name.Equals("00_Default.ini",StringComparison.OrdinalIgnoreCase)||name.Equals("03_DarkBlue.ini",StringComparison.OrdinalIgnoreCase);
    internal static Action DeleteTheme(string name,string? directory=null)
    {
        if(SafeName(name)!=name||IsPreservedTheme(name))throw new ArgumentException("Invalid theme for deletion",nameof(name));
        string path=Path.Combine(directory??DirectoryPath,name);
        byte[] original=File.ReadAllBytes(path);
        File.Delete(path);
        return ()=>WriteThemeBytes(path,original);
    }
    internal static string ValidateNewThemeFileName(string value)
    {
        string name=value.Trim();if(!name.EndsWith(".ini",StringComparison.OrdinalIgnoreCase))name+=".ini";
        string stem=Path.GetFileNameWithoutExtension(name);
        if(name.Length>120||string.IsNullOrWhiteSpace(stem)||stem.EndsWith('.')||stem.EndsWith(' ')||name!=Path.GetFileName(name)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.Contains('/')||name.Contains('\\')||stem is "." or ".."||System.Text.RegularExpressions.Regex.IsMatch(stem,"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\\.|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase))throw new ArgumentException(L.T("theme.newInvalidFile"));
        return name;
    }
    internal static string ValidateThemeName(string value)
    {
        string name=value.Trim();if(name.Length==0||name.Length>120||name.Contains('\r')||name.Contains('\n'))throw new ArgumentException(L.T("theme.newInvalidName"));return name;
    }
    internal static Action CreateTheme(string fileName,string title,AppTheme source,TrialButtonColors buttons,ComboBoxColors combo,ThemeControlColors controls,ToolbarColors toolbar,string? directory=null,CaptureButtonColors? captureColors=null,Color? background=null,Color? separator=null,string? englishTitle=null,TitleBarColors? titleBar=null)
    {
        englishTitle=ValidateThemeName(englishTitle??(string.IsNullOrWhiteSpace(source.EnglishName)?Path.GetFileNameWithoutExtension(fileName):source.EnglishName));
        fileName=ValidateNewThemeFileName(fileName);title=ValidateThemeName(title);if(IsBuiltin(fileName))EnsureBuiltins(directory);string folder=directory??DirectoryPath;Directory.CreateDirectory(folder);string path=Path.Combine(folder,fileName),sourcePath=Path.Combine(folder,SafeName(source.FileName));
        string text=File.Exists(sourcePath)?File.ReadAllText(sourcePath):"";
        text=UpdateThemeSection(text,"Theme",new Dictionary<string,string>{{"Version","1"},{"Name",title},{"NameEnglish",englishTitle}});
        var baseColors=new Dictionary<string,string>{{"Background",source.Background is Color bg?AreaBorderColors.Hex(bg):"System"},{"Text",source.Text is Color ink?AreaBorderColors.Hex(ink):"System"}};source.AreaColors.Save((key,value)=>baseColors[key]=value.ToString()!);
        text=UpdateThemeSection(text,"Colors",baseColors);text=EditedThemeText(text,buttons,combo,controls,toolbar,captureColors??source.CaptureButtons,background,separator??source.SeparatorColor,titleBar??source.TitleBar);
        // CreateNew prevents overwriting an existing theme, including a race after validation.
        byte[] bytes=ThemeBytes(text);bool created=false;
        try{using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);created=true;stream.Write(bytes);stream.Flush(true);}
        catch{if(created)File.Delete(path);throw;}
        return ()=>File.Delete(path);
    }
}
