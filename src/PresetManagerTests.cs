using System.Reflection;
using System.Text.Json;

namespace FreedomSnapRec;
internal static class PresetManagerTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,Flags)!.GetValue(o)!;
    static object? Call(object o,string name,params object?[] args)=>o.GetType().GetMethod(name,Flags)!.Invoke(o,args);
    static void Snapshot(Form f,string path){f.Refresh();Application.DoEvents();using var image=new Bitmap(f.Width,f.Height);f.DrawToBitmap(image,new Rectangle(Point.Empty,f.Size));image.Save(path);}
    internal static void CheckProfileConflict(string directory)
    {
        Directory.CreateDirectory(directory);
        var results=new List<object>();
        foreach(string language in new[]{"ko-KR","en-US"})
        {
            try
            {
                L.Load(language);
                string folder=Path.Combine(directory,language);
                var first=new Settings(Path.Combine(folder,"a.ini"));
                first.Presets["keep"]=new(20,20,640,480);first.Save();
                var second=new Settings(Path.Combine(folder,"b.ini")){Language=language};
                using var form=new MainForm(second,preview:true);
                var choices=Field<ComboBox>(form,"presets");choices.SelectedItem="keep";
                first.Presets["new"]=new(50,20,800,600);first.SaveAreasOnly();
                bool rejected=false;
                try{Call(form,"DeletePreset");}
                catch(TargetInvocationException e) when(e.InnerException is PresetFileChangedException changed)
                {rejected=changed.Message==L.T("presets.fileChanged")&&changed.Message!="presets.fileChanged";}
                if(!rejected||!choices.Items.Contains("new")||!choices.Items.Contains("keep"))
                    throw new Exception("Conflict did not refresh the recording area choices.");
                choices.SelectedItem="keep";Call(form,"DeletePreset");
                if(!new Settings(first.ConfigPath).Presets.Keys.SequenceEqual(new[]{"new"}))
                    throw new Exception("Retry deleted another profile's edit.");
                results.Add(new{language,passed=true});
            }
            catch(Exception e){Environment.ExitCode=1;results.Add(new{language,passed=false,error=e.ToString()});}
            try
            {
                CheckRecordingSettings(Path.Combine(directory,language,"recording"),language);
                results.Add(new{language,name="Recording settings save, edit, load and INI round trip",passed=true});
            }
            catch(Exception e){Environment.ExitCode=1;results.Add(new{language,name="Recording settings",passed=false,error=e.ToString()});}
        }
        File.WriteAllText(Path.Combine(directory,"results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
    static void CheckRecordingSettings(string folder,string language)
    {
        Directory.CreateDirectory(folder);
        var settings=new Settings(Path.Combine(folder,"custom.ini")){Language=language,Fps=47,Quality=62,OutputFolder=folder};
        using var form=new MainForm(settings,preview:true){ShowInTaskbar=false};
        form.Show();Application.DoEvents();
        void Dialog(string method,Action<Form> edit)
        {
            Exception? failed=null;
            form.BeginInvoke(new Action(()=>
            {
                var dialog=Application.OpenForms.Cast<Form>().Single(f=>f.Modal&&f.Owner==form);
                try{edit(dialog);}catch(Exception e){failed=e;dialog.Close();}
            }));
            Call(form,method);if(failed is not null)throw failed;
        }
        Dialog("SaveRecordingPreset",dialog=>
        {
            dialog.Controls.OfType<TextBox>().Single().Text="Game A";
            ((Button)dialog.AcceptButton!).PerformClick();
        });
        string path=RecordingPresetFile.PathFor(settings);
        var first=RecordingPresetFile.Read(path,out _).Single();
        var captured=first.Draft(settings);
        if(first.Name!="Game A"||captured.Fps!=47||captured.Quality!=62)throw new Exception("Saved recording settings differ.");
        File.WriteAllText(path,File.ReadAllText(path).ReplaceLineEndings("\r\n")+"; keep this comment\r\n");
        var original=File.ReadAllBytes(path);
        var fps=(NumericUpDown)Field<Dictionary<string,Control>>(form,"inputs")["Fps"];
        fps.Value=25;
        Dialog("EditRecordingPresets",dialog=>((RecordingPresetEditorForm)dialog).LoadPreset.PerformClick());
        if(fps.Value!=47||!File.ReadAllBytes(path).AsSpan().SequenceEqual(original))throw new Exception("Read-only load rewrote the file or failed to apply FPS.");
        Dialog("EditRecordingPresets",dialog=>
        {
            var concurrent=RecordingPresetFile.Read(path,out string? prior);
            concurrent.Add(first with{Name="Game B"});RecordingPresetFile.Write(path,concurrent,prior);
            ((RecordingPresetEditorForm)dialog).LoadPreset.PerformClick();
        });
        Dialog("EditRecordingPresets",dialog=>
        {
            var editor=(RecordingPresetEditorForm)dialog;
            editor.RenameSelected("Renamed A");editor.MoveSelected(1);editor.LoadPreset.PerformClick();
        });
        if(!RecordingPresetFile.Read(path,out _).Select(p=>p.Name).SequenceEqual(new[]{"Game B","Renamed A"}))
            throw new Exception("Edited list did not retain the concurrent addition, new name and order.");
        Call(form,"ReadSettingsCore",true);
        var restarted=new Settings(settings.ConfigPath);
        var reopened=RecordingPreset.Capture("current",restarted);
        var changed=first.Values.Keys.Where(k=>first.Values[k]!=reopened.Values[k]).ToArray();
        if(changed.Length>0||restarted.OutputFolder!=folder||restarted.Language!=language)
            throw new Exception("Recording profile failed to round trip: "+string.Join(", ",changed));
        var lossless=restarted.Snapshot();
        lossless.Container="mkv";lossless.Codec="FFV1";lossless.Ffv1Encoder="CPU";lossless.DirectEncoder="CPU";
        lossless.AudioCodec="Opus";lossless.Channels=6;lossless.Bitrate=160;lossless.SampleRate=48000;lossless.Ffv1Coder=-2;
        var losslessPreset=RecordingPreset.Capture("FFV1",lossless);
        form.ApplyRecordingPreset(losslessPreset);
        var applied=form.CaptureRecordingPreset("applied");
        var different=losslessPreset.Values.Keys.Where(k=>losslessPreset.Values[k]!=applied.Values[k]).ToArray();
        if(different.Length>0)throw new Exception("Cross-codec load changed "+string.Join(", ",different));
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}}
        Dictionary<string,Rectangle> Sample()=>new(){["First"]=new(100,150,600,448),["A&B"]=new(-500,200,640,480),["Third"]=new(50,60,1280,720)};
        Check("Area header naming / invalid and duplicate names / insertion order persists in INI",()=>
        {
            if(AreaPresets.Describe(new Rectangle(-3,40,600,448))!="600×448  (-3, 40)")throw new Exception("Area name format");
            foreach(var invalid in new[]{""," ","a=b","a;b","a\nb","[a]"}){bool rejected=false;try{AreaPresets.ValidateName(invalid,Array.Empty<string>());}catch(ArgumentException){rejected=true;}if(!rejected)throw new Exception("Invalid name accepted");}
            bool duplicate=false;try{AreaPresets.ValidateName("First",Sample().Keys);}catch(ArgumentException){duplicate=true;}if(!duplicate)throw new Exception("Duplicate accepted");
            var settings=new Settings(Path.Combine(directory,"order.ini")){Presets=Sample()};settings.Presets=settings.Presets.Reverse().ToDictionary(x=>x.Key,x=>x.Value);settings.Save();var restored=new Settings(settings.ConfigPath);
            if(!restored.Presets.Keys.SequenceEqual(new[]{"Third","A&B","First"})||!restored.Presets.Values.SequenceEqual(settings.Presets.Values))throw new Exception("Saved order lost");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": main two-row layout / immediate apply / context menu / unit buttons / dialogs",()=>
        {
            L.Load(code);var settings=new Settings(Path.Combine(directory,code,"profile.ini")){Language=code,Presets=Sample(),Area=new(120,160,608,448),KeyframeUnit="Frames",KeyframeInterval=60,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
            using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var presets=Field<ComboBox>(form,"presets");var area=Field<AreaForm>(form,"area");var inputs=Field<Dictionary<string,Control>>(form,"inputs");
            if(settings.Area!=new Rectangle(120,160,608,448))throw new Exception("Startup auto-loaded a preset");
            var row=presets.Parent!;var actions=Field<FlowLayoutPanel>(form,"presetActions");var buttons=actions.Controls.OfType<Button>().ToArray();
            if(presets.Width!=350||buttons.Length!=4||buttons[0].Text!=L.T("ui.017")||buttons[1].Text!=L.T("presets.rename")||actions.Left!=presets.Left||actions.Top<presets.Bottom||buttons.Any(b=>b.Top!=buttons[0].Top||!row.ClientRectangle.Contains(row.RectangleToClient(b.RectangleToScreen(b.ClientRectangle)))))throw new Exception("Preset row overlap");
            if(buttons.Any(b=>TextRenderer.MeasureText(b.Text,b.Font).Width>b.ClientSize.Width))throw new Exception("Button text clipped");
            presets.SelectedItem="A&B";typeof(ComboBox).GetMethod("OnSelectionChangeCommitted",Flags)!.Invoke(presets,new object[]{EventArgs.Empty});
            if(settings.Area!=Sample()["A&B"]||area.CaptureArea!=Sample()["A&B"])throw new Exception("Immediate selection not applied");
            form.BuildPresetMenu();var menu=Field<ContextMenuStrip>(form,"presetMenu");
            if(menu.Items.Count!=7||menu.Items[0].Text!=L.T("ui.017")||menu.Items[1].Text!=L.T("presets.editDetails")||
                menu.Items[2].Text!=L.T("presets.manual")||menu.Items[3] is not ToolStripSeparator||menu.Items[5].Text!="A&&B")throw new Exception("Context menu order/names");
            ((ToolStripMenuItem)menu.Items[6]).PerformClick();if(settings.Area!=Sample()["Third"])throw new Exception("Context area not applied");
            var unit=(ComboBox)inputs["KeyframeUnit"];
            var choices=unit.Parent!.Controls.OfType<FlowLayoutPanel>().SelectMany(group=>group.Controls.OfType<RadioButton>()).ToArray();
            if(unit.Visible||choices.Length!=2||!choices[1].Checked)throw new Exception("Unit buttons / existing choice");
            choices[0].Checked=true;if(unit.SelectedIndex!=0||settings.KeyframeUnit!="Frames")throw new Exception("Unit control synchronization");
            Call(form,"ReadSettings");if(settings.KeyframeUnit!="Seconds"||new Settings(settings.ConfigPath).KeyframeUnit!="Seconds")throw new Exception("Unit INI persistence");
            inputs["KeyframeUnit"].Enabled=false;if(choices.Any(b=>b.Enabled))throw new Exception("Unit disabled synchronization");inputs["KeyframeUnit"].Enabled=true;
            Snapshot(form,Path.Combine(directory,code+"-main.png"));
            // Drive actual modal buttons without sending global keyboard input.
            void Modal(string method,Action<Form> action)
            {
                bool handled=false;Exception? error=null;using var timer=new System.Windows.Forms.Timer{Interval=100};
                timer.Tick+=(s,e)=>{var modal=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f!=form&&f!=area);if(modal is null)return;timer.Stop();handled=true;try{action(modal);}catch(Exception ex){error=ex;modal.DialogResult=DialogResult.Cancel;modal.Close();}};
                timer.Start();Call(form,method);timer.Stop();if(!handled||error is not null)throw new Exception("Modal validation",error);
            }
            string defaultName=area.AreaDescription;
            Modal("SavePreset",d=>{var text=d.Controls.OfType<TextBox>().Single();if(text.Text!=defaultName)throw new Exception("Default name differs from area header");((Button)d.AcceptButton!).PerformClick();});
            if(!settings.Presets.ContainsKey(defaultName))throw new Exception("Add failed");
            Modal("RenamePreset",d=>{d.Controls.OfType<TextBox>().Single().Text="Renamed";((Button)d.AcceptButton!).PerformClick();});
            if(settings.Presets.ContainsKey(defaultName)||settings.Presets.Keys.Last()!="Renamed")throw new Exception("Rename/order failed");
            var before=settings.Presets.ToArray();
            Modal("EditPresets",d=>{var editor=(PresetEditorForm)d;editor.Areas.SelectedIndex=0;editor.DeleteSelected();d.DialogResult=DialogResult.Cancel;d.Close();});
            if(!settings.Presets.SequenceEqual(before))throw new Exception("Cancel mutated original");
            Modal("EditPresets",d=>{var editor=(PresetEditorForm)d;editor.Areas.SelectedIndex=0;editor.MoveToInsertion(0,editor.Areas.Items.Count);editor.Areas.SelectedIndex=0;editor.RenameSelected("Edited");Snapshot(editor,Path.Combine(directory,code+"-editor.png"));d.DialogResult=DialogResult.OK;d.Close();});
            if(settings.Presets.Keys.First()!="Edited"||settings.Presets.Keys.Last()!="First"||!new Settings(settings.ConfigPath).Presets.SequenceEqual(settings.Presets))throw new Exception("Editor changes not persisted");
            var session=new RecordingSession(settings);typeof(MainForm).GetField("session",Flags)!.SetValue(form,session);typeof(RecordingSession).GetProperty("Active")!.SetValue(session,true);Call(form,"UpdateRecordingVisual");form.BuildPresetMenu();
            if(presets.Enabled||menu.Items[2].Enabled||menu.Items.Cast<ToolStripItem>().Skip(4).Any(i=>i.Enabled))throw new Exception("Busy preset switching enabled");
            typeof(RecordingSession).GetProperty("Active")!.SetValue(session,false);Call(form,"UpdateRecordingVisual");
            var selectedArea=settings.Area;Field<ComboBox>(form,"languageSelector").SelectedIndex=code=="ko-KR"?1:0;if(settings.Area!=selectedArea)throw new Exception("Language change applied a preset");form.Close();
        });
        Check("Editor arrows / drop insertion / duplicate protection / details / empty list",()=>
        {
            using var editor=new PresetEditorForm(Sample());editor.ShowInTaskbar=false;editor.Show();Application.DoEvents();
            if(editor.Up.Enabled||!editor.Down.Enabled||!editor.Details.Text.Contains("600×448"))throw new Exception("Selection details/limits");
            editor.Down.PerformClick();if(editor.Result.Keys.ElementAt(1)!="First")throw new Exception("Down failed");editor.Up.PerformClick();if(editor.Result.Keys.First()!="First")throw new Exception("Up failed");
            var data=new DataObject();var token=typeof(PresetEditorForm).GetField("dragToken",Flags)!.GetValue(editor);data.SetData("FreedomSnapRec.SavedAreaOrder",token+":0");var dropPoint=editor.Areas.PointToScreen(new Point(10,editor.Areas.GetItemRectangle(2).Bottom-1));var drag=new DragEventArgs(data,0,dropPoint.X,dropPoint.Y,DragDropEffects.Move,DragDropEffects.None);
            typeof(Control).GetMethod("OnDragOver",Flags)!.Invoke(editor.Areas,new object[]{drag});if(drag.Effect!=DragDropEffects.Move)throw new Exception("Drag format rejected");typeof(Control).GetMethod("OnDragDrop",Flags)!.Invoke(editor.Areas,new object[]{drag});if(editor.Result.Keys.Last()!="First")throw new Exception("Drag/drop handler insertion failed");
            editor.RenameSelected("Last");bool rejected=false;try{editor.RenameSelected("Third");}catch(ArgumentException){rejected=true;}if(!rejected||editor.Result.Keys.Last()!="Last")throw new Exception("Duplicate changed order");
            while(editor.Areas.Items.Count>0)editor.DeleteSelected();if(editor.Up.Enabled||editor.Down.Enabled||editor.Delete.Enabled||editor.Rename.Enabled||editor.Result.Count!=0)throw new Exception("Empty list state");editor.Close();
        });
        Check("Area title right-click hit testing / no right-double-click recording / commit rollback",()=>
        {
            using var area=new AreaForm(new Rectangle(10,20,600,448));int menus=0,records=0;area.PresetMenuRequested+=p=>menus++;area.RecordRequested+=()=>records++;
            void Mouse(string name,Point p)=>typeof(Control).GetMethod(name,Flags)!.Invoke(area,new object[]{new MouseEventArgs(MouseButtons.Right,1,p.X,p.Y,0)});
            Mouse("OnMouseUp",new Point(10,10));Mouse("OnMouseUp",new Point(590,10));Mouse("OnMouseUp",new Point(10,100));Mouse("OnMouseDoubleClick",new Point(10,10));if(menus!=1||records!=0)throw new Exception("Right-click hit or recording");
            var config=Path.Combine(directory,"blocked-area","test.ini");var settings=new Settings(config){Presets=Sample()};
            Directory.CreateDirectory(settings.AreasConfigPath);
            using var form=new MainForm(settings,preview:true);var old=settings.Presets;bool failed=false;
            try{Call(form,"CommitPresets",new Dictionary<string,Rectangle>(),null);}
            catch(TargetInvocationException e)when(e.InnerException is IOException or UnauthorizedAccessException){failed=true;}
            if(!failed||!ReferenceEquals(old,settings.Presets))throw new Exception("Save failure did not roll back");
        });
        File.WriteAllText(Path.Combine(directory,"preset-manager-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
