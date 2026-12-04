namespace FreedomSnapRec;
internal static class Av1AmdOptions
{
    internal static readonly string[] Qualities=["speed","balanced","quality"];
    // The high-quality usage families failed 10-bit initialization on the tested driver.
    // Keep these distinct from the independently validated quality presets.
    internal static readonly string[] Usages=["Default","transcoding","lowlatency","ultralowlatency"];
    internal static bool Uses(Settings s)=>s.Codec=="AV1"&&s.EncodingMode=="Direct"&&s.DirectEncoder=="AMD"&&s.CaptureTarget is not ("Audio" or "Webcam");
    internal static string Quality(string v)=>Qualities.Contains(v)?v:"balanced";
    internal static string Usage(string v)=>Usages.Contains(v)?v:"Default";
    internal static int Depth(int v)=>v is >=1 and <=42?v:16;
    internal static string Identity(Settings s)=>$"{Quality(s.Av1AmdQuality)}|{Usage(s.Av1AmdUsage)}|{Depth(s.Av1AmdAsyncDepth)}";
    internal static void Copy(Settings a,Settings b){b.Av1AmdQuality=Quality(a.Av1AmdQuality);b.Av1AmdUsage=Usage(a.Av1AmdUsage);b.Av1AmdAsyncDepth=Depth(a.Av1AmdAsyncDepth);}
    internal static void Apply(List<string> args,Settings s)
    {
        if(!Uses(s))return;
        if(Usage(s.Av1AmdUsage)!="Default")args.AddRange(["-usage",Usage(s.Av1AmdUsage)]);
        if(Depth(s.Av1AmdAsyncDepth)!=16)args.AddRange(["-async_depth",Depth(s.Av1AmdAsyncDepth).ToString()]);
        if(s.Av1BitDepth==10){int pixel=args.IndexOf("-pix_fmt");if(pixel<0)args.AddRange(["-pix_fmt","p010le"]);else args[pixel+1]="p010le";args.AddRange(["-bitdepth","10"]);}
    }
}
internal sealed class Av1AmdEditor:FlowLayoutPanel
{
    readonly Settings config;bool syncing;
    internal readonly ComboBox Quality=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285},Usage=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly FlowLayoutPanel QualityRow;
    internal readonly LiveNumericUpDown Depth=new(){Width=90,Minimum=1,Maximum=42};
    internal readonly Label Notice=new(){AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(0,5,0,8)};
    internal event Action? Changed;
    internal Av1AmdEditor(Settings s,HelpService help)
    {
        config=s;Width=555;AutoSize=true;FlowDirection=FlowDirection.TopDown;WrapContents=false;Margin=Padding.Empty;
        FlowLayoutPanel Row(string key,string topic,Control input){var row=new FlowLayoutPanel{Width=555,Height=52,WrapContents=false,Margin=Padding.Empty};row.Controls.Add(new Label{Text=L.T(key=="speed.balance"?"speed.balanceLabel":key),Width=160,Height=44,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});row.Controls.Add(input);help.Add(row,topic,L.T(key),L.T(topic+".summary"));return row;}
        foreach(string q in Av1AmdOptions.Qualities)Quality.Items.Add(new Item(q,GpuEncodingSpeed.Display(nameof(Settings.Av1AmdQuality),q)));
        foreach(string u in Av1AmdOptions.Usages)Usage.Items.Add(new Item(u,u=="Default"?L.T("speed.libraryDefault"):L.T("amf.usage."+u)));
        QualityRow=Row("speed.balance","av1_amf_quality",Quality);
        Controls.Add(QualityRow);
        Controls.Add(Row("amf.usage","av1_amf_usage",Usage));
        Controls.Add(Row("gpu.asyncDepth","av1_amf_depth",Depth));
        // Numeric controls have a different native height than the combo boxes.
        void CenterDepth(){var margin=Depth.Margin;int top=Math.Max(0,(44-Depth.Height)/2);if(margin.Top!=top)Depth.Margin=new Padding(margin.Left,top,margin.Right,margin.Bottom);}
        Depth.SizeChanged+=(_,_)=>CenterDepth();CenterDepth();
        Notice.Text=L.T("amf.phase");Controls.Add(Notice);
        LoadValues();Quality.SelectedIndexChanged+=(_,_)=>Change();Usage.SelectedIndexChanged+=(_,_)=>Change();Depth.ValueChanged+=(_,_)=>Change();
    }
    void Change(){if(syncing)return;config.Av1AmdQuality=((Item)Quality.SelectedItem!).Id;config.Av1AmdUsage=((Item)Usage.SelectedItem!).Id;config.Av1AmdAsyncDepth=(int)Depth.Value;Changed?.Invoke();}
    void LoadValues(){syncing=true;try{Select(Quality,Av1AmdOptions.Quality(config.Av1AmdQuality));Select(Usage,Av1AmdOptions.Usage(config.Av1AmdUsage));Depth.Value=Av1AmdOptions.Depth(config.Av1AmdAsyncDepth);}finally{syncing=false;}}
    static void Select(ComboBox c,string id){for(int i=0;i<c.Items.Count;i++)if(((Item)c.Items[i]!).Id==id){c.SelectedIndex=i;return;}}
    internal void Reset(){config.Av1AmdQuality="balanced";config.Av1AmdUsage="Default";config.Av1AmdAsyncDepth=16;LoadValues();}
    internal void SetBusy(bool busy)=>Quality.Enabled=Usage.Enabled=Depth.Enabled=!busy;
    internal void Commit(Settings target)=>Av1AmdOptions.Copy(config,target);
    sealed record Item(string Id,string Text){public override string ToString()=>Text;}
}
