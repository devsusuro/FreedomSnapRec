namespace FreedomSnapRec;
public sealed partial class MainForm
{
    bool startupRecoveryChecked;
    bool recoveryDialogOpen;
    internal void ShowRecoveryDialog(RecoveryForm dialog,Form owner)
    {
        void EnableMovableWindows(object? sender,EventArgs e)
        {
            EnableWindow(Handle,true);
            if(area.Visible&&area.Enabled&&area.IsHandleCreated)EnableWindow(area.Handle,true);
        }
        dialog.Shown+=EnableMovableWindows;
        recoveryDialogOpen=true;
        try{RefreshAreaCaptionActions();dialog.ShowDialog(owner);}
        finally
        {
            recoveryDialogOpen=false;
            dialog.Shown-=EnableMovableWindows;
            if(!IsDisposed&&!Disposing)RefreshAreaCaptionActions();
        }
    }
    async void CheckStartupRecovery()
    {
        if(startupRecoveryChecked||preview)return;startupRecoveryChecked=true;
        try
        {
            var snapshot=settings.Snapshot();
            var found=await Task.Run(()=>RecordingRecovery.Scan(snapshot));
            if(IsDisposed||Disposing||found.Count==0||TargetBusy||capturingScreenshot||editingEncoderSettings)return;
            editingEncoderSettings=true;
            try{using var dialog=new RecoveryForm(snapshot.OutputFolder,found,snapshot);ShowRecoveryDialog(dialog,this);}
            finally{editingEncoderSettings=false;}
        }
        catch(Exception e){if(!IsDisposed)SetStatus(L.T("recovery.scanFailed")+e.Message,showDialog:false,passive:true);}
    }
}
