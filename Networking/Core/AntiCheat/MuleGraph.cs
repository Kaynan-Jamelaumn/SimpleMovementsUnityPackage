using System;
using System.Globalization;
using System.Text;
using System.Threading;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// A bounded graph of recent transfers between subjects (trades, mail, ground items picked up), looking for the shapes of multi-account farming and real-money trading. FLAG ONLY: every signal here has an honest
    /// explanation (a guild leader, a family, friends passing gear along), so a human decides. Every signal needs the accounts to LOOK RELATED (young, of unknown age, or on one address bucket): a count of givers alone
    /// is also what a guild bank, a charity or a popular crafter looks like.
    /// <list type="bullet">
    /// <item><b>Many-to-one funnel</b>: a subject that received value from at least <see cref="AntiCheatSettings.MuleFunnelSources"/> DIFFERENT related subjects within the window, who got (almost) nothing back, with a total value of at least
    /// <see cref="AntiCheatSettings.MuleFunnelMinUnits"/>, and whose recent givers are mostly related (<see cref="AntiCheatSettings.MuleFunnelRelatedShare"/>). It also sees a TREE: a collector fed by related collectors that are themselves fed by
    /// related accounts, so spreading the same value over two levels of seven does not stay under every per-node count. Subjects whose key starts with <see cref="AntiCheatSettings.MuleInstitutionPrefixes"/> are never funnel targets.</item>
    /// <item><b>New account that only gives</b>: an account younger than <see cref="AntiCheatSettings.MuleNewAccountSeconds"/> (from its login event) on the same address bucket as one of its receivers that made several transfers, gave a meaningful amount and
    /// received less than <see cref="AntiCheatSettings.MuleReciprocityFraction"/> of it back.</item>
    /// <item><b>Rapid chain</b>: A gives to B, who forwards (the same kind, nearly the same amount: within <see cref="AntiCheatSettings.MuleChainForwardFraction"/> of what arrived, both ways, at least
    /// <see cref="AntiCheatSettings.MuleChainMinUnits"/> units) to C within minutes, who forwards to D...: laundering depth of at least <see cref="AntiCheatSettings.MuleChainDepth"/> hops, among accounts of which at least half look related. Cycles (two friends trading back and forth) and hops the receiver
    /// answered with a real return are excluded.</item>
    /// </list>
    /// RECIPROCITY IS BY VALUE: a reverse flow is a trade only when it is worth at least <see cref="AntiCheatSettings.MuleReciprocityFraction"/> (25 percent) of what it answers, both in units of the kind's FlagAmount: one junk item or one coin sent
    /// back does not turn tribute into a trade. (Items and currency cannot be priced against each other here: that is why every signal also needs the accounts to look related.)
    /// Values are measured in "units" of the kind's <see cref="ValueKindPolicy.FlagAmount"/>, so currencies and items of different scales can be added up.
    /// <para><b>What it cannot see:</b> value that leaves through channels the glue does not report as transfers (market boards, shared storage, housing), mules that spread value thinly over more than two levels and hours, accounts that
    /// are not new (a bought, aged account) and sit on other addresses than their main, anything whose evidence is outside the window, and who controls the accounts (a shared address is also a household or a cafe: it only adds weight,
    /// never makes a finding alone). Login-time correlation (accounts that always log in together) is not implemented.</para>
    /// Thread-safe (one lock: transfers are rare). Bounded: <see cref="AntiCheatSettings.MaxMuleNodes"/> subjects with <see cref="AntiCheatSettings.MaxPeersPerSubject"/> peers per direction.
    /// </summary>
    public sealed class MuleGraph
    {
        private const int MaxChainPath = 10;

        private struct Peer
        {
            public string Key;
            public long LastMs;
            public double Units;
            public int Count;
        }

        private sealed class Node
        {
            public string Key;
            public long AgeAtLoginSeconds = -1;
            public long LoginAtMs;
            public long AddrHash;
            public Peer[] In;
            public int InCount;
            public Peer[] Out;
            public int OutCount;
            public long LastReceiveMs;
            public string LastRecvKind;
            public long LastRecvAmount;
            public int ChainDepth;
            public string[] ChainPath;
            public int ChainPathCount;
            public long FunnelEmitMs;
            public long GiveEmitMs;
            public long ChainEmitMs;
        }

        private readonly AntiCheatSettings cfg;
        private readonly SubjectTable<Node> table;
        private readonly SubjectTable<Node>.Shard only;
        private readonly long windowMs;
        private long ignored;

        public MuleGraph(AntiCheatSettings settings)
        {
            cfg = (settings ?? new AntiCheatSettings()).Normalized();
            table = new SubjectTable<Node>(cfg.MaxMuleNodes, 1, () => new Node()); // one shard = one lock: a transfer looks at two subjects at once
            only = table.ShardFor("x");
            windowMs = cfg.MuleWindowSeconds * 1000L;
        }

        public int TrackedSubjects => table.Count;

        /// <summary>Subjects the graph forgot to stay within its bound.</summary>
        public long Evictions => table.Evictions;

        internal Action EvictionHook
        {
            set => table.OnEvict = value;
        }

        public long Ignored => Interlocked.Read(ref ignored);

        /// <summary>Remembers what a login said about a subject: its account age and a keyed hash of its address bucket (0 = unknown).</summary>
        public void OnLogin(string subject, long addrHash, long accountAgeSeconds, long nowMs)
        {
            subject = AntiCheatSubject.Normalize(subject);
            if (subject == null)
            {
                Interlocked.Increment(ref ignored);
                return;
            }
            lock (only.Gate)
            {
                Node n = only.GetOrCreate(subject, out bool created);
                if (created)
                    n.Key = subject;
                n.AgeAtLoginSeconds = accountAgeSeconds < 0 ? -1 : accountAgeSeconds;
                n.LoginAtMs = nowMs;
                n.AddrHash = addrHash;
            }
        }

        private long CurrentAgeSeconds(Node n, long nowMs)
        {
            if (n.AgeAtLoginSeconds < 0)
                return -1;
            return n.AgeAtLoginSeconds + Math.Max(0L, nowMs - n.LoginAtMs) / 1000;
        }

        private bool IsNew(Node n, long nowMs)
        {
            long age = CurrentAgeSeconds(n, nowMs);
            return age >= 0 && age < cfg.MuleNewAccountSeconds;
        }

        private bool Live(in Peer p, long nowMs) => nowMs >= p.LastMs && nowMs - p.LastMs <= windowMs;

        private void AddPeer(ref Peer[] arr, ref int count, string key, long nowMs, double units)
        {
            if (arr == null)
                arr = new Peer[cfg.MaxPeersPerSubject];
            for (int i = 0; i < count; i++)
            {
                if (string.Equals(arr[i].Key, key, StringComparison.Ordinal))
                {
                    if (!Live(arr[i], nowMs))
                    {
                        arr[i].Units = 0;
                        arr[i].Count = 0;
                    }
                    arr[i].LastMs = nowMs;
                    arr[i].Units += units;
                    arr[i].Count++;
                    return;
                }
            }
            int slot;
            if (count < arr.Length)
            {
                slot = count++;
            }
            else
            {
                slot = 0; // replace an expired peer first, else the oldest
                for (int i = 0; i < count; i++)
                {
                    if (!Live(arr[i], nowMs))
                    {
                        slot = i;
                        break;
                    }
                    if (arr[i].LastMs < arr[slot].LastMs)
                        slot = i;
                }
            }
            arr[slot] = new Peer { Key = key, LastMs = nowMs, Units = units, Count = 1 };
        }

        private bool HasLive(Peer[] arr, int count, string key, long nowMs)
        {
            for (int i = 0; i < count; i++)
                if (string.Equals(arr[i].Key, key, StringComparison.Ordinal) && Live(arr[i], nowMs))
                    return true;
            return false;
        }

        // the live units a node exchanged with one peer in one direction (0 = none)
        private double LiveUnits(Peer[] arr, int count, string key, long nowMs)
        {
            for (int i = 0; i < count; i++)
                if (string.Equals(arr[i].Key, key, StringComparison.Ordinal) && Live(arr[i], nowMs))
                    return arr[i].Units;
            return 0.0;
        }

        // RECIPROCITY BY VALUE: did <paramref name="receiver"/> give <paramref name="giver"/> back at least the configured fraction of what the giver gave it (both in units of the kind's FlagAmount)?
        private bool Reciprocated(Node receiver, string giver, double givenUnits, long nowMs)
        {
            double back = LiveUnits(receiver.Out, receiver.OutCount, giver, nowMs);
            return back > 0 && back >= cfg.MuleReciprocityFraction * givenUnits;
        }

        // does a giver look related to the receiver: a young account (or one whose age is not known), or one on the receiver's address bucket
        private bool LooksRelated(Node giver, Node receiver, long nowMs)
        {
            if (giver == null)
                return true; // nothing is known about it
            if (giver.AgeAtLoginSeconds < 0 || IsNew(giver, nowMs))
                return true;
            return giver.AddrHash != 0 && giver.AddrHash == receiver.AddrHash;
        }

        private bool Exempt(string key)
        {
            string[] prefixes = cfg.MuleInstitutionPrefixes;
            for (int i = 0; i < prefixes.Length; i++)
                if (key.StartsWith(prefixes[i], StringComparison.Ordinal))
                    return true;
            return false;
        }

        private bool DueToEmit(ref long lastEmit, long nowMs)
        {
            long reemit = cfg.MuleReemitSeconds * 1000L;
            if (lastEmit != 0 && nowMs >= lastEmit && nowMs - lastEmit < reemit)
                return false;
            lastEmit = nowMs;
            return true;
        }

        /// <summary>
        /// Adds one transfer to the graph and writes the findings it completed (at most three: funnel, only-gives, chain) into <paramref name="results"/>. Returns how many.
        /// </summary>
        public int OnTransfer(in TransferEvent e, long nowMs, Finding[] results)
        {
            string from = AntiCheatSubject.Normalize(e.From);
            string to = AntiCheatSubject.Normalize(e.To);
            if (from == null || to == null || string.IsNullOrEmpty(e.Kind) || e.Kind.Length > 48 || e.Amount <= 0 || string.Equals(from, to, StringComparison.Ordinal))
            {
                Interlocked.Increment(ref ignored);
                return 0;
            }
            ValueKindPolicy policy = cfg.KindPolicy(e.Kind);
            double units = (double)e.Amount / Math.Max(1L, policy.FlagAmount);
            int found = 0;

            lock (only.Gate)
            {
                Node f = only.GetOrCreate(from, out bool fc);
                if (fc)
                    f.Key = from;
                Node t = only.GetOrCreate(to, out bool tc);
                if (tc)
                    t.Key = to;

                AddPeer(ref f.Out, ref f.OutCount, to, nowMs, units);
                AddPeer(ref t.In, ref t.InCount, from, nowMs, units);

                // ---- rapid chain: does this transfer forward what the sender just received?
                if (f.ChainPath == null)
                    f.ChainPath = new string[MaxChainPath];
                if (t.ChainPath == null)
                    t.ChainPath = new string[MaxChainPath];
                bool forward = units >= cfg.MuleChainMinUnits && f.LastReceiveMs != 0 && nowMs >= f.LastReceiveMs && nowMs - f.LastReceiveMs <= cfg.MuleChainHopSeconds * 1000L
                    && string.Equals(f.LastRecvKind, e.Kind, StringComparison.Ordinal) && e.Amount >= f.LastRecvAmount * cfg.MuleChainForwardFraction && e.Amount <= f.LastRecvAmount * (2.0 - cfg.MuleChainForwardFraction) && f.ChainDepth >= 1;
                bool cycle = false;
                if (forward)
                    for (int i = 0; i < f.ChainPathCount; i++)
                        if (string.Equals(f.ChainPath[i], to, StringComparison.Ordinal))
                        {
                            cycle = true;
                            break;
                        }
                if (forward && !cycle && f.ChainPathCount < MaxChainPath)
                {
                    int depth = f.ChainDepth + 1;
                    int n = f.ChainPathCount;
                    if (!ReferenceEquals(f.ChainPath, t.ChainPath))
                        Array.Copy(f.ChainPath, t.ChainPath, n);
                    t.ChainPath[n] = to;
                    t.ChainPathCount = n + 1;
                    t.ChainDepth = depth;
                }
                else
                {
                    t.ChainPath[0] = from;
                    t.ChainPath[1] = to;
                    t.ChainPathCount = 2;
                    t.ChainDepth = 1;
                }
                t.LastReceiveMs = nowMs;
                t.LastRecvKind = e.Kind;
                t.LastRecvAmount = e.Amount;

                if (t.ChainDepth >= cfg.MuleChainDepth && ChainLooksRelated(t, nowMs) && !ChainHopsWereReciprocated(t, nowMs) && DueToEmit(ref t.ChainEmitMs, nowMs))
                {
                    double w = cfg.MuleChainWeight;
                    bool sameAddr = false;
                    for (int i = 0; i + 1 < t.ChainPathCount && !sameAddr; i++)
                    {
                        if (only.TryGet(t.ChainPath[i], out Node a) && only.TryGet(t.ChainPath[i + 1], out Node b))
                            sameAddr = a.AddrHash != 0 && a.AddrHash == b.AddrHash;
                    }
                    if (sameAddr)
                        w += cfg.MuleSameAddressBonus;
                    var sb = new StringBuilder(96);
                    sb.Append("hops=").Append(Inv(t.ChainDepth)).Append(" path=");
                    for (int i = 0; i < t.ChainPathCount; i++)
                    {
                        if (i > 0)
                            sb.Append('>');
                        sb.Append(Short(t.ChainPath[i]));
                    }
                    if (sameAddr)
                        sb.Append(" same_address=1");
                    results[found++] = Make(t.Key, AntiCheatReasons.MuleChain, w, t.ChainDepth, 0, 0, sb.ToString());
                }

                // ---- many-to-one funnel at the receiver (and the tree below it)
                if (!Exempt(t.Key))
                {
                    int live = 0, related = 0, sources = 0, newGivers = 0;
                    double funnelUnits = 0;
                    for (int i = 0; i < t.InCount; i++)
                    {
                        if (!Live(t.In[i], nowMs))
                            continue;
                        live++;
                        only.TryGet(t.In[i].Key, out Node g);
                        if (!LooksRelated(g, t, nowMs))
                            continue;
                        related++;
                        if (g != null && IsNew(g, nowMs))
                            newGivers++;
                        if (Reciprocated(t, t.In[i].Key, t.In[i].Units, nowMs))
                            continue;
                        sources++;
                        funnelUnits += t.In[i].Units;
                    }
                    bool funnel = sources >= cfg.MuleFunnelSources && funnelUnits >= cfg.MuleFunnelMinUnits && related >= cfg.MuleFunnelRelatedShare * live;
                    int treeSources = 0;
                    if (!funnel && sources >= 2 && funnelUnits >= cfg.MuleFunnelMinUnits && related >= cfg.MuleFunnelRelatedShare * live)
                        treeSources = CountTreeSources(t, nowMs, out funnel, sources);
                    if (funnel && DueToEmit(ref t.FunnelEmitMs, nowMs))
                    {
                        var sb = new StringBuilder(160);
                        sb.Append("sources=").Append(Inv(sources + treeSources)).Append(" units=").Append(funnelUnits.ToString("0.##", CultureInfo.InvariantCulture)).Append(" new=").Append(Inv(newGivers));
                        if (treeSources > 0)
                            sb.Append(" tree=").Append(Inv(treeSources));
                        sb.Append(" from=");
                        int listed = 0;
                        for (int i = 0; i < t.InCount && listed < 5; i++)
                        {
                            if (!Live(t.In[i], nowMs) || Reciprocated(t, t.In[i].Key, t.In[i].Units, nowMs))
                                continue;
                            if (listed++ > 0)
                                sb.Append(',');
                            sb.Append(Short(t.In[i].Key));
                        }
                        results[found++] = Make(t.Key, AntiCheatReasons.MuleFunnel, cfg.MuleFunnelWeight, sources + treeSources, funnelUnits, newGivers, sb.ToString());
                    }
                }

                // ---- new account that only gives (to an account on its own address bucket)
                if (IsNew(f, nowMs) && f.AddrHash != 0)
                {
                    int gives = 0;
                    double given = 0, back = 0, givenToAddress = 0;
                    for (int i = 0; i < f.OutCount; i++)
                    {
                        if (!Live(f.Out[i], nowMs))
                            continue;
                        gives += f.Out[i].Count;
                        given += f.Out[i].Units;
                        if (only.TryGet(f.Out[i].Key, out Node r) && r.AddrHash == f.AddrHash)
                            givenToAddress += f.Out[i].Units;
                    }
                    for (int i = 0; i < f.InCount; i++)
                        if (Live(f.In[i], nowMs))
                            back += f.In[i].Units;
                    // an alt feeds ITS MAIN: nearly everything it gives goes to accounts on its own address bucket (a household whose new member now and then gives to somebody else is a family, not a farm)
                    bool sameAddress = givenToAddress >= 0.8 * given && givenToAddress > 0;
                    if (sameAddress && back < cfg.MuleReciprocityFraction * given && gives >= cfg.MuleOnlyGiveTransfers && given >= cfg.MuleOnlyGiveMinUnits && DueToEmit(ref f.GiveEmitMs, nowMs))
                    {
                        double w = cfg.MuleOnlyGiveWeight + cfg.MuleSameAddressBonus;
                        var sb = new StringBuilder(96);
                        sb.Append("gives=").Append(Inv(gives)).Append(" units=").Append(given.ToString("0.##", CultureInfo.InvariantCulture)).Append(" age_s=").Append(Inv(CurrentAgeSeconds(f, nowMs))).Append(" same_address=1");
                        results[found++] = Make(f.Key, AntiCheatReasons.MuleOnlyGives, w, gives, given, 1, sb.ToString());
                    }
                }
            }
            return found;
        }

        // gold changes hands in both directions all the time between active traders: a chain of trades is not laundering. A hop is a FORWARD only when the receiver gave (almost) nothing back, BY VALUE; the last hop is exempt
        // because its reciprocal (the other half of a trade) is reported a moment AFTER it, so the hops before it decide.
        private bool ChainHopsWereReciprocated(Node t, long nowMs)
        {
            for (int i = 0; i + 2 < t.ChainPathCount; i++)
            {
                if (only.TryGet(t.ChainPath[i + 1], out Node receiver) && Reciprocated(receiver, t.ChainPath[i], LiveUnits(receiver.In, receiver.InCount, t.ChainPath[i], nowMs), nowMs))
                    return true;
            }
            return false;
        }

        // a laundering chain is made of accounts that look related: at least half of them young (or of unknown age), or neighbours on one address bucket. Random coincidences between old, unrelated accounts are not a chain.
        private bool ChainLooksRelated(Node t, long nowMs)
        {
            int related = 0;
            for (int i = 0; i < t.ChainPathCount; i++)
            {
                if (!only.TryGet(t.ChainPath[i], out Node a) || a.AgeAtLoginSeconds < 0 || IsNew(a, nowMs))
                {
                    related++;
                    continue;
                }
                bool neighbour = false;
                for (int k = i - 1; k <= i + 1 && !neighbour; k += 2)
                    if (k >= 0 && k < t.ChainPathCount && only.TryGet(t.ChainPath[k], out Node b) && a.AddrHash != 0 && a.AddrHash == b.AddrHash)
                        neighbour = true;
                if (neighbour)
                    related++;
            }
            return related * 2 >= t.ChainPathCount;
        }

        // The sources one level further up: the related, unreciprocated givers of the receiver's own related givers. The tree is a finding when its sources together reach the funnel size.
        private int CountTreeSources(Node t, long nowMs, out bool funnel, int level1)
        {
            funnel = false;
            var seen = new string[64];
            int n = 0;
            for (int i = 0; i < t.InCount && n < seen.Length; i++)
            {
                if (!Live(t.In[i], nowMs))
                    continue;
                if (!only.TryGet(t.In[i].Key, out Node mid) || !LooksRelated(mid, t, nowMs) || Reciprocated(t, t.In[i].Key, t.In[i].Units, nowMs))
                    continue;
                for (int j = 0; j < mid.InCount && n < seen.Length; j++)
                {
                    if (!Live(mid.In[j], nowMs) || string.Equals(mid.In[j].Key, t.Key, StringComparison.Ordinal))
                        continue;
                    only.TryGet(mid.In[j].Key, out Node leaf);
                    if (!LooksRelated(leaf, mid, nowMs) || Reciprocated(mid, mid.In[j].Key, mid.In[j].Units, nowMs))
                        continue;
                    bool dup = false;
                    for (int k = 0; k < n && !dup; k++)
                        dup = string.Equals(seen[k], mid.In[j].Key, StringComparison.Ordinal);
                    if (!dup)
                        seen[n++] = mid.In[j].Key;
                }
            }
            funnel = n > 0 && level1 + n >= cfg.MuleFunnelSources;
            return funnel ? n : 0;
        }

        private static string Short(string key) => key.Length <= 16 ? key : key.Substring(0, 16);

        // every number that goes into text uses the invariant culture (a Turkish or Swedish process must write the same evidence as any other)
        private static string Inv(long v) => v.ToString(CultureInfo.InvariantCulture);

        private static Finding Make(string subject, string reason, double weight, double n1, double n2, double n3, string detail)
        {
            var f = new Finding
            {
                Component = ScoreComponent.MuleGraph,
                Weight = weight,
                Reason = reason,
                Subject = subject,
                Key = reason,
                N1 = n1,
                N2 = n2,
                N3 = n3,
                Detail = detail,
            };
            return f;
        }
    }
}
