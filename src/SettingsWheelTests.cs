using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class SettingsWheelTests
{
 internal static void Run(string directory)
 {
  Directory.CreateDirectory(directory);var results=new List<object>();const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
  foreach(string language in new[]{"ko-KR","en-US"})
  {
   L.Load(language);var s=new Settings(Path.Combine(directory,language+".ini")){SettingsWindowHeight=540,Language=language};using var form=new EncoderSettingsForm(s);
   // Isolate scrolling from device enumeration and camera ownership.
   typeof(EncoderSettingsForm).GetField("webcamLoaded",flags)!.SetValue(form,true);form.Show();Application.DoEvents();
   var filter=(FormWheelFilter)typeof(EncoderSettingsForm).GetField("wheelFilter",flags)!.GetValue(form)!;
   foreach(TabPage tab in form.Tabs.TabPages)
   {
    try
    {
     form.Tabs.SelectedTab=tab;Application.DoEvents();var panel=tab.Controls.OfType<ScrollableControl>().Single();panel.AutoScrollMinSize=new Size(0,1400);panel.AutoScrollPosition=Point.Empty;Application.DoEvents();
     var controls=new List<Control>{panel};controls.AddRange(panel.Controls.Cast<Control>().SelectMany(c=>c.Controls.Cast<Control>()).Where(c=>c is ComboBox or TrackBar));if(tab.Controls.OfType<WebcamCanvas>().FirstOrDefault() is {} canvas)controls.Add(canvas);
     int width=form.WebcamScale.Value,height=form.WebcamHeightScale.Value,format=form.WebcamFormatList.SelectedIndex;var selected=form.QueueMode.SelectedIndex;
     foreach(var control in controls){panel.AutoScrollPosition=Point.Empty;var message=Message.Create(control.Handle,0x20A,(IntPtr)(-120<<16),IntPtr.Zero);if(!filter.PreFilterMessage(ref message)||panel.AutoScrollPosition.Y>=0)throw new Exception("Down wheel failed for "+control.GetType().Name);message=Message.Create(control.Handle,0x20A,(IntPtr)(120<<16),IntPtr.Zero);if(!filter.PreFilterMessage(ref message)||panel.AutoScrollPosition.Y!=0)throw new Exception("Up wheel failed");}
     if(form.WebcamScale.Value!=width||form.WebcamHeightScale.Value!=height||form.WebcamFormatList.SelectedIndex!=format||form.QueueMode.SelectedIndex!=selected)throw new Exception("Wheel changed settings");
     results.Add(new{name=language+": "+tab.Text+" panel and controls wheel scroll without changing values",passed=true});
    }
    catch(Exception error){results.Add(new{name=language+": "+tab.Text,passed=false,error=error.ToString()});}
    File.WriteAllText(Path.Combine(directory,"settings-wheel-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
   }
   form.Close();
  }
 }
}
