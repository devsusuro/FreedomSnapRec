namespace FreedomSnapRec;
internal sealed partial class EncoderSettingsForm
{
    internal readonly TextBox RecordingPrefix=new(){Width=84,MaxLength=64},ScreenshotPrefix=new(){Width=84,MaxLength=64};
    internal readonly ComboBox RecordingDateFormat=new AppComboBox(){Width=158,DropDownWidth=196,DropDownStyle=ComboBoxStyle.DropDownList},ScreenshotDateFormat=new AppComboBox(){Width=158,DropDownWidth=196,DropDownStyle=ComboBoxStyle.DropDownList};
    internal readonly LiveNumericUpDown RecordingDigits=new(){Minimum=3,Maximum=6,Width=70,ClampBelowMinimum=true},ScreenshotDigits=new(){Minimum=3,Maximum=6,Width=70,ClampBelowMinimum=true};
    internal readonly Label RecordingNamePreview=new(){AutoSize=true,MaximumSize=new Size(400,0)},ScreenshotNamePreview=new(){AutoSize=true,MaximumSize=new Size(400,0)};
    internal readonly CheckBox CollisionOnly=new(){AutoSize=true,MaximumSize=new Size(550,0)};
    internal readonly CheckBox IncreaseFileNumber=new(){AutoSize=true};
    internal readonly TextBox NextFileNumber=new(){Width=65,MaxLength=FileNumberSequence.MaxDigits,Text="1",TextAlign=HorizontalAlignment.Right};
    internal readonly TextBox RecordingSeparator=new(){Width=70,MaxLength=64},ScreenshotSeparator=new(){Width=70,MaxLength=64};
    bool fileNumberEdited,updatingFileNumber;
    internal readonly TextBox WebcamSuffix=new(){Width=220,MaxLength=64};
    internal readonly Label WebcamNamePreview=new(){AutoSize=true,MaximumSize=new Size(400,0),Margin=new Padding(180,3,3,3)};
    internal sealed class KindNameEditor
    {
        internal readonly CheckBox UseBase=new(){AutoSize=true};
        internal readonly TextBox Prefix=new(){Width=84,MaxLength=64};
        internal readonly TextBox Separator=new(){Width=70,MaxLength=64};
        internal readonly ComboBox DateFormat=new AppComboBox{Width=158,DropDownWidth=196,DropDownStyle=ComboBoxStyle.DropDownList};
        internal readonly LiveNumericUpDown Digits=new(){Minimum=3,Maximum=6,Width=70,ClampBelowMinimum=true};
        internal readonly Label Preview=new(){AutoSize=true,MaximumSize=new Size(400,0)};
        internal CaptureNameRule Read()=>new(Prefix.Text,DateFormat.SelectedItem?.ToString()??OutputNames.DefaultDateFormat,(int)Digits.Value,UseBase.Checked,Separator.Text);
        internal void Load(CaptureNameRule rule){Prefix.Text=rule.Prefix;Separator.Text=rule.Separator;DateFormat.SelectedItem=rule.DateFormat;Digits.Value=rule.Digits;UseBase.Checked=rule.UseBase;Enable();}
        internal void Enable(){Prefix.Enabled=DateFormat.Enabled=Digits.Enabled=Separator.Enabled=!UseBase.Checked;}
    }
    internal readonly Dictionary<CaptureNameKind,KindNameEditor> NameEditors=new();
    bool nameSettingsReady;
    readonly Label fileNamesApplied=new(){AutoSize=false,Width=320,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(12,7,0,0)};
    string? recordingNameExtension;

