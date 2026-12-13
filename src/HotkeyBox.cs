using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed class HotkeyBox : TextBox
{
    string previous="",value="";bool capturing,completing;
    Control? fontParent;
    Font? shortcutFont,shortcutBaseFont;
    ToolTip? overflowHint;
    int logicalMinimumWidth;
    Func<int>? maximumAssignedWidth;
    [ThreadStatic]static int focusCaptureSuppression;
    sealed class FocusCaptureGuard:IDisposable
    {
        bool disposed;
        public FocusCaptureGuard(){focusCaptureSuppression++;}
        public void Dispose(){if(disposed)return;disposed=true;focusCaptureSuppression--;}
    }
    internal static IDisposable SuppressFocusCapture()=>new FocusCaptureGuard();
    Color normalBackColor;bool registrationFailed;
    public event Action<bool>? CaptureChanged;
    public event Action? ValueCommitted;
    [DllImport("user32.dll")]static extern bool HideCaret(IntPtr window);
    public HotkeyBox(string initial)
    {
        ReadOnly=true;normalBackColor=BackColor;ShortcutsEnabled=false;SetShortcut(initial);
        Enter+=(s,e)=>{if(CaptureOnFocus)BeginCapture();else if(IsHandleCreated)HideCaret(Handle);};Leave+=(s,e)=>{if(capturing)EndCapture(false);};
    }
    public string Value=>value;
    internal bool IsCapturing=>capturing;
    internal bool CaptureOnFocus;
    internal bool HasRegistrationFailure=>registrationFailed;
    internal void SetRegistrationFailure(bool failed){if(!registrationFailed)normalBackColor=BackColor;registrationFailed=failed;ForeColor=SystemColors.WindowText;BackColor=failed?Color.FromArgb(255,158,62):normalBackColor;ThemeControlStyling.Apply(this);}
    internal void RefreshLanguage()
    {
        Text=capturing?L.T("ui.113"):value.Length==0?L.T("ui.114"):value;
        RefreshShortcutFont();
        RefreshAssignedWidth();
        RefreshOverflowHint();
        ThemeControlStyling.Apply(this);
    }
    internal void FitAssignedValue(int minimumWidth,Func<int> maximumWidth)
    {
        logicalMinimumWidth=minimumWidth;
        maximumAssignedWidth=maximumWidth;
        RefreshAssignedWidth();
    }
    void RefreshAssignedWidth()
    {
        if(maximumAssignedWidth is null||IsDisposed||Disposing)return;
        int minimum=LogicalToDeviceUnits(logicalMinimumWidth);
        int desired=!capturing&&!string.IsNullOrEmpty(value)?AssignedTextWidth()+Width-ClientSize.Width:minimum;
        Width=Math.Clamp(desired,minimum,Math.Max(minimum,maximumAssignedWidth()));
    }
    int AssignedTextWidth()=>TextRenderer.MeasureText(value,Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix).Width;
    void RefreshOverflowHint()
    {
        if(IsDisposed||Disposing)return;
        bool clipped=!capturing&&!string.IsNullOrEmpty(value)&&AssignedTextWidth()>ClientSize.Width;
        if(clipped)overflowHint??=new ToolTip();
        overflowHint?.SetToolTip(this,clipped?value:null);
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);RefreshOverflowHint();}
    protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);RefreshAssignedWidth();RefreshOverflowHint();}
    void RefreshShortcutFont()
    {
        if(IsDisposed||Disposing)return;
        var inherited=Parent?.Font??DefaultFont;
        var style=!capturing&&value.Length>0?inherited.Style|FontStyle.Bold:inherited.Style&~FontStyle.Bold;
        if(style==inherited.Style&&shortcutFont is null)return;
        if(shortcutFont?.Style==style&&ReferenceEquals(shortcutBaseFont,inherited))return;

        var old=shortcutFont;
        shortcutFont=style==inherited.Style?null:new Font(inherited,style);
        shortcutBaseFont=shortcutFont is null?null:inherited;
        if(shortcutFont is null)ResetFont();
        else Font=shortcutFont;
        old?.Dispose();
    }
    void OnParentFontChanged(object? sender,EventArgs e)=>RefreshShortcutFont();
    protected override void OnParentChanged(EventArgs e)
    {
        if(fontParent is not null)fontParent.FontChanged-=OnParentFontChanged;
        fontParent=Parent;
        if(fontParent is not null)fontParent.FontChanged+=OnParentFontChanged;
        base.OnParentChanged(e);
        RefreshShortcutFont();
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing&&fontParent is not null)
        {
            fontParent.FontChanged-=OnParentFontChanged;
            fontParent=null;
        }
        base.Dispose(disposing);
        if(disposing){overflowHint?.Dispose();overflowHint=null;shortcutFont?.Dispose();shortcutFont=null;}
    }
    internal void SetShortcut(string text){value=text;RefreshLanguage();}
    internal void SynchronizeShortcut(string text)
    {
        if(capturing)previous=text;
        SetShortcut(text);
    }
    void BeginCapture(){if(capturing||completing||focusCaptureSuppression>0){if(IsHandleCreated)HideCaret(Handle);return;}previous=value;capturing=true;RefreshLanguage();CaptureChanged?.Invoke(true);}
    internal void StopCapture()
    {
        bool wasCapturing=capturing;capturing=false;RefreshLanguage();
        if(IsHandleCreated)HideCaret(Handle);
        if(wasCapturing)CaptureChanged?.Invoke(false);
    }
    internal void AssignEscape(){value="Escape";EndCapture(true);}
    public void ClearShortcut(){value="";EndCapture(true);}
    void EndCapture(bool commit)
    {
        if(completing)return;
        using var focusGuard=SuppressFocusCapture();
        completing=true;
        try
        {
        if(!commit)value=previous;capturing=false;RefreshLanguage();
        if(IsHandleCreated)HideCaret(Handle);
        if(FindForm() is Form form&&Focused)form.ActiveControl=null;
        if(commit)ValueCommitted?.Invoke();
        CaptureChanged?.Invoke(false);
        }
        finally
        {
            // Modal notices can restore focus and raise Enter before completion returns.
            // Keep that focus restoration from starting a second key-entry session.
            if(FindForm() is Form form&&Focused)form.ActiveControl=null;
            if(IsHandleCreated)HideCaret(Handle);
            completing=false;
        }
    }
    internal void AcceptKey(Keys keyData)
    {
        var key=keyData&Keys.KeyCode;
        if(key==Keys.Escape){EndCapture(false);return;}
        if(key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu)return;
        string name=key==Keys.PrintScreen?"PrintScreen":key>=Keys.D0&&key<=Keys.D9?((int)key-(int)Keys.D0).ToString():key.ToString();
        var parts=new List<string>();if((keyData&Keys.Control)!=0)parts.Add("Ctrl");if((keyData&Keys.Alt)!=0)parts.Add("Alt");if((keyData&Keys.Shift)!=0)parts.Add("Shift");parts.Add(name);
        value=string.Join('+',parts);EndCapture(true);
    }
    internal static bool TryCaptureTab(ref Message message)
    {
        if(message.Msg is not (0x100 or 0x104)||(Keys)(int)message.WParam!=Keys.Tab||
           Control.FromChildHandle(message.HWnd) is not HotkeyBox{IsCapturing:true} box)return false;
        box.AcceptKey(Keys.Tab|ModifierKeys);
        return true;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(!capturing)
        {
            if(!CaptureOnFocus&&keyData==Keys.Space){BeginCapture();return true;}
            return base.ProcessCmdKey(ref msg,keyData);
        }
        AcceptKey(keyData);return true;
    }
    // Print Screen may arrive only on release, so command-key handling alone is insufficient.
    protected override void OnKeyUp(KeyEventArgs e){if(capturing&&e.KeyCode==Keys.PrintScreen){AcceptKey(e.KeyData);e.Handled=true;e.SuppressKeyPress=true;}base.OnKeyUp(e);}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left)BeginCapture();}
}

