using System.Drawing.Imaging;
namespace FreedomSnapRec;

internal sealed partial class EncoderSettingsForm
{
    internal TabPage textPage=null!;
    internal TextOverlayEditor TextEditor=null!;
    internal readonly CheckBox TextShowPreview=new(){AutoSize=true};
    internal readonly HotkeyBox TextPreviewKey=new(""){Width=160};
    internal readonly HotkeyBox TextSharedPreviewKey=new(""){Width=160};
    void InitializeTextSettings()
    {
        TextEditor=new TextOverlayEditor(settings.TextOverlay){Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(12,19,12,12)};
        var sample=new TextOverlayCanvas{Dock=DockStyle.Fill,ReferenceSize=settings.Area.Size};
        var previewHost=new Panel{Dock=DockStyle.Fill,Padding=new Padding(0,7,0,0)};
        previewHost.Controls.Add(sample);textPage.Controls.Add(previewHost);
        var editorHost=new Panel{Dock=DockStyle.Left,Width=600};
        editorHost.Controls.Add(TextEditor);textPage.Controls.Add(editorHost);
        void Update(){sample.Options=TextEditor.ReadOptions();}
        TextEditor.Changed+=Update;sample.PositionChanged+=(x,y)=>TextEditor.SetPosition(x,y);sample.OptionsChanged+=v=>TextEditor.LoadOptions(v);Update();
        TextShowPreview.Text=L.T("text.preview");TextShowPreview.Checked=settings.TextOverlayShowPreview;AddOverlayDisplayHelp(TextEditor,TextShowPreview,"text_display");
        TextPreviewKey.SetShortcut("");
        var shortcut=new FlowLayoutPanel{AutoSize=true,WrapContents=false};shortcut.Controls.Add(new Label{Text="└ "+L.T("webcam.previewKey"),AutoSize=true,Margin=new Padding(14,3,3,3)});shortcut.Controls.Add(TextSharedPreviewKey);
        var clear=new Button{Text=L.T("webcam.clear"),AutoSize=true};clear.Click+=(_,_)=>TextSharedPreviewKey.ClearShortcut();shortcut.Controls.Add(clear);TextEditor.Controls.Add(shortcut);AddOverlayShortcutHelp(shortcut,TextSharedPreviewKey,clear);
        TextSharedPreviewKey.SetShortcut(WebcamPreviewKey.Value);
        TextSharedPreviewKey.ValueCommitted+=()=>WebcamPreviewKey.SetShortcut(TextSharedPreviewKey.Value);WebcamPreviewKey.ValueCommitted+=()=>TextSharedPreviewKey.SetShortcut(WebcamPreviewKey.Value);
        TextSharedPreviewKey.CaptureChanged+=v=>webcamCapturing=v;
        AddTargetShortcutsButton(TextEditor,"TextOverlayToggleKey");
        TextEditor.FinishEditing=()=>Save.Focus();
        var finishFilter=new TextEditingMouseFilter(this,TextEditor);Application.AddMessageFilter(finishFilter);Disposed+=(_,_)=>Application.RemoveMessageFilter(finishFilter);
        TextEditor.Controls.Add(new Label{Text=L.T("text.hint"),AutoSize=true,MaximumSize=new Size(545,0),Margin=new Padding(3,10,3,25)});
    }
}
internal sealed class TextOverlayEditor:FlowLayoutPanel
{
    internal event Action? Changed;
    readonly TextEditingBox content=new(){Multiline=true,AcceptsReturn=false,Width=535,Height=74,MaxLength=4096};
    internal Action? FinishEditing;
    internal void FinishTextEditing(Control? target){if(content.Focused&&target!=content)FinishEditing?.Invoke();}
    readonly ComboBox family=new AppComboBox(){Width=330,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly CheckBox bold=new(){AutoSize=true};
    readonly LiveNumericUpDown size=new(),outline=new(),shadow=new(),transparency=new();
    readonly RgbEditor textColor=new(),outlineColor=new(),shadowColor=new();
    float x,y;bool loading;
    internal TextOverlayEditor(TextOverlayOptions initial,bool editContent=true)
    {
        SuspendLayout();
        FlowDirection=FlowDirection.TopDown;WrapContents=false;Name="textEditor";
        if(editContent){Controls.Add(new Label{Text=L.T("text.content"),AutoSize=true});Controls.Add(content);}
        var fonts=SettingsFontCatalog.Prepare();
        family.Items.AddRange(new[]{"Arial",initial.FontFamily}.Distinct(StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray());
        var fontRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false};fontRow.Controls.Add(new Label{Text=L.T("text.font"),Width=100,Height=30});fontRow.Controls.Add(family);bold.Text=L.T("text.bold");fontRow.Controls.Add(bold);Controls.Add(fontRow);
        Slider("text.size",size,8,200,24,"pt");Slider("text.outline",outline,0,20,2,"px");Slider("text.shadow",shadow,0,30,3,"px");Slider("text.transparency",transparency,0,100,0,"%");
        ColorRow("text.textColor",textColor);ColorRow("text.outlineColor",outlineColor);ColorRow("text.shadowColor",shadowColor);
        content.TextChanged+=(_,_)=>Notify();family.SelectedIndexChanged+=(_,_)=>Notify();bold.CheckedChanged+=(_,_)=>Notify();LoadOptions(initial);
        ResumeLayout(true);
        if(fonts.IsCompletedSuccessfully)ApplyFonts(fonts.Result);
        else HandleCreated+=async(_,_)=>
        {
            try{var names=await fonts;if(!IsDisposed)ApplyFonts(names);}
            catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
        };
    }
    void ApplyFonts(string[] names)
    {
        string selected=family.SelectedItem?.ToString()??"Arial";
        bool wasLoading=loading;loading=true;family.BeginUpdate();
        try{family.Items.Clear();family.Items.AddRange(names.Cast<object>().ToArray());family.SelectedItem=selected;if(family.SelectedIndex<0)family.SelectedItem="Arial";}
        finally{family.EndUpdate();loading=wasLoading;}
    }
    void Notify(){if(!loading)Changed?.Invoke();}
    void ColorRow(string title,RgbEditor editor)
    {
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};row.Controls.Add(new Label{Text=L.T(title),Width=120,Height=32,TextAlign=ContentAlignment.MiddleLeft});row.Controls.Add(editor);Controls.Add(row);editor.Changed+=Notify;
    }
    void Slider(string title,LiveNumericUpDown number,int minimum,int maximum,int initial,string unit)
    {
        number.Minimum=minimum;number.Maximum=maximum;number.Value=initial;number.Width=65;number.AccessibleName=L.T(title);
        var slider=new TrackBar{Minimum=minimum,Maximum=maximum,Value=initial,AutoSize=false,Width=230,Height=30,TickStyle=TickStyle.None};
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};row.Controls.Add(new Label{Text=L.T(title),Width=120,Height=32,TextAlign=ContentAlignment.MiddleLeft});row.Controls.AddRange([slider,number,new Label{Text=unit,AutoSize=true,Margin=new Padding(3,6,3,0)}]);Controls.Add(row);
        slider.ValueChanged+=(_,_)=>number.Value=slider.Value;number.ValueChanged+=(_,_)=>{slider.Value=(int)number.Value;Notify();};
    }
    internal void SetPosition(float px,float py){x=px;y=py;Notify();}
    internal void LoadOptions(TextOverlayOptions value)
    {
        var v=value.Normalize();loading=true;try{content.Text=v.Text.ReplaceLineEndings(Environment.NewLine);family.SelectedItem=v.FontFamily;if(family.SelectedIndex<0)family.SelectedItem="Arial";bold.Checked=v.Bold;size.Value=v.FontSize;outline.Value=v.Outline;shadow.Value=v.Shadow;transparency.Value=v.Transparency;textColor.Value=Color.FromArgb(v.Color);outlineColor.Value=Color.FromArgb(v.OutlineColor);shadowColor.Value=Color.FromArgb(v.ShadowColor);x=v.X;y=v.Y;}finally{loading=false;}Notify();
    }
    internal TextOverlayOptions ReadOptions()=>new(content.Text.ReplaceLineEndings("\n"),family.SelectedItem?.ToString()??"Arial",(int)size.Value,bold.Checked,textColor.Value.ToArgb(),outlineColor.Value.ToArgb(),shadowColor.Value.ToArgb(),(int)outline.Value,(int)shadow.Value,(int)transparency.Value,x,y);
}
internal sealed class TextEditingBox:TextBox{}
internal sealed class TextEditingMouseFilter(Form owner,TextOverlayEditor editor):IMessageFilter
{
    public bool PreFilterMessage(ref Message message){if(message.Msg is 0x201 or 0x204 or 0x207){var target=Control.FromChildHandle(message.HWnd);if(target?.FindForm()==owner)editor.FinishTextEditing(target);}return false;}
}
internal sealed class TextOverlayCanvas:Control
{
    TextOverlayOptions options=new();TextOverlayRenderer? renderer;
    internal Size ReferenceSize=new(600,448);
    internal event Action<float,float>? PositionChanged;
    internal event Action<TextOverlayOptions>? OptionsChanged;
    bool dragging;Point start;float startX,startY;RectEdges resizing;int startFont;Rectangle original;
    internal TextOverlayCanvas(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Color.FromArgb(38,38,38);Cursor=Cursors.Default;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal TextOverlayOptions Options{get=>options;set{if(options==value&&renderer is not null)return;bool rasterChanged=options with{X=value.X,Y=value.Y}!=value;options=value;if(rasterChanged||renderer is null){renderer?.Dispose();renderer=new(value);}Invalidate();}}
    Rectangle Scene{get{float scale=Math.Min((Width-16f)/Math.Max(1,ReferenceSize.Width),(Height-16f)/Math.Max(1,ReferenceSize.Height));int w=Math.Max(1,(int)(ReferenceSize.Width*scale)),h=Math.Max(1,(int)(ReferenceSize.Height*scale));return new((Width-w)/2,(Height-h)/2,w,h);}}
    Point TextPosition=>new((int)Math.Round(Math.Max(0,ReferenceSize.Width-renderer!.Image.Width)*options.X),(int)Math.Round(Math.Max(0,ReferenceSize.Height-renderer.Image.Height)*options.Y));
    Rectangle TextBounds
    {
        get{if(renderer is null)return Rectangle.Empty;var p=TextPosition;var scene=Scene;return new(scene.X+(int)(p.X*(float)scene.Width/ReferenceSize.Width),scene.Y+(int)(p.Y*(float)scene.Height/ReferenceSize.Height),Math.Max(1,(int)(renderer.Image.Width*(float)scene.Width/ReferenceSize.Width)),Math.Max(1,(int)(renderer.Image.Height*(float)scene.Height/ReferenceSize.Height)));}
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);if(renderer is null)return;var scene=Scene;
        for(int y=scene.Top;y<scene.Bottom;y+=16)for(int x=scene.Left;x<scene.Right;x+=16)e.Graphics.FillRectangle(((x-scene.Left)/16+(y-scene.Top)/16)%2==0?Brushes.White:Brushes.LightGray,x,y,Math.Min(16,scene.Right-x),Math.Min(16,scene.Bottom-y));
        var state=e.Graphics.Save();e.Graphics.SetClip(scene);e.Graphics.TranslateTransform(scene.X,scene.Y);e.Graphics.ScaleTransform((float)scene.Width/ReferenceSize.Width,(float)scene.Height/ReferenceSize.Height);
        using var attributes=new ImageAttributes();attributes.SetColorMatrix(new ColorMatrix{Matrix33=(100-options.Transparency)/100f});var p=TextPosition;var rect=new Rectangle(p,renderer.Image.Size);e.Graphics.DrawImage(renderer.Image,rect,0,0,rect.Width,rect.Height,GraphicsUnit.Pixel,attributes);e.Graphics.Restore(state);
        if(string.IsNullOrWhiteSpace(options.Text))return;var bounds=TextBounds;using var border=new System.Drawing.Pen(Color.Black,2);using var dots=new System.Drawing.Pen(Color.White,1){DashStyle=System.Drawing.Drawing2D.DashStyle.Dash};e.Graphics.DrawRectangle(border,bounds);e.Graphics.DrawRectangle(dots,bounds);
        foreach(var point in new[]{new Point(bounds.Left,bounds.Top),new Point(bounds.Left+bounds.Width/2,bounds.Top),new Point(bounds.Right,bounds.Top),new Point(bounds.Right,bounds.Top+bounds.Height/2),new Point(bounds.Right,bounds.Bottom),new Point(bounds.Left+bounds.Width/2,bounds.Bottom),new Point(bounds.Left,bounds.Bottom),new Point(bounds.Left,bounds.Top+bounds.Height/2)})
        {var handle=new Rectangle(point.X-3,point.Y-3,6,6);e.Graphics.FillRectangle(Brushes.White,handle);e.Graphics.DrawRectangle(Pens.Black,handle);}
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);if(e.Button!=MouseButtons.Left||renderer is null)return;
        if(string.IsNullOrWhiteSpace(options.Text))return;resizing=RectangleHandles.Hit(TextBounds,e.Location);if(resizing==RectEdges.None&&!TextBounds.Contains(e.Location))return;
        dragging=true;Capture=true;start=e.Location;startX=options.X;startY=options.Y;startFont=options.FontSize;original=new Rectangle(TextPosition,renderer.Image.Size);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);if(renderer is null)return;
        if(!dragging){var hit=string.IsNullOrWhiteSpace(options.Text)?RectEdges.None:RectangleHandles.Hit(TextBounds,e.Location);Cursor=hit!=RectEdges.None?RectangleHandles.CursorFor(hit):!string.IsNullOrWhiteSpace(options.Text)&&TextBounds.Contains(e.Location)?Cursors.SizeAll:Cursors.Default;return;}var scene=Scene;
        if(resizing!=RectEdges.None)
        {
            float dx=(e.X-start.X)*ReferenceSize.Width/(float)scene.Width,dy=(e.Y-start.Y)*ReferenceSize.Height/(float)scene.Height;
            bool horizontal=(resizing&(RectEdges.Left|RectEdges.Right))!=0,vertical=(resizing&(RectEdges.Top|RectEdges.Bottom))!=0;
            float sx=1+(resizing.HasFlag(RectEdges.Left)?-dx:dx)/Math.Max(1,original.Width),sy=1+(resizing.HasFlag(RectEdges.Top)?-dy:dy)/Math.Max(1,original.Height);
            float scale=horizontal&&vertical?(Math.Abs(sx-1)>Math.Abs(sy-1)?sx:sy):horizontal?sx:sy;int font=Math.Clamp((int)Math.Round(startFont*scale),8,200);
            if(font==options.FontSize)return;var next=options with{FontSize=font};using var raster=new TextOverlayRenderer(next);var dimensions=raster.Image.Size;
            float left=resizing.HasFlag(RectEdges.Left)?original.Right-dimensions.Width:resizing.HasFlag(RectEdges.Right)?original.Left:original.Left+(original.Width-dimensions.Width)/2f;
            float top=resizing.HasFlag(RectEdges.Top)?original.Bottom-dimensions.Height:resizing.HasFlag(RectEdges.Bottom)?original.Top:original.Top+(original.Height-dimensions.Height)/2f;
            next=next with{X=Math.Clamp(left/Math.Max(1,ReferenceSize.Width-dimensions.Width),0,1),Y=Math.Clamp(top/Math.Max(1,ReferenceSize.Height-dimensions.Height),0,1)};Options=next;OptionsChanged?.Invoke(next);return;
        }
        float x=Math.Clamp(startX+(e.X-start.X)/(Math.Max(1,ReferenceSize.Width-renderer.Image.Width)*(float)scene.Width/ReferenceSize.Width),0,1);
        float y=Math.Clamp(startY+(e.Y-start.Y)/(Math.Max(1,ReferenceSize.Height-renderer.Image.Height)*(float)scene.Height/ReferenceSize.Height),0,1);
        // Position changes reuse the cached glyph raster.
        options=options with{X=x,Y=y};PositionChanged?.Invoke(x,y);Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;OnMouseMove(e);}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);if(!dragging)Cursor=Cursors.Default;}
    protected override void Dispose(bool disposing){if(disposing)renderer?.Dispose();base.Dispose(disposing);}
}
