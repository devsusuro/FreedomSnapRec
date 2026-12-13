namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal event Action<string>? TargetShortcutsRequested;
    TabPage fpsPage=null!;
    TextOverlayEditor FpsEditor=null!;
    readonly CheckBox FpsSuffix=new(){AutoSize=true};
    void InitializeFpsSettings()
    {
        FpsEditor=new TextOverlayEditor(settings.FpsOverlay,false){Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(12,4,12,12)};
        var sample=new TextOverlayCanvas{Dock=DockStyle.Fill,ReferenceSize=settings.Area.Size};
        var editorHost=new Panel{Dock=DockStyle.Left,Width=600};
        var header=new Panel{Dock=DockStyle.Top,Height=36};
        var description=new Label{Text=L.T("fps.description"),AutoSize=true,Font=new Font(Font,FontStyle.Bold)};
        var reset=ResetButton("fps",()=>{FpsEditor.LoadOptions(Settings.DefaultFpsOverlay);FpsSuffix.Checked=false;});
        header.Controls.AddRange([description,reset]);
        void ArrangeHeader()
        {
            const int edge=12,gap=8;
            reset.Size=reset.PreferredSize;
            int previousLeft=Math.Max(edge,fpsPage.ClientSize.Width-edge-reset.Width-reset.Margin.Right-630);
            reset.Location=new(Math.Clamp(previousLeft-10,0,Math.Max(0,header.ClientSize.Width-reset.Width)),6);
            int textLeft=TextRenderer.MeasureText(description.Text,description.Font,Size.Empty,TextFormatFlags.SingleLine).Width+edge+gap<=reset.Left?edge:reset.Right+gap;
            description.MaximumSize=new(Math.Max(1,header.ClientSize.Width-textLeft-edge),0);
            description.Location=new(textLeft,Math.Max(0,(reset.Height-description.Height)/2));
            header.Height=Math.Max(description.Bottom,reset.Bottom+reset.Margin.Bottom);
        }
        header.ClientSizeChanged+=(_,_)=>ArrangeHeader();
        header.FontChanged+=(_,_)=>ArrangeHeader();
        fpsPage.ClientSizeChanged+=(_,_)=>ArrangeHeader();
        editorHost.Controls.Add(FpsEditor);editorHost.Controls.Add(header);
        fpsPage.Controls.Add(sample);fpsPage.Controls.Add(editorHost);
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
