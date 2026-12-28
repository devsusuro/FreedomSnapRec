using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FreedomSnapRec;

internal sealed class D3D12HookConnection : IDisposable
{
    const string LibraryName="D3D12CaptureHook.dll";
    const uint ProcessAccess=0x0002|0x0008|0x0010|0x0020|0x0400;
    const ushort Amd64=0x8664;
    const int HdrDx11ControlApi=111;
    readonly SafeProcessHandle process;
    readonly EventWaitHandle request;
    readonly IntPtr window;
    IntPtr stopEntry;
    string? legacyHost,legacyLibrary;
    int legacyProcessId,legacyApi;
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Pid,long Started),bool> drawOnlyTargets=new();
    // Set when the D3D12 hook stays active next to the older-API hook.
    string? d3d12Library,olderApiError;Func<bool>? d3d12Ready;
    // Programs that load d3d12.dll but were captured through an older API.
    static readonly System.Collections.Concurrent.ConcurrentDictionary<(int Pid,long Started),bool> olderApiTargets=new();
    static readonly string[] OlderModules=["d3d11.dll","d3d10.dll","d3d10_1.dll","d3d9.dll","d3d8.dll","ddraw.dll"];
    bool disposed;
    DirectDrawFreshFrames? drawFrames;LegacyFreshFrames? legacyFrames;bool retainDrawProducer;
    internal string? DirectDrawProof{get;private set;}
    bool AcceptDrawFrames(string proof,bool acknowledged)
    {
        if(drawFrames?.TryConfirm(acknowledged)!=true)return false;
        retainDrawProducer=true;DirectDrawProof??=proof;return true;
    }
    bool AcceptProducerFrames(string proof,bool acknowledged=false)
    {
        if(AcceptDrawFrames(proof,acknowledged))return true;
        if(legacyFrames?.TryConfirm(acknowledged)!=true)return false;
        retainDrawProducer=true;DirectDrawProof??=proof+" (DXGI/D3D publication proof)";return true;
    }
    internal bool SdrReady(bool d3d12,bool previousRequiresRequest,long previousSequence)
    {
        if(!D3D12GameSource.Available(window,legacyProcessId))return false;
        var current=D3D12GameSource.ProducerState(window,legacyProcessId);
        if(current.DirectDraw)return AcceptDrawFrames("acknowledged DirectDraw producer; fresh frame",true);
        if(!current.RequiresRequest)return !previousRequiresRequest||current.Sequence>previousSequence;
        // Legacy Start can recreate the shared output and reset its sequence.
        // Use request-relative publications, just as for a missing control ACK.
        if(!d3d12)return AcceptProducerFrames("acknowledged legacy producer; fresh frame",true);
        return !previousRequiresRequest||current.Sequence>previousSequence;
    }
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string,Lazy<Task>> warmups=new(StringComparer.OrdinalIgnoreCase);
    internal static Task SaveAddressCachesOnExit()=>LegacyAddressCache.FlushOnExit(warmups.Values.Where(w=>w.IsValueCreated).Select(w=>w.Value));
    internal static void Warmup()
    {
        string folder=Path.GetDirectoryName(typeof(D3D12HookConnection).Assembly.Location)??AppContext.BaseDirectory;
        foreach(string architecture in new[]{"x86","x64"})_ = PrepareLegacyHost(Path.Combine(folder,$"GameHookHost.{architecture}.exe"));
    }
    internal static Task PrepareLegacyHost(string host)=>warmups.GetOrAdd(Path.GetFullPath(host),path=>new Lazy<Task>(()=>
    {
        var trace=GameConnectionTiming.PreparationTrace;
        if(!File.Exists(path)){trace?.Invoke("missing",path,null);return Task.CompletedTask;}
        trace?.Invoke("scheduled",path,null);
        var info=new ProcessStartInfo(path,"prepare"){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden};
        LegacyAddressCache.Configure(info);
        return Task.Run(async()=>
        {
            trace?.Invoke("prepare-start",path,null);
            try
            {
                using var process=Process.Start(info);
                if(process is null){trace?.Invoke("no-process",path,null);return;}
                try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(12)).ConfigureAwait(false);}
                catch(TimeoutException){try{process.Kill();}catch(Exception e)when(e is Win32Exception or InvalidOperationException){Debug.WriteLine(e.Message);}throw;}
                if(process.ExitCode!=0)
                {
                    trace?.Invoke("exit-"+process.ExitCode,path,null);
                    Debug.WriteLine($"DirectX preparation failed: {path} ({process.ExitCode})");
                }
            }
            catch(Exception error)when(error is Win32Exception or IOException or TimeoutException or InvalidOperationException)
            {
                trace?.Invoke(error.GetType().Name,path,null);Debug.WriteLine(error.Message);
            }
            finally{trace?.Invoke("prepare-end",path,null);}
        });
    })).Value;

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int processId);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool IsWow64Process2(SafeProcessHandle process,out ushort processMachine,out ushort nativeMachine);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetProcessMitigationPolicy(SafeProcessHandle process,int policy,out uint flags,nuint size);
    internal static bool HookProtectionEnabled(uint flags)=>(flags&1)!=0;
    static void ValidateHookProtection(SafeProcessHandle process)
    {
        if(GetProcessMitigationPolicy(process,15,out uint flags,4))
        {
            if(HookProtectionEnabled(flags))throw new InvalidOperationException(L.T("capture.game.protection"));
        }
        else if(Marshal.GetLastWin32Error()!=87)throw new Win32Exception();
    }
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern IntPtr VirtualAllocEx(SafeProcessHandle process,IntPtr address,nuint size,uint type,uint protection);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool VirtualFreeEx(SafeProcessHandle process,IntPtr address,nuint size,uint type);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool WriteProcessMemory(SafeProcessHandle process,IntPtr address,byte[] value,nuint size,out nuint written);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool ReadProcessMemory(SafeProcessHandle process,IntPtr address,byte[] value,nuint size,out nuint read);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern SafeWaitHandle CreateRemoteThread(SafeProcessHandle process,IntPtr security,nuint stackSize,IntPtr start,IntPtr argument,uint flags,IntPtr threadId);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetExitCodeThread(SafeWaitHandle thread,out uint code);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern uint WaitForSingleObject(SafeWaitHandle handle,uint timeout);
    [DllImport("kernel32.dll",EntryPoint="GetModuleHandleExW",SetLastError=true)]
    static extern bool GetModuleFromAddress(uint flags,IntPtr address,out IntPtr module);
    [DllImport("kernel32.dll",EntryPoint="GetModuleFileNameW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern uint GetModuleFileName(IntPtr module,StringBuilder name,int capacity);

    D3D12HookConnection(SafeProcessHandle process,EventWaitHandle request,IntPtr window)
    { this.process=process; this.request=request; this.window=window; }

    static readonly string[] GraphicsModules=new[]{"d3d12.dll","D3D12Core.dll","d3d11.dll","d3d10.dll","d3d10_1.dll","d3d9.dll","d3d8.dll","ddraw.dll"};
    internal static Func<CaptureWindow,bool> CreateMenuFilter()
    {
        // One search only. A ready capture source belongs to its individual window.
        var results=new Dictionary<int,bool>();
        return target=>IsCandidateCore(target,results);
    }
    internal static bool IsCandidate(CaptureWindow target)=>IsCandidateCore(target,null);
    static bool IsCandidateCore(CaptureWindow target,Dictionary<int,bool>? results)
    {
        if(D3D12GameSource.Available(target))return true;
        int pid=target.ProcessId;
        if(results is not null&&results.TryGetValue(pid,out bool found))return found;
        try
        {
            using var process=Process.GetProcessById(pid);
            bool match=false;
            foreach(ProcessModule module in process.Modules)
            {
                if(GraphicsModules.Contains(module.ModuleName,StringComparer.OrdinalIgnoreCase)){match=true;break;}
            }
            if(results is not null)results[pid]=match;
            return match;
        }
        catch(Exception e) when(e is Win32Exception or InvalidOperationException or ArgumentException){return false;}
    }

    internal static D3D12HookConnection? Open(Settings settings)
    {
        using var timing=GameConnectionTiming.Enter();GameConnectionTiming.RequireRemaining();
        bool hdr=HdrRecordingOptions.Enabled(settings);
        int pid=settings.CaptureWindowProcessId;
        var window=new IntPtr(settings.CaptureWindowHandle);
        var previousProducer=D3D12GameSource.ProducerState(window,pid);
        long previousDrawPublished=GameConnectionDiagnostics.DirectDrawPublished(pid)??0;
        if(!WindowCapture.OwnedBy(window,pid))throw new InvalidOperationException(L.T("target.windowUnavailable"));
        string path=Path.Combine(Path.GetDirectoryName(typeof(D3D12HookConnection).Assembly.Location)??AppContext.BaseDirectory,LibraryName);
        if(!hdr&&!File.Exists(path))
        {
            if(!hdr&&D3D12GameSource.Available(window,pid))return null;
            throw new FileNotFoundException(L.T("capture.game.hookDllMissing",LibraryName),path);
        }
        string name=(hdr?GameHdrFrameInfo.Channel(window,pid):D3D12GameSource.Channel(window,pid))+".request";
        string other=(hdr?D3D12GameSource.Channel(window,pid):GameHdrFrameInfo.Channel(window,pid))+".request";
        if(EventWaitHandle.TryOpenExisting(other,out var otherRequest)){using(otherRequest)if(otherRequest.WaitOne(0))throw new InvalidOperationException(L.T("capture.game.inUse"));}
        // Do not wake an already loaded dormant producer before the target's
        // process protection has passed validation.
        var request=new EventWaitHandle(false,EventResetMode.ManualReset,name,out bool created);
        if(!created)
        {
            request.Dispose();
            if(!hdr&&D3D12GameSource.Available(window,pid))return null;
            throw new InvalidOperationException(L.T("capture.game.inUse"));
        }
        // Cooperative samples from 0.16.46 expose frames without the request event.
        if(!hdr&&!previousProducer.RequiresRequest&&D3D12GameSource.Available(window,pid))
        {
            request.Dispose();
            return null;
        }
        var handle=OpenProcess(ProcessAccess,false,pid);
        var connection=new D3D12HookConnection(handle,request,window){legacyProcessId=pid};
        if(!hdr){connection.drawFrames=new(window,pid,previousProducer.Sequence,previousDrawPublished);connection.legacyFrames=new(window,pid);}
        (int Pid,long Started)? knownOlder=null;
        try
        {
            if(handle.IsInvalid)throw new Win32Exception();
            ValidateHookProtection(handle);
            request.Set();
            if(!IsWow64Process2(handle,out ushort machine,out ushort native))throw new Win32Exception();
            using var target=Process.GetProcessById(pid);
            ushort architecture=machine==0?native:machine;
            if(architecture!=Amd64&&architecture!=0x014c)throw new InvalidOperationException(L.T("capture.game.x64Only"));
            var modules=target.Modules.Cast<ProcessModule>().Select(m=>m.ModuleName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var targetKey=(pid,target.StartTime.ToUniversalTime().Ticks);
            if(!modules.Contains("LegacyCaptureHook."+(architecture==Amd64?"x64":"x86")+".dll"))
                drawOnlyTargets[targetKey]=modules.Contains("ddraw.dll")&&!modules.Overlaps(new[]{"d3d8.dll","d3d9.dll","d3d10.dll","d3d10_1.dll","d3d11.dll","d3d12.dll"});
            connection.legacyApi=drawOnlyTargets.TryGetValue(targetKey,out bool drawOnly)&&drawOnly?7:0;
            bool d3d12=modules.Contains("d3d12.dll")||modules.Contains("D3D12Core.dll");
            // d3d12.dll can be loaded by a program that draws with an older API.
            bool mixed=d3d12&&modules.Overlaps(hdr?["d3d11.dll"]:OlderModules);
            if(mixed&&!hdr&&olderApiTargets.ContainsKey(targetKey)){knownOlder=targetKey;mixed=d3d12=false;}
            if(!hdr&&!d3d12&&previousProducer.RequiresRequest)
            {
                string arch=architecture==Amd64?"x64":"x86";
                if(FindModule(target,$"LegacyCaptureHook.{arch}.dll",Path.Combine(Path.GetDirectoryName(path)!,$"LegacyCaptureHook.{arch}.dll"),refresh:false)!=IntPtr.Zero)
                {
                    connection.legacyApi=previousProducer.DirectDraw?7:0;
                    EventWaitHandle.TryOpenExisting(D3D12GameSource.Channel(window,pid)+".ready",out var updates);
                    using var updateWait=updates;
                    var reuse=Stopwatch.StartNew();
                    while(reuse.ElapsedMilliseconds<150&&GameConnectionTiming.Remaining>0)
                    {
                        if(connection.AcceptProducerFrames(previousProducer.DirectDraw?"existing DirectDraw producer; two fresh frames":"existing legacy producer; two fresh frames"))return connection;
                        if(updateWait is not null)updateWait.WaitOne(10);else Thread.Sleep(10);
                    }
                }
            }
            if(hdr&&d3d12&&architecture==Amd64)connection.Install(target,path);
            else if(hdr&&d3d12)connection.InstallD3D12x86(pid,Path.GetDirectoryName(path)!);
            else if(hdr){string arch=architecture==Amd64?"x64":"x86";FindModule(target,$"LegacyCaptureHook.{arch}.dll",Path.Combine(Path.GetDirectoryName(path)!,$"LegacyCaptureHook.{arch}.dll"));connection.legacyApi=HdrDx11ControlApi;connection.InstallLegacy(pid,arch,Path.GetDirectoryName(path)!);}
            else if(d3d12&&architecture==Amd64)connection.Install(target,path);
            else if(d3d12)connection.InstallD3D12x86(pid,Path.GetDirectoryName(path)!);
            else connection.InstallLegacy(pid,architecture==Amd64?"x64":"x86",Path.GetDirectoryName(path)!);
            bool triedOlder=false;
            bool Ready()
            {
                if(hdr)return GameHdrGameSource.Available(window,pid);
                return connection.SdrReady(d3d12,previousProducer.RequiresRequest,previousProducer.Sequence)||
                    triedOlder&&connection.AcceptProducerFrames("older API producer in a process with d3d12.dll; fresh frame",true);
            }
            if(mixed)
            {
                var wait=Stopwatch.StartNew();int limit=Math.Min(600,GameConnectionTiming.Remaining/2);
                while(!Ready()&&wait.ElapsedMilliseconds<limit&&WindowCapture.OwnedBy(window,pid))Thread.Sleep(20);
                if(!Ready()&&WindowCapture.OwnedBy(window,pid))
                {
                    triedOlder=true;
                    connection.InstallOlderApi(pid,architecture==Amd64?"x64":"x86",Path.GetDirectoryName(path)!,hdr,Ready);
                }
            }
            while(!Ready())
            {
                if(!WindowCapture.OwnedBy(window,pid)||GameConnectionTiming.Remaining<=0)
                    throw new TimeoutException(L.T("capture.game.connectTimeout")+(connection.olderApiError is { } reason?" "+reason:GameConnectionDiagnostics.Describe(pid)));
                Thread.Sleep(20);
            }
            bool olderProducer=!hdr&&D3D12GameSource.ProducerState(window,pid).RequiresRequest;
            if(mixed&&olderProducer)olderApiTargets[targetKey]=true;
            if(!hdr&&(!d3d12||triedOlder&&olderProducer))connection.retainDrawProducer=true;
            return connection;
        }
        catch(Exception error)
        {
            if(knownOlder is { } key)olderApiTargets.TryRemove(key,out _); // Try DX12 first again next time.
            connection.Dispose();
            throw new InvalidOperationException(L.T("capture.game.connectFailed",error.Message),error);
        }
    }

    void InstallD3D12x86(int pid,string folder)
    {
        legacyHost=Path.Combine(folder,"GameHookHost.x86.exe");
        legacyLibrary=Path.Combine(folder,"D3D12CaptureHook.x86.dll");
        legacyProcessId=pid;legacyApi=12;
        RequireHookFiles(legacyHost,legacyLibrary);
        RunLegacy("start");
    }

    void InstallLegacy(int pid,string architecture,string folder)
    {
        legacyHost=Path.Combine(folder,$"GameHookHost.{architecture}.exe");
        legacyLibrary=Path.Combine(folder,$"LegacyCaptureHook.{architecture}.dll");
        legacyProcessId=pid;
        RequireHookFiles(legacyHost,legacyLibrary);
        using(var target=Process.GetProcessById(pid))FindModule(target,$"LegacyCaptureHook.{architecture}.dll",legacyLibrary);
        RunLegacy("start");
    }

    // Keep the D3D12 hook active so a slow DX12 program can still connect.
    void InstallOlderApi(int pid,string architecture,string folder,bool hdr,Func<bool> ready)
    {
        if(legacyApi==12)d3d12Library=legacyLibrary;
        legacyApi=hdr?HdrDx11ControlApi:0;
        d3d12Ready=ready;
        try{InstallLegacy(pid,architecture,folder);}
        catch(Exception e)when(e is IOException or TimeoutException or InvalidOperationException or Win32Exception)
        {
            // DX12 frames may still arrive before the deadline. Report the reason only if none do.
            Debug.WriteLine(e.Message);
            if(e is not TimeoutException)olderApiError=e.Message;
        }
        finally{d3d12Ready=null;}
    }

    void StopD3D12()
    {
        if(stopEntry!=IntPtr.Zero)
        {
            var entry=stopEntry;stopEntry=IntPtr.Zero;
            if(!process.IsInvalid)Run(entry,window);
        }
        else if(d3d12Library is { } library)
        {
            var older=(legacyLibrary,legacyApi);
            d3d12Library=null;(legacyLibrary,legacyApi)=(library,12);
            try{if(File.Exists(legacyHost)&&File.Exists(library))RunLegacy("stop");}
            finally{(legacyLibrary,legacyApi)=older;}
        }
    }

    static void RequireHookFiles(string hostPath,string libraryPath)
    {
        if(!File.Exists(hostPath))
            throw new FileNotFoundException(L.T("capture.game.hookHostMissing",Path.GetFileName(hostPath)),hostPath);
        if(!File.Exists(libraryPath))
            throw new FileNotFoundException(L.T("capture.game.hookDllMissing",Path.GetFileName(libraryPath)),libraryPath);
    }

    void RunLegacy(string action)
    {
        bool starting=action=="start";var timer=Stopwatch.StartNew();
        int limit=starting?GameConnectionTiming.RequireRemaining():GameConnectionTiming.CleanupMilliseconds;
        int Left()=>Math.Max(0,limit-(int)timer.ElapsedMilliseconds);
        if(starting)
        {
            var trace=GameConnectionTiming.PreparationTrace;
            trace?.Invoke("wait-start",legacyHost!,limit);
            try{PrepareLegacyHost(legacyHost!).WaitAsync(TimeSpan.FromMilliseconds(limit)).GetAwaiter().GetResult();}
            catch(TimeoutException)
            {
                trace?.Invoke("wait-timeout",legacyHost!,Left());
                throw new TimeoutException(L.T("capture.game.connectTimeout"));
            }
            finally{trace?.Invoke("wait-end",legacyHost!,Left());}
        }
        if(Left()==0)throw new TimeoutException(L.T("capture.game.connectTimeout"));
        var info=new ProcessStartInfo(legacyHost!) {UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardError=true,WindowStyle=ProcessWindowStyle.Hidden};
        if(starting&&legacyApi!=12)LegacyAddressCache.Configure(info);
        foreach(string argument in new[]{action,legacyProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            window.ToInt64().ToString("X",System.Globalization.CultureInfo.InvariantCulture),legacyLibrary!,legacyApi.ToString(System.Globalization.CultureInfo.InvariantCulture)})info.ArgumentList.Add(argument);
        info.ArgumentList.Add(Math.Max(1,Left()-80).ToString(System.Globalization.CultureInfo.InvariantCulture));
        using var host=Process.Start(info)??throw new IOException(L.T("capture.game.unavailable"));
        var error=host.StandardError.ReadToEndAsync();
        void StopHost(){try{if(!host.HasExited)host.Kill();}catch(InvalidOperationException){}catch(Win32Exception){}}
        while(true)
        {
            if(starting&&legacyApi!=12&&AcceptProducerFrames("DirectDraw/legacy frames received without control acknowledgement")){StopHost();return;}
            if(starting&&d3d12Ready?.Invoke()==true){StopHost();return;}
            if(host.WaitForExit(Math.Min(20,Left())))break;
            if(Left()==0){StopHost();throw new TimeoutException(L.T("capture.game.connectTimeout")+GameConnectionDiagnostics.Describe(legacyProcessId));}
        }
        if(host.ExitCode!=0){
            if(starting&&legacyApi!=12&&AcceptProducerFrames("legacy frames received at control completion without control acknowledgement"))return;
            throw new IOException(LegacyFailureMessage(error.GetAwaiter().GetResult().Trim())+GameConnectionDiagnostics.Describe(legacyProcessId));
        }
    }

    internal static string LegacyFailureMessage(string diagnostics)
    {
        string message=L.T("capture.game.unavailable");
        // A cold D3D8 address probe cannot create its windowed dummy device
        // while another process owns the adapter in exclusive fullscreen.
        // Keep the original diagnostics, and explain the recoverable action.
        if(diagnostics.Contains("8-device=1",StringComparison.Ordinal)&&diagnostics.Contains("provider8=88760868",StringComparison.OrdinalIgnoreCase))
            message+="\r\n"+L.T("capture.game.prepareWhileExclusive");
        return message+" "+diagnostics;
    }

    void Install(Process target,string path)
    {
        IntPtr local=NativeLibrary.Load(path);
        try
        {
            var remote=FindModule(target,LibraryName,path);
            if(remote==IntPtr.Zero)
            {
                LoadIntoTarget(target,path);
                remote=FindModule(target,LibraryName,path);
                if(remote==IntPtr.Zero)throw new InvalidOperationException(L.T("capture.game.hookMissing"));
            }
            stopEntry=Offset(remote,local,NativeLibrary.GetExport(local,"SnapRecD3D12Stop"));
            if(Run(Offset(remote,local,NativeLibrary.GetExport(local,"SnapRecD3D12Start")),window)!=1)
                throw new InvalidOperationException(L.T("capture.game.unavailable"));
        }
        finally{NativeLibrary.Free(local);}
    }

    void LoadIntoTarget(Process target,string path)
    {
        IntPtr kernel=NativeLibrary.Load("kernel32.dll");
        try
        {
            var loader=NativeLibrary.GetExport(kernel,"LoadLibraryW");
            if(!GetModuleFromAddress(6,loader,out var owner))throw new Win32Exception();
            var name=new StringBuilder(1024);
            if(GetModuleFileName(owner,name,name.Capacity)==0)throw new Win32Exception();
            var remote=FindModule(target,Path.GetFileName(name.ToString()));
            if(remote==IntPtr.Zero)throw new InvalidOperationException(L.T("capture.game.unavailable"));
            byte[] encoded=Encoding.Unicode.GetBytes(path+"\0");
            var argument=VirtualAllocEx(process,IntPtr.Zero,(nuint)encoded.Length,0x3000,4);
            if(argument==IntPtr.Zero)throw new Win32Exception();
            bool canFree=true;
            try
            {
                if(!WriteProcessMemory(process,argument,encoded,(nuint)encoded.Length,out var written)||written!=(nuint)encoded.Length)
                    throw new Win32Exception();
                using var thread=Start(Offset(remote,owner,loader),argument);
                canFree=false;
                Wait(thread);
                canFree=true;
            }
            finally{if(canFree)VirtualFreeEx(process,argument,0,0x8000);}
        }
        finally{NativeLibrary.Free(kernel);}
    }

    static IntPtr Offset(IntPtr remote,IntPtr local,IntPtr entry)=>new(remote.ToInt64()+entry.ToInt64()-local.ToInt64());

    static IntPtr FindModule(Process target,string name,string? expectedPath=null,bool refresh=true)
    {
        if(refresh)target.Refresh();
        foreach(ProcessModule module in target.Modules)
        {
            if(!module.ModuleName.Equals(name,StringComparison.OrdinalIgnoreCase))continue;
            if(expectedPath is not null&&(!module.FileName.Equals(expectedPath,StringComparison.OrdinalIgnoreCase)||
                (name.StartsWith("LegacyCaptureHook.",StringComparison.OrdinalIgnoreCase)&&!NativeImageMatches(target,module,expectedPath))))
                throw new InvalidOperationException(L.T("capture.game.hookVersion"));
            return module.BaseAddress;
        }
        return IntPtr.Zero;
    }
    internal static bool NativeImageMatches(Process target,ProcessModule module,string path)
    {
        // A loaded image keeps its original path even after the file is renamed
        // for an update. Compare the loaded PE identity, not the path alone.
        try
        {
            using var stream=File.OpenRead(path);if(stream.Length<64)return false;
            byte[] fileDos=new byte[64];stream.ReadExactly(fileDos);
            using var handle=OpenProcess(0x10|0x0400,false,target.Id);if(handle.IsInvalid)return false;
            byte[] dos=new byte[64];if(!ReadProcessMemory(handle,module.BaseAddress,dos,64,out var dosRead)||dosRead!=64)return false;
            int remotePe=BitConverter.ToInt32(dos,60),filePe=BitConverter.ToInt32(fileDos,60);
            if(remotePe<0||remotePe>1048576||filePe<0||filePe>stream.Length-88)return false;
            stream.Position=filePe;byte[] file=new byte[88];stream.ReadExactly(file);
            byte[] pe=new byte[88];if(!ReadProcessMemory(handle,new IntPtr(module.BaseAddress.ToInt64()+remotePe),pe,88,out var peRead)||peRead!=88)return false;
            return BitConverter.ToInt32(pe,0)==0x4550&&BitConverter.ToInt32(file,0)==0x4550&&
                BitConverter.ToUInt16(pe,4)==BitConverter.ToUInt16(file,4)&&
                BitConverter.ToUInt32(pe,8)==BitConverter.ToUInt32(file,8)&&
                BitConverter.ToUInt32(pe,80)==BitConverter.ToUInt32(file,80);
        }
        catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or Win32Exception or InvalidOperationException){return false;}
    }

    SafeWaitHandle Start(IntPtr entry,IntPtr argument)
    {
        var thread=CreateRemoteThread(process,IntPtr.Zero,0,entry,argument,0,IntPtr.Zero);
        if(!thread.IsInvalid)return thread;
        var error=new Win32Exception();
        thread.Dispose();
        throw error;
    }
    static void Wait(SafeWaitHandle thread)
    {
        uint result=WaitForSingleObject(thread,(uint)Math.Min(4000,GameConnectionTiming.RequireRemaining()));
        if(result==258)throw new TimeoutException(L.T("capture.game.unavailable"));
        if(result!=0)throw new Win32Exception();
    }
    uint Run(IntPtr entry,IntPtr argument)
    {
        using var thread=Start(entry,argument);
        Wait(thread);
        if(!GetExitCodeThread(thread,out uint code))throw new Win32Exception();
        return code;
    }

    public void Dispose()
    {
        if(disposed)return;
        disposed=true;
        try
        {
            request.Reset();
            // Validated DirectDraw hooks stay dormant without a request. Keep
            // their last frame until the target HWND is destroyed so a movie
            // loop that stops processing control messages can reconnect safely.
            try{StopD3D12();}
            finally{if(!retainDrawProducer&&legacyHost is not null&&File.Exists(legacyHost)&&File.Exists(legacyLibrary))RunLegacy("stop");}
        }
        catch(Exception e) when(e is Win32Exception or TimeoutException or IOException)
        { Debug.WriteLine(e.Message); }
        finally{request.Dispose();process.Dispose();}
    }
    internal void StopFrameRequests()
    {
        try{request.Reset();}catch(ObjectDisposedException){}
    }
    internal void ResumeFrameRequests()
    {
        try{request.Set();}catch(ObjectDisposedException){}
    }
}

