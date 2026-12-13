using System.Text;
namespace FreedomSnapRec;
public sealed partial class Settings
{
    internal string AreasConfigPath=>Path.Combine(Path.GetDirectoryName(ConfigPath)!,ProfilePaths.AreasName);
    string? savedAreasText,areasFileText;
    internal void LoadSeparateAreas()
    {
        var content=Directory.Exists(AreasConfigPath)?null:ProfileFileStorage.ReadText(AreasConfigPath);
        var areas=new Dictionary<string,Rectangle>();var sizes=ResolutionPresets.Defaults();string section="";
        using var reader=new StringReader(content??"");
        while(reader.ReadLine() is {} raw)
        {
            string line=raw.Trim();if(line.Length==0||line.StartsWith(';'))continue;
            if(line.StartsWith('[')&&line.EndsWith(']')){section=line[1..^1];continue;}
            int at=line.IndexOf('=');if(at<1)continue;string key=line[..at].Trim(),value=line[(at+1)..].Trim();
            if(section=="Areas"&&ParseArea(value) is Rectangle r)areas[key]=r;
            else if(section=="ResolutionPresets"&&key=="Sizes")
            {var parsed=ResolutionPresets.Parse(value);sizes=value.Length>0&&parsed.Count==0?ResolutionPresets.Defaults():parsed;}
        }
        Presets=areas;SizePresets=sizes;savedAreasText=SerializeAreas();areasFileText=content;
    }
    string SerializeAreas()
    {
        var text=new StringBuilder("; FreedomSnapRec - saved areas and resolution presets\n[ResolutionPresets]\nSizes=").Append(ResolutionPresets.Store(SizePresets)).Append("\n\n[Areas]\n");
        foreach(var (name,r) in Presets)text.Append(name).Append('=').Append(RectText(r)).Append('\n');return text.ToString();
    }
    internal void SaveAreasOnly()=>SaveSeparateAreas();
    void SaveSeparateAreas()
    {
        string text=SerializeAreas();
        bool unchanged=text==savedAreasText;
        if(unchanged&&(areasFileText is not null||File.Exists(AreasConfigPath)))return;
        try{ProfileFileStorage.WriteShared(AreasConfigPath,text,areasFileText);}
        catch(PresetFileChangedException) when(unchanged){return;}
        savedAreasText=text;areasFileText=text;
    }
}
