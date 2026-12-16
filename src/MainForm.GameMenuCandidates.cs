namespace FreedomSnapRec;
public sealed partial class MainForm
{
    CaptureWindow[] gameMenuCandidates=[];
    bool gameMenuCandidatesReady,gameMenuIncomplete;
    long gameMenuCandidatesUpdated;
    Task? gameMenuSearch;
    internal Func<List<CaptureWindow>> GameMenuWindowSource=WindowCapture.EnumerateGameMenu;
    internal Func<CaptureWindow,bool>? GameMenuCandidateSource=null;

    static (CaptureWindow[] Windows,bool Incomplete) FindGameWindows(
        Func<List<CaptureWindow>> enumerate,Func<CaptureWindow,bool>? filter)
    {
        // Only module results are shared, and only within this enumeration.
        var windows=enumerate();
        filter??=D3D12HookConnection.CreateMenuFilter();
        var candidates=new List<CaptureWindow>();
        bool incomplete=false;
        foreach(var window in windows)
        {
            try{if(filter(window))candidates.Add(window);}
            catch(Exception error) when(error is InvalidOperationException or ArgumentException or IOException
                or System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException or TimeoutException)
            {
                incomplete=true;
                System.Diagnostics.Debug.WriteLine(error);
            }
        }
        return (candidates.ToArray(),incomplete);
    }

    internal Task RefreshGameMenuCandidates()
    {
        if(closingMain||IsDisposed||Disposing)return Task.CompletedTask;
        if(gameMenuSearch is {IsCompleted:false})return gameMenuSearch;
        if(gameMenuCandidatesReady&&Environment.TickCount64-gameMenuCandidatesUpdated<2000)return Task.CompletedTask;
        gameMenuIncomplete=false;
        return gameMenuSearch=Search();
        async Task Search()
        {
            var enumerate=GameMenuWindowSource;
            var filter=GameMenuCandidateSource;
            CaptureWindow[] candidates;
            bool incomplete;
            try{(candidates,incomplete)=await Task.Run(()=>FindGameWindows(enumerate,filter));}
            catch(Exception error)
            {
                System.Diagnostics.Debug.WriteLine(error);
                candidates=[];incomplete=true;
            }
            if(closingMain||IsDisposed||Disposing||targetMenu.IsDisposed)return;
            gameMenuCandidates=candidates;
            gameMenuIncomplete=incomplete;
            gameMenuCandidatesReady=!incomplete;
            gameMenuCandidatesUpdated=Environment.TickCount64;
            var parent=targetMenu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(i=>i.Tag?.ToString()=="GameWindow");
            if(parent is null||!parent.DropDown.Visible)return;
            // Keep the selected row stable, but still disclose an incomplete search.
            if(parent.DropDownItems.OfType<ToolStripMenuItem>().Any(i=>i.Selected&&i.Tag is CaptureWindow))
            {
                if(incomplete)AddGameSearchNotice(parent);
                return;
            }
            SetWindowItems(parent,true,true,candidates);
        }
    }
}
