global using ToolTip = FreedomSnapRec.AppToolTip;
namespace FreedomSnapRec;

internal static class PopupFonts
{
    internal static readonly Font Font=new("맑은 고딕",11,FontStyle.Regular,GraphicsUnit.Point);
}
internal sealed class AppToolTip:System.Windows.Forms.ToolTip
{
    internal const int HoverDelay=100;
    bool captureExcluded;
    PassiveOverlaySurface? display;
    System.Windows.Forms.Timer? displayTimer;
    Control? displayOwner,displayRoot;
    [System.ComponentModel.DefaultValue(false)]
    internal bool CaptureExcluded{get=>captureExcluded;set{captureExcluded=value;if(value)Active=false;}}
    internal bool ExcludedVisible=>display?.Visible==true;
    internal IntPtr ExcludedHandle=>display?.Handle??IntPtr.Zero;
    internal AppToolTip()
    {
        InitialDelay=ReshowDelay=HoverDelay;
        OwnerDraw=true;
        Popup+=(_,e)=>e.ToolTipSize=Measure(GetToolTip(e.AssociatedControl)??"");
        Draw+=(_,e)=>
        {
            e.DrawBackground();e.DrawBorder();
            TextRenderer.DrawText(e.Graphics,e.ToolTipText,PopupFonts.Font,Rectangle.Inflate(e.Bounds,-7,-5),SystemColors.InfoText,
                TextFormatFlags.Left|TextFormatFlags.Top|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        };
    }
    public new void Show(string? text,IWin32Window window,int x,int y,int duration)
    {
        if(window is Control control)SetToolTip(control,text);
        if(captureExcluded&&window is Control owner)
        {
            HideExcluded();if(string.IsNullOrEmpty(text)||owner.IsDisposed||!owner.Visible)return;
            var work=Screen.FromControl(owner).WorkingArea;var measured=TextRenderer.MeasureText(text,PopupFonts.Font,new Size(Math.Max(1,Math.Min(720,work.Width-14)),0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
            var size=new Size(Math.Min(work.Width,measured.Width+14),Math.Min(work.Height,measured.Height+10));var image=new Bitmap(size.Width,size.Height);
            using(var g=Graphics.FromImage(image)){g.Clear(SystemColors.Info);g.DrawRectangle(Pens.Gray,0,0,size.Width-1,size.Height-1);TextRenderer.DrawText(g,text,PopupFonts.Font,new Rectangle(7,5,size.Width-14,size.Height-10),SystemColors.InfoText,TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);}
            display??=new();display.Present(image,new Region(new Rectangle(Point.Empty,size)),TooltipPlacement.Fit(owner.PointToScreen(new(x,y)),size,work),100);
            displayOwner=owner;owner.VisibleChanged+=OwnerHidden;owner.Disposed+=OwnerHidden;
            displayRoot=owner.TopLevelControl;if(displayRoot is {} root&&root!=owner){root.VisibleChanged+=OwnerHidden;root.Disposed+=OwnerHidden;}
            if(displayTimer is null){displayTimer=new();displayTimer.Tick+=(_,_)=>HideExcluded();}displayTimer.Interval=Math.Max(1,duration);displayTimer.Start();return;
        }
        base.Show(text,window,x,y,duration);
    }
    void OwnerHidden(object? sender,EventArgs e){if(displayOwner is null||displayOwner.IsDisposed||!displayOwner.Visible||displayRoot is {IsDisposed:true} or {Visible:false})HideExcluded();}
    void HideExcluded(){displayTimer?.Stop();display?.Hide();if(displayOwner is {} owner){owner.VisibleChanged-=OwnerHidden;owner.Disposed-=OwnerHidden;displayOwner=null;}if(displayRoot is {} root){root.VisibleChanged-=OwnerHidden;root.Disposed-=OwnerHidden;displayRoot=null;}}
    public new void Hide(IWin32Window window){HideExcluded();base.Hide(window);}
    protected override void Dispose(bool disposing){if(disposing){HideExcluded();displayTimer?.Dispose();display?.Dispose();}base.Dispose(disposing);}
    internal static Size Measure(string text)
    {
        var size=TextRenderer.MeasureText(text,PopupFonts.Font,new Size(720,0),TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
        return new Size(size.Width+14,size.Height+10);
    }
}
internal static class TooltipPlacement
{
    internal static Rectangle Fit(Point anchor,Size size,Rectangle work)=>new(new Point(Math.Clamp(anchor.X,work.Left,Math.Max(work.Left,work.Right-size.Width)),Math.Clamp(anchor.Y,work.Top,Math.Max(work.Top,work.Bottom-size.Height))),size);
}
internal sealed class AppContextMenuStrip:System.Windows.Forms.ContextMenuStrip
{
    internal AppTrackBar? KeyboardSlider;
    internal bool HandleSliderArrow(Keys data)
    {
        if((data&Keys.Modifiers)!=Keys.None||KeyboardSlider is not {Enabled:true} slider||Items.OfType<ToolStripMenuItem>().Any(i=>i.Selected))return false;
        var key=data&Keys.KeyCode;if(key is not (Keys.Left or Keys.Right or Keys.Up or Keys.Down))return false;
        slider.Value=(int)Math.Clamp((long)slider.Value+(key is Keys.Right or Keys.Up?slider.SmallChange:-slider.SmallChange),slider.Minimum,slider.Maximum);return true;
    }
    protected override bool ProcessCmdKey(ref Message message,Keys data)=>HandleSliderArrow(data)||base.ProcessCmdKey(ref message,data);
    protected override bool ProcessDialogKey(Keys data)=>HandleSliderArrow(data)||base.ProcessDialogKey(data);
    readonly AppToolTip tips=new(){AutoPopDelay=12000};
    readonly HashSet<ToolStripDropDown> attached=new();
    internal AppContextMenuStrip(){Font=PopupFonts.Font;Attach(this);}
    void AttachOpening(object? sender,EventArgs e)
    {
        if(sender is ToolStripMenuItem parent)Attach(parent.DropDown);
    }
    void Attach(ToolStripDropDown menu)
    {
        if(!attached.Add(menu))return;
        menu.Disposed+=(_,_)=>attached.Remove(menu);
        menu.Font=PopupFonts.Font;menu.ShowItemToolTips=false;
        string text="";
        ToolStripItem? current=null;
        void ShowTip(ToolStripItem? item)
        {
            var next=item?.ToolTipText??"";
            if(next.Length==0){ClearTip(null,EventArgs.Empty);return;}
            current=item;
            if(next==text)return;
            text=next;tips.SetToolTip(menu,next);
        }
        void EnterItem(object? sender,EventArgs e)=>ShowTip(sender as ToolStripItem);
        void LeaveItem(object? sender,EventArgs e)
        {
            if(ReferenceEquals(current,sender))ClearTip(null,EventArgs.Empty);
        }
        void Add(ToolStripItem item)
        {
            item.MouseEnter+=EnterItem;
            item.MouseLeave+=LeaveItem;
            if(item is ToolStripMenuItem parent)parent.DropDownOpening+=AttachOpening;
        }
        menu.ItemRemoved+=(_,e)=>
        {
            if(e.Item is not {} item)return;
            LeaveItem(item,EventArgs.Empty);
            item.MouseEnter-=EnterItem;
            item.MouseLeave-=LeaveItem;
            if(item is ToolStripMenuItem parent)parent.DropDownOpening-=AttachOpening;
        };
        menu.ItemAdded+=(_,e)=>{if(e.Item is {} item)Add(item);};
        foreach(ToolStripItem item in menu.Items)Add(item);
        menu.MouseMove+=(_,e)=>ShowTip(menu.GetItemAt(e.Location));
        void ClearTip(object? sender,EventArgs e)
        {
            if(text.Length==0)return;
            current=null;text="";tips.Hide(menu);tips.SetToolTip(menu,"");
        }
        menu.MouseLeave+=ClearTip;
        menu.Closed+=ClearTip;
    }
    protected override void Dispose(bool disposing){if(disposing)tips.Dispose();base.Dispose(disposing);}
}
