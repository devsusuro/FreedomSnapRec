using System.ComponentModel;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// Observe only configured key combinations. No text/key history is retained;
// Matched shortcut presses, repeats and releases are consumed.
internal sealed class GlobalKeyObserver:IDisposable
{
    internal readonly record struct Binding(uint Mod,uint Key,int Id);
    [StructLayout(LayoutKind.Sequential)]struct Data{public uint Key,Scan,Flags,Time;public UIntPtr Extra;}
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int kind,Hook callback,IntPtr module,uint thread);
    [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool PostThreadMessage(uint thread,uint message,IntPtr w,IntPtr l);
    readonly Hook callback;readonly Thread? thread;readonly Action<int,int> dispatch;readonly Action<uint> maskMenu;readonly HashSet<uint> held=[];readonly object gate=new();bool escapeHeld;
    sealed record Configuration(Binding[] Bindings,int Epoch,bool Pass);
    Configuration configuration=new([],0,false);IntPtr hook;uint threadId;bool disposed;int escape;
    Binding[] drawingBindings=[];readonly HashSet<uint> drawingHeld=[];
    readonly HashSet<uint> shortcutHeld=[];
    internal void ConfigureDrawingClear(Binding? binding)=>Volatile.Write(ref drawingBindings,binding is {} b?[b]:[]);
    internal bool EscapeEnabled{get=>Volatile.Read(ref escape)!=0;set=>Volatile.Write(ref escape,value?1:0);}
    // Manually delivered test input must not share pressed keys with the desktop.
    internal static GlobalKeyObserver ForSimulation(Action<int,int> dispatch,Action<uint>? maskMenu=null)
        =>new(dispatch,maskMenu??(_=>{}),observeDesktop:false);
    internal GlobalKeyObserver(Action<int,int> dispatch,Action<uint>? maskMenu=null)
        :this(dispatch,maskMenu,observeDesktop:true){}
    GlobalKeyObserver(Action<int,int> dispatch,Action<uint>? maskMenu,bool observeDesktop)
    {
        this.dispatch=dispatch;this.maskMenu=maskMenu??(mods=>ShortcutMenuMask.SuppressAlt(mods));callback=OnKey;
        if(!observeDesktop)return;
        var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        thread=new Thread(()=>
        {
            try{threadId=GetCurrentThreadId();using var context=new ApplicationContext();using var sink=new Control();_=sink.Handle;hook=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);if(hook==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());ready.TrySetResult();Application.Run(context);}
            catch(Exception error){ready.TrySetException(error);}
            finally{if(hook!=IntPtr.Zero)UnhookWindowsHookEx(hook);}
        }){Name="Configured shortcuts",IsBackground=true};thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.Task.GetAwaiter().GetResult();
    }
    internal void Configure(IEnumerable<Binding> bindings,int epoch,bool pass=false)=>Volatile.Write(ref configuration,new(bindings.ToArray(),epoch,pass));
    internal bool HandlesPassingShortcut(int id,uint key,uint modifiers)
    {
        var config=Volatile.Read(ref configuration);
        if(!config.Pass)return false;
        foreach(var binding in config.Bindings)
            if(binding.Key==key&&(binding.Mod&15)==modifiers)return binding.Id==id;
        return false;
    }
    IntPtr OnKey(int code,IntPtr message,IntPtr pointer)
    {
        if(code>=0)
        {
            var data=Marshal.PtrToStructure<Data>(pointer);int msg=message.ToInt32();
            if((data.Flags&0x10)==0&&msg is 0x100 or 0x104 or 0x101 or 0x105)
            {
                bool down=msg is 0x100 or 0x104;uint mods=0;
                if((GetAsyncKeyState(0x11)&0x8000)!=0)mods|=2;if((GetAsyncKeyState(0x12)&0x8000)!=0)mods|=1;if((GetAsyncKeyState(0x10)&0x8000)!=0)mods|=4;if((GetAsyncKeyState(0x5B)&0x8000)!=0||(GetAsyncKeyState(0x5C)&0x8000)!=0)mods|=8;
                if(Process(data.Key,down,mods))return (IntPtr)1;
            }
        }
        return CallNextHookEx(hook,code,message,pointer);
    }
    // Also used by deterministic tests; only called on one thread per instance.
    internal bool Process(uint key,bool down,uint mods)
    {
        lock(gate)
        {
            var config=Volatile.Read(ref configuration);
            if(!down){held.Remove(key);if(shortcutHeld.Remove(key))return true;if(drawingHeld.Remove(key))return true;if(key==27&&escapeHeld){escapeHeld=false;return true;}return false;}
            if(!held.Add(key))return shortcutHeld.Contains(key)||drawingHeld.Contains(key)||key==27&&escapeHeld;
            foreach(var b in Volatile.Read(ref drawingBindings))if(b.Key==key&&(b.Mod&15)==mods){drawingHeld.Add(key);if(ShortcutMenuMask.NeedsAltMask(mods))maskMenu(mods);dispatch(-2,config.Epoch);return true;}
            if(key==27&&mods==0&&EscapeEnabled){escapeHeld=true;dispatch(-1,config.Epoch);return true;}
            foreach(var b in config.Bindings)if(b.Key==key&&(b.Mod&15)==mods){if(!config.Pass){shortcutHeld.Add(key);if(ShortcutMenuMask.NeedsAltMask(mods))maskMenu(mods);}dispatch(b.Id,config.Epoch);return !config.Pass;}
            return false;
        }
    }

    public void Dispose(){if(disposed)return;disposed=true;Configure([],0);EscapeEnabled=false;
        if(thread is null)return;
        PostThreadMessage(threadId,0x12,IntPtr.Zero,IntPtr.Zero);if(Thread.CurrentThread!=thread)thread.Join(2000);GC.KeepAlive(callback);}
}
