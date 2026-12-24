namespace FreedomSnapRec;
public sealed partial class MainForm
{
    const int EncodingButtonTopExtension=3;
    const int OptionalEncodingRowOffset=6;
    readonly Label audioModeNotice=new(){Height=34,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty,UseMnemonic=false};
    Panel? encodingOptionsPanel;
    Button? encodingHelp,hardwareHelp;
    int encodingOptionsVerticalSpacing;
    void InitializeAudioModeNotice()
    {
        var oldHardware=inputs["Hardware"].Parent!;var oldMode=automatic.Parent!;
        int index=panel.Controls.GetChildIndex(oldMode);
        encodingHelp=oldMode.Controls.OfType<Button>().Single();hardwareHelp=oldHardware.Controls.OfType<Button>().Single();
        var label=oldMode.Controls.OfType<Label>().Single();label.Location=Point.Empty;label.Name="encodingModeLabel";
        var encoderRow=inputs["DirectEncoder"].Parent!;
        var encoderMargin=encoderRow.Margin;
        // Use the existing space around this row so the codec and direct encoder stay in place.
        encodingOptionsVerticalSpacing=EncodingButtonTopExtension+oldHardware.Margin.Bottom+encoderMargin.Top;
        encoderRow.Margin=new Padding(encoderMargin.Left,0,encoderMargin.Right,encoderMargin.Bottom);
        var row=new Panel{Width=570,Height=68,Margin=new Padding(oldMode.Margin.Left,oldMode.Margin.Top-EncodingButtonTopExtension,oldMode.Margin.Right,0)};
        var noticeFont=new Font(Font.FontFamily,16,FontStyle.Bold);audioModeNotice.Font=noticeFont;audioModeNotice.Disposed+=(s,e)=>noticeFont.Dispose();
        row.Controls.AddRange([label,direct,automatic,encodingHelp,inputs["Hardware"],hardwareHelp,audioModeNotice]);
        var hardware=(CheckBox)inputs["Hardware"];hardware.AutoSize=false;hardware.UseCompatibleTextRendering=true;hardware.TextAlign=ContentAlignment.MiddleLeft;
        panel.Controls.Remove(oldMode);panel.Controls.Remove(oldHardware);oldMode.Dispose();oldHardware.Dispose();panel.Controls.Add(row);panel.Controls.SetChildIndex(row,index);encodingOptionsPanel=row;
        InitializeAdvancedEncodingButton();RefreshAudioModeNoticeLayout();
    }
    void RefreshAudioModeNoticeLayout()
    {
        if(encodingOptionsPanel is null)return;
        var title=encodingOptionsPanel.Controls.OfType<Label>().Single(c=>c.Name=="encodingModeLabel");
        title.Width=TextRenderer.MeasureText(title.Text,title.Font).Width;
        encodingOptionsPanel.SuspendLayout();
        try
        {
            bool showAutomatic=settings.ShowWindowsAutomaticEncoding;
            title.Visible=direct.Visible=automatic.Visible=encodingHelp!.Visible=hardwareHelp!.Visible=inputs["Hardware"].Visible=showAutomatic;
            encodingOptionsPanel.Height=(showAutomatic?68:34)+encodingOptionsVerticalSpacing;
            int optionalTop=EncodingButtonTopExtension+OptionalEncodingRowOffset;
            title.Top=optionalTop;
            direct.Location=new Point(133,3+optionalTop);
            automatic.Location=new Point(133,35+optionalTop);
            encodingHelp!.Location=new Point(automatic.Right+4,33+optionalTop);
            var hardware=(CheckBox)inputs["Hardware"];hardware.Location=new Point(encodingHelp.Right+8,28+optionalTop);
            hardware.Text=L.T("ui.033").Replace(" (","\n(");
            int captionWidth=TextRenderer.MeasureText(hardware.Text,hardware.Font).Width+26;
            hardware.Size=new Size(Math.Min(captionWidth,Math.Max(50,570-hardware.Left-38)),40);
            hardwareHelp!.Location=new Point(hardware.Right+3,33+optionalTop);
            int preferred=Math.Max(direct.Right+16,390)+14;
            advancedEncodingButton!.Location=new Point(Math.Max(direct.Right+16,Math.Min(preferred,encodingOptionsPanel.ClientSize.Width-advancedEncodingButton.Width-2)),0);
            // The permanently reserved software-encoder row is the empty space
            // directly below the Direct encoder dropdown in audio-only mode.
            bool audioOnly=NoRecording||settings.CaptureTarget=="Audio";
            var noticeParent=audioOnly?softwareChoiceSlot!:encodingOptionsPanel;
            if(audioModeNotice.Parent!=noticeParent)noticeParent.Controls.Add(audioModeNotice);
            audioModeNotice.Dock=audioOnly?DockStyle.Fill:DockStyle.None;
            audioModeNotice.TextAlign=audioOnly?ContentAlignment.MiddleCenter:ContentAlignment.MiddleLeft;
            if(!audioOnly)audioModeNotice.Bounds=new Rectangle(280,EncodingButtonTopExtension,286,34);
            audioModeNotice.BringToFront();
        }
        finally{encodingOptionsPanel.ResumeLayout(true);}
    }
}
