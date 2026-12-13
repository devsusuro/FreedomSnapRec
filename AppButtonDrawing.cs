using System.Runtime.CompilerServices;
namespace FreedomSnapRec;

// Paint existing ButtonBase controls without changing their input, accessibility,
// dialog result, AutoSize or checked-state behavior. No overlay windows or timers.
internal sealed class AppButtonDrawing:IMessageFilter
{
    sealed class Palette { internal TrialButtonColors Colors=TrialButtonColors.Default; }
    sealed class ButtonMode {internal bool Custom;}
    static readonly ConditionalWeakTable<Control,ButtonMode> modes=new();
    static bool customDefault=false;
    internal static void SetDrawingMode(Control root,bool custom)=>modes.GetOrCreateValue(root).Custom=custom;
    internal static void SetDefaultDrawingMode(bool custom)=>customDefault=custom;
    internal static bool UseCustom(Control control)
    {
        for(Control? c=control;c is not null;c=c.Parent)if(modes.TryGetValue(c,out var mode))return mode.Custom;
        for(var owner=control.FindForm()?.Owner;owner is not null;owner=owner.Owner)if(modes.TryGetValue(owner,out var mode))return mode.Custom;
        return customDefault;
    }
    sealed class State
    {
        internal bool Mouse,Keyboard;
        internal State(ButtonBase button)
        {
            if(button.FlatStyle==FlatStyle.System)button.FlatStyle=FlatStyle.Standard;
            button.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left){Mouse=true;button.Invalidate();}};
            button.MouseUp+=(_,_)=>{Mouse=false;button.Invalidate();};
            button.MouseLeave+=(_,_)=>{Mouse=false;button.Invalidate();};
            button.MouseCaptureChanged+=(_,_)=>{if(!button.Capture){Mouse=false;button.Invalidate();}};
            button.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Space){Keyboard=true;button.Invalidate();}};
            button.KeyUp+=(_,e)=>{if(e.KeyCode==Keys.Space){Keyboard=false;button.Invalidate();}};
            button.LostFocus+=(_,_)=>{Mouse=Keyboard=false;button.Invalidate();};
            button.EnabledChanged+=(_,_)=>{Mouse=Keyboard=false;ApplyNativeColors(button);button.Invalidate();};
            if(button is CheckBox check)check.CheckedChanged+=(_,_)=>{ApplyNativeColors(button);button.Invalidate();};
            if(button is RadioButton radio)radio.CheckedChanged+=(_,_)=>{ApplyNativeColors(button);button.Invalidate();};
            // Classes with their own glyph painting draw the shared face themselves.
            if(button is not (HelpButton or SourceToggle or AreaCaptionButton or DrawingCloseButton or DrawingToolButton or WebcamPositionButton or TrialStartMinimizedButton))
                button.Paint+=(_,e)=>PaintContent(button,e.Graphics);
        }
    }
    static readonly ConditionalWeakTable<Control,Palette> roots=new();
    static readonly ConditionalWeakTable<Control,object> originalRoots=new();
    internal static void PreserveOriginal(Control root)=>originalRoots.GetValue(root,_=>new object());
    internal static bool IsMainToolbar(Control control)
    {
        for(Control? c=control;c is not null;c=c.Parent)if(originalRoots.TryGetValue(c,out _))return true;return false;
    }
    static bool UsesOriginal(Control control)
    {
        if(control is ColorSwatchButton or AreaCaptionButton or DrawingToolButton or DrawingCloseButton)return true;
        for(Control? c=control;c is not null;c=c.Parent)if(originalRoots.TryGetValue(c,out _))return true;
        return false;
    }
    static readonly ConditionalWeakTable<ButtonBase,State> states=new();
    static TrialButtonColors current=TrialButtonColors.Default;
    internal static void SetCurrent(TrialButtonColors colors)
    {
        if(current==colors)return;current=colors;
        foreach(Form form in Application.OpenForms)form.Invalidate(true);
    }
    internal static void SetRoot(Control root,TrialButtonColors colors)=>roots.GetOrCreateValue(root).Colors=colors;
    internal static TrialButtonColors Colors(Control control)
    {
        for(Control? c=control;c is not null;c=c.Parent)if(roots.TryGetValue(c,out var palette))return palette.Colors;
        for(var owner=control.FindForm()?.Owner;owner is not null;owner=owner.Owner)if(roots.TryGetValue(owner,out var palette))return palette.Colors;
        return current;
    }
    static bool Supported(ButtonBase button)=>button is Button or CheckBox{Appearance:Appearance.Button} or RadioButton{Appearance:Appearance.Button} or WebcamPositionButton;
    internal static void Attach(Control? control)
    {
        if(control is ButtonBase button&&!UsesOriginal(button)&&Supported(button)){states.GetValue(button,b=>new State(b));ApplyNativeColors(button);}
    }
    static void ApplyNativeColors(ButtonBase button)
    {
        if(UseCustom(button)||UsesOriginal(button)||button is HelpButton)return;
        var colors=Colors(button);bool on=Selected(button);
        button.BackColor=!button.Enabled?colors.DisabledBackground:on?colors.OnBackground:colors.OffBackground;
        button.ForeColor=!button.Enabled?colors.DisabledText:on?colors.OnText:colors.OffText;
        button.UseVisualStyleBackColor=false;
    }
    static bool Selected(ButtonBase button)=>button switch{CheckBox c=>c.Checked,RadioButton r=>r.Checked,AreaCaptionButton a=>a.Active,DrawingToolButton d=>d.Selected,_=>false};
    internal static Color Ink(ButtonBase button,bool? selected=null)
    {
        var colors=Colors(button);return !button.Enabled?colors.DisabledText:(selected??Selected(button))?colors.OnText:colors.OffText;
    }
    internal static bool Face(ButtonBase button,Graphics graphics,bool? selected=null)
    {
        Attach(button);var colors=Colors(button);bool on=selected??Selected(button);
        bool down=on||button.Enabled&&states.TryGetValue(button,out var state)&&(state.Mouse||state.Keyboard);
        Color body=!button.Enabled?colors.DisabledBackground:on?colors.OnBackground:colors.OffBackground;
        Color shade=button.Enabled?colors.Shadow:colors.DisabledShadow,edge=button.Enabled?colors.Border:colors.DisabledBorder;
        using var background=new SolidBrush(button.Parent?.BackColor??SystemColors.Control);
        graphics.FillRectangle(background,button.ClientRectangle);
        if(button.Width<4||button.Height<4)return down;
        using var fill=new SolidBrush(body);using var shadow=new SolidBrush(shade);using var outline=new Pen(edge);
        if(down)
        {
            graphics.FillRectangle(fill,button.ClientRectangle);graphics.DrawRectangle(outline,0,0,button.Width-1,button.Height-1);
            graphics.FillRectangle(shadow,1,1,button.Width-2,1);graphics.FillRectangle(shadow,1,1,1,button.Height-2);
        }
        else
        {
            graphics.FillRectangle(shadow,1,1,button.Width-1,button.Height-1);graphics.FillRectangle(fill,0,0,button.Width-1,button.Height-1);
            graphics.DrawRectangle(outline,0,0,button.Width-2,button.Height-2);
        }
        return down;
    }
    static void PaintContent(ButtonBase button,Graphics graphics)
    {
        if(UsesOriginal(button))return;
        if(!UseCustom(button)){if(!button.Enabled){var colors=Colors(button);PaintNativeDisabledContent(button,graphics,colors.DisabledBackground,colors.DisabledText);}return;}
        bool down=Face(button,graphics);DrawContent(button,graphics,down,Ink(button),Colors(button).DisabledBackground);
    }
    internal static void PaintNativeDisabledContent(ButtonBase button,Graphics graphics,Color background,Color ink)
    {
        // Keep the Windows frame; only replace the disabled client fill/text that
        // the native adapter otherwise forces to system gray.
        var face=Rectangle.Inflate(button.ClientRectangle,-3,-3);if(face.Width<=0||face.Height<=0)return;
        using var fill=new SolidBrush(background);graphics.FillRectangle(fill,face);DrawContent(button,graphics,false,ink,background);
    }
    internal static void PaintNativeFormatContent(ContainerFormatButton button,Graphics graphics)
    {
        // Preserve the native border; replace only its padded text face.
        Attach(button);var face=Rectangle.Inflate(button.ClientRectangle,-3,-3);if(face.Width<=0||face.Height<=0)return;
        using var fill=new SolidBrush(button.BackColor);graphics.FillRectangle(fill,face);
        bool down=Selected(button)||button.Enabled&&states.TryGetValue(button,out var state)&&(state.Mouse||state.Keyboard);
        DrawContent(button,graphics,down,Ink(button),button.BackColor);
    }
    static void DrawContent(ButtonBase button,Graphics graphics,bool down,Color ink,Color disabledBackground)
    {
        bool compactText=button is ContainerFormatButton;
        int pad=compactText?2:button.Width<30?1:4;
        var bounds=Rectangle.Inflate(button.ClientRectangle,-pad,-2);if(down)bounds.Offset(1,1);
        bounds=Rectangle.FromLTRB(bounds.Left+button.Padding.Left,bounds.Top+button.Padding.Top,bounds.Right-button.Padding.Right,bounds.Bottom-button.Padding.Bottom);
        if(button.Image is Image image)
        {
            int x=button.ImageAlign is ContentAlignment.TopLeft or ContentAlignment.MiddleLeft or ContentAlignment.BottomLeft?bounds.Left:button.ImageAlign is ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight?bounds.Right-image.Width:bounds.Left+(bounds.Width-image.Width)/2;
            int y=button.ImageAlign is ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight?bounds.Top:button.ImageAlign is ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight?bounds.Bottom-image.Height:bounds.Top+(bounds.Height-image.Height)/2;
            if(button.Text.Length>0&&button.TextImageRelation==TextImageRelation.ImageBeforeText){x=bounds.Left;bounds.X+=image.Width+3;bounds.Width=Math.Max(0,bounds.Width-image.Width-3);}
            else if(button.Text.Length>0&&button.TextImageRelation==TextImageRelation.TextBeforeImage){x=bounds.Right-image.Width;bounds.Width=Math.Max(0,bounds.Width-image.Width-3);}
            else if(button.Text.Length>0&&button.TextImageRelation==TextImageRelation.ImageAboveText){y=bounds.Top;bounds.Y+=image.Height+2;bounds.Height=Math.Max(0,bounds.Height-image.Height-2);}
            else if(button.Text.Length>0&&button.TextImageRelation==TextImageRelation.TextAboveImage){y=bounds.Bottom-image.Height;bounds.Height=Math.Max(0,bounds.Height-image.Height-2);}
            if(button.Enabled||button is SettingsButton)graphics.DrawImage(image,x,y,image.Width,image.Height);else ControlPaint.DrawImageDisabled(graphics,image,x,y,disabledBackground);
        }
        var flags=(compactText?TextFormatFlags.SingleLine|TextFormatFlags.NoPadding:button.AutoEllipsis?TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine:TextFormatFlags.WordBreak)|TextFormatFlags.PreserveGraphicsClipping;
        flags|=button.TextAlign is ContentAlignment.TopLeft or ContentAlignment.MiddleLeft or ContentAlignment.BottomLeft?TextFormatFlags.Left:button.TextAlign is ContentAlignment.TopRight or ContentAlignment.MiddleRight or ContentAlignment.BottomRight?TextFormatFlags.Right:TextFormatFlags.HorizontalCenter;
        flags|=button.TextAlign is ContentAlignment.TopLeft or ContentAlignment.TopCenter or ContentAlignment.TopRight?TextFormatFlags.Top:button.TextAlign is ContentAlignment.BottomLeft or ContentAlignment.BottomCenter or ContentAlignment.BottomRight?TextFormatFlags.Bottom:TextFormatFlags.VerticalCenter;
        if(!button.UseMnemonic)flags|=TextFormatFlags.NoPrefix;
        if(button.RightToLeft==RightToLeft.Yes)flags|=TextFormatFlags.RightToLeft;
        TextRenderer.DrawText(graphics,button.Text,button.Font,bounds,ink,flags);
    }
    public bool PreFilterMessage(ref Message message)
    {
        if(NotificationForm.FilterDismissKey(ref message))return true;
        // Also covers buttons hosted in ToolStrip drop-down panels, and controls
        // created after the containing form was themed, before their first paint.
        if(message.Msg is 0xF or 0x318){var control=Control.FromHandle(message.HWnd);Attach(control);ThemeControlStyling.Apply(control);}
        if(message.Msg==0x100&&(Keys)(int)message.WParam==Keys.Enter&&Control.ModifierKeys==Keys.None)
        {
            var target=Control.FromChildHandle(message.HWnd);
            if(target?.FindForm() is Form advanced&&(AdvancedRecordingDraft.IsAdvancedForm(advanced)||MainForm.IsQpModeDialog(advanced)))
            {
                // A closed combo, spinner, Reset or help button must not steal Apply.
                // An open combo still owns Enter to accept its highlighted item.
                if(AdvancedRecordingDraft.HasOpenCombo(advanced))return false;
                if((message.LParam.ToInt64()&(1L<<30))==0&&advanced.AcceptButton is Button apply&&apply.Enabled)
                {apply.Focus();apply.PerformClick();}
                return true;
            }
            // A focused native button ordinarily takes Enter for itself, overriding
            // AcceptButton. Only the two settings forms opt into Save here.
            if(target is ButtonBase&&target.FindForm() is Form form&&form is EncoderSettingsForm or ThemeButtonEditor)
            {
                if(form.AcceptButton is Button save&&save.Enabled){save.Focus();save.PerformClick();}
                return true;
            }
        }
        return false;
    }
}

