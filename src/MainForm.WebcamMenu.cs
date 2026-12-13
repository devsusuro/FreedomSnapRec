namespace FreedomSnapRec;
public sealed partial class MainForm
{
    void InitializeWebcamContextMenu()
    {
        var menu=new AppContextMenuStrip();
        var open=new ToolStripMenuItem(L.T("webcam.menu"));open.Click+=(s,e)=>Try(()=>OpenAdvancedSettings(true));menu.Items.Add(open);menu.Items.Add(new ToolStripSeparator());
        var button=(SourceToggle)inputs["Webcam"];button.ContextMenuStrip=menu;int request=0;
        menu.Opening+=async(s,e)=>
        {
            int current=++request;open.Text=L.T("webcam.menu");open.Enabled=!TargetBusy;
            while(menu.Items.Count>2){var old=menu.Items[2];menu.Items.RemoveAt(2);old.Dispose();}
            menu.Items[1].Visible=webcamPresent;if(!webcamPresent)return;
            menu.Items.Add(new ToolStripMenuItem(L.T("webcam.loading")){Enabled=false});
            try
            {
                // Cached results may complete before Opening has made the menu visible.
                await Task.Yield();
                var devices=await WebcamCatalog.ReadDevices(ToolPaths.For(settings,"ffmpeg.exe"),CancellationToken.None);
                if(IsDisposed||current!=request||!menu.Visible)return;
                menu.Items.RemoveAt(2);
                foreach(var device in devices)
                {
                    var item=new ToolStripMenuItem(device.Name){Checked=settings.WebcamDevice==device.Id||(settings.WebcamDevice.Length==0&&device==devices.FirstOrDefault()),Enabled=!TargetBusy};
                    item.Click+=(s,e)=>Try(()=>
                    {
                        if(TargetBusy)return;
                        string previous=settings.WebcamDevice,format=settings.WebcamFormat;
                        settings.WebcamDevice=device.Id;settings.WebcamFormat="";
                        try{MarkSettingsChanged();}catch{settings.WebcamDevice=previous;settings.WebcamFormat=format;throw;}
                        if(activeEncoderSettings is {IsDisposed:false} dialog)dialog.RefreshSharedWebcamInput();
                    });menu.Items.Add(item);
                }
                menu.Items[1].Visible=devices.Length>0;
            }
            catch(Exception error)
            {
                if(!IsDisposed&&current==request&&menu.Visible){while(menu.Items.Count>2){var item=menu.Items[2];menu.Items.RemoveAt(2);item.Dispose();}menu.Items.Add(new ToolStripMenuItem(L.T("webcam.loadFailed")){Enabled=false,ToolTipText=error.Message});}
            }
        };
        Disposed+=(s,e)=>{request++;menu.Dispose();};
    }
}
