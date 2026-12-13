using System.Drawing.Drawing2D;
namespace FreedomSnapRec;
public sealed partial class AreaForm
{
    internal string RecordGlobalKey="",ScreenshotGlobalKey="",DrawingGlobalKey="",PauseGlobalKey="";
    bool captionRecording;
    internal readonly AreaCaptionButton CaptionPause=new(AreaCaptionAction.Pause){Width=28};
    internal readonly AreaCaptionButton CaptionRecord=new(AreaCaptionAction.Record){Width=54};
    internal readonly AreaCaptionButton CaptionScreenshot=new(AreaCaptionAction.Screenshot){Width=28};
    internal readonly AreaCaptionButton CaptionDrawing=new(AreaCaptionAction.Drawing){Width=28};
    internal readonly AreaCaptionButton CaptionMove=new(AreaCaptionAction.MoveBar){Width=21};
    internal void ToggleCaptionPosition(){var capture=CaptureArea;CancelInteraction();CaptionAtBottom=!CaptionAtBottom;SetArea(capture);if(!FixedArea&&!MovementLocked)RecoverCaption();ArrangeCaptionActions();CaptionMove.SetActive(CaptionAtBottom);SetHint(CaptionMove,L.T(CaptionAtBottom?"area.moveAbove":"area.moveBelow"));Invalidate();if(Visible)Update();}
    readonly ToolTip captionTips=new(){AutoPopDelay=12000,ShowAlways=true,CaptureExcluded=true,Active=false};
    internal event Action? ScreenshotRequested,DrawingToggleRequested,PauseRequested;
    internal Rectangle CaptionActionBounds=>CaptionRecord.Visible?Rectangle.FromLTRB(CaptionPause.Visible?CaptionPause.Left:CaptionRecord.Left,CaptionTop,ClientSize.Width,CaptionTop+Bar):Rectangle.Empty;
    internal Rectangle CaptionTextBounds=>new(8,CaptionTop,Math.Max(0,(CaptionRecord.Visible?(CaptionPause.Visible?CaptionPause.Left:CaptionRecord.Left)-4:ClientSize.Width)-8),Bar);
    void InitializeCaptionActions()
    {
        Controls.AddRange([CaptionPause,CaptionRecord,CaptionScreenshot,CaptionDrawing,CaptionMove]);
        CaptionMove.Click+=(_,_)=>ToggleCaptionPosition();
        CaptionPause.Click+=(_,_)=>PauseRequested?.Invoke();
        CaptionRecord.Click+=(_,_)=>RecordRequested?.Invoke();CaptionScreenshot.Click+=(_,_)=>ScreenshotRequested?.Invoke();CaptionDrawing.Click+=(_,_)=>DrawingToggleRequested?.Invoke();
        SizeChanged+=(_,_)=>ArrangeCaptionActions();ArrangeCaptionActions();UpdateCaptionActions(true,false,true,true,false);
    }
    void ArrangeCaptionActions()
    {
        int total=CaptionRecord.Width+CaptionScreenshot.Width+CaptionDrawing.Width+CaptionMove.Width+6+(captionRecording?CaptionPause.Width+2:0);
        // Preserve very small capture areas rather than expanding their encoded dimensions.
        bool fits=ClientSize.Width>=total+4;int x=ClientSize.Width-total-2;
        foreach(var button in new[]{CaptionPause,CaptionRecord,CaptionScreenshot,CaptionDrawing,CaptionMove}){if(button==CaptionPause&&!captionRecording){button.Visible=false;continue;}button.Visible=fits;button.Location=new(x,CaptionTop+2);x+=button.Width+2;}
        Invalidate(CaptionBarBounds);
    }
    internal void UpdateCaptionActions(bool recordEnabled,bool recording,bool screenshotEnabled,bool drawingEnabled,bool drawingIncluded,bool paused=false)
    {
        if(captionRecording!=recording){captionRecording=recording;ArrangeCaptionActions();}
        CaptionPause.Enabled=recording&&recordEnabled;CaptionPause.SetActive(paused);SetHint(CaptionPause,L.T(paused?"area.resume":"area.pause")+"\n"+ShortcutHints.Global(PauseGlobalKey));
        CaptionRecord.Enabled=recordEnabled;CaptionScreenshot.Enabled=screenshotEnabled;CaptionDrawing.Enabled=drawingEnabled;
        CaptionMove.SetActive(CaptionAtBottom);SetHint(CaptionMove,L.T(CaptionAtBottom?"area.moveAbove":"area.moveBelow"));
        CaptionRecord.SetActive(recording);CaptionDrawing.SetActive(drawingIncluded);
        SetHint(CaptionRecord,L.T(recording?"record.stopHint":"record.startHint")+"\n"+ShortcutHints.Global(RecordGlobalKey));SetHint(CaptionScreenshot,L.T("screenshot.capture")+"\n"+ShortcutHints.Global(ScreenshotGlobalKey));
        SetHint(CaptionDrawing,L.T("toggle.recordingPrefix")+L.T("draw.include")+"\n"+L.T(drawingIncluded?"toggle.on":"toggle.off")+"\n"+ShortcutHints.Global(DrawingGlobalKey));
    }
    void SetHint(Control button,string text){if(button.AccessibleName==text)return;button.AccessibleName=text;}
}
internal enum AreaCaptionAction{Pause,Record,Screenshot,Drawing,MoveBar}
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
            TextRenderer.DrawText(g,active?"STOP":"REC",labelFont,new Rectangle(19,0,Width-19,Height),ink,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine);
        }
        else if(action==AreaCaptionAction.Screenshot)
        {
            using var pen=new Pen(ink,1.7f);g.DrawRectangle(pen,4,8,20,13);g.DrawLines(pen,[new Point(8,8),new(10,5),new(17,5),new(20,8)]);g.DrawEllipse(pen,10,11,8,8);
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
