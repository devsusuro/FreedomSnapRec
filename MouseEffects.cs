using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace FreedomSnapRec;

public sealed record MouseClickStyle(bool Enabled=false,int Size=60,int Thickness=4,int Red=255,int Green=80,int Blue=60,int Opacity=50,int DurationMs=330,string Shape="Ring",string Animation="Grow");
public sealed record MouseEffectOptions(int CursorPercent=100,bool Highlight=false,int HighlightSize=100,int Red=255,int Green=235,int Blue=0,int Opacity=50,MouseClickStyle? Left=null,MouseClickStyle? Right=null,MouseClickStyle? Middle=null)
{
    internal MouseClickStyle Click(int button)=>button switch{0=>Left??new(),1=>Right??new(Red:60,Green:130,Blue:255),_=>Middle??new(Red:70,Green:220,Blue:110)};
    internal bool Required=>CursorPercent!=100||Highlight||Left?.Enabled==true||Right?.Enabled==true||Middle?.Enabled==true;
    internal bool HasPreviewEffects=>Highlight&&Opacity>0||
        Left is {Enabled:true,Opacity:>0}||Right is {Enabled:true,Opacity:>0}||Middle is {Enabled:true,Opacity:>0};
    internal static MouseEffectOptions Parse(string text)
    {
        try
        {
            var v=JsonSerializer.Deserialize<MouseEffectOptions>(text)??new();
            int C(int n)=>Math.Clamp(n,0,255);
            MouseClickStyle Clean(MouseClickStyle c)=>c with{Size=Math.Clamp(c.Size,4,400),Thickness=Math.Clamp(c.Thickness,1,30),Red=C(c.Red),Green=C(c.Green),Blue=C(c.Blue),Opacity=Math.Clamp(c.Opacity,0,100),DurationMs=Math.Clamp(c.DurationMs,50,3000),Shape=c.Shape=="Disc"?"Disc":"Ring",Animation=c.Animation is "Grow" or "Shrink"?c.Animation:"None"};
            return v with{CursorPercent=Math.Clamp(v.CursorPercent,50,300),HighlightSize=Math.Clamp(v.HighlightSize,4,400),Red=C(v.Red),Green=C(v.Green),Blue=C(v.Blue),Opacity=Math.Clamp(v.Opacity,0,100),Left=Clean(v.Click(0)),Right=Clean(v.Click(1)),Middle=Clean(v.Click(2))};
        }
        catch(JsonException){return new();}
    }
}
internal readonly record struct MouseClick(Point Position,int Button,long Timestamp);
internal readonly record struct MouseEffectFrame(Point Position,IntPtr Cursor,bool CursorVisible,MouseClick[] Clicks,long Timestamp);

internal sealed class StationaryMouseHighlight:IDisposable
{
    readonly HdrCursorRenderer.Workspace cursorWorkspace=new();
    public void Dispose()=>cursorWorkspace.Dispose();
    MouseEffectOptions? settings;
    Rectangle capture;
    double nextSample;
    bool cursorEnabled,clicksActive;
    internal HdrCursorRenderer.Layer? CursorLayer{get;private set;}
    internal long CursorShapeVersion{get;private set;}
    internal bool HasVisibleLayer=>CursorLayer is not null||highlightPosition.HasValue||clicksActive;
    Size sampledCanvas;
    int sampledPadding;
    internal bool TryGetCursorLayer(MouseEffectFrame frame,Rectangle bounds,Size canvas,int percent,out HdrCursorRenderer.Layer? layer)
    {
        layer=CursorLayer;
        return cursorEnabled&&Frame==frame&&capture==bounds&&sampledCanvas==canvas&&
            sampledPadding==0&&settings?.CursorPercent==percent;
    }
    Point? highlightPosition;
    internal MouseEffectFrame? Frame{get;private set;}
    internal bool EffectChanged{get;private set;}

