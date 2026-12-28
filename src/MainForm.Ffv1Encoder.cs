namespace FreedomSnapRec;
public sealed partial class MainForm
{
    bool ffv1DiscoveryDeferred;
    Task<Ffv1VulkanDevices.Device[]>? ffv1GpuDiscovery;
    readonly HashSet<string> unavailableFfv1Devices=new();
    readonly HashSet<string> checkedFfv1Devices=new();
    bool advancedEncodingDialogOpen;
    bool changingEncoderChoices;
    string? encoderChoiceSet;
    string standardEncoderChoice="CPU";

    internal static bool GpuEncoderSelectable(string id)
    {
        var detection=GpuInventory.Detection;
        return !detection.IsCompletedSuccessfully||detection.Result.Error is not null||detection.Result.SupportsEncoder(id);
    }

    EncoderChoice[] DirectEncoderChoices(bool ffv1)
    {
        var cpu=new EncoderChoice("CPU",L.T("ui.023"));
        if(!ffv1)
        {
            EncoderChoice[] gpu=[new("AMD","AMD AMF (GPU · VCE/VCN)",Available:false),
                new("NVIDIA","NVIDIA NVENC (GPU)",Available:false),new("Intel","Intel QSV (GPU)",Available:false)];
            var detection=GpuInventory.Detection;
            return detection.IsCompletedSuccessfully
                ? StandardGpuChoices(cpu,gpu,detection.Result,settings.DirectGpuDevice)
                : [cpu,..gpu.Select(choice=>choice with{DetectionPending=true})];
        }

        var discovery=ffv1GpuDiscovery;
        if(discovery?.IsCompletedSuccessfully!=true||discovery.Result.Length==0)
        {
            if(settings.Ffv1VulkanDevice.Length>0&&(discovery?.IsCompleted==true||!GpuEncoderSelectable("Vulkan")))
                return [cpu,MissingVulkanChoice()];
            return [cpu,new("Vulkan",L.T("encoder.vulkan"))];
        }

        var devices=discovery.Result;
        var choices=new List<EncoderChoice>{cpu};
        foreach(var device in devices)
        {
            string name=devices.Count(other=>other.Name==device.Name)>1?$"{device.Name} (#{device.Index})":device.Name;
            choices.Add(new("Vulkan","Vulkan - "+name,device.Key,!unavailableFfv1Devices.Contains(device.Key)));
        }
        if(settings.Ffv1VulkanDevice.Length>0&&!devices.Any(device=>device.Key==settings.Ffv1VulkanDevice))
            choices.Add(MissingVulkanChoice());
        return choices.ToArray();
    }

    static EncoderChoice[] StandardGpuChoices(EncoderChoice cpu,EncoderChoice[] groups,GpuInventory.Result detected,string selectedKey)
    {
        var choices=new List<EncoderChoice>{cpu};
        foreach(var group in groups.OrderByDescending(choice=>detected.SupportsEncoder(choice.Id)))
        {
            var matches=detected.Adapters.Where(adapter=>adapter.Encoder==group.Id).ToArray();
            if(matches.Length==0)choices.Add(group);
            foreach(var adapter in matches)
            {
                string model=matches.Count(other=>other.Name==adapter.Name)>1?$"{adapter.Name} (#{adapter.Index})":adapter.Name;
                choices.Add(new(group.Id,$"{group.Id} - {model}",adapter.Id));
            }
            if(GpuInventoryVendorMatches(group.Id,selectedKey)&&!matches.Any(adapter=>adapter.Id==selectedKey))
                choices.Add(new(group.Id,L.T("encoder.deviceUnavailable",group.Id,selectedKey),selectedKey,false));
        }
        return choices.ToArray();
    }

    EncoderChoice MissingVulkanChoice()=>new("Vulkan",
        L.T("ffv1.vulkanUnavailableChoice",settings.Ffv1VulkanDevice.Split('|')[0]),settings.Ffv1VulkanDevice,Available:false);

