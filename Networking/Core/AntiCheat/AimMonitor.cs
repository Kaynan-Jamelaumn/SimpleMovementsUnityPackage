using System;
using System.Threading;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// Evidence for a HUMAN to review about aim assistance and aim bots, and nothing more: it is report-only FOREVER. The server trusts the aim rays clients send, so an aimbot is the cheat a server-authoritative
    /// design cannot prevent, only observe. Its component can raise a flag; <see cref="AntiCheatNames.CeilingOf"/> makes a kick or a ban from it impossible in code, whatever the settings say, because every signal here
    /// has an honest explanation (a very good player, a controller with aim assist, a lag spike, an auto-target ability reported by mistake).
    /// <list type="bullet">
    /// <item><b>Snap</b>: the aim rotated faster than <see cref="AntiCheatSettings.AimSnapDegPerSecond"/> within the last frame and the shot HIT; this many snap-hits among the last <see cref="AntiCheatSettings.AimWindow"/> shots.</item>
    /// <item><b>Hit rate by distance</b>: in each distance bucket the LOWER bound of a Wilson confidence interval of the hit rate must exceed what is ASSUMED to be beyond any player (a placeholder, see the settings) before it counts, and only after
    /// <see cref="AntiCheatSettings.AimMinShotsPerBucket"/> shots in that bucket (small samples prove nothing).</item>
    /// <item><b>Reaction time</b>: shots fired faster than a player is ASSUMED able to react (<see cref="AntiCheatSettings.AimMinReactionMs"/>, a placeholder) from the moment the target became a legal target.</item>
    /// </list>
    /// A signal that stays true is repeated at most every <see cref="AntiCheatSettings.AimReemitMs"/>.
    /// <para><b>What it cannot see:</b> an aimbot that is deliberately human-like (limited snap speed, humanised delay, hit rate kept at 60 percent): it is built to be invisible to exactly these statistics; a player using
    /// someone else's account; triggerbots that only press fire (the reaction signal sees them, the snap signal does not); any cheat that is not about aim. The glue must report only MANUALLY aimed attacks: an ability that
    /// locks on has a 100 percent hit rate by design and would flag every player who uses it (Shadow shows that immediately).</para>
    /// Thread-safe, bounded to <see cref="AntiCheatSettings.MaxSubjects"/> subjects.
    /// </summary>
    public sealed class AimMonitor
    {
        private const byte SnapHit = 1;
        private const byte FastReaction = 2;

        private sealed class State
        {
            public byte[] Ring;
            public int Next;
            public int Count;
            public int[] Shots;
            public int[] Hits;
            public bool SnapOver;
            public bool ReactionOver;
            public bool[] RateOver;
            public long SnapEmitMs;
            public long ReactionEmitMs;
            public long[] RateEmitMs;
        }

        private readonly AntiCheatSettings cfg;
        private readonly SubjectTable<State> table;
        private readonly int buckets;
        private long ignored;

        public AimMonitor(AntiCheatSettings settings)
        {
            cfg = (settings ?? new AntiCheatSettings()).Normalized();
            buckets = cfg.AimDistanceEdgesMeters.Length + 1;
            table = new SubjectTable<State>(cfg.MaxSubjects, cfg.Shards, () => new State());
        }

        public int TrackedSubjects => table.Count;

        /// <summary>Subjects the monitor forgot to stay within its bound.</summary>
        public long Evictions => table.Evictions;

        internal Action EvictionHook
        {
            set => table.OnEvict = value;
        }

        public long Ignored => Interlocked.Read(ref ignored);

        /// <summary>The distance bucket (0 = nearest) a shot at <paramref name="meters"/> belongs to.</summary>
        public int BucketOf(double meters)
        {
            double[] edges = cfg.AimDistanceEdgesMeters;
            for (int i = 0; i < edges.Length; i++)
                if (meters < edges[i])
                    return i;
            return edges.Length;
        }

        /// <summary>
        /// The lower bound of the Wilson score interval of <paramref name="hits"/> out of <paramref name="shots"/> at confidence <paramref name="z"/> (1.96 = 95 percent): the hit rate the data prove at least.
        /// </summary>
        public static double WilsonLowerBound(int hits, int shots, double z)
        {
            if (shots <= 0)
                return 0.0;
            double n = shots;
            double p = Math.Min(1.0, Math.Max(0.0, hits / n));
            double z2 = z * z;
            double denom = 1.0 + z2 / n;
            double center = p + z2 / (2.0 * n);
            double margin = z * Math.Sqrt(p * (1.0 - p) / n + z2 / (4.0 * n * n));
            return Math.Max(0.0, (center - margin) / denom);
        }

        public bool Observe(in AimSampleEvent e, long nowMs, out Finding finding)
        {
            finding = default(Finding);
            string subject = AntiCheatSubject.Normalize(e.Subject);
            if (subject == null || !Num.IsFinite(e.AngularSpeed) || !Num.IsFinite(e.TargetDistance) || !Num.IsFinite(e.ReactionMs) || e.AngularSpeed < 0 || e.TargetDistance < 0)
            {
                Interlocked.Increment(ref ignored);
                return false;
            }
            double speed = Math.Min(e.AngularSpeed, 10_000_000.0);
            int bucket = BucketOf(e.TargetDistance);
            byte flags = 0;
            if (e.Hit && speed >= cfg.AimSnapDegPerSecond)
                flags |= SnapHit;
            if (e.ReactionMs > 0 && e.ReactionMs < cfg.AimMinReactionMs)
                flags |= FastReaction;

            double weight = 0;
            string reason = null;
            double n1 = 0, n2 = 0, n3 = 0;
            long l1 = 0;

            SubjectTable<State>.Shard shard = table.ShardFor(subject);
            lock (shard.Gate)
            {
                State st = shard.GetOrCreate(subject, out bool created);
                if (st.Ring == null)
                {
                    st.Ring = new byte[cfg.AimWindow];
                    st.Shots = new int[buckets];
                    st.Hits = new int[buckets];
                    st.RateOver = new bool[buckets];
                    st.RateEmitMs = new long[buckets];
                }
                st.Ring[st.Next] = flags;
                st.Next = (st.Next + 1) % st.Ring.Length;
                if (st.Count < st.Ring.Length)
                    st.Count++;
                if (++st.Shots[bucket] > 1000)
                {
                    // old shots fade: keep the ratio, halve the weight of the past
                    st.Shots[bucket] /= 2;
                    st.Hits[bucket] /= 2;
                }
                if (e.Hit)
                    st.Hits[bucket]++;

                // 1) snap-hits in the window
                int snaps = 0, fast = 0;
                for (int i = 0; i < st.Count; i++)
                {
                    if ((st.Ring[i] & SnapHit) != 0)
                        snaps++;
                    if ((st.Ring[i] & FastReaction) != 0)
                        fast++;
                }
                bool snapNow = st.Count >= cfg.AimWindow && snaps >= cfg.AimSnapHitsToFlag;
                if (Edge(snapNow, ref st.SnapOver, ref st.SnapEmitMs, nowMs))
                {
                    weight += cfg.AimWeight;
                    reason = AntiCheatReasons.AimSnap;
                    n1 = snaps;
                    l1 = st.Count;
                }

                // 2) reaction times assumed beyond a player
                bool reactNow = st.Count >= cfg.AimWindow && fast >= cfg.AimFastReactionsToFlag;
                if (Edge(reactNow, ref st.ReactionOver, ref st.ReactionEmitMs, nowMs))
                {
                    weight += cfg.AimWeight;
                    if (reason == null)
                    {
                        reason = AntiCheatReasons.AimReaction;
                        n1 = fast;
                        l1 = st.Count;
                    }
                }

                // 3) hit rate in this shot's distance bucket
                int shots = st.Shots[bucket];
                bool rateNow = false;
                double lower = 0;
                if (shots >= cfg.AimMinShotsPerBucket)
                {
                    lower = WilsonLowerBound(st.Hits[bucket], shots, cfg.AimWilsonZ);
                    rateNow = lower > cfg.AimMaxPlausibleHitRate[bucket];
                }
                if (Edge(rateNow, ref st.RateOver[bucket], ref st.RateEmitMs[bucket], nowMs))
                {
                    weight += cfg.AimWeight;
                    if (reason == null)
                    {
                        reason = AntiCheatReasons.AimHitRate;
                        n1 = st.Hits[bucket];
                        n2 = lower;
                        n3 = bucket;
                        l1 = shots;
                    }
                }
            }

            if (!(weight > 0) || reason == null)
                return false;
            finding.Component = ScoreComponent.Aim;
            finding.Weight = weight;
            finding.Reason = reason;
            finding.Subject = subject;
            finding.ConnKey = e.ConnKey;
            finding.Key = reason;
            finding.N1 = n1;
            finding.N2 = n2;
            finding.N3 = n3;
            finding.L1 = l1;
            return true;
        }

        // a condition raises one finding when it becomes true and again at most every reemit period while it stays true
        private bool Edge(bool now, ref bool over, ref long lastEmit, long nowMs)
        {
            if (!now)
            {
                over = false;
                return false;
            }
            bool emit = !over || nowMs - lastEmit >= cfg.AimReemitMs || nowMs < lastEmit;
            over = true;
            if (emit)
                lastEmit = nowMs;
            return emit;
        }
    }
}
