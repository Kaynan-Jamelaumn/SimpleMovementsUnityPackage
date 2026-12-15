using System;
using System.Threading;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// Lag compensation rewinds the world to where the attacker says they saw it, clamped to a maximum (0.35 s in this game). The claim comes from the client, so a cheater can ALWAYS claim the maximum: it costs
    /// nothing and makes every shot land where the target WAS a third of a second ago. This monitor compares what clients claim with what their connection can honestly justify.
    /// <para>For every claim it keeps <c>claimed - RTT x factor</c> (the claim beyond the round-trip share the server measured itself). Once <see cref="AntiCheatSettings.ViewClaimWindow"/> (30) claims are in, it takes the
    /// MEDIAN of the window and raises a finding when that median stays above <see cref="AntiCheatSettings.ViewClaimMarginMs"/> (250 ms) for <see cref="AntiCheatSettings.ViewClaimSustainClaims"/> claims in a row; equivalently, "the median claim exceeds RTT x 0.75 + margin" (the design's RTT/2, plus a quarter of the round trip for the asymmetry of the path and the lag of the smoothed ping).
    /// The margin is wide on purpose: an honest claim contains the client's interpolation delay (2-3 ticks), the quantisation to a tick, the asymmetry of the path and the lag of the smoothed ping, none of which the server can see, and
    /// a fixed 100 ms flagged half of the mobile players in the false-positive model. The glue SHOULD report the claim net of interpolation and quantisation; the margin should then be set from the 99.9th percentile of honest excess in Shadow.
    /// A median, not a maximum: one lag spike or one odd claim moves it by one position; only a client that claims too much most of the time moves it. The finding repeats at most every
    /// <see cref="AntiCheatSettings.ViewClaimReemitMs"/> while the median stays over the limit.</para>
    /// <para><b>What the glue must report</b> (the rule is only as good as this definition): <see cref="ViewClaimEvent.ClaimedRewindMs"/> is the view age the client claims as the server derives it from the claimed view tick
    /// (before the server's clamp), and <see cref="ViewClaimEvent.MeasuredRttMs"/> the round trip the server measured. The design's formula RTT/2 + 100 ms assumes the claim is the ONE-WAY view age (server to client
    /// plus interpolation); if the glue reports the full delay NetLagCompensation computes (about one whole RTT plus interpolation), honest players exceed it and the factor must be 1.0 instead: Shadow shows that at once
    /// as a flag on nearly everybody. Report-only: it can flag, never kick or ban.</para>
    /// <para><b>What it cannot see:</b> a cheater who inflates only some claims (below the median, deliberately: that is the price of never flagging an honest lag spike), a cheater who inflates their measured RTT
    /// with a lag switch (the claim then looks justified; the server's clamp is the only bound), claims the game does not report (only combat that calls ReportView is observed), and anything about aim itself.</para>
    /// Thread-safe, bounded to <see cref="AntiCheatSettings.MaxSubjects"/> subjects.
    /// </summary>
    public sealed class ViewClaimMonitor
    {
        private sealed class State
        {
            public double[] Excess;
            public int Next;
            public int Count;
            public bool Over;
            public int OverRun;
            public long LastEmitMs;
        }

        [ThreadStatic]
        private static double[] scratch;

        private readonly AntiCheatSettings cfg;
        private readonly SubjectTable<State> table;
        private long ignored;
        private long unjudged;

        public ViewClaimMonitor(AntiCheatSettings settings)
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

        /// <summary>Malformed events (no subject, NaN, negative values).</summary>
        public long Ignored => Interlocked.Read(ref ignored);

        /// <summary>Claims not judged because the measured RTT was beyond <see cref="AntiCheatSettings.ViewClaimMaxRttMs"/>.</summary>
        public long UnjudgedHighRtt => Interlocked.Read(ref unjudged);

        /// <summary>The allowed claim for a given round trip: <c>RTT x (factor + asymmetry) + margin</c>.</summary>
        public double LimitFor(double rttMs) => rttMs * (cfg.ViewClaimRttFactor + cfg.ViewClaimAsymmetryFactor) + cfg.ViewClaimMarginMs;

        public bool Observe(in ViewClaimEvent e, long nowMs, out Finding finding)
        {
            finding = default(Finding);
            string subject = AntiCheatSubject.Normalize(e.Subject);
            if (subject == null || !Num.IsFinite(e.ClaimedRewindMs) || !Num.IsFinite(e.MeasuredRttMs) || e.ClaimedRewindMs < 0 || e.MeasuredRttMs < 0)
            {
                Interlocked.Increment(ref ignored);
                return false;
            }
            if (e.MeasuredRttMs > cfg.ViewClaimMaxRttMs)
            {
                Interlocked.Increment(ref unjudged);
                return false;
            }
            double claim = Math.Min(e.ClaimedRewindMs, cfg.ViewClaimMaxClaimMs);
            double excess = claim - e.MeasuredRttMs * (cfg.ViewClaimRttFactor + cfg.ViewClaimAsymmetryFactor);
            int window = cfg.ViewClaimWindow;
            double median;
            bool emit = false;

            SubjectTable<State>.Shard shard = table.ShardFor(subject);
            lock (shard.Gate)
            {
                State st = shard.GetOrCreate(subject, out bool created);
                if (st.Excess == null)
                    st.Excess = new double[window];
                st.Excess[st.Next] = excess;
                st.Next = (st.Next + 1) % window;
                if (st.Count < window)
                    st.Count++;
                if (st.Count < window)
                    return false; // the rule is about the last N claims: judge only a full window

                double[] tmp = scratch;
                if (tmp == null || tmp.Length < window)
                    tmp = scratch = new double[Math.Max(window, 64)];
                Array.Copy(st.Excess, tmp, window);
                median = Num.Median(tmp, window);

                if (median > cfg.ViewClaimMarginMs)
                {
                    if (st.OverRun < int.MaxValue)
                        st.OverRun++;
                    if (st.OverRun >= cfg.ViewClaimSustainClaims && (!st.Over || nowMs - st.LastEmitMs >= cfg.ViewClaimReemitMs || nowMs < st.LastEmitMs))
                    {
                        emit = true;
                        st.LastEmitMs = nowMs;
                    }
                    if (st.OverRun >= cfg.ViewClaimSustainClaims)
                        st.Over = true;
                }
                else
                {
                    st.Over = false;
                    st.OverRun = 0;
                }
            }

            if (!emit || !(cfg.ViewClaimWeight > 0))
                return false;
            finding.Component = ScoreComponent.ViewClaim;
            finding.Weight = cfg.ViewClaimWeight;
            finding.Reason = AntiCheatReasons.ViewClaimHigh;
            finding.Subject = subject;
            finding.ConnKey = e.ConnKey;
            finding.Key = AntiCheatReasons.ViewClaimHigh;
            finding.N1 = median;
            finding.N2 = cfg.ViewClaimMarginMs;
            finding.N3 = e.MeasuredRttMs;
            finding.L1 = window;
            return true;
        }
    }
}
