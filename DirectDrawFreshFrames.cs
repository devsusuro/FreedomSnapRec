namespace FreedomSnapRec;
// A still scene can publish only one frame after acknowledging the request.
// Without acknowledgement, require two new publications for the target window.
internal sealed class DirectDrawFreshFrames(IntPtr window,int pid,long initialSequence,long initialPublished)
{
 readonly long baseline=GamePublicationTrace.Read(pid).LastOrDefault()?.Serial??0;
 bool confirmed,resetSeen;long resetSequence;
 internal bool TryConfirm(bool acknowledged=false)
 {
  if(!WindowCapture.OwnedBy(window,pid)||!D3D12GameSource.Available(window,pid))return false;
  var state=D3D12GameSource.ProducerState(window,pid);
  if(!state.RequiresRequest||!state.DirectDraw)return false;
  if(confirmed)return true;
  if(state.Sequence<=0)return false;
  // Shared frame counters can restart at the same values after reconnecting.
  // The publication serial identifies fresh frames across that restart.
  if(HasFreshPublications(GamePublicationTrace.Read(pid,baseline),unchecked((ulong)window.ToInt64()),(ulong)state.Sequence,acknowledged))
   return confirmed=true;
  long published=GameConnectionDiagnostics.DirectDrawPublished(pid)??-1;
  if(published<initialPublished+2)return false;
  if(state.Sequence>=initialSequence+2)return confirmed=true;
  // A stopped producer may recreate its channel with a reset frame counter.
  // Observe another increase after the reset instead of trusting that frame.
  if(state.Sequence<initialSequence)
  {
   if(!resetSeen){resetSeen=true;resetSequence=state.Sequence;return false;}
   if(state.Sequence>resetSequence)return confirmed=true;
  }
  return false;
 }

 internal static bool HasFreshPublications(IEnumerable<GamePublicationTrace.Entry> publications,ulong window,ulong sequence,bool acknowledged)
 {
  var matching=publications.Where(entry=>entry.Window==window&&entry.Api==7&&entry.Frame>0&&entry.Frame<=sequence).ToArray();
  int required=acknowledged?1:2;
  return matching.Any(entry=>entry.Frame==sequence)&&matching.Select(entry=>entry.Frame).Distinct().Take(required).Count()==required;
 }
}
