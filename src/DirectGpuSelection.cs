namespace FreedomSnapRec;

internal static class DirectGpuSelection
{
    internal static List<string> Apply(List<string> args,Settings settings)
    {
        if(settings.EncodingMode!="Direct"||settings.DirectGpuDevice.Length==0||
            settings.DirectEncoder is not ("AMD" or "NVIDIA" or "Intel"))return args;

        var detection=GpuInventory.Detection;
        if(!detection.IsCompletedSuccessfully)
            throw new InvalidOperationException(L.T("encoder.deviceDetecting"));

        var adapter=detection.Result.Adapters.FirstOrDefault(item=>
            item.Id==settings.DirectGpuDevice&&item.Encoder==settings.DirectEncoder);
        if(adapter is null)throw new InvalidOperationException(L.T("encoder.deviceUnavailable",settings.DirectEncoder,settings.DirectGpuDevice));

        string device=settings.DirectEncoder=="Intel"
            ?$"qsv=rrencode:hw,child_device={adapter.Index},child_device_type=d3d11va"
            :$"d3d11va=rrencode:{adapter.Index}";
        args.InsertRange(0,["-init_hw_device",device,"-filter_hw_device","rrencode"]);
        return args;
    }
}