    internal bool NeedsFrame(MouseEffectOptions effects,bool cursor,Rectangle bounds,double seconds,double interval,Func<MouseEffectFrame> read,Size cursorCanvas,int padding=0)
    {
        EffectChanged=false;
        if(!cursor&&!effects.Highlight&&effects.Left?.Enabled!=true&&effects.Right?.Enabled!=true&&effects.Middle?.Enabled!=true)
        {
            EffectChanged=highlightPosition.HasValue||clicksActive;
            bool wasVisible=CursorLayer is not null||EffectChanged;
            highlightPosition=null;
            Frame=null;
            CursorLayer=null;clicksActive=false;cursorEnabled=false;
            return wasVisible;
        }
        bool styleChanged=Frame is null||effects!=settings||bounds!=capture||cursorEnabled!=cursor||
            cursor&& (cursorCanvas!=sampledCanvas||padding!=sampledPadding);
        if(!styleChanged&&seconds<nextSample)return false;

        var frame=read();
        bool clickVisible=false;
        foreach(var click in frame.Clicks)
        {
            if(MouseEffectRenderer.TryClick(effects.Click(click.Button),click.Timestamp,frame.Timestamp,out float size,out float stroke,out _)&&
                MouseEffectRenderer.CircleIntersects(click.Position,size,stroke,bounds)){clickVisible=true;break;}
        }
        var nextHighlight=MouseEffectRenderer.HighlightPosition(effects,frame,bounds);
        EffectChanged=clickVisible||clicksActive||nextHighlight!=highlightPosition||
            nextHighlight.HasValue&&(effects!=settings||bounds!=capture);
        highlightPosition=nextHighlight;
        // Sample the image as well as its location. A cursor can change its
        // pixels while retaining the same handle and hotspot.
        var layer=cursor?HdrCursorRenderer.RasterMapped(cursorCanvas,bounds,frame,effects.CursorPercent,padding,cursorWorkspace):null;
        bool sameShape=HdrCursorRenderer.SameShape(CursorLayer,layer);
        if(!sameShape&&layer is not null)CursorShapeVersion++;
        bool changed=EffectChanged||!sameShape||CursorLayer?.Position!=layer?.Position;
        CursorLayer=layer;
        sampledCanvas=cursorCanvas;sampledPadding=padding;
        Frame=frame;
        settings=effects;
        capture=bounds;
        cursorEnabled=cursor;clicksActive=clickVisible;
        nextSample=seconds+interval;
        return changed;
    }
}

// The hook only queues button-down events; it never delays or consumes user input.
internal sealed class MouseEffectInput:IDisposable
{
    [StructLayout(LayoutKind.Sequential)]struct HookData{public Point Point;public uint Data,Flags,Time;public UIntPtr Extra;}
    [StructLayout(LayoutKind.Sequential)]struct CursorInfo{public int Size,Flags;public IntPtr Handle;public Point Position;}
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int id,Hook callback,IntPtr module,uint thread);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr msg,IntPtr data);
    [DllImport("user32.dll")]static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string? name);
    static readonly object gate=new();static readonly Queue<MouseClick> clicks=new();
    static MouseClick[]? clickSnapshot;
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool PostThreadMessage(uint thread,uint message,IntPtr w,IntPtr l);
    readonly Hook callback;readonly Thread thread;IntPtr hook;uint threadId;bool disposed;
    internal MouseEffectInput()
    {
        callback=OnMouse;var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        thread=new Thread(()=>
        {
            try
            {
                threadId=GetCurrentThreadId();
                // The independent message loop keeps the hook responsive while recording
                // initialization or a modal dialog blocks the main UI thread.
                using var context=new ApplicationContext();using var sink=new Control();_ = sink.Handle;
                hook=SetWindowsHookEx(14,callback,GetModuleHandle(null),0);
                if(hook==IntPtr.Zero)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                ready.TrySetResult();Application.Run(context);
            }
            catch(Exception error){ready.TrySetException(error);}
            finally{if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);}
        }){IsBackground=true,Name="Mouse click effects"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.Task.GetAwaiter().GetResult();
    }
    IntPtr OnMouse(int code,IntPtr msg,IntPtr data)
    {
        if(code>=0)
        {
            int b=msg.ToInt32() switch{0x201=>0,0x204=>1,0x207=>2,_=>-1};
            if(b>=0){var d=Marshal.PtrToStructure<HookData>(data);Add(new(d.Point,b,Stopwatch.GetTimestamp()));}
        }
        return CallNextHookEx(hook,code,msg,data);
    }
    internal static void Add(MouseClick click){lock(gate){clicks.Enqueue(click);while(clicks.Count>128)clicks.Dequeue();clickSnapshot=null;}}
    internal static MouseEffectFrame Read()
    {
        long now=Stopwatch.GetTimestamp();MouseClick[] items;
        lock(gate)
        {
            while(clicks.TryPeek(out var c)&&Stopwatch.GetElapsedTime(c.Timestamp,now).TotalMilliseconds>3000)
            {
                clicks.Dequeue();
                clickSnapshot=null;
            }
            // Published arrays belong to the sampled frames and are never edited.
            items=clickSnapshot??=clicks.ToArray();
        }
        var ci=new CursorInfo{Size=Marshal.SizeOf<CursorInfo>()};bool ok=GetCursorInfo(ref ci);
        return new(ci.Position,ci.Handle,ok&&(ci.Flags&1)!=0,items,now);
    }
    public void Dispose(){if(disposed)return;disposed=true;PostThreadMessage(threadId,0x12,IntPtr.Zero,IntPtr.Zero);if(Thread.CurrentThread!=thread)thread.Join(2000);GC.KeepAlive(callback);}
}

