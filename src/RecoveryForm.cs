namespace FreedomSnapRec;
internal sealed class RecoveryForm : Form
{
    readonly string folder;readonly HelpService help=new();
    internal readonly ListBox Items=new(){Dock=DockStyle.Fill,HorizontalScrollbar=true,IntegralHeight=false};
    internal readonly TextBox Details=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false};
    internal readonly Button RecoverButton=new(){AutoSize=true},RecoverAllButton=new(){AutoSize=true},RefreshButton=new(){AutoSize=true},CloseButton=new(){AutoSize=true};
    internal Func<RecoveryCandidate,IProgress<string>?,CancellationToken,Task<RecoveryResult>>? RecoveryExecutor=null;
    internal readonly Label Status=new(){AutoSize=true,MaximumSize=new Size(740,0)};
    readonly Settings? toolsSettings;
    CancellationTokenSource? cancellation;bool busy,scanning;
    string? lastDestination;
    internal RecoveryForm(string folder,IReadOnlyList<RecoveryCandidate>? initial=null,Settings? toolsSettings=null)
    {
        this.toolsSettings=toolsSettings;this.folder=Path.GetFullPath(folder);Text=L.T("recovery.title");Font=new Font("맑은 고딕",10);Size=new Size(820,600);MinimumSize=new Size(600,440);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Padding=new Padding(12)};
        layout.RowStyles.Add(new(SizeType.AutoSize));layout.RowStyles.Add(new(SizeType.Percent,100));layout.RowStyles.Add(new(SizeType.Absolute,100));layout.RowStyles.Add(new(SizeType.AutoSize));layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        var intro=new Label{Text=L.T("recovery.intro"),AutoSize=true,MaximumSize=new Size(740,0),Margin=new Padding(3,3,3,10)};
        layout.SizeChanged+=(s,e)=>{int width=Math.Max(100,layout.ClientSize.Width-layout.Padding.Horizontal-6);intro.MaximumSize=new Size(width,0);Status.MaximumSize=new Size(width,0);};
        layout.Controls.Add(intro,0,0);layout.Controls.Add(Items,0,1);layout.Controls.Add(Details,0,2);layout.Controls.Add(Status,0,3);
        var buttons=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=true};RecoverButton.Text=L.T("recovery.recover");RecoverAllButton.Text=L.T("recovery.all");RefreshButton.Text=L.T("recovery.refresh");CloseButton.Text=L.T("ui.110");buttons.Controls.AddRange(new Control[]{RecoverButton,RecoverAllButton,RefreshButton,CloseButton});help.Add(buttons,"recording_recovery",L.T("recovery.title"),L.T("recovery.summary"));layout.Controls.Add(buttons,0,4);Controls.Add(layout);
        Items.SelectedIndexChanged+=(s,e)=>{Details.Text=Items.SelectedItem is RecoveryCandidate c?string.Join(Environment.NewLine,c.OriginalPaths):"";RefreshButtons();};
        RefreshButton.Click+=async(s,e)=>await ReloadAsync();RecoverButton.Click+=async(s,e)=>{if(Items.SelectedItem is RecoveryCandidate c && PickDestination(Path.GetDirectoryName(c.Stem)!) is string dest)await RecoverSelectedAsync(dest);};CloseButton.Click+=(s,e)=>{if(busy)cancellation?.Cancel();else Close();};
        RecoverAllButton.Click+=async(_,_)=>{if(PickDestination(folder) is string dest)await RecoverAllAsync(dest);};
        FormClosing+=(s,e)=>{if(busy){e.Cancel=!scanning;cancellation?.Cancel();}};
        Shown+=async(s,e)=>{if(initial is not null)SetItems(initial);else await ReloadAsync();};RefreshButtons();
    }
    string? PickDestination(string initialFolder)
    {
        using var picker=new FolderBrowserDialog{Description=L.T("recovery.destination"),UseDescriptionForTitle=true,SelectedPath=lastDestination??initialFolder};
        if(picker.ShowDialog(this)!=DialogResult.OK)return null;
        lastDestination=picker.SelectedPath;
        return lastDestination;
    }
    void RefreshButtons(){RecoverButton.Enabled=!busy&&Items.SelectedItem is RecoveryCandidate;RecoverAllButton.Enabled=!busy&&Items.Items.Count>0;RefreshButton.Enabled=!busy;Items.Enabled=!busy;CloseButton.Text=L.T(busy?"recovery.cancel":"ui.110");}
    void SetItems(IReadOnlyList<RecoveryCandidate> candidates){Items.Items.Clear();Items.Items.AddRange(candidates.Cast<object>().ToArray());if(Items.Items.Count>0)Items.SelectedIndex=0;Status.Text=L.T(candidates.Count>0?"recovery.found":"recovery.none",candidates.Count);RefreshButtons();}
    internal async Task ReloadAsync()
    {
        if(busy)return;
        using var scan=new CancellationTokenSource();
        var token=scan.Token;
        busy=scanning=true;cancellation=scan;RefreshButtons();
        Status.Text=L.T("recovery.scanning");
        try
        {
            var found=await Task.Run(()=>toolsSettings is null?RecordingRecovery.Scan(folder,token):RecordingRecovery.Scan(toolsSettings,token),token);
            token.ThrowIfCancellationRequested();
            if(!IsDisposed&&!Disposing)SetItems(found);
        }
        catch(OperationCanceledException)when(token.IsCancellationRequested){if(!IsDisposed&&!Disposing)Status.Text=L.T("recovery.scanCancelled");}
        catch(Exception e){if(!IsDisposed)Status.Text=e.Message;}
        finally{cancellation=null;busy=scanning=false;if(!IsDisposed)RefreshButtons();}
    }
    internal async Task RecoverSelectedAsync(string? destinationFolder=null)
    {
        if(busy||Items.SelectedItem is not RecoveryCandidate candidate)return;
        busy=true;cancellation=new();RefreshButtons();Status.Text=L.T("recovery.preparing");
        try
        {
            var progress=new Progress<string>(text=>{if(!IsDisposed)Status.Text=text;});
            var result=await RunRecovery(candidate,progress,cancellation.Token,destinationFolder);
            Status.Text=L.T(result.StatusKey);
            Details.Text=string.Join(Environment.NewLine,Describe(candidate,result).Append(L.T("recovery.originalsKept")));
        }
        catch(OperationCanceledException){Status.Text=L.T("recovery.cancelled");}
        catch(Exception e){Status.Text=L.T("recovery.failed");Details.Text=e.Message+Environment.NewLine+L.T("recovery.originalsKept");}
        finally{cancellation.Dispose();cancellation=null;busy=false;RefreshButtons();}
    }
    static IEnumerable<string> Describe(RecoveryCandidate candidate,RecoveryResult result)
    {
        yield return result.Path;
        if(result.IsPartial||result.VideoStatus==RecoveryVideoStatus.Unverified)
        {
            yield return L.T("recovery.originalPaths");
            var paths=candidate.OriginalPaths;
            if(result.Hdr10PlusVideoPath is {} tagged)paths=paths.Append(tagged);
            foreach(string path in paths.Distinct(StringComparer.OrdinalIgnoreCase))yield return path;
        }
        foreach(string note in result.Notes)yield return note;
    }
    Task<RecoveryResult> RunRecovery(RecoveryCandidate candidate,IProgress<string>? progress,CancellationToken token,string? destinationFolder)=>RecoveryExecutor is {} execute?execute(candidate,progress,token):Task.Run(()=>RecordingRecovery.Recover(candidate,progress,token,toolsSettings,destinationFolder:destinationFolder));
    internal async Task RecoverAllAsync(string? destinationFolder=null)
    {
        if(busy||Items.Items.Count==0)return;var queue=Items.Items.Cast<RecoveryCandidate>().ToArray();busy=true;cancellation=new();RefreshButtons();
        int success=0,failed=0,partial=0,unverified=0,audioWarnings=0,timingWarnings=0;bool cancelled=false;var details=new List<string>();
        try
        {
            for(int i=0;i<queue.Length;i++)
            {
                cancellation.Token.ThrowIfCancellationRequested();int number=i+1;var candidate=queue[i];Status.Text=L.T("recovery.batchProgress",number,queue.Length);
                try
                {
                    var progress=new Progress<string>(text=>{if(!IsDisposed)Status.Text=L.T("recovery.batchProgress",number,queue.Length)+" "+text;});
                    var result=await RunRecovery(candidate,progress,cancellation.Token,destinationFolder);
                    if(result.AudioLayoutWarning)audioWarnings++;
                    if(result.AudioTimingWarning)timingWarnings++;
                    if(result.IsPartial){partial++;details.Add(L.T(result.StatusKey));}
                    else if(result.VideoStatus==RecoveryVideoStatus.Unverified){unverified++;details.Add(L.T(result.StatusKey));}
                    else success++;
                    details.AddRange(Describe(candidate,result));
                }
                catch(OperationCanceledException){throw;}
                catch(Exception e){failed++;details.Add(candidate+": "+e.Message);}
            }
        }
        catch(OperationCanceledException){cancelled=true;}
        finally
        {
            cancellation.Dispose();cancellation=null;busy=false;
            if(!IsDisposed)
            {
                Status.Text=L.T(cancelled?"recovery.batchCancelled":"recovery.batchDone",success,failed);
                if(partial>0||unverified>0)Status.Text+=" "+L.T("recovery.batchVideoStatus",partial,unverified);
                if(audioWarnings>0)Status.Text+=" "+L.T("recovery.batchAudioLayoutWarnings",audioWarnings);
                if(timingWarnings>0)Status.Text+=" "+L.T("recovery.batchAudioTimingWarnings",timingWarnings);
                details.Add(L.T("recovery.originalsKept"));Details.Text=string.Join(Environment.NewLine,details);RefreshButtons();
            }
        }
    }
    protected override void Dispose(bool disposing){if(disposing){cancellation?.Cancel();help.Dispose();}base.Dispose(disposing);}
}
