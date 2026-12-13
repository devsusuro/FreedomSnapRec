namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly Dictionary<string,AreaColorSwatch> AreaColorChoices=new();
    internal readonly Dictionary<string,LiveNumericUpDown[]> AreaColorChannels=new();
    internal Button ResetAreaColors=null!;
    internal AreaBorderColors ReadAreaColors()
    {
        // Reading Value commits text still being edited, including Save via Enter.
        foreach(var channels in AreaColorChannels.Values)foreach(var input in channels)_=input.Value;
        return new(AreaColorChoices["Idle"].Value,AreaColorChoices["Recording"].Value,AreaColorChoices["Saving"].Value,AreaColorChoices["Screenshot"].Value);
    }
    bool loadingAreaColors;
    void LoadAreaColors(AreaBorderColors colors)
    {
        loadingAreaColors=true;try{AreaColorChoices["Idle"].Value=colors.Idle;AreaColorChoices["Recording"].Value=colors.Recording;AreaColorChoices["Saving"].Value=colors.Saving;AreaColorChoices["Screenshot"].Value=colors.Screenshot;}finally{loadingAreaColors=false;}NotifyThemePreview();
    }
    void InitializeAreaColors(FlowLayoutPanel panel)
    {
        panel.Controls.Add(new Label{Text=L.T("areaColors.heading"),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,20,3,5)});
        panel.Controls.Add(new Label{Text=L.T("areaColors.description"),AutoSize=true,MaximumSize=new Size(540,0),Margin=new Padding(3,3,3,8)});
        foreach(string key in new[]{"Idle","Recording","Saving","Screenshot"})
        {
            var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(3,3,3,3)};
            var label=new Label{Text=L.T("areaColors."+key),Width=150,Height=32,TextAlign=ContentAlignment.MiddleLeft};
            var swatch=new AreaColorSwatch{AccessibleName=label.Text,Size=new Size(116,32)};row.Controls.Add(label);row.Controls.Add(swatch);
            var rgb=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};var channels=new LiveNumericUpDown[3];bool syncing=false;
            for(int i=0;i<3;i++)
            {
                string channel="RGB"[i].ToString();rgb.Controls.Add(new Label{Text=channel,AutoSize=true,Margin=new Padding(2,7,0,0)});
                var input=new LiveNumericUpDown{Minimum=0,Maximum=255,DecimalPlaces=0,Hexadecimal=false,Width=52,TextAlign=HorizontalAlignment.Right,Margin=new Padding(2,5,3,0),AccessibleName=label.Text+" "+channel};channels[i]=input;rgb.Controls.Add(input);
                input.ValueChanged+=(_,_)=>{if(syncing)return;syncing=true;try{swatch.Value=Color.FromArgb((int)channels[0].Value,(int)channels[1].Value,(int)channels[2].Value);}finally{syncing=false;}NotifyThemePreview();};
            }
            swatch.ValueChanged+=()=>
            {
                if(syncing)return;syncing=true;try{channels[0].Value=swatch.Value.R;channels[1].Value=swatch.Value.G;channels[2].Value=swatch.Value.B;}finally{syncing=false;}NotifyThemePreview();
            };
            row.Controls.Add(rgb);panel.Controls.Add(row);AreaColorChoices.Add(key,swatch);AreaColorChannels.Add(key,channels);
        }
        LoadAreaColors(settings.CaptureBorderColors);
        ResetAreaColors=new Button{Text=L.T("areaColors.reset"),AutoSize=true,Margin=new Padding(3,8,3,12)};ResetAreaColors.Click+=(_,_)=>LoadAreaColors(AreaBorderColors.Default);panel.Controls.Add(ResetAreaColors);
    }
}
internal sealed class AreaColorSwatch:Button
{
    Color value;
    bool displayRgb;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool DisplayRgb{get=>displayRgb;set{displayRgb=value;AccessibleDescription=DisplayColor;Invalidate();}}
    string DisplayColor=>displayRgb?$"RGB ({Value.R},{Value.G},{Value.B})":AreaBorderColors.Hex(Value);
    internal event Action? ValueChanged;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Color Value{get=>value;set{var next=Color.FromArgb(value.R,value.G,value.B);if(this.value.ToArgb()==next.ToArgb())return;this.value=next;AccessibleDescription=DisplayColor;Invalidate();ValueChanged?.Invoke();}}
    internal Func<Color,Color?>? ColorPicker=null;
    internal AreaColorSwatch()
    {
        Click+=(_,_)=>
        {
            Color? selected;
            if(ColorPicker is {} pick)selected=pick(Value);
            else{using var dialog=new ColorDialog{Color=Value,FullOpen=true};selected=dialog.ShowDialog(FindForm())==DialogResult.OK?dialog.Color:null;}
            if(selected is Color color)Value=color;
        };
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);var bounds=Rectangle.Inflate(ClientRectangle,-5,-5);using var brush=new SolidBrush(Value);e.Graphics.FillRectangle(brush,bounds);e.Graphics.DrawRectangle(Pens.DimGray,bounds);var text=Value.R*299+Value.G*587+Value.B*114>128000?Color.Black:Color.White;TextRenderer.DrawText(e.Graphics,DisplayColor,Font,bounds,text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
    }
}
