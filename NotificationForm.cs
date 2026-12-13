namespace FreedomSnapRec;

// One current notification, independent of the accumulated message history.
internal sealed partial class NotificationForm:Form
{
    internal readonly NoticeTextBox Details=new(){Multiline=true,ReadOnly=true,ScrollBars=RichTextBoxScrollBars.Vertical,Dock=DockStyle.Fill,WordWrap=true,MaxLength=0};
    string? lastMessage;
    Action? afterClose;
    internal string? LastMessage=>lastMessage;
    internal NotificationForm()
    {
        BackColor=Details.BackColor=HelpService.HelpBackground;Text=L.T("messages.notificationTitle");Font=new Font("맑은 고딕",11);ShowInTaskbar=false;MaximizeBox=false;
        MinimumSize=new Size(360,150);Size=new Size(640,560);StartPosition=FormStartPosition.Manual;KeyPreview=true;
        var close=new Button{Text=L.T("ui.110"),Dock=DockStyle.Bottom,Height=34};close.Click+=(_,_)=>Close();
        Controls.Add(Details);Controls.Add(close);AcceptButton=close;CancelButton=close;
        FormClosed+=(_,_)=>{lastMessage=null;Details.Clear();var action=afterClose;afterClose=null;action?.Invoke();};
    }
    internal void SetMessage(string title,string message,Action? afterClose=null)
    {
        HelpService.ApplyHelpColors(this,Details);
        this.afterClose=afterClose;
        Text=string.IsNullOrWhiteSpace(title)||title==L.T("ui.105")||title==L.T("ui.063")?L.T("messages.notificationTitle"):title;
        lastMessage=message;Details.Text=message.ReplaceLineEndings("\n");Details.SelectionStart=0;Details.SelectionLength=0;Details.ScrollToCaret();
        if(Visible)PrioritizeDismissal();
    }
    protected override bool ShowWithoutActivation=>true;
    protected override bool ProcessCmdKey(ref System.Windows.Forms.Message message,Keys keyData)
    {
        if(keyData is Keys.Enter or Keys.Escape or Keys.Space){Close();return true;}
        return base.ProcessCmdKey(ref message,keyData);
    }
}
