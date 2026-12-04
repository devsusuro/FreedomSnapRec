namespace FreedomSnapRec;
public sealed partial class MainForm
{
    void ConfigureToolbar()
    {
        ThemeControlStyling.RegisterCaptureButton(record,false);ThemeControlStyling.RegisterCaptureButton(screenshot,true);
        timeSlot.Margin=Padding.Empty;targetButton.Size=new Size(82,48);
        targetButton.TextAlign=ContentAlignment.MiddleLeft;targetButton.ImageAlign=ContentAlignment.MiddleRight;targetButton.TextImageRelation=TextImageRelation.TextBeforeImage;targetButton.Padding=new Padding(3,0,3,0);targetButton.Margin=new Padding(2);
        record.Width=80;record.AutoEllipsis=true;record.UseCompatibleTextRendering=true;record.Margin=new Padding(2);
        pauseHost.Width=45;pauseHost.Margin=new Padding(2);
        screenshot.Width=37;screenshot.Margin=new Padding(0,2,2,2);
        compactButton.Width=32;compactButton.Margin=Padding.Empty;
        infoButton.Margin=new Padding(2);infoButton.AutoEllipsis=false;
        RefreshToolbarText();
    }
    void RefreshToolbarText()
    {
        advancedSettings.Text="";advancedSettings.AccessibleName=L.T("settings.button");
        RefreshMenuShortcutHint();
        saveButton.Text=L.T("save.changedLabel");
        infoButton.Text=L.T("ui.062");
        saveButton.Width=TextRenderer.MeasureText(L.T("ui.060").ReplaceLineEndings(" "),saveButton.Font).Width+16;
        saveButton.Height=48;saveButton.Location=new Point(0,0);
        var infoTextSize=TextRenderer.MeasureText(infoButton.Text,infoButton.Font);
        infoButton.Size=new Size(infoTextSize.Width+16,Math.Max(48,infoTextSize.Height+8));
        infoButton.Location=new Point(settingsRow.Width-infoButton.Width,0);
        int languageTextWidth=languageSelector.Items.Cast<object>().Max(item=>TextRenderer.MeasureText(languageSelector.GetItemText(item),languageSelector.Font).Width);
        languageSelector.Width=Math.Max(100,languageTextWidth+SystemInformation.VerticalScrollBarWidth+16);
        var languageLabel=settingsRow.Controls.OfType<Label>().Single();
        languageLabel.Size=new Size(TextRenderer.MeasureText(languageLabel.Text,languageLabel.Font).Width+4,TextRenderer.MeasureText(languageLabel.Text,languageLabel.Font).Height);
        int languageGroupWidth=Math.Max(languageLabel.Width,languageSelector.Width);
        int languageCenter=infoButton.Left-10-languageGroupWidth/2;
        languageLabel.TextAlign=ContentAlignment.MiddleCenter;
        languageLabel.Location=new Point(languageCenter-languageLabel.Width/2,0);
        languageSelector.Location=new Point(languageCenter-languageSelector.Width/2,languageLabel.Bottom+2);
        var helpButton=settingsRow.Controls.OfType<Button>().SingleOrDefault(b=>b.Tag?.ToString()=="settings_saving");
        if(helpButton is not null)
        {
            helpButton.Location=new Point(saveButton.Right+6,0);
            if(inputs.TryGetValue("StartMinimized",out var minimize))
            {
                minimize.Text=L.T("window.startMinimized").ReplaceLineEndings(" ");
                minimize.Size=minimize.GetPreferredSize(Size.Empty);
                minimize.Location=new Point(helpButton.Right+24,0);
                var tray=(CheckBox)inputs["MinimizeToTray"];
                tray.Text=L.T("window.minimizeToTray");
                tray.Size=tray.GetPreferredSize(Size.Empty);
                tray.Location=new Point(minimize.Right+8,minimize.Top);
                if(inputs.TryGetValue("AlwaysOnTop",out var top))
                {
                    top.Text=L.T("window.alwaysOnTop");top.Size=top.GetPreferredSize(Size.Empty);
                    top.Location=new Point(minimize.Left,minimize.Bottom+2);
                    settingsRow.Height=Math.Max(54,Math.Max(top.Bottom,tray.Bottom)+2);
                }
            }
        }
    }
}
