using System.Globalization;
namespace FreedomSnapRec;
public sealed partial class Settings
{
    public int MainScrollPixels=63;
    public int FpsSmallStep=2,FpsLargeStep=5,KeyframeSmallFramesStep=10,KeyframeLargeFramesStep=30;
    public decimal KeyframeSmallSecondsStep=.5m,KeyframeLargeSecondsStep=1m;
    public string DrawingClearKey="Ctrl+Delete";
    internal static readonly string[] AdjustmentFields=[nameof(MainScrollPixels),nameof(FpsSmallStep),nameof(FpsLargeStep),nameof(KeyframeSmallSecondsStep),nameof(KeyframeSmallFramesStep),nameof(KeyframeLargeSecondsStep),nameof(KeyframeLargeFramesStep)];
    void LoadAdjustments(Dictionary<string,string> values)
    {
        foreach(string name in AdjustmentFields)
        {
            var field=typeof(Settings).GetField(name)!;decimal fallback=Convert.ToDecimal(field.GetValue(this),CultureInfo.InvariantCulture);bool fps=name.StartsWith("Fps");bool seconds=name.Contains("Seconds");
            decimal min=seconds?.001m:1,max=name==nameof(MainScrollPixels)?1000:fps?240:100000;
            decimal value=decimal.TryParse(values.GetValueOrDefault(name),NumberStyles.Number,CultureInfo.InvariantCulture,out var n)&&n>=min&&n<=max&&(seconds||n==decimal.Truncate(n))?n:fallback;
            field.SetValue(this,field.FieldType==typeof(int)?(object)(int)value:Math.Round(value,3));
        }
        DrawingClearKey=values.GetValueOrDefault(nameof(DrawingClearKey),"Ctrl+Delete");
        try{if(DrawingClearKey.Length>0)_=Native.ParseKey(DrawingClearKey);}catch(ArgumentException){DrawingClearKey="Ctrl+Delete";}
    }
    void SaveAdjustments(Action<string,object> put)
    {
        foreach(string name in AdjustmentFields)put(name,Convert.ToString(typeof(Settings).GetField(name)!.GetValue(this),CultureInfo.InvariantCulture)!);
        put(nameof(DrawingClearKey),DrawingClearKey);
    }
}
