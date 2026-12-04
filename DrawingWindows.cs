using System.Drawing.Drawing2D;
namespace FreedomSnapRec;

internal sealed record DrawingNumbers(int Next=1,int Size=36,int Fill=-256,int Text=-16777216,int Border=0,bool Transparent=false,int BackgroundTransparency=50,int TextTransparency=0,bool ShowBorder=true,int BorderColor=-16777216);
internal sealed class DrawingController:IDisposable
{
    readonly int uiThread=Environment.CurrentManagedThreadId;bool handlingDocumentChange;
    readonly MainForm owner;readonly AreaForm area;internal readonly DrawingDocument Document;internal readonly DrawingToolbar Toolbar;
    internal readonly DrawingInputWindow Input;readonly List<DrawingInkWindow> ink=[];
    readonly DrawingUiExclusions uiExclusions=new();DrawingMouseGate? mouseGate;Rectangle lastCapture;int pointerEpoch;
    readonly Dictionary<DrawingTool,DrawingStyle> styles=new();bool allowInput=true,surfaceShown,areaRaisedWithTools;int inputSuspensions;internal bool InputSuspended=>inputSuspensions>0;
    internal DrawingNumbers Numbers=new();internal DrawingTool Tool=DrawingTool.Pointer;long version=-1;Size size;bool disposed;
    internal DrawingStyle StyleFor(DrawingTool tool)=>styles.GetValueOrDefault(tool,DefaultStyle(tool));
    internal DrawingStyle Style{get=>StyleFor(Tool);set{styles[Tool]=value;Input.RefreshDrawingCursor();Toolbar.RefreshButtons();}}
    internal DrawingController(MainForm owner,DrawingDocument document,AreaForm area)
    {
        this.owner=owner;this.area=area;Document=document;styles[DrawingTool.Brush]=new(Color.Yellow.ToArgb(),18,60);styles[DrawingTool.Number]=new(Color.Black.ToArgb());styles[DrawingTool.Text]=new(Color.Black.ToArgb());
        Toolbar=new(this);Input=new(this);Toolbar.Owner=owner;Input.Owner=owner;Document.Changed+=DocumentChanged;
    }
    void DocumentChanged()
    {
        if(disposed)return;
        if(Environment.CurrentManagedThreadId!=uiThread){if(owner.IsHandleCreated&&!owner.IsDisposed)owner.BeginInvoke(new Action(DocumentChanged));return;}
        var snapshot=Document.Snapshot;if(snapshot.Enabled&&snapshot.Items.Length>0||handlingDocumentChange)return;
        handlingDocumentChange=true;try
        {
            // Clearing is a synchronous display operation, not a future timer tick.
            // Invalidate queued pointer packets before they can recreate a preview.
            pointerEpoch++;Input.CancelStroke();
            if(Document.Snapshot.Items.Length==0){foreach(var window in ink)window.Dispose();ink.Clear();}
            else foreach(var window in ink)window.Hide();
            version=-1;ConfigurePointer();InputStateChanged?.Invoke();
        }
        finally{handlingDocumentChange=false;}
    }
    internal static DrawingStyle DefaultStyle(DrawingTool tool)=>tool==DrawingTool.Eraser?new(Color.Black.ToArgb(),20):tool==DrawingTool.Brush?new(Color.Yellow.ToArgb(),18,60):new((tool is DrawingTool.Number or DrawingTool.Text?Color.Black:Color.Red).ToArgb());
    internal void ResetCurrent(){var defaults=DefaultStyle(Tool);Style=Style with{Width=defaults.Width,Transparency=defaults.Transparency,TextBackground=defaults.TextBackground,BackgroundTransparency=defaults.BackgroundTransparency,OutlineWidth=defaults.OutlineWidth,OutlineColor=defaults.OutlineColor,ShadowOffset=defaults.ShadowOffset,ShadowColor=defaults.ShadowColor,ShadowTransparency=defaults.ShadowTransparency};if(Tool==DrawingTool.Number)Numbers=Numbers with{Border=0,TextTransparency=0,BackgroundTransparency=50};Toolbar.RefreshButtons();}
    internal void ResetAll(){styles.Clear();Numbers=new();Input.RefreshDrawingCursor();Toolbar.RefreshButtons();}
    internal Action? InputStateChanged;
    internal bool CanClear=>surfaceShown&&allowInput&&Document.Snapshot.Enabled&&!InputSuspended&&TextEditor is null;
    internal bool CanEscape=>surfaceShown&&allowInput&&Document.Snapshot.Enabled&&!InputSuspended&&Tool!=DrawingTool.Pointer;
    internal bool Owns(Form? form)=>form==Input||form==Toolbar;
    internal IDisposable SuspendInput()
    {
        pointerEpoch++;inputSuspensions++;ConfigurePointer();Input.CancelStroke();Input.Hide();InputStateChanged?.Invoke();return new InputLease(this);
    }
    sealed class InputLease(DrawingController owner):IDisposable
    {
        DrawingController? current=owner;
        public void Dispose(){var c=current;current=null;if(c is null)return;c.inputSuspensions--;c.ConfigurePointer();c.InputStateChanged?.Invoke();if(!c.disposed&&!c.owner.IsDisposed&&c.owner.IsHandleCreated)c.owner.BeginInvoke(new Action(()=>{if(!c.disposed)c.Select(c.Tool);}));}
    }
    internal DrawingInlineText? TextEditor;
    internal void EditText(Point location,Rectangle capture,string initial="",int replace=-1,DrawingStyle? originalStyle=null)
    {
        TextEditor?.Finish();var guard=SuspendInput();var style=originalStyle??Style;
        var editor=new DrawingInlineText(location,capture,initial,style);TextEditor=editor;editor.TextStyleChanged+=value=>{if(Tool==DrawingTool.Text)Style=value;};
        editor.FormClosed+=(_,_)=>{try{if(!editor.Cancelled&&!string.IsNullOrWhiteSpace(editor.Value))Document.Commit(new(DrawingTool.Text,[new((location.X-capture.X)/(float)capture.Width,(location.Y-capture.Y)/(float)capture.Height)],editor.CurrentStyle,editor.Value),replace);}finally{TextEditor=null;guard.Dispose();}};
        try{editor.EnsureExcluded();editor.Show(Toolbar);editor.Activate();editor.FocusText();}
        catch{TextEditor=null;editor.Dispose();guard.Dispose();throw;}
    }
    internal void Select(DrawingTool tool){if(disposed||Input.IsDisposed||Toolbar.IsDisposed||Toolbar.Disposing||owner.Disposing||owner.IsDisposed)return;pointerEpoch++;Input.CancelStroke();Tool=tool;Input.RefreshDrawingCursor();Toolbar.RefreshButtons();bool show=surfaceShown&&allowInput&&!InputSuspended&&Document.Snapshot.Enabled&&tool!=DrawingTool.Pointer;if(show)Input.EnsureExcluded();Input.Visible=show;ConfigurePointer();InputStateChanged?.Invoke();}
    internal bool HandleHistoryKey(Keys key)
    {
        if(CanClear&&owner.DrawingClearShortcut.Length>0)
        {
            var shortcut=Native.ParseKey(owner.DrawingClearShortcut);uint modifiers=((key&Keys.Control)!=0?2u:0)|((key&Keys.Alt)!=0?1u:0)|((key&Keys.Shift)!=0?4u:0);
            if((shortcut.Mod&7)==modifiers&&shortcut.Key==(uint)(key&Keys.KeyCode)){Input.CancelStroke();if(Document.Snapshot.Items.Length>0)Document.Clear();Toolbar.RefreshButtons();return true;}
        }
        if(key!=(Keys.Control|Keys.Z)&&key!=(Keys.Control|Keys.Shift|Keys.Z)||!Document.Snapshot.Enabled||InputSuspended)return false;
        Input.CancelStroke();if(key==(Keys.Control|Keys.Z))Document.Undo();else Document.Redo();Toolbar.RefreshButtons();return true;
    }
    internal string ClearShortcut=>owner.DrawingClearShortcut;
    internal void NumberSettings(){using var dialog=new DrawingNumberForm(Numbers);if(dialog.ShowDialog(Toolbar)==DialogResult.OK)Numbers=dialog.Value;}
    internal string? TextInput(string initial="")
    {
        using var dialog=new DrawingTextForm(initial,Style);if(dialog.ShowDialog(Toolbar)!=DialogResult.OK)return null;Style=dialog.Style;return dialog.Value;
    }
    internal void Update(Rectangle capture,bool show,bool interactive=true)
    {
        if(disposed)return;if(lastCapture!=capture){pointerEpoch++;Input.CancelStroke();lastCapture=capture;}var snapshot=Document.Snapshot;show&=snapshot.Enabled;surfaceShown=show;
        if(!show){areaRaisedWithTools=false;Toolbar.CloseOptions();uiExclusions.Dispose();ConfigurePointer();Input.CancelStroke();Input.Hide();Toolbar.Hide();foreach(var w in ink)w.Hide();version=-1;return;}
        var work=Screen.FromRectangle(capture).WorkingArea;int toolbarWidth=work.Height-8<Toolbar.DesiredHeight?Toolbar.DesiredWidth+SystemInformation.VerticalScrollBarWidth:Toolbar.DesiredWidth;Toolbar.Bounds=ToolbarBounds(capture,work,toolbarWidth,Toolbar.DesiredHeight);
        Input.Bounds=capture;Input.Exclude(uiExclusions.Read(owner,Input,Toolbar));
        bool canDraw=interactive&&!InputSuspended;
        bool changed=version!=snapshot.Version||size!=capture.Size;
        if(changed)
        {
            int count=snapshot.Items.Length;while(ink.Count<count)ink.Add(new());
            for(int i=0;i<ink.Count;i++){if(i<count)ink[i].Present(snapshot.Items[i],capture,i==snapshot.PreviewIndex);else ink[i].Hide();}
            version=snapshot.Version;size=capture.Size;
        }
        else for(int i=0;i<snapshot.Items.Length;i++)ink[i].MoveTo(capture);
        if(!Toolbar.Visible){Toolbar.EnsureExcluded();Toolbar.Show();}bool inputModeChanged=allowInput!=interactive;allowInput=interactive;if(inputModeChanged)Toolbar.Enabled=interactive;
        if(canDraw&&Tool!=DrawingTool.Pointer){if(!Input.Visible){Input.EnsureExcluded();Input.Show();}}else{Input.CancelStroke();Input.Hide();}
        ConfigurePointer();ArrangeDrawingWindows();
    }
    internal void RaiseAreaWithToolbar()
    {
        if(!surfaceShown||!area.Visible)return;
        areaRaisedWithTools=true;
        Input.Exclude(uiExclusions.Read(owner,Input,Toolbar));
        ArrangeDrawingWindows();
    }
    void ArrangeDrawingWindows()
    {
        var areaHandle=areaRaisedWithTools&&area.Visible?area.Handle:IntPtr.Zero;
        uiExclusions.Arrange(Toolbar,Input,ink.SelectMany(w=>w.VisibleHandles),Toolbar.HintHandle,areaHandle);
    }
    internal void IncludeInkInScreenshot(Rectangle bounds,byte[] pixels)
    {
        if(!surfaceShown||!Document.Snapshot.Enabled)return;
        foreach(var layer in ink)layer.IncludeInScreenshot(bounds,pixels);
    }
    internal bool PacketCurrent(DrawingMouseGate.Packet packet)=>!disposed&&packet.Epoch==pointerEpoch&&surfaceShown&&allowInput&&!InputSuspended&&Document.Snapshot.Enabled&&Tool!=DrawingTool.Pointer;
    void ConfigurePointer()
    {
        bool enabled=!disposed&&surfaceShown&&allowInput&&!InputSuspended&&Document.Snapshot.Enabled&&Tool!=DrawingTool.Pointer;
        if(enabled&&mouseGate is null){Input.EnsureExcluded();Input.PreparePointerSink();mouseGate=new(Input.PostPointer);}
        if(mouseGate is not null)mouseGate.Configure(new(enabled,lastCapture,Input.Exclusions,[owner.Handle,Input.Handle,..Application.OpenForms.OfType<AreaForm>().Select(f=>f.Handle)],pointerEpoch));
    }
    internal static Rectangle ToolbarBounds(Rectangle capture,Rectangle work,int width,int height)
    {
        height=Math.Min(height,Math.Max(80,work.Height-8));int x=capture.Right+4;
        if(x+width>work.Right)x=capture.Right-width-4;
        x=Math.Clamp(x,work.Left,Math.Max(work.Left,work.Right-width));int y=Math.Clamp(capture.Top-(capture.Right+4+width<=work.Right?34:0),work.Top,Math.Max(work.Top,work.Bottom-height));return new(x,y,width,height);
    }
    public void Dispose(){if(disposed)return;disposed=true;Document.Changed-=DocumentChanged;mouseGate?.Dispose();uiExclusions.Dispose();TextEditor?.Finish();Input.Dispose();Toolbar.Dispose();foreach(var w in ink)w.Dispose();}
}

