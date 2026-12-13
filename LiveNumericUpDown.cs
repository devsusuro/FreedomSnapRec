using System.Globalization;
namespace FreedomSnapRec;
// Settings editors commit valid numbers immediately while retaining the text and
// caret needed to finish typing a decimal number. Invalid drafts keep the last value.
internal sealed class LiveNumericUpDown:NumericUpDown
{
    bool updating;
    [System.ComponentModel.DefaultValue(false)]
    internal bool ClampBelowMinimum { get; init; }
    bool TryDraft(out decimal value)=>TryNumber(out value)&&value>=Minimum&&value<=Maximum;
    bool TryNumber(out decimal value)=>decimal.TryParse(Text,NumberStyles.Number,CultureInfo.CurrentCulture,out value)&&decimal.Round(value,Math.Min(28,DecimalPlaces))==value;
    internal void CommitEdit()=>ValidateEditText();
    protected override void OnTextChanged(EventArgs e)
    {
        if(!updating&&UserEdit){if(TryDraft(out decimal value))Apply(value,true);else UserEdit=false;}
        base.OnTextChanged(e);
    }
    void Apply(decimal value,bool preserveDraft)
    {
        var editor=Controls.OfType<TextBox>().FirstOrDefault();string text=Text;int start=editor?.SelectionStart??0,length=editor?.SelectionLength??0;
        updating=true;
        try
        {
            UserEdit=false;Value=value;
            if(preserveDraft){Text=text;UserEdit=true;if(editor is not null){editor.SelectionStart=Math.Min(start,editor.TextLength);editor.SelectionLength=Math.Min(length,editor.TextLength-editor.SelectionStart);}}
            else{UserEdit=false;UpdateEditText();}
        }
        finally{updating=false;}
    }
    protected override void ValidateEditText()
    {
        if(updating)return;
        if(TryDraft(out decimal value))Apply(value,false);
        else if(ClampBelowMinimum&&TryNumber(out value)&&value<Minimum)Apply(Minimum,false);
        else{updating=true;try{UserEdit=false;UpdateEditText();}finally{updating=false;}}
    }
    protected override void OnLostFocus(EventArgs e){ValidateEditText();base.OnLostFocus(e);}
}
