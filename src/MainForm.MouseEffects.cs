namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly MouseEffectWindow mouseEffectWindow=new();
    readonly System.Windows.Forms.Timer mouseEffectTimer=new(){Interval=16};
    MouseEffectInput? mouseEffectInput;bool mouseDisplayFailed;
    void InitializeMouseEffects()
    {
        mouseEffectWindow.LayersShown=ArrangeOverlayPreviewOrder;
        var menu=new AppContextMenuStrip();AddToolbarSettings(menu,"mouse.menu",3);inputs["Cursor"].ContextMenuStrip=menu;Disposed+=(_,_)=>menu.Dispose();

        Shown+=(_,_)=>
        {
            if(preview)return;
            try{mouseEffectInput=new();mouseEffectTimer.Start();}
            catch(Exception error){SetStatus(error.Message,showDialog:false,passive:true);}
        };
        mouseEffectTimer.Tick+=(_,_)=>RefreshMouseEffectPreview();
        Disposed+=(_,_)=>{mouseEffectTimer.Dispose();mouseEffectInput?.Dispose();mouseEffectWindow.Dispose();};
    }
    void RefreshMouseEffectPreview()
    {
        if(mouseDisplayFailed)return;
        try
        {
            if(settings.MouseShowEffects&&!editingEncoderSettings&&settings.MouseEffects.HasPreviewEffects)
                mouseEffectWindow.Update(settings.MouseEffects,MouseEffectInput.Read(),show:true);
            else mouseEffectWindow.Hide();
        }
        catch(Exception error){mouseDisplayFailed=true;mouseEffectWindow.Hide();SetStatus(error.Message,showDialog:false,passive:true);}
    }
    void ToggleMouseEffectDisplay()
    {
        settings.MouseShowEffects=!settings.MouseShowEffects;
        if(activeEncoderSettings is {IsDisposed:false} dialog)dialog.MouseDisplay.Checked=settings.MouseShowEffects;
        RefreshPendingSettings();
    }
}
