using System;
using System.Threading;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// Replaces statistical "growth z-scores" (which misfire on heavy-tailed economies and on new accounts) with bookkeeping: every creation of currency or items carries a SOURCE tag, every move between subjects is
    /// a Transfer, and when a subject's balance is reported the ledger asks "is this explained?".
    /// <para>For each (subject, kind) it keeps the balance last seen and, since then, what was created for the subject, received and sent. At the next <see cref="ValueBalanceEvent"/>:
    /// <c>unexplained = balance - (previous + created + received - sent)</c>. Spending, selling and losing value are not events in the closed set, so the balance can legitimately be BELOW the expectation by any amount: only a
    /// POSITIVE gap is a signal (a lower bound of what appeared from nowhere), which makes the rule safe against every sink the game never instruments. Above the kind's tolerance the gap is scored in proportion to
    /// <see cref="ValueKindPolicy.FlagAmount"/> (the component can only flag), and a gap of at least <see cref="ValueKindPolicy.HighConfidenceAmount"/> is HIGH CONFIDENCE: the only value rule that can kick, and after a kick ban, automatically.</para>
    /// <para><b>The contract the glue must keep:</b> every path that creates value reports <see cref="ValueCreatedEvent"/> with a source (a creation without one does not explain anything and is counted in
    /// <see cref="UntaggedCreations"/>), every incoming and outgoing move is a <see cref="TransferEvent"/>, and events for a change are reported BEFORE the balance that includes it. A missed source is a false positive
    /// in the dangerous direction: the player seems to have made value from nothing. That is why this rule ships in Shadow, and why the high-confidence amount is large.</para>
    /// <para><b>What the ledger tolerates</b> (an exact ledger turns every dropped, doubled, reordered or absurd event into an accusation; each of these is bounded, and none of them hides more than the event it forgives):
    /// <list type="bullet">
    /// <item><b>A balance that predates a transfer</b> (an autosave snapshot taken a moment before the trade commit, reported after the Transfer): transfers younger than <see cref="AntiCheatSettings.LedgerRecentSentMs"/> may not be in the balance
    /// yet; when the balance is explained WITHOUT them they are carried to the next balance instead of being counted against this one. A sender whose balance never drops is caught at the second report.</item>
    /// <item><b>A transfer that arrives twice</b> (an at-least-once link): an identical transfer within <see cref="AntiCheatSettings.LedgerDuplicateWindowMs"/> is a possible duplicate and is not counted against the sender when that is what explains the balance.</item>
    /// <item><b>Events that travel over different links</b> (the player hopped between nodes): a gap seen in a balance that comes from ANOTHER origin than the previous one is held for <see cref="AntiCheatSettings.LedgerGraceMs"/>; a creation or a transfer that arrives meanwhile pays it off.
    /// Only a gap that survives the grace period is a finding.</item>
    /// <item><b>A drip under the tolerance</b>: the part of a rise below the kind's tolerance is carried and decays (<see cref="AntiCheatSettings.LedgerResidualHalfLifeSeconds"/>); what accumulates is judged. 99 gold at every autosave is a finding within minutes; the game's own rounding decays away.</item>
    /// <item><b>Absurd amounts</b> (above <see cref="AntiCheatSettings.MaxEventAmount"/>) are not amounts: the event is ignored and counted.</item>
    /// </list>
    /// Items need their own scale: kinds starting with <see cref="AntiCheatSettings.ItemKindPrefixes"/> use <see cref="AntiCheatSettings.ItemValueKind"/> (copies), every other kind without an entry uses the currency default.</para>
    /// <para><b>What it cannot see:</b> value created and spent (or sold) between two balance reports; a dupe whose copies were created through a path that reports a legitimate source; value created into the world
    /// (ground items) unless the glue reports the world pool as a subject with its own balance; anything about WHO benefits (that is the mule graph's job); a cheater who mints less than about tolerance x 0.69 / half-life
    /// per second forever (the residual decays); a cheater who transfers value out and is forgiven the duplicate or the snapshot once per window (bounded by the amount he really sent); a cheater who mints and leaves before a held cross-node gap is judged.
    /// Judgement happens at the next balance report: a held gap that is never followed by another report is never emitted.</para>
    /// Thread-safe, bounded: <see cref="AntiCheatSettings.MaxSubjects"/> subjects with at most <see cref="AntiCheatSettings.MaxKindsPerSubject"/> kinds each. A kind that has a baseline is never forgotten for one that has not.
    /// </summary>
    public sealed class SourceLedger
    {
        private struct KindState
        {
            public string Kind;
            public bool HasBaseline;
            public long Baseline;
            public long Created;
            public long Received;
            public long SentOld;      // outgoing transfers older than the recent window
            public long SentA;        // two rotating buckets of recent outgoing transfers (each at most LedgerRecentSentMs long)
            public long SentB;
            public long BucketBStartMs;
            public long SentDupe;     // possible duplicates of the previous outgoing transfer
            public string LastPeer;
            public long LastAmount;
            public long LastSentMs;
            public long TouchedMs;
            public string BaselineOrigin;
            public long Pending;      // a positive gap from a cross-origin report, held until the grace period has passed
            public long PendingAtMs;
            public double Residual;   // sub-tolerance gaps, decaying
            public long ResidualAtMs;
        }

        private sealed class State
        {
            public KindState[] Kinds;
            public int Count;
        }

        private const int MaxKindLength = 48;

        private readonly AntiCheatSettings cfg;
        private readonly SubjectTable<State> table;
        private readonly long maxAmount;
        private readonly long recentMs;
        private readonly long dupMs;
        private readonly long graceMs;
        private readonly double residualDecayPerMs;
        private long ignored;
        private long untagged;
        private long forgiven;

        public SourceLedger(AntiCheatSettings settings)
        {
            cfg = (settings ?? new AntiCheatSettings()).Normalized();
            table = new SubjectTable<State>(cfg.MaxSubjects, cfg.Shards, () => new State());
            maxAmount = cfg.MaxEventAmount;
            recentMs = cfg.LedgerRecentSentMs;
            dupMs = cfg.LedgerDuplicateWindowMs;
            graceMs = cfg.LedgerGraceMs;
            residualDecayPerMs = Math.Log(2.0) / (cfg.LedgerResidualHalfLifeSeconds * 1000.0);
        }

        public int TrackedSubjects => table.Count;

        /// <summary>Subjects the ledger forgot to stay within its bound (their baselines are rebuilt at their next balance).</summary>
        public long Evictions => table.Evictions;

        internal Action EvictionHook
        {
            set => table.OnEvict = value;
        }

        /// <summary>Events dropped as malformed (no subject or kind, negative, zero or absurd amount).</summary>
        public long Ignored => Interlocked.Read(ref ignored);

        /// <summary>Creations reported without a source tag: they explain nothing, and every one is a hole in the game's instrumentation.</summary>
        public long UntaggedCreations => Interlocked.Read(ref untagged);

        /// <summary>Gaps that were forgiven (a late creation, a duplicate transfer, a snapshot that predated a transfer) instead of being judged.</summary>
        public long Forgiven => Interlocked.Read(ref forgiven);

        private static bool ValidKind(string kind) => !string.IsNullOrEmpty(kind) && kind.Length <= MaxKindLength;

        // The caller holds the shard lock. Finds the slot of a kind. A kind that is not there is created while there is room; when the table is full a kind WITHOUT a baseline goes first (it holds nothing to lose: the first balance
        // only sets a baseline), and a kind WITH one only for a balance report (forBalance): events for a new kind never push a baseline out. -1 = no slot (the event is dropped: there is no baseline to reconcile it against).
        private int Slot(State st, string kind, long nowMs, bool forBalance)
        {
            if (st.Kinds == null)
                st.Kinds = new KindState[4];
            for (int i = 0; i < st.Count; i++)
            {
                if (string.Equals(st.Kinds[i].Kind, kind, StringComparison.Ordinal))
                {
                    st.Kinds[i].TouchedMs = nowMs;
                    return i;
                }
            }
            int index;
            if (st.Count < cfg.MaxKindsPerSubject)
            {
                if (st.Count == st.Kinds.Length)
                    Array.Resize(ref st.Kinds, Math.Min(cfg.MaxKindsPerSubject, st.Kinds.Length * 2));
                index = st.Count++;
            }
            else
            {
                index = -1; // the least recently touched kind WITHOUT a baseline
                for (int i = 0; i < st.Count; i++)
                    if (!st.Kinds[i].HasBaseline && (index < 0 || st.Kinds[i].TouchedMs < st.Kinds[index].TouchedMs))
                        index = i;
                if (index < 0)
                {
                    if (!forBalance)
                        return -1;
                    index = 0; // every kind has a baseline and a balance of a new one arrives: the least recently updated baseline makes room
                    for (int i = 1; i < st.Count; i++)
                        if (st.Kinds[i].TouchedMs < st.Kinds[index].TouchedMs)
                            index = i;
                }
            }
            st.Kinds[index] = new KindState { Kind = kind, TouchedMs = nowMs };
            return index;
        }

        // pays a held gap off with value that arrived late; returns what is left of the amount
        private static long PayPending(ref KindState k, long amount)
        {
            if (k.Pending <= 0)
                return amount;
            long pay = Math.Min(k.Pending, amount);
            k.Pending -= pay;
            return amount - pay;
        }

        /// <summary>Records that <paramref name="e"/>.Amount of a kind was created for the subject by a tagged source. False when the event was ignored.</summary>
        public bool OnCreated(in ValueCreatedEvent e, long nowMs)
        {
            string subject = AntiCheatSubject.Normalize(e.Subject);
            if (subject == null || !ValidKind(e.Kind) || e.Amount <= 0 || e.Amount > maxAmount)
            {
                Interlocked.Increment(ref ignored);
                return false;
            }
            if (string.IsNullOrEmpty(e.Source) || e.Source.Length > MaxKindLength)
            {
                Interlocked.Increment(ref untagged);
                return false;
            }
            SubjectTable<State>.Shard shard = table.ShardFor(subject);
            lock (shard.Gate)
            {
                State st = shard.GetOrCreate(subject, out bool created);
                int i = Slot(st, e.Kind, nowMs, false);
                if (i < 0)
                    return true;
                long before = st.Kinds[i].Pending;
                long left = PayPending(ref st.Kinds[i], e.Amount);
                if (st.Kinds[i].Pending != before)
                    Interlocked.Increment(ref forgiven);
                st.Kinds[i].Created = Num.SatAdd(st.Kinds[i].Created, left);
            }
            return true;
        }

        /// <summary>Records a move between two subjects: it explains a rise for the receiver and a fall for the sender. The two updates are done one after the other, never holding two locks.</summary>
        public bool OnTransfer(in TransferEvent e, long nowMs)
        {
            string from = AntiCheatSubject.Normalize(e.From);
            string to = AntiCheatSubject.Normalize(e.To);
            if (from == null || to == null || !ValidKind(e.Kind) || e.Amount <= 0 || e.Amount > maxAmount || string.Equals(from, to, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref ignored);
                return false;
            }
            SubjectTable<State>.Shard sf = table.ShardFor(from);
            lock (sf.Gate)
            {
                State st = sf.GetOrCreate(from, out bool created);
                int i = Slot(st, e.Kind, nowMs, false);
                if (i >= 0)
                    NoteSent(ref st.Kinds[i], to, e.Amount, nowMs);
            }
            SubjectTable<State>.Shard st2 = table.ShardFor(to);
            lock (st2.Gate)
            {
                State st = st2.GetOrCreate(to, out bool created);
                int i = Slot(st, e.Kind, nowMs, false);
                if (i >= 0)
                {
                    long before = st.Kinds[i].Pending;
                    long left = PayPending(ref st.Kinds[i], e.Amount);
                    if (st.Kinds[i].Pending != before)
                        Interlocked.Increment(ref forgiven);
                    st.Kinds[i].Received = Num.SatAdd(st.Kinds[i].Received, left);
                }
            }
            return true;
        }

        private void NoteSent(ref KindState k, string peer, long amount, long nowMs)
        {
            bool duplicate = dupMs > 0 && k.LastSentMs != 0 && nowMs >= k.LastSentMs && nowMs - k.LastSentMs <= dupMs && k.LastAmount == amount && string.Equals(k.LastPeer, peer, StringComparison.Ordinal);
            k.LastPeer = peer;
            k.LastAmount = amount;
            k.LastSentMs = nowMs;
            if (duplicate)
            {
                k.SentDupe = Num.SatAdd(k.SentDupe, amount);
                return;
            }
            RotateSent(ref k, nowMs);
            k.SentB = Num.SatAdd(k.SentB, amount);
        }

        // two buckets of at most recentMs each: the newest (B) and the one before it (A); older sends are folded into SentOld
        private void RotateSent(ref KindState k, long nowMs)
        {
            if (k.SentA == 0 && k.SentB == 0)
            {
                k.BucketBStartMs = nowMs;
                return;
            }
            if (nowMs < k.BucketBStartMs)
            {
                k.BucketBStartMs = nowMs; // the clock went back: no free forgiveness for that
                return;
            }
            long age = nowMs - k.BucketBStartMs;
            if (age < recentMs)
                return;
            if (age >= 2 * recentMs)
            {
                k.SentOld = Num.SatAdd(k.SentOld, Num.SatAdd(k.SentA, k.SentB));
                k.SentA = 0;
                k.SentB = 0;
            }
            else
            {
                k.SentOld = Num.SatAdd(k.SentOld, k.SentA);
                k.SentA = k.SentB;
                k.SentB = 0;
            }
            k.BucketBStartMs = nowMs;
        }

        /// <summary>Reconciles a reported balance. Returns true with a finding when the balance rose by more than was explained and more than the kind's tolerance (see the class remarks for what is tolerated first).</summary>
        /// <param name="origin">The node that reported it (hub only; null for a single process). A report from another origin than the previous one holds a gap for the grace period.</param>
        public bool OnBalance(in ValueBalanceEvent e, long nowMs, out Finding finding, string origin = null)
        {
            finding = default(Finding);
            string subject = AntiCheatSubject.Normalize(e.Subject);
            if (subject == null || !ValidKind(e.Kind) || e.Value < 0)
            {
                Interlocked.Increment(ref ignored);
                return false;
            }
            long unexplained;
            long expected;
            long previous;
            ValueKindPolicy policy = cfg.KindPolicy(e.Kind);

            SubjectTable<State>.Shard shard = table.ShardFor(subject);
            lock (shard.Gate)
            {
                State st = shard.GetOrCreate(subject, out bool created);
                int idx = Slot(st, e.Kind, nowMs, true);
                ref KindState k = ref st.Kinds[idx];
                if (!k.HasBaseline)
                {
                    // the first balance seen only sets the baseline: there is no history to reconcile it against
                    k.HasBaseline = true;
                    k.Baseline = e.Value;
                    k.BaselineOrigin = origin;
                    k.Created = 0;
                    k.Received = 0;
                    k.SentOld = k.SentA = k.SentB = k.SentDupe = 0;
                    return false;
                }
                RotateSent(ref k, nowMs);
                if (k.SentA == 0 && k.SentB == 0)
                    k.BucketBStartMs = nowMs;
                previous = k.Baseline;
                long recent = Num.SatAdd(k.SentA, k.SentB);
                long baseCr = Num.SatAdd(Num.SatAdd(k.Baseline, k.Created), k.Received);
                // the explanations, from the strictest to the most generous: every event counted; the possible duplicates left out; the recent transfers left out (the balance may predate them); both left out
                long exStrict = Num.SatSub(baseCr, Num.SatAdd(Num.SatAdd(k.SentOld, recent), k.SentDupe));
                long exNoDupe = Num.SatSub(baseCr, Num.SatAdd(k.SentOld, recent));
                long exNoRecent = Num.SatSub(baseCr, Num.SatAdd(k.SentOld, k.SentDupe));
                long exLenient = Num.SatSub(baseCr, k.SentOld);
                long carry = 0; // recent transfers the balance did not include yet
                long uStrict = Num.SatSub(e.Value, exStrict);
                if (uStrict <= policy.Tolerance)
                {
                    expected = exStrict;
                    unexplained = uStrict;
                }
                else if (Num.SatSub(e.Value, exNoDupe) <= policy.Tolerance)
                {
                    expected = exNoDupe;
                    unexplained = Num.SatSub(e.Value, exNoDupe);
                    Interlocked.Increment(ref forgiven);
                }
                else if (recent > 0 && Num.SatSub(e.Value, exNoRecent) <= policy.Tolerance)
                {
                    expected = exNoRecent;
                    unexplained = Num.SatSub(e.Value, exNoRecent);
                    carry = recent;
                    Interlocked.Increment(ref forgiven);
                }
                else
                {
                    expected = exLenient; // the most generous explanation: what is left is a lower bound of what appeared from nowhere
                    unexplained = Num.SatSub(e.Value, exLenient);
                    if (recent > 0 && unexplained <= policy.Tolerance)
                        carry = recent;
                }
                bool crossOrigin = origin != null && k.BaselineOrigin != null && !string.Equals(origin, k.BaselineOrigin, StringComparison.Ordinal);
                k.Baseline = e.Value;
                k.BaselineOrigin = origin ?? k.BaselineOrigin;
                k.Created = 0;
                k.Received = 0;
                k.SentOld = 0;
                k.SentDupe = 0;
                if (carry > 0)
                {
                    // the balance predates these transfers: they explain the next one
                    k.SentOld = Num.SatAdd(k.SentOld, carry);
                    k.SentA = 0;
                    k.SentB = 0;
                }
                else
                {
                    k.SentA = 0;
                    k.SentB = 0;
                }

                // ---- the carried gaps: a decaying residual below the tolerance, and a held cross-origin gap
                if (k.Residual > 0)
                {
                    long dt = nowMs - k.ResidualAtMs;
                    k.Residual = dt > 0 ? k.Residual * Math.Exp(-residualDecayPerMs * dt) : k.Residual;
                    if (k.Residual < 0.5)
                        k.Residual = 0;
                }
                k.ResidualAtMs = nowMs;
                long judged = 0;
                if (unexplained > policy.Tolerance)
                {
                    if (crossOrigin && graceMs > 0)
                    {
                        // the explanation may still be on its way over the other node's link
                        if (k.Pending <= 0)
                            k.PendingAtMs = nowMs;
                        k.Pending = Num.SatAdd(k.Pending, unexplained);
                    }
                    else
                    {
                        judged = unexplained;
                    }
                }
                else if (unexplained > 0)
                {
                    k.Residual += unexplained;
                }
                if (k.Pending > 0 && nowMs >= k.PendingAtMs && nowMs - k.PendingAtMs >= graceMs)
                {
                    judged = Num.SatAdd(judged, k.Pending); // nobody explained it in time
                    k.Pending = 0;
                }
                if (judged > 0 || k.Residual > policy.Tolerance)
                {
                    judged = Num.SatAdd(judged, (long)Math.Min((double)long.MaxValue / 2, k.Residual));
                    k.Residual = 0;
                }
                unexplained = judged;
            }

            if (unexplained <= policy.Tolerance)
                return false;

            bool high = unexplained >= policy.HighConfidenceAmount;
            double weight = high
                ? cfg.LedgerMajorWeight
                : Math.Min(1000.0, cfg.LedgerFlagScore * ((double)unexplained / Math.Max(1L, policy.FlagAmount)));
            if (!(weight > 0))
                return false;
            finding.Component = high ? ScoreComponent.SourceMajor : ScoreComponent.SourceMinor;
            finding.Weight = weight;
            finding.Reason = high ? AntiCheatReasons.UnexplainedValueLarge : AntiCheatReasons.UnexplainedValue;
            finding.Subject = subject;
            finding.Key = e.Kind;
            finding.N1 = unexplained;
            finding.N2 = expected;
            finding.L1 = e.Value;
            finding.L2 = previous;
            return true;
        }

        /// <summary>What the ledger currently holds for one (subject, kind): for tests and operator screens.</summary>
        public bool TryGet(string subject, string kind, out long baseline, out long created, out long received, out long sent)
        {
            baseline = created = received = sent = 0;
            subject = AntiCheatSubject.Normalize(subject);
            if (subject == null || kind == null)
                return false;
            SubjectTable<State>.Shard shard = table.ShardFor(subject);
            lock (shard.Gate)
            {
                if (!shard.TryGet(subject, out State st) || st.Kinds == null)
                    return false;
                for (int i = 0; i < st.Count; i++)
                {
                    if (!string.Equals(st.Kinds[i].Kind, kind, StringComparison.Ordinal))
                        continue;
                    baseline = st.Kinds[i].Baseline;
                    created = st.Kinds[i].Created;
                    received = st.Kinds[i].Received;
                    sent = Num.SatAdd(Num.SatAdd(st.Kinds[i].SentOld, Num.SatAdd(st.Kinds[i].SentA, st.Kinds[i].SentB)), st.Kinds[i].SentDupe);
                    return true;
                }
            }
            return false;
        }
    }
}
