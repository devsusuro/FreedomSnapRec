namespace FreedomSnapRec;
public sealed partial class MainForm
{
    void RefreshMoovAvailability()
    {
        if(!inputs.TryGetValue("Mp4FastStart",out var checkbox))return;
        checkbox.Enabled=!TargetBusy&&settings.CaptureTarget!="Audio"&&S("Container")=="mp4";
    }
    void AlignMoovHelp()
    {
        var checkbox=inputs["Mp4FastStart"];
        var row=checkbox.Parent!;
        var button=row.Controls.OfType<Button>().Single(control=>control.Tag?.ToString()=="mp4_faststart");
        void Align()
        {
            int height=Math.Max(checkbox.Height,button.Height);
            var checkMargin=checkbox.Margin;var helpMargin=button.Margin;
            int checkTop=3+(height-checkbox.Height)/2;
            int helpTop=3+(height-button.Height)/2;
            if(checkMargin.Top!=checkTop)checkbox.Margin=new Padding(checkMargin.Left,checkTop,checkMargin.Right,3);
            if(helpMargin.Top!=helpTop)button.Margin=new Padding(helpMargin.Left,helpTop,helpMargin.Right,3);
        }
        checkbox.EnabledChanged+=(_,_)=>button.Enabled=checkbox.Enabled;
        checkbox.SizeChanged+=(_,_)=>Align();button.SizeChanged+=(_,_)=>Align();Align();
    }
}
