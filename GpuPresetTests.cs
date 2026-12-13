using System.Reflection;
using System.Text.Json;

namespace FreedomSnapRec;
internal static class GpuPresetTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action run){try{run();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}}
        Check("GPU detection enumerates once / vendor ID and multiple-GPU rules",()=>
        {
            var probe=GpuInventory.Detection;var result=probe.GetAwaiter().GetResult();
            if(!ReferenceEquals(probe,GpuInventory.Detection))throw new Exception("Enumeration not cached");
            File.WriteAllText(Path.Combine(directory,"gpu-detection.json"),JsonSerializer.Serialize(new{result.Adapters,result.Milliseconds,result.Error,result.HasAmd},new JsonSerializerOptions{WriteIndented=true}));
            if(result.Error is not null)throw new Exception(result.Error);
            if(new GpuInventory.Result(new[]{new GpuInventory.Adapter("NVIDIA",0x10de),new GpuInventory.Adapter("Intel",0x8086)},0,null).HasAmd)throw new Exception("Non-AMD detected as AMD");
            if(!new GpuInventory.Result(new[]{new GpuInventory.Adapter("Intel",0x8086),new GpuInventory.Adapter("Other name",0x1002)},0,null).HasAmd)throw new Exception("AMD secondary GPU missed");
        });
        foreach(string code in new[]{"ko-KR","en-US"})Check(code+": conditional AV1 label / help placement / clickable AMD URL / preset layout and switching",()=>
        {
            L.Load(code);if(L.Av1Text(false)!="AV1"||!L.Av1Text(true).Contains("AMD GPU"))throw new Exception("Conditional label");
            using var help=new HelpService();var codecHelp=help.Read("video_codec","");var directHelp=help.Read("direct_encoding","");
            string summary=code=="ko-KR"?"**요약 (":"**Summary (",amd=code=="ko-KR"?"**AV1 코덱 _ AMD GPU 사용시 주의**":"**AV1 codec _ Caution when using an AMD GPU**",lossless=code=="ko-KR"?"**무손실 RGB**":"**Lossless RGB**";
            if(directHelp.Contains(summary)||directHelp.Contains("600×448")||codecHelp.IndexOf(summary,StringComparison.Ordinal)<0||codecHelp.IndexOf(amd,StringComparison.Ordinal)<codecHelp.IndexOf(summary,StringComparison.Ordinal)||codecHelp.IndexOf(lossless,StringComparison.Ordinal)<codecHelp.IndexOf(amd,StringComparison.Ordinal))throw new Exception("Help order/duplicate");
            if(!codecHelp.Contains("https://github.com/GPUOpen-LibrariesAndSDKs/AMF/wiki/AV1-Encoder#av1-specific-api"))throw new Exception("Missing official link");
            using var rich=HelpService.CreateHelpText(codecHelp);int heading=rich.Text.IndexOf(code=="ko-KR"?"AV1 코덱 _ AMD GPU 사용시 주의":"AV1 codec _ Caution when using an AMD GPU",StringComparison.Ordinal);rich.Select(heading,4);if(rich.SelectionFont?.Bold!=true||!rich.DetectUrls)throw new Exception("Bold heading or links disabled");
            var settings=new Settings(Path.Combine(directory,code+".ini")){Language=code,Codec="AV1",StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey=""};settings.Presets["A long saved capture area name — 600×448"]=new Rectangle(100,150,600,448);
            using var form=new MainForm(settings,preview:true);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            T Field<T>(string name)=>(T)typeof(MainForm).GetField(name,Flags)!.GetValue(form)!;
            var presets=Field<ComboBox>("presets");presets.SelectedIndex=1;var inputs=Field<Dictionary<string,Control>>("inputs");var value=(ComboBox)inputs["Codec"];bool dirty=form.HasPendingSettings;
            typeof(MainForm).GetMethod("RefreshGpuCodecLabel",Flags)!.Invoke(form,null);Application.DoEvents();
            if(value.SelectedItem?.ToString()!="AV1"||value.GetItemText(value.SelectedItem)!=L.Av1Text(GpuInventory.HasAmd)||form.HasPendingSettings!=dirty)throw new Exception("Refresh changed selection/settings");
            void Layout()
            {
                form.PerformLayout();presets.Parent!.PerformLayout();Application.DoEvents();
                var row=presets.Parent!;var actions=Field<FlowLayoutPanel>("presetActions");var buttons=actions.Controls.OfType<Button>().OrderBy(b=>b.Left).ToArray();var label=row.Controls.OfType<Label>().Single();
                if(buttons.Length!=4||presets.Width!=350||label.Right>presets.Left||actions.Left!=presets.Left||actions.Top<presets.Bottom||buttons.Any(b=>!actions.ClientRectangle.Contains(b.Bounds)))throw new Exception($"Preset overlap/space: {presets.Bounds} {string.Join(",",buttons.Select(b=>b.Bounds))} row {row.ClientSize}");
                if(buttons.Any(b=>TextRenderer.MeasureText(b.Text,b.Font).Width>b.ClientSize.Width)||buttons.Any(b=>b.Top!=buttons[0].Top))throw new Exception("Buttons clipped/wrapped");
            }
            Layout();form.PerformLayout();using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,code+"-main.png"));}
            var language=Field<ComboBox>("languageSelector");language.SelectedIndex=code=="ko-KR"?1:0;Layout();language.SelectedIndex=code=="ko-KR"?0:1;Layout();
            // Loading a preset still applies its canonical dimensions; selection is retained on language changes.
            if(presets.SelectedItem?.ToString()!="A long saved capture area name — 600×448")throw new Exception("Preset selection lost");
            typeof(MainForm).GetMethod("LoadPreset",Flags)!.Invoke(form,null);if(settings.Area!=new Rectangle(100,150,600,448))throw new Exception("Preset load changed");
            form.Close();
        });
        File.WriteAllText(Path.Combine(directory,"gpu-preset-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
