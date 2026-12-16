using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

internal readonly record struct RegionInputPacket(Keys Key,bool Down,MouseButtons Button,Point Position,long Time,long SampleStamp=0);

// Capture keys/buttons belong to the selector, including their eventual release after it closes.
internal sealed class RegionInputRouter
{
    readonly object gate=new();readonly Dictionary<uint,Keys> keys=[];readonly HashSet<MouseButtons> buttons=[];
    readonly (uint Mod,uint Key)[] bindings;readonly Func<RegionInputPacket,bool> send;bool capturing=true,drained;
    internal Action? Drained;
    internal RegionInputRouter(Settings settings,Func<RegionInputPacket,bool> send)
    {
        this.send=send;var parsed=new List<(uint Mod,uint Key)>();foreach(var text in new[]{settings.CaptureLockXKey,settings.CaptureLockYKey,settings.CaptureCopyKey}){try{if(!string.IsNullOrWhiteSpace(text))parsed.Add(Native.ParseKey(text));}catch(ArgumentException){}}bindings=parsed.ToArray();
    }
    internal bool Key(uint key,bool down,uint mods,long time)
    {
        lock(gate)
        {
            if(keys.TryGetValue(key,out var pressed))
            {
                if(!down)
                {
                    keys.Remove(key);
                    if(capturing&&pressed!=Keys.None)send(new(pressed,false,MouseButtons.None,default,time));
                    CheckDrained();
                }
                return true;
            }
            if(!capturing||!down)return false;
            bool special=key is 27 or 13 or 32 or 37 or 38 or 39 or 40;
            if(!special&&!bindings.Any(b=>b.Key==key&&(b.Mod&15)==mods))
            {
                if(key!=(uint)Keys.PrintScreen)return false;
                // Consume an unassigned chord through release without sending a bare PrintScreen.
                keys.Add(key,Keys.None);
                return true;
            }
            Keys data=(Keys)key;if((mods&1)!=0)data|=Keys.Alt;if((mods&2)!=0)data|=Keys.Control;if((mods&4)!=0)data|=Keys.Shift;
            // Key actions and mouse clicks must use the same event-time coordinate system.
            var stamp=System.Diagnostics.Stopwatch.GetTimestamp();
            var position=key==(uint)Keys.Escape?default:Cursor.Position;
            if(!send(new(data,true,MouseButtons.None,position,time,stamp)))return false;
            keys.Add(key,data);return true;
        }
    }
    internal bool Mouse(MouseButtons button,bool down,Point point,long time)
    {
        if(button is not (MouseButtons.Left or MouseButtons.Right))return false;
        lock(gate)
        {
            if(buttons.Contains(button))
            {
                if(!down){buttons.Remove(button);if(capturing)send(new(Keys.None,false,button,point,time));CheckDrained();}
                return true;
            }
            if(!capturing||!down)return false;
            if(!send(new(Keys.None,true,button,point,time,System.Diagnostics.Stopwatch.GetTimestamp())))return false;
            buttons.Add(button);return true;
        }
    }
    internal void End(){lock(gate){capturing=false;CheckDrained();}}
    void CheckDrained(){if(!drained&&!capturing&&keys.Count==0&&buttons.Count==0){drained=true;Drained?.Invoke();}}
}

internal sealed class RegionCaptureInput
{
    internal const int MessageId=0x8057;
    [StructLayout(LayoutKind.Sequential)]struct Keyboard{public uint Key,Scan,Flags,Time;public UIntPtr Extra;}
    [StructLayout(LayoutKind.Sequential)]struct MouseData{public Point Point;public uint Data,Flags,Time;public UIntPtr Extra;}
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int kind,Hook callback,IntPtr module,uint thread);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern bool PostThreadMessage(uint thread,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string? name);
    readonly Hook keyboardCallback,mouseCallback;readonly RegionInputRouter router;
    internal readonly ConcurrentQueue<RegionInputPacket> Packets=new();
    readonly IntPtr window;uint threadId;
    internal RegionCaptureInput(IntPtr window,Settings settings)
    {
        this.window=window;keyboardCallback=OnKeyboard;mouseCallback=OnMouse;router=new(settings,Send);
        var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker=new Thread(()=>
        {
            IntPtr keyboard=IntPtr.Zero,mouse=IntPtr.Zero;
            try
            {
                using var context=new ApplicationContext();using var sink=new Control();_=sink.Handle;threadId=GetCurrentThreadId();
                router.Drained=()=>PostThreadMessage(threadId,0x12,IntPtr.Zero,IntPtr.Zero);
                keyboard=SetWindowsHookEx(13,keyboardCallback,GetModuleHandle(null),0);if(keyboard==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
                mouse=SetWindowsHookEx(14,mouseCallback,GetModuleHandle(null),0);if(mouse==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
                ready.TrySetResult();Application.Run(context);
            }
            catch(Exception error){ready.TrySetException(error);}
            finally{if(mouse!=IntPtr.Zero)UnhookWindowsHookEx(mouse);if(keyboard!=IntPtr.Zero)UnhookWindowsHookEx(keyboard);GC.KeepAlive(keyboardCallback);GC.KeepAlive(mouseCallback);}
        }){Name="Region capture input",IsBackground=true};worker.SetApartmentState(ApartmentState.STA);worker.Start();ready.Task.GetAwaiter().GetResult();
    }
    bool Send(RegionInputPacket packet){Packets.Enqueue(packet);return PostMessage(window,MessageId,IntPtr.Zero,IntPtr.Zero);}
    internal void End()=>router.End();
    static uint Modifiers()=>((GetAsyncKeyState(0x11)&0x8000)!=0?2u:0)|((GetAsyncKeyState(0x12)&0x8000)!=0?1u:0)|((GetAsyncKeyState(0x10)&0x8000)!=0?4u:0)|((GetAsyncKeyState(0x5B)&0x8000)!=0||(GetAsyncKeyState(0x5C)&0x8000)!=0?8u:0);
    IntPtr OnKeyboard(int code,IntPtr message,IntPtr pointer)
    {
        if(code>=0&&message.ToInt32() is 0x100 or 0x104 or 0x101 or 0x105)
        {
            var data=Marshal.PtrToStructure<Keyboard>(pointer);if(router.Key(data.Key,message.ToInt32() is 0x100 or 0x104,Modifiers(),Environment.TickCount64))return (IntPtr)1;
        }
        return CallNextHookEx(IntPtr.Zero,code,message,pointer);
    }
    IntPtr OnMouse(int code,IntPtr message,IntPtr pointer)
    {
        int msg=message.ToInt32();if(code>=0&&msg is 0x201 or 0x202 or 0x204 or 0x205)
        {
            var data=Marshal.PtrToStructure<MouseData>(pointer);if(router.Mouse(msg is 0x201 or 0x202?MouseButtons.Left:MouseButtons.Right,msg is 0x201 or 0x204,data.Point,Environment.TickCount64))return (IntPtr)1;
        }
        return CallNextHookEx(IntPtr.Zero,code,message,pointer);
    }
}
