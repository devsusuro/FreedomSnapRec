using System.Reflection;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal static class AudioGainTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    static void Call(object o,string n)=>o.GetType().GetMethod(n,Flags)!.Invoke(o,null);
    internal static void Run(string directory,bool uiOnly=false)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action action){try{action();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}File.WriteAllText(Path.Combine(directory,"audio-gain-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        if(!uiOnly)
        {
        Check("All sample formats: copy, zero, double, clipping, immutable input",()=>
        {
            foreach(var format in new[]{new WaveFormat(48000,8,1),new WaveFormat(48000,16,1),new WaveFormat(48000,24,1),new WaveFormat(48000,32,1),WaveFormat.CreateIeeeFloatWaveFormat(48000,1),WaveFormat.CreateCustomFormat(WaveFormatEncoding.IeeeFloat,48000,1,384000,8,64),new WaveFormatExtensible(48000,16,2)})
            {
                int width=format.BitsPerSample/8;byte[] source=new byte[width*4];
                for(int i=0;i<4;i++)
                {
                    double v=new[]{.25,-.25,.9,-.9}[i];var b=source.AsSpan(i*width,width);
                    switch(LiveAudioEncoder.RawFormat(format))
                    {
                        case "u8":b[0]=(byte)(128+v*128);break;
                        case "s16le":BitConverter.TryWriteBytes(b,(short)(v*32768));break;
                        case "s24le":int x=(int)(v*8388608);b[0]=(byte)x;b[1]=(byte)(x>>8);b[2]=(byte)(x>>16);break;
                        case "s32le":BitConverter.TryWriteBytes(b,(int)(v*2147483648));break;
                        case "f32le":BitConverter.TryWriteBytes(b,(float)v);break;
                        case "f64le":BitConverter.TryWriteBytes(b,v);break;
                    }
                }
                double Read(byte[] b,int i)
                {
                    var a=b.AsSpan(i*width,width);
                    return LiveAudioEncoder.RawFormat(format) switch{
                        "u8"=>(a[0]-128)/128.0,"s16le"=>BitConverter.ToInt16(a)/32768.0,
                        "s24le"=>((a[0]|a[1]<<8|a[2]<<16)<<8>>8)/8388608.0,
                        "s32le"=>BitConverter.ToInt32(a)/2147483648.0,"f32le"=>BitConverter.ToSingle(a),_=>BitConverter.ToDouble(a)};
                }
                var original=source.ToArray();var output=new byte[source.Length];AudioGain.Apply(format,source,output,100);if(!source.SequenceEqual(output))throw new Exception("100% changed bits");
                AudioGain.Apply(format,source,output,0);for(int i=0;i<4;i++)if(Read(output,i)!=0)throw new Exception("Zero");
                AudioGain.Apply(format,source,output,200);if(Math.Abs(Read(output,0)-.5)>.01||Math.Abs(Read(output,1)+.5)>.01||Read(output,2)<.98||Read(output,3)>-.99)throw new Exception("Scale/clamp "+format);
                if(!original.SequenceEqual(source))throw new Exception("Input mutated");
            }
        });
        foreach(string timing in new[]{"After","During"})Check(timing+": separate sources, live gain, pause, mute, actual output",()=>Task.Run(async()=>
        {
            string folder=Path.Combine(directory,timing);Directory.CreateDirectory(folder);var settings=new Settings(Path.Combine(folder,"test.ini")){Mode="화면+소리",SystemAudio=true,Microphone=true,SystemAudioGain=200,MicrophoneGain=50,AudioCompressionTiming=timing,AudioCodec="AAC",SampleRate=48000,Channels=2};
            var format=WaveFormat.CreateIeeeFloatWaveFormat(48000,2);using var audio=new AudioCaptureSession(settings,Path.Combine(folder,"rec"),[format,format],true);audio.Start();
            var watch=System.Diagnostics.Stopwatch.StartNew();int packets=0;
            var packet=new byte[480*8];for(int phase=0;phase<3;phase++)
            {
                if(phase==1){audio.SetGain(false,50);audio.SetGain(true,200);audio.SetPaused(true);audio.FeedForTest(0,packet);audio.SetPaused(false);}
                if(phase==2){audio.SetInputEnabled(false,false);audio.SetGain(true,0);}
                for(int n=0;n<40;n++)
                {
                    for(int channel=0;channel<2;channel++)
                    {
                        double hz=channel==0?400:800;
                        for(int f=0;f<480;f++)for(int c=0;c<2;c++)BitConverter.TryWriteBytes(packet.AsSpan((f*2+c)*4,4),(float)(.1*Math.Sin(2*Math.PI*hz*(n*480+f)/48000)));
                        audio.FeedForTest(channel,packet);
                    }
                    packets++;double remaining=packets*10-watch.Elapsed.TotalMilliseconds;if(remaining>0)await Task.Delay(TimeSpan.FromMilliseconds(remaining));
                }
            }
            await audio.StopAsync();string decoded=Path.Combine(folder,"decoded.pcm");var args=new List<string>{"-v","error","-n"};foreach(string path in audio.Paths)args.AddRange(["-i",path]);if(audio.Paths.Count==2)args.AddRange(["-filter_complex","[0:a][1:a]amix=inputs=2:normalize=0[m]","-map","[m]"]);args.AddRange(["-f","f32le","-ar","48000","-ac","1",decoded]);var result=await RecordingSession.RunFfmpeg(args,20);if(result.Code!=0)throw new Exception(result.Log);
            var bytes=File.ReadAllBytes(decoded);float[] data=new float[bytes.Length/4];Buffer.BlockCopy(bytes,0,data,0,bytes.Length);
            double Amplitude(int start,double hz){double a=0,b=0;for(int i=0;i<4800;i++){double angle=2*Math.PI*hz*i/48000;a+=data[start+i]*Math.Cos(angle);b+=data[start+i]*Math.Sin(angle);}return 2*Math.Sqrt(a*a+b*b)/4800;}
            int p0=(int)(.15*48000),p1=(int)(.65*48000),p2=(int)(1.08*48000);if(data.Length<p2+4800)throw new Exception("Short audio");
            if(Amplitude(p0,400)<.15||Amplitude(p0,800)>.08||Amplitude(p1,400)>.08||Amplitude(p1,800)<.15||Amplitude(p2,400)>.01||Amplitude(p2,800)>.01)throw new Exception("Gain/source phases incorrect: "+string.Join(",",new[]{Amplitude(p0,400),Amplitude(p0,800),Amplitude(p1,400),Amplitude(p1,800),Amplitude(p2,400),Amplitude(p2,800)}));
        }).GetAwaiter().GetResult());
        }
        Check("UI sync, popup devices, INI, pending, tooltips, separators, live guards",()=>
        {
            L.Load("ko-KR");
            var settings=new Settings(Path.Combine(directory,"ui.ini")){OutputFolder=directory,SystemAudioGain=100,MicrophoneGain=100};
            settings.Save();
            var originalIni=File.ReadAllBytes(settings.ConfigPath);
            using var main=new MainForm(settings,preview:true);
            main.Show();Application.DoEvents();
            var inputs=Field<Dictionary<string,Control>>(main,"inputs");var panel=Field<FlowLayoutPanel>(main,"panel");
            var pairs=Field<List<(TrackBar Main,TrackBar Popup)>>(main,"audioGainSliders");
            foreach(var pair in pairs){pair.Main.Value=175;if(pair.Popup.Value!=175)throw new Exception("Popup sync");pair.Popup.Value=125;if(pair.Main.Value!=125)throw new Exception("Main sync");}
            var resets=Field<List<(Button Main,Button Popup,TrackBar Slider)>>(main,"audioGainResets");
            foreach(var r in resets)
            {
                r.Slider.Value=175;var source=ReferenceEquals(r.Slider,inputs["SystemAudioGain"])?"SystemAudio":"Microphone";var resetMenu=inputs[source].ContextMenuStrip!;resetMenu.Show(main,new Point(20,20));Application.DoEvents();r.Popup.PerformClick();resetMenu.Close();if(r.Slider.Value!=100)throw new Exception("Popup reset");
                r.Slider.Value=125;
            }
            if(inputs["SystemAudioGain"].Visible||inputs["MicrophoneGain"].Visible)throw new Exception("Old gain controls visible");
            var devices=Field<TableLayoutPanel>(main,"deviceButtonsRow");if(devices.Controls.Count!=3)throw new Exception("Device buttons");
            panel.ScrollControlIntoView(inputs["AudioCodec"].Parent!);Application.DoEvents();
            using(var image=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size));image.Save(Path.Combine(directory,"audio-gain-ui.png"));}
            var save=Field<Button>(main,"saveButton");
            if(!main.HasPendingSettings||!save.Enabled||!File.ReadAllBytes(settings.ConfigPath).SequenceEqual(originalIni))
                throw new Exception("Volume changes should be pending without writing the INI");
            Call(main,"ReadSettings");
            if(settings.SystemAudioGain!=125||settings.MicrophoneGain!=125||!main.HasPendingSettings||!File.ReadAllBytes(settings.ConfigPath).SequenceEqual(originalIni))
                throw new Exception("Reading current settings should update only the in-memory values");
            save.PerformClick();
            var loaded=new Settings(settings.ConfigPath);
            if(loaded.SystemAudioGain!=125||loaded.MicrophoneGain!=125||main.HasPendingSettings||save.Enabled)
                throw new Exception("The save button should persist both volumes and clear pending changes");
            foreach(var (source,device) in new[]{("SystemAudio","OutputDevice"),("Microphone","InputDevice")})
            {
                var toggle=(SourceToggle)inputs[source];if(!toggle.HintText.Contains("\r\n\r\n")||!toggle.HintText.Contains("우클릭"))throw new Exception("Tooltip");
                var menu=toggle.ContextMenuStrip!;menu.Show(main,new Point(20,20));Application.DoEvents();if(menu.Items.Count!=((ComboBox)inputs[device]).Items.Count+2)throw new Exception("Device list");((ToolStripMenuItem)menu.Items[2]).PerformClick();menu.Close();
            }
            foreach(var (name,anchor,after) in new[]{
                ("videoSeparator",inputs["Container"].Parent!,false),
                ("audioSeparator",inputs["AudioCodec"].Parent!,false),
                ("audioEndSeparator",(Control)devices,true)})
            {
                var line=panel.Controls.Find(name,false).Single();
                if(line.Height+line.Margin.Vertical!=7)throw new Exception("Line height "+name);
                if(panel.Controls.GetChildIndex(line)!=panel.Controls.GetChildIndex(anchor)+(after?1:-1))
                    throw new Exception("Line position "+name);
            }
            var fake=new GainSession();typeof(MainForm).GetField("session",Flags)!.SetValue(main,fake);Call(main,"UpdateRecordingVisual");pairs[0].Main.Value=210;if(fake.Gain!=210||!pairs[0].Main.Enabled)throw new Exception("Live");fake.Finalizing=true;Call(main,"UpdateRecordingVisual");if(pairs.Any(p=>p.Main.Enabled))throw new Exception("Saving");typeof(MainForm).GetField("session",Flags)!.SetValue(main,null);main.Close();
        });
    }
    sealed class GainSession:IRecordingSession,IAudioGainControl
    {
        public bool Active=>true;public bool Paused=>false;public bool Finalizing{get;set;}public int Frames=>1;public TimeSpan Elapsed=>TimeSpan.Zero;public int Gain;
        public event Action<string>? Message{add{}remove{}}public event Action<bool,string>? Completed{add{}remove{}}
        public bool CanSetAudioGain(bool microphone)=>!Finalizing;public void SetAudioGain(bool microphone,int percent)=>Gain=percent;
        public void Start(){}public void Stop(){}public void TogglePause(){}public void MoveArea(Rectangle r){}public void Dispose(){}
    }
}
