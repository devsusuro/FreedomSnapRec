namespace FreedomSnapRec;

internal sealed partial class EncoderSettingsForm
{
    readonly Dictionary<string,FlowLayoutPanel> recordingOptionRows=new();
    readonly Dictionary<string,(Func<int> Value,Func<bool> Enabled,Action<int> Select)> recordingOptionBindings=new();

    internal void BindRecordingOption(string key,SourceToggle source)
    {
        recordingOptionBindings.Add(key,(()=>source.Checked?1:0,()=>source.Enabled,value=>source.Checked=value==1));
        void Refresh(object? sender,EventArgs e)=>RefreshRecordingOption(key);
        source.CheckedChanged+=Refresh;
        source.EnabledChanged+=Refresh;
        Disposed+=(_,_)=>{source.CheckedChanged-=Refresh;source.EnabledChanged-=Refresh;};
        RefreshRecordingOption(key);
    }

    internal void BindFpsRecordingOption(Func<int> value,Action<int> select)
    {
        recordingOptionBindings.Add(nameof(Settings.FpsDisplayMode),(value,()=>true,select));
        RefreshRecordingOption(nameof(Settings.FpsDisplayMode));
    }

    void InitializeRecordingOptions()
    {
        (int Value,string Text)[] onOff=[(1,"ON"),(0,"OFF")];
        AddRecordingOption(webcamPage,"Webcam",L.T("webcam.button"),settings.Webcam?1:0,onOff);
        AddRecordingOption(TabResetButtons["mouse"].Parent!,"Cursor",SourceToggle.DisplayTitle("Cursor","ui.038"),settings.Cursor?1:0,onOff);
        AddRecordingOption(TextEditor.Parent!,"TextOverlay",SourceToggle.DisplayTitle("TextOverlay","text.include"),settings.TextOverlayEnabled?1:0,onOff);
        var fpsHost=FpsEditor.Parent!;
        var fpsOption=AddRecordingOption(fpsHost,nameof(Settings.FpsDisplayMode),L.T("fps.recordingHint"),settings.FpsDisplayMode,
            [(0,L.T("fps.optionOff")),(1,L.T("fps.optionDisplay")),(2,L.T("fps.mode2"))]);
        fpsHost.Controls.SetChildIndex(fpsOption,fpsHost.Controls.GetChildIndex(FpsEditor)+1);
        AddRecordingOption(DrawingPage,"Drawing",SourceToggle.DisplayTitle("Drawing","draw.include"),settings.DrawingEnabled?1:0,onOff);
    }

    FlowLayoutPanel AddRecordingOption(Control host,string key,string title,int initial,(int Value,string Text)[] choices)
    {
        var row=new FlowLayoutPanel
        {
            Name=key+"RecordingOptions",Dock=DockStyle.Top,AutoSize=true,WrapContents=false,
            FlowDirection=FlowDirection.LeftToRight,Padding=new Padding(12,4,8,4)
        };
        row.Controls.Add(new Label{Text=title,AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(0,3,10,3)});
        int width=Math.Max(60,choices.Max(choice=>TextRenderer.MeasureText(choice.Text,Font).Width)+22);
        foreach(var (value,text) in choices)
        {
            var option=new RadioButton
            {
                Name=key+"RecordingOption"+value,Tag=value,Text=text,Checked=value==initial,TabStop=value==initial,
                Appearance=Appearance.Button,TextAlign=ContentAlignment.MiddleCenter,
                AutoCheck=false,Size=new Size(width,30),AccessibleName=title+" "+text
            };
            option.Click+=(_,_)=>
            {
                if(!RecordingBusy&&recordingOptionBindings.TryGetValue(key,out var binding)&&binding.Enabled()&&binding.Value()!=value)
                    binding.Select(value);
                RefreshRecordingOption(key);
            };
            row.Controls.Add(option);
        }
        recordingOptionRows.Add(key,row);
        host.Controls.Add(row);
        RefreshRecordingOption(key);
        return row;
    }

    internal void RefreshRecordingOption(string key)
    {
        if(IsDisposed||Disposing||!recordingOptionRows.TryGetValue(key,out var row))return;
        bool bound=recordingOptionBindings.TryGetValue(key,out var binding);
        row.Enabled=bound&&binding.Enabled();
        if(!bound)return;
        int value=binding.Value();
        foreach(var option in row.Controls.OfType<RadioButton>())
        {
            bool selected=(int)option.Tag! == value;
            option.Checked=selected;
            option.TabStop=selected;
        }
    }
}