    async void StartFfv1GpuDiscovery(bool force=false)
    {
        try
        {
            if(!force&&NoRecording&&ffv1GpuDiscovery is null)
            {
                ffv1DiscoveryDeferred=true;
                return;
            }
            // Clear before refreshing choices, which can re-enter UpdateEncoderChoice.
            ffv1DiscoveryDeferred=false;
            var discovery=Ffv1VulkanDevices.Discover(settings,force);
            if(discovery==ffv1GpuDiscovery)return;
            ffv1GpuDiscovery=discovery;
            unavailableFfv1Devices.Clear();
            checkedFfv1Devices.Clear();
            advancedWarmupTarget=null;
            QueueAdvancedOptionWarmup();
            if(!discovery.IsCompleted)RefreshFfv1GpuChoices(discovery);
            await discovery;
            RefreshFfv1GpuChoices(discovery);
        }
        catch(Exception error)when(error is ArgumentException or IOException or InvalidOperationException or
            System.ComponentModel.Win32Exception or TimeoutException or UnauthorizedAccessException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine(error);
        }
    }

    async Task PrepareVulkanDeviceForRecording()
    {
        var key=settings.Ffv1VulkanDevice;
        var prior=ffv1GpuDiscovery;
        // Check DXGI on REC even if a Windows notification was missed. Share a refresh
        // already started by the timer, including the Vulkan query it started.
        bool verified=await RefreshGpuInventoryAsync();
        if(closingMain||Disposing||IsDisposed)return;
        if(prior==ffv1GpuDiscovery)
        {
            bool missing=prior?.IsCompletedSuccessfully==true&&!prior.Result.Any(d=>d.Key==key);
            // A failed DXGI read cannot certify an old index. Recheck Vulkan itself.
            StartFfv1GpuDiscovery(force:missing||!verified);
        }
        var current=ffv1GpuDiscovery;
        if(current is null||!(await current).Any(d=>d.Key==key))
            throw new IOException(L.T("ffv1.vulkanMissing",key.Split('|')[0]));
        if(gpuChangePending&&!await RefreshGpuInventoryAsync())throw new IOException(L.T("encoder.deviceDetecting"));
        if(current!=ffv1GpuDiscovery||!Ffv1VulkanDevices.IsCurrent(settings,current)||settings.Ffv1VulkanDevice!=key)
            throw new IOException(L.T("encoder.deviceDetecting"));
        if(FailedFfv1Device)throw new InvalidOperationException(L.T("ffv1.vulkanProbeFailed",CurrentDirectEncoder));
    }

    async Task<bool> CheckFfv1DeviceAsync(Task<Ffv1VulkanDevices.Device[]> discovery,Settings current,Ffv1VulkanDevices.Device device)
    {
        bool CurrentRun()=>!IsDisposed&&!Disposing&&ffv1GpuDiscovery==discovery;
        if(!CurrentRun()||unavailableFfv1Devices.Contains(device.Key))return false;
        if(checkedFfv1Devices.Contains(device.Key))return true;
        var probe=current.Snapshot();
        probe.Codec="FFV1";probe.EncodingMode="Direct";probe.DirectEncoder="Vulkan";probe.Container="mkv";
        probe.CaptureTarget="Rectangle";probe.Area=new(0,0,320,240);probe.Fps=30;probe.FixedFps=true;
        probe.Ffv1VulkanDevice=device.Key;probe.Ffv1Hdr=false;probe.Ffv1Slices=0;
        probe.Ffv1Coder=1;probe.Ffv1Context=0;probe.Ffv1Crc=true;probe.Ffv1GpuAsyncDepth=2;
        try{await Task.Run(()=>DirectEncoderOptions.Check(probe));}
        catch(InvalidOperationException error)
        {
            if(!CurrentRun())return false;
            unavailableFfv1Devices.Add(device.Key);
            System.Diagnostics.Debug.WriteLine(error);
            RefreshFfv1GpuChoices(discovery);
            return false;
        }
        if(!CurrentRun())return false;
        checkedFfv1Devices.Add(device.Key);
        return true;
    }

    void RefreshFfv1GpuChoices(Task<Ffv1VulkanDevices.Device[]> discovery)
    {
        if(!IsDisposed&&!Disposing&&ffv1GpuDiscovery==discovery&&S("Codec")=="FFV1")
        {
            UpdateEncoderChoice();
            RefreshPendingSettings();
            PollEncoderPreflight(immediate:true);
        }
    }

