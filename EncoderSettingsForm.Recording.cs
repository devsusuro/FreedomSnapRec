namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal void SetRecordingBusy(bool busy)
    {
        if(IsDisposed||RecordingBusy==busy)return;RecordingBusy=busy;Tabs.Enabled=!busy;Save.Enabled=!busy;
        if(busy)StopWebcamPreview(keepFrame:true);
        else{RefreshEstimate();StartWebcamPreview();}
    }
}
