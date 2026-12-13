using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using NAudio.Wave;
namespace FreedomSnapRec;
internal sealed class CursorThreadTests:Form
{
    internal CursorThreadTests(string directory)
    {
        Directory.CreateDirectory(directory);ShowInTaskbar=false;ClientSize=new Size(160,80);Text="Cursor thread verification";
        Shown+=async(s,e)=>
        {
            var results=new List<object>();
            foreach(string scenario in new[]{"repeat-and-pause","failure-and-retry","cancel-timeout","stop-pending"})
            {
                StrictSource? source=null;IRecordingSession? session=null;
                var done=new TaskCompletionSource<(bool,string)>(TaskCreationOptions.RunContinuationsAsynchronously);
                try
                {
                    string folder=Path.Combine(directory,scenario);Directory.CreateDirectory(folder);
                    var settings=new Settings(Path.Combine(folder,"test.ini")){OutputFolder=folder,Area=new Rectangle(Screen.PrimaryScreen!.Bounds.Location+new Size(60,80),new Size(160,120)),Mode="화면만",EncodingMode="Direct",DirectEncoder="CPU",Codec="FFV1",Container="mkv",Cursor=false,Fps=30,FixedFps=true,KeyframeInterval=0};
                    var direct=new DirectRecordingSession(settings,()=>source=new StrictSource(),(a,p)=>new AudioCaptureSession(a,p,Array.Empty<WaveFormat>()));session=direct;session.Completed+=(ok,path)=>done.TrySetResult((ok,path));session.Start();
                    if(source is null||source.Owner==Environment.CurrentManagedThreadId)throw new Exception("Source was not created on its capture thread");
                    if(scenario=="repeat-and-pause")
                    {
                        for(int i=0;i<12;i++){if(i==4)session.TogglePause();if(i==8)session.TogglePause();direct.SetCursorCapture(i%2==0);if(source.Cursor!=(i%2==0))throw new Exception("Acknowledged before applying");}
                        if(source.Calls.Count!=12||source.Calls.Any(thread=>thread!=source.Owner))throw new Exception("Wrong-thread or missing transition");
                    }
                    else if(scenario=="failure-and-retry")
                    {
                        source.FailNext=1;bool failed=false;try{direct.SetCursorCapture(true);}catch(IOException){failed=true;}
                        if(!failed||source.Cursor||!session.Active)throw new Exception("Failed transition changed state or stopped recording");
                        direct.SetCursorCapture(true);if(!source.Cursor)throw new Exception("Retry failed");direct.SetCursorCapture(false);if(source.Cursor)throw new Exception("OFF after retry failed");
                    }
                    else
                    {
                        source.ContinueRead.Reset();if(!await Task.Run(()=>source.Blocked.Wait(3000)))throw new Exception("Read did not block");
                        var request=Task.Run(()=>direct.SetCursorCapture(true));
                        if(scenario=="cancel-timeout")
                        {
                            bool timedOut=false;try{await request;}catch(TimeoutException){timedOut=true;}
                            if(!timedOut)throw new Exception("Queued command was not canceled on timeout");
                            source.ContinueRead.Set();await Task.Delay(100);if(source.Cursor||source.Calls.Count!=0)throw new Exception("Timed-out command applied later");
                            direct.SetCursorCapture(true);if(!source.Cursor)throw new Exception("New command after timeout failed");
                        }
                        else
                        {
                            await Task.Delay(80);session.Stop();bool rejected=false;try{await request.WaitAsync(TimeSpan.FromSeconds(1));}catch(InvalidOperationException){rejected=true;}
                            if(!rejected)throw new Exception("Pending command did not fail promptly on stop");source.ContinueRead.Set();
                        }
                    }
                    await Task.Delay(150);if(session.Active)session.Stop();var outcome=await done.Task.WaitAsync(TimeSpan.FromSeconds(30));if(!outcome.Item1)throw new Exception(outcome.Item2);
                    if(!source.Disposed||source.Calls.Any(thread=>thread!=source.Owner))throw new Exception("Owner-thread lifecycle violated");
                    var output=Directory.GetFiles(folder,"*.mkv").Single();var decoded=await RecordingSession.RunFfmpeg(new[]{"-v","error","-nostdin","-i",output,"-f","null","-"},15);if(decoded.Code!=0)throw new Exception(decoded.Log);
                    results.Add(new{name=scenario,passed=true,ownerThread=source.Owner,transitionCalls=source.Calls.Count});
                }
                catch(Exception error){results.Add(new{name=scenario,passed=false,error=error.ToString()});}
                finally
                {
                    source?.ContinueRead.Set();if(session?.Active==true){session.Stop();try{await done.Task.WaitAsync(TimeSpan.FromSeconds(30));}catch{}}
                    session?.Dispose();source?.ReleaseTestHandles();
                }
                File.WriteAllText(Path.Combine(directory,"cursor-thread-results.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
            }
            Close();
        };
    }
    sealed class StrictSource:DirectRecordingSession.IFrameSource,DirectRecordingSession.ICursorFrameSource
    {
        internal readonly int Owner=Environment.CurrentManagedThreadId;
        internal readonly ConcurrentQueue<int> Calls=new();
        internal readonly ManualResetEventSlim ContinueRead=new(true),Blocked=new(false);
        internal bool Cursor,Disposed;internal int FailNext;
        void CheckOwner(){if(Owner!=Environment.CurrentManagedThreadId)throw new COMException("Wrong capture thread",unchecked((int)0x8001010E));}
        public void SetCursorCapture(bool enabled){CheckOwner();Calls.Enqueue(Environment.CurrentManagedThreadId);if(Interlocked.Exchange(ref FailNext,0)!=0)throw new IOException("Expected test failure");Cursor=enabled;}
        public int Read(byte[] pixels){CheckOwner();if(!ContinueRead.IsSet){Blocked.Set();if(!ContinueRead.Wait(10000))throw new TimeoutException("Test read gate");}for(int i=0;i<pixels.Length;i+=4){pixels[i]=60;pixels[i+1]=100;pixels[i+2]=Cursor?(byte)255:(byte)140;pixels[i+3]=255;}return 1;}
        public void MoveTo(Point location)=>CheckOwner();public void Dispose(){CheckOwner();Disposed=true;}
        internal void ReleaseTestHandles(){ContinueRead.Dispose();Blocked.Dispose();}
    }
}
