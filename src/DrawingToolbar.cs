using System.Drawing.Drawing2D;
namespace FreedomSnapRec;

internal sealed class DrawingToolbar:Form
{
    internal static readonly Font HintFont=new("맑은 고딕",10,FontStyle.Regular,GraphicsUnit.Point);
    readonly DrawingController controller;readonly ToolTip hint=new(){AutoPopDelay=15000,ShowAlways=true,Active=false};
    readonly PassiveOverlaySurface hintSurface=new();readonly System.Windows.Forms.Timer hintTimer=new(){Interval=15000},hintDelayTimer=new(){Interval=ToolTip.HoverDelay};internal bool HintVisible=>hintSurface.Visible;internal IntPtr HintHandle=>HintVisible?hintSurface.Handle:IntPtr.Zero;Control? hintedControl;string hintedText="";Point? hintBlockedAt;bool strokeSelected;
    internal Func<Color,Color?>? ColorPicker;
    Color? SelectColor(Color current){SuppressHintsUntilPointerMoves();if(ColorPicker is not null)return ColorPicker(current);using var picker=new ColorDialog{Color=current,FullOpen=true};return picker.ShowDialog(this)==DialogResult.OK?picker.Color:null;}
    internal void ApplyPrimaryColor(Color color){if(controller.Tool==DrawingTool.Number)controller.Numbers=controller.Numbers with{Fill=color.ToArgb()};else controller.Style=controller.Style with{Color=color.ToArgb()};RefreshButtons();}
    internal ToolStripDropDown? ValuePopup;DrawingTool popupAnchorTool=DrawingTool.Width;DrawingToolButton? variantButton;bool excluded;readonly HashSet<ToolStripDropDown> valuePopups=[];
    internal readonly Dictionary<DrawingTool,DrawingToolButton> Buttons=new();
    readonly FlowLayoutPanel toolsPanel=new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(1,1,0,0)};
    internal int DesiredWidth=>35;
    internal int DesiredHeight=>17+toolsPanel.Padding.Vertical+toolsPanel.Controls.Cast<Control>().Sum(c=>c.Height+c.Margin.Vertical);
    internal Action? CloseRequested;
    internal readonly DrawingCloseButton CloseDrawing=new(){Size=new Size(16,15),TabStop=false};
    internal DrawingToolbar(DrawingController controller)
    {
        this.controller=controller;Text=L.T("draw.title");AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;ControlBox=false;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;Width=DesiredWidth;Height=DesiredHeight;
        var panel=toolsPanel;Controls.Add(panel);
        var header=new Panel{Dock=DockStyle.Top,Height=17};header.Controls.Add(CloseDrawing);Controls.Add(header);CloseDrawing.Anchor=AnchorStyles.Top|AnchorStyles.Left;CloseDrawing.Location=new Point(2,1);CloseDrawing.AccessibleName=L.T("draw.close");WireHint(CloseDrawing,L.T("draw.close"));CloseDrawing.Click+=(_,_)=>{CloseOptions();CloseRequested?.Invoke();};
        foreach(var tool in new[]{DrawingTool.Pointer,DrawingTool.Move,DrawingTool.Pencil,DrawingTool.Brush,DrawingTool.Line,DrawingTool.Arrow,DrawingTool.Rectangle,DrawingTool.Ellipse,DrawingTool.Number,DrawingTool.Text,DrawingTool.Eraser,DrawingTool.Undo,DrawingTool.Clear,DrawingTool.Color,DrawingTool.Width})
        {
            if(tool==DrawingTool.Color)panel.Controls.Add(new Panel{Height=5,Width=30,BackColor=Color.DarkGray,Margin=new Padding(1,4,1,4)});
            var button=new DrawingToolButton(tool){Width=32,Height=30,Margin=new Padding(1,1,0,1)};Buttons.Add(tool,button);
            if(tool==DrawingTool.Undo)
            {
                var historyRow=new FlowLayoutPanel{Size=new Size(32,30),WrapContents=false,Margin=new Padding(1,1,0,1),Padding=Padding.Empty};button.Width=16;button.Margin=Padding.Empty;historyRow.Controls.Add(button);
                var redo=new DrawingToolButton(DrawingTool.Redo){Width=16,Height=30,Margin=Padding.Empty};Buttons.Add(DrawingTool.Redo,redo);historyRow.Controls.Add(redo);panel.Controls.Add(historyRow);redo.Click+=(_,_)=>ActivateTool(DrawingTool.Redo);WireHint(redo,L.T("draw.historyHint"));
            }
            else panel.Controls.Add(button);
            button.Click+=(_,_)=>ActivateTool(tool);button.MouseEnter+=(_,_)=>{RefreshButtons();ShowHint(button);};button.MouseMove+=(_,_)=>HoverMoved(button);button.MouseLeave+=(_,_)=>HideHintOutside(button);button.MouseDown+=(_,_)=>SuppressHintsUntilPointerMoves();
        }
        panel.Controls[^1].Margin=new Padding(1,1,0,0);Height=DesiredHeight;
        foreach(var (tool,button) in Buttons)button.MouseUp+=(_,e)=>
        {
            if(e.Button!=MouseButtons.Right)return;controller.RaiseAreaWithToolbar();if(tool is DrawingTool.Pointer or DrawingTool.Move or DrawingTool.Undo or DrawingTool.Redo or DrawingTool.Clear or DrawingTool.Color){ValuePopup?.Close();return;}popupAnchorTool=tool;
            if(tool<=DrawingTool.Eraser)controller.Select(tool==DrawingTool.Eraser&&strokeSelected?DrawingTool.StrokeEraser:tool);
            ShowValue(DrawingTool.Width);
        };
        hintTimer.Tick+=(_,_)=>HideHint();hintDelayTimer.Tick+=(_,_)=>PresentHint();RefreshButtons();
    }
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x80|0x8000000;return p;}}
    internal void EnsureExcluded(){if(excluded)return;_=Handle;if(!Native.SetWindowDisplayAffinity(Handle,0x11))throw new System.ComponentModel.Win32Exception();excluded=true;}
    protected override void OnShown(EventArgs e){base.OnShown(e);EnsureExcluded();}
    void ActivateTool(DrawingTool tool)
    {
        try
        {
            controller.RaiseAreaWithToolbar();
            switch(tool)
            {
                case DrawingTool.Undo:controller.Input.CancelStroke();controller.Document.Undo();break;
                case DrawingTool.Redo:controller.Input.CancelStroke();controller.Document.Redo();break;
                case DrawingTool.Clear:controller.Input.CancelStroke();controller.Document.Clear();break;
                case DrawingTool.Color:
                {
                    if(SelectColor(Color.FromArgb(controller.Tool==DrawingTool.Number?controller.Numbers.Fill:controller.Style.Color)) is Color color)ApplyPrimaryColor(color);break;
                }
                case DrawingTool.Width:case DrawingTool.Transparency:popupAnchorTool=tool;ShowValue(tool);break;
                default:ValuePopup?.Close();controller.Select(tool==DrawingTool.Eraser&&strokeSelected?DrawingTool.StrokeEraser:tool);break;
            }
        }catch(Exception error){HelpService.ShowText(this,L.T("draw.title"),error.Message);}
        RefreshButtons();
    }
    void ShowValue(DrawingTool tool)
    {
        SuppressHintsUntilPointerMoves();ValuePopup?.Close();var popup=new DrawingSettingsPopup{AutoClose=false,Padding=new Padding(6)};ValuePopup=popup;valuePopups.Add(popup);
        var panel=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Font=PopupFonts.Font};
        DrawingNumberPreview? numberPreview=null;DrawingTextPreview? textPreview=null;
        void Label(string key)=>panel.Controls.Add(new Label{Text=L.T(key),AutoSize=true,MaximumSize=new Size(310,0)});
        void Slider(string key,string name,int value,int min,int max,Action<int> change)
        {
            Label(key);var row=new FlowLayoutPanel{Name=name+"Row",AutoSize=true,WrapContents=false,Margin=Padding.Empty};
            var number=new NumericUpDown{Name=name,Minimum=min,Maximum=max,Value=Math.Clamp(value,min,max),Width=72};
            var slider=new TrackBar{Name=name+"Slider",Minimum=min,Maximum=max,Value=(int)number.Value,TickStyle=TickStyle.None,Width=145,Height=30,AutoSize=false};
            slider.ValueChanged+=(_,_)=>number.Value=slider.Value;number.ValueChanged+=(_,_)=>{slider.Value=(int)number.Value;change((int)number.Value);numberPreview?.Invalidate();textPreview?.Invalidate();};row.Controls.Add(slider);row.Controls.Add(number);panel.Controls.Add(row);
        }
        void ColorOption(string key,string name,Color color,Action<Color> change)
        {
            bool textColor=name is "textColor" or "textBackground" or "textOutlineColor" or "textShadowColor";
            var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};
            Control title=textColor?new Label{Name=name,Text=L.T(key),AutoSize=true,Margin=new Padding(3,7,3,3)}:new Button{Name=name,Text=L.T(key),AutoSize=true,Height=34};
            Control preview=textColor?new Button{Name=name+"Preview",BackColor=color,FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,Cursor=Cursors.Hand,AccessibleName=L.T(key),Size=new Size(42,26),Margin=new Padding(8,5,3,3)}:new Panel{Name=name+"Preview",BackColor=color,BorderStyle=BorderStyle.FixedSingle,Size=new Size(42,26),Margin=new Padding(8,5,3,3)};
            void Select(){popup.AutoClose=false;try{if(SelectColor(preview.BackColor) is Color selected){preview.BackColor=selected;change(selected);numberPreview?.Invalidate();textPreview?.Invalidate();controller.Toolbar.RefreshButtons();}}finally{if(!popup.IsDisposed)popup.AutoClose=false;}}
            if(textColor)preview.Click+=(_,_)=>Select();else title.Click+=(_,_)=>Select();row.Controls.Add(title);row.Controls.Add(preview);panel.Controls.Add(row);
        }
        void Build()
        {
            panel.SuspendLayout();foreach(Control control in panel.Controls.Cast<Control>().ToArray())control.Dispose();panel.Controls.Clear();
            bool numbered=controller.Tool==DrawingTool.Number,textTool=controller.Tool==DrawingTool.Text,eraser=controller.Tool is DrawingTool.Eraser or DrawingTool.StrokeEraser;
            if(controller.Tool==DrawingTool.Eraser)Slider("draw.eraserSize","eraserSize",controller.Style.Width,1,200,v=>controller.Style=controller.Style with{Width=v});
            if(!textTool&&!numbered&&!eraser)Slider("draw.Width","lineWidth",controller.Style.Width,1,100,v=>controller.Style=controller.Style with{Width=v});
            if(textTool)Slider("text.size","fontSize",controller.Style.FontSize,8,200,v=>controller.Style=controller.Style with{FontSize=v});
            var resets=new FlowLayoutPanel{AutoSize=true,WrapContents=false};var one=new Button{Name="resetCurrent",Text=L.T("draw.resetCurrent"),Width=110,Height=50};var all=new Button{Name="resetAll",Text=L.T("draw.resetAll"),Width=110,Height=50,Margin=new Padding(12,3,3,3)};
            one.Click+=(_,_)=>{controller.ResetCurrent();Build();};all.Click+=(_,_)=>{controller.ResetAll();Build();};resets.Controls.Add(one);resets.Controls.Add(all);if(!textTool)panel.Controls.Add(resets);
            if(numbered)
            {
                Slider("draw.numberTextTransparency","numberTextTransparency",controller.Numbers.TextTransparency,0,100,v=>controller.Numbers=controller.Numbers with{TextTransparency=v});
                ColorOption("draw.numberText","numberTextColor",Color.FromArgb(controller.Numbers.Text),v=>controller.Numbers=controller.Numbers with{Text=v.ToArgb()});
                ColorOption("draw.numberFill","numberFillColor",Color.FromArgb(controller.Numbers.Fill),v=>controller.Numbers=controller.Numbers with{Fill=v.ToArgb()});
                Slider("draw.numberBackgroundTransparency","numberBackgroundTransparency",controller.Numbers.BackgroundTransparency,0,100,v=>controller.Numbers=controller.Numbers with{BackgroundTransparency=v});
                Slider("draw.numberBorderWidth","lineWidth",controller.Numbers.Border,0,20,v=>controller.Numbers=controller.Numbers with{Border=v});
                ColorOption("draw.numberBorderColor","numberBorderColor",Color.FromArgb(controller.Numbers.BorderColor),v=>controller.Numbers=controller.Numbers with{BorderColor=v.ToArgb()});
                Slider("draw.numberSize","numberSize",controller.Numbers.Size,12,200,v=>controller.Numbers=controller.Numbers with{Size=v});
                var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};var next=new NumericUpDown{Name="nextNumber",Minimum=1,Maximum=999999,Width=95,Value=controller.Numbers.Next};next.ValueChanged+=(_,_)=>controller.Numbers=controller.Numbers with{Next=(int)next.Value};row.Controls.Add(new Label{Text=L.T("draw.nextNumber"),AutoSize=true});row.Controls.Add(next);panel.Controls.Add(row);var resetNumber=new Button{Name="resetNumber",Text=L.T("draw.resetNumber"),AutoSize=true};resetNumber.Click+=(_,_)=>next.Value=1;panel.Controls.Add(resetNumber);
            }
            else
            {
                if(!eraser)Slider("draw.Transparency","transparency",controller.Style.Transparency,0,100,v=>controller.Style=controller.Style with{Transparency=v});
                if(controller.Tool==DrawingTool.StrokeEraser)Label("draw.strokeEraserHint");
                if(textTool)
                {
                    Label("text.font");
                    var font=new AppComboBox{Name="fontFamily",Width=230,DropDownStyle=ComboBoxStyle.DropDownList};using(var fonts=new System.Drawing.Text.InstalledFontCollection())font.Items.AddRange(fonts.Families.Select(f=>f.Name).Order().Cast<object>().ToArray());font.SelectedItem=controller.Style.FontFamily;panel.Controls.Add(font);font.SelectedIndexChanged+=(_,_)=>controller.Style=controller.Style with{FontFamily=font.Text};
                    var flags=new FlowLayoutPanel{AutoSize=true,WrapContents=false};foreach(var (flag,key,letter,shortcut) in new[]{(FontStyle.Bold,"draw.bold","B","Ctrl+B"),(FontStyle.Italic,"draw.italic","I","Ctrl+I"),(FontStyle.Underline,"draw.underline","U","Ctrl+U"),(FontStyle.Strikeout,"draw.strikeout","S","Ctrl+T")})
                    {
                        var face=new Font("Arial",12,flag);var box=new CheckBox{Name="font"+flag,Text=letter,Font=face,Appearance=Appearance.Button,Size=new Size(34,34),TextAlign=ContentAlignment.MiddleCenter,Checked=controller.Style.FontStyle.HasFlag(flag)};
                        box.Disposed+=(_,_)=>face.Dispose();box.CheckedChanged+=(_,_)=>controller.Style=controller.Style with{FontStyle=box.Checked?controller.Style.FontStyle|flag:controller.Style.FontStyle&~flag};flags.Controls.Add(box);WireHint(box,L.T(key)+" ("+shortcut+")");
                    }
                    panel.Controls.Add(flags);
                    ColorOption("draw.textColor","textColor",Color.FromArgb(controller.Style.Color),v=>controller.Style=controller.Style with{Color=v.ToArgb()});
                    ColorOption("draw.textBackground","textBackground",Color.FromArgb(controller.Style.TextBackground),v=>controller.Style=controller.Style with{TextBackground=v.ToArgb()});
                    var transparent=new CheckBox{Name="backgroundTransparent",Text=L.T("draw.backgroundTransparent"),Appearance=Appearance.Button,AutoSize=true,Checked=controller.Style.BackgroundTransparency==100};transparent.CheckedChanged+=(_,_)=>controller.Style=controller.Style with{BackgroundTransparency=transparent.Checked?100:0};panel.Controls.Add(transparent);
                    ColorOption("draw.textOutlineColor","textOutlineColor",Color.FromArgb(controller.Style.OutlineColor),v=>controller.Style=controller.Style with{OutlineColor=v.ToArgb()});
                    Slider("draw.textOutlineWidth","textOutlineWidth",controller.Style.OutlineWidth,0,12,v=>controller.Style=controller.Style with{OutlineWidth=v});
                    ColorOption("draw.textShadowColor","textShadowColor",Color.FromArgb(controller.Style.ShadowColor),v=>controller.Style=controller.Style with{ShadowColor=v.ToArgb()});
                    Slider("draw.textShadowOffset","textShadowOffset",controller.Style.ShadowOffset,0,20,v=>controller.Style=controller.Style with{ShadowOffset=v});
                    Slider("draw.textShadowTransparency","textShadowTransparency",controller.Style.ShadowTransparency,0,100,v=>controller.Style=controller.Style with{ShadowTransparency=v});
                }
            }
            if(textTool)
            {
                var first=panel.Controls.Find("textColor",true).Single().Parent!;var last=panel.Controls.Find("backgroundTransparent",true).Single();int a=panel.Controls.GetChildIndex(first),b=panel.Controls.GetChildIndex(last);
                var group=new FlowLayoutPanel{Name="textColorGroup",AutoSize=true,WrapContents=false,Margin=Padding.Empty};var left=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};
                foreach(var row in panel.Controls.Cast<Control>().Skip(a).Take(b-a+1).ToArray()){panel.Controls.Remove(row);left.Controls.Add(row);}textPreview=new DrawingTextPreview(()=>controller.Style){Name="textPreview",Size=new Size(160,160),Margin=new Padding(14,3,3,3)};group.Controls.Add(left);group.Controls.Add(textPreview);panel.Controls.Add(group);panel.Controls.SetChildIndex(group,a);panel.Controls.Add(resets);
            }
            if(numbered)
            {
                var first=panel.Controls.Find("numberTextColor",true).Single().Parent!;var last=panel.Controls.Find("numberBorderColor",true).Single().Parent!;int a=panel.Controls.GetChildIndex(first),b=panel.Controls.GetChildIndex(last);
                var group=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};var left=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty};var rows=panel.Controls.Cast<Control>().Skip(a).Take(b-a+1).ToArray();foreach(var row in rows){panel.Controls.Remove(row);left.Controls.Add(row);}numberPreview=new DrawingNumberPreview(()=>controller.Numbers){Name="numberPreview",Size=new Size(180,180),Margin=new Padding(14,3,3,3)};group.Controls.Add(left);group.Controls.Add(numberPreview);panel.Controls.Add(group);panel.Controls.SetChildIndex(group,a);
            }
            var close=new Button{Text=L.T("ui.110"),AutoSize=true,Name="closeDrawingSettings",Margin=new Padding(3,8,3,3)};close.Click+=(_,_)=>popup.Close();panel.Controls.Add(close);
            panel.ResumeLayout(true);
        }
        Build();
        var hostPanel=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty,Padding=Padding.Empty};
        if(DrawingEffects.SupportsDash(controller.Tool)||controller.Tool is DrawingTool.Eraser or DrawingTool.StrokeEraser)
        {
            bool eraser=controller.Tool is DrawingTool.Eraser or DrawingTool.StrokeEraser;var baseTool=eraser?DrawingTool.Eraser:controller.Tool;
            bool targetStroke=eraser&&controller.Tool!=DrawingTool.StrokeEraser,targetDash=!eraser&&!controller.Style.Dashed;
            variantButton=new DrawingToolButton(eraser?(targetStroke?DrawingTool.StrokeEraser:DrawingTool.Eraser):baseTool){Name="toolVariant",Dashed=targetDash,Size=new Size(36,34),Margin=new Padding(2,2,8,2)};hostPanel.Controls.Add(variantButton);
            WireHint(variantButton,L.T(eraser?(targetStroke?"draw.StrokeEraser":"draw.Eraser"):(targetDash?"draw.dashed":"draw.solid")));
            variantButton.Click+=(_,_)=>{if(eraser)controller.Select(targetStroke?DrawingTool.StrokeEraser:DrawingTool.Eraser);else{controller.Select(baseTool);controller.Style=controller.Style with{Dashed=targetDash};}RefreshButtons();popup.Close();};
        }
        hostPanel.Controls.Add(panel);popup.Items.Add(new ToolStripControlHost(hostPanel){Margin=Padding.Empty,Padding=Padding.Empty});
        popup.LocalCommand=key=>{if(controller.HandleHistoryKey(key))return true;if(controller.Tool!=DrawingTool.Text||!DrawingTextKeys.Toggle(controller.Style,key,out var next))return false;controller.Style=next;return true;};RefreshButtons();
        popup.Closed+=(_,_)=>
        {
            HideHint();if(ValuePopup==popup)ValuePopup=null;
            // ToolStrip still updates its native window after raising Closed.
            // Disposing inside that event can make Close recreate a disposed handle.
            if(!IsDisposed&&!Disposing&&IsHandleCreated)BeginInvoke(new Action(()=>{valuePopups.Remove(popup);popup.Dispose();}));
        };
        var button=Buttons.GetValueOrDefault(popupAnchorTool)??Buttons[tool];var anchor=button.PointToScreen(new Point(button.Width,0));var avoid=Bounds;bool clamping=false;
        void ClampFinal()
        {
            if(clamping||popup.IsDisposed)return;clamping=true;
            try
            {
                var work=DrawingSettingsPopup.WorkingArea(anchor);var safe=DrawingSettingsPopup.SafeBounds(work);var preferred=popup.GetPreferredSize(Size.Empty);
                int sideWidth=Math.Max(1,Math.Max(avoid.Left-safe.Left-4,safe.Right-avoid.Right-4));int chromeWidth=Math.Max(popup.Padding.Horizontal+2,preferred.Width-hostPanel.Width);
                if(preferred.Height>safe.Height-12||popup.Height>safe.Height-12||preferred.Width>sideWidth)
                {
                    int width=hostPanel.AutoSize?Math.Max(hostPanel.Width,preferred.Width)+SystemInformation.VerticalScrollBarWidth:hostPanel.Width;hostPanel.AutoSize=false;hostPanel.AutoScroll=true;hostPanel.Size=new Size(Math.Max(1,Math.Min(Math.Min(safe.Width-16,sideWidth-chromeWidth),width)),Math.Max(1,Math.Min(preferred.Height,safe.Height-24)));
                    var host=(ToolStripControlHost)popup.Items[0];host.AutoSize=false;host.Size=hostPanel.Size;popup.Size=popup.GetPreferredSize(Size.Empty);
                }
                var desired=OptionsLocation(anchor,popup.Size,work,avoid);
                if(variantButton is {IsDisposed:false} sideVariant&&sideVariant.Parent==hostPanel){int index=desired.X<avoid.Left?hostPanel.Controls.Count-1:0;if(hostPanel.Controls.GetChildIndex(sideVariant)!=index){hostPanel.Controls.SetChildIndex(sideVariant,index);hostPanel.PerformLayout();}var oldMargin=sideVariant.Margin;sideVariant.Margin=desired.X<avoid.Left?new Padding(8,oldMargin.Top,2,2):new Padding(2,oldMargin.Top,8,2);}
                if(popup.Location!=desired)popup.Location=desired;
                if(variantButton is {IsDisposed:false} variant&&variant.Parent==hostPanel)
                {
                    int top=Math.Clamp(button.PointToScreen(Point.Empty).Y-popup.Top,2,Math.Max(2,hostPanel.ClientSize.Height-variant.Height-4));var margin=popup.Left<avoid.Left?new Padding(8,top,2,2):new Padding(2,top,8,2);if(variant.Margin!=margin)variant.Margin=margin;
                }
            }
            finally{clamping=false;}
        }
        popup.ConfigurePlacement(anchor,ClampFinal);_=popup.Handle;if(!Native.SetWindowDisplayAffinity(popup.Handle,0x11)){popup.Dispose();throw new System.ComponentModel.Win32Exception();}
        popup.Opened+=(_,_)=>{ClampFinal();if(popup.IsHandleCreated)popup.BeginInvoke(new Action(ClampFinal));};popup.SizeChanged+=(_,_)=>ClampFinal();
        ClampFinal();popup.Show(OptionsLocation(anchor,popup.GetPreferredSize(Size.Empty),DrawingSettingsPopup.WorkingArea(anchor),avoid));ClampFinal();
    }
    internal static Point OptionsLocation(Point anchor,Size size,Rectangle work)
    {
        var safe=DrawingSettingsPopup.SafeBounds(work);return new(Math.Clamp(anchor.X,safe.Left,Math.Max(safe.Left,safe.Right-size.Width)),Math.Clamp(anchor.Y-60,safe.Top,Math.Max(safe.Top,safe.Bottom-size.Height)));
    }

    internal static Point OptionsLocation(Point anchor,Size size,Rectangle work,Rectangle avoid)
    {
        var safe=DrawingSettingsPopup.SafeBounds(work);var result=OptionsLocation(anchor,size,work);if(avoid.Right+4+size.Width<=safe.Right)result.X=avoid.Right+4;else if(avoid.Left-4-size.Width>=safe.Left)result.X=avoid.Left-4-size.Width;return result;
    }
    void HoverMoved(Control control){if(hintBlockedAt is null)return;ResumeHintAfterPointerMove(Cursor.Position);if(hintBlockedAt is null)ShowHint(control);}
    internal void SuppressHintsUntilPointerMoves(){HideHint();hintBlockedAt=Cursor.Position;}
    internal void ResumeHintAfterPointerMove(Point point){if(hintBlockedAt is Point blocked&&point!=blocked)hintBlockedAt=null;}
    void WireHint(Control control,string text){hint.SetToolTip(control,text);control.MouseEnter+=(_,_)=>ShowHint(control);control.MouseMove+=(_,_)=>HoverMoved(control);control.MouseLeave+=(_,_)=>HideHintOutside(control);control.MouseDown+=(_,_)=>SuppressHintsUntilPointerMoves();}
    internal void CloseOptions(){HideHint();foreach(var popup in valuePopups.ToArray())if(!popup.IsDisposed)popup.Close();}
    void HideHintOutside(Control control){if(!control.IsDisposed&&control.RectangleToScreen(control.ClientRectangle).Contains(Cursor.Position))return;HideHint();}
    internal void HideHint(){hintDelayTimer.Stop();hintTimer.Stop();hintSurface.Hide();hintedControl=null;hintedText="";}
    void ShowHint(Control button)
    {
        ResumeHintAfterPointerMove(Cursor.Position);if(hintBlockedAt is not null)return;string text=hint.GetToolTip(button)??"";if(hintedControl==button&&hintedText==text&&(HintVisible||hintDelayTimer.Enabled))return;HideHint();if(text.Length==0)return;hintedControl=button;hintedText=text;hintDelayTimer.Start();
    }
    void PresentHint()
    {
        hintDelayTimer.Stop();var button=hintedControl;if(button is null||button.IsDisposed||!button.Visible||!button.Enabled||hintBlockedAt is not null||!button.RectangleToScreen(button.ClientRectangle).Contains(Cursor.Position)){HideHint();return;}string text=hintedText;
        var measured=TextRenderer.MeasureText(text,HintFont,new Size(320,0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);var size=new Size(measured.Width+14,measured.Height+12);var image=new Bitmap(size.Width,size.Height);
        using(var g=Graphics.FromImage(image)){g.Clear(SystemColors.Info);g.DrawRectangle(Pens.Gray,0,0,size.Width-1,size.Height-1);TextRenderer.DrawText(g,text,HintFont,new Rectangle(7,6,measured.Width,measured.Height),SystemColors.InfoText,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);}
        var work=Screen.FromControl(button).WorkingArea;var anchor=button.PointToScreen(new Point(button.Width+6,Buttons[DrawingTool.Pencil].Height));var bounds=TooltipPlacement.Fit(anchor,size,work);
        hintSurface.Present(image,new Region(new Rectangle(Point.Empty,size)),bounds,100);hintTimer.Start();
    }
    protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(!Visible)CloseOptions();}
    internal void RefreshButtons()
    {
        CloseDrawing.AccessibleName=L.T("draw.close");hint.SetToolTip(CloseDrawing,CloseDrawing.AccessibleName);
        if(variantButton is {IsDisposed:false}){variantButton.Selected=false;variantButton.Invalidate();}
        if(ValuePopup is {IsDisposed:false})foreach(var flag in new[]{FontStyle.Bold,FontStyle.Italic,FontStyle.Underline,FontStyle.Strikeout})foreach(var host in ValuePopup.Items.OfType<ToolStripControlHost>())if(host.Control.Controls.Find("font"+flag,true).FirstOrDefault() is CheckBox box)box.Checked=controller.Style.FontStyle.HasFlag(flag);
        if(ValuePopup is {IsDisposed:false})foreach(var host in ValuePopup.Items.OfType<ToolStripControlHost>())
        {
            if(host.Control.Controls.Find("backgroundTransparent",true).FirstOrDefault() is CheckBox transparent)transparent.Checked=controller.Style.BackgroundTransparency==100;
            foreach(var (name,color) in new[]{("textColorPreview",controller.Style.Color),("textBackgroundPreview",controller.Style.TextBackground),("textOutlineColorPreview",controller.Style.OutlineColor),("textShadowColorPreview",controller.Style.ShadowColor)})
                foreach(var swatch in host.Control.Controls.Find(name,true))if(swatch.BackColor.ToArgb()!=color)swatch.BackColor=Color.FromArgb(color);
            foreach(var preview in host.Control.Controls.Find("textPreview",true))preview.Invalidate();
        }
        if(controller.Tool==DrawingTool.StrokeEraser)strokeSelected=true;else if(controller.Tool==DrawingTool.Eraser)strokeSelected=false;
        foreach(var (tool,button) in Buttons)
        {
            button.GlyphTool=tool==DrawingTool.Eraser&&strokeSelected?DrawingTool.StrokeEraser:tool;button.Dashed=DrawingEffects.SupportsDash(tool)&&controller.StyleFor(tool).Dashed;button.Selected=tool==controller.Tool||tool==DrawingTool.Eraser&&controller.Tool==DrawingTool.StrokeEraser;button.Ink=Color.FromArgb(controller.Tool==DrawingTool.Number?controller.Numbers.Fill:controller.Style.Color);button.AccessibleName=L.T(tool==DrawingTool.Width?"draw.options":"draw."+button.GlyphTool);
            string text=tool is DrawingTool.Undo or DrawingTool.Redo?L.T("draw.historyHint"):tool==DrawingTool.Width?L.T("draw.optionsHint"):button.AccessibleName;if(button.Dashed)text=L.T("draw.dashed")+" — "+text;
            if(tool==DrawingTool.Text)text+="\n"+L.T("draw.textInputHint");
            if(tool==DrawingTool.Pointer)text+="\n"+L.T("draw.pointerHint")+"\n"+L.T("draw.escapeHint");hint.SetToolTip(button,text);button.Invalidate();
            if(tool==DrawingTool.Clear&&controller.ClearShortcut.Length>0)hint.SetToolTip(button,text+" ("+controller.ClearShortcut.Replace("Delete","Del")+")");
        }
    }
    protected override void Dispose(bool disposing){if(disposing){HideHint();hintDelayTimer.Dispose();hintTimer.Dispose();hintSurface.Dispose();foreach(var popup in valuePopups.ToArray())popup.Dispose();valuePopups.Clear();hint.Dispose();}base.Dispose(disposing);}
}
internal sealed class DrawingCloseButton:Button
{
    protected override void OnPaint(PaintEventArgs e){e.Graphics.Clear(SystemColors.Control);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using var pen=new Pen(Color.Black,1.5f);e.Graphics.DrawLine(pen,4,3,11,10);e.Graphics.DrawLine(pen,11,3,4,10);}
}
internal sealed class DrawingToolButton(DrawingTool tool):Button
{
    internal DrawingTool GlyphTool=tool;internal bool Selected,Dashed;internal Color Ink=Color.Red;
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Selected?Color.FromArgb(125,180,235):SystemColors.Control);using var border=new Pen(Selected?Color.SteelBlue:Color.Gray);e.Graphics.DrawRectangle(border,0,0,Width-1,Height-1);
        var state=e.Graphics.Save();float scale=Width<28?(Width-2)/28f:1;e.Graphics.TranslateTransform((Width-28*scale)/2f,(Height-28*scale)/2f);e.Graphics.ScaleTransform(scale,scale);Glyph(e.Graphics,GlyphTool,Ink,Dashed);e.Graphics.Restore(state);
    }
    internal static void Glyph(Graphics g,DrawingTool tool,Color ink,bool dashed=false)
    {
        g.SmoothingMode=SmoothingMode.AntiAlias;using var pen=new Pen(Color.FromArgb(40,40,40),2){StartCap=LineCap.Round,EndCap=LineCap.Round};using var brush=new SolidBrush(ink);if(dashed&&DrawingEffects.SupportsDash(tool))pen.DashStyle=DashStyle.Dash;
        switch(tool)
        {
            case DrawingTool.Pointer:g.FillPolygon(Brushes.Black,[new Point(7,3),new(7,23),new(13,17),new(18,25),new(21,23),new(16,15),new(25,15)]);break;
            case DrawingTool.Move:g.DrawLine(pen,3,14,25,14);g.DrawLine(pen,14,3,14,25);g.DrawLines(pen,[new Point(7,10),new(3,14),new(7,18)]);g.DrawLines(pen,[new Point(21,10),new(25,14),new(21,18)]);g.DrawLines(pen,[new Point(10,7),new(14,3),new(18,7)]);g.DrawLines(pen,[new Point(10,21),new(14,25),new(18,21)]);break;
            case DrawingTool.Pencil:
                g.DrawPolygon(pen,[new Point(5,19),new(19,5),new(25,11),new(11,25)]);g.DrawPolygon(pen,[new Point(5,19),new(11,25),new(2,28)]);break;
            case DrawingTool.Brush:
                g.FillPolygon(Brushes.Yellow,[new Point(8,17),new(20,3),new(26,9),new(14,23)]);g.DrawPolygon(pen,[new Point(8,17),new(20,3),new(26,9),new(14,23)]);
                using(var tip=new GraphicsPath()){tip.AddBezier(8,17,0,20,2,28,8,27);tip.AddBezier(8,27,12,27,15,24,14,23);tip.CloseFigure();g.FillPath(Brushes.Yellow,tip);g.DrawPath(pen,tip);}g.DrawLine(pen,4,23,8,19);g.DrawLine(pen,7,26,12,21);break;
            case DrawingTool.Line:g.DrawLine(pen,5,23,23,5);break;
            case DrawingTool.Arrow:g.DrawLine(pen,5,23,23,5);g.DrawLines(pen,[new Point(13,5),new(23,5),new(23,15)]);break;
            case DrawingTool.Rectangle:g.DrawRectangle(pen,4,6,20,16);break;
            case DrawingTool.Ellipse:g.DrawEllipse(pen,3,6,22,16);break;
            case DrawingTool.Number:g.DrawEllipse(pen,3,3,22,22);using(var font=new Font("Arial",14,FontStyle.Bold,GraphicsUnit.Pixel))g.DrawString("1",font,Brushes.Black,9,6);break;
            case DrawingTool.Text:g.DrawLine(pen,5,5,23,5);g.DrawLine(pen,14,5,14,24);g.DrawLine(pen,5,5,5,9);g.DrawLine(pen,23,5,23,9);break;
            case DrawingTool.StrokeEraser:g.DrawLine(pen,2,26,26,26);goto case DrawingTool.Eraser;
            case DrawingTool.Eraser:g.DrawPolygon(pen,[new Point(3,16),new(15,4),new(25,14),new(13,26)]);g.DrawLine(pen,8,11,18,21);break;
            case DrawingTool.Redo:var redoState=g.Save();g.TranslateTransform(28,0);g.ScaleTransform(-1,1);Glyph(g,DrawingTool.Undo,ink);g.Restore(redoState);break;
            case DrawingTool.Undo:g.DrawArc(pen,5,7,19,16,210,300);g.DrawLines(pen,[new Point(4,3),new(4,12),new(13,12)]);break;
            case DrawingTool.Clear:g.DrawRectangle(pen,8,8,14,16);g.DrawLine(pen,5,6,25,6);g.DrawLine(pen,12,3,18,3);g.DrawLine(pen,12,12,12,20);g.DrawLine(pen,18,12,18,20);break;
            case DrawingTool.Color:g.FillRectangle(brush,4,4,20,20);g.DrawRectangle(pen,4,4,20,20);break;
            case DrawingTool.Width:g.DrawLine(pen,4,6,24,6);pen.Width=4;g.DrawLine(pen,4,14,24,14);pen.Width=6;g.DrawLine(pen,4,23,24,23);break;
            case DrawingTool.Transparency:g.FillRectangle(Brushes.White,3,4,22,21);g.FillRectangle(Brushes.Gray,3,4,11,10);g.FillRectangle(Brushes.Gray,14,14,11,11);using(var alpha=new SolidBrush(Color.FromArgb(130,ink)))g.FillEllipse(alpha,5,5,18,18);break;
        }
    }
}

