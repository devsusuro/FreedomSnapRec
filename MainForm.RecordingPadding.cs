namespace FreedomSnapRec;
public sealed partial class MainForm
{
    string recordingSizeNotice="";Font? recordingNoticeFont;
    void UpdateRecordingSizeNotice()
    {
        recordingSizeNotice=settings.CaptureTarget is "Audio" or "Webcam"?"":RecordingPadding.Notice(settings.Area.Size);
        area.RecordingSizeNotice=recordingSizeNotice;area.RefreshVisual();
        if(recordingSizeNotice.Length>0)SetStatus(recordingSizeNotice,showDialog:false);
    }
    bool ShowRecordingSizeNotice(string message,string title,bool forceDialog,bool showDialog)
    {
        if(session?.Active!=true||recordingSizeNotice.Length==0){status.Font=Font;return false;}
        recordingNoticeFont??=new Font(status.Font,FontStyle.Bold);status.Font=recordingNoticeFont;
        statusDetails=recordingSizeNotice+(message==recordingSizeNotice?"":"\n"+message);statusPassive=false;statusRecordingResult=false;status.Text=RecordingStatusLine(recordingSizeNotice);status.Cursor=Cursors.Hand;
        if(forceDialog&&showDialog&&!preview)ShowHotkeyNotice(title,message);return true;
    }
}
