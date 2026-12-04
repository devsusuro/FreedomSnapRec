namespace FreedomSnapRec;
public sealed partial class MainForm
{
    readonly Panel deviceStateHost=new(){Name="deviceStateHost",Visible=false,TabStop=false,Size=new Size(1,1)};
    TableLayoutPanel deviceButtonsRow=null!;
    void InitializeDeviceButtons()
    {
        Controls.Add(deviceStateHost);

        foreach(string key in new[]{"OutputDevice","InputDevice"})deviceStateHost.Controls.Add(inputs[key].Parent!);
        deviceButtonsRow=new TableLayoutPanel{Name="deviceButtonsRow",Width=570,Height=38,ColumnCount=3,RowCount=1,Margin=new Padding(3),Padding=Padding.Empty};
        foreach(var entry in new[]{("OutputDeviceMenu","ui.041","SystemAudio"),("InputDeviceMenu","ui.042","Microphone"),("WebcamDeviceMenu","webcam.deviceButton","Webcam")})
        {
            deviceButtonsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            var button=new Button{Name=entry.Item1,Text=L.T(entry.Item2),Dock=DockStyle.Fill,Margin=new Padding(3),UseVisualStyleBackColor=true};
            button.Click+=(_,_)=>inputs[entry.Item3].ContextMenuStrip?.Show(button,new Point(0,button.Height));deviceButtonsRow.Controls.Add(button);
        }
        panel.Controls.Add(deviceButtonsRow);panel.Controls.SetChildIndex(deviceButtonsRow,panel.Controls.GetChildIndex(audioFormatRow)+1);
    }
}
