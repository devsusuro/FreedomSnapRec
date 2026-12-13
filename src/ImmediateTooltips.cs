namespace FreedomSnapRec;
internal static class ImmediateTooltips
{
    internal static void Attach(ToolTip tips,Control control)
    {
        control.MouseEnter+=(_,_)=>{if(control.Enabled&&!control.IsDisposed){string? text=tips.GetToolTip(control);if(!string.IsNullOrEmpty(text))tips.Show(text,control,2,control.Height+4,12000);}};
        control.MouseLeave+=(_,_)=>tips.Hide(control);control.MouseDown+=(_,_)=>tips.Hide(control);
    }
}
