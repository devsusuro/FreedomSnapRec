namespace FreedomSnapRec;

internal sealed partial class EncoderSettingsForm
{
    readonly Panel settingsSearchField=new(){Name="settingsSearchField",BorderStyle=BorderStyle.FixedSingle,
        BackColor=SystemColors.Window,TabStop=false};
    readonly TextBox settingsSearchBox=new(){Name="settingsSearchBox",BorderStyle=BorderStyle.None};
    readonly ListBox settingsSearchResults=new(){Name="settingsSearchResults",Height=0,Visible=false,
        IntegralHeight=false,HorizontalScrollbar=true};
    List<SettingsSearchResult>? settingsSearchIndex;
    static readonly Dictionary<Control,Action> activeSettingHighlights=new();

    sealed record SettingsSearchResult(string Location,Control Anchor,string Title,TabPage? Tab=null,Action<string>? Open=null,Func<bool>? OpenMainDialog=null)
    {
        public override string ToString()=>$"{Location} → {Title}";
    }

    void InitializeSettingsSearch(Panel header)
    {
        string title=L.T("settings.search");
        settingsSearchBox.PlaceholderText=settingsSearchBox.AccessibleName=title;
        settingsSearchResults.AccessibleName=L.T("settings.searchResults");
        settingsSearchField.Controls.Add(settingsSearchBox);
        header.Controls.AddRange([settingsSearchField,settingsSearchResults]);
        settingsSearchField.Paint+=(_,e)=>
        {
            int y=(settingsSearchField.ClientSize.Height-13)/2;
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen=new Pen(SystemColors.WindowText,1.5f);
            e.Graphics.DrawEllipse(pen,5,y,8,8);
            e.Graphics.DrawLine(pen,12,y+7,16,y+11);
        };
        settingsSearchField.Click+=(_,_)=>settingsSearchBox.Focus();
        settingsSearchBox.TextChanged+=(_,_)=>UpdateSettingsSearch();
        settingsSearchResults.MouseClick+=(_,e)=>
        {
            if(e.Button==MouseButtons.Left)OpenSettingsSearchResult(settingsSearchResults.IndexFromPoint(e.Location));
        };
    }

    int PlaceSettingsSearch(Button resetTab,Button resetAll)
    {
        settingsSearchField.SetBounds(3,0,Math.Max(24,Math.Min(300,resetTab.Left-12)),Math.Max(28,settingsSearchBox.PreferredHeight+8));
        settingsSearchBox.SetBounds(23,(settingsSearchField.ClientSize.Height-settingsSearchBox.PreferredHeight)/2,
            Math.Max(1,settingsSearchField.ClientSize.Width-27),settingsSearchBox.PreferredHeight);
        int top=Math.Max(settingsSearchField.Bottom,Math.Max(resetTab.Bottom,resetAll.Bottom))+4;
        settingsSearchResults.SetBounds(3,top,settingsSearchField.Parent!.ClientSize.Width-6,settingsSearchResults.Height);
        return top+(settingsSearchResults.Items.Count==0?0:settingsSearchResults.Height+4);
    }

    internal static IEnumerable<Control> SearchControls(Control parent)
    {
        foreach(Control child in parent.Controls)
        {
            yield return child;
            foreach(var descendant in SearchControls(child))yield return descendant;
        }
    }

    static string SearchTitle(Control control)=>SearchTitle(control.Text);
    internal static string SearchTitle(string text)=>string.Join(" ",text.Split((char[]?)null,
        StringSplitOptions.RemoveEmptyEntries)).TrimStart('ㄴ','└',' ');

