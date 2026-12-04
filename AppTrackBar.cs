global using TrackBar = FreedomSnapRec.AppTrackBar;
namespace FreedomSnapRec;

// Apply one consistent arrow convention to main-window, settings and popup sliders.
internal sealed class AppTrackBar:System.Windows.Forms.TrackBar
{
    internal bool ApplyVerticalArrow(Keys key)
    {
        if(key is not (Keys.Up or Keys.Down))return false;
        Value=(int)Math.Clamp((long)Value+(key==Keys.Up?SmallChange:-SmallChange),Minimum,Maximum);
        return true;
    }
    protected override void WndProc(ref Message message)
    {
        if(message.Msg==0x100&&ApplyVerticalArrow((Keys)message.WParam.ToInt32()))return;
        if(message.Msg==0x101&&(Keys)message.WParam.ToInt32() is Keys.Up or Keys.Down)return;
        base.WndProc(ref message);
    }
}
