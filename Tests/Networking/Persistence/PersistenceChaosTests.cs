#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>An invariant of the simulation was broken (NOT an NUnit assertion: NUnit records a failed assertion even when it is caught, and a mutation test must be able to catch one).</summary>
    public sealed class ChaosViolation : Exception
    {
        public ChaosViolation(string message) : base(message) { }
    }

    internal static class Expect
    {
        public static void IsTrue(bool condition, string message) { if (!condition) throw new ChaosViolation(message); }
        public static void IsFalse(bool condition, string message) { if (condition) throw new ChaosViolation(message); }
        public static void Fail(string message) { throw new ChaosViolation(message); }
        public static void AreEqual<T>(T expected, T actual, string message) { if (!Equals(expected, actual)) throw new ChaosViolation(message + "\n  expected " + expected + " but was " + actual); }
        public static void LessOrEqual(long a, long b, string message) { if (a > b) throw new ChaosViolation(message + "\n  " + a + " > " + b); }
        public static void GreaterOrEqual(long a, long b, string message) { if (a < b) throw new ChaosViolation(message + "\n  " + a + " < " + b); }
    }

    /// <summary>
    /// The hub's side of the clock, as a test double: it stamps ITS clock (the simulation's TRUTH) on every call and ignores the <c>nowMs</c> a node supplies (DESIGN2 3.2: only the hub's clock decides lease, ticket and grant
    /// liveness). The two flags are MUTANTS: each re-introduces a known defect so that the simulation can prove it would notice it.
    /// </summary>
    public sealed class HubClockDatabase : DelegatingDatabase
    {
        public readonly IClock Truth;
        /// <summary>MUTANT: the hub believes the node's clock (a node with a fast clock can steal a live lease, one with a slow clock can keep an expired one).</summary>
        public bool ForwardNodeClock;
        /// <summary>MUTANT: AcceptTransfer does not check the destination's generation against the one the ticket names.</summary>
        public bool DropGenerationCheck;

        public HubClockDatabase(ICharacterDatabase inner, IClock truth) : base(inner)
        {
            Truth = truth;
        }

        private long T(long node) => ForwardNodeClock ? node : Truth.NowMs;

        public override long RegisterHost(string serverId, long nowMs) => base.RegisterHost(serverId, T(nowMs));
        public override DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) => base.AcquireLease(characterId, accountId, host, T(nowMs), ttlMs);
        public override DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => base.RenewLease(token, T(nowMs), ttlMs);
        public Action<string> Spy;
        public override DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) { var r = base.Save(token, expectedVersion, set, T(nowMs), ttlMs); Spy?.Invoke($"DB Save {token} v{expectedVersion} {string.Join(",", set.Sections.Select(kv => kv.Key + "=" + kv.Value))} -> {r.Status}"); return r; }
        public override DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) { var r = base.Release(token, expectedVersion, finalSet, T(nowMs)); Spy?.Invoke($"DB Release {token} v{expectedVersion} {(finalSet == null ? "-" : string.Join(",", finalSet.Sections.Select(kv => kv.Key + "=" + kv.Value)))} -> {r}"); return r; }
        public override DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) { var r = base.SaveMany(items, T(nowMs), ttlMs); Spy?.Invoke("DB SaveMany " + string.Join(" ; ", items.Select(i => i.Token + " v" + i.ExpectedVersion + " " + string.Join(",", i.Set.Sections.Select(kv => kv.Key + "=" + kv.Value)))) + " nonce " + items[0].Set.Nonce.Substring(0, 6) + " -> " + r.Status); return r; }
        public override DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) => base.BeginTransfer(token, expectedVersion, finalSet, dest, T(nowMs), ticketTtlMs, protection);
        public override DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) => base.AbortTransfer(token, transferId, T(nowMs), ttlMs);

        public override DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash)
        {
            if (DropGenerationCheck)
            {
                CharacterRecord row = Inner.GetCharacter(characterId);
                long named = row != null && row.Transfer != null ? row.Transfer.ToGeneration : 0;
                if (named > 0)
                    destHost = new HostRef(destHost.ServerId, named, destHost.Realm);
            }
            return base.AcceptTransfer(characterId, transferId, destHost, T(nowMs), ttlMs, presentedHash);
        }

        public override void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs) => base.Audit(kind, characterId, accountId, serverId, detail, T(nowMs));
    }

    /// <summary>A node's WALL clock: an offset, a rate and steps against the simulation's truth. Only ever the <c>nowMs</c> argument of a call (the hub ignores it).</summary>
    public sealed class SkewedWallClock : IClock
    {
        private readonly ManualClock truth;
        private readonly long origin;
        public long OffsetMs;
        public double Rate = 1.0;
        public long StepMs;

        public SkewedWallClock(ManualClock truth)
        {
            this.truth = truth;
            origin = truth.NowMs;
        }

        public long NowMs => origin + (long)((truth.NowMs - origin) * Rate) + OffsetMs + StepMs;
    }

    /// <summary>A node's MONOTONIC clock: it runs at its own rate (a crystal that is a little fast or slow) and never steps or goes back.</summary>
    public sealed class SkewedMonotonicClock : IMonotonicClock
    {
        private readonly ManualClock truth;
        private readonly long origin;
        public double Rate = 1.0;

        public SkewedMonotonicClock(ManualClock truth)
        {
            this.truth = truth;
            origin = truth.NowMs;
        }

        public long NowMs => 3_600_000 + (long)((truth.NowMs - origin) * Rate);
    }

    public enum ChaosSkew
    {
        /// <summary>Every node's clocks are exactly the truth.</summary>
        None,
        /// <summary>Wall clocks are minutes off and step; monotonic clocks are exact: nothing a node or the hub decides may change (DESIGN2 INV-8).</summary>
        WallOnly,
        /// <summary>Wall clocks off and stepping, monotonic clocks up to 1% fast or slow (the margin the freeze threshold keeps).</summary>
        Full,
    }

    /// <summary>
    /// A randomized simulation of everything that can go wrong at once, checked against the promises of the persistence layer:
    /// characters log in and out on several servers, trade items, drop them on the ground, sell them to a vendor, keep them in a chest and take them back, are handed between servers (some of them by REDIRECT,
    /// with the player leaving the source at once); servers crash and restart; leases run out while a server is stalled; the database fails before or after commits, or is down for a while; every server's clocks are
    /// skewed (wall offset, steps, a monotonic rate) while the hub stamps the truth.
    /// <para>Items only MOVE. After EVERY step: records + world sinks (ground, vendor stock, chest) + the escrow of value moves whose outcome is unknown (+ what a crash is allowed to lose in escrow) add up to the same total
    /// (nothing duplicated); no character has two sessions that are Active and not doubtful, and one that is holds the live lease at the hub's time; epochs and versions never go back; whatever the database acknowledged
    /// is what it holds; an effect (a spawned ground item, a deposit) is released only after the commit that removed its value from the source record is stored.</para>
    /// <para>Everything is deterministic per seed; a failure prints the seed and the recent trace.</para>
    /// </summary>
    public abstract class ChaosTests
    {
        private const int CharacterCount = 8;
        private const int ItemsEach = 10;

        protected abstract ICharacterDatabase CreateDatabase();
        protected virtual void Cleanup() { }
        protected virtual int Steps => 2500;

        private sealed class Slot
        {
            public CharacterRecord Character;
            public LiveCharacter Session;
            public int Server = -1;
            public int Items;
            /// <summary>A hand-off whose destination has not answered yet.</summary>
            public TransferTicket Handoff;
            public int HandoffTo = -1;
            public long HandoffGeneration;
            public string Tid = "", Hash = "";
            public bool Parked, Redeemed, Aborted;
        }

        private sealed class PendingMove
        {
            public Slot Slot;
            public bool IsTake;
            public int K, Pre, Server;
            public CommitBarrier Barrier;
            public string Id;
        }

        private ManualClock clock;
        private ICharacterDatabase inner;
        private FlakyDatabase db;
        private HubClockDatabase hub;
        private Random rnd;
        private PersistenceOptions options;
        private SessionManager[] servers;
        private SkewedWallClock[] walls;
        private SkewedMonotonicClock[] monos;
        private Slot[] slots;
        private AccountRecord account;
        private readonly long[] maxEpoch = new long[CharacterCount];
        private readonly long[] maxVersion = new long[CharacterCount];
        private readonly long[] sinks = new long[3];
        private readonly List<PendingMove> pending = new List<PendingMove>();
        private long lostToCrash;
        private double faultRate;
        private int downFor;
        private string trace;
        private int seedNow;
        private ChaosSkew skew = ChaosSkew.Full;
        private SessionMutations sessionMutants;
        private bool forwardNodeClock, dropGenerationCheck;
        private int stats_drops, stats_takes, stats_tradeValue, stats_redirects, stats_parked, stats_unknownMoves;
        private readonly List<string> log = new List<string>();
        private static readonly string[] SinkNames = { "ground", "vendor", "chest" };

        /// <summary>A session whose character was taken over by another server while its own server stalled: it does not know yet.</summary>
        private sealed class Zombie
        {
            public SessionManager Server;
            public LiveCharacter Session;
            public int StaleItems;
            public Slot Slot;
        }

        private readonly List<Zombie> zombies = new List<Zombie>();

        [TearDown]
        public void TearDown()
        {
            if (inner != null)
                inner.Dispose();
            Cleanup();
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void NoItemIsEverDuplicatedOrLost(int seed)
        {
            Run(seed, Steps);
        }

        [TestCase(11)]
        [TestCase(12)]
        public void TheOutcomesDoNotDependOnTheNodesWallClocks_Metamorphic(int seed)
        {
            // INV-8: wall clocks that are minutes off and step cannot change anything: the hub stamps its own time and a node's intervals are monotonic
            skew = ChaosSkew.None;
            string plain = Run(seed, Math.Min(Steps, 500));
            TearDown();
            skew = ChaosSkew.WallOnly;
            string skewed = Run(seed, Math.Min(Steps, 500));
            if (plain != skewed)
            {
                string[] a = plain.Split('|'), b = skewed.Split('|');
                int at = 0;
                while (at < a.Length && at < b.Length && a[at] == b[at])
                    at++;
                Expect.Fail($"seed {seed}: the trace of the run changed because of the nodes' wall clocks, first at entry {at}: '{(at < a.Length ? a[at] : "<end>")}' without skew, '{(at < b.Length ? b[at] : "<end>")}' with skew (before: {(at > 0 ? a[at - 1] : "-")})");
            }
        }

        /// <summary>Many seeds in one test (cheap on the in-memory provider); the failing seed is in the message.</summary>
        protected void RunSeeds(int firstSeed, int count, int steps)
        {
            for (int seed = firstSeed; seed < firstSeed + count; seed++)
            {
                try
                {
                    Run(seed, steps);
                }
                finally
                {
                    TearDown();
                }
            }
        }

        /// <summary>Runs one mutant over several seeds; true when some seed's invariants failed (the mutant was caught).</summary>
        protected bool MutantIsCaught(Action arm, int firstSeed, int seeds, out string caughtBy)
        {
            caughtBy = "";
            for (int seed = firstSeed; seed < firstSeed + seeds; seed++)
            {
                arm();
                try
                {
                    Run(seed, Math.Min(Steps, 600));
                }
                catch (ChaosViolation e)
                {
                    caughtBy = "seed " + seed + ": " + e.Message.Split('\n')[0];
                    return true;
                }
                finally
                {
                    TearDown();
                    forwardNodeClock = false;
                    dropGenerationCheck = false;
                    sessionMutants = SessionMutations.None;
                    skew = ChaosSkew.Full;
                }
            }
            return false;
        }

        protected void ArmForwardNodeClock() { forwardNodeClock = true; skew = ChaosSkew.Full; }
        protected void ArmDropGenerationCheck() { dropGenerationCheck = true; }
        protected void ArmCloseAbortsParkedRedirect() { sessionMutants = SessionMutations.CloseAbortsParkedRedirect; }

        private string Run(int seed, int steps)
        {
            seedNow = seed;
            rnd = new Random(seed);
            Array.Clear(maxEpoch, 0, maxEpoch.Length);
            Array.Clear(maxVersion, 0, maxVersion.Length);
            Array.Clear(sinks, 0, sinks.Length);
            pending.Clear();
            lostToCrash = 0;
            log.Clear();
            zombies.Clear();
            faultRate = 0;
            downFor = 0;
            clock = new ManualClock();
            inner = CreateDatabase();
            hub = new HubClockDatabase(inner, clock) { ForwardNodeClock = forwardNodeClock, DropGenerationCheck = dropGenerationCheck };
            db = new FlakyDatabase(hub);
            if (Environment.GetEnvironmentVariable("SM_CHAOS_DEBUG") == "1")
                hub.Spy = text => log.Add("   " + text);
            options = new PersistenceOptions { LeaseTtlMs = 20_000, RenewIntervalMs = 5_000, RetryIntervalMs = 1_000, TransferTtlMs = 15_000, RedirectTtlMs = 12_000, ParkedGraceMs = 3_000 };
            account = inner.CreateAccount("chaos", "hash", clock.NowMs).Value;
            slots = new Slot[CharacterCount];
            for (int i = 0; i < slots.Length; i++)
            {
                CharacterRecord c = inner.CreateCharacter(account.Id, "Hero" + i, new Dictionary<string, string> { { "inv", ItemsEach.ToString() } }, 0, clock.NowMs).Value;
                slots[i] = new Slot { Character = c };
            }
            servers = new SessionManager[3];
            walls = new SkewedWallClock[3];
            monos = new SkewedMonotonicClock[3];
            for (int i = 0; i < servers.Length; i++)
                servers[i] = NewServer(i);

            db.Decide = op =>
            {
                if (faultRate <= 0 || rnd.NextDouble() >= faultRate)
                    return FlakyDatabase.Fault.None;
                bool write = op == "Save" || op == "SaveMany" || op == "Release" || op == "BeginTransfer" || op == "AcceptTransfer" || op == "AbortTransfer" || op == "AcquireLease" || op == "RenewLease";
                return write && rnd.Next(2) == 0 ? FlakyDatabase.Fault.After : FlakyDatabase.Fault.Before;
            };

            for (int step = 0; step < steps; step++)
            {
                if (step % 250 == 0)
                    faultRate = new[] { 0.0, 0.0, 0.05, 0.2 }[rnd.Next(4)];
                if (downFor > 0 && --downFor == 0)
                    db.Down = false;
                Step(step);
                if (Environment.GetEnvironmentVariable("SM_CHAOS_DEBUG") == "1")
                    foreach (Slot sl in slots)
                        if (sl.Session != null && sl.Session.State == SessionState.Active && sl.Items != StoredItems(sl))
                            log.Add($"   [debug] {sl.Character.Name} memory {sl.Items} stored {StoredItems(sl)} group={sl.Session.HasUnsettledTrade}");
                Check(step);
            }

            // ---- calm: the database is fine again; everything pending must settle
            faultRate = 0;
            db.Down = false;
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(options.RetryIntervalMs * 3 + 1);
                foreach (SessionManager s in servers)
                    s.Pump();
                ResolveHandoffs(true);
                Check(-2);
            }
            Expect.AreEqual(0, pending.Count, Where("every value move was decided once the database was back", ""));
            foreach (Slot slot in slots)
                if (slot.Session != null && slot.Session.State == SessionState.Active)
                {
                    SaveOutcome r = servers[slot.Server].Close(slot.Session, Inv(slot.Items));
                    Expect.IsTrue(r.IsOk || slot.Session.State == SessionState.Lost, Where("final close", r.Message));
                }
            for (int i = 0; i < 60; i++)
            {
                clock.Advance(options.RetryIntervalMs * 3 + 1);
                foreach (SessionManager s in servers)
                    s.Pump();
            }
            Check(-1);
            long stored = 0;
            foreach (Slot slot in slots)
                stored += StoredItems(slot);
            Expect.AreEqual(CharacterCount * ItemsEach, stored + sinks.Sum() + lostToCrash, Where("final total", ""));
            return string.Join("|", log);
        }

        private SessionManager NewServer(int index)
        {
            // a server that starts while the database is failing cannot register itself: it waits until the database answers
            bool wasDown = db.Down;
            double wasRate = faultRate;
            db.Down = false;
            faultRate = 0;
            var wall = new SkewedWallClock(clock);
            var mono = new SkewedMonotonicClock(clock);
            // the same draws in every skew mode, so that the runs of one seed make the same choices (INV-8 compares their traces)
            int offset = rnd.Next(-600_000, 600_000), step = rnd.Next(-60_000, 60_000);
            double wallRate = 1.0 + (rnd.NextDouble() - 0.5) * 0.02, monoRate = 1.0 + (rnd.NextDouble() - 0.5) * 0.02;   // within +-1%: the margin the freeze threshold leaves
            if (skew != ChaosSkew.None)
            {
                wall.OffsetMs = offset;
                wall.StepMs = step;
            }
            if (skew == ChaosSkew.Full)
            {
                wall.Rate = wallRate;
                mono.Rate = monoRate;
            }
            walls[index] = wall;
            monos[index] = mono;
            SessionManager s;
            try
            {
                s = new SessionManager(db, "server-" + index, wall, options, mono) { Mutations = sessionMutants };
            }
            finally
            {
                db.Down = wasDown;
                faultRate = wasRate;
            }
            s.SessionLost += session =>
            {
                foreach (Slot slot in slots)
                    if (ReferenceEquals(slot.Session, session))
                    {
                        slot.Session = null;
                        slot.Server = -1;
                    }
            };
            return s;
        }

        private static Dictionary<string, string> Inv(int n) => new Dictionary<string, string> { { "inv", n.ToString(CultureInfo.InvariantCulture) } };

        private int StoredItems(Slot slot) => int.Parse(inner.GetCharacter(slot.Character.Id).Section("inv"), CultureInfo.InvariantCulture);

        private string Where(string what, string extra) => $"[{GetType().Name}] seed {seedNow}: {what} {extra}\n  last step: {trace}\n  recent: {string.Join(" | ", log.GetRange(Math.Max(0, log.Count - 12), Math.Min(12, log.Count)))}";

        private void Trace(string text)
        {
            trace = text;
            log.Add(text);
        }

        // ------------------------------------------------------------------ one step
        private void Step(int step)
        {
            int roll = rnd.Next(100);
            if (roll < 14) Login();
            else if (roll < 28) Autosave();
            else if (roll < 36) Trade();
            else if (roll < 44) TradeValue();
            else if (roll < 58) SinkMove();
            else if (roll < 66) Handoff();
            else if (roll < 72) Logout();
            else if (roll < 78) ResolveHandoffs(false);
            else if (roll < 86) { clock.Advance(rnd.Next(100, 3000)); PumpAll(); Trace("pump"); }
            else if (roll < 89) StallLongerThanLease();
            else if (roll < 91) Takeover();
            else if (roll < 92) ZombieActs();
            else if (roll < 94) Crash();
            else if (roll < 95) { db.Down = true; downFor = rnd.Next(2, 12); Trace("db down for " + downFor); }
            else if (roll < 96) SkewStep();
            else if (roll < 98) RestartADestination();
            else Trace("idle");
        }

        private void SkewStep()
        {
            int i = rnd.Next(servers.Length);
            int by = rnd.Next(-300_000, 300_000);
            if (skew != ChaosSkew.None)
                walls[i].StepMs += by;
            Trace("wall clock of server-" + i + " stepped");
        }

        private void PumpAll()
        {
            foreach (SessionManager s in servers)
                s.Pump();
        }

        private Slot PickOnline(Func<Slot, bool> filter = null)
        {
            var list = new List<Slot>();
            foreach (Slot s in slots)
                if (s.Session != null && s.Session.State == SessionState.Active && s.Handoff == null && (filter == null || filter(s)))
                    list.Add(s);
            return list.Count == 0 ? null : list[rnd.Next(list.Count)];
        }

        private bool HasPending(Slot slot) => pending.Exists(p => ReferenceEquals(p.Slot, slot) && p.Barrier.IsWaiting);

        private void Login()
        {
            var offline = new List<Slot>();
            foreach (Slot s in slots)
                if (s.Session == null && s.Handoff == null)
                    offline.Add(s);
            if (offline.Count == 0)
                return;
            Slot slot = offline[rnd.Next(offline.Count)];
            int server = rnd.Next(servers.Length);
            OpenResult r = servers[server].Open(account.Id, slot.Character.Id, rnd.Next(2) == 0 ? RealmIds.City : RealmIds.World);
            Trace($"login {slot.Character.Name} on {server}: {r.Status}");
            if (!r.IsOk)
                return;
            slot.Session = r.Session;
            slot.Server = server;
            slot.Items = int.Parse(r.Record.Section("inv"), CultureInfo.InvariantCulture);
            Expect.AreEqual(StoredItems(slot), slot.Items, Where("a character opens with what was stored", ""));
        }

        private void Autosave()
        {
            Slot slot = PickOnline();
            if (slot == null)
                return;
            SaveOutcome r = servers[slot.Server].Save(slot.Session, Inv(slot.Items));
            Trace($"autosave {slot.Character.Name} ({slot.Items}): {r.Status}");
            if (r.IsOk && !HasPending(slot))
                Expect.AreEqual(slot.Items, StoredItems(slot), Where("an acknowledged save is stored", slot.Character.Name));
            if (HasPending(slot) && r.IsOk && r.Wrote)
                Expect.Fail(Where("a capture was written while a value move of the character was in escrow", slot.Character.Name));
        }

        private void Trade()
        {
            Slot a = PickOnline(s => !HasPending(s));
            if (a == null)
                return;
            Slot b = PickOnline(s => s != a && s.Server == a.Server && !HasPending(s));
            if (b == null)
                return;
            SessionManager server = servers[a.Server];
            // the contract of a trade: settle first; trade only on a clean, active pair
            if (!server.Settle(a.Session, out _) || !server.Settle(b.Session, out _))
            {
                Trace($"trade {a.Character.Name}<->{b.Character.Name} refused: not settled");
                return;
            }
            int k = rnd.Next(1, 4);
            if (a.Items < k)
                return;
            a.Items -= k;
            b.Items += k;
            SaveOutcome r = server.SaveTogether(new[]
            {
                new SessionManager.Part { Session = a.Session, Sections = Inv(a.Items) },
                new SessionManager.Part { Session = b.Session, Sections = Inv(b.Items) },
            });
            Trace($"trade {a.Character.Name}->{b.Character.Name} x{k}: {r.Status}");
            if (r.IsOk)
            {
                Expect.AreEqual(a.Items, StoredItems(a), Where("a stored trade, giver", ""));
                Expect.AreEqual(b.Items, StoredItems(b), Where("a stored trade, taker", ""));
            }
            // not stored yet (database failing) -> they stay in memory with the trade pending; failed for good -> both were lost (the handler dropped them)
        }

        /// <summary>A trade that follows the effect-after-ack rule: the partner is told only after the commit; a failed commit reverts the exchange.</summary>
        private void TradeValue()
        {
            Slot a = PickOnline(s => !HasPending(s));
            if (a == null)
                return;
            Slot b = PickOnline(s => s != a && s.Server == a.Server && !HasPending(s));
            if (b == null)
                return;
            SessionManager server = servers[a.Server];
            if (ValueMoveGuard.Check(server, a.Session, b.Session) != null)
            {
                Trace($"valuetrade {a.Character.Name}<->{b.Character.Name} refused by the guard");
                return;
            }
            int k = rnd.Next(1, 4);
            if (a.Items < k)
                return;
            int ai = a.Items, bi = b.Items;
            a.Items -= k;
            b.Items += k;
            stats_tradeValue++;
            bool announced = false;
            ValueMoveResult r = ValueMove.Run(server, new[]
            {
                new SessionManager.Part { Session = a.Session, Sections = Inv(a.Items) },
                new SessionManager.Part { Session = b.Session, Sections = Inv(b.Items) },
            }, k, release: () =>
            {
                announced = true;
                if (a.Session != null && a.Session.State != SessionState.Lost && StoredItems(a) != ai - k)
                    Expect.Fail(Where("the trade was announced before it was stored", ""));
            }, revert: () => { a.Items = ai; b.Items = bi; }, deadlineMs: 0, unknowable: () => { });
            Trace($"valuetrade {a.Character.Name}->{b.Character.Name} x{k}: {r.Status}");
            if (r.Status == ValueMoveStatus.Unknown)
            {
                stats_unknownMoves++;
                // memory is exchanged, the announcement waits: when it is decided the barrier acts. The books need nothing (a record-to-record move keeps the stored total either way).
                var m = new PendingMove { Slot = a, K = 0, Pre = ai, Server = a.Server, Barrier = r.Barrier, Id = r.Barrier.Id };
                pending.Add(m);
            }
            else if (r.IsCommitted)
            {
                Expect.IsTrue(announced, Where("a committed trade is announced", ""));
                Expect.AreEqual(a.Items, StoredItems(a), Where("a committed trade, giver", ""));
                Expect.AreEqual(b.Items, StoredItems(b), Where("a committed trade, taker", ""));
            }
            else
            {
                Expect.IsFalse(announced, Where("a trade that was not committed is not announced", ""));
                Expect.AreEqual(ai, a.Items, Where("the exchange was reverted", ""));
            }
        }

        /// <summary>
        /// A drop / sale / deposit (an item leaves the record for a sink; the sink receives it only after the acknowledgement) or a pickup / purchase / withdrawal (the sink item is reserved, the inventory-add is committed,
        /// the reservation is consumed after the acknowledgement; a failed commit gives it back).
        /// </summary>
        private void SinkMove()
        {
            Slot a = PickOnline(s => !HasPending(s));
            if (a == null)
                return;
            int sink = rnd.Next(3);
            bool take = sinks[sink] > 0 && rnd.Next(2) == 0;
            SessionManager server = servers[a.Server];
            if (ValueMoveGuard.Check(server, a.Session) != null)
            {
                Trace($"{(take ? "take" : "drop")} {a.Character.Name} refused by the guard");
                return;
            }
            int k = take ? (int)Math.Min(sinks[sink], rnd.Next(1, 3)) : rnd.Next(1, 3);
            if (!take && a.Items < k)
                return;
            int pre = StoredItems(a);
            int mem = a.Items;
            if (take)
            {
                sinks[sink] -= k;     // reserve the world item
                a.Items += k;
                stats_takes++;
            }
            else
            {
                a.Items -= k;         // the item is in escrow: in no record, not yet in the sink
                stats_drops++;
            }
            var move = new PendingMove { Slot = a, IsTake = take, K = k, Pre = pre, Server = a.Server };
            ValueMoveResult r = ValueMove.Run(server, new[] { new SessionManager.Part { Session = a.Session, Sections = Inv(a.Items) } }, k,
                release: () =>
                {
                    int now = StoredItems(a);
                    if (a.Session != null && a.Session.State != SessionState.Lost)
                    {
                        if (!take && now != pre - k)
                            Expect.Fail(Where($"the {SinkNames[sink]} received an item before the commit that removed it was stored (stored {now}, was {pre})", ""));
                        if (take && now != pre + k)
                            Expect.Fail(Where($"a world item was destroyed before the commit that added it to the inventory was stored (stored {now}, was {pre})", ""));
                    }
                    if (!take)
                        sinks[sink] += k;     // spawn the ground item / stock the vendor / fill the chest
                    // take: the reservation is consumed
                },
                revert: () =>
                {
                    if (take) sinks[sink] += k;   // the reservation goes back
                    a.Items = mem;
                },
                deadlineMs: 0,
                unknowable: () =>
                {
                    // the character was taken from this server and written since: nothing can be known. The safe direction: a dropped item is NOT spawned, a reserved world item is NOT given back (never duplicated; at worst lost).
                    lostToCrash += EscrowContribution(move);
                    pending.Remove(move);
                });
            Trace($"{(take ? "take" : "drop")} {SinkNames[sink]} {a.Character.Name} x{k}: {r.Status}");
            if (r.Status == ValueMoveStatus.Unknown)
            {
                stats_unknownMoves++;
                move.Barrier = r.Barrier;
                move.Id = r.Barrier.Id;
                pending.Add(move);
            }
            else if (r.IsCommitted)
                Expect.AreEqual(a.Items, StoredItems(a), Where("a committed move is stored", ""));
            else
            {
                Expect.AreEqual(mem, a.Items, Where("a refused move was reverted", ""));
                Expect.AreEqual(pre, StoredItems(a), Where("a refused move stored nothing", ""));
            }
        }

        /// <summary>How many items a pending move holds that are in no record and no sink right now.</summary>
        private long EscrowContribution(PendingMove m)
        {
            int stored = StoredItems(m.Slot);
            if (m.K == 0)
                return 0;
            return m.IsTake ? (stored == m.Pre + m.K ? 0 : m.K) : (stored == m.Pre - m.K ? m.K : 0);
        }

        private void Handoff()
        {
            Slot slot = PickOnline(s => !HasPending(s));
            if (slot == null)
                return;
            int to = (slot.Server + 1 + rnd.Next(servers.Length - 1)) % servers.Length;
            bool hubTicket = rnd.Next(2) == 0;
            string tid = Ids.New();
            string hash = RedirectSecret.Hash(tid, System.Text.Encoding.UTF8.GetBytes("secret-" + tid));
            string realm = RealmIds.Dungeon(rnd.Next(5).ToString());
            TransferOutcome r = hubTicket
                ? servers[slot.Server].BeginRedirect(slot.Session, "server-" + to, realm, Inv(slot.Items), servers[to].Generation, new TransferProtection(tid, hash))
                : servers[slot.Server].BeginTransfer(slot.Session, realm, Inv(slot.Items), "server-" + to);
            Trace($"handoff {slot.Character.Name} {slot.Server}->{to}{(hubTicket ? " (protected)" : "")}: {r.Status}");
            if (r.IsOk)
            {
                Expect.AreEqual(slot.Items, StoredItems(slot), Where("a hand-off stores the final state", ""));
                slot.Handoff = r.Ticket;
                slot.HandoffTo = to;
                slot.HandoffGeneration = servers[to].Generation;
                slot.Tid = hubTicket ? tid : "";
                slot.Hash = hubTicket ? hash : "";
                slot.Redeemed = false;
                slot.Aborted = false;
                slot.Parked = false;
                stats_redirects++;
                if (rnd.Next(2) == 0)
                {
                    // the player leaves the source to reconnect to the destination: THAT is the redirect (a stale capture must be ignored)
                    SaveOutcome closed = servers[slot.Server].Close(slot.Session, Inv(slot.Items + 100));
                    Trace($"the player of {slot.Character.Name} leaves the source: {closed.Status} {slot.Session.State}");
                    if (slot.Session.State == SessionState.Parked)
                    {
                        slot.Parked = true;
                        stats_parked++;
                    }
                    Expect.AreEqual(slot.Items, StoredItems(slot), Where("the departure of the player wrote nothing over the hand-off's state", ""));
                }
            }
            else if (slot.Session != null && slot.Session.State == SessionState.InTransit)
            {
                // an unanswered begin that turned out stored: the session knows when asked; resolve below
                slot.Handoff = null;
            }
        }

        private void ResolveHandoffs(bool mustFinish)
        {
            foreach (Slot slot in slots)
            {
                // the session-lost callback may clear the slot while an operation runs: work on copies
                LiveCharacter session = slot.Session;
                int server = slot.Server;
                TransferTicket ticket = slot.Handoff;
                int to = slot.HandoffTo;
                if (session == null)
                    continue;
                if (ticket == null && session.State == SessionState.InTransit)
                {
                    // the begin was unanswered but stored: the source can still take the character back
                    TransferOutcome back = servers[server].AbortTransfer(session);
                    Trace($"abort unknown handoff {slot.Character.Name}: {back.Status}");
                    continue;
                }
                if (ticket == null)
                    continue;
                if (!mustFinish && rnd.Next(3) == 0)
                    continue;
                bool abort = !mustFinish && rnd.Next(4) == 0;
                if (abort)
                {
                    slot.Aborted = true;   // from now on the ticket may be void (the abort may execute although its answer is lost)
                    TransferResolveResult back = servers[server].TransferResolved(ticket.TransferId, TransferResolution.Aborted);
                    Trace($"abort handoff {slot.Character.Name}: {back.Status}");
                    if (back.IsOk || session.State == SessionState.Lost || session.State == SessionState.Closed)
                    {
                        slot.Handoff = null;
                        if (slot.Parked) { slot.Session = null; slot.Server = -1; slot.Parked = false; }
                    }
                    continue;
                }
                // the hub redeems a protected ticket for the incarnation it was made for, then the destination accepts it
                if (slot.Tid.Length > 0 && !slot.Redeemed)
                {
                    DbResult<RedeemGrant> red = ((IHubDatabase)inner).RedeemTransfer(slot.Tid, slot.Hash, new HostRef("server-" + to, slot.HandoffGeneration, ticket.ToRealm), "channel-" + slot.Tid, clock.NowMs);
                    slot.Redeemed = red.IsOk;
                }
                OpenResult accepted = servers[to].Accept(account.Id, slot.Character.Id, ticket.TransferId, ticket.ToRealm, slot.Tid.Length > 0 && slot.Redeemed ? slot.Hash : "");
                Trace($"accept {slot.Character.Name} on {to}: {accepted.Status}");
                if (accepted.IsOk)
                {
                    if (slot.Tid.Length > 0)
                        Expect.AreEqual(slot.HandoffGeneration, servers[to].Generation, Where("a ticket made for one incarnation of the destination was accepted by another", slot.Character.Name));
                    if (session.State == SessionState.Parked)
                        servers[server].TransferResolved(ticket.TransferId, TransferResolution.Accepted);
                    else
                        servers[server].Detach(session);
                    slot.Session = accepted.Session;
                    slot.Server = to;
                    slot.Handoff = null;
                    slot.Parked = false;
                    slot.Items = int.Parse(accepted.Record.Section("inv"), CultureInfo.InvariantCulture);
                    Expect.AreEqual(StoredItems(slot), slot.Items, Where("the destination loads what the source committed", ""));
                }
                else
                {
                    bool gone = accepted.Status == DbStatus.Expired || accepted.Status == DbStatus.NotFound || accepted.Status == DbStatus.Fenced;
                    // the redirect of a player who left must be acceptable for as long as its ticket lives, by the incarnation it names
                    bool shouldHaveWorked = slot.Parked && !slot.Aborted && ticket.ExpiresMs > clock.NowMs + 1_000 && servers[to].Generation == slot.HandoffGeneration
                                            && (slot.Tid.Length == 0 || slot.Redeemed) && session.State == SessionState.Parked;
                    if (shouldHaveWorked && (accepted.Status == DbStatus.NotFound || accepted.Status == DbStatus.Fenced))
                        Expect.Fail(Where("a parked redirect was refused before its ticket expired (" + accepted.Status + ": " + accepted.Message + ")", slot.Character.Name));
                    if (gone || accepted.Status == DbStatus.Denied)
                    {
                        // the ticket is gone: the source's session is only a leftover now
                        slot.Handoff = null;
                        TransferResolveResult back = servers[server].TransferResolved(ticket.TransferId, TransferResolution.Aborted);
                        Trace($"ticket gone for {slot.Character.Name}: abort {back.Status}");
                        if (slot.Parked && (back.IsOk || session.State == SessionState.Closed || session.State == SessionState.Lost))
                        {
                            slot.Session = null;
                            slot.Server = -1;
                            slot.Parked = false;
                        }
                    }
                }
            }
        }

        private void Logout()
        {
            Slot slot = PickOnline();
            if (slot == null)
                return;
            LiveCharacter leaving = slot.Session;
            SaveOutcome r = servers[slot.Server].Close(leaving, Inv(slot.Items));
            Trace($"logout {slot.Character.Name}: {r.Status}");
            if (r.IsOk)
            {
                if (!HasPending(slot))
                    Expect.AreEqual(slot.Items, StoredItems(slot), Where("a stored logout", ""));
                slot.Session = null;
                slot.Server = -1;
            }
            else if (leaving.State == SessionState.Closing)
            {
                // still being stored: the player is gone either way (the server keeps trying)
                slot.Session = null;
                slot.Server = -1;
            }
        }

        private void StallLongerThanLease()
        {
            // one server hangs for longer than a lease lives: its idle characters can be taken over
            clock.Advance(options.LeaseTtlMs + rnd.Next(1000, 5000));
            Trace("stall");
        }

        /// <summary>
        /// The character of a live session is taken by another server (its own server stalled past the lease): the old session becomes a zombie
        /// that may still try to write.
        /// </summary>
        private void Takeover()
        {
            Slot slot = PickOnline(s => !HasPending(s));
            if (slot == null)
                return;
            int to = (slot.Server + 1 + rnd.Next(servers.Length - 1)) % servers.Length;
            LiveCharacter old = slot.Session;
            int oldServer = slot.Server;
            int oldItems = slot.Items;
            OpenResult r = servers[to].Open(account.Id, slot.Character.Id, RealmIds.City);
            Trace($"takeover {slot.Character.Name} {oldServer}->{to}: {r.Status}");
            if (!r.IsOk)
                return;
            var zombie = new Zombie { Server = servers[oldServer], Session = old, StaleItems = oldItems, Slot = slot };
            zombies.Add(zombie);
            slot.Session = r.Session;
            slot.Server = to;
            slot.Items = int.Parse(r.Record.Section("inv"), CultureInfo.InvariantCulture);
            slot.Handoff = null;
            Expect.AreEqual(StoredItems(slot), slot.Items, Where("a takeover loads what was stored", ""));
            // very often the old server wakes up right away, before the new session has saved anything (the stored versions still match)
            if (rnd.Next(10) < 6)
                ZombieAct(zombie);
        }

        private void ZombieActs()
        {
            zombies.RemoveAll(z => z.Session.State == SessionState.Lost || z.Session.State == SessionState.Closed);
            if (zombies.Count == 0)
                return;
            ZombieAct(zombies[rnd.Next(zombies.Count)]);
        }

        private void ZombieAct(Zombie z)
        {
            if (z.Session.State == SessionState.Lost || z.Session.State == SessionState.Closed)
                return;
            int before = StoredItems(z.Slot);
            long versionBefore = inner.GetCharacter(z.Slot.Character.Id).Version;
            SaveOutcome r;
            if (rnd.Next(3) == 0)
            {
                // a trade with a zombie: the partner on the same server is lost with it (a half of a trade that cannot be stored must not survive)
                Slot partner = PickOnline(p => p.Server >= 0 && servers[p.Server] == z.Server && !ReferenceEquals(p.Session, z.Session) && !HasPending(p));
                if (partner == null)
                    return;
                r = z.Server.SaveTogether(new[]
                {
                    new SessionManager.Part { Session = z.Session, Sections = Inv(z.StaleItems + 1) },
                    new SessionManager.Part { Session = partner.Session, Sections = Inv(partner.Items) },
                });
                Trace($"zombie trade {z.Session.Name}: {r.Status}");
            }
            else
            {
                r = z.Server.Save(z.Session, Inv(z.StaleItems + rnd.Next(1, 4)));
                Trace($"zombie save {z.Session.Name}: {r.Status}");
            }
            Expect.IsFalse(r.IsOk, Where("a session that lost its character cannot write", z.Session.Name));
            Expect.AreEqual(before, StoredItems(z.Slot), Where("a zombie wrote nothing", z.Session.Name));
            Expect.AreEqual(versionBefore, inner.GetCharacter(z.Slot.Character.Id).Version, Where("a zombie changed no version", z.Session.Name));
        }

        /// <summary>The destination of a hub-protected hand-off restarts before it accepted: the generation in the ticket must refuse the new incarnation.</summary>
        private void RestartADestination()
        {
            var waiting = slots.Where(sl => sl.Handoff != null && sl.Tid.Length > 0).ToList();
            if (waiting.Count == 0)
            {
                Trace("idle");
                return;
            }
            Crash(waiting[rnd.Next(waiting.Count)].HandoffTo);
            ResolveHandoffs(true);   // the new incarnation is asked to take the old incarnation's tickets right away (they would soon run out)
        }

        private void Crash() => Crash(rnd.Next(servers.Length));

        private void Crash(int i)
        {
            SessionManager old = servers[i];
            // the value moves in escrow in the dead process: a drop that was stored but never released is lost (never duplicated), a reserved world item that was never stored is lost with it
            foreach (PendingMove m in pending.Where(p => p.Server == i).ToList())
            {
                lostToCrash += EscrowContribution(m);
                pending.Remove(m);
            }
            servers[i] = NewServer(i);
            foreach (Slot slot in slots)
                if (slot.Server == i)
                {
                    slot.Session = null;
                    slot.Server = -1;
                    slot.Handoff = null;
                    slot.Parked = false;
                }
            zombies.RemoveAll(z => ReferenceEquals(z.Server, old));
            Trace("crash server-" + i);
        }

        // ------------------------------------------------------------------ invariants
        private void Check(int step)
        {
            pending.RemoveAll(m => !m.Barrier.IsWaiting);
            long total = 0;
            for (int i = 0; i < slots.Length; i++)
            {
                CharacterRecord c = inner.GetCharacter(slots[i].Character.Id);
                total += int.Parse(c.Section("inv"), CultureInfo.InvariantCulture);
                Expect.GreaterOrEqual(c.Epoch, maxEpoch[i], Where("epochs never go back", c.Name));
                Expect.GreaterOrEqual(c.Version, maxVersion[i], Where("versions never go back", c.Name));
                maxEpoch[i] = c.Epoch;
                maxVersion[i] = c.Version;

                // INV-1 under skewed clocks: sessions that are Active AND not doubtful - the only ones the game keeps playing - are at most one per character, and one that exists holds the lease that is live at the hub's time
                int playing = 0;
                foreach (SessionManager m in servers)
                {
                    LiveCharacter s = m.Find(c.Id);
                    if (s == null || s.State != SessionState.Active || m.IsAuthorityDoubtful(s))
                        continue;
                    playing++;
                    bool holds = c.Lease != null && s.Token.Epoch == c.Lease.Epoch && s.Token.Host.Same(c.Lease.Host) && c.Lease.State == LeaseState.Active && c.Lease.ExpiresMs > clock.NowMs;
                    Expect.IsTrue(holds, Where("a session that is Active and not doubtful must hold the live lease at the hub's time (skewed clocks)", c.Name + " lease " + c.Lease + " expires " + (c.Lease != null ? c.Lease.ExpiresMs - clock.NowMs : 0) + " ms from now"));
                }
                Expect.LessOrEqual(playing, 1, Where("at most one session per character is Active and not doubtful", c.Name));
            }
            long escrow = 0;
            foreach (PendingMove m in pending)
                escrow += EscrowContribution(m);
            Expect.AreEqual(CharacterCount * ItemsEach, total + sinks.Sum() + escrow + lostToCrash,
                Where($"items are conserved over records + sinks + escrow (step {step}): records {total} ground/vendor/chest {string.Join("/", sinks)} escrow {escrow} lost-in-crash {lostToCrash}", ""));
        }
    }

    public class MemoryChaosTests : ChaosTests
    {
        protected override ICharacterDatabase CreateDatabase() => LocalFileDatabase.OpenInMemory();

        [Test]
        public void NoItemIsEverDuplicatedOrLost_ManySeeds()
        {
            int extra;
            RunSeeds(100, int.TryParse(Environment.GetEnvironmentVariable("SM_CHAOS_SEEDS"), out extra) && extra > 0 ? extra : 300, 1500);   // SM_CHAOS_SEEDS widens the sweep
        }

        // ---- mutation tests: each mutant re-introduces ONE known defect; the simulation's invariants must notice it (the named test passes only when they do)
        [Test]
        public void Mutant_TheHubForwardingTheNodeClock_IsCaught()
        {
            Assert.IsTrue(MutantIsCaught(ArmForwardNodeClock, 1, 12, out string by), "no seed caught a hub that believes the node's clock: the skew invariants are too weak");
            TestContext.WriteLine("caught by " + by);
        }

        [Test]
        public void Mutant_DroppingTheToGenerationCheck_IsCaught()
        {
            Assert.IsTrue(MutantIsCaught(ArmDropGenerationCheck, 1, 60, out string by), "no seed caught an AcceptTransfer without the destination-generation check");
            TestContext.WriteLine("caught by " + by);
        }

        [Test]
        public void Mutant_CloseAbortingAParkedRedirect_IsCaught()
        {
            Assert.IsTrue(MutantIsCaught(ArmCloseAbortsParkedRedirect, 1, 12, out string by), "no seed caught a Close() that aborts a redirect in flight");
            TestContext.WriteLine("caught by " + by);
        }
    }

    public class LocalFileChaosTests : ChaosTests
    {
        private string folder;

        protected override int Steps => 1200;

        protected override ICharacterDatabase CreateDatabase()
        {
            folder = Path.Combine(Path.GetTempPath(), "sm-chaos-" + Guid.NewGuid().ToString("N"));
            return LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false, CompactAtBytes = 64 * 1024 });
        }

        protected override void Cleanup()
        {
            try { if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }
    }

    public class SqliteChaosTests : ChaosTests
    {
        private string file;

        protected override int Steps => 900;

        protected override ICharacterDatabase CreateDatabase()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver is installed.");
            file = Path.Combine(Path.GetTempPath(), "sm-chaos-" + Guid.NewGuid().ToString("N") + ".db");
            return new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file });
        }

        protected override void Cleanup()
        {
            if (file == null)
                return;
            foreach (string f in new[] { file, file + "-wal", file + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
        }
    }

    public class PostgresChaosTests : ChaosTests
    {
        protected override int Steps => 700;

        protected override ICharacterDatabase CreateDatabase()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to run the PostgreSQL tests.");
            SqlCharacterDatabase.DropAll(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection });
            return new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection });
        }
    }

    /// <summary>
    /// Several PROCESSES (separate connections) against one SQL database: the row locks must make exactly one of them win a character, and trades
    /// that touch the same characters in opposite orders must neither deadlock nor change the total.
    /// </summary>
    public abstract class SqlConcurrencyTests
    {
        protected abstract SqlOptions Options();
        protected virtual void Cleanup() { }

        private SqlCharacterDatabase Connect() => new SqlCharacterDatabase(Options());

        [TearDown]
        public void TearDown() => Cleanup();

        [Test]
        public void ManyServersRacingForOneCharacter_HaveExactlyOneWinner()
        {
            SqlOptions options = Options();
            using (SqlCharacterDatabase setup = Connect())
            {
                AccountRecord a = setup.CreateAccount("racer", "hash", 1000).Value;
                CharacterRecord c = setup.CreateCharacter(a.Id, "Prize", null, 0, 1000).Value;
                const int racers = 6;
                var dbs = new SqlCharacterDatabase[racers];
                var hosts = new HostRef[racers];
                for (int i = 0; i < racers; i++)
                {
                    dbs[i] = new SqlCharacterDatabase(options);
                    hosts[i] = new HostRef("srv-" + i, dbs[i].RegisterHost("srv-" + i, 1000), RealmIds.City);
                }
                var results = new DbStatus[racers];
                var gate = new ManualResetEventSlim(false);
                var threads = new Thread[racers];
                for (int i = 0; i < racers; i++)
                {
                    int me = i;
                    threads[i] = new Thread(() =>
                    {
                        gate.Wait();
                        results[me] = dbs[me].AcquireLease(c.Id, a.Id, hosts[me], 2000, 30_000).Status;
                    });
                    threads[i].Start();
                }
                gate.Set();
                foreach (Thread t in threads)
                    t.Join();
                int wins = 0;
                foreach (DbStatus s in results)
                    if (s == DbStatus.Ok) wins++;
                foreach (SqlCharacterDatabase d in dbs)
                    d.Dispose();
                Assert.AreEqual(1, wins, "exactly one server gets the character: " + string.Join(",", results));
                Assert.AreEqual(1, setup.GetCharacter(c.Id).Epoch);
            }
        }

        [Test]
        public void TradesInOppositeOrders_NeitherDeadlockNorChangeTheTotal()
        {
            SqlOptions options = Options();
            using (SqlCharacterDatabase setup = Connect())
            {
                AccountRecord acct = setup.CreateAccount("traders", "hash", 1000).Value;
                var ids = new List<string>();
                var tokens = new List<LeaseToken>();
                long gen = setup.RegisterHost("shared", 1000);
                var host = new HostRef("shared", gen, RealmIds.City);
                for (int i = 0; i < 3; i++)
                {
                    CharacterRecord c = setup.CreateCharacter(acct.Id, "Trader" + i, new Dictionary<string, string> { { "inv", "100" } }, 0, 1000).Value;
                    ids.Add(c.Id);
                    tokens.Add(setup.AcquireLease(c.Id, acct.Id, host, 1000, 600_000).Value.Token);
                }
                const int workers = 4, rounds = 60;
                var failures = new List<string>();
                var threads = new Thread[workers];
                for (int w = 0; w < workers; w++)
                {
                    int me = w;
                    threads[w] = new Thread(() =>
                    {
                        using (var db = new SqlCharacterDatabase(options))
                        {
                            var r = new Random(me);
                            for (int n = 0; n < rounds; n++)
                            {
                                int x = r.Next(3), y = (x + 1 + r.Next(2)) % 3;
                                bool reverse = me % 2 == 1; // opposite orders in the request
                                // re-read the versions and the amounts, then move one item x -> y; a lost race (Conflict) is retried
                                for (int attempt = 0; attempt < 50; attempt++)
                                {
                                    CharacterRecord cx = db.GetCharacter(ids[x]), cy = db.GetCharacter(ids[y]);
                                    int ax = int.Parse(cx.Section("inv")), ay = int.Parse(cy.Section("inv"));
                                    if (ax < 1) break;
                                    var ix = new SaveItem { Token = tokens[x], ExpectedVersion = cx.Version, Set = SaveSet.Of("t", new Dictionary<string, string> { { "inv", (ax - 1).ToString() } }) };
                                    var iy = new SaveItem { Token = tokens[y], ExpectedVersion = cy.Version, Set = SaveSet.Of("t", new Dictionary<string, string> { { "inv", (ay + 1).ToString() } }) };
                                    DbResult<List<long>> res = db.SaveMany(reverse ? new[] { iy, ix } : new[] { ix, iy }, 2000, 600_000);
                                    if (res.IsOk)
                                        break;
                                    if (res.Status != DbStatus.Conflict)
                                    {
                                        lock (failures)
                                            failures.Add(res.ToString());
                                        return;
                                    }
                                }
                            }
                        }
                    });
                    threads[w].Start();
                }
                foreach (Thread t in threads)
                    Assert.IsTrue(t.Join(TimeSpan.FromSeconds(120)), "a trade deadlocked");
                Assert.AreEqual(0, failures.Count, string.Join("; ", failures));
                long total = 0;
                foreach (string id in ids)
                    total += int.Parse(setup.GetCharacter(id).Section("inv"));
                Assert.AreEqual(300, total);
            }
        }
    }

    public class SqliteConcurrencyTests : SqlConcurrencyTests
    {
        private string file;

        protected override SqlOptions Options()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver is installed.");
            if (file == null)
                file = Path.Combine(Path.GetTempPath(), "sm-conc-" + Guid.NewGuid().ToString("N") + ".db");
            return new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + file };
        }

        protected override void Cleanup()
        {
            if (file == null)
                return;
            foreach (string f in new[] { file, file + "-wal", file + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
        }
    }

    public class PostgresConcurrencyTests : SqlConcurrencyTests
    {
        private bool reset;

        protected override SqlOptions Options()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to run the PostgreSQL tests.");
            var o = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection };
            if (!reset)
            {
                reset = true;
                SqlCharacterDatabase.DropAll(o);
            }
            return o;
        }
    }
}
#endif
