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
        return message.Msg==0x100&&(Keys)(int)message.WParam==Keys.Tab&&Control.ModifierKeys==Keys.None&&
            field is not null&&field.FindForm() is not MainForm&&FocusEditor(TabTarget(field,false));
    }
    internal static bool MoveForwardInMain(IntPtr handle)
    {
        var field=Editor(handle);
        return field is not null&&field.FindForm() is MainForm&&FocusEditor(TabTarget(field,false));
    }
    static bool FocusEditor(Control? next)
    {
        if(next is not {IsDisposed:false,CanSelect:true})return false;
        next.Select();
        if(next is NumericUpDown number)number.Select(0,number.Text.Length);
        else if(next is TextBoxBase text)text.SelectAll();
        return true;
    }
    internal static bool MoveBack(IntPtr handle)
    {
        var field=Editor(handle);
        if(field is null or HotkeyBox {IsCapturing:true} or ComboBox {DroppedDown:true})return false;
        if(field.FindForm() is not {Visible:true,Enabled:true} form)return false;
        if(FocusEditor(TabTarget(field,true)))return true;
        return form.SelectNextControl(field,false,true,true,true);
    }
}
