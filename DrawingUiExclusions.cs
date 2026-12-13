using System.Runtime.InteropServices;
using System.Text;
namespace FreedomSnapRec;
internal sealed class DrawingUiExclusions:IDisposable
{
    delegate bool EnumWindow(IntPtr h,IntPtr data);
    [StructLayout(LayoutKind.Sequential)]struct Rect{public int Left,Top,Right,Bottom;}
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,EnumWindow callback,IntPtr data);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect rect);
    [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtr(IntPtr h,int index);
    readonly HashSet<IntPtr> raised=[];
    [DllImport("user32.dll")]static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder name,int capacity);
    readonly StringBuilder windowClass=new(64);
    readonly List<IntPtr> interactive=[];
    bool comboListVisible;
    internal Rectangle[] Read(Form main,Form input,Form toolbar)
    {
        var ignored=Application.OpenForms.OfType<AreaForm>().Select(f=>f.Handle).Append(main.Handle).Append(input.Handle).ToHashSet();
        var rectangles=new List<Rectangle>();
        interactive.Clear();
        comboListVisible=false;
        EnumThreadWindows(GetCurrentThreadId(),(h,_)=>
        {
            if(ignored.Contains(h)||!IsWindowVisible(h)||IsIconic(h)||!GetWindowRect(h,out var r))return true;
            var bounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            if(Control.FromHandle(h) is null&&GetClassName(h,windowClass,windowClass.Capacity)>0&&windowClass.ToString()=="ComboLBox")
            {
                comboListVisible=true;
                rectangles.Add(bounds);
                return true;
            }
            if(IsWindowEnabled(h)&&(GetWindowLongPtr(h,-20).ToInt64()&0x20)==0)
            {
                rectangles.Add(bounds);
                interactive.Add(h);
            }
            return true;
        },IntPtr.Zero);
        if(toolbar.Visible&&!rectangles.Contains(toolbar.Bounds))rectangles.Add(toolbar.Bounds);
        return rectangles.ToArray();
    }
    readonly DrawingWindowOrder order=new();readonly Dictionary<IntPtr,long> seen=new();long serial;
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    internal long OrderBatches=>order.Batches;
    internal void Arrange(Form toolbar,Form input,IEnumerable<IntPtr> ink,IntPtr hint,IntPtr area,
        IEnumerable<IntPtr> fps,IEnumerable<IntPtr> belowDrawing)
    {
        // The native combo owns its popup and closes it if its owner or the popup
        // is repositioned while the list has mouse capture.
        if(comboListVisible)return;
        foreach(var h in raised.Where(h=>!interactive.Contains(h)).ToArray()){if(IsWindow(h))SetWindowPos(h,new(-2),0,0,0,0,0x213);raised.Remove(h);}
        foreach(var h in seen.Keys.Where(h=>!interactive.Contains(h)).ToArray())seen.Remove(h);
        foreach(var h in interactive){if(!seen.ContainsKey(h))seen[h]=++serial;if(h!=toolbar.Handle&&(GetWindowLongPtr(h,-20).ToInt64()&8)==0)raised.Add(h);}
        var active=GetForegroundWindow();
        var dialogs=interactive.Where(h=>h!=toolbar.Handle).OrderByDescending(h=>h==active).ThenByDescending(h=>seen[h]);
        var menus=new List<IntPtr>();
        var prompts=new List<IntPtr>();
        foreach(var h in dialogs)
        {
            if(Control.FromHandle(h) is EncoderSettingsForm or ToolStripDropDown)menus.Add(h);
            else prompts.Add(h);
        }
        order.Apply(new[]{hint}.Concat(prompts).Append(toolbar.Visible?toolbar.Handle:IntPtr.Zero)
            .Concat(fps).Concat(ink).Append(area).Concat(menus).Append(input.Visible?input.Handle:IntPtr.Zero)
            .Concat(belowDrawing));
    }
    public void Dispose(){foreach(var h in raised)if(IsWindow(h))SetWindowPos(h,new(-2),0,0,0,0,0x213);raised.Clear();interactive.Clear();seen.Clear();}
}
