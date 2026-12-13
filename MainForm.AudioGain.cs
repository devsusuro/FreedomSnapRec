namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly List<(TrackBar Main,TrackBar Popup)> audioGainSliders=new();
    readonly List<(Button Main,Button Popup,TrackBar Slider)> audioGainResets=new();
    bool changingGain;
    void InitializeAudioGainControls()
    {
        foreach(bool microphone in new[]{false,true})
        {
            string key=microphone?"MicrophoneGain":"SystemAudioGain", deviceKey=microphone?"InputDevice":"OutputDevice";
            string label=L.T(microphone?"audio.microphoneGain":"audio.systemGain");
            var main=new TrackBar{Minimum=0,Maximum=300,Value=microphone?settings.MicrophoneGain:settings.SystemAudioGain,Width=235,Margin=new Padding(3,0,3,0),AutoSize=false,Height=32,TickStyle=TickStyle.None,SmallChange=5,LargeChange=25,AccessibleName=label};
            deviceStateHost.Controls.Add(main);inputs[key]=main;
            var reset=new Button{Visible=false};deviceStateHost.Controls.Add(reset);
            var combo=(ComboBox)inputs[deviceKey];
            var menu=new AppContextMenuStrip();
            var hostPanel=new FlowLayoutPanel{Font=PopupFonts.Font,Width=400,Height=88,FlowDirection=FlowDirection.TopDown,WrapContents=false};
            var title=new Label{Text=label,AutoSize=true};hostPanel.Controls.Add(title);
            var trackRow=new FlowLayoutPanel{Width=394,Height=52,WrapContents=false};
            var popup=new TrackBar{Minimum=0,Maximum=300,Value=main.Value,Width=240,Margin=new Padding(3,8,3,3),AutoSize=false,Height=32,TickStyle=TickStyle.None,SmallChange=5,LargeChange=25,AccessibleName=label};
            var popupValue=new Label{Text=main.Value+"%",Width=48,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(3,8,3,3)};
            var popupReset=new Button{Name=key+"PopupReset",Text=L.T("audio.gainResetPopup"),Width=82,Height=46,Margin=new Padding(3)};
            popupReset.Click+=(s,e)=>main.Value=100;audioGainResets.Add((reset,popupReset,main));trackRow.Controls.Add(popup);trackRow.Controls.Add(popupValue);trackRow.Controls.Add(popupReset);hostPanel.Controls.Add(trackRow);
            var host=new ToolStripControlHost(hostPanel){AutoSize=false,Size=hostPanel.Size};menu.Items.Add(host);menu.Items.Add(new ToolStripSeparator());menu.KeyboardSlider=popup;
            menu.Opened+=(_,_)=>menu.BeginInvoke(new Action(()=>{if(menu.Visible){host.Select();popup.Select();popup.Focus();}}));
            var toggle=(SourceToggle)inputs[microphone?"Microphone":"SystemAudio"];toggle.ContextMenuStrip=menu;
            recordHint.SetToolTip(main,L.T("audio.gainHint"));recordHint.SetToolTip(popup,L.T("audio.gainHint"));
            audioGainSliders.Add((main,popup));
            main.ValueChanged+=(s,e)=>
            {
                popup.Value=main.Value;
                if(changingGain)return;
                if(session?.Active==true&&session is IAudioGainControl control)
                {
                    try{control.SetAudioGain(microphone,main.Value);}
                    catch(Exception error)
                    {
                        changingGain=true;try{main.Value=microphone?settings.MicrophoneGain:settings.SystemAudioGain;}finally{changingGain=false;}
                        SetStatus(error.Message,showDialog:false,passive:true);return;
                    }
                }
                if(microphone)settings.MicrophoneGain=main.Value;else settings.SystemAudioGain=main.Value;
            };
            popup.ValueChanged+=(s,e)=>{popupValue.Text=popup.Value+"%";main.Value=popup.Value;};
            menu.Opening+=(s,e)=>
            {
                title.Text=L.T(microphone?"audio.microphoneGain":"audio.systemGain");
                while(menu.Items.Count>2){var item=menu.Items[2];menu.Items.RemoveAt(2);item.Dispose();}
                popup.Enabled=main.Enabled;popupReset.Enabled=main.Enabled;popupReset.Text=L.T("audio.gainResetPopup");
                foreach(Device device in combo.Items)
                {
                    var item=new ToolStripMenuItem(device.ToString()){Checked=Equals(combo.SelectedItem,device),Enabled=!TargetBusy&&combo.Enabled};
                    item.Click+=(s,e)=>{if(!TargetBusy&&combo.Enabled)combo.SelectedItem=device;};menu.Items.Add(item);
                }
                recordHint.SetToolTip(popup,L.T("audio.gainHint"));
            };
            Disposed+=(s,e)=>menu.Dispose();
        }
        RefreshGainControls();
    }
    void CloseRecordingDeviceMenus()
    {
        inputs["SystemAudio"].ContextMenuStrip?.Close();
        inputs["Microphone"].ContextMenuStrip?.Close();
        inputs["Webcam"].ContextMenuStrip?.Close();
    }
    void RefreshGainControls()
    {
        if(!inputs.ContainsKey("SystemAudioGain"))return;
        foreach(var pair in audioGainSliders)
        {
            bool microphone=ReferenceEquals(pair.Main,inputs["MicrophoneGain"]);
            pair.Main.Enabled=!WebcamStartupOptionsLocked&&session?.Finalizing!=true&&(session?.Active!=true||session is IAudioGainControl control&&control.CanSetAudioGain(microphone));
            pair.Popup.Enabled=pair.Main.Enabled;
            foreach(var reset in audioGainResets.Where(r=>ReferenceEquals(r.Slider,pair.Main))){reset.Main.Enabled=pair.Main.Enabled;reset.Popup.Enabled=pair.Main.Enabled;}
            recordHint.SetToolTip(pair.Main,L.T("audio.gainHint"));
        }
    }
    void InitializeSectionLines()
    {
        void Insert(Control anchor,bool after,string name)
        {
            var line=new ThemeSectionLine{Name=name,Width=570,Height=1,BackColor=SystemColors.ControlDark,Margin=new Padding(3,3,3,3),TabStop=false};
            panel.Controls.Add(line);panel.Controls.SetChildIndex(line,panel.Controls.GetChildIndex(anchor)+(after?1:0));
        }
        Insert(inputs["Container"].Parent!,false,"videoSeparator");
        Insert(inputs["AudioCodec"].Parent!,false,"audioSeparator");
        Insert(deviceButtonsRow,true,"audioEndSeparator");
    }
}
