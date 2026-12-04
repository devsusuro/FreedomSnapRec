using System.Runtime.CompilerServices;
namespace FreedomSnapRec;

// Shared by ordinary and live numeric controls, including dynamically opened dialogs.
internal sealed class NumericInputBehavior:IMessageFilter
{
    sealed class Neighbors { internal Control? Previous,Next; }
    static readonly ConditionalWeakTable<Control,Neighbors> order=new();
    internal static IEnumerable<Control> Descendants(Control root)
    {
        foreach(Control c in root.Controls){yield return c;foreach(var child in Descendants(c))yield return child;}
    }
    internal static void Chain(params Control[] fields)=>Chain(false,fields);
    internal static void Chain(bool wrap,params Control[] fields)
    {
        wrap&=fields.Length>1;
        for(int i=0;i<fields.Length;i++)
        {
            var item=order.GetOrCreateValue(fields[i]);
            item.Previous=i>0?fields[i-1]:wrap?fields[^1]:null;
            item.Next=i+1<fields.Length?fields[i+1]:wrap?fields[0]:null;
        }
    }
    internal static void ChainEditors(Control root)=>Chain(Descendants(root).Where(c=>c is NumericUpDown or QualityPicker || c is TextBox && c.Parent is not UpDownBase && c is not HotkeyBox).ToArray());
    internal static Control? TabTarget(Control field,bool backwards)=>order.TryGetValue(field,out var pair)?backwards?pair.Previous:pair.Next:null;
    static Control? Editor(IntPtr handle)
    {
        var c=Control.FromChildHandle(handle);
        for(var p=c;p is not null;p=p.Parent)if(p is NumericUpDown or QualityPicker)return p;
        return c;
    }
    public bool PreFilterMessage(ref Message message)
    {
        if(message.Msg is not (0x202 or 0x100))return false;
        var field=Editor(message.HWnd);
        if(message.Msg==0x202 && field is NumericUpDown or QualityPicker)
        {
            // Up/down buttons are separate windows. Only text-area clicks select all.
            var target=Control.FromChildHandle(message.HWnd);
            if(field is NumericUpDown && target is not TextBoxBase)return false;
            field.BeginInvoke(new Action(()=>{if(field.IsDisposed||!field.ContainsFocus)return;if(field is NumericUpDown n)n.Select(0,n.Text.Length);else if(field is QualityPicker q)q.SelectAll();}));
        }
        if(message.Msg==0x100 && (Keys)(int)message.WParam==Keys.Tab && (Control.ModifierKeys&~Keys.Shift)==Keys.None && field is not null)
        {
            var next=TabTarget(field,Control.ModifierKeys.HasFlag(Keys.Shift));
            if(next is {IsDisposed:false,Enabled:true,Visible:true}){next.Focus();if(next is NumericUpDown n)n.Select(0,n.Text.Length);else if(next is TextBoxBase b)b.SelectAll();return true;}
        }
        return false;
    }
}
