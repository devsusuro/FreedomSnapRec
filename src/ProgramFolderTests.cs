using System.Text.Json;
namespace FreedomSnapRec;
// Run it with each edition: the last two checks look at the running program itself.
internal static class ProgramFolderTests
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action)
        {
            try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});Environment.ExitCode=1;}
            File.WriteAllText(Path.Combine(directory,"program-folder-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        void Need(bool condition,string message){if(!condition)throw new Exception(message);}
        const string unpacked=@"C:\Temp\.net\FreedomSnapRec\abc\",app=@"D:\Apps\SnapRec";
        Check("An unpacked bundle uses the folder of the EXE",()=>
        {
            Need(ProgramFolder.Select(unpacked,app+@"\FreedomSnapRec.exe",_=>false)==app+@"\","EXE folder");
            Need(ProgramFolder.Select(unpacked,app+@"\Renamed.exe",_=>false)==app+@"\","Renamed EXE");
            Need(ProgramFolder.Select(unpacked,@"D:\FreedomSnapRec.exe",_=>false)==@"D:\","Drive root");
            Need(ProgramFolder.Select(unpacked,@"\\server\share\FreedomSnapRec.exe",_=>false)==@"\\server\share\","Share");
        });
        Check("The ordinary edition keeps its folder",()=>
        {
            Need(ProgramFolder.Select(app+@"\",app+@"\FreedomSnapRec.exe",_=>true) is null,"Same folder");
            Need(ProgramFolder.Select(app.ToUpperInvariant()+@"\",app+@"\Renamed.exe",_=>false) is null,"Renamed EXE");
            Need(ProgramFolder.Select(app+@"\",@"E:\Links\FreedomSnapRec.exe",path=>path==app+@"\FreedomSnapRec.exe") is null,"Started through a link");
            Need(ProgramFolder.Select(app+@"\",@"C:\Program Files\dotnet\dotnet.exe",_=>false) is null,"dotnet host");
            Need(ProgramFolder.Select(app+@"\",null,_=>false) is null,"Unknown process path");
        });
        string root=Path.GetDirectoryName(Environment.ProcessPath)!,binaries=Path.GetDirectoryName(typeof(ProgramFolder).Assembly.Location)!;
        Check("This program reads its files beside the EXE",()=>
        {
            bool Inside(string path)=>path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
            foreach(string path in new[]{AppContext.BaseDirectory,ProfilePaths.Resolve([],AppContext.BaseDirectory),ToolPaths.For(new Settings(Path.Combine(directory,"folder.ini")),"ffmpeg.exe"),L.DirectoryPath,ThemeFiles.DirectoryPath})Need(Inside(path),"Outside the program folder: "+path);
            Need(File.Exists(Path.Combine(L.DirectoryPath,"ui.xml")),"Language files");
        });
        Check("Bundled native files are still found",()=>
        {
            foreach(string name in new[]{"FreedomSnapRec.Capture.dll","FreedomSnapRec.Imaging.dll","D3D12CaptureHook.dll","D3D12CaptureHook.x86.dll","LegacyCaptureHook.x64.dll","LegacyCaptureHook.x86.dll","GameHookHost.x64.exe","GameHookHost.x86.exe"})Need(File.Exists(Path.Combine(binaries,name)),"Missing "+name);
            foreach(string name in new[]{"FreedomSnapRec.Capture.dll","FreedomSnapRec.Imaging.dll"})
                Need(System.Runtime.InteropServices.NativeLibrary.TryLoad(name,typeof(ProgramFolder).Assembly,null,out _),"Cannot load "+name);
            _=ScreenRecorderLib.Recorder.GetDisplays().Count;
        });
    }
}
