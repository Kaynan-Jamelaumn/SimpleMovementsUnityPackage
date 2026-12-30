#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
// TEST TOOLING (moved out of Networking/Core/AntiCheat: it is about 800 lines of public types that would otherwise be compiled into every player build). The deterministic traffic simulator and the cheat
// scenarios live here so that only the editor and the test assemblies carry them. The file name ends in Tests.cs so that the test globs of the harness pick it up.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// A small deterministic random generator (SplitMix64) so a simulation gives the same traffic on every runtime and every run for the same seed. (System.Random is not the same algorithm everywhere, and a
    /// false-positive test that cannot be replayed is worthless.)
    /// </summary>
    public sealed class SimRandom
    {
        private ulong state;

        public SimRandom(ulong seed)
        {
            state = seed;
        }

        public ulong NextU64()
        {
            ulong z = unchecked(state += 0x9E3779B97F4A7C15UL);
            z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
            z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
            return z ^ (z >> 31);
        }

        /// <summary>A number in [0, 1).</summary>
        public double NextDouble() => (NextU64() >> 11) * (1.0 / 9007199254740992.0);

        /// <summary>A number in [0, maxExclusive).</summary>
        public int NextInt(int maxExclusive) => maxExclusive <= 1 ? 0 : (int)(NextU64() % (ulong)maxExclusive);

        public double Range(double lo, double hi) => lo + (hi - lo) * NextDouble();

        public bool Chance(double p) => NextDouble() < p;

        /// <summary>A normally distributed number (Box-Muller).</summary>
        public double Normal(double mean, double sd)
        {
            double u1 = Math.Max(1e-12, NextDouble());
            double u2 = NextDouble();
            return mean + sd * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }

        /// <summary>An exponentially distributed number with the given mean (the gap between two Poisson events).</summary>
        public double Exponential(double mean) => -mean * Math.Log(Math.Max(1e-12, 1.0 - NextDouble()));
    }

    /// <summary>
    /// What "honest play" looks like to the detectors. EVERY NUMBER HERE IS A MODELLING ASSUMPTION about how honest clients behave (a PLACEHOLDER like the thresholds, not a measurement): the simulation proves that the
    /// detectors do not misfire on THIS model of honest players, which is only as good as the model. Replace the numbers with what Shadow mode records on a real server, and the test becomes evidence.
    /// </summary>
    public sealed class HonestProfile
    {
        /// <summary>Server tick rate the simulated server runs at.</summary>
        public int TickRate = 30;
        /// <summary>
        /// The protocol and content version the SERVER runs (the values of <see cref="AntiCheatSettings.ServerProtocolVersion"/> and <see cref="AntiCheatSettings.ServerContentVersion"/>): an up-to-date honest client announces exactly
        /// these, an old one (see <see cref="PatchSkewShare"/>) announces a content version one lower. Set them when the engine under test does not use the default 1 and 1.
        /// </summary>
        public int ServerProtocolVersion = 1;
        public long ServerContentVersion = 1;
        /// <summary>
        /// One <see cref="InputSampleEvent"/> per this many ticks, with the consumed inputs summed (1 = one per tick, the finest cadence). A node that forwards to a hub sends one per second (set it to the tick rate): the cadence
        /// monitor works in tick differences, so that is just as good, and it keeps a node inside the hub's events-per-second budget. Players are staggered, so the samples do not all arrive in the same tick.
        /// </summary>
        public int InputSampleEveryTicks = 1;
        /// <summary>
        /// Share of the OLD-version players (see <see cref="PatchSkewShare"/>) that also announce another PROTOCOL version, not only another content version. 0 by default (a protocol mismatch normally fails the hello
        /// before any request, but the detector must ignore it too).
        /// </summary>
        public double OldProtocolShare = 0.0;
        /// <summary>Per minute and player: the client stalls (a lag spike: nothing arrives, then the queued inputs arrive at once).</summary>
        public double LagSpikesPerMinute = 0.8;
        /// <summary>Longest client stall, milliseconds (shortest is 150).</summary>
        public int MaxStallMs = 3000;
        /// <summary>Most queued inputs the server keeps for a client after a stall (assumed bound; older ones are dropped).</summary>
        public int QueueCap = 30;
        /// <summary>Inputs the server consumes per tick while it drains a queue (assumed catch-up behaviour).</summary>
        public int CatchUpPerTick = 4;
        /// <summary>Per minute (whole server): the server itself hitches (no ticks for a while, then it runs the missed ticks in a burst).</summary>
        public double ServerHitchesPerMinute = 0.5;
        public int MaxServerHitchMs = 1500;

        public double RttMinMs = 20;
        public double RttMaxMs = 220;
        /// <summary>Share of players on a bad connection (high RTT with big jitter and frequent spikes).</summary>
        public double BadConnectionShare = 0.1;
        /// <summary>
        /// Interpolation delay (2 ticks at 30 Hz = 66 ms) that is PART of the claim the glue reports. 0 models a glue that reports the view age net of the interpolation the server adds by itself, which is what the design's
        /// formula (RTT/2 + 100 ms) assumes. With 66 an honest player's claim is about RTT/2 + 66 + 17 = 83 ms over RTT/2, which leaves the 100 ms margin only a few milliseconds of headroom and the monitor flags honest players
        /// on bad connections (see the tests): the margin or the definition must then be calibrated from Shadow data.
        /// </summary>
        public double InterpolationMs = 0;
        public double ClaimJitterMs = 8;
        /// <summary>Per minute and player: a spike in latency lasting a few seconds in which the measured RTT lags behind the real one.</summary>
        public double RttSpikesPerMinute = 0.3;

        /// <summary>Share of time a player spends in combat (manually aimed attacks).</summary>
        public double CombatShare = 0.4;
        public double ShotsPerSecondInCombat = 1.5;
        /// <summary>Hit probability by distance bucket (below 10 m, 10-25, 25-50, beyond) of an average player; a skilled player gets <see cref="SkilledBonus"/> more.</summary>
        public double[] HitRate = { 0.65, 0.50, 0.35, 0.20 };
        public double SkilledShare = 0.1;
        public double SkilledBonus = 0.15;
        /// <summary>Angular speed (degrees per second) of the aim at a shot: log-normal-like with this median, hard-capped at <see cref="MaxAimSpeed"/> (a very fast legal flick).</summary>
        public double MedianAimSpeed = 300;
        public double MaxAimSpeed = 3000;
        public double ReactionMeanMs = 260;
        public double ReactionSdMs = 50;
        public double ReactionMinMs = 130;

        /// <summary>Per minute and player: a request that is possible under lag or a race (a stale sequence number, a slot that just moved).</summary>
        public double PossibleInvalidPerMinute = 1.2;
        /// <summary>Share of players still on the OLD content version after a patch, and how long that window lasts; they send requests the new server does not know, in the IMPOSSIBLE tier, several per second.</summary>
        public double PatchSkewShare = 0.25;
        public long PatchWindowMs = 120_000;
        public double PatchSkewRequestsPerSecond = 2.0;

        public long StartingGoldMin = 500;
        public long StartingGoldMax = 5000;
        /// <summary>Seconds between loot drops, quest rewards, sales, purchases, trades and gifts (all exponential gaps).</summary>
        public double LootEverySeconds = 12;
        public double QuestEverySeconds = 150;
        public double SellEverySeconds = 60;
        public double BuyEverySeconds = 45;
        public double TradeEverySeconds = 600;
        public double GiftEverySeconds = 900;
        /// <summary>Seconds between balance reports (an autosave).</summary>
        public double BalanceEverySeconds = 30;
        /// <summary>Regular trade partners per player (a trade is a reciprocal exchange with one of them).</summary>
        public int PartnersPerPlayer = 3;
        /// <summary>Share of accounts younger than a day.</summary>
        public double NewAccountShare = 0.1;
        /// <summary>Players per shared address (households, cafes).</summary>
        public int PlayersPerAddress = 3;
        /// <summary>Guild leaders receive occasional donations from members: leaders per 100 players and donors per leader (kept below the funnel threshold: an honest guild is not a funnel).</summary>
        public double LeadersPer100 = 3;
        public int DonorsPerLeader = 4;
    }

    /// <summary>What a simulation run did.</summary>
    public sealed class SimulationTotals
    {
        public long Events;
        public long InputSamples;
        public long ViewClaims;
        public long AimSamples;
        public long InvalidPossible;
        public long InvalidSkewed;
        public long ValueCreated;
        public long ValueBalances;
        public long Transfers;
        public long Logins;
        public long Stalls;
        public long ServerHitches;
        public long VirtualMs;
    }

    /// <summary>
    /// A reporter that forwards every event to another reporter and counts the decisions it returns: by action, by detector, and which subjects were ever flagged, kicked or banned. The simulation tests use it to
    /// assert "zero decisions about honest players" without peeking into the engine.
    /// </summary>
    public sealed class DecisionTally : IAntiCheatReporter
    {
        private readonly IAntiCheatReporter inner;
        private readonly object gate = new object();
        private readonly Dictionary<string, AntiCheatAction> worst = new Dictionary<string, AntiCheatAction>(StringComparer.Ordinal);
        private readonly long[] bySuggested = new long[4];
        private readonly long[] byApplied = new long[4];
        private readonly long[,] byDetector = new long[AntiCheatNames.DetectorCount, 4];
        private int maxTracked = 100_000;

        public DecisionTally(IAntiCheatReporter inner)
        {
            this.inner = inner;
        }

        private AntiCheatDecision Note(string subject, AntiCheatDecision d)
        {
            if (d.IsNone)
                return d;
            if (d.Subject.Length > 0)
                subject = d.Subject; // the decision knows who it is about (a transfer can flag the receiver)
            lock (gate)
            {
                bySuggested[(int)d.Suggested]++;
                byApplied[(int)d.Action]++;
                byDetector[(int)d.Detector, (int)d.Suggested]++;
                if (subject != null && d.Suggested > AntiCheatAction.None)
                {
                    if (!worst.TryGetValue(subject, out AntiCheatAction w))
                        w = AntiCheatAction.None;
                    if (d.Suggested > w && (worst.Count < maxTracked || worst.ContainsKey(subject)))
                        worst[subject] = d.Suggested;
                }
            }
            return d;
        }

        /// <summary>Decisions of each kind the policy suggested (what Shadow reports as would-be actions).</summary>
        public long Suggested(AntiCheatAction a)
        {
            lock (gate)
                return bySuggested[(int)a];
        }

        /// <summary>Decisions that were really carried out (Enforce mode).</summary>
        public long Applied(AntiCheatAction a)
        {
            lock (gate)
                return byApplied[(int)a];
        }

        public long SuggestedBy(DetectorId d, AntiCheatAction a)
        {
            lock (gate)
                return byDetector[(int)d, (int)a];
        }

        public long TotalSuggested => Suggested(AntiCheatAction.Flag) + Suggested(AntiCheatAction.Kick) + Suggested(AntiCheatAction.TempBan);

        /// <summary>The subjects that were ever the target of a decision of at least <paramref name="atLeast"/>.</summary>
        public List<string> Subjects(AntiCheatAction atLeast)
        {
            var r = new List<string>();
            lock (gate)
                foreach (KeyValuePair<string, AntiCheatAction> kv in worst)
                    if (kv.Value >= atLeast)
                        r.Add(kv.Key);
            return r;
        }

        public AntiCheatAction WorstFor(string subject)
        {
            lock (gate)
                return worst.TryGetValue(subject, out AntiCheatAction w) ? w : AntiCheatAction.None;
        }

        public AntiCheatDecision Report(in InvalidRequestEvent e) => Note(e.Subject, inner.Report(e));
        public AntiCheatDecision Report(in InputSampleEvent e) => Note(e.Subject, inner.Report(e));
        public AntiCheatDecision Report(in ViewClaimEvent e) => Note(e.Subject, inner.Report(e));
        public AntiCheatDecision Report(in AimSampleEvent e) => Note(e.Subject, inner.Report(e));
        public AntiCheatDecision Report(in ValueCreatedEvent e) => Note(e.Subject, inner.Report(e));
        public AntiCheatDecision Report(in ValueBalanceEvent e) => Note(e.Subject, inner.Report(e));
        public AntiCheatDecision Report(in TransferEvent e) => Note(e.From, inner.Report(e));
        public AntiCheatDecision Report(in LoginEvent e) => Note(e.Subject, inner.Report(e));
    }

    /// <summary>
    /// Generates realistic HONEST event streams for thousands of subjects, to measure the false-positive rate of the detectors: lag spikes (a client stalls, then its queued inputs arrive at once), server hitches
    /// (the server skips ticks and runs them in a burst), bad connections and latency spikes, fast but legal aim, possible-under-lag invalid requests, version skew right after a patch (old clients send requests the new
    /// server does not know), income from tagged sources, spending nobody reports, reciprocal trades with a few regular partners, gifts, guild donations, new accounts, shared addresses. Knockback, dashes and other
    /// server-driven movement need no events: the detectors never see positions.
    /// <para>The caller owns the clock: <see cref="Run"/> advances an <see cref="AntiCheatClock"/> (the one the engine was built with) in server ticks and reports every event to the target in causal order
    /// (events of a change before the balance that includes it). Deterministic for a given seed and profile. It is also available to the hub's calibration tools: point it at an engine with candidate settings and read
    /// the would-be actions.</para>
    /// <para>A clean run shows only that the detectors survive THIS model of honest players (see <see cref="HonestProfile"/>); it is a regression test and a calibration aid, not proof against real traffic.</para>
    /// </summary>
    public sealed class HonestTrafficSimulator
    {
        private sealed class Sub
        {
            public string Account;
            public long ConnKey;
            public string Address;
            public long AgeSeconds;
            public double RttBase;
            public double RttJitter;
            public bool Bad;
            public bool Skilled;
            public bool OldVersion;
            public bool OldProtocol;
            public int Phase;       // staggers the summarised input samples
            public int AccConsumed; // inputs consumed since the last summarised sample
            public bool Leader;
            public int Stall;       // ticks of client stall left
            public int StallTotal;
            public int Backlog;     // queued inputs the server drains after a stall
            public long SpikeUntilTick;
            public double SpikeFactor = 1.0;
            public double MeasuredRtt;
            public bool InCombat;
            public long CombatSwitchTick;
            public long NextShotTick;
            public long NextStallTick;
            public long NextPossibleTick;
            public long NextSkewTick;
            public long NextSpikeTick;
            public long NextLootTick;
            public long NextQuestTick;
            public long NextSellTick;
            public long NextBuyTick;
            public long NextTradeTick;
            public long NextGiftTick;
            public long NextBalanceTick;
            public long Gold;
            public long Sword;
            public int[] Partners;
            public int GiftCount;
            public int[] Donors;
            public long NextDonateTick;
        }

        private readonly HonestProfile p;
        private readonly SimRandom rng;
        private readonly Sub[] subs;

        public HonestTrafficSimulator(int subjects, ulong seed, HonestProfile profile = null)
        {
            p = profile ?? new HonestProfile();
            rng = new SimRandom(seed);
            subs = new Sub[Math.Max(1, subjects)];
            for (int i = 0; i < subs.Length; i++)
            {
                var s = new Sub
                {
                    Account = "acc-" + i.ToString("d6", CultureInfo.InvariantCulture),
                    ConnKey = 1000 + i,
                    Address = "ip4:10." + ((i / Max2(1, p.PlayersPerAddress)) / 250 % 250).ToString(CultureInfo.InvariantCulture) + "." + ((i / Max2(1, p.PlayersPerAddress)) % 250).ToString(CultureInfo.InvariantCulture) + ".0",
                    AgeSeconds = rng.Chance(p.NewAccountShare) ? rng.NextInt(86_000) : 86_400L * (2 + rng.NextInt(900)),
                    Bad = rng.Chance(p.BadConnectionShare),
                    Skilled = rng.Chance(p.SkilledShare),
                    OldVersion = rng.Chance(p.PatchSkewShare),
                    Leader = rng.Chance(p.LeadersPer100 / 100.0),
                    Gold = p.StartingGoldMin + rng.NextInt((int)Math.Max(1, p.StartingGoldMax - p.StartingGoldMin)),
                    Sword = 1 + rng.NextInt(3),
                };
                s.Phase = i % Math.Max(1, p.InputSampleEveryTicks);
                if (p.OldProtocolShare > 0 && s.OldVersion)
                    s.OldProtocol = rng.Chance(p.OldProtocolShare);
                s.RttBase = s.Bad ? rng.Range(120, p.RttMaxMs) : rng.Range(p.RttMinMs, Math.Min(p.RttMaxMs, 120));
                s.RttJitter = s.Bad ? 25 : 5;
                s.MeasuredRtt = s.RttBase;
                s.Partners = new int[Math.Max(1, p.PartnersPerPlayer)];
                for (int k = 0; k < s.Partners.Length; k++)
                    s.Partners[k] = PickOther(i);
                subs[i] = s;
            }
            for (int i = 0; i < subs.Length; i++)
            {
                if (!subs[i].Leader)
                    continue;
                subs[i].Donors = new int[Math.Max(1, p.DonorsPerLeader)];
                for (int k = 0; k < subs[i].Donors.Length; k++)
                    subs[i].Donors[k] = PickOther(i);
            }
        }

        private static int Max2(int a, int b) => a > b ? a : b;

        private int PickOther(int self)
        {
            if (subs.Length < 2)
                return self;
            int j = rng.NextInt(subs.Length);
            return j == self ? (j + 1) % subs.Length : j;
        }

        public int SubjectCount => subs.Length;

        /// <summary>The account key of simulated player <paramref name="i"/>.</summary>
        public string SubjectName(int i) => subs[i].Account;

        private long Gap(double meanSeconds) => 1 + (long)(rng.Exponential(meanSeconds * p.TickRate));

        /// <summary>
        /// Runs <paramref name="durationMs"/> of honest traffic against <paramref name="target"/>, advancing <paramref name="clock"/> as the server ticks. The clock is where the engine reads its time: build the
        /// engine with <c>clock.Source</c>.
        /// </summary>
        public SimulationTotals Run(IAntiCheatReporter target, AntiCheatClock clock, long durationMs)
        {
            var t = new SimulationTotals();
            long startMs = clock.NowMs;
            int rate = Math.Max(1, p.TickRate);
            long totalTicks = durationMs * rate / 1000;
            double tickMs = 1000.0 / rate;

            // schedule every timer relative to tick 0
            for (int i = 0; i < subs.Length; i++)
            {
                Sub s = subs[i];
                s.NextShotTick = Gap(1.0 / p.ShotsPerSecondInCombat);
                s.NextStallTick = Gap(60.0 / Math.Max(1e-6, p.LagSpikesPerMinute));
                s.NextPossibleTick = Gap(60.0 / Math.Max(1e-6, p.PossibleInvalidPerMinute));
                s.NextSkewTick = Gap(1.0 / Math.Max(1e-6, p.PatchSkewRequestsPerSecond));
                s.NextSpikeTick = Gap(60.0 / Math.Max(1e-6, p.RttSpikesPerMinute));
                s.NextLootTick = Gap(p.LootEverySeconds);
                s.NextQuestTick = Gap(p.QuestEverySeconds);
                s.NextSellTick = Gap(p.SellEverySeconds);
                s.NextBuyTick = Gap(p.BuyEverySeconds);
                s.NextTradeTick = Gap(p.TradeEverySeconds);
                s.NextGiftTick = Gap(p.GiftEverySeconds);
                s.NextDonateTick = Gap(p.GiftEverySeconds * 2);
                s.NextBalanceTick = 1 + rng.NextInt((int)(p.BalanceEverySeconds * rate));
                s.InCombat = rng.Chance(p.CombatShare);
                s.CombatSwitchTick = Gap(30);
            }

            // every player logs in; the first balance only sets the ledger's baseline
            for (int i = 0; i < subs.Length; i++)
            {
                Sub s = subs[i];
                target.Report(new LoginEvent(s.Account, s.Address, s.AgeSeconds, s.ConnKey));
                t.Logins++;
                target.Report(new ValueBalanceEvent(s.Account, "gold", s.Gold));
                target.Report(new ValueBalanceEvent(s.Account, "item.sword", s.Sword));
                t.ValueBalances += 2;
            }

            long hitchEndTick = -1;
            long tick = 0;
            long nextHitchTick = Gap(60.0 / Math.Max(1e-6, p.ServerHitchesPerMinute));
            double timeMs = startMs;
            long serverTick = 1;
            while (tick < totalTicks)
            {
                if (tick >= nextHitchTick && p.ServerHitchesPerMinute > 0)
                {
                    // the whole server stops for a while, then runs the missed ticks in a burst: no samples during it, wall time passes, tick numbers stay consecutive
                    int hitchMs = 100 + rng.NextInt(Math.Max(1, p.MaxServerHitchMs - 100));
                    timeMs += hitchMs;
                    clock.NowMs = (long)timeMs;
                    int missed = (int)(hitchMs / tickMs);
                    hitchEndTick = tick + missed;
                    nextHitchTick = tick + missed + Gap(60.0 / Math.Max(1e-6, p.ServerHitchesPerMinute));
                    t.ServerHitches++;
                }
                bool rapid = tick < hitchEndTick;
                timeMs += rapid ? 1.0 : tickMs; // the catch-up ticks run back to back
                clock.NowMs = (long)timeMs;
                tick++;
                serverTick++;

                for (int i = 0; i < subs.Length; i++)
                    Step(subs[i], target, tick, serverTick, rate, t);
            }
            t.VirtualMs = clock.NowMs - startMs;
            t.Events = t.InputSamples + t.ViewClaims + t.AimSamples + t.InvalidPossible + t.InvalidSkewed + t.ValueCreated + t.ValueBalances + t.Transfers + t.Logins;
            return t;
        }

        private double CurrentRtt(Sub s, long tick)
        {
            double f = tick < s.SpikeUntilTick ? s.SpikeFactor : 1.0;
            return Math.Max(5.0, s.RttBase * f + rng.Normal(0, s.RttJitter));
        }

        private void Step(Sub s, IAntiCheatReporter target, long tick, long serverTick, int rate, SimulationTotals t)
        {
            // ---------------------------------------------------------------- movement: one input per tick, unless the client stalls
            int consumed;
            int queue;
            if (s.Stall > 0)
            {
                consumed = 0;
                queue = 0;
                if (--s.Stall == 0)
                    s.Backlog = Math.Min(s.StallTotal, p.QueueCap);
            }
            else if (s.Backlog > 0)
            {
                int extra = Math.Min(s.Backlog, Math.Max(0, p.CatchUpPerTick - 1));
                s.Backlog -= extra;
                consumed = 1 + extra;
                queue = s.Backlog;
            }
            else
            {
                consumed = 1;
                queue = rng.Chance(0.08) ? 1 : 0;
            }
            if (tick >= s.NextStallTick)
            {
                int stallMs = 150 + rng.NextInt(Math.Max(1, p.MaxStallMs - 150));
                s.StallTotal = (int)(stallMs * (long)rate / 1000);
                s.Stall = s.StallTotal;
                s.NextStallTick = tick + s.StallTotal + Gap(60.0 / Math.Max(1e-6, p.LagSpikesPerMinute));
                t.Stalls++;
            }
            if (p.InputSampleEveryTicks <= 1)
            {
                target.Report(new InputSampleEvent(s.Account, serverTick, consumed, queue, s.ConnKey));
                t.InputSamples++;
            }
            else
            {
                s.AccConsumed += consumed;
                if ((tick + s.Phase) % p.InputSampleEveryTicks == 0)
                {
                    target.Report(new InputSampleEvent(s.Account, serverTick, s.AccConsumed, queue, s.ConnKey));
                    s.AccConsumed = 0;
                    t.InputSamples++;
                }
            }

            // ---------------------------------------------------------------- latency spikes
            if (tick >= s.NextSpikeTick)
            {
                s.SpikeFactor = rng.Range(1.8, 3.5);
                s.SpikeUntilTick = tick + (long)(rng.Range(2, 6) * rate);
                s.NextSpikeTick = s.SpikeUntilTick + Gap(60.0 / Math.Max(1e-6, p.RttSpikesPerMinute));
            }
            // the measured RTT follows the real one slowly (a smoothed estimate): it lags behind a spike
            if (tick % 6 == 0)
                s.MeasuredRtt += (CurrentRtt(s, tick) - s.MeasuredRtt) * 0.15;

            // ---------------------------------------------------------------- combat: manually aimed attacks
            if (tick >= s.CombatSwitchTick)
            {
                s.InCombat = s.InCombat ? rng.Chance(0.6) : rng.Chance(0.5 + p.CombatShare / 2);
                s.CombatSwitchTick = tick + Gap(25);
            }
            if (s.InCombat && tick >= s.NextShotTick)
            {
                s.NextShotTick = tick + Gap(1.0 / p.ShotsPerSecondInCombat);
                double rtt = CurrentRtt(s, tick);
                double claim = Math.Max(0.0, rtt / 2.0 + p.InterpolationMs + rng.Range(0, 1000.0 / rate) + rng.Normal(0, p.ClaimJitterMs));
                target.Report(new ViewClaimEvent(s.Account, claim, s.MeasuredRtt, s.ConnKey));
                t.ViewClaims++;

                double distance = Math.Min(80.0, rng.Exponential(18.0));
                int bucket = distance < 10 ? 0 : distance < 25 ? 1 : distance < 50 ? 2 : 3;
                double hitP = Math.Min(0.78, p.HitRate[Math.Min(bucket, p.HitRate.Length - 1)] + (s.Skilled ? p.SkilledBonus : 0.0));
                bool hit = rng.Chance(hitP);
                double speed = Math.Min(p.MaxAimSpeed, p.MedianAimSpeed * Math.Exp(rng.Normal(0, 0.75)));
                double reaction = Math.Max(p.ReactionMinMs, rng.Normal(s.Skilled ? p.ReactionMeanMs - 60 : p.ReactionMeanMs, p.ReactionSdMs));
                target.Report(new AimSampleEvent(s.Account, speed, distance, hit, reaction, s.ConnKey));
                t.AimSamples++;
            }

            // ---------------------------------------------------------------- invalid requests
            if (tick >= s.NextPossibleTick)
            {
                s.NextPossibleTick = tick + Gap(60.0 / Math.Max(1e-6, p.PossibleInvalidPerMinute));
                // possible under lag or a race: same versions, low tier. (Honest clients of the SAME version never send an impossible request.)
                target.Report(new InvalidRequestEvent(s.Account, "inventory.move", InvalidRequestTier.PossibleUnderLagOrRace, p.ServerProtocolVersion, p.ServerContentVersion, s.ConnKey));
                t.InvalidPossible++;
            }
            if (s.OldVersion && tick < p.PatchWindowMs * rate / 1000 && tick >= s.NextSkewTick)
            {
                s.NextSkewTick = tick + Gap(1.0 / Math.Max(1e-6, p.PatchSkewRequestsPerSecond));
                // an old client after a patch: ids and enums the new server does not know, which are IMPOSSIBLE for a client of the server's version, but it is not of that version
                target.Report(new InvalidRequestEvent(s.Account, "craft.start", InvalidRequestTier.Impossible, s.OldProtocol ? p.ServerProtocolVersion - 1 : p.ServerProtocolVersion, p.ServerContentVersion - 1, s.ConnKey));
                t.InvalidSkewed++;
            }

            // ---------------------------------------------------------------- economy: every creation carries its source; spending is silent
            if (tick >= s.NextLootTick)
            {
                s.NextLootTick = tick + Gap(p.LootEverySeconds);
                long amount = 5 + rng.NextInt(200);
                target.Report(new ValueCreatedEvent("loot.mob", "gold", amount, s.Account));
                s.Gold += amount;
                t.ValueCreated++;
                if (rng.Chance(0.1))
                {
                    target.Report(new ValueCreatedEvent("loot.mob", "item.herb", 1, s.Account));
                    t.ValueCreated++;
                }
            }
            if (tick >= s.NextQuestTick)
            {
                s.NextQuestTick = tick + Gap(p.QuestEverySeconds);
                long amount = 100 + rng.NextInt(1900);
                target.Report(new ValueCreatedEvent("quest.reward", "gold", amount, s.Account));
                s.Gold += amount;
                t.ValueCreated++;
            }
            if (tick >= s.NextSellTick)
            {
                s.NextSellTick = tick + Gap(p.SellEverySeconds);
                long amount = 10 + rng.NextInt(300);
                target.Report(new ValueCreatedEvent("vendor.sell", "gold", amount, s.Account));
                s.Gold += amount;
                t.ValueCreated++;
            }
            if (tick >= s.NextBuyTick)
            {
                s.NextBuyTick = tick + Gap(p.BuyEverySeconds);
                s.Gold = Math.Max(0, s.Gold - (20 + rng.NextInt(400))); // a purchase: nobody reports spending
            }
            if (tick >= s.NextTradeTick)
            {
                s.NextTradeTick = tick + Gap(p.TradeEverySeconds);
                Sub other = subs[s.Partners[rng.NextInt(s.Partners.Length)]];
                if (!ReferenceEquals(other, s) && s.Gold > 100)
                {
                    // a trade is a reciprocal exchange: gold one way, an item the other (crafted first if the partner has none)
                    long gold = 50 + rng.NextInt((int)Math.Min(2000, s.Gold - 50));
                    target.Report(new TransferEvent(s.Account, other.Account, "gold", gold));
                    s.Gold -= gold;
                    other.Gold += gold;
                    if (other.Sword <= 0)
                    {
                        target.Report(new ValueCreatedEvent("craft.sword", "item.sword", 1, other.Account));
                        other.Sword++;
                        t.ValueCreated++;
                    }
                    target.Report(new TransferEvent(other.Account, s.Account, "item.sword", 1));
                    other.Sword--;
                    s.Sword++;
                    t.Transfers += 2;
                }
            }
            if (tick >= s.NextGiftTick)
            {
                s.NextGiftTick = tick + Gap(p.GiftEverySeconds);
                Sub friend = subs[s.Partners[0]];
                if (!ReferenceEquals(friend, s) && s.Gold > 200 && s.GiftCount < 2)
                {
                    long gold = 20 + rng.NextInt(180);
                    target.Report(new TransferEvent(s.Account, friend.Account, "gold", gold)); // one-directional, small, rare
                    s.Gold -= gold;
                    friend.Gold += gold;
                    s.GiftCount++;
                    t.Transfers++;
                }
            }
            if (s.Leader && tick >= s.NextDonateTick)
            {
                s.NextDonateTick = tick + Gap(p.GiftEverySeconds / 2);
                Sub donor = subs[s.Donors[rng.NextInt(s.Donors.Length)]];
                if (!ReferenceEquals(donor, s) && donor.Gold > 200)
                {
                    long gold = 10 + rng.NextInt(100);
                    target.Report(new TransferEvent(donor.Account, s.Account, "gold", gold));
                    donor.Gold -= gold;
                    s.Gold += gold;
                    t.Transfers++;
                }
            }
            if (tick >= s.NextBalanceTick)
            {
                s.NextBalanceTick = tick + (long)(p.BalanceEverySeconds * rate);
                target.Report(new ValueBalanceEvent(s.Account, "gold", s.Gold));
                target.Report(new ValueBalanceEvent(s.Account, "item.sword", s.Sword));
                t.ValueBalances += 2;
            }
        }
    }

    /// <summary>
    /// An engine, a virtual clock and a <see cref="DecisionTally"/> wired together, so that a simulation cannot be run against an engine that reads another clock (the usual mistake: the engine decays scores and
    /// applies cooldowns on the real clock while the simulator advances virtual time, and every time-based rule then sees a run of zero seconds). <c>SimulationRig.Create(settings).RunHonest(2000, 1, 90_000)</c> is a
    /// complete false-positive check; <see cref="Tally"/> says afterwards what the policy decided (<see cref="DecisionTally.TotalSuggested"/> must be 0 for an honest population).
    /// Pass an <see cref="IEnforcement"/> to see what Enforce mode WOULD call (and set <see cref="AntiCheatSettings.Mode"/> to Enforce); without one the engine acts as Shadow.
    /// </summary>
    public sealed class SimulationRig
    {
        private SimulationRig(AntiCheatClock clock, AntiCheatEngine engine)
        {
            Clock = clock;
            Engine = engine;
            Tally = new DecisionTally(engine);
        }

        /// <summary>The virtual clock the engine reads. A simulator advances it; so do the <see cref="CheatScenarios"/>.</summary>
        public AntiCheatClock Clock { get; }

        public AntiCheatEngine Engine { get; }

        /// <summary>Report through this one (it forwards to <see cref="Engine"/> and counts what comes back).</summary>
        public DecisionTally Tally { get; }

        /// <param name="settings">Null = the defaults (Shadow). The mode in the settings is kept.</param>
        /// <param name="startMs">Where the virtual clock starts (any positive number).</param>
        public static SimulationRig Create(AntiCheatSettings settings = null, IEnforcement enforcement = null, IEvidenceSink sink = null, IMetrics metrics = null, ILogSink log = null, long startMs = 1_000_000)
        {
            var clock = new AntiCheatClock(startMs);
            var engine = new AntiCheatEngine(settings ?? new AntiCheatSettings(), enforcement, sink, metrics, log, clock.Source, () => 1_700_000_000_000L + clock.NowMs);
            return new SimulationRig(clock, engine);
        }

        /// <summary>Runs honest traffic (see <see cref="HonestTrafficSimulator"/>) for <paramref name="durationMs"/> of virtual time against this rig's engine.</summary>
        public SimulationTotals RunHonest(int subjects, ulong seed, long durationMs, HonestProfile profile = null) =>
            new HonestTrafficSimulator(subjects, seed, profile).Run(Tally, Clock, durationMs);
    }

    /// <summary>
    /// The cheats the detectors are built for, as event generators (deterministic): used by the tests as the "must be detected" half of the false-positive discipline, and by calibration runs. Each method advances the
    /// given clock like the game would and reports to any <see cref="IAntiCheatReporter"/>.
    /// </summary>
    public static class CheatScenarios
    {
        /// <summary>
        /// Speed-hack style input flooding: the client gets the server to consume <paramref name="inputsPerTick"/> movement inputs per tick for <paramref name="seconds"/> of play. One sample per tick.
        /// Returns how many ticks it took before the target first returned a decision (or -1).
        /// </summary>
        public static int SpeedHack(IAntiCheatReporter target, AntiCheatClock clock, string subject, long connKey, int seconds, int tickRate = 30, double inputsPerTick = 2.0, long firstTick = 1)
        {
            long tick = firstTick;
            double acc = 0;
            int detectedAt = -1;
            int ticks = seconds * tickRate;
            for (int i = 0; i < ticks; i++)
            {
                clock.Advance(1000 / tickRate);
                acc += inputsPerTick;
                int consumed = (int)acc;
                acc -= consumed;
                AntiCheatDecision d = target.Report(new InputSampleEvent(subject, tick++, consumed, 0, connKey));
                if (detectedAt < 0 && !d.IsNone)
                    detectedAt = i;
            }
            return detectedAt;
        }

        /// <summary>A client that always claims (nearly) the maximum rewind whatever its connection justifies: <paramref name="claims"/> shots, one every <paramref name="spacingMs"/>.</summary>
        public static int MaxRewindClaims(IAntiCheatReporter target, AntiCheatClock clock, string subject, long connKey, int claims, double rttMs = 40, double claimedMs = 350, long spacingMs = 600)
        {
            int detectedAt = -1;
            for (int i = 0; i < claims; i++)
            {
                clock.Advance(spacingMs);
                AntiCheatDecision d = target.Report(new ViewClaimEvent(subject, claimedMs, rttMs, connKey));
                if (detectedAt < 0 && !d.IsNone)
                    detectedAt = i;
            }
            return detectedAt;
        }

        /// <summary>An aim bot: snaps at 6000+ degrees per second onto targets at every range, hits nearly everything, fires 60 ms after the target appears.</summary>
        public static int AimBot(IAntiCheatReporter target, AntiCheatClock clock, string subject, long connKey, int shots, ulong seed = 99, long spacingMs = 400)
        {
            var rng = new SimRandom(seed);
            int detectedAt = -1;
            for (int i = 0; i < shots; i++)
            {
                clock.Advance(spacingMs);
                double distance = rng.Range(3, 70);
                bool hit = rng.Chance(0.995);
                AntiCheatDecision d = target.Report(new AimSampleEvent(subject, rng.Range(6000, 14000), distance, hit, rng.Range(40, 80), connKey));
                if (detectedAt < 0 && !d.IsNone)
                    detectedAt = i;
            }
            return detectedAt;
        }

        /// <summary>
        /// Currency minting: the subject's balance of <paramref name="kind"/> rises by <paramref name="mintedPerCycle"/> without any source, <paramref name="cycles"/> times, with a balance report each time
        /// (and an honest tagged income in between). Returns the first cycle that produced a decision (or -1).
        /// </summary>
        public static int CurrencyMinting(IAntiCheatReporter target, AntiCheatClock clock, string subject, string kind, long startingBalance, long mintedPerCycle, int cycles, long cycleMs = 30_000)
        {
            long balance = startingBalance;
            target.Report(new ValueBalanceEvent(subject, kind, balance));
            int detectedAt = -1;
            for (int i = 0; i < cycles; i++)
            {
                clock.Advance(cycleMs);
                target.Report(new ValueCreatedEvent("loot.mob", kind, 50, subject));
                balance += 50 + mintedPerCycle;
                AntiCheatDecision d = target.Report(new ValueBalanceEvent(subject, kind, balance));
                if (detectedAt < 0 && !d.IsNone)
                    detectedAt = i;
            }
            return detectedAt;
        }

        /// <summary>
        /// A mule funnel: <paramref name="feeders"/> NEW accounts, each logged in from <paramref name="addressForFeeder"/>, give <paramref name="transfersEach"/> times to <paramref name="main"/> and receive nothing.
        /// Returns the number of transfers after which the target first produced a decision (or -1).
        /// </summary>
        public static int MuleFunnel(IAntiCheatReporter target, AntiCheatClock clock, string main, int feeders, int transfersEach, long amount, string kind = "gold", string addressForFeeder = null, long gapMs = 20_000)
        {
            target.Report(new LoginEvent(main, "main-address", 86_400L * 400));
            int sent = 0, detectedAt = -1;
            for (int f = 0; f < feeders; f++)
                target.Report(new LoginEvent("feeder-" + f.ToString(CultureInfo.InvariantCulture), addressForFeeder ?? ("feeder-address-" + f.ToString(CultureInfo.InvariantCulture)), 600 + f));
            for (int round = 0; round < transfersEach; round++)
            {
                for (int f = 0; f < feeders; f++)
                {
                    clock.Advance(gapMs);
                    AntiCheatDecision d = target.Report(new TransferEvent("feeder-" + f.ToString(CultureInfo.InvariantCulture), main, kind, amount));
                    sent++;
                    if (detectedAt < 0 && !d.IsNone)
                        detectedAt = sent;
                }
            }
            return detectedAt;
        }

        /// <summary>A laundering chain: <paramref name="hops"/> + 1 subjects pass the same amount down the line, each forwarding within <paramref name="hopGapMs"/> of receiving. Returns the hop that first produced a decision (or -1).</summary>
        public static int MuleChain(IAntiCheatReporter target, AntiCheatClock clock, string prefix, int hops, long amount, string kind = "gold", long hopGapMs = 60_000)
        {
            int detectedAt = -1;
            for (int h = 0; h < hops; h++)
            {
                clock.Advance(hopGapMs);
                AntiCheatDecision d = target.Report(new TransferEvent(prefix + h.ToString(CultureInfo.InvariantCulture), prefix + (h + 1).ToString(CultureInfo.InvariantCulture), kind, amount));
                if (detectedAt < 0 && !d.IsNone)
                    detectedAt = h + 1;
            }
            return detectedAt;
        }

        /// <summary>A client that keeps sending requests no unmodified client of this version can send: <paramref name="count"/> impossible-tier requests, <paramref name="spacingMs"/> apart.</summary>
        public static int ImpossibleFuzzer(IAntiCheatReporter target, AntiCheatClock clock, string subject, long connKey, int count, int protocolVersion = 1, long contentVersion = 1, long spacingMs = 100, string rpcId = "inventory.move")
        {
            int detectedAt = -1;
            for (int i = 0; i < count; i++)
            {
                clock.Advance(spacingMs);
                AntiCheatDecision d = target.Report(new InvalidRequestEvent(subject, rpcId, InvalidRequestTier.Impossible, protocolVersion, contentVersion, connKey));
                if (detectedAt < 0 && !d.IsNone)
                    detectedAt = i;
            }
            return detectedAt;
        }
    }
}
#endif