    internal void UpdateRecordingNameExtension(string extension)
    {
        if(recordingNameExtension==extension)return;
        recordingNameExtension=extension;
        RefreshEstimate();
    }
    internal readonly record struct NameOptions(string RecordingPrefix,string ScreenshotPrefix,string RecordingFormat,string ScreenshotFormat,int RecordingDigits,int ScreenshotDigits,bool CollisionOnly,string WebcamSuffix,string Profiles,string RecordingSeparator,string ScreenshotSeparator,bool Increasing)
    {
        internal static NameOptions From(Settings s)=>new(s.RecordingPrefix,s.ScreenshotPrefix,s.RecordingDateFormat,s.ScreenshotDateFormat,s.RecordingNumberDigits,s.ScreenshotNumberDigits,s.SequenceOnCollisionOnly,s.WebcamSuffix,s.FileNameProfiles,s.RecordingNumberSeparator,s.ScreenshotNumberSeparator,s.UseIncreasingFileNumber);
        internal void Apply(Settings s)
        {
            OutputNames.Validate(RecordingPrefix,RecordingFormat,RecordingDigits);OutputNames.Validate(ScreenshotPrefix,ScreenshotFormat,ScreenshotDigits);
            if(!OutputNames.ValidPrefix(WebcamSuffix)||!OutputNames.ValidPrefix(RecordingSeparator)||!OutputNames.ValidPrefix(ScreenshotSeparator))throw new ArgumentException(L.T("names.invalid"));
            string profiles=CaptureFileNames.Write(CaptureFileNames.Read(Profiles));
            s.WebcamSuffix=WebcamSuffix;s.FileNameProfiles=profiles;
            s.RecordingPrefix=RecordingPrefix;s.ScreenshotPrefix=ScreenshotPrefix;s.RecordingDateFormat=RecordingFormat;s.ScreenshotDateFormat=ScreenshotFormat;s.RecordingNumberDigits=RecordingDigits;s.ScreenshotNumberDigits=ScreenshotDigits;s.SequenceOnCollisionOnly=CollisionOnly;s.UseIncreasingFileNumber=Increasing;
            s.RecordingNumberSeparator=RecordingSeparator;s.ScreenshotNumberSeparator=ScreenshotSeparator;
        }
    }
    internal readonly record struct FileNameDraft(NameOptions Options,FileNumberSequence Numbers)
    {
        internal static FileNameDraft Current(Settings s)=>new(NameOptions.From(s),s.FileNumbers);
        internal void Apply(Settings s){Options.Apply(s);s.FileNumbers=Numbers;}
    }
    internal FileNameDraft? ReadFileNameDraft()
    {
        if(!nameSettingsReady||IsDisposed||Disposing||!Visible)return null;
        var options=ReadNameOptions();
        var current=NameOptions.From(settings);
        current=current with{Profiles=CaptureFileNames.Write(CaptureFileNames.Read(current.Profiles))};
        var numbers=settings.FileNumbers;
        if(fileNumberEdited)
        {
            string text=NextFileNumber.Text;
            if(!FileNumberSequence.TryParse(text,out _))
            {
                if(options.Increasing)throw new ArgumentException(L.T("names.startNumberInvalid"));
            }
            else if(text!=numbers.NextText)
            {
                numbers=new FileNumberSequence();
                numbers.SetStart(text);
            }
        }
        if(options==current&&ReferenceEquals(numbers,settings.FileNumbers))return null;
        if(UpdateNamePreviews() is {} error)throw new ArgumentException(error);
        return new FileNameDraft(options,numbers);
    }
    internal void FileNamesApplied()
    {
        fileNumberEdited=false;
        fileNamesApplied.Text=L.T("names.useCurrent");
        RefreshLiveFileNumber();
    }

