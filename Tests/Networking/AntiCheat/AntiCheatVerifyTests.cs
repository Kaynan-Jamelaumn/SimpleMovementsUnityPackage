#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using GameNet.AntiCheat;
using GameNet.Diagnostics;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the AntiCheat module (engineering quality lens). A test that FAILS documents a defect in the module under test (production code is not edited by the verifier); a test that passes is
    /// an attack that was tried and held. Names start with Verify_. Self-contained: nothing here depends on another test file. (GameNet.Telemetry types are always written fully qualified here: both namespaces declare MetricInfo.)
    /// </summary>
    public class AntiCheatVerifyTests
    {
        // ------------------------------------------------------------------------------------------------ helpers

        private sealed class Recorder : IOriginAwareEnforcement, IEvidenceSink
        {
            public readonly List<string> Kicks = new List<string>();
            public readonly List<string> Bans = new List<string>();
            public readonly List<string> Flags = new List<string>();
            public readonly List<EvidenceRecord> Evidence = new List<EvidenceRecord>();

            public void Kick(long connKey, string reason)
            {
                lock (Kicks)
                    Kicks.Add("conn=" + connKey.ToString(CultureInfo.InvariantCulture));
            }

            public void Kick(string origin, long connKey, string reason)
            {
                lock (Kicks)
                    Kicks.Add(origin + "/conn=" + connKey.ToString(CultureInfo.InvariantCulture));
            }

            public void TempBan(string subject, long durationMs, string banId, string reason)
            {
                lock (Bans)
                    Bans.Add(subject);
            }

            public void Flag(string subject, string reason)
            {
                lock (Flags)
                    Flags.Add(subject);
            }

            public void Write(EvidenceRecord record)
            {
                lock (Evidence)
                    Evidence.Add(record);
            }
        }

        private sealed class ListSink : ILogSink
        {
            public readonly List<string> Lines = new List<string>();

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                var sb = new StringBuilder();
                sb.Append(level).Append(' ').Append(category).Append(' ').Append(message);
                foreach (KeyValuePair<string, string> f in fields)
                    sb.Append(' ').Append(f.Key).Append('=').Append(f.Value);
                lock (Lines)
                    Lines.Add(sb.ToString());
            }
        }

        // characters are built from numbers on purpose: an editor or tool that rewrites a backslash-u escape into the raw character would break the literals
        private static string Chars(params int[] codes)
        {
            var sb = new StringBuilder();
            foreach (int c in codes)
                sb.Append((char)c);
            return sb.ToString();
        }

        private static readonly MethodInfo TotalAllocated = typeof(GC).GetMethod("GetTotalAllocatedBytes", new[] { typeof(bool) });

        private static long ProcessAllocated() => TotalAllocated != null ? (long)TotalAllocated.Invoke(null, new object[] { true }) : GC.GetTotalMemory(false);

        private static AntiCheatSettings Settings(AntiCheatMode mode)
        {
            return new AntiCheatSettings { Mode = mode };
        }

        // ------------------------------------------------------------------------------------------------ detection quality

        private static int CountFunnelFindings(bool dust)
        {
            var graph = new MuleGraph(new AntiCheatSettings());
            var results = new Finding[4];
            long now = 10_000_000;
            int funnels = 0;
            for (int i = 0; i < 12; i++)
            {
                string alt = "alt" + i.ToString(CultureInfo.InvariantCulture);
                int n = graph.OnTransfer(new TransferEvent(alt, "mule", "gold", 1000), now, results);
                for (int k = 0; k < n; k++)
                    if (results[k].Reason == AntiCheatReasons.MuleFunnel)
                        funnels++;
                now += 1000;
                if (dust)
                {
                    // the mule hands one coin back to the account that just paid it
                    n = graph.OnTransfer(new TransferEvent("mule", alt, "gold", 1), now, results);
                    for (int k = 0; k < n; k++)
                        if (results[k].Reason == AntiCheatReasons.MuleFunnel)
                            funnels++;
                    now += 1000;
                }
            }
            return funnels;
        }

        [Test]
        public void Verify_MuleFunnel_IsStillDetectedWhenTheMuleReturnsOneCoinToEverySource()
        {
            Assert.Greater(CountFunnelFindings(dust: false), 0, "fixture: twelve alts paying 1000 gold to one account is a funnel");
            Assert.Greater(CountFunnelFindings(dust: true), 0, "the funnel detector treats ANY reciprocal transfer as a trade: one coin back to each alt (a script) makes the funnel invisible");
        }

        [Test]
        public void Verify_Ledger_ACreationDeliveredLateByAnotherNodeDoesNotKickAnHonestPlayer()
        {
            // The ledger's contract is "report the events that explain a change BEFORE the balance". At the hub the events of one player arrive over DIFFERENT node links (the player hops from the city host
            // to a dungeon host; the first node's creation event is still queued when the second node's first balance arrives). Nothing orders them, so an honest quest reward is "500000 gold from nothing".
            var rec = new Recorder();
            long now = 1_000_000;
            var hub = new AntiCheatAggregator(Settings(AntiCheatMode.Enforce), rec, rec, null, null, () => now, () => 1_700_000_000_000L, null);
            IAntiCheatReporter city = hub.ForNode("city-1");
            IAntiCheatReporter dungeon = hub.ForNode("dungeon-7");
            city.Report(new LoginEvent("acct-honest", "addr", 100_000, 7));
            city.Report(new ValueBalanceEvent("acct-honest", "gold", 1_000_000)); // the baseline
            now += 60_000;
            dungeon.Report(new LoginEvent("acct-honest", "addr", 100_060, 3));
            dungeon.Report(new ValueBalanceEvent("acct-honest", "gold", 1_500_000)); // arrives first
            city.Report(new ValueCreatedEvent("quest.reward", "gold", 500_000, "acct-honest")); // the explanation arrives a moment later
            Assert.IsEmpty(rec.Kicks, "an honest player was kicked because two nodes' events were delivered out of order: " + string.Join(",", rec.Kicks));
            Assert.IsEmpty(rec.Bans);
            Assert.AreEqual(0, hub.Engine.GetSubject("acct-honest")?.TotalScore ?? 0.0, 1e-9, "and the player now carries a score for it");
        }

        // ------------------------------------------------------------------------------------------------ hub: a lying node

        [Test]
        public void Verify_Aggregator_WithoutAnOwnershipHook_ALyingNodeCannotBanAnAccountItDoesNotHost()
        {
            // AntiCheatAggregator(..., hostsSubject: null) means "every report is accepted". The module's own threat model says a node is assumed compromisable; a constructor whose DEFAULT lets any node accuse any
            // account (and, in Enforce, get it kicked and then banned) is a fail-open default that only the not-yet-written hub glue can close.
            var rec = new Recorder();
            long now = 1_000_000;
            var hub = new AntiCheatAggregator(Settings(AntiCheatMode.Enforce), rec, rec, null, null, () => now, () => 1_700_000_000_000L, null);
            IAntiCheatReporter evil = hub.ForNode("evil-node");
            for (int minute = 0; minute < 90 && rec.Bans.Count == 0; minute++)
            {
                for (int i = 0; i < 8; i++)
                    evil.Report(new InvalidRequestEvent("acct-victim-hosted-elsewhere", "inventory.move", InvalidRequestTier.Impossible, 1, 1, 99));
                now += 60_000;
            }
            Assert.IsEmpty(rec.Bans, "a node that does not host the account got it banned (" + string.Join(",", rec.Bans) + "); kicks: " + string.Join(",", rec.Kicks));
        }

        [Test]
        public void Verify_Breaker_ThrowawayAccountsCannotSwitchAutomaticEnforcementOffForAnHour()
        {
            // The process-wide breaker opens after 30 automatic kicks in an hour and then turns EVERY automatic kick and ban into a flag for an hour. Registration is free and a modified client can send an impossible
            // request at will, so 31 sacrificial accounts (kicked, never banned) are a cheap off-switch: the cheater that matters then plays on for an hour with flags only. (Design trade-off of a breaker that is
            // meant to stop a wrong rule; the point of the test is that the lever exists and costs the attacker nothing.)
            var rec = new Recorder();
            long now = 5_000_000;
            var engine = new AntiCheatEngine(Settings(AntiCheatMode.Enforce), rec, rec, null, null, () => now, () => 1_700_000_000_000L);
            for (int a = 0; a < 40; a++)
            {
                string subject = "throwaway-" + a.ToString(CultureInfo.InvariantCulture);
                engine.Report(new LoginEvent(subject, "addr", 0, 1000 + a));
                for (int k = 0; k < 5; k++)
                    engine.Report(new InvalidRequestEvent(subject, "x", InvalidRequestTier.Impossible, 1, 1, 1000 + a));
                now += 1000;
            }
            Assert.IsTrue(engine.BreakerOpen, "fixture: the sacrificial accounts must have tripped the breaker");
            int kicksBefore = rec.Kicks.Count;
            engine.Report(new LoginEvent("real-cheater", "addr", 0, 5000));
            for (int k = 0; k < 8; k++)
                engine.Report(new InvalidRequestEvent("real-cheater", "x", InvalidRequestTier.Impossible, 1, 1, 5000));
            Assert.Greater(rec.Kicks.Count, kicksBefore, "with the breaker open the real cheater (eight impossible requests) was not kicked: " + kicksBefore + " kicks before, " + rec.Kicks.Count + " after");
        }

        [Test]
        public void Verify_OperatorBan_OfAConnectionSubjectIsNotHandedToTheBanListAsIfItWereAnAccount()
        {
            // The automatic path turns a ban of "conn:N" into a kick ("there is no account to refuse"). The operator path does not: the enforcement is asked to ban an account called "conn:77", which does nothing,
            // and the decision says TempBan succeeded.
            var rec = new Recorder();
            var engine = new AntiCheatEngine(Settings(AntiCheatMode.Enforce), rec, rec, null, null, () => 1_000_000, () => 1_700_000_000_000L);
            engine.Report(new LoginEvent("conn:77", "addr", -1, 77));
            AntiCheatDecision d = engine.OperatorBan("conn:77", "operator-1", "test", 60_000);
            Assert.IsEmpty(rec.Bans, "TempBan(\"conn:77\") was passed to the enforcement: no such account exists, nobody is banned, and the operator was told the ban worked (" + d + ")");
        }

        // ------------------------------------------------------------------------------------------------ resource bounds

        [Test]
        public void Verify_Engine_InventedSubjectsOfEveryEventKindNeverGrowAnyTableOrTheHeap()
        {
            AntiCheatSettings s = Settings(AntiCheatMode.Shadow);
            s.MaxSubjects = 512;
            s.MaxMuleNodes = 512;
            var rec = new Recorder();
            long now = 1_000_000;
            var engine = new AntiCheatEngine(s, rec, rec, null, null, () => now, () => 1_700_000_000_000L);
            GC.Collect();
            long heapBefore = GC.GetTotalMemory(true);
            for (int i = 0; i < 300_000; i++)
            {
                string a = "acct-" + i.ToString(CultureInfo.InvariantCulture);
                string b = "peer-" + i.ToString(CultureInfo.InvariantCulture);
                now += 3;
                engine.Report(new LoginEvent(a, "addr-" + i.ToString(CultureInfo.InvariantCulture), i % 1000, i + 1));
                engine.Report(new InvalidRequestEvent(a, "rpc", InvalidRequestTier.Impossible, 1, 1, i + 1));
                engine.Report(new InputSampleEvent(a, 10, 50, 100, i + 1));
                engine.Report(new InputSampleEvent(a, 11, 80, 100, i + 1));
                engine.Report(new ViewClaimEvent(a, 5000, 0, i + 1));
                engine.Report(new AimSampleEvent(a, 9000, 5, true, 10, i + 1));
                engine.Report(new ValueCreatedEvent("loot.mob", "gold", 10, a));
                engine.Report(new ValueBalanceEvent(a, "gold", 1000 + i));
                engine.Report(new TransferEvent(a, b, "gold", 5000));
            }
            long heapAfter = GC.GetTotalMemory(true);
            Assert.LessOrEqual(engine.TrackedSubjects, 512);
            Assert.LessOrEqual(engine.InputCadence.TrackedSubjects, 512);
            Assert.LessOrEqual(engine.ViewClaims.TrackedSubjects, 512);
            Assert.LessOrEqual(engine.Aim.TrackedSubjects, 512);
            Assert.LessOrEqual(engine.Ledger.TrackedSubjects, 512);
            Assert.LessOrEqual(engine.Mules.TrackedSubjects, 512);
            Assert.Less(heapAfter - heapBefore, 24L * 1024 * 1024, "the heap grew by " + (heapAfter - heapBefore) / 1024 + " KiB after 300000 invented accounts");
            Assert.AreEqual(0, engine.InternalErrors);
        }

        [Test]
        public void Verify_Engine_AutomaticActionCapsHoldUnderSixteenThreadsOfFindings()
        {
            var rec = new Recorder();
            AntiCheatSettings s = Settings(AntiCheatMode.Enforce);
            s.RequireKickBeforeBan = false;
            long now = 5_000_000;
            var engine = new AntiCheatEngine(s, rec, rec, null, null, () => Interlocked.Read(ref now), () => 1_700_000_000_000L);
            const int Threads = 16;
            const int SubjectsPerThread = 600;
            var workers = new Thread[Threads];
            for (int t = 0; t < Threads; t++)
            {
                int id = t;
                workers[t] = new Thread(() =>
                {
                    for (int i = 0; i < SubjectsPerThread; i++)
                    {
                        string subject = "acct-" + id.ToString(CultureInfo.InvariantCulture) + "-" + i.ToString(CultureInfo.InvariantCulture);
                        for (int k = 0; k < 14; k++)
                            engine.Report(new InvalidRequestEvent(subject, "rpc", InvalidRequestTier.Impossible, 1, 1, id * 100000 + i + 1));
                    }
                }) { IsBackground = true };
                workers[t].Start();
            }
            foreach (Thread w in workers)
                Assert.IsTrue(w.Join(60_000));
            Assert.LessOrEqual(rec.Bans.Count, s.MaxAutoBansPerHour, "automatic bans in one hour");
            Assert.LessOrEqual(rec.Kicks.Count, s.MaxAutoKicksPerHour, "automatic kicks in one hour");
            Assert.AreEqual(0, engine.InternalErrors);
            Assert.IsTrue(engine.BreakerOpen, "the breaker must have tripped");
        }

        [Test]
        public void Verify_Engine_HotPathDoesNotAllocateAfterWarmUp()
        {
            var registry = new GameNet.Telemetry.MetricsRegistry();
            var engine = new AntiCheatEngine(Settings(AntiCheatMode.Shadow), null, null, registry, null, () => 1_000_000, () => 1_700_000_000_000L);
            string subject = "acct-hot";
            for (int i = 0; i < 2000; i++)
            {
                engine.Report(new InputSampleEvent(subject, i, 1, 0, 5));
                engine.Report(new ViewClaimEvent(subject, 80, 100, 5));
                engine.Report(new AimSampleEvent(subject, 100, 10, false, 300, 5));
                engine.Report(new ValueBalanceEvent(subject, "gold", 1000));
            }
            GC.Collect();
            long before = ProcessAllocated();
            const int Rounds = 200_000;
            for (int i = 0; i < Rounds; i++)
            {
                long tick = 2000 + i;
                engine.Report(new InputSampleEvent(subject, tick, 1, 0, 5));
                engine.Report(new ViewClaimEvent(subject, 80, 100, 5));
                engine.Report(new AimSampleEvent(subject, 100, 10, false, 300, 5));
                engine.Report(new ValueBalanceEvent(subject, "gold", 1000));
            }
            long perRound = (ProcessAllocated() - before) / Rounds;
            Assert.LessOrEqual(perRound, 16, "quiet events allocated " + perRound + " bytes per round of four reports");
        }

        // ------------------------------------------------------------------------------------------------ hostile data

        [Test]
        public void Verify_Fuzz_ExtremeValuesInEveryFieldNeverFailInsideTheEngine()
        {
            double[] doubles = { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0.0, -0.0, 1e-300, 1e300, double.MaxValue, double.MinValue, 5.0, -5.0, 100.0, 4000.0, 0.35 };
            int[] ints = { int.MinValue, -1, 0, 1, 2, 30, 45, int.MaxValue };
            long[] longs = { long.MinValue, -1, 0, 1, 2, 90, 1_000_000, long.MaxValue, long.MaxValue - 1 };
            var strings = new List<string> { null, "", "a", "conn:5", "acct-1", "acct-2", new string('x', 64), new string('x', 65), new string('y', 100_000), "line\nbreak\r" + Chars(0x1b) + "[31mred", Chars(0xd83d), Chars(0xde00) + "x", Chars(0xd83d, 0xde00) + new string('z', 70), Chars(0x202e) + "evil" };
            var rnd = new Random(20240607);
            var rec = new Recorder();
            long now = 10_000_000;
            var sink = new ListSink();
            foreach (AntiCheatMode mode in new[] { AntiCheatMode.Shadow, AntiCheatMode.Enforce })
            {
                var engine = new AntiCheatEngine(Settings(mode), rec, rec, null, sink, () => now, () => 1_700_000_000_000L);
                var hub = new AntiCheatAggregator(Settings(mode), rec, rec, null, sink, () => now, () => 1_700_000_000_000L, null);
                Func<string> str = () => strings[rnd.Next(strings.Count)];
                Func<double> dbl = () => doubles[rnd.Next(doubles.Length)];
                Func<int> integer = () => ints[rnd.Next(ints.Length)];
                Func<long> lng = () => longs[rnd.Next(longs.Length)];
                for (int i = 0; i < 120_000; i++)
                {
                    now += rnd.Next(10) == 0 ? -rnd.Next(5000) : rnd.Next(2000); // the clock sometimes steps back
                    IAntiCheatReporter r = rnd.Next(2) == 0 ? (IAntiCheatReporter)engine : hub.ForNode(rnd.Next(5) == 0 ? str() : "node-" + rnd.Next(3).ToString(CultureInfo.InvariantCulture));
                    switch (rnd.Next(8))
                    {
                        case 0: r.Report(new InvalidRequestEvent(str(), str(), rnd.Next(2) == 0 ? InvalidRequestTier.Impossible : InvalidRequestTier.PossibleUnderLagOrRace, 1, 1, lng())); break;
                        case 1: r.Report(new InputSampleEvent(str(), lng(), integer(), integer(), lng())); break;
                        case 2: r.Report(new ViewClaimEvent(str(), dbl(), dbl(), lng())); break;
                        case 3: r.Report(new AimSampleEvent(str(), dbl(), dbl(), rnd.Next(2) == 0, dbl(), lng())); break;
                        case 4: r.Report(new ValueCreatedEvent(str(), str(), lng(), str())); break;
                        case 5: r.Report(new ValueBalanceEvent(str(), str(), lng())); break;
                        case 6: r.Report(new TransferEvent(str(), str(), str(), lng())); break;
                        default: r.Report(new LoginEvent(str(), str(), lng(), lng())); break;
                    }
                }
                Assert.AreEqual(0, engine.InternalErrors, "engine failed inside (mode " + mode + ")");
                Assert.AreEqual(0, hub.Engine.InternalErrors, "aggregator failed inside (mode " + mode + ")");
            }
        }

        [Test]
        public void Verify_Evidence_EveryLineIsOneValidBoundedJsonLineWhateverTheInput()
        {
            var rec = new Recorder();
            long now = 1_000_000;
            string[] hostile =
            {
                "acct\nforged-line", "acct" + Chars(0x1b) + "[2J", "acct" + Chars(0x202e) + "evil", "acct" + Chars(0xd83d), Chars(0xde00) + "acct", "acct\"quote\\back", "acct" + Chars(0x2028) + "sep",
                new string('q', 300) + Chars(0xd83d, 0xde00), "acct" + Chars(0) + "nul",
            };
            var hub = new AntiCheatAggregator(Settings(AntiCheatMode.Shadow), null, rec, null, null, () => now, () => 1_700_000_000_000L, null);
            foreach (string node in new[] { "node\n1", "node" + Chars(0x1b) + "[0m", "n" + Chars(0xd83d) })
            {
                IAntiCheatReporter r = hub.ForNode(node);
                foreach (string subject in hostile)
                    for (int i = 0; i < 6; i++)
                    {
                        r.Report(new InvalidRequestEvent(subject, "rpc\n\"" + i, InvalidRequestTier.Impossible, 1, 1, 9));
                        now += 20_000;
                    }
            }
            Assert.Greater(rec.Evidence.Count, 3, "fixture: findings must produce evidence");
            foreach (EvidenceRecord e in rec.Evidence)
            {
                string line = e.Json;
                Assert.LessOrEqual(line.Length, hub.Engine.Settings.EvidenceLineMaxChars);
                foreach (char c in line)
                    Assert.GreaterOrEqual((int)c, 0x20, "a raw control character in an evidence line: " + line.Replace("\n", "\\n"));
                try
                {
                    GameNet.Telemetry.MiniJson.Parse(line);
                }
                catch (GameNet.Telemetry.JsonParseException ex)
                {
                    Assert.Fail("an evidence line is not valid JSON (" + ex.Message + "): " + line);
                }
            }
        }

        [Test]
        public void Verify_Subject_ABoundedKeyNeverEndsInHalfASurrogatePair()
        {
            // Normalize keeps the first 48 characters of a long key: when character 47 is the first half of an emoji the key ends in a lone surrogate (invalid UTF-16, replaced by '?' in some sinks, an exception in strict encoders).
            string subject = new string('a', 47) + Chars(0xd83d, 0xde00) + new string('b', 40);
            string key = AntiCheatSubject.Normalize(subject);
            Assert.IsNotNull(key);
            for (int i = 0; i < key.Length; i++)
            {
                if (char.IsHighSurrogate(key[i]))
                    Assert.IsTrue(i + 1 < key.Length && char.IsLowSurrogate(key[i + 1]), "the bounded subject key contains a lone high surrogate at " + i);
                if (char.IsLowSurrogate(key[i]))
                    Assert.IsTrue(i > 0 && char.IsHighSurrogate(key[i - 1]), "the bounded subject key contains a lone low surrogate at " + i);
            }
        }

        // ------------------------------------------------------------------------------------------------ API and packaging

        [Test]
        public void Verify_Api_TheTrafficSimulatorIsNotCompiledIntoTheRuntimeAssembly()
        {
            // Networking/Core compiles into the user's one game assembly (and every player build): the deterministic traffic simulator and the cheat scenarios are test tooling (about 800 lines, public API).
            string[] toolingTypes = { "SimRandom", "HonestProfile", "SimulationTotals", "DecisionTally", "HonestTrafficSimulator", "SimulationRig", "CheatScenarios" };
            Assembly runtime = typeof(AntiCheatEngine).Assembly;
            var shipped = toolingTypes.Where(n => runtime.GetType("GameNet.AntiCheat." + n) != null).ToList();
            Assert.IsEmpty(shipped, "test tooling shipped in the runtime assembly: " + string.Join(", ", shipped));
        }
    }
}
#endif
