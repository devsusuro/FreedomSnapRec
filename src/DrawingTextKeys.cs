namespace FreedomSnapRec;
internal static class DrawingTextKeys
{
    internal static bool Toggle(DrawingStyle style,Keys key,out DrawingStyle next)
    {
        var flag=key switch{Keys.Control|Keys.B=>FontStyle.Bold,Keys.Control|Keys.I=>FontStyle.Italic,Keys.Control|Keys.U=>FontStyle.Underline,Keys.Control|Keys.T=>FontStyle.Strikeout,_=>FontStyle.Regular};
        next=flag==FontStyle.Regular?style:style with{FontStyle=style.FontStyle^flag};return flag!=FontStyle.Regular;
    }
}