    void FileNameControlChanged()
    {
        if(!updatingFileNumber)fileNamesApplied.Text="";
        RefreshEstimate();
    }
    NameOptions ReadNameOptions()
    {
        RecordingDigits.CommitEdit();
        ScreenshotDigits.CommitEdit();
        foreach(var editor in NameEditors.Values)editor.Digits.CommitEdit();
        Dictionary<CaptureNameKind,CaptureNameRule>? savedRules=null;
        var rules=NameEditors.ToDictionary(pair=>pair.Key,pair=>
        {
            var rule=pair.Value.Read();
            if(!rule.UseBase)return rule;
            try{rule.Validate();return rule;}
            catch(ArgumentException)
            {
                savedRules??=CaptureFileNames.Read(settings.FileNameProfiles);
                return savedRules[pair.Key] with{UseBase=true};
            }
        });
        return new(RecordingPrefix.Text,ScreenshotPrefix.Text,RecordingDateFormat.SelectedItem!.ToString()!,ScreenshotDateFormat.SelectedItem!.ToString()!,(int)RecordingDigits.Value,(int)ScreenshotDigits.Value,CollisionOnly.Checked,WebcamSuffix.Text,CaptureFileNames.Write(rules),RecordingSeparator.Text,ScreenshotSeparator.Text,IncreaseFileNumber.Checked);
    }
    void InitializeNameSettings(FlowLayoutPanel panel)
    {
        var heading=new FlowLayoutPanel{AutoSize=true,MaximumSize=new Size(600,0),Margin=new Padding(3,16,3,5),WrapContents=false};
        heading.Controls.Add(new Label{Text=L.T("names.title"),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,7,3,3)});help.Add(heading,"output_names",L.T("names.title"),L.T("names.summary"));
        fileNamesApplied.Height=Font.Height;heading.Controls.Add(fileNamesApplied);panel.Controls.Add(heading);
        CollisionOnly.Text=L.T("names.collisionOnly");CollisionOnly.Checked=settings.SequenceOnCollisionOnly;panel.Controls.Add(CollisionOnly);
        IncreaseFileNumber.Text=L.T("names.increasing");
        IncreaseFileNumber.Checked=settings.UseIncreasingFileNumber;
        NextFileNumber.Enabled=IncreaseFileNumber.Checked;
        NextFileNumber.Text=settings.FileNumbers.NextText;
        var numberRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
        int labelGap=TextRenderer.MeasureText("가나다라",Font,Size.Empty,TextFormatFlags.NoPadding).Width;
        var startLabel=new Label{Text=L.T("names.startNumber"),AutoSize=true,Margin=new Padding(labelGap,6,3,3)};
        numberRow.Controls.Add(IncreaseFileNumber);numberRow.Controls.Add(startLabel);numberRow.Controls.Add(NextFileNumber);panel.Controls.Add(numberRow);
        CollisionOnly.CheckedChanged+=(_,_)=>{if(CollisionOnly.Checked)IncreaseFileNumber.Checked=false;FileNameControlChanged();};
        IncreaseFileNumber.CheckedChanged+=(_,_)=>{if(IncreaseFileNumber.Checked)CollisionOnly.Checked=false;NextFileNumber.Enabled=IncreaseFileNumber.Checked;FileNameControlChanged();};
        NextFileNumber.TextChanged+=(_,_)=>{if(!updatingFileNumber)fileNumberEdited=true;FileNameControlChanged();};
        var numberTimer=new System.Windows.Forms.Timer{Interval=250};
        numberTimer.Tick+=(_,_)=>RefreshLiveFileNumber();
        panel.VisibleChanged+=(_,_)=>{numberTimer.Enabled=panel.Visible;if(panel.Visible)RefreshLiveFileNumber();};
        Disposed+=(_,_)=>numberTimer.Dispose();
        int titleWidth=Math.Max(174,TextRenderer.MeasureText(L.T("names.samePattern"),Font).Width+28);
        const TextFormatFlags headerFlags=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
        int separatorWidth=Math.Max(104,L.T("names.separator").Split('\n').Max(line=>TextRenderer.MeasureText(line.TrimEnd('\r'),Font,Size.Empty,headerFlags).Width)+12);
        int digitsWidth=Math.Max(80,TextRenderer.MeasureText(L.T("names.digits"),Font,Size.Empty,headerFlags).Width+12);
        int tableWidth=titleWidth+94+168+separatorWidth+digitsWidth;
        var table=new TableLayoutPanel{Name="fileNamePatterns",AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Width=tableWidth,MaximumSize=new Size(tableWidth,0),ColumnCount=5,RowCount=0,GrowStyle=TableLayoutPanelGrowStyle.AddRows,Margin=new Padding(3)};
        table.SuspendLayout();
        foreach(int width in new[]{titleWidth,94,168,separatorWidth,digitsWidth})table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,width));
        int Row(){int row=table.RowCount++;table.RowStyles.Add(new RowStyle(SizeType.AutoSize));return row;}
        Label Label(string text,bool bold=false,int max=168)=>new(){Text=text,AutoSize=true,MaximumSize=new Size(max,0),Margin=new Padding(3,7,3,3),Font=bold?new Font(Font,FontStyle.Bold):Font};
        void Dates(ComboBox combo){combo.FormattingEnabled=true;combo.Format+=(_,e)=>{if(e.ListItem?.ToString()=="None")e.Value=L.T("names.none");};combo.Items.AddRange(OutputNames.DateFormats);}
        int header=Row();table.Controls.Add(Label(L.T("names.prefix"),max:104),1,header);table.Controls.Add(Label(L.T("names.date"),max:200),2,header);table.Controls.Add(Label(L.T("names.separator"),max:separatorWidth-6),3,header);table.Controls.Add(Label(L.T("names.digits"),max:digitsWidth-6),4,header);
        RecordingPrefix.Text=settings.RecordingPrefix;ScreenshotPrefix.Text=settings.ScreenshotPrefix;RecordingSeparator.Text=settings.RecordingNumberSeparator;ScreenshotSeparator.Text=settings.ScreenshotNumberSeparator;Dates(RecordingDateFormat);Dates(ScreenshotDateFormat);
        RecordingDateFormat.SelectedItem=settings.RecordingDateFormat;ScreenshotDateFormat.SelectedItem=settings.ScreenshotDateFormat;RecordingDigits.Value=settings.RecordingNumberDigits;ScreenshotDigits.Value=settings.ScreenshotNumberDigits;
        void Base(string title,TextBox prefix,ComboBox date,TextBox separator,LiveNumericUpDown digits,Label preview){int row=Row();table.Controls.Add(Label(title,true),0,row);table.Controls.Add(prefix,1,row);table.Controls.Add(date,2,row);table.Controls.Add(separator,3,row);table.Controls.Add(digits,4,row);int next=Row();table.Controls.Add(preview,1,next);table.SetColumnSpan(preview,4);}
        var profiles=CaptureFileNames.Read(settings.FileNameProfiles);
        void Kind(CaptureNameKind kind){
            var edit=new KindNameEditor();NameEditors[kind]=edit;Dates(edit.DateFormat);edit.Load(profiles[kind]);edit.UseBase.Text=L.T("names.samePattern");
            int row=Row(),next=Row();table.Controls.Add(Label(L.T("names.kind."+kind),true),0,row);table.Controls.Add(edit.UseBase,0,next);table.Controls.Add(edit.Prefix,1,row);table.Controls.Add(edit.DateFormat,2,row);table.Controls.Add(edit.Separator,3,row);table.Controls.Add(edit.Digits,4,row);table.Controls.Add(edit.Preview,1,next);table.SetColumnSpan(edit.Preview,4);
            edit.UseBase.CheckedChanged+=(_,_)=>{edit.Enable();FileNameControlChanged();};edit.Prefix.TextChanged+=(_,_)=>FileNameControlChanged();edit.Separator.TextChanged+=(_,_)=>FileNameControlChanged();edit.DateFormat.SelectedIndexChanged+=(_,_)=>FileNameControlChanged();edit.Digits.ValueChanged+=(_,_)=>FileNameControlChanged();
        }
        Base(L.T("names.recording"),RecordingPrefix,RecordingDateFormat,RecordingSeparator,RecordingDigits,RecordingNamePreview);Kind(CaptureNameKind.DirectXRecording);
        int gap=Row();table.Controls.Add(new Panel{Width=1,Height=20,Margin=Padding.Empty},0,gap);
        Base(L.T("names.screenshot"),ScreenshotPrefix,ScreenshotDateFormat,ScreenshotSeparator,ScreenshotDigits,ScreenshotNamePreview);
        foreach(var kind in Enum.GetValues<CaptureNameKind>().Where(k=>k!=CaptureNameKind.DirectXRecording))Kind(kind);table.ResumeLayout(true);panel.Controls.Add(table);
        panel.Controls.Add(new Label{Name="webcamNameHeading",Text=L.T("names.webcamTitle"),AutoSize=true,Font=new Font(Font,FontStyle.Bold),Margin=new Padding(3,18,3,5)});
        var webcamRow=new FlowLayoutPanel{AutoSize=true,WrapContents=false};webcamRow.Controls.Add(new Label{Text=L.T("names.suffix"),Width=titleWidth,Height=32,TextAlign=ContentAlignment.MiddleLeft});WebcamSuffix.Text=settings.WebcamSuffix;webcamRow.Controls.Add(WebcamSuffix);panel.Controls.Add(webcamRow);WebcamNamePreview.Margin=new Padding(titleWidth+6,3,3,3);panel.Controls.Add(WebcamNamePreview);
        nameSettingsReady=true;WebcamSuffix.TextChanged+=(_,_)=>FileNameControlChanged();foreach(var box in new[]{RecordingPrefix,ScreenshotPrefix,RecordingSeparator,ScreenshotSeparator})box.TextChanged+=(_,_)=>FileNameControlChanged();foreach(var combo in new[]{RecordingDateFormat,ScreenshotDateFormat})combo.SelectedIndexChanged+=(_,_)=>FileNameControlChanged();foreach(var number in new[]{RecordingDigits,ScreenshotDigits})number.ValueChanged+=(_,_)=>FileNameControlChanged();
    }
    void RefreshLiveFileNumber()
    {
        if(fileNumberEdited||NextFileNumber.ContainsFocus)return;
        string next=settings.FileNumbers.NextText;
        if(NextFileNumber.Text==next)return;
        updatingFileNumber=true;
        try{NextFileNumber.Text=next;}finally{updatingFileNumber=false;}
    }

    bool RefreshNamePreviews()=>UpdateNamePreviews() is null;

    string? UpdateNamePreviews()
    {
        if(!nameSettingsReady)return null;
        var now=DateTime.Now;
        string? firstError=null;
        string Candidate(CaptureNameRule rule,string suffix="")
        {
            long number=CollisionOnly.Checked?0:1;
            if(IncreaseFileNumber.Checked&&!FileNumberSequence.TryParse(NextFileNumber.Text,out number))
                throw new ArgumentException(L.T("names.startNumberInvalid"));
            return OutputNames.Candidate(rule.Prefix,rule.DateFormat,rule.Digits,now,number,CollisionOnly.Checked,rule.Separator,IncreaseFileNumber.Checked,suffix);
        }
        void ShowPreview(Label label,Func<string> buildName)
        {
            try
            {
                string name=buildName();
                OutputNames.ValidateFinalName(name);
                label.Text=L.T("names.preview",name);label.ForeColor=SystemColors.ControlText;
            }
            catch(ArgumentException e){label.Text=e.Message;label.ForeColor=Color.Firebrick;firstError??=e.Message;}
        }
        void Preview(Label label,CaptureNameRule rule,string extension)=>ShowPreview(label,()=>Candidate(rule)+extension);
        var record=new CaptureNameRule(RecordingPrefix.Text,RecordingDateFormat.SelectedItem?.ToString()??OutputNames.DefaultDateFormat,(int)RecordingDigits.Value,Separator:RecordingSeparator.Text);var shot=new CaptureNameRule(ScreenshotPrefix.Text,ScreenshotDateFormat.SelectedItem?.ToString()??OutputNames.DefaultDateFormat,(int)ScreenshotDigits.Value,Separator:ScreenshotSeparator.Text);
        CaptureNameRule Effective(CaptureNameKind kind){var own=NameEditors[kind].Read();return own.UseBase?kind==CaptureNameKind.DirectXRecording?record:shot:own;}
        string videoExtension=recordingNameExtension??(settings.CaptureTarget=="Audio"?AudioEncodingOptions.AudioOnlyExtension(settings.AudioCodec):"."+settings.Container),imageExtension=ScreenshotFormat.Text=="JPG"?".jpg":".png";
        Preview(RecordingNamePreview,record,videoExtension);Preview(ScreenshotNamePreview,shot,imageExtension);foreach(var pair in NameEditors)Preview(pair.Value.Preview,Effective(pair.Key),pair.Key==CaptureNameKind.DirectXRecording?videoExtension:imageExtension);
        ShowPreview(WebcamNamePreview,()=>
        {
            var main=settings.CaptureTarget=="GameWindow"&&settings.Mode!="소리만"?Effective(CaptureNameKind.DirectXRecording):record;
            if(settings.CaptureTarget=="Webcam")return Candidate(main,WebcamSuffix.Text)+videoExtension;
            return OutputNames.WithSuffix(Candidate(main),main.Prefix,main.DateFormat,WebcamSuffix.Text,main.Separator)+".mp4";
        });
        return firstError;
    }
}
