namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal readonly CaptureSound captureSound=new();
    internal readonly CaptureSound previewSound=new();
    internal Task? SoundPreviewTask;
    internal Task? SoundPlaybackTask;
    bool savingSoundOptions;
    void InitializeScreenshotSoundControls()
    {
        var enabled=new CheckBox{Text=L.T("sound.enabled"),AutoSize=true,Checked=settings.ScreenshotSoundEnabled};inputs["ScreenshotSoundEnabled"]=enabled;
        var enableRow=Row("");enableRow.Margin=new Padding(3,10,3,0);enableRow.Controls.Add(enabled);help.Add(enableRow,"screenshot_sound",L.T("sound.title"),L.T("sound.summary"));
        enabled.Margin=new Padding(3,3,3,0);
        enableRow.Controls[1].Margin=new Padding(3,0,3,0);
        var cursor=new CheckBox{Text=L.T("screenshot.includeCursor"),AutoSize=true,Checked=settings.ScreenshotCursor,Margin=new Padding(3,3,0,0)};inputs["ScreenshotCursor"]=cursor;enableRow.Controls.Add(cursor);
        bool arrangingCursor=false;
        void ArrangeCursor(){if(arrangingCursor)return;arrangingCursor=true;try{int width=Math.Max(570,ClientSize.Width-panel.Padding.Horizontal-enableRow.Margin.Horizontal-SystemInformation.VerticalScrollBarWidth);if(enableRow.Width!=width){enableRow.MaximumSize=Size.Empty;enableRow.MinimumSize=new Size(width,0);enableRow.MaximumSize=new Size(width,0);enableRow.Width=width;}int rowX=0;for(Control? control=enableRow;control is not null&&control!=this;control=control.Parent)rowX+=control.Left;var previous=enableRow.Controls[1];int target=Math.Max(width/2+1,ClientSize.Width/2+1-rowX)-8;int gap=Math.Max(3,target-previous.Right-previous.Margin.Right);if(cursor.Margin.Left!=gap)cursor.Margin=new Padding(gap,3,0,0);}finally{arrangingCursor=false;}}
        enableRow.Layout+=(_,_)=>ArrangeCursor();ClientSizeChanged+=(_,_)=>ArrangeCursor();ArrangeCursor();
        cursor.CheckedChanged+=(_,_)=>Try(SaveScreenshotSoundOptions);
        var path=new TextBox{Width=170,Text=settings.ScreenshotSoundFile};inputs["ScreenshotSoundFile"]=path;
        var row=Row(L.T("sound.file"));row.Controls.Add(path);Button(row,L.T("sound.change"),ChangeScreenshotSoundFile);Button(row,L.T("sound.clear"),()=>{path.Text="";SaveScreenshotSoundOptions();});Button(row,L.T("sound.preview"),()=>SoundPreviewTask=PreviewScreenshotSoundAsync());
        row.Margin=new Padding(3,0,3,3);
        enabled.CheckedChanged+=(s,e)=>Try(SaveScreenshotSoundOptions);
        path.Validated+=(s,e)=>Try(SaveScreenshotSoundOptions);
        path.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Try(SaveScreenshotSoundOptions);ActiveControl=null;}};
        PrepareScreenshotSound();
    }
    void ChangeScreenshotSoundFile()
    {
        using var dialog=CreateScreenshotSoundFileDialog();
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        inputs["ScreenshotSoundFile"].Text=ScreenshotSoundPaths.Store(dialog.FileName,AppContext.BaseDirectory);SaveScreenshotSoundOptions();
    }
    internal OpenFileDialog CreateScreenshotSoundFileDialog()
    {
        string current=ScreenshotSoundPaths.Resolve(inputs["ScreenshotSoundFile"].Text,AppContext.BaseDirectory);
        string? folder=current.Length==0?null:Path.GetDirectoryName(current);
        if(folder is null||!Directory.Exists(folder)){folder=Path.Combine(AppContext.BaseDirectory,"sound");if(!Directory.Exists(folder))folder=AppContext.BaseDirectory;}
        return new OpenFileDialog{Title=L.T("sound.choose"),Filter=L.T("sound.filter"),CheckFileExists=true,Multiselect=false,RestoreDirectory=true,InitialDirectory=folder,FileName=current.Length==0?"":Path.GetFileName(current)};
    }
    async Task PreviewScreenshotSoundAsync()
    {
        try
        {
            string file=ScreenshotSoundPaths.Resolve(inputs["ScreenshotSoundFile"].Text,AppContext.BaseDirectory);
            if(file.Length==0){SetStatus(L.T("sound.noFile"),showDialog:false,passive:true);return;}
            previewSound.Prepare(file);await previewSound.PlayAsync();
        }
        catch(Exception e){if(!IsDisposed)SetStatus(L.T("sound.previewFailed",e.Message),showDialog:false,passive:true);}
    }
    void SaveScreenshotSoundOptions()
    {
        if(savingSoundOptions)return;savingSoundOptions=true;
        bool oldCursor=settings.ScreenshotCursor;bool oldEnabled=settings.ScreenshotSoundEnabled;string oldFile=settings.ScreenshotSoundFile;
        try
        {
            settings.ScreenshotCursor=B("ScreenshotCursor");settings.ScreenshotSoundEnabled=B("ScreenshotSoundEnabled");settings.ScreenshotSoundFile=ScreenshotSoundPaths.Store(inputs["ScreenshotSoundFile"].Text,AppContext.BaseDirectory);
            MarkSettingsChanged();inputs["ScreenshotSoundFile"].Text=settings.ScreenshotSoundFile;PrepareScreenshotSound();
        }
        catch{settings.ScreenshotCursor=oldCursor;((CheckBox)inputs["ScreenshotCursor"]).Checked=oldCursor;settings.ScreenshotSoundEnabled=oldEnabled;settings.ScreenshotSoundFile=oldFile;inputs["ScreenshotSoundFile"].Text=oldFile;((CheckBox)inputs["ScreenshotSoundEnabled"]).Checked=oldEnabled;throw;}
        finally{savingSoundOptions=false;}
    }
    void PrepareScreenshotSound()
    {
        try{captureSound.Prepare(settings.ScreenshotSoundEnabled?ScreenshotSoundPaths.Resolve(settings.ScreenshotSoundFile,AppContext.BaseDirectory):"");}
        catch{captureSound.Prepare("");} // Invalid/missing paths never prevent startup or screenshot saving.
    }
    void PlayScreenshotSound(string savedPath)
    {
        if(!settings.ScreenshotSoundEnabled||string.IsNullOrWhiteSpace(settings.ScreenshotSoundFile))return;
        SoundPlaybackTask=PlayScreenshotSoundAsync(savedPath);
    }
    async Task PlayScreenshotSoundAsync(string savedPath)
    {
        try{await captureSound.PlayAsync();}
        catch(Exception e){if(!IsDisposed)SetStatus(L.T("sound.failed",savedPath,e.Message),showDialog:false,passive:true);}
    }
}
