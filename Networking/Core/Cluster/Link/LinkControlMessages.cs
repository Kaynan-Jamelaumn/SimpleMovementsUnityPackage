#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    // The control plane of an established link: liveness, the report after a (re)connect, takeover, redirects, runs and policy.
    // Every class is immutable and validated at construction (see ClusterMessage); every Read caps counts and lengths before it allocates.

    /// <summary>Node to hub, every T_hb: "I am alive, this is my load, I have processed the responses up to <see cref="AckedUpTo"/>".</summary>
    public sealed class LinkHeartbeat : ClusterMessage
    {
        /// <summary>Counts up from 1 on a link.</summary>
        public ulong Seq { get; }
        /// <summary>The highest requestId such that the node has fully processed the responses of every request up to it (the hub may forget their results).</summary>
        public ulong AckedUpTo { get; }
        public LinkLoad Load { get; }

        public LinkHeartbeat(ulong seq, ulong ackedUpTo, LinkLoad load)
        {
            if (seq == 0)
                throw Check.Bad("seq");
            Seq = seq;
            AckedUpTo = ackedUpTo;
            Load = load ?? throw Check.Bad("load");
        }

        public override LinkOpcode Opcode => LinkOpcode.Heartbeat;

        public override void Write(FrameWriter w)
        {
            w.U64(Seq).U64(AckedUpTo);
            Load.Write(w);
        }

        public static LinkHeartbeat Read(FrameReader r) => new LinkHeartbeat(r.U64(), r.U64(), LinkLoad.Read(r));
    }

    /// <summary>Hub to node: the answer to a heartbeat.</summary>
    public sealed class LinkHeartbeatAck : ClusterMessage
    {
        /// <summary>The <see cref="LinkHeartbeat.Seq"/> it answers (lets the node measure the round trip on its own clock).</summary>
        public ulong EchoSeq { get; }
        /// <summary>The hub's own counter of acks on this link.</summary>
        public ulong HubSeq { get; }

        public LinkHeartbeatAck(ulong echoSeq, ulong hubSeq)
        {
            if (echoSeq == 0 || hubSeq == 0)
                throw Check.Bad("seq");
            EchoSeq = echoSeq;
            HubSeq = hubSeq;
        }

        public override LinkOpcode Opcode => LinkOpcode.HeartbeatAck;

        public override void Write(FrameWriter w) => w.U64(EchoSeq).U64(HubSeq);

        public static LinkHeartbeatAck Read(FrameReader r) => new LinkHeartbeatAck(r.U64(), r.U64());
    }

    /// <summary>
    /// Node to hub, right after every Welcome: what the node holds. The hub reconciles it with the database (a session it does not know is closed by telling the node). The incarnation and the generation repeat what the
    /// node authenticated with: the hub closes the link if they differ.
    /// </summary>
    public sealed class LinkNodeReport : ClusterMessage
    {
        public string IncarnationId { get; }
        public long Generation { get; }
        public IReadOnlyList<LinkSessionInfo> Sessions { get; }
        public IReadOnlyList<LinkRunInfo> Runs { get; }
        public LinkCapacity Capacity { get; }

        public LinkNodeReport(string incarnationId, long generation, IReadOnlyList<LinkSessionInfo> sessions, IReadOnlyList<LinkRunInfo> runs, LinkCapacity capacity)
        {
            IncarnationId = Check.Hex32(incarnationId, "incarnationId");
            Generation = Check.Positive(generation, "generation");
            Capacity = capacity ?? throw Check.Bad("capacity");

            var s = new List<LinkSessionInfo>();
            if (sessions != null)
            {
                if (sessions.Count > ClusterLimits.MaxReportSessions)
                    throw Check.Bad("sessions");
                var keys = new HashSet<long>();
                var characters = new HashSet<string>(StringComparer.Ordinal);
                foreach (LinkSessionInfo i in sessions)
                {
                    if (i == null || !keys.Add(i.ConnKey) || !characters.Add(i.CharacterId))
                        throw Check.Bad("sessions");
                    s.Add(i);
                }
            }
            Sessions = s;

            var l = new List<LinkRunInfo>();
            if (runs != null)
            {
                if (runs.Count > ClusterLimits.MaxReportRuns)
                    throw Check.Bad("runs");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (LinkRunInfo i in runs)
                {
                    if (i == null || !ids.Add(i.RunId))
                        throw Check.Bad("runs");
                    l.Add(i);
                }
            }
            Runs = l;
        }

        public override LinkOpcode Opcode => LinkOpcode.NodeReport;

        public override void Write(FrameWriter w)
        {
            w.String(IncarnationId, ClusterLimits.HexIdChars).I64(Generation);
            w.VarUInt((ulong)Sessions.Count);
            foreach (LinkSessionInfo s in Sessions)
                s.Write(w);
            w.VarUInt((ulong)Runs.Count);
            foreach (LinkRunInfo run in Runs)
                run.Write(w);
            Capacity.Write(w);
        }

        public static LinkNodeReport Read(FrameReader r)
        {
            string incarnation = r.String(ClusterLimits.HexIdChars);
            long generation = r.I64();
            int n = r.Count(ClusterLimits.MaxReportSessions, LinkSessionInfo.MinBytes);
            var sessions = new List<LinkSessionInfo>(n);
            for (int i = 0; i < n; i++)
                sessions.Add(LinkSessionInfo.Read(r));
            int m = r.Count(ClusterLimits.MaxReportRuns, LinkRunInfo.MinBytes);
            var runs = new List<LinkRunInfo>(m);
            for (int i = 0; i < m; i++)
                runs.Add(LinkRunInfo.Read(r));
            return new LinkNodeReport(incarnation, generation, sessions, runs, LinkCapacity.Read(r));
        }
    }

    /// <summary>Hub to node: stop, or the hub is stopping. Valid before and after Welcome.</summary>
    public sealed class LinkShutdown : ClusterMessage
    {
        public ShutdownReason Reason { get; }

        public LinkShutdown(ShutdownReason reason)
        {
            Reason = Check.Defined(reason, "reason");
        }

        public override LinkOpcode Opcode => LinkOpcode.Shutdown;

        public override void Write(FrameWriter w) => w.U8((byte)Reason);

        public static LinkShutdown Read(FrameReader r) => new LinkShutdown(Check.ReadEnum<ShutdownReason>(r, "reason"));
    }

    /// <summary>Hub to node: takeover. The character is wanted elsewhere: capture its state, close the session (kicking the old connection) and release it with the normal Release request.</summary>
    public sealed class LinkReleaseCharacter : ClusterMessage
    {
        public string CharacterId { get; }
        /// <summary>The epoch the hub saw the node hold (a node that holds another epoch answers with the normal Release and gets Fenced).</summary>
        public long Epoch { get; }

        public LinkReleaseCharacter(string characterId, long epoch)
        {
            CharacterId = Check.Hex32(characterId, "characterId");
            Epoch = Check.Positive(epoch, "epoch");
        }

        public override LinkOpcode Opcode => LinkOpcode.ReleaseCharacter;

        public override void Write(FrameWriter w) => w.String(CharacterId, ClusterLimits.HexIdChars).I64(Epoch);

        public static LinkReleaseCharacter Read(FrameReader r) => new LinkReleaseCharacter(r.String(ClusterLimits.HexIdChars), r.I64());
    }

    /// <summary>Hub to node, the source side of a redirect: how it ended.</summary>
    public sealed class LinkTransferResolved : ClusterMessage
    {
        public string TransferId { get; }
        public string CharacterId { get; }
        public TransferResolution Outcome { get; }

        public LinkTransferResolved(string transferId, string characterId, TransferResolution outcome)
        {
            TransferId = Check.Hex32(transferId, "transferId");
            CharacterId = Check.Hex32(characterId, "characterId");
            WireEnums.Encode(outcome); // a resolution without a wire number cannot be sent
            Outcome = outcome;
        }

        public override LinkOpcode Opcode => LinkOpcode.TransferResolved;

        public override void Write(FrameWriter w) => w.String(TransferId, ClusterLimits.HexIdChars).String(CharacterId, ClusterLimits.HexIdChars).U8(WireEnums.Encode(Outcome));

        public static LinkTransferResolved Read(FrameReader r)
        {
            string transferId = r.String(ClusterLimits.HexIdChars);
            string characterId = r.String(ClusterLimits.HexIdChars);
            if (!WireEnums.TryDecode(r.U8(), out TransferResolution outcome))
                throw Check.Bad("outcome");
            return new LinkTransferResolved(transferId, characterId, outcome);
        }
    }

    /// <summary>
    /// Hub to node: a run was allocated on this node (spec O2). The members are PSEUDONYMS OF THIS NODE (the hub converts them: the node never learns who they are or which pseudonym a member has elsewhere). The preset (<see cref="Mode"/>)
    /// is a key of the catalog both processes ship; <see cref="MaxPlayers"/> is the hub's capacity for the run (the node never chooses it, spec O8). A node answers with <see cref="LinkRunReady"/>, or does not (the hub then rolls the allocation back).
    /// A node trusts this message only because it came over the authenticated hub link.
    /// </summary>
    public sealed class LinkPrepareRun : ClusterMessage
    {
        public string RunId { get; }
        public string Mode { get; }
        public IReadOnlyList<string> Members { get; }
        /// <summary>How many players the run may hold (at least the members).</summary>
        public int MaxPlayers { get; }
        /// <summary>How long the run may stay unopened (a duration on the node's clock).</summary>
        public uint ExpiresInMs { get; }

        public LinkPrepareRun(string runId, string mode, IReadOnlyList<string> members, int maxPlayers, uint expiresInMs)
        {
            RunId = Check.RunId(runId, "runId");
            Mode = Check.Id(mode, "mode", max: ClusterLimits.MaxRunKeyChars);
            Members = LinkRunInfo.CheckMembers(members);
            if (Members.Count == 0)
                throw Check.Bad("members");
            MaxPlayers = (int)Check.InRange(maxPlayers, Members.Count, ClusterLimits.MaxRunPlayers, "maxPlayers");
            ExpiresInMs = Check.AtMost(expiresInMs, ClusterLimits.MaxDurationMs, "expiresInMs");
        }

        public override LinkOpcode Opcode => LinkOpcode.PrepareRun;

        public override void Write(FrameWriter w)
        {
            w.String(RunId, ClusterLimits.MaxRunIdChars).String(Mode, ClusterLimits.MaxRunKeyChars);
            LinkRunInfo.WriteMembers(w, Members);
            w.U32((uint)MaxPlayers).U32(ExpiresInMs);
        }

        public static LinkPrepareRun Read(FrameReader r)
        {
            string id = r.String(ClusterLimits.MaxRunIdChars);
            string mode = r.String(ClusterLimits.MaxRunKeyChars);
            IReadOnlyList<string> members = LinkRunInfo.ReadMembers(r);
            uint max = r.U32();
            if (max > ClusterLimits.MaxRunPlayers)
                throw Check.Bad("maxPlayers");
            return new LinkPrepareRun(id, mode, members, (int)max, r.U32());
        }
    }

    /// <summary>Dungeon node to hub: the run was prepared (the ack of <see cref="LinkPrepareRun"/>, spec O5). The hub opens it for its members; no ack in time and the hub rolls the allocation back.</summary>
    public sealed class LinkRunReady : ClusterMessage
    {
        public string RunId { get; }

        public LinkRunReady(string runId)
        {
            RunId = Check.RunId(runId, "runId");
        }

        public override LinkOpcode Opcode => LinkOpcode.RunReady;

        public override void Write(FrameWriter w) => w.String(RunId, ClusterLimits.MaxRunIdChars);

        public static LinkRunReady Read(FrameReader r) => new LinkRunReady(r.String(ClusterLimits.MaxRunIdChars));
    }

    /// <summary>Dungeon node to hub: the run is over and how (spec O5). The hub closes it, releases the capacity and prunes the row later. A duplicate or a run the hub does not know is harmless.</summary>
    public sealed class LinkRunEnded : ClusterMessage
    {
        public string RunId { get; }
        public RunEndKind How { get; }

        public LinkRunEnded(string runId, RunEndKind how)
        {
            RunId = Check.RunId(runId, "runId");
            How = Check.Defined(how, "how");
        }

        public override LinkOpcode Opcode => LinkOpcode.RunEnded;

        public override void Write(FrameWriter w) => w.String(RunId, ClusterLimits.MaxRunIdChars).U8((byte)How);

        public static LinkRunEnded Read(FrameReader r) => new LinkRunEnded(r.String(ClusterLimits.MaxRunIdChars), Check.ReadEnum<RunEndKind>(r, "how"));
    }

    /// <summary>Hub to node: the run is over.</summary>
    public sealed class LinkCloseRun : ClusterMessage
    {
        public string RunId { get; }

        public LinkCloseRun(string runId)
        {
            RunId = Check.RunId(runId, "runId");
        }

        public override LinkOpcode Opcode => LinkOpcode.CloseRun;

        public override void Write(FrameWriter w) => w.String(RunId, ClusterLimits.MaxRunIdChars);

        public static LinkCloseRun Read(FrameReader r) => new LinkCloseRun(r.String(ClusterLimits.MaxRunIdChars));
    }

    /// <summary>Hub to node: a snapshot of what the hub wants the node to do now. A node applies the one with the highest <see cref="Seq"/> and ignores older ones.</summary>
    public sealed class LinkPolicy : ClusterMessage
    {
        public ulong Seq { get; }
        /// <summary>No new logins (the hub also refuses them).</summary>
        public bool Maintenance { get; }
        /// <summary>Save and release players, take no new ones.</summary>
        public bool Draining { get; }
        /// <summary>Pseudonyms whose players must be kicked and refused.</summary>
        public IReadOnlyList<string> Banned { get; }

        public LinkPolicy(ulong seq, bool maintenance, bool draining, IReadOnlyList<string> banned)
        {
            if (seq == 0)
                throw Check.Bad("seq");
            Seq = seq;
            Maintenance = maintenance;
            Draining = draining;
            var list = new List<string>();
            if (banned != null)
            {
                if (banned.Count > ClusterLimits.MaxBannedPseudonyms)
                    throw Check.Bad("banned");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string b in banned)
                {
                    Check.Id(b, "banned");
                    if (!seen.Add(b))
                        throw Check.Bad("banned");
                    list.Add(b);
                }
            }
            Banned = list;
        }

        public override LinkOpcode Opcode => LinkOpcode.Policy;

        public override void Write(FrameWriter w)
        {
            w.U64(Seq).Bool(Maintenance).Bool(Draining).VarUInt((ulong)Banned.Count);
            foreach (string b in Banned)
                w.String(b, ClusterLimits.MaxIdChars);
        }

        public static LinkPolicy Read(FrameReader r)
        {
            ulong seq = r.U64();
            bool maintenance = r.Bool();
            bool draining = r.Bool();
            int n = r.Count(ClusterLimits.MaxBannedPseudonyms, 2);
            var banned = new List<string>(n);
            for (int i = 0; i < n; i++)
                banned.Add(r.String(ClusterLimits.MaxIdChars));
            return new LinkPolicy(seq, maintenance, draining, banned);
        }
    }
}
#endif
