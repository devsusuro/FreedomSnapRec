namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly CheckBox WebcamFolderEnabled=new(){AutoSize=true};
    internal readonly TextBox WebcamFolder=new(){Width=190};
    internal readonly TrackBar WebcamBlur=new(){Minimum=0,Maximum=30,AutoSize=false,Height=30,Width=250,TickStyle=TickStyle.None};
    internal readonly TrackBar WebcamMosaic=new(){Minimum=0,Maximum=60,AutoSize=false,Height=30,Width=250,TickStyle=TickStyle.None};
    readonly Button webcamFolderChange=new(){AutoSize=true},webcamFolderOpen=new(){AutoSize=true};
    float webcamX,webcamY;int webcamBeforeFull=30,webcamBeforeFullHeight=30;bool webcamPositionSync;
    RectangleF webcamBlurRegion,webcamMosaicRegion;
    void InitializeWebcamExtras(FlowLayoutPanel panel)
    {
        webcamX=settings.WebcamX;webcamY=settings.WebcamY;webcamBeforeFull=settings.WebcamSize!=100?settings.WebcamSize:30;webcamBeforeFullHeight=settings.WebcamHeightSize!=100?settings.WebcamHeightSize:30;
        webcamBlurRegion=settings.WebcamBlurRegion;webcamMosaicRegion=settings.WebcamMosaicRegion;
        webcamCanvas.PositionChanged+=(x,y)=>{webcamX=x;webcamY=y;webcamPositionSync=true;try{foreach(var p in webcamPositions)p.Checked=false;}finally{webcamPositionSync=false;}};
        webcamCanvas.DimensionsChanged+=(percent,height,x,y)=>{webcamX=x;webcamY=y;webcamPositionSync=true;try{foreach(var p in webcamPositions)p.Checked=false;}finally{webcamPositionSync=false;}webcamDimensionSync=true;try{WebcamScale.Value=percent;WebcamHeightScale.Value=height;}finally{webcamDimensionSync=false;}UpdateWebcamCanvas();};
        var folders=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(580,0),WrapContents=true};
        WebcamFolderEnabled.Text=L.T("webcam.separateFolder");WebcamFolderEnabled.Checked=settings.WebcamSeparateFolder;
        WebcamFolder.Text=settings.WebcamOutputFolder.Length>0?settings.WebcamOutputFolder:settings.OutputFolder;
        webcamFolderChange.Text=L.T("ui.054");webcamFolderOpen.Text=L.T("webcam.openFolder");
        folders.Controls.AddRange([WebcamFolderEnabled,WebcamFolder,webcamFolderChange,webcamFolderOpen]);help.Add(folders,"webcam_storage",L.T("webcam.separateFolder"),L.T("webcam.folderSummary"));
        panel.Controls.Add(folders);panel.Controls.SetChildIndex(folders,2);
        WebcamFolderEnabled.CheckedChanged+=(s,e)=>RefreshWebcamFolder();WebcamSeparate.CheckedChanged+=(s,e)=>RefreshWebcamFolder();
        webcamFolderChange.Click+=(s,e)=>
        {
            using var picker=new FolderBrowserDialog{SelectedPath=WebcamFolder.Text,UseDescriptionForTitle=true,Description=L.T("webcam.separateFolder")};if(picker.ShowDialog(this)==DialogResult.OK)WebcamFolder.Text=picker.SelectedPath;
        };
        webcamFolderOpen.Click+=(s,e)=>
        {
            try{string folder=Path.GetFullPath(WebcamFolder.Text,AppContext.BaseDirectory);Directory.CreateDirectory(folder);System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder){UseShellExecute=true});}catch(Exception error){HelpService.ShowText(this,L.T("ui.105"),error.Message);}
        };
        RefreshWebcamFolder();
        var effects=new Panel{Name="webcamEffects",Width=550,Height=110,Margin=new Padding(3,0,3,0)};panel.Controls.Add(effects);
        int right=0;
        void EffectRow(string name,TrackBar slider,int value,bool blur)
        {
            int y=blur?0:53;
            var label=new Label{Text=name,Width=126,Height=48,Location=new Point(3,y),TextAlign=ContentAlignment.MiddleLeft};var number=new Label{Width=35,Height=48,Location=new Point(295,y),TextAlign=ContentAlignment.MiddleLeft};
            var choose=new Button{Name=blur?"blurEffectArea":"mosaicEffectArea",Text=L.T("webcam.chooseEffectAreaButton"),AutoSize=false,Width=Math.Max(64,TextRenderer.MeasureText(L.T("webcam.chooseEffectAreaButton"),Font).Width+16),Height=48,Location=new Point(333,y)};
            slider.Name=blur?"webcamBlurSlider":"webcamMosaicSlider";slider.Width=160;slider.Location=new Point(129,y+9);slider.Value=value;effects.Controls.AddRange([label,slider,number,choose]);right=Math.Max(right,choose.Right);
            void Refresh(){number.Text=slider.Value.ToString();webcamCanvas.Effects=new(WebcamBlur.Value,WebcamMosaic.Value,webcamBlurRegion,webcamMosaicRegion);webcamCanvas.RefreshEffects();}
            slider.ValueChanged+=(s,e)=>Refresh();
            choose.Click+=(s,e)=>
            {
                using var image=webcamCanvas.Snapshot();if(image is null){HelpService.ShowText(this,name,L.T("webcam.waitFrame"));return;}
                using var dialog=new WebcamEffectRegionForm(image,blur?webcamBlurRegion:webcamMosaicRegion,webcamCropRegion,(int)AreaArrowInitialDelay.Value,(int)AreaArrowRepeatDelay.Value);if(dialog.ShowDialog(this)==DialogResult.OK){if(blur)webcamBlurRegion=dialog.RegionSelection;else webcamMosaicRegion=dialog.RegionSelection;Refresh();}
            };
            Refresh();
        }
        EffectRow(L.T("webcam.blur"),WebcamBlur,settings.WebcamBlur,true);EffectRow(L.T("webcam.mosaic"),WebcamMosaic,settings.WebcamMosaic,false);
        var resetEffects=new Button{Name="webcamResetCropEffects",Text=L.T("webcam.resetCropEffects"),Height=101,Width=93,Location=new Point(right+43,0)};
        resetEffects.Click+=(_,_)=>{webcamBlurRegion=webcamMosaicRegion=new(0,0,1,1);WebcamBlur.Value=0;WebcamMosaic.Value=0;SetWebcamCrop(new(0,0,1,1));webcamCanvas.RefreshEffects();};
        effects.Controls.Add(resetEffects);
        effects.Width=Math.Max(effects.Width,resetEffects.Right+3);
        panel.Controls.Add(new Panel{Name="webcamBottomSpacer",Width=1,Height=8,Margin=Padding.Empty});

    }
    void RefreshWebcamFolder()
    {
        WebcamFolderEnabled.Enabled=WebcamSeparate.Checked;bool enabled=WebcamSeparate.Checked&&WebcamFolderEnabled.Checked;
        WebcamFolder.Enabled=enabled;webcamFolderChange.Enabled=enabled;webcamFolderOpen.Enabled=enabled;
    }
    void QuickWebcamPosition(WebcamPositionButton button,string id)
    {
        if(!button.Checked||webcamPositionSync)return;
        webcamDimensionSync=true;
        try
        {
            if(id=="Full"){if(WebcamScale.Value!=100||WebcamHeightScale.Value!=100){webcamBeforeFull=WebcamScale.Value;webcamBeforeFullHeight=WebcamHeightScale.Value;}WebcamScale.Value=WebcamHeightScale.Value=100;webcamX=webcamY=.5f;}
            else{if(WebcamScale.Value==100&&WebcamHeightScale.Value==100){WebcamScale.Value=webcamBeforeFull;WebcamHeightScale.Value=webcamBeforeFullHeight;}webcamX=id.EndsWith("Right")?1:0;webcamY=id.StartsWith("Bottom")?1:0;}
        }
        finally{webcamDimensionSync=false;}
        UpdateWebcamCanvas();
    }
}
internal sealed class WebcamEffectRegionForm:Form
{
    readonly System.Windows.Forms.Timer arrowTimer=new();
    readonly int initialDelay,repeatDelay;
    Keys arrow;long arrowStarted,arrowSteps;
    internal Func<long> ArrowClock=()=>Environment.TickCount64;
    protected override bool ProcessCmdKey(ref Message message,Keys keyData)
    {
        if(keyData==Keys.Enter){AcceptButton?.PerformClick();return true;}
        var key=keyData&Keys.KeyCode;
        if(key is Keys.Left or Keys.Right or Keys.Up or Keys.Down&&(keyData&~(Keys.KeyCode|Keys.Shift))==0)
        {
            if(arrow!=key)
            {
                arrow=key;arrowStarted=ArrowClock();arrowSteps=0;
                MoveByKey(key,keyData.HasFlag(Keys.Shift),1);
                arrowTimer.Interval=initialDelay;arrowTimer.Start();
            }
            return true;
        }
        return base.ProcessCmdKey(ref message,keyData);
    }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        if(e.KeyCode==arrow){StopArrows();e.Handled=true;}
        base.OnKeyUp(e);
    }
    void StopArrows(){arrowTimer.Stop();arrow=Keys.None;}
    internal void RepeatArrow()
    {
        if(arrow==Keys.None)return;
        long due=FrozenSelectionForm.RepeatsDue(ArrowClock()-arrowStarted,initialDelay,repeatDelay);
        if(due>arrowSteps)
        {
            MoveByKey(arrow,ModifierKeys.HasFlag(Keys.Shift),(int)Math.Min(int.MaxValue,due-arrowSteps));
            arrowSteps=due;
            arrowTimer.Interval=repeatDelay;
        }
    }
    internal void MoveByKey(Keys key,bool resize,int steps)
    {
        int left=Math.Clamp((int)Math.Round(selected.Left*image.Width),0,image.Width-1);
        int top=Math.Clamp((int)Math.Round(selected.Top*image.Height),0,image.Height-1);
        int right=Math.Clamp((int)Math.Round(selected.Right*image.Width),left+1,image.Width);
        int bottom=Math.Clamp((int)Math.Round(selected.Bottom*image.Height),top+1,image.Height);
        var rect=Rectangle.FromLTRB(left,top,right,bottom);
        int dx=key==Keys.Left?-steps:key==Keys.Right?steps:0;
        int dy=key==Keys.Up?-steps:key==Keys.Down?steps:0;
        if(resize)
        {
            rect.Width=(int)Math.Clamp((long)rect.Width+dx,1,image.Width-rect.Left);
            rect.Height=(int)Math.Clamp((long)rect.Height+dy,1,image.Height-rect.Top);
        }
        else
        {
            rect.X=(int)Math.Clamp((long)rect.X+dx,0,image.Width-rect.Width);
            rect.Y=(int)Math.Clamp((long)rect.Y+dy,0,image.Height-rect.Height);
        }
        selected=new((float)rect.X/image.Width,(float)rect.Y/image.Height,(float)rect.Width/image.Width,(float)rect.Height/image.Height);
        preview.Invalidate();
    }
    readonly PictureBox preview=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(40,40,40)};
    readonly System.Windows.Forms.Timer cropGuideTimer=new(){Interval=500};readonly RectangleF? cropGuide;bool guideBlue=true;
    internal Color CropGuideColor=>guideBlue?Color.DeepSkyBlue:Color.Yellow;
    readonly Image image;Point start;Rectangle initial;RectEdges edges;bool selecting,moving,outsideClick;RectangleF selected,beforeSelection;
    internal RectangleF RegionSelection=>selected;
    internal WebcamEffectRegionForm(Image frame,RectangleF initialRegion,RectangleF? cropGuide=null,int initialDelay=200,int repeatDelay=10)
    {
        this.initialDelay=initialDelay;this.repeatDelay=repeatDelay;
        arrowTimer.Tick+=(_,_)=>RepeatArrow();Deactivate+=(_,_)=>StopArrows();
        this.cropGuide=cropGuide;cropGuideTimer.Tick+=(_,_)=>{guideBlue=!guideBlue;preview.Invalidate();};Shown+=(_,_)=>{if(cropGuide is not null)cropGuideTimer.Start();};FormClosed+=(_,_)=>cropGuideTimer.Stop();
        image=(Image)frame.Clone();selected=initialRegion;Text=L.T("webcam.chooseEffectArea");Size=new Size(800,625);MinimumSize=new Size(480,365);StartPosition=FormStartPosition.CenterParent;Font=new Font("맑은 고딕",10);KeyPreview=true;
        preview.Image=image;Controls.Add(preview);
        if(cropGuide is not null)Controls.Add(new Label{Name="cropGuideHint",Text=L.T("webcam.cropGuideHint"),Dock=DockStyle.Top,Height=48,BackColor=Color.Black,ForeColor=Color.Yellow,TextAlign=ContentAlignment.MiddleCenter});var buttons=new Panel{Dock=DockStyle.Bottom,Height=87};
        var keyboardHint=new Label{Name="keyboardRegionHint",Text=L.T("webcam.regionKeys"),AutoSize=true,Location=new Point(8,4)};
        buttons.Controls.Add(keyboardHint);
        var all=new Button{Name="selectAll",Text=L.T("webcam.selectAll"),Width=112,Height=36};
        var hint=new Label{Name="selectAllHint",Text=L.T("webcam.selectAllHint"),TextAlign=ContentAlignment.MiddleLeft};
        var cancel=new Button{Name="cancelRegion",Text=L.T("settings.cancel"),Width=112,Height=36,DialogResult=DialogResult.Cancel};var ok=new Button{Name="applyRegion",Text=L.T("webcam.applyEnter"),Width=Math.Max(112,TextRenderer.MeasureText(L.T("webcam.applyEnter"),Font).Width+24),Height=36,DialogResult=DialogResult.OK};buttons.Controls.AddRange([all,hint,cancel,ok]);
        all.Click+=(s,e)=>SelectAll();
        void Arrange()
        {
            all.Location=new Point(8,38);cancel.Location=new Point(buttons.ClientSize.Width-8-cancel.Width,38);
            int gap=Math.Min(cancel.Width,Math.Max(16,cancel.Left-ok.Width-all.Right-16));ok.Location=new Point(cancel.Left-gap-ok.Width,38);
            int width=Math.Max(0,ok.Left-all.Right-16);hint.Bounds=new Rectangle(all.Right+8,29,width,54);
            hint.Visible=width>=120&&TextRenderer.MeasureText(hint.Text,Font,new Size(width,0),TextFormatFlags.WordBreak).Height<=hint.Height;
        }
        buttons.SizeChanged+=(s,e)=>Arrange();Arrange();Controls.Add(buttons);AcceptButton=ok;CancelButton=cancel;
        preview.MouseDown+=(s,e)=>
        {
            if(e.Button==MouseButtons.Right){DialogResult=DialogResult.Cancel;Close();return;}if(e.Button!=MouseButtons.Left)return;
            var bounds=ImageBounds;if(e.Clicks==2&&bounds.Contains(e.Location)&&(outsideClick||!SelectionPixels.Contains(e.Location))){SelectAll();return;}outsideClick=!SelectionPixels.Contains(e.Location);beforeSelection=selected;initial=SelectionPixels;edges=RectangleHandles.Hit(initial,e.Location);if(edges==RectEdges.None&&!bounds.Contains(e.Location))return;
            start=e.Location;moving=edges==RectEdges.None&&initial.Contains(start)&&!(selected.Width>.999f&&selected.Height>.999f);selecting=true;preview.Capture=true;
        };
        preview.MouseMove+=(s,e)=>
        {
            var hit=RectangleHandles.Hit(SelectionPixels,e.Location);preview.Cursor=hit!=RectEdges.None?RectangleHandles.CursorFor(hit):SelectionPixels.Contains(e.Location)&&selected.Width<.999f?Cursors.SizeAll:Cursors.Cross;
            if(selecting)UpdateRegion(e.Location);
        };
        preview.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Left&&selecting){UpdateRegion(e.Location);selecting=false;preview.Capture=false;}};
        preview.MouseCaptureChanged+=(s,e)=>{if(!preview.Capture)selecting=false;};
        preview.Paint+=(s,e)=>
        {
            var r=SelectionPixels;using var pen=new Pen(Color.Yellow,2){DashStyle=System.Drawing.Drawing2D.DashStyle.Dash};e.Graphics.DrawRectangle(pen,r);
            foreach(var p in new[]{new Point(r.Left,r.Top),new Point(r.Right,r.Top),new Point(r.Left,r.Bottom),new Point(r.Right,r.Bottom),new Point(r.Left+r.Width/2,r.Top),new Point(r.Left+r.Width/2,r.Bottom),new Point(r.Left,r.Top+r.Height/2),new Point(r.Right,r.Top+r.Height/2)}){e.Graphics.FillRectangle(Brushes.White,p.X-3,p.Y-3,6,6);e.Graphics.DrawRectangle(Pens.Black,p.X-3,p.Y-3,6,6);}
            if(this.cropGuide is {} guide){var area=ImageBounds;var box=new Rectangle(area.X+(int)(guide.X*area.Width),area.Y+(int)(guide.Y*area.Height),Math.Max(1,(int)(guide.Width*area.Width)-1),Math.Max(1,(int)(guide.Height*area.Height)-1));using var guidePen=new Pen(CropGuideColor,2){DashStyle=System.Drawing.Drawing2D.DashStyle.Dash};e.Graphics.DrawRectangle(guidePen,box);}
        };
    }
    void SelectAll(){outsideClick=false;selecting=false;moving=false;edges=RectEdges.None;preview.Capture=false;selected=new RectangleF(0,0,1,1);preview.Invalidate();}
    Rectangle ImageBounds
    {
        get{double ratio=Math.Min((double)preview.ClientSize.Width/image.Width,(double)preview.ClientSize.Height/image.Height);int w=Math.Max(1,(int)(image.Width*ratio)),h=Math.Max(1,(int)(image.Height*ratio));return new((preview.ClientSize.Width-w)/2,(preview.ClientSize.Height-h)/2,w,h);}
    }
    Rectangle SelectionPixels
    {
        get{var r=ImageBounds;int l=Math.Clamp((int)Math.Round(r.Left+selected.X*r.Width),r.Left,r.Right-1),t=Math.Clamp((int)Math.Round(r.Top+selected.Y*r.Height),r.Top,r.Bottom-1);int right=Math.Clamp((int)Math.Round(r.Left+selected.Right*r.Width),l+1,r.Right),bottom=Math.Clamp((int)Math.Round(r.Top+selected.Bottom*r.Height),t+1,r.Bottom);return Rectangle.FromLTRB(l,t,right,bottom);}
    }
    void UpdateRegion(Point pointer)
    {
        if(pointer==start){selected=beforeSelection;preview.Invalidate();return;}
        var bounds=ImageBounds;var p=new Point(Math.Clamp(pointer.X,bounds.Left,bounds.Right),Math.Clamp(pointer.Y,bounds.Top,bounds.Bottom));Rectangle r;
        if(edges!=RectEdges.None)r=RectangleHandles.FreeResize(initial,bounds,new Point(p.X-start.X,p.Y-start.Y),edges);
        else if(moving)r=new Rectangle(Math.Clamp(initial.Left+p.X-start.X,bounds.Left,bounds.Right-initial.Width),Math.Clamp(initial.Top+p.Y-start.Y,bounds.Top,bounds.Bottom-initial.Height),initial.Width,initial.Height);
        else{if(Math.Abs(p.X-start.X)<2||Math.Abs(p.Y-start.Y)<2)return;r=Rectangle.FromLTRB(Math.Min(start.X,p.X),Math.Min(start.Y,p.Y),Math.Max(start.X,p.X),Math.Max(start.Y,p.Y));}
        selected=new RectangleF((float)(r.Left-bounds.Left)/bounds.Width,(float)(r.Top-bounds.Top)/bounds.Height,(float)r.Width/bounds.Width,(float)r.Height/bounds.Height);preview.Invalidate();
    }
    protected override void Dispose(bool disposing){if(disposing){arrowTimer.Dispose();cropGuideTimer.Dispose();image.Dispose();}base.Dispose(disposing);}
}
