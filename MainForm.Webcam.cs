using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FreedomSnapRec;

// Enumeration only: neither opens the camera nor requests permission to stream it.
internal static class WebcamDevices
{
    internal static string Identity()
    {
        object? enumerator=null;IEnumMoniker? devices=null;
        try
        {
            enumerator=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86"),throwOnError:true)!);
            var category=new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
            int result=((ICreateDevEnum)enumerator!).CreateClassEnumerator(ref category,out devices,0);
            if(result==1||devices is null)return "";Marshal.ThrowExceptionForHR(result);
            var names=new List<string>();var item=new IMoniker[1];
            while(devices.Next(1,item,IntPtr.Zero)==0)
            {
                try{item[0].GetDisplayName(null!,null,out string name);names.Add(name);}
                finally{Marshal.ReleaseComObject(item[0]);}
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);return string.Join("\n",names);
        }
        finally{if(devices is not null)Marshal.ReleaseComObject(devices);if(enumerator is not null)Marshal.ReleaseComObject(enumerator);}
    }
    [ComImport,Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICreateDevEnum
    {
        [PreserveSig] int CreateClassEnumerator(ref Guid category,out IEnumMoniker? devices,int flags);
    }
    internal static bool IsPresent()
    {
        object? enumerator=null;IEnumMoniker? devices=null;IMoniker? device=null;
        try
        {
            enumerator=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("62BE5D10-60EB-11D0-BD3B-00A0C911CE86"),throwOnError:true)!);
            var category=new Guid("860BB310-5D01-11D0-BD3B-00A0C911CE86");
            int result=((ICreateDevEnum)enumerator!).CreateClassEnumerator(ref category,out devices,0);
            if(result==1)return false;
            Marshal.ThrowExceptionForHR(result);
            if(devices is null)return false;
            var item=new IMoniker[1];
            bool present=devices.Next(1,item,IntPtr.Zero)==0;device=item[0];return present;
        }
        finally
        {
            if(device is not null)Marshal.ReleaseComObject(device);
            if(devices is not null)Marshal.ReleaseComObject(devices);
            if(enumerator is not null)Marshal.ReleaseComObject(enumerator);
        }
    }
}

public sealed partial class MainForm
{
    readonly System.Windows.Forms.Timer webcamRefresh=new(){Interval=400};
    bool webcamPresent,webcamDetectionFailed;
    string? webcamDeviceSignature;
    internal Func<bool> WebcamProbe=WebcamDevices.IsPresent;
    bool changingWebcam;
    void InitializeWebcamButton()
    {
        // The recording engine reads this switch at start; audio remains independently controlled.
        var toggle=new SourceToggle("Webcam","webcam.button",settings.Webcam);
        toggle.CheckedChanged+=(s,e)=>{if(changingWebcam)return;if(settings.CaptureTarget=="Webcam"&&!toggle.Checked&&session?.Active!=true){toggle.Checked=true;return;}if(session?.Active==true)
            {
                try{if(session is not IWebcamInputControl live)throw new InvalidOperationException(L.T("webcam.toggleUnavailable"));live.SetWebcamInput(toggle.Checked);}
                catch(Exception error){changingWebcam=true;try{toggle.Checked=!toggle.Checked;}finally{changingWebcam=false;}SetStatus(error.Message,showDialog:false,passive:true);return;}
            }
            settings.Webcam=toggle.Checked;RefreshPendingSettings();};inputs["Webcam"]=toggle;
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
    internal void DetectWebcam()
    {
        bool changed=false;
        try{string signature=WebcamDevices.Identity();bool present=WebcamProbe();changed=webcamDeviceSignature!=signature||webcamPresent!=present;webcamDeviceSignature=signature;webcamPresent=present;webcamDetectionFailed=false;}
        catch(Exception e) when(e is COMException or UnauthorizedAccessException or InvalidCastException or TypeLoadException)
        {webcamPresent=false;webcamDetectionFailed=true;}
        if(!webcamPresent)((CheckBox)inputs["Webcam"]).Checked=false;
        RefreshWebcamButton();if(changed){WebcamCatalog.Invalidate();if(!TargetBusy)webcamLive.Retry();}
    }
    void RefreshWebcamButton()
    {
        if(!inputs.TryGetValue("Webcam",out var control))return;
        var button=(SourceToggle)control;
        bool active=session?.Active==true,saving=session?.Finalizing==true;
        bool live=session is IWebcamInputControl input&&input.CanSetWebcamInput;
        button.Enabled=!saving&&(active?live&&(webcamPresent||button.Checked):webcamPresent&&settings.CaptureTarget is not ("Audio" or "Webcam"));
        button.DetailHint=(!webcamPresent?L.T(webcamDetectionFailed?"webcam.unavailable":"webcam.none")+"\r\n":"")+L.T(session?.Active==true?"webcam.liveToggleHint":"webcam.previewOnly");
        button.RefreshLanguage();
    }
}