    List<SettingsSearchResult> BuildSettingsSearchIndex()
    {
        var entries=new List<SettingsSearchResult>();
        foreach(TabPage tab in Tabs.TabPages)
        foreach(var control in SearchControls(tab))
        {
            if(control is not (Label or ButtonBase or GroupBox))continue;
            var title=SearchTitle(control);
            if(title.Length<2||!title.Any(char.IsLetter)||title is "px" or "ms" or "pt" or "MB")continue;
            entries.Add(new(tab.Text,control,title,tab));
        }

        void AddChildSettings(TabPage tab,Control opener,Form dialog,Action<string> open)
        {
            foreach(var label in SearchControls(dialog).OfType<Label>())
            {
                var title=SearchTitle(label);
                if(title.Length<2||!title.Any(char.IsLetter)||title is "px" or "ms"||title.EndsWith(".ini",StringComparison.OrdinalIgnoreCase))continue;
                entries.Add(new($"{tab.Text} → {SearchTitle(opener)}",opener,title,tab,open));
            }
        }
        for(int i=0;i<3;i++)
        {
            int button=i;
            var opener=MouseEditor.Controls.Find("clickSettings"+button,true).Single();
            using var dialog=new MouseClickSettingsForm(L.T("mouse.button."+button),new MouseEffectOptions().Click(button));
            AddChildSettings(mousePage,opener,dialog,target=>MouseEditor.OpenClickSettings(button,target));
        }
        var themeEditor=AppearancePage.Controls.Find("editSelectedTheme",true).Single();
        using(var dialog=new ThemeButtonEditor(AppTheme.Default))
            AddChildSettings(AppearancePage,themeEditor,dialog,target=>EditTheme(searchTarget:target));

        return entries.DistinctBy(entry=>entry.ToString(),StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    void UpdateSettingsSearch()
    {
        string query=settingsSearchBox.Text.Trim();
        string[] words=query.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        settingsSearchResults.BeginUpdate();
        try
        {
            settingsSearchResults.Items.Clear();
            if(words.Length>0)
            {
                CompleteSettingsFromUi();if(!settingsReady)return;
                static bool Contains(string text,string word)=>text.Contains(word,StringComparison.CurrentCultureIgnoreCase);
                settingsSearchIndex??=BuildSettingsSearchIndex();
                var mainEntries=Owner is MainForm main
                    ?main.SearchableMainSettings().Select(entry=>new SettingsSearchResult(L.T("settings.searchMain"),entry.Target,entry.Title))
                        .Concat(main.SearchableEncodingOptions(this).Select(entry=>new SettingsSearchResult(entry.Group,entry.Button,entry.Title,OpenMainDialog:entry.Open)))
                    :Enumerable.Empty<SettingsSearchResult>();
                var matches=settingsSearchIndex.Concat(mainEntries)
                    .DistinctBy(entry=>entry.ToString(),StringComparer.CurrentCultureIgnoreCase)
                    .Where(entry=>words.All(word=>Contains(entry.ToString(),word)))
                    .OrderByDescending(entry=>entry.Title.Equals(query,StringComparison.CurrentCultureIgnoreCase))
                    .ThenByDescending(entry=>words.All(word=>Contains(entry.Title,word)))
                    .ToArray();
                settingsSearchResults.Items.AddRange(matches);
                if(matches.Length==0)settingsSearchResults.Items.Add(L.T("settings.searchEmpty"));
                settingsSearchResults.HorizontalExtent=settingsSearchResults.Items.Cast<object>()
                    .Max(item=>TextRenderer.MeasureText(item.ToString(),settingsSearchResults.Font).Width)+12;
                if(matches.Length>0)settingsSearchResults.SelectedIndex=0;
            }
            int horizontalBar=settingsSearchResults.HorizontalExtent>settingsSearchResults.ClientSize.Width-SystemInformation.VerticalScrollBarWidth
                ?SystemInformation.HorizontalScrollBarHeight:0;
            settingsSearchResults.Height=settingsSearchResults.Items.Count==0?0:
                Math.Min(5,settingsSearchResults.Items.Count)*settingsSearchResults.ItemHeight+horizontalBar+4;
            settingsSearchResults.Visible=settingsSearchResults.Items.Count>0;
        }
        finally{settingsSearchResults.EndUpdate();}
    }

    bool ScrollSettingsSearchResults(int delta)
    {
        if(!settingsSearchResults.Visible||!settingsSearchResults.RectangleToScreen(settingsSearchResults.ClientRectangle).Contains(Cursor.Position))
            return false;
        int lines=SystemInformation.MouseWheelScrollLines;
        if(lines<0)lines=5;
        settingsSearchResults.TopIndex=Math.Clamp(settingsSearchResults.TopIndex-delta*lines/120,0,settingsSearchResults.Items.Count-1);
        return true;
    }

    bool HandleSettingsSearchKey(Keys key)
    {
        if(!settingsSearchBox.Focused&&!settingsSearchResults.Focused)return false;
        if(key==Keys.Enter)
        {
            OpenSettingsSearchResult(settingsSearchResults.SelectedIndex);
            return true;
        }
        if(key==Keys.Escape&&settingsSearchBox.TextLength>0)
        {
            settingsSearchBox.Focus();
            settingsSearchBox.Clear();
            return true;
        }
        if(settingsSearchBox.Focused&&(key is Keys.Up or Keys.Down)&&settingsSearchResults.SelectedIndex>=0)
        {
            settingsSearchResults.SelectedIndex=Math.Clamp(settingsSearchResults.SelectedIndex+(key==Keys.Down?1:-1),
                0,settingsSearchResults.Items.Count-1);
            return true;
        }
        return false;
    }

    void OpenSettingsSearchResult(int index)
    {
        if(index<0||settingsSearchResults.Items[index] is not SettingsSearchResult target)return;
        if(target.Tab is null)
        {
            bool revealed=target.OpenMainDialog?.Invoke()??
                (Owner is MainForm main&&main.RevealMainSetting(target.Anchor,this,target.Title));
            if(revealed&&!IsDisposed&&!Disposing)settingsSearchBox.Clear();
            return;
        }
        settingsSearchBox.Clear();
        Tabs.SelectedTab=target.Tab;
        Tabs.Focus();
        BeginInvoke(()=>
        {
            if(IsDisposed||Tabs.SelectedTab!=target.Tab)return;
            if(ScreenshotFormat.SelectedItem?.ToString()!="JPG"&&jpegRows.Any(row=>row==target.Anchor||row.Contains(target.Anchor)))
            {
                RevealSearchSetting(ScreenshotFormat.Parent!.Controls.OfType<RadioButton>().First(b=>b.Text=="JPG"));
                HelpService.ShowText(this,target.Title,L.T("jpeg.chooseJpg"));
                return;
            }
            RevealSearchSetting(target.Anchor);
            target.Open?.Invoke(target.Title);
        });
    }

    internal static void RevealSearchSettingOnShown(Form dialog,string title)
    {
        dialog.Shown+=(_,_)=>dialog.BeginInvoke(()=>
        {
            var target=SearchControls(dialog).OfType<Label>().FirstOrDefault(label=>SearchTitle(label)==title);
            if(target is not null)RevealSearchSetting(target);
        });
    }

    internal static void RevealEncodingSearchResult(Form dialog,string title)
    {
        void Reveal()
        {
            if(dialog.IsDisposed||!dialog.Visible)return;
            var target=SearchControls(dialog).FirstOrDefault(control=>control.Visible&&
                (control is Label or CheckBox or RadioButton?SearchTitle(control)==title:
                control.Name=="qpSearchSlider"&&title==L.T("settings.searchQpSlider")));
            if(target is null)return;
            RevealSearchSetting(target);

            // Some encoder checks populate the options after the window has opened.
            var editor=target is Label?target.Parent?.Controls.Cast<Control>()
                .FirstOrDefault(control=>control is ComboBox or NumericUpDown or TrackBar or CheckBox):null;
            if(editor is not {Enabled:false})return;
            void WhenReady(object? sender,EventArgs e)
            {
                if(!editor.Enabled)return;
                editor.EnabledChanged-=WhenReady;
                if(dialog.Visible&&!dialog.IsDisposed)RevealSearchSetting(target);
            }
            editor.EnabledChanged+=WhenReady;
        }
        if(dialog.Visible)dialog.BeginInvoke(Reveal);
        else dialog.Shown+=(_,_)=>dialog.BeginInvoke(Reveal);
    }

    internal static void RevealSearchSetting(Control target)
    {
        for(var ancestor=target.Parent;ancestor is not null;ancestor=ancestor.Parent)
            if(ancestor is ScrollableControl {AutoScroll:true} scroll)scroll.ScrollControlIntoView(target);

        HighlightSearchSetting(target);
    }
    internal static void HighlightSearchSetting(Control target)
    {
        if(target.IsDisposed||target.Disposing)return;
        if(activeSettingHighlights.TryGetValue(target,out var finishPrevious))finishPrevious();
        var oldBackground=target.BackColor;
        var oldText=target.ForeColor;
        var button=target as ButtonBase;
        bool visualStyle=button?.UseVisualStyleBackColor==true;
        var timer=new System.Windows.Forms.Timer{Interval=250};
        int phase=0;
        void SetHighlight(bool enabled)
        {
            target.BackColor=enabled?SystemColors.Info:oldBackground;
            target.ForeColor=enabled?SystemColors.InfoText:oldText;
            if(button is not null)button.UseVisualStyleBackColor=!enabled&&visualStyle;
        }
        void Stop()
        {
            timer.Dispose();
            target.Disposed-=TargetDisposed;
            activeSettingHighlights.Remove(target);
        }
        void TargetDisposed(object? sender,EventArgs args)=>Stop();
        void Finish()
        {
            Stop();
            SetHighlight(false);
        }
        activeSettingHighlights.Add(target,Finish);
        target.Disposed+=TargetDisposed;
        timer.Tick+=(_,_) =>
        {
            phase++;
            if(phase==3)Finish();
            else SetHighlight(phase==2);
        };
        SetHighlight(true);
        if(!target.IsDisposed)timer.Start();
    }
}
