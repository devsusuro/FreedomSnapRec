namespace FreedomSnapRec;

public sealed partial class MainForm
{
    internal IEnumerable<(Control Target,string Title)> SearchableMainSettings()
    {
        foreach(var root in new Control[]{panel,bottom}.Concat(logFooter is null?Array.Empty<Control>():new Control[]{logFooter}))
        foreach(var control in EncoderSettingsForm.SearchControls(root))
        {
            if(control==status||control==encoderSummary||control==audioModeNotice||control==recordingTime||
                control is HelpButton||control is not (Label or ButtonBase or GroupBox))continue;
            string text=control==advancedSettings?L.T("settings.title"):control.AccessibleName??control.Text;
            string title=EncoderSettingsForm.SearchTitle(text);
            if(title.Length>1&&title.Any(char.IsLetter))yield return (control,title);
        }
        foreach(string key in new[]{"target.pointerDisplay","target.activeWindow","target.activeWindowClient"})yield return (targetButton,L.T(key));
        if(targetShortcutButton is not null)foreach(string key in TargetLabelKeys.Skip(18))yield return (targetShortcutButton,L.T(key));
    }

    internal bool RevealMainSetting(Control target,EncoderSettingsForm search,string title)
    {
        if(IsDisposed||target.IsDisposed||!Contains(target))return false;
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
        bool inPanel=panel.Contains(target);
        if(inPanel&&compact)SetCompact(false,false);
        if(!target.Visible)
        {
            HelpService.ShowText(search,title,MainSearchVisibilityHint(target));
            return false;
        }

        EncoderSettingsForm.RevealSearchSetting(target);
        if(!ExposeMainSearchResult(target,search,inPanel)&&inPanel)
        {
            // Try to expose an upper strip of the main window before resizing either window.
            int top=panel.PointToClient(target.PointToScreen(Point.Empty)).Y;
            panel.AutoScrollPosition=new Point(-panel.AutoScrollPosition.X,Math.Max(0,top-panel.AutoScrollPosition.Y-8));
            ExposeMainSearchResult(target,search,inPanel,allowResize:true);
        }
        return true;
    }

    string MainSearchVisibilityHint(Control target)
    {
        string? codec=null;
        if(h264SoftwareRow is {} h264&&(h264==target||h264.Contains(target)))codec=L.ChoiceText("H264");
        if(h265SoftwareRow is {} h265&&(h265==target||h265.Contains(target)))codec=L.ChoiceText("HEVC");
        if(av1SoftwareRow is {} av1&&(av1==target||av1.Contains(target)))codec=L.ChoiceText("AV1");
        if(codec is not null)return L.T("settings.searchMainNeedsCodec",codec);
        if(target==delayButton)return L.T("settings.searchMainNeedsRecordingSetting",L.T("delay.useCounter"));
        if(target==direct||target==automatic||target==inputs["Hardware"]||target.Name=="encodingModeLabel")
            return L.T("settings.searchMainNeedsRecordingSetting",L.T("encoder.showAutomatic"));
        return L.T("settings.searchMainHidden");
    }

    bool ExposeMainSearchResult(Control target,EncoderSettingsForm search,bool inPanel,bool allowResize=false)
    {
        var targetBounds=target.RectangleToScreen(target.ClientRectangle);
        var visible=targetBounds;
        if(inPanel&&target.Parent is FlowLayoutPanel row&&row!=panel)
            visible=Rectangle.Union(visible,row.RectangleToScreen(row.ClientRectangle));
        var viewport=inPanel?panel.RectangleToScreen(panel.ClientRectangle):RectangleToScreen(ClientRectangle);
        visible=Rectangle.Intersect(visible,viewport);
        if(visible.Width<=0||visible.Height<=0)return false;
        var work=Screen.AllScreens.Select(screen=>screen.WorkingArea).ToArray();
        Size minimum=allowResize?search.MinimumSize:search.Size;
        var placement=FindSearchWindowPlacement(search.Bounds,visible,work,minimum);
        if(placement is null&&allowResize)
            placement=FindSearchWindowPlacement(search.Bounds,Rectangle.Intersect(targetBounds,viewport),work,minimum);
        if(placement is not {} position)return false;
        if(position!=search.Bounds)search.Bounds=position;
        return true;
    }

    internal static Rectangle? FindSearchWindowPlacement(Rectangle settings,Rectangle target,Rectangle[] workAreas,Size minimum)
    {
        if(!settings.IntersectsWith(target))return settings;

        // Each region fits an entire settings window without covering the result.
        var candidates=new List<Rectangle>();
        void Add(Rectangle region)
        {
            if(region.Width<minimum.Width||region.Height<minimum.Height)return;
            int width=Math.Min(settings.Width,region.Width),height=Math.Min(settings.Height,region.Height);
            int x=Math.Clamp(settings.X,region.Left,region.Right-width);
            int y=Math.Clamp(settings.Y,region.Top,region.Bottom-height);
            candidates.Add(new(x,y,width,height));
        }
        foreach(var work in workAreas)
        {
            if(!work.IntersectsWith(target)){Add(work);continue;}
            Add(Rectangle.FromLTRB(work.Left,work.Top,target.Left,work.Bottom));
            Add(Rectangle.FromLTRB(target.Right,work.Top,work.Right,work.Bottom));
            Add(Rectangle.FromLTRB(work.Left,work.Top,work.Right,target.Top));
            Add(Rectangle.FromLTRB(work.Left,target.Bottom,work.Right,work.Bottom));
        }
        return candidates.OrderByDescending(bounds=>(long)bounds.Width*bounds.Height)
            .ThenBy(bounds=>Math.Abs(bounds.X-settings.X)+Math.Abs(bounds.Y-settings.Y))
            .Select(bounds=>(Rectangle?)bounds).FirstOrDefault();
    }
}
