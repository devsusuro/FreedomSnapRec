using System.Globalization;
namespace FreedomSnapRec;
public sealed record AreaBorderColors(Color Idle,Color Recording,Color Saving,Color Screenshot)
{
    internal static readonly AreaBorderColors Default=new(Color.DeepSkyBlue,Color.Red,Color.FromArgb(255,128,64),Color.Yellow);
    internal static string Hex(Color color)=>$"#{color.R:X2}{color.G:X2}{color.B:X2}";
    internal static AreaBorderColors Load(Func<string,string,string> get)
    {
        Color Read(string key,Color fallback)
        {
            string text=get(key,"");return text.Length==7&&text[0]=='#'&&int.TryParse(text[1..],NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out int rgb)?Color.FromArgb((rgb>>16)&255,(rgb>>8)&255,rgb&255):fallback;
        }
        return new(Read("AreaIdleBorderColor",Default.Idle),Read("AreaRecordingBorderColor",Default.Recording),Read("AreaSavingBorderColor",Default.Saving),Read("AreaScreenshotBorderColor",Default.Screenshot));
    }
    internal void Save(Action<string,object> put)
    {
        put("AreaIdleBorderColor",Hex(Idle));put("AreaRecordingBorderColor",Hex(Recording));put("AreaSavingBorderColor",Hex(Saving));put("AreaScreenshotBorderColor",Hex(Screenshot));
    }
}
