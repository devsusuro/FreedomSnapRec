namespace FreedomSnapRec;
internal static class GpuEncodingSpeed
{
    internal static readonly string[] Fields=[nameof(Settings.H264AmdPreset),nameof(Settings.H265AmdPreset),nameof(Settings.Av1AmdQuality),nameof(Settings.H264NvidiaPreset),nameof(Settings.H265NvidiaPreset),nameof(Settings.Av1NvidiaPreset),nameof(Settings.H264IntelPreset),nameof(Settings.H265IntelPreset),nameof(Settings.Av1IntelPreset)];
    internal static bool IsField(string? field)=>field is not null&&Fields.Contains(field);
    internal static string[] Choices(string field)=>field.Contains("Amd")?["speed","balanced","quality"]:field.Contains("Nvidia")?["p1","p2","p3","p4","p5","p6","p7"]:["veryfast","medium","slow"];
    internal static string Default(string field)=>field.Contains("Nvidia")?"p4":Choices(field)[1];
    internal static string? FieldFor(Settings s)
    {
        if(s.EncodingMode!="Direct"||s.CaptureTarget is "Audio" or "Webcam")return null;
        return Field(s.Codec,s.DirectEncoder);
    }
    internal static string? Field(string codec,string vendor)=> (codec,vendor) switch
    {
        ("H264","AMD")=>Fields[0],("HEVC","AMD")=>Fields[1],("AV1","AMD")=>Fields[2],
        ("H264","NVIDIA")=>Fields[3],("HEVC","NVIDIA")=>Fields[4],("AV1","NVIDIA")=>Fields[5],
        ("H264","Intel")=>Fields[6],("HEVC","Intel")=>Fields[7],("AV1","Intel")=>Fields[8],_=>null
    };
    internal static string GetFor(Settings s,string codec,string vendor)=>Field(codec,vendor) is {} f?EncodingSpeed.Get(s,f):"";
    internal static string Display(string field,string value)
    {
        if(field.Contains("Nvidia"))
        {
            string? label=value switch{"p2"=>"gpuPreset.speed","p4"=>"gpuPreset.balanced","p6"=>"gpuPreset.efficiency",_=>null};
            string preset=value.ToUpperInvariant();
            return label is null?preset:L.T(label)+" ("+preset+")";
        }
        int index=Array.IndexOf(Choices(field),value);
        return L.T(index==0?"gpuPreset.speed":index==2?"gpuPreset.efficiency":"gpuPreset.balanced")+" ("+value+")";
    }
    internal static void Apply(List<string> args,Settings s)
    {
        if(FieldFor(s) is not {} field)return;
        string key=s.DirectEncoder=="AMD"?"-quality":"-preset",value=EncodingSpeed.Get(s,field);int index=args.IndexOf(key);
        if(index<0)args.AddRange([key,value]);else args[index+1]=value;
    }
}
