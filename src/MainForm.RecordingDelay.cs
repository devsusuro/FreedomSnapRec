namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly Button delayButton=new(){Size=new Size(30,44),Margin=new Padding(1,3,1,3)};
    readonly System.Windows.Forms.Timer recordingDelayTimer=new(){Interval=33};
    readonly System.Diagnostics.Stopwatch delayClock=new();
    int delayDuration,lastDelayShown;
    RecordingCountdownWindow? countdownWindow;
    bool? previewRecordingCountdown;
    bool RecordingCountdownEnabled=>previewRecordingCountdown??settings.UseRecordingCountdown;

    void PreviewRecordingCountdown(bool? enabled)
    {
        previewRecordingCountdown=enabled;
        if(!RecordingCountdownEnabled&&recordingDelayTimer.Enabled)CancelRecordingDelay();
        ArrangeToolbar();
        if(compact)ResizeCompact();
    }

    void InitializeRecordingDelay()
    {
        var menu=new AppContextMenuStrip();
        for(int seconds=0;seconds<=15;seconds++)
        {
            int choice=seconds;
            var item=new ToolStripMenuItem(seconds.ToString(System.Globalization.CultureInfo.InvariantCulture)){Tag=seconds};
            item.Click+=(_,_)=>{settings.RecordingDelaySeconds=choice;RefreshDelayIcon(choice);RefreshPendingSettings();};
            menu.Items.Add(item);
        }
        delayButton.Click+=(_,_)=>
        {
            if(recordingDelayTimer.Enabled||TargetBusy)return;
            foreach(ToolStripMenuItem item in menu.Items)item.Checked=(int)item.Tag! == settings.RecordingDelaySeconds;
            menu.Show(delayButton,new Point(0,delayButton.Height));
        };
        recordingDelayTimer.Tick+=(_,_)=>TickRecordingDelay();
        delayButton.MouseEnter+=(_,_)=>recordHint.SetToolTip(delayButton,L.T("delay.hint",settings.RecordingDelaySeconds));
        delayButton.AccessibleName=L.T("delay.title");
        RefreshDelayIcon(settings.RecordingDelaySeconds);
        Disposed+=(_,_)=>{recordingDelayTimer.Dispose();countdownWindow?.Dispose();delayButton.Image?.Dispose();menu.Dispose();};
    }

    void RefreshDelayIcon(int seconds)
    {
        var image=new Bitmap(25,32);
        using var graphics=Graphics.FromImage(image);
        graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var font=new Font("Arial",8,FontStyle.Bold);
        const TextFormatFlags align=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding;
        TextRenderer.DrawText(graphics,"CNT",font,new Rectangle(0,1,25,14),Color.Black,align);
        TextRenderer.DrawText(graphics,seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),font,new Rectangle(0,16,25,14),Color.Black,align);
        if(seconds==0){using var slash=new Pen(Color.Firebrick,2);graphics.DrawLine(slash,2,29,22,2);}
        var previous=delayButton.Image;delayButton.Image=image;previous?.Dispose();
    }

    void BeginRecordingDelay()
    {
        delayDuration=settings.RecordingDelaySeconds;lastDelayShown=delayDuration;
        UpdateRecordingCountdown(delayDuration,0);
        delayClock.Restart();recordingDelayTimer.Start();
        SetStatus(L.T("delay.countdown",delayDuration),showDialog:false);
    }

    void TickRecordingDelay()
    {
        if(!RecordingCountdownEnabled){CancelRecordingDelay();return;}
        double elapsed=delayClock.Elapsed.TotalSeconds;
        int seconds=delayDuration-(int)elapsed;
        if(seconds>0)
        {
            if(seconds!=lastDelayShown){lastDelayShown=seconds;RefreshDelayIcon(seconds);SetStatus(L.T("delay.countdown",seconds),showDialog:false);}
            UpdateRecordingCountdown(seconds,elapsed-Math.Floor(elapsed));
            return;
        }
        EndRecordingDelay();
        if(!CanRecordWithMenuOpen||activeEncoderSettings?.ToolsUpdating==true){SetStatus(L.T("delay.cancelled"),showDialog:false);return;}
        ToggleRecordingCore(skipDelay:true);
    }

    void UpdateRecordingCountdown(int seconds,double progress)
    {
        Rectangle target=settings.CaptureTarget switch
        {
            "Rectangle"=>area.CaptureArea,
            "Display"=>Screen.AllScreens.FirstOrDefault(screen=>screen.DeviceName==settings.CaptureDisplay)?.Bounds??Rectangle.Empty,
            "Window" when WindowCapture.TryTargetBounds(new IntPtr(settings.CaptureWindowHandle),settings.CaptureWindowClientOnly,out var bounds)=>bounds,
            "Webcam" when webcamLive.Window is {Visible:true} camera=>camera.ClientRectangle.IsEmpty?Rectangle.Empty:camera.RectangleToScreen(camera.ClientRectangle),
            _=>Rectangle.Empty
        };
        if(target.IsEmpty){countdownWindow?.Hide();return;}
        (countdownWindow??=new RecordingCountdownWindow()).UpdateNumber(seconds,target,progress);
    }

    void CancelRecordingDelay()
    {
        EndRecordingDelay();
        SetStatus(L.T("delay.cancelled"),showDialog:false);
    }

    void EndRecordingDelay()
    {
        recordingDelayTimer.Stop();delayClock.Reset();countdownWindow?.Hide();RefreshDelayIcon(settings.RecordingDelaySeconds);
    }
}
