using System.Drawing.Drawing2D;
namespace FreedomSnapRec;

// A temporary, capture-excluded editor. Only committed text enters the drawing
// document; the caret and dotted editing border never enter recorded frames.
internal sealed class DrawingInlineText:Form,IMessageFilter
{
    internal readonly TextBox Editor=new(){Multiline=true,AcceptsReturn=true,BorderStyle=BorderStyle.None,MaxLength=4096,Dock=DockStyle.Fill};
    internal bool Cancelled;bool finishing;readonly Rectangle capture;
    internal DrawingStyle CurrentStyle;internal event Action<DrawingStyle>? TextStyleChanged;
    internal string Value=>Editor.Text.ReplaceLineEndings("\n");
    internal DrawingInlineText(Point location,Rectangle capture,string initial,DrawingStyle style)
    {
        CurrentStyle=style;this.capture=capture;AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;Padding=new Padding(3);BackColor=Color.White;
        int x=Math.Clamp(location.X,capture.Left,capture.Right-20),y=Math.Clamp(location.Y,capture.Top,capture.Bottom-20);
        Bounds=new Rectangle(x,y,Math.Min(280,capture.Right-x),Math.Min(110,capture.Bottom-y));
        Editor.Font=new Font(style.FontFamily,style.FontSize,style.FontStyle,GraphicsUnit.Point);Editor.BackColor=Color.White;Editor.ForeColor=Color.Black;Editor.Text=initial.ReplaceLineEndings(Environment.NewLine);Controls.Add(Editor);
        Editor.TextChanged+=(_,_)=>Grow();Deactivate+=(_,_)=>{if(IsHandleCreated&&!finishing)BeginInvoke(new Action(Finish));};
        Application.AddMessageFilter(this);
    }
    void Grow()
    {
        var size=TextRenderer.MeasureText(Editor.Text+" ",Editor.Font,new Size(Math.Max(20,capture.Right-Left-8),int.MaxValue),TextFormatFlags.TextBoxControl|TextFormatFlags.WordBreak);
        Size=new Size(Math.Min(capture.Right-Left,Math.Max(Width,size.Width+12)),Math.Min(capture.Bottom-Top,Math.Max(Height,size.Height+12)));
    }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using var pen=new Pen(Color.Black){DashStyle=DashStyle.Dash};e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);}
    internal void EnsureExcluded(){_=Handle;if(!Native.SetWindowDisplayAffinity(Handle,0x11))throw new System.ComponentModel.Win32Exception();}
    protected override void OnShown(EventArgs e){base.OnShown(e);FocusText();}
    internal void FocusText(){Editor.Focus();Editor.SelectionStart=Editor.TextLength;}
    internal void Finish(){if(finishing||IsDisposed)return;finishing=true;Close();}
    protected override bool ProcessCmdKey(ref Message message,Keys key)
    {
        if(DrawingTextKeys.Toggle(CurrentStyle,key,out var next)){CurrentStyle=next;var old=Editor.Font;Editor.Font=new Font(next.FontFamily,next.FontSize,next.FontStyle,GraphicsUnit.Point);old.Dispose();TextStyleChanged?.Invoke(next);Grow();return true;}
        if(key==(Keys.Control|Keys.Enter)){Finish();return true;}
        if(key==Keys.Escape){Cancelled=true;Finish();return true;}return base.ProcessCmdKey(ref message,key);
    }
    public bool PreFilterMessage(ref Message message)
    {
        if(message.Msg is 0x201 or 0x204 or 0x207 or 0xA1)
        {
            var control=Control.FromHandle(message.HWnd);if(control!=this&&(control is null||!Contains(control)))Finish();
        }
        return false;
    }
    protected override void Dispose(bool disposing){if(disposing){Application.RemoveMessageFilter(this);Editor.Font.Dispose();}base.Dispose(disposing);}
}
