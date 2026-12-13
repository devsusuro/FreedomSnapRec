using System.Globalization;
namespace FreedomSnapRec;
internal static class EncodingSpeed
{
    internal static readonly string[] Named=["ultrafast","superfast","veryfast","faster","fast","medium","slow","slower","veryslow","placebo"];
    internal static readonly string[] Fields=new[]{nameof(Settings.X264Preset),nameof(Settings.X265Preset),nameof(Settings.KvazaarPreset),nameof(Settings.SvtAv1Preset),nameof(Settings.Rav1eSpeed),nameof(Settings.AomCpuUsed)}.Concat(GpuEncodingSpeed.Fields).ToArray();
    internal static string Default(string field)=>GpuEncodingSpeed.IsField(field)?GpuEncodingSpeed.Default(field):field switch{nameof(Settings.X264Preset) or nameof(Settings.X265Preset)=>"veryfast",nameof(Settings.Rav1eSpeed)=>"10",nameof(Settings.AomCpuUsed)=>"8",_=>"Default"};
    internal static string[] Choices(string field)=>GpuEncodingSpeed.IsField(field)?GpuEncodingSpeed.Choices(field):field switch
    {
        nameof(Settings.X264Preset) or nameof(Settings.X265Preset)=>Named,
        nameof(Settings.KvazaarPreset)=>new[]{"Default"}.Concat(Named).ToArray(),
        nameof(Settings.SvtAv1Preset)=>new[]{"Default"}.Concat(Enumerable.Range(0,12).Select(i=>i.ToString(CultureInfo.InvariantCulture))).ToArray(),
        nameof(Settings.Rav1eSpeed)=>Enumerable.Range(0,11).Select(i=>i.ToString(CultureInfo.InvariantCulture)).ToArray(),
        nameof(Settings.AomCpuUsed)=>Enumerable.Range(0,9).Select(i=>i.ToString(CultureInfo.InvariantCulture)).ToArray(),_=>[]
    };
    internal static string Normalize(string field,string? value)=>Choices(field).Contains(value,StringComparer.Ordinal)?value!:Default(field);
    internal static string Get(Settings s,string field)=>Normalize(field,(string?)typeof(Settings).GetField(field)!.GetValue(s));
    internal static void Set(Settings s,string field,string value)=>typeof(Settings).GetField(field)!.SetValue(s,Normalize(field,value));
    internal static void Copy(Settings from,Settings to){foreach(string field in Fields)Set(to,field,Get(from,field));}
    internal static string Identity(Settings s)=>string.Join('|',Fields.Select(f=>Get(s,f)));
    internal static string Svt(Settings s,bool conversion){string value=Get(s,nameof(Settings.SvtAv1Preset));return value=="Default"?conversion?"8":"10":value;}
    // Kvazaar parses presets in order. Put the preset before explicit QP/GOP settings.
    internal static string Kvazaar(Settings s,string explicitOptions)
    {
        // Kvazaar SIMD can crash FFmpeg (0xC0000005) with an access violation.
        // Override the preset for both live encoding and post-recording conversion.
        string value=Get(s,nameof(Settings.KvazaarPreset));
        string preset=value=="Default"?"":"preset="+value+",";
        return preset+explicitOptions+",cpuid=0";
    }
    internal static string? FieldFor(Settings s)
    {
        if(s.CaptureTarget is "Audio" or "Webcam")return null;
        if(GpuEncodingSpeed.FieldFor(s) is {} gpu)return gpu;
        bool cpu=s.EncodingMode=="Direct"&&s.DirectEncoder=="CPU";
        return s.Codec switch
        {
            "H264" when cpu&&H264SoftwareOptions.Normalize(s.H264SoftwareEncoder)=="x264"=>nameof(Settings.X264Preset),
            "HEVC" when cpu||s.EncodingMode=="Automatic"&&s.KeyframeInterval>0=>H265SoftwareOptions.Normalize(s.H265SoftwareEncoder)=="x265"?nameof(Settings.X265Preset):nameof(Settings.KvazaarPreset),
            "AV1" when cpu||s.EncodingMode=="Automatic"=>Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder) switch{"rav1e"=>nameof(Settings.Rav1eSpeed),"libaom-av1"=>nameof(Settings.AomCpuUsed),_=>nameof(Settings.SvtAv1Preset)},_=>null
        };
    }
}
internal sealed class EncodingSpeedEditor:FlowLayoutPanel
{
    readonly Settings draft;readonly string? field;readonly string initial;bool resetting;
    internal readonly ComboBox Choice=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal event Action? Changed;
    internal bool Modified=>this.field is not null&&EncodingSpeed.Get(draft,this.field)!=initial;
    internal EncodingSpeedEditor(Settings settings,HelpService help)
    {
        draft=settings;field=EncodingSpeed.FieldFor(settings);initial=field is null?"":EncodingSpeed.Get(settings,field);
        Width=555;Height=52;WrapContents=false;Margin=Padding.Empty;
        Controls.Add(new Label{Text=L.T("speed.balanceLabel"),Width=160,Height=44,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});Controls.Add(Choice);
        if(field is null){Choice.Items.Add(L.T("speed.unavailable"));Choice.SelectedIndex=0;Choice.Enabled=false;}
        else
        {
            foreach(string value in EncodingSpeed.Choices(field))Choice.Items.Add(new Item(value,Display(value)));
            SelectValue(initial);Choice.SelectedIndexChanged+=(_,_)=>{if(Choice.SelectedItem is Item item){EncodingSpeed.Set(draft,field,item.Id);if(!resetting)Changed?.Invoke();}};
        }
        help.Add(this,"encoding_speed",L.T("speed.balance"),L.T("encoding_speed.summary"));
    }
    string Display(string value)
    {
        if(GpuEncodingSpeed.IsField(field))return GpuEncodingSpeed.Display(field!,value);
        if(value=="Default")
            return L.T(field==nameof(Settings.SvtAv1Preset)?"speed.svtDefault":"speed.libraryDefault");
        if(field is nameof(Settings.Rav1eSpeed) or nameof(Settings.SvtAv1Preset) or nameof(Settings.AomCpuUsed))
            return value+(value==EncodingSpeed.Choices(field).Last()?L.T("speed.fastest"):value=="0"?L.T("speed.slowest"):"");
        return value+(value switch
        {
            "ultrafast"=>L.T("speed.fastest"),
            "medium"=>L.T("speed.middle"),
            "placebo"=>L.T("speed.slowest"),
            _=>""
        });
    }
    void SelectValue(string value){for(int i=0;i<Choice.Items.Count;i++)if(((Item)Choice.Items[i]!).Id==value){Choice.SelectedIndex=i;break;}}
    internal void ResetChoice(){if(field is null)return;resetting=true;try{SelectValue(EncodingSpeed.Default(field));}finally{resetting=false;}}
    internal void SetBusy(bool busy)=>Choice.Enabled=field is not null&&!busy;
    internal void Commit(Settings target)=>EncodingSpeed.Copy(draft,target);
    sealed record Item(string Id,string Display){public override string ToString()=>Display;}
}
