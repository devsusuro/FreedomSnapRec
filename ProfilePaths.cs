namespace FreedomSnapRec;
internal static class ProfilePaths
{
    internal const string DefaultName="FreedomSnapRec.ini";
    internal const string AreasName="FreedomSnapRec_Areas.ini", RecordingPresetsName="FreedomSnapRec_RecPresets.ini";

    internal static string MainConfigPath(string path)
    {
        string full=Path.GetFullPath(path);
        string name=Path.GetFileName(full).TrimEnd(' ','.');
        if(name.Contains('~'))name=Path.GetFileName(ProfileFileIdentity.Resolve(full));
        if(name.Equals(AreasName,StringComparison.OrdinalIgnoreCase)||name.Equals(RecordingPresetsName,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException(L.T("profile.reservedFile",name));
        return full;
    }
    internal static string Resolve(string[] args,string directory)
    {
        string? custom=null;
        for(int i=0;i<args.Length;i++)if(args[i]=="--config")
        {
            if(i+1==args.Length)throw new ArgumentException(L.T("ui.117"));
            custom=args[++i];
        }
        return MainConfigPath(custom??Path.Combine(directory,DefaultName));
    }
}
