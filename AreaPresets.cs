namespace FreedomSnapRec;

internal static class AreaPresets
{
    internal const string EmptyLabel="---------------";
    internal static string Describe(Rectangle r)=>$"{r.Width}×{r.Height}  ({r.X}, {r.Y})";
    internal static void ValidateName(string name,IEnumerable<string> names,string? original=null)
    {
        if(string.IsNullOrWhiteSpace(name)||name==EmptyLabel||name!=name.Trim()||name.Any(char.IsControl)||name.IndexOfAny(new[]{'=','[',']',';'})>=0)throw new ArgumentException(L.T("ui.094"));
        if(name!=original&&names.Contains(name,StringComparer.Ordinal))throw new ArgumentException(L.T("presets.duplicate"));
    }
    internal static bool AcceptName(string name,IEnumerable<string> names,string? original,bool allowOverwrite,Func<bool> confirm)
    {
        ValidateName(name,Array.Empty<string>(),original);
        if(name!=original&&names.Contains(name,StringComparer.Ordinal)){if(!allowOverwrite)ValidateName(name,names,original);return confirm();}return true;
    }
    internal static string NumberedName(string name,IEnumerable<string> names)
    {
        var existing=new HashSet<string>(names,StringComparer.Ordinal);
        for(int number=1;;number++)
        {
            string candidate=name+" ("+number.ToString(System.Globalization.CultureInfo.InvariantCulture)+")";
            if(!existing.Contains(candidate))return candidate;
        }
    }
    internal static string? AskName(IWin32Window owner,string title,string initial,IEnumerable<string> names,string? original=null,bool allowOverwrite=false,string overwriteMessageKey="presets.overwrite")
    {
        using var dialog=new Form{Text=title,Size=new Size(460,160),MinimumSize=new Size(340,160),StartPosition=FormStartPosition.CenterParent,Font=new Font("맑은 고딕",11,FontStyle.Regular,GraphicsUnit.Point),MinimizeBox=false,MaximizeBox=false};
        var input=new TextBox{Text=initial,Dock=DockStyle.Top};
        var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(6)};
        var cancel=new Button{Text=L.T("settings.cancel"),AutoSize=true,DialogResult=DialogResult.Cancel};
        var ok=new Button{Text=L.T("settings.save"),AutoSize=true};ok.Margin=new Padding(3,3,43,3);actions.Controls.Add(cancel);actions.Controls.Add(ok);dialog.Controls.Add(input);dialog.Controls.Add(actions);dialog.AcceptButton=ok;dialog.CancelButton=cancel;
        ok.Click+=(s,e)=>
        {
            try
            {
                string requested=input.Text.Trim();
                bool Confirm()
                {
                    using var confirmation=new PresetOverwriteForm(title,L.T(overwriteMessageKey));
                    var result=confirmation.ShowDialog(dialog);
                    if(result==DialogResult.Retry)requested=NumberedName(requested,names);
                    return result is DialogResult.Yes or DialogResult.Retry;
                }
                if(AcceptName(requested,names,original,allowOverwrite,Confirm))
                {
                    input.Text=requested;
                    dialog.DialogResult=DialogResult.OK;
                }
            }
            catch(ArgumentException error){HelpService.ShowText(dialog,title,error.Message);}
        };
        dialog.Shown+=(s,e)=>{input.Focus();input.SelectAll();};
        return dialog.ShowDialog(owner)==DialogResult.OK?input.Text.Trim():null;
    }
}

