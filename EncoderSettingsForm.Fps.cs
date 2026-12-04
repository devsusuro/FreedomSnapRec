namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal event Action<string>? TargetShortcutsRequested;
    TabPage fpsPage=null!;
    TextOverlayEditor FpsEditor=null!;
    readonly CheckBox FpsSuffix=new(){AutoSize=true};
    void InitializeFpsSettings()
    {
        FpsEditor=new TextOverlayEditor(settings.FpsOverlay,false){Dock=DockStyle.Left,Width=600,AutoScroll=true,Padding=new Padding(12)};
        var sample=new TextOverlayCanvas{Dock=DockStyle.Fill,ReferenceSize=settings.Area.Size};
        var header=new Panel{Dock=DockStyle.Top,Height=36};
        var description=new Label{Text=L.T("fps.description"),AutoSize=true,Font=new Font(Font,FontStyle.Bold)};
        var reset=ResetButton("fps",()=>{FpsEditor.LoadOptions(Settings.DefaultFpsOverlay);FpsSuffix.Checked=false;});
        header.Controls.AddRange([description,reset]);
        void ArrangeHeader()
        {
            const int edge=12,gap=8;
            reset.Size=reset.PreferredSize;
            reset.Location=new(Math.Max(edge,header.ClientSize.Width-edge-reset.Width-reset.Margin.Right-630),8+reset.Margin.Top);
            int textLeft=TextRenderer.MeasureText(description.Text,description.Font,Size.Empty,TextFormatFlags.SingleLine).Width+edge+gap<=reset.Left?edge:reset.Right+gap;
            description.MaximumSize=new(Math.Max(1,header.ClientSize.Width-textLeft-edge),0);
            description.Location=new(textLeft,reset.Top+Math.Max(0,(reset.Height-description.Height)/2));
            header.Height=Math.Max(description.Bottom,reset.Bottom+reset.Margin.Bottom);
        }
        header.ClientSizeChanged+=(_,_)=>ArrangeHeader();
        header.FontChanged+=(_,_)=>ArrangeHeader();
        fpsPage.Controls.Add(sample);fpsPage.Controls.Add(FpsEditor);fpsPage.Controls.Add(header);
        ArrangeHeader();
        FpsSuffix.Text=L.T("fps.suffix");FpsSuffix.Checked=settings.FpsShowSuffix;
        FpsEditor.Controls.Add(FpsSuffix);FpsEditor.Controls.SetChildIndex(FpsSuffix,0);
        void Update()=>sample.Options=FpsEditor.ReadOptions() with{Text=FpsOverlayMeter.Format(59.94,FpsSuffix.Checked)};
        FpsSuffix.CheckedChanged+=(_,_)=>Update();
        FpsEditor.Changed+=Update;sample.PositionChanged+=FpsEditor.SetPosition;sample.OptionsChanged+=FpsEditor.LoadOptions;
        AddTargetShortcutsButton(FpsEditor,"FpsDisplayKey");
        NumericInputBehavior.ChainEditors(FpsEditor);
        Update();
    }
}
