namespace FreedomSnapRec;
public sealed partial class MainForm
{
    void InitializeBackgroundFocusReset(Control parent)
    {
        if(parent is Panel or Label or Form)
            parent.MouseDown+=(_,e)=>{if(e.Button==MouseButtons.Left)ReleaseNumericFocus();};
        foreach(Control child in parent.Controls)InitializeBackgroundFocusReset(child);
    }
    internal void ReleaseNumericFocus()
    {
        if(qpSlider.Focused||qualitySlider.Focused||new[]{"Quality","Fps","KeyframeInterval"}.Any(key=>inputs.TryGetValue(key,out var input)&&input.ContainsFocus))
            ActiveControl=null;
    }
}
