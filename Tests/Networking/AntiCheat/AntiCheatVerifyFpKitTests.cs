#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using GameNet.AntiCheat;
using GameNet.Diagnostics;

namespace GameNet.Tests
{
    // Shared helpers of the AntiCheatVerify* files (an independent verifier's kit: it does NOT use the engineers' HonestTrafficSimulator, on purpose: a second, different model of honest play).
    // Everything here is a MODELLING ASSUMPTION about honest players, labelled as such where it matters. No number in these files is a measurement of real players.

    /// <summary>An enforcement that records who was flagged, kicked or banned (thread-safe, bounded).</summary>
    internal sealed class FpEnforcement : IOriginAwareEnforcement
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, string> flagged = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> kicked = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> banned = new Dictionary<string, string>(StringComparer.Ordinal);
        private int flags, kicks, bans;
        public readonly List<string> KickOrigins = new List<string>();
        public readonly List<long> KickConns = new List<long>();

        public int Flags => Volatile.Read(ref flags);
        public int Kicks => Volatile.Read(ref kicks);
        public int Bans => Volatile.Read(ref bans);
        public int Total => Flags + Kicks + Bans;

        public void Kick(long connKey, string reason)
        {
            lock (gate)
            {
                KickConns.Add(connKey);
                kicks++;
            }
        }

        public void Kick(string origin, long connKey, string reason)
        {
            lock (gate)
            {
                KickOrigins.Add(origin);
                KickConns.Add(connKey);
                kicks++;
            }
        }

        public void TempBan(string subject, long durationMs, string banId, string reason)
        {
            lock (gate)
            {
                bans++;
                if (banned.Count < 100_000)
                    banned[subject ?? ""] = reason;
            }
        }

        public void Flag(string subject, string reason)
        {
            lock (gate)
            {
                flags++;
                if (flagged.Count < 100_000)
                    flagged[subject ?? ""] = reason;
            }
        }

        /// <summary>subject -> reason code of the (last) flag.</summary>
        public Dictionary<string, string> FlaggedSubjects()
        {
            lock (gate)
                return new Dictionary<string, string>(flagged, StringComparer.Ordinal);
        }

        public Dictionary<string, string> BannedSubjects()
        {
            lock (gate)
                return new Dictionary<string, string>(banned, StringComparer.Ordinal);
        }

        public string Breakdown()
        {
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            lock (gate)
            {
                foreach (KeyValuePair<string, string> kv in flagged)
                {
                    counts.TryGetValue(kv.Value ?? "?", out int n);
                    counts[kv.Value ?? "?"] = n + 1;
                }
            }
            var sb = new StringBuilder();
            sb.Append("flags=").Append(Flags).Append(" kicks=").Append(Kicks).Append(" bans=").Append(Bans).Append(" subjects-by-reason{");
            bool first = true;
            foreach (KeyValuePair<string, int> kv in counts)
            {
                if (!first)
                    sb.Append(", ");
                first = false;
                sb.Append(kv.Key).Append('=').Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
            return sb.Append('}').ToString();
        }
    }

    internal sealed class FpPlainEnforcement : IEnforcement
    {
        public int Kicks, Bans, Flags;
        public void Kick(long connKey, string reason) => Interlocked.Increment(ref Kicks);
        public void TempBan(string subject, long durationMs, string banId, string reason) => Interlocked.Increment(ref Bans);
        public void Flag(string subject, string reason) => Interlocked.Increment(ref Flags);
    }

    internal sealed class FpSink : IEvidenceSink
    {
        private readonly object gate = new object();
        public readonly List<EvidenceRecord> Records = new List<EvidenceRecord>();

        public void Write(EvidenceRecord record)
        {
            lock (gate)
                if (Records.Count < 200_000)
                    Records.Add(record);
        }

        public int Count
        {
            get
            {
                lock (gate)
                    return Records.Count;
            }
        }
    }

    internal sealed class FpMetrics : IMetrics
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, double> values = new Dictionary<string, double>(StringComparer.Ordinal);

        private sealed class Inst : ICounter, IGauge, IHistogram
        {
            private readonly FpMetrics owner;
            private readonly string name;

            public Inst(FpMetrics owner, string name)
            {
                this.owner = owner;
                this.name = name;
            }

            public void Inc(double by = 1.0) => owner.Add(name, by);
            public void Set(double value)
            {
                lock (owner.gate)
                    owner.values[name] = value;
            }

            public void Add(double delta) => owner.Add(name, delta);
            public void Observe(double value) => owner.Add(name, 1);
        }

        private void Add(string name, double by)
        {
            lock (gate)
            {
                values.TryGetValue(name, out double v);
                values[name] = v + by;
            }
        }

        public ICounter Counter(string name, string help = "") => new Inst(this, name);
        public IGauge Gauge(string name, string help = "") => new Inst(this, name);
        public IHistogram Histogram(string name, string help = "", double[] bounds = null) => new Inst(this, name);

        public double Sum(string prefix, params string[] fragments)
        {
            double total = 0;
            lock (gate)
            {
                foreach (KeyValuePair<string, double> kv in values)
                {
                    if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                        continue;
                    bool all = true;
                    foreach (string f in fragments)
                        if (kv.Key.IndexOf(f, StringComparison.Ordinal) < 0)
                            all = false;
                    if (all)
                        total += kv.Value;
                }
            }
            return total;
        }

