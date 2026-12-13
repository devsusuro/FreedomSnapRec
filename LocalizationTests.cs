using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;

namespace FreedomSnapRec;
internal static class LocalizationTests
{
    static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(MainForm form,string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(form)!;
    static object? Call(MainForm form,string name,params object[] args)=>typeof(MainForm).GetMethod(name,Flags)!.Invoke(form,args);
    static IEnumerable<Control> Descendants(Control root)
    {
        foreach(Control child in root.Controls)
        {
            yield return child;
            foreach(var nested in Descendants(child))yield return nested;
        }
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{L.Load("ko-KR");action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}}
        Check("Default Korean / language INI round trip / unknown language fallback",()=>
        {
            var path=Path.Combine(directory,"settings.ini");var settings=new Settings(path);
            if(settings.Language!="ko-KR")throw new Exception("Wrong default");
            settings.Language="en-US";settings.Save();if(new Settings(path).Language!="en-US")throw new Exception("Language not saved");
            File.WriteAllText(path,"[Recorder]\nLanguage=unknown\n");if(new Settings(path).Language!="ko-KR")throw new Exception("Unknown language");
        });
        Check("Top source icons / click and Space toggles / localized hints / INI state",()=>
        {
            var settings=new Settings(Path.Combine(directory,"source-icons.ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",Cursor=true};
            using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(form,"inputs");var modeRow=inputs["CaptureTarget"].Parent!;
            foreach(var key in new[]{"Cursor","SystemAudio","Microphone"})
            {
                var icon=(SourceToggle)inputs[key];if(icon.Parent!=modeRow||icon.Text.Length>0||!modeRow.ClientRectangle.Contains(icon.Bounds))throw new Exception("Icon not in top row: "+key);
                bool before=icon.Checked;typeof(CheckBox).GetMethod("OnClick",Flags)!.Invoke(icon,new object[]{EventArgs.Empty});if(icon.Checked==before)throw new Exception("Click did not toggle: "+key);
                if(!icon.HintText.Contains(icon.Checked?"켬":"끔")||string.IsNullOrEmpty(icon.AccessibleName))throw new Exception("Missing Korean hint/accessibility");
            }
            var microphone=(SourceToggle)inputs["Microphone"];
            typeof(Control).GetMethod("OnKeyDown",Flags)!.Invoke(microphone,new object[]{new KeyEventArgs(Keys.Space)});
            typeof(CheckBox).GetMethod("OnKeyUp",Flags)!.Invoke(microphone,new object[]{new KeyEventArgs(Keys.Space)});
            if(microphone.Checked)throw new Exception("Space did not toggle microphone off");
            Field<ComboBox>(form,"languageSelector").SelectedIndex=1;
            var cursor=(SourceToggle)inputs["Cursor"];
            if(cursor.AccessibleName!="When recording: Include mouse cursor"||
                !cursor.HintText.StartsWith(cursor.AccessibleName,StringComparison.Ordinal)||
                !microphone.HintText.Contains(L.T("toggle.off"),StringComparison.Ordinal))throw new Exception("English hint not updated");
            Call(form,"ReadSettings");
            if(settings.Cursor||settings.SystemAudio||settings.Microphone||File.Exists(settings.ConfigPath))throw new Exception("Source changes were not kept in memory");
            Call(form,"SaveSettings");var loaded=new Settings(settings.ConfigPath);
            if(loaded.Cursor||loaded.SystemAudio||loaded.Microphone||loaded.Language!="en-US")throw new Exception("Source INI values changed");
            Snapshot(form,Path.Combine(directory,"source-icons-english.png"));Field<ComboBox>(form,"languageSelector").SelectedIndex=0;Snapshot(form,Path.Combine(directory,"source-icons-korean.png"));form.Close();
        });
        Check("Complete bilingual XML / formatted errors / English help",()=>
        {
            var root=Path.Combine(AppContext.BaseDirectory,"Languages");
            var ko=XDocument.Load(Path.Combine(root,"ko-KR","ui.xml")).Root!.Elements("text").Select(x=>(string)x.Attribute("id")!).ToArray();
            var en=XDocument.Load(Path.Combine(root,"en-US","ui.xml")).Root!.Elements("text").Select(x=>(string)x.Attribute("id")!).ToArray();
            if(ko.Except(en).Any()||en.Except(ko).Any())throw new Exception("Incomplete bilingual catalog");
            if(L.Load("en-US") is not null)throw new Exception("Cannot load English");
            if(!L.T("capture.initializeError","WGC",unchecked((int)0x80070005),8).Contains("80070005"))throw new Exception("Formatted HRESULT");
            using var help=new HelpService();
            foreach(var path in Directory.GetFiles(Path.Combine(root,"ko-KR"),"*.md"))
            {
                string topic=Path.GetFileNameWithoutExtension(path),english=Path.Combine(root,"en-US",topic+".md");
                if(!File.Exists(english))throw new Exception("Missing English help: "+topic);
                string content=help.Read(topic,"fallback"),expected=File.ReadAllText(english).ReplaceLineEndings("\r\n");
                if(string.IsNullOrWhiteSpace(content)||content!=expected||content.Replace("한국어","").Any(c=>c is >= '가' and <= '힣'))
                    throw new Exception("Untranslated help: "+topic);
                using var dialog=HelpService.CreateTextDialog("Help",content);
                var display=dialog.Controls.OfType<TextBoxBase>().Single();
                if(display.Text.ReplaceLineEndings("\n")!=expected.ReplaceLineEndings("\n"))
                    throw new Exception("Line breaks lost: "+topic);
            }
        });
        Check("Korean and English AV1 warning / canonical value / HW row / translated settings pages",()=>
        {
            foreach(string code in new[]{"ko-KR","en-US"})
            {
                L.Load(code);
                var settings=new Settings(Path.Combine(directory,code+"-av1.ini")){Language=code,Codec="AV1",DirectEncoder="CPU",EncodingMode="Direct",ShowWindowsAutomaticEncoding=true,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
                using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
                var inputs=Field<Dictionary<string,Control>>(form,"inputs");var codec=(ComboBox)inputs["Codec"];
                CheckCodec("AV1");
                var encoders=(ComboBox)inputs["DirectEncoder"];
                var amd=encoders.Items.Cast<object>().FirstOrDefault(item=>item.GetType().GetProperty("Id")?.GetValue(item) as string=="AMD");
                if(amd is not null){encoders.SelectedItem=amd;Application.DoEvents();CheckCodec(L.T("codec.av1"));}
                void CheckCodec(string caption)
                {
                    if(codec.SelectedItem?.ToString()!="AV1"||codec.GetItemText(codec.SelectedItem)!=caption)throw new Exception("AV1 value or warning");
                    if(TextRenderer.MeasureText(caption,codec.Font).Width+25>codec.Width)throw new Exception("AV1 warning clipped");
                }
                var automatic=Field<RadioButton>(form,"automatic");var hardware=inputs["Hardware"];
                if(!hardware.Visible||hardware.Parent!=automatic.Parent||hardware.Left<automatic.Right||
                    hardware.Top>=automatic.Bottom||hardware.Bottom<=automatic.Top||
                    !hardware.Parent!.ClientRectangle.Contains(hardware.Bounds))throw new Exception("Hardware option position");
                var codecHelp=codec.Parent!.Controls.OfType<Button>().Single(b=>Equals(b.Tag,"video_codec"));
                if(codecHelp.Left<codec.Right||codecHelp.Top>=codec.Bottom||codecHelp.Bottom<=codec.Top||
                    !codec.Parent.ClientRectangle.Contains(codecHelp.Bounds))throw new Exception("Codec help wrapped");
                using var help=new HelpService();string content=help.Read("video_codec","");
                if(!content.Contains("64")||!content.Contains("16")||!content.Contains("600×448")||content.Contains("**지원 검사**")||content.Contains("**Support test**"))throw new Exception("AV1 help or obsolete section");
                Snapshot(form,Path.Combine(directory,code+"-av1.png"));
                using var dialog=new EncoderSettingsForm(settings);dialog.ShowInTaskbar=false;dialog.Show();Application.DoEvents();
                var tabs=dialog.Controls.OfType<TabControl>().Single();
                foreach(TabPage page in tabs.TabPages){tabs.SelectedTab=page;Application.DoEvents();Snapshot(dialog,Path.Combine(directory,code+"-tab-"+tabs.SelectedIndex+".png"));}
                dialog.Close();form.Close();
            }
        });
        Check("Immediate UI switch / settings values unchanged / English About and help window",()=>
        {
            var settings=new Settings(Path.Combine(directory,"switch.ini")){StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
            using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();
            var selector=Field<ComboBox>(form,"languageSelector");var inputs=Field<Dictionary<string,Control>>(form,"inputs");
            ((CheckBox)inputs["SystemAudio"]).Checked=false;((CheckBox)inputs["Microphone"]).Checked=false;((ComboBox)inputs["Channels"]).SelectedIndex=1;
            inputs["OutputFolder"].Text=Path.Combine(directory,"recordings");
            selector.SelectedIndex=1;Application.DoEvents();
            if(Field<Button>(form,"saveButton").Text!=L.T("save.changedLabel")||Field<Button>(form,"pause").AccessibleName!="Pause")throw new Exception("Buttons not switched");
            if(!inputs["CaptureTarget"].AccessibleDescription!.Contains("Existing rectangle area")||inputs["Channels"].Text!="Mono")throw new Exception("Choices not switched");
            Call(form,"ReadSettings");
            if(settings.Mode!="화면만"||settings.Channels!=1||settings.Language!="en-US"||File.Exists(settings.ConfigPath))
                throw new Exception("In-memory settings changed or were saved early");
            Call(form,"SaveSettings");var saved=new Settings(settings.ConfigPath);
            if(saved.Mode!="화면만"||saved.Channels!=1||saved.Language!="en-US")throw new Exception("Explicit save lost the settings");
            var helpButton=Descendants(form).OfType<Button>().Single(b=>Equals(b.Tag,"keyframe"));
            helpButton.PerformClick();Application.DoEvents();
            using(var dialog=form.OwnedForms.Single(f=>f.Text=="Keyframes — Help"))
            {
                var body=dialog.Controls.OfType<RichTextBox>().Single();
                if(dialog.Modal||!form.Enabled||!body.Lines.Contains("What is a keyframe?"))
                    throw new Exception("Wrong English help or owner interaction");
                dialog.Close();
            }
            var aboutPath=Path.Combine(L.DirectoryPath,"about.txt");if(!HelpService.ReadProgramInfo(aboutPath).Contains("--- Distribution policy ---"))throw new Exception("About language");
            Snapshot(form,Path.Combine(directory,"english.png"));
            var panel=Field<MainSettingsPanel>(form,"panel");
            var lastRow=inputs["HideKey"].Parent!;
            panel.PerformLayout();
            panel.TrackVerticalScroll(lastRow.Top-panel.AutoScrollPosition.Y);
            var viewport=panel.RectangleToScreen(panel.ClientRectangle);
            var shortcut=lastRow.RectangleToScreen(lastRow.ClientRectangle);
            if(!viewport.IntersectsWith(shortcut))
                throw new Exception($"Shortcut settings not reachable by scrolling: viewport={viewport}, row={shortcut}, scroll={panel.AutoScrollPosition}.");
            Snapshot(form,Path.Combine(directory,"english-settings-bottom.png"));
            selector.Select();panel.AutoScrollPosition=Point.Empty;
            selector.SelectedIndex=0;if(Field<Button>(form,"saveButton").Text!=L.T("save.changedLabel")||!inputs["CaptureTarget"].AccessibleDescription!.Contains("기존 사각형 영역"))throw new Exception("Switch back failed");
            Snapshot(form,Path.Combine(directory,"korean.png"));form.Close();
        });
        Check("English startup / compact controls / recording and saving language lock",()=>
        {
            var settings=new Settings(Path.Combine(directory,"english-start.ini")){Language="en-US",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};
            using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var selector=Field<ComboBox>(form,"languageSelector");if(selector.SelectedIndex!=1||Field<Button>(form,"saveButton").Text!=L.T("save.changedLabel"))throw new Exception("English startup");
            Call(form,"ToggleCompact");Application.DoEvents();
            foreach(var name in new[]{"record","pause","compactButton","advancedSettings","targetButton"}){var button=Field<Button>(form,name);if(!button.Visible||!form.ClientRectangle.Contains(form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle))))throw new Exception("Hidden compact button "+name);}
            if(selector.Visible||Field<Label>(form,"recordingTime").Visible)throw new Exception("Compact idle visibility");
            Snapshot(form,Path.Combine(directory,"english-compact.png"));Call(form,"ToggleCompact");
            var session=new RecordingSession(settings);typeof(MainForm).GetField("session",Flags)!.SetValue(form,session);
            typeof(RecordingSession).GetProperty("Active")!.SetValue(session,true);Call(form,"UpdateRecordingVisual");
            var area=Field<AreaForm>(form,"area");
            selector.SelectedIndex=0;
            if(selector.Enabled||selector.SelectedIndex!=1||Field<Button>(form,"record").Text!="■ Stop"||
                !area.Locked||!area.BarText.Contains("00:00:00",StringComparison.Ordinal))throw new Exception("Recording localization / lock");
            Field<Button>(form,"pause").PerformClick();if(Field<Button>(form,"pause").AccessibleName!="Resume"||selector.Enabled)throw new Exception("Paused localization / lock");
            typeof(RecordingSession).GetProperty("Active")!.SetValue(session,false);typeof(RecordingSession).GetProperty("Finalizing")!.SetValue(session,true);Call(form,"UpdateRecordingVisual");
            selector.SelectedIndex=0;if(selector.Enabled||selector.SelectedIndex!=1)throw new Exception("Saving lock");
            typeof(RecordingSession).GetProperty("Finalizing")!.SetValue(session,false);Call(form,"UpdateRecordingVisual");if(!selector.Enabled)throw new Exception("Language not unlocked");form.Close();
        });
        Check("External XML reload / missing entry fallback / malformed XML / DTD blocked",()=>
        {
            var path=Path.Combine(AppContext.BaseDirectory,"Languages","en-US","ui.xml");var original=File.ReadAllText(path);
            try
            {
                var doc=XDocument.Parse(original);doc.Root!.Elements("text").First(x=>(string?)x.Attribute("id")=="ui.004").Remove();doc.Root.Elements("text").First(x=>(string?)x.Attribute("id")=="ui.060").Value="Custom save";doc.Save(path);
                L.Load("en-US");if(L.T("ui.004")!="일시정지"||L.T("ui.060")!="Custom save")throw new Exception("Reload / fallback");
                File.WriteAllText(path,"<language");if(L.Load("en-US") is null||L.T("ui.060").ReplaceLineEndings(" ")!="설정 저장")throw new Exception("Malformed XML handling");
                File.WriteAllText(path,"<!DOCTYPE language [<!ENTITY x SYSTEM 'file:///nonexistent'>]><language code='en-US'><text id='ui.060'>&x;</text></language>");if(L.Load("en-US") is null)throw new Exception("DTD allowed");
            }
            finally{File.WriteAllText(path,original);}
        });
        Check("Help TXT changes reloaded without rewriting / missing English falls back to Korean",()=>
        {
            var path=Path.Combine(AppContext.BaseDirectory,"Languages","en-US","hotkeys.md");var original=File.ReadAllText(path);
            try
            {
                L.Load("en-US");using var help=new HelpService();var edited="Custom help\n\nSecond line\rThird line";File.WriteAllText(path,edited);
                var result=help.Read("hotkeys","fallback");if(result!="Custom help\r\n\r\nSecond line\r\nThird line"||File.ReadAllText(path)!=edited)throw new Exception("TXT reload");
                File.Delete(path);if(!HelpMarkdown.PlainText(help.Read("hotkeys","fallback")).StartsWith("단축키"))throw new Exception("Korean help fallback");
            }
            finally{File.WriteAllText(path,original);}
        });
        L.Load("ko-KR");File.WriteAllText(Path.Combine(directory,"localization-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
    static void Snapshot(Form form,string path){form.PerformLayout();using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(path);}
}
