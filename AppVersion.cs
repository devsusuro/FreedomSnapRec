namespace FreedomSnapRec;
using System.Reflection;

internal static class AppVersion
{
    internal static string Display { get; } = ReadDisplayVersion();

    private static string ReadDisplayVersion()
    {
        var assembly = typeof(MainForm).Assembly;
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
            ?? assembly.GetName().Version!.ToString(3);
    }
}
