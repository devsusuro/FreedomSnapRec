namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    bool webcamChangingBounds;int settingsHeight;
    bool ownerPlaced;
    int namesBaseWidth,namesExpandedWidth;
    Rectangle OwnerReferenceBounds=>Owner is {WindowState:FormWindowState.Minimized} minimized?minimized.RestoreBounds:Owner?.Bounds??Bounds;
    internal Rectangle SettingsWorkArea=>Screen.FromRectangle(OwnerReferenceBounds).WorkingArea;
    internal static Rectangle FitToOwner(Rectangle owner,Size requested,Rectangle work)
    {
        int width=Math.Min(requested.Width,work.Width),height=Math.Min(requested.Height,work.Height);
        int x=owner.Left+(owner.Width-width)/2,y=owner.Top+(owner.Height-height)/2;
        return new(Math.Clamp(x,work.Left,work.Right-width),Math.Clamp(y,work.Top,work.Bottom-height),width,height);
    }
    int InitialSettingsWidth=>settings.Language=="en-US"
        ?Math.Max(660,Tabs.TabPages.Cast<TabPage>().Sum(page=>TextRenderer.MeasureText(page.Text,Tabs.Font).Width+2*Tabs.Padding.X+8)+Width-ClientSize.Width+12-160)
        :660;
    internal void PlaceOnOwnerMonitor(Form owner,bool preserveSize=false)
    {
        Owner=owner;StartPosition=FormStartPosition.Manual;var work=SettingsWorkArea;
        int normalWidth=webcamExpanded?beforeWebcamSize.Width:preserveSize?Width:InitialSettingsWidth;
        var wanted=new Size(webcamExpanded||preserveSize?Width:InitialSettingsWidth,preserveSize?Height:settings.SettingsWindowHeight);
        webcamChangingBounds=true;
        try
        {
            MinimumSize=new Size(Math.Min(work.Width,webcamExpanded?webcamSettingsWidth+230:570),Math.Min(420,work.Height));
            Bounds=FitToOwner(OwnerReferenceBounds,wanted,work);settingsHeight=Height;
            if(webcamExpanded){beforeWebcamLocation=Location;beforeWebcamSize=new Size(Math.Min(normalWidth,work.Width),Height);normalMinimum=new Size(Math.Min(570,work.Width),Math.Min(420,work.Height));}
            ownerPlaced=true;
        }
        finally{webcamChangingBounds=false;}
    }
    void ClampSettingsToOwner()
    {
        var work=SettingsWorkArea;MinimumSize=new Size(Math.Min(MinimumSize.Width,work.Width),Math.Min(MinimumSize.Height,work.Height));
        var size=new Size(Math.Min(Width,work.Width),Math.Min(Height,work.Height));
        Bounds=new Rectangle(Math.Clamp(Left,work.Left,work.Right-size.Width),Math.Clamp(Top,work.Top,work.Bottom-size.Height),size.Width,size.Height);
    }
    protected override void OnLoad(EventArgs e){if(!ownerPlaced&&Owner is {} owner)PlaceOnOwnerMonitor(owner);base.OnLoad(e);}
    internal Panel BuildSeparatedFooter(Button save,Button cancel)
    {
        var footer=new Panel{Dock=DockStyle.Bottom,Height=56,Padding=new Padding(8)};
        cancel.AutoSize=false;cancel.Width=(int)(Math.Max(75,TextRenderer.MeasureText(cancel.Text,Font).Width+24)*1.5);cancel.Height=36;
        save.AutoSize=false;save.Width=Math.Max((int)(75*1.5),TextRenderer.MeasureText(save.Text,Font).Width+32);save.Height=36;
        footer.Controls.AddRange([cancel,save]);
        void Arrange(){cancel.Location=new Point(footer.ClientSize.Width-footer.Padding.Right-cancel.Width,10);save.Location=new Point(cancel.Left-cancel.Width-save.Width,10);}
        footer.SizeChanged+=(s,e)=>Arrange();Arrange();return footer;
    }
    internal void RememberWindowSize()=>settings.SettingsWindowHeight=settingsHeight;
    void InitializeSettingsWindowSize()
    {
        settingsHeight=Height;
        Tabs.SelectedIndexChanged+=(_,_)=>
        {
            if(Tabs.SelectedTab!=Pages[2].Parent)RestoreWidthAfterNames();
            else if(IsHandleCreated)BeginInvoke(ExpandWidthForNames);
        };
        Shown+=(_,_)=>ExpandWidthForNames();
        LocationChanged+=(_,_)=>{if(Visible&&webcamExpanded&&!webcamChangingBounds)beforeWebcamLocation=Location;};
        SizeChanged+=(s,e)=>
        {
            if(webcamChangingBounds||!Visible||WindowState!=FormWindowState.Normal)return;
            settingsHeight=Height;if(webcamExpanded)beforeWebcamSize=new Size(beforeWebcamSize.Width,Height);
        };
        FormClosed+=(s,e)=>
        {
            if(settings.SettingsWindowHeight==settingsHeight)return;
            settings.SettingsWindowHeight=settingsHeight;
        };
    }

    void ExpandWidthForNames()
    {
        if(IsDisposed||Tabs.SelectedTab!=Pages[2].Parent||webcamExpanded||namesExpandedWidth!=0)return;
        var work=SettingsWorkArea;
        int target=Math.Min(work.Width,Math.Max(Width,InitialSettingsWidth+50));
        if(target<=Width)return;
        namesBaseWidth=Width;
        namesExpandedWidth=target;
        Width=target;
        ClampSettingsToOwner();
    }

    void RestoreWidthAfterNames()
    {
        if(namesExpandedWidth==0)return;
        if(Width==namesExpandedWidth)Width=namesBaseWidth;
        namesExpandedWidth=0;
    }
}
