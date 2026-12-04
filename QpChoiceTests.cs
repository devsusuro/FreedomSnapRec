namespace FreedomSnapRec;
internal static class QpTestChoices
{
    internal static string Value(object item)=>(string)item.GetType().GetProperty("Value")!.GetValue(item)!;
    internal static string Selected(ComboBox box)=>Value(box.SelectedItem!);
    internal static void Select(ComboBox box,string value)=>box.SelectedItem=box.Items.Cast<object>().Single(item=>Value(item)==value);
}
