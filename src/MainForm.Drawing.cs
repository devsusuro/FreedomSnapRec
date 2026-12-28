namespace FreedomSnapRec;
public sealed partial class MainForm
{
    DrawingController? drawingController;readonly System.Windows.Forms.Timer drawingTimer=new(){Interval=33};bool drawingFailed;
    // Legacy profiles can already contain conflicting keys. Keep the configured
    // text for editing but never arm a conflicting destructive drawing command.
    string effectiveDrawingClearShortcut="";
    internal string DrawingClearShortcut=>effectiveDrawingClearShortcut;
    void RefreshEffectiveDrawingClearShortcut()
    {
        string key=settings.DrawingClearKey;
        effectiveDrawingClearShortcut=string.IsNullOrWhiteSpace(key)||EncoderSettingsForm.IsDrawingHistoryKey(key)||ShortcutConflicts(SnapshotShortcuts(settings),"DrawingClearKey",key).Any()?"":key;
    }
    internal bool SupportsDrawing=>settings.CaptureTarget is not ("NoRecording" or "Audio" or "Webcam");
    void InitializeDrawingButton()
    {
        settings.Drawing.SetEnabled(settings.DrawingEnabled);drawingController=new(this,settings.Drawing,area);drawingController.InputStateChanged=()=>{RefreshDrawingEscape();RefreshAreaDrawingHint();};
        var button=new SourceToggle("Drawing","draw.include",settings.DrawingEnabled){Size=new Size(33,44),Margin=new Padding(1,3,1,3),ShortcutHint=()=>settings.LocalDrawingToggleKey,GlobalShortcutHint=()=>settings.DrawingToggleKey};inputs["Drawing"]=button;
        drawingController.Toolbar.CloseRequested=()=>button.Checked=false;
        var menu=new ContextMenuStrip{Font=PopupFonts.Font};AddToolbarSettings(menu,"draw.menu",6);button.ContextMenuStrip=menu;Disposed+=(_,_)=>menu.Dispose();
        button.CheckedChanged+=(_,_)=>
        {
            settings.DrawingEnabled=button.Checked;
            if(button.Checked)drawingController.Select(DrawingTool.Pointer);
            settings.Drawing.SetEnabled(button.Checked);
            drawingFailed=false;
            RefreshPendingSettings();
            UpdateDrawing();
        };
        drawingTimer.Tick+=(_,_)=>{if(SupportsDrawing)UpdateDrawing();};if(!preview)Shown+=(_,_)=>drawingTimer.Start();
        Disposed+=(_,_)=>{drawingTimer.Dispose();drawingController.Dispose();};
    }
    void RefreshAreaDrawingHint(){area.DrawingMode=!drawingFailed&&drawingController?.CanEscape==true;area.RefreshVisual();}
    void RefreshDrawingButton()
    {
        if(!inputs.TryGetValue("Drawing",out var button))return;button.Enabled=SupportsDrawing&&session?.Finalizing!=true;
    }
    bool CanCloseArea=>settings.CaptureTarget=="Rectangle"&&!preparingRecording&&!TargetBusy&&!recoveryDialogOpen;
    void RefreshAreaCaptionActions(){if(area is null)return;area.PauseGlobalKey=settings.PauseKey;area.RecordGlobalKey=settings.StartKey;area.ScreenshotGlobalKey=settings.ScreenshotKey;area.DrawingGlobalKey=settings.DrawingToggleKey;inputs.TryGetValue("Drawing",out var drawing);area.UpdateCaptionActions(!recoveryDialogOpen&&record.Enabled,session?.Active==true,screenshot.Enabled,drawing?.Enabled==true,(drawing as SourceToggle)?.Checked==true,session?.Paused==true,CanCloseArea);}
    [System.Runtime.InteropServices.DllImport("dwmapi.dll",EntryPoint="DwmFlush")]static extern int FlushDrawingComposition();
    internal void SynchronizeDrawingBeforeRecording()
    {
        UpdateDrawing();
        // Finish queued desktop-compositor updates before encoder preparation
        // can block the UI thread and before the first capture frame is read.
        if(settings.Drawing.Snapshot.Enabled){int result=FlushDrawingComposition();if(result<0)System.Diagnostics.Debug.WriteLine("DwmFlush: "+result.ToString("X8"));}
    }
    void UpdateDrawing()
    {
        RefreshAreaCaptionActions();
        if(drawingController is null||IsDisposed||drawingFailed)return;
        bool hasTarget=TryRecordingOverlayPreviewBounds(out Rectangle canvas,out Rectangle visible);
        bool show=!preview&&hasTarget&&SupportsDrawing;
        bool interactive=!selectingRecordingArea&&activePicker is null;
        try{drawingController.UpdateClipped(canvas,visible,show,interactive);RefreshDrawingEscape();RefreshAreaDrawingHint();}
        catch(Exception error){drawingFailed=true;drawingController.UpdateClipped(canvas,visible,false);RefreshAreaDrawingHint();SetStatus(error.Message,showDialog:false,passive:true);}
    }
}
