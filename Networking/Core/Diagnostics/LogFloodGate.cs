using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace GameNet.Diagnostics
{
    /// <summary>
    /// The last defence against a hostile client that fills the disk through the log. <see cref="GameNet.Security.LogLimiter"/> limits the events the security modules write per reason; this gate sits in front of the console itself and limits
    /// EVERY line, whatever wrote it:
    /// <list type="bullet">
    /// <item>per category: at most <see cref="PerCategoryPerSecond"/> lines a second (errors and security events <see cref="UrgentFactor"/> times as many),</item>
    /// <item>over all categories: at most <see cref="GlobalPerSecond"/> lines a second,</item>
    /// <item>over a minute: at most <see cref="BytesPerMinute"/> characters, so that even lines at the permitted rate cannot grow the log without bound,</item>
    /// <item>a table of at most <see cref="MaxCategories"/> categories: a category made up from input shares an overflow slot instead of growing the table.</item>
    /// </list>
    /// A refused line is only COUNTED; the next line of that category that is admitted carries the number of lines that were left out before it (<c>suppressedBefore</c>) so the sink can write one summary line.
    /// No timers; thread-safe (one short lock; nothing is called while it is held). The clock is injected so that a test never sleeps.
    /// </summary>
    public sealed class LogFloodGate
    {
        private sealed class Slot
        {
            public long WindowStart;
            public int InWindow;
            public long Suppressed;
        }

        public const string OverflowCategory = "(other)";

        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private readonly Func<long> nowMs;
        private readonly object gate = new object();
        private readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        private long globalWindowStart;
        private int globalInWindow;
        private long byteWindowStart;
        private long bytesInWindow;
        private long admitted;
        private long refused;
        private long refusedBudget;

        public int PerCategoryPerSecond { get; }
        public int GlobalPerSecond { get; }
        public long BytesPerMinute { get; }
        public int MaxCategories { get; }
        public int UrgentFactor { get; }

        public LogFloodGate(Func<long> nowMs = null, int perCategoryPerSecond = 20, int globalPerSecond = 200, long bytesPerMinute = 1_048_576, int maxCategories = 128, int urgentFactor = 2)
        {
            this.nowMs = nowMs ?? (() => Clock.ElapsedMilliseconds);
            PerCategoryPerSecond = Math.Max(1, perCategoryPerSecond);
            GlobalPerSecond = Math.Max(1, globalPerSecond);
            BytesPerMinute = Math.Max(1024, bytesPerMinute);
            MaxCategories = Math.Max(8, maxCategories);
            UrgentFactor = Math.Max(1, urgentFactor);
        }

        /// <summary>Lines let through.</summary>
        public long Admitted
        {
            get
            {
                lock (gate)
                    return admitted;
            }
        }

        /// <summary>Lines left out (for any reason).</summary>
        public long Refused
        {
            get
            {
                lock (gate)
                    return refused;
            }
        }

        /// <summary>Lines left out because the minute's character budget was used up.</summary>
        public long RefusedForBudget
        {
            get
            {
                lock (gate)
                    return refusedBudget;
            }
        }

        /// <summary>Categories in the table now (never more than <see cref="MaxCategories"/> + 1).</summary>
        public int Categories
        {
            get
            {
                lock (gate)
                    return slots.Count;
            }
        }

        /// <summary>
        /// The categories that had lines left out and have been quiet for a second (their next line may never come): how many each lost, and the counts are reset. A game calls it about once a second so that the end of a flood is
        /// always reported.
        /// </summary>
        public List<KeyValuePair<string, long>> TakeSuppressed()
        {
            List<KeyValuePair<string, long>> list = null;
            long now = nowMs();
            lock (gate)
            {
                foreach (KeyValuePair<string, Slot> kv in slots)
                {
                    Slot s = kv.Value;
                    if (s.Suppressed > 0 && (now - s.WindowStart >= 1000 || now < s.WindowStart))
                    {
                        if (list == null)
                            list = new List<KeyValuePair<string, long>>();
                        list.Add(new KeyValuePair<string, long>(kv.Key, s.Suppressed));
                        s.Suppressed = 0;
                    }
                }
            }
            return list ?? new List<KeyValuePair<string, long>>();
        }

        /// <summary>
        /// May a line of <paramref name="lineChars"/> characters be written now? When it may, <paramref name="suppressedBefore"/> is how many lines of this category were refused since the last one that was admitted (write a
        /// summary line first when it is not zero).
        /// </summary>
        public bool TryAdmit(string category, LogLevel level, int lineChars, out long suppressedBefore)
        {
            suppressedBefore = 0;
            bool urgent = level == LogLevel.Error || level == LogLevel.Security;
            long now = nowMs();
            lock (gate)
            {
                string key = category ?? "";
                if (!slots.TryGetValue(key, out Slot slot))
                {
                    if (slots.Count >= MaxCategories)
                    {
                        key = OverflowCategory;
                        if (!slots.TryGetValue(key, out slot))
                        {
                            slot = new Slot { WindowStart = now };
                            slots[key] = slot;
                        }
                    }
                    else
                    {
                        slot = new Slot { WindowStart = now };
                        slots[key] = slot;
                    }
                }
                if (now - slot.WindowStart >= 1000 || now < slot.WindowStart)
                {
                    slot.WindowStart = now;
                    slot.InWindow = 0;
                }
                if (now - globalWindowStart >= 1000 || now < globalWindowStart)
                {
                    globalWindowStart = now;
                    globalInWindow = 0;
                }
                if (now - byteWindowStart >= 60_000 || now < byteWindowStart)
                {
                    byteWindowStart = now;
                    bytesInWindow = 0;
                }
                int categoryLimit = urgent ? PerCategoryPerSecond * UrgentFactor : PerCategoryPerSecond;
                int globalLimit = urgent ? GlobalPerSecond * UrgentFactor : GlobalPerSecond;
                long byteLimit = urgent ? BytesPerMinute * UrgentFactor : BytesPerMinute;
                int cost = Math.Max(1, lineChars);
                bool overBudget = bytesInWindow + cost > byteLimit;
                if (slot.InWindow >= categoryLimit || globalInWindow >= globalLimit || overBudget)
                {
                    slot.Suppressed++;
                    refused++;
                    if (overBudget)
                        refusedBudget++;
                    return false;
                }
                slot.InWindow++;
                globalInWindow++;
                bytesInWindow += cost;
                admitted++;
                suppressedBefore = slot.Suppressed;
                slot.Suppressed = 0;
                return true;
            }
        }
    }
}
