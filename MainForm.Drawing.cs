namespace FreedomSnapRec;
public sealed partial class MainForm
{
    DrawingController? drawingController;readonly System.Windows.Forms.Timer drawingTimer=new(){Interval=33};bool drawingFailed;
    internal string DrawingClearShortcut=>settings.DrawingClearKey;
    void InitializeDrawingButton()
    {
        settings.Drawing.SetEnabled(settings.DrawingEnabled);drawingController=new(this,settings.Drawing,area);drawingController.InputStateChanged=()=>{RefreshDrawingEscape();RefreshAreaDrawingHint();};
        var button=new SourceToggle("Drawing","draw.include",settings.DrawingEnabled){Size=new Size(33,44),Margin=new Padding(1,3,1,3),ShortcutHint=()=>settings.LocalDrawingToggleKey,GlobalShortcutHint=()=>settings.DrawingToggleKey};inputs["Drawing"]=button;
        drawingController.Toolbar.CloseRequested=()=>button.Checked=false;
        var menu=new ContextMenuStrip{Font=PopupFonts.Font};var open=new ToolStripMenuItem(L.T("draw.menu"));menu.Items.Add(open);button.ContextMenuStrip=menu;
        open.Click+=(_,_)=>Try(()=>OpenAdvancedSettings(6));menu.Opening+=(_,_)=>{open.Text=L.T("draw.menu");open.Enabled=!TargetBusy;};Disposed+=(_,_)=>menu.Dispose();
        button.CheckedChanged+=(_,_)=>
        {
            settings.DrawingEnabled=button.Checked;
            if(button.Checked)drawingController.Select(DrawingTool.Pointer);
            settings.Drawing.SetEnabled(button.Checked);
            drawingFailed=false;
            RefreshPendingSettings();
            UpdateDrawing();
        };
        drawingTimer.Tick+=(_,_)=>UpdateDrawing();if(!preview)Shown+=(_,_)=>drawingTimer.Start();
        Disposed+=(_,_)=>{drawingTimer.Dispose();drawingController.Dispose();};
    }
    void RefreshAreaDrawingHint(){area.DrawingMode=!drawingFailed&&drawingController?.CanEscape==true;area.RefreshVisual();}
    void RefreshDrawingButton()
    {
        if(!inputs.TryGetValue("Drawing",out var button))return;button.Enabled=settings.CaptureTarget is not ("Audio" or "Webcam")&&session?.Finalizing!=true;
    }
    void RefreshAreaCaptionActions(){if(area is null)return;area.PauseGlobalKey=settings.PauseKey;area.RecordGlobalKey=settings.StartKey;area.ScreenshotGlobalKey=settings.ScreenshotKey;area.DrawingGlobalKey=settings.DrawingToggleKey;inputs.TryGetValue("Drawing",out var drawing);area.UpdateCaptionActions(!recoveryDialogOpen&&record.Enabled,session?.Active==true,screenshot.Enabled,drawing?.Enabled==true,(drawing as SourceToggle)?.Checked==true,session?.Paused==true);}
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
        bool hasTarget=TryOverlayPreviewBounds(out Rectangle capture);
        bool show=!preview&&hasTarget&&settings.CaptureTarget is not ("Audio" or "Webcam");
        bool interactive=!selectingRecordingArea&&activePicker is null;
        try{drawingController.Update(capture,show,interactive);RefreshDrawingEscape();RefreshAreaDrawingHint();}
        catch(Exception error){drawingFailed=true;drawingController.Update(capture,false);RefreshAreaDrawingHint();SetStatus(error.Message,showDialog:false,passive:true);}
    }
}
