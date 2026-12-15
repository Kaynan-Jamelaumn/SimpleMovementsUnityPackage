using System;
using System.Collections.Generic;
using GameNet.Diagnostics;

namespace GameNet.Security
{
    /// <summary>
    /// A connect flood or a frame flood must not become a LOG flood: a Unity <c>Debug.Log</c> captures a stack trace per call and stalls the main thread, and a disk fills. Per (category, reason)
    /// the first few events each second are written; the rest are only COUNTED, and one summary line per minute says how many were left out. Reasons must come from a small fixed set
    /// (an enum's names, never an address or an account name: the table is bounded, and anything beyond its size shares one overflow slot).
    /// There are no timers: a summary is written by the next call that finds it due, or by <see cref="Flush"/> (a game calls it from its per-frame pump).
    /// Thread-safe.
    /// </summary>
    public sealed class LogLimiter
    {
        private sealed class Slot
        {
            public SMLog Log;
            public LogLevel Level;
            public string Reason = "";
            public long WindowStart;
            public int InWindow;
            public long SuppressedSinceSummary;
            public long SummaryDueAt;
        }

        private readonly Func<long> nowMs;
        private readonly int perSecond;
        private readonly long summaryMs;
        private readonly int maxSlots;
        private readonly Dictionary<string, Slot> slots = new Dictionary<string, Slot>(StringComparer.Ordinal);
        private readonly object gate = new object();
        private long suppressedTotal;
        private long writtenTotal;
        private long nextFlushCheck;

        public LogLimiter(Func<long> nowMs = null, int perSecond = 5, long summaryEveryMs = 60_000, int maxSlots = 256)
        {
            this.nowMs = nowMs ?? MonotonicClock.Source;
            this.perSecond = Math.Max(1, perSecond);
            summaryMs = Math.Max(1000, summaryEveryMs);
            this.maxSlots = Math.Max(8, maxSlots);
        }

        /// <summary>Events that were counted instead of written.</summary>
        public long Suppressed
        {
            get
            {
                lock (gate)
                    return suppressedTotal;
            }
        }

        public long Written
        {
            get
            {
                lock (gate)
                    return writtenTotal;
            }
        }

        /// <summary>Writes the event unless this (category, reason) has used up its second. Returns whether it was written. <paramref name="fields"/> are key, value, key, value...</summary>
        public bool Write(SMLog log, LogLevel level, string reason, string message, params string[] fields)
        {
            if (log == null)
                return false;
            long now = nowMs();
            bool allowed;
            lock (gate)
            {
                Slot slot = SlotFor(log, level, reason, now);
                if (now - slot.WindowStart >= 1000 || now < slot.WindowStart)
                {
                    slot.WindowStart = now;
                    slot.InWindow = 0;
                }
                if (slot.InWindow < perSecond)
                {
                    slot.InWindow++;
                    writtenTotal++;
                    allowed = true;
                }
                else
                {
                    slot.SuppressedSinceSummary++;
                    suppressedTotal++;
                    allowed = false;
                }
            }
            if (allowed)
                log.Write(level, message, fields);
            FlushDue(now);
            return allowed;
        }

        public bool Security(SMLog log, string reason, string message, params string[] fields) => Write(log, LogLevel.Security, reason, message, fields);

        public bool Warn(SMLog log, string reason, string message, params string[] fields) => Write(log, LogLevel.Warn, reason, message, fields);

        /// <summary>Writes the summaries that are due (one line per reason that had events left out). Returns how many lines were written.</summary>
        public int Flush() => FlushDue(nowMs());

        private Slot SlotFor(SMLog log, LogLevel level, string reason, long now)
        {
            string key = log.Category + "|" + (reason ?? "");
            if (!slots.TryGetValue(key, out Slot slot))
            {
                if (slots.Count >= maxSlots)
                {
                    key = log.Category + "|(other)";
                    if (slots.TryGetValue(key, out slot))
                        return slot;
                }
                slot = new Slot { Log = log, Level = level, Reason = key.Substring(log.Category.Length + 1), WindowStart = now, SummaryDueAt = now + summaryMs };
                slots[key] = slot;
            }
            return slot;
        }

        private int FlushDue(long now)
        {
            List<Slot> due = null;
            lock (gate)
            {
                if (now < nextFlushCheck && now >= nextFlushCheck - 1000)
                    return 0; // checked a moment ago
                nextFlushCheck = now + 1000;
                foreach (KeyValuePair<string, Slot> kv in slots)
                {
                    Slot s = kv.Value;
                    if (now >= s.SummaryDueAt)
                    {
                        if (s.SuppressedSinceSummary > 0)
                        {
                            if (due == null)
                                due = new List<Slot>();
                            due.Add(new Slot { Log = s.Log, Level = s.Level, Reason = s.Reason, SuppressedSinceSummary = s.SuppressedSinceSummary });
                            s.SuppressedSinceSummary = 0;
                        }
                        s.SummaryDueAt = now + summaryMs;
                    }
                }
            }
            if (due == null)
                return 0;
            foreach (Slot s in due)
                s.Log.Write(s.Level, "repeated events left out of the log", "reason", s.Reason, "count", s.SuppressedSinceSummary.ToString(), "per_second_limit", perSecond.ToString());
            return due.Count;
        }
    }
}
