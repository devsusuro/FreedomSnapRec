namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly MemoryMessageLog messageHistory=new();
    MessageLogForm? messageHistoryWindow;
    Panel? logFooter;
    Button? logButton;
    void InitializeMessageHistory()
    {
        logFooter=new Panel{Name="logFooter",Dock=DockStyle.Bottom,Height=32,Padding=new Padding(0,0,4,2),Visible=!compact};
        logButton=new Button{Name="openMessageHistory",Text=L.T("messages.openLog"),Dock=DockStyle.Right,Width=72};
        logButton.Click+=(_,_)=>ShowHistoryLog().Activate();
        logFooter.Controls.Add(logButton);Controls.Add(logFooter);logFooter.SendToBack();PlaceLogButton();
    }
    internal MessageLogForm ShowHistoryLog()
    {
        if(messageHistoryWindow is {IsDisposed:false})return messageHistoryWindow;
        var dialog=new MessageLogForm(messageHistory);var work=Screen.FromRectangle(Bounds).WorkingArea;
        dialog.Size=new Size(Math.Min(640,work.Width),Math.Min(560,work.Height));
        dialog.Location=new Point(Math.Clamp(Right+8,work.Left,Math.Max(work.Left,work.Right-dialog.Width)),Math.Clamp(Top,work.Top,Math.Max(work.Top,work.Bottom-dialog.Height)));
        messageHistoryWindow=dialog;dialog.FormClosed+=(_,_)=>{if(ReferenceEquals(messageHistoryWindow,dialog))messageHistoryWindow=null;};
        dialog.Show(this);return dialog;
    }
    bool IsMessageSurface(Form? active)=>active is not null&&(active==recordingWarningWindow||active==messageHistoryWindow||active==help.ProgramInfoWindow);
    void PlaceLogButton()
    {
        if(logFooter is null||logButton is null)return;
        var parent=compact?status.Parent!:logFooter;
        if(logButton.Parent!=parent){logButton.Parent?.Controls.Remove(logButton);parent.Controls.Add(logButton);}
        // Right-docked controls are laid out in reverse child order.
        // Keep Expand at the far right, with Log immediately to its left.
        if(compact)parent.Controls.SetChildIndex(compactButton,parent.Controls.Count-1);
        logFooter.Visible=!compact;
    }
}
