namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
 internal readonly Button CameraSettingsButton=new(){Height=30,Enabled=false};
 readonly System.Windows.Forms.Timer cameraDeviceRefresh=new(){Interval=400};bool cameraSettingsOpen;
 string? cameraDeviceSignature;
 internal Func<string> CameraDeviceIdentity=WebcamDevices.Identity;
 internal Func<WebcamDevice,bool> CameraSettingsProbe=WebcamCameraSettings.Supported;
 internal Action<Form,WebcamDevice> CameraSettingsShow=WebcamCameraSettings.Show;
 void InitializeCameraDeviceRefresh()
 {
  cameraDeviceRefresh.Tick+=async(s,e)=>{cameraDeviceRefresh.Stop();if(IsDisposed||Tabs.SelectedTab!=webcamPage)return;if(webcamLoading||cameraSettingsOpen){cameraDeviceRefresh.Start();return;}await RefreshChangedCameraDevices();};
 }
 async Task RefreshChangedCameraDevices()
 {
  try
  {
   string current=CameraDeviceIdentity();if(cameraDeviceSignature is null){cameraDeviceSignature=current;return;}if(cameraDeviceSignature==current)return;
   cameraDeviceSignature=current;WebcamCatalog.Invalidate();webcamLoaded=false;await LoadWebcams();
  }
  catch(Exception error){if(!IsDisposed)webcamStatus.Text=L.T("webcam.loadFailed")+" "+error.Message;}
 }
 protected override void WndProc(ref Message m)
 {
  const int systemCommand=0x0112,maximize=0xF030;
  if(m.Msg==systemCommand&&(m.WParam.ToInt64()&0xFFF0)==maximize)return;
  if(m.Msg==0x219&&!webcamDisposed){cameraDeviceRefresh.Stop();cameraDeviceRefresh.Start();}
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