    void RefreshDirectEncoderChoices()
    {
        var box=(AppComboBox)inputs["DirectEncoder"];
        box.ItemEnabled=item=>item is EncoderChoice choice&&choice.Available&&GpuEncoderSelectable(choice.Id);
        box.KeepUnavailableSelection=item=>item is EncoderChoice {Id:"Vulkan"} choice&&
            settings.Ffv1Encoder=="Vulkan"&&settings.Ffv1VulkanDevice.Length>0&&
            (choice.DeviceKey is null||choice.DeviceKey==settings.Ffv1VulkanDevice);
        bool ffv1=S("Codec")=="FFV1";
        string set=ffv1?"FFV1":"Standard";
        var current=box.SelectedItem as EncoderChoice;
        string selected=current?.Id??"CPU";
        if((TargetBusy||preparingRecording)&&ffv1&&encoderChoiceSet==set&&selected=="Vulkan")return;
        if(encoderChoiceSet==set)
        {
            if(ffv1)
            {
                settings.Ffv1Encoder=Ffv1VulkanOptions.NormalizeEncoder(selected);
                if(current?.DeviceKey is { } key&&selected=="Vulkan")settings.Ffv1VulkanDevice=key;
            }
            else standardEncoderChoice=selected;
        }
        else if(encoderChoiceSet!="FFV1")standardEncoderChoice=selected=="Vulkan"?"CPU":selected;

        string target=ffv1?Ffv1VulkanOptions.NormalizeEncoder(settings.Ffv1Encoder):standardEncoderChoice;
        if(!GpuEncoderSelectable(target)&&!TargetBusy&&(ffv1?settings.Ffv1VulkanDevice.Length==0:!GpuInventoryVendorMatches(target,settings.DirectGpuDevice)))target="CPU";
        encoderChoiceSet=set;
        var choices=DirectEncoderChoices(ffv1);
        var desired=FindDirectEncoder(choices,target);
        if(!box.Items.Cast<EncoderChoice>().SequenceEqual(choices)||!Equals(current,desired))
            SetDirectEncoderChoices(box,choices,target);
        if(ffv1&&desired.Id=="Vulkan"&&desired.DeviceKey is { } deviceKey)settings.Ffv1VulkanDevice=deviceKey;
        if(!ffv1&&desired.DeviceKey is { } directGpu)settings.DirectGpuDevice=directGpu;
        box.Invalidate();
    }

    EncoderChoice FindDirectEncoder(EncoderChoice[] choices,string selected)
    {
        if(selected=="Vulkan")
            return choices.FirstOrDefault(choice=>choice.Id==selected&&choice.DeviceKey==settings.Ffv1VulkanDevice)
                ?? choices.FirstOrDefault(choice=>choice.Id==selected)??choices[0];
        return choices.FirstOrDefault(choice=>choice.Id==selected&&choice.DeviceKey==settings.DirectGpuDevice)
            ??choices.FirstOrDefault(choice=>choice.Id==selected&&(choice.Available||choice.DetectionPending))
            ??choices[0];
    }

    static bool GpuInventoryVendorMatches(string encoder,string deviceKey)=>encoder switch
    {
        "AMD"=>deviceKey.StartsWith("1002:",StringComparison.Ordinal),
        "NVIDIA"=>deviceKey.StartsWith("10DE:",StringComparison.Ordinal),
        "Intel"=>deviceKey.StartsWith("8086:",StringComparison.Ordinal),
        _=>false
    };

    EncoderChoice CurrentDirectEncoder=>(EncoderChoice)((ComboBox)inputs["DirectEncoder"]).SelectedItem!;
    bool WaitingForDirectGpu=>CurrentDirectEncoder.DetectionPending;
    bool FailedFfv1Device=>S("Codec")=="FFV1"&&CurrentDirectEncoder is {Id:"Vulkan",DeviceKey:{ } key}&&unavailableFfv1Devices.Contains(key);

    void ReadDirectEncoder(Settings target)
    {
        var choice=CurrentDirectEncoder;
        target.DirectEncoder=choice.Id;
        if(S("Codec")=="FFV1")return;
        if(choice.DeviceKey is { } key)target.DirectGpuDevice=key;
        else if(!GpuInventoryVendorMatches(choice.Id,target.DirectGpuDevice))target.DirectGpuDevice="";
    }

    void SetDirectEncoderChoices(AppComboBox box,EncoderChoice[] choices,string selected)
    {
        changingEncoderChoices=true;
        var enabled=box.ItemEnabled;
        box.ItemEnabled=null;
        box.BeginUpdate();
        try
        {
            box.Items.Clear();
            box.Items.AddRange(choices);
            box.SelectedItem=FindDirectEncoder(choices,selected);
        }
        finally{box.ItemEnabled=enabled;box.EndUpdate();changingEncoderChoices=false;}
    }
}
