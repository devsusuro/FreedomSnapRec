using System.Text;
using System.Diagnostics;
namespace FreedomSnapRec;
internal sealed class HelpService : IDisposable
{
    readonly string? directory;
    readonly ToolTip tips=new(){AutoPopDelay=12000};
    internal Form? ProgramInfoWindow { get; private set; }
    internal HelpService(string? directory=null){this.directory=directory;}
    static string WithFilename(string content,string path)
    {
        string name=Path.GetFileName(path);
        string body=content.TrimEnd('\r','\n');
        // An older, user-maintained document may still carry its own footer.
        int start=body.LastIndexOf('\n')+1;
        string last=body[start..].Trim();
        if(start>0&&last.EndsWith(name,StringComparison.OrdinalIgnoreCase))
        {
            string prefix=last[..^name.Length].Replace(" ","").TrimStart('*');
            if(prefix is "" or "파일:" or "파일명:" or "File:" or "Filename:")
                body=body[..start].TrimEnd('\r','\n');
        }
        string label=L.Language=="ko-KR"?"파일명":"Filename";
        return body+"\r\n\r\n\r\n* "+label+" : "+name;
    }
    internal string Read(string topic,string fallback)=>ReadDocument(topic,fallback,false);
    internal string ReadForDialog(string topic,string fallback)=>ReadDocument(topic,fallback,true);
    string ReadDocument(string topic,string fallback,bool forDialog)
    {
        string Find(string folder) => File.Exists(Path.Combine(folder,topic+".md")) ? Path.Combine(folder,topic+".md") : Path.Combine(folder,topic+".txt");
        var path=Find(directory??L.DirectoryPath);
        if(directory is null&&!File.Exists(path))path=Find(Path.Combine(AppContext.BaseDirectory,"Languages","ko-KR"));
        try
        {
            string content=File.ReadAllText(path,Encoding.UTF8).ReplaceLineEndings("\r\n");
            return forDialog?WithFilename(content,path):content;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return (fallback+L.T("ui.107")+topic+".md").ReplaceLineEndings("\r\n");}
    }
    internal static string ReadProgramInfo(string path,bool forDialog=false)
    {
        try{string content=File.ReadAllText(path,Encoding.UTF8);return forDialog?WithFilename(content,path):content;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return L.T("ui.108");}
    }
    internal Form ShowProgramInfo(Form owner)
    {
        var path=Path.Combine(L.DirectoryPath,"about.txt");
        if(!File.Exists(path))path=Path.Combine(AppContext.BaseDirectory,"Languages","ko-KR","about.txt");
        string content=ReadProgramInfo(path,forDialog:true).ReplaceLineEndings("\r\n");
        if(ProgramInfoWindow is {IsDisposed:false} existing)
        {
            existing.Text=L.T("ui.109");
            var body=existing.Controls.OfType<NoticeTextBox>().Single();
            body.Text=content;
            ApplyHelpColors(existing,body);
            body.Select(0,0);
            ((Button)existing.CancelButton!).Text=L.T("ui.110");
            if(existing.WindowState==FormWindowState.Minimized)existing.WindowState=FormWindowState.Normal;
            existing.Activate();
            return existing;
        }
        var dialog=new HotkeyNoticeDialog{Text=L.T("ui.109"),Size=new Size(580,440),MinimumSize=new Size(420,180)};
        var text=new NoticeTextBox{HideInputCaret=true,Multiline=true,ReadOnly=true,ScrollBars=RichTextBoxScrollBars.Vertical,Dock=DockStyle.Fill,WordWrap=true,Font=new Font("맑은 고딕",11),Text=content};
        var close=new Button{Text=L.T("ui.110"),Dock=DockStyle.Bottom,Height=36};
        close.Click+=(_,_)=>dialog.Close();
        ApplyHelpColors(dialog,text);
        text.Select(0,0);
        dialog.Controls.Add(text);dialog.Controls.Add(close);dialog.CancelButton=close;
        dialog.FormClosed+=(_,_)=>ProgramInfoWindow=null;
        ProgramInfoWindow=dialog;
        ShowInformationalDialog(dialog,owner);
        return dialog;
    }
    internal static Color HelpBackground=>ThemeControlStyling.Current.ControlColors.HelpBackground;
    internal static void ApplyHelpColors(Form dialog,TextBoxBase body)
    {
        var background=ThemeControlStyling.Current.ControlColors.HelpBackground;
        dialog.BackColor=body.BackColor=background;
        // Keep the body readable on both dark and light themes.
        static double Linear(byte v)
        {
            double s=v/255.0;
            return s<=.04045?s/12.92:Math.Pow((s+.055)/1.055,2.4);
        }
        double luminance=.2126*Linear(background.R)+.7152*Linear(background.G)+.0722*Linear(background.B);
        body.ForeColor=luminance<.179?Color.White:Color.Black;
    }
    internal static RichTextBox CreateHelpText(string content)
    {
        var text=new HelpTextBox{BackColor=ThemeControlStyling.Current.ControlColors.HelpBackground,ReadOnly=true,DetectUrls=true,ScrollBars=RichTextBoxScrollBars.Vertical,Dock=DockStyle.Fill,WordWrap=true,Font=new Font("맑은 고딕",11)};
        HelpMarkdown.Render(text,content);
        text.LinkClicked+=(s,e)=>
        {
            if(!Uri.TryCreate(e.LinkText,UriKind.Absolute,out var uri)||uri.Scheme is not ("https" or "http"))return;
            try{Process.Start(new ProcessStartInfo(uri.AbsoluteUri){UseShellExecute=true});}
            catch(Exception error){ShowText(text.FindForm(),L.T("ui.119"),error.Message);}
        };
        return text;
    }
    sealed class HotkeyNoticeDialog:Form
    {
        internal HotkeyNoticeDialog(){KeyPreview=true;Font=new Font("맑은 고딕",11);}
        internal bool CloseWithSpace(Keys key)
        {
            if(key!=Keys.Space)return false;
            DialogResult=DialogResult.OK;Close();return true;
        }
        protected override bool ProcessCmdKey(ref Message message,Keys keyData)=>CloseWithSpace(keyData)||base.ProcessCmdKey(ref message,keyData);
        protected override void OnKeyDown(KeyEventArgs e){if(CloseWithSpace(e.KeyData)){e.Handled=true;e.SuppressKeyPress=true;return;}base.OnKeyDown(e);}
    }
    internal static Form CreateTextDialog(string title,string content,bool spaceToClose=true)
    {
        Form dialog=spaceToClose?new HotkeyNoticeDialog{KeyPreview=true}:new Form{Font=new Font("맑은 고딕",11)};
        dialog.Text=title;dialog.BackColor=HelpBackground;dialog.Size=new Size(760,540);dialog.MinimumSize=new Size(420,240);dialog.StartPosition=FormStartPosition.CenterParent;
        var text=new NoticeTextBox{Multiline=true,ReadOnly=true,ScrollBars=RichTextBoxScrollBars.Vertical,Dock=DockStyle.Fill,WordWrap=true,Font=new Font("맑은 고딕",11),Text=content.ReplaceLineEndings("\n")};
        ApplyHelpColors(dialog,text);
        var close=new Button{Text=L.T("ui.110"),Dock=DockStyle.Bottom,Height=36,DialogResult=DialogResult.OK};
        dialog.Controls.Add(text);dialog.Controls.Add(close);dialog.CancelButton=close;dialog.AcceptButton=close;return dialog;
    }
    internal static Form CreateHelpDialog(string title,string content)
    {
        var dialog=new HotkeyNoticeDialog{Text=title,BackColor=HelpBackground,Size=new Size(680,700),MinimumSize=new Size(420,280),StartPosition=FormStartPosition.CenterParent};
        var close=new Button{Text=L.T("ui.110"),Dock=DockStyle.Bottom,Height=36,DialogResult=DialogResult.OK};
        close.Click+=(_,_)=>dialog.Close();
        var body=CreateHelpText(content);ApplyHelpColors(dialog,body);dialog.Controls.Add(body);dialog.Controls.Add(close);dialog.CancelButton=close;dialog.AcceptButton=close;return dialog;
    }
    // Help is informational: keep the recording-area window available for mouse and keyboard input.
    internal static Form ShowHelp(Form? owner,string title,string content)
    {
        var dialog=CreateHelpDialog(title,content);
        ShowInformationalDialog(dialog,owner);
        return dialog;
    }
    static void ShowInformationalDialog(Form dialog,Form? owner)
    {
        dialog.ShowInTaskbar=false;
        dialog.StartPosition=FormStartPosition.Manual;
        var bounds=owner?.Bounds??Screen.PrimaryScreen!.WorkingArea;
        var work=Screen.FromRectangle(bounds).WorkingArea;
        dialog.Location=new Point(Math.Clamp(bounds.Left+(bounds.Width-dialog.Width)/2,work.Left,Math.Max(work.Left,work.Right-dialog.Width)),Math.Clamp(bounds.Top+(bounds.Height-dialog.Height)/2,work.Top,Math.Max(work.Top,work.Bottom-dialog.Height)));
        dialog.FormClosed+=(_,_)=>dialog.Dispose();
        if(owner is null)dialog.Show();else dialog.Show(owner);
    }
    static NotificationForm? standaloneLog;
    static MainForm? NotificationOwner(Form? owner)
    {
        for(var form=owner;form is not null;form=form.Owner)if(form is MainForm main)return main;
        return Application.OpenForms.OfType<MainForm>().FirstOrDefault(f=>!f.IsDisposed&&!f.Disposing);
    }
    internal static void ShowText(Form? owner,string title,string content)
    {
        if(NotificationOwner(owner) is {} main){main.ShowNotification(title,content);return;}
        if(Application.MessageLoop||owner is {Visible:true,IsDisposed:false}){
            if(standaloneLog is null||standaloneLog.IsDisposed)
            {
                var log=new NotificationForm();standaloneLog=log;
                log.FormClosed+=(_,_)=>{if(ReferenceEquals(standaloneLog,log))standaloneLog=null;};
                WindowPlacement.PlaceWarning(log,owner);
                log.SetMessage(title,content);
                if(owner is null)log.Show();else log.Show(owner);
            }
            else
            {
                WindowPlacement.PlaceWarning(standaloneLog,owner??standaloneLog.Owner);
                standaloneLog.SetMessage(title,content);
            }
            return;
        }
        // A startup/fatal message with no running application needs a message
        // loop of its own; no recorder or recording-area window exists then.
        using var dialog=CreateTextDialog(title,content,spaceToClose:true);WindowPlacement.PlaceWarning(dialog,owner);dialog.ShowDialog(owner);
    }
    internal static void ShowHotkeyNotice(Form owner,string title,string content)=>ShowText(owner,title,content);
    internal static Form CreateConfirmationDialog(string title,string content)
    {
        var dialog=new HotkeyNoticeDialog{Text=title,BackColor=HelpBackground,Size=new Size(560,250),MinimumSize=new Size(420,220),StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false};
        var text=new NoticeTextBox{Text=content.ReplaceLineEndings("\n"),Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,Dock=DockStyle.Fill,ScrollBars=RichTextBoxScrollBars.Vertical};
        ApplyHelpColors(dialog,text);
        var footer=new TableLayoutPanel{Dock=DockStyle.Bottom,Height=46,ColumnCount=5,Padding=new Padding(0,4,0,4)};
        foreach(var style in new[]{new ColumnStyle(SizeType.Percent,50),new ColumnStyle(SizeType.Absolute,95),new ColumnStyle(SizeType.Absolute,95),new ColumnStyle(SizeType.Absolute,95),new ColumnStyle(SizeType.Percent,50)})footer.ColumnStyles.Add(style);
        var yes=new Button{Text=L.T("dialog.yes"),DialogResult=DialogResult.Yes,Dock=DockStyle.Fill};var no=new Button{Text=L.T("dialog.no"),DialogResult=DialogResult.No,Dock=DockStyle.Fill};footer.Controls.Add(yes,1,0);footer.Controls.Add(no,3,0);
        dialog.Padding=new Padding(16);dialog.Controls.Add(text);dialog.Controls.Add(footer);dialog.AcceptButton=no;dialog.CancelButton=no;dialog.Shown+=(_,_)=>no.Select();return dialog;
    }
    internal static bool Confirm(Form owner,string title,string content){using var dialog=CreateConfirmationDialog(title,content);WindowPlacement.PlaceWarning(dialog,(Form?)NotificationOwner(owner)??owner);return dialog.ShowDialog(owner)==DialogResult.Yes;}
    internal void Add(Control row,string topic,string title,string fallback)
    {
        var titleKey=L.KeyFor(title);var fallbackKey=L.KeyFor(fallback);
        string Title()=>titleKey is null?title:L.T(titleKey);
        string Fallback()=>fallbackKey is null?fallback:L.T(fallbackKey);
        var button=new HelpButton{Tag=topic,Text="?",Width=28,Height=28,AccessibleName=title+L.T("ui.111")};
        // The first real hover reads the document below, before a tooltip is shown.
        // Do not read every help file while constructing an unopened main/settings window.
        tips.SetToolTip(button,HelpMarkdown.PlainText(fallback).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??title);
        button.MouseEnter+=(s,e)=>{button.AccessibleName=Title()+L.T("ui.111");tips.SetToolTip(button,HelpMarkdown.PlainText(Read(topic,Fallback())).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()??Title());};
        button.Click+=(s,e)=>
        {
            var owner=button.FindForm();ShowHelp(owner,Title()+L.T("ui.112"),ReadForDialog(topic,Fallback()));
            if(owner is H264AdvancedForm or H265AdvancedForm or Av1AdvancedForm or Ffv1AdvancedForm or AdditionalSoftwareForm)
                RestoreAdvancedApplyFocus(owner);
        };
        row.Controls.Add(button);
    }
    internal static void RestoreAdvancedApplyFocus(Form owner)
    {
        if(owner.IsDisposed||owner.Disposing)return;
        void Restore(){if(!owner.IsDisposed&&!owner.Disposing&&owner.AcceptButton is Control apply&&apply.Enabled&&apply.CanSelect)apply.Select();}
        if(owner.IsHandleCreated)owner.BeginInvoke((Action)Restore);else Restore();
    }
    public void Dispose()=>tips.Dispose();
}
