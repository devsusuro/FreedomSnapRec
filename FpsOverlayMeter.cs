namespace FreedomSnapRec;
internal sealed class FpsOverlayMeter:IDisposable
{
    double lastTime;
    int lastFrames;
    TextOverlayRenderer? renderer;
    internal double Value{get;private set;}
    internal void Reset(){lastTime=0;lastFrames=0;Value=0;}
    internal bool Update(int frames,double elapsed)
    {
        double interval=elapsed-lastTime;
        if(interval<1)return false;
        double next=(frames-lastFrames)/interval;
        lastTime=elapsed;lastFrames=frames;
        bool changed=Math.Round(next,2)!=Math.Round(Value,2);
        Value=next;
        return changed;
    }
    internal static string Format(double value,bool suffix)=>value.ToString("F2",System.Globalization.CultureInfo.InvariantCulture)+(suffix?" FPS":"");
    internal TextOverlayRenderer Render(Settings settings)
    {
        var options=settings.FpsOverlay with{Text=Format(Value,settings.FpsShowSuffix)};
        if(renderer?.Options!=options){renderer?.Dispose();renderer=new(options);}
        return renderer;
    }
    public void Dispose()=>renderer?.Dispose();
}
