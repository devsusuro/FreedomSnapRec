using System.Runtime.CompilerServices;
namespace FreedomSnapRec;
internal static class ThemeControlStyling
{
    sealed class Palette {internal AppTheme Theme=AppTheme.Default;}
    static readonly ConditionalWeakTable<Control,Palette> roots=new();
    static readonly ConditionalWeakTable<Control,State> states=new();
    sealed class CaptureState {internal bool Screenshot,Recording,NoRecording;}
    static readonly ConditionalWeakTable<ButtonBase,CaptureState> captures=new();
    internal static void RegisterCaptureButton(ButtonBase button,bool screenshot)
    {
        captures.GetOrCreateValue(button).Screenshot=screenshot;Apply(button);
    }
    internal static void SetRecordingButtonState(ButtonBase button,bool recording,bool noRecording=false)
    {
        var state=captures.GetOrCreateValue(button);state.Recording=recording;state.NoRecording=noRecording;Apply(button);button.Invalidate();
    }
    static bool IsCaptureButton(Control button)=>button is ButtonBase b&&captures.TryGetValue(b,out _);
    internal static Color CaptureBackground(CaptureButtonColors colors,bool screenshot,bool recording,bool enabled)=>screenshot
        ?enabled?colors.ScreenshotBackground:colors.ScreenshotDisabledBackground
        :!enabled?colors.RecordDisabledBackground:recording?colors.RecordActiveBackground:colors.RecordReadyBackground;
    internal static Color CaptureInk(CaptureButtonColors colors,bool screenshot,bool recording,bool enabled)=>screenshot
        ?enabled?colors.ScreenshotInk:colors.ScreenshotDisabledInk
        :!enabled?colors.RecordDisabledText:recording?colors.RecordActiveText:colors.RecordReadyText;
    static AppTheme current=AppTheme.Default;
    internal static void SetRoot(Control root,AppTheme theme)=>roots.GetOrCreateValue(root).Theme=theme;
    internal static void SetCurrent(AppTheme theme)=>current=theme;
    internal static AppTheme Theme(Control control)
    {
        for(Control? c=control;c is not null;c=c.Parent)if(roots.TryGetValue(c,out var palette))return palette.Theme;
        for(var owner=control.FindForm()?.Owner;owner is not null;owner=owner.Owner)if(roots.TryGetValue(owner,out var palette))return palette.Theme;
        return current;
    }
    internal static AppTheme Current=>current;
    internal static bool InTab(Control control)
    {
        for(Control? c=control;c is not null;c=c.Parent)if(c is TabPage)return true;return false;
    }
    internal static Color ToolbarInk(ButtonBase button)=>captures.TryGetValue(button,out var capture)
        ?CaptureInk(Theme(button).CaptureButtons,capture.Screenshot,capture.Recording,button.Enabled)
        :Theme(button).TopButtons.UseOriginal
        ?!button.Enabled?SystemColors.GrayText:button is SourceToggle toggle?toggle.Checked?Color.FromArgb(25,75,120):Color.DimGray:button is SettingsButton?Color.FromArgb(65,65,65):button.ForeColor
        :!button.Enabled?Theme(button).TopButtons.DisabledText:button is CheckBox{Checked:true}?Theme(button).TopButtons.OnText:Theme(button).TopButtons.OffText;
    internal static Color ToolbarBackground(ButtonBase button)=>captures.TryGetValue(button,out var capture)
        ?CaptureBackground(Theme(button).CaptureButtons,capture.Screenshot,capture.Recording,button.Enabled||capture.NoRecording)
        :!button.Enabled?Theme(button).TopButtons.DisabledBackground:button is CheckBox{Checked:true}?Theme(button).TopButtons.OnBackground:Theme(button).TopButtons.OffBackground;
    internal static void Apply(Control? control)
    {
        if(control is null)return;
        bool input=control is TextBox or UpDownBase;
        bool toolbar=control is ButtonBase&&AppButtonDrawing.IsMainToolbar(control);
        if(!input&&!toolbar&&control is not TabControl)return;
        var state=states.GetValue(control,c=>new State(c));
        var colors=Theme(control).ControlColors;
        if(input)
        {
            // Preserve the registration-failure signal while theming other key boxes.
            bool failure=control is HotkeyBox{HasRegistrationFailure:true};
            control.BackColor=failure?Color.FromArgb(255,158,62):control.Enabled?colors.InputBackground:colors.DisabledInputBackground;
            control.ForeColor=!control.Enabled?colors.DisabledInputText:control is HotkeyBox{IsCapturing:false,Value.Length:0}?colors.UnassignedHotkeyText:colors.InputText;
        }
        else if(toolbar&&control is ButtonBase button)
        {
            if(!IsCaptureButton(button)&&Theme(button).TopButtons.UseOriginal){state.RestoreToolbar(button);return;}
            state.ToolbarColored=true;button.BackColor=ToolbarBackground(button);button.ForeColor=ToolbarInk(button);button.UseVisualStyleBackColor=false;
        }
    }
    sealed class State
    {
        readonly Color originalBack,originalText;readonly bool originalVisual;
        internal bool ToolbarColored;
        internal void RestoreToolbar(ButtonBase button)
        {
            if(!ToolbarColored)return;ToolbarColored=false;button.BackColor=originalBack;button.ForeColor=originalText;button.UseVisualStyleBackColor=originalVisual;
        }
        internal State(Control control)
        {
            originalBack=control.BackColor;originalText=control.ForeColor;originalVisual=control is ButtonBase button&&button.UseVisualStyleBackColor;
            control.EnabledChanged+=(_,_)=>{Apply(control);control.Invalidate();};
            control.ParentChanged+=(_,_)=>{Apply(control);control.Invalidate();};
            if(control is ButtonBase top&&AppButtonDrawing.IsMainToolbar(top))top.Paint+=(_,e)=>
            {
                if(top.Enabled||(!IsCaptureButton(top)&&Theme(top).TopButtons.UseOriginal))return;
                AppButtonDrawing.PaintNativeDisabledContent(top,e.Graphics,ToolbarBackground(top),ToolbarInk(top));
                if(!captures.TryGetValue(top,out var state)||!state.NoRecording)return;
                using var slash=new Pen(Color.Yellow,Math.Max(2,top.ClientSize.Height/16f));
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.DrawLine(slash,3,top.ClientSize.Height-4,top.ClientSize.Width-4,3);
            };
            if(control is CheckBox check)check.CheckedChanged+=(_,_)=>{Apply(check);check.Invalidate();};
            if(control is TabControl tabs)
            {
                tabs.DrawMode=TabDrawMode.OwnerDrawFixed;tabs.DrawItem+=(_,e)=>DrawTab(tabs,e);
                tabs.SelectedIndexChanged+=(_,_)=>tabs.Invalidate();
            }
            if(control is TextBox text)
            {
                var window=new DisabledInputWindow(text);
                control.HandleCreated+=(_,_)=>window.Attach();control.HandleDestroyed+=(_,_)=>window.Detach();window.Attach();
            }
        }
    }
    static void DrawTab(TabControl tabs,DrawItemEventArgs e)
    {
        if(e.Index<0||e.Index>=tabs.TabCount)return;
        var colors=Theme(tabs).ControlColors;bool selected=tabs.SelectedIndex==e.Index;
        Color background=selected?colors.SelectedTabBackground:colors.TabBackground,ink=selected?colors.SelectedTabText:colors.TabText;
        using var fill=new SolidBrush(background);e.Graphics.FillRectangle(fill,e.Bounds);
        var flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine;
        if(tabs.RightToLeft==RightToLeft.Yes)flags|=TextFormatFlags.RightToLeft;
        TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,tabs.Font,e.Bounds,ink,flags);
        if((e.State&DrawItemState.Focus)!=0)ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(e.Bounds,-3,-3),ink,background);
    }
    // Windows hardcodes disabled edit text colors. Repaint only the edit client;
    // native borders and numeric spinner buttons retain their original geometry.
    sealed class DisabledInputWindow(TextBox text):NativeWindow
    {
        internal void Attach(){if(text.IsHandleCreated&&Handle!=text.Handle){Detach();AssignHandle(text.Handle);}}
        internal void Detach(){if(Handle!=IntPtr.Zero)ReleaseHandle();}
        protected override void WndProc(ref Message message)
        {
            base.WndProc(ref message);
            if(text.IsDisposed||text.Enabled||!text.IsHandleCreated)return;
            if(message.Msg==0xF){using var graphics=Graphics.FromHwnd(text.Handle);Paint(graphics);}
            else if(message.Msg==0x318&&message.WParam!=IntPtr.Zero){using var graphics=Graphics.FromHdc(message.WParam);Paint(graphics);}
        }
        void Paint(Graphics graphics)
        {
            var colors=Theme(text).ControlColors;using var fill=new SolidBrush(colors.DisabledInputBackground);graphics.FillRectangle(fill,text.ClientRectangle);
            string value=text.UseSystemPasswordChar?new string('*',text.TextLength):text.PasswordChar!='\0'?new string(text.PasswordChar,text.TextLength):text.Text;
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.PreserveGraphicsClipping;
            flags|=text.Multiline?TextFormatFlags.WordBreak:TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter;
            flags|=text.TextAlign==HorizontalAlignment.Right?TextFormatFlags.Right:text.TextAlign==HorizontalAlignment.Center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left;
            if(text.RightToLeft==RightToLeft.Yes)flags|=TextFormatFlags.RightToLeft;
            TextRenderer.DrawText(graphics,value,text.Font,text.ClientRectangle,colors.DisabledInputText,flags);
        }
    }
}
