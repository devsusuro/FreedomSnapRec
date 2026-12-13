namespace FreedomSnapRec;
public sealed partial class MainForm
{
    ThemeStyler? themeStyler;AppTheme? appliedWindowTheme;bool appliedWindowButtonMode,appliedWindowTitleBar;
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<Form,ThemeStyler> auxiliaryThemes=new();
    internal void ApplyAuxiliaryTheme(Form dialog)
    {
        AppButtonDrawing.SetDrawingMode(dialog,appliedWindowTheme is null?settings.CustomButtonDrawing:appliedWindowButtonMode);
        auxiliaryThemes.GetValue(dialog,form=>new ThemeStyler(form)).Apply(appliedWindowTheme??ThemeFiles.Read(settings.ThemeFile));
    }
    internal void ApplyWindowTheme()
    {
        var theme=ThemeFiles.Read(settings.ThemeFile);settings.CaptureBorderColors=theme.AreaColors;PreviewWindowTheme(theme,settings.CustomButtonDrawing,settings.ThemeTitleBar);
    }
    internal void PreviewWindowTheme(AppTheme theme,bool customButtons,bool titleBar)
    {
        WindowTitleTheme.SetEnabled(titleBar);ThemeControlStyling.SetCurrent(theme);
        if(help.ProgramInfoWindow is {IsDisposed:false,Disposing:false} info)
            HelpService.ApplyHelpColors(info,info.Controls.OfType<NoticeTextBox>().Single());
        if(inputs.TryGetValue("StartMinimized",out var control)&&control is TrialStartMinimizedButton trial)trial.Colors=theme.StartMinimizedButton;
        area.BorderColors=theme.AreaColors;area.RefreshVisual();
        AppButtonDrawing.SetDrawingMode(this,customButtons);AppButtonDrawing.SetDefaultDrawingMode(customButtons);
        AppButtonDrawing.SetCurrent(theme.StartMinimizedButton);
        (themeStyler??=new(this)).Apply(theme);
        ComboBoxTheme.SetCurrent(theme.ComboColors);appliedWindowTheme=theme;appliedWindowButtonMode=customButtons;appliedWindowTitleBar=titleBar;
        RefreshTargetIcon();if(openEncodingOptionsDialog is {IsDisposed:false} dialog)ApplyAuxiliaryTheme(dialog);
        if(shortcutDialog is {IsDisposed:false} shortcuts)ApplyAuxiliaryTheme(shortcuts);
    }
}
