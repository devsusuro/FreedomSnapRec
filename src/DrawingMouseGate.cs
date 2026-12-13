using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// A thin drawing-only input barrier. Window z-order or a translucent window's
// hit testing must never deliver a drawing click to the application underneath.
internal sealed class DrawingMouseGate:IDisposable
{
    internal readonly record struct Packet(int Message,Point Position,int Clicks,int Epoch)
    {
        internal bool PreservePath{get;init;}
        internal Point[]? Intermediate{get;init;}
    }
    internal sealed record Configuration(bool Enabled,Rectangle Area,Rectangle[] Exclusions,IntPtr[] DrawingWindows,int Epoch)
    {
        internal bool PreservePath{get;init;}
    }
    [StructLayout(LayoutKind.Sequential)]struct Data{public Point Position;public uint MouseData,Flags,Time;public UIntPtr Extra;}
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int kind,Hook callback,IntPtr module,uint thread);
    [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool PostThreadMessage(uint thread,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint process);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
    [DllImport("user32.dll")]static extern uint GetDoubleClickTime();
    readonly Action<Packet> dispatch;readonly Hook callback;readonly Thread thread;readonly object gate=new();
    Configuration config=new(false,Rectangle.Empty,[],[],0);IntPtr hook;uint threadId;bool disposed;int held;readonly int[] epochs=new int[3];Point lastDown;long lastTime;int clicks;
    internal DrawingMouseGate(Action<Packet> dispatch)
    {
        this.dispatch=dispatch;callback=OnMouse;var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        thread=new Thread(()=>{try{threadId=GetCurrentThreadId();using var context=new ApplicationContext();using var sink=new Control();_=sink.Handle;hook=SetWindowsHookEx(14,callback,GetModuleHandle(null),0);if(hook==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());ready.TrySetResult();Application.Run(context);}catch(Exception e){ready.TrySetException(e);}finally{if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);}}){Name="Drawing input barrier",IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.Task.GetAwaiter().GetResult();
    }
    internal void Configure(Configuration value)=>Volatile.Write(ref config,value);
    bool NativeUiAt(Point point,Configuration snapshot)
    {
        var h=GetAncestor(WindowFromPoint(point),2);if(h==IntPtr.Zero||snapshot.DrawingWindows.Contains(h)||!IsWindowEnabled(h)||(GetWindowLongPtr(h,-20).ToInt64()&0x20)!=0)return false;
        GetWindowThreadProcessId(h,out uint pid);return pid==Environment.ProcessId;
    }
    IntPtr OnMouse(int code,IntPtr message,IntPtr pointer)
    {
        if(code>=0)
        {
            var data=Marshal.PtrToStructure<Data>(pointer);if((data.Flags&1)==0)
            {var snapshot=Volatile.Read(ref config);if((snapshot.Enabled||Volatile.Read(ref held)!=0)&&Process(message.ToInt32(),data.Position,NativeUiAt(data.Position,snapshot)))return (IntPtr)1;}
        }
        return CallNextHookEx(hook,code,message,pointer);
    }
    internal bool Process(int message,Point position,bool uiAtPoint=false)
    {
        lock(gate)
        {
            var snapshot=Volatile.Read(ref config);int button=message switch{0x201 or 0x202=>0,0x204 or 0x205=>1,0x207 or 0x208=>2,_=>-1};bool down=message is 0x201 or 0x204 or 0x207,up=message is 0x202 or 0x205 or 0x208;
            if(up&&button>=0&&(held&(1<<button))!=0){held&=~(1<<button);if(snapshot.Enabled&&epochs[button]==snapshot.Epoch)dispatch(new(message,position,1,snapshot.Epoch));return true;}
            // Consume button edges only. Swallowing WM_MOUSEMOVE freezes the OS cursor,
            // including the very first move crossing into the drawing area.
            if(message==0x200&&(held&1)!=0)
            {
                if(snapshot.Enabled&&epochs[0]==snapshot.Epoch)
                    dispatch(new(message,position,0,snapshot.Epoch){PreservePath=snapshot.PreservePath});
                return false;
            }
            if(!snapshot.Enabled||!snapshot.Area.Contains(position)||snapshot.Exclusions.Any(r=>r.Contains(position))||uiAtPoint)return false;
            if(down){held|=1<<button;epochs[button]=snapshot.Epoch;long now=Stopwatch.GetTimestamp();clicks=button==0&&Stopwatch.GetElapsedTime(lastTime,now).TotalMilliseconds<=GetDoubleClickTime()&&Math.Abs(position.X-lastDown.X)<=4&&Math.Abs(position.Y-lastDown.Y)<=4?clicks%2+1:1;lastTime=now;lastDown=position;dispatch(new(message,position,clicks,snapshot.Epoch));MouseEffectInput.Add(new(position,button,now));return true;}
            if(message==0x200){dispatch(new(message,position,0,snapshot.Epoch));return false;}
            return false;
        }
    }
    public void Dispose(){if(disposed)return;disposed=true;var old=Volatile.Read(ref config);Configure(old with{Enabled=false});PostThreadMessage(threadId,0x12,IntPtr.Zero,IntPtr.Zero);if(Thread.CurrentThread!=thread)thread.Join(2000);GC.KeepAlive(callback);}
}