        public double Value(string name)
        {
            lock (gate)
                return values.TryGetValue(name, out double v) ? v : 0.0;
        }
    }

    internal sealed class FpLog : ILogSink
    {
        private readonly object gate = new object();
        public readonly List<string> Lines = new List<string>();

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            var sb = new StringBuilder();
            sb.Append(level).Append(' ').Append(category).Append(' ').Append(message);
            for (int i = 0; i < fields.Count; i++)
                sb.Append(' ').Append(fields[i].Key).Append('=').Append(fields[i].Value);
            lock (gate)
                if (Lines.Count < 100_000)
                    Lines.Add(sb.ToString());
        }

        public bool Contains(string fragment)
        {
            lock (gate)
                foreach (string l in Lines)
                    if (l.IndexOf(fragment, StringComparison.Ordinal) >= 0)
                        return true;
            return false;
        }

        public int Count
        {
            get
            {
                lock (gate)
                    return Lines.Count;
            }
        }
    }


    /// <summary>Routes every event to the reporter of the node that hosts the subject (players "acctN" live on node N / playersPerNode, guild bank "guildG" on the node of its first member).</summary>
    internal sealed class FpNodeRouter : IAntiCheatReporter
    {
        private readonly IAntiCheatReporter[] reporters;
        private readonly string[] names;
        private readonly int perNode;

        public FpNodeRouter(AntiCheatAggregator hub, int players, int perNode)
        {
            this.perNode = perNode;
            int count = Math.Max(1, (players + perNode - 1) / perNode);
            reporters = new IAntiCheatReporter[count];
            names = new string[count];
            for (int i = 0; i < count; i++)
            {
                names[i] = "node" + i.ToString(CultureInfo.InvariantCulture);
                reporters[i] = hub.ForNode(names[i]);
            }
        }

        public int NodeCount => reporters.Length;

        public int NodeOf(string subject)
        {
            if (string.IsNullOrEmpty(subject))
                return 0;
            int start = subject.StartsWith("acct", StringComparison.Ordinal) ? 4 : subject.StartsWith("guild", StringComparison.Ordinal) ? 5 : -1;
            if (start < 0)
                return 0;
            long v = 0;
            for (int i = start; i < subject.Length; i++)
            {
                char c = subject[i];
                if (c < '0' || c > '9')
                    return 0;
                v = v * 10 + (c - '0');
            }
            long player = start == 5 ? v * 40 : v;
            int node = (int)(player / perNode);
            return node >= reporters.Length ? reporters.Length - 1 : node;
        }

        /// <summary>The ownership hook: a node hosts exactly the subjects the router sends to it.</summary>
        public bool Hosts(string node, string subject) => string.Equals(node, names[NodeOf(subject)], StringComparison.Ordinal);

        public AntiCheatDecision Report(in InvalidRequestEvent e) => reporters[NodeOf(e.Subject)].Report(e);
        public AntiCheatDecision Report(in InputSampleEvent e) => reporters[NodeOf(e.Subject)].Report(e);
        public AntiCheatDecision Report(in ViewClaimEvent e) => reporters[NodeOf(e.Subject)].Report(e);
        public AntiCheatDecision Report(in AimSampleEvent e) => reporters[NodeOf(e.Subject)].Report(e);
        public AntiCheatDecision Report(in ValueCreatedEvent e) => reporters[NodeOf(e.Subject)].Report(e);
        public AntiCheatDecision Report(in ValueBalanceEvent e) => reporters[NodeOf(e.Subject)].Report(e);
        public AntiCheatDecision Report(in TransferEvent e) => reporters[NodeOf(e.From)].Report(e);
        public AntiCheatDecision Report(in LoginEvent e) => reporters[NodeOf(e.Subject)].Report(e);
    }


    /// <summary>The cheapest possible reporter: what a call through the interface costs when nothing at all is done.</summary>
    internal sealed class FpStubReporter : IAntiCheatReporter
    {
        public AntiCheatDecision Report(in InvalidRequestEvent e) => AntiCheatDecision.None;
        public AntiCheatDecision Report(in InputSampleEvent e) => AntiCheatDecision.None;
        public AntiCheatDecision Report(in ViewClaimEvent e) => AntiCheatDecision.None;
        public AntiCheatDecision Report(in AimSampleEvent e) => AntiCheatDecision.None;
        public AntiCheatDecision Report(in ValueCreatedEvent e) => AntiCheatDecision.None;
        public AntiCheatDecision Report(in ValueBalanceEvent e) => AntiCheatDecision.None;
        public AntiCheatDecision Report(in TransferEvent e) => AntiCheatDecision.None;
        public AntiCheatDecision Report(in LoginEvent e) => AntiCheatDecision.None;
    }

    internal static class FpKit
    {
        public static AntiCheatSettings Defaults(AntiCheatMode mode)
        {
            return new AntiCheatSettings { Mode = mode };
        }

        public static AntiCheatEngine Engine(AntiCheatClock clock, AntiCheatSettings s, IEnforcement enf = null, IEvidenceSink sink = null, IMetrics metrics = null, ILogSink log = null)
        {
            return new AntiCheatEngine(s, enf, sink, metrics, log, clock.Source, () => 1_700_000_000_000L + clock.NowMs);
        }

        public static InvalidRequestEvent Impossible(string subject, long conn, string rpc = "inventory.move") =>
            new InvalidRequestEvent(subject, rpc, InvalidRequestTier.Impossible, 1, 1, conn);

        /// <summary>Scale for the heavy simulations (AV_SCALE, default 1 = the full size named in each test). Only for fast iteration while writing tests.</summary>
        public static double Scale
        {
            get
            {
                string s = Environment.GetEnvironmentVariable("AV_SCALE");
                if (!string.IsNullOrEmpty(s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 && v <= 1)
                    return v;
                return 1.0;
            }
        }

        /// <summary>Bytes the current thread allocated (exact on the runtimes that can say; -1 elsewhere).</summary>
        public static long AllocatedBytes()
        {
#if NET5_0_OR_GREATER
            return GC.GetAllocatedBytesForCurrentThread(); // lint-ok: guarded by NET5_0_OR_GREATER, the Unity profile never compiles it
#else
            return -1;
#endif
        }

        public static double LogNormal(SimRandom r, double median, double sigma) => median * Math.Exp(sigma * r.Normal(0, 1));

        public static double Pareto(SimRandom r, double xm, double alpha) => xm / Math.Pow(Math.Max(1e-12, 1.0 - r.NextDouble()), 1.0 / alpha);

        public static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;
    }

    // ================================================================================================================================ the honest world

    /// <summary>What the SERVER does with a client's queued inputs after a stall (the assumption the cadence monitor depends on most; Fish-Net's real behaviour is unverified here).</summary>
    public enum FpPolicy
    {
        /// <summary>1 per tick; 2 per tick while more than 2 are queued; the queue is cut at 128 (the oldest dropped).</summary>
        Catch2Cap128,
        /// <summary>1 per tick; up to 4 per tick while more than 2 are queued; the queue is cut at 30.</summary>
        Catch4Cap30,
        /// <summary>1 per tick; when more than 6 are queued ALL of them are consumed in one tick (a replay).</summary>
        ReplayAll,
        /// <summary>Exactly 1 per tick, the queue is cut at 8 (a jitter buffer that discards a stall).</summary>
        OnePerTickCap8,
        /// <summary>Exactly 1 per tick and the queue is never cut (the stall becomes permanent latency).</summary>
        OnePerTickUnbounded,
    }

    internal sealed class FpWorldOptions
    {
        public int Players = 20000;
        public int PlayersPerNode = 250;
        public double Seconds = 1800;
        public FpPolicy Policy = FpPolicy.Catch4Cap30;
        public double MaxStallSeconds = 3.0;
        public double StallRateScale = 1.0;
        /// <summary>One input sample per server tick (the finest cadence) instead of one summed sample per second.</summary>
        public bool PerTick;
        public bool ServerHitches = true;
        public bool Input = true, Claims = true, Aim = true, Economy = true;
        public bool GuildBanks, WelcomeGifts, Commissions;
        /// <summary>Patch day: this share of the population announces another content version for the first PatchSeconds and spams requests the server does not know.</summary>
        public double PatchSkewShare = 0.0;
        public double PatchSeconds = 600;
        public double PatchRequestsPerSecond = 2.0;
        /// <summary>Interpolation delay that is part of the claimed view age, in ms (2 ticks at 30 Hz = 66).</summary>
        public double InterpolationMs = 66;
        /// <summary>The player's claim is quantised to server ticks: uniform in [0, this].</summary>
        public double TickQuantizationMs = 33.3;
        /// <summary>Spread of the share of the round trip that is the DOWN path (0 = a perfectly symmetric path).</summary>
        public double DownShareSd = 0.10;
        public double CombatShare = 0.12;
        public ulong Seed = 7;
        public int ServerProtocol = 1;
        public long ServerContent = 1;
    }

    internal sealed class FpWorldResult
    {
        public long Samples, Claims, Aims, Transfers, Creations, Balances, Logins, Invalid, Stalls, StallsOver1s, Hitches;
        public double VirtualSeconds;
        public override string ToString() =>
            "samples=" + Samples + " claims=" + Claims + " aims=" + Aims + " transfers=" + Transfers + " creations=" + Creations + " balances=" + Balances + " invalid=" + Invalid +
            " stalls=" + Stalls + " (over 1 s: " + StallsOver1s + ") hitches=" + Hitches;
    }

    /// <summary>
    /// A population of honest players, written from scratch for the verification: heavy-tailed latency (Pareto stalls with the queued burst that follows), packet loss, server hitches shared by a node, jitter, patch-day
    /// version skew, merchants, guild banks, welcome gifts, commissions, lag-compensation claims built from a smoothed RTT and an asymmetric path. Deterministic for a seed. The caller owns the clock and the engine.
    /// </summary>
    internal sealed class FpWorld
    {
        private sealed class Pl
        {
            public string Subject;
            public long Conn;
            public int Net;
            public int Node;
            public int Proto;
            public long Content;
            public int Order;
            // input
            public int Q, Held, StallLeft, Carried;
            public double NextStallS;
            // claims
            public double RttBase, LogX, RttNow, RttMeas, DownShare, SpikeUntilS, SpikeFactor, NextSpikeS;
            public bool InCombat;
            public double NextCombatS, CombatEndS;
            public double Skill, AimMedian;
            // economy
            public long Gold;
            public double NextLootS, NextQuestS, NextSellS, NextBuyS, NextTradeS, NextBalanceS, NextGiftS, NextDonateS, NextPatchReqS;
            public bool New;
            public bool Merchant;
            public int Guild;
            public int[] Partners;
        }

        private sealed class Node
        {
            public long Tick;
            public int Carry;
        }

        private struct Sched
        {
            public double At;
            public int From, To;
            public long Amount;
            public string Kind;
        }

        // class parameters: share, RTT median ms, RTT sigma, stalls per minute, loss-recovery mini stalls per minute, jitter probability per micro step, input loss per second
        private static readonly double[] ClassShare = { 0.55, 0.28, 0.14, 0.03 };
        private static readonly double[] ClassRtt = { 25, 45, 110, 220 };
        private static readonly double[] ClassSigma = { 0.30, 0.50, 0.60, 0.70 };
        private static readonly double[] ClassStalls = { 0.02, 0.15, 0.5, 1.5 };
        private static readonly double[] ClassMini = { 0.1, 0.8, 2.0, 5.0 };
        private static readonly double[] ClassJitter = { 0.005, 0.02, 0.05, 0.08 };
        private static readonly double[] ClassLoss = { 0.0005, 0.005, 0.02, 0.06 };

        private readonly FpWorldOptions o;
        private readonly SimRandom rng;
        private readonly Pl[] pl;
        private readonly Node[] nodes;
        private readonly int[] order;
        private readonly List<Sched> sched = new List<Sched>();
        private int schedNext;
        private string[] guildBanks = new string[0];
        private long[] guildGold = new long[0];
        private double[] guildNextBalance = new double[0];
        private readonly string[] itemKinds;
        private const double MsPerTick = 1000.0 / 30.0;

        public FpWorldResult Result = new FpWorldResult();

        public string SubjectOf(int i) => pl[i].Subject;

        public int Players => pl.Length;

        /// <summary>The network class (0 wired, 1 Wi-Fi, 2 mobile, 3 terrible) of a player subject ("acctN"), or -1.</summary>
        public int ClassOf(string subject)
        {
            if (subject != null && subject.StartsWith("acct", StringComparison.Ordinal) && int.TryParse(subject.Substring(4), NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < pl.Length)
                return pl[i].Net;
            return -1;
        }

        public bool IsMerchant(string subject)
        {
            if (subject != null && subject.StartsWith("acct", StringComparison.Ordinal) && int.TryParse(subject.Substring(4), NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < pl.Length)
                return pl[i].Merchant;
            return false;
        }

        public bool IsNew(string subject)
        {
            if (subject != null && subject.StartsWith("acct", StringComparison.Ordinal) && int.TryParse(subject.Substring(4), NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i >= 0 && i < pl.Length)
                return pl[i].New;
            return false;
        }

        public FpWorld(FpWorldOptions options)
        {
            o = options;
            rng = new SimRandom(o.Seed * 0x9E3779B97F4A7C15UL + 12345);
            int n = o.Players;
            pl = new Pl[n];
            int nodeCount = Math.Max(1, (n + o.PlayersPerNode - 1) / o.PlayersPerNode);
            nodes = new Node[nodeCount];
            for (int i = 0; i < nodes.Length; i++)
                nodes[i] = new Node { Tick = 1000 + 100_000L * i };
            itemKinds = new string[40];
            for (int i = 0; i < itemKinds.Length; i++)
                itemKinds[i] = "item" + i.ToString(CultureInfo.InvariantCulture);

            for (int i = 0; i < n; i++)
            {
                var p = new Pl();
                p.Subject = "acct" + i.ToString(CultureInfo.InvariantCulture);
                p.Conn = 1000 + i;
                double u = rng.NextDouble();
                int c = 0;
                double acc = 0;
                for (; c < ClassShare.Length - 1; c++)
                {
                    acc += ClassShare[c];
                    if (u < acc)
                        break;
                }
                p.Net = c;
                p.Node = i / o.PlayersPerNode;
                p.Proto = o.ServerProtocol;
                p.Content = o.ServerContent;
                if (o.PatchSkewShare > 0 && rng.Chance(o.PatchSkewShare))
                    p.Content = o.ServerContent - 1;
                p.RttBase = FpKit.LogNormal(rng, ClassRtt[c], 0.25);
                p.LogX = 0;
                p.DownShare = FpKit.Clamp(rng.Normal(0.5, o.DownShareSd), 0.2, 0.8);
                p.RttNow = p.RttBase;
                p.RttMeas = p.RttBase;
                p.NextStallS = rng.Exponential(60.0 / (ClassStalls[c] * o.StallRateScale + ClassMini[c] * o.StallRateScale));
                p.NextSpikeS = rng.Exponential(60.0 / 0.3);
                p.NextCombatS = rng.Exponential(60.0 * (1.0 - o.CombatShare) / Math.Max(0.01, o.CombatShare));
                p.Skill = FpKit.Clamp(FpKit.LogNormal(rng, 1.0, 0.18), 0.6, 1.35);
                p.AimMedian = rng.Chance(0.01) ? 900 : 260;
                p.Gold = 500 + rng.NextInt(4500);
                p.New = rng.Chance(0.10);
                p.Merchant = rng.Chance(0.02);
                p.Guild = i / 40;
                p.NextLootS = rng.Exponential(12);
                p.NextQuestS = rng.Exponential(150);
                p.NextSellS = rng.Exponential(60);
                p.NextBuyS = rng.Exponential(45);
                p.NextTradeS = p.Merchant ? rng.Exponential(30) : rng.Exponential(600);
                p.NextBalanceS = rng.NextDouble() * 30;
                p.NextGiftS = rng.Exponential(900);
                p.NextDonateS = rng.Exponential(3600.0 / 0.2);
                p.NextPatchReqS = rng.NextDouble();
                p.Partners = new int[3];
                for (int k = 0; k < 3; k++)
                    p.Partners[k] = rng.NextInt(n);
                pl[i] = p;
            }

            // stagger: each player reports at its own millisecond of the second, in increasing order, so the engine's clock never goes backwards
            order = new int[n];
            for (int i = 0; i < n; i++)
                order[i] = i;
            for (int i = n - 1; i > 0; i--)
            {
                int j = rng.NextInt(i + 1);
                int t = order[i];
                order[i] = order[j];
                order[j] = t;
            }
            for (int k = 0; k < n; k++)
                pl[order[k]].Order = k;

            if (o.GuildBanks)
            {
                int banks = Math.Max(1, n / 40);
                guildBanks = new string[banks];
                guildGold = new long[banks];
                guildNextBalance = new double[banks];
                for (int g = 0; g < banks; g++)
                {
                    guildBanks[g] = "guild" + g.ToString(CultureInfo.InvariantCulture);
                    guildGold[g] = 50_000;
                    guildNextBalance[g] = rng.NextDouble() * 60;
                }
            }

            if (o.WelcomeGifts || o.Commissions)
                BuildSchedule();
        }

        private void BuildSchedule()
        {
            int n = pl.Length;
            if (o.WelcomeGifts)
            {
                // 5 percent of the NEW players are welcomed by eight guildmates, each of whom gives 600-1200 gold, within two hours
                for (int i = 0; i < n; i++)
                {
                    if (!pl[i].New || !rng.Chance(0.05))
                        continue;
                    double t0 = 60 + rng.NextDouble() * 600;
                    for (int g = 0; g < 8; g++)
                    {
                        int giver = (i / 40) * 40 + rng.NextInt(40);
                        if (giver >= n || giver == i)
                            giver = (i + 1 + g) % n;
                        sched.Add(new Sched { At = t0 + rng.NextDouble() * 7200, From = giver, To = i, Amount = 600 + rng.NextInt(600), Kind = "gold" });
                    }
                }
            }
            if (o.Commissions)
            {
                // merchants who are crafters take ten customers' deposits within an hour and deliver the items one to two hours later
                for (int i = 0; i < n; i++)
                {
                    if (!pl[i].Merchant || !rng.Chance(0.5))
                        continue;
                    double t0 = 60 + rng.NextDouble() * 1800;
                    for (int c = 0; c < 10; c++)
                    {
                        int customer = rng.NextInt(n);
                        if (customer == i)
                            customer = (i + 1) % n;
                        double dep = t0 + rng.NextDouble() * 3600;
                        sched.Add(new Sched { At = dep, From = customer, To = i, Amount = 400 + rng.NextInt(2000), Kind = "gold" });
                        sched.Add(new Sched { At = dep + 3600 + rng.NextDouble() * 3600, From = i, To = customer, Amount = 1, Kind = itemKinds[rng.NextInt(itemKinds.Length)] });
                    }
                }
            }
            sched.Sort((a, b) => a.At.CompareTo(b.At));
        }

        private static int GoldKindIsGold(string kind) => string.Equals(kind, "gold", StringComparison.Ordinal) ? 1 : 0;

        private bool Transfer(IAntiCheatReporter rep, int from, int to, string kind, long amount)
        {
            if (GoldKindIsGold(kind) == 1)
            {
                amount = Math.Min(amount, pl[from].Gold); // nobody gives away gold they do not have
                if (amount < 1)
                    return false;
            }
            rep.Report(new TransferEvent(pl[from].Subject, pl[to].Subject, kind, amount));
            if (GoldKindIsGold(kind) == 1)
            {
                pl[from].Gold -= amount;
                pl[to].Gold += amount;
            }
            Result.Transfers++;
            return true;
        }

        /// <summary>Runs <paramref name="o"/>.Seconds of virtual time. The clock is set to the virtual time; the engine must have been built with it.</summary>
        public void Run(IAntiCheatReporter rep, AntiCheatClock clock, long startMs = 10_000_000)
        {
            int n = pl.Length;
            long total = (long)o.Seconds;
            // logins at t = 0
            for (int k = 0; k < n; k++)
            {
                Pl p = pl[order[k]];
                clock.NowMs = startMs + k * 100L / Math.Max(1, n);
                long age = p.New ? rng.NextInt(80_000) : 86_400L * (2 + rng.NextInt(900));
                rep.Report(new LoginEvent(p.Subject, "ip" + (order[k] / 3).ToString(CultureInfo.InvariantCulture), age, p.Conn));
                rep.Report(new ValueBalanceEvent(p.Subject, "gold", p.Gold));
                Result.Logins++;
                p.NextBalanceS = 30 + rng.NextDouble() * 30;
            }

            if (o.PerTick)
            {
                RunPerTick(rep, clock, startMs);
                Result.VirtualSeconds = o.Seconds;
                return;
            }

            for (long sec = 1; sec <= total; sec++)
            {
                double t = sec;
                long baseMs = startMs + sec * 1000;

                // node level: server hitches (the node runs fewer ticks this second and catches up in the next)
                int[] nodeTicks = null;
                {
                    nodeTicks = nodeTicksBuf ?? (nodeTicksBuf = new int[nodes.Length]);
                    for (int ni = 0; ni < nodes.Length; ni++)
                    {
                        Node nd = nodes[ni];
                        int ticks = 30;
                        if (nd.Carry > 0)
                        {
                            ticks = 30 + nd.Carry;
                            nd.Carry = 0;
                        }
                        else if (o.ServerHitches && rng.Chance(0.25 / 60.0))
                        {
                            int h = (int)Math.Min(30.0, Math.Round(FpKit.Pareto(rng, 0.15, 1.5) * 30.0));
                            if (h >= 1)
                            {
                                ticks = 30 - h;
                                nd.Carry = h;
                                Result.Hitches++;
                            }
                        }
                        nodeTicksBuf[ni] = ticks;
                        nd.Tick += ticks;
                    }
                }

                // scheduled transfers (welcome gifts, commissions) whose time has come
                while (schedNext < sched.Count && sched[schedNext].At <= t)
                {
                    Sched s = sched[schedNext++];
                    clock.NowMs = baseMs;
                    Transfer(rep, s.From, s.To, s.Kind, s.Amount);
                }

                for (int k = 0; k < n; k++)
                {
                    Pl p = pl[order[k]];
                    long nowMs = baseMs + (long)k * 1000L / n;
                    clock.NowMs = nowMs;
                    if (o.Economy)
                        StepEconomy(p, order[k], t, rep);
                    if (o.PatchSkewShare > 0 && t <= o.PatchSeconds && p.Content != o.ServerContent)
                        StepPatchSkew(p, t, rep);
                    UpdateRtt(p, t);
                    if (o.Claims || o.Aim)
                        StepCombat(p, t, rep);
                    if (o.Input)
                        StepInput(p, nodeTicks[p.Node], nodes[p.Node].Tick, t, rep);
                }
                if (o.GuildBanks)
                    StepGuildBanks(t, baseMs, rep, clock);
            }
            Result.VirtualSeconds = o.Seconds;
        }

        private int[] nodeTicksBuf;

        // ---------------------------------------------------------------------------------------------------------------- patch day

        private void StepPatchSkew(Pl p, double t, IAntiCheatReporter rep)
        {
            // an old client sends ids and enums the new server does not know, in the IMPOSSIBLE tier, several per second
            while (p.NextPatchReqS <= t)
            {
                rep.Report(new InvalidRequestEvent(p.Subject, "inventory.move", InvalidRequestTier.Impossible, p.Proto, p.Content, p.Conn));
                Result.Invalid++;
                p.NextPatchReqS += rng.Exponential(1.0 / o.PatchRequestsPerSecond);
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- latency and claims

        private void UpdateRtt(Pl p, double t)
        {
            if (!(o.Claims))
                return;
            // log-RTT follows an AR(1) process (correlation 0.9 per second) around the player's base; spikes multiply it for a few seconds
            double sigma = ClassSigma[p.Net];
            p.LogX = 0.9 * p.LogX + sigma * Math.Sqrt(1 - 0.81) * rng.Normal(0, 1);
            if (t >= p.NextSpikeS)
            {
                p.SpikeUntilS = t + 2 + rng.NextDouble() * 6;
                p.SpikeFactor = 1.0 + FpKit.Pareto(rng, 0.5, 1.6);
                p.NextSpikeS = t + rng.Exponential(60.0 / (0.1 + 0.2 * p.Net));
            }
            double rtt = p.RttBase * Math.Exp(p.LogX);
            if (t < p.SpikeUntilS)
                rtt *= p.SpikeFactor;
            p.RttNow = Math.Min(rtt, 1900);
            p.RttMeas = 0.8 * p.RttMeas + 0.2 * p.RttNow; // the server pings once a second and smooths
        }

        private void StepCombat(Pl p, double t, IAntiCheatReporter rep)
        {
            if (!p.InCombat)
            {
                if (t >= p.NextCombatS)
                {
                    p.InCombat = true;
                    p.CombatEndS = t + rng.Exponential(60);
                }
                return;
            }
            if (t >= p.CombatEndS)
            {
                p.InCombat = false;
                p.NextCombatS = t + rng.Exponential(60.0 * (1.0 - o.CombatShare) / Math.Max(0.01, o.CombatShare));
                return;
            }
            // about one manually aimed shot per second (Poisson with mean 1)
            int shots = 0;
            double u = rng.NextDouble();
            if (u < 0.368)
                shots = 0;
            else if (u < 0.736)
                shots = 1;
            else if (u < 0.920)
                shots = 2;
            else
                shots = 3;
            for (int s = 0; s < shots; s++)
            {
                if (o.Claims)
                {
                    double oneWay = p.RttNow * p.DownShare * Math.Exp(0.12 * rng.Normal(0, 1));
                    double claim = oneWay + o.InterpolationMs + rng.NextDouble() * o.TickQuantizationMs;
                    rep.Report(new ViewClaimEvent(p.Subject, claim, p.RttMeas, p.Conn));
                    Result.Claims++;
                }
                if (o.Aim)
                {
                    double d;
                    double v = rng.NextDouble();
                    int bucket;
                    if (v < 0.4) { d = 2 + rng.NextDouble() * 8; bucket = 0; }
                    else if (v < 0.7) { d = 10 + rng.NextDouble() * 15; bucket = 1; }
                    else if (v < 0.9) { d = 25 + rng.NextDouble() * 25; bucket = 2; }
                    else { d = 50 + rng.NextDouble() * 40; bucket = 3; }
                    double[] baseHit = { 0.65, 0.50, 0.35, 0.20 };
                    bool hit = rng.NextDouble() < Math.Min(0.98, baseHit[bucket] * p.Skill);
                    double speed = FpKit.LogNormal(rng, p.AimMedian, 0.6);
                    double react = rng.Chance(0.03) ? 20 + rng.NextDouble() * 75 : Math.Max(120, rng.Normal(260, 50));
                    rep.Report(new AimSampleEvent(p.Subject, speed, d, hit, react, p.Conn));
                    Result.Aims++;
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- input queue

        private int ConsumeOneTick(Pl p)
        {
            if (p.Q <= 0)
                return 0;
            int c;
            switch (o.Policy)
            {
                case FpPolicy.Catch2Cap128:
                    if (p.Q > 128)
                        p.Q = 128;
                    c = p.Q > 2 ? 2 : 1;
                    break;
                case FpPolicy.Catch4Cap30:
                    if (p.Q > 30)
                        p.Q = 30;
                    c = p.Q > 2 ? Math.Min(4, p.Q) : 1;
                    break;
                case FpPolicy.ReplayAll:
                    c = p.Q > 6 ? p.Q : 1;
                    break;
                case FpPolicy.OnePerTickCap8:
                    if (p.Q > 8)
                        p.Q = 8;
                    c = 1;
                    break;
                default:
                    c = 1;
                    break;
            }
            p.Q -= c;
            return c;
        }

        // one client tick of arrivals and (serverTicks) server ticks; returns the inputs consumed
        private int MicroStep(Pl p, int serverTicks, double lossProb, double jitterProb)
        {
            if (p.StallLeft > 0)
            {
                p.Held++;
                p.StallLeft--;
                if (p.StallLeft == 0)
                {
                    p.Q += p.Held + p.Carried;
                    p.Held = 0;
                    p.Carried = 0;
                }
            }
            else if (lossProb > 0 && rng.NextDouble() < lossProb)
            {
                // an unreliable input that never arrives
            }
            else if (jitterProb > 0 && rng.NextDouble() < jitterProb)
            {
                p.Carried++; // arrives one tick late
            }
            else
            {
                p.Q += 1 + p.Carried;
                p.Carried = 0;
            }
            int consumed = 0;
            for (int s = 0; s < serverTicks; s++)
                consumed += ConsumeOneTick(p);
            return consumed;
        }

        private void MaybeStartStall(Pl p, double t)
        {
            if (t < p.NextStallS || p.StallLeft > 0)
                return;
            double big = ClassStalls[p.Net] * o.StallRateScale;
            double mini = ClassMini[p.Net] * o.StallRateScale;
            double seconds;
            if (rng.NextDouble() < big / Math.Max(1e-9, big + mini))
            {
                seconds = Math.Min(o.MaxStallSeconds, FpKit.Pareto(rng, 0.2, 1.4));
                Result.Stalls++;
                if (seconds > 1.0)
                    Result.StallsOver1s++;
            }
            else
            {
                seconds = 0.1 + rng.NextDouble() * 0.5; // loss recovery on a reliable channel
            }
            p.StallLeft = Math.Max(1, (int)Math.Round(seconds * 30));
            p.NextStallS = t + rng.Exponential(60.0 / Math.Max(1e-9, big + mini));
        }

        private void StepInput(Pl p, int serverTicks, long nodeTick, double t, IAntiCheatReporter rep)
        {
            MaybeStartStall(p, t);
            double loss = ClassLoss[p.Net];
            double jit = ClassJitter[p.Net];
            int consumed;
            if (p.StallLeft == 0 && p.Q <= 2 && p.Held == 0 && p.Carried == 0 && serverTicks == 30)
            {
                // steady state: the queue wanders between 0 and 2, so the inputs consumed in a second are the 30 that arrived plus what the queue gave up
                int q0 = p.Q;
                int q1 = q0;
                double u = rng.NextDouble();
                if (u < jit * 15)
                    q1 = Math.Min(2, q0 + 1);
                else if (u < jit * 30)
                    q1 = Math.Max(0, q0 - 1);
                int lost = rng.NextDouble() < loss * 30 ? 1 : 0;
                consumed = 30 - lost + q0 - q1;
                if (consumed < 0)
                    consumed = 0;
                p.Q = q1;
            }
            else
            {
                consumed = 0;
                int done = 0;
                for (int k = 0; k < 30; k++)
                {
                    int upto = (int)((long)(k + 1) * serverTicks / 30);
                    int n = upto - done;
                    done = upto;
                    consumed += MicroStep(p, n, loss, jit);
                }
            }
            rep.Report(new InputSampleEvent(p.Subject, nodeTick, consumed, p.Q, p.Conn));
            Result.Samples++;
        }

        private void RunPerTick(IAntiCheatReporter rep, AntiCheatClock clock, long startMs)
        {
            int n = pl.Length;
            long ticks = (long)(o.Seconds * 30);
            for (long tk = 1; tk <= ticks; tk++)
            {
                double t = tk / 30.0;
                long baseMs = startMs + (long)(tk * MsPerTick);
                for (int ni = 0; ni < nodes.Length; ni++)
                    nodes[ni].Tick++;
                for (int k = 0; k < n; k++)
                {
                    Pl p = pl[order[k]];
                    clock.NowMs = baseMs + (long)(k * MsPerTick / n);
                    if (tk % 30 == 0)
                    {
                        if (o.Economy)
                            StepEconomy(p, order[k], tk / 30, rep);
                        UpdateRtt(p, tk / 30);
                        if (o.Claims || o.Aim)
                            StepCombat(p, tk / 30, rep);
                    }
                    MaybeStartStall(p, t);
                    int c = MicroStep(p, 1, ClassLoss[p.Net], ClassJitter[p.Net]);
                    rep.Report(new InputSampleEvent(p.Subject, nodes[p.Node].Tick, c, p.Q, p.Conn));
                    Result.Samples++;
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- economy

        private void StepEconomy(Pl p, int index, double t, IAntiCheatReporter rep)
        {
            while (p.NextLootS <= t)
            {
                long amt = (long)FpKit.LogNormal(rng, 30, 0.9);
                if (amt < 1)
                    amt = 1;
                rep.Report(new ValueCreatedEvent("loot.mob", "gold", amt, p.Subject));
                p.Gold += amt;
                Result.Creations++;
                p.NextLootS += rng.Exponential(12);
            }
            while (p.NextQuestS <= t)
            {
                long amt = 200 + rng.NextInt(1800);
                rep.Report(new ValueCreatedEvent("quest.reward", "gold", amt, p.Subject));
                p.Gold += amt;
                Result.Creations++;
                p.NextQuestS += rng.Exponential(150);
            }
            while (p.NextSellS <= t)
            {
                long amt = 50 + rng.NextInt(450);
                rep.Report(new ValueCreatedEvent("vendor.sale", "gold", amt, p.Subject));
                p.Gold += amt;
                Result.Creations++;
                p.NextSellS += rng.Exponential(60);
            }
            while (p.NextBuyS <= t)
            {
                long amt = Math.Min(p.Gold, 20 + rng.NextInt(400)); // spending: nobody reports it
                p.Gold -= amt;
                p.NextBuyS += rng.Exponential(45);
            }
            while (p.NextTradeS <= t)
            {
                // a trade is a reciprocal exchange: gold one way, an item the other; merchants trade with many different people
                int partner = p.Merchant ? rng.NextInt(pl.Length) : p.Partners[rng.NextInt(3)];
                if (partner == index)
                    partner = (index + 1) % pl.Length;
                long amt = 100 + rng.NextInt(p.Merchant ? 6000 : 1500);
                bool merchantSells = p.Merchant && rng.Chance(0.7);
                string item = itemKinds[rng.NextInt(itemKinds.Length)];
                if (merchantSells)
                {
                    if (Transfer(rep, partner, index, "gold", amt))
                        Transfer(rep, index, partner, item, 1);
                }
                else
                {
                    if (Transfer(rep, index, partner, "gold", amt))
                        Transfer(rep, partner, index, item, 1);
                }
                p.NextTradeS += p.Merchant ? rng.Exponential(30) : rng.Exponential(600);
            }
            while (p.NextGiftS <= t)
            {
                int partner = p.Partners[rng.NextInt(3)];
                if (partner != index)
                    Transfer(rep, index, partner, "gold", 100 + rng.NextInt(900));
                p.NextGiftS += rng.Exponential(900);
            }
            if (o.GuildBanks && guildBanks.Length > 0)
            {
                while (p.NextDonateS <= t)
                {
                    int g = Math.Min(guildBanks.Length - 1, p.Guild);
                    long amt = 500 + rng.NextInt(2500);
                    if (p.Gold > amt)
                    {
                        rep.Report(new TransferEvent(p.Subject, guildBanks[g], "gold", amt));
                        p.Gold -= amt;
                        guildGold[g] += amt;
                        Result.Transfers++;
                    }
                    p.NextDonateS += rng.Exponential(3600.0 / 0.2);
                }
            }
            if (p.NextBalanceS <= t)
            {
                if (rng.Chance(0.05))
                    p.Gold += rng.NextInt(30); // a rounding gain nobody reports: below the tolerance
                rep.Report(new ValueBalanceEvent(p.Subject, "gold", p.Gold));
                Result.Balances++;
                p.NextBalanceS = t + 30;
            }
        }

        private void StepGuildBanks(double t, long baseMs, IAntiCheatReporter rep, AntiCheatClock clock)
        {
            for (int g = 0; g < guildBanks.Length; g++)
            {
                if (guildNextBalance[g] > t)
                    continue;
                clock.NowMs = baseMs + 999;
                rep.Report(new ValueBalanceEvent(guildBanks[g], "gold", guildGold[g]));
                Result.Balances++;
                guildNextBalance[g] = t + 60;
            }
        }
    }
}
#endif
