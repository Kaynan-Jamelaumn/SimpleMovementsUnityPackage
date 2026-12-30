#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // ADVERSARIAL VERIFICATION kit (verifier's own fakes; deliberately NOT the engineer's ClusterGlueSupportTests fakes).
    // The session fake is the REAL SessionManager over an in-memory database with scripted faults, behind a FIFO "serial executor" that can be switched to
    // asynchronous (every call is executed later, in order, exactly as the R1b executor will do it), so the glue is exercised against the contract it will really meet.

    internal enum VFault
    {
        Ok = 0,
        /// <summary>The call never reached the database: a KNOWN failure (Unavailable, outcome known).</summary>
        ThrowKnown,
        /// <summary>The call reached the database and COMMITTED, but its answer was lost (outcome unknown).</summary>
        ThrowUnknownAfter,
        /// <summary>The call did not execute, and the caller cannot know it (outcome unknown).</summary>
        ThrowUnknownBefore,
    }

    /// <summary>What a node is given in a cluster (INodeDatabase only) with a per-operation fault script.</summary>
    internal sealed class VNodeDb : INodeDatabase
    {
        private readonly ICharacterDatabase inner;
        private readonly Dictionary<string, Queue<VFault>> plan = new Dictionary<string, Queue<VFault>>();
        public readonly Dictionary<string, int> Calls = new Dictionary<string, int>();

        public VNodeDb(ICharacterDatabase inner)
        {
            this.inner = inner;
        }

        public int Count(string op) => Calls.TryGetValue(op, out int n) ? n : 0;

        /// <summary>Forget every scripted fault that has not fired yet (the network healed).</summary>
        public void Heal() => plan.Clear();

        public void Script(string op, params VFault[] faults)
        {
            if (!plan.TryGetValue(op, out Queue<VFault> q))
                plan[op] = q = new Queue<VFault>();
            foreach (VFault f in faults)
                q.Enqueue(f);
        }

        private T Run<T>(string op, Func<T> call)
        {
            Calls[op] = Count(op) + 1;
            VFault f = plan.TryGetValue(op, out Queue<VFault> q) && q.Count > 0 ? q.Dequeue() : VFault.Ok;
            switch (f)
            {
                case VFault.ThrowKnown:
                    throw new DbUnavailableException("scripted: the database is unavailable", null, false);
                case VFault.ThrowUnknownBefore:
                    throw new DbUnavailableException("scripted: no answer", null, true);
                case VFault.ThrowUnknownAfter:
                    call();
                    throw new DbUnavailableException("scripted: the answer was lost", null, true);
                default:
                    return call();
            }
        }

        public string ProviderName => "verify-node-db";
        public void Dispose() { }
        public DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs) => Run("AcquireLease", () => inner.AcquireLease(characterId, accountId, host, nowMs, ttlMs));
        public DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs) => Run("RenewLease", () => inner.RenewLease(token, nowMs, ttlMs));
        public DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs) => Run("Save", () => inner.Save(token, expectedVersion, set, nowMs, ttlMs));
        public DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs) => Run("Release", () => inner.Release(token, expectedVersion, finalSet, nowMs));
        public DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs) => Run("SaveMany", () => inner.SaveMany(items, nowMs, ttlMs));
        public DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection) => Run("BeginTransfer", () => inner.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, protection));
        public DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash) => Run("AcceptTransfer", () => inner.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, presentedHash));
        public DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs) => Run("AbortTransfer", () => inner.AbortTransfer(token, transferId, nowMs, ttlMs));
        public CharacterRecord GetCharacter(string characterId) => Run("GetCharacter", () => inner.GetCharacter(characterId));
        public CharacterRecord GetCharacterHeader(string characterId) => Run("GetCharacterHeader", () => inner.GetCharacterHeader(characterId));
        public void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs) => inner.Audit(kind, characterId, accountId, serverId, detail, nowMs);
    }

    /// <summary>
    /// <see cref="IClusterSessions"/> over a REAL <see cref="SessionManager"/>, written the way the Unity adapter naturally is (every method maps to the manager call of the same name; BeginTransfer is
    /// <c>BeginRedirect</c>; an unanswered begin is reported as <c>unknown</c> when the manager says the authority is doubtful). With <see cref="Async"/> every call is posted to a FIFO and executed by
    /// <see cref="RunOne"/>: the serial executor of R1b (one cell per character, barrier jobs in order). Trace lines record the order of calls.
    /// </summary>
    internal sealed class VSessions : IClusterSessions
    {
        public readonly SessionManager M;
        public readonly VNodeDb Db;
        public bool Async;
        /// <summary>With <see cref="Async"/>: an operation EXECUTES when it is run, but its answer (the callback) is delivered later by <see cref="DeliverOneAnswer"/> (the answer travels back over a slow link).</summary>
        public bool DelayAnswers;
        public readonly Queue<Action> Answers = new Queue<Action>();
        public readonly Queue<Action> Fifo = new Queue<Action>();
        public readonly List<string> Trace = new List<string>();
        public int SettleFailures;            // the next N settles answer "not settled"
        public int BeginCalls, CloseWithFinals, Detaches, AbortCalls;
        /// <summary>Hand-off requests that were sent and whose answer has not been delivered yet (the hand-off may exist although nobody knows).</summary>
        public int PendingBegins;
        public readonly List<string> BeginStatuses = new List<string>();
        /// <summary>Order stamps shared with the host: which came first, the freeze or the hand-off request?</summary>
        public Func<int> NextSeq = () => 0;
        public int FirstBeginSeq;
        public Func<long> NowMs = () => 0;
        public readonly List<long> AbortTimes = new List<long>();

        public VSessions(SessionManager m, VNodeDb db)
        {
            M = m;
            Db = db;
        }

        public void Post(Action a)
        {
            if (Async)
                Fifo.Enqueue(a);
            else
                a();
        }

        public bool RunOne()
        {
            if (Fifo.Count == 0)
                return false;
            Action a = Fifo.Dequeue();
            a();
            return true;
        }

        public bool DeliverOneAnswer()
        {
            if (Answers.Count == 0)
                return false;
            Answers.Dequeue()();
            return true;
        }

        public void RunAll()
        {
            int guard = 0;
            while ((Fifo.Count > 0 || Answers.Count > 0) && guard++ < 10_000)
            {
                if (!RunOne())
                    DeliverOneAnswer();
            }
        }

        private void Answer(Action deliver)
        {
            if (Async && DelayAnswers)
                Answers.Enqueue(deliver);
            else
                deliver();
        }

        public void Open(string pseudonym, string characterId, string realm, Action<OpenResult> done)
        {
            Trace.Add("open");
            Post(() => done(M.Open(pseudonym, characterId, realm)));
        }

        public void Accept(string pseudonym, string characterId, string transferId, string realm, Action<OpenResult> done)
        {
            Trace.Add("accept");
            Post(() => done(M.Accept(pseudonym, characterId, transferId, realm)));
        }

        public void Settle(LiveCharacter s, Action<bool, string> done)
        {
            Trace.Add("settle");
            Post(() =>
            {
                if (SettleFailures > 0)
                {
                    SettleFailures--;
                    Answer(() => done(false, "busy"));
                    return;
                }
                bool ok = M.Settle(s, out string reason);
                Answer(() => done(ok, reason));
            });
        }

        public void BeginTransfer(LiveCharacter s, TransferTarget target, IDictionary<string, string> sections, Action<BeginTransferResult> done)
        {
            BeginCalls++;
            PendingBegins++;
            if (FirstBeginSeq == 0)
                FirstBeginSeq = NextSeq();
            Trace.Add("begin");
            Post(() =>
            {
                string dest = target.DestRole == NodeRole.Dungeon ? "dungeon-1" : "city-2";
                TransferOutcome o = M.BeginRedirect(s, dest, target.DestRealm, sections);
                BeginStatuses.Add(o.Status.ToString());
                if (o.IsOk)
                {
                    BeginTransferResult ok = BeginTransferResult.Ok(o.Ticket.TransferId, M.Options.RedirectTtlMs, target.RunId);
                    Answer(() => { PendingBegins--; done(ok); });
                    return;
                }
                bool unknown = o.Status == DbStatus.Unavailable && s.PendingTransfer != null;
                BeginTransferResult fail = BeginTransferResult.Fail(o.Status, o.Message, unknown);
                Answer(() => { PendingBegins--; done(fail); });
            });
        }

        public void AbortTransfer(LiveCharacter s, Action<TransferOutcome> done)
        {
            AbortCalls++;
            AbortTimes.Add(NowMs());
            Trace.Add("abort");
            Post(() =>
            {
                TransferOutcome r = M.AbortTransfer(s);
                Answer(() => done(r));
            });
        }

        public void Detach(LiveCharacter s)
        {
            Detaches++;
            Trace.Add("detach");
            Post(() => M.Detach(s));
        }

        public void Close(LiveCharacter s, IDictionary<string, string> finalSections, Action<SaveOutcome> done)
        {
            if (finalSections != null)
                CloseWithFinals++;
            Trace.Add(finalSections != null ? "close:final" : "close:null");
            Post(() =>
            {
                SaveOutcome r = M.Close(s, finalSections);
                done?.Invoke(r);
            });
        }

        /// <summary>The node agent's handling of the hub's TransferResolved (the node doc says: hand it to SessionManager.TransferResolved).</summary>
        public void ManagerResolved(string transferId, GameNet.Persistence.TransferResolution outcome) => Post(() => M.TransferResolved(transferId, outcome));
    }

    internal sealed class VPlayer
    {
        public long ConnKey;
        /// <summary>The live (possibly unsaved) inventory.</summary>
        public int Live;
        public bool Dead;
        public int Acts;
    }

    /// <summary>A game host with a model player: it records every call, so a test can check the ORDER and the inert window.</summary>
    internal sealed class VHost : IClusterHost
    {
        public NodeRole Role { get; set; } = NodeRole.City;
        public int PlayerCount => Players.Count;
        public int MaxPlayers { get; set; } = 1000;
        public bool Accepts = true;
        public LinkEnterReason AcceptReason = LinkEnterReason.Ok;
        public bool CanTravel = true;
        public bool AutoSpawn = true;

        public readonly Dictionary<string, VPlayer> Players = new Dictionary<string, VPlayer>(StringComparer.Ordinal);
        public readonly HashSet<long> Connected = new HashSet<long>();
        public readonly HashSet<string> Inert = new HashSet<string>(StringComparer.Ordinal);
        public readonly List<string> Log = new List<string>();
        public readonly List<string> Tells = new List<string>();
        public readonly List<(SpawnRequest Request, ISpawnSink Sink)> Spawns = new List<(SpawnRequest, ISpawnSink)>();
        public int Captures, CapturesAfterBegin, MakeInerts, Resumes, Despawns, Kicks;
        /// <summary>Wired by the rig: has a hand-off been put in flight (or committed) for this character?</summary>
        public Func<string, bool> BeginInvoked = _ => false;
        public Func<int> NextSeq = () => 0;
        public int FirstInertSeq;

        public void AddPlayer(string characterId, long connKey, int live)
        {
            Players[characterId] = new VPlayer { ConnKey = connKey, Live = live };
            Connected.Add(connKey);
        }

        public bool AcceptsNewPlayers(out LinkEnterReason reason)
        {
            reason = AcceptReason;
            return Accepts;
        }

        public bool CanBeginTravel(out string why)
        {
            why = CanTravel ? "" : "not now";
            return CanTravel;
        }

        public bool IsConnected(long connKey) => Connected.Contains(connKey);

        public void KickConnection(long connKey, string reason)
        {
            Kicks++;
            Connected.Remove(connKey);
            Log.Add("kick");
        }

        public bool EvictStaleHolder(string characterId) => false;

        public void SpawnPlayer(SpawnRequest request, ISpawnSink sink)
        {
            Spawns.Add((request, sink));
            Log.Add("spawn");
            if (AutoSpawn)
                Complete(Spawns.Count - 1, true);
        }

        public void Complete(int index, bool ok)
        {
            (SpawnRequest request, ISpawnSink sink) = Spawns[index];
            if (ok)
            {
                string id = request.Session != null ? request.Session.CharacterId : "?";
                Players[id] = new VPlayer { ConnKey = request.ConnKey, Live = 0 };
                Connected.Add(request.ConnKey);
                sink.Spawned(request.ConnKey);
            }
            else
                sink.Failed(request.ConnKey, "scripted failure");
        }

        public void CancelInteractions(string characterId) => Log.Add("cancel");

        public void MakeInert(string characterId)
        {
            MakeInerts++;
            if (FirstInertSeq == 0)
                FirstInertSeq = NextSeq();
            Inert.Add(characterId);
            Log.Add("inert");
        }

        public void ResumeFromInert(string characterId)
        {
            Resumes++;
            Inert.Remove(characterId);
            Log.Add("resume");
        }

        public bool TryCaptureFinalState(string characterId, string hintText, out IDictionary<string, string> sections)
        {
            Captures++;
            if (BeginInvoked(characterId))
                CapturesAfterBegin++;
            sections = null;
            if (!Players.TryGetValue(characterId, out VPlayer p) || p.Dead)
                return false;
            sections = new Dictionary<string, string> { { "inv", p.Live.ToString(CultureInfo.InvariantCulture) } };
            return true;
        }

        public void Despawn(string characterId, DespawnReason reason)
        {
            Despawns++;
            Players.Remove(characterId);
            Inert.Remove(characterId);
            Log.Add("despawn:" + reason);
        }

        public void Tell(string characterId, string text) => Tells.Add(text);
    }

    internal sealed class VGateway : IAccountGateway
    {
        public readonly List<(long Key, bool Ok, string Text)> Reports = new List<(long, bool, string)>();
        public byte[] ServerPublicKey => new byte[32];
        public void OpenClient(long connKey, string remoteIp, bool isLocalHost) { }
        public void OnClientFrame(long connKey, byte[] frame) { }
        public void CloseClient(long connKey) { }
        public void Violation(long connKey, string reason, double weight) { }
        public void ReportEnter(long connKey, bool ok, string message) => Reports.Add((connKey, ok, message));
        public void ReportWorldLeft(long connKey) { }
        public void Pump() { }
        public event Action<long, byte[]> SendToClient { add { } remove { } }
        public event Action<GatewayEvent> Event { add { } remove { } }
        public void Dispose() { }
    }

    /// <summary>One node pair over one in-memory database: the source ("city-1") with the glue, the destination ("dungeon-1"), a manual clock shared by both managers and the sagas.</summary>
    internal sealed class GlueRig : IDisposable
    {
        public readonly ManualClock Clock = new ManualClock();
        public readonly ICharacterDatabase Inner = LocalFileDatabase.OpenInMemory();
        public readonly PersistenceOptions Options = new PersistenceOptions { LeaseTtlMs = 45_000, RenewIntervalMs = 15_000, RetryIntervalMs = 2_000, TransferTtlMs = 60_000, RedirectTtlMs = 20_000 };
        public readonly AccountRecord Account;
        public readonly CharacterRecord Char;
        public readonly VNodeDb SrcDb, DstDb;
        public readonly SessionManager Src, Dst;
        public readonly VSessions S;
        public readonly VSessions D;
        public readonly VHost Host = new VHost();
        public const string RunId = "run:abc";

        public GlueRig(int storedInv = 10)
        {
            Account = Inner.CreateAccount("rig", "hash", Clock.NowMs).Value;
            Char = Inner.CreateCharacter(Account.Id, "Hero", new Dictionary<string, string> { { "inv", storedInv.ToString(CultureInfo.InvariantCulture) }, { "card", "Hero" } }, 0, Clock.NowMs).Value;
            SrcDb = new VNodeDb(Inner);
            DstDb = new VNodeDb(Inner);
            Src = SessionManager.Adopt(SrcDb, new HostIdentity("city-1", Inner.RegisterHost("city-1", Clock.NowMs), Ids.New()), Clock, Options);
            Dst = SessionManager.Adopt(DstDb, new HostIdentity("dungeon-1", Inner.RegisterHost("dungeon-1", Clock.NowMs), Ids.New()), Clock, Options);
            S = new VSessions(Src, SrcDb);
            D = new VSessions(Dst, DstDb);
            // a capture is a violation only while a hand-off MAY exist: a request whose answer is still on its way, or the database holding the character in transit / for another host.
            // (A new travel after an earlier one was refused for certain or taken back is a new attempt: it must capture afresh.)
            Host.BeginInvoked = id => S.PendingBegins > 0 || HandOffExists();
            int seq = 0;
            Func<int> next = () => ++seq;
            Host.NextSeq = next;
            S.NextSeq = next;
            S.NowMs = () => Clock.NowMs;
        }

        public void Dispose() => Inner.Dispose();

        public RedirectSaga NewSaga(SagaOptions o = null) => new RedirectSaga(S, Host, () => Clock.NowMs, o);

        public static RemoteTravelRequest ToDungeon(string runId = RunId) => new RemoteTravelRequest { DestRole = NodeRole.Dungeon, RunId = runId, DestRealm = RealmRoute.DungeonRealm(runId) };

        public static RemoteTravelRequest ToCity() => new RemoteTravelRequest { DestRole = NodeRole.City, DestRealm = RealmRoute.City };

        /// <summary>Open the character on the source and put its player in the host.</summary>
        public LiveCharacter OpenOnSource(long connKey = 5, int live = 10)
        {
            OpenResult r = Src.Open(Account.Id, Char.Id, RealmIds.City);
            Assert.IsTrue(r.IsOk, r.Message);
            Host.AddPlayer(Char.Id, connKey, live);
            return r.Session;
        }

        public CharacterRecord Row() => Inner.GetCharacter(Char.Id);

        public bool HandOffExists()
        {
            CharacterRecord r = Row();
            return r != null && r.Lease != null && (r.Lease.State == LeaseState.InTransit || (r.Lease.Host != null && r.Lease.Host.ServerId != "city-1"));
        }

        public bool DbInTransit() { CharacterRecord r = Row(); return r != null && r.Lease != null && r.Lease.State == LeaseState.InTransit; }

        public int StoredInv() => int.Parse(Row().Section("inv"), CultureInfo.InvariantCulture);
    }

    /// <summary>The kit has no tests of its own (the file name matches the harness glob so that its types are compiled with the verification tests).</summary>
    public class ClusterGlueVerifyKitSmokeTests
    {
        [Test]
        public void TheKit_BuildsARig_AndAHappyTravelWorks()
        {
            using (var rig = new GlueRig())
            {
                LiveCharacter s = rig.OpenOnSource();
                RedirectSaga saga = rig.NewSaga();
                Assert.IsTrue(saga.Begin(s, 5, GlueRig.ToDungeon(), out string why), why);
                Assert.AreEqual(SagaState.Parked, saga.State);
                Assert.IsTrue(rig.DbInTransit());
                Assert.IsTrue(rig.Host.Inert.Contains(rig.Char.Id));
            }
        }
    }
}
#endif
