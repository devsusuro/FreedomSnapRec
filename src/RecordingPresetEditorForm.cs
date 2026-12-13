namespace FreedomSnapRec;
internal sealed class RecordingPresetEditorForm:Form
{
    internal readonly ListBox Presets=new(){Dock=DockStyle.Fill,IntegralHeight=false,HorizontalScrollbar=true};
    internal readonly Button Up=new(){Text="▲",Width=45},Down=new(){Text="▼",Width=45},LoadPreset=new(){AutoSize=true},Rename=new(){AutoSize=true},Delete=new(){AutoSize=true};
    internal readonly Button Save=new(){AutoSize=true,DialogResult=DialogResult.OK};
    readonly ToolTip shortcutTips=new(){AutoPopDelay=12000,ShowAlways=true};
    readonly Label details=new(){Dock=DockStyle.Bottom,Height=32,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
    readonly Settings current;
    internal List<RecordingPreset> Result=>Presets.Items.Cast<RecordingPreset>().ToList();
    internal RecordingPreset? SelectedToLoad;
    internal RecordingPresetEditorForm(IEnumerable<RecordingPreset> presets,Settings current)
    {
        this.current=current;
        Text=L.T("recPresets.editor");Font=new Font("맑은 고딕",11);Size=new(720,460);MinimumSize=new(620,320);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;MaximizeBox=false;
        Presets.DisplayMember=nameof(RecordingPreset.Name);Presets.Items.AddRange(presets.Cast<object>().ToArray());
        var heading=new Label{Dock=DockStyle.Top,Height=44,Padding=new Padding(8,3,8,3),Text=L.T("recPresets.orderHint")};
        var body=new Panel{Dock=DockStyle.Fill,Padding=new Padding(8,0,8,0)};body.Controls.Add(Presets);body.Controls.Add(details);
        var edits=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,WrapContents=false,Padding=new Padding(8,0,8,0)};
        LoadPreset.Text=L.T("recPresets.load");LoadPreset.Font=new Font(Font,FontStyle.Bold);int originalLoadWidth=LoadPreset.PreferredSize.Width;LoadPreset.Text+="\n(Enter)";LoadPreset.AutoSize=false;LoadPreset.Size=new Size((int)Math.Ceiling(originalLoadWidth*1.5),Math.Max(52,LoadPreset.PreferredSize.Height));Rename.Text=L.T("presets.rename");Delete.Text=L.T("ui.019");edits.Controls.AddRange([Up,Down,LoadPreset,Rename,Delete]);
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,FlowDirection=FlowDirection.RightToLeft,AutoSize=true,Padding=new Padding(8,2,8,4)};
        var cancel=new Button{Text=L.T("settings.cancel"),AutoSize=true,DialogResult=DialogResult.Cancel};var save=Save;save.Text=L.T("settings.save");save.Margin=new Padding(3,3,43,3);footer.Controls.AddRange([cancel,save]);AcceptButton=LoadPreset;CancelButton=cancel;
        shortcutTips.SetToolTip(save,"Ctrl+Enter");shortcutTips.SetToolTip(Delete,"Del");Disposed+=(_,_)=>shortcutTips.Dispose();
        Controls.Add(body);Controls.Add(edits);Controls.Add(footer);Controls.Add(heading);
        PresetEditorForm.AddCancelHint(this,footer);
        Up.Click+=(_,_)=>MoveSelected(-1);Down.Click+=(_,_)=>MoveSelected(1);Delete.Click+=(_,_)=>DeleteSelected();
        Rename.Click+=(_,_)=>{if(Presets.SelectedItem is not RecordingPreset {DamagedSection:null} p)return;string? name=AreaPresets.AskName(this,L.T("presets.rename"),p.Name,Result.Where(x=>x.DamagedSection is null).Select(x=>x.Name),p.Name);if(name is not null)RenameSelected(name);};
        LoadPreset.Click+=(_,_)=>{if(!LoadPreset.Enabled||Presets.SelectedItem is not RecordingPreset p)return;SelectedToLoad=p;DialogResult=DialogResult.OK;Close();};
        Presets.MouseDoubleClick+=(_,e)=>{if(e.Button!=MouseButtons.Left)return;int index=Presets.IndexFromPoint(e.Location);if(index<0)return;Presets.SelectedIndex=index;LoadPreset.PerformClick();};
        Presets.SelectedIndexChanged+=(_,_)=>RefreshSelection();if(Presets.Items.Count>0)Presets.SelectedIndex=0;RefreshSelection();
    }
    protected override bool ProcessCmdKey(ref Message message,Keys keyData)
    {
        if(keyData==(Keys.Control|Keys.Enter)){Save.PerformClick();return true;}
        if(keyData==Keys.Delete){Delete.PerformClick();return true;}
        if(keyData==Keys.Enter){LoadPreset.PerformClick();return true;}
        return base.ProcessCmdKey(ref message,keyData);
    }
    internal void MoveSelected(int delta)
    {
        int i=Presets.SelectedIndex,j=i+delta;if(i<0||j<0||j>=Presets.Items.Count)return;object value=Presets.Items[i];Presets.Items.RemoveAt(i);Presets.Items.Insert(j,value);Presets.SelectedIndex=j;RefreshSelection();
    }
    internal void RenameSelected(string name)
    {
        if(Presets.SelectedItem is not RecordingPreset {DamagedSection:null} p)return;AreaPresets.ValidateName(name,Result.Where(x=>x.DamagedSection is null).Select(x=>x.Name),p.Name);int index=Presets.SelectedIndex;Presets.Items[index]=p with{Name=name};Presets.SelectedIndex=index;RefreshSelection();
    }
    internal void DeleteSelected()
    {
        int i=Presets.SelectedIndex;if(i<0)return;Presets.Items.RemoveAt(i);if(Presets.Items.Count>0)Presets.SelectedIndex=Math.Min(i,Presets.Items.Count-1);RefreshSelection();
    }
    void RefreshSelection()
    {
        int i=Presets.SelectedIndex;Up.Enabled=i>0;Down.Enabled=i>=0&&i<Presets.Items.Count-1;Delete.Enabled=i>=0;
        Rename.Enabled=Presets.SelectedItem is RecordingPreset {DamagedSection:null};
        LoadPreset.Enabled=false;
        if(Presets.SelectedItem is not RecordingPreset preset){details.Text=L.T("recPresets.empty");return;}
        try{details.Text=preset.Describe(current);LoadPreset.Enabled=true;}
        catch(InvalidDataException error){details.Text=error.Message;}
    }
}
