namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly Button fpsButton=new(){Margin=new Padding(1,3,1,3)};
    readonly TextOverlayWindow fpsWindow=new();
    readonly FpsOverlayMeter fpsScreenMeter=new();
    IRecordingSession? fpsScreenSession;
    GameFpsPublisher? gameFps;

    void InitializeFpsButton()
    {
        fpsWindow.LayersShown=ArrangeOverlayPreviewOrder;
        fpsButton.Size=inputs["Drawing"].Size;
        fpsButton.Click+=(_,_)=>CycleFpsDisplay();
        var menu=new AppContextMenuStrip();
        var open=new ToolStripMenuItem(L.T("fps.menu"));menu.Items.Add(open);fpsButton.ContextMenuStrip=menu;
        open.Click+=(_,_)=>Try(()=>OpenAdvancedSettings(5));
        menu.Opening+=(_,_)=>{open.Text=L.T("fps.menu");open.Enabled=!TargetBusy;};
        fpsButton.MouseEnter+=(_,_)=>RefreshFpsHint();
        RefreshFpsButton();
        Disposed+=(_,_)=>{gameFps?.Dispose();fpsButton.Image?.Dispose();fpsWindow.Dispose();menu.Dispose();};
    }

    void CycleFpsDisplay()=>SetFpsDisplayMode((settings.FpsDisplayMode+1)%3);

    void SetFpsDisplayMode(int mode)
    {
        if(WebcamStartupOptionsLocked||mode==settings.FpsDisplayMode)return;
        session?.SetFpsDisplayMode(mode);
        settings.FpsDisplayMode=mode;
        RefreshFpsButton();RefreshPendingSettings();RefreshFpsPreview();
    }

    void RefreshFpsHint()
    {
        var hint=L.T("fps.recordingHint")+" ("+L.T("fps.mode"+settings.FpsDisplayMode)+")";
        var local=ShortcutHints.Local(settings.LocalFpsDisplayKey);
        fpsButton.AccessibleName=hint;recordHint.SetToolTip(fpsButton,hint+" ("+local+")\n"+ShortcutHints.Global(settings.FpsDisplayKey));
    }

    void RefreshFpsButton()
    {
        activeEncoderSettings?.RefreshRecordingOption(nameof(Settings.FpsDisplayMode));
        var image=new Bitmap(27,32);
        using var graphics=Graphics.FromImage(image);
        graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var font=new Font("Arial",8,FontStyle.Bold);
        TextRenderer.DrawText(graphics,"FPS",font,new Rectangle(0,0,27,settings.FpsDisplayMode==0?32:15),Color.FromArgb(38,38,38),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        switch(settings.FpsDisplayMode)
        {
            case 1:
                graphics.DrawRectangle(Pens.SteelBlue,6,16,15,10);
                graphics.DrawLine(Pens.SteelBlue,13,26,13,29);graphics.DrawLine(Pens.SteelBlue,10,29,17,29);
                break;
            case 2:
                graphics.FillEllipse(Brushes.Firebrick,8,17,12,12);
                break;
            default:
                using(var slash=new Pen(Color.Firebrick,2))graphics.DrawLine(slash,3,29,23,2);
                break;
        }
        var previous=fpsButton.Image;fpsButton.Image=image;previous?.Dispose();RefreshFpsHint();
    }

    void RefreshFpsPreview()
    {
        if(IsDisposed)return;
        var current=session;
        if(!ReferenceEquals(current,fpsScreenSession)){fpsScreenSession=current;fpsScreenMeter.Reset();}
        if(preview||settings.FpsDisplayMode==0||current?.Active!=true||settings.CaptureTarget=="Audio"){gameFps?.Dispose();gameFps=null;fpsWindow.HideLayers();return;}
        fpsScreenMeter.Update(current.Frames,current.Elapsed.TotalSeconds);
        if(settings.CaptureTarget=="GameWindow")
        {
            try{
                var window=new IntPtr(settings.CaptureWindowHandle);
                if(gameFps is not null&&(gameFps.Window!=window||gameFps.ProcessId!=settings.CaptureWindowProcessId)){gameFps.Dispose();gameFps=null;}
                gameFps??=new GameFpsPublisher(window,settings.CaptureWindowProcessId);
                gameFps.Publish(settings.FpsOverlay with{Text=FpsOverlayMeter.Format(fpsScreenMeter.Value,settings.FpsShowSuffix)});
                if(gameFps.Drawing){fpsWindow.HideLayers();return;}
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){System.Diagnostics.Debug.WriteLine(e.Message);gameFps?.Dispose();gameFps=null;}
        }
        else{gameFps?.Dispose();gameFps=null;}
        if(!TryRecordingOverlayPreviewBounds(out Rectangle canvas,out Rectangle visible)){fpsWindow.HideLayers();return;}
        if(settings.CaptureTarget=="Webcam"&&webcamLive.Window is {Visible:true} camera)canvas=visible=camera.Bounds;
        try{fpsWindow.UpdateClipped(settings.FpsOverlay with{Text=FpsOverlayMeter.Format(fpsScreenMeter.Value,settings.FpsShowSuffix)},canvas,visible,true);}
        catch(System.ComponentModel.Win32Exception){fpsWindow.HideLayers();}
    }
}