internal sealed class PresetEditorForm : Form
{
    internal sealed record Entry(string Name,Rectangle Area){public override string ToString()=>Name;}
    internal readonly ListBox Areas=new(){Dock=DockStyle.Fill,IntegralHeight=false,AllowDrop=true,HorizontalScrollbar=true};
    internal readonly Label Details=new(){Dock=DockStyle.Bottom,Height=28,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(0,2,0,0)};
    internal readonly Button Up=new(){Text="▲",Width=50},Down=new(){Text="▼",Width=50},Rename=new(){AutoSize=true},Delete=new(){AutoSize=true},ResetList=new(){AutoSize=true};
    internal readonly Button Save=new(){AutoSize=true,DialogResult=DialogResult.OK};
    readonly ToolTip shortcutTips=new(){AutoPopDelay=12000,ShowAlways=true};
    readonly string dragToken=Guid.NewGuid().ToString("N");
    const string DragFormat="FreedomSnapRec.SavedAreaOrder";
    Point dragStart;int dragIndex=-1;
    internal Dictionary<string,Rectangle> Result=>Areas.Items.Cast<Entry>().ToDictionary(x=>x.Name,x=>x.Area);
    readonly bool resolutionsOnly;
    internal PresetEditorForm(IEnumerable<KeyValuePair<string,Rectangle>> entries,bool resolutionsOnly=false)
    {
        this.resolutionsOnly=resolutionsOnly;Text=L.T(resolutionsOnly?"resolution.editor":"presets.editor");Size=new Size(580,460);MinimumSize=new Size(420,320);StartPosition=FormStartPosition.CenterParent;Font=new Font("맑은 고딕",11,FontStyle.Regular,GraphicsUnit.Point);MinimizeBox=false;MaximizeBox=false;
        Areas.Items.AddRange(entries.Select(x=>(object)new Entry(x.Key,x.Value)).ToArray());
        var heading=new Label{Name="presetEditorHeading",Text=L.T("presets.orderHint"),Dock=DockStyle.Top,Height=52,Padding=new Padding(8,2,8,2)};
        var body=new Panel{Dock=DockStyle.Fill,Padding=new Padding(8,0,8,0)};body.Controls.Add(Areas);body.Controls.Add(Details);
        var editButtons=new Panel{Dock=DockStyle.Bottom,Height=36,Padding=new Padding(8,0,8,0)};
        var leftButtons=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Location=new Point(8,0),Margin=Padding.Empty};editButtons.Controls.Add(leftButtons);
        Rename.Text=L.T(resolutionsOnly?"resolution.add":"presets.rename");Delete.Text=L.T("ui.019");leftButtons.Controls.AddRange(new Control[]{Up,Down,Rename,Delete});
        ResetList.Name="resetPresetList";ResetList.Text=L.T(resolutionsOnly?"presets.resetList":"presets.deleteAll");editButtons.Controls.Add(ResetList);
        int actionMinWidth=420;
        bool placing=false;void PlaceButtons(){if(placing)return;placing=true;try{ResetList.Size=ResetList.PreferredSize;ResetList.Location=new Point(editButtons.ClientSize.Width-8-ResetList.Width,leftButtons.Top+Delete.Top);editButtons.Height=Math.Max(leftButtons.Bottom,ResetList.Bottom)+2;MinimumSize=new Size(Math.Max(actionMinWidth,leftButtons.PreferredSize.Width+ResetList.Width+40),MinimumSize.Height);}finally{placing=false;}}
        editButtons.Layout+=(_,_)=>PlaceButtons();leftButtons.Layout+=(_,_)=>PlaceButtons();
        ResetList.Click+=(_,_)=>ResetEntries();PlaceButtons();
        var actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(8,0,8,0)};
        var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,AutoSize=true};var save=Save;save.Text=L.T("settings.save");save.Margin=new Padding(3,3,43,3);actions.Controls.AddRange(new Control[]{cancel,save});AcceptButton=save;CancelButton=cancel;
        Controls.Add(body);Controls.Add(editButtons);Controls.Add(actions);Controls.Add(heading);
        if(!resolutionsOnly)
        {
            actionMinWidth=Math.Max(actionMinWidth,AddCancelHint(this,actions));
            PlaceButtons();
        }
        shortcutTips.SetToolTip(save,"Ctrl+Enter");shortcutTips.SetToolTip(Delete,"Del");Disposed+=(_,_)=>shortcutTips.Dispose();
        Areas.SelectedIndexChanged+=(s,e)=>RefreshSelection();
        Up.Click+=(s,e)=>MoveSelected(-1);Down.Click+=(s,e)=>MoveSelected(1);Delete.Click+=(s,e)=>DeleteSelected();
        Rename.Click+=(s,e)=>{if(resolutionsOnly){using var input=new AreaResolutionForm(Areas.SelectedItem is Entry selected?selected.Area.Size:new Size(640,480));if(input.ShowDialog(this)==DialogResult.OK){var size=input.Result;int existing=Areas.Items.Cast<Entry>().ToList().FindIndex(x=>x.Area.Size==size);if(existing>=0)Areas.SelectedIndex=existing;else{Areas.Items.Add(new Entry(ResolutionPresets.Describe(size),new Rectangle(Point.Empty,size)));Areas.SelectedIndex=Areas.Items.Count-1;}RefreshSelection();}return;}if(Areas.SelectedItem is not Entry item)return;var name=AreaPresets.AskName(this,L.T("presets.rename"),item.Name,Areas.Items.Cast<Entry>().Select(x=>x.Name),item.Name);if(name is not null)RenameSelected(name);};
        Areas.MouseDown+=(s,e)=>{dragIndex=e.Button==MouseButtons.Left?Areas.IndexFromPoint(e.Location):-1;dragStart=e.Location;};
        Areas.MouseMove+=(s,e)=>
        {
            if(e.Button!=MouseButtons.Left||dragIndex<0)return;var threshold=SystemInformation.DragSize;
            if(new Rectangle(dragStart.X-threshold.Width/2,dragStart.Y-threshold.Height/2,threshold.Width,threshold.Height).Contains(e.Location))return;
            var data=new DataObject();data.SetData(DragFormat,dragToken+":"+dragIndex);dragIndex=-1;Areas.DoDragDrop(data,DragDropEffects.Move);
        };
        Areas.DragOver+=(s,e)=>{e.Effect=DragSource(e.Data)>=0?DragDropEffects.Move:DragDropEffects.None;};
        Areas.DragDrop+=(s,e)=>{int source=DragSource(e.Data);if(source<0)return;var point=Areas.PointToClient(new Point(e.X,e.Y));int target=Areas.IndexFromPoint(point);if(target<0)target=Areas.Items.Count;else if(point.Y>Areas.GetItemRectangle(target).Top+Areas.ItemHeight/2)target++;MoveToInsertion(source,target);};
        if(Areas.Items.Count>0)Areas.SelectedIndex=0;RefreshSelection();
    }
    internal static int AddCancelHint(Form form,FlowLayoutPanel footer)
    {
        var hint=new Label{Name="cancelChangesHint",Text=L.T("presets.cancelChangesHint"),AutoSize=true};
        form.Controls.Add(hint);
        hint.BringToFront();
        void PositionHint()
        {
            hint.Location=new Point(footer.Left+footer.Padding.Left,
                footer.Top+footer.Padding.Top+(footer.ClientSize.Height-footer.Padding.Vertical-hint.Height)/2);
        }
        footer.Layout+=(_,_)=>PositionHint();
        footer.LocationChanged+=(_,_)=>PositionHint();
        int minimumWidth=hint.PreferredWidth+footer.GetPreferredSize(Size.Empty).Width+8+
            form.Width-form.ClientSize.Width;
        form.MinimumSize=new Size(Math.Max(form.MinimumSize.Width,minimumWidth),form.MinimumSize.Height);
        if(form.Width<minimumWidth)form.Width=minimumWidth;
        PositionHint();
        return minimumWidth;
    }
    protected override bool ProcessCmdKey(ref Message message,Keys keyData)
    {
        if(keyData==(Keys.Control|Keys.Enter)){Save.PerformClick();return true;}
        if(keyData==Keys.Delete){Delete.PerformClick();return true;}
        return base.ProcessCmdKey(ref message,keyData);
    }
    int DragSource(IDataObject? data)
    {
        string? text=data?.GetData(DragFormat,false) as string;
        return text?.StartsWith(dragToken+":",StringComparison.Ordinal)==true&&int.TryParse(text[(dragToken.Length+1)..],out int index)&&index>=0&&index<Areas.Items.Count?index:-1;
    }
    internal void MoveSelected(int delta)
    {
        int index=Areas.SelectedIndex,target=index+delta;if(index<0||target<0||target>=Areas.Items.Count)return;
        MoveToInsertion(index,target>index?target+1:target);
    }
    internal void MoveToInsertion(int source,int target)
    {
        if(source<0||source>=Areas.Items.Count)return;target=Math.Clamp(target,0,Areas.Items.Count);var item=Areas.Items[source];if(source<target)target--;
        Areas.Items.RemoveAt(source);Areas.Items.Insert(target,item);Areas.SelectedIndex=target;RefreshSelection();
    }
    internal void RenameSelected(string name)
    {
        if(Areas.SelectedItem is not Entry item)return;AreaPresets.ValidateName(name,Areas.Items.Cast<Entry>().Select(x=>x.Name),item.Name);int index=Areas.SelectedIndex;Areas.Items[index]=item with{Name=name};Areas.SelectedIndex=index;RefreshSelection();
    }
    internal void DeleteSelected()
    {
        int index=Areas.SelectedIndex;if(index<0)return;Areas.Items.RemoveAt(index);if(Areas.Items.Count>0)Areas.SelectedIndex=Math.Min(index,Areas.Items.Count-1);RefreshSelection();
    }
    internal void ResetEntries()
    {
        Areas.Items.Clear();if(resolutionsOnly)Areas.Items.AddRange(ResolutionPresets.Defaults().Select(v=>(object)new Entry(ResolutionPresets.Describe(v),new Rectangle(Point.Empty,v))).ToArray());if(Areas.Items.Count>0)Areas.SelectedIndex=0;RefreshSelection();
    }
    void RefreshSelection()
    {
        int index=Areas.SelectedIndex;Up.Enabled=index>0;Down.Enabled=index>=0&&index<Areas.Items.Count-1;Rename.Enabled=resolutionsOnly||index>=0;Delete.Enabled=index>=0;
        Details.Text=Areas.SelectedItem is Entry item?resolutionsOnly?ResolutionPresets.Describe(item.Area.Size):L.T("presets.details",AreaPresets.Describe(item.Area)):L.T(resolutionsOnly?"resolution.noSelection":"presets.noSelection");
    }
}
