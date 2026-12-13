using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class CompactRestoreTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    sealed class Session : IRecordingSession
    {
        public bool Active{get;set;}public bool Paused{get;set;}public bool Finalizing{get;set;}public int Frames=>0;public TimeSpan Elapsed=>TimeSpan.FromHours(1);
        public event Action<string>? Message{add{} remove{}}public event Action<bool,string>? Completed{add{} remove{}}
        public void Start(){}public void Stop(){}public void TogglePause(){}public void MoveArea(Rectangle area){}public void Dispose(){}
    }
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        foreach(string language in new[]{"ko-KR","en-US"})foreach(string state in new[]{"idle","recording","paused","saving","startup-compact"})
        {
            string name=language+" "+state+": repeated collapse/expand restores About in settings row and combines target/clock space";
            try
            {
                var settings=new Settings(Path.Combine(directory,language+"-"+state+".ini")){Language=language,StartKey="",PauseKey="",HideKey="",ScreenshotKey="",RegionScreenshotKey="",ClientScreenshotKey="",CompactWindow=state=="startup-compact"};
                using var form=new MainForm(settings,preview:true);form.Show();Application.DoEvents();
                var session=new Session{Active=state is "recording" or "paused",Paused=state=="paused",Finalizing=state=="saving"};
                typeof(MainForm).GetField("session",Flags)!.SetValue(form,session);
                void Call(string method)=>typeof(MainForm).GetMethod(method,Flags)!.Invoke(form,null);
                T Field<T>(string field)=>(T)typeof(MainForm).GetField(field,Flags)!.GetValue(form)!;
                void AssertExpanded()
                {
                    Application.DoEvents();var info=Field<Button>("infoButton");var toolbar=Field<FlowLayoutPanel>("controls");
                    if(!info.Visible||info.Parent!=Field<Panel>("settingsRow")||!info.Parent.ClientRectangle.Contains(info.Bounds)||!form.ClientRectangle.Contains(form.RectangleToClient(info.RectangleToScreen(info.ClientRectangle))))throw new Exception($"About clipped: {info.Bounds}, toolbar {toolbar.ClientSize}, window {form.ClientSize}");
                    if(toolbar.Width<570||toolbar.MinimumSize.Width!=toolbar.Width||toolbar.MaximumSize.Width!=toolbar.Width)throw new Exception("Expanded width constraints not restored");
                }
                Call("UpdateRecordingVisual");
                bool busy=session.Active||session.Finalizing;
                var target=Field<Button>("targetButton");var gear=Field<Button>("advancedSettings");var slot=Field<Panel>("timeSlot");var clock=Field<Label>("recordingTime");
                if(target.Image is null||target.ImageAlign!=ContentAlignment.MiddleRight||target.TextImageRelation!=TextImageRelation.TextBeforeImage)throw new Exception("Target icon placement");
                if(target.Visible==busy||gear.Visible==busy||clock.Visible!=busy||slot.Width!=(busy?gear.Width+target.Width+target.Margin.Horizontal:gear.Width))throw new Exception("Combined clock slot/state");
                if(state=="startup-compact")Call("ToggleCompact");
                AssertExpanded();
                for(int i=0;i<3;i++)
                {
                    Call("ToggleCompact");Application.DoEvents();if(Field<Button>("infoButton").Visible)throw new Exception("About visible while compact");
                    Call("ToggleCompact");AssertExpanded();
                }
                using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(directory,language+"-"+state+".png"));
                session.Active=false;session.Finalizing=false;form.Close();results.Add(new{name,passed=true});
            }
            catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}
        }
        File.WriteAllText(Path.Combine(directory,"compact-restore-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
    }
}
