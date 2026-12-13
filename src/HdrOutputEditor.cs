namespace FreedomSnapRec;

internal sealed class HdrPlusTimingEditor : FlowLayoutPanel
{
    readonly Dictionary<string,RadioButton> choices=new();
    internal string Initial;
    internal string Value=>choices.FirstOrDefault(item=>item.Value.Checked).Key??HdrOutputOptions.After;

    internal HdrPlusTimingEditor(string timing)
    {
        AutoSize=true;WrapContents=false;Margin=new Padding(3,3,3,3);
        Controls.Add(new Label{Text=L.T("hdr.plus.timing"),AutoSize=true,Margin=new Padding(0,8,6,0)});
        foreach(string id in new[]{HdrOutputOptions.After,HdrOutputOptions.Analyze,HdrOutputOptions.Live})
        {
            var button=HdrOutputEditor.Choice(L.T("hdr.plus."+id));
            choices.Add(id,button);Controls.Add(button);
        }
        Initial=HdrOutputOptions.Timing(timing);
        choices[Initial].Checked=true;
    }

    internal void Set(string timing)=>choices[HdrOutputOptions.Timing(timing)].Checked=true;
    internal void UpdateShared(string timing)
    {
        if(Value==Initial)Set(timing);
        Initial=HdrOutputOptions.Timing(timing);
    }
}

internal sealed class HdrOutputEditor
{
    readonly RadioButton hdr10=Choice("HDR10"),hlg=Choice("HLG"),noPlus=Choice(L.T("hdr.plus.none")),plus=Choice("HDR10+");
    readonly string codec;
    internal readonly FlowLayoutPanel Format,Plus;
    internal readonly HdrPlusTimingEditor Timing;
    internal event Action? Changed;

    internal HdrOutputEditor(Settings settings)
    {
        codec=settings.Codec;
        Format=Row("hdr.output.format",hdr10,hlg);
        Plus=Row("hdr.plus.output",noPlus,plus);
        Timing=new(HdrOutputOptions.EffectiveTiming(settings));
        var preference=HdrOutputOptions.Preference(settings);
        hdr10.Checked=!preference.Hlg;hlg.Checked=preference.Hlg;
        plus.Checked=preference.Plus;noPlus.Checked=!plus.Checked;
        foreach(var button in new[]{hdr10,hlg,noPlus,plus})
            button.CheckedChanged+=(_,_)=>{if(button.Checked)Changed?.Invoke();};
    }

    internal void AddFormatRows(FlowLayoutPanel body)
    {
        body.Controls.AddRange([Format,Plus,Timing]);
    }

    internal void Refresh(Settings draft,bool busy)
    {
        bool hdr=HdrRecordingOptions.Enabled(draft);
        bool game=hdr&&draft.CaptureTarget=="GameWindow"&&draft.Codec=="HEVC";
        bool supportsHlg=HdrOutputOptions.SupportsHlg(draft), supportsPlus=HdrOutputOptions.SupportsPlus(draft);
        Format.Visible=hdr&&(supportsHlg||game);
        Format.Enabled=!busy;
        hlg.Enabled=!busy&&supportsHlg;
        Plus.Visible=hdr&&(supportsPlus||game)&&!HdrOutputOptions.Hlg(draft);
        Plus.Enabled=!busy;
        plus.Enabled=HdrOutputOptions.CanRecordPlus(draft);
        Timing.Visible=hdr&&supportsPlus;
        Timing.Enabled=!busy&&HdrOutputOptions.Plus(draft)&&HdrOutputOptions.CanRecordPlus(draft);
    }

    internal void ApplyFormat(Settings draft)
    {
        HdrOutputOptions.SetPreference(draft,codec,hlg.Checked,plus.Checked);
        draft.Hdr10PlusTiming=Timing.Value;
    }

    internal void Reset()
    {
        hdr10.Checked=true;noPlus.Checked=true;Timing.Set(HdrOutputOptions.After);
    }

    internal static RadioButton Choice(string text)=>new(){Text=text,Appearance=Appearance.Button,AutoSize=true,
        TextAlign=ContentAlignment.MiddleCenter,MinimumSize=new Size(65,30),Margin=new Padding(1,2,3,2)};

    static FlowLayoutPanel Row(string key,params RadioButton[] buttons)
    {
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(3,3,3,3)};
        row.Controls.Add(new Label{Text=L.T(key),Width=153,Height=34,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty});
        row.Controls.AddRange(buttons);
        return row;
    }
}
