using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FreedomSnapRec;

// Enumeration only: neither opens the camera nor requests permission to stream it.
internal static class WebcamDevices
{
    internal static string Identity()=>ReadSnapshot().Identity;
    internal static bool IsPresent()=>ReadSnapshot().Present;
    internal static (string Identity,bool Present) ReadSnapshot()
    {
        object? enumerator=null;IEnumMoniker? devices=null;
        try
        {
            enumerator=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86"),throwOnError:true)!);
            var category=new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
            int result=((ICreateDevEnum)enumerator!).CreateClassEnumerator(ref category,out devices,0);
            Marshal.ThrowExceptionForHR(result);
            if(result==1)return ("",false);
            if(devices is null)throw new COMException("Missing webcam enumerator.");
            var names=new List<string>();var item=new IMoniker[1];
            while((result=devices.Next(1,item,IntPtr.Zero))==0)
            {
                try{item[0].GetDisplayName(null!,null,out string name);names.Add(name);}
                finally{Marshal.ReleaseComObject(item[0]);}
            }
            Marshal.ThrowExceptionForHR(result);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return (string.Join("\n",names),names.Count>0);
        }
        finally{if(devices is not null)Marshal.ReleaseComObject(devices);if(enumerator is not null)Marshal.ReleaseComObject(enumerator);}
    }
    [ComImport,Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICreateDevEnum
    {
        [PreserveSig] int CreateClassEnumerator(ref Guid category,out IEnumMoniker? devices,int flags);
    }
}

public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer webcamRefresh=new(){Interval=400};
    bool webcamPresent,webcamDetectionFailed;
    string? webcamDeviceSignature;
    internal Func<bool>? WebcamProbe;
    bool changingWebcam,restoreWebcamAfterReconnect;
    int previewCatalogRevision;
    bool previewCheckPending,previewRetryUsed,previewCheckWhenIdle;
    void InitializeWebcamButton()
    {
        // The recording engine reads this switch at start; audio remains independently controlled.
        var toggle=new SourceToggle("Webcam","webcam.button",settings.Webcam);
        toggle.CheckedChanged+=(s,e)=>{if(changingWebcam)return;restoreWebcamAfterReconnect=false;if(settings.CaptureTarget=="Webcam"&&!toggle.Checked&&session?.Active!=true){toggle.Checked=true;return;}if(session?.Active==true)
            {
                try{if(session is not IWebcamInputControl live)throw new InvalidOperationException(L.T("webcam.toggleUnavailable"));live.SetWebcamInput(toggle.Checked);}
                catch(Exception error){changingWebcam=true;try{toggle.Checked=!toggle.Checked;}finally{changingWebcam=false;}SetStatus(error.Message,showDialog:false,passive:true);return;}
            }
            settings.Webcam=toggle.Checked;
            if(!toggle.Checked&&!TargetBusy&&!preparingRecording)webcamLive.Suspend(wait:false);
            RefreshPendingSettings();
            if(webcamDetectionFailed&&!webcamPresent)RefreshWebcamButton();
        };inputs["Webcam"]=toggle;
    }
    void InitializeWebcamDetection()
    {
        // Disabled child controls do not receive mouse events, so their parent
        // supplies the unavailable-camera tooltip.
        bool showing=false;
        controls.MouseMove+=(s,e)=>
        {
            var button=(SourceToggle)inputs["Webcam"];
            bool inside=!button.Enabled&&button.Bounds.Contains(e.Location);
            if(inside&&!showing)recordHint.Show(button.HintText,controls,button.Left,button.Bottom+4,12000);
            if(!inside&&showing)recordHint.Hide(controls);
            showing=inside;
        };
        controls.MouseLeave+=(s,e)=>{if(showing)recordHint.Hide(controls);showing=false;};
        webcamRefresh.Tick+=(s,e)=>{webcamRefresh.Stop();DetectWebcam();};
        InitializeWebcamContextMenu();
        controls.MouseUp+=(_,e)=>{var button=inputs["Webcam"];if(e.Button==MouseButtons.Right&&!button.Enabled&&button.Bounds.Contains(e.Location))button.ContextMenuStrip?.Show(controls,e.Location);};
        if(!preview)DetectWebcam();
        Disposed+=(s,e)=>webcamRefresh.Dispose();
    }
    void QueueWebcamRefresh()
    {
        if(preview||IsDisposed||Disposing)return;
        webcamRefresh.Stop();webcamRefresh.Start();
    }
    async Task CheckSelectedPreview(int revision,string device,string toolsFolder,WebcamFrameHub stream)
    {
        WebcamDevice[] devices;
        try{devices=await WebcamCatalog.ReadDevices(ToolPaths.For(settings,"ffmpeg.exe"),CancellationToken.None);}
        catch(Exception error){System.Diagnostics.Debug.WriteLine(error);devices=[];}
        if(IsDisposed||Disposing||revision!=previewCatalogRevision||!ReferenceEquals(stream,webcamLive.CurrentPreview)||
            settings.WebcamDevice!=device||settings.ToolsFolder!=toolsFolder||!settings.WebcamShowPreview||!B("Webcam"))return;
        if(TargetBusy||preparingRecording||editingEncoderSettings)
        {
            previewCheckWhenIdle=previewCheckPending=true;
            return;
        }
        // Windows can already report the new topology while FFmpeg is catching up.
        if(devices.Length==0)
        {
            previewCheckPending=true;
            if(!previewRetryUsed){previewRetryUsed=true;webcamRefresh.Start();}
            return;
        }
        if(device.Length==0?devices[0].Id!=stream.DeviceId:!devices.Any(entry=>entry.Id==device))
            RestartWebcamPreview();
    }
    internal void DetectWebcam()
    {
        bool changed;
        try
        {
            var (signature,detected)=WebcamDevices.ReadSnapshot();
            bool present=WebcamProbe?.Invoke()??detected;
            changed=webcamDeviceSignature!=signature||webcamPresent!=present;
            webcamDeviceSignature=signature;webcamPresent=present;webcamDetectionFailed=false;
        }
        catch(Exception e) when(e is COMException or UnauthorizedAccessException or InvalidCastException or TypeLoadException)
        {
            // A transient failure can occur before Windows sends any device notification.
            if(!webcamDetectionFailed&&!Disposing&&!IsDisposed)webcamRefresh.Start();
            webcamDetectionFailed=true;
            System.Diagnostics.Debug.WriteLine(e);
            if(!webcamPresent)RefreshWebcamButton();
            return;
        }
        var toggle=(CheckBox)inputs["Webcam"];
        if(!webcamPresent)
        {
            bool restore=restoreWebcamAfterReconnect||!TargetBusy&&settings.WebcamShowPreview&&toggle.Checked;
            toggle.Checked=false;
            restoreWebcamAfterReconnect=restore;
        }
        RefreshWebcamButton();
        if(changed||previewCheckPending)
        {
            if(changed){WebcamCatalog.Invalidate();previewRetryUsed=false;}
            int revision=++previewCatalogRevision;
            bool busy=TargetBusy||preparingRecording||editingEncoderSettings;
            previewCheckPending=previewCheckWhenIdle=busy&&webcamPresent&&toggle.Checked&&settings.WebcamShowPreview;
            // Prime metadata only. CheckSelectedPreview defers switching until recording is idle.
            if(changed&&previewCheckPending&&TargetBusy&&!editingEncoderSettings&&settings.WebcamDevice.Length==0&&
                webcamLive.CurrentPreview is {HasReceivedFrame:true,Error:null,InputStalled:false,DeviceId.Length:>0} existing)
                _=CheckSelectedPreview(revision,"",settings.ToolsFolder,existing);
            if(!busy)
            {
                if(webcamPresent&&webcamLive.CurrentPreview is {HasReceivedFrame:true,Error:null,InputStalled:false} stream&&
                    (settings.WebcamDevice.Length>0||stream.DeviceId is {Length:>0}))
                    _=CheckSelectedPreview(revision,settings.WebcamDevice,settings.ToolsFolder,stream);
                else RestartWebcamPreview();
            }
        }
        else if(webcamPresent&&!TargetBusy&&!preparingRecording&&settings.WebcamShowPreview&&toggle.Checked&&webcamLiveError.Length>0)
        {
            if(webcamLive.RetryFailedInput(requirePriorFrame:false))
            {
                webcamPreviewRetried=true;
                webcamPreviewRetryAfterNotification=false;
            }
            else webcamPreviewRetryAfterNotification=true;
        }
    }
    void RefreshWebcamButton()
    {
        if(!inputs.TryGetValue("Webcam",out var control))return;
        var button=(SourceToggle)control;
        if(webcamPresent&&restoreWebcamAfterReconnect&&!TargetBusy&&!preparingRecording)
        {
            restoreWebcamAfterReconnect=false;
            if(settings.WebcamShowPreview&&settings.CaptureTarget!="Audio")button.Checked=true;
        }
        bool active=session?.Active==true,saving=session?.Finalizing==true;
        bool live=session is IWebcamInputControl input&&input.CanSetWebcamInput;
        bool canSelect=webcamPresent||webcamDetectionFailed&&button.Checked;
        button.Enabled=!saving&&(active?live&&(webcamPresent||button.Checked):canSelect&&settings.CaptureTarget is not ("Audio" or "Webcam"));
        button.DetailHint=(!webcamPresent?L.T(webcamDetectionFailed?"webcam.unavailable":"webcam.none")+"\r\n":"")+L.T(session?.Active==true?"webcam.liveToggleHint":"webcam.previewOnly");
        button.RefreshLanguage();
    }
}
