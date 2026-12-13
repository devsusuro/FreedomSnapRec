using System.Text.Json;
namespace FreedomSnapRec;
// Immutable, independent per-encoder preferences; absent INI entries keep the old command line.
internal sealed record Av1Tune(bool LowLatency=false,bool Screen=false,string Tune="Default",int Columns=0,int Rows=0,bool? RowMt=null);
internal static class Av1Tuning
{
    internal static readonly string[] Fields=[nameof(Settings.SvtAv1Tuning),nameof(Settings.Rav1eTuning),nameof(Settings.AomTuning)];
    internal static string Field(Settings s)=>Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder) switch{"rav1e"=>Fields[1],"libaom-av1"=>Fields[2],_=>Fields[0]};
    internal static string[] Tunes(Settings s)=>Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder) switch{"rav1e"=>["Default","psychovisual","psnr"],"libaom-av1"=>["Default","psnr","ssim"],_=>["Default","vq","psnr","ssim"]};
    internal static bool Count(int n)=>n is 0 or 1 or 2 or 4 or 8;
    internal static Av1Tune Read(Settings s)
    {
        Av1Tune v;try{v=JsonSerializer.Deserialize<Av1Tune>((string)typeof(Settings).GetField(Field(s))!.GetValue(s)!)??new();}catch{v=new();}
        return v with{Tune=Tunes(s).Contains(v.Tune)?v.Tune:"Default",Columns=Count(v.Columns)?v.Columns:0,Rows=Count(v.Rows)?v.Rows:0};
    }
    internal static void Set(Settings s,Av1Tune value)=>typeof(Settings).GetField(Field(s))!.SetValue(s,JsonSerializer.Serialize(value));
    internal static void Copy(Settings a,Settings b){foreach(string f in Fields)typeof(Settings).GetField(f)!.SetValue(b,typeof(Settings).GetField(f)!.GetValue(a));}
    internal static string Identity(Settings s)=>string.Join('|',Fields.Select(f=>(string)typeof(Settings).GetField(f)!.GetValue(s)!));
    internal static bool Software(Settings s)=>s.CaptureTarget is not ("Audio" or "Webcam")&&(s.EncodingMode=="Automatic"||s.EncodingMode=="Direct"&&s.DirectEncoder=="CPU");
    internal static bool ScreenAvailable(Settings s,bool conversion=false)=>Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder) switch{"libaom-av1"=>true,"SVT-AV1"=>int.Parse(EncodingSpeed.Svt(s,conversion))<=8,_=>false};
    internal static void Apply(List<string> a,Settings s,bool conversion)
    {
        var v=Read(s);string encoder=Av1SoftwareOptions.Normalize(s.Av1SoftwareEncoder);var size=RecordingPadding.EncodedSize(s.Area.Size);
        if(v.Columns>0&&v.Columns>Math.Max(1,size.Width/64)||v.Rows>0&&v.Rows>Math.Max(1,size.Height/64))throw new InvalidOperationException(L.T("tiles.tooSmall"));
        // A single zero keeps automatic sizing; when only one direction is specified use one tile in the other.
        int cols=Math.Max(1,v.Columns),rows=Math.Max(1,v.Rows);bool tiles=v.Columns>0||v.Rows>0;
        int Log(int n)=>(int)Math.Log2(n);
        if(encoder=="SVT-AV1")
        {
            var p=new List<string>();if(v.LowLatency)p.Add("pred-struct=1:lookahead=0:enable-tf=0");if(v.Screen&&ScreenAvailable(s,conversion))p.Add("scm=1");
            string tune=v.LowLatency?"psnr":v.Tune;if(tune!="Default")p.Add("tune="+(tune switch{"vq"=>0,"ssim"=>2,_=>1}));if(tiles)p.Add($"tile-columns={Log(cols)}:tile-rows={Log(rows)}");if(p.Count>0)a.AddRange(["-svtav1-params",string.Join(':',p)]);
        }
        else if(encoder=="rav1e")
        {
            var p=new List<string>();if(v.LowLatency)p.Add("low_latency=true");if(v.Tune!="Default")p.Add("tune="+v.Tune);if(p.Count>0)a.AddRange(["-rav1e-params",string.Join(':',p)]);
            if(tiles)a.AddRange(["-tile-columns",cols.ToString(),"-tile-rows",rows.ToString()]);
        }
        else
        {
            if(v.LowLatency)a.AddRange(["-usage","realtime","-lag-in-frames","0"]);if(v.Screen)a.AddRange(["-aom-params","tune-content=screen"]);if(v.Tune!="Default")a.AddRange(["-tune",v.Tune]);
            if(tiles)a.AddRange(["-tiles",$"{cols}x{rows}"]);if(v.RowMt.HasValue)a.AddRange(["-row-mt",v.RowMt.Value?"1":"0"]);
        }
    }
}
internal sealed class Av1TuningEditor:FlowLayoutPanel
{
    readonly Settings config;readonly CheckBox low=new(){AutoSize=true},screen=new(){AutoSize=true};
    readonly FlowLayoutPanel rowMt=new(){AutoSize=true,WrapContents=false,Margin=Padding.Empty};
    readonly RadioButton rowOn=new(){Appearance=Appearance.Button,AutoSize=true},rowAuto=new(){Appearance=Appearance.Button,AutoSize=true},rowOff=new(){Appearance=Appearance.Button,AutoSize=true};
    internal readonly ComboBox Tune=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285},Columns=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285},Rows=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal readonly Label Notice=new(){AutoSize=true,MaximumSize=new Size(555,0)};bool busy,syncing;
    internal event Action? Changed;
    internal Av1TuningEditor(Settings s,HelpService help)
    {
        config=s;Width=555;AutoSize=true;FlowDirection=FlowDirection.TopDown;WrapContents=false;Margin=Padding.Empty;
        void Row(string key,Control input,string topic){var r=new FlowLayoutPanel{Width=555,Height=43,WrapContents=false,Margin=Padding.Empty};r.Controls.Add(new Label{Text=L.T(key),Width=160,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});r.Controls.Add(input);help.Add(r,topic,L.T(key),L.T(topic+".summary"));Controls.Add(r);}
        low.Text=screen.Text=L.T("tuning.enabled");rowOn.Text=L.T("tuning.rowOn");rowAuto.Text=L.T("tuning.rowAuto");rowOff.Text=L.T("tuning.rowOff");rowMt.Controls.AddRange([rowOn,rowAuto,rowOff]);
        foreach(string t in Av1Tuning.Tunes(s))Tune.Items.Add(new Choice(t,t=="Default"?L.T("speed.libraryDefault"):t));
        foreach(var c in new[]{Columns,Rows})foreach(int n in new[]{0,1,2,4,8})c.Items.Add(new Choice(n.ToString(),n==0?L.T("tiles.auto"):n.ToString()));
        Row("tuning.low",low,"av1_latency");Row("tuning.screen",screen,"av1_screen");Row("tuning.tune",Tune,"av1_tune");Row("tiles.columns",Columns,"av1_tiles");Row("tiles.rows",Rows,"av1_tiles");Row("vp9.rowMt",rowMt,"av1_tiles");Controls.Add(Notice);
        LoadValues();
        foreach(var c in new[]{low,screen})c.CheckStateChanged+=(_,_)=>Change();foreach(var c in new[]{rowOn,rowAuto,rowOff})c.CheckedChanged+=(_,_)=>{if(c.Checked)Change();};foreach(var c in new[]{Tune,Columns,Rows})c.SelectedIndexChanged+=(_,_)=>Change();
        RefreshAvailability();
    }
    void Change(){if(syncing)return;Av1Tuning.Set(config,new(low.Checked,screen.Checked,Tune.Enabled?((Choice)Tune.SelectedItem!).Id:Av1Tuning.Read(config).Tune,int.Parse(((Choice)Columns.SelectedItem!).Id),int.Parse(((Choice)Rows.SelectedItem!).Id),rowAuto.Checked?null:rowOn.Checked));RefreshAvailability();Changed?.Invoke();}
    void LoadValues(){syncing=true;try{var v=Av1Tuning.Read(config);low.Checked=v.LowLatency;screen.Checked=v.Screen;rowOn.Checked=v.RowMt==true;rowAuto.Checked=v.RowMt is null;rowOff.Checked=v.RowMt==false;Select(Tune,v.Tune);Select(Columns,v.Columns.ToString());Select(Rows,v.Rows.ToString());}finally{syncing=false;}}
    static void Select(ComboBox c,string id){for(int i=0;i<c.Items.Count;i++)if(((Choice)c.Items[i]!).Id==id){c.SelectedIndex=i;return;}}
    internal void Reset(){Av1Tuning.Set(config,new());LoadValues();RefreshAvailability();}
    internal void SetBusy(bool value){busy=value;RefreshAvailability();}
    internal void RefreshAvailability()
    {
        bool software=Av1Tuning.Software(config),svtLow=Av1SoftwareOptions.Normalize(config.Av1SoftwareEncoder)=="SVT-AV1"&&low.Checked;low.Enabled=Columns.Enabled=Rows.Enabled=!busy&&software;Tune.Enabled=!busy&&software&&!svtLow;screen.Enabled=!busy&&software&&Av1Tuning.ScreenAvailable(config,config.EncodingMode=="Automatic");rowMt.Enabled=!busy&&software&&Av1SoftwareOptions.Normalize(config.Av1SoftwareEncoder)=="libaom-av1";
        bool previous=syncing;syncing=true;try{Select(Tune,svtLow?"psnr":Av1Tuning.Read(config).Tune);}finally{syncing=previous;}
        Notice.Text=!software?L.T("tuning.softwareOnly"):Av1SoftwareOptions.Normalize(config.Av1SoftwareEncoder)=="SVT-AV1"&&!screen.Enabled?L.T("tuning.svtScreen"):Av1SoftwareOptions.Normalize(config.Av1SoftwareEncoder)=="rav1e"?L.T("tuning.ravScreen"):"";
        if(software&&svtLow)Notice.Text+=(Notice.Text.Length>0?"\n":"")+L.T("tuning.svtLowTune");
    }
    internal void Commit(Settings target)=>Av1Tuning.Copy(config,target);
    sealed record Choice(string Id,string Text){public override string ToString()=>Text;}
}
