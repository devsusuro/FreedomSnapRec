using System.Drawing.Imaging;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed class WebcamCanvas:Control
{
    Bitmap? image;
    internal string Position="BottomRight";
    internal int Percent=30,HeightPercent=30;
    internal bool KeepAspect=true;
    internal Size ReferenceSize;
    RectangleF cropRegion=new(0,0,1,1);
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal RectangleF CropRegion
    {
        get=>cropRegion;
        set{if(cropRegion==value)return;cropRegion=value;if(sourceSized||Effects.Blur>0||Effects.Mosaic>0)RefreshEffects();}
    }
    internal event Action<int,int,float,float>? DimensionsChanged;
    internal bool ShowCamera=true;
    internal bool HasFrame=>image is not null;
    internal bool Interacting=>dragging;
    internal string Status="";
    internal WebcamCanvas(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Color.FromArgb(35,35,35);}
    byte[]? raw,effectPixels;int rawWidth,rawHeight;bool sourceSized;
    WebcamPreviewFrame? frameOwnership;
    internal float X=1,Y=1;
    internal double ViewportAspect=16.0/9;
    internal WebcamEffectOptions Effects=new(0,0,new(0,0,1,1),new(0,0,1,1));
    internal event Action<float,float>? PositionChanged;
    internal event Action<int,float,float>? SizePositionChanged;
    RectEdges resizeEdges;Rectangle resizeStart;
    bool dragging;Point dragStart;float startX,startY;
    internal Bitmap? Snapshot()
    {
        if(raw is null)return null;return BitmapFrom(raw,rawWidth,rawHeight);
    }
    static Bitmap BitmapFrom(byte[] bytes,int width,int height,Bitmap? previous=null)
    {
        if(bytes.Length!=checked(width*height*4))throw new ArgumentException(nameof(bytes));
        var next=previous is not null&&previous.Width==width&&previous.Height==height
            ?previous:new Bitmap(width,height,PixelFormat.Format32bppArgb);
        try
        {
            var data=next.LockBits(new Rectangle(0,0,width,height),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
            try
            {
                Marshal.Copy(bytes,0,data.Scan0,bytes.Length);
                WebcamEffects.MakeOpaque(data,width,height);
            }
            finally{next.UnlockBits(data);}
        }
        catch{if(!ReferenceEquals(next,previous))next.Dispose();throw;}
        return next;
    }
    internal void SetFrame(byte[] bytes,int width=480,int height=270)
    {
        var processed=bytes;
        if(Effects.Blur>0||Effects.Mosaic>0)
        {
            if(effectPixels?.Length!=bytes.Length)effectPixels=new byte[bytes.Length];
            bytes.AsSpan().CopyTo(effectPixels);
            processed=effectPixels;
            WebcamEffects.ApplyWithinCrop(processed,width,height,Effects,WebcamEffects.Pixels(CropRegion,width,height));
        }
        var next=BitmapFrom(processed,width,height,image);
        sourceSized=false;raw=bytes;rawWidth=width;rawHeight=height;
        if(!ReferenceEquals(image,next)){image?.Dispose();image=next;}
        Status="";Invalidate();
    }
    internal void SetSourceFrame(byte[] bytes,Size size)
    {
        var crop=WebcamEffects.Pixels(CropRegion,size.Width,size.Height);
        var processed=bytes;
        if(Effects.Blur>0||Effects.Mosaic>0)
        {
            if(effectPixels?.Length!=bytes.Length)effectPixels=new byte[bytes.Length];
            WebcamEffects.CopyCrop(bytes,effectPixels,size.Width,crop);
            processed=effectPixels;
            WebcamEffects.ApplyWithinCrop(processed,size.Width,size.Height,Effects,crop);
        }
        int width=Math.Min(WebcamPreviewStream.Width,size.Width);
        int height=Math.Max(1,(int)Math.Round((double)width*size.Height/size.Width));
        var next=image is not null&&image.Width==width&&image.Height==height
            ?image:new Bitmap(width,height,PixelFormat.Format32bppArgb);
        try
        {
            using var graphics=Graphics.FromImage(next);
            using var attributes=new ImageAttributes();
            attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
            graphics.CompositingMode=System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            graphics.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            WebcamOverlayRecording.DrawOpaque(graphics,processed,size,new Rectangle(0,0,width,height),crop,attributes);
        }
        catch{if(!ReferenceEquals(image,next))next.Dispose();throw;}
        sourceSized=true;raw=bytes;rawWidth=size.Width;rawHeight=size.Height;
        if(!ReferenceEquals(image,next)){image?.Dispose();image=next;}
        Status="";Invalidate();
    }
    internal void DisplayFrame(byte[] pixels,Size size,bool native,WebcamPreviewFrame? owned)
    {
        if(native)SetSourceFrame(pixels,size);
        else SetFrame(pixels,size.Width,size.Height);
        var previous=frameOwnership;
        frameOwnership=owned;
        previous?.Dispose();
    }
    internal void RefreshEffects()
    {
        if(raw is null)return;
        if(sourceSized)SetSourceFrame(raw,new Size(rawWidth,rawHeight));
        else SetFrame(raw,rawWidth,rawHeight);
    }
    Rectangle Scene
    {
        get{int w=Math.Max(1,ClientSize.Width-16),h=Math.Max(1,(int)(w/ViewportAspect));if(h>ClientSize.Height-20){h=Math.Max(1,ClientSize.Height-20);w=Math.Max(1,(int)(h*ViewportAspect));}return new Rectangle((Width-w)/2,(Height-h)/2,w,h);}
    }
    internal static Rectangle DragBounds(Rectangle area,Size camera,int percent,float x,float y)
    {
        double scale=Math.Min((double)area.Width/camera.Width,(double)area.Height/camera.Height)*percent/100;
        int w=Math.Max(1,(int)(camera.Width*scale)),h=Math.Max(1,(int)(camera.Height*scale));
        return new Rectangle(area.Left+(int)((area.Width-w)*x),area.Top+(int)((area.Height-h)*y),w,h);
    }
    Size OriginalSize=>ReferenceSize.IsEmpty?image?.Size??new Size(16,9):ReferenceSize;
    Rectangle CameraBounds
    {
        get{var size=WebcamFormatSelection.RequiredSize(Scene.Size,OriginalSize,Percent,KeepAspect?Percent:HeightPercent);return new Rectangle(Scene.Left+(int)((Scene.Width-size.Width)*X),Scene.Top+(int)((Scene.Height-size.Height)*Y),size.Width,size.Height);}
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);if(e.Button!=MouseButtons.Left||image is null||!ShowCamera)return;
        resizeEdges=RectangleHandles.Hit(CameraBounds,e.Location);if(resizeEdges==RectEdges.None&&!CameraBounds.Contains(e.Location))return;resizeStart=CameraBounds;
        dragging=true;dragStart=e.Location;startX=X;startY=Y;Capture=true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);var hit=ShowCamera&&image is not null?RectangleHandles.Hit(CameraBounds,e.Location):RectEdges.None;
        Cursor=hit!=RectEdges.None?RectangleHandles.CursorFor(hit):ShowCamera&&image is not null&&CameraBounds.Contains(e.Location)?Cursors.SizeAll:Cursors.Default;if(!dragging)return;
        if(resizeEdges!=RectEdges.None&&image is not null)
        {
            var delta=new Point(e.X-dragStart.X,e.Y-dragStart.Y);
            var fit=WebcamFormatSelection.RequiredSize(Scene.Size,OriginalSize,100,100);
            var r=WebcamOverlayGeometry.Resize(resizeStart,Scene,fit,delta,resizeEdges,KeepAspect);
            int percent=Math.Clamp((int)Math.Round(100.0*r.Width/fit.Width),5,150),height=KeepAspect?percent:Math.Clamp((int)Math.Round(100.0*r.Height/fit.Height),5,150);
            var size=WebcamFormatSelection.RequiredSize(Scene.Size,OriginalSize,percent,height);
            X=WebcamOverlayGeometry.PositionRatio(r.Left,Scene.Left,Scene.Width-size.Width);Y=WebcamOverlayGeometry.PositionRatio(r.Top,Scene.Top,Scene.Height-size.Height);
            Percent=percent;HeightPercent=height;DimensionsChanged?.Invoke(percent,height,X,Y);SizePositionChanged?.Invoke(percent,X,Y);Invalidate();return;
        }
        int dx=Scene.Width-CameraBounds.Width,dy=Scene.Height-CameraBounds.Height;
        X=dx!=0?Math.Clamp(startX+(float)(e.X-dragStart.X)/dx,0,1):startX;Y=dy!=0?Math.Clamp(startY+(float)(e.Y-dragStart.Y)/dy,0,1):startY;
        PositionChanged?.Invoke(X,Y);Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)dragging=false;}
    internal void DisposeFrame(){dragging=false;Capture=false;image?.Dispose();image=null;raw=effectPixels=null;frameOwnership?.Dispose();frameOwnership=null;Invalidate();}
    protected override void Dispose(bool disposing){if(disposing)DisposeFrame();base.Dispose(disposing);}
    internal static Rectangle OverlayBounds(Rectangle area,string position,int percent)
    {
        if(position=="Full"){int w=Math.Max(1,area.Width*percent/100),h=Math.Max(1,area.Height*percent/100);return new Rectangle(area.Left+(area.Width-w)/2,area.Top+(area.Height-h)/2,w,h);}
        int width=Math.Max(1,area.Width*percent/100),height=Math.Max(1,area.Height*percent/100);
        return new Rectangle(position.EndsWith("Right")?area.Right-width:area.Left,position.StartsWith("Bottom")?area.Bottom-height:area.Top,width,height);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);var g=e.Graphics;var area=Scene;
        using var light=new SolidBrush(Color.FromArgb(215,215,215));using var dark=new SolidBrush(Color.FromArgb(175,175,175));
        for(int y=area.Top;y<area.Bottom;y+=12)for(int x=area.Left;x<area.Right;x+=12)g.FillRectangle(((x-area.Left)/12+(y-area.Top)/12)%2==0?light:dark,x,y,Math.Min(12,area.Right-x),Math.Min(12,area.Bottom-y));
        if(ShowCamera&&image is not null){var target=CameraBounds;var saved=g.Save();g.SetClip(area,System.Drawing.Drawing2D.CombineMode.Intersect);var crop=sourceSized?new Rectangle(Point.Empty,image.Size):WebcamEffects.Pixels(CropRegion,image.Width,image.Height);WebcamEffects.DrawCrop(g,image,target,crop);g.DrawRectangle(Pens.DimGray,target);g.Restore(saved);}
        if(Status.Length>0)TextRenderer.DrawText(g,Status,Font,Rectangle.Inflate(area,-12,-12),Color.White,Color.FromArgb(50,50,50),TextFormatFlags.WordBreak|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        g.DrawRectangle(Pens.Gray,area);
    }
}
internal sealed class WebcamPositionButton(string position):RadioButton
{
    internal string PositionId=>position;
    protected override void OnPaint(PaintEventArgs e)
    {
        if(AppButtonDrawing.UseCustom(this))AppButtonDrawing.Face(this,e.Graphics,Checked);
        else{var colors=AppButtonDrawing.Colors(this);e.Graphics.Clear(!Enabled?colors.DisabledBackground:Checked?colors.OnBackground:colors.OffBackground);e.Graphics.DrawRectangle(Checked?Pens.SteelBlue:Pens.Gray,0,0,Width-1,Height-1);}
        using var ink=new SolidBrush(AppButtonDrawing.Ink(this,Checked));using var edge=new Pen(ink);
        var area=new Rectangle(10,9,Width-20,Height-18);e.Graphics.DrawRectangle(edge,area);
        e.Graphics.FillRectangle(ink,WebcamCanvas.OverlayBounds(Rectangle.Inflate(area,-2,-2),position,position=="Full"?100:40));
        if(Focused)ControlPaint.DrawFocusRectangle(e.Graphics,ClientRectangle);
    }
}
internal sealed partial class EncoderSettingsForm
{
    internal readonly ComboBox WebcamDeviceList=new AppComboBox(){Width=250,DropDownStyle=ComboBoxStyle.DropDownList};
    internal readonly ComboBox WebcamFormatList=new AppComboBox(){Width=240,DropDownStyle=ComboBoxStyle.DropDownList,DropDownWidth=510};
    internal readonly RadioButton WebcamOverlay=new(){AutoSize=true},WebcamSeparate=new(){AutoSize=true};
    internal readonly CheckBox WebcamDisplay=new(){AutoSize=true,MaximumSize=new Size(555,0)};
    internal readonly HotkeyBox WebcamPreviewKey=new(Settings.DefaultOverlayPreviewKey){Width=160};
    internal readonly TrackBar WebcamScale=new(){Minimum=5,Maximum=150,AutoSize=false,Height=32,Width=220,TickStyle=TickStyle.None};
    internal readonly WebcamCanvas webcamCanvas=new(){Dock=DockStyle.Fill};
    internal readonly TrackBar WebcamHeightScale=new(){Minimum=5,Maximum=150,AutoSize=false,Height=32,Width=220,TickStyle=TickStyle.None};
    internal readonly CheckBox WebcamKeepAspect=new(){AutoSize=true};
    internal readonly Label WebcamAutoFormat=new(){AutoSize=false,Width=190,Height=48,TextAlign=ContentAlignment.MiddleLeft};
    readonly Label webcamHeightValue=new(){AutoSize=true};
    readonly System.Windows.Forms.Timer webcamAutoTimer=new(){Interval=350};
    bool webcamDimensionSync;RectangleF webcamCropRegion;
    Size normalMinimum;int webcamSettingsWidth;
    readonly Label webcamStatus=new(){AutoSize=true,MaximumSize=new Size(540,0)},webcamScaleValue=new(){AutoSize=true};
    readonly Label webcamFormatNotice=new(){AutoSize=true,MaximumSize=new Size(540,0),Visible=false,ForeColor=Color.Firebrick};
    readonly List<WebcamPositionButton> webcamPositions=new();
    readonly CancellationTokenSource webcamLifetime=new();
    IWebcamPreview? webcamStream;
    internal Func<string,WebcamDevice,WebcamFormat?,Action<byte[]>,Action<string>,IWebcamPreview>? WebcamPreviewFactory;
    readonly record struct PreviewRequestKey(string Executable,string Device,string? Format,bool Native,int TargetFps);
    PreviewRequestKey? previewInputKey,previewOpeningKey,previewFailedKey;
    WebcamFormat? previewActualFormat;
    Task webcamReleased=Task.CompletedTask;
    internal Task WebcamInputReleased=>webcamReleased;
    internal Action<string,Task>? WebcamReleaseStarted;
    internal Func<string,Task>? PendingWebcamRelease;
    string? webcamStreamDevice,webcamReleasedDevice;
    Task WaitForWebcamInput(string deviceId)
    {
        var previous=PendingWebcamRelease?.Invoke(deviceId)??Task.CompletedTask;
        bool sameDevice=string.IsNullOrEmpty(webcamReleasedDevice)||webcamReleasedDevice==deviceId;
        var release=!sameDevice||webcamReleased.IsCompletedSuccessfully||ReferenceEquals(webcamReleased,previous)
            ?previous:Task.WhenAll(webcamReleased,previous);
        return release.WaitAsync(webcamLifetime.Token);
    }
    TabPage webcamPage=null!;
    bool webcamDisposed;
    bool webcamLoaded,webcamLoading,webcamFormatsReady,webcamCapturing,webcamExpanded;
    (string Device,string Format)? editedWebcamInput;
    (string Device,string Format) WebcamInput=>editedWebcamInput??(settings.WebcamDevice,settings.WebcamFormat);
    Size beforeWebcamSize;Point beforeWebcamLocation;
    int webcamRequest,webcamStreamVersion;
    string WebcamExecutable=>Path.Combine(ToolPaths.Resolve(ToolsFolder.Text,AppContext.BaseDirectory),"ffmpeg.exe");
    string? webcamCatalogExecutable;
    void DisposeWebcamSettings()
    {
        if(webcamDisposed)return;webcamDisposed=true;cameraDeviceRefresh.Dispose();webcamAutoTimer.Dispose();StopWebcamPreview();webcamLifetime.Cancel();webcamLifetime.Dispose();webcamCanvas.DisposeFrame();
    }
    void InitializeWebcamSettings()
    {
        Pages[4]=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(16)};
        webcamPage.Controls.Add(webcamCanvas);webcamPage.Controls.Add(Pages[4]);Pages[4].Dock=DockStyle.Left;Pages[4].Width=630;
        var panel=Pages[4];
        FlowLayoutPanel Row(string label,int labelWidth=180){var r=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(580,0),WrapContents=true};r.Controls.Add(new Label{Text=label,AutoSize=true,MinimumSize=new Size(labelWidth,30),TextAlign=ContentAlignment.MiddleLeft});panel.Controls.Add(r);return r;}
        panel.Controls.Add(new Label{Text=L.T("webcam.settingsOnly"),AutoSize=true,MaximumSize=new Size(545,0),ForeColor=Color.DarkSlateGray});
        var modes=new TableLayoutPanel{AutoSize=true,ColumnCount=2,RowCount=2,Margin=new Padding(3,12,3,8)};
        WebcamOverlay.Text=L.T("webcam.overlay");WebcamSeparate.Text=L.T("webcam.separate");WebcamOverlay.Checked=settings.WebcamSaveMode!="Separate";WebcamSeparate.Checked=!WebcamOverlay.Checked;
        modes.Controls.Add(WebcamOverlay,0,0);modes.SetColumnSpan(WebcamOverlay,2);modes.Controls.Add(WebcamSeparate,0,1);
        help.Add(modes,"webcam_recording",L.T("tabs.webcam"),L.T("webcam.recordHelpSummary"));modes.SetCellPosition(modes.Controls[modes.Controls.Count-1],new TableLayoutPanelCellPosition(1,1));panel.Controls.Add(modes);
        var deviceRow=Row(L.T("webcam.device"),105);deviceRow.Name="webcamDeviceRow";deviceRow.WrapContents=false;CameraSettingsButton.Text=L.T("webcam.cameraSettings");CameraSettingsButton.Width=TextRenderer.MeasureText(CameraSettingsButton.Text,Font).Width+20;WebcamDeviceList.Width=360-CameraSettingsButton.Width-6;deviceRow.Controls.AddRange([WebcamDeviceList,CameraSettingsButton]);CameraSettingsButton.Click+=async(s,e)=>await OpenCameraSettings();
        var formatRow=new TableLayoutPanel{Name="webcamFormatRow",AutoSize=true,ColumnCount=3,RowCount=1,Margin=new Padding(3)};
        formatRow.Controls.Add(new Label{Text=L.T("webcam.format"),Width=105,Height=30,TextAlign=ContentAlignment.MiddleLeft,Anchor=AnchorStyles.Left},0,0);WebcamFormatList.Anchor=AnchorStyles.Left;WebcamAutoFormat.Anchor=AnchorStyles.Left;formatRow.Controls.Add(WebcamFormatList,1,0);formatRow.Controls.Add(WebcamAutoFormat,2,0);panel.Controls.Add(formatRow);var inputHelp=new FlowLayoutPanel{AutoSize=true,Margin=Padding.Empty};help.Add(inputHelp,"webcam_input_format",L.T("webcam.inputFormatHelp"),L.T("webcam.inputFormatSummary"));formatRow.Controls.Add(inputHelp,2,1);
        var refresh=new Button{Name="webcamRefreshDevices",Text=L.T("webcam.refresh"),AutoSize=false,Height=24,Width=TextRenderer.MeasureText(L.T("webcam.refresh"),Font).Width+18,Margin=new Padding(114,0,3,0)};
        panel.Controls.Add(refresh);panel.Controls.SetChildIndex(refresh,panel.Controls.GetChildIndex(deviceRow)+1);deviceRow.Margin=new Padding(3,3,3,0);formatRow.Margin=new Padding(3,0,3,3);
        refresh.Click+=async(s,e)=>{WebcamCatalog.Invalidate();await LoadWebcams();};
        WebcamDisplay.Text=L.T("webcam.display");WebcamDisplay.Checked=settings.WebcamShowPreview;AddOverlayDisplayHelp(panel,WebcamDisplay,"webcam_display");
        var keyRow=Row("└ "+L.T("webcam.previewKey"),0);keyRow.Name="webcamPreviewKeyRow";keyRow.Controls.OfType<Label>().Single().AutoSize=true;InitializeShortcutDraft("WebcamPreviewKey",WebcamPreviewKey,settings.WebcamPreviewKey);keyRow.Controls.Add(WebcamPreviewKey);var caption=keyRow.Controls.OfType<Label>().Single();caption.Margin=new Padding(TextRenderer.MeasureText("가",Font).Width,3,3,3);var clear=new Button{Text=L.T("ui.054"),AutoSize=true};clear.Text=L.T("webcam.clear");clear.Click+=(s,e)=>WebcamPreviewKey.ClearShortcut();keyRow.Controls.Add(clear);AddOverlayShortcutHelp(keyRow,WebcamPreviewKey,clear);
        WebcamPreviewKey.CaptureChanged+=value=>webcamCapturing=value;
        AddTargetShortcutsButton(panel,"WebcamToggleKey");
        WebcamScale.Value=settings.WebcamSize;WebcamHeightScale.Value=settings.WebcamKeepAspect?settings.WebcamSize:settings.WebcamHeightSize;WebcamKeepAspect.Text=L.T("webcam.keepAspect");WebcamKeepAspect.Checked=settings.WebcamKeepAspect;webcamCropRegion=settings.WebcamCropRegion;
        int sizeLabelWidth=(180+Math.Max(TextRenderer.MeasureText(L.T("webcam.width"),Font).Width,TextRenderer.MeasureText(L.T("webcam.height"),Font).Width))/2;
        var sizes=new TableLayoutPanel{Name="webcamSizeRows",AutoSize=true,ColumnCount=4,RowCount=2,Margin=new Padding(3,3,3,0)};
        for(int i=0;i<2;i++)
        {
            sizes.RowStyles.Add(new RowStyle(SizeType.Absolute,36));
            var label=new Label{Text=L.T(i==0?"webcam.width":"webcam.height"),Width=sizeLabelWidth,Height=32,TextAlign=ContentAlignment.MiddleLeft};
            var slider=i==0?WebcamScale:WebcamHeightScale;slider.Margin=new Padding(3,2,3,2);
            var value=i==0?webcamScaleValue:webcamHeightValue;value.AutoSize=false;value.Size=new Size(54,32);value.TextAlign=ContentAlignment.MiddleLeft;
            sizes.Controls.Add(label,0,i);sizes.Controls.Add(slider,1,i);sizes.Controls.Add(value,2,i);
        }
        var resetSize=new Button{Name="webcamResetSize",Text=L.T("webcam.resetSize"),Width=80,Height=66};sizes.Controls.Add(resetSize,3,0);sizes.SetRowSpan(resetSize,2);
        resetSize.Click+=(s,e)=>{webcamDimensionSync=true;try{WebcamScale.Value=WebcamHeightScale.Value=30;}finally{webcamDimensionSync=false;}UpdateWebcamCanvas();};panel.Controls.Add(sizes);panel.Controls.Add(WebcamKeepAspect);
        var cropAndPosition=new FlowLayoutPanel{Name="webcamCropAndPosition",AutoSize=true,WrapContents=false,MaximumSize=new Size(580,0),Margin=new Padding(0,0,3,0)};panel.Controls.Add(cropAndPosition);
        var cropGroup=new FlowLayoutPanel{Name="webcamCropGroup",AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new Padding(0,24,6,0)};cropAndPosition.Controls.Add(cropGroup);
        var cropRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};cropRow.Controls.Add(new Label{Text=L.T("webcam.crop"),Width=100,Height=48,Margin=Padding.Empty,TextAlign=ContentAlignment.MiddleLeft});cropGroup.Controls.Add(cropRow);
        var crop=new Button{Name="webcamCropArea",Text=L.T("webcam.chooseCropAreaButton"),Width=Math.Max(100,TextRenderer.MeasureText(L.T("webcam.chooseCropAreaButton"),Font).Width+12),Height=48};cropRow.Controls.Add(crop);
        crop.Click+=(s,e)=>{using var image=webcamCanvas.Snapshot();if(image is null){HelpService.ShowText(this,L.T("webcam.crop"),L.T("webcam.waitFrame"));return;}using var dialog=new WebcamEffectRegionForm(image,webcamCropRegion,null,(int)AreaArrowInitialDelay.Value,(int)AreaArrowRepeatDelay.Value);if(dialog.ShowDialog(this)==DialogResult.OK)SetWebcamCrop(dialog.RegionSelection);};
        var quickGroup=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};cropAndPosition.Controls.Add(quickGroup);quickGroup.Controls.Add(new Label{Text=L.T("webcam.quickPosition"),AutoSize=true,Margin=new Padding(3,0,3,2)});
        var positions=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        foreach(string id in new[]{"TopLeft","TopRight","BottomLeft","BottomRight","Full"})
        {
            var button=new WebcamPositionButton(id){Appearance=Appearance.Button,AutoSize=false,Size=new Size(62,46),AccessibleName=L.T("webcam.position."+id),Checked=settings.WebcamPosition==id};
            positions.Controls.Add(button);webcamPositions.Add(button);button.CheckedChanged+=(s,e)=>QuickWebcamPosition(button,id);
        }
        quickGroup.Controls.Add(positions);panel.Controls.Add(webcamFormatNotice);panel.Controls.Add(webcamStatus);webcamStatus.Visible=webcamStatus.Text.Length>0;webcamStatus.TextChanged+=(s,e)=>webcamStatus.Visible=webcamStatus.Text.Length>0;
        WebcamDisplay.CheckedChanged+=(s,e)=>UpdateWebcamCanvas();WebcamScale.ValueChanged+=(s,e)=>ChangeWebcamDimensions(false);WebcamHeightScale.ValueChanged+=(s,e)=>ChangeWebcamDimensions(true);WebcamKeepAspect.CheckedChanged+=(s,e)=>ChangeWebcamDimensions(false);
        webcamAutoTimer.Tick+=(s,e)=>ApplyPendingWebcamFormat();
        WebcamDeviceList.SelectedIndexChanged+=async(s,e)=>
        {
            if(webcamLoading||WebcamDeviceList.SelectedItem is not WebcamDevice device)return;
            editedWebcamInput=(device.Id,device.Id==WebcamInput.Device?WebcamInput.Format:"");
            await LoadWebcamFormats();
        };
        WebcamFormatList.SelectedIndexChanged+=(s,e)=>
        {
            if(webcamLoading||!webcamFormatsReady||WebcamDeviceList.SelectedItem is not WebcamDevice device||
                WebcamFormatList.SelectedIndex<0)return;
            editedWebcamInput=(device.Id,(WebcamFormatList.SelectedItem as WebcamFormat)?.Id??"");
            UpdateWebcamFormatNotice();
            UpdateWebcamCanvas();StartWebcamPreview();
        };
        ToolsFolder.TextChanged+=(_,_)=>ForgetWebcamCatalog();
        FfmpegUpdated+=()=>{WebcamCatalog.Invalidate();ForgetWebcamCatalog();};
        Tabs.SelectedIndexChanged+=async(s,e)=>await WebcamTabChanged();
        Activated+=(_,_)=>RefreshWebcamRecordingTarget();
        InitializeCameraDeviceRefresh();Shown+=async(s,e)=>await WebcamTabChanged();FormClosing+=(s,e)=>StopWebcamPreview();InitializeWebcamExtras(panel);UpdateWebcamCanvas();
    }
    async Task WebcamTabChanged()
    {
        if(Tabs.SelectedTab!=webcamPage&&Tabs.SelectedTab!=textPage&&Tabs.SelectedTab!=fpsPage)
        {
            StopWebcamPreview();if(webcamExpanded){webcamChangingBounds=true;try{MinimumSize=normalMinimum;Size=beforeWebcamSize;Location=beforeWebcamLocation;webcamExpanded=false;ClampSettingsToOwner();}finally{webcamChangingBounds=false;}}return;
        }
        if(!webcamExpanded)
        {
            webcamChangingBounds=true;try{beforeWebcamSize=Size;beforeWebcamLocation=Location;normalMinimum=MinimumSize;var work=SettingsWorkArea;
            webcamSettingsWidth=Math.Max(630,Pages[4].Controls[2].PreferredSize.Width+Pages[4].Padding.Horizontal+SystemInformation.VerticalScrollBarWidth+6);Pages[4].Width=webcamSettingsWidth;MinimumSize=new Size(Math.Min(work.Width,webcamSettingsWidth+230),MinimumSize.Height);Width=Math.Min(work.Width,Math.Max(webcamSettingsWidth+430,Width+410));Height=Math.Min(work.Height,Math.Max(650,Height));Top=Math.Clamp(Top,work.Top,Math.Max(work.Top,work.Bottom-Height));Left=Math.Clamp(Left,work.Left,Math.Max(work.Left,work.Right-Width));webcamExpanded=true;}finally{webcamChangingBounds=false;}
        }
        if(Tabs.SelectedTab!=webcamPage){StopWebcamPreview();return;}
        UpdateWebcamCanvas();
        if(!webcamLoaded)await LoadWebcams();
        else
        {
            await RefreshChangedCameraDevices();
            if(!webcamFormatsReady&&!webcamLoading)await LoadWebcamFormats();
            else StartWebcamPreview();
        }
    }
    WebcamDevice? DesiredWebcamDevice()
    {
        var devices=WebcamDeviceList.Items.OfType<WebcamDevice>();
        string id=WebcamInput.Device;
        return id.Length==0?devices.FirstOrDefault():devices.FirstOrDefault(d=>d.Id==id);
    }
    void SelectWebcamFormat()
    {
        string id=WebcamInput.Format;
        WebcamFormatList.SelectedItem=WebcamFormatList.Items.OfType<WebcamFormat>().FirstOrDefault(f=>f.Id==id);
        if(WebcamFormatList.SelectedIndex<0&&WebcamFormatList.Items.Count>0)WebcamFormatList.SelectedIndex=0;
        UpdateWebcamFormatNotice();
    }
    void UpdateWebcamFormatNotice()
    {
        webcamFormatNotice.Text=!webcamFormatsReady?"":MissingWebcamFormat(WebcamInput)?L.T("webcam.unavailableFormat"):
            WebcamFormatList.Items.Count<=1?L.T("webcam.previewFormatsUnconfirmed"):"";
        webcamFormatNotice.Visible=webcamFormatNotice.Text.Length>0;
    }
    bool MissingWebcamFormat((string Device,string Format) input)
        =>webcamFormatsReady&&input.Format.Length>0&&WebcamDeviceList.SelectedItem is WebcamDevice device&&
            (input.Device.Length==0||device.Id==input.Device)&&
            WebcamFormatList.SelectedItem is string&&WebcamFormatList.Items.Count>1;

    internal void RefreshSharedWebcamInput()
    {
        if(editedWebcamInput is not null||!webcamLoaded||webcamLoading)return;
        var desired=DesiredWebcamDevice();
        bool changedDevice=!Equals(WebcamDeviceList.SelectedItem,desired);
        webcamLoading=true;
        try
        {
            if(changedDevice)
            {
                StopWebcamPreview();
                WebcamDeviceList.SelectedItem=desired;
                webcamFormatsReady=false;
                UpdateWebcamFormatNotice();
                WebcamFormatList.Enabled=false;
                WebcamFormatList.Items.Clear();
                webcamStatus.Text=L.T(desired is null?"webcam.none":"webcam.loading");
                RefreshCameraSettingsButton(null);
            }
            else if(webcamFormatsReady)SelectWebcamFormat();
        }
        finally{webcamLoading=false;}
        if(Visible&&Tabs.SelectedTab==webcamPage&&!webcamFormatsReady)_=LoadWebcamFormats();
        else{UpdateWebcamCanvas();StartWebcamPreview();}
    }
    void ForgetWebcamCatalog()
    {
        if(webcamDisposed||(!webcamLoaded&&!webcamLoading&&!webcamFormatsReady))return;
        ++webcamRequest;
        StopWebcamPreview();
        webcamLoaded=webcamFormatsReady=false;
        webcamCatalogExecutable=null;
        webcamLoading=true;
        try
        {
            WebcamDeviceList.Items.Clear();
            WebcamFormatList.Items.Clear();
            CameraSettingsButton.Enabled=WebcamDeviceList.Enabled=WebcamFormatList.Enabled=false;
            WebcamAutoFormat.Text=webcamStatus.Text=webcamCanvas.Status="";
            UpdateWebcamFormatNotice();
        }
        finally{webcamLoading=false;}
    }
    bool CurrentWebcamRequest(int request)=>!webcamDisposed&&!IsDisposed&&!Disposing&&request==webcamRequest;
    async Task LoadWebcams()
    {
        if(webcamDisposed||webcamLifetime.IsCancellationRequested||webcamLoading)return;
        int request=++webcamRequest;
        StopWebcamPreview();CameraSettingsButton.Enabled=false;webcamLoading=true;webcamFormatsReady=false;UpdateWebcamFormatNotice();WebcamDeviceList.Enabled=false;WebcamFormatList.Enabled=false;webcamStatus.Text=L.T("webcam.loading");
        try
        {
            string executable=WebcamExecutable;
            var catalog=await ReadCurrentWebcamDevices(executable,request,CameraDeviceIdentity());
            if(catalog is not {} fresh||!CurrentWebcamRequest(request))return;
            var devices=fresh.Devices;
            cameraDeviceSignature=fresh.Signature;
            webcamCatalogExecutable=executable;
            WebcamDeviceList.Items.Clear();WebcamDeviceList.Items.AddRange(devices);WebcamDeviceList.SelectedItem=DesiredWebcamDevice();webcamLoaded=true;webcamStatus.Text=devices.Length==0?L.T("webcam.none"):"";
        }
        catch(Exception e)
        {
            if(!CurrentWebcamRequest(request))return;
            webcamLoaded=false;webcamCatalogExecutable=null;
            webcamStatus.Text=L.T("webcam.loadFailed")+(e is OperationCanceledException?"":" "+e.Message);
            webcamCanvas.Status=webcamStatus.Text;webcamCanvas.Invalidate();
            return;
        }
        finally{if(CurrentWebcamRequest(request)){webcamLoading=false;WebcamDeviceList.Enabled=webcamLoaded;}}
        if(CurrentWebcamRequest(request))await LoadWebcamFormats();
    }
    async Task LoadWebcamFormats()
    {
        StopWebcamPreview();CameraSettingsButton.Enabled=false;int request=++webcamRequest;webcamFormatsReady=false;UpdateWebcamFormatNotice();
        if(WebcamDeviceList.SelectedItem is not WebcamDevice device){WebcamFormatList.Items.Clear();WebcamFormatList.Enabled=false;webcamStatus.Text=L.T("webcam.none");webcamCanvas.Status=webcamStatus.Text;webcamCanvas.Invalidate();return;}
        webcamLoading=true;WebcamDeviceList.Enabled=false;WebcamFormatList.Enabled=false;webcamStatus.Text=L.T("webcam.loading");
        WebcamFormatList.Items.Clear();
        try
        {
            await WaitForWebcamInput(device.Id);if(!CurrentWebcamRequest(request))return;
            var formats=await WebcamCatalog.Formats(webcamCatalogExecutable??WebcamExecutable,device,webcamLifetime.Token);if(!CurrentWebcamRequest(request))return;
            if(Equals(device,DesiredWebcamDevice()))
            {
                WebcamFormatList.Items.Clear();WebcamFormatList.Items.Add(L.T("webcam.autoFormat"));WebcamFormatList.Items.AddRange(formats);
                webcamFormatsReady=true;
                SelectWebcamFormat();
                webcamStatus.Text="";
            }
        }
        catch(OperationCanceledException){if(CurrentWebcamRequest(request))webcamStatus.Text=L.T("webcam.loadFailed");}
        catch(Exception e){if(CurrentWebcamRequest(request))webcamStatus.Text=L.T("webcam.loadFailed")+" "+e.Message;}
        finally{if(CurrentWebcamRequest(request)){webcamLoading=false;WebcamDeviceList.Enabled=true;WebcamFormatList.Enabled=webcamFormatsReady;}}
        if(!CurrentWebcamRequest(request))return;
        var desired=DesiredWebcamDevice();
        if(!Equals(device,desired))
        {
            webcamLoading=true;
            try{WebcamDeviceList.SelectedItem=desired;}
            finally{webcamLoading=false;}
            await LoadWebcamFormats();
            return;
        }
        RefreshCameraSettingsButton(device);StartWebcamPreview();
    }
    internal void StopWebcamPreview(bool keepFrame=false)
    {
        checkFailureAfterNotice=previewReceivedFrame=retryDisconnectedPreview=false;
        webcamAutoTimer.Stop();webcamStreamVersion++;previewInputKey=previewOpeningKey=previewFailedKey=null;previewActualFormat=null;
        if(webcamStream is {} stream)
        {
            stream.Dispose();webcamReleased=stream.Completion;
            webcamReleasedDevice=webcamStreamDevice??settings.WebcamDevice;
            WebcamReleaseStarted?.Invoke(webcamReleasedDevice,webcamReleased);
        }
        webcamStream=null;webcamStreamDevice=null;
        if(!keepFrame)webcamCanvas.DisposeFrame();
    }
    bool NativeWebcamPreview(WebcamFormat? format)=>WebcamPreviewFactory is null&&format is not null&&webcamCropRegion!=new RectangleF(0,0,1,1);
    PreviewRequestKey PreviewKey(WebcamDevice device,WebcamFormat? format)
    {
        int targetFps=WebcamFormatList.SelectedItem is WebcamFormat?0:PreviewTargetFps;
        var requested=new PreviewRequestKey(webcamCatalogExecutable??WebcamExecutable,device.Id,format?.Id,NativeWebcamPreview(format),targetFps);
        // If automatic negotiation chose a fallback, the new target rate may prefer another input.
        if(targetFps>0&&webcamStream is not null&&previewActualFormat is {} actual&&actual.Id==requested.Format&&
            previewInputKey is {TargetFps:>0} active&&active==(requested with{TargetFps=active.TargetFps}))
            return active;
        return requested;
    }
    void SetWebcamCrop(RectangleF region)
    {
        webcamCropRegion=region;
        UpdateWebcamCanvas();
        if(webcamFormatsReady&&WebcamDeviceList.SelectedItem is WebcamDevice device&&!PreviewMatches(PreviewKey(device,ResolvedWebcamFormat())))
            StartWebcamPreview();
    }
    bool PreviewMatches(PreviewRequestKey key)=>previewOpeningKey==key||(webcamStream is not null&&previewInputKey==key);
    void ApplyPendingWebcamFormat()
    {
        webcamAutoTimer.Stop();
        if(Tabs.SelectedTab!=webcamPage||webcamLoading||!webcamFormatsReady||WebcamDeviceList.SelectedItem is not WebcamDevice device)return;
        var desired=PreviewKey(device,ResolvedWebcamFormat());
        if(PreviewMatches(desired)||previewFailedKey==desired)return;
        if(webcamCanvas.Interacting||WebcamScale.Capture||WebcamHeightScale.Capture){webcamAutoTimer.Start();return;}
        StartWebcamPreview();
    }
    void PreviewFailed(PreviewRequestKey key,string error)
    {
        bool wasStreaming=previewReceivedFrame;
        bool recheck=wasStreaming&&checkFailureAfterNotice;
        StopWebcamPreview();
        previewFailedKey=key;retryDisconnectedPreview=wasStreaming;
        if(recheck)cameraDeviceRefresh.Start();
        webcamStatus.Text=L.T("webcam.previewFailed")+" "+error;
        webcamCanvas.Status=L.T("webcam.previewFailed");
        // A new selection may already be waiting when this callback arrives.
        UpdateWebcamCanvas();
    }
    async void StartWebcamPreview()
    {
        if(cameraSettingsOpen||RecordingBusy)return;
        if(Tabs.SelectedTab!=webcamPage||!IsHandleCreated||webcamLoading||!webcamFormatsReady||WebcamDeviceList.SelectedItem is not WebcamDevice device){StopWebcamPreview();return;}
        var selectedFormat=ResolvedWebcamFormat();var key=PreviewKey(device,selectedFormat);
        if(PreviewMatches(key)){webcamAutoTimer.Stop();return;}
        StopWebcamPreview(keepFrame:true);previewOpeningKey=key;
        int generation=webcamStreamVersion,frameQueued=0;
        webcamCanvas.Status=webcamCanvas.HasFrame?"":L.T("webcam.loading");webcamCanvas.Invalidate();
        try
        {
            await WaitForWebcamInput(device.Id);
            if(IsDisposed||generation!=webcamStreamVersion||Tabs.SelectedTab!=webcamPage||cameraSettingsOpen||RecordingBusy)return;
            selectedFormat=ResolvedWebcamFormat();key=PreviewKey(device,selectedFormat);previewOpeningKey=key;UpdateWebcamCanvas();
            bool native=key.Native;
            var frameSize=WebcamPreviewStream.OutputSize(selectedFormat,native);
            void NextFrame(byte[] bytes,WebcamPreviewFrame? owned)
            {
                if(IsDisposed||generation!=webcamStreamVersion||Interlocked.Exchange(ref frameQueued,1)!=0)
                {
                    owned?.Dispose();
                    return;
                }
                try{BeginInvoke(new Action(()=>
                {
                    try
                    {
                        if(IsDisposed||generation!=webcamStreamVersion)return;
                        webcamCanvas.DisplayFrame(bytes,frameSize,native,owned);
                        previewReceivedFrame=true;checkFailureAfterNotice=false;
                        owned=null;
                        webcamStatus.Text="";
                    }
                    finally{owned?.Dispose();Interlocked.Exchange(ref frameQueued,0);}
                }));}
                catch(InvalidOperationException){owned?.Dispose();Interlocked.Exchange(ref frameQueued,0);}
            }
            void Failed(string error)
            {
                if(IsDisposed||generation!=webcamStreamVersion)return;
                try{BeginInvoke(new Action(()=>{if(!IsDisposed&&generation==webcamStreamVersion)PreviewFailed(key,error);}));}catch(InvalidOperationException){}
            }
            void Opened(WebcamFormat? actual)
            {
                if(IsDisposed||generation!=webcamStreamVersion)return;
                try
                {
                    BeginInvoke(new Action(()=>
                    {
                        if(IsDisposed||generation!=webcamStreamVersion)return;
                        previewActualFormat=actual;
                        if(WebcamFormatList.SelectedItem is not WebcamFormat)WebcamAutoFormat.Text=actual?.ToString()??L.T("webcam.noFormats");
                    }));
                }
                catch(InvalidOperationException){}
            }
            var available=WebcamFormatList.SelectedItem is WebcamFormat?null:WebcamFormatList.Items.OfType<WebcamFormat>().ToArray();
            webcamStream=WebcamPreviewFactory is {} factory
                ?factory(key.Executable,device,selectedFormat,bytes=>NextFrame(bytes,null),Failed)
                :WebcamPreviewStream.OpenReusable(key.Executable,device,selectedFormat,owned=>NextFrame(owned.Pixels,owned),Failed,native,available,Opened,key.TargetFps);
            webcamStreamDevice=device.Id;
            previewInputKey=key;
        }
        catch(Exception e){if(!IsDisposed&&generation==webcamStreamVersion)PreviewFailed(key,e.Message);}
        finally{if(generation==webcamStreamVersion)previewOpeningKey=null;}
    }
    internal Func<int>? WebcamTargetFps;
    internal Func<Size>? WebcamTargetSize;
    int PreviewTargetFps=>WebcamTargetFps?.Invoke()??settings.Fps;
    Size PreviewTargetSize=>WebcamTargetSize?.Invoke()??settings.Area.Size;
    internal void RefreshWebcamRecordingTarget()
    {
        if(!IsDisposed&&!RecordingBusy&&webcamFormatsReady&&Tabs.SelectedTab==webcamPage)
            UpdateWebcamCanvas();
    }
    void UpdateWebcamCanvas()
    {
        var size=PreviewTargetSize;
        webcamCanvas.ViewportAspect=size.Width>0&&size.Height>0?(double)size.Width/size.Height:16.0/9;
        var reference=ResolvedWebcamFormat();
        webcamScaleValue.Text=WebcamScale.Value+"%";webcamHeightValue.Text=WebcamHeightScale.Value+"%";webcamCanvas.Percent=WebcamScale.Value;webcamCanvas.HeightPercent=WebcamHeightScale.Value;webcamCanvas.KeepAspect=WebcamKeepAspect.Checked;webcamCanvas.CropRegion=webcamCropRegion;webcamCanvas.ReferenceSize=reference is null?Size.Empty:new Size(reference.Width,reference.Height);webcamCanvas.Position=webcamPositions.FirstOrDefault(p=>p.Checked)?.PositionId??"BottomRight";webcamCanvas.ShowCamera=true;webcamCanvas.X=webcamX;webcamCanvas.Y=webcamY;webcamCanvas.Invalidate();RefreshWebcamAutoLabel(reference);
    }
    void ChangeWebcamDimensions(bool height)
    {
        if(webcamDimensionSync)return;webcamDimensionSync=true;try{if(WebcamKeepAspect.Checked){if(height)WebcamScale.Value=WebcamHeightScale.Value;else WebcamHeightScale.Value=WebcamScale.Value;}}finally{webcamDimensionSync=false;}UpdateWebcamCanvas();
    }
    WebcamFormat? ResolvedWebcamFormat()
    {
        if(WebcamFormatList.SelectedItem is WebcamFormat chosen)return chosen;
        var copy=settings.Snapshot();copy.WebcamSize=WebcamScale.Value;copy.WebcamHeightSize=WebcamHeightScale.Value;copy.WebcamKeepAspect=WebcamKeepAspect.Checked;
        copy.Fps=PreviewTargetFps;copy.Area.Size=PreviewTargetSize;
        return WebcamFormatSelection.Resolve(WebcamFormatList.Items.OfType<WebcamFormat>().ToArray(),copy);
    }
    void RefreshWebcamAutoLabel(WebcamFormat? resolved)
    {
        webcamAutoTimer.Stop();
        if(!webcamFormatsReady||WebcamFormatList.SelectedItem is WebcamFormat){WebcamAutoFormat.Text="";return;}
        var desired=WebcamDeviceList.SelectedItem is WebcamDevice device?PreviewKey(device,resolved):(PreviewRequestKey?)null;
        bool matches=desired is {} key&&PreviewMatches(key);
        WebcamAutoFormat.Text=(matches?previewActualFormat??resolved:resolved)?.ToString()??L.T("webcam.noFormats");
        if(!matches&&desired is not null&&desired!=previewFailedKey&&
            (webcamStream is not null||previewOpeningKey is not null||previewFailedKey is not null))
            webcamAutoTimer.Start();
    }
    internal WebcamOptions ReadWebcamOptions()
    {
        if(WebcamPreviewKey.Value.Length>0)_=Native.ParseKey(WebcamPreviewKey.Value);
        if(WebcamSeparate.Checked&&WebcamFolderEnabled.Checked)_=Path.GetFullPath(WebcamFolder.Text,AppContext.BaseDirectory);
        var input=WebcamInput;
        if(!webcamLoading&&MissingWebcamFormat(input))input.Format="";
        return new(input.Device,input.Format,WebcamSeparate.Checked?"Separate":"Overlay",webcamPositions.FirstOrDefault(p=>p.Checked)?.PositionId??"Custom",WebcamScale.Value,WebcamDisplay.Checked,WebcamPreviewKey.Value,WebcamFolderEnabled.Checked,WebcamFolder.Text,WebcamBlur.Value,WebcamMosaic.Value,webcamX,webcamY,webcamBlurRegion,webcamMosaicRegion,WebcamHeightScale.Value==WebcamScale.Value?null:WebcamHeightScale.Value,WebcamKeepAspect.Checked,webcamCropRegion==new RectangleF(0,0,1,1)?null:webcamCropRegion);
    }
    internal Func<string,uint,uint,bool>? HandlesPassingPreviewShortcut;
    protected override bool ProcessCmdKey(ref Message message,Keys keyData)
    {
        if(HandleSettingsSearchKey(keyData))return true;
        var tab=Tabs.SelectedTab;
        var shortcut=tab==mousePage?MousePreviewKey:tab==webcamPage||tab==textPage?WebcamPreviewKey:null;
        if(!webcamCapturing&&shortcut is {Value.Length:>0})
        {
            try
            {
                var key=Native.ParseKey(shortcut.Value);
                uint modifiers=((keyData&Keys.Control)!=0?2u:0)|((keyData&Keys.Alt)!=0?1u:0)|((keyData&Keys.Shift)!=0?4u:0);
                if((key.Mod&7)==modifiers&&key.Key==(uint)(keyData&Keys.KeyCode))
                {
                    // Win32 sets bit 30 when the key was already down.
                    if(message.Msg is 0x100 or 0x104 && (message.LParam.ToInt64()&(1L<<30))!=0)return true;
                    var field=tab==mousePage?"MousePreviewKey":"WebcamPreviewKey";
                    // The observer dispatches the registered action separately from this key message.
                    if(HandlesPassingPreviewShortcut?.Invoke(field,key.Key,modifiers)==true)return true;
                    bool shared=MainForm.ShareOverlayPreviewShortcut(WebcamPreviewKey.Value,MousePreviewKey.Value);
                    if(shared||tab==mousePage)MouseDisplay.Checked=!MouseDisplay.Checked;
                    if(shared||tab!=mousePage)
                    {
                        bool visible=tab==textPage?!TextShowPreview.Checked:!WebcamDisplay.Checked;
                        WebcamDisplay.Checked=TextShowPreview.Checked=visible;
                    }
                    return true;
                }
            }
            catch(ArgumentException){}
        }
        return base.ProcessCmdKey(ref message,keyData);
    }
}