// Intercept wheel messages before ComboBox and NumericUpDown change their values.
internal sealed class FormWheelFilter : IMessageFilter
{
    readonly Form owner;readonly Func<ScrollableControl?> panel;readonly Func<int> movement;
    readonly Func<TrackBar?>? focusedSlider;
    readonly Func<int,bool>? scrollOverride;
    TrackBar? previousSlider;
    int sliderWheelRemainder;
    public FormWheelFilter(Form owner,ScrollableControl panel,Func<int>? movement=null,TrackBar? wheelSlider=null):this(owner,()=>panel,movement,()=>wheelSlider){}
    public FormWheelFilter(Form owner,Func<ScrollableControl?> panel,Func<int>? movement=null,Func<TrackBar?>? focusedSlider=null,Func<int,bool>? scrollOverride=null){this.focusedSlider=focusedSlider;this.owner=owner;this.panel=panel;this.movement=movement??(()=>72);this.scrollOverride=scrollOverride;}
    internal static int WheelDistance(int delta,int pixels)=>delta*Math.Clamp(pixels,1,1000)/120;
    public bool PreFilterMessage(ref Message m)
    {
        if(m.Msg!=0x20A)return false;
        if(Control.FromHandle(m.HWnd)?.FindForm()!=owner&&!(owner.ContainsFocus&&owner.RectangleToScreen(owner.ClientRectangle).Contains(Cursor.Position)))return false;
        int delta=(short)(((long)m.WParam>>16)&0xffff);
        if(scrollOverride?.Invoke(delta)==true)return true;
        if(focusedSlider?.Invoke() is {Focused:true,Enabled:true,Visible:true} slider)
        {
            if(previousSlider!=slider)
            {
                if(previousSlider is not null)previousSlider.LostFocus-=ResetSliderWheel;
                previousSlider=slider;slider.LostFocus+=ResetSliderWheel;
                sliderWheelRemainder=0;
            }
            sliderWheelRemainder+=delta;
            int steps=sliderWheelRemainder/120;
            sliderWheelRemainder%=120;
            slider.Value=Math.Clamp(slider.Value+steps*slider.SmallChange,slider.Minimum,slider.Maximum);
            return true;
        }
        ResetSliderWheel(null,EventArgs.Empty);var target=panel();if(target is null)return false;int y=-target.AutoScrollPosition.Y;target.AutoScrollPosition=new Point(0,Math.Max(0,y-WheelDistance(delta,movement())));return true;
    }
    void ResetSliderWheel(object? sender,EventArgs e)
    {
        if(previousSlider is not null)previousSlider.LostFocus-=ResetSliderWheel;
        previousSlider=null;sliderWheelRemainder=0;
    }
}