// Drawing uses a color-keyed rectangular surface while the stroke grows. The
// native region no longer changes on every pointer pixel; no black fill is ever
// exposed between the previous and next region. Number components have separate
// native alpha so the circle background cannot dim its text/border.
internal sealed class DrawingInkWindow:IDisposable
{
    DrawingItem? item;Size canvas;Point offset;bool valid,wasPreview;
    readonly PassiveOverlaySurface surface=new(){PreserveOrder=true},background=new(){PreserveOrder=true},border=new(){PreserveOrder=true},outlineLayer=new(){PreserveOrder=true};
    internal IntPtr Handle=>surface.Handle;internal bool Visible=>surface.Visible||background.Visible||border.Visible||outlineLayer.Visible;
    internal PassiveOverlaySurface Surface=>surface;
    internal IEnumerable<IntPtr> VisibleHandles=>new[]{background,border,outlineLayer,surface}.Where(s=>s.Visible).Select(s=>s.Handle);
    internal void Present(DrawingItem value,Rectangle capture,bool preview=false)
    {
        if(!ReferenceEquals(item,value)||canvas!=capture.Size||preview!=wasPreview)
        {
            item=value;canvas=capture.Size;wasPreview=preview;using var shape=DrawingGraphics.Shape(value,canvas);using var dummy=Graphics.FromHwnd(IntPtr.Zero);var rectangle=Rectangle.Ceiling(shape.GetBounds(dummy));rectangle=Rectangle.Intersect(Rectangle.Inflate(rectangle,3,3),new Rectangle(Point.Empty,canvas));
            if(rectangle.Width<1||rectangle.Height<1){valid=false;Hide();return;}
            if(preview)rectangle=new Rectangle(Point.Empty,canvas);
            else{int left=rectangle.Left/64*64,top=rectangle.Top/64*64;rectangle=Rectangle.FromLTRB(left,top,Math.Min(canvas.Width,((rectangle.Right+63)/64)*64),Math.Min(canvas.Height,((rectangle.Bottom+63)/64)*64));}
            offset=rectangle.Location;Color key=Color.FromArgb(1,2,3);var colors=new[]{value.Style.Color,value.NumberFill,value.NumberText,value.NumberBorderColor,value.Style.TextBackground,value.Style.OutlineColor,value.Style.ShadowColor};while(colors.Contains(key.ToArgb()))key=Color.FromArgb((key.R+1)%256,2,3);
            void Layer(PassiveOverlaySurface target,Region region,int transparency,Action<Graphics> paint)
            {
                if(transparency>=100){target.Hide();region.Dispose();return;}
                var image=target.Image is Bitmap cached&&cached.Size==rectangle.Size?cached:new Bitmap(rectangle.Width,rectangle.Height);image.SetResolution(96,96);
                using(var g=Graphics.FromImage(image)){g.Clear(key);g.SmoothingMode=SmoothingMode.None;g.TranslateTransform(-offset.X,-offset.Y);if(value.Cuts is not null)foreach(var cut in value.Cuts){using var mask=DrawingEffects.CutRegion(cut,canvas);g.ExcludeClip(mask);}paint(g);}
                DrawingEffects.ApplyCuts(region,value,canvas);region.Translate(-offset.X,-offset.Y);target.Present(image,region,new(capture.Left+offset.X,capture.Top+offset.Y,rectangle.Width,rectangle.Height),100-transparency,key);
            }
            outlineLayer.Hide();
            if(value.Tool==DrawingTool.Text)
            {
                using var glyph=DrawingGraphics.Path(value,canvas);var style=value.Style;int Opacity(int extra)=>100-(100-style.Transparency)*(100-extra)/100;
                if(style.BackgroundTransparency<100){using var bg=DrawingEffects.TextBackground(glyph);Layer(background,new Region(bg),Opacity(style.BackgroundTransparency),g=>{using var ink=new SolidBrush(Color.FromArgb(style.TextBackground));g.FillPath(ink,bg);});}else background.Hide();
                if(style.ShadowOffset>0&&style.ShadowTransparency<100){using var shadow=DrawingEffects.Shadow(glyph,style.ShadowOffset);Layer(border,new Region(shadow),Opacity(style.ShadowTransparency),g=>{using var ink=new SolidBrush(Color.FromArgb(style.ShadowColor));g.FillPath(ink,shadow);});}else border.Hide();
                if(style.OutlineWidth>0&&glyph.PointCount>0){using var pen=new Pen(Color.FromArgb(style.OutlineColor),style.OutlineWidth*2){LineJoin=LineJoin.Round};using var wide=(GraphicsPath)glyph.Clone();wide.Widen(pen);Layer(outlineLayer,new Region(wide),style.Transparency,g=>g.DrawPath(pen,glyph));}
                Layer(surface,new Region(glyph),style.Transparency,g=>{using var ink=new SolidBrush(Color.FromArgb(style.Color));g.FillPath(ink,glyph);});
            }
            else if(value.Tool==DrawingTool.Number)
            {
                using var circle=DrawingGraphics.Path(value,canvas);using var glyph=DrawingGraphics.NumberTextPath(value,canvas);
                if(!value.NumberTransparent)Layer(background,new Region(circle),value.NumberBackgroundTransparency,g=>{using var ink=new SolidBrush(Color.FromArgb(value.NumberFill));g.FillPath(ink,circle);});else background.Hide();
                if(value.NumberShowBorder&&value.NumberBorder>0)
                {using var outline=(GraphicsPath)circle.Clone();using var pen=new Pen(Color.FromArgb(value.NumberBorderColor),value.NumberBorder);outline.Widen(pen);Layer(border,new Region(outline),value.NumberTextTransparency,g=>g.DrawPath(pen,circle));}else border.Hide();
                Layer(surface,new Region(glyph),value.NumberTextTransparency,g=>{using var ink=new SolidBrush(Color.FromArgb(value.NumberText));g.FillPath(ink,glyph);});
            }
            else{background.Hide();border.Hide();Layer(surface,shape.Clone(),value.Style.Transparency,g=>DrawingGraphics.Paint(g,value,canvas,alpha:false,smooth:false));}
            valid=true;
        }
        if(!valid){Hide();return;}MoveTo(capture);
    }
    internal void MoveTo(Rectangle capture){if(valid)foreach(var layer in new[]{background,border,outlineLayer,surface})layer.MoveTo(new(capture.X+offset.X,capture.Y+offset.Y));}
    internal void IncludeInScreenshot(Rectangle bounds,byte[] pixels)
    {
        if(!valid)return;
        background.CompositeColorKeyedLayer(bounds,pixels);
        border.CompositeColorKeyedLayer(bounds,pixels);
        outlineLayer.CompositeColorKeyedLayer(bounds,pixels);
        surface.CompositeColorKeyedLayer(bounds,pixels);
    }
    internal void Hide(){surface.Hide();background.Hide();border.Hide();outlineLayer.Hide();item=null;valid=false;}
    public void Dispose(){surface.Dispose();background.Dispose();border.Dispose();outlineLayer.Dispose();}
}

