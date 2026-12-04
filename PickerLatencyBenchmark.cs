using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class PickerLatencyBenchmark
{
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);L.Load("ko-KR");var metrics=new List<object>();var cursor=Cursor.Position;
        try
        {
            foreach(var screen in Screen.AllScreens)
            {
                var bounds=screen.Bounds;var pixels=new byte[bounds.Width*bounds.Height*4];for(int i=0;i<pixels.Length;i+=4){pixels[i]=(byte)(i%251);pixels[i+1]=80;pixels[i+2]=150;pixels[i+3]=255;}
                using var desktop=new FrozenDesktop(bounds,pixels);using var picker=new FrozenSelectionForm(desktop,new Settings(Path.Combine(directory,"perf.ini")),false);
                int paints=0;picker.Paint+=(_,_)=>paints++;picker.Show();picker.Activate();long warm=Environment.TickCount64+300;while(Environment.TickCount64<warm){Application.DoEvents();Thread.Sleep(1);}
                var samples=new List<double>();var mouse=typeof(FrozenSelectionForm).GetMethod("OnMouseMove",BindingFlags.NonPublic|BindingFlags.Instance)!;
                for(int n=0;n<75;n++)
                {
                    int before=paints;var clock=Stopwatch.StartNew();mouse.Invoke(picker,[new MouseEventArgs(MouseButtons.None,0,400+n*3,400+n*2,0)]);
                    while(paints==before&&clock.ElapsedMilliseconds<250){Application.DoEvents();Thread.Sleep(1);}
                    if(paints==before)throw new Exception("No mouse repaint");if(n>=15)samples.Add(clock.Elapsed.TotalMilliseconds);
                }
                samples.Sort();metrics.Add(new{screen=screen.DeviceName,width=bounds.Width,height=bounds.Height,meanMs=samples.Average(),medianMs=samples[samples.Count/2],p95Ms=samples[(int)(samples.Count*.95)],samples=samples.Count,method="UI mouse handler entry to completed Paint; includes message pumping, excludes device polling/DWM scanout"});picker.Close();Application.DoEvents();
            }
        }
        finally{Cursor.Position=cursor;}
        File.WriteAllText(Path.Combine(directory,"picker-latency.json"),JsonSerializer.Serialize(metrics,new JsonSerializerOptions{WriteIndented=true}));
    }
}
