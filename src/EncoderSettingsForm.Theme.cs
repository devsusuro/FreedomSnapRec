using System.Diagnostics;
namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly ComboBox ThemeChoice=new AppComboBox{Width=250,DropDownStyle=ComboBoxStyle.DropDownList};
    internal readonly RadioButton ButtonStyleNative=new(){Appearance=Appearance.Button,AutoSize=true,MinimumSize=new Size(80,32),TextAlign=ContentAlignment.MiddleCenter},ButtonStyleRaised=new(){Appearance=Appearance.Button,AutoSize=true,MinimumSize=new Size(80,32),TextAlign=ContentAlignment.MiddleCenter};
    internal readonly CheckBox ThemeTitleBar=new(){AutoSize=true,Name="themeTitleBar"};
    FlowLayoutPanel buttonStyleRow=null!;
    Button deleteTheme=null!;
    internal event Action<AppTheme,bool,bool>? ThemePreviewRequested;
    internal TabPage AppearancePage=null!;
    ThemeStyler? themeStyler;
    internal string SelectedThemeFile => (ThemeChoice.SelectedItem as AppTheme)?.FileName??"00_Default.ini";
    void InitializeThemeSettings(TabPage page,Task<IReadOnlyList<AppTheme>> preparedThemes)
    {
        AppearancePage=page;var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(16)};page.Controls.Add(panel);
        buttonStyleRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=Padding.Empty};
        buttonStyleRow.Controls.Add(new Label{Text=L.T("theme.buttonStyle"),AutoSize=true,Margin=new Padding(0,7,8,0)});
        ButtonStyleNative.Text=L.T("theme.buttonStyle.native");ButtonStyleRaised.Text=L.T("theme.buttonStyle.raised");buttonStyleRow.Controls.AddRange([ButtonStyleNative,ButtonStyleRaised]);panel.Controls.Add(buttonStyleRow);
        ThemeTitleBar.Text=L.T("theme.titleBar");ThemeTitleBar.Checked=settings.ThemeTitleBar;panel.Controls.Add(ThemeTitleBar);ThemeTitleBar.CheckedChanged+=(_,_)=>NotifyThemePreview();
        ButtonStyleRaised.Checked=settings.CustomButtonDrawing;ButtonStyleNative.Checked=!settings.CustomButtonDrawing;
        void StyleChanged()=>NotifyThemePreview();
        ButtonStyleNative.CheckedChanged+=(_,_)=>{if(ButtonStyleNative.Checked)StyleChanged();};ButtonStyleRaised.CheckedChanged+=(_,_)=>{if(ButtonStyleRaised.Checked)StyleChanged();};
        AppButtonDrawing.SetDrawingMode(this,false);
        panel.Controls.Add(new Label{Text=L.T("theme.heading"),AutoSize=true,Font=new Font(Font,FontStyle.Bold)});
        var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false,Margin=new Padding(3,12,3,6)};row.Controls.Add(new Label{Text=L.T("theme.select"),AutoSize=true,Margin=new Padding(3,6,12,3)});row.Controls.Add(ThemeChoice);var edit=new Button{Name="editSelectedTheme",Text=L.T("theme.edit"),AutoSize=true};edit.Click+=(_,_)=>EditTheme();row.Controls.Add(edit);var create=new Button{Text=L.T("theme.newEdit"),AutoSize=true};create.Click+=(_,_)=>EditTheme(true);row.Controls.Add(create);panel.Controls.Add(row);
        var buttons=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        Button Button(string key,Action action){var b=new Button{Text=L.T(key),AutoSize=true};b.Click+=(_,_)=>{try{action();}catch(Exception error){HelpService.ShowText(this,L.T("ui.119"),error.Message);}};buttons.Controls.Add(b);return b;}
        Button("theme.reset",RestoreDefaultTheme);Button("theme.reload",()=>ReloadThemes(SelectedThemeFile));deleteTheme=Button("theme.delete",DeleteSelectedTheme);var folder=Button("theme.openFolder",()=>{Directory.CreateDirectory(ThemeFiles.DirectoryPath);Process.Start(new ProcessStartInfo(ThemeFiles.DirectoryPath){UseShellExecute=true});});
        buttons.Controls.Remove(folder);
        var themeActions=new Panel{Width=620,Height=Math.Max(36,folder.PreferredSize.Height+6),Margin=buttons.Margin};
        themeActions.Controls.Add(buttons);themeActions.Controls.Add(folder);
        buttons.Location=Point.Empty;buttons.Margin=Padding.Empty;
        void AlignFolder()=>folder.Location=new Point(create.Left+row.Left-themeActions.Left,3);
        panel.Controls.Add(themeActions);row.Layout+=(_,_)=>AlignFolder();themeActions.Layout+=(_,_)=>AlignFolder();AlignFolder();
        panel.Controls.Add(new Label{Text=L.T("theme.description"),AutoSize=true,MaximumSize=new Size(540,0),Margin=new Padding(3,16,3,3)});
        InitializeAreaColors(panel);ThemeChoice.SelectedIndexChanged+=(_,_)=>PreviewTheme();
        if(preparedThemes.IsCompletedSuccessfully)ApplyPreparedThemes(preparedThemes.Result,settings.ThemeFile);
        else
        {
            // The current theme is already part of the settings snapshot; don't wait for disk enumeration.
            ThemeChoice.Items.Add(ThemeFiles.Read(settings.ThemeFile));SelectTheme(settings.ThemeFile);PreviewTheme();
            async Task ApplyWhenReady()
            {
                try{var themes=await preparedThemes;if(!IsDisposed)ApplyPreparedThemes(themes,SelectedThemeFile);}
                catch(Exception error){System.Diagnostics.Debug.WriteLine(error);}
            }
            if(Visible)_ = ApplyWhenReady();else Shown+=async(_,_)=>await ApplyWhenReady();
        }
        Tabs.SelectedIndexChanged+=(_,_)=>RevealMainForThemePreview();
        Shown+=(_,_)=>RevealMainForThemePreview();
    }
    internal void SelectTheme(string name)
    {
        ThemeChoice.SelectedItem=ThemeChoice.Items.Cast<AppTheme>().FirstOrDefault(t=>t.FileName.Equals(name,StringComparison.OrdinalIgnoreCase))??ThemeChoice.Items[0];
    }
    void ReloadThemes(string selected)
    {
        ApplyPreparedThemes(ThemeFiles.List(),selected);
    }
    void ApplyPreparedThemes(IReadOnlyList<AppTheme> themes,string selected)
    {
        ThemeChoice.BeginUpdate();try{ThemeChoice.Items.Clear();ThemeChoice.Items.AddRange(themes.Cast<object>().ToArray());SelectTheme(selected);}finally{ThemeChoice.EndUpdate();}PreviewTheme();
    }
    void PreviewTheme()
    {
        var theme=ThemeChoice.SelectedItem as AppTheme??ThemeFiles.Read("00_Default.ini");
        deleteTheme.Enabled=!ThemeFiles.IsPreservedTheme(theme.FileName);
        if(AreaColorChoices.Count==4)LoadAreaColors(theme.AreaColors);else NotifyThemePreview();
    }
    void DeleteSelectedTheme()
    {
        var theme=(AppTheme)ThemeChoice.SelectedItem!;
        if(ThemeFiles.IsPreservedTheme(theme.FileName))return;
        if(!HelpService.Confirm(this,L.T("theme.delete"),L.T("theme.deleteConfirm",theme.FileName,theme.Name)))return;
        var previous=(settings.ThemeFile,settings.CaptureBorderColors);
        var restore=ThemeFiles.DeleteTheme(theme.FileName);
        try
        {
            // Deleting a theme that is only previewed must not change the active theme.
            if(theme.FileName.Equals(settings.ThemeFile,StringComparison.OrdinalIgnoreCase)){settings.ThemeFile="00_Default.ini";settings.CaptureBorderColors=ThemeFiles.Read("00_Default.ini").AreaColors;}
            ReloadThemes(settings.ThemeFile);
        }
        catch
        {
            (settings.ThemeFile,settings.CaptureBorderColors)=previous;
            restore();ReloadThemes(theme.FileName);throw;
        }
    }
    void RestoreDefaultTheme()
    {
        Action? rollback=null;
        try{rollback=ThemeFiles.RestoreDefault();themeStyler?.ApplySettingsDefaults();ReloadThemes("00_Default.ini");rollback=null;}
        catch{rollback?.Invoke();throw;}
    }
    void EditTheme(bool createNew=false,string? searchTarget=null)
    {
        string name=SelectedThemeFile;var areaDraft=ReadAreaColors();using var dialog=new ThemeButtonEditor(ThemeFiles.Read(name),createNew);
        if(searchTarget is not null)RevealSearchSettingOnShown(dialog,searchTarget);
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        Action? rollback=null;try{if(createNew){rollback=ThemeFiles.CreateTheme(dialog.NewFileName,dialog.NewThemeName,ThemeFiles.Read(name),dialog.Result,dialog.ComboResult,dialog.ControlResult,dialog.ToolbarResult,captureColors:dialog.CaptureResult,background:dialog.BackgroundResult,separator:dialog.SeparatorResult,englishTitle:dialog.NewEnglishThemeName,titleBar:dialog.TitleBarResult);name=dialog.NewFileName;}else rollback=ThemeFiles.SaveButtonColors(name,dialog.Result,comboColors:dialog.ComboResult,controlColors:dialog.ControlResult,toolbarColors:dialog.ToolbarResult,captureColors:dialog.CaptureResult,background:dialog.BackgroundResult,separator:dialog.SeparatorResult,title:dialog.NewThemeName,englishTitle:dialog.NewEnglishThemeName,titleBar:dialog.TitleBarResult);ReloadThemes(name);LoadAreaColors(areaDraft);rollback=null;}
        catch(Exception error){try{rollback?.Invoke();}finally{HelpService.ShowText(this,L.T("ui.119"),error.Message);}}
    }
    void NotifyThemePreview()
    {
        if(ThemePreviewRequested is null||loadingAreaColors)return;
        var theme=ThemeChoice.SelectedItem as AppTheme??ThemeFiles.Read("00_Default.ini");
        if(AreaColorChoices.Count==4)theme=theme with{AreaColors=ReadAreaColors()};
        ThemePreviewRequested.Invoke(theme,ButtonStyleRaised.Checked,ThemeTitleBar.Checked);
    }
    void InitializeSettingsTheme(){themeStyler=new(this);themeStyler.ApplySettingsDefaults();PreviewTheme();}
}
