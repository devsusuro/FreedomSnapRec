using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FreedomSnapRec;

// DXGI enumeration only: does not create capture sessions, encoders or devices.
internal static class GpuInventory
{
    internal sealed record Adapter(string Name,uint VendorId,uint DeviceId=0,uint SubSystemId=0,long Luid=0,int Instance=0,uint Index=0)
    {
        internal string Encoder=>VendorId switch{0x1002=>"AMD",0x10DE=>"NVIDIA",0x8086=>"Intel",_=>""};
        internal string Id=>$"{VendorId:X4}:{DeviceId:X4}:{SubSystemId:X8}:{Instance}";
    }
    internal sealed record Result(Adapter[] Adapters,double Milliseconds,string? Error)
    {
        internal bool SupportsEncoder(string id)=>id switch
        {
            "CPU"=>true,
            "Vulkan"=>Adapters.Length>0,
            "AMD"=>Adapters.Any(adapter=>adapter.VendorId==0x1002),
            "NVIDIA"=>Adapters.Any(adapter=>adapter.VendorId==0x10DE),
            "Intel"=>Adapters.Any(adapter=>adapter.VendorId==0x8086),
            _=>false
        };
        internal bool HasAmd=>Adapters.Any(a=>a.VendorId==0x1002);
    }
    static readonly Lazy<Task<Result>> detection=new(()=>Task.Run(Enumerate));
    static Task<Result>? refreshed;
    internal static Task<Result> Detection=>Volatile.Read(ref refreshed)??detection.Value;
    internal static bool HasAmd=>detection.IsValueCreated&&Detection.IsCompletedSuccessfully&&Detection.Result.HasAmd;
    internal static bool Changed(Result previous,Result next)=>next.Error is null&&
        (previous.Error is not null||!previous.Adapters.SequenceEqual(next.Adapters));
    // Publish only complete inventories. Never expose a pending refresh to synchronous readers.
    internal static void Publish(Result next)=>Volatile.Write(ref refreshed,Task.FromResult(next));
    [DllImport("dxgi.dll",ExactSpelling=true)]
    static extern int CreateDXGIFactory1(ref Guid riid,out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int EnumAdapter(IntPtr factory,uint index,out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetDescription(IntPtr adapter,out Description description);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
        public uint VendorId,DeviceId,SubSystemId,Revision;
        public UIntPtr DedicatedVideoMemory,DedicatedSystemMemory,SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }
    static T Method<T>(IntPtr instance,int slot) where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),slot*IntPtr.Size));
    internal static Result Enumerate()
    {
        var watch=Stopwatch.StartNew();var adapters=new List<Adapter>();IntPtr factory=IntPtr.Zero;
        try
        {
            var iid=new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            Marshal.ThrowExceptionForHR(CreateDXGIFactory1(ref iid,out factory));
            var enumerate=Method<EnumAdapter>(factory,12); // IDXGIFactory1::EnumAdapters1
            for(uint index=0;;index++)
            {
                int hr=enumerate(factory,index,out var adapter);
                if(hr==unchecked((int)0x887A0002))break; // DXGI_ERROR_NOT_FOUND
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    Marshal.ThrowExceptionForHR(Method<GetDescription>(adapter,10)(adapter,out var description));
                    if((description.Flags&2)==0)
                    {
                        int instance=adapters.Count(a=>a.VendorId==description.VendorId&&a.DeviceId==description.DeviceId&&a.SubSystemId==description.SubSystemId);
                        adapters.Add(new(description.Name,description.VendorId,description.DeviceId,description.SubSystemId,description.AdapterLuid,instance,index));
                    }
                }
                finally{if(adapter!=IntPtr.Zero)Marshal.Release(adapter);}
            }
            return new(adapters.ToArray(),watch.Elapsed.TotalMilliseconds,null);
        }
        catch(Exception e) when(e is COMException or DllNotFoundException or EntryPointNotFoundException or UnauthorizedAccessException)
        {return new(adapters.ToArray(),watch.Elapsed.TotalMilliseconds,e.Message);}
        finally{if(factory!=IntPtr.Zero)Marshal.Release(factory);}
    }
}

public sealed partial class MainForm
{
    bool gpuChangePending;
    Task<bool>? gpuRefresh;

    // Coalesce Windows device/display notifications. USB changes must not launch FFmpeg.
    async void PollGpuChanges()
    {
        if(!gpuChangePending||TargetBusy||preparingRecording||closingMain)return;
        try{await RefreshGpuInventoryAsync();}
        catch(Exception error)when(error is ArgumentException or IOException or InvalidOperationException or
            System.ComponentModel.Win32Exception or TimeoutException or UnauthorizedAccessException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
    }

    Task<bool> RefreshGpuInventoryAsync()
    {
        if(gpuRefresh is {IsCompleted:false})return gpuRefresh;
        return gpuRefresh=RefreshGpuInventoryCoreAsync();
    }

    async Task<bool> RefreshGpuInventoryCoreAsync()
    {
        bool valid;
        do
        {
            gpuChangePending=false;
            var previous=await GpuInventory.Detection;
            var next=await Task.Run(GpuInventory.Enumerate);
            if(IsDisposed||Disposing||closingMain)return false;
            valid=next.Error is null;
            if(!GpuInventory.Changed(previous,next))continue;
            GpuInventory.Publish(next);
            Ffv1VulkanDevices.InvalidateDeviceList();
            submittedPreflightKey=null;
            advancedWarmupTarget=null;
            if(!NoRecording)StartFfv1GpuDiscovery();
            else ffv1DiscoveryDeferred=true;
            RefreshGpuCodecLabel();
            UpdateEncoderChoice();
        }while(gpuChangePending);
        return valid;
    }

    void InitializeGpuDetection()
    {
        var detection=GpuInventory.Detection;
        Shown+=async(s,e)=>
        {
            if(!preview)StartFfv1GpuDiscovery();
            await detection;
            if(IsDisposed||Disposing)return;
            advancedWarmupReady=!preview;
            RefreshGpuCodecLabel();UpdateEncoderChoice();
        };
    }
    void RefreshGpuCodecLabel()
    {
        var codec=(ComboBox)inputs["Codec"];bool previous=changingLanguage;
        changingLanguage=true;codec.BeginUpdate();
        try
        {
            // Native combo boxes cache formatted labels. Rebuild labels without
            // applying settings or notifying the encoder/dirty-state handlers.
            int selected=codec.SelectedIndex;var items=codec.Items.Cast<object>().ToArray();
            codec.Items.Clear();codec.Items.AddRange(items);codec.SelectedIndex=selected;
        }
        finally{codec.EndUpdate();changingLanguage=previous;}
    }
}
