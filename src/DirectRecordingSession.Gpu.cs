using System.Diagnostics;
namespace FreedomSnapRec;
public sealed partial class DirectRecordingSession
{
 readonly bool allowGpuMemory;GpuVideoEncoder? gpuVideo;
 internal bool UsingGpuMemoryPath{get;private set;}
 internal int GpuCompatibilityUploads{get;private set;}
 internal int GpuEncodedFrames{get;private set;}
 internal int GpuFreshFrames{get;private set;}
 internal int GpuRepeatedFrames{get;private set;}
 internal int GpuOverlayOnlyFrames{get;private set;}
 internal GpuVideoEncoder.Metrics? GpuMemoryStats{get;private set;}
 internal Func<GpuVideoEncoder,int>? GpuCaptureForTest{get;set;}
 internal Action<GpuVideoEncoder>? GpuRestoreForTest{get;set;}
 void CaptureGpuFrames()
 {
  var gpu=gpuVideo!;IFrameSource? compatible=null;bool usableImage=false,began=false,probing=false;var location=settings.Area.Location;long nextFrame=0,forced=0,appliedResume=0;TimeSpan previous=TimeSpan.Zero;bool hasFrame=false;
  try
  {
   using var meter=new FpsOverlayMeter();
   Stream output=encoder!.StandardInput.BaseStream;
   var pipe=gpu.BFrames==0?new EncodedVideoPipe(output,gpu.Options.Width,gpu.Options.Height,settings.Fps,settings.Codec):
       new EncodedVideoPipe(output,gpu.Options.Width,gpu.Options.Height,settings.Fps,gpu.Options.Depth);
   byte[]? pixels=null,readPixels=null;
   bool discardedRead=false,uploadedBackgroundHasCursor=false,uploadPending=false;
   bool captureClosed=false,reopenCompatible=false;
   bool restoreAfterMove=false;
   long restoreAt=0,probeDeadline=0;
   var displayRecovery=DisplayCaptureRecovery.Applies(settings)&&GpuCaptureForTest is null?new DisplayCaptureRecovery(settings.Area,RecordingMilliseconds):null;
   if(GpuCaptureForTest is null)
   {
    try{gpu.BeginCapture(settings);began=true;}
    catch(IOException error){System.Diagnostics.Debug.WriteLine(error);var copy=settings.Snapshot();copy.Cursor=false;compatible=CreateFrameSource(copy);readPixels=new byte[settings.Area.Width*settings.Area.Height*(IsHdr?8:4)];}
   }
   IntPtr windowMonitor=IntPtr.Zero;
   if(IsHdr&&settings.CaptureTarget=="Window")
       windowMonitor=compatible is HdrScreenSource hdrSource?hdrSource.WindowMonitor:began?gpu.WindowMonitor:IntPtr.Zero;
   using var layers=new GpuOverlayComposer(gpu,settings,HdrWhiteForTest,windowMonitor);
   bool ready=false,pending=false,fresh=false;long drawingTimestamp=0,cameraVersion=-1;int priorText=-1,priorFps=-1;bool priorCursor=customCursorEnabled;double next=0;var wait=Stopwatch.StartNew();
   var priorEffects=settings.MouseEffects;
   double hdrWhite=0;
   bool fixedRate=IsHdr||settings.FixedFps||settings.Container=="avi";
   bool keyframeSeconds=KeyframeOptions.Seconds(settings);
   double keyframeInterval=(double)settings.KeyframeInterval;
   double nextVfrKeyframe=0;
   double frameInterval=1.0/settings.Fps;
   int submitted=0;
   double lastChange=double.NegativeInfinity;
   bool publishWhileIdle=PublishGpuVfrWhileIdle;
   var unpublished=publishWhileIdle&&gpu.BFrames>0?new HashSet<long>():null;
   double publishAfter=0;
   int publishThrough=0;
   using var highlight=new StationaryMouseHighlight();
   Func<MouseEffectFrame> readMouse=ReadRecordingMouse;
   void Drain()
   {
    while(gpu.ReadDelayed() is {} packet)
    {
     pipe.Frame(packet.Packet.Span,packet.Time,packet.Key);EncoderWriteCompleted();GpuEncodedFrames++;
     // Pass a reorder group plus a packet so the demuxer can resolve decoding
     // timestamps and the muxer can write the cluster containing this change.
     if(unpublished?.Remove(packet.Time.Ticks/1000)==true)publishThrough=GpuEncodedFrames+gpu.BFrames+2;
    }
   }
   void Emit(TimeSpan time,bool repeat)
   {
    bool vfrSeconds=keyframeSeconds&&!fixedRate;
    double keyframePosition=keyframeSeconds?time.TotalSeconds:submitted;
    bool force=keyframeInterval>0&&keyframePosition>=(vfrSeconds?nextVfrKeyframe:forced*keyframeInterval);
    if(force)
    {
     if(vfrSeconds)nextVfrKeyframe=keyframePosition+keyframeInterval;
     else forced++;
    }
    if(publishWhileIdle&&!repeat)
    {
     publishAfter=time.TotalSeconds+Math.Max(.75,frameInterval);
     if(unpublished is null)publishThrough=GpuEncodedFrames+3;
     else unpublished.Add(time.Ticks/1000);
    }
    if(gpu.BFrames>0){gpu.Submit(time,force,repeat);EncoderWriteCompleted();Drain();}
    else{var p=repeat?gpu.Repeat(time,force):gpu.Encode(time,force);pipe.Frame(p.Packet.Span,time,p.Key);EncoderWriteCompleted();GpuEncodedFrames++;}
    // Small packets can be held in the process's stdin buffer even after
    // the encoder returns them. Checkpoints must move them to the muxer.
    if(publishWhileIdle&&repeat)output.Flush();
    if(repeat)GpuRepeatedFrames++;
    else if(fresh){GpuFreshFrames++;fresh=false;}
    else GpuOverlayOnlyFrames++;
    submitted++;
   }
   // A move across adapters can force uploads. Keep that input running
   // until the GPU has supplied a frame for the same location and epoch.
   void CancelProbe()
   {
    if(!probing)return;
    gpu.EndCapture();probing=false;
   }
   bool TryDirectFrame()
   {
    long now=Environment.TickCount64;
    try
    {
     if(!probing)
     {
      if(restoreAt==0||now<restoreAt)return false;
      restoreAt=0; // One attempt per settled move.
      var candidate=settings.Snapshot();candidate.Area=new(location,settings.Area.Size);
      if(!gpu.SupportsArea(candidate))return false;
      probing=true;
      gpu.BeginCapture(candidate);
      probeDeadline=Environment.TickCount64+400;
     }
     if(now<probeDeadline)return gpu.ReadCapture()==1;
    }
    catch(Exception error) when(DisplayCaptureRecovery.IsOpenError(error)){Debug.WriteLine(error);}
    CancelProbe();return false;
   }
   void CloseLostDisplay(bool useCompatible)
   {
    CancelProbe();restoreAfterMove=false;restoreAt=0;
    displayRecovery!.Lost();
    reopenCompatible=useCompatible;
    compatible?.Dispose();compatible=null;
    if(began){gpu.EndCapture();began=false;}
    captureClosed=true;usableImage=false;
   }
   while(!cancellation.IsCancellationRequested)
   {
    audio?.ThrowIfFailed();if(encoder.HasExited)throw new IOException(L.T("ui.149"));
    Point requested;bool paused;long readEpoch,resume;
    lock(gate){requested=requestedArea.Location;paused=Paused;readEpoch=screenPauseEpoch;resume=screenResumedAt;}
    if(paused){CancelProbe();Thread.Sleep(20);continue;}
    if(settings.CaptureTarget=="Window")
    {
     if(WindowCapture.TryTargetBounds(new IntPtr(settings.CaptureWindowHandle),settings.CaptureWindowClientOnly,out var bounds)&&bounds.Location!=location)
     {location=bounds.Location;pending=true;}
    }
    else if(requested!=location)
    {
     CancelProbe();
     location=requested;displayRecovery?.Move(new(location,settings.Area.Size));pending=true;
     if(!captureClosed)
     {
      try
      {
       if(compatible is not null){compatible.MoveTo(requested);usableImage=false;}
       else try{gpu.MoveCapture(requested);}catch(IOException)
       {
        if(began){gpu.EndCapture();began=false;}
        // Desktop Duplication cannot open the same output twice here.
        restoreAfterMove=!IsHdr&&settings.CaptureTarget=="Rectangle"&&settings.CaptureApi=="WindowsGraphicsCapture";
        var copy=settings.Snapshot();copy.Area=new(requested,settings.Area.Size);copy.Cursor=false;
        compatible=BuildFrameSource(copy,moving:true,hasPriorCanvas:ready);readPixels??=new byte[settings.Area.Width*settings.Area.Height*(IsHdr?8:4)];usableImage=false;
       }
      }
      catch(Exception e) when(ready&&displayRecovery is not null&&DisplayCaptureRecovery.IsOpenError(e))
      {Debug.WriteLine(e);CloseLostDisplay(useCompatible:true);}
      if(restoreAfterMove)restoreAt=Environment.TickCount64+240;
     }
    }
    if(ready&&displayRecovery?.Expired==true){sourceStopReason=L.T("capture.displayDisconnected");Stop();break;}
    bool targetChanged=ready&&displayRecovery?.TargetChanged()==true;
    if(!targetChanged&&captureClosed&&displayRecovery?.CanOpen()==true)
    {
     var copy=settings.Snapshot();copy.Area=new(location,settings.Area.Size);copy.Cursor=false;
     try
     {
      if(!reopenCompatible)
      {
       try{gpu.BeginCapture(copy);began=true;}
       catch(IOException error){Debug.WriteLine(error);reopenCompatible=true;}
      }
      if(reopenCompatible)
      {
       readPixels??=new byte[settings.Area.Width*settings.Area.Height*(IsHdr?8:4)];
       compatible=OpenFrameSource(copy,displayRecovery.HasMoved);
      }
      captureClosed=false;appliedResume=0;
     }
     catch(Exception e) when(DisplayCaptureRecovery.IsOpenError(e)){Debug.WriteLine(e);}
    }
    int hr=0;
    bool fromProbe=false;
    IFrameSource? retired=null;
    try
    {
     if(!targetChanged&&!captureClosed&&resume!=appliedResume)
     {
      CancelProbe();
      if(began)gpu.DiscardCaptureBefore(resume,keepPrevious:usableImage);
      else compatible?.ResumeCapture(resume,discardedRead);
      appliedResume=resume;discardedRead=false;
     }
     if(targetChanged)hr=DisplayCaptureRecovery.AccessLost;
     else if(restoreAfterMove&&ready&&!captureClosed&&compatible is not null&&displayRecovery?.Pending!=true&&TryDirectFrame())
     {hr=1;fromProbe=true;}
     else if(!captureClosed)hr=compatible is DesktopFrameSource desktop
         ?desktop.ReadRecordingBuffer(readPixels!,retainCanvas:false)
         :compatible is not null?compatible.Read(readPixels!):GpuCaptureForTest is {} capture?capture(gpu):gpu.ReadCapture();
     if(ready&&hr==0&&compatible is DesktopFrameSource {WaitingForLostTiles:true})displayRecovery?.Lost();
    }
    catch(Exception e) when(displayRecovery is not null&&DisplayCaptureRecovery.IsCaptureLost(e)){hr=DisplayCaptureRecovery.AccessLost;}
    if(DisplayCaptureRecovery.IsCaptureLost(hr)&&ready&&displayRecovery is not null)
    {
     CloseLostDisplay(captureClosed?reopenCompatible:compatible is not null);hr=0;
    }
    if(hr<0)throw new IOException(L.T("capture.readError",hr));
    TimeSpan time;
    bool validRead;
    lock(gate)
    {
     if(cancellation.IsCancellationRequested)break;
     validRead=!Paused&&readEpoch==screenPauseEpoch&&(!fromProbe||requestedArea.Location==location);
     if(!validRead)
     {
      discardedRead=true;
      if(hr==1&&GpuCaptureForTest is not null&&GpuRestoreForTest is null)usableImage=false;
     }
     else if(hr==1)
     {
      if(fromProbe)
      {
       retired=compatible;compatible=null;
       probing=restoreAfterMove=uploadPending=discardedRead=false;began=true;
       pixels=readPixels=null;
      }
      if(began)gpu.AcceptCapture();
      else if(compatible is not null)
      {
       uploadedBackgroundHasCursor=compatible.HasEmbeddedCursor;
       uploadPending=true;
       var previousPixels=pixels;pixels=readPixels!;readPixels=previousPixels??new byte[pixels.Length];
      }
      displayRecovery?.FrameReceived();usableImage=true;pending=fresh=true;
     }
     if(!ready&&validRead&&hr==1)
     {
      audio?.Start();recordingStartedAt=RecordingPauseBoundary.Change(clock,false).Timestamp;webcam?.Begin(()=>Elapsed);Active=true;Paused=false;
      ready=true;first.TrySetResult();
     }
     time=clock.Elapsed;
    }
    retired?.Dispose();
    if(!validRead)CancelProbe();
    if(hr==1&&validRead&&!clippingReported&&settings.CaptureTarget=="Window"&&settings.CaptureWindowClientOnly)
        CheckWindowClipping(began?gpu.WindowClipped:compatible?.WindowClipped==true);
    else if(hr==0&&validRead&&clippingSince.HasValue)CheckWindowClipping();
    var drawing=settings.Drawing.Snapshot;if(drawingTimestamp!=drawing.Timestamp){drawingTimestamp=drawing.Timestamp;pending=true;}
    int text=Volatile.Read(ref textVersion);if(text!=priorText){priorText=text;pending=true;}
    var effects=settings.MouseEffects;
    bool cursor=customCursorEnabled&&(compatible is null?gpu.CaptureNeedsCursor:!uploadedBackgroundHasCursor);
    if(priorEffects!=effects){priorEffects=effects;pending=true;}
    if(priorCursor!=cursor){priorCursor=cursor;pending=true;}
    if(webcam is {} camera&&camera.Version!=cameraVersion){cameraVersion=camera.Version;pending=true;}
    if(ready&&validRead)
    {
     double seconds=time.TotalSeconds;int fpsMode=settings.FpsDisplayMode;bool changed=meter.Update(Frames,seconds);
     var bounds=new Rectangle(location,settings.Area.Size);
     long slot=fixedRate?HdrTimeline.Slot(time,settings.Fps):-1;
     bool mouseChanged=seconds>=next&&(!fixedRate||slot>=nextFrame)&&
         highlight.NeedsFrame(effects,cursor,bounds,seconds,fixedRate?0:frameInterval,readMouse,bounds.Size,IsHdr?0:4);
     if(mouseChanged)pending=true;
     if(changed&&fpsMode==2||fpsMode!=priorFps&&(fpsMode==2||priorFps==2))pending=true;priorFps=fpsMode;
     if(IsHdr&&(highlight.HasVisibleLayer||textEnabled&&settings.TextOverlay.HasVisibleLayers||fpsMode==2||drawing.Enabled&&drawing.Items.Length>0||
        webcam?.Enabled==true&&settings.WebcamSaveMode=="Overlay"))
     {
      double white=layers.ReferenceWhite(location);
      if(white!=hdrWhite){hdrWhite=white;pending=true;}
     }
     bool publish=publishWhileIdle&&hasFrame&&seconds>=publishAfter&&
         (unpublished is {Count:>0}||GpuEncodedFrames<publishThrough);
     // A late capture must never emit an already written CFR slot.
     if(seconds>=next&&(usableImage&&pending||fixedRate&&hasFrame||publish)&&(!fixedRate||slot>=nextFrame))
     {
      bool render=usableImage&&(pending||!hasFrame);
      bool hasWebcam=false;
      if(render)
      {
       lock(gate)
       {
        if(cancellation.IsCancellationRequested)break;
        if(Paused||readEpoch!=screenPauseEpoch)continue;
        if(compatible is not null)
        {
         if(uploadPending||!gpu.TryRestoreUpload())
         {
          gpu.UploadCapture(pixels!,settings.Area.Size);GpuCompatibilityUploads++;uploadPending=false;
         }
        }
        else if(GpuRestoreForTest is {} restore)restore(gpu);else if(GpuCaptureForTest is null)gpu.RestoreCapture();
        hasWebcam=layers.Composite(location,webcam,highlight.Frame??readMouse(),cursor?highlight:null,textEnabled,fpsMode==2?meter.Render(settings):null);
       }
       if(!fixedRate&&!gpu.Changed())
       {
        pending=fresh=false;
        if(!publish){next=Math.Max(next+frameInterval,seconds);continue;}
        render=false;
       }
      }
      if(fixedRate){while(nextFrame<slot){Emit(TimeSpan.FromSeconds(nextFrame/(double)settings.Fps),hasFrame);hasFrame=true;nextFrame++;}Emit(TimeSpan.FromSeconds(slot/(double)settings.Fps),!render&&hasFrame);nextFrame=slot+1;}
      else Emit(time,!render&&hasFrame);
      if(render)lastChange=time.TotalSeconds;
      if(render&&hasWebcam)webcam?.MarkOverlayComposited();
      previous=time;hasFrame=true;Interlocked.Increment(ref count);pending=false;next=fixedRate?nextFrame/(double)settings.Fps:Math.Max(next+frameInterval,seconds);
     }
    }
    if(!ready&&wait.Elapsed.TotalSeconds>5)throw new TimeoutException(L.T("ui.151"));
    double remaining=next-Elapsed.TotalSeconds;
    // Desktop Duplication has no frame-arrival event. Keep polling by the
    // requested frame interval even when no change is waiting to be encoded.
    // While the picture is changing, that interval would step over the arrivals and skip frames.
    bool pollForFrames=compatible is not null||settings.CaptureTarget!="Window"&&settings.CaptureApi=="DesktopDuplication";
    double idle=pollForFrames&&time.TotalSeconds-lastChange<ActivePollSeconds?Math.Min(.001,frameInterval):frameInterval;
    double delay=!ready?.02:!fixedRate&&!pending&&hr==0&&remaining<=0?idle:remaining;
    bool pollTiles=fixedRate&&compatible is DesktopFrameSource {HasMultipleParts:true};
    gpu.WaitForFrame(Math.Clamp(delay,.0005,pollTiles?.004:.02));
   }
   TimeSpan duration=Elapsed;
   if(hasFrame)
   {
    if(fixedRate)
     while(nextFrame<HdrTimeline.End(duration,settings.Fps)){Emit(TimeSpan.FromSeconds(nextFrame/(double)settings.Fps),true);nextFrame++;}
    else if(ShouldWriteEndFrame(duration-previous))Emit(duration,true);
   }
   if(gpu.BFrames>0)
   {
    gpu.Finish();Drain();
    if(GpuEncodedFrames!=submitted)throw new IOException("NVENC did not return all submitted frames.");
   }
  }
  catch(Exception error){first.TrySetException(error);cancellation.Cancel();throw;}
  finally
  {
   try{try{compatible?.Dispose();}finally{try{if(began||probing)gpu.EndCapture();GpuMemoryStats=gpu.Stats();}finally{gpu.Dispose();}}}finally{gpuVideo=null;frames.Writer.TryComplete();framePool.Clear();captureFinished.TrySetResult();try{encoder!.StandardInput.Close();}catch{}}
  }
 }

}
