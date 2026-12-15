using System;

namespace GameNet.Diagnostics
{
    /// <summary>
    /// What the pure-C# modules publish about themselves (counts, current values, durations). The Telemetry module's registry implements it
    /// and serves it (Prometheus text, JSON); <see cref="NullMetrics"/> is the default. A metric name may carry Prometheus labels:
    /// <c>"sm_db_requests_total{op=\"save\",result=\"ok\"}"</c>. Implementations are thread-safe and never throw.
    /// </summary>
    public interface IMetrics
    {
        ICounter Counter(string name, string help = "");
        IGauge Gauge(string name, string help = "");
        /// <param name="bounds">Upper bounds of the buckets, ascending (null = a default set for milliseconds).</param>
        IHistogram Histogram(string name, string help = "", double[] bounds = null);
    }

    public interface ICounter
    {
        void Inc(double by = 1.0);
    }

    public interface IGauge
    {
        void Set(double value);
        void Add(double delta);
    }

    public interface IHistogram
    {
        void Observe(double value);
    }

    /// <summary>Does nothing (the default when nobody gave a registry).</summary>
    public sealed class NullMetrics : IMetrics
    {
        public static readonly NullMetrics Instance = new NullMetrics();

        private sealed class Nothing : ICounter, IGauge, IHistogram
        {
            public void Inc(double by = 1.0) { }
            public void Set(double value) { }
            public void Add(double delta) { }
            public void Observe(double value) { }
        }

        private static readonly Nothing Null = new Nothing();

        public ICounter Counter(string name, string help = "") => Null;
        public IGauge Gauge(string name, string help = "") => Null;
        public IHistogram Histogram(string name, string help = "", double[] bounds = null) => Null;
    }
}
