namespace FreedomSnapRec;
internal sealed class ThemeButtonEditor:Form
{
    readonly Dictionary<string,AreaColorSwatch> swatches=new();
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal TrialButtonColors Result{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal ComboBoxColors ComboResult{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal ThemeControlColors ControlResult{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal ToolbarColors ToolbarResult{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal string NewFileName{get;private set;}="";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal CaptureButtonColors CaptureResult{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal string NewThemeName{get;private set;}="";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal Color? BackgroundResult{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal Color SeparatorResult{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal TitleBarColors TitleBarResult{get;private set;}
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] internal string NewEnglishThemeName{get;private set;}="";
    internal ThemeButtonEditor(AppTheme theme,bool createNew=false)
    {
        TitleBarResult=theme.TitleBar;Result=theme.StartMinimizedButton;ComboResult=theme.ComboColors;ControlResult=theme.ControlColors;ToolbarResult=theme.TopButtons;CaptureResult=theme.CaptureButtons;
        Text=L.T(createNew?"theme.newTitle":"theme.editTitle",theme.Name);Font=new Font("맑은 고딕",11);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;MinimizeBox=false;MaximizeBox=false;ClientSize=new(780,700);MinimumSize=new Size(780,480);
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(16)};Controls.Add(body);
        TextBox? file=null;
        string korean=string.IsNullOrWhiteSpace(theme.KoreanName)?theme.Name:theme.KoreanName;
        string english=string.IsNullOrWhiteSpace(theme.EnglishName)?Path.GetFileNameWithoutExtension(theme.FileName):theme.EnglishName;
        var koreanTitle=new TextBox{Name="themeKoreanName",Width=300,Text=korean+(createNew?" 복사":"")};
        var englishTitle=new TextBox{Name="themeEnglishName",Width=300,Text=english+(createNew?" copy":"")};
        void Input(string key,TextBox input)
        {
            var row=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
            row.Controls.Add(new Label{Text=L.T(key),Width=180,Height=32,TextAlign=ContentAlignment.MiddleLeft});
            row.Controls.Add(input);body.Controls.Add(row);
        }
        if(createNew)
        {
            file=new TextBox{Width=300,Text=Path.GetFileNameWithoutExtension(theme.FileName)+"_copy.ini"};
            Input("theme.newFileName",file);
        }
        else body.Controls.Add(new Label{Text=theme.FileName,AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,3,3,10)});
        Input("theme.koreanName",koreanTitle);Input("theme.englishName",englishTitle);
        void Group(string heading,string prefix,string labelPrefix,Dictionary<string,string> entries,(string,string?)[] rows)
        {
            body.Controls.Add(new Label{Text=L.T(heading),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,10,3,3)});
            var table=new TableLayoutPanel{Width=724,Height=rows.Length*44,ColumnCount=3,RowCount=rows.Length,Margin=Padding.Empty,Padding=Padding.Empty,GrowStyle=TableLayoutPanelGrowStyle.FixedSize};
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,350));table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,24));table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,350));
            Control Cell(string key)
            {
                string label=L.T(labelPrefix+key);var cell=new FlowLayoutPanel{Width=350,Height=44,WrapContents=false,Margin=Padding.Empty};cell.Controls.Add(new Label{Text=label,Width=180,Height=40,Margin=new Padding(3,1,3,1),TextAlign=ContentAlignment.MiddleLeft});
                var swatch=new AreaColorSwatch{DisplayRgb=true,Value=ThemeFiles.ParseColor(entries[key])!.Value,Size=new Size(150,34),AccessibleName=label};swatches.Add(prefix+key,swatch);cell.Controls.Add(swatch);return cell;
            }
            for(int i=0;i<rows.Length;i++){table.RowStyles.Add(new RowStyle(SizeType.Absolute,44));table.Controls.Add(Cell(rows[i].Item1),0,i);if(rows[i].Item2 is string key)table.Controls.Add(Cell(key),2,i);}body.Controls.Add(table);
        }
        Group("theme.mainHeading","Main.","theme.mainColor.",new Dictionary<string,string>{{"Background",AreaBorderColors.Hex(theme.Background??SystemColors.Control)},{"Separator",AreaBorderColors.Hex(theme.SeparatorColor)}},[("Background","Separator")]);
        Group("theme.titleBarHeading","TitleBar.","theme.titleBarColor.",theme.TitleBar.Entries(),[("Background","Text")]);
        Group("theme.buttonHeading","","theme.buttonColor.",Result.Entries(),[("Shadow","DisabledShadow"),("OffBackground","OffText"),("OnBackground","OnText"),("DisabledBackground","DisabledText"),("Border","DisabledBorder")]);
        Group("theme.comboHeading","Combo.","theme.comboColor.",ComboResult.Entries(),[("Background","Text"),("DisabledBackground","DisabledText"),("ListBackground","ListText"),("SelectionBackground","SelectionText")]);
        Group("theme.controlHeading","Control.","theme.controlColor.",ControlResult.Entries(),[("TabBackground","TabText"),("SelectedTabBackground","SelectedTabText"),("PageBackground","UnassignedHotkeyText"),("InputBackground","InputText"),("DisabledInputBackground","DisabledInputText")]);
        Group("theme.toolbarHeading","Toolbar.","theme.toolbarColor.",ToolbarResult.Entries(),[("OffBackground","OffText"),("OnBackground","OnText"),("DisabledBackground","DisabledText")]);
        Group("theme.recordHeading","Capture.","theme.captureColor.",CaptureResult.Entries(),[("RecordReadyBackground","RecordReadyText"),("RecordActiveBackground","RecordActiveText"),("RecordDisabledBackground","RecordDisabledText")]);
        Group("theme.screenshotHeading","Capture.","theme.captureColor.",CaptureResult.Entries(),[("ScreenshotBackground","ScreenshotInk"),("ScreenshotDisabledBackground","ScreenshotDisabledInk")]);
        Group("theme.helpHeading","Control.","theme.controlColor.",ControlResult.Entries(),[("HelpBackground",null)]);
        var notice=new Label{Text=L.T("theme.controlInfo"),Font=Font,Width=724,AutoSize=false,TextAlign=ContentAlignment.TopLeft,Dock=DockStyle.Fill};
        var noticePanel=new Panel{Width=724,Height=notice.GetPreferredSize(new Size(724,0)).Height+Font.Height,Margin=new Padding(3,10,3,3)};noticePanel.Controls.Add(notice);body.Controls.Add(noticePanel);
        var footer=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=56,FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(12,6,12,6)};
        var cancel=new Button{Text=L.T("settings.cancel"),DialogResult=DialogResult.Cancel,AutoSize=true,MinimumSize=new Size(100,34)};var save=new Button{Text=L.T("theme.editSave"),AutoSize=true,MinimumSize=new Size(130,34)};
        save.Click+=(_,_)=>
        {
            try
            {
                NewThemeName=ThemeFiles.ValidateThemeName(koreanTitle.Text);NewEnglishThemeName=ThemeFiles.ValidateThemeName(englishTitle.Text);
                if(createNew){NewFileName=ThemeFiles.ValidateNewThemeFileName(file!.Text);if(File.Exists(Path.Combine(ThemeFiles.DirectoryPath,NewFileName)))throw new IOException(L.T("theme.newExists"));}
                string? Read(string prefix,string key)=>AreaBorderColors.Hex(swatches[prefix+key].Value);
                var background=swatches["Main.Background"].Value;
                BackgroundResult=theme.Background is null&&background.ToArgb()==SystemColors.Control.ToArgb()?null:background;
                SeparatorResult=swatches["Main.Separator"].Value;TitleBarResult=new(swatches["TitleBar.Background"].Value,swatches["TitleBar.Text"].Value);
                Result=TrialButtonColors.Read(key=>Read("",key));ComboResult=ComboBoxColors.Read(key=>Read("Combo.",key));ControlResult=ThemeControlColors.Read(key=>Read("Control.",key));ToolbarResult=ToolbarColors.Read(key=>key=="UseOriginalColors"?null:Read("Toolbar.",key));ToolbarResult=ToolbarResult with{UseOriginal=theme.TopButtons.UseOriginal&&ToolbarResult.Entries().All(entry=>theme.TopButtons.Entries()[entry.Key]==entry.Value)};CaptureResult=CaptureButtonColors.Read(key=>Read("Capture.",key));DialogResult=DialogResult.OK;
            }
            catch(Exception error)when(error is ArgumentException or IOException or UnauthorizedAccessException){HelpService.ShowText(this,L.T("ui.119"),error.Message);}
        };
        footer.Controls.Add(cancel);footer.Controls.Add(new Panel{Width=100,Height=1});footer.Controls.Add(save);Controls.Add(footer);AcceptButton=save;CancelButton=cancel;
        var styler=new ThemeStyler(this);styler.ApplySettingsDefaults();
    }
}
