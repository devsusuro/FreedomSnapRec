using System.Diagnostics;
namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly HotkeyBox MousePreviewKey=new(Settings.DefaultOverlayPreviewKey){Width=160};
    internal readonly CheckBox MouseDisplay=new(){AutoSize=true};
    internal readonly MouseEffectEditor MouseEditor=new();
    TabPage mousePage=null!;
    void InitializeMouseSettings()
    {
        var tab=mousePage;
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(12)};
        var left=new Panel{Dock=DockStyle.Fill};
        var preview=new MouseEffectSample{Dock=DockStyle.Right,Width=190};left.Controls.Add(panel);tab.Controls.Add(left);tab.Controls.Add(preview);
        tab.SizeChanged+=(_,_)=>preview.Width=Math.Clamp(tab.ClientSize.Width-450,84,190);
        var reset=ResetButton("mouse",()=>
        {
            var defaults=Defaults();MouseEditor.LoadOptions(defaults.MouseEffects);
            MouseDisplay.Checked=defaults.MouseShowEffects;MousePreviewKey.SetShortcut(defaults.MousePreviewKey);editedShortcutFields.Add("MousePreviewKey");
        });
        AddCornerReset(left,reset,8);
        MouseEditor.LoadOptions(settings.MouseEffects);MouseEditor.AutoSize=true;panel.Controls.Add(MouseEditor);
        MouseEditor.Changed+=()=>preview.Options=MouseEditor.ReadOptions();preview.Options=MouseEditor.ReadOptions();
        MouseDisplay.Text=L.T("mouse.display");MouseDisplay.Checked=settings.MouseShowEffects;AddOverlayDisplayHelp(panel,MouseDisplay,"mouse_display");
        var row=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(388,0),WrapContents=true};
        row.Controls.Add(new Label{Text=(settings.Language=="ko-KR"?"ㄴ ":"└ ")+L.T("mouse.previewKey"),AutoSize=true,Margin=new Padding(14,6,3,3),MaximumSize=new Size(355,0)});
        InitializeShortcutDraft("MousePreviewKey",MousePreviewKey,settings.MousePreviewKey);row.Controls.Add(MousePreviewKey);var clear=new Button{Text=L.T("webcam.clear"),AutoSize=true};clear.Click+=(_,_)=>MousePreviewKey.ClearShortcut();row.Controls.Add(clear);help.Add(row,"overlay_display",L.T("mouse.previewKey"),L.T("overlay.displayHelp"));panel.Controls.Add(row);
        // Reuse the existing modal-key guard for both settings editors.
        MousePreviewKey.CaptureChanged+=v=>webcamCapturing=v;
        AddTargetShortcutsButton(panel,"CursorToggleKey");
    }
}
internal sealed class MouseEffectEditor:FlowLayoutPanel
{
    internal event Action? Changed;
    readonly TrackBar cursor=new(){Minimum=50,Maximum=300,Value=100},size=new(){Minimum=4,Maximum=400,Value=100},opacity=new(){Minimum=0,Maximum=100,Value=50};
    readonly CheckBox highlight=new(){AutoSize=true};
    readonly CheckBox[] clickEnabled=Enumerable.Range(0,3).Select(i=>new CheckBox{Name="clickEnabled"+i,AutoSize=true,Text=L.T("mouse.enabled")}).ToArray();
    readonly RgbEditor color=new();MouseClickStyle[] clicks=[new(),new(Red:60,Green:130,Blue:255),new(Red:70,Green:220,Blue:110)];
    internal MouseEffectEditor()
    {
        SuspendLayout();
        FlowDirection=FlowDirection.TopDown;WrapContents=false;AutoSize=true;Margin=Padding.Empty;
        AddSlider(L.T("mouse.cursorSize"),cursor,100,"%");highlight.Text=L.T("mouse.highlight");Controls.Add(highlight);highlight.CheckedChanged+=(_,_)=>Changed?.Invoke();
        AddSlider(L.T("mouse.highlightSize"),size,100,"px");Controls.Add(color);color.Changed+=()=>Changed?.Invoke();
        AddSlider(L.T("mouse.transparency"),opacity,50,"%");
        Controls.Add(new Label{Text=L.T("mouse.clicks"),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,16,3,4)});
        var buttons=new FlowLayoutPanel{AutoSize=true,WrapContents=false,MaximumSize=new Size(388,0)};Controls.Add(buttons);
        foreach(int b in new[]{0,2,1})
        {
            var column=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new Padding(0,0,6,0)};
            var button=new Button{Name="clickSettings"+b,Text=L.T("mouse.button."+b)+"\n"+L.T("mouse.animationSettings"),AutoSize=false,Size=new Size(120,55)};
            column.Controls.Add(clickEnabled[b]);column.Controls.Add(button);buttons.Controls.Add(column);
            clickEnabled[b].CheckedChanged+=(_,_)=>{clicks[b]=clicks[b] with{Enabled=clickEnabled[b].Checked};Changed?.Invoke();};
            button.Click+=(_,_)=>OpenClickSettings(b);
        }

        ResumeLayout(true);
    }
    internal void OpenClickSettings(int button,string? searchTarget=null)
    {
        using var dialog=new MouseClickSettingsForm(L.T("mouse.button."+button),clicks[button],new MouseEffectOptions().Click(button));
        if(searchTarget is not null)EncoderSettingsForm.RevealSearchSettingOnShown(dialog,searchTarget);
        if(dialog.ShowDialog(FindForm())!=DialogResult.OK)return;
        clicks[button]=dialog.Value with{Enabled=clickEnabled[button].Checked};
        Changed?.Invoke();
    }
    void AddSlider(string title,TrackBar slider,int initial,string unit)
    {
        Controls.Add(new Label{Text=title,AutoSize=true});
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};slider.AutoSize=false;slider.Size=new Size(160,30);slider.TickStyle=TickStyle.None;
        var value=new Label{Width=52,Height=30,TextAlign=ContentAlignment.MiddleLeft};
        void Update(){value.Text=slider.Value+unit;Changed?.Invoke();}slider.ValueChanged+=(_,_)=>Update();Update();row.Controls.AddRange([slider,value]);Controls.Add(row);
    }
    internal void LoadOptions(MouseEffectOptions v){cursor.Value=v.CursorPercent;highlight.Checked=v.Highlight;size.Value=v.HighlightSize;opacity.Value=100-v.Opacity;color.Value=Color.FromArgb(v.Red,v.Green,v.Blue);clicks=Enumerable.Range(0,3).Select(v.Click).ToArray();for(int i=0;i<3;i++)clickEnabled[i].Checked=clicks[i].Enabled;}
    internal MouseEffectOptions ReadOptions()=>new(cursor.Value,highlight.Checked,size.Value,color.Value.R,color.Value.G,color.Value.B,100-opacity.Value,clicks[0],clicks[1],clicks[2]);
}
// Its face represents a selected color, rather than an action-button theme color.
internal sealed class ColorSwatchButton:Button{}
internal sealed class RgbEditor:FlowLayoutPanel
{
    readonly LiveNumericUpDown[] channels=Enumerable.Range(0,3).Select(_=>new LiveNumericUpDown{Minimum=0,Maximum=255,Width=52}).ToArray();readonly ColorSwatchButton choose=new(){Width=55,Height=30};
    internal event Action? Changed;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Color Value{get=>Color.FromArgb((int)channels[0].Value,(int)channels[1].Value,(int)channels[2].Value);set{channels[0].Value=value.R;channels[1].Value=value.G;channels[2].Value=value.B;}}
    internal RgbEditor()
    {
        AutoSize=true;WrapContents=false;Margin=new Padding(3,6,3,6);
        Controls.Add(new Label{Text=L.T("mouse.color"),AutoSize=true,Margin=new Padding(3,6,3,3)});
        for(int i=0;i<3;i++){channels[i].AccessibleName="RGB"[i].ToString();Controls.Add(channels[i]);channels[i].ValueChanged+=(_,_)=>{choose.BackColor=Value;Changed?.Invoke();};}
        choose.Text="…";choose.AccessibleName=L.T("mouse.color");choose.UseVisualStyleBackColor=false;choose.Click+=(_,_)=>{using var picker=new ColorDialog{Color=Value,FullOpen=true};if(picker.ShowDialog(FindForm())==DialogResult.OK)Value=picker.Color;};Controls.Add(choose);choose.BackColor=Value;NumericInputBehavior.Chain(channels);
    }
}
internal sealed class MouseClickSettingsForm:Form
{
    static string Selected(FlowLayoutPanel group)=>group.Controls.OfType<RadioButton>().FirstOrDefault(b=>b.Checked)?.Tag?.ToString()??"None";
    readonly bool enabled;readonly TrackBar size=new(){Minimum=4,Maximum=400},thickness=new(){Minimum=1,Maximum=30},opacity=new(){Minimum=0,Maximum=100},duration=new(){Minimum=50,Maximum=3000,SmallChange=10};
    readonly RgbEditor color=new();readonly FlowLayoutPanel shape=new(){AutoSize=true,WrapContents=false},animation=new(){AutoSize=true,WrapContents=false};
    internal MouseClickStyle Value=>new(enabled,size.Value,thickness.Value,color.Value.R,color.Value.G,color.Value.B,100-opacity.Value,duration.Value,Selected(shape),Selected(animation));
    internal MouseClickSettingsForm(string title,MouseClickStyle initial,MouseClickStyle? defaults=null)
    {
        Text=title;Font=new Font("맑은 고딕",10);Size=new Size(650,600);MinimumSize=new Size(590,500);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(12)};
        var preview=new MouseEffectSample{Dock=DockStyle.Right,Width=180,ClickOnly=true};Controls.Add(panel);Controls.Add(preview);
        enabled=initial.Enabled;
        void Row(string label,Control control){var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};row.Controls.Add(new Label{Text=label,Width=125,Height=32,TextAlign=ContentAlignment.MiddleLeft});row.Controls.Add(control);panel.Controls.Add(row);}
        void Slider(string label,TrackBar slider,int value,string unit)
        {
            slider.Value=value;slider.AutoSize=false;slider.Size=new Size(130,30);slider.TickStyle=TickStyle.None;
            var r=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            var n=new LiveNumericUpDown{Minimum=slider.Minimum,Maximum=slider.Maximum,Value=value,Width=70,AccessibleName=label};
            slider.ValueChanged+=(_,_)=>n.Value=slider.Value;n.ValueChanged+=(_,_)=>slider.Value=(int)n.Value;
            r.Controls.AddRange([slider,n,new Label{Text=unit,AutoSize=true,Margin=new Padding(0,5,0,0)}]);Row(label,r);
        }
        Slider(L.T("mouse.size"),size,initial.Size,"px");Slider(L.T("mouse.thickness"),thickness,initial.Thickness,"px");Slider(L.T("mouse.transparency"),opacity,100-initial.Opacity,"%");Slider(L.T("mouse.duration"),duration,initial.DurationMs,"ms");
        color.Value=Color.FromArgb(initial.Red,initial.Green,initial.Blue);panel.Controls.Add(color);
        void Choices(FlowLayoutPanel group,(string Id,string Label)[] options,string selected)
        {
            foreach(var (id,label) in options){var button=new RadioButton{Appearance=Appearance.Button,Text=L.T(label),Tag=id,AutoSize=true,TextAlign=ContentAlignment.MiddleCenter,Checked=id==selected};group.Controls.Add(button);}
        }
        Choices(shape,[("Ring","mouse.ring"),("Disc","mouse.disc")],initial.Shape);Row(L.T("mouse.shape"),shape);
        Choices(animation,[("None","mouse.none"),("Grow","mouse.grow"),("Shrink","mouse.shrink")],initial.Animation);Row(L.T("mouse.animation"),animation);
        void Update(){preview.Options=new(Left:Value with{Enabled=true});}
        foreach(var s in new[]{size,thickness,opacity,duration})s.ValueChanged+=(_,_)=>Update();color.Changed+=Update;
        foreach(var button in shape.Controls.Cast<RadioButton>().Concat(animation.Controls.Cast<RadioButton>()))button.CheckedChanged+=(_,_)=>Update();Update();
        var footer=new Panel{Dock=DockStyle.Bottom,Height=55};
        var reset=new Button{Name="resetClickSettings",Text=L.T("mouse.reset"),Size=new Size(100,36)};
        reset.Click+=(_,_)=>
        {
            var d=defaults??new();size.Value=d.Size;thickness.Value=d.Thickness;opacity.Value=100-d.Opacity;duration.Value=d.DurationMs;color.Value=Color.FromArgb(d.Red,d.Green,d.Blue);
            foreach(var b in shape.Controls.Cast<RadioButton>())b.Checked=(string)b.Tag! == d.Shape;
            foreach(var b in animation.Controls.Cast<RadioButton>())b.Checked=(string)b.Tag! == d.Animation;
            Update();
        };
        var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,Size=new Size(100,36)};var ok=new Button{Text=L.T("webcam.apply"),DialogResult=DialogResult.OK,Size=new Size(100,36)};
        void Arrange(){reset.Location=new Point(12,9);cancel.Location=new Point(footer.ClientSize.Width-108,9);ok.Location=new Point(cancel.Left-200,9);}footer.SizeChanged+=(_,_)=>Arrange();footer.Controls.AddRange([reset,ok,cancel]);Arrange();Controls.Add(footer);AcceptButton=ok;CancelButton=cancel;NumericInputBehavior.ChainEditors(panel);
    }
}
internal sealed class MouseEffectSample:Control
{
    MouseEffectOptions options=new();
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal MouseEffectOptions Options
    {
        get=>options;
        set{options=value;UpdateTimer();Invalidate();}
    }
    internal bool ClickOnly;
    readonly System.Windows.Forms.Timer timer=new(){Interval=30};long start=Stopwatch.GetTimestamp();int selectedButton=-1;
    internal MouseEffectSample()
    {
        DoubleBuffered=true;BackColor=Color.FromArgb(245,245,245);
        timer.Tick+=(_,_)=>{UpdateTimer();Invalidate();};
        VisibleChanged+=(_,_)=>UpdateTimer();
    }
    void UpdateTimer()
    {
        timer.Enabled=Visible&&(ClickOnly||selectedButton>=0&&
            MouseEffectRenderer.TryClick(Options.Click(selectedButton),start,Stopwatch.GetTimestamp(),out _,out _,out _));
    }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        selectedButton=e.Button switch{MouseButtons.Left=>0,MouseButtons.Right=>1,MouseButtons.Middle=>2,_=>-1};
        start=Stopwatch.GetTimestamp();UpdateTimer();Invalidate();
    }
    internal MouseEffectFrame PreviewFrame(long now)
    {
        var p=new Point(Width/2,Height/2);
        // Only the individual click editor repeats. The main Mouse tab waits for
        // an actual button press and always plays at the same cursor position.
        if(ClickOnly&&Stopwatch.GetElapsedTime(start,now).TotalMilliseconds>=Options.Click(0).DurationMs+500)start=now;
        int button=ClickOnly?0:selectedButton;
        MouseClick[] clicks=button>=0?[new(p,button,start)]:[];
        return new(p,Cursors.Arrow.Handle,true,clicks,now);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);TextRenderer.DrawText(e.Graphics,L.T(ClickOnly?"mouse.clickPreview":"mouse.preview"),Font,new Rectangle(4,8,Width-8,86),Color.DimGray,TextFormatFlags.HorizontalCenter|TextFormatFlags.WordBreak);
        MouseEffectRenderer.Draw(e.Graphics,Options,PreviewFrame(Stopwatch.GetTimestamp()),Point.Empty,!ClickOnly);
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
}
