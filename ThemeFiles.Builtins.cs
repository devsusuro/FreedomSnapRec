namespace FreedomSnapRec;
internal static partial class ThemeFiles
{
    internal static readonly string[] BuiltinNames=["00_Default.ini","07_Sky.ini","04_LightGreen.ini","06_Pink.ini","02_Dark.ini","03_DarkBlue.ini"];
    static bool IsBuiltin(string name)=>BuiltinNames.Contains(name,StringComparer.OrdinalIgnoreCase);
    static byte[] BuiltinBytes(string name)
    {
        string actual=BuiltinNames.FirstOrDefault(n=>n.Equals(name,StringComparison.OrdinalIgnoreCase))??throw new ArgumentException("Unknown built-in theme",nameof(name));
        using var stream=typeof(ThemeFiles).Assembly.GetManifestResourceStream("FreedomSnapRec.BuiltinThemes."+actual)??throw new IOException("Missing built-in theme: "+actual);
        using var output=new MemoryStream();stream.CopyTo(output);return output.ToArray();
    }
    internal static void EnsureBuiltins(string? directory=null)
    {
        string folder=directory??DirectoryPath;Directory.CreateDirectory(folder);
        foreach(string name in new[]{"00_Default.ini","03_DarkBlue.ini"})
        {
            string path=Path.Combine(folder,name);if(File.Exists(path))continue;
            byte[] bytes=BuiltinBytes(name);bool created=false;
            try{using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);created=true;stream.Write(bytes);stream.Flush(true);}
            catch(IOException)when(!created&&File.Exists(path)){/* Another caller created it. */}
            catch{if(created)File.Delete(path);throw;}
        }
    }
    internal static Action RestoreDefault(string? directory=null)
    {
        string folder=directory??DirectoryPath;Directory.CreateDirectory(folder);string path=Path.Combine(folder,"00_Default.ini");byte[]? original=File.Exists(path)?File.ReadAllBytes(path):null;
        WriteThemeBytes(path,BuiltinBytes("00_Default.ini"));
        return ()=>{if(original is null)File.Delete(path);else WriteThemeBytes(path,original);};
    }
}
