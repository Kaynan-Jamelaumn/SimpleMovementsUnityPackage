#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION, lens 1: an INDEPENDENT seeded model-based explorer of the redirect saga (it shares nothing with the engineer's explorer: not the fakes, not the event alphabet, not the oracle).
    /// The system under test is the saga + the REAL <see cref="SessionManager"/> over an in-memory database, behind a FIFO serial executor; the "hub" is modelled by the explorer.
    /// Event alphabet: time passing (pump before or after the tick), one queued session operation running, the client leaving (and the departure path with <see cref="RedirectSaga.CaptureForbidden"/>), a duplicate departure event,
    /// the destination redeeming and later logging out, the hub's truthful resolutions emitted, DELAYED, DUPLICATED, delivered in either order to the session manager and the saga, delivered to only one of them, or LOST (hub restart),
    /// a resolution for an id nobody asked about, a BeginTransfer that fails known / unknown-after-commit / unknown-before-commit, a settle that fails, a dead player at capture, a player that acts, and a SECOND travel request for the same character.
    /// Safety properties (DESIGN2 3.4-3.6), checked after EVERY step against the database's truth: the player may never act while a hand-off may exist (inert covers it), the source never captures after its begin was sent, a saga that
    /// says "resumed" never contradicts the database, a saga that says "accepted" never contradicts it either; and after quiescence every saga is terminal, nothing is stuck InTransit, no orphan lease and no orphan session remain.
    /// Failing seeds print their trace. SM_VERIFY_SEEDS raises the seed count.
    /// </summary>
    public class ClusterGlueVerifyExplorerTests
    {
        private const long Conn = 5;

        private sealed class Scenario
        {
            public readonly int Seed;
            public readonly Random Rnd;
            public readonly GlueRig Rig = new GlueRig(10);
            public readonly bool AllowUnknown, AllowSecond, AllowBogus, ShortTime;
            public GlueMutations Mutation;
            public bool Verbose;
            public long FirstCauseMs = long.MaxValue;
            public readonly List<RedirectSaga> Sagas = new List<RedirectSaga>();
            public readonly List<int> Finished = new List<int>();
            public readonly List<bool> Started = new List<bool>();
            public readonly List<string> Trace = new List<string>();
            public readonly Dictionary<string, string> Violations = new Dictionary<string, string>();
            public readonly List<(string Tid, GameNet.Persistence.TransferResolution Kind)> HubQ = new List<(string, GameNet.Persistence.TransferResolution)>();
            public bool Departed, DestAccepted, TicketDead;
            public LiveCharacter Source, DestSession;
            public string Tid = "";

            public Scenario(int seed, bool allowUnknown, bool allowSecond, bool allowBogus, bool shortTime = false)
            {
                ShortTime = shortTime;
                Seed = seed;
                Rnd = new Random(seed);
                AllowUnknown = allowUnknown;
                AllowSecond = allowSecond;
                AllowBogus = allowBogus;
            }

            private string Id => Rig.Char.Id;

            public void Violate(string kind, string detail)
            {
                if (!Violations.ContainsKey(kind))
                    Violations[kind] = detail;
            }

            private VFault PickFault()
            {
                if (!AllowUnknown)
                    return VFault.ThrowKnown;
                switch (Rnd.Next(3))
                {
                    case 0: return VFault.ThrowKnown;
                    case 1: return VFault.ThrowUnknownAfter;
                    default: return VFault.ThrowUnknownBefore;
                }
            }

            public void Setup()
            {
                Rig.Src.Log = t => Trace.Add("~src: " + t);
                Rig.Dst.Log = t => Trace.Add("~dst: " + t);
                Rig.S.Async = AllowSecond || Rnd.Next(2) == 0;
                Rig.S.DelayAnswers = Rig.S.Async && Rnd.Next(2) == 0;
                Source = Rig.OpenOnSource(Conn, 10);
                if (Rnd.Next(3) == 0)
                    Rig.SrcDb.Script("BeginTransfer", PickFault());
                if (Rnd.Next(5) == 0)
                    Rig.SrcDb.Script("BeginTransfer", PickFault());
                if (Rnd.Next(5) == 0)
                    Rig.SrcDb.Script("AbortTransfer", PickFault());
                if (Rnd.Next(6) == 0)
                    Rig.SrcDb.Script("Release", PickFault());
                if (Rnd.Next(6) == 0)
                    Rig.SrcDb.Script("GetCharacter", PickFault());
                StartSaga();
                Trace.Add("begin#0");
            }

            private bool StartSaga()
            {
                RedirectSaga s = Rig.NewSaga();
                s.Log = t => Trace.Add("~saga" + Sagas.Count + ": " + t);
                s.Mutations = Mutation;
                int index = Sagas.Count;
                Sagas.Add(s);
                Finished.Add(0);
                Started.Add(false);
                s.Finished += x => Finished[index]++;
                bool started = s.Begin(Source, Conn, GlueRig.ToDungeon(), out _);
                Started[index] = started;
                return started;
            }

            private bool Present => Rig.Host.Players.ContainsKey(Id) && Rig.Host.Connected.Contains(Conn);

            private bool DestHolds()
            {
                CharacterRecord r = Rig.Row();
                return r != null && r.Lease != null && r.Lease.Host != null && r.Lease.Host.ServerId == "dungeon-1";
            }

            private void Ticks()
            {
                foreach (RedirectSaga s in Sagas.ToArray())
                    s.Tick();
            }

            private void Pumps()
            {
                Rig.Src.Pump();
                Rig.Dst.Pump();
            }

            private void Departure()
            {
                if (Departed)
                    return;
                Departed = true;
                Rig.Host.Connected.Remove(Conn);
                foreach (RedirectSaga s in Sagas.ToArray())
                    s.OnClientGone();
                bool forbidden = Sagas.Any(s => s.CaptureForbidden);
                IDictionary<string, string> fin = null;
                if (!forbidden && Rig.Host.Players.TryGetValue(Id, out VPlayer p) && !p.Dead)
                    fin = new Dictionary<string, string> { { "inv", p.Live.ToString(CultureInfo.InvariantCulture) } };
                Rig.S.Close(Source, fin, null);
                Rig.Host.Players.Remove(Id);
                Rig.Host.Inert.Remove(Id);
            }

            private void Deliver(string tid, GameNet.Persistence.TransferResolution kind, int mode)
            {
                void ToManager() => Rig.S.ManagerResolved(tid, kind);
                void ToSagas()
                {
                    if (kind != GameNet.Persistence.TransferResolution.Accepted)
                        FirstCauseMs = Math.Min(FirstCauseMs, Rig.Clock.NowMs);
                    foreach (RedirectSaga s in Sagas.ToArray())
                        s.OnTransferResolved(tid, kind);
                }
                switch (mode)
                {
                    case 0: ToManager(); ToSagas(); break;
                    case 1: ToSagas(); ToManager(); break;
                    case 2: ToSagas(); break;
                    default: ToManager(); break;
                }
            }

            public void Step()
            {
                string ev;
                switch (Rnd.Next(18))
                {
                    case 0:
                    case 1:
                    case 2:
                    {
                        long[] dts = ShortTime ? new long[] { 100, 500 } : new long[] { 100, 1_000, 5_000, 20_000, 60_000 };
                        long dt = dts[Rnd.Next(dts.Length)];
                        Rig.Clock.Advance(dt);
                        if (Rnd.Next(2) == 0) { Pumps(); Ticks(); } else { Ticks(); Pumps(); }
                        ev = "tick+" + dt;
                        break;
                    }
                    case 3:
                    case 4:
                    case 5:
                        if (Rig.S.RunOne())
                            ev = "run";
                        else if (Rig.S.DeliverOneAnswer())
                            ev = "answer";
                        else
                            ev = "run(none)";
                        break;
                    case 6:
                        Departure();
                        ev = "gone";
                        break;
                    case 7:
                        foreach (RedirectSaga s in Sagas.ToArray())
                            s.OnClientGone();
                        ev = "gone-again";
                        break;
                    case 8:
                    {
                        CharacterRecord row = Rig.Row();
                        if (row != null && row.Transfer != null && row.Lease != null && row.Lease.State == LeaseState.InTransit && !TicketDead && !DestAccepted)
                        {
                            OpenResult r = Rig.Dst.Accept(Rig.Account.Id, Rig.Char.Id, row.Transfer.Id, row.Transfer.ToRealm);
                            if (r.IsOk)
                            {
                                DestAccepted = true;
                                DestSession = r.Session;
                                Tid = row.Transfer.Id;
                                HubQ.Add((Tid, GameNet.Persistence.TransferResolution.Accepted));
                            }
                            ev = "dest-accept:" + r.Status;
                        }
                        else
                            ev = "dest-accept(none)";
                        break;
                    }
                    case 9:
                        if (DestAccepted && DestSession != null && DestSession.State == SessionState.Active)
                        {
                            Rig.Dst.Close(DestSession, null);
                            ev = "dest-logout";
                        }
                        else
                            ev = "dest-logout(none)";
                        break;
                    case 10:
                    case 11:
                    {
                        CharacterRecord row = Rig.Row();
                        if (row != null && row.Transfer != null && !DestAccepted && Rig.Clock.NowMs >= row.Transfer.ExpiresMs)
                        {
                            TicketDead = true;
                            HubQ.Add((row.Transfer.Id, GameNet.Persistence.TransferResolution.Expired));
                            ev = "hub-expired";
                        }
                        else if (row != null && row.Transfer != null && !DestAccepted && Rnd.Next(4) == 0)
                        {
                            TicketDead = true;
                            HubQ.Add((row.Transfer.Id, GameNet.Persistence.TransferResolution.Aborted));
                            ev = "hub-aborted";
                        }
                        else
                            ev = "hub-resolve(none)";
                        break;
                    }
                    case 12:
                    case 13:
                        if (HubQ.Count > 0)
                        {
                            int i = Rnd.Next(HubQ.Count);
                            var m = HubQ[i];
                            if (Rnd.Next(4) != 0)
                                HubQ.RemoveAt(i);           // else it stays: a DUPLICATE delivery later
                            int mode = ShortTime ? Rnd.Next(2) : Rnd.Next(4);
                            Deliver(m.Tid, m.Kind, mode);
                            ev = "deliver:" + m.Kind + ":mode" + mode;
                        }
                        else
                            ev = "deliver(none)";
                        break;
                    case 14:
                        if (!ShortTime && Rnd.Next(3) == 0)
                        {
                            HubQ.Clear();
                            ev = "hub-restart";
                        }
                        else
                        {
                            if (AllowBogus)
                                Deliver(Ids.New(), (GameNet.Persistence.TransferResolution)Rnd.Next(3), Rnd.Next(3));
                            ev = AllowBogus ? "bogus-resolution" : "noop";
                        }
                        break;
                    case 15:
                    {
                        if (Rig.Host.Players.TryGetValue(Id, out VPlayer p))
                        {
                            if (Rnd.Next(4) == 0) p.Dead = true;
                            else if (Present && !Rig.Host.Inert.Contains(Id)) { p.Acts++; p.Live--; }
                        }
                        ev = "player-act/die";
                        break;
                    }
                    case 16:
                        if (Rnd.Next(2) == 0)
                            Rig.S.SettleFailures++;
                        ev = "settle-fail-armed";
                        break;
                    default:
                        if (AllowSecond && Sagas.Count < 3 && Rig.Host.Players.ContainsKey(Id))
                        {
                            bool ok = StartSaga();
                            ev = "second-travel:" + (ok ? "started" : "refused");
                        }
                        else
                            ev = "second-travel(none)";
                        break;
                }
                Trace.Add(ev);
                if (Verbose)
                {
                    CharacterRecord vr = Rig.Row();
                    Trace.Add("      => sagas[" + string.Join(",", Sagas.Select(x => x.State.ToString())) + "] inert=" + Rig.Host.Inert.Contains(Rig.Char.Id) + " player=" + Rig.Host.Players.ContainsKey(Rig.Char.Id) + " db=" + (vr.Lease == null ? "released" : vr.Lease.Host.ServerId + "/" + vr.Lease.State) + " srcSession=" + (Rig.Src.Find(Rig.Char.Id)?.State.ToString() ?? "none") + " fifo=" + Rig.S.Fifo.Count + " answers=" + Rig.S.Answers.Count);
                }
                Check(ev);
            }

            public void Check(string after)
            {
                string id = Id;
                bool present = Present;
                bool inert = Rig.Host.Inert.Contains(id);
                bool inTransit = Rig.DbInTransit();
                bool destHolds = DestHolds();
                bool committing = Sagas.Any(s => s.State == SagaState.Committing);
                if (present && !inert && (inTransit || destHolds || committing))
                    Violate("PlayerCanActDuringHandOff", "after " + after + ": the player is present and not inert while " + (inTransit ? "the database holds a hand-off" : destHolds ? "the destination holds the character" : "the hand-off request is in flight"));
                foreach (RedirectSaga s in Sagas)
                {
                    if (!s.IsTerminal)
                        continue;
                    CharacterRecord row = Rig.Row();
                    bool sourceActive = row != null && row.Lease != null && row.Lease.State == LeaseState.Active && row.Lease.Host != null && row.Lease.Host.ServerId == "city-1";
                    if (s.State == SagaState.Accepted && sourceActive)
                        Violate("AcceptedButDatabaseSaysSource", "after " + after + ": a saga detached and despawned a character the database still gives to the source");
                    // (a travel that started AFTER this saga ended is a new attempt: its own hand-off says nothing about this saga's verdict)
                    bool superseded = Sagas.Skip(Sagas.IndexOf(s) + 1).Any(x => x.State != SagaState.Idle);
                    if ((s.State == SagaState.Aborted || s.State == SagaState.Expired) && (inTransit || destHolds) && !superseded)
                        Violate("ResumedButDatabaseSaysHandedOff", "after " + after + ": a saga says '" + s.State + "' (the character is back) but the database says " + (inTransit ? "InTransit" : "held by the destination"));
                }
            }

            public void Quiesce()
            {
                Rig.SrcDb.Heal();
                Rig.DstDb.Heal();
                foreach (var m in HubQ.ToArray())
                {
                    Deliver(m.Tid, m.Kind, ShortTime ? Rnd.Next(2) : Rnd.Next(4));
                    Trace.Add("final-deliver:" + m.Kind);
                }
                HubQ.Clear();
                for (int round = 0; round < 700; round++)
                {
                    Rig.S.RunAll();
                    Rig.Clock.Advance(1_000);
                    Ticks();
                    Pumps();
                    Rig.S.RunAll();
                    if (round > 40 && Sagas.All(s => s.IsTerminal || !Started[Sagas.IndexOf(s)]) && Rig.S.Fifo.Count == 0 && Rig.S.Answers.Count == 0)
                        break;
                }
                Rig.S.RunAll();
                Check("quiescence");
                string id = Id;
                for (int i = 0; i < Sagas.Count; i++)
                {
                    if (!Started[i])
                        continue;                       // a travel that was refused at Begin never started
                    if (!Sagas[i].IsTerminal)
                        Violate("StuckSaga", "saga #" + i + " is still " + Sagas[i].State + " after 700 virtual seconds");
                    else if (Finished[i] != 1)
                        Violate("FinishedNotOnce", "saga #" + i + " raised Finished " + Finished[i] + " times");
                }
                if (Rig.S.FirstBeginSeq != 0 && (Rig.Host.FirstInertSeq == 0 || Rig.Host.FirstInertSeq > Rig.S.FirstBeginSeq))
                    Violate("InertAfterBegin", "the hand-off request was sent before the character was made inert");
                if (Sagas.Count == 1 && Rig.S.Detaches > 0 && Rig.S.AbortCalls > 0)
                    Violate("BothDetachAndAbort", "one saga detached the session AND asked for an abort");
                if (Sagas.Count == 1 && Sagas[0].DeadlineMs > 0 && Rig.S.AbortTimes.Any(t => t < Math.Min(FirstCauseMs, Sagas[0].DeadlineMs)))
                    Violate("AbortedWithoutCause", "the hand-off was aborted before any resolution or deadline (a client that is on its way to redeem the ticket would find it dead)");
                if (Rig.Host.CapturesAfterBegin > 0)
                    Violate("CaptureAfterBegin", Rig.Host.CapturesAfterBegin + " capture(s) were taken after the hand-off request had been sent");
                CharacterRecord row = Rig.Row();
                LiveCharacter held = Rig.Src.Find(id);
                if (row != null && row.Lease != null)
                {
                    bool atSource = row.Lease.Host != null && row.Lease.Host.ServerId == "city-1";
                    if (row.Lease.State == LeaseState.InTransit && !DestHolds())
                        Violate("StuckInTransit", "the character is still InTransit after every deadline (source session: " + (held == null ? "none" : held.State.ToString()) + ")");
                    if (atSource && row.Lease.State == LeaseState.Active && held == null)
                        Violate("OrphanSourceLease", "the database gives the character to the source, which holds no session for it (nobody renews or releases it)");
                }
                if (held != null && (DestHolds() || DestAccepted) && held.State != SessionState.Lost && held.State != SessionState.Closed)
                    Violate("SourceSessionSurvivesTheDestination", "the source still holds a " + held.State + " session for a character the destination took");
            }
        }

        /// <summary>Re-runs ONE seed (the seed a failure printed) with the same alphabet and returns its full trace.</summary>
        private static List<string> Replay(int seed, bool unknown, bool second, bool bogus, bool shortTime = false)
        {
            var sc = new Scenario(seed, unknown, second, bogus, shortTime) { Verbose = true };
            try
            {
                sc.Setup();
                int steps = shortTime ? 8 + sc.Rnd.Next(12) : 20 + sc.Rnd.Next(40);
                for (int i = 0; i < steps; i++)
                    sc.Step();
                sc.Quiesce();
            }
            catch (Exception e)
            {
                sc.Trace.Add("THREW " + e);
            }
            finally
            {
                sc.Rig.Dispose();
            }
            foreach (KeyValuePair<string, string> v in sc.Violations)
                sc.Trace.Add("VIOLATION " + v.Key + ": " + v.Value);
            return sc.Trace;
        }

        private static IEnumerable<string> Run(int seeds, bool unknown, bool second, bool bogus, bool shortTime, GlueMutations mutation, out Dictionary<string, (int Count, int Seed, string Detail, string Trace)> summary)
        {
            summary = new Dictionary<string, (int, int, string, string)>();
            for (int seed = 1; seed <= seeds; seed++)
            {
                var sc = new Scenario(seed * 7919 + (unknown ? 1 : 0) + (second ? 2 : 0) + (shortTime ? 4 : 0), unknown, second, bogus, shortTime) { Mutation = mutation };
                try
                {
                    sc.Setup();
                    int steps = shortTime ? 8 + sc.Rnd.Next(12) : 20 + sc.Rnd.Next(40);
                    for (int i = 0; i < steps; i++)
                        sc.Step();
                    sc.Quiesce();
                }
                catch (Exception e)
                {
                    sc.Violate("Threw:" + e.GetType().Name, e.Message + " at " + (e.StackTrace ?? "").Split('\n').FirstOrDefault());
                }
                finally
                {
                    sc.Rig.Dispose();
                }
                foreach (KeyValuePair<string, string> v in sc.Violations)
                {
                    summary.TryGetValue(v.Key, out var cur);
                    summary[v.Key] = cur.Count == 0 ? (1, sc.Seed, v.Value, string.Join(" > ", sc.Trace)) : (cur.Count + 1, cur.Seed, cur.Detail, cur.Trace);
                }
            }
            return summary.Keys;
        }

        [Test, Explicit("debugging aid: SM_VERIFY_REPLAY=<seed>:<unknown>:<second>:<bogus>[:<shortTime>]")]
        public void Replay_OneSeed()
        {
            string spec = Environment.GetEnvironmentVariable("SM_VERIFY_REPLAY") ?? "";
            string[] p = spec.Split(':');
            if (p.Length < 4)
                Assert.Inconclusive("set SM_VERIFY_REPLAY");
            List<string> trace = Replay(int.Parse(p[0], CultureInfo.InvariantCulture), p[1] == "1", p[2] == "1", p[3] == "1", p.Length > 4 && p[4] == "1");
            Assert.Fail(string.Join("\n", trace));
        }

        private static int Seeds(int dflt)
        {
            string e = Environment.GetEnvironmentVariable("SM_VERIFY_SEEDS");
            return int.TryParse(e, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : dflt;
        }

        private static string Describe(Dictionary<string, (int Count, int Seed, string Detail, string Trace)> summary, int seeds)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(summary.Count + " violation kind(s) in " + seeds + " seeds:");
            foreach (var kv in summary.OrderByDescending(k => k.Value.Count))
                sb.Append("\n  " + kv.Key + " x" + kv.Value.Count + " (first seed " + kv.Value.Seed + "): " + kv.Value.Detail + "\n    trace: " + kv.Value.Trace);
            return sb.ToString();
        }

        /// <summary>CONTROL: the same machine with no deadline races (virtual time stays inside the ticket's life during the random phase, the hub never restarts, every resolution is delivered to BOTH the session manager and the saga, no stray resolutions). It must hold every property: it shows that the oracle is not trivially failing.</summary>
        [Test]
        public void Positive_Explorer_NoDeadlineRaces_NoViolation()
        {
            int seeds = Seeds(600);
            Run(seeds, unknown: false, second: false, bogus: false, shortTime: true, mutation: GlueMutations.None, out var summary);
            Assert.IsEmpty(summary, Describe(summary, seeds));
        }

        /// <summary>The alphabet WITHOUT lost answers and WITHOUT a second travel request: every begin is answered, but the hub's resolution may be LOST or DELAYED past the deadline (a hub restart), in which case the deadline path runs.</summary>
        [Test]
        public void Verify_Explorer_KnownOutcomesOnly_SingleTravel_NoViolation()
        {
            int seeds = Seeds(600);
            Run(seeds, unknown: false, second: false, bogus: true, shortTime: false, mutation: GlueMutations.None, out var summary);
            Assert.IsEmpty(summary, Describe(summary, seeds));
        }

        /// <summary>The full alphabet with lost answers (a begin whose commit may or may not have happened).</summary>
        [Test]
        public void Verify_Explorer_WithUnknownOutcomes_NoViolation()
        {
            int seeds = Seeds(600);
            Run(seeds, unknown: true, second: false, bogus: false, shortTime: false, mutation: GlueMutations.None, out var summary);
            Assert.IsEmpty(summary, Describe(summary, seeds));
        }

        /// <summary>The full alphabet with a second travel request for the same character while the first is in flight (asynchronous executor).</summary>
        [Test]
        public void Verify_Explorer_WithASecondTravelRequest_NoViolation()
        {
            int seeds = Seeds(600);
            Run(seeds, unknown: false, second: true, bogus: true, shortTime: false, mutation: GlueMutations.None, out var summary);
            Assert.IsEmpty(summary, Describe(summary, seeds));
        }

        // ================================================================== mutation checks: the explorer must notice each known defect (the seam is the engineer's internal GlueMutations: nothing in production is edited)
        private static void MutantIsCaught(GlueMutations mutation, string kind)
        {
            int seeds = Seeds(600);
            Run(seeds, unknown: false, second: false, bogus: false, shortTime: false, mutation: GlueMutations.None, out var baseline);
            Run(seeds, unknown: false, second: false, bogus: false, shortTime: false, mutation: mutation, out var mutated);
            Assert.IsFalse(baseline.ContainsKey(kind), "the unmutated saga already shows " + kind + ": " + Describe(baseline, seeds));
            Assert.IsTrue(mutated.ContainsKey(kind), mutation + " was NOT caught by the independent explorer; it reported: " + string.Join(", ", mutated.Keys));
        }

        [Test]
        public void Mutant_InertAfterBegin_IsCaughtByTheIndependentExplorer() => MutantIsCaught(GlueMutations.SagaInertAfterBegin, "InertAfterBegin");

        [Test]
        public void Mutant_SecondSaveOnDespawn_IsCaughtByTheIndependentExplorer() => MutantIsCaught(GlueMutations.SagaSecondSaveOnDespawn, "CaptureAfterBegin");

        [Test]
        public void Mutant_DetachAndAbort_IsCaughtByTheIndependentExplorer() => MutantIsCaught(GlueMutations.SagaDetachAndAbort, "BothDetachAndAbort");

        [Test]
        public void Mutant_DeadlineIgnored_IsCaughtByTheIndependentExplorer() => MutantIsCaught(GlueMutations.SagaDeadlineIgnored, "StuckSaga");

        [Test]
        public void Mutant_CloseAbortsParked_IsCaughtByTheIndependentExplorer() => MutantIsCaught(GlueMutations.SagaCloseAbortsParked, "AbortedWithoutCause");

        // ================================================================== a resolution for ANOTHER character's transfer
        /// <summary>
        /// The saga of a begin whose answer was lost does not know its transfer id, so it ADOPTS the id of the first resolution it hears. <see cref="RedirectSaga.OnTransferResolved"/> carries no character id, so a node that
        /// routes a hub resolution to every saga (the simplest wiring) makes a saga apply ANOTHER character's outcome: here B is despawned and detached for a transfer that was A's.
        /// </summary>
        [Test]
        public void Verify_AnUnknownOutcomeSaga_DoesNotAdoptAnotherCharactersResolution()
        {
            var sessions = new VScriptSessions();
            var hostB = new VHost();
            string charB = Ids.New();
            hostB.AddPlayer(charB, 7, 5);
            var sagaSessions = new UnknownBeginSessions();
            long now = 1_000;
            var saga = new RedirectSaga(sagaSessions, hostB, () => now);
            var sB = new LiveCharacter { CharacterId = charB, AccountId = "ps-b", Name = "B", State = SessionState.Active };
            Assert.IsTrue(saga.Begin(sB, 7, GlueRig.ToDungeon(), out string why), why);
            Assert.AreEqual(SagaState.Parked, saga.State);
            Assert.IsFalse(saga.TransferIdKnown);
            string transferOfA = Ids.New();                        // the hub's resolution for ANOTHER character's transfer, broadcast to every saga of the node
            saga.OnTransferResolved(transferOfA, GameNet.Persistence.TransferResolution.Accepted);
            Assert.IsFalse(saga.State == SagaState.Accepted, "B's saga took A's transfer id and applied 'Accepted': B was detached and despawned (" + hostB.Log.LastOrDefault() + ", detaches " + sagaSessions.Detaches + ") although nothing was handed off for B");
        }

        // ================================================================== callbacks that never fire
        private sealed class HangingSessions : IClusterSessions
        {
            public bool HangBegin, HangAbort;
            public void Open(string pseudonym, string characterId, string realm, Action<OpenResult> done) { }
            public void Accept(string pseudonym, string characterId, string transferId, string realm, Action<OpenResult> done) { }
            public void Settle(LiveCharacter s, Action<bool, string> done) => done(true, "");
            public void BeginTransfer(LiveCharacter s, TransferTarget target, IDictionary<string, string> sections, Action<BeginTransferResult> done) { if (!HangBegin) done(BeginTransferResult.Ok(Ids.New(), 20_000)); }
            public void AbortTransfer(LiveCharacter s, Action<TransferOutcome> done) { if (!HangAbort) done(new TransferOutcome { Status = DbStatus.Ok }); }
            public void Detach(LiveCharacter s) { }
            public void Close(LiveCharacter s, IDictionary<string, string> finalSections, Action<SaveOutcome> done) => done?.Invoke(new SaveOutcome { Status = DbStatus.Ok });
        }

        /// <summary>Settle has a quiesce timeout; BeginTransfer has none. An adapter whose callback never fires (a dropped completion, a request lost in a link flap that no layer times out) leaves the saga Committing and the player inert for ever.</summary>
        [Test]
        public void Verify_Saga_BeginCallbackThatNeverFires_IsGivenUpAtSomePoint()
        {
            var sessions = new HangingSessions { HangBegin = true };
            var host = new VHost();
            string id = Ids.New();
            host.AddPlayer(id, 5, 10);
            long now = 1_000;
            var saga = new RedirectSaga(sessions, host, () => now);
            var live = new LiveCharacter { CharacterId = id, AccountId = "ps-1", Name = "A", State = SessionState.Active };
            Assert.IsTrue(saga.Begin(live, 5, GlueRig.ToDungeon(), out string why), why);
            Assert.AreEqual(SagaState.Committing, saga.State);
            now += 10 * 60_000;
            saga.Tick();
            Assert.AreNotEqual(SagaState.Committing, saga.State, "ten virtual minutes later the saga still waits for the begin's callback: the character is inert for ever and nothing else will ever end it");
        }

        [Test]
        public void Verify_Saga_AbortCallbackThatNeverFires_IsGivenUpAtSomePoint()
        {
            var sessions = new HangingSessions { HangAbort = true };
            var host = new VHost();
            string id = Ids.New();
            host.AddPlayer(id, 5, 10);
            long now = 1_000;
            var saga = new RedirectSaga(sessions, host, () => now);
            var live = new LiveCharacter { CharacterId = id, AccountId = "ps-1", Name = "A", State = SessionState.Active };
            Assert.IsTrue(saga.Begin(live, 5, GlueRig.ToDungeon(), out string why), why);
            Assert.AreEqual(SagaState.Parked, saga.State);
            now += 60_000;
            saga.Tick();                       // the deadline: the abort is asked for and never answers
            now += 10 * 60_000;
            saga.Tick();
            Assert.IsTrue(saga.IsTerminal, "ten virtual minutes after the abort was requested the saga is still " + saga.State + ": an abort whose callback never fires has no timeout (the retry timer starts only after a FAILED answer)");
        }

        private sealed class ManualBeginSessions : IClusterSessions
        {
            public Action<BeginTransferResult> PendingBegin;
            public int Detaches, Aborts;
            public void Open(string pseudonym, string characterId, string realm, Action<OpenResult> done) { }
            public void Accept(string pseudonym, string characterId, string transferId, string realm, Action<OpenResult> done) { }
            public void Settle(LiveCharacter s, Action<bool, string> done) => done(true, "");
            public void BeginTransfer(LiveCharacter s, TransferTarget target, IDictionary<string, string> sections, Action<BeginTransferResult> done) => PendingBegin = done;
            public void AbortTransfer(LiveCharacter s, Action<TransferOutcome> done) { Aborts++; done(new TransferOutcome { Status = DbStatus.Ok }); }
            public void Detach(LiveCharacter s) => Detaches++;
            public void Close(LiveCharacter s, IDictionary<string, string> finalSections, Action<SaveOutcome> done) => done?.Invoke(new SaveOutcome { Status = DbStatus.Ok });
        }

        /// <summary>
        /// While the begin is in flight the saga keeps ONE early resolution and does not look at its id: a resolution for another character's transfer (the node routes every resolution to every saga, because the saga's API carries no character id)
        /// overwrites the genuine early "Accepted". The explorer found it (seed 5377005 of the control alphabet, via a stray resolution); this is the minimal repro.
        /// </summary>
        [Test]
        public void Verify_EarlyResolution_IsNotOverwrittenByAnotherTransfersResolution()
        {
            var sessions = new ManualBeginSessions();
            var host = new VHost();
            string id = Ids.New();
            host.AddPlayer(id, 5, 10);
            long now = 1_000;
            var saga = new RedirectSaga(sessions, host, () => now);
            var live = new LiveCharacter { CharacterId = id, AccountId = "ps-1", Name = "A", State = SessionState.Active };
            Assert.IsTrue(saga.Begin(live, 5, GlueRig.ToDungeon(), out string why), why);
            Assert.AreEqual(SagaState.Committing, saga.State);
            string mine = Ids.New();
            saga.OnTransferResolved(mine, GameNet.Persistence.TransferResolution.Accepted);                    // the genuine one, early
            saga.OnTransferResolved(Ids.New(), GameNet.Persistence.TransferResolution.Expired);                // somebody else's, a moment later
            sessions.PendingBegin(BeginTransferResult.Ok(mine, 20_000));
            Assert.AreEqual(SagaState.Accepted, saga.State, "the genuine early 'Accepted' was overwritten by another transfer's resolution and lost (saga " + saga.State + "): the saga will wait for its deadline and then try to take back a character the destination owns");
        }

        private sealed class UnknownBeginSessions : IClusterSessions
        {
            public int Detaches;
            public void Open(string pseudonym, string characterId, string realm, Action<OpenResult> done) { }
            public void Accept(string pseudonym, string characterId, string transferId, string realm, Action<OpenResult> done) { }
            public void Settle(LiveCharacter s, Action<bool, string> done) => done(true, "");
            public void BeginTransfer(LiveCharacter s, TransferTarget target, IDictionary<string, string> sections, Action<BeginTransferResult> done) => done(BeginTransferResult.Fail(DbStatus.Unavailable, "timeout", unknown: true));
            public void AbortTransfer(LiveCharacter s, Action<TransferOutcome> done) => done(new TransferOutcome { Status = DbStatus.Ok });
            public void Detach(LiveCharacter s) => Detaches++;
            public void Close(LiveCharacter s, IDictionary<string, string> finalSections, Action<SaveOutcome> done) => done?.Invoke(new SaveOutcome { Status = DbStatus.Ok });
        }
    }
}
#endif
