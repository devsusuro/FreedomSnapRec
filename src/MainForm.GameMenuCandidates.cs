namespace FreedomSnapRec;
public sealed partial class MainForm
{
    CaptureWindow[] gameMenuCandidates=[];
    bool gameMenuCandidatesReady;
    long gameMenuCandidatesUpdated;
    Task? gameMenuSearch;
    internal Func<List<CaptureWindow>> GameMenuWindowSource=()=>WindowCapture.Enumerate(includeUnresponsive:true);
    internal Func<CaptureWindow,bool> GameMenuCandidateSource=D3D12HookConnection.IsCandidate;

    internal Task RefreshGameMenuCandidates()
    {
        if(IsDisposed||Disposing)return Task.CompletedTask;
        if(gameMenuSearch is {IsCompleted:false})return gameMenuSearch;
        if(gameMenuCandidatesReady&&Environment.TickCount64-gameMenuCandidatesUpdated<2000)return Task.CompletedTask;
        return gameMenuSearch=Search();
        async Task Search()
        {
            CaptureWindow[] candidates;
            // Enumerating titles and process modules can wait on other processes.
            // Keep all of that work off the menu/UI thread; this never opens a hook.
            try{candidates=await Task.Run(()=>GameMenuWindowSource().Where(GameMenuCandidateSource).ToArray());}
            catch(Exception e){System.Diagnostics.Debug.WriteLine(e);return;}
            if(IsDisposed||Disposing||targetMenu.IsDisposed)return;
            gameMenuCandidates=candidates;gameMenuCandidatesReady=true;gameMenuCandidatesUpdated=Environment.TickCount64;
            var parent=targetMenu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i=>i.Tag?.ToString()=="GameWindow");
            // Never replace an item underneath a pointer/keyboard selection.
            // Otherwise the completed first search can fill the open loading menu.
            if(parent is not null&&parent.DropDown.Visible&&!parent.DropDownItems.OfType<ToolStripMenuItem>().Any(i=>i.Selected&&i.Tag is CaptureWindow))
                PopulateWindows(parent,true,true);
        }
    }
}
