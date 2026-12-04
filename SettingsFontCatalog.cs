namespace FreedomSnapRec;

// Prepare immutable data off the UI thread; controls are populated on their owning thread.
internal static class SettingsFontCatalog
{
    static readonly Lazy<Task<string[]>> fonts=new(()=>Task.Run(()=>
    {
        using var installed=new System.Drawing.Text.InstalledFontCollection();
        return installed.Families.Select(f=>f.Name).OrderBy(n=>n,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }));
    internal static Task<string[]> Prepare()=>fonts.Value;
}
