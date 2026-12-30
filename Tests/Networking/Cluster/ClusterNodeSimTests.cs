#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    // =====================================================================================================================================================================================
    // A DETERMINISTIC SIMULATION of the node's request machine (RpcClient) against a MODEL of the hub: one thread, one virtual clock, no sockets, no sleeping. The seed fixes everything, so a failing seed is a reproduction,
    // not a story. What it models (each piece mirrors what Tools~/Hub/Src/Core does and CLUSTER_WIRE.md promises):
    //   - the link: each class of traffic is first in first out, the classes are served in strict priority order by the sender (a Control request overtakes a Save request that is still queued), every message has a latency but a link
    //     never reorders what it wrote; a link that closes loses what had not arrived (both directions);
    //   - the request gate: after a Welcome the hub holds a link's requests and resolves until the node's report was read;
    //   - the exactly-once memory: (incarnation, id) -> result, tombstones, a floor, acknowledgements; a hub that RESTARTED has no memory (Unknown for what it cannot know); a closed link has its queued-not-started requests discarded and
    //     tombstoned while the ones already running finish; the answer of a request whose link is gone goes to the node's NEW link (same process);
    //   - lanes: one in-order lane per character, service times that are usually short and sometimes longer than the caller's patience (abandoned requests that are still running at the hub), deadlines (Expired), refusals;
    //   - a kill of the hub: nothing that had not started ever runs, a request that was running commits or not (a coin), the answer is lost, the memory is gone;
    //   - the database: versions, nonces, leases with epochs: Save is a compare-and-swap, Release ends the lease, the header is shown only while the node holds the lease (as the real hub does).
    // The callers follow the SESSION LAYER'S discipline: every attempt of a caller is a NEW capture with a NEW nonce; an answer that is unknown is settled by reading the header; a nonce that lands is adopted. The only place where one nonce
    // reaches the hub twice is therefore the node's OWN resend (NotExecuted, or a reconcile that proved nothing landed): exactly what must be exactly-once.
    // What must hold at the end, for every seed: no (incarnation, request id) ran twice; no nonce ran twice; every Ok write is one a caller adopted; every write a caller was told had landed is in the database in the order told; the node's
    // tables stayed within their bounds; nothing is left in flight.
    // =====================================================================================================================================================================================
    internal sealed class SimProfile
    {
        public string Name = "calm";
        /// <summary>Per virtual millisecond: the chance the link is closed (a flap).</summary>
        public double CloseChance = 0.0008;
        /// <summary>Per virtual millisecond: the chance the hub is killed and restarted.</summary>
        public double RestartChance = 0.00006;
        public int MaxLatencyMs = 3;
        /// <summary>Chances of a longer service time at the hub: 40..200 ms, and beyond the caller's patience.</summary>
        public double SlowChance = 0.04;
        public double StallChance = 0.004;
        /// <summary>The chance that a call to HasRoom says no (the link's own queue is full).</summary>
        public double NoRoomChance = 0.03;
        public int Workers = 12;
        public int CharactersPerWorker = 3;
        public int ReconnectMaxMs = 25;
        public int DownMaxMs = 40;
        public int GateMaxMs = 12;
        /// <summary>
        /// The chance that a message of the Save class waits in the node's SEND queue (<see cref="SaveHoldMinMs"/> and up to <see cref="SaveHoldSpanMs"/> more) while the classes above it (control, accept) are served: a backlog behind other saves, or a writer thread a loaded
        /// machine does not schedule. A read of the header (class accept) then overtakes the write it is meant to settle, shows nothing of it, and the write is still on its way. The default wait (650 to 849 ms) is longer than a write's patience (600 ms) and SHORTER than the
        /// orphan TTL (900 ms): in production the TTL is T_lease, far longer than any time a message can wait in the link's queue (a stalled write closes the link after WriteTimeoutMs), and the simulation keeps that relation.
        /// </summary>
        public double SaveHoldChance;
        public int SaveHoldMinMs = 650;
        public int SaveHoldSpanMs = 200;
        /// <summary>
        /// A request that is refused as a replay is not a failure of this profile (it is counted, and the test says what it expects of the count). It happens when the relation above is BROKEN: an orphan that is forgotten (its TTL is over) while its request still
        /// waits in the link's queue is acknowledged, and the hub, when the request finally arrives, refuses it: it never runs.
        /// </summary>
        public bool AllowReplays;
        /// <summary>
        /// The caller repeats the SAME nonce after an attempt it had to give up on (what the session layer never does: it makes a new capture with a new nonce for every attempt). A request the caller gave up on may still be alive at the hub: the repeat and the
        /// original then both reach it (one is applied, the other is refused as a conflict). The simulation uses it to show that this, and only this, is how one nonce can reach the hub twice.
        /// </summary>
        public bool ReuseNonce;
    }

    internal sealed class SimLedger
    {
        private enum St
        {
            Queued,
            Running,
            Done,
        }

        private sealed class E
        {
            public St State;
            public LinkResponse Response;
        }

        private readonly SortedDictionary<ulong, E> entries = new SortedDictionary<ulong, E>();
        private readonly SortedSet<ulong> tombs = new SortedSet<ulong>();
        private ulong floor;
        private ulong highest;
        public readonly bool CompleteHistory;

        public SimLedger(bool completeHistory)
        {
            CompleteHistory = completeHistory;
        }

        public int Count => entries.Count;

        public int Tombs => tombs.Count;

        public ulong Floor => floor;

        public ulong Highest => highest;

        public enum Admit
        {
            New,
            InFlight,
            Done,
            Tombstoned,
            Replayed,
        }

        public Admit Take(ulong id, out LinkResponse stored)
        {
            stored = null;
            if (entries.TryGetValue(id, out E e))
            {
                if (e.State == St.Done)
                {
                    stored = e.Response;
                    return Admit.Done;
                }
                return Admit.InFlight;
            }
            if (tombs.Contains(id))
                return Admit.Tombstoned;
            if (id <= floor)
                return Admit.Replayed;
            entries[id] = new E { State = St.Queued };
            if (id > highest)
                highest = id;
            return Admit.New;
        }

        public void MarkRunning(ulong id)
        {
            if (entries.TryGetValue(id, out E e) && e.State == St.Queued)
                e.State = St.Running;
        }

        public void Complete(ulong id, LinkResponse r)
        {
            if (!entries.TryGetValue(id, out E e))
                return;
            e.State = St.Done;
            e.Response = r;
            if (id <= floor)
                entries.Remove(id);
        }

        public void Tombstone(ulong id)
        {
            if (entries.TryGetValue(id, out E e))
            {
                if (e.State == St.Done)
                    return;
                entries.Remove(id);
            }
            if (id > floor)
                tombs.Add(id);
            if (id > highest)
                highest = id;
        }

        public ResolveState Resolve(ulong id, out LinkResponse stored)
        {
            stored = null;
            if (entries.TryGetValue(id, out E e))
            {
                if (e.State != St.Done)
                    return ResolveState.InFlight;
                if (e.Response.Outcome == RpcOutcome.Executed)
                {
                    stored = e.Response;
                    return ResolveState.Executed;
                }
                return ResolveState.NotExecuted;
            }
            if (tombs.Contains(id))
                return ResolveState.NotExecuted;
            if (id <= floor || !CompleteHistory)
                return ResolveState.Unknown;
            tombs.Add(id);
            if (id > highest)
                highest = id;
            return ResolveState.NotExecuted;
        }

        public void Ack(ulong upTo)
        {
            ulong up = Math.Min(upTo, highest);
            if (up <= floor)
                return;
            floor = up;
            var drop = entries.Where(kv => kv.Key <= up && kv.Value.State == St.Done).Select(kv => kv.Key).ToList();
            foreach (ulong id in drop)
                entries.Remove(id);
            tombs.RemoveWhere(t => t <= up);
        }
    }

    internal sealed class SimRow
    {
        public long Version = 1;
        public string LastNonce = "";
        public long Epoch;
        public bool Held;
        public string Text = "";
        /// <summary>Every (version, nonce) the database committed for this character, in order.</summary>
        public readonly List<KeyValuePair<long, string>> History = new List<KeyValuePair<long, string>>();
    }

    /// <summary>One thing the model hub did to the database (the commit oracle).</summary>
    internal sealed class SimExecution
    {
        public int HubInstance;
        public ulong RequestId;
        public RpcOp Op;
        public string Character = "";
        public string Nonce = "";
        public DbStatus Status;
        public long Version;
        public long AtMs;
    }

    internal sealed class SimLink : IRpcLink
    {
        public readonly NodeSim Sim;
        public readonly int Id;
        public bool Open = true;
        public readonly Queue<byte[]>[] Queues = new Queue<byte[]>[5];
        /// <summary>For each message waiting in the Save class: the moment before which it is not written (0 = no wait).</summary>
        public readonly Queue<long> SaveHolds = new Queue<long>();
        public readonly List<KeyValuePair<long, byte[]>> ToHub = new List<KeyValuePair<long, byte[]>>();
        public long LastArriveToHub;
        public long LastArriveToNode;
        public long GateOpensAtMs;
        public bool GateOpen;
        public readonly List<ulong> HeldResolves = new List<ulong>();

        public SimLink(NodeSim sim, int id)
        {
            Sim = sim;
            Id = id;
            for (int i = 0; i < Queues.Length; i++)
                Queues[i] = new Queue<byte[]>();
        }

        public bool IsOpen => Open;

        public bool HasRoom(LinkPriority priority, int bytes) => Open && Sim.RoomOk();

        public EnqueueResult Send(byte[] message, LinkPriority priority)
        {
            if (!Open)
                return EnqueueResult.Closed;
            Queues[(int)priority].Enqueue(message);
            long hold = 0;
            if (priority == LinkPriority.Save)
            {
                hold = Sim.FaultsOn && Sim.Rng.NextDouble() < Sim.Profile.SaveHoldChance ? Sim.Clock.NowMs + Sim.Profile.SaveHoldMinMs + Sim.Rng.Next(Sim.Profile.SaveHoldSpanMs) : 0;
                SaveHolds.Enqueue(hold);
            }
            Sim.TraceSend(this, message, priority, hold);
            return EnqueueResult.Queued;
        }
    }

    internal sealed class SimWork
    {
        public SimLink Origin;
        public LinkRequest Request;
        public long ArrivedMs;
        public long DueMs;
        public long Service;
        public bool Running;
        public int HubInstance;
        public long StartedMs;
    }

    internal sealed class SimOwned
    {
        public string Id;
        public long Epoch;
        public long Version = 1;
        public string Text = "";
        public string LastNonce = "";
        public readonly HashSet<string> Nonces = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Every nonce this owner sent for this character and the text it was meant to write (a write that landed late is found by its nonce, and its text is the one the owner then holds).</summary>
        public readonly Dictionary<string, string> Sent = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    internal sealed class NodeSim
    {
        public const string Me = "city-1";
        public const long Gen = 4;
        public const string Incarnation = "0123456789abcdef0123456789abcdef";

        public readonly int Seed;
        public readonly SimProfile Profile;
        public readonly Random Rng;
        public readonly ManualMonotonicClock Clock = new ManualMonotonicClock(1_000);
        public readonly RpcClient Client;
        public readonly NodeOptions Options;
        public readonly NodeTestMetrics Metrics = new NodeTestMetrics();
        public readonly List<string> Violations = new List<string>();
        public readonly List<string> Failures = new List<string>();
        // ---- the hub model
        public int HubInstance = 1;
        private SimLedger ledger = new SimLedger(true);
        private readonly List<SimWork> work = new List<SimWork>();
        private readonly Dictionary<string, SimRow> db = new Dictionary<string, SimRow>(StringComparer.Ordinal);
        public readonly List<SimExecution> Executions = new List<SimExecution>();
        // ---- links
        private SimLink link;
        private int linkCounter;
        private long reconnectAtMs = -1;
        private long hubDownUntilMs;
        private readonly List<KeyValuePair<long, KeyValuePair<SimLink, ClusterMessage>>> toNode = new List<KeyValuePair<long, KeyValuePair<SimLink, ClusterMessage>>>();
        private long nextAckAtMs;
        // ---- the callers
        public readonly HashSet<string> Landed = new HashSet<string>(StringComparer.Ordinal);
        public long Links;
        public long Restarts;
        public long Closes;
        public long Calls;
        public long Unknowns;
        public long Replays;
        public long MaxInFlightSeen;
        public long MaxQueuedSeen;
        public long MaxLedgerSeen;
        private long nonceCounter;
        public bool FaultsOn = true;
        // ---- the story of every request id (only when Trace is on; PASSIVE: it never touches the random generator or the node, so a run with it is the same run)
        public bool Trace;
        private readonly Dictionary<ulong, List<string>> story = new Dictionary<ulong, List<string>>();
        private readonly List<string> timeline = new List<string>();
        private readonly HashSet<ulong> replayed = new HashSet<ulong>();
        private long firstReplayMs = -1;
        public int ReplayedCount => replayed.Count;
        private HashSet<ulong> inflightBefore = new HashSet<ulong>();
        private ulong lastAckSeen;
        private static readonly System.Reflection.FieldInfo InflightField = typeof(RpcClient).GetField("inflight", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        private string Stamp() => "t=" + (Clock.NowMs - 1000).ToString(CultureInfo.InvariantCulture);

        public void Note(ulong id, string what)
        {
            if (!Trace)
                return;
            if (!story.TryGetValue(id, out List<string> l))
                story[id] = l = new List<string>();
            if (l.Count < 80)
                l.Add(Stamp() + " " + what);
        }

        public void NoteGlobal(string what)
        {
            if (Trace && timeline.Count < 50_000)
                timeline.Add(Stamp() + " " + what);
        }

        public void TraceSend(SimLink l, byte[] message, LinkPriority priority, long holdUntil)
        {
            if (!Trace)
                return;
            string held = holdUntil > 0 ? ", the sender is held until t=" + (holdUntil - 1000) : "";
            if (!LinkCodec.TryDecodeFromNode(message, LinkRole.City, null, out ClusterMessage m, out LinkDecodeError e))
                return;
            if (m is LinkRequest q)
                Note(q.RequestId, "queued for the wire on link#" + l.Id + " (" + q.Op + ", class " + priority + ", carries ack " + q.AckedUpTo + held + ")");
            else if (m is LinkResolveRequest rr)
                Note(rr.RequestId, "a resolve-ask queued on link#" + l.Id + " (class " + priority + held + ")");
        }

        private void TraceWire(SimLink l, byte[] message, long arrive)
        {
            if (!Trace || !LinkCodec.TryDecodeFromNode(message, LinkRole.City, null, out ClusterMessage m, out LinkDecodeError e))
                return;
            if (m is LinkRequest q)
                Note(q.RequestId, "written to the wire of link#" + l.Id + ", arrives t=" + (arrive - 1000));
            else if (m is LinkResolveRequest rr)
                Note(rr.RequestId, "a resolve-ask written to the wire of link#" + l.Id + ", arrives t=" + (arrive - 1000));
        }

        private void TraceInflight()
        {
            if (!Trace || InflightField == null)
                return;
            var now = new HashSet<ulong>(((Dictionary<ulong, RpcCall>)InflightField.GetValue(Client)).Keys);
            foreach (ulong id in inflightBefore)
                if (!now.Contains(id))
                    Note(id, "LEFT the node's in-flight set (what the node knows of it is settled from here)");
            foreach (ulong id in now)
                if (!inflightBefore.Contains(id))
                    Note(id, "entered the node's in-flight set");
            inflightBefore = now;
        }

        /// <summary>What happened to the requests the hub refused as replays: the story of the first few, and what the link and the acknowledgements did around the first one.</summary>
        public string ReplayStories()
        {
            var sb = new StringBuilder();
            int shown = 0;
            foreach (ulong id in replayed.OrderBy(x => x))
            {
                if (shown++ >= 3)
                    break;
                sb.AppendLine("  --- the story of request #" + id + ":");
                if (story.TryGetValue(id, out List<string> l))
                    foreach (string line in l)
                        sb.AppendLine("      " + line);
            }
            if (firstReplayMs >= 0)
            {
                sb.AppendLine("  --- the link and the acknowledgements in the 2.5 s before the first replay (t=" + (firstReplayMs - 1000) + "):");
                int lines = 0;
                foreach (string line in timeline)
                {
                    long t = long.Parse(line.Substring(2, line.IndexOf(' ') - 2), CultureInfo.InvariantCulture) + 1000;
                    if (t >= firstReplayMs - 2500 && t <= firstReplayMs + 50 && lines++ < 80)
                        sb.AppendLine("      " + line);
                }
            }
            return sb.ToString();
        }

        public NodeSim(int seed, SimProfile profile)
        {
            Seed = seed;
            Profile = profile;
            Rng = new Random(seed);
            Options = new NodeOptions
            {
                WriteCallBudgetMs = 600,
                ControlCallBudgetMs = 300,
                OrphanTtlMs = 900,
                MaxInFlight = 64,
                MaxQueuedCalls = 512,
                MaxOrphans = 64,
            };
            Client = new RpcClient(Options, LinkRole.City, Clock, null, null, Metrics);
            Client.Timing = new ClusterTiming { RpcMs = 150, HeartbeatMs = 100 };   // the control budget is 2 x T_rpc (300 ms), a write has 600 ms, an orphan is followed for 900 ms
            Client.OnViolation = v => Violations.Add(v);
            nextAckAtMs = Clock.NowMs + 100;
            reconnectAtMs = Clock.NowMs + 1;
        }

        public string NewNonce() => "n" + (++nonceCounter).ToString("D10", CultureInfo.InvariantCulture);

        public bool RoomOk() => Rng.NextDouble() >= Profile.NoRoomChance;

        public SimRow Row(string id)
        {
            if (!db.TryGetValue(id, out SimRow r))
                db[id] = r = new SimRow();
            return r;
        }

        public IReadOnlyDictionary<string, SimRow> Db => db;

        public int LedgerCount => ledger.Count;

        public bool IsLinkUp => link != null && link.Open;

        // =============================================================== one virtual millisecond
        public void Step()
        {
            Clock.Advance(1);
            long now = Clock.NowMs;
            if (FaultsOn)
            {
                if (link != null && link.Open && Rng.NextDouble() < Profile.CloseChance)
                    CloseLink("chaos");
                if (Rng.NextDouble() < Profile.RestartChance)
                    RestartHub();
            }
            if (link == null || !link.Open)
            {
                if (reconnectAtMs >= 0 && now >= reconnectAtMs && now >= hubDownUntilMs)
                    Connect();
            }
            Client.Tick();
            Write(now);
            HubReceive(now);
            HubWork(now);
            NodeReceive(now);
            Heartbeat(now);
            TraceInflight();
            long inflight = Client.InFlightCount, queued = Client.QueuedCount;
            if (inflight > MaxInFlightSeen)
                MaxInFlightSeen = inflight;
            if (queued > MaxQueuedSeen)
                MaxQueuedSeen = queued;
            if (ledger.Count > MaxLedgerSeen)
                MaxLedgerSeen = ledger.Count;
        }

        // =============================================================== the link
        private void Connect()
        {
            link = new SimLink(this, ++linkCounter);
            Links++;
            NoteGlobal("link#" + link.Id + " established");
            link.GateOpensAtMs = Clock.NowMs + Rng.Next(0, Profile.GateMaxMs + 1);
            reconnectAtMs = -1;
            Client.Attach(link);
        }

        private void CloseLink(string why)
        {
            SimLink l = link;
            if (l == null || !l.Open)
                return;
            Closes++;
            NoteGlobal("link#" + l.Id + " closed (" + why + ")");
            l.Open = false;
            // the node's end: nothing more is sent, whatever the hub had not read is gone, whatever the hub answered and the node had not read is gone
            Client.Detach();
            // the hub's end: queued-not-started requests of the link are discarded and tombstoned BEFORE the next link is served; running ones finish
            for (int i = work.Count - 1; i >= 0; i--)
            {
                SimWork w = work[i];
                if (w.Origin == l && !w.Running)
                {
                    ledger.Tombstone(w.Request.RequestId);
                    work.RemoveAt(i);
                }
            }
            toNode.RemoveAll(x => ReferenceEquals(x.Value.Key, l));
            reconnectAtMs = Clock.NowMs + 1 + Rng.Next(0, Profile.ReconnectMaxMs + 1);
        }

        private void RestartHub()
        {
            Restarts++;
            NoteGlobal("the hub restarts (instance " + (HubInstance + 1) + ")");
            CloseLink("restart");
            // a killed process: what had not started never runs; what was running commits or not (a coin) and its answer is lost; the memory is gone
            foreach (SimWork w in work)
                if (w.Running && Rng.Next(2) == 0)
                    Commit(w, false);
            work.Clear();
            HubInstance++;
            ledger = new SimLedger(false);
            hubDownUntilMs = Clock.NowMs + Rng.Next(0, Profile.DownMaxMs + 1);
            toNode.Clear();
        }

        // =============================================================== node -> hub
        private void Write(long now)
        {
            SimLink l = link;
            if (l == null || !l.Open)
                return;
            for (int n = 0; n < 4; n++)
            {
                byte[] bytes = null;
                for (int p = 0; p < l.Queues.Length && bytes == null; p++)
                {
                    if (l.Queues[p].Count == 0)
                        continue;
                    if (p == (int)LinkPriority.Save && l.SaveHolds.Peek() > now)
                        continue;   // the Save class waits; the classes below it in priority are served meanwhile
                    bytes = l.Queues[p].Dequeue();
                    if (p == (int)LinkPriority.Save)
                        l.SaveHolds.Dequeue();
                }
                if (bytes == null)
                    break;
                long arrive = Math.Max(l.LastArriveToHub, now + Rng.Next(0, Profile.MaxLatencyMs + 1));
                l.LastArriveToHub = arrive;
                l.ToHub.Add(new KeyValuePair<long, byte[]>(arrive, bytes));
                TraceWire(l, bytes, arrive);
            }
        }

        private void HubReceive(long now)
        {
            SimLink l = link;
            if (l == null || !l.Open)
                return;
            if (!l.GateOpen && now >= l.GateOpensAtMs)
            {
                l.GateOpen = true;
                foreach (ulong id in l.HeldResolves)
                    AnswerResolve(l, id);
                l.HeldResolves.Clear();
            }
            while (l.ToHub.Count > 0 && l.ToHub[0].Key <= now)
            {
                byte[] bytes = l.ToHub[0].Value;
                l.ToHub.RemoveAt(0);
                if (!LinkCodec.TryDecodeFromNode(bytes, LinkRole.City, null, out ClusterMessage m, out LinkDecodeError error))
                {
                    Failures.Add("the node sent something the hub refuses: " + error);
                    continue;
                }
                switch (m)
                {
                    case LinkRequest q:
                        Submit(l, q, now);
                        break;
                    case LinkResolveRequest q:
                        if (!l.GateOpen)
                        {
                            if (l.HeldResolves.Count < 64)
                                l.HeldResolves.Add(q.RequestId);
                        }
                        else
                            AnswerResolve(l, q.RequestId);
                        break;
                    default:
                        Failures.Add("an unexpected message of the node: " + m.GetType().Name);
                        break;
                }
                if (!l.Open)
                    return;
            }
        }

        private void Submit(SimLink l, LinkRequest q, long now)
        {
            if (q.AckedUpTo > 0)
                ledger.Ack(q.AckedUpTo);
            ulong floorBefore = ledger.Floor;
            SimLedger.Admit admit = ledger.Take(q.RequestId, out LinkResponse stored);
            Note(q.RequestId, "arrives at the hub (link#" + l.Id + ", hub instance " + HubInstance + "): " + admit + " (the hub's floor is " + floorBefore + ", highest seen " + ledger.Highest + ")");
            switch (admit)
            {
                case SimLedger.Admit.Done:
                    ToNode(l, stored, now);
                    return;
                case SimLedger.Admit.InFlight:
                    ToNode(l, LinkResponse.NotRun(q.RequestId, q.Op, RpcOutcome.InFlight), now);
                    return;
                case SimLedger.Admit.Tombstoned:
                    ToNode(l, LinkResponse.NotRun(q.RequestId, q.Op, RpcOutcome.NotExecuted), now);
                    return;
                case SimLedger.Admit.Replayed:
                    Replays++;
                    replayed.Add(q.RequestId);
                    if (firstReplayMs < 0)
                        firstReplayMs = Clock.NowMs;
                    ToNode(l, LinkResponse.NotRun(q.RequestId, q.Op, RpcOutcome.Refused, RefuseReason.Invalid), now);
                    return;
            }
            double x = Rng.NextDouble();
            int service;
            if (x < Profile.StallChance && FaultsOn)
                service = 700 + Rng.Next(500);          // longer than the caller's patience: the caller abandons it, the hub still runs it
            else if (x < Profile.StallChance + Profile.SlowChance && FaultsOn)
                service = 40 + Rng.Next(160);
            else
                service = Rng.Next(0, 7);
            work.Add(new SimWork { Origin = l, Request = q, ArrivedMs = now, DueMs = now + service, Service = service, HubInstance = HubInstance });
        }

        private void AnswerResolve(SimLink l, ulong id)
        {
            ResolveState st = ledger.Resolve(id, out LinkResponse stored);
            Note(id, "the hub answers the resolve-ask: " + st + " (link#" + l.Id + ")");
            ToNode(l, new LinkResolved(id, st, stored), Clock.NowMs);
        }

        // =============================================================== the hub's workers
        private void HubWork(long now)
        {
            if (work.Count == 0)
                return;
            // one lane per character: at most one running, in arrival order; a request starts only when its link's gate is open
            for (int i = 0; i < work.Count; i++)
            {
                SimWork w = work[i];
                if (w.Running)
                {
                    if (now >= w.DueMs)
                    {
                        Commit(w, true);
                        work.RemoveAt(i);
                        i--;
                    }
                    continue;
                }
                if (!w.Origin.GateOpen && w.Origin.Open)
                    continue;
                string lane = w.Request.LaneKey;
                bool busy = false;
                for (int k = 0; k < i; k++)
                    if (work[k].Request.LaneKey == lane && lane.Length > 0)
                    {
                        busy = true;
                        break;
                    }
                if (busy)
                    continue;
                Start(w, now);
            }
        }

        private void Start(SimWork w, long now)
        {
            ledger.MarkRunning(w.Request.RequestId);
            w.Running = true;
            w.StartedMs = now;
            // a deadline that passed before the request started: it never runs (Expired), decided at the start
            w.DueMs = now - w.ArrivedMs > w.Request.DeadlineMs ? now : now + w.Service;
        }

        private void Commit(SimWork w, bool answer)
        {
            LinkRequest q = w.Request;
            LinkResponse resp;
            if (w.StartedMs - w.ArrivedMs > q.DeadlineMs)
                resp = LinkResponse.NotRun(q.RequestId, q.Op, RpcOutcome.Expired);
            else
                resp = Execute(q);
            if (!answer)
                return;
            ledger.Complete(q.RequestId, resp);
            long now = Clock.NowMs;
            // the answer goes to the link the request came from; when that is gone, to the node's current link (the same process)
            SimLink target = w.Origin.Open ? w.Origin : (link != null && link.Open ? link : null);
            if (target != null)
                ToNode(target, resp, now);
        }

        private LinkResponse Execute(LinkRequest q)
        {
            SimExecution ex = new SimExecution { HubInstance = HubInstance, RequestId = q.RequestId, Op = q.Op, AtMs = Clock.NowMs };
            LinkResponse r;
            switch (q.Body)
            {
                case RpcAcquireLease a:
                    {
                        SimRow row = Row(a.CharacterId);
                        if (!row.Held)
                        {
                            row.Held = true;
                            row.Epoch++;
                        }
                        ex.Character = a.CharacterId;
                        ex.Status = DbStatus.Ok;
                        ex.Version = row.Version;
                        r = LinkResponse.Executed(q.RequestId, q.Op, DbStatus.Ok, new RpcGrantResult(new LinkGrant(CharacterOf(a.CharacterId, row), "")));
                        break;
                    }
                case RpcRenewLease n:
                    {
                        SimRow row = Row(n.Token.CharacterId);
                        ex.Character = n.Token.CharacterId;
                        bool ok = row.Held && row.Epoch == n.Token.Epoch;
                        ex.Status = ok ? DbStatus.Ok : DbStatus.Fenced;
                        r = ok ? LinkResponse.Executed(q.RequestId, q.Op, DbStatus.Ok, new RpcRenewResult(30_000)) : LinkResponse.Executed(q.RequestId, q.Op, DbStatus.Fenced, null);
                        break;
                    }
                case RpcSave s:
                    {
                        SimRow row = Row(s.Token.CharacterId);
                        ex.Character = s.Token.CharacterId;
                        ex.Nonce = s.Set.Nonce;
                        DbStatus st;
                        if (!row.Held || row.Epoch != s.Token.Epoch)
                            st = DbStatus.Fenced;
                        else if (row.Version != s.ExpectedVersion)
                            st = DbStatus.Conflict;
                        else
                        {
                            row.Version++;
                            row.LastNonce = s.Set.Nonce;
                            row.Text = s.Set.Sections.Count > 0 ? s.Set.Sections.Values.First() : "";
                            row.History.Add(new KeyValuePair<long, string>(row.Version, s.Set.Nonce));
                            st = DbStatus.Ok;
                        }
                        ex.Status = st;
                        ex.Version = row.Version;
                        r = st == DbStatus.Ok ? LinkResponse.Executed(q.RequestId, q.Op, DbStatus.Ok, new RpcSaveResult(row.Version, 30_000)) : LinkResponse.Executed(q.RequestId, q.Op, st, null);
                        break;
                    }
                case RpcRelease rel:
                    {
                        SimRow row = Row(rel.Token.CharacterId);
                        ex.Character = rel.Token.CharacterId;
                        ex.Nonce = rel.FinalSet != null ? rel.FinalSet.Nonce : "";
                        DbStatus st;
                        if (!row.Held || row.Epoch != rel.Token.Epoch)
                            st = DbStatus.Fenced;
                        else if (rel.FinalSet != null && row.Version != rel.ExpectedVersion)
                            st = DbStatus.Conflict;
                        else
                        {
                            if (rel.FinalSet != null)
                            {
                                row.Version++;
                                row.LastNonce = rel.FinalSet.Nonce;
                                row.Text = rel.FinalSet.Sections.Count > 0 ? rel.FinalSet.Sections.Values.First() : "";
                                row.History.Add(new KeyValuePair<long, string>(row.Version, rel.FinalSet.Nonce));
                            }
                            row.Held = false;
                            st = DbStatus.Ok;
                        }
                        ex.Status = st;
                        ex.Version = row.Version;
                        r = LinkResponse.Executed(q.RequestId, q.Op, st, null);
                        break;
                    }
                case RpcGetCharacterHeader h:
                    {
                        SimRow row = Row(h.CharacterId);
                        ex.Character = h.CharacterId;
                        if (!row.Held)
                        {
                            ex.Status = DbStatus.Ok;
                            // the real hub shows a header only for a character the node holds
                            r = LinkResponse.NotRun(q.RequestId, q.Op, RpcOutcome.Refused, RefuseReason.NotHeld);
                            Executions.Add(ex);
                            return r;
                        }
                        ex.Status = DbStatus.Ok;
                        r = LinkResponse.Executed(q.RequestId, q.Op, DbStatus.Ok, new RpcHeaderResult(CharacterOf(h.CharacterId, row)));
                        break;
                    }
                default:
                    r = LinkResponse.NotRun(q.RequestId, q.Op, RpcOutcome.Refused, RefuseReason.Invalid);
                    break;
            }
            Executions.Add(ex);
            return r;
        }

        private static LinkCharacter CharacterOf(string id, SimRow row)
        {
            var lease = row.Held ? new LinkLease(new HostRef(Me, Gen, "city"), row.Epoch, LeaseState.Active, 30_000) : null;
            return new LinkCharacter(id, "pseud-1", "Hero", row.Version, row.Epoch, row.LastNonce ?? "", "", lease, null, null, null);
        }

        // =============================================================== hub -> node
        private void ToNode(SimLink l, ClusterMessage m, long now)
        {
            if (!l.Open)
                return;
            long arrive = Math.Max(l.LastArriveToNode, now + Rng.Next(0, Profile.MaxLatencyMs + 1));
            l.LastArriveToNode = arrive;
            toNode.Add(new KeyValuePair<long, KeyValuePair<SimLink, ClusterMessage>>(arrive, new KeyValuePair<SimLink, ClusterMessage>(l, m)));
        }

        private void NodeReceive(long now)
        {
            if (toNode.Count == 0)
                return;
            // arrival order is the order they were written per link; across links only the current one matters
            for (int i = 0; i < toNode.Count; i++)
            {
                var entry = toNode[i];
                if (entry.Key > now)
                    continue;
                toNode.RemoveAt(i);
                i--;
                SimLink l = entry.Value.Key;
                if (!l.Open)
                    continue;
                switch (entry.Value.Value)
                {
                    case LinkResponse r:
                        Note(r.RequestId, "the node receives the response (" + r.Outcome + " " + r.Status + ")");
                        Client.OnResponse(r);
                        break;
                    case LinkResolved r:
                        Note(r.RequestId, "the node receives the answer to its resolve-ask (" + r.State + ")");
                        Client.OnResolved(r);
                        break;
                }
            }
        }

        private void Heartbeat(long now)
        {
            if (now < nextAckAtMs)
                return;
            nextAckAtMs = now + 100;
            SimLink l = link;
            if (l == null || !l.Open || !l.GateOpen)
                return;
            ulong ack = Client.AckedUpTo();
            if (Trace && ack != lastAckSeen)
            {
                NoteGlobal("a heartbeat acknowledges up to " + ack + " (the hub has seen up to " + ledger.Highest + ", its floor is " + ledger.Floor + ")");
                lastAckSeen = ack;
            }
            ledger.Ack(ack);   // the heartbeat's ackedUpTo (the hub clamps it to what it has seen)
        }

        // =============================================================== callers (coroutines)
        public IEnumerable<int> CallIter(RpcBody body, int budgetMs, string characterId, SimOwned owned, Action<RpcCallResult> done)
        {
            Calls++;
            var ctx = new RpcReconcileContext { ServerId = Me, Generation = Gen, IsOurNonce = n => owned != null && owned.Nonces.Contains(n) };
            RpcCall call = Client.Begin(body, budgetMs, ctx);
            while (!call.IsDone && Clock.NowMs < call.PatienceEndMs)
                yield return 0;
            RpcCallResult ended = Client.Wait(call);
            Note(call.RequestId, "the caller's call (" + body.GetType().Name + ", patience " + budgetMs + " ms) ends: " + ended.End + (ended.End == RpcCallEnd.Executed && ended.Response != null ? " " + ended.Response.Status : ""));
            done(ended);
        }

        public IEnumerable<int> Sleep(int ms)
        {
            long end = Clock.NowMs + ms;
            while (Clock.NowMs < end)
                yield return 0;
        }

        public void Fail(string what) => Failures.Add(what);

        /// <summary>Reads the header until the hub shows it (what the session layer does to settle an unanswered write). Null header = the hub does not show it.</summary>
        public IEnumerable<int> ReadHeader(SimOwned c, Action<LinkCharacter, bool> done)
        {
            for (int attempt = 0; attempt < 200; attempt++)
            {
                RpcCallResult r = null;
                foreach (int _ in CallIter(new RpcGetCharacterHeader(c.Id), Options.ControlCallBudgetMs, c.Id, c, x => r = x))
                    yield return 0;
                if (r.End == RpcCallEnd.Executed && r.Response.Status == DbStatus.Ok)
                {
                    done(((RpcHeaderResult)r.Response.Body).Header, true);
                    yield break;
                }
                if (r.End == RpcCallEnd.NotRun && r.NotRunOutcome == RpcOutcome.Refused && r.Refuse == RefuseReason.NotHeld)
                {
                    done(null, true);
                    yield break;
                }
                foreach (int _ in Sleep(2 + attempt))
                    yield return 0;
            }
            done(null, false);
        }

        public IEnumerable<int> Take(SimOwned c)
        {
            for (int attempt = 0; attempt < 400; attempt++)
            {
                RpcCallResult r = null;
                foreach (int _ in CallIter(new RpcAcquireLease(c.Id, "city"), Options.WriteCallBudgetMs, c.Id, c, x => r = x))
                    yield return 0;
                if (r.End == RpcCallEnd.Executed && r.Response.Status == DbStatus.Ok)
                {
                    LinkCharacter g = ((RpcGrantResult)r.Response.Body).Grant.Character;
                    c.Epoch = g.Epoch;
                    if (g.Version != c.Version || (g.LastNonce ?? "") != c.LastNonce)
                    {
                        if (g.Version == c.Version + 1 && c.Nonces.Contains(g.LastNonce ?? ""))
                        {
                            // a release (or a write) of ours landed that we were not told about
                            c.Version = g.Version;
                            c.LastNonce = g.LastNonce;
                            c.Text = c.Sent.TryGetValue(g.LastNonce, out string landedText) ? landedText : c.Text;
                            Landed.Add(g.LastNonce);
                        }
                        else
                        {
                            Fail("the grant of " + c.Id + " shows version " + g.Version + " nonce " + g.LastNonce + ", the owner knows " + c.Version + " " + c.LastNonce);
                            yield break;
                        }
                    }
                    yield break;
                }
                if (r.End == RpcCallEnd.Executed)
                {
                    Fail("taking " + c.Id + " ended " + r.Response.Status);
                    yield break;
                }
                foreach (int _ in Sleep(2 + attempt))
                    yield return 0;
            }
            Fail("taking " + c.Id + " never ended");
        }

        public IEnumerable<int> SaveOp(SimOwned c, string text)
        {
            var tried = new List<string>();
            for (int attempt = 0; attempt < 400 && Failures.Count == 0; attempt++)
            {
                string nonce = Profile.ReuseNonce && tried.Count > 0 ? tried[0] : NewNonce();
                if (!tried.Contains(nonce))
                    tried.Add(nonce);
                c.Nonces.Add(nonce);
                c.Sent[nonce] = text;
                var token = new LinkToken(c.Id, "city", c.Epoch);
                RpcCallResult r = null;
                foreach (int _ in CallIter(new RpcSave(token, c.Version, SaveSet.Of(nonce, new Dictionary<string, string> { { "inventory", text } })), Options.WriteCallBudgetMs, c.Id, c, x => r = x))
                    yield return 0;
                bool settle = false;
                switch (r.End)
                {
                    case RpcCallEnd.Executed:
                        if (r.Response.Status == DbStatus.Ok)
                        {
                            long v = ((RpcSaveResult)r.Response.Body).Version;
                            if (v != c.Version + 1)
                            {
                                Fail("a save of " + c.Id + " at version " + c.Version + " answered version " + v);
                                yield break;
                            }
                            Adopt(c, text, nonce, v);
                            yield break;
                        }
                        if (r.Response.Status == DbStatus.Conflict)
                        {
                            settle = true;
                            break;
                        }
                        if (r.Response.Status == DbStatus.Throttled || r.Response.Status == DbStatus.Unavailable || r.Response.Status == DbStatus.Denied)
                            break;
                        Fail("a save of " + c.Id + " ended " + r.Response.Status + " while this node holds the lease (" + r.End + (r.Reconciled ? ", reconciled" : "") + ")");
                        yield break;
                    case RpcCallEnd.Unknown:
                        Unknowns++;
                        settle = true;
                        break;
                    default:
                        break; // NotRun, NeverSent: nothing of THIS attempt ran: another attempt, a new capture
                }
                if (r.IsCorruption)
                {
                    Fail("two-writer corruption reported for " + c.Id + ": " + r.CorruptionDetail);
                    yield break;
                }
                if (settle)
                {
                    LinkCharacter h = null;
                    bool ok = false;
                    foreach (int _ in ReadHeader(c, (hh, k) => { h = hh; ok = k; }))
                        yield return 0;
                    if (!ok)
                    {
                        Fail("the header of " + c.Id + " could not be read");
                        yield break;
                    }
                    if (h == null)
                    {
                        Fail("the hub does not show the header of a character this node holds: " + c.Id);
                        yield break;
                    }
                    if (h.Version == c.Version + 1 && h.LastNonce != null && tried.Contains(h.LastNonce))
                    {
                        Adopt(c, text, h.LastNonce, h.Version);
                        yield break;
                    }
                    if (h.Version != c.Version)
                    {
                        Fail("after an unanswered write the stored version of " + c.Id + " is " + h.Version + " (nonce " + h.LastNonce + "), not " + c.Version + " and not one of our " + tried.Count + " nonces");
                        yield break;
                    }
                }
                foreach (int _ in Sleep(1 + Math.Min(attempt, 20)))
                    yield return 0;
            }
            if (Failures.Count == 0)
                Fail("a save of " + c.Id + " never ended");
        }

        private void Adopt(SimOwned c, string text, string nonce, long version)
        {
            c.Version = version;
            c.Text = text;
            c.LastNonce = nonce;
            Landed.Add(nonce);
        }

        public IEnumerable<int> RenewOp(SimOwned c)
        {
            for (int attempt = 0; attempt < 200 && Failures.Count == 0; attempt++)
            {
                RpcCallResult r = null;
                foreach (int _ in CallIter(new RpcRenewLease(new LinkToken(c.Id, "city", c.Epoch)), Options.ControlCallBudgetMs, c.Id, c, x => r = x))
                    yield return 0;
                if (r.End == RpcCallEnd.Executed)
                {
                    if (r.Response.Status == DbStatus.Ok)
                        yield break;
                    if (r.Response.Status == DbStatus.Throttled || r.Response.Status == DbStatus.Unavailable || r.Response.Status == DbStatus.Denied)
                    {
                        foreach (int _ in Sleep(2))
                            yield return 0;
                        continue;
                    }
                    Fail("a renewal of " + c.Id + " ended " + r.Response.Status + " while this node holds the lease");
                    yield break;
                }
                foreach (int _ in Sleep(2 + attempt))
                    yield return 0;
            }
        }

        public IEnumerable<int> HeaderOp(SimOwned c)
        {
            LinkCharacter h = null;
            bool ok = false;
            foreach (int _ in ReadHeader(c, (hh, k) => { h = hh; ok = k; }))
                yield return 0;
            if (!ok || Failures.Count > 0)
                yield break;
            if (h == null)
            {
                Fail("the hub does not show the header of a character this node holds: " + c.Id);
                yield break;
            }
            if (h.Version != c.Version || (h.LastNonce ?? "") != c.LastNonce)
                Fail("the header of " + c.Id + " shows version " + h.Version + " nonce " + h.LastNonce + ", the owner knows " + c.Version + " " + c.LastNonce);
            if (h.Lease == null || h.Lease.Epoch != c.Epoch)
                Fail("the header of " + c.Id + " shows another lease than the owner's");
        }

        public IEnumerable<int> ReleaseOp(SimOwned c, string text)
        {
            var tried = new List<string>();
            long oldEpoch = c.Epoch;
            for (int attempt = 0; attempt < 400 && Failures.Count == 0; attempt++)
            {
                string nonce = NewNonce();
                tried.Add(nonce);
                c.Nonces.Add(nonce);
                c.Sent[nonce] = text;
                RpcCallResult r = null;
                foreach (int _ in CallIter(new RpcRelease(new LinkToken(c.Id, "city", c.Epoch), c.Version, SaveSet.Of(nonce, new Dictionary<string, string> { { "inventory", text } })), Options.WriteCallBudgetMs, c.Id, c, x => r = x))
                    yield return 0;
                if (r.IsCorruption)
                {
                    Fail("two-writer corruption reported for " + c.Id + ": " + r.CorruptionDetail);
                    yield break;
                }
                bool done = r.End == RpcCallEnd.Executed && r.Response.Status == DbStatus.Ok;
                if (!done)
                {
                    if (r.End == RpcCallEnd.Executed && r.Response.Status != DbStatus.Fenced && r.Response.Status != DbStatus.Conflict
                        && r.Response.Status != DbStatus.Throttled && r.Response.Status != DbStatus.Unavailable && r.Response.Status != DbStatus.Denied)
                    {
                        Fail("a release of " + c.Id + " ended " + r.Response.Status);
                        yield break;
                    }
                    // not answered, or answered with something that may be the node's own doing (a landed release looks 'gone' when the header is not shown): ask the lease again. A lease still held at our epoch has not been released.
                    if (r.End == RpcCallEnd.Unknown)
                        Unknowns++;
                    foreach (int _ in Sleep(2))
                        yield return 0;
                    foreach (int _ in Take(c))   // idempotent: the same grant while we hold it; a new epoch (and the state the release stored) when it was released
                        yield return 0;
                    if (Failures.Count > 0)
                        yield break;
                    if (c.Epoch == oldEpoch)
                        continue;   // still held at the same epoch: the release did not land (a late write of ours may have moved the version: Take() adopted it): another attempt at the version we know now
                    // released and taken again: Take() adopted the version of the landed release (the nonce must be one of ours)
                    c.Text = text;
                    yield break;
                }
                // Ok: released at version + 1
                c.Version++;
                c.Text = text;
                c.LastNonce = nonce;
                Landed.Add(nonce);
                foreach (int _ in Take(c))
                    yield return 0;
                yield break;
            }
            if (Failures.Count == 0)
                Fail("a release of " + c.Id + " never ended");
        }

        // =============================================================== the run
        public IEnumerable<int> Worker(int wid, List<SimOwned> mine, Random rng, long[] done, int total)
        {
            foreach (SimOwned c in mine)
                foreach (int _ in Take(c))
                    yield return 0;
            long counter = 0;
            while (done[0] < total && Failures.Count == 0)
            {
                double x = rng.NextDouble();
                SimOwned c = mine[rng.Next(mine.Count)];
                string text = "w" + wid + "-" + (counter++);
                IEnumerable<int> op;
                if (x < 0.55)
                    op = SaveOp(c, text);
                else if (x < 0.72)
                    op = RenewOp(c);
                else if (x < 0.88)
                    op = HeaderOp(c);
                else
                    op = ReleaseOp(c, text);
                foreach (int _ in op)
                    yield return 0;
                done[0]++;
            }
        }

        /// <summary>Runs <paramref name="total"/> caller operations; returns the virtual milliseconds it took.</summary>
        public long Run(int total, int maxVirtualMs = 4_000_000)
        {
            var done = new long[1];
            var owned = new List<List<SimOwned>>();
            var workers = new List<IEnumerator<int>>();
            for (int w = 0; w < Profile.Workers; w++)
            {
                var mine = new List<SimOwned>();
                for (int k = 0; k < Profile.CharactersPerWorker; k++)
                    mine.Add(new SimOwned { Id = new string((char)('a' + (w % 6)), 8) + w.ToString("D4", CultureInfo.InvariantCulture) + k.ToString("D4", CultureInfo.InvariantCulture) + "0000000000000000" });
                owned.Add(mine);
                workers.Add(Worker(w, mine, new Random(Seed * 31 + w + 1), done, total).GetEnumerator());
            }
            Owned = owned;
            long start = Clock.NowMs;
            var alive = new bool[workers.Count];
            for (int i = 0; i < alive.Length; i++)
                alive[i] = true;
            int running = workers.Count;
            while (running > 0 && Clock.NowMs - start < maxVirtualMs && Failures.Count == 0)
            {
                Step();
                for (int i = 0; i < workers.Count; i++)
                    if (alive[i] && !workers[i].MoveNext())
                    {
                        alive[i] = false;
                        running--;
                    }
            }
            if (Failures.Count == 0 && running > 0)
                Fail("the workers did not finish within " + maxVirtualMs + " virtual ms (" + running + " still running)");
            return Clock.NowMs - start;
        }

        public List<List<SimOwned>> Owned = new List<List<SimOwned>>();

        /// <summary>No more faults: the node settles whatever is still in flight.</summary>
        public void Quiesce(int maxVirtualMs = 120_000)
        {
            FaultsOn = false;
            long end = Clock.NowMs + maxVirtualMs;
            // the link comes back, the hub answers fast, the memory of the node drains: the orphans are forgotten at their TTL
            while (Clock.NowMs < end && (Client.InFlightCount > 0 || Client.QueuedCount > 0 || !IsLinkUp || work.Count > 0))
                Step();
            long settle = Clock.NowMs + 400;
            while (Clock.NowMs < settle)
                Step();
            // what a session does before its next write: read the header and adopt a write of its own that landed late (an abandoned request that the hub ran after the caller had moved on)
            var settlers = new List<IEnumerator<int>>();
            foreach (List<SimOwned> mine in Owned)
                foreach (SimOwned c in mine)
                    settlers.Add(FinalSettle(c).GetEnumerator());
            int left = settlers.Count;
            var alive = new bool[settlers.Count];
            for (int i = 0; i < alive.Length; i++)
                alive[i] = true;
            long limit = Clock.NowMs + maxVirtualMs;
            while (left > 0 && Clock.NowMs < limit)
            {
                Step();
                for (int i = 0; i < settlers.Count; i++)
                    if (alive[i] && !settlers[i].MoveNext())
                    {
                        alive[i] = false;
                        left--;
                    }
            }
            long tail = Clock.NowMs + 400;
            while (Clock.NowMs < tail && (Client.InFlightCount > 0 || Client.QueuedCount > 0 || work.Count > 0))
                Step();
        }

        private IEnumerable<int> FinalSettle(SimOwned c)
        {
            for (int round = 0; round < 3; round++)
            {
                LinkCharacter h = null;
                bool ok = false;
                foreach (int _ in ReadHeader(c, (hh, k) => { h = hh; ok = k; }))
                    yield return 0;
                if (!ok || h == null)
                    yield break;
                if (h.Version == c.Version + 1 && h.LastNonce != null && c.Nonces.Contains(h.LastNonce))
                {
                    Adopt(c, c.Sent.TryGetValue(h.LastNonce, out string landedText) ? landedText : c.Text, h.LastNonce, h.Version);
                    continue;
                }
                yield break;
            }
        }



        /// <summary>The prefix of the one problem that a caller who repeats a nonce can cause (see <see cref="SimProfile.ReuseNonce"/>).</summary>
        public const string NonceTwice = "NONCE-TWICE: ";

        /// <summary>Every invariant of the simulation; a list of the ones that do not hold.</summary>
        public List<string> Check()
        {
            var problems = new List<string>(Failures);
            var allIds = new HashSet<ulong>();
            foreach (SimExecution e in Executions)
                if (!allIds.Add(e.RequestId))
                    problems.Add("request " + e.RequestId + " ran more than once at the hub (" + e.Op + ")");
            var byNonce = new Dictionary<string, List<SimExecution>>(StringComparer.Ordinal);
            foreach (SimExecution e in Executions)
                if (!string.IsNullOrEmpty(e.Nonce) && (e.Op == RpcOp.Save || e.Op == RpcOp.Release))
                {
                    if (!byNonce.TryGetValue(e.Nonce, out List<SimExecution> l))
                        byNonce[e.Nonce] = l = new List<SimExecution>();
                    l.Add(e);
                }
            foreach (KeyValuePair<string, List<SimExecution>> kv in byNonce)
            {
                if (kv.Value.Count != 1)
                    problems.Add(NonceTwice + "the write " + kv.Key + " reached the database " + kv.Value.Count + " times: requests " + string.Join(", ", kv.Value.Select(x => "#" + x.RequestId + " " + x.Status + " (hub instance " + x.HubInstance + ")")) + " (a resend of a non-idempotent request that was not proven dead)");
                int applied = kv.Value.Count(x => x.Status == DbStatus.Ok);
                if (applied > 1)
                    problems.Add("the write " + kv.Key + " was APPLIED " + applied + " times");
            }
            foreach (SimExecution e in Executions)
                if ((e.Op == RpcOp.Save || e.Op == RpcOp.Release) && e.Status == DbStatus.Ok && !string.IsNullOrEmpty(e.Nonce) && !Landed.Contains(e.Nonce))
                    problems.Add("a write landed that no caller adopted: " + e.Nonce + " (request " + e.RequestId + ")");
            foreach (string landed in Landed)
                if (!byNonce.TryGetValue(landed, out List<SimExecution> l) || !l.Any(x => x.Status == DbStatus.Ok))
                    problems.Add("a write a caller adopted as landed is not in the hub's record: " + landed);
            foreach (List<SimOwned> mine in Owned)
                foreach (SimOwned c in mine)
                {
                    SimRow row = Row(c.Id);
                    if (row.Version != c.Version)
                        problems.Add("version of " + c.Id + ": the database holds " + row.Version + ", the owner was told " + c.Version);
                    if ((row.LastNonce ?? "") != c.LastNonce)
                        problems.Add("last nonce of " + c.Id + ": the database holds " + row.LastNonce + ", the owner was told " + c.LastNonce);
                    if (row.Text != c.Text)
                        problems.Add("text of " + c.Id + ": the database holds " + row.Text + ", the owner was told " + c.Text);
                    for (int i = 1; i < row.History.Count; i++)
                        if (row.History[i].Key != row.History[i - 1].Key + 1)
                            problems.Add("the versions of " + c.Id + " are not consecutive");
                }
            if (Violations.Count > 0)
                problems.Add("the node saw protocol violations: " + string.Join("; ", Violations.Take(3)));
            if (Replays > 0 && !Profile.AllowReplays)
                problems.Add("the hub refused " + Replays + " request(s) as replays: the node sent an id at or below what it had acknowledged");
            foreach (SimExecution e in Executions)
                if (replayed.Contains(e.RequestId))
                    problems.Add("request " + e.RequestId + " was refused as a replay AND ran (" + e.Op + ")");
            if (MaxInFlightSeen > Options.MaxInFlight)
                problems.Add("more requests in flight than the cap: " + MaxInFlightSeen);
            if (MaxQueuedSeen > Options.MaxQueuedCalls)
                problems.Add("more requests queued than the cap: " + MaxQueuedSeen);
            if (Client.InFlightCount != 0 || Client.QueuedCount != 0)
                problems.Add("the node is not quiet: in flight " + Client.InFlightCount + ", queued " + Client.QueuedCount);
            return problems;
        }

        public string Summary() =>
            Profile.Name + " seed " + Seed.ToString(CultureInfo.InvariantCulture) + ": " + Calls + " calls, " + Executions.Count + " executions at the hub, " + Links + " links, " + Closes + " closes, " + Restarts + " hub restarts, " + Unknowns + " unknown outcomes, "
            + Client.Resolves + " resolves, max in flight " + MaxInFlightSeen + ", max queued " + MaxQueuedSeen + ", max hub memory " + MaxLedgerSeen;
    }

    [TestFixture]
    public class ClusterNodeSimTests
    {
        private static int EnvInt(string name, int fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 ? n : fallback;
        }

        private static readonly SimProfile[] Profiles =
        {
            new SimProfile { Name = "calm" },
            new SimProfile { Name = "churn", CloseChance = 0.01, RestartChance = 0.0005, MaxLatencyMs = 6 },
            new SimProfile { Name = "restarts", CloseChance = 0.002, RestartChance = 0.004, DownMaxMs = 120, ReconnectMaxMs = 60 },
            new SimProfile { Name = "slow-hub", CloseChance = 0.003, RestartChance = 0.0004, SlowChance = 0.25, StallChance = 0.03, MaxLatencyMs = 8, SaveHoldChance = 0.02 },
            new SimProfile { Name = "cramped", CloseChance = 0.004, RestartChance = 0.0008, NoRoomChance = 0.4, Workers = 40, CharactersPerWorker = 2, SaveHoldChance = 0.02 },
            new SimProfile { Name = "starved-sender", CloseChance = 0.002, RestartChance = 0.0003, SaveHoldChance = 0.08, SlowChance = 0.05 },
        };

        private static void RunOne(SimProfile profile, int seed, int calls, bool print)
        {
            var sim = new NodeSim(seed, profile);
            long ms = sim.Run(calls);
            sim.Quiesce();
            List<string> problems = sim.Check();
            string summary = sim.Summary() + " in " + ms + " virtual ms";
            if (print)
            {
                TestContext.Out.WriteLine("SIM " + summary);
                Console.Error.WriteLine("SIM " + summary);
            }
            if (problems.Count > 0)
                Assert.Fail("SIM FAILED (replay with SM_NODE_SIM_SEED=" + seed + ", profile " + profile.Name + "): " + string.Join("\n  ", problems.Take(8)) + "\n" + summary + StoriesOf(sim, profile, seed, calls));
        }

        /// <summary>When the hub refused replays: the same seed once more with the story of every request id switched on (a passive record: the run is the same run), and the story of the requests concerned.</summary>
        private static string StoriesOf(NodeSim failed, SimProfile profile, int seed, int calls)
        {
            if (failed.Replays == 0)
                return "";
            var again = new NodeSim(seed, profile) { Trace = true };
            again.Run(calls);
            again.Quiesce();
            return "\n" + again.ReplayStories();
        }

        [TestCaseSource(nameof(ProfileNames))]
        public void ManySeeds_NoRequestRunsTwice_NoNonceRunsTwice_NoAcknowledgedWriteIsLost(string profileName)
        {
            SimProfile profile = Profiles.First(p => p.Name == profileName);
            int first = EnvInt("SM_NODE_SIM_SEED", 1000);
            int seeds = EnvInt("SM_NODE_SIM_SEEDS", 24);
            int calls = EnvInt("SM_NODE_SIM_CALLS", 400);
            for (int i = 0; i < seeds; i++)
                RunOne(profile, first + i, calls, i == 0);
        }

        public static IEnumerable<string> ProfileNames() => Profiles.Select(p => p.Name);

        [Test]
        public void TheSimulation_IsDeterministic_TheSameSeedPlaysTheSameRun_SoAFailingSeedIsAReproduction()
        {
            string first = null;
            for (int round = 0; round < 2; round++)
            {
                var sim = new NodeSim(31337, Profiles.First(p => p.Name == "churn"));
                long ms = sim.Run(300);
                sim.Quiesce();
                string run = sim.Summary() + " in " + ms + " virtual ms; " + string.Join(",", sim.Executions.Take(200).Select(e => e.RequestId + e.Op.ToString() + e.Status));
                if (round == 0)
                    first = run;
                else
                    Assert.AreEqual(first, run, "two runs of one seed differ: the simulation is not deterministic, a failing seed would not reproduce");
            }
        }

        [Test]
        public void AnOrphanThatIsForgottenWhileItsRequestStillWaitsInTheSendQueue_IsRefusedAsAReplay_NeverRun_AndNothingElseIsAffected()
        {
            // The safety net under the acknowledgements. Forgetting an orphan (its TTL is over) acknowledges its id; if the request itself is still in the node's send queue (a message of the Save class that the sender has not got to), the hub, when it finally
            // arrives, finds an id at or below its floor and refuses it: it NEVER runs, and the node ignores the answer for an id it no longer follows. In production this does not happen (the TTL is T_lease, a stalled write closes the link long before), but if it did,
            // nothing would be lost or doubled: this profile BREAKS the relation on purpose (a request waits 700 to 1299 ms, the orphan is forgotten after 900) and every other invariant of the simulation must still hold.
            var profile = new SimProfile { Name = "wide-hold", CloseChance = 0.002, RestartChance = 0.0003, SlowChance = 0.05, SaveHoldChance = 0.12, SaveHoldMinMs = 700, SaveHoldSpanMs = 600, AllowReplays = true };
            int seeds = EnvInt("SM_NODE_SIM_SEEDS", 24);
            long replays = 0;
            for (int i = 0; i < seeds; i++)
            {
                var sim = new NodeSim(7000 + i, profile);
                sim.Run(500);
                sim.Quiesce();
                List<string> problems = sim.Check();
                if (problems.Count > 0)
                    Assert.Fail("seed " + (7000 + i) + ": " + string.Join("\n  ", problems.Take(6)) + "\n" + sim.Summary());
                replays += sim.ReplayedCount;
            }
            Assert.Greater(replays, 0, "the profile does show the case it is about: a request that arrives after its orphan was forgotten");
            TestContext.Out.WriteLine("WIDE-HOLD: " + replays + " request(s) refused as replays over " + seeds + " seeds, none of them ran, every other invariant held");
        }

        [Test]
        public void ACallerWhoRepeatsANonce_AfterGivingUpOnARequestThatStillRuns_ReachesTheHubTwice_ButNeverAppliesItTwice()
        {
            // This is how the soak once showed 'a save reached the database twice': the caller gave up on a write the hub was still holding, found no trace of it in the header, and sent the SAME capture again; the hub ran both (one applied, the other a
            // conflict). The version is a compare-and-swap, so the effect is once; and the session layer makes a new capture with a new nonce for every attempt, so it never repeats a nonce. A NEW nonce per attempt (every other test here) removes it.
            var profile = new SimProfile { Name = "reuse", CloseChance = 0.002, RestartChance = 0.0003, SlowChance = 0.05, StallChance = 0, SaveHoldChance = 0.1, ReuseNonce = true };
            int seeds = EnvInt("SM_NODE_SIM_SEEDS", 24);
            int twice = 0;
            for (int i = 0; i < seeds; i++)
            {
                var sim = new NodeSim(5000 + i, profile);
                sim.Run(500);
                sim.Quiesce();
                foreach (string problem in sim.Check())
                {
                    if (problem.StartsWith(NodeSim.NonceTwice, StringComparison.Ordinal))
                        twice++;
                    else
                        Assert.Fail("seed " + (5000 + i) + ": the only thing a repeated nonce may cause is a second EXECUTION of it, not this: " + problem + StoriesOf(sim, profile, 5000 + i, 500));
                }
            }
            Assert.Greater(twice, 0, "with callers that repeat a nonce the simulation does show a nonce reaching the hub twice: it is the signature of the caller, not of the node");
        }

        [Test]
        [Timeout(600_000)]
        public void OneLongRun_OfAHundredThousandCalls_WithEveryKindOfFault()
        {
            int seed = EnvInt("SM_NODE_SIM_LONG_SEED", 2026);
            int calls = EnvInt("SM_NODE_SIM_LONG_CALLS", 100_000);
            var profile = new SimProfile { Name = "long", CloseChance = 0.003, RestartChance = 0.0004, SlowChance = 0.08, StallChance = 0.006, NoRoomChance = 0.08, SaveHoldChance = 0.01, Workers = 16 };
            RunOne(profile, seed, calls, true);
        }
    }
}
#endif
