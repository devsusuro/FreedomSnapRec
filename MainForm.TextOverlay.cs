namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer textPreviewTimer=new(){Interval=100};
    readonly TextOverlayWindow textWindow=new();bool changingText;
    long textPreviewRetryAt;
    string? textPreviewError;
    void InitializeTextButton()
    {
        var toggle=new SourceToggle("TextOverlay","text.include",settings.TextOverlayEnabled){Size=new Size(33,44),Margin=new Padding(1,3,1,3),ShortcutHint=()=>settings.LocalTextOverlayToggleKey};
        inputs["TextOverlay"]=toggle;
        toggle.CheckedChanged+=(_,_)=>
        {
            if(changingText)return;
            if(WebcamStartupOptionsLocked)
            {
                changingText=true;try{toggle.Checked=settings.TextOverlayEnabled;}finally{changingText=false;}
                return;
            }
            try{if(session?.Active==true){if(session is not ITextOverlayControl control)throw new InvalidOperationException(L.T("text.unavailable"));control.SetTextOverlay(toggle.Checked);}settings.TextOverlayEnabled=toggle.Checked;}
            catch(Exception error){changingText=true;try{toggle.Checked=!toggle.Checked;}finally{changingText=false;}SetStatus(error.Message,showDialog:false,passive:true);}
            RefreshPendingSettings();RefreshTextPreview();
        };
        var menu=new AppContextMenuStrip();var open=new ToolStripMenuItem(L.T("text.menu"));menu.Items.Add(open);toggle.ContextMenuStrip=menu;
        open.Click+=(_,_)=>Try(()=>OpenAdvancedSettings(4));menu.Opening+=(_,_)=>{open.Text=L.T("text.menu");open.Enabled=!TargetBusy;};
        textWindow.LayersShown=ArrangeOverlayPreviewOrder;
        textPreviewTimer.Tick+=(_,_)=>{RefreshTextPreview();RefreshFpsPreview();};if(!preview)Shown+=(_,_)=>textPreviewTimer.Start();
        Disposed+=(_,_)=>{textPreviewTimer.Dispose();textWindow.Dispose();menu.Dispose();};
    }
    void RefreshTextButton()
    {
        if(!inputs.TryGetValue("TextOverlay",out var c))return;
        c.Enabled=!WebcamStartupOptionsLocked&&settings.CaptureTarget!="Audio"&&session?.Finalizing!=true&&(session?.Active!=true||session is ITextOverlayControl control&&control.CanSetTextOverlay);
        ((SourceToggle)c).RefreshLanguage();
    }
    void ToggleTextPreview(){settings.TextOverlayShowPreview=!settings.TextOverlayShowPreview;RefreshPendingSettings();RefreshTextPreview();}
    void RefreshTextPreview()
    {
        if(closingMain||Disposing||IsDisposed)return;
        bool show=!preview&&!editingEncoderSettings&&settings.TextOverlayEnabled&&settings.TextOverlayShowPreview&&settings.CaptureTarget is not ("Audio" or "Webcam");
        if(show&&Environment.TickCount64<textPreviewRetryAt)return;
        try
        {
            Rectangle canvas=default,visible=default;
            show=show&&TryRecordingOverlayPreviewBounds(out canvas,out visible);
            textWindow.UpdateClipped(settings.TextOverlay,canvas,visible,show);
            textPreviewRetryAt=0;textPreviewError=null;
        }
        catch(Exception error)
        {
            textPreviewRetryAt=Environment.TickCount64+1000;
            textWindow.HideLayers();
            if(textPreviewError!=error.Message)
            {
                textPreviewError=error.Message;
                SetStatus(error.Message,showDialog:false,passive:true);
            }
        }
    }
    void ArrangeOverlayPreviewOrder()
    {
        if(drawingController?.ArrangeOverlayPreviewOrder()==true)return;
        var above=fpsWindow.BottomVisibleLayer;
        if(above is not null)textWindow.PlaceLayersBelow(above);
        above=textWindow.BottomVisibleLayer??above;
        var belowEffects=mouseEffectWindow.PlaceLayersBelow(above?.Handle??IntPtr.Zero);
        if(belowEffects!=IntPtr.Zero&&webcamLive.Window is {Overlay:true,Visible:true} camera)
            TextOverlayWindow.PlaceWindowBelow(camera.Handle,belowEffects);
    }
    internal IEnumerable<IntPtr> FpsPreviewLayers=>fpsWindow.VisibleLayerHandles;
    internal IEnumerable<IntPtr> PreviewLayersBelowDrawing()
    {
        foreach(var handle in textWindow.VisibleLayerHandles)yield return handle;
        foreach(var handle in mouseEffectWindow.VisibleLayerHandles)yield return handle;
        if(webcamLive.Window is {Overlay:true,Visible:true} camera)yield return camera.Handle;
    }
}

