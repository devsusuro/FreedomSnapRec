namespace FreedomSnapRec;
internal sealed class HdrConversionEditor:FlowLayoutPanel
{
    sealed record GpuChoice(string Id,string Name)
    {
        public override string ToString()=>Name;
    }
    readonly Label caption=new(){Text=L.T("hdr.conversionGpu"),Width=175,Height=46,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty};
    internal readonly ComboBox Choice=new AppComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=285};
    internal string Value=>(Choice.SelectedItem as GpuChoice)?.Id??"";
    internal HdrConversionEditor(Settings s,HelpService help,bool topGap=true)
    {
        Width=555;Height=55;WrapContents=false;Margin=Padding.Empty;
        if(topGap)
        {
            Margin=new Padding(0,Font.Height,0,0);
            FontChanged+=(_,_)=>Margin=new Padding(0,Font.Height,0,0);
        }
        Controls.Add(caption);
        string preferred;
        try{preferred=HdrColorConverter.DefaultAdapterName();}
        catch(EntryPointNotFoundException){preferred="";}
        catch(DllNotFoundException){preferred="";}
        string label=preferred.Length>0?L.T("hdr.gpuAutomatic",preferred):L.T("hdr.gpuAutomaticFallback");
        Choice.Items.Add(new GpuChoice("",label));
        foreach(var adapter in GpuInventory.Enumerate().Adapters)Choice.Items.Add(new GpuChoice(adapter.Id,adapter.Name));
        var selected=Choice.Items.Cast<GpuChoice>().FirstOrDefault(item=>item.Id==s.HdrConversionGpu);
        if(selected is null&&s.HdrConversionGpu.Length>0)
        {
            selected=new GpuChoice(s.HdrConversionGpu,L.T("hdr.gpuUnavailable",s.HdrConversionGpu));
            Choice.Items.Add(selected);
        }
        Choice.SelectedItem=selected??Choice.Items[0];
        Controls.Add(Choice);
        help.Add(this,"hdr_conversion",L.T("hdr.conversionGpu"),L.T("hdr_conversion.summary"));
    }
    internal void RefreshState(bool hdr,bool busy=false)=>caption.Enabled=Choice.Enabled=hdr&&!busy;
    internal void ResetChoice()=>Choice.SelectedIndex=0;
}
