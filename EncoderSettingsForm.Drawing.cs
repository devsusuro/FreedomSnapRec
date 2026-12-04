namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal TabPage DrawingPage=null!,OtherPage=null!;
    internal readonly HotkeyBox DrawingClearKeyBox=new(""){Width=160};
    internal readonly Dictionary<string,LiveNumericUpDown> AdjustmentEditors=new();
    void InitializeDrawingAndOtherSettings()
    {
        var drawing=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,WrapContents=false,FlowDirection=FlowDirection.TopDown,Padding=new Padding(12)};DrawingPage.Controls.Add(drawing);
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};row.Controls.Add(new Label{Text=L.T("draw.clearKey"),AutoSize=true,Margin=new Padding(3,6,12,3)});DrawingClearKeyBox.SetShortcut(settings.DrawingClearKey);row.Controls.Add(DrawingClearKeyBox);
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
    void ReadDrawingAndOtherSettings()
    {
        string key=DrawingClearKeyBox.Value;
        ValidateDrawingClearShortcut(settings,key);
        foreach(var (name,number) in AdjustmentEditors){var field=typeof(Settings).GetField(name)!;field.SetValue(settings,field.FieldType==typeof(int)?(object)(int)number.Value:number.Value);}
        settings.DrawingClearKey=key;
    }
    internal static void ValidateDrawingClearShortcut(Settings settings,string key)
    {
        if(key.Length>0)
        {
            var parsed=Native.ParseKey(key);
            foreach(string field in Settings.LocalTargetKeyFields.Concat(new[]{nameof(Settings.CompactKey)}))
            {
                string other=(string)typeof(Settings).GetField(field)!.GetValue(settings)!;
                if(other.Length>0&&Native.ParseKey(other)==parsed)throw new ArgumentException(L.T("draw.clearKeyConflict",other));
            }
            if(parsed==Native.ParseKey("Ctrl+Z")||parsed==Native.ParseKey("Ctrl+Shift+Z"))throw new ArgumentException(L.T("draw.clearKeyConflict",key));
        }
    }
}
