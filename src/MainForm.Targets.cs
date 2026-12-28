using System.Drawing.Drawing2D;

namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly Button targetButton=new(){Width=270,Height=42,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,ImageAlign=ContentAlignment.MiddleLeft,TextImageRelation=TextImageRelation.ImageBeforeText};
    Font? windowListFont;
    Font WindowListFont
    {
        get{int points=Math.Clamp(settings.WindowMenuFontPoints,6,48);if(windowListFont is null||windowListFont.SizeInPoints!=points){windowListFont?.Dispose();windowListFont=new Font(PopupFonts.Font.FontFamily,points,FontStyle.Regular,GraphicsUnit.Point);}return windowListFont;}
    }
    readonly Font targetMenuHeadingFont=new(PopupFonts.Font,FontStyle.Bold);
    readonly ContextMenuStrip targetMenu=new AppContextMenuStrip(){ShowImageMargin=true,ShowCheckMargin=true};
    readonly Dictionary<string,Image> targetImages=new();
    readonly WindowHighlight windowHighlight=new();
    readonly System.Windows.Forms.Timer targetTimer=new(){Interval=200};
    string? nonWindowCaptureApi;
    string EffectiveMode=>settings.CaptureTarget=="Audio"?"소리만":B("SystemAudio")||B("Microphone")?"화면+소리":"화면만";
    bool NoRecording=>settings.CaptureTarget=="NoRecording";
    bool TargetBusy=>session?.Active==true||RecordingSaving;
    void InitializeTargetMenu(FlowLayoutPanel row)
    {
        targetMenu.Renderer=new TargetMenuRenderer();
        targetButton.EnabledChanged+=(_,_)=>RefreshTargetIcon();targetButton.BackColorChanged+=(_,_)=>RefreshTargetIcon();
        var buttonFont=new Font(Font,FontStyle.Bold);targetButton.Font=buttonFont;Disposed+=(_,_)=>{buttonFont.Dispose();targetMenuHeadingFont.Dispose();windowListFont?.Dispose();};
        inputs["CaptureTarget"]=targetButton;row.Controls.Add(targetButton);
        targetButton.Click+=(s,e)=>OpenTargetMenu();
        targetMenu.Closed+=(s,e)=>{windowHighlight.Clear();UpdateAreaVisibility();};
        targetTimer.Tick+=(s,e)=>{ObserveRecordingForeground();RefreshWindowArea();_ = ObserveAutoGameWindow();};
    }
    internal static bool TargetIconDark(Color color)=>color.A>0&&.2126*color.R+.7152*color.G+.0722*color.B<140;
    void RefreshTargetIcon()
    {
        string kind=settings.RecordingTargetPolicy.Length>0?settings.RecordingTargetPolicy:
            settings.CaptureTarget=="Window"&&settings.CaptureWindowClientOnly?"WindowClient":settings.CaptureTarget;
        var theme=appliedWindowTheme??ThemeControlStyling.Theme(targetButton);var palette=theme.StartMinimizedButton;
        var background=AppButtonDrawing.IsMainToolbar(targetButton)
            ?theme.TopButtons.UseOriginal?targetButton.BackColor:ThemeControlStyling.ToolbarBackground(targetButton)
            :targetButton.Enabled?palette.OffBackground:palette.DisabledBackground;
        targetButton.Image=TargetImage(kind,TargetIconDark(background));
    }
    internal Image TargetImage(string kind,bool light=false)
    {
        string key=kind+(light?":white":":normal");if(targetImages.TryGetValue(key,out var image))return image;
        var bitmap=new Bitmap(24,24);using(var g=Graphics.FromImage(bitmap))
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.Transparent);var color=light?Color.White:Color.FromArgb(30,85,135);
            using var pen=new Pen(color,2);using var fill=new SolidBrush(Color.FromArgb(110,color));
            if(kind.StartsWith("Audio",StringComparison.Ordinal)){g.ScaleTransform(24/44f,24/42f);SourceToggle.DrawGlyph(g,"SystemAudio",color);}
            else if(kind=="NoRecording")
            {
                using var green=new SolidBrush(Color.FromArgb(18,143,63));
                using var border=new Pen(Color.FromArgb(30,85,135),2);
                g.FillRectangle(Brushes.SkyBlue,2,4,20,16);
                g.DrawRectangle(border,2,4,20,16);
                g.FillEllipse(Brushes.Firebrick,5,7,5,5);
                g.FillPolygon(green,new PointF[]{new(8,17),new(14.5f,8),new(20,17)});
            }
            else if(kind=="Webcam"){g.ScaleTransform(24/44f,24/42f);SourceToggle.DrawGlyph(g,"Webcam",color);}
            else if(kind=="Display"){g.DrawRectangle(pen,2,3,20,14);g.DrawLine(pen,12,17,12,21);g.DrawLine(pen,7,21,17,21);}
            else if(kind=="PointerDisplay")g.DrawRectangle(pen,2,3,20,18);
            else if(kind is "Window" or "WindowClient" or "ActiveWindow" or "ActiveWindowClient" or "GameWindow")
            {
                bool client=kind is "WindowClient" or "ActiveWindowClient";
                bool active=kind is "ActiveWindow" or "ActiveWindowClient";
                if(kind=="GameWindow")
                {
                    g.DrawRectangle(pen,2,3,20,18);g.DrawLine(pen,2,7,22,7);
                    using var font=new Font(FontFamily.GenericSansSerif,11.3f,FontStyle.Bold,GraphicsUnit.Pixel);
                    using var ink=new SolidBrush(color);using var format=new StringFormat(StringFormat.GenericTypographic){FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.NoClip};
                    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    float width=g.MeasureString("DX",font,int.MaxValue,format).Width;g.DrawString("DX",font,ink,new PointF((24-width)/2,9),format);
                }
                else
                {
                    g.DrawLines(pen,[new Point(2,7),new Point(2,21),new Point(18,21)]);
                    if(active)g.FillRectangle(fill,6,client?4:8,15,client?13:9);
                    g.DrawRectangle(pen,5,3,17,15);if(!client)g.DrawLine(pen,5,7,22,7);
                }
            }
            else if(kind=="Select"){pen.DashStyle=DashStyle.Dash;g.DrawRectangle(pen,2,2,18,15);pen.DashStyle=DashStyle.Solid;g.DrawLines(pen,[new Point(12,12),new Point(12,23),new Point(16,19),new Point(21,20),new Point(12,12)]);}
            else {g.DrawRectangle(pen,3,4,18,17);g.DrawLine(pen,4,4,18,18);g.DrawLines(pen,[new Point(12,18),new Point(18,18),new Point(18,12)]);}
        }
        targetImages[key]=bitmap;return bitmap;
    }
    internal void BuildTargetMenu()
    {
        windowMenuRevision++;
        targetMenu.SuspendLayout();
        try{BuildTargetMenuCore();}
        finally{targetMenu.ResumeLayout(true);}
    }
    void BuildTargetMenuCore()
    {
        foreach(ToolStripItem item in targetMenu.Items.Cast<ToolStripItem>().ToArray())item.Dispose();targetMenu.Items.Clear();
        ToolStripMenuItem Item(string key,string kind,Action? action=null)
        {
            int shortcutIndex=kind switch{"NoRecording"=>21,"Select"=>0,"Rectangle"=>1,"Display"=>2,"Window"=>3,"AudioMP3"=>4,"AudioAAC"=>9,"Webcam"=>10,"AudioOpus"=>13,"AudioWav"=>14,"AudioFlac"=>22,"WindowClient"=>15,"GameWindow"=>17,"PointerDisplay"=>18,"ActiveWindow"=>19,"ActiveWindowClient"=>20,_=>-1};
            var item=new TargetMenuItem(shortcutIndex>=0?TargetMenuCaption(key,shortcutIndex):L.T(key),TargetImage(kind)){Tag=kind,Font=targetMenuHeadingFont,Checked=kind=="WindowClient"?settings.CaptureTarget=="Window"&&settings.CaptureWindowClientOnly:settings.CaptureTarget==kind&&(kind!="Window"||!settings.CaptureWindowClientOnly)};
            if(settings.RecordingTargetPolicy.Length>0)item.Checked=kind==settings.RecordingTargetPolicy;
            if(action is not null)item.Click+=(s,e)=>Try(action);targetMenu.Items.Add(item);return item;
        }
        Item("target.noRecording","NoRecording",SelectNoRecording);
        Item("target.select","Select",SelectArea);
        Item("target.rectangle","Rectangle",()=>{UseCustomArea();area.SetArea(settings.Area);UpdateAreaVisibility();});
        var displays=Item("target.display","Display");
        foreach(var screen in Screen.AllScreens)
        {
            var local=screen;var item=new TargetMenuItem(DisplayName(screen),TargetImage("Display")){Font=PopupFonts.Font,Checked=settings.CaptureTarget=="Display"&&settings.CaptureDisplay==screen.DeviceName};
            item.Click+=(s,e)=>Try(()=>SelectDisplay(local.DeviceName));displays.DropDownItems.Add(item);
        }
        AddWindowMenu("target.window","Window",false);
        AddWindowMenu("target.windowClient","WindowClient",true);
        Item("target.pointerDisplay","PointerDisplay",()=>SelectDynamicTarget("PointerDisplay"));
        Item("target.activeWindow","ActiveWindow",()=>SelectDynamicTarget("ActiveWindow"));
        Item("target.activeWindowClient","ActiveWindowClient",()=>SelectDynamicTarget("ActiveWindowClient"));
        AddWindowMenu("target.gameWindow","GameWindow",true,game:true);
        void AddWindowMenu(string title,string kind,bool clientOnly,bool game=false)
        {
            var windows=Item(title,kind);
            if(game)((TargetMenuItem)windows).ParentMouseSelection=()=>{targetMenu.Close(ToolStripDropDownCloseReason.ItemClicked);Try(SelectAutomaticGame);};
            windows.DropDownItems.Add(new ToolStripMenuItem(L.T("target.noWindows")){Font=WindowListFont,Enabled=false});
            windows.DropDownOpening+=(_,_)=>PopulateWindows(windows,clientOnly,game);
            windows.DropDownClosed+=(_,_)=>{if(!game)windowMenuRevision++;windowHighlight.Clear();};
            windows.DropDown.KeyUp+=(_,_)=>{
                if(windows.DropDownItems.Cast<ToolStripItem>().FirstOrDefault(i=>i.Selected)?.Tag is CaptureWindow window)
                    PreviewWindow(window,clientOnly);
            };
        }
        Item("target.webcamOnly","Webcam",SelectWebcamOnly);
        var audio=Item("target.audio","Audio");audio.Checked=settings.CaptureTarget=="Audio";
        foreach(var entry in new[]{("MP3","AudioMP3","target.audioMp3"),("AAC","AudioAAC","target.audioAac"),("Opus","AudioOpus","target.audioOpus"),("FLAC","AudioFlac","target.audioFlac"),("PCM","AudioWav","target.audioWav")})
        {
            string codec=entry.Item1;var child=Item(entry.Item3,entry.Item2,()=>SelectAudioOnly(codec));targetMenu.Items.Remove(child);audio.DropDownItems.Add(child);child.Checked=settings.CaptureTarget=="Audio"&&settings.AudioCodec==codec;
        }
        EnlargeTargetItems(targetMenu.Items);
    }
    string DisplayName(Screen screen)=>L.T("display.full",Array.FindIndex(Screen.AllScreens,s=>s.DeviceName==screen.DeviceName)+1,screen.Bounds.Width,screen.Bounds.Height)+(screen.Primary?L.T("ui.073"):"");
    internal Func<List<CaptureWindow>> WindowMenuSource=()=>WindowCapture.Enumerate();
    int windowMenuRevision;
    Task<List<CaptureWindow>>? pendingWindowList;
    void PopulateWindows(ToolStripMenuItem parent,bool clientOnly,bool game=false)
    {
        if(!game){LoadWindowMenu(parent,clientOnly);return;}
        _ = RefreshGameMenuCandidates();
        SetWindowItems(parent,clientOnly,true,gameMenuCandidates);
    }
    async void LoadWindowMenu(ToolStripMenuItem parent,bool clientOnly)
    {
        int revision=++windowMenuRevision;
        bool Current()=>revision==windowMenuRevision&&!closingMain&&!Disposing&&!IsDisposed&&!parent.IsDisposed;
        if(pendingWindowList is not {IsCompleted:false})
            pendingWindowList=Task.Run(WindowMenuSource);
        var query=pendingWindowList;
        try
        {
            if(!query.IsCompleted)SetWindowItems(parent,clientOnly,false,null);
            var windows=await query;
            if(Current())SetWindowItems(parent,clientOnly,false,windows);
        }
        catch(Exception error)
        {
            if(!Current())return;
            SetWindowItems(parent,clientOnly,false,Array.Empty<CaptureWindow>());
            SetStatus(error.Message,showDialog:false,passive:true);
        }
        finally{if(ReferenceEquals(query,pendingWindowList))pendingWindowList=null;}
    }
    void SetWindowItems(ToolStripMenuItem parent,bool clientOnly,bool game,IEnumerable<CaptureWindow>? windows)
    {
        var menu=parent.DropDown;
        menu.SuspendLayout();
        try{PopulateWindowItems(parent,clientOnly,game,windows);}
        finally{menu.ResumeLayout(true);}
    }
    void PopulateWindowItems(ToolStripMenuItem parent,bool clientOnly,bool game,IEnumerable<CaptureWindow>? windows)
    {
        foreach(ToolStripItem item in parent.DropDownItems.Cast<ToolStripItem>().ToArray())item.Dispose();parent.DropDownItems.Clear();
        if(game)
        {
            var automatic=new ToolStripMenuItem(L.T("capture.game.auto")){Font=WindowListFont,Checked=settings.CaptureTarget=="GameWindow"&&settings.GameWindowAutoDetect};
            automatic.Click+=(_,_)=>Try(SelectAutomaticGame);parent.DropDownItems.Add(automatic);parent.DropDownItems.Add(new ToolStripSeparator());
        }
        int windowCount=0;
        if(windows is null)
        {
            parent.DropDownItems.Add(new ToolStripMenuItem("…"){Font=WindowListFont,Enabled=false});
            return;
        }
        foreach(var window in windows)
        {
            string title=game?$"{window.Title} ({window.Process}, PID {window.ProcessId})":window.Title;
            var item=new ToolStripMenuItem(title.Replace("&","&&"),TargetImage(clientOnly?"WindowClient":"Window")){Font=WindowListFont,Tag=window,ToolTipText=window.Process+" · "+window.Title};
            item.MouseEnter+=(s,e)=>PreviewWindow(window,clientOnly);
            item.Checked=game&&settings.CaptureTarget=="GameWindow"&&!settings.GameWindowAutoDetect&&settings.CaptureWindowHandle==window.Handle.ToInt64();
            item.Click+=(s,e)=>Try(()=>SelectWindowMode(window,clientOnly,game));parent.DropDownItems.Add(item);windowCount++;
        }
        if(game&&gameMenuIncomplete)
            AddGameSearchNotice(parent);
        else if(windowCount==0)parent.DropDownItems.Add(new ToolStripMenuItem(L.T(game?(gameMenuCandidatesReady?"capture.game.noTargets":"capture.game.searching"):"target.noWindows")){Font=WindowListFont,Enabled=false});
        // Keep window entries at normal height; only target and display items are doubled.
    }
    void AddGameSearchNotice(ToolStripMenuItem parent)
    {
        const string key="capture.game.searchFailed";
        if(!parent.DropDownItems.ContainsKey(key))
            parent.DropDownItems.Add(new ToolStripMenuItem(L.T(key)){Name=key,Font=WindowListFont,Enabled=false});
    }
    internal void PreviewWindow(CaptureWindow window,bool clientOnly=false)
    {
        if(WindowCapture.OwnedBy(window.Handle,window.ProcessId)&&WindowCapture.TryTargetBounds(window.Handle,clientOnly,out var bounds))windowHighlight.ShowBounds(bounds);else windowHighlight.Clear();
    }
    internal void SelectWindow(CaptureWindow window)=>SelectWindowMode(window,false);
    void SelectWindowMode(CaptureWindow window,bool clientOnly,bool game=false)
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));
        if(!WindowCapture.TryTargetBounds(window.Handle,clientOnly,out var selectedBounds)||selectedBounds.Width<16||selectedBounds.Height<16||
            !WindowCapture.OwnedBy(window.Handle,window.ProcessId))
            throw new InvalidOperationException(L.T("target.windowUnavailable"));
        BeginTargetSelection();
        settings.RecordingTargetPolicy="";settings.GameWindowAutoDetect=false;
        settings.CaptureWindowClientOnly=clientOnly;
        settings.CaptureWindowHandle=window.Handle.ToInt64();settings.CaptureWindowProcessId=window.ProcessId;
        settings.CaptureWindowTitle=window.Title;settings.CaptureWindowProcess=window.Process;
        settings.CaptureTarget=game?"GameWindow":"Window";settings.CaptureDisplay="";
        windowHighlight.Clear();ApplyResolvedDisplayChoice(WindowCapture.RecordingBounds(selectedBounds));
    }
    internal void SelectDisplay(string id)
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));
        if(!Screen.AllScreens.Any(s=>s.DeviceName==id))throw new InvalidOperationException(L.T("ui.079"));
        BeginTargetSelection();
        settings.RecordingTargetPolicy="";settings.CaptureTarget="Display";settings.CaptureDisplay=id;ApplyDisplayChoice();UpdateTargetControls();
    }
    internal void SelectWebcamOnly()
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));BeginTargetSelection();settings.RecordingTargetPolicy="";settings.CaptureTarget="Webcam";settings.CaptureDisplay="";((CheckBox)inputs["Webcam"]).Checked=true;area.Hide();UpdateTargetControls();
    }
    internal void SelectAudioOnly(string? codec=null)
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));
        BeginTargetSelection();
        settings.RecordingTargetPolicy="";settings.CaptureTarget="Audio";settings.CaptureDisplay="";
        settings.AudioCodec=AudioEncodingOptions.Codecs.Contains(codec??"")?codec!:AudioEncodingOptions.Codecs.Contains(settings.AudioCodec)?settings.AudioCodec:"AAC";
        bool autoAudio=!B("SystemAudio")&&!B("Microphone");
        if(autoAudio)((CheckBox)inputs["SystemAudio"]).Checked=true;
        area.Hide();UpdateTargetControls();
        if(autoAudio)SetStatus(L.T("audioOnly.autoSpeaker"),showDialog:false,passive:true);
    }
    void SelectNoRecording()
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));
        BeginTargetSelection();
        settings.RecordingTargetPolicy="";
        settings.CaptureTarget="NoRecording";
        settings.CaptureDisplay="";
        settings.Area=settings.RectangleArea??area.CaptureArea;
        area.Hide();
        UpdateTargetControls();
    }
    void UpdateTargetControls()
    {
        if(!inputs.ContainsKey("Microphone"))return;
        // Hidden targets skip polling. Release the drawing surface and input immediately.
        if(!SupportsDrawing&&drawingController is not null)UpdateDrawing();
        if(NoRecording)
        {
            recordingStartAfterScreenshot=null;
            if(recordingDelayTimer.Enabled)CancelRecordingDelay();
        }
        ThemeControlStyling.SetRecordingButtonState(record,session?.Active==true,NoRecording);
        record.Enabled=!RecordingSaving&&!NoRecording;
        delayButton.Enabled=!NoRecording;
        if(IsHandleCreated&&recordingKeysSuppressed!=NoRecording)RegisterKeys();
        bool idle=!TargetBusy;bool rectangle=settings.CaptureTarget=="Rectangle",audio=settings.CaptureTarget=="Audio";
        audioModeNotice.Text=NoRecording?L.T("target.noRecordingNotice"):audio?L.T("audioOnly.modeNotice"):settings.CaptureTarget=="Webcam"?L.T("webcam.onlyNotice"):"";

        bool game=settings.CaptureTarget=="GameWindow";
        inputs["Cursor"].Enabled=idle&&!audio&&!NoRecording&&!game;RefreshWebcamButton();RefreshLiveAudioControls();
        if(inputs.ContainsKey("AudioCodec"))
        {
            var codec=(ComboBox)inputs["AudioCodec"];if(audio)codec.SelectedItem=settings.AudioCodec;
        }
        if(inputs.ContainsKey("CaptureApi"))
        {
            var api=(ComboBox)inputs["CaptureApi"];
            if(settings.CaptureTarget is "Window" or "GameWindow")
            {
                nonWindowCaptureApi??=S("CaptureApi");
                if(game&&!api.Items.Contains(D3D12GameSource.CaptureApi))api.Items.Add(D3D12GameSource.CaptureApi);
                api.SelectedItem=game?D3D12GameSource.CaptureApi:"WindowsGraphicsCapture";
            }
            else if(nonWindowCaptureApi is string previous){api.SelectedItem=previous;nonWindowCaptureApi=null;}
            if(!game)api.Items.Remove(D3D12GameSource.CaptureApi);
            api.Enabled=idle&&!audio&&!NoRecording&&settings.CaptureTarget is not ("Window" or "GameWindow" or "Webcam");
        }
        string selected=L.T(settings.CaptureTarget switch{"NoRecording"=>"target.noRecording","Audio"=>settings.AudioCodec switch{"MP3"=>"target.audioMp3","Opus"=>"target.audioOpus","FLAC"=>"target.audioFlac","PCM"=>"target.audioWav",_=>"target.audioAac"},"Display"=>"target.display","Window"=>settings.CaptureWindowClientOnly?"target.windowClient":"target.window","Webcam"=>"target.webcamOnly",_=>"target.rectangle"});
        if(settings.CaptureTarget=="Display")selected=DisplayName(Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==settings.CaptureDisplay)??Screen.PrimaryScreen!);
        if(settings.CaptureTarget=="Window")selected=L.T(settings.CaptureWindowClientOnly?"target.windowClient":"target.window")+": "+settings.CaptureWindowTitle;
        if(game)selected=L.T("target.gameWindow")+": "+(settings.GameWindowAutoDetect?L.T("capture.game.auto")+(settings.CaptureWindowHandle==0?"":" — "+settings.CaptureWindowTitle):settings.CaptureWindowTitle);
        if(TargetPolicyLabel.Length>0)selected=L.T(TargetPolicyLabel);
        targetButton.Text=L.T("ui.008").Replace(" ","\n");RefreshTargetIcon();targetButton.AccessibleName=L.T("ui.008");targetButton.AccessibleDescription=selected;
        targetButton.Width=Math.Max(82,targetButton.Text.Split('\n').Max(line=>TextRenderer.MeasureText(line,targetButton.Font).Width)+(targetButton.Image?.Width??24)+18);
        recordHint.SetToolTip(targetButton,L.T("ui.008")+"\n"+selected);
        if(inputs.ContainsKey("Hardware"))UpdateEncoderChoice();
        RefreshRecordingOutputControls();
        foreach(string key in new[]{"Codec","Fps","FixedFps"})
            if(inputs.ContainsKey(key))inputs[key].Enabled=idle&&!NoRecording&&settings.CaptureTarget!="Webcam";
        RefreshContainerButtons();RefreshAudioModeNoticeLayout();RefreshAviFixedFps();
        UpdateAreaInteraction();
        UpdateAreaVisibility();
        RefreshScreenshotButton();
        RefreshPendingSettings();
    }
    void UpdateAreaInteraction()
    {
        bool active=session?.Active==true,saving=RecordingSaving;
        bool locked=active||saving,movementLocked=saving||settings.CaptureTarget!="Rectangle";
        if(area.Locked!=locked||area.MovementLocked!=movementLocked)area.CancelInteraction();
        if(saving&&!area.Saving)area.EndScreenshotFlash();area.Saving=saving;
        area.Locked=locked;area.MovementLocked=movementLocked;area.MovementBounds=active?recordingMonitor:null;
    }
    void RestoreStartupTarget()
    {
        if(!RestoreMissingTargetWindow())ApplyDisplayChoice();
    }

    internal bool RestoreMissingTargetWindow()
    {
        if(settings.RecordingTargetPolicy.Length>0||settings.CaptureTarget=="GameWindow"&&settings.GameWindowAutoDetect)return false;
        if(settings.CaptureTarget is not ("Window" or "GameWindow"))return false;
        try{WindowCapture.Prepare(settings);return false;}
        catch(InvalidOperationException)
        {
            settings.CaptureWindowHandle=0;
            settings.CaptureWindowProcessId=0;
            UseCustomArea();
            SetStatus(L.T("target.windowRestoreFallback"),forceDialog:true);
            return true;
        }
    }

    void ApplyDisplayChoice()=>ApplyResolvedDisplayChoice(null);
    void ApplyResolvedDisplayChoice(Rectangle? verifiedBounds)
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));
        if(settings.CaptureTarget is "Audio" or "Webcam" or "NoRecording"){area.Hide();UpdateTargetControls();return;}
        if(settings.RecordingTargetPolicy.Length==0&&settings.CaptureTarget=="Display")settings.Area=(Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==settings.CaptureDisplay)??throw new InvalidOperationException(L.T("ui.079"))).Bounds;
        if(settings.RecordingTargetPolicy.Length==0&&settings.CaptureTarget is "Window" or "GameWindow" && !(settings.CaptureTarget=="GameWindow"&&settings.GameWindowAutoDetect))settings.Area=verifiedBounds??WindowCapture.Prepare(settings);
        area.FixedArea=settings.CaptureTarget is "Display" or "Window" or "GameWindow";area.FixedAreaLabel=settings.CaptureTarget=="Window"?L.T("target.window"):null;
        if(settings.CaptureTarget=="Rectangle")area.SetArea(settings.Area);else area.Hide();
        UpdateTargetControls();
    }
    // Explicit selection invalidates outstanding starts, even for A -> C -> A.
    // Refreshing a tracked window or resolving a dynamic policy is not a selection.
    int recordingTargetRevision;
    void InvalidateTargetRequests()
    {
        recordingTargetRevision++;
        AutoGameLastError=null;
        ForgetGameCandidate();
    }
    void BeginTargetSelection()
    {
        InvalidateTargetRequests();
        if(settings.RecordingTargetPolicy.Length==0&&settings.CaptureTarget=="Rectangle")settings.RectangleArea=area.CaptureArea;
    }
    void UseCustomArea()
    {
        if(TargetBusy)throw new InvalidOperationException(L.T("ui.078"));
        BeginTargetSelection();
        settings.Area=settings.RectangleArea??area.CaptureArea;
        settings.RecordingTargetPolicy="";settings.CaptureTarget="Rectangle";settings.CaptureDisplay="";area.FixedArea=false;area.FixedAreaLabel=null;settings.AreaHidden=false;
        area.SetArea(settings.Area);UpdateTargetControls();
    }
    void RefreshWindowArea()
    {
        if(settings.CaptureTarget is not ("Window" or "GameWindow")||settings.CaptureWindowHandle==0)return;
        if(!WindowCapture.TrySelectedBounds(settings,out var bounds)){area.Hide();return;}
        if(!TargetBusy)
        {
            bounds=WindowCapture.RecordingBounds(bounds);
            bool resized=settings.Area.Size!=bounds.Size;
            settings.Area=bounds;
            if(resized)activeEncoderSettings?.RefreshWebcamRecordingTarget();
        }
        // Window capture follows the HWND; no editable region window is shown.
        area.Hide();
    }
}