internal sealed class DrawingTextForm:Form
{
    readonly TextBox content=new(){Multiline=true,AcceptsReturn=true,Width=400,Height=100,MaxLength=4096};readonly NumericUpDown size=new(){Minimum=8,Maximum=200,Width=80};readonly ComboBox family=new AppComboBox(){Width=280,DropDownStyle=ComboBoxStyle.DropDownList};readonly DrawingStyle original;
    internal string Value=>content.Text.ReplaceLineEndings("\n");internal DrawingStyle Style=>original with{FontSize=(int)size.Value,FontFamily=family.SelectedItem?.ToString()??"Arial"};
    internal DrawingTextForm(string text,DrawingStyle style)
    {
        original=style;Text=L.T("draw.Text");Font=PopupFonts.Font;StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(440,240);FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;ShowInTaskbar=false;
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),FlowDirection=FlowDirection.TopDown,WrapContents=false};Controls.Add(panel);content.Text=text.ReplaceLineEndings(Environment.NewLine);panel.Controls.Add(content);
        using(var fonts=new System.Drawing.Text.InstalledFontCollection())family.Items.AddRange(fonts.Families.Select(f=>f.Name).Order().Cast<object>().ToArray());family.SelectedItem=style.FontFamily;if(family.SelectedIndex<0)family.SelectedItem="Arial";size.Value=style.FontSize;
        var row=new FlowLayoutPanel{AutoSize=true};row.Controls.Add(family);row.Controls.Add(size);panel.Controls.Add(row);
        var ok=new Button{Text=L.T("webcam.apply"),DialogResult=DialogResult.OK,Width=100,Height=34};var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,Width=100,Height=34};var footer=new FlowLayoutPanel{AutoSize=true};footer.Controls.Add(ok);footer.Controls.Add(new Panel{Width=100});footer.Controls.Add(cancel);panel.Controls.Add(footer);AcceptButton=ok;CancelButton=cancel;
    }
}
internal sealed class DrawingNumberForm:Form
{
    readonly NumericUpDown next=new(){Minimum=1,Maximum=999999,Width=100},size=new(){Minimum=12,Maximum=200,Width=100},border=new(){Minimum=0,Maximum=20,Width=100};readonly RgbEditor fill=new(),text=new(),borderColor=new();
    readonly CheckBox transparent=new(){AutoSize=true},showBorder=new(){AutoSize=true};readonly NumericUpDown backgroundTransparency=new(){Minimum=0,Maximum=100,Width=100},textTransparency=new(){Minimum=0,Maximum=100,Width=100};
    internal DrawingNumbers Value=>new((int)next.Value,(int)size.Value,fill.Value.ToArgb(),text.Value.ToArgb(),(int)border.Value,false,(int)backgroundTransparency.Value,(int)textTransparency.Value,true,borderColor.Value.ToArgb());
    internal DrawingNumberForm(DrawingNumbers value)
    {
        Text=L.T("draw.numberSettings");Font=PopupFonts.Font;StartPosition=FormStartPosition.CenterParent;ClientSize=new Size(550,535);FormBorderStyle=FormBorderStyle.FixedDialog;ShowInTaskbar=false;MaximizeBox=false;MinimizeBox=false;
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),FlowDirection=FlowDirection.TopDown,WrapContents=false};Controls.Add(panel);
        next.Value=value.Next;size.Value=value.Size;border.Value=value.Border;backgroundTransparency.Value=value.BackgroundTransparency;textTransparency.Value=value.TextTransparency;showBorder.Text=L.T("draw.numberShowBorder");showBorder.Checked=true;borderColor.Value=Color.FromArgb(value.BorderColor);fill.Value=Color.FromArgb(value.Fill);text.Value=Color.FromArgb(value.Text);
        void Row(string key,Control control){var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};row.Controls.Add(new Label{Text=L.T(key),Width=160,Height=34,TextAlign=ContentAlignment.MiddleLeft});row.Controls.Add(control);panel.Controls.Add(row);}
        Row("draw.nextNumber",next);Row("draw.numberSize",size);Row("draw.numberBorder",border);
        Row("draw.numberFill",fill);Row("draw.numberBackgroundTransparency",backgroundTransparency);Row("draw.numberText",text);Row("draw.numberTextTransparency",textTransparency);Row("draw.numberBorderColor",borderColor);
        var reset=new Button{Text=L.T("draw.resetNumber"),AutoSize=true};reset.Click+=(_,_)=>next.Value=1;panel.Controls.Add(reset);
        var row=new FlowLayoutPanel{AutoSize=true};var ok=new Button{Text=L.T("webcam.apply"),DialogResult=DialogResult.OK,Width=100,Height=34};var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,Width=100,Height=34};row.Controls.Add(ok);row.Controls.Add(new Panel{Width=100});row.Controls.Add(cancel);panel.Controls.Add(row);AcceptButton=ok;CancelButton=cancel;
    }
}
