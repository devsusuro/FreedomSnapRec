namespace FreedomSnapRec;
public sealed partial class MainForm
{
    sealed class FunctionKeyFilter(MainForm owner) : IMessageFilter
    {
        public bool PreFilterMessage(ref Message message)
        {
            if(NotificationForm.FilterDismissKey(ref message))return true;
            if(owner.IsDisposed)return false;
            bool blocked=owner.FilterMoveOnlyOwnerInput(ref message);
            if(message.Msg is not (0x100 or 0x101 or 0x104 or 0x105))
            {
                // Closing a child form can briefly leave ActiveForm null with the key still held.
                if(owner.localPrintScreenDown is not null&&Form.ActiveForm is null&&!Native.PrintScreenPressed())
                    owner.localPrintScreenDown=null;
                return blocked;
            }
            var key=(Keys)message.WParam.ToInt32();
            bool repeat=(message.LParam.ToInt64()&(1L<<30))!=0;
            if(key==Keys.PrintScreen&&owner.externalPress)
            {
                // Editors and the selector also accept a release without a preceding press.
                // Ignore the entire inherited press, but let a fresh down start a new one.
                bool released=message.Msg is 0x101 or 0x105;
                if(released||!repeat)owner.externalPress=false;
                if(released||repeat)return true;
            }
            if(blocked)
            {
                if(key==Keys.PrintScreen)owner.ObserveOtherPrintScreen(message.Msg,repeat);
                return true;
            }
            if(HotkeyBox.TryCaptureTab(ref message))return true;
            var active=Form.ActiveForm;
            if(active is MessageLogForm && Control.ModifierKeys==Keys.None && key is Keys.Home or Keys.End)return false;
            if(owner.IsMessageSurface(active)&&Control.ModifierKeys==Keys.None&&key is Keys.Enter or Keys.Escape or Keys.Space)return false;
            if(owner.ConsumeCompactShortcutRelease(message.Msg,key,repeat))return true;
            if(owner.ConsumeMenuShortcutRelease(message.Msg,key,repeat))return true;
            key|=Control.ModifierKeys;
            if(owner.HandleSettingsDrawingKey(message.Msg,key,repeat))return true;
            if(owner.IsFunctionKeySurface(active))
            {
                if(owner.HandleLocalKeyMessage(message.Msg,key,repeat))return true;
            }
            else if((key&Keys.KeyCode)==Keys.PrintScreen)owner.ObserveOtherPrintScreen(message.Msg,repeat);
            if(message.Msg!=0x100)return false;
            if(key==(Keys.Shift|Keys.Tab))return NumericInputBehavior.MoveBack(message.HWnd);
            return key==Keys.Tab&&NumericInputBehavior.MoveForwardInMain(message.HWnd);
        }
    }
    bool selectingRecordingArea;
    // null means no press was seen. Otherwise remember whether that press was handled.
    bool? localPrintScreenDown;
    bool externalPress;
    bool printScreenDeactivated;
    void ObserveOtherPrintScreen(int message,bool repeat)
    {
        // Let the editor receive the key, but never replay its release as a local command.
        if(message is 0x101 or 0x105)ClearPrintScreenPress();
        else if(!repeat||localPrintScreenDown is null)localPrintScreenDown=false;
    }
    void ClearPrintScreenPress()
    {
        externalPress=false;
        localPrintScreenDown=null;
        if(heldMenuKey==Keys.PrintScreen)heldMenuKey=Keys.None;
        if(heldCompactKey==Keys.PrintScreen)heldCompactKey=Keys.None;
        settingsDrawingHeld.Remove(Keys.PrintScreen);
    }
    void UpdatePrintScreenActivation(bool active)
    {
        if(!active){printScreenDeactivated=true;return;}
        bool returning=printScreenDeactivated;
        printScreenDeactivated=false;
        bool owned=localPrintScreenDown.HasValue||heldMenuKey==Keys.PrintScreen||
            heldCompactKey==Keys.PrintScreen||settingsDrawingHeld.Contains(Keys.PrintScreen);
        // A topmost window can repeat activation after physical release but before KeyUp.
        // Preserve the original handler's claim until KeyUp or an actual app switch.
        if(!returning&&(externalPress||owned))return;
        // The release may have gone to a different application.
        if(!Native.PrintScreenHeldNow()){ClearPrintScreenPress();return;}
        // A key already down on activation belongs to the previous app unless we hold it.
        externalPress=!owned;
    }
    readonly Dictionary<Keys,int> localBindings=new();
    internal bool IsFunctionKeySurface(Form? active)=>active==this||active==area||drawingController?.Owns(active)==true||IsMessageSurface(active);
    sealed class TargetMenuRenderer:ToolStripProfessionalRenderer
    {
        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if(e.Image is not null&&TargetIconDark(e.Item.BackColor))
            {
                using var attributes=new System.Drawing.Imaging.ImageAttributes();
                attributes.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix(new float[][]
                {new float[]{0,0,0,0,0},new float[]{0,0,0,0,0},new float[]{0,0,0,0,0},new float[]{0,0,0,1,0},new float[]{1,1,1,0,1}}));
                e.Graphics.DrawImage(e.Image,e.ImageRectangle,0,0,e.Image.Width,e.Image.Height,GraphicsUnit.Pixel,attributes);return;
            }
            base.OnRenderItemImage(e);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextRectangle=new Rectangle(e.TextRectangle.Left,0,e.TextRectangle.Width,e.Item.Height);
            e.TextFormat|=TextFormatFlags.VerticalCenter;
            base.OnRenderItemText(e);
        }
    }
    void InitializeFunctionKeys()
    {
        string[] sourceKeys=["SystemAudio","Microphone","Webcam","Cursor"];
        for(int i=0;i<4;i++){string binding=LocalTargetShortcutKeys[i+5];((SourceToggle)inputs[sourceKeys[i]]).ShortcutHint=()=>GetShortcut(binding);}
        RefreshLocalShortcuts();
        var filter=new FunctionKeyFilter(this);Application.AddMessageFilter(filter);Disposed+=(s,e)=>Application.RemoveMessageFilter(filter);
    }
    void RefreshLocalShortcuts()
    {
        localBindings.Clear();RefreshEffectiveDrawingClearShortcut();
        var keys=LocalTargetShortcutKeys.Concat(new[]{"MinimizeKey","CaptionPositionKey"}).ToArray();
        for(int i=0;i<keys.Length;i++)
        {
            string value=GetShortcut(keys[i]);if(string.IsNullOrWhiteSpace(value))continue;
            try{var parsed=Native.ParseKey(value);Keys data=(Keys)parsed.Key;if((parsed.Mod&1)!=0)data|=Keys.Alt;if((parsed.Mod&2)!=0)data|=Keys.Control;if((parsed.Mod&4)!=0)data|=Keys.Shift;localBindings.TryAdd(data,i);}catch(ArgumentException){}
        }
        foreach(var toggle in inputs.Values.OfType<SourceToggle>())toggle.RefreshLanguage();RefreshMenuShortcutHint();RefreshCompactShortcutHint();RefreshFpsHint();
        pause.SetState(pause.IsPaused,settings.PauseKey);
    }
    bool LocalShortcutsBlocked=>drawingController?.InputSuspended==true||capturingKey||editingEncoderSettings||activePicker is not null||selectingRecordingArea;
    internal bool HandleLocalKeyMessage(int message,Keys key,bool repeat)
    {
        if(ConsumeCompactShortcutRelease(message,key,repeat)||ConsumeMenuShortcutRelease(message,key,repeat))return true;
        bool released=message is 0x101 or 0x105;
        bool printScreen=(key&Keys.KeyCode)==Keys.PrintScreen;
        if(LocalShortcutsBlocked)
        {
            // Editing can end between the press and its release.
            if(printScreen)ObserveOtherPrintScreen(message,repeat);
            return false;
        }
        if(released)
        {
            if(!printScreen)return false;
            if(localPrintScreenDown is bool consumed){localPrintScreenDown=null;return consumed;}
            // Some keyboards deliver only the release. Its previous-state bit
            // is normally set even though this is the first message we saw.
            repeat=false;
        }
        else if(message is not (0x100 or 0x104))return false;
        if(printScreen)
        {
            if(repeat&&localPrintScreenDown is bool consumed)return consumed;
            if(!released)localPrintScreenDown=false;
            if(Native.WindowsKeyDown())return false;
        }
        Control? focused=Form.ActiveForm?.ActiveControl;while(focused is ContainerControl container&&container.ActiveControl is not null)focused=container.ActiveControl;
        if(!IsMessageSurface(Form.ActiveForm)&&focused is not TextBoxBase {ReadOnly:false}&&focused is not ComboBox {DropDownStyle:ComboBoxStyle.DropDown}&&drawingController?.HandleHistoryKey(key)==true)return true;
        if(TryOpenMenuShortcut(key,repeat,released)||TryToggleCompactShortcut(key,repeat,released))
        {
            if(printScreen)localPrintScreenDown=null; // Each owns its matching release.
            return true;
        }
        if(!localBindings.TryGetValue(key,out int index))return false;
        bool handled=index>=LocalTargetShortcutKeys.Length
            ? HandleWindowShortcut(Form.ActiveForm,key,repeat)
            : repeat||InvokeTargetAction(index);
        // A command can pump messages and receive its release before returning.
        if(printScreen&&!released&&localPrintScreenDown.HasValue)localPrintScreenDown=handled;
        return handled;
    }
    internal bool HandleWindowShortcut(Form? active,Keys key,bool repeat)
    {
        if(LocalShortcutsBlocked||(active!=this&&active!=area)||targetMenu.Visible)return false;
        if(!localBindings.TryGetValue(key,out int index)||index<LocalTargetShortcutKeys.Length)return false;
        bool minimize=index==LocalTargetShortcutKeys.Length;
        if((!minimize&&!area.Visible)||(key==Keys.Escape&&drawingController?.CanEscape==true))return false;
        if(!repeat)
        {
            if(minimize)WindowState=FormWindowState.Minimized;
            else area.ToggleCaptionPosition();
        }
        return true;
    }
    internal bool HandleFunctionKey(Keys key)
    {
        if(LocalShortcutsBlocked||!localBindings.TryGetValue(key,out int action))return false;
        return InvokeTargetAction(action);
    }
    internal bool InvokeTargetAction(int action)
    {
        if(LocalShortcutsBlocked)return false;return InvokeTargetActionCore(action);
    }
    bool InvokeGlobalTargetAction(int action)=>!GlobalShortcutsBlocked&&InvokeTargetActionCore(action);
    bool InvokeTargetActionCore(int action)
    {
        if(action is <0 or >22)return false;
        if(action==22){if(!TargetBusy){targetMenu.Close();Try(()=>SelectAudioOnly("FLAC"));}return true;}
        if(action==21){if(!TargetBusy){targetMenu.Close();Try(SelectNoRecording);}return true;}
        if(action>=18){if(!TargetBusy){targetMenu.Close();Try(()=>SelectDynamicTarget(action==18?"PointerDisplay":action==19?"ActiveWindow":"ActiveWindowClient"));}return true;}
        if(action==17){if(!TargetBusy){targetMenu.Close();Try(SelectAutomaticGame);}return true;}
        if(action==16){CycleFpsDisplay();return true;}
        if(action==15){if(!TargetBusy){targetMenu.Close();Try(()=>OpenTargetMenu("WindowClient"));}return true;}
        if(action is 13 or 14)
        {
            if(!TargetBusy){targetMenu.Close();Try(()=>SelectAudioOnly(action==13?"Opus":"PCM"));}
            return true;
        }
        if(action==12){if(inputs["Drawing"] is CheckBox draw&&draw.Enabled)draw.Checked=!draw.Checked;return true;}
        if(action==11){if(inputs["TextOverlay"] is CheckBox text&&text.Enabled)text.Checked=!text.Checked;return true;}
        if(action==10){if(!TargetBusy){targetMenu.Close();Try(SelectWebcamOnly);}return true;}
        if(action==9){if(!TargetBusy){targetMenu.Close();Try(()=>SelectAudioOnly("AAC"));}return true;}
        Keys key=Keys.F1+action;
        if(key<=Keys.F5)
        {
            if(TargetBusy)return true;
            targetMenu.Close();
            Try(()=>
            {
                switch(key)
                {
                    case Keys.F1:SelectArea();break;
                    case Keys.F2:UseCustomArea();area.SetArea(settings.Area);UpdateAreaVisibility();break;
                    case Keys.F3:OpenTargetMenu("Display");break;
                    case Keys.F4:OpenTargetMenu("Window");break;
                    case Keys.F5:SelectAudioOnly("MP3");break;
                }
            });return true;
        }
        string field=key switch{Keys.F6=>"SystemAudio",Keys.F7=>"Microphone",Keys.F8=>"Webcam",_=>"Cursor"};
        if(inputs[field] is CheckBox toggle&&toggle.Enabled&&(!TargetBusy||key is Keys.F6 or Keys.F7 or Keys.F8 or Keys.F9))toggle.Checked=!toggle.Checked;
        return true;
    }
    string TargetMenuCaption(string label,int action)
    {
        string key=GetShortcut(LocalTargetShortcutKeys[action]);return L.T(label)+(key.Length>0?" ["+key+"]":"");
    }
    internal void OpenTargetMenu(string? submenu=null)
    {
        if(TargetBusy)return;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        if(!Visible)Show();Activate();
        if(submenu is null or "GameWindow")_ = RefreshGameMenuCandidates();
        windowHighlight.Prepare();BuildTargetMenu();area.Hide();targetMenu.Show(targetButton,new Point(0,targetButton.Height));
        if(submenu is not null&&targetMenu.Items.Cast<ToolStripItem>().OfType<ToolStripMenuItem>().FirstOrDefault(i=>i.Tag?.ToString()==submenu) is {} item){item.Select();item.ShowDropDown();}
    }
    static void EnlargeTargetItems(ToolStripItemCollection items)
    {
        foreach(var item in items.OfType<ToolStripMenuItem>())
        {
            item.AutoSize=true;if(item is TargetMenuItem tall)tall.DoubleHeight=true;item.TextAlign=ContentAlignment.MiddleLeft;item.ImageAlign=ContentAlignment.MiddleCenter;
            if(!item.HasDropDownItems)continue;
            item.DropDown.Renderer=new TargetMenuRenderer();
            EnlargeTargetItems(item.DropDownItems);
        }
    }
}

internal sealed class TargetMenuItem(string text,Image image):ToolStripMenuItem(text,image)
{
    internal bool DoubleHeight;
    internal Action? ParentMouseSelection;
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Left&&Enabled&&ParentMouseSelection is {} select){select();return;}
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        // The parent action already completed on press. Do not let the default
        // submenu handling reopen the menu on release; hovering still uses it.
        if(e.Button==MouseButtons.Left&&ParentMouseSelection is not null)return;
        base.OnMouseUp(e);
    }
    public override Size GetPreferredSize(Size constrainingSize){var size=base.GetPreferredSize(constrainingSize);return DoubleHeight?new Size(size.Width,size.Height*2):size;}
}
