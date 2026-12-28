using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
public sealed partial class AreaForm
{
    internal string RecordGlobalKey="",ScreenshotGlobalKey="",DrawingGlobalKey="",PauseGlobalKey="";
    internal const int MinimumDragWidth=25;
    bool captionRecording;
    internal readonly AreaCaptionButton CaptionPause=new(AreaCaptionAction.Pause){Width=28};
    internal readonly AreaCaptionButton CaptionRecord=new(AreaCaptionAction.Record){Width=54};
    internal readonly AreaCaptionButton CaptionScreenshot=new(AreaCaptionAction.Screenshot){Width=28};
    internal readonly AreaCaptionButton CaptionDrawing=new(AreaCaptionAction.Drawing){Width=28};
    internal readonly AreaCaptionButton CaptionMove=new(AreaCaptionAction.MoveBar){Width=21};
    internal readonly AreaCaptionButton CaptionClose=new(AreaCaptionAction.NoRecording){Width=21};
    internal event Action? NoRecordingRequested;
    internal void ToggleCaptionPosition(){var capture=CaptureArea;CancelInteraction();CaptionAtBottom=!CaptionAtBottom;SetArea(capture);if(!FixedArea&&!MovementLocked)RecoverCaption();ArrangeCaptionActions();CaptionMove.SetActive(CaptionAtBottom);SetHint(CaptionMove,L.T(CaptionAtBottom?"area.moveAbove":"area.moveBelow"));Invalidate();if(Visible)Update();}
    readonly ToolTip captionTips=new(){AutoPopDelay=12000,ShowAlways=true,CaptureExcluded=true,Active=false};
    internal event Action? ScreenshotRequested,DrawingToggleRequested,PauseRequested;
    int ActionLeft=>CaptionPause.Visible?CaptionPause.Left:CaptionRecord.Visible?CaptionRecord.Left:CaptionClose.Visible?CaptionClose.Left:ClientSize.Width;
    internal Rectangle CaptionActionBounds=>Rectangle.FromLTRB(ActionLeft,CaptionTop,ClientSize.Width,CaptionTop+Bar);
    internal Rectangle CaptionTextBounds=>new(8,CaptionTop,Math.Max(0,ActionLeft-(ActionLeft<ClientSize.Width?12:8)),Bar);
    void InitializeCaptionActions()
    {
        Controls.AddRange([CaptionPause,CaptionRecord,CaptionScreenshot,CaptionDrawing,CaptionMove,CaptionClose]);
        // Release focus first: otherwise Space would press X again when the area is shown later.
        CaptionClose.Click+=(_,_)=>{ActiveControl=null;NoRecordingRequested?.Invoke();};
        CaptionMove.Click+=(_,_)=>ToggleCaptionPosition();
        CaptionPause.Click+=(_,_)=>PauseRequested?.Invoke();
        CaptionRecord.Click+=(_,_)=>RecordRequested?.Invoke();CaptionScreenshot.Click+=(_,_)=>ScreenshotRequested?.Invoke();CaptionDrawing.Click+=(_,_)=>DrawingToggleRequested?.Invoke();
        SizeChanged+=(_,_)=>ArrangeCaptionActions();ArrangeCaptionActions();UpdateCaptionActions(true,false,true,true,false);
    }
    void ArrangeCaptionActions()
    {
        int right=ClientSize.Width-2;
        CaptionClose.Location=new(Math.Max(1,right-CaptionClose.Width),CaptionTop+2);
        right-=CaptionClose.Width+2;
        int other=CaptionScreenshot.Width+CaptionDrawing.Width+CaptionMove.Width+6+(captionRecording?CaptionPause.Width+2:0);
        // Keep all previously available actions by dropping only the REC/STOP label on narrow bars.
        // The label also needs MinimumDragWidth left over, because the bar is the only mouse drag handle.
        CaptionRecord.Width=right>=other+54+MinimumDragWidth?54:31;
        int x=right-other-CaptionRecord.Width;bool fits=x>=2;
        foreach(var button in new[]{CaptionPause,CaptionRecord,CaptionScreenshot,CaptionDrawing,CaptionMove})
        {
            if(button==CaptionPause&&!captionRecording){button.Visible=false;continue;}
            button.Visible=fits;
            button.Location=new(x,CaptionTop+2);
            x+=button.Width+2;
        }
        Invalidate(CaptionBarBounds);
    }
    internal void UpdateCaptionActions(bool recordEnabled,bool recording,bool screenshotEnabled,bool drawingEnabled,bool drawingIncluded,bool paused=false,bool canClose=true)
    {
        if(captionRecording!=recording){captionRecording=recording;ArrangeCaptionActions();}
        CaptionClose.Enabled=canClose&&!recording;
        SetHint(CaptionClose,L.T("target.noRecording"));
        CaptionPause.Enabled=recording&&recordEnabled;CaptionPause.SetActive(paused);SetHint(CaptionPause,L.T(paused?"area.resume":"area.pause")+"\n"+ShortcutHints.Global(PauseGlobalKey));
        CaptionRecord.Enabled=recordEnabled;CaptionScreenshot.Enabled=screenshotEnabled;CaptionDrawing.Enabled=drawingEnabled;
        CaptionMove.SetActive(CaptionAtBottom);SetHint(CaptionMove,L.T(CaptionAtBottom?"area.moveAbove":"area.moveBelow"));
        CaptionRecord.SetActive(recording);CaptionDrawing.SetActive(drawingIncluded);
        SetHint(CaptionRecord,L.T(recording?"record.stopHint":"record.startHint")+"\n"+ShortcutHints.Global(RecordGlobalKey));SetHint(CaptionScreenshot,L.T("screenshot.capture")+"\n"+ShortcutHints.Global(ScreenshotGlobalKey));
        SetHint(CaptionDrawing,L.T("toggle.recordingPrefix")+L.T("draw.include")+"\n"+L.T(drawingIncluded?"toggle.on":"toggle.off")+"\n"+ShortcutHints.Global(DrawingGlobalKey));
    }
    void SetHint(Control button,string text){if(button.AccessibleName==text)return;button.AccessibleName=text;}
}
internal enum AreaCaptionAction{Pause,Record,Screenshot,Drawing,MoveBar,NoRecording}
internal sealed class AreaCaptionButton:Button
{
    readonly AreaCaptionAction action;bool active,hovering;readonly Font labelFont=new("Arial",9,FontStyle.Bold,GraphicsUnit.Point);
    internal AreaCaptionButton(AreaCaptionAction action)
    {
        this.action=action;Height=26;Text="";TabStop=false;Cursor=Cursors.Hand;
        SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        MouseEnter+=(_,_)=>{hovering=true;Invalidate();};MouseLeave+=(_,_)=>{hovering=false;Invalidate();};
    }
    internal void SetActive(bool value){if(active==value)return;active=value;Invalidate();}
    internal bool Active=>active;
    // Let the form's KeyPreview handle arrows while a caption button has focus.
    protected override bool IsInputKey(Keys keyData)=>
        (keyData&Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;g.Clear(hovering&&Enabled?Color.FromArgb(65,80,99):Color.FromArgb(35,45,58));g.SmoothingMode=SmoothingMode.AntiAlias;
        Color ink=Enabled?Color.White:Color.Gray;
        if(action==AreaCaptionAction.Pause)
        {
            using var fill=new SolidBrush(ink);if(active)g.FillPolygon(fill,[new Point(9,6),new Point(9,21),new Point(21,14)]);else{g.FillRectangle(fill,8,7,4,14);g.FillRectangle(fill,16,7,4,14);}
        }
        else if(action==AreaCaptionAction.Record)
        {
            using var fill=new SolidBrush(Enabled?Color.FromArgb(235,50,55):Color.Gray);
            if(active)g.FillRectangle(fill,5,7,12,12);else g.FillEllipse(fill,5,7,12,12);
            if(Width>=54)TextRenderer.DrawText(g,active?"STOP":"REC",labelFont,new Rectangle(19,0,Width-19,Height),ink,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
        }
        else if(action==AreaCaptionAction.Screenshot)
        {
            using var pen=new Pen(ink,1.7f);g.DrawRectangle(pen,4,8,20,13);g.DrawLines(pen,[new Point(8,8),new(10,5),new(17,5),new(20,8)]);g.DrawEllipse(pen,10,11,8,8);
        }
        else if(action==AreaCaptionAction.NoRecording)
        {
            using var pen=new Pen(ink,1.7f){StartCap=LineCap.Round,EndCap=LineCap.Round};
            float x=Width/2f,y=Height/2f;
            g.DrawLine(pen,x-5,y-5,x+5,y+5);
            g.DrawLine(pen,x-5,y+5,x+5,y-5);
        }
        else if(action==AreaCaptionAction.MoveBar)
        {
            using var pen=new Pen(ink,1.7f){StartCap=LineCap.Round,EndCap=LineCap.Round};float x=Width/2f;g.DrawLine(pen,x,active?19:6,x,active?6:19);float y=active?6:19,d=active?5:-5;g.DrawLines(pen,[new PointF(x-5,y+d),new(x,y),new(x+5,y+d)]);
        }
        else
        {
            var state=g.Save();g.TranslateTransform(4,3);g.ScaleTransform(.7f,.7f);using(var pen=new Pen(!Enabled?Color.Gray:active?Color.DeepSkyBlue:ink,2){LineJoin=LineJoin.Round}){g.DrawPolygon(pen,[new Point(5,19),new(19,5),new(25,11),new(11,25)]);g.DrawPolygon(pen,[new Point(5,19),new(11,25),new(2,28)]);}g.Restore(state);
            if(!active&&Enabled){using var slash=new Pen(Color.IndianRed,1.5f);g.DrawLine(slash,5,22,23,4);}
        }
    }
    protected override void Dispose(bool disposing){if(disposing)labelFont.Dispose();base.Dispose(disposing);}
}
