using System.Runtime.InteropServices;
namespace FreedomSnapRec;
internal sealed partial class FrozenSelectionForm
{
    long lastZOrderCheck,lastRaiseAttempt;IntPtr lastOccluder;int occluderRaiseAttempts;
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out NativeWindowRect rectangle);
    [StructLayout(LayoutKind.Sequential)]struct NativeWindowRect{public int Left,Top,Right,Bottom;internal Rectangle Bounds=>Rectangle.FromLTRB(Left,Top,Right,Bottom);}
    void MaintainSelectionZOrder()
    {
        if(!PassiveInput||!Visible||finishing||!IsHandleCreated)return;
        long now=Environment.TickCount64;if(now-lastZOrderCheck<100)return;lastZOrderCheck=now;
        IntPtr blocker=IntPtr.Zero;
        // Inspect only native ordering. No activation, foreign-window messages or title collection.
        IntPtr above=GetWindow(Handle,3);
        for(int inspected=0;above!=IntPtr.Zero&&inspected<128;above=GetWindow(above,3),inspected++)
        {
            if(IsWindowVisible(above)&&GetWindowRect(above,out var rect)&&rect.Bounds.IntersectsWith(Bounds)){blocker=above;break;}
        }
        if(blocker==IntPtr.Zero){lastOccluder=IntPtr.Zero;occluderRaiseAttempts=0;return;}
        if(blocker!=lastOccluder){lastOccluder=blocker;occluderRaiseAttempts=0;}
        // Do not busy-loop against protected system UI whose display layer we cannot change.
        if(occluderRaiseAttempts>=3&&now-lastRaiseAttempt<2000)return;
        occluderRaiseAttempts++;lastRaiseAttempt=now;
        _=SetWindowPos(Handle,(IntPtr)(-1),0,0,0,0,0x213); // NOSIZE|NOMOVE|NOACTIVATE|NOOWNERZORDER
    }
}
