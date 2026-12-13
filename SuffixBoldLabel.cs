using System.Globalization;
namespace FreedomSnapRec;
internal sealed class SuffixBoldLabel:Label
{
    bool sizing;
    List<(string Text,bool Bold,Point Location)> LayoutText()
    {
        var result=new List<(string,bool,Point)>();int start=Text.LastIndexOf('('),x=0,y=0;using var bold=new Font(Font,FontStyle.Bold);var elements=StringInfo.GetTextElementEnumerator(Text);
        while(elements.MoveNext()){string c=(string)elements.Current;bool isBold=start>=0&&elements.ElementIndex>=start;var font=isBold?bold:Font;int width=TextRenderer.MeasureText(c,font,Size.Empty,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine).Width;if(x+width>Width&&x>0){x=0;y+=Font.Height;}result.Add((c,isBold,new(x,y)));x+=width;}
        return result;
    }
    protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);if(sizing||Width<1)return;sizing=true;try{var text=LayoutText();Height=Math.Max(32,(text.Count==0?0:text[^1].Location.Y)+Font.Height+2);}finally{sizing=false;}}
    protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);OnSizeChanged(EventArgs.Empty);}
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor??BackColor);using var bold=new Font(Font,FontStyle.Bold);var text=LayoutText();int offset=Math.Max(0,(Height-(text.Count==0?Font.Height:text[^1].Location.Y+Font.Height))/2);
        foreach(var c in text)TextRenderer.DrawText(e.Graphics,c.Text,c.Bold?bold:Font,new Point(c.Location.X,c.Location.Y+offset),Enabled?ForeColor:SystemColors.GrayText,TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
    }
}
