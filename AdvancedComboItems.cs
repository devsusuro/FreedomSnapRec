namespace FreedomSnapRec;

internal static class AdvancedComboItems
{
    internal static void Update(ComboBox box,object[] items,int selected)
    {
        if(box.Items.Count!=items.Length)
        {
            box.BeginUpdate();
            try
            {
                box.Items.Clear();
                box.Items.AddRange(items);
                box.SelectedIndex=selected;
            }
            finally{box.EndUpdate();}
        }
        else
        {
            for(int i=0;i<items.Length;i++)
                if(!Equals(box.Items[i],items[i]))box.Items[i]=items[i];
            if(box.SelectedIndex!=selected)box.SelectedIndex=selected;
        }
    }

    internal static void RefreshAfterClose(Form form,Action refresh,params ComboBox[] boxes)
    {
        foreach(var box in boxes)box.DropDownClosed+=(_,_)=>
        {
            if(!form.IsHandleCreated||form.Disposing)return;
            form.BeginInvoke(new Action(()=>
            {
                if(!form.IsDisposed&&form.Visible)refresh();
            }));
        };
    }
}
