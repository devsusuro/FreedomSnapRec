namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal TabPage DrawingPage=null!,OtherPage=null!;
    internal readonly HotkeyBox DrawingClearKeyBox=new(""){Width=160};
    internal readonly Dictionary<string,LiveNumericUpDown> AdjustmentEditors=new();
    void InitializeDrawingAndOtherSettings()
    {
        var drawing=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12)};DrawingPage.Controls.Add(drawing);
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};row.Controls.Add(new Label{Text=L.T("draw.clearKey"),AutoSize=true,Margin=new Padding(3,6,12,3)});InitializeShortcutDraft("DrawingClearKey",DrawingClearKeyBox,settings.DrawingClearKey);row.Controls.Add(DrawingClearKeyBox);
        var clear=new Button{Name="drawingClearKeyClear",Text=L.T("webcam.clear"),AutoSize=true,Margin=new Padding(3,2,3,4)};clear.Click+=(_,_)=>DrawingClearKeyBox.ClearShortcut();row.Controls.Add(clear);drawing.Controls.Add(row);
        drawing.Controls.Add(new Label{Text=L.T("draw.clearKeyHint")+Environment.NewLine+Environment.NewLine+L.T("draw.toggleKeyHint"),AutoSize=true,MaximumSize=new Size(555,0),Margin=new Padding(3,12,3,3)});
        AddTargetShortcutsButton(drawing,"DrawingToggleKey");
        var other=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12)};OtherPage.Controls.Add(other);InitializeWindowsStartup(other);
        var scrollRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(3,3,3,14)};scrollRow.Controls.Add(new Label{Text=L.T("scroll.mainWheel"),AutoSize=true,Margin=new Padding(3,6,12,3)});
        var scroll=new LiveNumericUpDown{Name=nameof(Settings.MainScrollPixels),Width=100,Minimum=1,Maximum=1000,Value=Math.Clamp(settings.MainScrollPixels,1,1000)};AdjustmentEditors[nameof(Settings.MainScrollPixels)]=scroll;scrollRow.Controls.Add(scroll);scrollRow.Controls.Add(new Label{Text=L.T("scroll.mainWheelUnit"),AutoSize=true,Margin=new Padding(3,6,3,3)});other.Controls.Add(scrollRow);
        foreach(var (title,names) in new[]{("steps.fpsSmall",new[]{"FpsSmallStep"}),("steps.fpsLarge",new[]{"FpsLargeStep"}),("steps.keySmall",new[]{"KeyframeSmallSecondsStep","KeyframeSmallFramesStep"}),("steps.keyLarge",new[]{"KeyframeLargeSecondsStep","KeyframeLargeFramesStep"})})
        {
            var group=new FlowLayoutPanel{AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new Padding(3,3,3,14)};
            group.Controls.Add(new Label{Text=L.T(title),AutoSize=true,MaximumSize=new Size(555,0)});
            var values=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(12,3,3,3)};
            foreach(string name in names)
            {
                bool seconds=name.Contains("Seconds"),fps=name.StartsWith("Fps");
                var number=new LiveNumericUpDown{Name=name,Width=100,Minimum=seconds?.001m:1,Maximum=fps?240:100000,DecimalPlaces=seconds?3:0,Increment=seconds?.1m:1,Value=Convert.ToDecimal(typeof(Settings).GetField(name)!.GetValue(settings)),AccessibleName=L.T(title)+(fps?"":L.T(seconds?"keyframe.seconds":"keyframe.frames"))};
                AdjustmentEditors[name]=number;values.Controls.Add(number);values.Controls.Add(new Label{Text=L.T(fps?"steps.fpsUnit":seconds?"keyframe.seconds":"keyframe.frames"),AutoSize=true,Margin=new Padding(3,6,18,3)});
            }
            group.Controls.Add(values);other.Controls.Add(group);
        }
    }
    internal string[] RejectedShortcutConflicts=[],RejectedDraftShortcutConflicts=[];
    readonly Dictionary<string,(HotkeyBox Box,string Initial)> shortcutDraftFields=new();
    readonly HashSet<string> editedShortcutFields=new();
    void InitializeShortcutDraft(string key,HotkeyBox box,string value)
    {
        box.SetShortcut(value);
        shortcutDraftFields[key]=(box,value);
        box.ValueCommitted+=()=>editedShortcutFields.Add(key);
    }
    bool ShortcutWasEdited(string key,HotkeyBox box,string initial)
        =>editedShortcutFields.Contains(key)||box.Value!=initial;
    Dictionary<string,string> ReadEditedShortcuts()=>shortcutDraftFields
        .Where(pair=>ShortcutWasEdited(pair.Key,pair.Value.Box,pair.Value.Initial))
        .ToDictionary(pair=>pair.Key,pair=>pair.Value.Box.Value);
    internal void SynchronizeShortcutFromMain(string key,string value)
    {
        if(!shortcutDraftFields.TryGetValue(key,out var field)||ShortcutWasEdited(key,field.Box,field.Initial))return;
        field.Box.SynchronizeShortcut(value);
        if(key=="WebcamPreviewKey")TextSharedPreviewKey.SynchronizeShortcut(value);
        shortcutDraftFields[key]=(field.Box,value);
    }
    void ReadDrawingAndOtherSettings()
    {
        foreach(var (name,number) in AdjustmentEditors){var field=typeof(Settings).GetField(name)!;field.SetValue(settings,field.FieldType==typeof(int)?(object)(int)number.Value:number.Value);}
    }
    internal static void ValidateDrawingHistoryKey(string key)
    {
        if(string.IsNullOrWhiteSpace(key))return;
        if(IsDrawingHistoryKey(key))
            throw new ArgumentException(L.T("draw.clearKeyConflict",key));
    }
    internal static bool IsDrawingHistoryKey(string key)
    {
        var parsed=Native.ParseKey(key);
        return parsed.Key==(uint)Keys.Z&&(parsed.Mod&15) is 2 or 6;
    }
    internal static (Dictionary<string,string> Values,string[] Conflicts,string[] DraftConflicts) ResolveShortcutDraft(
        Settings settings,IReadOnlyDictionary<string,string> draft)
    {
        var saved=MainForm.SnapshotShortcuts(settings);
        var proposed=new Dictionary<string,string>(saved);
        var pending=draft.Where(pair=>saved[pair.Key]!=pair.Value).ToDictionary();
        var rejected=new Dictionary<string,string[]>();
        foreach(var (key,value) in pending)proposed[key]=value;
        // Evaluate each pass against one final candidate map, so swaps are order-independent.
        // Restoring a rejected field may block another proposed key on the next pass.
        while(pending.Count>0)
        {
            var collisions=pending.Select(pair=>(pair.Key,Fields:MainForm.ShortcutConflicts(proposed,pair.Key,pair.Value).ToArray()))
                .Where(item=>item.Fields.Length>0).ToArray();
            if(collisions.Length==0)break;
            foreach(var (key,fields) in collisions)
            {
                rejected.Add(key,fields);pending.Remove(key);proposed[key]=saved[key];
            }
        }
        var actual=new HashSet<string>();
        var draftConflicts=new HashSet<string>();
        foreach(var (key,fields) in rejected)
        {
            var owners=MainForm.ShortcutConflicts(proposed,key,draft[key]).ToArray();
            if(owners.Length>0)actual.UnionWith(owners);
            else{draftConflicts.Add(key);draftConflicts.UnionWith(fields);}
        }
        return (proposed,actual.ToArray(),draftConflicts.ToArray());
    }
}
