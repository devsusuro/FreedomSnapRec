namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly ContextMenuStrip presetMenu=new();
    readonly Font presetMenuFont=new("맑은 고딕",10,FontStyle.Regular,GraphicsUnit.Point);
    sealed record EmptyPresetChoice{public override string ToString()=>AreaPresets.EmptyLabel;}
    readonly EmptyPresetChoice emptyPreset=new();
    FlowLayoutPanel presetActions=null!;
    CheckBox areaToggleButton=null!;
    readonly ToolTip areaToggleHint=new(){AutoPopDelay=12000,ShowAlways=true};
    void RefreshAreaToggleHint(){if(areaToggleButton is not null)areaToggleHint.SetToolTip(areaToggleButton,L.T("hotkeys.current",string.IsNullOrWhiteSpace(settings.HideKey)?L.T("hotkeys.none"):settings.HideKey));}
    void InitializePresetRow()
    {
        presetMenu.Font=presetMenuFont;
        var row=new TableLayoutPanel{Width=570,MinimumSize=new Size(570,0),MaximumSize=new Size(570,0),AutoSize=true,ColumnCount=3,RowCount=2,Margin=new Padding(3),GrowStyle=TableLayoutPanelGrowStyle.FixedSize};
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var title=new Label{Text=L.T("ui.016"),AutoSize=true,TextAlign=ContentAlignment.MiddleLeft,Anchor=AnchorStyles.Left,Margin=new Padding(0,0,10,0)};
        row.Controls.Add(title,0,0);presets.Width=350;presets.Anchor=AnchorStyles.Top|AnchorStyles.Left;presets.MinimumSize=new Size(80,0);presets.Margin=new Padding(0,3,0,3);row.Controls.Add(presets,1,0);
        presetActions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};row.Controls.Add(presetActions,1,1);
        var actions=new (string Key,Action Run)[]{("ui.017",SavePreset),("presets.rename",RenamePreset),("ui.019",DeletePreset),("presets.edit",EditPresets)};
        foreach(var item in actions)
        {
            var action=item.Run;var button=new Button{Text=L.T(item.Key),AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new Size(0,28),Margin=new Padding(0,3,6,3),Padding=new Padding(6,1,6,1)};
            button.Click+=(s,e)=>Try(action);presetActions.Controls.Add(button);
        }
        areaToggleButton=new CheckBox{Appearance=Appearance.Button,AutoCheck=false,TextAlign=ContentAlignment.MiddleCenter,Text=L.T("ui.015"),Height=60,Dock=DockStyle.Fill,Margin=new Padding(8,3,0,3)};
        areaToggleButton.Click+=(s,e)=>ToggleArea();row.Controls.Add(areaToggleButton,2,0);row.SetRowSpan(areaToggleButton,2);ArrangeAreaToggleButton();
        areaToggleButton.MouseEnter+=(_,_)=>RefreshAreaToggleHint();Disposed+=(_,_)=>areaToggleHint.Dispose();
        panel.Controls.Add(row);RefreshPresets();
        presets.SelectedIndexChanged+=(s,e)=>RefreshPresetAvailability();
        presets.SelectionChangeCommitted+=(s,e)=>Try(LoadPreset);
        presets.DropDown+=(s,e)=>presets.DropDownWidth=Math.Max(presets.Width,Math.Min(900,presets.Items.Cast<object>().Select(n=>TextRenderer.MeasureText(n.ToString(),presets.Font).Width+30).DefaultIfEmpty(0).Max()));
        var areaMenuFilter=new AreaMenuSwitch(this);
        Application.AddMessageFilter(areaMenuFilter);
        area.PresetMenuRequested+=_=>Try(()=>ShowAreaMenu(MouseButtons.Right));
        area.ResolutionRequested+=()=>Try(()=>ShowAreaMenu(MouseButtons.Left));
        Disposed+=(s,e)=>{Application.RemoveMessageFilter(areaMenuFilter);presetMenu.Dispose();resolutionMenu.Dispose();presetMenuFont.Dispose();};
    }
    void ArrangeAreaToggleButton()
    {
        if(areaToggleButton is null)return;
        // Let the two-line English title use both rows instead of enlarging the drop-down row.
        var row=(TableLayoutPanel)areaToggleButton.Parent!;var title=row.Controls.OfType<Label>().Single();bool english=L.Language=="en-US";
        row.SetRowSpan(title,english?2:1);title.Anchor=english?AnchorStyles.Top|AnchorStyles.Left:AnchorStyles.Left;
        // Keep the outside margin; halve only the three inter-button gaps in English.
        foreach(var button in presetActions.Controls.OfType<Button>().Take(3))
        {var margin=button.Margin;button.Margin=new Padding(margin.Left,margin.Top,L.Language=="en-US"?3:6,margin.Bottom);}
        areaToggleButton.Width=areaToggleButton.Text.ReplaceLineEndings("\n").Split('\n').Max(line=>TextRenderer.MeasureText(line,areaToggleButton.Font).Width)+20;
        RefreshAreaToggleHint();
    }
    void RefreshPresets(string? selected=null)
    {
        selected??=presets.SelectedItem as string;presets.BeginUpdate();
        try{presets.Items.Clear();presets.Items.Add(emptyPreset);presets.Items.AddRange(settings.Presets.Keys.ToArray());presets.SelectedItem=selected;if(presets.SelectedIndex<0)presets.SelectedIndex=0;}
        finally{presets.EndUpdate();}
        RefreshPresetAvailability();
    }
    void RefreshPresetAvailability()
    {
        if(closingMain||Disposing||IsDisposed)return;
        presets.Enabled=!TargetBusy;
        if(presetActions is null)return;var buttons=presetActions.Controls.OfType<Button>().ToArray();
        buttons[1].Enabled=buttons[2].Enabled=presets.SelectedItem is string name&&settings.Presets.ContainsKey(name);
    }
    Rectangle CurrentPresetArea=>settings.CaptureTarget=="Rectangle"?area.CaptureArea:settings.Area;
    void SaveEditedAreaPresets(Action undoEdit)
    {
        try{settings.SaveAreasOnly();}
        catch(PresetFileChangedException)
        {
            undoEdit();settings.LoadSeparateAreas();RefreshPresets();throw;
        }
        catch{undoEdit();throw;}
    }
    void CommitPresets(Dictionary<string,Rectangle> next,string? selected=null)
    {
        var previous=settings.Presets;settings.Presets=next;
        SaveEditedAreaPresets(()=>settings.Presets=previous);
        RefreshPresets(selected);
        if(next.Count<previous.Count){presets.SelectedIndex=0;RefreshPresetAvailability();}
    }
    int presetDialogDepth;
    void PresetDialog(Action action)
    {
        bool previous=editingEncoderSettings;editingEncoderSettings=true;presetDialogDepth++;
        try{action();}finally{presetDialogDepth--;editingEncoderSettings=previous;}
    }
    void SavePreset()=>SavePresetFor(this);
    void SavePresetFor(IWin32Window owner)=>PresetDialog(()=>
    {
        var current=CurrentPresetArea;var name=AreaPresets.AskName(owner,L.T("ui.017"),AreaPresets.Describe(current),settings.Presets.Keys,allowOverwrite:true);
        if(name is null)return;var next=new Dictionary<string,Rectangle>(settings.Presets){[name]=current};CommitPresets(next,name);
    });
    void RenamePreset()=>PresetDialog(()=>
    {
        if(presets.SelectedItem is not string old)return;var name=AreaPresets.AskName(this,L.T("presets.rename"),old,settings.Presets.Keys,old);if(name is null||name==old)return;
        var next=settings.Presets.ToDictionary(x=>x.Key==old?name:x.Key,x=>x.Value);CommitPresets(next,name);
    });
    void LoadPreset()
    {
        if(presets.SelectedItem is not string)return;
        if(TargetBusy||area.Locked)throw new InvalidOperationException(L.T("ui.090"));
        if(presets.SelectedItem is string name&&settings.Presets.TryGetValue(name,out var rectangle))
        {UseCustomArea();settings.Area=rectangle;settings.RectangleArea=rectangle;area.SetArea(rectangle);UpdateAreaVisibility();RefreshPendingSettings();}
    }
    void DeletePreset()
    {
        if(presets.SelectedItem is not string name)return;var next=new Dictionary<string,Rectangle>(settings.Presets);next.Remove(name);CommitPresets(next);
    }
    void EditPresets()=>EditPresetsFor(this);
    void EditPresetsFor(IWin32Window owner)=>PresetDialog(()=>
    {
        using var dialog=new PresetEditorForm(settings.Presets);if(dialog.ShowDialog(owner)==DialogResult.OK)CommitPresets(dialog.Result);
    });
    void EnterResolution()=>PresetDialog(()=>
    {
        if(TargetBusy||area.Locked)throw new InvalidOperationException(L.T("ui.090"));
        using var dialog=new AreaResolutionForm(CurrentPresetArea.Size);
        if(dialog.ShowDialog(area.Visible?area:this)==DialogResult.OK)ApplyManualResolution(dialog.Result);
    });
    internal void ApplyManualResolution(Size size)
    {
        if(TargetBusy||area.Locked)throw new InvalidOperationException(L.T("ui.090"));
        if(!ResolutionPresets.Valid(size))throw new ArgumentException(L.T("resolution.invalid"));
        var current=CurrentPresetArea;var next=new Rectangle(current.Location,size);
        UseCustomArea();settings.Area=next;settings.RectangleArea=next;area.SetArea(next);UpdateAreaVisibility();RefreshPendingSettings();
    }
    internal void BuildPresetMenu()
    {
        foreach(ToolStripItem previous in presetMenu.Items.Cast<ToolStripItem>().ToArray())previous.Dispose();presetMenu.Items.Clear();presetMenu.Items.Add(L.T("ui.017"),null,(s,e)=>Try(()=>SavePresetFor(area)));presetMenu.Items.Add(L.T("presets.editDetails"),null,(s,e)=>Try(()=>EditPresetsFor(area)));presetMenu.Items.Add(new ToolStripMenuItem(L.T("presets.manual"),null,(s,e)=>Try(EnterResolution)){Enabled=!TargetBusy&&!area.Locked});presetMenu.Items.Add(new ToolStripSeparator());
        foreach(var name in settings.Presets.Keys)
        {
            var item=new ToolStripMenuItem(name.Replace("&","&&")){Enabled=!TargetBusy&&!area.Locked,Checked=CurrentPresetArea==settings.Presets[name]};
            item.Click+=(s,e)=>Try(()=>{presets.SelectedItem=name;LoadPreset();});presetMenu.Items.Add(item);
        }
    }
}

