using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class TextOverlayTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string name)=>(T)o.GetType().GetField(name,F)!.GetValue(o)!;
    static object? Call(object o,string method,params object[] args)=>o.GetType().GetMethod(method,F)!.Invoke(o,args);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr h,out uint mode);
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr h,int message,IntPtr w,IntPtr l);
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(root,"text-overlay-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        void Pump(Task task){var until=DateTime.UtcNow.AddSeconds(90);while(!task.IsCompleted&&DateTime.UtcNow<until){Application.DoEvents();Thread.Sleep(5);}if(!task.IsCompleted)throw new TimeoutException();task.GetAwaiter().GetResult();}
        Settings Config(string name){var dir=Path.Combine(root,name);Directory.CreateDirectory(dir);return new(Path.Combine(dir,"test.ini")){OutputFolder=dir,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",WebcamPreviewKey="",MousePreviewKey="",TextPreviewKey="",Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location,new Size(160,120)),SystemAudio=false,Microphone=false,Mode="화면만",Fps=30,FixedFps=false,TextOverlay=new("TEST",FontSize:20,Outline:0,Shadow:0,X:.1f,Y:.1f)};}
        Check("INI defaults, roundtrip, immutable snapshots, corrupt values and old capture choice",()=>
        {
            var s=Config("options");if(s.CaptureApi!="DesktopDuplication"||s.TextOverlayEnabled||s.TextPreviewKey!=""||s.LocalTextOverlayToggleKey!="F7")throw new Exception("Defaults");
            s.TextOverlay=s.TextOverlay with{Text="첫줄\nSecond line",Transparency=35,Outline=5,Shadow=9,X=.3f};s.TextOverlayEnabled=true;s.TextOverlayShowPreview=false;s.WebcamPreviewKey="Ctrl+Alt+T";s.TextOverlayToggleKey="Ctrl+Alt+F7";s.Save();var read=new Settings(s.ConfigPath);if(read.TextOverlay!=s.TextOverlay||!read.TextOverlayEnabled||read.TextOverlayShowPreview||read.WebcamPreviewKey!=s.WebcamPreviewKey||read.TextOverlayToggleKey!=s.TextOverlayToggleKey)throw new Exception("Roundtrip");var snap=s.Snapshot();s.TextOverlay=s.TextOverlay with{Text="new"};if(snap.TextOverlay==s.TextOverlay)throw new Exception("Snapshot mutation");
            var bad=TextOverlayOptions.Parse("{\"FontSize\":999,\"Outline\":-4,\"Transparency\":300,\"X\":-8}");if(bad.FontSize!=200||bad.Outline!=0||bad.Transparency!=100||bad.X!=0)throw new Exception("Bounds");File.WriteAllText(s.ConfigPath,"[Recorder]\nCaptureApi=WindowsGraphicsCapture\n");if(new Settings(s.ConfigPath).CaptureApi!="WindowsGraphicsCapture")throw new Exception("Existing capture choice overwritten");
        });
        Check("Pixel blending, colors, shadow, transparency, clipping, empty text and outside RGB",()=>
        {
            var options=new TextOverlayOptions("A",FontSize:32,Color:Color.Red.ToArgb(),OutlineColor:Color.Green.ToArgb(),ShadowColor:Color.Blue.ToArgb(),Outline:2,Shadow:8,X:0,Y:0);
            using var renderer=new TextOverlayRenderer(options);var raw=Enumerable.Repeat((byte)10,160*120*4).ToArray();renderer.Composite(raw,new(160,120));int red=0,green=0,blue=0;for(int k=0;k<raw.Length;k+=4){if(raw[k+2]>200)red++;if(raw[k+1]>90)green++;if(raw[k]>200)blue++;}if(red<10||green<10||blue<10)throw new Exception("Missing fill/outline/shadow");int outside=(119*160+159)*4;if(raw[outside]!=10||raw[outside+1]!=10||raw[outside+2]!=10||raw[outside+3]!=10)throw new Exception("Outside pixels modified");
            using var transparent=new TextOverlayRenderer(options with{Transparency=100});var unchanged=Enumerable.Repeat((byte)12,160*120*4).ToArray();transparent.Composite(unchanged,new(160,120));if(unchanged.Any(v=>v!=12))throw new Exception("Transparent text modified pixels");
            foreach(int textTransparency in new[]{99,100})foreach(int backgroundTransparency in new[]{99,100})
            {
                using var layer=new TextOverlayRenderer(options with{Transparency=textTransparency,BackgroundTransparency=backgroundTransparency,BackgroundColor=Color.White.ToArgb(),X=0,Y=0});
                var frame=new byte[160*120*4];layer.Composite(frame,new(160,120));
                if(frame.Any(b=>b!=0)!=(textTransparency<100||backgroundTransparency<100)||frame[0]>0!=(backgroundTransparency<100))throw new Exception("Independent visibility");
                var hdr=new byte[160*120*8];layer.CompositeHdr(hdr,new(160,120),203);
                if(hdr.Any(b=>b!=0)!=(textTransparency<100||backgroundTransparency<100))throw new Exception("HDR independent visibility");
            }
            renderer.Composite(new byte[4*4*4],new(4,4));using var empty=new TextOverlayRenderer(options with{Text=""});empty.Composite(new byte[16],new(2,2));renderer.Image.Save(Path.Combine(root,"raster.png"));
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": T width/order, trimmed toolbar, shared preview hotkey, F7, duplicate rejection and registration IDs",()=>
        {
            var s=Config(code);s.Language=code;using var main=new MainForm(s,preview:true);main.ShowInTaskbar=false;main.Show();Application.DoEvents();var inputs=Field<Dictionary<string,Control>>(main,"inputs");var t=inputs["TextOverlay"];if(t.Width!=inputs["Cursor"].Width*3/4||t.Left<inputs["Cursor"].Right||Field<Button>(main,"record").Width!=80)throw new Exception("Toolbar width/order");var top=Field<FlowLayoutPanel>(main,"bottom");if(top.Padding!=Padding.Empty||Field<Panel>(main,"timeSlot").Left!=0)throw new Exception("Toolbar outer padding");if(inputs.ContainsKey("TextPreviewKey")||!inputs.ContainsKey("WebcamPreviewKey")||!inputs.ContainsKey("MousePreviewKey"))throw new Exception("Shared preview shortcut");
            Call(main,"ToggleTextPreview");if(s.TextOverlayShowPreview||!main.HasPendingSettings)throw new Exception("Preview toggle/pending");Call(main,"ToggleTextPreview");if(main.HasPendingSettings)throw new Exception("Preview undo remains pending");
            if(!main.HandleFunctionKey(Keys.F7)||!s.TextOverlayEnabled||!main.HasPendingSettings)throw new Exception("F7 inclusion/pending");main.ShortcutNotice=_=>{};main.CommitShortcut("LocalTextOverlayToggleKey","F9");if(s.LocalSystemAudioToggleKey!="F9"||s.LocalTextOverlayToggleKey!="F7")throw new Exception("Existing shortcut did not survive duplicate");
            s.WebcamPreviewKey="Ctrl+Alt+F17";s.MousePreviewKey="Ctrl+Alt+F18";s.TextOverlayToggleKey="Ctrl+Alt+F19";s.TextPreviewKey="Ctrl+Alt+F20";s.AllowOverlappingHotkeys=false;var ids=new Dictionary<uint,int>();main.RegisterHotkey=(h,id,m,k)=>{ids[k]=id;return true;};main.HotkeyFailureNotice=_=>{};typeof(MainForm).GetField("preview",F)!.SetValue(main,false);typeof(MainForm).GetField("webcamPreviewHotkeyWanted",F)!.SetValue(main,true);Call(main,"RegisterKeys");if(ids[(uint)Keys.F17]!=19||ids[(uint)Keys.F18]!=20||ids[(uint)Keys.F19]!=21||ids.ContainsKey((uint)Keys.F20))throw new Exception("Shared preview registration IDs");typeof(MainForm).GetField("preview",F)!.SetValue(main,true);Field<List<int>>(main,"hotkeys").Clear();
            using(var image=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size));image.Save(Path.Combine(root,code+"-main.png"));}main.Close();
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": settings editor, synchronized values, drag position, save/cancel and wide preview",()=>
        {
            var s=Config("editor-"+code);s.Language=code;L.Load(code);using var form=new EncoderSettingsForm(s);form.ShowInTaskbar=false;form.Tabs.SelectedIndex=4;form.Show();Application.DoEvents();if(form.Tabs.SelectedTab!.Name!="textTab"||form.Width<900)throw new Exception("Text preview tab/width");var editor=form.TextEditor;var content=Field<TextBox>(editor,"content");content.Text="한글 Text"+Environment.NewLine+"Second line";var size=Field<NumericUpDown>(editor,"size");size.Value=35;if(editor.Controls.OfType<FlowLayoutPanel>().SelectMany(r=>r.Controls.OfType<TrackBar>()).First().Value!=35)throw new Exception("Numeric-slider sync");editor.SetPosition(.8f,.7f);if(editor.ReadOptions().X!=.8f||editor.ReadOptions().Y!=.7f)throw new Exception("Position");var sample=NumericInputBehavior.Descendants(form.Tabs.SelectedTab).OfType<TextOverlayCanvas>().Single();
            var hint=sample.Parent!.Controls.OfType<Label>().Single(l=>l.Text==L.T("webcam.regionKeys"));
            if(hint.Dock!=DockStyle.Bottom||hint.Top<sample.Bottom||hint.Height<hint.Font.Height)throw new Exception("Keyboard hint layout");if(sample.Options.Text!=content.Text.ReplaceLineEndings("\n")||sample.Options.X!=.8f)throw new Exception("Preview update");
            using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(root,code+"-editor.png"));}
            var old=s.TextOverlay;if(old.Text==content.Text)throw new Exception("Edit mutated settings before save");var expected=editor.ReadOptions();form.SaveValues();s.Save();var restored=new Settings(s.ConfigPath);if(restored.TextOverlay!=expected)throw new Exception("Settings save");
            using var cancel=new EncoderSettingsForm(s);Field<TextBox>(cancel.TextEditor,"content").Text="cancelled";cancel.Close();if(s.TextOverlay.Text=="cancelled")throw new Exception("Cancel changed settings");
        });
        Check("Background options, transparency suffix, and tab order in Korean and English",()=>
        {
            foreach(string locale in new[]{"ko-KR","en-US"})
            {
                L.Load(locale);
                using var editor=new TextOverlayEditor(new());
                var bg=Field<NumericUpDown>(editor,"backgroundTransparency");
                var fg=Field<NumericUpDown>(editor,"transparency");
                string Suffix(Control input)=>input.Parent!.Controls.OfType<Label>().Last().Text;
                if(bg.Value!=100||Suffix(bg)!=L.T("text.transparencyOff")||Suffix(fg)!="%")throw new Exception("Default suffix");
                bg.Value=99;fg.Value=100;
                if(Suffix(bg)!="%"||Suffix(fg)!=L.T("text.transparencyOff"))throw new Exception("Changed suffix");
                var expected=editor.ReadOptions() with{BackgroundColor=Color.Yellow.ToArgb()};
                editor.LoadOptions(expected);
                if(editor.ReadOptions()!=expected||TextOverlayOptions.Parse(JsonSerializer.Serialize(expected))!=expected||
                    TextOverlayOptions.Parse("{\"Text\":\"old\"}").BackgroundTransparency!=100)throw new Exception("Options roundtrip");
                var shadow=Field<RgbEditor>(editor,"shadowColor");
                var background=Field<RgbEditor>(editor,"backgroundColor");
                if(shadow.Parent!.TabIndex>=background.Parent!.TabIndex||background.Parent.TabIndex>=bg.Parent!.TabIndex||
                    !background.Controls.OfType<NumericUpDown>().Any(c=>c.TabStop))throw new Exception("Tab order");
            }
            L.Load("ko-KR");
        });
        Check("Text preview keyboard moves one source pixel and resizes proportionally",()=>
        {
            using var canvas=new TextOverlayCanvas{Size=new Size(500,360),ReferenceSize=new Size(640,480),
                Options=new("Move",FontSize:24,X:.25f,Y:.25f)};
            Point Position()=>(Point)canvas.GetType().GetProperty("TextPosition",F)!.GetValue(canvas)!;
            Point original=Position();
            var initial=Field<TextOverlayRenderer>(canvas,"renderer");
            var method=canvas.GetType().GetMethod("ProcessCmdKey",F)!;
            object[] args={Message.Create(IntPtr.Zero,0,IntPtr.Zero,IntPtr.Zero),Keys.Right};
            if(!(bool)method.Invoke(canvas,args)!||Position()!=new Point(original.X+1,original.Y)||
                !ReferenceEquals(initial,Field<TextOverlayRenderer>(canvas,"renderer")))throw new Exception("One-pixel movement");
            method.Invoke(canvas,args);
            if(Position().X!=original.X+1)throw new Exception("Native repeat bypassed delay");
            Call(canvas,"OnKeyUp",new KeyEventArgs(Keys.Right));
            Point anchor=Position();
            canvas.OptionsChanged+=value=>
            {
                var before=Field<TextOverlayRenderer>(canvas,"renderer");
                canvas.Options=value;
                if(!ReferenceEquals(before,Field<TextOverlayRenderer>(canvas,"renderer")))
                    throw new Exception("Editor resize notification recreated the renderer");
            };
            foreach(var (key,expected) in new[]{(Keys.Right,25),(Keys.Down,26),(Keys.Left,25),(Keys.Up,24)})
            {
                args[1]=key|Keys.Shift;method.Invoke(canvas,args);Call(canvas,"OnKeyUp",new KeyEventArgs(key));
                if(canvas.Options.FontSize!=expected||Position()!=anchor)throw new Exception($"Resize anchor or size: {key}");
            }
            canvas.MoveByKey(Keys.Left,false,5000);canvas.MoveByKey(Keys.Up,false,5000);
            if(Position()!=Point.Empty)throw new Exception("Movement exceeded preview");
        });
        Check("Preview drag moves text while reusing its glyph raster",()=>
        {
            using var canvas=new TextOverlayCanvas{Size=new Size(400,300),ReferenceSize=new Size(600,448),Options=new("Drag",FontSize:24)};
            _=canvas.Handle;var before=Field<TextOverlayRenderer>(canvas,"renderer");var scene=(Rectangle)canvas.GetType().GetProperty("Scene",F)!.GetValue(canvas)!;var p=(Point)canvas.GetType().GetProperty("TextPosition",F)!.GetValue(canvas)!;
            int x=scene.X+(int)((p.X+before.Image.Width/2)*(float)scene.Width/600),y=scene.Y+(int)((p.Y+before.Image.Height/2)*(float)scene.Height/448);
            Call(canvas,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,x,y,0));Call(canvas,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,0,x+40,y+30,0));Call(canvas,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,x+40,y+30,0));
            var after=(Point)canvas.GetType().GetProperty("TextPosition",F)!.GetValue(canvas)!;if(after.X<=p.X||after.Y<=p.Y||!ReferenceEquals(before,Field<TextOverlayRenderer>(canvas,"renderer")))throw new Exception("Drag position/raster cache");
        });
        Check("Desktop preview is capture-excluded, nonactivating, click-through and independently hideable",()=>
        {
            using var window=new TextOverlayWindow();var options=new TextOverlayOptions("TEXT",FontSize:24);window.Update(options,new Rectangle(10,10,600,448),true);Application.DoEvents();if(!window.Visible||!GetWindowDisplayAffinity(window.Handle,out var affinity)||affinity!=0x11)throw new Exception("Capture affinity");if(SendMessage(window.Handle,0x84,IntPtr.Zero,IntPtr.Zero)!=(IntPtr)(-1)||SendMessage(window.Handle,0x21,IntPtr.Zero,IntPtr.Zero)!=(IntPtr)3)throw new Exception("Input intercepted");window.Update(options,new Rectangle(10,10,600,448),false);if(window.Visible)throw new Exception("Hide failed");
        });
        Check("Separate FFV1 recordings preserve independent 99/100 text and background",()=>Pump(Task.Run(async()=>
        {
            foreach(int textAlpha in new[]{100,99})foreach(int backgroundAlpha in new[]{100,99})
            {
                var s=Config($"transparency-{textAlpha}-{backgroundAlpha}");
                s.Codec="FFV1";s.Container="mkv";s.EncodingMode="Direct";s.DirectEncoder="CPU";s.FixedFps=true;
                s.TextOverlayEnabled=true;
                s.TextOverlay=new("TEST",FontSize:32,Outline:0,Shadow:0,X:0,Y:0,Color:Color.White.ToArgb(),
                    Transparency:textAlpha,BackgroundColor:Color.Red.ToArgb(),BackgroundTransparency:backgroundAlpha);
                using var recording=new DirectRecordingSession(s,()=>new StaticScreen());
                var completed=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);
                recording.Completed+=(ok,message)=>completed.TrySetResult((ok,message));
                recording.Start();
                await Task.Delay(350);
                recording.Stop();
                var result=await completed.Task.WaitAsync(TimeSpan.FromSeconds(20));
                if(!result.Item1)throw new Exception(result.Item2);
                var video=Directory.GetFiles(s.OutputFolder,"*.mkv").Single();
                var raw=Path.Combine(s.OutputFolder,"frame.bgra");
                using var tools=ToolPaths.Use(s);
                var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",video,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo",raw],20);
                if(decode.Code!=0)throw new Exception(decode.Log);
                var frame=File.ReadAllBytes(raw);
                if(frame.Length!=160*120*4||frame[2]>frame[0]!=(backgroundAlpha==99)||
                    frame.Where((_,i)=>i%4==0).Any(v=>v>frame[0])!=(textAlpha==99))
                    throw new Exception($"Wrong text/background with {textAlpha}/{backgroundAlpha}");
            }
        })));
        Check("NVIDIA scene pixels and upload counts at text/background transparency 99 and 100",()=>
        {
            var adapter=GpuInventory.Enumerate().Adapters.First(a=>a.Encoder=="NVIDIA");
            const int width=320,height=180;
            var settings=Config("gpu-transparency");
            settings.Area=new(0,0,width,height);
            var desktop=new byte[width*height*4];
            for(int i=3;i<desktop.Length;i+=4)desktop[i]=255;
            foreach(int textAlpha in new[]{100,99})foreach(int backgroundAlpha in new[]{100,99})
            {
                settings.TextOverlay=new("TEST",FontSize:32,Outline:0,Shadow:0,X:0,Y:0,
                    Transparency:textAlpha,BackgroundColor:Color.Red.ToArgb(),BackgroundTransparency:backgroundAlpha);
                using var gpu=new GpuVideoEncoder(new GpuVideoEncoder.Config
                {
                    Width=width,Height=height,Fps=30,Codec=0,Depth=8,Preset=4,Qp=24,Gop=30,Profile=3,
                    Low=unchecked((uint)adapter.Luid),High=(int)(adapter.Luid>>32)
                });
                using var composer=new GpuOverlayComposer(gpu,settings,_=>80);
                gpu.Upload(desktop);
                composer.Composite(Point.Empty,null,new MouseEffectFrame(Point.Empty,IntPtr.Zero,false,[],0),null,true,null);
                var frame=gpu.ReadSceneForTest();
                using var geometry=new TextOverlayRenderer(settings.TextOverlay);
                long expected=(long)geometry.Image.Width*geometry.Image.Height*4*((textAlpha==99?1:0)+(backgroundAlpha==99?1:0));
                if(gpu.Stats().OverlayUploadBytes!=expected||frame[2]>frame[0]!=(backgroundAlpha==99)||
                    frame.Where((_,i)=>i%4==0).Any(v=>v>0)!=(textAlpha==99))
                    throw new Exception($"Wrong GPU text/background with {textAlpha}/{backgroundAlpha}");
            }
        });
        foreach(string mode in new[]{"lossless","automatic","webcam-only","separate-webcam"})Check(mode+": encoded text ON/OFF, pause/resume and hidden-display inclusion",()=>Pump(Task.Run(async()=>
        {
            var s=Config("record-"+mode);s.Codec=mode=="lossless"?"FFV1":"H264";s.Container=mode=="lossless"?"mkv":"mp4";s.TextOverlayShowPreview=false;s.EncodingMode=mode=="automatic"?"Automatic":"Direct";s.Hardware=false;s.WebcamSaveMode="Separate";
            AudioCaptureSession Audio(Settings a,string prefix)=>new(a,prefix,Array.Empty<WaveFormat>());
            s.Webcam=mode=="separate-webcam";
            using IRecordingSession session=mode=="webcam-only"?new WebcamOnlySession(withDummy(),_=>new Camera(),Audio):mode=="automatic"?new RecordingSession(s,Audio,overlaySourceFactory:()=>new StaticScreen()):new DirectRecordingSession(s,()=>new StaticScreen(),Audio,webcamFactory:_=>new Camera());
            var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);session.Completed+=(ok,text)=>done.TrySetResult((ok,text));session.Start();var control=(ITextOverlayControl)session;await Task.Delay(250);control.SetTextOverlay(true);await Task.Delay(350);session.TogglePause();int before=session.Frames;await Task.Delay(150);if(session.Frames!=before)throw new Exception("Frames during pause");session.TogglePause();await Task.Delay(100);control.SetTextOverlay(false);await Task.Delay(250);session.Stop();var result=await done.Task.WaitAsync(TimeSpan.FromSeconds(40));if(!result.Item1)throw new Exception(result.Item2);
            var file=Directory.GetFiles(s.OutputFolder,"*."+s.Container).Single(p=>mode!="separate-webcam"||!Path.GetFileNameWithoutExtension(p).EndsWith(s.WebcamSuffix));string decoded=Path.Combine(s.OutputFolder,"decoded.bgra");using var tools=ToolPaths.Use(s);var decode=await RecordingSession.RunFfmpeg(["-v","error","-i",file,"-fps_mode","passthrough","-pix_fmt","bgra","-f","rawvideo",decoded],30);if(decode.Code!=0)throw new Exception(decode.Log);var bytes=File.ReadAllBytes(decoded);int stride=160*120*4,frames=bytes.Length/stride;if(frames<3)throw new Exception("Static-frame text changes not saved");int White(int f){int n=0;for(int i=f*stride;i<(f+1)*stride;i+=4)if(bytes[i]>160&&bytes[i+1]>160&&bytes[i+2]>160)n++;return n;}if(White(0)!=0||White(frames-1)!=0||!Enumerable.Range(0,frames).Any(i=>White(i)>30))throw new Exception("Encoded inclusion phases");
            if(mode=="separate-webcam")
            {
                string camera=Directory.GetFiles(s.OutputFolder,"*"+s.WebcamSuffix+".mp4").Single(),rawCamera=Path.Combine(s.OutputFolder,"camera.bgra");var camDecode=await RecordingSession.RunFfmpeg(["-v","error","-i",camera,"-frames:v","1","-pix_fmt","bgra","-f","rawvideo",rawCamera],20);if(camDecode.Code!=0||File.ReadAllBytes(rawCamera).Where((b,i)=>i%4!=3).Any(b=>b>40))throw new Exception("Text leaked into separate webcam file");
            }
            Settings withDummy(){s.CaptureTarget="Webcam";s.Webcam=true;return s;}
        })));
    }
    sealed class StaticScreen:DirectRecordingSession.IFrameSource
    {
        bool first=true;public int Read(byte[] pixels){if(!first)return 0;first=false;Array.Fill(pixels,(byte)10);return 1;}public void MoveTo(Point p){}public void Dispose(){}
    }
    sealed class Camera:IWebcamFrames
    {
        public int Width=>160;public int Height=>120;public int Fps=>30;
        public async Task Read(byte[] pixels,CancellationToken token){await Task.Delay(33,token);Array.Fill(pixels,(byte)10);}public void Dispose(){}
    }
}




