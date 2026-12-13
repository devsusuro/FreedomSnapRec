using System.Runtime.InteropServices;
namespace FreedomSnapRec;
// One deterministic order for all drawing windows and interactive dialogs.
// No native operation is made while the current relative order is already right.
internal sealed class DrawingWindowOrder
{
    [DllImport("user32.dll")]static extern IntPtr GetTopWindow(IntPtr parent);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr h,uint direction);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
    [DllImport("user32.dll")]static extern IntPtr BeginDeferWindowPos(int count);
    [DllImport("user32.dll")]static extern IntPtr DeferWindowPos(IntPtr batch,IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")]static extern bool EndDeferWindowPos(IntPtr batch);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    internal long Batches{get;private set;}
    internal long WindowMoves{get;private set;}
    internal void Apply(IEnumerable<IntPtr> topToBottom)
    {
        var desired=topToBottom.Where(h=>h!=IntPtr.Zero&&IsWindowVisible(h)).Distinct().ToArray();if(desired.Length==0)return;
        var set=desired.ToHashSet();var actual=new List<IntPtr>();for(var h=GetTopWindow(IntPtr.Zero);h!=IntPtr.Zero&&actual.Count<desired.Length;h=GetWindow(h,2))if(set.Contains(h))actual.Add(h);
        if(actual.SequenceEqual(desired)&&desired.All(h=>(GetWindowLongPtr(h,-20).ToInt64()&8)!=0))return;
        const uint flags=0x0001|0x0002|0x0010|0x0200;var batch=BeginDeferWindowPos(desired.Length);bool deferred=batch!=IntPtr.Zero;
        foreach(var h in desired.Reverse()){if(deferred){batch=DeferWindowPos(batch,h,new(-1),0,0,0,0,flags);if(batch==IntPtr.Zero)deferred=false;}}
        if(!deferred||!EndDeferWindowPos(batch)){foreach(var h in desired.Reverse())SetWindowPos(h,new(-1),0,0,0,0,flags);}
        Batches++;WindowMoves+=desired.Length;
    }
}
