namespace FreedomSnapRec;
internal interface ICursorCaptureControl
{
    bool CanSetCursorCapture{get;}
    void SetCursorCapture(bool enabled);
    Task SetCursorCaptureAsync(bool enabled){SetCursorCapture(enabled);return Task.CompletedTask;}
}
internal interface IAudioInputControl
{
    bool CanSetAudioInput(bool microphone);
    void SetAudioInput(bool microphone,bool enabled);
}
internal interface IAudioGainControl
{
    bool CanSetAudioGain(bool microphone);
    void SetAudioGain(bool microphone,int percent);
}
public interface IRecordingSession : IDisposable
{
    bool Active{get;} bool Paused{get;} bool Finalizing{get;} int Frames{get;} TimeSpan Elapsed{get;}
    event Action<string>? Message;event Action<bool,string>? Completed;
    void Start();void Stop();void TogglePause();
    void MoveArea(Rectangle area);
    void SetFpsDisplayMode(int mode){}
}
