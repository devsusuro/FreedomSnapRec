using System.Runtime.InteropServices;
namespace FreedomSnapRec;
public sealed partial class MainForm
{
    const int ObservedKeyMessage=0x8032;
    GlobalKeyObserver? keyObserver;int keyEpoch;bool keyObserverErrorShown;
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    internal GlobalKeyObserver UseSimulatedKeyObserver()
    {
        if(!preview||keyObserver!=null)throw new InvalidOperationException("An unused preview window is required.");
        return AttachKeyObserver(simulate:true);
    }
    GlobalKeyObserver AttachKeyObserver(bool simulate)
    {
        var handle=Handle;
        void Post(int id,int epoch)=>PostMessage(handle,ObservedKeyMessage,(IntPtr)id,(IntPtr)epoch);
        var observer=simulate?GlobalKeyObserver.ForSimulation(Post):new GlobalKeyObserver(Post);
        observer.Configure([],keyEpoch);
        keyObserver=observer;
        Disposed+=(_,_)=>observer.Dispose();
        keyObserverErrorShown=false;
        return observer;
    }
    bool EnsureKeyObserver()
    {
        if(keyObserver is not null)return true;
        try{AttachKeyObserver(simulate:false);return true;}
        catch(Exception error){if(!keyObserverErrorShown){keyObserverErrorShown=true;SetStatus(L.T("hotkeys.observerFailed",error.Message),forceDialog:true);}return false;}
    }
    void SuspendObservedKeys(){keyEpoch++;keyObserver?.Configure([],keyEpoch);if(keyObserver is not null){keyObserver.EscapeEnabled=false;keyObserver.ConfigureDrawingClear(null);}}
    bool HandlesPassingPreviewShortcut(string field,uint key,uint modifiers)
    {
        int id=ShortcutId(field,0);
        return CanInvokeGlobalShortcut(id)&&keyObserver is { } observer&&
            (observer.HandlesPassingShortcut(id,key,modifiers)||
             IsOverlayPreviewShortcut(field)&&observer.HandlesPassingShortcut(SharedOverlayPreviewShortcutId,key,modifiers));
    }
    void RefreshDrawingEscape()
    {
        bool wanted=!preview&&!DrawingCommandsBlocked&&drawingController?.CanEscape==true;
        bool clearWanted=!preview&&!DrawingClearCommandsBlocked&&drawingController?.CanClear==true;
        if((wanted||clearWanted)&&keyObserver is null)EnsureKeyObserver();if(keyObserver is not null)
        {
            keyObserver.EscapeEnabled=wanted;GlobalKeyObserver.Binding? clear=null;
            if(clearWanted&&DrawingClearShortcut.Length>0){var parsed=Native.ParseKey(DrawingClearShortcut);clear=new(parsed.Mod,parsed.Key,-2);}
            keyObserver.ConfigureDrawingClear(clear);
        }
    }
    void HandleObservedKey(int id,int epoch)
    {
        if(epoch!=keyEpoch||!CanInvokeGlobalShortcut(id)||IsDisposed)return;
        if(id==-1){if(!DrawingCommandsBlocked&&drawingController?.CanEscape==true){drawingController.Toolbar.ValuePopup?.Close();drawingController.Select(DrawingTool.Pointer);RefreshDrawingEscape();}return;}
        if(id==-2)
        {
            if(drawingController?.CanClear==true&&!DrawingClearCommandsBlocked&&DrawingClearShortcut.Length>0)
            {
                var parsed=Native.ParseKey(DrawingClearShortcut);Keys key=(Keys)parsed.Key;
                if((parsed.Mod&1)!=0)key|=Keys.Alt;if((parsed.Mod&2)!=0)key|=Keys.Control;if((parsed.Mod&4)!=0)key|=Keys.Shift;
                drawingController.HandleHistoryKey(key);
            }
            return;
        }
        if(!settings.AllowOverlappingHotkeys&&!settings.PassGlobalHotkeys)return;
        var message=Message.Create(Handle,0x312,(IntPtr)id,IntPtr.Zero);WndProc(ref message);
    }
}