internal static class MouseEffectRenderer
{
    [StructLayout(LayoutKind.Sequential)]struct IconInfo{[MarshalAs(UnmanagedType.Bool)]public bool Icon;public int X,Y;public IntPtr Mask,Color;}
    [DllImport("user32.dll")]static extern IntPtr CopyIcon(IntPtr icon);
    [DllImport("user32.dll")]static extern bool GetIconInfo(IntPtr icon,out IconInfo info);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr item);
    internal static void Draw(Graphics g,MouseEffectOptions options,MouseEffectFrame frame,Point origin,bool cursor)
    {
        DrawEffects(g,options,frame,origin);
        if(cursor&&frame.CursorVisible&&frame.Cursor!=IntPtr.Zero)
            DrawCursor(g,CursorAnimation.Image(frame.Cursor,frame.Timestamp),new Point(frame.Position.X-origin.X,frame.Position.Y-origin.Y),options.CursorPercent);
    }
    static void DrawEffects(Graphics g,MouseEffectOptions options,MouseEffectFrame frame,Point origin)
    {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        if(options.Highlight&&frame.CursorVisible)Circle(g,frame.Position,origin,options.HighlightSize,0,Color.FromArgb(options.Opacity*255/100,options.Red,options.Green,options.Blue));
        foreach(var click in frame.Clicks)
        {
            var style=options.Click(click.Button);
            if(TryClick(style,click.Timestamp,frame.Timestamp,out float size,out float stroke,out int alpha))
                Circle(g,click.Position,origin,size,stroke,Color.FromArgb(alpha,style.Red,style.Green,style.Blue));
        }
    }
    internal static bool TryClick(MouseClickStyle style,long started,long now,out float size,out float stroke,out int alpha)
    {
        size=stroke=0;alpha=0;
        double elapsed=Stopwatch.GetElapsedTime(started,now).TotalMilliseconds;
        if(!style.Enabled||elapsed<0||elapsed>=style.DurationMs)return false;
        float progress=(float)(elapsed/style.DurationMs);
        float scale=style.Animation=="Grow"?.15f+.85f*progress:style.Animation=="Shrink"?1-.85f*progress:1;
        size=Math.Max(2,style.Size*scale);
        stroke=style.Shape=="Ring"?Math.Min(style.Thickness,size/2):0;
        alpha=(int)(style.Opacity*255/100f*(1-progress));
        return alpha>0;
    }
    internal static bool CircleIntersects(Point center,float size,float stroke,Rectangle bounds)
    {
        if(bounds.Width<=0||bounds.Height<=0)return false;
        double left=(double)bounds.Left-center.X,right=(double)bounds.Right-center.X;
        double top=(double)bounds.Top-center.Y,bottom=(double)bounds.Bottom-center.Y;
        double x=Math.Clamp(0,left,right),y=Math.Clamp(0,top,bottom),radius=size/2.0;
        if(x*x+y*y>=radius*radius)return false;
        if(stroke<=0)return true;
        double farX=Math.Max(Math.Abs(left),Math.Abs(right)),farY=Math.Max(Math.Abs(top),Math.Abs(bottom));
        double inner=radius-stroke;
        return farX*farX+farY*farY>inner*inner;
    }
    internal static Point? HighlightPosition(MouseEffectOptions effects,MouseEffectFrame frame,Rectangle bounds)
        =>effects.Highlight&&effects.Opacity>0&&frame.CursorVisible&&
            CircleIntersects(frame.Position,effects.HighlightSize,0,bounds)?frame.Position:null;
    internal static void DrawEffectsMapped(Graphics g,MouseEffectOptions options,MouseEffectFrame frame,Rectangle display,Rectangle content)
    {
        var state=g.Save();
        g.TranslateTransform(content.X,content.Y);
        g.ScaleTransform((float)content.Width/display.Width,(float)content.Height/display.Height);
        DrawEffects(g,options,frame,display.Location);
        g.Restore(state);
    }
    static void Circle(Graphics g,Point position,Point origin,float size,float thickness,Color color)
    {
        var r=new RectangleF(position.X-origin.X-size/2,position.Y-origin.Y-size/2,size,size);
        if(thickness>0){float stroke=Math.Min(thickness,size/2);r.Inflate(-stroke/2,-stroke/2);using var pen=new Pen(color,stroke);g.DrawEllipse(pen,r);}else{using var brush=new SolidBrush(color);g.FillEllipse(brush,r);}
    }
    static void DrawCursor(Graphics g,IntPtr handle,Point position,int percent,float scaleX=1,float scaleY=1)
    {
        IntPtr copy=CopyIcon(handle);if(copy==IntPtr.Zero)return;
        try
        {
            if(!GetIconInfo(copy,out var info))return;
            try
            {
                using var icon=Icon.FromHandle(copy);
                scaleX*=percent/100f;scaleY*=percent/100f;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawIcon(icon,new Rectangle(position.X-(int)(info.X*scaleX),position.Y-(int)(info.Y*scaleY),
                    Math.Max(1,(int)(icon.Width*scaleX)),Math.Max(1,(int)(icon.Height*scaleY))));
            }
            finally{if(info.Mask!=IntPtr.Zero)DeleteObject(info.Mask);if(info.Color!=IntPtr.Zero)DeleteObject(info.Color);}
        }
        finally{DestroyIcon(copy);}
    }
    internal static void Composite(byte[] pixels,Size size,Point origin,MouseEffectOptions options,MouseEffectFrame frame,bool cursor)
        =>CompositeMapped(pixels,size,new Rectangle(origin,size),new Rectangle(Point.Empty,size),options,frame,cursor);
    internal static void CompositeMapped(byte[] pixels,Size size,Rectangle display,Rectangle content,MouseEffectOptions options,MouseEffectFrame frame,bool cursor)
    {
        if(display.Width<=0||display.Height<=0||content.Width<=0||content.Height<=0)return;
        var pin=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try
        {
            using var image=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppRgb,pin.AddrOfPinnedObject());
            using var g=Graphics.FromImage(image);
            if(display.Size==size&&content==new Rectangle(Point.Empty,size)){Draw(g,options,frame,display.Location,cursor);return;}
            float scaleX=(float)content.Width/display.Width,scaleY=(float)content.Height/display.Height;
            g.SetClip(content);
            DrawEffectsMapped(g,options,frame,display,content);
            if(cursor&&frame.CursorVisible&&frame.Cursor!=IntPtr.Zero)
            {
                int x=content.X+(int)Math.Round((frame.Position.X-display.X)*(double)scaleX);
                int y=content.Y+(int)Math.Round((frame.Position.Y-display.Y)*(double)scaleY);
                DrawCursor(g,CursorAnimation.Image(frame.Cursor,frame.Timestamp),new Point(x,y),options.CursorPercent,scaleX,scaleY);
            }
        }
        finally{pin.Free();}
    }
    internal static Rectangle Bounds(MouseEffectOptions options,MouseEffectFrame frame)
    {
        int capacity=frame.Clicks.Length+1;
        Span<Rectangle> regions=capacity<=129?stackalloc Rectangle[capacity]:new Rectangle[capacity];
        int count=EffectBounds(options,frame,regions);
        Rectangle result=Rectangle.Empty;
        for(int i=0;i<count;i++)result=result.IsEmpty?regions[i]:Rectangle.Union(result,regions[i]);
        return Rectangle.Intersect(result,SystemInformation.VirtualScreen);
    }
    internal static int EffectBounds(MouseEffectOptions options,MouseEffectFrame frame,Span<Rectangle> regions)
    {
        static Rectangle BoundsAt(Point point,int size)=>new(point.X-size/2-3,point.Y-size/2-3,size+6,size+6);
        int count=0;
        if(options.Highlight&&options.Opacity>0&&frame.CursorVisible)regions[count++]=BoundsAt(frame.Position,options.HighlightSize);
        foreach(var click in frame.Clicks)
        {
            var style=options.Click(click.Button);
            if(TryClick(style,click.Timestamp,frame.Timestamp,out _,out _,out _))
                regions[count++]=BoundsAt(click.Position,style.Size+style.Thickness);
        }
        return count;
    }
}