internal sealed class DrawingInputWindow:Form
{
    readonly EraserCursor eraserCursor=new();
    internal void RefreshDrawingCursor(){Cursor=controller.Tool==DrawingTool.Eraser?eraserCursor.ForSize(controller.Style.Width):controller.Tool==DrawingTool.Move?Cursors.SizeAll:controller.Tool==DrawingTool.Text?Cursors.IBeam:Cursors.Cross;}
    readonly DrawingController controller;readonly List<PointF> points=[];DrawingItem? moving,preview;int selected=-1;Point start;bool dragging,excluded;Rectangle[] holes=[];Rectangle previousBounds;bool interceptedStroke,deliveringPointer;
    const int PointerMessage=0x8043;IntPtr pointerSink;readonly object queueGate=new();readonly Queue<DrawingMouseGate.Packet> pointerQueue=new();DrawingMouseGate.Packet? pendingMove;bool pointerPosted;
    internal Rectangle[] Exclusions=>holes;
    internal DrawingInputWindow(DrawingController controller)
    {
        this.controller=controller;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;BackColor=Color.Black;Opacity=.005;KeyPreview=true;Cursor=Cursors.Cross;
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x80|0x80000|0x08000000;return p;}}
    protected override void WndProc(ref Message m){if(m.Msg==PointerMessage){DrainPointer();return;}if(m.Msg==0x84){m.Result=(IntPtr)1;return;}if(m.Msg==0x21){m.Result=(IntPtr)3;return;}base.WndProc(ref m);}
    internal void EnsureExcluded(){if(excluded)return;_=Handle;if(!Native.SetWindowDisplayAffinity(Handle,0x11))throw new System.ComponentModel.Win32Exception();excluded=true;}
    protected override void OnShown(EventArgs e){base.OnShown(e);EnsureExcluded();}
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    internal void PreparePointerSink()=>pointerSink=Handle;
    internal void PostPointer(DrawingMouseGate.Packet packet)
    {
        lock(queueGate)
        {
            if(pointerSink==IntPtr.Zero)return;
            if(packet.Message==0x200)pendingMove=packet;
            else{if(pendingMove is {} move){pointerQueue.Enqueue(move);pendingMove=null;}pointerQueue.Enqueue(packet);}
            if(pointerQueue.Count>512){pointerQueue.Clear();pendingMove=null;pointerQueue.Enqueue(packet with{Message=0});}
            if(!pointerPosted){pointerPosted=true;PostMessage(pointerSink,PointerMessage,IntPtr.Zero,IntPtr.Zero);}
        }
    }
    void DrainPointer()
    {
        DrawingMouseGate.Packet[] packets;lock(queueGate){if(pendingMove is {} move){pointerQueue.Enqueue(move);pendingMove=null;}packets=pointerQueue.ToArray();pointerQueue.Clear();pointerPosted=false;}
        foreach(var packet in packets)
        {
            if(!controller.PacketCurrent(packet))continue;if(packet.Message==0){CancelStroke();continue;}
            var point=PointToClient(packet.Position);var button=packet.Message switch{0x201 or 0x202=>MouseButtons.Left,0x204 or 0x205=>MouseButtons.Right,0x207 or 0x208=>MouseButtons.Middle,_=>MouseButtons.None};var e=new MouseEventArgs(button,packet.Clicks,point.X,point.Y,0);
            deliveringPointer=true;try{if(packet.Message==0x200){OnMouseMove(e);Cursor.Current=Cursor;}else if(packet.Message is 0x201 or 0x204 or 0x207)OnMouseDown(e);else OnMouseUp(e);}finally{deliveringPointer=false;}
        }
    }
    internal void Exclude(Rectangle[] rectangles)
    {
        if(previousBounds==Bounds&&holes.SequenceEqual(rectangles)&&Region is not null)return;holes=rectangles;previousBounds=Bounds;
        var region=new Region(new Rectangle(Point.Empty,ClientSize));foreach(var r in rectangles){var local=r;local.Offset(-Left,-Top);region.Exclude(local);}var old=Region;Region=region;old?.Dispose();
    }
    PointF Normal(Point p)=>new(Math.Clamp(p.X/(float)Math.Max(1,Width),0,1),Math.Clamp(p.Y/(float)Math.Max(1,Height),0,1));
    internal void CancelStroke(){if(!dragging)return;dragging=false;if(!interceptedStroke)Capture=false;interceptedStroke=false;points.Clear();controller.Document.Preview(null);moving=preview=null;}
    protected override bool ProcessCmdKey(ref Message m,Keys keys)
    {
        if(keys==Keys.Escape){CancelStroke();controller.Select(DrawingTool.Pointer);return true;}
        if(controller.HandleHistoryKey(keys))return true;return base.ProcessCmdKey(ref m,keys);
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);try{StartStroke(e);}catch(Exception error){CancelStroke();HelpService.ShowText(controller.Toolbar,L.T("draw.title"),error.Message);}
    }
    void StartStroke(MouseEventArgs e)
    {
        if(e.Button==MouseButtons.Right){CancelStroke();controller.Select(DrawingTool.Pointer);return;}if(e.Button!=MouseButtons.Left)return;
        var tool=controller.Tool;start=e.Location;selected=-1;var doc=controller.Document;
        if(tool==DrawingTool.Pointer)return;
        if(tool is DrawingTool.Move or DrawingTool.StrokeEraser)
        {
            selected=DrawingGraphics.Hit(doc.Snapshot,ClientSize,e.Location);if(selected<0)return;
            if(tool==DrawingTool.StrokeEraser){doc.Delete(selected);return;}moving=doc.Snapshot.Items[selected];
            if(e.Clicks==2&&moving.Tool==DrawingTool.Text){var p=moving.Points[0];controller.EditText(PointToScreen(new((int)(p.X*Width),(int)(p.Y*Height))),Bounds,moving.Text,selected,moving.Style);return;}
        }
        else if(tool==DrawingTool.Number)
        {
            var n=controller.Numbers;doc.Commit(new(tool,[Normal(e.Location)],controller.Style,Number:n.Next,NumberSize:n.Size,NumberFill:n.Fill,NumberText:n.Text,NumberBorder:n.Border,NumberTransparent:n.Transparent,NumberBackgroundTransparency:n.BackgroundTransparency,NumberTextTransparency:n.TextTransparency,NumberShowBorder:true,NumberBorderColor:n.BorderColor));controller.Numbers=n with{Next=n.Next>=999999?1:n.Next+1};return;
        }
        else if(tool==DrawingTool.Text){controller.EditText(PointToScreen(e.Location),Bounds);return;}
        points.Clear();points.Add(Normal(e.Location));dragging=true;interceptedStroke=deliveringPointer;if(!interceptedStroke)Capture=true;UpdatePreview(e.Location);
    }
    void UpdatePreview(Point point)
    {
        if(controller.Tool==DrawingTool.Move&&moving is not null)preview=moving.Move((point.X-start.X)/(float)Width,(point.Y-start.Y)/(float)Height);
        else
        {
            var p=Normal(point);if(controller.Tool is DrawingTool.Pencil or DrawingTool.Brush or DrawingTool.Eraser){if(points[^1]!=p){if(points.Count<4096)points.Add(p);else points[^1]=p;}}
            else{if(points.Count==1)points.Add(p);else points[^1]=p;}
            preview=new(controller.Tool,points.ToArray(),controller.Style);
        }
        if(controller.Tool==DrawingTool.Eraser)controller.Document.PreviewErase(points.ToArray(),controller.Style.Width,ClientSize);else controller.Document.Preview(preview,selected);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);if(interceptedStroke&&!deliveringPointer)return;RefreshDrawingCursor();if(dragging)UpdatePreview(e.Location);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);if(!dragging||e.Button!=MouseButtons.Left)return;UpdatePreview(e.Location);dragging=false;if(!interceptedStroke)Capture=false;interceptedStroke=false;
        try{if(controller.Tool==DrawingTool.Eraser)controller.Document.CommitErase(points.ToArray(),controller.Style.Width,ClientSize);else if(preview is not null)controller.Document.Commit(preview,selected);}catch(Exception error){controller.Document.Preview(null);HelpService.ShowText(controller.Toolbar,L.T("draw.title"),error.Message);}finally{preview=moving=null;}
    }
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(dragging&&!interceptedStroke&&!Capture)CancelStroke();}
    protected override void Dispose(bool disposing){if(disposing){lock(queueGate){pointerSink=IntPtr.Zero;pointerQueue.Clear();pendingMove=null;}Cursor=Cursors.Cross;eraserCursor.Dispose();Region?.Dispose();}base.Dispose(disposing);}
}
