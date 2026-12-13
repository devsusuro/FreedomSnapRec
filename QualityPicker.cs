using System.Globalization;
using System.Runtime.InteropServices;
namespace FreedomSnapRec;

internal sealed class QualityPicker : AppComboBox
{
    const uint WmSetText=0x000C;
    [DllImport("user32.dll",EntryPoint="SendMessageW",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern IntPtr SendMessage(IntPtr window,uint message,IntPtr wParam,string text);

    readonly int minimum,arrowStep;
    internal QualityPicker(int value,int minimum=0,int arrowStep=0,bool finerHighValues=false)
    {
        this.minimum=minimum;this.arrowStep=arrowStep;
        DropDownStyle=ComboBoxStyle.DropDown;Width=76;MaxLength=3;
        if(minimum==1)Items.Add(1);
        Items.AddRange(Enumerable.Range(minimum==1?1:0,minimum==1?10:11).Select(i=>(object)(i*10)).ToArray());
        if(finerHighValues)for(int quality=55;quality<100;quality+=10)Items.Insert(Items.IndexOf(quality-5)+1,quality);
        Value=value;
        Leave+=(s,e)=>{if(TryValue(out var current))Value=current;};
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(arrowStep>0&&!DroppedDown&&e.Modifiers==Keys.None&&e.KeyCode is Keys.Up or Keys.Down&&TryValue(out int current))
        {
            Value=current+(e.KeyCode==Keys.Up?arrowStep:-arrowStep);
            e.SuppressKeyPress=true;
            return;
        }
        base.OnKeyDown(e);
    }
    internal bool TryValue(out int value)=>TryValue(Text,out value);
    internal bool TryValue(string text,out int value)=>int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value)&&value>=minimum&&value<=100;
    internal void SetSliderValue(int value)
    {
        value=Math.Clamp(value,minimum,100);
        string text=value.ToString(CultureInfo.InvariantCulture);
        if(Text==text)return;
        if(!IsHandleCreated||Items.Contains(value))
        {
            Text=text;
            return;
        }
        // Unlisted slider values can update the edit text without ComboBox.Text searching the preset list.
        if(SendMessage(Handle,WmSetText,IntPtr.Zero,text)!=IntPtr.Zero)OnTextChanged(EventArgs.Empty);
        else Text=text;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get=>TryValue(out var value)?value:throw new InvalidOperationException(L.T(minimum==1?"screenshot.qualityInvalid":"quality.invalid"));
        set=>Text=Math.Clamp(value,minimum,100).ToString(CultureInfo.InvariantCulture);
    }
}
