#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Shared fakes of the glue tests (the file name matches the harness glob): a manual monotonic clock, a fake session layer with a manual completion queue and failure injection, a fake game host, a fake account gateway, a fake run host.
    /// Every fake writes into ONE shared trace so that tests can assert the ORDER of calls across the interfaces (inert before the hand-off, accept before spawn, ...).
    /// </summary>
    internal sealed class GlueClock
    {
        public long Now = 1_000_000;
        public Func<long> Source => () => Now;
        public void Advance(long ms) => Now += ms;
    }

    internal sealed class SessionOp
    {
        public string Kind = "";
        public Delegate Done;
        public LiveCharacter S;
        public IDictionary<string, string> Sections;
        public TransferTarget Target;
        public string Pseudonym = "", CharacterId = "", TransferId = "", Realm = "";
        public bool Completed;
    }

    /// <summary>The session layer as the flows see it. In Auto mode every operation completes at once with the scripted result; in Manual mode it queues a <see cref="SessionOp"/> that the test completes later, in any order.</summary>
    internal sealed class FakeSessions : IClusterSessions
    {
        /// <summary>The index in the trace at which the hand-off request was answered OK or with an unknown outcome (-1 = not yet).</summary>
        public int BeginCommittedAt = -1;
        public readonly List<string> Trace;
        public bool Manual;
        public readonly List<SessionOp> Pending = new List<SessionOp>();
        public readonly List<SessionOp> All = new List<SessionOp>();

        // scripted results for Auto mode
        public Func<bool> SettleOk = () => true;
        public Func<SessionOp, BeginTransferResult> BeginResult = op => BeginTransferResult.Ok(Ids.New(), 20_000);
        public Func<SessionOp, TransferOutcome> AbortResult = op => new TransferOutcome { Status = DbStatus.Ok };
        public Func<SessionOp, SaveOutcome> CloseResult = op => new SaveOutcome { Status = DbStatus.Ok };
        public Func<SessionOp, OpenResult> OpenResult;
        public Func<SessionOp, OpenResult> AcceptResult;

        public int Detaches, Aborts, Settles, Begins, Closes, CloseFinals, Opens, Accepts;
        public readonly List<string> OpenedPseudonyms = new List<string>();
        public readonly List<string> AcceptedFor = new List<string>();

        public FakeSessions(List<string> trace)
        {
            Trace = trace;
        }

        private SessionOp Make(string kind, Delegate done, LiveCharacter s = null)
        {
            var op = new SessionOp { Kind = kind, Done = done, S = s };
            All.Add(op);
            Trace.Add(kind);
            return op;
        }

        private bool Auto => !Manual;

        public void Open(string pseudonym, string characterId, string realm, Action<OpenResult> done)
        {
            Opens++;
            OpenedPseudonyms.Add(pseudonym);
            SessionOp op = Make("open", done);
            op.Pseudonym = pseudonym;
            op.CharacterId = characterId;
            op.Realm = realm;
            if (Auto)
                CompleteOpen(op, OpenResult != null ? OpenResult(op) : DefaultOpen(op));
            else
                Pending.Add(op);
        }

        public void Accept(string pseudonym, string characterId, string transferId, string realm, Action<OpenResult> done)
        {
            Accepts++;
            AcceptedFor.Add(pseudonym);
            SessionOp op = Make("accept", done);
            op.Pseudonym = pseudonym;
            op.CharacterId = characterId;
            op.TransferId = transferId;
            op.Realm = realm;
            if (Auto)
                CompleteOpen(op, AcceptResult != null ? AcceptResult(op) : DefaultOpen(op));
            else
                Pending.Add(op);
        }

        public static OpenResult DefaultOpen(SessionOp op)
        {
            var s = new LiveCharacter { CharacterId = op.CharacterId, AccountId = op.Pseudonym, Name = "Aria", State = SessionState.Active };
            return new OpenResult { Status = DbStatus.Ok, Session = s, Record = new CharacterRecord { Id = op.CharacterId, AccountId = op.Pseudonym, Name = "Aria" } };
        }

        public void Settle(LiveCharacter s, Action<bool, string> done)
        {
            Settles++;
            SessionOp op = Make("settle", done, s);
            if (Auto)
                CompleteSettle(op, SettleOk());
            else
                Pending.Add(op);
        }

        public void BeginTransfer(LiveCharacter s, TransferTarget target, IDictionary<string, string> sections, Action<BeginTransferResult> done)
        {
            Begins++;
            SessionOp op = Make("begin", done, s);
            op.Target = target;
            op.Sections = sections;
            if (Auto)
                CompleteBegin(op, BeginResult(op));
            else
                Pending.Add(op);
        }

        public void AbortTransfer(LiveCharacter s, Action<TransferOutcome> done)
        {
            Aborts++;
            SessionOp op = Make("abort", done, s);
            if (Auto)
                CompleteAbort(op, AbortResult(op));
            else
                Pending.Add(op);
        }

        public void Detach(LiveCharacter s)
        {
            Detaches++;
            Trace.Add("detach");
        }

        public void Close(LiveCharacter s, IDictionary<string, string> finalSections, Action<SaveOutcome> done)
        {
            Closes++;
            if (finalSections != null)
                CloseFinals++;
            SessionOp op = Make(finalSections != null ? "close:final" : "close:null", done, s);
            op.Sections = finalSections;
            if (Auto)
                CompleteClose(op, CloseResult(op));
            else
                Pending.Add(op);
        }

        private void Done(SessionOp op)
        {
            op.Completed = true;
            Pending.Remove(op);
        }

        public void CompleteSettle(SessionOp op, bool ok)
        {
            Done(op);
            ((Action<bool, string>)op.Done)(ok, ok ? "" : "not settled");
        }

        public void CompleteBegin(SessionOp op, BeginTransferResult r)
        {
            Done(op);
            if ((r != null && r.IsOk) || r == null || r.OutcomeUnknown)
                if (BeginCommittedAt < 0)
                    BeginCommittedAt = Trace.Count;   // the hand-off exists (or may): from here on a final capture would be a second write
            ((Action<BeginTransferResult>)op.Done)(r);
        }

        public void CompleteAbort(SessionOp op, TransferOutcome r)
        {
            Done(op);
            ((Action<TransferOutcome>)op.Done)(r);
        }

        public void CompleteClose(SessionOp op, SaveOutcome r)
        {
            Done(op);
            ((Action<SaveOutcome>)op.Done)(r);
        }

        public void CompleteOpen(SessionOp op, OpenResult r)
        {
            Done(op);
            ((Action<OpenResult>)op.Done)(r);
        }

        public SessionOp Next(string kind) => Pending.FirstOrDefault(p => p.Kind == kind);

        public int Count(string kind) => All.Count(a => a.Kind == kind);
    }

    internal sealed class FakeSink
    {
        public SpawnRequest Request;
        public ISpawnSink Sink;
    }

    /// <summary>The game as the flows see it.</summary>
    internal sealed class FakeHost : IClusterHost
    {
        public readonly List<string> Trace;
        public NodeRole RoleValue = NodeRole.City;
        public int Players, Max = 100;
        public LinkEnterReason AcceptReason = LinkEnterReason.Ok;
        public bool CanTravel = true;
        public string CanTravelWhy = "no";
        public readonly HashSet<long> Connected = new HashSet<long>();
        public readonly HashSet<string> Inert = new HashSet<string>();
        public bool CaptureOk = true;
        public bool ManualSpawn;
        public bool SpawnFails;
        public Func<string, bool> Evict = id => false;
        public readonly List<FakeSink> Spawns = new List<FakeSink>();
        public readonly List<string> Tells = new List<string>();
        public readonly List<string> Kicks = new List<string>();
        public readonly List<string> Despawns = new List<string>();
        public int Captures, Cancels, MakeInerts, Resumes;
        public readonly List<string> CaptureHints = new List<string>();

        public FakeHost(List<string> trace)
        {
            Trace = trace;
        }

        public NodeRole Role => RoleValue;
        public int PlayerCount => Players;
        public int MaxPlayers => Max;

        public bool AcceptsNewPlayers(out LinkEnterReason reason)
        {
            reason = AcceptReason;
            return AcceptReason == LinkEnterReason.Ok;
        }

        public bool CanBeginTravel(out string why)
        {
            why = CanTravelWhy;
            return CanTravel;
        }

        public bool IsConnected(long connKey) => Connected.Contains(connKey);

        public void KickConnection(long connKey, string reason)
        {
            Kicks.Add(reason);
            Trace.Add("kick");
        }

        public bool EvictStaleHolder(string characterId)
        {
            Trace.Add("evict");
            return Evict(characterId);
        }

        public void SpawnPlayer(SpawnRequest request, ISpawnSink sink)
        {
            Trace.Add("spawn");
            var fs = new FakeSink { Request = request, Sink = sink };
            Spawns.Add(fs);
            if (ManualSpawn)
                return;
            if (SpawnFails)
                sink.Failed(request.ConnKey, "no room");
            else
                sink.Spawned(request.ConnKey);
        }

        public void CancelInteractions(string characterId)
        {
            Cancels++;
            Trace.Add("cancel");
        }

        public void MakeInert(string characterId)
        {
            MakeInerts++;
            Inert.Add(characterId);
            Trace.Add("inert");
        }

        public void ResumeFromInert(string characterId)
        {
            Resumes++;
            Inert.Remove(characterId);
            Trace.Add("resume");
        }

        public bool TryCaptureFinalState(string characterId, string hintText, out IDictionary<string, string> sections)
        {
            Captures++;
            Trace.Add("capture");
            CaptureHints.Add(hintText);
            sections = null;
            if (!CaptureOk)
                return false;
            sections = new Dictionary<string, string> { { "inventory", "{}" }, { "location", hintText ?? "" } };
            return true;
        }

        public void Despawn(string characterId, DespawnReason reason)
        {
            Despawns.Add(reason.ToString());
            Inert.Remove(characterId); // a despawn forgets the inert state and NEVER saves (the fake has no session reference at all)
            Trace.Add("despawn");
        }

        public void Tell(string characterId, string text)
        {
            Tells.Add(text);
            Trace.Add("tell");
        }
    }

    internal sealed class FakeGateway : IAccountGateway
    {
        public readonly List<string> Trace;
        public readonly List<(long Key, bool Ok, string Text)> Reports = new List<(long, bool, string)>();

        public FakeGateway(List<string> trace)
        {
            Trace = trace;
        }

        public byte[] ServerPublicKey => new byte[32];
        public void OpenClient(long connKey, string remoteIp, bool isLocalHost) { }
        public void OnClientFrame(long connKey, byte[] frame) { }
        public void CloseClient(long connKey) { }
        public void Violation(long connKey, string reason, double weight) { }

        public void ReportEnter(long connKey, bool ok, string message)
        {
            Reports.Add((connKey, ok, message));
            Trace.Add(ok ? "report:true" : "report:false");
        }

        public void ReportWorldLeft(long connKey) { }
        public void Pump() { }
        public event Action<long, byte[]> SendToClient { add { } remove { } }
        public event Action<GatewayEvent> Event { add { } remove { } }
        public void Dispose() { }
    }

    internal sealed class FakeRunHost : IRunHost
    {
        public readonly List<string> Trace;
        public bool CanAdmitResult = true;
        public bool AdmitResult = true;
        public string FindRun = "";
        public readonly List<string> Admits = new List<string>();
        public readonly List<string> CanAdmitChecks = new List<string>();

        public FakeRunHost(List<string> trace)
        {
            Trace = trace;
        }

        public int MaxRuns => 4;
        public bool BuildRun(RunSpec spec, out string whyNot) { whyNot = ""; return true; }

        public bool CanAdmit(string runId, string pseudonym, out string whyNot)
        {
            CanAdmitChecks.Add(runId + "/" + pseudonym);
            Trace.Add("canadmit");
            whyNot = CanAdmitResult ? "" : "no";
            return CanAdmitResult;
        }

        public bool Admit(string runId, string pseudonym, string characterId, long connKey, int entrance, out string whyNot)
        {
            Trace.Add("admit");
            Admits.Add(runId + "/" + pseudonym);
            whyNot = AdmitResult ? "" : "no";
            return AdmitResult;
        }

        public bool TryFindRunByMember(string pseudonym, out string runId)
        {
            runId = FindRun;
            return FindRun.Length > 0;
        }

        public void CloseRun(string runId, RunCloseReason why) { }
        public IReadOnlyList<RunSummary> Snapshot() => new RunSummary[0];
        public event Action<string, RunEndKind> RunEnded { add { } remove { } }
    }

    /// <summary>One saga with its fakes and the invariant check every saga test and the explorer apply.</summary>
    internal sealed class SagaRig
    {
        public readonly List<string> Trace = new List<string>();
        public readonly GlueClock Clock = new GlueClock();
        public readonly FakeSessions Sessions;
        public readonly FakeHost Host;
        public readonly RedirectSaga Saga;
        public readonly LiveCharacter Character;
        public const long Conn = 7;
        public int FinishedCount;
        public readonly List<SagaState> Seen = new List<SagaState>();
        public SagaOptions Options = new SagaOptions();
        public int ResolutionsDelivered;
        public bool AbortingResolutionDelivered;

        public SagaRig(bool manual = false, GlueMutations mutations = GlueMutations.None, SagaOptions options = null)
        {
            if (options != null)
                Options = options;
            Sessions = new FakeSessions(Trace) { Manual = manual };
            Host = new FakeHost(Trace);
            Host.Connected.Add(Conn);
            Character = new LiveCharacter { CharacterId = Ids.New(), AccountId = "ps-1", Name = "Aria", State = SessionState.Active };
            Saga = new RedirectSaga(Sessions, Host, Clock.Source, Options);
            Saga.Mutations = mutations;
            Saga.Finished += s => FinishedCount++;
        }

        public static RemoteTravelRequest ToDungeon(string runId = "run:abc") => new RemoteTravelRequest { DestRole = NodeRole.Dungeon, RunId = runId, DestRealm = RealmRoute.DungeonRealm(runId), Hint = new TravelHint(1, 2, 3, 90, 4, RunEndKind.Left) };
        public static RemoteTravelRequest ToCity() => new RemoteTravelRequest { DestRole = NodeRole.City, DestRealm = RealmRoute.City };

        public bool Begin(RemoteTravelRequest r = null)
        {
            bool ok = Saga.Begin(Character, Conn, r ?? ToDungeon(), out string refusal);
            LastRefusal = refusal;
            return ok;
        }

        public string LastRefusal = "";

        public void GoneEvent()
        {
            Host.Connected.Remove(Conn);
            Saga.OnClientGone();
        }

        public void Resolve(string transferId, TransferResolution r)
        {
            if (r != TransferResolution.Accepted)
                AbortingResolutionDelivered = true;
            ResolutionsDelivered++;
            Saga.OnTransferResolved(transferId, r);
        }

        /// <summary>Delivers a resolution and remembers whether it can legitimately make the saga abort (the right transfer, or an unknown one that the hub names now).</summary>
        public void Deliver(string id, TransferResolution kind, string rightTid)
        {
            bool applicable = !string.IsNullOrEmpty(id) && (Saga.State == SagaState.Committing || Saga.State == SagaState.Parked) && (id == rightTid || (Saga.State == SagaState.Parked && !Saga.TransferIdKnown));
            if (applicable && kind != TransferResolution.Accepted)
                AbortingResolutionDelivered = true;
            ResolutionsDelivered++;
            Saga.OnTransferResolved(id, kind);
        }

        /// <summary>Every invariant of the redirect saga that can be read off the traces. Empty = none violated.</summary>
        public List<string> Violations()
        {
            var v = new List<string>();
            int iInert = Trace.IndexOf("inert");
            int iBegin = Trace.IndexOf("begin");
            if (iBegin >= 0 && (iInert < 0 || iInert > iBegin))
                v.Add("the hand-off was sent before the character was inert");
            int iCapture = Trace.IndexOf("capture");
            if (iCapture >= 0 && iInert >= 0 && iCapture < iInert)
                v.Add("the state was captured before the character was inert");
            if (Sessions.Detaches > 0 && Sessions.Aborts > 0)
                v.Add("both Detach and AbortTransfer were called");
            if (Sessions.Detaches > 1)
                v.Add("Detach was called twice");
            // a final capture may be queued while the request is still out (the session layer then stores it after a refusal and ignores it for a redirect that went through), and is stored after a request that was refused for certain;
            // once the request was answered OK (or its outcome is unknown) it would be a second write
            int iAnswered = Sessions.BeginCommittedAt;
            if (iBegin >= 0 && iAnswered >= 0)
                for (int i = iAnswered; i < Trace.Count; i++)
                    if (Trace[i] == "close:final")
                        v.Add("a final capture was written after the hand-off began");
            if (iBegin >= 0)
                for (int i = iBegin + 1; i < Trace.Count; i++)
                    if (Trace[i] == "capture")
                        v.Add("the state was captured again after the hand-off began");
            if (FinishedCount > 1)
                v.Add("Finished was raised more than once");
            if (Saga.IsTerminal && FinishedCount != 1)
                v.Add("a terminal saga did not raise Finished exactly once");
            if (!Saga.IsTerminal && FinishedCount != 0)
                v.Add("Finished was raised by a saga that is not terminal");
            // exactly one terminal state, and it never changes
            SagaState now = Saga.State;
            if (Seen.Count == 0 || Seen[Seen.Count - 1] != now)
                Seen.Add(now);
            int terminals = Seen.Count(IsTerminal);
            if (terminals > 1)
                v.Add("more than one terminal state: " + string.Join(",", Seen));
            for (int i = 0; i + 1 < Seen.Count; i++)
                if (IsTerminal(Seen[i]))
                    v.Add("the state changed after a terminal one");
            // inert is left on every failure path
            if (now == SagaState.Failed && iBegin < 0 && Host.Inert.Contains(Character.CharacterId))
                v.Add("the character is still inert after a failure before the commit");
            if ((now == SagaState.Aborted || now == SagaState.Expired) && Host.Connected.Contains(Conn) && Host.Inert.Contains(Character.CharacterId))
                v.Add("the character is still inert after an abort with the client present");
            // a parked session is never taken back before the hub said so or the deadline passed
            if (Sessions.Aborts > 0 && !AbortingResolutionDelivered && Saga.DeadlineMs != 0 && Clock.Now < Saga.DeadlineMs)
                v.Add("a parked hand-off was aborted before resolution or deadline");
            return v;
        }

        private static bool IsTerminal(SagaState s) => s == SagaState.Accepted || s == SagaState.Aborted || s == SagaState.Expired || s == SagaState.Failed;

        public void AssertClean()
        {
            List<string> v = Violations();
            Assert.IsEmpty(v, string.Join("; ", v) + " | trace: " + string.Join(" ", Trace));
        }
    }

    /// <summary>The tests that pin the shared fakes themselves stay out: this file only needs to compile in the glob. One tiny test keeps the fixture honest.</summary>
    public class ClusterGlueSupportTests
    {
        [Test]
        public void TheFakeSessionLayer_CompletesInManualMode_InAnyOrder()
        {
            var trace = new List<string>();
            var s = new FakeSessions(trace) { Manual = true };
            var a = new LiveCharacter { CharacterId = Ids.New() };
            bool settled = false;
            BeginTransferResult got = null;
            s.Settle(a, (ok, why) => settled = ok);
            s.BeginTransfer(a, new TransferTarget(), new Dictionary<string, string>(), r => got = r);
            Assert.AreEqual(2, s.Pending.Count);
            s.CompleteBegin(s.Next("begin"), BeginTransferResult.Ok("x"));
            Assert.IsNotNull(got);
            Assert.IsFalse(settled);
            s.CompleteSettle(s.Next("settle"), true);
            Assert.IsTrue(settled);
            Assert.AreEqual(0, s.Pending.Count);
        }
    }
}
#endif
