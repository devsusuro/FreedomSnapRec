namespace FreedomSnapRec;
// One budget follows async auto-detection, helper start and first-frame waits.
// Reserve the remaining half second for bounded helper shutdown and UI reporting.
internal static class GameConnectionTiming
{
 internal const int WorkMilliseconds=4500,CleanupMilliseconds=300;
 // Installed only by the DirectX screenshot tests. Warmup can run outside a request.
 internal static Action<string,string,int?>? PreparationTrace;
 static readonly AsyncLocal<long> deadline=new();
 internal static IDisposable Enter(){long previous=deadline.Value;if(previous==0)deadline.Value=Environment.TickCount64+WorkMilliseconds;return new Scope(previous);}
 internal static IDisposable ReserveTail(int milliseconds){long previous=deadline.Value;if(previous!=0)deadline.Value=previous-milliseconds;return new Scope(previous);}
 sealed class Scope(long previous):IDisposable{public void Dispose()=>deadline.Value=previous;}
 internal static int Remaining=>deadline.Value==0?WorkMilliseconds:(int)Math.Clamp(deadline.Value-Environment.TickCount64,0,WorkMilliseconds);
 internal static int RequireRemaining(){int remaining=Remaining;if(remaining<=0)throw new TimeoutException(L.T("capture.game.connectTimeout"));return remaining;}
}
