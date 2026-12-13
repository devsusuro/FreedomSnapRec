namespace FreedomSnapRec;
// Pure geometry so theme preview positioning can be checked without opening windows.
internal static class ThemePreviewPlacement
{
    internal static Point Locate(Rectangle settings,Rectangle main,Rectangle work)
    {
        if(!settings.IntersectsWith(main)||settings.Left-main.Left>=200||main.Right-settings.Right>=200)return settings.Location;
        int maxX=work.Right-Math.Min(settings.Width,work.Width);
        // Align to a 200px EXPOSED band, not a 200px displacement. Window widths differ.
        int left=main.Right-200-settings.Width,right=main.Left+200;
        if(left>=work.Left&&left<=maxX)return new Point(left,settings.Top);
        if(right>=work.Left&&right<=maxX)return new Point(right,settings.Top);
        // On a narrow monitor, keep the best achievable exposure instead of oscillating.
        int a=Math.Clamp(left,work.Left,maxX),b=Math.Clamp(right,work.Left,maxX);
        int current=Exposure(settings,main),exposedA=Exposure(new Rectangle(new Point(a,settings.Top),settings.Size),main),exposedB=Exposure(new Rectangle(new Point(b,settings.Top),settings.Size),main);
        if(exposedA>current&&exposedA>=exposedB)return new Point(a,settings.Top);
        return exposedB>current?new Point(b,settings.Top):settings.Location;
    }
    static int Exposure(Rectangle settings,Rectangle main)
    {
        return Math.Clamp(Math.Max(settings.Left-main.Left,main.Right-settings.Right),0,main.Width);
    }
}
internal sealed partial class EncoderSettingsForm
{
    void RevealMainForThemePreview()
    {
        if(!Visible||WindowState!=FormWindowState.Normal||Tabs.SelectedTab!=AppearancePage||ThemeChoice.SelectedItem is not AppTheme||Owner is not MainForm main||!main.Visible||main.WindowState==FormWindowState.Minimized)return;
        Point next=ThemePreviewPlacement.Locate(Bounds,main.Bounds,Screen.FromRectangle(Bounds).WorkingArea);
        if(next==Location)return;
        Location=next;
    }
}
