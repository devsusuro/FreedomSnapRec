namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal static string[] TargetShortcutKeys=>["SelectAreaKey","RectangleAreaKey","DisplayMenuKey","WindowMenuKey","AudioMp3Key","SystemAudioToggleKey","MicrophoneToggleKey","WebcamToggleKey","CursorToggleKey","AudioM4aKey","WebcamOnlyKey","TextOverlayToggleKey","DrawingToggleKey","AudioOpusKey","AudioWavKey","WindowClientMenuKey","FpsDisplayKey","GameWindowMenuKey","PointerDisplayKey","ActiveWindowTargetKey","ActiveWindowClientTargetKey","NoRecordingKey","AudioFlacKey"];
    internal static string[] LocalTargetShortcutKeys=>Settings.LocalTargetKeyFields;
    static string[] TargetLabelKeys=>["hotkeys.selectArea","targetKeys.rectangle","targetKeys.display","targetKeys.window","targetKeys.mp3","targetKeys.system","targetKeys.microphone","targetKeys.webcam","targetKeys.cursor","targetKeys.m4a","targetKeys.webcamOnly","targetKeys.text","targetKeys.drawing","targetKeys.opus","targetKeys.wav","targetKeys.windowClient","targetKeys.fps","targetKeys.gameWindow","targetKeys.pointerDisplay","targetKeys.activeWindow","targetKeys.activeWindowClient","targetKeys.noRecording","targetKeys.flac"];
    static readonly int[] TargetShortcutDisplayOrder=[21,0,1,2,3,15,18,19,20,17,10,4,9,13,22,14,5,6,7,8,11,12,16];
    Button targetShortcutButton=null!;
    Form? shortcutDialog;
    internal const int TargetShortcutDefaultHeight=940;
    void InitializeTargetShortcuts()
    {
        foreach(string key in TargetShortcutKeys.Concat(LocalTargetShortcutKeys))
        {
            if(inputs.ContainsKey(key))continue;var box=new HotkeyBox(GetShortcut(key)){Width=160};inputs[key]=box;WireHotkey(key,box);
        }
        var row=Row("");row.Margin=new Padding(3,0,3,0);
        
        targetShortcutButton=new Button{Text=L.T("targetKeys.button"),Width=280,Height=34,Margin=new Padding(0,3,3,3)};
        targetShortcutButton.Click+=(s,e)=>Try(OpenTargetShortcuts);row.Controls.Add(targetShortcutButton);
        Disposed+=(s,e)=>{foreach(string key in TargetShortcutKeys.Concat(LocalTargetShortcutKeys))inputs[key].Dispose();};
    }
    sealed class TargetShortcutDialog:Form
    {
        internal Button ClearAllShortcuts=null!;
        readonly (HotkeyBox Box,Control? Parent,int Index,bool CaptureOnFocus)[] borrowed;
        internal TargetShortcutDialog(IEnumerable<HotkeyBox> boxes)
        {
            borrowed=boxes.Select(b=>(b,b.Parent,b.Parent?.Controls.GetChildIndex(b)??0,b.CaptureOnFocus)).ToArray();
            foreach(var entry in borrowed)entry.Box.CaptureOnFocus=false;
        }
        protected override void OnDeactivate(EventArgs e)
        {
            foreach(var entry in borrowed)
                if(entry.Box.IsCapturing)entry.Box.StopCapture();
            base.OnDeactivate(e);
        }
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if(keyData==Keys.Enter&&!borrowed.Any(x=>x.Box.IsCapturing)&&AcceptButton is IButtonControl close){close.PerformClick();return true;}
            return base.ProcessDialogKey(keyData);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing)
            {
                if(Visible)Hide();
                foreach(var (box,parent,index,captureOnFocus) in borrowed){box.Parent?.Controls.Remove(box);box.CaptureOnFocus=captureOnFocus;if(parent is not null&&!parent.IsDisposed){parent.Controls.Add(box);parent.Controls.SetChildIndex(box,Math.Min(index,parent.Controls.Count-1));}}
            }
            base.Dispose(disposing);
        }
    }
    internal Form CreateTargetShortcutDialog()
    {
        int labelWidth=TargetLabelKeys.Max(id=>TextRenderer.MeasureText(L.ReferenceText("en-US",id,L.T(id)),Font,Size.Empty,TextFormatFlags.SingleLine).Width)+8;
        int paneWidth=labelWidth+160+70+18,totalWidth=paneWidth*2+24;
        var dialog=new TargetShortcutDialog(TargetShortcutKeys.Concat(LocalTargetShortcutKeys).Select(key=>(HotkeyBox)inputs[key]))
        {Text=L.T("targetKeys.button"),Font=Font,Size=new Size(totalWidth+52,TargetShortcutDefaultHeight),MinimumSize=new Size(Math.Min(totalWidth+52,900),480),StartPosition=FormStartPosition.Manual,ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false};
        var headingFont=new Font(Font,FontStyle.Bold);dialog.Disposed+=(s,e)=>headingFont.Dispose();
        var content=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(14)};
        content.Controls.Add(new Label{Text=L.T("targetKeys.summary"),AutoSize=true,MaximumSize=new Size(totalWidth,0),Margin=new Padding(3,3,3,14)});
        var columns=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};content.Controls.Add(columns);
        for(int side=0;side<2;side++)
        {
            var pane=new FlowLayoutPanel{Width=paneWidth,MaximumSize=new Size(paneWidth,0),AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new Padding(0,0,side==0?24:0,0)};
            var header=new Label{Text=L.T(side==0?"targetKeys.localHeader":"targetKeys.globalHeader"),Font=headingFont,AutoSize=false,Width=paneWidth,Height=42,Margin=new Padding(0,0,0,8),TextAlign=ContentAlignment.MiddleLeft};
            if(side==0)pane.Controls.Add(header);
            else
            {
                var headerRow=new Panel{Width=paneWidth,Height=header.Height,Margin=header.Margin};
                header.Width=TextRenderer.MeasureText(header.Text,header.Font,Size.Empty,TextFormatFlags.SingleLine).Width;
                headerRow.Controls.Add(header);
                var clearAll=Button(headerRow,L.T("hotkeys.clearAll"),()=>ClearShortcutGroup(TargetShortcutKeys.Concat(LocalTargetShortcutKeys)));
                clearAll.Name="ClearAllTargetShortcuts";
                dialog.ClearAllShortcuts=clearAll;
                void PlaceButton()=>clearAll.Location=new Point(header.Right+3,(headerRow.Height-clearAll.Height)/2);
                clearAll.SizeChanged+=(_,_)=>PlaceButton();PlaceButton();
                pane.Controls.Add(headerRow);
            }
            foreach(int i in TargetShortcutDisplayOrder)
            {
                string key=(side==0?LocalTargetShortcutKeys:TargetShortcutKeys)[i];string caption=ShortcutBaseLabel(TargetShortcutKeys[i]);
                var row=new FlowLayoutPanel{Width=paneWidth,AutoSize=true,MaximumSize=new Size(paneWidth,0),WrapContents=false,Margin=new Padding(0,2,0,2)};
                var title=new Label{Text=caption,Width=labelWidth,Height=Math.Max(38,TextRenderer.MeasureText(caption,Font,new Size(labelWidth,0),TextFormatFlags.WordBreak).Height+4),TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty};
                var box=(HotkeyBox)inputs[key];box.RefreshLanguage();box.Margin=new Padding(3,7,3,3);row.Controls.Add(title);row.Controls.Add(box);
                var clear=new Button{Text=L.T("ui.083"),Width=70,Height=30,Margin=new Padding(3,5,3,3)};clear.Click+=(s,e)=>box.ClearShortcut();row.Controls.Add(clear);pane.Controls.Add(row);
            }
            columns.Controls.Add(pane);
        }
        var footer=new FlowLayoutPanel{Width=totalWidth,Height=36,FlowDirection=FlowDirection.RightToLeft,Margin=new Padding(0,6,0,0)};
        var close=new Button{Text=L.T("targetKeys.closeEnter"),DialogResult=DialogResult.OK,Width=150,Height=36,Margin=Padding.Empty};close.Click+=(_,_)=>dialog.Close();footer.Controls.Add(close);dialog.CancelButton=close;dialog.AcceptButton=close;
        footer.Dock=DockStyle.Bottom;dialog.Controls.Add(content);dialog.Controls.Add(footer);dialog.Shown+=(s,e)=>dialog.ActiveControl=null;
        dialog.Load+=(s,e)=>
        {
            dialog.Height=TargetShortcutDefaultHeight;
            PlaceTargetShortcutDialog(dialog);
            content.PerformLayout();
            // Include the full height of both columns and the padding below them.
            content.AutoScrollMinSize=new Size(0,columns.Bottom-content.AutoScrollPosition.Y+content.Padding.Bottom);
        };
        var wheel=new FormWheelFilter(dialog,content);Application.AddMessageFilter(wheel);dialog.Disposed+=(s,e)=>Application.RemoveMessageFilter(wheel);
        ApplyAuxiliaryTheme(dialog);PlaceTargetShortcutDialog(dialog);return dialog;
    }
    internal void PlaceTargetShortcutDialog(Form dialog)
    {
        var ownerBounds=WindowState==FormWindowState.Minimized?RestoreBounds:Bounds;var work=VisibleTaskbarWorkArea.ForScreen(Screen.FromRectangle(ownerBounds));
        dialog.StartPosition=FormStartPosition.Manual;dialog.MinimumSize=new Size(Math.Min(900,work.Width),Math.Min(480,work.Height));
        dialog.Bounds=EncoderSettingsForm.FitToOwner(ownerBounds,dialog.Size,work);
    }
    void OpenTargetShortcuts()
    {
        if(shortcutDialog is {IsDisposed:false}){PlaceTargetShortcutDialog(shortcutDialog);shortcutDialog.Activate();return;}
        var dialog=CreateTargetShortcutDialog();shortcutDialog=dialog;editingEncoderSettings=true;
        dialog.FormClosed+=(_,_)=>{shortcutDialog=null;editingEncoderSettings=activeEncoderSettings is not null;if(!closingMain&&!IsDisposed)RegisterKeys();};dialog.Show(this);LockOpenSettings(TargetBusy);
    }
    void WireHotkey(string key,HotkeyBox box)
    {
        box.ValueCommitted+=()=>
        {
            Try(()=>{if(key=="DrawingClearKey")CommitDrawingClearShortcut(box.Value);else CommitShortcut(key,box.Value);});
            // Clear and ESC can commit without owning a key-entry session.
            if(shortcutCaptureOwner==box||clearingShortcutFocus)return;
            if(IsHandleCreated&&!capturingKey)RegisterKeys();
            ShowShortcutNotice();
        };
        box.CaptureChanged+=active=>{if(UpdateShortcutCapture(box,active)&&!active){if(IsHandleCreated)RegisterKeys();ShowShortcutNotice();}};
    }
}