// Capture-excluded and click-through, including clicks on other windows in this
// UI thread. Its visibility is independent of text baked into recorded frames.
internal sealed class TextOverlayWindow:Form
{
    TextOverlayRenderer? renderer;TextOverlayOptions? previous;bool excluded;TextOverlayWindow? background;
    internal Action? LayersShown;
    byte? appliedBackgroundAlpha;
    [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)]
    static extern bool SetLayeredWindowAttributes(IntPtr window,uint colorKey,byte alpha,uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll",SetLastError=true)]
    static extern bool SetWindowPos(IntPtr window,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
    internal TextOverlayWindow(){FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;Opacity=.999;BackColor=Color.Black;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x20|0x80|0x8000000|0x80000;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==0x84){m.Result=(IntPtr)(-1);return;}if(m.Msg==0x21){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
    protected override void OnHandleDestroyed(EventArgs e)
    {
        excluded=false;appliedBackgroundAlpha=null;
        base.OnHandleDestroyed(e);
    }
    void ApplyBackgroundAlpha(byte alpha)
    {
        var window=Handle;
        if(appliedBackgroundAlpha==alpha)return;
        // Keep the layered style even at alpha 255 so capture exclusion remains valid.
        if(!SetLayeredWindowAttributes(window,0,alpha,2))
            throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        appliedBackgroundAlpha=alpha;
    }
    internal Form? BottomVisibleLayer=>background is {Visible:true}?background:Visible?this:null;
    internal IEnumerable<IntPtr> VisibleLayerHandles
    {
        get
        {
            if(Visible)yield return Handle;
            if(background is {Visible:true} layer)yield return layer.Handle;
        }
    }
    internal static void PlaceBelow(Form window,Form above)
        =>PlaceWindowBelow(window.Handle,above.Handle);
    internal static void PlaceWindowBelow(IntPtr window,IntPtr above)
    {
        const uint keepBoundsAndActivation=0x0213; // No size, move, activation or owner Z-order change.
        SetWindowPos(window,above,0,0,0,0,keepBoundsAndActivation);
    }
    internal void PlaceLayersBelow(Form above)
    {
        if(Visible){PlaceBelow(this,above);above=this;}
        if(background is {Visible:true} layer)PlaceBelow(layer,above);
    }
    void ExcludeFromCapture()
    {
        if(excluded)return;
        if(!Native.SetWindowDisplayAffinity(Handle,0x11))
            throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        excluded=true;
    }
    internal void HideLayers(){Hide();background?.Hide();}
    internal void Update(TextOverlayOptions options,Rectangle capture,bool show)=>UpdateClipped(options,capture,capture,show);
    internal void UpdateClipped(TextOverlayOptions options,Rectangle capture,Rectangle visible,bool show)
    {
        if(!show||!options.HasVisibleLayers){HideLayers();return;}
        ExcludeFromCapture();
        bool contentChanged=previous!=options;
        if(contentChanged)
        {
            var next=new TextOverlayRenderer(options);
            var oldRegion=Region;
            Region? nextRegion=null;
            try{nextRegion=next.Shape.Clone();Region=nextRegion;}
            catch{nextRegion?.Dispose();next.Dispose();throw;}
            renderer?.Dispose();renderer=next;previous=options;
            oldRegion?.Dispose();
        }
        var position=renderer!.Position(capture.Size);
        var bounds=Rectangle.Intersect(new Rectangle(capture.Location+(Size)position,renderer.Image.Size),Rectangle.Intersect(capture,visible));
        if(bounds.Width<=0||bounds.Height<=0){HideLayers();return;}
        bool layerShown=false;
        if(options.HasBackground)
        {
            background??=new TextOverlayWindow();
            background.Bounds=bounds;
            background.BackColor=Color.FromArgb(unchecked((int)0xff000000)|options.BackgroundColor);
            background.ApplyBackgroundAlpha((byte)renderer.BackgroundAlpha);
            background.ExcludeFromCapture();
            if(!background.Visible)
            {
                Hide();
                background.Show();
                layerShown=true;
            }
        }
        else background?.Hide();
        if(!options.HasText){Hide();if(layerShown)LayersShown?.Invoke();return;}
        bool sizeChanged=Size!=bounds.Size;
        Bounds=bounds;Opacity=Math.Clamp((100-options.Transparency)/100.0,.01,.999);
        if(!Visible){Show();layerShown=true;}
        if(contentChanged||sizeChanged)Invalidate();
        if(layerShown)LayersShown?.Invoke();
    }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(renderer is not null)e.Graphics.DrawImageUnscaled(renderer.Image,Point.Empty);}
    protected override void Dispose(bool disposing){if(disposing){background?.Dispose();renderer?.Dispose();Region?.Dispose();}base.Dispose(disposing);}
}
