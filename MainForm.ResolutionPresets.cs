namespace FreedomSnapRec;
public sealed partial class MainForm
{
    internal readonly ContextMenuStrip resolutionMenu=new();
    void ShowAreaMenu(MouseButtons button)
    {
        var menu=button==MouseButtons.Left?resolutionMenu:presetMenu;
        if(button==MouseButtons.Left)
        {
            if(area.Locked)return;
            BuildResolutionMenu();
        }
        else BuildPresetMenu();

        var label=area.RectangleToScreen(area.ResolutionBounds);
        var work=Screen.FromRectangle(label).WorkingArea;
        var size=menu.GetPreferredSize(Size.Empty);
        var location=new Point(label.Right+1,label.Top);
        if(location.X+size.Width>work.Right)
        {
            int left=label.Left-size.Width-1;
            if(left>=work.Left)location.X=left;
            else
            {
                location.X=Math.Clamp(label.Left,work.Left,Math.Max(work.Left,work.Right-size.Width));
                location.Y=label.Bottom+1+size.Height<=work.Bottom?label.Bottom+1:label.Top-size.Height-1;
            }
        }
        menu.Show(location);
    }

    sealed class AreaMenuSwitch(MainForm owner):IMessageFilter
    {
        MouseButtons pressed;

        public bool PreFilterMessage(ref Message message)
        {
            bool rightMenu=owner.presetMenu.Visible;
            bool leftMenu=owner.resolutionMenu.Visible;
            if(!rightMenu&&!leftMenu)
            {
                pressed=MouseButtons.None;
                return false;
            }

            MouseButtons button=message.Msg switch
            {
                0x201 or 0x202 or 0x203=>MouseButtons.Left,
                0x204 or 0x205 or 0x206=>MouseButtons.Right,
                _=>MouseButtons.None
            };
            if(button==MouseButtons.None||(rightMenu?button!=MouseButtons.Left:button!=MouseButtons.Right))return false;

            Point screenPoint=Cursor.Position;
            if(Control.FromHandle(message.HWnd) is { } receiver)
            {
                int coords=unchecked((int)message.LParam.ToInt64());
                screenPoint=receiver.PointToScreen(new Point(unchecked((short)coords),unchecked((short)(coords>>16))));
            }
            bool overLabel=owner.area.Visible&&owner.area.ResolutionBounds.Contains(owner.area.PointToClient(screenPoint));
            if(message.Msg is 0x202 or 0x205)
            {
                if(pressed!=button)return false;
                pressed=MouseButtons.None;
                if(overLabel)
                {
                    // Let this release finish before opening the other menu.
                    owner.BeginInvoke((Action)(()=>owner.Try(()=>
                    {
                        if(!owner.area.Visible)return;
                        var current=rightMenu?owner.presetMenu:owner.resolutionMenu;
                        if(!current.Visible)return;
                        current.Close();
                        owner.ShowAreaMenu(button);
                    })));
                }
                return true;
            }

            if(!overLabel||(button==MouseButtons.Left&&owner.area.Locked))return false;
            pressed=button;
            return true;
        }
    }

    internal void BuildResolutionMenu()
    {
        resolutionMenu.Font=presetMenuFont;foreach(ToolStripItem item in resolutionMenu.Items.Cast<ToolStripItem>().ToArray())item.Dispose();resolutionMenu.Items.Clear();
        void Add(string key,Action action)=>resolutionMenu.Items.Add(new ToolStripMenuItem(L.T(key),null,(_,_)=>Try(action)){Enabled=!TargetBusy&&!area.Locked});
        Add("presets.manual",EnterResolution);Add("resolution.editor",EditResolutionPresets);Add("resolution.ratio43",()=>ApplyManualResolution(ResolutionPresets.FitRatio(CurrentPresetArea.Width,4,3)));Add("resolution.ratio169",()=>ApplyManualResolution(ResolutionPresets.FitRatio(CurrentPresetArea.Width,16,9)));resolutionMenu.Items.Add(new ToolStripSeparator());
        foreach(var size in settings.SizePresets)
        {
            var item=new ToolStripMenuItem(ResolutionPresets.Describe(size)){Enabled=!TargetBusy&&!area.Locked,Checked=CurrentPresetArea.Size==size};item.Click+=(_,_)=>Try(()=>ApplyManualResolution(size));resolutionMenu.Items.Add(item);
        }
    }
    void EditResolutionPresets()=>PresetDialog(()=>
    {
        using var dialog=new PresetEditorForm(settings.SizePresets.Select(v=>KeyValuePair.Create(ResolutionPresets.Describe(v),new Rectangle(Point.Empty,v))),resolutionsOnly:true);
        if(dialog.ShowDialog(area.Visible?area:this)!=DialogResult.OK)return;
        var old=settings.SizePresets;settings.SizePresets=dialog.Result.Values.Select(r=>r.Size).ToList();
        SaveEditedAreaPresets(()=>settings.SizePresets=old);
    });
}
