namespace FreedomSnapRec;
// The caller owns preparation until Take transfers the completed resource to the session.
// On any screen/audio failure, wait for and release an unfinished camera preparation.
internal sealed class RecordingPreparation<T> : IDisposable where T : class, IDisposable
{
    readonly Task<T?> task;
    bool taken;
    internal RecordingPreparation(Func<T?> prepare, bool enabled=true)
        =>task=enabled?Task.Run(prepare):Task.FromResult<T?>(null);
    internal T? Take()
    {
        var value=task.GetAwaiter().GetResult();taken=true;return value;
    }
    public void Dispose()
    {
        if(taken)return;
        try{task.GetAwaiter().GetResult()?.Dispose();}catch{/* Preserve the original startup error. */}
    }
}
