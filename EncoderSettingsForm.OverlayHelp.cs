namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    void AddTargetShortcutsButton(Control container,string key)
    {
        var button=new Button{Name="targetShortcutsButton",Text=L.T("targetKeys.button"),AutoSize=true,MinimumSize=new Size(0,34),MaximumSize=new Size(0,34),Margin=new Padding(3,6,3,9)};
        button.Click+=(_,_)=>TargetShortcutsRequested?.Invoke(key);
        container.Controls.Add(button);
    }
    void AddOverlayDisplayHelp(Control container,CheckBox display,string topic)
    {
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};
        display.Margin=new Padding(3,7,3,3);
        row.Controls.Add(display);
        help.Add(row,topic,display.Text,L.T(topic+".help"));
        container.Controls.Add(row);
    }
    void AddOverlayShortcutHelp(FlowLayoutPanel row,HotkeyBox box,Button clear)
    {
        int available=Math.Min(570,(row.Parent?.Width??630)-(row.Parent?.Padding.Horizontal??0)-SystemInformation.VerticalScrollBarWidth-row.Margin.Horizontal);
        row.WrapContents=false;row.MaximumSize=new Size(available,0);
        var caption=row.Controls.OfType<Label>().Single();caption.Margin=new Padding(0,3,1,3);caption.AutoSize=true;
        clear.AutoSize=false;clear.Size=new Size(TextRenderer.MeasureText(clear.Text,Font).Width+16,28);clear.Margin=new Padding(2,1,2,1);
        box.Margin=new Padding(2,3,2,3);
        help.Add(row,"overlay_display",L.T("webcam.previewKey"),L.T("overlay.displayHelp"));
        int others=caption.PreferredWidth+caption.Margin.Horizontal+clear.Width+clear.Margin.Horizontal+34+box.Margin.Horizontal;
        box.Width=Math.Clamp(available-others,120,160);
    }
}
