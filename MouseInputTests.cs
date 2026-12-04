using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class MouseInputTests
{
    const BindingFlags F=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll")]static extern bool GetWindowDisplayAffinity(IntPtr hwnd,out uint affinity);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    static IEnumerable<Control> All(Control c)=>new[]{c}.Concat(c.Controls.Cast<Control>().SelectMany(All));
    internal static void Run(string root)
    {
        Directory.CreateDirectory(root);L.Load("ko-KR");var results=new List<object>();
        void Check(string name,Action action)
        {
            try{action();results.Add(new{name,passed=true});}
            catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}
            File.WriteAllText(Path.Combine(root,"mouse-input-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
        }
        Check("Visible primary and extra effects pass same-thread hit tests without activating or eating clicks",()=>
        {
            using var host=new Form{Size=new(400,240),StartPosition=FormStartPosition.Manual,Location=new(100,100),ShowInTaskbar=false};
            var button=new Button{Text="Settings",Bounds=new(40,40,180,80)};host.Controls.Add(button);host.Show();host.Activate();Application.DoEvents();var foreground=GetForegroundWindow();
            using var effect=new MouseEffectWindow();long now=Stopwatch.GetTimestamp();var point=button.PointToScreen(new(50,40));
            var options=new MouseEffectOptions(Highlight:true,Left:new(true,100,5,255,0,0,100,1000,"Disc","None"),Right:new(true));
            var frame=new MouseEffectFrame(point,IntPtr.Zero,true,[new(point,0,now),new(point,1,now)],now);
            for(int iteration=0;iteration<5;iteration++)
            {
                effect.Update(options,frame,true);Application.DoEvents();
                var extra=(List<MouseEffectWindow>)typeof(MouseEffectWindow).GetField("extra",F)!.GetValue(effect)!;
                if(extra.Count<2)throw new Exception("Extra effects not exercised");
                foreach(var window in new[]{effect}.Concat(extra))
                {
                    var xy=(IntPtr)((point.Y<<16)|(point.X&65535));
                    if(SendMessage(window.Handle,0x84,IntPtr.Zero,xy)!=(IntPtr)(-1))throw new Exception("Effect owns hit test");
                    if(SendMessage(window.Handle,0x21,host.Handle,IntPtr.Zero)!=(IntPtr)3)throw new Exception("Effect activates/eats click");
                    int style=GetWindowLong(window.Handle,-20);if((style&0x8080020)!=0x8080020)throw new Exception("Layered/transparent/noactivate styles lost");
                    if(!GetWindowDisplayAffinity(window.Handle,out uint mode)||mode!=0x11)throw new Exception("Capture exclusion lost");
                }
                if(GetForegroundWindow()!=foreground)throw new Exception("Foreground stolen");
                effect.Update(options,frame,false);
            }
            host.Close();
        });
        foreach(int button in Enumerable.Range(0,3))Check($"Button {button}: numeric entry, slider sync, limits and reset",()=>
        {
            var defaults=new MouseEffectOptions().Click(button);using var form=new MouseClickSettingsForm("Click",defaults,defaults);form.Show();Application.DoEvents();
            var sliders=All(form).OfType<TrackBar>().ToArray();var entries=All(form).OfType<NumericUpDown>().Where(n=>n.Parent!.Controls.OfType<TrackBar>().Any()).ToArray();
            if(sliders.Length!=4||entries.Length!=4)throw new Exception("Four editable values required");
            int[] values=[123,7,42,770];
            for(int i=0;i<4;i++)
            {
                entries[i].Text=values[i].ToString();entries[i].ValidateEditForTest();
                if(sliders[i].Value!=values[i])throw new Exception("Typed value not applied");
                sliders[i].Value=sliders[i].Maximum;if(entries[i].Value!=sliders[i].Maximum)throw new Exception("Slider sync");
                entries[i].Value=values[i];
            }
            var v=form.Value;if(v.Size!=123||v.Thickness!=7||v.Opacity!=58||v.DurationMs!=770)throw new Exception("Saved values differ");
            using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new(Point.Empty,form.Size));image.Save(Path.Combine(root,$"click-{button}.png"));}
            All(form).OfType<Button>().Single(b=>b.Name=="resetClickSettings").PerformClick();if(form.Value!=defaults)throw new Exception("Reset differs");form.Close();
        });
        Check("Mouse tab waits for actual buttons, selects only matching animation and shares cursor center",()=>
        {
            using var sample=new MouseEffectSample{Size=new(200,400),Options=new(Left:new(true),Right:new(true),Middle:new(true))};
            long now=Stopwatch.GetTimestamp();if(sample.PreviewFrame(now).Clicks.Length!=0||sample.PreviewFrame(now+Stopwatch.Frequency*4).Clicks.Length!=0)throw new Exception("Idle preview animates");
            MouseButtons[] buttons=[MouseButtons.Left,MouseButtons.Right,MouseButtons.Middle];
            for(int i=0;i<3;i++)
            {
                typeof(MouseEffectSample).GetMethod("OnMouseDown",F)!.Invoke(sample,[new MouseEventArgs(buttons[i],1,20,30,0)]);
                var frame=sample.PreviewFrame(Stopwatch.GetTimestamp());if(frame.Clicks.Length!=1||frame.Clicks[0].Button!=i||frame.Clicks[0].Position!=frame.Position)throw new Exception("Wrong effect/position");
                var later=sample.PreviewFrame(frame.Timestamp+Stopwatch.Frequency*4);if(later.Clicks[0].Timestamp!=frame.Clicks[0].Timestamp)throw new Exception("Unexpected repeat");
            }
        });
        Check("Individual click editor repeats 500 ms after animation ends",()=>
        {
            using var sample=new MouseEffectSample{ClickOnly=true,Size=new(200,400)};long now=Stopwatch.GetTimestamp();var first=sample.PreviewFrame(now).Clicks[0];
            var before=sample.PreviewFrame(first.Timestamp+Stopwatch.Frequency*829/1000).Clicks[0];if(before.Timestamp!=first.Timestamp)throw new Exception("Early repeat");
            long next=first.Timestamp+Stopwatch.Frequency*830/1000;var after=sample.PreviewFrame(next).Clicks[0];if(after.Timestamp!=next)throw new Exception("Post-animation 500 ms repeat missing");
        });
        Check("Audio-only notice is shortened",()=>{if(L.T("audioOnly.modeNotice")!="<소리만 녹음 상태>")throw new Exception("Notice");});
    }
    static void ValidateEditForTest(this NumericUpDown input)=>typeof(NumericUpDown).GetMethod("ValidateEditText",F)!.Invoke(input,null);
}

