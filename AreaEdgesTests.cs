using System.Reflection;
using System.Text.Json;
namespace FreedomSnapRec;
internal static class AreaEdgesTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr window,uint message,IntPtr key,IntPtr data);
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    static T Field<T>(object o,string n)=>(T)o.GetType().GetField(n,Flags)!.GetValue(o)!;
    internal static void Run(string directory)
    {
        Directory.CreateDirectory(directory);var results=new List<object>();
        void Check(string name,Action test){try{test();results.Add(new{name,passed=true});}catch(Exception e){results.Add(new{name,passed=false,error=e.ToString()});}finally{L.Load("ko-KR");}File.WriteAllText(Path.Combine(directory,"area-edges-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));}
        Check("Local window shortcuts work on main and area only",()=>
        {
            var settings=new Settings(Path.Combine(directory,"window-keys.ini"));
            if(settings.MenuKey!=""||settings.CaptionPositionKey!="Tab"||settings.MinimizeKey!=""||settings.CompactKey!="Escape")throw new Exception("Defaults");
            settings.MinimizeKey="Escape";settings.CompactKey="";
            using var main=new MainForm(settings,preview:true);
            var area=Field<AreaForm>(main,"area");area.Show();
            foreach(var window in new Form[]{main,area})
            {
                bool bottom=area.CaptionAtBottom;
                if(!main.HandleWindowShortcut(window,Keys.Tab,false)||area.CaptionAtBottom==bottom)throw new Exception("Toggle");
                main.HandleWindowShortcut(window,Keys.Tab,true);
                if(area.CaptionAtBottom==bottom)throw new Exception("Repeat");
            }
            using var other=new Form();
            if(main.HandleWindowShortcut(other,Keys.Tab,false))throw new Exception("Other window handled Tab");
            if(!main.HandleWindowShortcut(main,Keys.Escape,false)||main.WindowState!=FormWindowState.Minimized)throw new Exception("Minimize");
        });
        Check("Caption buttons retain arrow movement and recover at both monitor edges",()=>
        {
            var screen=Screen.PrimaryScreen!.Bounds;
            using var area=new AreaForm(new Rectangle(screen.Left+100,screen.Top+100,320,180));
            area.Show();Application.DoEvents();
            foreach(bool bottom in new[]{true,false})
            {
                var capture=area.CaptureArea;
                capture.Y=bottom?screen.Bottom-capture.Height:screen.Top;
                area.SetArea(capture);
                area.CaptionMove.Focus();area.CaptionMove.PerformClick();
                var bar=area.CaptionBarBounds;bar.Offset(area.Location);
                if(area.CaptionAtBottom!=bottom||!screen.Contains(bar)||area.CaptureArea.Size!=capture.Size)
                    throw new Exception("Caption outside monitor after switching");
                var before=area.Location;
                PostMessage(area.CaptionMove.Handle,0x100,(IntPtr)Keys.Right,IntPtr.Zero);
                PostMessage(area.CaptionMove.Handle,0x101,(IntPtr)Keys.Right,IntPtr.Zero);
                Application.DoEvents();
                if(area.Location!=before+new Size(1,0))throw new Exception("Focused button consumed arrow");
            }
        });
        Check("Resize hit targets and cursors with the caption above and below",()=>
        {
            using var area=new AreaForm(new Rectangle(100,150,320,240));
            foreach(bool bottom in new[]{false,true})
            {
                if(bottom)area.ToggleCaptionPosition();
                int top=bottom?1:31,end=area.Height-(bottom?30:0)-2;
                foreach(var item in new[]{(new Point(1,top),-4,Cursors.SizeNWSE),(new Point(area.Width/2,top),5,Cursors.SizeNS),(new Point(area.Width-2,top),4,Cursors.SizeNESW),(new Point(1,top+8),-4,Cursors.SizeNWSE),(new Point(1,100),-2,Cursors.SizeWE),(new Point(area.Width-2,100),2,Cursors.SizeWE),(new Point(area.Width/2,end),3,Cursors.SizeNS),(new Point(1,end),-1,Cursors.SizeNESW),(new Point(area.Width-2,end),1,Cursors.SizeNWSE)})
                {
                    if(area.CornerAt(item.Item1)!=item.Item2)throw new Exception("Hit target "+item.Item1);typeof(AreaForm).GetMethod("UpdateCursor",Flags)!.Invoke(area,new object[]{item.Item1});if(area.Cursor!=item.Item3)throw new Exception("Resize cursor");
                }
                foreach(var point in new[]{new Point(1,area.CaptionTop+1),new Point(area.Width-2,area.CaptionTop+1),new Point(100,top+4),new Point(100,100)})if(area.CornerAt(point)!=0)throw new Exception("Unexpected resize target "+point);
                foreach(var point in new[]{new Point(1,top),new Point(area.Width/2,top),new Point(area.Width-2,top)})
                {
                    area.Locked=true;if(area.CornerAt(point)!=0)throw new Exception("Recording allowed resize");area.Locked=false;
                    area.FixedArea=true;if(area.CornerAt(point)!=0)throw new Exception("Fixed target allowed resize");area.FixedArea=false;
                    area.MovementLocked=true;if(area.CornerAt(point)!=0)throw new Exception("Locked movement allowed resize");area.MovementLocked=false;
                }
            }
        });
        Check("Each edge changes only its axis, preserves opposite edge, and respects minimum size",()=>
        {
            var initial=new Rectangle(100,150,320,240);var delta=new Size(50,70);
            if(AreaForm.ResizeFrom(initial,-2,delta)!=new Rectangle(150,150,270,240))throw new Exception("Left edge geometry");
            if(AreaForm.ResizeFrom(initial,2,delta)!=new Rectangle(100,150,370,240))throw new Exception("Right edge geometry");
            if(AreaForm.ResizeFrom(initial,3,delta)!=new Rectangle(100,150,320,310))throw new Exception("Bottom edge geometry");
            var minimum=AreaForm.ResizeFrom(initial,-2,new Size(999,999));if(minimum.Width!=24||minimum.Right!=initial.Right||minimum.Height!=240)throw new Exception("Left minimum/anchor");
            minimum=AreaForm.ResizeFrom(initial,3,new Size(999,-999));if(minimum.Height!=54||minimum.Top!=150||minimum.Width!=320)throw new Exception("Bottom minimum/anchor");
            if(AreaForm.ResizeFrom(initial,-1,delta)!=new Rectangle(150,150,270,310)||AreaForm.ResizeFrom(initial,1,delta)!=new Rectangle(100,150,370,310))throw new Exception("Existing corners changed");
            if(AreaForm.ResizeFrom(initial,5,delta)!=new Rectangle(100,220,320,170))throw new Exception("Top edge geometry");
            if(AreaForm.ResizeFrom(initial,-4,delta)!=new Rectangle(150,220,270,170)||AreaForm.ResizeFrom(initial,4,delta)!=new Rectangle(100,220,370,170))throw new Exception("Top corner geometry");
            if(AreaForm.ResizeFrom(initial,-4,new Size(999,999))!=new Rectangle(396,336,24,54))throw new Exception("Top-left minimum/anchor");
        });
        foreach(string code in new[]{"ko-KR","en-US"})
        {
            Check(code+": area title describes both mouse buttons",()=>
            {
                L.Load(code);
                using var area=new AreaForm(new Rectangle(100,150,900,240));
                string hint=code=="ko-KR"?"해상도에서 좌,우클릭 : 각각 녹화영역 메뉴":"Left- or right-click the resolution for its recording area menu";
                if(!area.BarText.Contains(hint))throw new Exception("Area menu hint missing");
            });
            Check(code+": full 16pt audio-only notice, HW caption and help paragraph order",()=>
        {
            using var main=new MainForm(new Settings(Path.Combine(directory,code+".ini")){Language=code},preview:true);main.Show();Application.DoEvents();main.SelectAudioOnly("AAC");Application.DoEvents();
            var label=Field<Label>(main,"audioModeNotice");var inputs=Field<Dictionary<string,Control>>(main,"inputs");var hardware=(CheckBox)inputs["Hardware"];
            if(label.Font.Size!=16||!label.Font.Bold||!label.Text.EndsWith('>')||TextRenderer.MeasureText(label.Text,label.Font,Size.Empty,TextFormatFlags.SingleLine).Width>label.Width||label.Right>label.Parent!.ClientSize.Width)throw new Exception($"Notice clipped: {label.Width}, required {TextRenderer.MeasureText(label.Text,label.Font).Width}");
            if(!hardware.Text.Contains("H264/HEVC")||TextRenderer.MeasureText(hardware.Text,hardware.Font,new Size(hardware.Width-20,0),TextFormatFlags.WordBreak).Height+8>hardware.Height)throw new Exception("HW caption clipped");
            if(hardware.Bounds.IntersectsWith(label.Bounds))throw new Exception("HW/notice overlap");
            var help=File.ReadAllText(Path.Combine(L.DirectoryPath,"hardware_encoding.md"));string title=code=="ko-KR"?"**AV1 선택 + Windows자동선택 + HW인코딩 요청 시**":"**AV1 + Windows automatic selection + Request HW encoding**";
            if(help.IndexOf(title,StringComparison.Ordinal)<=help.IndexOf(code=="ko-KR"?"**체크했을 때**":"**When enabled**",StringComparison.Ordinal)||help.IndexOf(title,StringComparison.Ordinal)>=help.IndexOf(code=="ko-KR"?"**체크하지 않았을 때**":"**When disabled**",StringComparison.Ordinal))throw new Exception("Help section order");
            if(!help[help.IndexOf(title,StringComparison.Ordinal)..].Contains("CPU"))throw new Exception("CPU conversion explanation missing");
            using(var image=new Bitmap(main.Width,main.Height)){main.DrawToBitmap(image,new Rectangle(Point.Empty,main.Size));image.Save(Path.Combine(directory,code+"-notice.png"));}
            main.InvokeTargetAction(1);if(label.Text!="")throw new Exception("Non-audio notice not cleared");main.Close();
        });
        }
    }
}
