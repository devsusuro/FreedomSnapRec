namespace FreedomSnapRec;
// Only publications caused by this request, for this exact HWND, prove a fresh
// frame. Acknowledged static scenes need one; a missing ACK needs two.
internal sealed class LegacyFreshFrames(IntPtr window,int pid)
{
    readonly long baseline=GamePublicationTrace.Read(pid).LastOrDefault()?.Serial??0;
    internal bool TryConfirm(bool acknowledged=false)
    {
        if(!WindowCapture.OwnedBy(window,pid)||!D3D12GameSource.Available(window,pid))return false;
        var state=D3D12GameSource.ProducerState(window,pid);
        if(!state.RequiresRequest||state.DirectDraw)return false;
        ulong hwnd=unchecked((ulong)window.ToInt64());
        int required=acknowledged?1:2;
        var frames=GamePublicationTrace.Read(pid,baseline)
            .Where(e=>e.Window==hwnd&&e.Api is 8 or 9 or 10 or 11&&e.Frame>0&&e.Frame<=(ulong)Math.Max(0,state.Sequence))
            .Select(e=>e.Frame).Distinct().Take(required);
        return frames.Count()==required;
    }
}
