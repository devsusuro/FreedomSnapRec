namespace FreedomSnapRec;

static class Program
{
    // DoEvents alone can leave a test without a WinForms synchronization context.
    // Dispatch on the STA message loop so awaits resume on the form's owner.
    internal static void RunScreenshotUiTest(Action test)
    {
        if(Application.MessageLoop){test();return;}
        using var loop=new ApplicationContext();
        using var dispatcher=new Control();
        _=dispatcher.Handle;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure=null;
        dispatcher.BeginInvoke((Action)(()=>{
            try{test();}
            catch(Exception error){failure=System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error);}
            finally{loop.ExitThread();}
        }));
        Application.Run(loop);
        failure?.Throw();
    }
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        if(args.Length>0&&args[0]=="--av1-hdr-final-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrAv1FinalValidation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        if(args.Length>0&&args[0] is "--av1-hdr-software-check" or "--av1-hdr-software-overlays-check")
        {
            if(args.Length!=(args[0]=="--av1-hdr-software-check"?4:3)||(args[0]=="--av1-hdr-software-check"&&args.Length==4&&args[3] is not ("rav1e" or "libaom-av1"))){Environment.ExitCode=2;return;}
            try{bool ok=args[0]=="--av1-hdr-software-check"?HdrAv1Validation.RunAsync(args[1],args[2],false,args[3]).GetAwaiter().GetResult().Passed:HdrAv1OverlayValidation.RunAsync(args[1],args[2],true).GetAwaiter().GetResult().Passed;Environment.ExitCode=ok?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        if(args.Length>0&&args[0]=="--av1-hdr-overlays-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrAv1OverlayValidation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        if(args.Length>0&&args[0]=="--av1-amd-hdr-check")
        {
            var result=HdrAv1Validation.RunAsync(args[1],args[2],true).GetAwaiter().GetResult();Environment.ExitCode=result.Passed?0:1;return;
        }
        if(args.Length>0&&args[0]=="--av1-hdr-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrAv1Validation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        if(args.Length>0&&args[0]=="--vp9-hdr-mp4-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrVp9Mp4Validation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        if(args.Length>0&&args[0]=="--vp9-hdr-overlays-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrVp9OverlayValidation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        if(args.Length>0&&args[0]=="--vp9-hdr-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrVp9Validation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        // Synthetic audio-only sources; no forms, real devices or user INI.
        if(args.Length>0&&args[0]=="--audio-only-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=WebmValidation.RunAudioOnlyAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        // Synthetic video/audio sources; no forms, real devices or user INI.
        if(args.Length>0&&args[0]=="--webm-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=WebmValidation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        if(args.Length>0&&args[0]=="--ffv1-hdr-check")
        {
            if(args.Length is <3 or >6){Environment.ExitCode=2;return;}
            try{var result=HdrOverlayValidation.RunAsync(args[1],args[2],ffv1:true,ffv1Chroma:args.Length>=4?args[3]:"420",ffv1Encoder:args.Length>=5?args[4]:"CPU",ffv1Device:args.Length==6?args[5]:null).GetAwaiter().GetResult();Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        // Synthetic HDR composition and production-session validation only.
        if(args.Length>0&&args[0]=="--hdr-overlay-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrOverlayValidation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        // Explicit screen diagnostic: no forms, no user INI, no input injection.
        if(args.Length>0&&args[0]=="--hdr-screen-check")
        {
            if(args.Length!=3){Environment.ExitCode=2;return;}
            try{var result=HdrScreenValidation.RunAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}return;
        }
        // Headless diagnostic: never initialize forms, capture a screen or load/save a profile.
        if(args.Length>0&&args[0] is "--hdr-amd-check" or "--hdr-x265-check" or "--hdr-amd-pipeline-check")
        {
            if(args.Length!=3){Console.Error.WriteLine("Usage: "+args[0]+" <tools-folder> <output-folder>");Environment.ExitCode=2;return;}
            try{var result=(args[0] switch{"--hdr-amd-check"=>HdrAmdValidation.RunAsync(args[1],args[2]),"--hdr-x265-check"=>HdrX265Validation.RunAsync(args[1],args[2]),_=>HdrAmdPipelineValidation.RunAsync(args[1],args[2])}).GetAwaiter().GetResult();Console.WriteLine(result.Directory);Environment.ExitCode=result.Passed?0:1;}
            catch(Exception error){Console.Error.WriteLine(error);Environment.ExitCode=1;}
            return;
        }
        // To customize application configuration such as set high DPI settings or default font,
        // see https://aka.ms/applicationconfiguration.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        if(args.Length>1&&args[0]=="--hotkey-notice-test")Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.EnableVisualStyles();
#if SNAPREC_RELEASE_TESTS
        if(args.Length>=2&&args[0]=="--display-recovery-review-test"){DisplayRecoveryReviewTests.Run(Path.GetFullPath(args[1]),args.Contains("--tiles-only")).GetAwaiter().GetResult();return;}
#endif
        if(args.Length>1&&args[0]=="--capture-naming-test"){CaptureNamingTests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1&&args[0]=="--notice-dx-test"){RunScreenshotUiTest(()=>NoticeAndDxTests.Run(Path.GetFullPath(args[1])));return;}
        if(args.Length==3&&args[0]=="--game-fps-live-check"){GameFpsLiveCheck.Run(int.Parse(args[1]),Path.GetFullPath(args[2]));return;}
        if(args.Length>1&&args[0]=="--game-fps-test"){GameFpsTests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1&&args[0]=="--game-fps-final-test"){GameFpsTests.Run(Path.GetFullPath(args[1]),true);return;}
        if(args.Length>1&&args[0] is "--legacy-draw-test" or "--legacy-draw-baseline"){LegacyDrawTests.Run(Path.GetFullPath(args[1]),args[0]=="--legacy-draw-baseline");return;}
        if(args.Length>1&&args[0]=="--directx-screenshot-test"){RunScreenshotUiTest(()=>DirectXScreenshotTests.Run(Path.GetFullPath(args[1])));return;}
        if(args.Length>1&&args[0]=="--directx-screenshot-final-test"){RunScreenshotUiTest(()=>DirectXScreenshotTests.Run(Path.GetFullPath(args[1]),true));return;}
        if(args.Length>1&&args[0]=="--directx-screenshot-warm-test"){RunScreenshotUiTest(()=>DirectXScreenshotTests.Run(Path.GetFullPath(args[1]),focused:true,prewarm:true));return;}
        if(args.Length>1&&args[0] is "--legacy-overlay-baseline" or "--legacy-overlay-sweep" or "--legacy-format-sweep"){DxVersionSweepTests.Legacy(Path.GetFullPath(args[1]),args[0]=="--legacy-overlay-baseline",args[0]=="--legacy-format-sweep");return;}
        if(args.Length>1&&args[0] is "--dx12-format-sweep" or "--dx12-format-baseline"){DxVersionSweepTests.Dx12(Path.GetFullPath(args[1]),args[0]=="--dx12-format-baseline");return;}
        if(args.Length>1&&args[0]=="--dxgi-tenbit-test"){DxgiOverlayTests.Run(Path.GetFullPath(args[1]),false,true);return;}
        if(args.Length==3&&args[0] is "--game-connection-check" or "--game-recording-check"){GameConnectionDiagnostics.Check(int.Parse(args[1]),Path.GetFullPath(args[2]),args[0]=="--game-recording-check");return;}
        if(args.Length==4&&args[0]=="--game-connection-check"&&int.TryParse(args[3],out int sampleMs)){GameConnectionDiagnostics.Check(int.Parse(args[1]),Path.GetFullPath(args[2]),sampleMilliseconds:Math.Clamp(sampleMs,1000,30000));return;}
        if(args.Length>1&&args[0]=="--legacy-hook-regression"){DxgiOverlayTests.LegacyFrames(Path.GetFullPath(args[1]));return;}
        if(args.Length>1&&args[0] is "--dxgi-overlay-test" or "--dxgi-overlay-baseline"){DxgiOverlayTests.Run(Path.GetFullPath(args[1]),args[0]=="--dxgi-overlay-baseline");return;}
        if(args.Length>1&&args[0] is "--game-auto-test" or "--game-auto-ui-test"){GameAutoDetectTests.Run(Path.GetFullPath(args[1]),args[0]=="--game-auto-test");return;}
        Application.SetCompatibleTextRenderingDefault(false);
        Application.AddMessageFilter(new NumericInputBehavior());
        Application.AddMessageFilter(new AppButtonDrawing());
        try
        {
#if SNAPREC_RELEASE_TESTS
            if(args.Length>1&&args[0]=="--multichannel-audio-test"){Release171Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1&&args[0]=="--review-173-test"){Release173Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-174-test"){Release174Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-175-test"){Release175Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-176-test"){Release176Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-183-test"){Release183Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-184-test"){Release184Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-185-test"){Release185Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-186-test"){Release186Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-187-test"){Release187Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-188-test"){Release188Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-189-test"){Release189Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
        if(args.Length>1&&args[0]=="--review-190-test"){Release190Tests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1&&args[0]=="--review-191-test"){Release191Tests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1&&args[0]=="--review-192-test"){Release192Tests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1&&args[0]=="--review-193-test"){Release193Tests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1&&args[0]=="--review-194-test"){Release194Tests.Run(Path.GetFullPath(args[1]),args.Contains("--gpu"));return;}
        if(args.Length>1&&args[0]=="--review-195-test"){Release195Tests.Run(Path.GetFullPath(args[1]),args.Contains("--gpu"));return;}
        if(args.Length>1&&args[0]=="--review-196-test"){Release196Tests.Run(Path.GetFullPath(args[1]),args.Contains("--gpu"));return;}
        if(args.Length>1&&args[0]=="--review-197-test"){Release197Tests.Run(Path.GetFullPath(args[1]),args.Contains("--gpu"));return;}
        if(args.Length>1&&args[0]=="--review-198-test")
        {
            using var host=new Form{Text="FreedomSnapRec capture test",ShowInTaskbar=false,ClientSize=new Size(320,180)};
            host.Shown+=async (_,_)=>{try{IntPtr window=host.Handle;await Task.Run(()=>Release198Tests.Run(Path.GetFullPath(args[1]),window));}finally{host.Close();}};
            Application.Run(host);return;
        }
            if(args.Length>1&&args[0]=="--review-182-test"){Release182Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-181-test"){Release181Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-180-test"){Release180Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-179-test"){Release179Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-178-test"){Release178Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1&&args[0]=="--review-177-test"){Release177Tests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--release149-layout-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release149Tests.RenderLayouts(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release149-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release149Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release148-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release148Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release147-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release147Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release146-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release146Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release145-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release145Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release144-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release144Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release143-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release143Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release142-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release142Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release141-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release141Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release140-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release140Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release139-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release139Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release138-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release138Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release137-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release137Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release136-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release136Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release135-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release135Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release134-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release134Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release133-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release133Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release132-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release132Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release131-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release131Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release130-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release130Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>2 && args[0]=="--release100-codec-smoke") {Release100Tests.CodecSmoke(Path.GetFullPath(args[1]),Path.GetFullPath(args[2]));return;}
            if(args.Length>2 && args[0]=="--release100-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release100Tests.Run(Path.GetFullPath(args[1]),Path.GetFullPath(args[2]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0] is "--release99-test" or "--release99-ui-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release99Tests.Run(Path.GetFullPath(args[1]),args[0]=="--release99-ui-test");}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release98-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release98Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release96-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release96Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release95-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release95Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release94-test") {Release94Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release93-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release93Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release92-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release92Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release91-live-test") {Release91LiveTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release91-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release91Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release90-test") {Release90Tests.Run(Path.GetFullPath(args[1]));return;}
#endif
            if(args.Length>1 && args[0]=="--audio-gain-ui-test") {AudioGainTests.Run(Path.GetFullPath(args[1]),uiOnly:true);return;}
#if SNAPREC_RELEASE_TESTS
            if(args.Length>1 && args[0]=="--release89-test") {Release89Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release88-capture-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release88CaptureTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release88-test") {Release88Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release66-recording-test") {Release66RecordingTests.Run(Path.GetFullPath(args[1]));return;}
#endif
            if(args.Length>2 && args[0]=="--startup-benchmark") {StartupBenchmarks.Run(Path.GetFullPath(args[1]),args[2]);return;}
            if(args.Length>1 && args[0]=="--picker-perf-test") {PickerLatencyBenchmark.Run(Path.GetFullPath(args[1]));return;}
#if SNAPREC_RELEASE_TESTS
            if(args.Length>1 && args[0]=="--release86-test") {Release86Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release85-test") {Release85Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release84-test") {Release84Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release83-test") {Release83Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release82-test") {Release82Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release81-test") {Release81Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release80-test") {Release80Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release79-test") {Release79Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release78-test") {Release78Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release77-test") {Release77Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release76-test") {Release76Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release75-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(_,_)=>host.BeginInvoke(new Action(()=>{try{Release75Tests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--release74-test") {Release74Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release73-test") {var testDir=Path.GetFullPath(args[1]);Directory.CreateDirectory(testDir);Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);Application.ThreadException+=(_,e)=>File.AppendAllText(Path.Combine(testDir,"thread-errors.txt"),e.Exception.ToString()+"\n");AppDomain.CurrentDomain.UnhandledException+=(_,e)=>File.AppendAllText(Path.Combine(testDir,"fatal-errors.txt"),e.ExceptionObject.ToString());Release73Tests.Run(testDir);return;}
            if(args.Length>1 && args[0]=="--release72-test") {Release72Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release70-test") {Release70Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release68-test") {Release68Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release67-test") {Release67Tests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--release66-test") {Release66Tests.Run(Path.GetFullPath(args[1]));return;}
#endif
            if(args.Length>1 && args[0]=="--drawing-window-color-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DrawingWindowColorTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--drawing-refinements-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DrawingRefinementTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--drawing-features-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DrawingFeatureTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--drawing-interaction-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DrawingInteractionTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--input-stability-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{InputStabilityTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--drawing-options-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DrawingOptionsTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--drawing-improvements-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DrawingImprovementTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--display-fix-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DisplayFixTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--drawing-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DrawingTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--text-overlay-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{TextOverlayTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--dialog-layout-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{DialogLayoutTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--settings-menus-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{SettingsMenusTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--mouse-input-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{MouseInputTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--live-webcam-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{LiveWebcamTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--settings-options-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{SettingsOptionsTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--mouse-effects-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{MouseEffectTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--webcam-live-layout-preview") {WebcamLivePreviewTests.RenderLayout(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--webcam-live-preview-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{WebcamLivePreviewTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--webcam-overlay-desktop-test") {Application.Run(new WebcamOverlayDesktopTests(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--webcam-overlay-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{WebcamOverlayTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--webcam-catalog-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{WebcamCatalogTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--webcam-preview-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{WebcamPreviewTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--webcam-zoom-test") {WebcamZoomTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--settings-wheel-test") {SettingsWheelTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--webcam-crop-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{WebcamCropTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--webcam-only-ui-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{WebcamOnlyUiTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--webcam-recording-test") {WebcamRecordingTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--webcam-settings-test") {using var host=new Form{ShowInTaskbar=false,WindowState=FormWindowState.Minimized};host.Shown+=(s,e)=>host.BeginInvoke(new Action(()=>{try{WebcamSettingsTests.Run(Path.GetFullPath(args[1]));}finally{host.Close();}}));Application.Run(host);return;}
            if(args.Length>1 && args[0]=="--audio-gain-ui-test") {AudioGainTests.Run(Path.GetFullPath(args[1]),uiOnly:true);return;}
            if(args.Length>1 && args[0]=="--audio-gain-test") {AudioGainTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--cursor-thread-test") {Application.Run(new CursorThreadTests(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--area-edges-test") {AreaEdgesTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--shortcut-focus-test") {ShortcutFocusTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--live-cursor-unit-test") {Application.Run(new LiveCursorTests(Path.GetFullPath(args[1]),testDesktop:false));return;}
            if(args.Length>1 && args[0]=="--live-cursor-test") {Application.Run(new LiveCursorTests(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--m4a-shortcut-test") {M4aShortcutTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--local-global-test") {LocalGlobalShortcutTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--audio-toggle-test") {AudioToggleTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--hotkey-notice-test") {HotkeyNoticeTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--target-shortcuts-test") {TargetShortcutTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--function-ui-test") {FunctionUiTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--keyframe-ui-test") {KeyframeUiTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--area-paint-test") {AreaPaintTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--preset-manager-test") {PresetManagerTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--profile-conflict-ui-test") {PresetManagerTests.CheckProfileConflict(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--gpu-presets-test") {GpuPresetTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--tools-names-test") {ToolsNamesTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--pending-settings-test") {PendingSettingsTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--webcam-toolbar-test") {WebcamToolbarTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--first-frame-test") {Application.Run(new FirstFrameTests(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--live-audio-windows-test") {Application.Run(new LiveAudioWindowsTests(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--live-audio-test") {LiveAudioTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--live-audio-crash-child") {LiveAudioTests.CrashChild(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--faststart-test") {FastStartTests.Run(Path.GetFullPath(args[1]));return;}
#if SNAPREC_RELEASE_TESTS
            if(args.Length>1 && args[0]=="--release09-test") {Release09Tests.Run(Path.GetFullPath(args[1]));return;}
#endif
#if SNAPREC_RELEASE_TESTS
            if(args.Length>1 && args[0]=="--recovery-ui-test") {RecoveryUiTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--lossless-recovery-test") {LosslessRecoveryTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--flac-audio-test") {FlacAudioTests.Run(Path.GetFullPath(args[1]));return;}
#endif
            if(args.Length>1 && args[0]=="--recovery-test") {Task.Run(()=>RecoveryTests.Run(Path.GetFullPath(args[1]))).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--recovery-crash-child") {RecoveryTests.CrashChild(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--recording-screenshot-test") {RunScreenshotUiTest(()=>RecordingScreenshotTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--screenshot-speed-test") {RunScreenshotUiTest(()=>ScreenshotSpeedTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--screenshot-queue-test") {RunScreenshotUiTest(()=>ScreenshotQueueTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--pending-ui-test") {PendingUiTests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1 && args[0]=="--amd-hevc-size-test") {AmdHevcSizeTests.Run(Path.GetFullPath(args[1]));return;}
        if(args.Length>1 && args[0]=="--tools-folder-trust-test") {ToolsFolderTrustTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--program-folder-test") {ProgramFolderTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--encoder-preflight-test") {EncoderPreflightTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--markdown-help-test") {MarkdownHelpTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--sound-preview-test") {SoundPreviewTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--screenshot-sound-test") {RunScreenshotUiTest(()=>ScreenshotSoundTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--timing-active-window-test") {RunScreenshotUiTest(()=>TimingActiveWindowTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--picker-render-test") {PickerRenderTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--motion-scroll-test") {MotionScrollTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--hotkey-picker-test") {RunScreenshotUiTest(()=>HotkeyPickerTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--capture-selection-test") {RunScreenshotUiTest(()=>CaptureSelectionTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--output-names-test") {OutputNameTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--name-reservation-child") {OutputNameTests.Child(Path.GetFullPath(args[1]),false);return;}
            if(args.Length>1 && args[0]=="--name-lock-child") {OutputNameTests.Child(Path.GetFullPath(args[1]),true);return;}
            if(args.Length>1 && args[0]=="--compact-restore-test") {CompactRestoreTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--storage-ui-test") {StorageUiTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--help-ui-test") {HelpUiTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--lossless-test") {LosslessTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--screenshot-test") {RunScreenshotUiTest(()=>ScreenshotTests.Run(Path.GetFullPath(args[1])));return;}
            if(args.Length>1 && args[0]=="--compact-quality-test") {CompactQualityTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--quality-test") {QualityTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--flow-stability-test") {FlowStabilityTests.Run(Path.GetFullPath(args[1]),args.Length>2?args[2]:null);return;}
            if(args.Length>1 && args[0]=="--pending-update-test") {PendingUpdateTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--queue-settings-test") {QueueSettingsTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--settings-update-test") {SettingsUpdateTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--target-test") {TargetTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>1 && args[0]=="--localization-test") {LocalizationTests.Run(Path.GetFullPath(args[1]));return;}
            if(args.Length>0 && args[0]=="--self-test") {Application.Run(new TestHarness(args.Length>1?args[1]:Path.Combine(AppContext.BaseDirectory,"QA")));return;}
            if(args.Length>1 && args[0]=="--audio-test") {Application.Run(new AudioTestHarness(args[1]));return;}
            if(args.Length>1 && args[0]=="--improvement-test") {ImprovementTests.Run(args[1]).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--direct-test") {DirectEncodingTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--movement-test") {MovementTests.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();return;}
            if(args.Length>1 && args[0]=="--direct-capture-test") {Application.Run(new DirectCaptureTests(args[1]));return;}
            if(args.Length>1 && args[0]=="--direct-session-test") {Application.Run(new DirectCaptureTests(args[1],synthetic:true));return;}
            if(args.Length>1 && args[0]=="--ui-preview")
            {
                using var preview=new MainForm(new Settings(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!,"preview.ini")),preview:true);
                preview.Shown+=(s,e)=> {using var bitmap=new Bitmap(preview.Width,preview.Height);preview.DrawToBitmap(bitmap,new Rectangle(Point.Empty,preview.Size));bitmap.Save(args[1]);preview.Close();};
                Application.Run(preview);return;
            }
            try{ThemeFiles.EnsureBuiltins();}catch(Exception error)when(error is IOException or UnauthorizedAccessException){System.Diagnostics.Debug.WriteLine(error);}
            string path=ProfilePaths.Resolve(args,AppContext.BaseDirectory);
            var settings=new Settings(path);
            var languageError=L.Load(settings.Language);
            if(languageError is not null)HelpService.ShowText(null,"FreedomSnapRec",L.T("language.invalid",languageError));
            string key=ProfileFileIdentity.LockKey(settings.ConfigPath);
            // Each profile has an independent product-scoped instance lock.
            using var mutex=new Mutex(true,"Local\\FreedomSnapRec_"+key,out bool created);
            if(!created){HelpService.ShowText(null,"FreedomSnapRec",L.T("ui.118"));return;}
            // Before anything resolves or runs the tools: the folder may come from someone else's settings file.
            ToolsFolderTrust.ConfirmAtStartup(settings);
            FfmpegSetupForm.OfferIfMissing(settings);
            D3D12HookConnection.Warmup();
            while(true){using var main=new MainForm(settings);Application.Run(main);if(!main.ResetRequested)break;settings=new Settings(path);L.Load(settings.Language);ToolsFolderTrust.ConfirmAtStartup(settings);}
            D3D12HookConnection.SaveAddressCachesOnExit().GetAwaiter().GetResult();
        }
        catch(Exception e){HelpService.ShowText(null,L.T("ui.119"),e.ToString());}
    }    
}



