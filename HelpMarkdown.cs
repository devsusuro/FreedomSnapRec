using System.Text;
using System.Text.RegularExpressions;
namespace FreedomSnapRec;

// Small, local help renderer: headings, bold text, inline code and web links.
// No HTML is evaluated. Raw HTTP(S) URLs retain RichTextBox link handling.
internal static class HelpMarkdown
{
    static string Normalize(string value) => Regex.Replace(value.ReplaceLineEndings("\n"), @"\[([^\]\r\n]+)\]\((https?://[^\s)]+)\)", "$1 ($2)");
    internal static void Render(RichTextBox target,string markdown)
    {
        target.Clear();
        using var normal=new Font(target.Font,FontStyle.Regular);
        using var bold=new Font(target.Font,FontStyle.Bold);
        var lines=Normalize(markdown).Split('\n');
        for(int lineIndex=0;lineIndex<lines.Length;lineIndex++)
        {
            var line=lines[lineIndex];
            bool heading=Regex.IsMatch(line,@"^#{1,6}\s+");
            if(heading)line=Regex.Replace(line,@"^#{1,6}\s+","");
            foreach(Match match in Regex.Matches(line,@"\*\*(.+?)\*\*|`([^`]+)`|(?:(?!\*\*|`).)+|[\s\S]"))
            {
                target.SelectionFont=heading||match.Groups[1].Success?bold:normal;
                target.AppendText(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Success?match.Groups[2].Value:match.Value);
            }
            target.SelectionFont=normal;
            if(lineIndex<lines.Length-1)target.AppendText("\n");
        }
        target.Select(0,0);target.ScrollToCaret();
    }
    internal static string PlainText(string markdown)
    {
        var value=Normalize(markdown);
        value=Regex.Replace(value,@"(?m)^#{1,6}\s+","");
        value=Regex.Replace(value,@"\*\*(.+?)\*\*","$1");
        return Regex.Replace(value,@"`([^`]+)`","$1").ReplaceLineEndings("\r\n");
    }
}
