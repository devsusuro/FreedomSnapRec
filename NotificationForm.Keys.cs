namespace FreedomSnapRec;

internal sealed partial class NotificationForm
{
    [ThreadStatic]static DismissFilter? dismissFilter;
    internal static bool FilterDismissKey(ref Message message)=>dismissFilter?.PreFilterMessage(ref message)==true;
    void PrioritizeDismissal()
    {
        if(dismissFilter is null){dismissFilter=new DismissFilter();Application.AddMessageFilter(dismissFilter);}
        dismissFilter.Windows.Remove(this);dismissFilter.Windows.Add(this);
    }
    protected override void OnShown(EventArgs e){base.OnShown(e);PrioritizeDismissal();}
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if(Visible)PrioritizeDismissal();
    }
    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        dismissFilter?.Windows.Remove(this);dismissFilter?.DetachIfIdle();base.OnFormClosed(e);
    }
    sealed class DismissFilter:IMessageFilter
    {
        internal readonly List<NotificationForm> Windows=[];
        Keys held;Form? heldRoot;
        static Form Root(Form f){while(f.Owner is {} owner)f=owner;return f;}
        internal void DetachIfIdle()
        {
            if(Windows.Count!=0||held!=Keys.None)return;
            Application.RemoveMessageFilter(this);if(ReferenceEquals(dismissFilter,this))dismissFilter=null;
        }
        public bool PreFilterMessage(ref Message message)
        {
            bool down=message.Msg is 0x100 or 0x104,up=message.Msg is 0x101 or 0x105;
            if(!down&&!up)return false;
            var key=(Keys)(int)(message.WParam.ToInt64()&0xFFFF);
            if(key is not (Keys.Space or Keys.Enter or Keys.Escape))return false;
            var source=Control.FromChildHandle(message.HWnd)?.FindForm();
            if(source is null)return false;
            var root=Root(source);
            bool repeat=(message.LParam.ToInt64()&(1L<<30))!=0;
            if(held==key)
            {
                bool related=ReferenceEquals(root,heldRoot);
                if(up){held=Keys.None;heldRoot=null;DetachIfIdle();return related;}
                if(repeat)return related;
                // Key-up may have gone to another application after a focus change.
                held=Keys.None;heldRoot=null;
            }
            if(!down||repeat||Control.ModifierKeys!=Keys.None){DetachIfIdle();return false;}
            var window=Windows.LastOrDefault(w=>!w.IsDisposed&&w.Visible&&ReferenceEquals(Root(w),root));
            if(window is null){DetachIfIdle();return false;}
            // Consume the whole key gesture so repeats/up cannot close a window behind it.
            held=key;heldRoot=root;window.Close();return true;
        }
    }
}
