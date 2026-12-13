using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace FreedomSnapRec;

// Read the endpoint's packet clock before NAudio's WaveIn callback can lose it.
internal sealed class TimestampedWasapiCapture(AudioClient client, WaveFormat mixFormat, bool loopback) : IDisposable
{
    readonly ManualResetEvent stop = new(false);
    Thread? thread;
    internal event Action<byte[], int, int, long?, long, long, bool>? DataAvailable;
    internal event Action<Exception?,Exception?>? RecordingStopped;
    readonly record struct Packet(int Offset,int Frames,long? Timestamp,bool Silent);

    internal static long PacketClockNow()=>PacketClockAt(Stopwatch.GetTimestamp());
    internal static long PacketClockAt(long timestamp)=>
        (long)(timestamp * (double)TimeSpan.TicksPerSecond / Stopwatch.Frequency);

    internal void StartRecording()
    {
        var flags = AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality;
        if (loopback) flags |= AudioClientStreamFlags.Loopback;
        client.Initialize(AudioClientShareMode.Shared, flags, TimeSpan.TicksPerMillisecond * 100, 0, mixFormat, Guid.Empty);
        thread = new Thread(Capture) { IsBackground = true, Name = "WASAPI capture" };
        thread.Start();
    }

    internal void StopRecording() => stop.Set();

    void Capture()
    {
        Exception? error = null;
        bool running = false;
        try
        {
            int bufferFrames = client.BufferSize;
            var reader = client.AudioCaptureClient;
            byte[] buffer = new byte[bufferFrames * mixFormat.BlockAlign];
            var packets=new List<Packet>(16);
            int pollMilliseconds = Math.Max(1, bufferFrames * 500 / mixFormat.SampleRate);
            int finalWait = (int)Math.Clamp(2 * client.DefaultDevicePeriod / TimeSpan.TicksPerMillisecond, 1, 100);
            client.Start();
            running = true;
            while (!stop.WaitOne(pollMilliseconds)) ReadAvailable(draining: false);
            // Read the queued packets and allow the endpoint to publish the last
            // audio-engine period that straddles the requested stop time.
            ReadAvailable(draining: true);
            Thread.Sleep(finalWait);
            ReadAvailable(draining: true);

            void ReadAvailable(bool draining)
            {
                packets.Clear();
                int remaining = bufferFrames;
                int collected=0;
                while (remaining > 0 && (draining || !stop.WaitOne(0)) && reader.GetNextPacketSize() != 0)
                {
                    IntPtr data = reader.GetBuffer(out int frames, out var flags, out _, out long timestamp);
                    if (frames == 0) break;
                    remaining -= frames;
                    int bytes = frames * mixFormat.BlockAlign;
                    int offset=collected*mixFormat.BlockAlign;
                    bool silent = (flags & AudioClientBufferFlags.Silent) != 0;
                    try
                    {
                        if (!silent)
                        {
                            if(buffer.Length<offset+bytes)Array.Resize(ref buffer,offset+bytes);
                            Marshal.Copy(data,buffer,offset,bytes);
                        }
                    }
                    finally { reader.ReleaseBuffer(frames); }
                    long? packetTime = (flags & AudioClientBufferFlags.TimestampError) == 0 && timestamp > 0 ? timestamp : null;
                    packets.Add(new(offset,frames,packetTime,silent));
                    collected+=frames;
                }
                long pollEnd=PacketClockNow();
                int remainingFrames=collected;
                foreach(var packet in packets)
                {
                    long estimatedStart=EstimatePacketStart(pollEnd,remainingFrames,mixFormat.SampleRate);
                    remainingFrames-=packet.Frames;
                    if (!draining && packet.Timestamp is long firstSample)
                    {
                        // Loopback can publish samples ahead of their playback time.
                        // Submit the whole packet once its last sample has elapsed.
                        // A stop interrupts the wait so the session can clip at the stop boundary.
                        long packetTicks = (packet.Frames * TimeSpan.TicksPerSecond + mixFormat.SampleRate - 1) / mixFormat.SampleRate;
                        long remainingTicks = firstSample + packetTicks - PacketClockNow();
                        // Implausible timestamps still go through the session's fallback.
                        if (remainingTicks is > 0 and <= 100 * TimeSpan.TicksPerMillisecond)
                            stop.WaitOne((int)((remainingTicks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond));
                    }
                    DataAvailable?.Invoke(buffer,packet.Offset,packet.Frames*mixFormat.BlockAlign,packet.Timestamp,estimatedStart,pollEnd,packet.Silent);
                }
            }
        }
        catch (Exception failure) { error = failure; }
        finally
        {
            Exception? cleanupError = null;
            try { if (running) client.Stop(); }
            catch (Exception failure) { cleanupError = failure; }
            RecordingStopped?.Invoke(error,cleanupError);
        }
    }

    internal static long EstimatePacketStart(long receivedAt,int remainingFrames,int sampleRate)
        =>receivedAt-remainingFrames*TimeSpan.TicksPerSecond/sampleRate;

    public void Dispose()
    {
        StopRecording();
        if (thread is { IsAlive: true }) thread.Join();
        stop.Dispose();
        client.Dispose();
    }
}
