using System.Runtime.CompilerServices;

namespace FreedomSnapRec;

// Keeps recording transactions independent of the dialog's Apply/Cancel lifetime.
internal sealed class AdvancedRecordingDraft : IDisposable
{
    internal static bool IsAdvancedForm(Form form)=>form is H264AdvancedForm or H265AdvancedForm or Av1AdvancedForm or Ffv1AdvancedForm or AdditionalSoftwareForm;
    internal static bool HasOpenCombo(Control root)=>root.Controls.Cast<Control>().Any(c=>c is ComboBox {DroppedDown:true}||HasOpenCombo(c));
    static readonly ConditionalWeakTable<Form,AdvancedRecordingDraft> dialogs=new();
    readonly Form form;
    readonly Control[] bodies;
    readonly bool[] enabled;
    readonly Label notice;
    Settings? frozen,accepted;
    internal bool Busy {get;private set;}
    internal AdvancedRecordingDraft(Form form)
    {
        this.form=form;
        var footer=form.Controls.OfType<FlowLayoutPanel>().Single(c=>c.Dock==DockStyle.Bottom);
        bodies=form.Controls.Cast<Control>().Where(c=>c!=footer).ToArray();
        enabled=bodies.Select(c=>c.Enabled).ToArray();
        var wrapper=new Panel{Dock=DockStyle.Bottom,Height=footer.Height+26};
        notice=new Label{Dock=DockStyle.Top,Height=26,TextAlign=ContentAlignment.MiddleCenter,AutoEllipsis=true};
        form.Controls.Remove(footer);wrapper.Controls.Add(footer);wrapper.Controls.Add(notice);form.Controls.Add(wrapper);
        // Dock the footer before the Fill body so the scrolling body reserves its space.
        form.Controls.SetChildIndex(wrapper,form.Controls.Count-1);
        dialogs.Add(form,this);
    }
    internal Settings Read()=>accepted?.Snapshot()??frozen?.Snapshot()??ReadCurrent(form);
    internal static Settings ReadCurrent(Form form)
    {
        Settings value=form switch
        {
            H264AdvancedForm f=>f.Draft(),H265AdvancedForm f=>f.Draft(),Av1AdvancedForm f=>f.Draft(),
            Ffv1AdvancedForm f=>f.Draft(),AdditionalSoftwareForm f=>f.Draft(),_=>throw new InvalidOperationException()
        };
        switch(form)
        {
            case H264AdvancedForm f:f.speed.Commit(value);break;
            case H265AdvancedForm f:f.speed.Commit(value);break;
            case Av1AdvancedForm f:f.speed.Commit(value);f.tuning.Commit(value);f.amd?.Commit(value);break;
        }
        return value;
    }
    internal void Preparing(Settings value)
    {
        frozen=value.Snapshot();Busy=true;
        foreach(var body in bodies)body.Enabled=false;
        // Paint the disabled state before synchronous capture/encoder setup.
        // Refresh processes painting only; do not pump user input with DoEvents.
        if(form.IsHandleCreated&&form.Visible)form.Refresh();
    }
    internal void Started(){if(!form.IsDisposed)notice.Text=L.T("advanced.recordingStarted");}
    internal void Finished()
    {
        if(!Busy)return;Busy=false;frozen=null;
        if(form.IsDisposed)return;
        notice.Text="";
        for(int i=0;i<bodies.Length;i++)if(!bodies[i].IsDisposed)bodies[i].Enabled=enabled[i];
    }
    internal static bool TryAcceptRecording(Form form)
    {
        if(!dialogs.TryGetValue(form,out var draft)||!draft.Busy)return false;
        draft.accepted=draft.Read();
        form.DialogResult=DialogResult.OK;return true;
    }
    internal static void AcceptValidated(Form form,Settings value)
    {
        if(dialogs.TryGetValue(form,out var draft))draft.accepted=value.Snapshot();
    }
    public void Dispose(){dialogs.Remove(form);}

    internal static void Copy(Settings from,Settings to)
    {
        switch(from.Codec)
        {
            case "H264":
                to.H264Hdr=from.H264Hdr;to.H264Profile=from.H264Profile;to.H264Chroma=from.H264Chroma;
                to.H264BFrames=from.H264BFrames;to.H264BitDepth=from.H264BitDepth;EncodingSpeed.Copy(from,to);break;
            case "HEVC":
                to.H265Hdr=from.H265Hdr;to.H265Profile=from.H265Profile;to.H265Chroma=from.H265Chroma;
                to.H265BFrames=from.H265BFrames;to.H265BitDepth=from.H265BitDepth;EncodingSpeed.Copy(from,to);break;
            case "AV1":
                to.Av1Hdr=from.Av1Hdr;to.Av1Chroma=from.Av1Chroma;to.Av1BitDepth=from.Av1BitDepth;
                to.Av1NvidiaBFrames=from.Av1NvidiaBFrames;EncodingSpeed.Copy(from,to);Av1Tuning.Copy(from,to);Av1AmdOptions.Copy(from,to);break;
            case "FFV1":Ffv1AdvancedOptions.Copy(from,to);break;
            default:AdditionalSoftwareOptions.Copy(from,to);break;
        }
        HdrChromaOptions.Copy(from,to);to.HdrConversionGpu=from.HdrConversionGpu;HdrOutputOptions.CopyPreference(from,to);to.Hdr10PlusTiming=from.Hdr10PlusTiming;
    }
}
