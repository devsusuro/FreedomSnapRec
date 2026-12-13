using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed record TitleBarColors(Color Background,Color Text)
{
 internal Dictionary<string,string> Entries()=>new(){{"Background",AreaBorderColors.Hex(Background)},{"Text",AreaBorderColors.Hex(Text)}};
}
internal static class WindowTitleTheme
{
 internal const int CaptionColor=35,TextColor=36;
 internal const uint DefaultColor=0xffffffff;
 internal static bool NativeColorsSupported=>OperatingSystem.IsWindowsVersionAtLeast(10,0,22000);
 static readonly ConditionalWeakTable<Form,State> states=new();
 internal static bool Enabled{get;private set;}
 [DllImport("dwmapi.dll")]internal static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref uint value,int size);
 [DllImport("dwmapi.dll")]internal static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out uint value,int size);
 [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
 [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]static extern IntPtr SetWindowLongPtr(IntPtr window,int index,IntPtr value);
 [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
 [DllImport("user32.dll")]internal static extern int GetSystemMetricsForDpi(int metric,uint dpi);
 internal static uint ColorRef(Color c)=>(uint)(c.R|c.G<<8|c.B<<16);
 internal static void SetEnabled(bool value){Enabled=value;foreach(var pair in states.ToArray())pair.Value.Refresh();}
 internal static void Apply(Form form,AppTheme theme){var state=states.GetValue(form,f=>new State(f));state.Theme=theme;state.Refresh();}
 internal static ThemeCaptionStrip? CustomCaption(Form form)=>states.TryGetValue(form,out var state)?state.Caption:null;
 internal sealed class State
 {
  const long CaptionStyle=0x00c00000,DialogFrame=0x00400000;
  readonly Form form;readonly Hook hook;bool refreshing,custom;long originalCaption;internal AppTheme Theme=AppTheme.Default;internal ThemeCaptionStrip? Caption;
  internal State(Form root){form=root;hook=new(this);root.HandleCreated+=(_,_)=>{hook.Attach();Refresh();};root.HandleDestroyed+=(_,_)=>hook.Detach();root.Disposed+=(_,_)=>hook.Detach();root.TextChanged+=(_,_)=>Caption?.Invalidate();root.Activated+=(_,_)=>Caption?.Invalidate(true);root.Deactivate+=(_,_)=>Caption?.Invalidate(true);root.Resize+=(_,_)=>Refresh();root.DpiChanged+=(_,_)=>Refresh();if(root.IsHandleCreated)hook.Attach();}
  internal void Refresh()
  {
   if(refreshing||form.IsDisposed||form.Disposing||!form.IsHandleCreated||form.FormBorderStyle==FormBorderStyle.None)return;
   refreshing=true;try
   {
    // Settings always keeps the standard Windows caption, including live previews.
    bool enabled=Enabled&&form is not EncoderSettingsForm;
    if(NativeColorsSupported){Native(enabled?Theme.TitleBar:null);return;}
    if(enabled)
    {
     if(!custom)
     {
      originalCaption=GetWindowLongPtr(form.Handle,-16).ToInt64()&CaptionStyle;custom=true;
      Caption=new ThemeCaptionStrip(form,()=>Theme.TitleBar);form.Controls.Add(Caption);Caption.SendToBack();
     }
     // Keep the native resize border, system menu and minimize/maximize styles.
     // Removing only WS_DLGFRAME makes the caption a client-area strip.
     long style=GetWindowLongPtr(form.Handle,-16).ToInt64();
     if((style&DialogFrame)!=0){SetWindowLongPtr(form.Handle,-16,new IntPtr(style&~DialogFrame));FrameChanged();}
     Caption!.UpdateAppearance();
    }
    else if(custom)
    {
     custom=false;var caption=Caption;Caption=null;form.Controls.Remove(caption!);caption?.Dispose();
     long style=GetWindowLongPtr(form.Handle,-16).ToInt64();SetWindowLongPtr(form.Handle,-16,new IntPtr((style&~CaptionStyle)|originalCaption));FrameChanged();
    }
   }
   finally{refreshing=false;}
  }
  void FrameChanged()=>SetWindowPos(form.Handle,IntPtr.Zero,0,0,0,0,0x0037); // frame changed, no move/size/activation/z-order
  void Native(TitleBarColors? colors){uint bg=colors is null?DefaultColor:ColorRef(colors.Background),fg=colors is null?DefaultColor:ColorRef(colors.Text);try{DwmSetWindowAttribute(form.Handle,CaptionColor,ref bg,4);DwmSetWindowAttribute(form.Handle,TextColor,ref fg,4);}catch(DllNotFoundException){}catch(EntryPointNotFoundException){}}
  sealed class Hook(State owner):NativeWindow
  {
   internal void Attach(){if(Handle==IntPtr.Zero)AssignHandle(owner.form.Handle);}
   internal void Detach(){if(Handle!=IntPtr.Zero)ReleaseHandle();}
   protected override void WndProc(ref Message m)
   {
    base.WndProc(ref m);
    if(m.Msg==0x84&&owner.custom&&owner.Caption is {IsDisposed:false} caption)
    {
     long bits=m.LParam.ToInt64();var point=new Point(unchecked((short)(bits&0xffff)),unchecked((short)((bits>>16)&0xffff)));
     var local=caption.PointToClient(point);
     if(caption.ClientRectangle.Contains(local)&&m.Result.ToInt64() is 1 or 2)
      m.Result=new IntPtr(caption.ButtonAt(local)?1:caption.IconAt(local)?3:2);
    }
    else if(m.Msg==0xa0)owner.Caption?.ClearButtonHover();
    else if(m.Msg==0x7d&&!owner.refreshing)owner.Refresh();
   }
  }
 }
}
internal sealed class ThemeCaptionStrip:Panel
{
 [DllImport("user32.dll")]static extern bool ReleaseCapture();
 [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
 readonly Form form;readonly Func<TitleBarColors> palette;readonly CaptionButton minimize,maximize,close;
 internal ThemeCaptionStrip(Form owner,Func<TitleBarColors> colors)
 {
  form=owner;palette=colors;Name="themeCaptionStrip";Dock=DockStyle.Top;TabStop=false;AccessibleRole=AccessibleRole.TitleBar;
  SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
  minimize=new(this,"minimize",()=>form.WindowState=FormWindowState.Minimized);
  maximize=new(this,"maximize",()=>form.WindowState=form.WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized);
  close=new(this,"close",()=>form.Close());Controls.AddRange([minimize,maximize,close]);
  Resize+=(_,_)=>Arrange();UpdateAppearance();
 }
 internal void UpdateAppearance(){Height=WindowTitleTheme.GetSystemMetricsForDpi(4,(uint)form.DeviceDpi);if(Height<18)Height=(int)Math.Round(23*form.DeviceDpi/96.0);BackColor=palette().Background;Arrange();Invalidate(true);}
 void Arrange(){int width=(int)Math.Round(46*form.DeviceDpi/96.0),right=Width;foreach(var button in new[]{close,maximize,minimize}){button.Visible=form.ControlBox&&(button==close||button==maximize&&form.MaximizeBox||button==minimize&&form.MinimizeBox);if(button.Visible){right-=width;button.SetBounds(right,0,width,Height);}}}
 internal bool ButtonAt(Point p)=>Controls.Cast<Control>().Any(c=>c.Visible&&c.Bounds.Contains(p));
 internal bool IconAt(Point p)=>form.ControlBox&&form.ShowIcon&&form.Icon is not null&&p.X<IconWidth+8;
 int IconWidth=>(int)Math.Round(16*form.DeviceDpi/96.0);
 internal void ClearButtonHover(){minimize.ClearHover();maximize.ClearHover();close.ClearHover();}
 protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){ReleaseCapture();SendMessage(form.Handle,0xa1,new IntPtr(2),IntPtr.Zero);}}
 protected override void OnMouseDoubleClick(MouseEventArgs e){base.OnMouseDoubleClick(e);if(e.Button==MouseButtons.Left&&form.MaximizeBox)form.WindowState=form.WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;}
 protected override void OnPaint(PaintEventArgs e)
 {
  e.Graphics.Clear(palette().Background);int pad=Math.Max(4,(int)Math.Round(6*form.DeviceDpi/96.0));int left=pad;
  if(form.ControlBox&&form.ShowIcon&&form.Icon is {} icon){e.Graphics.DrawIcon(icon,new Rectangle(left,(Height-IconWidth)/2,IconWidth,IconWidth));left+=IconWidth+pad;}
  int right=Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Left).DefaultIfEmpty(Width).Min();
  TextRenderer.DrawText(e.Graphics,form.Text,SystemFonts.CaptionFont,new Rectangle(left,0,Math.Max(0,right-left-pad),Height),palette().Text,TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
 }
 sealed class CaptionButton:Control
 {
  readonly ThemeCaptionStrip strip;readonly string kind;readonly Action action;bool hover,pressed;
  internal CaptionButton(ThemeCaptionStrip owner,string name,Action click){strip=owner;kind=name;action=click;Name="caption_"+name;AccessibleName=L.Language=="en-US"?name:name switch{"minimize"=>"최소화","maximize"=>"최대화/복원",_=>"닫기"};AccessibleRole=AccessibleRole.PushButton;TabStop=false;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
  internal void ClearHover(){if(!Capture){hover=pressed=false;Invalidate();}}
  protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
  protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
  protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left){pressed=true;Capture=true;Invalidate();}base.OnMouseDown(e);}
  protected override void OnMouseUp(MouseEventArgs e){bool invoke=pressed&&e.Button==MouseButtons.Left&&ClientRectangle.Contains(e.Location);pressed=false;Capture=false;Invalidate();base.OnMouseUp(e);if(invoke)action();}
  protected override void OnPaint(PaintEventArgs e)
  {
   var colors=strip.palette();Color bg=colors.Background,ink=colors.Text;
   if(hover||pressed){if(kind=="close"){bg=pressed?Color.FromArgb(175,24,35):Color.FromArgb(232,17,35);ink=Color.White;}else bg=ControlPaint.Light(bg,pressed?.12f:.25f);}
   e.Graphics.Clear(bg);float scale=DeviceDpi/96f;using var pen=new Pen(ink,Math.Max(1,scale));float x=Width/2f,y=Height/2f,size=9*scale;
   if(kind=="minimize")e.Graphics.DrawLine(pen,x-size/2,y+3*scale,x+size/2,y+3*scale);
   else if(kind=="close"){e.Graphics.DrawLine(pen,x-size/2,y-size/2,x+size/2,y+size/2);e.Graphics.DrawLine(pen,x-size/2,y+size/2,x+size/2,y-size/2);}
   else if(strip.form.WindowState==FormWindowState.Maximized){e.Graphics.DrawRectangle(pen,x-size/2+2*scale,y-size/2-2*scale,size,size);using var b=new SolidBrush(bg);e.Graphics.FillRectangle(b,x-size/2-1,y-size/2+1,size+1,size+1);e.Graphics.DrawRectangle(pen,x-size/2-1,y-size/2+1,size,size);}
   else e.Graphics.DrawRectangle(pen,x-size/2,y-size/2,size,size);
  }
 }
}
