using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.Telemetry
{
    /// <summary>
    /// An <see cref="IMetrics"/> decorator for DEVELOPMENT builds: every metric name that passes through is checked ONCE (per distinct name and type) against the <see cref="MetricCatalog"/>, and a name that is unknown, used as the wrong type,
    /// malformed or carries a label key the catalog does not allow is COUNTED (<see cref="UnknownNames"/>, <see cref="KindMismatches"/>, <see cref="UnknownLabels"/>, <see cref="MalformedNames"/>; also in
    /// <c>sm_metric_catalog_violation_total{kind}</c> of the wrapped metrics) and reported to <c>onViolation</c>. It never changes what the wrapped metrics do: the handle it returns IS the wrapped one, so there is no cost on the hot path after the first call.
    /// Memory is bounded: at most 4096 distinct names are remembered and 64 violation messages kept.
    /// </summary>
    public sealed class CatalogCheckedMetrics : IMetrics
    {
        private const int MaxRemembered = 4096;
        private const int MaxMessages = 64;

        private readonly IMetrics inner;
        private readonly MetricCatalog catalog;
        private readonly Action<string> onViolation;
        private readonly ConcurrentDictionary<string, byte>[] seen =
        {
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal),
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal),
            new ConcurrentDictionary<string, byte>(StringComparer.Ordinal),
        };
        private int remembered;
        private readonly List<string> messages = new List<string>();
        private readonly ICounter unknownNameCounter;
        private readonly ICounter unknownLabelCounter;
        private readonly ICounter kindMismatchCounter;
        private readonly ICounter malformedCounter;
        private long unknownNames;
        private long unknownLabels;
        private long kindMismatches;
        private long malformedNames;

        public CatalogCheckedMetrics(IMetrics inner, MetricCatalog catalog = null, Action<string> onViolation = null)
        {
            this.inner = inner ?? NullMetrics.Instance;
            this.catalog = catalog ?? MetricCatalog.Default;
            this.onViolation = onViolation;
            unknownNameCounter = this.inner.Counter("sm_metric_catalog_violation_total{kind=\"unknown_name\"}", "Metric names, types or labels that are not in the MetricCatalog");
            unknownLabelCounter = this.inner.Counter("sm_metric_catalog_violation_total{kind=\"unknown_label\"}", "Metric names, types or labels that are not in the MetricCatalog");
            kindMismatchCounter = this.inner.Counter("sm_metric_catalog_violation_total{kind=\"kind_mismatch\"}", "Metric names, types or labels that are not in the MetricCatalog");
            malformedCounter = this.inner.Counter("sm_metric_catalog_violation_total{kind=\"malformed\"}", "Metric names, types or labels that are not in the MetricCatalog");
        }

        public long UnknownNames => Interlocked.Read(ref unknownNames);
        public long UnknownLabels => Interlocked.Read(ref unknownLabels);
        public long KindMismatches => Interlocked.Read(ref kindMismatches);
        public long MalformedNames => Interlocked.Read(ref malformedNames);

        /// <summary>The first violation messages (at most 64), for a test or a startup log.</summary>
        public IReadOnlyList<string> Violations
        {
            get
            {
                lock (messages)
                    return messages.ToArray();
            }
        }

        public ICounter Counter(string name, string help = "")
        {
            Check(name, MetricKind.Counter);
            return inner.Counter(name, help);
        }

        public IGauge Gauge(string name, string help = "")
        {
            Check(name, MetricKind.Gauge);
            return inner.Gauge(name, help);
        }

        public IHistogram Histogram(string name, string help = "", double[] bounds = null)
        {
            Check(name, MetricKind.Histogram);
            return inner.Histogram(name, help, bounds);
        }

        private void Check(string name, MetricKind kind)
        {
            if (name == null)
                name = "";
            ConcurrentDictionary<string, byte> table = seen[(int)kind];
            if (table.ContainsKey(name))
                return;
            IReadOnlyList<CatalogProblem> problems = catalog.Check(name, kind);
            // remember the name (bounded): a repeated call then costs one lookup. Past the bound, every call is checked again (development only).
            if (Volatile.Read(ref remembered) < MaxRemembered && table.TryAdd(name, 0))
                Interlocked.Increment(ref remembered);
            for (int i = 0; i < problems.Count; i++)
                Report(problems[i]);
        }

        private void Report(CatalogProblem p)
        {
            switch (p.Kind)
            {
                case CatalogProblemKind.UnknownName:
                    Interlocked.Increment(ref unknownNames);
                    unknownNameCounter.Inc();
                    break;
                case CatalogProblemKind.UnknownLabel:
                    Interlocked.Increment(ref unknownLabels);
                    unknownLabelCounter.Inc();
                    break;
                case CatalogProblemKind.KindMismatch:
                    Interlocked.Increment(ref kindMismatches);
                    kindMismatchCounter.Inc();
                    break;
                default:
                    Interlocked.Increment(ref malformedNames);
                    malformedCounter.Inc();
                    break;
            }
            lock (messages)
            {
                if (messages.Count < MaxMessages)
                    messages.Add(p.Message);
            }
            try
            {
                onViolation?.Invoke(p.Message);
            }
            catch (Exception)
            {
                // a callback must not break the metric call
            }
        }
    }
}
