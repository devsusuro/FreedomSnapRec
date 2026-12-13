namespace FreedomSnapRec;
// Process-lifetime metadata only: no camera stream is kept open by this cache.
internal sealed class WebcamMetadataCache
{
 readonly object gate=new();readonly Dictionary<string,Task<WebcamDevice[]>> devices=new(StringComparer.OrdinalIgnoreCase);readonly Dictionary<string,Task<WebcamFormat[]>> formats=new(StringComparer.OrdinalIgnoreCase);
 TaskCompletionSource? invalidated;
 internal Task WhenInvalidated{get{lock(gate)return (invalidated??=new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;}}
 internal void Invalidate()
 {
  lock(gate){devices.Clear();formats.Clear();invalidated?.TrySetResult();invalidated=null;}
 }
 internal Task<WebcamDevice[]> Devices(string key,Func<Task<WebcamDevice[]>> load,CancellationToken token)=>Get(devices,key,load,token);
 internal Task<WebcamFormat[]> Formats(string key,Func<Task<WebcamFormat[]>> load,CancellationToken token)=>Get(formats,key,load,token);
 internal string? CachedFirstDevice(string key)
 {
  lock(gate)return devices.TryGetValue(key,out var task)&&task.IsCompletedSuccessfully&&task.Result is [var first,..]
   ?first.Id:null;
 }
 Task<T[]> Get<T>(Dictionary<string,Task<T[]>> entries,string key,Func<Task<T[]>> load,CancellationToken token)
 {
  token.ThrowIfCancellationRequested();Task<T[]> task;
  lock(gate)
  {
   if(entries.TryGetValue(key,out var stale)&&(stale.IsFaulted||stale.IsCanceled||(stale.IsCompletedSuccessfully&&stale.Result.Length==0)))entries.Remove(key);
   if(!entries.TryGetValue(key,out task!))
   {
    task=Task.Run(load);entries[key]=task;var owned=task;
    _=task.ContinueWith(done=>{if(done.IsCompletedSuccessfully&&done.Result.Length>0)return;_ = done.Exception;lock(gate){if(entries.TryGetValue(key,out var current)&&ReferenceEquals(current,owned))entries.Remove(key);}},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
   }
  }
  return Result(task,token);
 }
 static async Task<T[]> Result<T>(Task<T[]> task,CancellationToken token)=>(T[])(await task.WaitAsync(token).ConfigureAwait(false)).Clone();
}
internal static partial class WebcamCatalog
{
 static readonly WebcamMetadataCache Cache=new();static readonly CancellationTokenSource CatalogLifetime=new();internal static int DeviceQueries,FormatQueries;
 static WebcamCatalog(){Application.ApplicationExit+=(s,e)=>CatalogLifetime.Cancel();AppDomain.CurrentDomain.ProcessExit+=(s,e)=>CatalogLifetime.Cancel();}
 internal static void Invalidate()=>Cache.Invalidate();
 internal static Task WhenInvalidated=>Cache.WhenInvalidated;
 internal static string? CachedFirstDevice(string executable)=>Cache.CachedFirstDevice(ToolKey(executable));
 static string ToolKey(string executable){var p=new FileInfo(Path.GetFullPath(executable));return p.FullName+"|"+(p.Exists?p.Length:0)+"|"+(p.Exists?p.LastWriteTimeUtc.Ticks:0);}
}
