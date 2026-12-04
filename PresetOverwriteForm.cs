namespace FreedomSnapRec;

internal sealed class PresetOverwriteForm:Form
{
    internal PresetOverwriteForm(string title,string message)
    {
        Text=title;Font=new Font("맑은 고딕",11);
        ClientSize=new Size(560,180);MinimumSize=new Size(500,200);
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=false;MinimizeBox=false;MaximizeBox=false;Padding=new Padding(16);
        var text=new TextBox{Text=message.ReplaceLineEndings(Environment.NewLine),Multiline=true,ReadOnly=true,BorderStyle=BorderStyle.None,BackColor=SystemColors.Control,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,TabStop=false};
        var footer=new TableLayoutPanel{Dock=DockStyle.Bottom,Height=42,ColumnCount=5,Padding=new Padding(0,4,0,0)};
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,90));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
        var yes=new Button{Text=L.T("dialog.yes"),DialogResult=DialogResult.Yes,Dock=DockStyle.Fill};
        var numbered=new Button{Text=L.T("presets.saveNumbered"),DialogResult=DialogResult.Retry,AutoSize=true,Dock=DockStyle.Fill};
        var no=new Button{Text=L.T("dialog.no"),DialogResult=DialogResult.No,Dock=DockStyle.Fill};
        footer.Controls.Add(yes,1,0);footer.Controls.Add(numbered,2,0);footer.Controls.Add(no,3,0);
        Controls.Add(text);Controls.Add(footer);AcceptButton=yes;CancelButton=no;
        Shown+=(_,_)=>yes.Select();
        new ThemeStyler(this).ApplySettingsDefaults();
    }

    protected override bool ProcessCmdKey(ref Message message,Keys keyData)
    {
        if(keyData==Keys.Enter){((Button)AcceptButton!).PerformClick();return true;}
        return base.ProcessCmdKey(ref message,keyData);
    }
}

