namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
 internal readonly Button CameraSettingsButton=new(){Height=30,Enabled=false};
 readonly System.Windows.Forms.Timer cameraDeviceRefresh=new(){Interval=400};bool cameraSettingsOpen;
 string? cameraDeviceSignature;
 bool cameraCatalogDirty,cameraListRefreshing,retryDisconnectedPreview,previewReceivedFrame,checkFailureAfterNotice;
 internal Func<string> CameraDeviceIdentity=WebcamDevices.Identity;
 internal Func<WebcamDevice,bool> CameraSettingsProbe=WebcamCameraSettings.Supported;
 internal Action<Form,WebcamDevice> CameraSettingsShow=WebcamCameraSettings.Show;
 void InitializeCameraDeviceRefresh()
 {
  cameraDeviceRefresh.Tick+=async(s,e)=>{
   cameraDeviceRefresh.Stop();
   if(webcamDisposed||IsDisposed||Tabs.SelectedTab!=webcamPage)return;
   if(webcamLoading||cameraListRefreshing||cameraSettingsOpen){cameraDeviceRefresh.Start();return;}
   if(!webcamLoaded){await LoadWebcams();return;}
   await RefreshChangedCameraDevices(afterNotification:true);
  };
 }
 async Task<(WebcamDevice[] Devices,string Signature)?> ReadCurrentWebcamDevices(string executable,int request,string signature)
 {
  while(CurrentWebcamRequest(request))
  {
   if(cameraCatalogDirty){WebcamCatalog.Invalidate();cameraCatalogDirty=false;}
   var devices=await WebcamCatalog.ReadDevices(executable,webcamLifetime.Token);
   if(!CurrentWebcamRequest(request))return null;
   string current=CameraDeviceIdentity();
   if(signature==current&&!cameraCatalogDirty)
   {
    if(devices.Length==0&&current.Length>0)throw new IOException(L.T("webcam.unavailable"));
    return (devices,signature);
   }
   // An in-flight query may have observed a transient device list.
   signature=current;cameraCatalogDirty=true;
  }
  return null;
 }
 async Task RefreshChangedCameraDevices(bool afterNotification=false)
 {
  if(webcamLoading||cameraListRefreshing)return;
  int request=webcamRequest;
  cameraListRefreshing=true;
  try
  {
   string current=CameraDeviceIdentity();
   if(cameraDeviceSignature is null){cameraDeviceSignature=current;return;}
   if(cameraDeviceSignature==current)
   {
    if(afterNotification&&previewReceivedFrame&&webcamStream is not null)checkFailureAfterNotice=true;
    if(afterNotification&&retryDisconnectedPreview&&previewFailedKey is not null&&!RecordingBusy)
    {
     retryDisconnectedPreview=false;
     StartWebcamPreview();
    }
    return;
   }
   WebcamCatalog.Invalidate();
   if(webcamCatalogExecutable is {} executable&&webcamFormatsReady&&webcamStream is {} stream&&previewReceivedFrame&&
      WebcamDeviceList.SelectedItem is WebcamDevice selected&&(WebcamInput.Device.Length==0||WebcamInput.Device==selected.Id))
   {
    (WebcamDevice[] Devices,string Signature)? catalog;
    try{catalog=await ReadCurrentWebcamDevices(executable,request,current);}
    finally
    {
     // Selecting a device starts a new format request and supersedes this list read.
     if(!CurrentWebcamRequest(request)&&!webcamDisposed&&!IsDisposed&&!Disposing&&webcamLoaded&&Tabs.SelectedTab==webcamPage)
      cameraDeviceRefresh.Start();
    }
    if(catalog is not {} fresh||!CurrentWebcamRequest(request))return;
    if(ReferenceEquals(stream,webcamStream)&&(WebcamInput.Device.Length==0?
       fresh.Devices.FirstOrDefault()==selected:WebcamInput.Device==selected.Id&&fresh.Devices.Contains(selected)))
    {
     webcamLoading=true;
     try
     {
      WebcamDeviceList.Items.Clear();WebcamDeviceList.Items.AddRange(fresh.Devices);
      WebcamDeviceList.SelectedItem=selected;
      cameraDeviceSignature=fresh.Signature;webcamStatus.Text="";
     }
     finally{webcamLoading=false;}
     return;
    }
   }
   webcamLoaded=false;await LoadWebcams();
  }
  catch(Exception error){if(CurrentWebcamRequest(request))webcamStatus.Text=L.T("webcam.loadFailed")+" "+error.Message;}
  finally{cameraListRefreshing=false;}
 }
 protected override void WndProc(ref Message m)
 {
  const int systemCommand=0x0112,maximize=0xF030;
  if(m.Msg==systemCommand&&(m.WParam.ToInt64()&0xFFF0)==maximize)return;
  if(m.Msg==0x219&&!webcamDisposed)
  {
   if(!webcamLoaded||webcamLoading||cameraListRefreshing)cameraCatalogDirty=true;
   cameraDeviceRefresh.Stop();cameraDeviceRefresh.Start();
  }
  base.WndProc(ref m);
 }
 void RefreshCameraSettingsButton(WebcamDevice? device)
 {
  CameraSettingsButton.Enabled=false;if(device is null||cameraSettingsOpen||IsDisposed)return;
  CameraSettingsButton.Enabled=CameraSettingsProbe(device);
 }
 async Task OpenCameraSettings()
 {
  if(cameraSettingsOpen||WebcamDeviceList.SelectedItem is not WebcamDevice device)return;
  cameraSettingsOpen=true;CameraSettingsButton.Enabled=false;WebcamDeviceList.Enabled=WebcamFormatList.Enabled=false;
  try{if(IsDisposed)return;CameraSettingsShow(this,device);}
  catch(Exception error){if(!IsDisposed)HelpService.ShowText(this,L.T("webcam.cameraSettings"),error.Message);}
  finally
  {
   cameraSettingsOpen=false;
   if(!IsDisposed){WebcamDeviceList.Enabled=WebcamFormatList.Enabled=true;RefreshCameraSettingsButton(device);if(Tabs.SelectedTab==webcamPage)StartWebcamPreview();}
   await Task.CompletedTask;
  }
 }
}
