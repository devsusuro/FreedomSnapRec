using System.Runtime.InteropServices;
namespace FreedomSnapRec;

// Keep the native arrow, border, popup and input behavior; paint item colors only.
internal class AppComboBox : ComboBox
{
    internal static readonly Color DisabledBackground=Color.FromArgb(128,128,128);
    IntPtr disabledBrush,listBrush;int brushColor=int.MinValue,listBrushColor=int.MinValue;bool refreshingLabels;
    internal Func<object,bool>? ItemEnabled;
    // A stored but disconnected device may remain selected, never newly selected.
    internal Func<object,bool>? KeepUnavailableSelection;
    internal Func<object,bool>? UseDisabledItemBackground;
    int acceptedIndex=-1;bool restoringSelection;
    bool IsItemSelectable(int index)=>index>=0&&index<Items.Count&&(ItemEnabled?.Invoke(Items[index]!)??true);
    internal AppComboBox(){DrawMode=DrawMode.OwnerDrawFixed;ItemHeight=Font.Height+2;}
    internal void RefreshThemeColors()
    {
        var colors=ComboBoxTheme.Colors(this);BackColor=Enabled?colors.Background:colors.DisabledBackground;ForeColor=Enabled?colors.Text:colors.DisabledText;Invalidate(true);
    }
    protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);RefreshThemeColors();}
    protected override void OnParentChanged(EventArgs e){base.OnParentChanged(e);RefreshThemeColors();}
    protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);if(DrawMode==DrawMode.OwnerDrawFixed)ItemHeight=Font.Height+2;}
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        var colors=ComboBoxTheme.Colors(this);bool edit=(e.State&DrawItemState.ComboBoxEdit)!=0,selected=!edit&&(e.State&DrawItemState.Selected)!=0;
        bool disabled=!Enabled||e.Index>=0&&!IsItemSelectable(e.Index);
        bool disabledBackground=disabled||!edit&&!selected&&e.Index>=0&&e.Index<Items.Count&&UseDisabledItemBackground?.Invoke(Items[e.Index]!)==true;
        Color background=disabledBackground?colors.DisabledBackground:edit?colors.Background:selected?colors.SelectionBackground:colors.ListBackground;
        Color ink=disabled?colors.DisabledText:edit?colors.Text:selected?colors.SelectionText:colors.ListText;
        using var brush=new SolidBrush(background);e.Graphics.FillRectangle(brush,e.Bounds);
        string text=e.Index>=0&&e.Index<Items.Count?GetItemText(Items[e.Index])??"":Text;
        var bounds=e.Bounds;bounds.Inflate(-2,0);var flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
        if(RightToLeft==RightToLeft.Yes)flags|=TextFormatFlags.RightToLeft|TextFormatFlags.Right;
        TextRenderer.DrawText(e.Graphics,text,e.Font??Font,bounds,ink,flags);
        if((e.State&DrawItemState.Focus)!=0)ControlPaint.DrawFocusRectangle(e.Graphics,e.Bounds,ink,background);
        base.OnDrawItem(e);
    }
    internal void RefreshItemLabels(){int index=SelectedIndex;refreshingLabels=true;try{RefreshItems();if(SelectedIndex!=index)SelectedIndex=index;}finally{refreshingLabels=false;}Invalidate();}
    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        if(restoringSelection||refreshingLabels&&KeepUnavailableSelection is not null)return;
        if(ItemEnabled is not null&&SelectedIndex>=0&&!IsItemSelectable(SelectedIndex))
        {
            bool retain=acceptedIndex>=0&&acceptedIndex<Items.Count&&KeepUnavailableSelection?.Invoke(Items[acceptedIndex]!)==true;
            int next=retain||IsItemSelectable(acceptedIndex)?acceptedIndex:Enumerable.Range(0,Items.Count).FirstOrDefault(IsItemSelectable,-1);
            restoringSelection=true;try{SelectedIndex=next;}finally{restoringSelection=false;}
            acceptedIndex=next;Invalidate();return;
        }
        acceptedIndex=SelectedIndex;if(!refreshingLabels)base.OnSelectedIndexChanged(e);
    }
    bool Navigate(Keys key)
    {
        if(ItemEnabled is null)return false;
        int direction=key is Keys.Up or Keys.PageUp or Keys.End?-1:1;
        int start=key==Keys.Home?-1:key==Keys.End?Items.Count:SelectedIndex;
        int next=EnabledItemNavigation.Next(Items.Count,start,direction,IsItemSelectable);
        if(next>=0)SelectedIndex=next;
        return true;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData is Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown&&Navigate(keyData))return true;
        return base.ProcessCmdKey(ref msg,keyData);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(e.Modifiers==Keys.None&&e.KeyCode is Keys.Up or Keys.Down or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown&&Navigate(e.KeyCode)){e.Handled=true;e.SuppressKeyPress=true;return;}
        base.OnKeyDown(e);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if(ItemEnabled is not null){Navigate(e.Delta>0?Keys.Up:Keys.Down);if(e is HandledMouseEventArgs handled)handled.Handled=true;return;}
        base.OnMouseWheel(e);
    }
    protected override void OnTextChanged(EventArgs e){if(!refreshingLabels&&!restoringSelection&&(ItemEnabled is null||SelectedIndex<0||IsItemSelectable(SelectedIndex)))base.OnTextChanged(e);}
    [DllImport("gdi32.dll")]static extern IntPtr CreateSolidBrush(uint color);
    [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr value);
    [DllImport("gdi32.dll")]static extern int SetBkColor(IntPtr dc,int color);
    [DllImport("gdi32.dll")]static extern int SetTextColor(IntPtr dc,int color);
    void PaintDisabled(Graphics g)
    {
        var colors=ComboBoxTheme.Colors(this);using var brush=new SolidBrush(colors.DisabledBackground);g.FillRectangle(brush,ClientRectangle);
        var bounds=ClientRectangle;bounds.Width--;bounds.Height--;g.DrawRectangle(SystemPens.ControlDarkDark,bounds);
        int arrow=Math.Min(SystemInformation.VerticalScrollBarWidth,Width-2);
        bool rtl=RightToLeft==RightToLeft.Yes;var button=new Rectangle(rtl?1:Width-arrow-1,1,arrow,Height-2);
        int cx=button.Left+button.Width/2,cy=button.Top+button.Height/2;
        using var ink=new SolidBrush(colors.DisabledText);g.FillPolygon(ink,[new(cx-3,cy-1),new(cx+3,cy-1),new(cx,cy+2)]);
        var text=new Rectangle(rtl?arrow+3:3,1,Math.Max(0,Width-arrow-6),Height-2);
        var flags=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
        if(rtl)flags|=TextFormatFlags.RightToLeft|TextFormatFlags.Right;
        TextRenderer.DrawText(g,Text,Font,text,colors.DisabledText,flags);
    }
    protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);RefreshThemeColors();}
    protected override void WndProc(ref Message m)
    {
        if(m.Msg is 0x0133 or 0x0138 or 0x0134)
        {
            var colors=ComboBoxTheme.Colors(this);bool list=m.Msg==0x0134;Color background=!Enabled?colors.DisabledBackground:list?colors.ListBackground:colors.Background,ink=!Enabled?colors.DisabledText:list?colors.ListText:colors.Text;
            int rgb=ColorTranslator.ToWin32(background);ref IntPtr brush=ref (list?ref listBrush:ref disabledBrush);ref int cached=ref (list?ref listBrushColor:ref brushColor);
            if(brush==IntPtr.Zero||cached!=rgb){if(brush!=IntPtr.Zero)DeleteObject(brush);brush=CreateSolidBrush((uint)rgb);cached=rgb;}
            SetBkColor(m.WParam,rgb);SetTextColor(m.WParam,ColorTranslator.ToWin32(ink));m.Result=brush;return;
        }
        base.WndProc(ref m);
        if(!Enabled&&m.Msg==0x000F){using var g=Graphics.FromHwnd(Handle);PaintDisabled(g);}
        else if(!Enabled&&m.Msg==0x0318&&m.WParam!=IntPtr.Zero){using var g=Graphics.FromHdc(m.WParam);PaintDisabled(g);}
    }
    protected override void Dispose(bool disposing){if(disabledBrush!=IntPtr.Zero){DeleteObject(disabledBrush);disabledBrush=IntPtr.Zero;}if(listBrush!=IntPtr.Zero){DeleteObject(listBrush);listBrush=IntPtr.Zero;}base.Dispose(disposing);}
}

