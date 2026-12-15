using System;
using System.Threading;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// Watches the one thing a client of a SERVER-AUTHORITATIVE movement game can still manipulate: how many movement inputs it gets the server to consume. The client sends only intentions (one per tick) and
    /// the server computes speed, stamina and position itself, so a speed hack here is "more inputs than ticks": a client whose clock runs fast, or that floods its input queue, moves further per server tick.
    /// <para>Signals (all judged in server ticks, so a server that stalls and catches up is not mistaken for a cheater):</para>
    /// <list type="bullet">
    /// <item><b>Surplus</b> (the main signal): a leaky bucket that gains one input of budget per elapsed server tick (up to <see cref="AntiCheatSettings.CadenceBurstAllowanceTicks"/> PLUS the inputs the client reports as queued, at most
    /// <see cref="AntiCheatSettings.CadenceMaxBankTicks"/>: a stall banks credit, and the inputs that piled up during it are exactly what the server will consume in the catch-up) and loses one per
    /// consumed input. Consumption beyond the banked budget plus <see cref="AntiCheatSettings.CadenceDebtLimitTicks"/> is a violation. An honest client's queued burst after a lag spike is paid for by the credit the stall banked;
    /// a client that consumes two inputs per tick forever runs out of credit in seconds.</item>
    /// <item><b>Rate</b>: inputs consumed per wall-clock second above tick rate times <see cref="AntiCheatSettings.CadenceRateFactor"/> for several windows in a row, while no banked credit is left to pay for it (a catch-up after a stall is). Only judged while the server's own tick rate is within
    /// <see cref="AntiCheatSettings.CadenceTickDriftTolerance"/> of nominal: when the server itself drifts (overload, catch-up) the comparison means nothing and the window is skipped (<see cref="DriftSuppressedWindows"/>).</item>
    /// <item><b>Queue depth</b>: a queue that stays at or above <see cref="AntiCheatSettings.CadenceQueueDepthLimit"/> for <see cref="AntiCheatSettings.CadenceQueueSustainMs"/> WHILE the server consumes more than one input per tick over that
    /// period. A deep queue alone is what a server that drains one input per tick keeps after every stall (the whole stall becomes a standing queue): it is latency, not speed, and says nothing about the client.</item>
    /// <item><b>Burst</b>: more than <see cref="AntiCheatSettings.CadenceMaxMovesPerTick"/> inputs in a single tick (low weight).</item>
    /// </list>
    /// REPORT-ONLY FOREVER: its strongest effect is a flag (see <see cref="AntiCheatNames.CeilingOf"/>).
    /// <para><b>What it cannot see:</b> positions (it never looks at them: server-driven moves, knockback, dashes, portals and respawns are invisible to it by design, which is also why it cannot false-positive on them);
    /// a client that moves at the legal rate but with perfect, inhuman inputs (that is a bot, not a speed hack); a cheat so small it stays inside the burst allowance (a clock 0.5 percent fast takes minutes to leave it);
    /// and speed gained any way other than input volume (there is none in a server-authoritative design, and if there is, it is a server bug). It needs the glue to report the SERVER tick and the number of inputs actually
    /// consumed; if Fish-Net's catch-up behaviour consumes more per tick than the placeholders assume, it flags honest players in Shadow, which is what Shadow is for.</para>
    /// Thread-safe (per-subject state behind striped locks, bounded to <see cref="AntiCheatSettings.MaxSubjects"/>).
    /// </summary>
    public sealed class InputCadenceMonitor
    {
        private sealed class State
        {
            public bool Has;
            public long LastTick;
            public long LastMs;
            public double Credit;
            public long WinStartMs;
            public long WinTicks;
            public long WinConsumed;
            public int FastWindows;
            public long QueueHighSinceMs;
            public long QueueTicks;
            public long QueueConsumed;
        }

        private readonly AntiCheatSettings cfg;
        private readonly SubjectTable<State> table;
        private long driftSuppressed;
        private long ignored;

        public InputCadenceMonitor(AntiCheatSettings settings)
        {
            cfg = (settings ?? new AntiCheatSettings()).Normalized();
            table = new SubjectTable<State>(cfg.MaxSubjects, cfg.Shards, () => new State());
        }

        public int TrackedSubjects => table.Count;

        /// <summary>Subjects the monitor forgot to stay within its bound.</summary>
        public long Evictions => table.Evictions;

        internal Action EvictionHook
        {
            set => table.OnEvict = value;
        }

        /// <summary>Per-second windows that were skipped because the server's own tick rate was off nominal.</summary>
        public long DriftSuppressedWindows => Interlocked.Read(ref driftSuppressed);

        public long Ignored => Interlocked.Read(ref ignored);

        /// <summary>Feeds one sample. <paramref name="nowMs"/> is the engine's monotonic clock. Returns true with a finding when this sample completed a violation.</summary>
        public bool Observe(in InputSampleEvent e, long nowMs, out Finding finding)
        {
            finding = default(Finding);
            string subject = AntiCheatSubject.Normalize(e.Subject);
            if (subject == null || e.Tick < 0)
            {
                Interlocked.Increment(ref ignored);
                return false;
            }
            int consumed = Num.Clamp(e.MovesConsumed, 0, 1_000_000);
            int queue = Num.Clamp(e.QueueDepth, 0, 1_000_000);

            double weight = 0;
            string reason = null;
            double bestWeight = 0;
            double debt = 0;
            double perSecond = 0;
            long dTicks = 0;

            SubjectTable<State>.Shard shard = table.ShardFor(subject);
            lock (shard.Gate)
            {
                State st = shard.GetOrCreate(subject, out bool created);
                if (!st.Has || e.Tick < st.LastTick || nowMs < st.LastMs || nowMs - st.LastMs > cfg.CadenceStaleMs)
                {
                    // a new session for the monitor: no history to compare with
                    st.Has = true;
                    st.LastTick = e.Tick;
                    st.LastMs = nowMs;
                    st.Credit = 0;
                    st.WinStartMs = nowMs;
                    st.WinTicks = 0;
                    st.WinConsumed = 0;
                    st.FastWindows = 0;
                    st.QueueHighSinceMs = queue >= cfg.CadenceQueueDepthLimit ? nowMs : 0;
                    st.QueueTicks = 0;
                    st.QueueConsumed = 0;
                    return false;
                }

                dTicks = Num.Clamp(e.Tick - st.LastTick, 0L, 1_000_000L);
                st.LastTick = e.Tick;
                st.LastMs = nowMs;

                // 1) burst: far more than catch-up in one go
                if (consumed > (long)cfg.CadenceMaxMovesPerTick * Math.Max(1L, dTicks))
                    Add(ref weight, ref bestWeight, ref reason, cfg.CadenceBurstWeight, AntiCheatReasons.InputBurst);

                // 2) surplus: a leaky bucket in inputs, filled by elapsed ticks, drained by consumed inputs
                // the bank is the allowance plus what the client has queued (the stall's own inputs), never more than the hard limit
                double bank = Math.Min((double)cfg.CadenceMaxBankTicks, (double)cfg.CadenceBurstAllowanceTicks + queue);
                st.Credit = Math.Min(bank, st.Credit + dTicks) - consumed;
                if (st.Credit < -cfg.CadenceDebtLimitTicks)
                {
                    debt = -st.Credit;
                    st.Credit = 0; // the next violation has to be earned again
                    Add(ref weight, ref bestWeight, ref reason, cfg.CadenceSurplusWeight, AntiCheatReasons.InputSurplus);
                }

                // 3) per-second rate, only while the server's own tick rate is healthy
                st.WinTicks = Num.SatAdd(st.WinTicks, dTicks);
                st.WinConsumed = Num.SatAdd(st.WinConsumed, consumed);
                long span = nowMs - st.WinStartMs;
                if (span >= cfg.CadenceRateWindowMs)
                {
                    double seconds = span / 1000.0;
                    double observedTickRate = st.WinTicks / seconds;
                    bool healthy = Math.Abs(observedTickRate - cfg.TickRate) <= cfg.TickRate * cfg.CadenceTickDriftTolerance;
                    if (!healthy)
                    {
                        Interlocked.Increment(ref driftSuppressed);
                        st.FastWindows = 0;
                    }
                    else
                    {
                        perSecond = st.WinConsumed / seconds;
                        // a fast window is only evidence while the surplus bucket has no credit left to pay for it: the server's catch-up after a stall consumes 2 inputs per tick for as long as the queue is long, and that is paid for by the credit the stall banked
                        if (perSecond > cfg.TickRate * cfg.CadenceRateFactor && st.Credit <= 0)
                        {
                            st.FastWindows++;
                            if (st.FastWindows >= cfg.CadenceRateSustainWindows)
                                Add(ref weight, ref bestWeight, ref reason, cfg.CadenceRateWeight, AntiCheatReasons.InputRate);
                        }
                        else
                        {
                            st.FastWindows = 0;
                        }
                    }
                    st.WinStartMs = nowMs;
                    st.WinTicks = 0;
                    st.WinConsumed = 0;
                }

                // 4) a queue that stays deep while the server consumes more than one input per tick (a standing queue drained one per tick is only latency)
                if (queue >= cfg.CadenceQueueDepthLimit)
                {
                    if (st.QueueHighSinceMs == 0)
                    {
                        st.QueueHighSinceMs = nowMs;
                        st.QueueTicks = 0;
                        st.QueueConsumed = 0;
                    }
                    else
                    {
                        st.QueueTicks = Num.SatAdd(st.QueueTicks, dTicks);
                        st.QueueConsumed = Num.SatAdd(st.QueueConsumed, consumed);
                        if (nowMs - st.QueueHighSinceMs >= cfg.CadenceQueueSustainMs)
                        {
                            if (st.QueueConsumed > st.QueueTicks * 1.1 + cfg.CadenceDebtLimitTicks)
                                Add(ref weight, ref bestWeight, ref reason, cfg.CadenceQueueWeight, AntiCheatReasons.InputQueue);
                            st.QueueHighSinceMs = nowMs; // judged again after another sustain period
                            st.QueueTicks = 0;
                            st.QueueConsumed = 0;
                        }
                    }
                }
                else
                {
                    st.QueueHighSinceMs = 0;
                }
            }

            if (!(weight > 0))
                return false;
            finding.Component = ScoreComponent.InputCadence;
            finding.Weight = weight;
            finding.Reason = reason;
            finding.Subject = subject;
            finding.ConnKey = e.ConnKey;
            finding.Key = reason;
            finding.N1 = debt;
            finding.N2 = perSecond;
            finding.N3 = queue;
            finding.L1 = dTicks;
            finding.L2 = consumed;
            return true;
        }

        private static void Add(ref double total, ref double best, ref string reason, double w, string why)
        {
            if (!(w > 0))
                return;
            total += w;
            if (w > best)
            {
                best = w;
                reason = why;
            }
        }
    }
}
