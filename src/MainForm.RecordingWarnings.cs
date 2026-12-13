namespace FreedomSnapRec;

public sealed partial class MainForm
{
    string? recordingWarning;
    NotificationForm? recordingWarningWindow;
    void ShowRecordingAttempt()
    {
        ClearRecordingWarning();status.Font=Font;string message=L.T("recording.preparing");SetStatus(message,showDialog:false);status.Update();
    }

    void HandleRecordingMessage(IRecordingSession sender,string message)
    {
        if(!ReferenceEquals(session,sender)||IsDisposed)return;
        if(sender.Active&&sender is IWebcamInputControl {WebcamFailure:string error})
        {
            webcamLive.HideFrame();
            string warning=L.T("webcam.screenContinues",error);
            if(recordingWarning!=warning)ShowRecordingWarning(L.T("ui.063"),warning);
        }
        else SetStatus(message,showDialog:false);
        UpdateRecordingVisual();
    }

    internal NotificationForm ShowNotification(string title,string message,Action? afterClose=null)
    {
        if(message.Length>0)messageHistory.Append(title,message);
        bool created=recordingWarningWindow is null||recordingWarningWindow.IsDisposed;
        if(created)
        {
            var warning=new NotificationForm{Size=new Size(Math.Max(Width,420),560)};
            warning.FormClosed+=(_,_)=>{if(ReferenceEquals(recordingWarningWindow,warning))recordingWarningWindow=null;};
            recordingWarningWindow=warning;
        }
        var dialog=recordingWarningWindow!;
        if(dialog.WindowState==FormWindowState.Minimized)dialog.WindowState=FormWindowState.Normal;
        WindowPlacement.PlaceWarning(dialog,this);
        dialog.SetMessage(title,message,afterClose);
        if(created)dialog.Show(this);
        return dialog;
    }
    void ShowRecordingWarning(string title,string message)
    {
        messageHistory.Append(title,message);recordingWarning=message;status.Font=Font;statusDetails=message;statusPassive=false;statusRecordingResult=false;status.Text=RecordingStatusLine(message);status.Cursor=Cursors.Hand;
        if(!preview)ShowNotification(title,message);
    }
    void OpenStatusDetails()
    {
        if(statusPassive||!statusRecordingResult&&!StatusNeedsDetails(statusDetails)&&recordingWarning is null)return;
        if(recordingWarningWindow is {IsDisposed:false} current&&current.LastMessage==statusDetails)
        {
            if(current.WindowState==FormWindowState.Minimized)current.WindowState=FormWindowState.Normal;
            current.Activate();
            return;
        }
        ShowNotification(L.T("ui.063"),statusDetails).Activate();
    }
    void ClearRecordingWarning()=>recordingWarning=null;
}

