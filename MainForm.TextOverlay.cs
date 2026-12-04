namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer textPreviewTimer=new(){Interval=100};
    readonly TextOverlayWindow textWindow=new();bool changingText;
    void InitializeTextButton()
    {
        var toggle=new SourceToggle("TextOverlay","text.include",settings.TextOverlayEnabled){Size=new Size(33,44),Margin=new Padding(1,3,1,3),ShortcutHint=()=>settings.LocalTextOverlayToggleKey};
        inputs["TextOverlay"]=toggle;
        toggle.CheckedChanged+=(_,_)=>
        {
            if(changingText)return;
            try{if(session?.Active==true){if(session is not ITextOverlayControl control)throw new InvalidOperationException(L.T("text.unavailable"));control.SetTextOverlay(toggle.Checked);}settings.TextOverlayEnabled=toggle.Checked;}
            catch(Exception error){changingText=true;try{toggle.Checked=!toggle.Checked;}finally{changingText=false;}SetStatus(error.Message,showDialog:false,passive:true);}
            RefreshPendingSettings();RefreshTextPreview();
        };
        var menu=new AppContextMenuStrip();var open=new ToolStripMenuItem(L.T("text.menu"));menu.Items.Add(open);toggle.ContextMenuStrip=menu;
        open.Click+=(_,_)=>Try(()=>OpenAdvancedSettings(4));menu.Opening+=(_,_)=>{open.Text=L.T("text.menu");open.Enabled=!TargetBusy;};
        textPreviewTimer.Tick+=(_,_)=>{RefreshTextPreview();RefreshFpsPreview();};if(!preview)Shown+=(_,_)=>textPreviewTimer.Start();
        Disposed+=(_,_)=>{textPreviewTimer.Dispose();textWindow.Dispose();menu.Dispose();};
    }
    void RefreshTextButton()
    {
        if(!inputs.TryGetValue("TextOverlay",out var c))return;
        c.Enabled=settings.CaptureTarget!="Audio"&&session?.Finalizing!=true&&(session?.Active!=true||session is ITextOverlayControl control&&control.CanSetTextOverlay);
        ((SourceToggle)c).RefreshLanguage();
    }
    void ToggleTextPreview(){settings.TextOverlayShowPreview=!settings.TextOverlayShowPreview;RefreshPendingSettings();RefreshTextPreview();}
    void RefreshTextPreview()
    {
        if(IsDisposed)return;
        bool show=!preview&&!editingEncoderSettings&&settings.TextOverlayEnabled&&settings.TextOverlayShowPreview&&settings.CaptureTarget is not ("Audio" or "Webcam");
        bool hasTarget=TryOverlayPreviewBounds(out Rectangle capture);show&=hasTarget;
        try{textWindow.Update(settings.TextOverlay,capture,show);}
        catch(Exception error){textPreviewTimer.Stop();textWindow.Hide();SetStatus(error.Message,showDialog:false,passive:true);}
    }
}

// Capture-excluded and click-through, including clicks on other windows in this
// UI thread. Its visibility is independent of text baked into recorded frames.
internal sealed class TextOverlayWindow:Form
{
    TextOverlayRenderer? renderer;TextOverlayOptions? previous;bool excluded;
    internal TextOverlayWindow(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;Opacity=.999;BackColor=Color.Black;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x20|0x80|0x8000000|0x80000;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}if(m.Msg==0x21){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
    internal void Update(TextOverlayOptions options,Rectangle capture,bool show)
    {
        if(!show||string.IsNullOrEmpty(options.Text)||options.Transparency==100){Hide();return;}
        if(!excluded){_ = Handle;if(!Native.SetWindowDisplayAffinity(Handle,0x11))throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());excluded=true;}
        if(previous!=options)
        {
            renderer?.Dispose();renderer=new(options);previous=options;
            var old=Region;Region=renderer.Shape.Clone();old?.Dispose();
        }
        var position=renderer!.Position(capture.Size);Bounds=new Rectangle(capture.X+position.X,capture.Y+position.Y,Math.Min(renderer.Image.Width,capture.Width),Math.Min(renderer.Image.Height,capture.Height));Opacity=Math.Clamp((100-options.Transparency)/100.0,.01,.999);
        if(!Visible)Show();Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(renderer is not null)e.Graphics.DrawImageUnscaled(renderer.Image,Point.Empty);}
    protected override void Dispose(bool disposing){if(disposing){renderer?.Dispose();Region?.Dispose();}base.Dispose(disposing);}
}
