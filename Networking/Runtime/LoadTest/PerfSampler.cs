#if SM_LOADTEST
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace GameNet.LoadTest
{
    /// <summary>Where network bytes come from. The kit has no wire of its own (its players are server-side bots), so the only source is Fish-Net's traffic statistics for REAL clients that happen to be connected; see FishNetTrafficProbe.</summary>
    public interface ITrafficProbe
    {
        /// <summary>The bytes per second since the last call, or false when the platform or the library cannot say.</summary>
        bool TryRead(out double bytesInPerSecond, out double bytesOutPerSecond);

        /// <summary>Why there is no number (for the report), or "" when there is.</summary>
        string Why { get; }
    }

    /// <summary>Reports nothing: the default.</summary>
    public sealed class NoTrafficProbe : ITrafficProbe
    {
        public string Why => "no traffic probe is installed (server-side bots have no connection; see the README)";

        public bool TryRead(out double bytesInPerSecond, out double bytesOutPerSecond)
        {
            bytesInPerSecond = 0;
            bytesOutPerSecond = 0;
            return false;
        }
    }

    /// <summary>
    /// What the machine this process runs on is doing, once per second: frame time, managed allocation per frame, memory, main-thread CPU, process CPU, client rendering counters and network bytes. A plain class (no MonoBehaviour: <see cref="PerfSamplerDriver"/> feeds it).
    /// <para>Every counter is read inside try/catch: a counter that does not exist on this platform is UNAVAILABLE (null in the sample and in the report), never zero. The counter names are the documented Unity 6 Profiler counters: category Memory
    /// "Total Used Memory", "GC Used Memory", "System Used Memory", "GC Allocated In Frame"; category Render "Draw Calls Count", "Batches Count", "SetPass Calls Count", "Triangles Count". The allocation and the rendering counters are only
    /// reported in the Editor and in development builds (they do not exist in release players), and rendering only where a graphics device exists (a headless server has none): in every other case they are null and <see cref="Unavailable"/> says why.</para>
    /// <para>Main-thread CPU comes from <c>FrameTimingManager</c> (enable "Frame Timing Stats" in Player Settings; a headless server usually reports nothing). The frame time itself is the wall-clock time between frames
    /// (<c>Time.unscaledDeltaTime</c>), which on a server capped at its tick rate is the cadence the server really kept.</para>
    /// Everything is bounded: a few running sums and recorders, nothing grows.
    /// </summary>
    public sealed class PerfSampler : IDisposable
    {
        private readonly PerfAggregator aggregator;
        private readonly ITrafficProbe traffic;
        private readonly List<string> unavailable = new List<string>();
        private ProfilerRecorder gcAlloc, totalUsed, gcUsed, systemUsed, drawCalls, batches, setPass, triangles;
        private bool renderEnabled, allocEnabled;
        private readonly FrameTiming[] timings = new FrameTiming[1];
        private bool frameTimingFailed;
        private int frameTimingMisses;
        private bool frameTimingNoted;
        private Process process;
        private double lastCpuSeconds = -1;
        private double lastCpuAt = -1;
        private double workingSetMb = double.NaN;
        private bool disposed;

        /// <summary>Raised on the main thread once per second.</summary>
        public event Action<PerfSample> SampleReady;

        /// <summary>The counters that could not be read here, each with the reason: for the report.</summary>
        public IReadOnlyList<string> Unavailable => unavailable;

        public PerfSampler(ITrafficProbe trafficProbe = null, double intervalSeconds = 1.0)
        {
            aggregator = new PerfAggregator(intervalSeconds);
            traffic = trafficProbe ?? new NoTrafficProbe();
            bool dev = Debug.isDebugBuild;
            allocEnabled = dev;
            if (!dev)
                unavailable.Add("gc allocation per frame: the Profiler counter exists only in the Editor and development builds");
            bool graphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            renderEnabled = dev && graphics;
            if (!dev)
                unavailable.Add("rendering counters: the Profiler Render counters exist only in the Editor and development builds");
            else if (!graphics)
                unavailable.Add("rendering counters: this process has no graphics device (a headless server renders nothing)");
            totalUsed = Start(ProfilerCategory.Memory, "Total Used Memory");
            gcUsed = Start(ProfilerCategory.Memory, "GC Used Memory");
            systemUsed = Start(ProfilerCategory.Memory, "System Used Memory");
            if (allocEnabled)
                gcAlloc = Start(ProfilerCategory.Memory, "GC Allocated In Frame");
            if (renderEnabled)
            {
                drawCalls = Start(ProfilerCategory.Render, "Draw Calls Count");
                batches = Start(ProfilerCategory.Render, "Batches Count");
                setPass = Start(ProfilerCategory.Render, "SetPass Calls Count");
                triangles = Start(ProfilerCategory.Render, "Triangles Count");
            }
            try
            {
                process = Process.GetCurrentProcess();
            }
            catch (Exception e)
            {
                process = null;
                unavailable.Add("process cpu and working set: " + e.GetType().Name);
            }
            if (!string.IsNullOrEmpty(traffic.Why))
                unavailable.Add("network bytes: " + traffic.Why);
        }

        private static void DisposeRecorder(ProfilerRecorder r)
        {
            try
            {
                if (r.Valid)
                    r.Dispose();
            }
            catch (Exception)
            {
            }
        }

        private ProfilerRecorder Start(ProfilerCategory category, string name)
        {
            try
            {
                ProfilerRecorder r = ProfilerRecorder.StartNew(category, name);
                if (!r.Valid)
                    unavailable.Add(name + ": the counter does not exist on this platform");
                return r;
            }
            catch (Exception e)
            {
                unavailable.Add(name + ": " + e.GetType().Name);
                return default;
            }
        }

        private static double? ReadBytesAsMb(ProfilerRecorder r)
        {
            try
            {
                if (r.Valid && r.Count > 0)
                {
                    long v = r.LastValue;
                    if (v > 0)
                        return v / 1048576.0;
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        private static double? ReadCount(ProfilerRecorder r)
        {
            try
            {
                if (r.Valid && r.Count > 0)
                    return r.LastValue;
            }
            catch (Exception)
            {
            }
            return null;
        }

        private double? ReadMainThreadCpuMs()
        {
            if (frameTimingFailed)
                return null;
            try
            {
                FrameTimingManager.CaptureFrameTimings();
                uint n = FrameTimingManager.GetLatestTimings(1, timings);
                if (n > 0 && timings[0].cpuMainThreadFrameTime > 0)
                {
                    frameTimingMisses = 0;
                    return timings[0].cpuMainThreadFrameTime;
                }
                // FrameTimingManager gives nothing when "Frame Timing Stats" is off in Player Settings (and its results lag several frames): after a stretch of empty frames say why the number is missing
                if (!frameTimingNoted && ++frameTimingMisses >= 300)
                {
                    frameTimingNoted = true;
                    unavailable.Add("main-thread cpu: FrameTimingManager returned no timings (enable 'Frame Timing Stats' in Player Settings; a headless server often reports none)");
                }
            }
            catch (Exception e)
            {
                frameTimingFailed = true;
                unavailable.Add("main-thread cpu (FrameTimingManager): " + e.GetType().Name);
            }
            return null;
        }

        /// <summary>One frame ended. <paramref name="nowSeconds"/> is a monotonic time, <paramref name="frameMs"/> the wall-clock time since the previous frame.</summary>
        public void OnFrame(double nowSeconds, double frameMs, int bots, int players)
        {
            if (disposed)
                return;
            var f = new PerfFrame
            {
                FrameMs = frameMs,
                MainThreadCpuMs = ReadMainThreadCpuMs(),
                GcAllocBytes = allocEnabled ? ReadCount(gcAlloc) : null,
                TotalUsedMemoryMb = ReadBytesAsMb(totalUsed),
                GcUsedMemoryMb = ReadBytesAsMb(gcUsed),
                SystemUsedMemoryMb = ReadBytesAsMb(systemUsed),
                DrawCalls = renderEnabled ? ReadCount(drawCalls) : null,
                Batches = renderEnabled ? ReadCount(batches) : null,
                SetPassCalls = renderEnabled ? ReadCount(setPass) : null,
                Triangles = renderEnabled ? ReadCount(triangles) : null,
            };
            if (!aggregator.AddFrame(nowSeconds, f, out PerfSample s))
                return;
            s.Bots = bots;
            s.Players = players;
            ReadProcess(nowSeconds, s);
            try
            {
                if (traffic.TryRead(out double inBps, out double outBps))
                {
                    s.BytesInPerSecond = inBps;
                    s.BytesOutPerSecond = outBps;
                }
            }
            catch (Exception)
            {
            }
            SampleReady?.Invoke(s);
        }

        private void ReadProcess(double nowSeconds, PerfSample s)
        {
            if (process == null)
                return;
            try
            {
                process.Refresh();
                double cpu = process.TotalProcessorTime.TotalSeconds;
                if (lastCpuSeconds >= 0 && nowSeconds > lastCpuAt)
                    s.ProcessCpuCores = Math.Max(0, (cpu - lastCpuSeconds) / (nowSeconds - lastCpuAt));
                lastCpuSeconds = cpu;
                lastCpuAt = nowSeconds;
                workingSetMb = process.WorkingSet64 / 1048576.0;
                s.WorkingSetMb = workingSetMb;
            }
            catch (Exception)
            {
                // the platform gives no process numbers: they stay null, and the constructor already said so if it knew
                process = null;
                unavailable.Add("process cpu and working set: the platform refused them");
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            // a recorder that was never started (a release build has no allocation or render counters) or whose Start failed is a default struct: only a Valid one is disposed
            DisposeRecorder(gcAlloc);
            DisposeRecorder(totalUsed);
            DisposeRecorder(gcUsed);
            DisposeRecorder(systemUsed);
            DisposeRecorder(drawCalls);
            DisposeRecorder(batches);
            DisposeRecorder(setPass);
            DisposeRecorder(triangles);
            process?.Dispose();
            process = null;
        }
    }

    /// <summary>Calls <see cref="PerfSampler.OnFrame"/> once per frame, as early as possible so that the frame time is the time since the previous frame started.</summary>
    [DefaultExecutionOrder(-32000)]
    [AddComponentMenu("")]
    public sealed class PerfSamplerDriver : MonoBehaviour
    {
        public PerfSampler Sampler;
        public Func<int> BotCount;
        public Func<int> PlayerCount;

        private double lastAt = -1;

        private void Update()
        {
            if (Sampler == null)
                return;
            // the real time between frames: Time.unscaledDeltaTime may be limited by Time.maximumDeltaTime and would cap the longest frame
            double now = Time.realtimeSinceStartupAsDouble;
            double ms = lastAt < 0 ? 0.0 : (now - lastAt) * 1000.0;
            lastAt = now;
            if (!(ms > 0.0))
                return;
            Sampler.OnFrame(Time.unscaledTimeAsDouble, ms, BotCount != null ? BotCount() : 0, PlayerCount != null ? PlayerCount() : 0);
        }

        private void OnDestroy()
        {
            Sampler?.Dispose();
            Sampler = null;
        }
    }
}
#endif
