using System.Runtime.CompilerServices;
namespace FreedomSnapRec;
// The self-contained edition unpacks itself into a temporary folder, and AppContext.BaseDirectory
// then names that folder. Settings, tools, languages, themes and sounds belong beside the EXE.
// Bundled native files are found through Assembly.Location, which stays in the unpacked folder.
internal static class ProgramFolder
{
    const string Executable="FreedomSnapRec.exe";
    // Runs before any other code of this assembly, so no path is built from the temporary folder.
#pragma warning disable CA2255 // This is an application, and static fields read the folder before Main.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Initialize()
    {
        if(Select(AppContext.BaseDirectory,Environment.ProcessPath,File.Exists) is {} folder)AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY",folder);
    }
    // The folder to use instead of baseFolder, or null when baseFolder already is the program folder.
    internal static string? Select(string baseFolder,string? processPath,Func<string,bool> exists)
    {
        if(processPath is null||Path.GetFileName(processPath).Equals("dotnet.exe",StringComparison.OrdinalIgnoreCase))return null;
        // An unpacked bundle never contains the EXE itself. It is there when the EXE was started through a link.
        if(exists(Path.Combine(baseFolder,Executable)))return null;
        string? folder=Path.GetDirectoryName(processPath);
        if(string.IsNullOrEmpty(folder)||Path.TrimEndingDirectorySeparator(folder).Equals(Path.TrimEndingDirectorySeparator(baseFolder),StringComparison.OrdinalIgnoreCase))return null;
        return Path.EndsInDirectorySeparator(folder)?folder:folder+Path.DirectorySeparatorChar;
    }
}
