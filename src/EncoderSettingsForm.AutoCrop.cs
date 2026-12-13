namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly LiveNumericUpDown AutoCropTolerance=new(){Minimum=0,Maximum=100,Width=65};
    internal readonly LiveNumericUpDown AutoCropMinimumPercent=new(){Minimum=10,Maximum=100,Width=65};
    internal readonly TrackBar AutoCropToleranceSlider=new(){Minimum=0,Maximum=100,AutoSize=false,Width=130,Height=30,TickStyle=TickStyle.None};
    internal readonly TrackBar AutoCropMinimumSlider=new(){Minimum=10,Maximum=100,AutoSize=false,Width=130,Height=30,TickStyle=TickStyle.None};
    void InitializeAutoCropSettings(FlowLayoutPanel panel)
    {
        panel.Controls.Add(new Label{Name="autoCropHeading",Text=L.T("crop.heading"),AutoSize=true,MaximumSize=new Size(565,0),Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,16,3,5)});
        void Add(string key,LiveNumericUpDown number,TrackBar slider,int value,int defaultValue,string topic)
        {
            var row=new FlowLayoutPanel{Name=topic,AutoSize=true,MaximumSize=new Size(565,0),WrapContents=true};
            row.Controls.Add(new Label{Text=L.T(key),Width=205,Height=32,TextAlign=ContentAlignment.MiddleLeft});
            number.Value=value;slider.Value=value;row.Controls.Add(slider);row.Controls.Add(number);
            number.ValueChanged+=(_,_)=>{if(slider.Value!=(int)number.Value)slider.Value=(int)number.Value;};slider.ValueChanged+=(_,_)=>{if(number.Value!=slider.Value)number.Value=slider.Value;};
            if(topic=="screenshot_crop_ratio")row.Controls.Add(new Label{Text="%",AutoSize=true,Margin=new Padding(0,6,2,0)});
            help.Add(row,topic,L.T(key),L.T("crop.summary"));panel.Controls.Add(row);
        }
        Add("crop.tolerance",AutoCropTolerance,AutoCropToleranceSlider,settings.AutoCropColorTolerance,12,"screenshot_crop_tolerance");
        Add("crop.minimum",AutoCropMinimumPercent,AutoCropMinimumSlider,Math.Clamp(settings.AutoCropMinimumPercent,10,100),50,"screenshot_crop_ratio");
    }
}
