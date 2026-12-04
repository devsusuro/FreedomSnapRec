namespace FreedomSnapRec;

internal sealed class MessageLogForm:Form
{
    internal readonly TextBox Log=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,WordWrap=true,MaxLength=0};
    readonly MemoryMessageLog history;
    internal string? LastMessage=>history.LastMessage;
    internal MessageLogForm(MemoryMessageLog? history=null)
    {
        this.history=history??new();this.history.Changed+=RefreshLog;
        Text=L.T("messages.openLog");Font=new Font("맑은 고딕",11);ShowInTaskbar=false;MaximizeBox=false;MinimumSize=new Size(360,150);Size=new Size(640,560);StartPosition=FormStartPosition.Manual;KeyPreview=true;
        var close=new Button{Text=L.T("ui.110"),Dock=DockStyle.Bottom,Height=34};close.Click+=(_,_)=>Close();Controls.Add(Log);Controls.Add(close);AcceptButton=close;CancelButton=close;
        Disposed+=(_,_)=>this.history.Changed-=RefreshLog;RefreshLog();
    }
    protected override bool ShowWithoutActivation=>true;
    internal void Append(string title,string message)
    {
        history.Append(title,message);
    }
    void RefreshLog(){Log.Text=history.Text;Log.SelectionStart=Log.TextLength;Log.ScrollToCaret();}
    protected override bool ProcessCmdKey(ref Message message,Keys keyData)
    {
        if(keyData is Keys.Home or Keys.End)
        {
            Log.Select(keyData==Keys.Home?0:Log.TextLength,0);
            Log.ScrollToCaret();
            return true;
        }
        if(keyData is Keys.Enter or Keys.Escape or Keys.Space){Close();return true;}
        return base.ProcessCmdKey(ref message,keyData);
    }
}
