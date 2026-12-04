namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal bool ToolsUpdating;
    internal event Action? FfmpegUpdated;
    internal readonly TextBox ToolsFolder=new(){Width=390};
    internal readonly Button ChangeToolsFolder=new(){AutoSize=true};
    void InitializeToolSettings(FlowLayoutPanel panel)
    {
        var title=new Label{Text=L.T("tools.folder"),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Location=new Point(3,12)};
        var header=new Panel{Margin=Padding.Empty,Height=title.PreferredHeight+18};
        header.Controls.Add(title);
        var shortcutNote=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false};
        shortcutNote.Controls.Add(new Label{Text=L.T("tools.shortcut"),AutoSize=true,Margin=new Padding(3,7,3,3)});
        help.Add(shortcutNote,"tools_shortcut",L.T("tools.shortcut"),L.T("tools.shortcutSummary"));
        header.Controls.Add(shortcutNote);
        panel.Controls.Add(header);
        var row=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(600,0),WrapContents=true};
        ToolsFolder.Text=ToolPaths.Store(settings.ToolsFolder,AppContext.BaseDirectory);ChangeToolsFolder.Text=L.T("ui.054");
        row.Controls.Add(ToolsFolder);row.Controls.Add(ChangeToolsFolder);panel.Controls.Add(row);
        void PositionShortcutNote()
        {
            header.Width=row.Margin.Left-header.Margin.Left+ChangeToolsFolder.Right;
            shortcutNote.Location=new Point(header.Width-shortcutNote.PreferredSize.Width,(header.Height-shortcutNote.PreferredSize.Height)/2);
        }
        ChangeToolsFolder.LocationChanged+=(_,_)=>PositionShortcutNote();
        ChangeToolsFolder.SizeChanged+=(_,_)=>PositionShortcutNote();
        PositionShortcutNote();
        panel.Controls.Add(new Label{Text=L.T("tools.description"),AutoSize=true,MaximumSize=new Size(550,0),Margin=new Padding(3,12,3,3)});
        ChangeToolsFolder.Click+=(s,e)=>
        {
            string current;
            try{current=ToolPaths.Resolve(ToolsFolder.Text,AppContext.BaseDirectory);}catch(ArgumentException){current=AppContext.BaseDirectory;}
            using var dialog=new FolderBrowserDialog{SelectedPath=Directory.Exists(current)?current:AppContext.BaseDirectory,UseDescriptionForTitle=true,Description=L.T("tools.folder")};
            if(dialog.ShowDialog(this)==DialogResult.OK)ToolsFolder.Text=ToolPaths.Store(dialog.SelectedPath,AppContext.BaseDirectory);
        };
        var update=new Button{Text=L.T("ffsetup.update"),AutoSize=true};
        panel.Controls.Add(update);
        update.Click+=(_,_)=>
        {
            ToolsUpdating=true;
            try
            {
                using var dialog=new FfmpegSetupForm(settings,update:true);
                bool installed=dialog.ShowDialog(this)==DialogResult.OK;
                ToolsFolder.Text=ToolPaths.Store(settings.ToolsFolder,AppContext.BaseDirectory);
                if(installed)FfmpegUpdated?.Invoke();
            }
            finally{ToolsUpdating=false;}
        };
        ToolsFolder.Validated+=(s,e)=>{try{ToolsFolder.Text=ToolPaths.Store(ToolsFolder.Text,AppContext.BaseDirectory);}catch(Exception error)when(error is ArgumentException or IOException or NotSupportedException){RefreshEstimate();}};
        ToolsFolder.TextChanged+=(s,e)=>RefreshEstimate();
    }
}
