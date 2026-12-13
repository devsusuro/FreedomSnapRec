namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer storageTimer=new(){Interval=250};
    internal Func<string,long> ReadAvailableSpace=StorageSpace.AvailableBytes;
    string storageStopNotice="";
    void EnsureStorageBeforeRecording()
    {
        storageStopNotice="";
        long bytes=ReadAvailableSpace(settings.CaptureTarget=="Webcam"?WebcamRecording.Folder(settings):settings.OutputFolder);
        if(StorageSpace.AtLimit(bytes,settings.StopFreeSpaceMB))throw new IOException(L.T("storage.startBlocked",settings.StopFreeSpaceMB));
    }
    internal void CheckStorageSpace()
    {
        if(session?.Active!=true||storageStopNotice.Length>0)return;
        try
        {
            long bytes=ReadAvailableSpace(settings.CaptureTarget=="Webcam"?WebcamRecording.Folder(settings):settings.OutputFolder);
            if(!StorageSpace.AtLimit(bytes,settings.StopFreeSpaceMB))return;
            storageStopNotice=L.T("storage.stopped",settings.StopFreeSpaceMB);
        }
        catch(Exception e){storageStopNotice=L.T("storage.checkFailed",e.Message);}
        // Latch the notice before stopping: paused recordings and subsequent timer ticks cannot stop twice.
        try{session.Stop();UpdateRecordingVisual();SetStatus(storageStopNotice,showDialog:false);}
        catch(Exception e){SetStatus(storageStopNotice+"\n"+e.Message,L.T("ui.105"),true);}
    }
}
