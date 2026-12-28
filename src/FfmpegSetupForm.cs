namespace FreedomSnapRec;
internal sealed class FfmpegSetupForm:Form
{
    readonly Settings settings;
    readonly RadioButton staticBuild=new(){AutoSize=true},sharedBuild=new(){AutoSize=true,Checked=true};
    readonly Button yes=new(){AutoSize=true,MinimumSize=new Size(100,36)},browse=new(){AutoSize=true,MinimumSize=new Size(150,36)},no=new(){AutoSize=true,MinimumSize=new Size(100,36)};
    readonly Label status=new(){AutoSize=true,MaximumSize=new Size(710,0)};
    readonly Label downloadVersion=new(){AutoSize=true,MaximumSize=new Size(710,0),Margin=new Padding(3,14,3,2),Visible=false};
    readonly LinkLabel downloadLink=new(){AutoSize=true,MaximumSize=new Size(710,0),Visible=false};
    readonly FlowLayoutPanel downloadTarget=new(){Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(18,0,18,4),Visible=false};
    readonly ProgressBar progress=new(){Width=700,Height=18,Style=ProgressBarStyle.Marquee,Visible=false};
    readonly CancellationTokenSource cancellation=new();
    Task<string?>? releaseLookup;
    FfmpegInstaller.Asset? staticAsset,sharedAsset;
    bool busy,closeRequested;
    internal FfmpegSetupForm(Settings settings,bool update=false)
    {
        this.settings=settings;Text=L.T(update?"ffsetup.update":"ffsetup.title");Font=new Font("맑은 고딕",11);AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(760,500);MinimumSize=new Size(650,440);StartPosition=update?FormStartPosition.CenterParent:FormStartPosition.CenterScreen;
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(18)};
        Label TextLine(string text)=>new(){Text=text,AutoSize=true,MaximumSize=new Size(710,0),Margin=new Padding(3,6,3,8)};
        body.Controls.Add(TextLine(L.T(update?"ffsetup.updateQuestion":"ffsetup.question")));
        var source=new LinkLabel{Text=FfmpegInstaller.ReleasePage,AutoSize=true,Margin=new Padding(3,0,3,8)};source.LinkClicked+=(_,_)=>OpenUrl(FfmpegInstaller.ReleasePage);body.Controls.Add(source);
        var choices=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(0,4,0,4)};
        staticBuild.Text=L.T("ffsetup.static");sharedBuild.Text=L.T("ffsetup.shared");
        var help=new HelpButton{Text="?",Size=new Size(28,28)};help.Click+=(_,_)=>
        {
            const string topic="ffmpeg_setup";
            // The self-contained build extracts its bundled resources to a separate directory.
            string folder=Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)??AppContext.BaseDirectory,"Languages",L.Language);
            using var service=new HelpService(File.Exists(Path.Combine(folder,topic+".md"))?folder:null);
            string title=L.T("ffsetup.helpTitle");
            HelpService.ShowHelp(this,title,service.ReadForDialog(topic,title));
        };
        choices.Controls.AddRange([staticBuild,sharedBuild,help]);body.Controls.Add(choices);
        body.Controls.Add(TextLine(L.T("ffsetup.descriptions")));
        body.Controls.AddRange([progress,status]);
        downloadTarget.Controls.AddRange([downloadVersion,downloadLink]);
        downloadLink.LinkClicked+=(_,_)=>{if(downloadLink.Tag is string url)OpenUrl(url);};
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=62,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12),WrapContents=false};
        yes.Text=L.T("ffsetup.yes");browse.Text=L.T("ffsetup.browse");no.Text=L.T("ffsetup.no");
        footer.Controls.Add(no);if(!update)footer.Controls.Add(browse);footer.Controls.Add(yes);Controls.Add(body);Controls.Add(downloadTarget);Controls.Add(footer);AcceptButton=yes;CancelButton=no;
        SizeChanged+=(_,_)=>downloadLink.MaximumSize=downloadVersion.MaximumSize=new Size(Math.Max(1,ClientSize.Width-48),0);
        yes.Click+=async(_,_)=>await Download();browse.Click+=async(_,_)=>await Browse();no.Click+=(_,_)=>RequestClose();
        sharedBuild.CheckedChanged+=(_,_)=>ShowDownloadTarget();
        Shown+=async(_,_)=>await LoadDownloadTargets();
        FormClosing+=(_,e)=>{if(busy){closeRequested=true;cancellation.Cancel();e.Cancel=true;}};
        FormClosed+=(_,_)=>{cancellation.Cancel();cancellation.Dispose();};new ThemeStyler(this).ApplySettingsDefaults();
    }
    async Task LoadDownloadTargets()
    {
        try
        {
            staticAsset=sharedAsset=null;ShowDownloadTarget();
            string? release=await (releaseLookup??=FfmpegInstaller.ReadReleaseAsync(cancellation.Token));
            if(IsDisposed||Disposing||release is null)return;
            FfmpegInstaller.Asset? Find(bool shared)
            {
                try{return FfmpegInstaller.SelectAsset(release,shared);}
                catch(IOException){return null;}
            }
            staticAsset=Find(false);sharedAsset=Find(true);ShowDownloadTarget();
        }
        catch(Exception error)when(error is OperationCanceledException or System.Text.Json.JsonException){ }
    }
    void ShowDownloadTarget()
    {
        bool shared=sharedBuild.Checked;
        var asset=shared?sharedAsset:staticAsset;
        downloadTarget.Visible=downloadVersion.Visible=downloadLink.Visible=asset is not null;
        downloadLink.Tag=asset?.Url;
        if(asset is null)return;
        downloadVersion.Text=L.T("ffsetup.resolvedBuild",asset.Branch,L.T(shared?"ffsetup.shared":"ffsetup.static"));
        downloadLink.Text=asset.Url;
    }
    void OpenUrl(string address)
    {
        try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address){UseShellExecute=true});}
        catch(Exception e){HelpService.ShowText(this,Text,e.Message);}
    }
    void RequestClose(){if(busy){closeRequested=true;cancellation.Cancel();}else Close();}
    void SetBusy(bool value)
    {
        busy=value;yes.Enabled=browse.Enabled=staticBuild.Enabled=sharedBuild.Enabled=!value;progress.Visible=value;
        no.Text=L.T(value?"ffsetup.cancel":"ffsetup.no");
    }
    void SaveFolder(string folder)
    {
        string previous=settings.ToolsFolder,previousApproval=settings.ToolsFolderApproval;
        try{settings.ToolsFolder=ToolPaths.Store(folder,AppContext.BaseDirectory);ToolsFolderTrust.Record(settings);ToolPaths.Configure(settings);}
        catch{settings.ToolsFolder=previous;settings.ToolsFolderApproval=previousApproval;ToolPaths.Configure(settings);throw;}
    }
    async Task Download()
    {
        SetBusy(true);
        try
        {
            var report=new Progress<string>(value=>{if(!IsDisposed)status.Text=value;});
            string root=Path.Combine(AppContext.BaseDirectory,"tools");
            bool shared=sharedBuild.Checked;
            if(releaseLookup is null||releaseLookup.IsCompletedSuccessfully&&releaseLookup.Result is null)
            {
                releaseLookup=null;
                _=LoadDownloadTargets();
            }
            string folder=await FfmpegInstaller.InstallAsync(shared,root,report,cancellation.Token,releaseLookup);
            SaveFolder(folder);
            DialogResult=DialogResult.OK;closeRequested=true;
        }
        catch(OperationCanceledException){status.Text=L.T("ffsetup.cancelled");}
        catch(Exception e){releaseLookup=null;status.Text=L.T("ffsetup.failed",e.Message);}
        finally{SetBusy(false);if(closeRequested)Close();}
    }
    async Task Browse()
    {
        using var picker=new OpenFileDialog{Title=L.T("ffsetup.browseTitle"),Filter="ffmpeg.exe|ffmpeg.exe",CheckFileExists=true};
        if(picker.ShowDialog(this)!=DialogResult.OK)return;
        SetBusy(true);
        try
        {
            status.Text=L.T("ffsetup.checking");string folder=Path.GetDirectoryName(picker.FileName)!;
            await FfmpegInstaller.ValidateAsync(folder,false,cancellation.Token);SaveFolder(folder);DialogResult=DialogResult.OK;closeRequested=true;
        }
        catch(OperationCanceledException){status.Text=L.T("ffsetup.cancelled");}
        catch(Exception e){status.Text=L.T("ffsetup.failed",e.Message);}
        finally{SetBusy(false);if(closeRequested)Close();}
    }
    internal static void OfferIfMissing(Settings settings)
    {
        if(!FfmpegInstaller.Missing(settings))return;
        using var dialog=new FfmpegSetupForm(settings);dialog.ShowDialog();
    }
}
