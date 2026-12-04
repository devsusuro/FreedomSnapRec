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

    internal NotificationForm ShowNotification(string title,string message)
    {
        if(message.Length>0)messageHistory.Append(title,message);
        if(recordingWarningWindow is null||recordingWarningWindow.IsDisposed)
        {
            var dialog=new NotificationForm();var anchor=IsHandleCreated?status.PointToScreen(Point.Empty):Location;var work=Screen.FromPoint(anchor).WorkingArea;
            dialog.Size=new Size(Math.Min(Math.Max(Width,420),work.Width),Math.Min(560,work.Height));
            dialog.Location=new Point(Math.Clamp(anchor.X,work.Left,Math.Max(work.Left,work.Right-dialog.Width)),Math.Clamp(anchor.Y+33,work.Top,Math.Max(work.Top,work.Bottom-dialog.Height)));
            dialog.FormClosed+=(_,_)=>{if(ReferenceEquals(recordingWarningWindow,dialog))recordingWarningWindow=null;};recordingWarningWindow=dialog;
            dialog.SetMessage(title,message);dialog.Show(this);
        }
        else recordingWarningWindow.SetMessage(title,message);
        return recordingWarningWindow;
    }
    void ShowRecordingWarning(string title,string message)
    {
        messageHistory.Append(title,message);recordingWarning=message;status.Font=Font;statusDetails=message;statusPassive=false;statusRecordingResult=false;status.Text=RecordingStatusLine(message);status.Cursor=Cursors.Hand;
        if(!preview)ShowNotification(title,message);
    }
    void OpenStatusDetails()
    {
        if(statusPassive||!statusRecordingResult&&!StatusNeedsDetails(statusDetails)&&recordingWarning is null)return;
        ShowNotification(L.T("ui.063"),statusDetails).Activate();
    }
    void ClearRecordingWarning()=>recordingWarning=null;
}

