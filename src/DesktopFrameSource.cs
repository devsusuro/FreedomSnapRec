namespace FreedomSnapRec;

// Keep the native single-monitor crop as the fast path. Compose only when the
// requested canvas crosses display boundaries or includes desktop-free pixels.
internal sealed class DesktopFrameSource:DirectRecordingSession.IFrameSource,DirectRecordingSession.ICursorFrameSource
{
    internal sealed record Tile(Rectangle Monitor,Rectangle Source,Rectangle Content);
    sealed class Part(Tile tile)
    {
        internal Tile Tile=tile;internal DesktopTileWorker? Source;
        internal DesktopTileWorker? Opening;
        internal Task? Preparing;
        internal (Point Location,bool Cursor,long Resume) Prepared;
        internal long RetryAt;
        internal byte[]? Pixels;
        internal Rectangle EmbeddedCursor;
        internal long BackgroundRevision;
        Rectangle previousEmbedded;
        byte[]? previous,first,second,spare;
        internal bool Ready,Updated,StartedRead;
        bool previouslyReady;
        long previousRetry;
        int ByteCount=>checked(Tile.Source.Width*Tile.Source.Height*4);
        internal byte[] WorkBuffer(bool keepPrevious=false)
        {
            if(first is null||first!=Pixels&&(!keepPrevious||first!=previous))return first??=new byte[ByteCount];
            if(second is null||second!=Pixels&&(!keepPrevious||second!=previous))return second??=new byte[ByteCount];
            return spare??=new byte[ByteCount];
        }
        internal void RetainPixels()
        {
            if(!Ready||Pixels is null||ReferenceEquals(Pixels,first)||ReferenceEquals(Pixels,second)||ReferenceEquals(Pixels,spare))return;
            var owned=WorkBuffer();
            Buffer.BlockCopy(Pixels,0,owned,0,ByteCount);
            Pixels=owned;
        }
        internal void Accept(byte[] next,Rectangle embedded=default)
        {
            previous=Pixels;previouslyReady=Ready;previousRetry=RetryAt;RetryAt=0;
            previousEmbedded=EmbeddedCursor;EmbeddedCursor=embedded;
            Pixels=next;Ready=true;Updated=true;
        }
        internal void InvalidateLocation()
        {
            Ready=false;previouslyReady=false;
        }
        internal void RollBack()
        {
            Pixels=previous;previous=null;
            EmbeddedCursor=previousEmbedded;
            Ready=previouslyReady;RetryAt=previousRetry;Updated=false;
        }
    }
    readonly Settings settings;readonly Func<Rectangle[]> monitors;readonly Func<Settings,DirectRecordingSession.IFrameSource> factory;
    readonly Dictionary<Rectangle,DesktopTileWorker> parked=new(),retiring=new();
    List<Part> parts=new();Rectangle area;bool dirty=true,emittedLayout,disposed,cursor,hasMoved,hasPriorCanvas;Rectangle[] layout=[];long nextLayoutCheck,resumeAt;
    Rectangle[]? gaps;
    bool sharedPointer,overlappingTiles;
    long backgroundRevision;
    struct PointerState
    {
        internal Rectangle Owner;
        internal Point? Position;
        internal long Timestamp,LastVisible,ShapeTime;
        internal DesktopTilePointer? Shape;
    }
    PointerState pointer,previousPointer;
    readonly record struct DrawnCanvas(byte[]? Pixels,Rectangle Cursor,long BackgroundRevision);
    DrawnCanvas lastCanvas,otherCanvas;
    sealed class CursorUpdate
    {
        internal readonly HashSet<DesktopTileWorker> Attempted=new();
        internal DesktopTileWorker? Worker;
        internal Task? Pending;
        internal Exception? Failure;
    }
    CursorUpdate? cursorUpdate;
    internal bool WaitingForLostTiles{get;private set;}
    internal DesktopFrameSource(Settings settings,Func<Rectangle[]>? monitors=null,Func<Settings,DirectRecordingSession.IFrameSource>? factory=null)
        :this(settings,false,monitors,factory){}
    internal DesktopFrameSource(Settings settings,bool moving,Func<Rectangle[]>? monitors=null,Func<Settings,DirectRecordingSession.IFrameSource>? factory=null,bool hasPriorCanvas=false)
    {
        hasMoved=moving;this.hasPriorCanvas=hasPriorCanvas;
        this.settings=settings;this.monitors=monitors??(()=>Screen.AllScreens.Select(s=>s.Bounds).ToArray());this.factory=factory??(s=>new DirectRecordingSession.NativeSource(s));area=settings.Area;cursor=settings.Cursor&&!settings.MouseEffects.Required;
        try{Configure(area);}catch{Dispose();throw;}
    }
    internal static IReadOnlyList<Tile> Plan(Rectangle area,IEnumerable<Rectangle> monitors,bool moving=false)
    {
        var result=new List<Tile>();foreach(var monitor in monitors)
        {
            var content=Rectangle.Intersect(area,monitor);if(content.Width<=0||content.Height<=0)continue;
            // Keep fixed captures tight. Once moved, stable crop sizes avoid
            // recreating the native capture as the area slides along an edge.
            var extent=moving?area:content;
            int w=Math.Min(Math.Max(16,extent.Width),monitor.Width),h=Math.Min(Math.Max(16,extent.Height),monitor.Height);
            var source=new Rectangle(Math.Clamp(extent.X,monitor.Left,monitor.Right-w),Math.Clamp(extent.Y,monitor.Top,monitor.Bottom-h),w,h);
            result.Add(new(monitor,source,content));
        }
        return result;
    }
    void Configure(Rectangle next)
    {
        lastCanvas=otherCanvas=default;
        var screens=monitors();var plan=Plan(next,screens,hasMoved);
        var replacement=new List<Part>(plan.Count);
        try
        {
            foreach(var tile in plan)
            {
                var existing=parts.FirstOrDefault(p=>p.Tile.Monitor==tile.Monitor&&p.Tile.Source.Size==tile.Source.Size&&!replacement.Contains(p));
                if(existing is not null){replacement.Add(existing);continue;}
                // A process can own only one DXGI duplication on an output. Release its
                // obsolete crop before opening a different size on that same output.
                var resized=parts.FirstOrDefault(p=>p.Tile.Monitor==tile.Monitor&&!replacement.Contains(p));
                if(resized is not null){parts.Remove(resized);Close(resized);}
                var part=new Part(tile);
                replacement.Add(part);
                bool isolate=hasPriorCanvas&&plan.Count>1;
                try{Open(part,isolate&&parts.Any(p=>p.Ready));}
                catch(Exception e) when(isolate&&DisplayCaptureRecovery.IsOpenError(e)){Lost(part);}
            }
            for(int i=0;i<replacement.Count;i++)
            {
                var part=replacement[i];var tile=plan[i];
                if(part.Tile.Source.Location!=tile.Source.Location)
                {
                    try{part.Source?.MoveTo(tile.Source.Location);}
                    catch(Exception e) when(hasPriorCanvas&&plan.Count>1&&DisplayCaptureRecovery.IsOpenError(e)){Lost(part);}
                    part.InvalidateLocation();
                }
                if(part.Tile.Content!=tile.Content&&sharedPointer&&part.Source is {SupportsPointerTiles:true} worker){
                    worker.DiscardRead();part.InvalidateLocation();
                }
                part.Tile=tile;
            }
        }
        catch{foreach(var part in replacement)if(!parts.Contains(part))Close(part);throw;}
        foreach(var part in parts)if(!replacement.Contains(part))Close(part,keepOpening:true);
        parts=replacement;
        overlappingTiles=parts.Any(p=>parts.Any(q=>p!=q&&p.Tile.Content.IntersectsWith(q.Tile.Content)));
        bool composePointer=parts.Count>1&&settings.CaptureApi=="DesktopDuplication";
        if(composePointer!=sharedPointer)
        {
            sharedPointer=composePointer;pointer=previousPointer=default;
            // Discard tile pixels produced with the previous cursor placement mode.
            foreach(var part in parts)
                if(part.Source is {SupportsPointerTiles:true} worker){worker.DiscardRead();part.InvalidateLocation();}
        }
        area=next;layout=screens;gaps=null;dirty=true;
    }
    void Open(Part part,bool background)
    {
        var monitor=part.Tile.Monitor;
        if(parked.Remove(monitor,out var opening))
        {
            if(opening.InitialArea.Size==part.Tile.Source.Size)
            {
                part.Opening=opening;
                part.Prepared=(opening.InitialArea.Location,opening.InitialCursor,0);
                return;
            }
            Retire(monitor,opening);
        }
        if(retiring.TryGetValue(monitor,out var old))
        {
            if(!old.Finished)return;
            retiring.Remove(monitor);
        }
        var copy=settings.Snapshot();
        copy.Area=part.Tile.Source;copy.Cursor=cursor;copy.CaptureTarget="Rectangle";copy.CaptureDisplay="";
        part.Opening=new DesktopTileWorker(copy,factory);
        part.Prepared=(copy.Area.Location,copy.Cursor,0);
        if(!background)
        {
            part.Opening.WaitForOpen();
            part.Source=part.Opening;part.Opening=null;
            if(resumeAt!=0)part.Source.ResumeCapture(resumeAt,false);
        }
    }
    bool TryOpen(Part part,long now)
    {
        if(part.Source is not null)return true;
        if(part.Opening is null&&now<part.RetryAt)return false;
        try
        {
            if(part.Opening is null)Open(part,true);
            var worker=part.Opening;
            if(worker is null||!worker.IsOpen())return false;
            if(part.Preparing is {} preparation)
            {
                if(!preparation.IsCompleted)return false;
                preparation.GetAwaiter().GetResult();
                part.Preparing=null;
            }
            var next=(Location:part.Tile.Source.Location,Cursor:cursor,Resume:resumeAt);
            var previous=part.Prepared;
            if(next!=previous)
            {
                part.Prepared=next;
                part.Preparing=worker.Prepare(next.Location!=previous.Location?next.Location:null,
                    next.Cursor!=previous.Cursor?next.Cursor:null,next.Resume!=previous.Resume?next.Resume:0);
                return false;
            }
            part.Source=worker;part.Opening=null;return true;
        }
        catch(Exception e) when(DisplayCaptureRecovery.IsOpenError(e)){Lost(part);return false;}
    }
    void Lost(Part part)
    {
        Close(part);
        part.RetryAt=Environment.TickCount64+DisplayCaptureRecovery.RetryIntervalMs;
        if(part.Ready){dirty=true;gaps=null;}
        part.InvalidateLocation();part.Updated=false;
    }
    void Retire(Rectangle monitor,DesktopTileWorker worker)
    {
        worker.RequestClose();
        if(!worker.Finished)retiring[monitor]=worker;
    }
    void Close(Part part,bool keepOpening=false)
    {
        // A replacement capture needs a new visible position. Keep the shared
        // shape, including when another output takes ownership with a move only.
        if(pointer.Owner==part.Tile.Monitor)pointer.Position=null;
        if(previousPointer.Owner==part.Tile.Monitor)previousPointer.Position=null;
        var worker=part.Source??part.Opening;
        if(worker is null)return;
        if(keepOpening&&part.Opening is not null&&!worker.OpenFinished)parked.Add(part.Tile.Monitor,worker);
        else Retire(part.Tile.Monitor,worker);
        part.Source=part.Opening=null;
        part.Preparing=null;
    }
    static Rectangle[] Uncovered(Rectangle canvas,IEnumerable<Rectangle> ready)
    {
        var contents=ready.OrderBy(r=>r.Left).ToArray();
        var edges=contents.SelectMany(r=>new[]{r.Top,r.Bottom}).Append(canvas.Top).Append(canvas.Bottom).Distinct().Order().ToArray();
        var result=new List<Rectangle>();
        for(int i=1;i<edges.Length;i++)
        {
            int right=canvas.Left;
            foreach(var r in contents)
            {
                if(r.Top>edges[i-1]||r.Bottom<edges[i])continue;
                if(r.Left>right)result.Add(Rectangle.FromLTRB(right,edges[i-1],r.Left,edges[i]));
                right=Math.Max(right,r.Right);
            }
            if(right<canvas.Right)result.Add(Rectangle.FromLTRB(right,edges[i-1],canvas.Right,edges[i]));
        }
        return result.ToArray();
    }
    public int Read(byte[] pixels)=>ReadCore(pixels,false,false);
    internal bool HasMultipleParts=>parts.Count>1;
    // Only the recorder guarantees that a returned raw buffer has not been edited.
    internal int ReadRecordingBuffer(byte[] pixels,bool retainCanvas=true)=>ReadCore(pixels,retainCanvas,true);
    int ReadCore(byte[] pixels,bool retainCanvas,bool recording)
    {
        ObjectDisposedException.ThrowIf(disposed,this);if(pixels.Length<checked(area.Width*area.Height*4))throw new ArgumentException(nameof(pixels));
        emittedLayout=false;WaitingForLostTiles=false;
        previousPointer=pointer;
        if(parked.Count>0)
        {
            foreach(var item in parked)
                if(item.Value.OpenFinished){parked.Remove(item.Key);Retire(item.Key,item.Value);}
        }
        foreach(var item in retiring)if(item.Value.Finished)retiring.Remove(item.Key);
        foreach(var part in parts)part.Updated=false;
        long now=Environment.TickCount64;if(now>=nextLayoutCheck){nextLayoutCheck=now+1000;var current=monitors();if(!layout.SequenceEqual(current))
        {
            if(!parts.Select(p=>p.Tile).SequenceEqual(Plan(area,current,hasMoved)))return DisplayCaptureRecovery.AccessLost;
            layout=current;
        }}
        if(parts.Count==1&&parts[0].Tile.Source==area&&parts[0].Tile.Content==area)
        {
            var p=parts[0];
            if(ReferenceEquals(p.Pixels,pixels))p.RetainPixels();
            if(p.Source is null&&!TryOpen(p,now)){WaitingForLostTiles=p.RetryAt!=0;return 0;}
            if(CursorUncommitted(p.Source!))return 0;
            int result=p.Source!.Read(pixels,retainCanvas&&!dirty);if(result<0)return result;
            if(result==1){p.Accept(pixels,p.Source.EmbeddedCursor);return FinishRead();}
            if(dirty&&p.Ready&&p.Pixels is {} held){Buffer.BlockCopy(held,0,pixels,0,checked(area.Width*area.Height*4));return FinishRead();}
            return 0;
        }
        bool changed=false;bool isolate=hasPriorCanvas&&parts.Count>1;
        // Start the tiles together. A slow monitor gets part of a frame interval,
        // shared by all workers. Never multiply the wait by the number of monitors.
        bool paired=recording&&HasMultipleParts&&(settings.FixedFps||settings.Container=="avi");
        bool retriedHandoff=false;
        long deadline=paired?Environment.TickCount64+Math.Clamp(500/settings.Fps,1,16):0;
        foreach(var part in parts)
        {
            if(!TryOpen(part,now))continue;
            if(CursorUncommitted(part.Source!))continue;
            // A direct read can leave this tile in the caller's canvas. Keep a
            // private copy before composition can overwrite it, including on pause.
            part.RetainPixels();
            part.StartedRead=part.Source!.BeginRead(part.WorkBuffer(),sharedPointer,!part.Ready,part.Tile.Content);
        }
        foreach(var part in parts)
        {
            if(part.Source is null||CursorUncommitted(part.Source))continue;
            int result;
            byte[]? work;
            DesktopTilePointer? nextPointer;
            int wait=parts.Count==1?-1:paired?(int)Math.Max(0,deadline-Environment.TickCount64):part.StartedRead?1:0;
            try
            {
                result=part.Source.TakeRead(wait,out work,out nextPointer);
                // A timeout and the worker publishing its buffer can coincide.
                // Yield outside the worker lock. Only one tile per canvas gets
                // this bounded retry, and no new driver read is requested.
                if(paired&&work is null&&!retriedHandoff)
                {
                    retriedHandoff=true;
                    long handoffStart=System.Diagnostics.Stopwatch.GetTimestamp();
                    do
                    {
                        Thread.Yield();
                        result=part.Source.TakeRead(0,out work,out nextPointer);
                    }while(work is null&&System.Diagnostics.Stopwatch.GetElapsedTime(handoffStart).TotalMicroseconds<120);
                }
            }
            catch(Exception e) when(isolate&&DisplayCaptureRecovery.IsCaptureLost(e)){Lost(part);continue;}
            if(isolate&&DisplayCaptureRecovery.IsCaptureLost(result)){Lost(part);continue;}
            if(result<0)return result;
            if(result==1)
            {
                if(!part.Ready){gaps=null;lastCanvas=otherCanvas=default;}
                part.Accept(work!,part.Source.EmbeddedCursor);changed=true;
                part.BackgroundRevision=++backgroundRevision;
            }
            if(sharedPointer&&result is (1 or 2)&&nextPointer is {} sample)AcceptPointer(part.Tile.Monitor,sample);
            // Pipeline a driver read that took more than one polling interval.
            // The previous accepted pixels must survive a pause rollback.
            // Fixed-rate reads start the next pair together after a late completion.
            if(!paired&&parts.Count>1&&!part.StartedRead&&work is not null)
                part.Source.BeginRead(part.WorkBuffer(keepPrevious:true),sharedPointer,!part.Ready,part.Tile.Content);
        }
        if(dirty||!retainCanvas||(changed&&overlappingTiles))lastCanvas=otherCanvas=default;
        bool waiting=parts.Any(p=>!p.Ready);
        // Validate the entire first canvas. After moving, a slow output must
        // not hold back a ready tile. With no ready tiles keep waiting.
        if(waiting&&(!hasPriorCanvas||!parts.Any(p=>p.Ready)))
        {
            WaitingForLostTiles=parts.Any(p=>p.RetryAt!=0);
            return 0;
        }
        if(!dirty&&!changed&&!(sharedPointer&&cursor&&PointerPixelsChanged()))return 0;
        if(parts.Count==1)
        {
            var p=parts[0];
            Copy(p.Pixels!,p.Tile.Source,p.Tile.Content,pixels,area,clearExterior:true);
        }
        else
        {
            ComposeTiles(pixels,retainCanvas&&sharedPointer);
        }
        return FinishRead();
    }
    void ComposeTiles(byte[] pixels,bool retainCanvas)
    {
        gaps??=Uncovered(area,parts.Where(p=>p.Ready).Select(p=>p.Tile.Content));
        var held=ReferenceEquals(lastCanvas.Pixels,pixels)?lastCanvas:otherCanvas;
        bool restore=retainCanvas&&ReferenceEquals(held.Pixels,pixels);
        foreach(var part in parts)
        {
            if(!part.Ready)continue;
            var content=part.Tile.Content;
            if(restore&&part.BackgroundRevision<=held.BackgroundRevision)
                content=Rectangle.Intersect(content,held.Cursor);
            if(content.Width>0&&content.Height>0)Copy(part.Pixels!,part.Tile.Source,content,pixels,area);
        }
        var drawn=Rectangle.Empty;
        if(sharedPointer&&cursor&&PointerInCanvas(pointer))
        {
            drawn=new Rectangle(pointer.Position!.Value,pointer.Shape!.Size);
            pointer.Shape.Draw(pixels,area,drawn.Location);
        }
        // Previously black gaps stay black except where the new cursor overlaps.
        ClearGaps(pixels,area,gaps,restore?drawn:null);
        if(retainCanvas)
        {
            if(!ReferenceEquals(lastCanvas.Pixels,pixels))otherCanvas=lastCanvas;
            lastCanvas=new(pixels,drawn,backgroundRevision);
        }
    }
    void AcceptPointer(Rectangle monitor,DesktopTilePointer sample)
    {
        long timestamp=sample.Info.Timestamp;
        // Shape updates and ownership changes are independent across outputs.
        long shapeTime=sample.ShapeTimestamp!=0?sample.ShapeTimestamp:timestamp;
        if(sample.Shape is not null&&(pointer.Shape is null||shapeTime>pointer.ShapeTime))
        {
            pointer.Shape=sample;pointer.ShapeTime=shapeTime;
        }
        // A fresh desktop can carry the current position with a mouse timestamp
        // from the pause. The native tile reader filters uncommitted samples.
        if(timestamp==0)return;
        if(sample.Info.Visible!=0)
        {
            // The departing output can report hidden after the other output
            // sampled the new visible position. Let that new owner take over.
            bool takingOver=pointer.Position is null&&monitor!=pointer.Owner;
            if(takingOver?timestamp>pointer.LastVisible:timestamp>=pointer.Timestamp)
            {
                pointer.Owner=monitor;pointer.Position=new Point(sample.Info.X,sample.Info.Y);
                pointer.Timestamp=pointer.LastVisible=timestamp;
            }
            return;
        }
        // A different output can report its own invisible state while the
        // cursor still belongs to the last visible output.
        if(pointer.Owner==monitor&&timestamp>=pointer.Timestamp)
        {
            pointer.Position=null;pointer.Timestamp=timestamp;
        }
    }
    bool PointerPixelsChanged()
    {
        if(previousPointer.Position==pointer.Position&&previousPointer.Owner==pointer.Owner&&
            ReferenceEquals(previousPointer.Shape?.Shape,pointer.Shape?.Shape))return false;
        return PointerInCanvas(previousPointer)||PointerInCanvas(pointer);
    }
    bool PointerInCanvas(in PointerState state)
    {
        if(state.Position is not {} position||state.Shape is not {} shape)return false;
        var bounds=new Rectangle(position,shape.Size);
        if(!bounds.IntersectsWith(area))return false;
        bool ownerReady=false,overlaps=false;
        foreach(var part in parts)
        {
            if(!part.Ready)continue;
            if(ShowsEmbeddedCursor(part))return false;
            ownerReady|=part.Tile.Monitor==state.Owner;
            overlaps|=part.Tile.Content.IntersectsWith(bounds);
        }
        return ownerReady&&overlaps;
    }
    static bool ShowsEmbeddedCursor(Part part)=>!part.EmbeddedCursor.IsEmpty&&part.Tile.Content.IntersectsWith(part.EmbeddedCursor);
    public bool HasEmbeddedCursor
    {
        get{foreach(var part in parts)if(part.Ready&&ShowsEmbeddedCursor(part))return true;return false;}
    }
    static void ClearGaps(byte[] pixels,Rectangle canvas,Rectangle[] holes,Rectangle? cursorBounds)
    {
        int stride=checked(canvas.Width*4);
        foreach(var hole in holes)
        {
            var gap=cursorBounds is {} bounds?Rectangle.Intersect(hole,bounds):hole;
            if(gap.Width<=0||gap.Height<=0)continue;
            int offset=(gap.Top-canvas.Top)*stride+(gap.Left-canvas.Left)*4,bytes=gap.Width*4;
            if(bytes==stride)Array.Clear(pixels,offset,bytes*gap.Height);
            else for(int row=0;row<gap.Height;row++,offset+=stride)Array.Clear(pixels,offset,bytes);
        }
        int length=stride*canvas.Height;
        if(!cursorBounds.HasValue&&pixels.Length>length)Array.Clear(pixels,length,pixels.Length-length);
    }
    int FinishRead()
    {
        hasPriorCanvas=true;emittedLayout=dirty;dirty=false;return 1;
    }
    public void ResumeCapture(long timestamp,bool discardedRead)
    {
        lastCanvas=otherCanvas=default;
        resumeAt=timestamp;
        if(discardedRead&&emittedLayout)dirty=true;
        if(discardedRead)pointer=previousPointer;
        emittedLayout=false;
        foreach(var part in parts)
        {
            bool discard=discardedRead&&part.Updated;
            try{part.Source?.ResumeCapture(timestamp,discard);}
            catch(Exception e) when(hasPriorCanvas&&parts.Count>1&&DisplayCaptureRecovery.IsCaptureLost(e)){Lost(part);continue;}
            if(discard){part.RollBack();gaps=null;dirty=true;}
        }
    }
    static void Copy(byte[] source,Rectangle sourceArea,Rectangle content,byte[] destination,Rectangle canvas,bool clearExterior=false)
    {
        int bytes=checked(content.Width*4),srcStride=checked(sourceArea.Width*4),dstStride=checked(canvas.Width*4);
        int from=checked((content.Top-sourceArea.Top)*srcStride+(content.Left-sourceArea.Left)*4);
        int to=checked((content.Top-canvas.Top)*dstStride+(content.Left-canvas.Left)*4);
        if(clearExterior)
        {
            Array.Clear(destination,0,to);
            int end=checked(to+(content.Height-1)*dstStride+bytes);
            Array.Clear(destination,end,destination.Length-end);
        }
        if(bytes==srcStride&&bytes==dstStride)
        {
            Buffer.BlockCopy(source,from,destination,to,checked(bytes*content.Height));
            return;
        }
        for(int row=0;row<content.Height;row++,from+=srcStride,to+=dstStride)
        {
            Buffer.BlockCopy(source,from,destination,to,bytes);
            // The right margin and the next row's left margin are contiguous.
            if(clearExterior&&dstStride>bytes&&row+1<content.Height)
                Array.Clear(destination,to+bytes,dstStride-bytes);
        }
    }
    public void MoveTo(Point location)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(location==area.Location)return;
        hasMoved=true;Configure(new(location,area.Size));
    }
    public void SetCursorCapture(bool enabled)
    {
        while(!TrySetCursorCapture(enabled))cursorUpdate!.Pending!.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
    }
    // A native tile can already carry the provisional cursor in its pixels.
    // Keep its last committed image until the switch or its rollback completes.
    bool CursorUncommitted(DesktopTileWorker worker)=>cursorUpdate is {} update&&
        (update.Worker==worker||update.Attempted.Contains(worker));
    internal bool TrySetCursorCapture(bool enabled)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var update=cursorUpdate??=new();
        while(true)
        {
            if(update.Pending is {} task)
            {
                if(!task.IsCompleted)return false;
                var owner=parts.Find(p=>p.Source==update.Worker);
                try{task.GetAwaiter().GetResult();}
                catch(Exception error) when(owner is null){System.Diagnostics.Debug.WriteLine(error);}
                catch(Exception error)
                {
                    if(update.Failure is null)update.Failure=error;
                    else Lost(owner!); // Reopen with the committed setting after a failed rollback.
                }
                update.Worker=null;update.Pending=null;
            }
            bool rollback=update.Failure is not null;
            DesktopTileWorker? next=null;
            foreach(var part in parts)
            {
                if(part.Source is not {} worker)continue;
                // Apply once to each live worker; undo only workers already attempted.
                if(update.Attempted.Contains(worker)!=rollback)continue;
                next??=worker;
                // Let ready outputs keep their committed setting while a slow read finishes.
                if(worker.ReadInProgress){next=worker;break;}
            }
            if(next is null)
            {
                cursorUpdate=null;
                if(update.Failure is {} failure)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
                if(sharedPointer&&cursor!=enabled&&PointerInCanvas(pointer))dirty=true;
                cursor=enabled;return true;
            }
            if(rollback)update.Attempted.Remove(next);else update.Attempted.Add(next);
            update.Worker=next;update.Pending=next.QueueCursor(rollback?cursor:enabled);
        }
    }
    public void Dispose()
    {
        if(disposed)return;disposed=true;
        foreach(var p in parts)(p.Source??p.Opening)?.Dispose();
        foreach(var worker in parked.Values)worker.Dispose();
        parts.Clear();parked.Clear();retiring.Clear();
    }
}
