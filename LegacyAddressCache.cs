using System.ComponentModel;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;

namespace FreedomSnapRec;

// Keep the map alive across the short-lived prepare and connection helpers.
internal static class LegacyAddressCache
{
    sealed class Session(string name,MemoryMappedFile mapping) : IDisposable
    {
        internal string Name=>name;
        public void Dispose()=>mapping.Dispose();
    }
    const int MappingBytes=8192;
    static readonly object gate=new();
    static readonly Dictionary<string,Session> sessions=new(StringComparer.OrdinalIgnoreCase);
    static bool closing;

    internal static void Configure(ProcessStartInfo info)
    {
        info.Environment["SNAPREC_DX_CACHE_DIRECTORY"]=Path.Combine(AppContext.BaseDirectory,"Cache");
        info.Environment.Remove("SNAPREC_DX_CACHE_MAP");
        string host=Path.GetFullPath(info.FileName);
        lock(gate)
        {
            if(!sessions.TryGetValue(host,out var session))
            {
                if(closing)return;
                string name=$"Local\\SnapRec.DxAddressCache.{Guid.NewGuid():N}";
                try
                {
                    session=new Session(name,MemoryMappedFile.CreateNew(name,MappingBytes));
                    sessions.Add(host,session);
                }
                catch(Exception error)when(error is IOException or UnauthorizedAccessException)
                {
                    Debug.WriteLine(error);
                    return;
                }
            }
            info.Environment["SNAPREC_DX_CACHE_MAP"]=session.Name;
        }
    }

    internal static async Task FlushOnExit(IEnumerable<Task> preparation)
    {
        string[] hosts;
        lock(gate){closing=true;hosts=sessions.Keys.ToArray();}
        try
        {
            // An immediate exit can race cold GPU preparation. Save any tables
            // already available without holding up shutdown for the full probe.
            await Task.WhenAny(Task.WhenAll(preparation),Task.Delay(1200)).ConfigureAwait(false);
            await Task.WhenAll(hosts.Select(Flush)).ConfigureAwait(false);
        }
        finally
        {
            lock(gate)
            {
                foreach(var session in sessions.Values)session.Dispose();
                sessions.Clear();
            }
        }
    }

    static async Task Flush(string host)
    {
        try
        {
            var info=new ProcessStartInfo(host,"flush-cache"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
            Configure(info);
            using var process=Process.Start(info);
            if(process is null)return;
            try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);}
            catch(TimeoutException)
            {
                if(!process.HasExited)process.Kill();
                throw;
            }
            if(process.ExitCode!=0)Debug.WriteLine($"DirectX cache could not be saved ({process.ExitCode}): {host}");
        }
        catch(Exception error)when(error is Win32Exception or IOException or TimeoutException or InvalidOperationException)
        {
            Debug.WriteLine(error);
        }
    }
}
