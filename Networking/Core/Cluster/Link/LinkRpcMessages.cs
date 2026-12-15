#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    // The request/response plane: database operations a node asks of the hub, exactly-once.
    // What a node can NOT say is as important as what it can: no time (the only duration is the request's relative deadline), no account, no host identity (server id and generation are the authenticated link's),
    // no secret or hash, no destination address, no wall-clock moment. DbResult.Message is not sent either (it can name other hosts and epochs).

    // ====================================================================== bodies of the requests (node -> hub)
    /// <summary>The body of a request: one per <see cref="RpcOp"/>. Written after the request's envelope; read by <see cref="RpcBodies"/>.</summary>
    public abstract class RpcBody : ILinkWire
    {
        public abstract RpcOp Op { get; }

        /// <summary>The lane key the request must carry: the character id for a character operation, empty otherwise (see <see cref="LaneKind"/>).</summary>
        public abstract string LaneKey { get; }

        public abstract void Write(FrameWriter w);
    }

    /// <summary>AcquireLease: take a character with the grant the hub made for this connection. The account is the grant's; the lease time is the hub's.</summary>
    public sealed class RpcAcquireLease : RpcBody
    {
        public string CharacterId { get; }
        /// <summary>What the node hosts for this character ("city", "dungeon:12"...). The hub checks it against the node's role.</summary>
        public string Realm { get; }

        public RpcAcquireLease(string characterId, string realm)
        {
            CharacterId = Check.Hex32(characterId, "characterId");
            Realm = Check.Id(realm, "realm");
        }

        public override RpcOp Op => RpcOp.AcquireLease;
        public override string LaneKey => CharacterId;

        public override void Write(FrameWriter w) => w.String(CharacterId, ClusterLimits.HexIdChars).String(Realm, ClusterLimits.MaxIdChars);

        public static RpcAcquireLease Read(FrameReader r) => new RpcAcquireLease(r.String(ClusterLimits.HexIdChars), r.String(ClusterLimits.MaxIdChars));
    }

    /// <summary>RenewLease(token).</summary>
    public sealed class RpcRenewLease : RpcBody
    {
        public LinkToken Token { get; }

        public RpcRenewLease(LinkToken token)
        {
            Token = token ?? throw Check.Bad("token");
        }

        public override RpcOp Op => RpcOp.RenewLease;
        public override string LaneKey => Token.CharacterId;

        public override void Write(FrameWriter w) => Token.Write(w);

        public static RpcRenewLease Read(FrameReader r) => new RpcRenewLease(LinkToken.Read(r));
    }

    /// <summary>Save(token, expectedVersion, set).</summary>
    public sealed class RpcSave : RpcBody
    {
        public LinkSaveItem Item { get; }
        public LinkToken Token => Item.Token;
        public long ExpectedVersion => Item.ExpectedVersion;
        public SaveSet Set => Item.Set;

        public RpcSave(LinkToken token, long expectedVersion, SaveSet set, SectionPolicy policy = null)
        {
            Item = new LinkSaveItem(token, expectedVersion, set, policy);
        }

        public override RpcOp Op => RpcOp.Save;
        public override string LaneKey => Token.CharacterId;

        public override void Write(FrameWriter w) => Item.Write(w);

        public static RpcSave Read(FrameReader r, SectionPolicy policy = null)
        {
            LinkSaveItem i = LinkSaveItem.Read(r, policy);
            return new RpcSave(i.Token, i.ExpectedVersion, i.Set, policy);
        }
    }

    /// <summary>Release(token, expectedVersion, finalSet): the last save (optional) and the end of the lease.</summary>
    public sealed class RpcRelease : RpcBody
    {
        public LinkToken Token { get; }
        public long ExpectedVersion { get; }
        /// <summary>Null = release without a last save.</summary>
        public SaveSet FinalSet { get; }

        public RpcRelease(LinkToken token, long expectedVersion, SaveSet finalSet, SectionPolicy policy = null)
        {
            Token = token ?? throw Check.Bad("token");
            ExpectedVersion = Check.NonNegative(expectedVersion, "expectedVersion");
            FinalSet = finalSet == null ? null : ModelCodec.CheckSet(finalSet, ModelCodec.Policy(policy), "save");
        }

        public override RpcOp Op => RpcOp.Release;
        public override string LaneKey => Token.CharacterId;

        public override void Write(FrameWriter w)
        {
            Token.Write(w);
            w.I64(ExpectedVersion).Bool(FinalSet != null);
            if (FinalSet != null)
                ModelCodec.WriteSaveSet(w, FinalSet);
        }

        public static RpcRelease Read(FrameReader r, SectionPolicy policy = null)
        {
            SectionPolicy p = ModelCodec.Policy(policy);
            LinkToken token = LinkToken.Read(r);
            long expected = r.I64();
            SaveSet set = null;
            if (r.Bool())
            {
                long budget = long.MaxValue;
                set = ModelCodec.ReadSaveSet(r, p, ref budget);
            }
            return new RpcRelease(token, expected, set, p);
        }
    }

    /// <summary>SaveMany(items): one to eight characters in one transaction. The lane key is empty: the hub runs it as a barrier across their lanes.</summary>
    public sealed class RpcSaveMany : RpcBody
    {
        public IReadOnlyList<LinkSaveItem> Items { get; }

        public RpcSaveMany(IReadOnlyList<LinkSaveItem> items)
        {
            if (items == null || items.Count == 0 || items.Count > ClusterLimits.MaxSaveManyItems)
                throw Check.Bad("items");
            var list = new List<LinkSaveItem>(items.Count);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            long total = 0;
            foreach (LinkSaveItem i in items)
            {
                if (i == null || !ids.Add(i.Token.CharacterId))
                    throw Check.Bad("items");
                total += ModelCodec.SetBytes(i.Set);
                if (total > ClusterLimits.MaxSaveManyBytes)
                    throw new ProtocolException("A trade larger than allowed.");
                list.Add(i);
            }
            Items = list;
        }

        public override RpcOp Op => RpcOp.SaveMany;
        public override string LaneKey => "";

        public override void Write(FrameWriter w)
        {
            w.VarUInt((ulong)Items.Count);
            foreach (LinkSaveItem i in Items)
                i.Write(w);
        }

        public static RpcSaveMany Read(FrameReader r, SectionPolicy policy = null)
        {
            SectionPolicy p = ModelCodec.Policy(policy);
            int n = r.Count(ClusterLimits.MaxSaveManyItems, LinkSaveItem.MinBytes);
            long budget = ClusterLimits.MaxSaveManyBytes;
            var list = new List<LinkSaveItem>(n);
            for (int i = 0; i < n; i++)
                list.Add(LinkSaveItem.Read(r, p, ref budget));
            return new RpcSaveMany(list);
        }
    }

    /// <summary>
    /// BeginTransfer: the final state and where the character goes, by NODE ID (or, for a node that only knows the KIND of place it wants, by <see cref="DestRole"/>) and, for a dungeon, the run id. The hub resolves the
    /// destination's address, generation and realm from its own registry and makes the transfer id and the secret itself; the node learns none of them.
    /// <para>Exactly one of <see cref="DestNodeId"/> and <see cref="DestRole"/> is given. <see cref="DestRole"/> is only <see cref="LinkRole.City"/> (a dungeon sends a character back to "a" city: the hub picks a live one, spec O3) and then
    /// <see cref="RunId"/> is empty.</para>
    /// </summary>
    public sealed class RpcBeginTransfer : RpcBody
    {
        public LinkSaveItem Item { get; }
        public LinkToken Token => Item.Token;
        public long ExpectedVersion => Item.ExpectedVersion;
        public SaveSet FinalSet => Item.Set;
        /// <summary>The destination node ("" when <see cref="DestRole"/> is set).</summary>
        public string DestNodeId { get; }
        /// <summary>The hub-allocated run the character joins ("" = none).</summary>
        public string RunId { get; }
        /// <summary>None, or City: "any live city node" (then <see cref="DestNodeId"/> and <see cref="RunId"/> are empty).</summary>
        public LinkRole DestRole { get; }

        public RpcBeginTransfer(LinkToken token, long expectedVersion, SaveSet finalSet, string destNodeId, string runId, LinkRole destRole = LinkRole.None, SectionPolicy policy = null)
        {
            Item = new LinkSaveItem(token, expectedVersion, finalSet, policy);
            if (destRole != LinkRole.None && destRole != LinkRole.City)
                throw Check.Bad("destRole");
            DestRole = destRole;
            DestNodeId = Check.Id(destNodeId, "destNodeId", allowEmpty: destRole != LinkRole.None);
            RunId = Check.RunId(runId, "runId", allowEmpty: true);
            if (destRole != LinkRole.None && (DestNodeId.Length != 0 || RunId.Length != 0))
                throw Check.Bad("destination");
        }

        public override RpcOp Op => RpcOp.BeginTransfer;
        public override string LaneKey => Token.CharacterId;

        public override void Write(FrameWriter w)
        {
            Item.Write(w);
            w.String(DestNodeId, ClusterLimits.MaxIdChars).String(RunId, ClusterLimits.MaxRunIdChars).U8((byte)DestRole);
        }

        public static RpcBeginTransfer Read(FrameReader r, SectionPolicy policy = null)
        {
            LinkSaveItem i = LinkSaveItem.Read(r, policy);
            string dest = r.String(ClusterLimits.MaxIdChars);
            string run = r.String(ClusterLimits.MaxRunIdChars);
            LinkRole role = (LinkRole)r.U8();
            return new RpcBeginTransfer(i.Token, i.ExpectedVersion, i.Set, dest, run, role, policy);
        }
    }

    /// <summary>
    /// AllocateRun (spec O2): the city asks for a dungeon run for these members. Idempotent by <see cref="ShareKey"/>: the same key returns the SAME run until it closes, so party members and joiners reuse it and a repeat after a lost answer is safe.
    /// The members are PSEUDONYMS of this node's logged-in clients; the hub validates them against the link's live clients. The preset is a key into a catalog both processes ship; the capacity of the run is the hub's (spec O8: the request carries no capacity, the node cannot reserve more than the preset allows).
    /// </summary>
    public sealed class RpcAllocateRun : RpcBody
    {
        private readonly List<string> members;

        /// <summary>The portal's idempotency / share key: <see cref="Validate.Id(string,int)"/> text of at most <see cref="ClusterLimits.MaxRunKeyChars"/> characters.</summary>
        public string ShareKey { get; }
        /// <summary>The run's mode (a key of the preset catalog).</summary>
        public string PresetKey { get; }
        public IReadOnlyList<string> Members => members;

        public RpcAllocateRun(string shareKey, string presetKey, IReadOnlyList<string> members)
        {
            ShareKey = Check.Id(shareKey, "shareKey", max: ClusterLimits.MaxRunKeyChars);
            PresetKey = Check.Id(presetKey, "presetKey", max: ClusterLimits.MaxRunKeyChars);
            this.members = new List<string>(LinkRunInfo.CheckMembers(members));
            if (this.members.Count == 0)
                throw Check.Bad("members");
        }

        public override RpcOp Op => RpcOp.AllocateRun;
        public override string LaneKey => "";

        public override void Write(FrameWriter w)
        {
            w.String(ShareKey, ClusterLimits.MaxRunKeyChars).String(PresetKey, ClusterLimits.MaxRunKeyChars);
            LinkRunInfo.WriteMembers(w, members);
        }

        public static RpcAllocateRun Read(FrameReader r)
        {
            string share = r.String(ClusterLimits.MaxRunKeyChars);
            string preset = r.String(ClusterLimits.MaxRunKeyChars);
            return new RpcAllocateRun(share, preset, LinkRunInfo.ReadMembers(r));
        }
    }

    /// <summary>AcceptTransfer(characterId, transferId): the destination takes the character. The hub supplies who the destination is (the link) and the hash of the secret the client redeemed with.</summary>
    public sealed class RpcAcceptTransfer : RpcBody
    {
        public string CharacterId { get; }
        public string TransferId { get; }

        public RpcAcceptTransfer(string characterId, string transferId)
        {
            CharacterId = Check.Hex32(characterId, "characterId");
            TransferId = Check.Hex32(transferId, "transferId");
        }

        public override RpcOp Op => RpcOp.AcceptTransfer;
        public override string LaneKey => CharacterId;

        public override void Write(FrameWriter w) => w.String(CharacterId, ClusterLimits.HexIdChars).String(TransferId, ClusterLimits.HexIdChars);

        public static RpcAcceptTransfer Read(FrameReader r) => new RpcAcceptTransfer(r.String(ClusterLimits.HexIdChars), r.String(ClusterLimits.HexIdChars));
    }

    /// <summary>AbortTransfer(token, transferId): the source takes the character back.</summary>
    public sealed class RpcAbortTransfer : RpcBody
    {
        public LinkToken Token { get; }
        public string TransferId { get; }

        public RpcAbortTransfer(LinkToken token, string transferId)
        {
            Token = token ?? throw Check.Bad("token");
            TransferId = Check.Hex32(transferId, "transferId");
        }

        public override RpcOp Op => RpcOp.AbortTransfer;
        public override string LaneKey => Token.CharacterId;

        public override void Write(FrameWriter w)
        {
            Token.Write(w);
            w.String(TransferId, ClusterLimits.HexIdChars);
        }

        public static RpcAbortTransfer Read(FrameReader r) => new RpcAbortTransfer(LinkToken.Read(r), r.String(ClusterLimits.HexIdChars));
    }

    /// <summary>GetCharacterHeader(characterId): the reconcile read. The hub answers only for a character the node holds a lease, ticket or grant for.</summary>
    public sealed class RpcGetCharacterHeader : RpcBody
    {
        public string CharacterId { get; }

        public RpcGetCharacterHeader(string characterId)
        {
            CharacterId = Check.Hex32(characterId, "characterId");
        }

        public override RpcOp Op => RpcOp.GetCharacterHeader;
        public override string LaneKey => CharacterId;

        public override void Write(FrameWriter w) => w.String(CharacterId, ClusterLimits.HexIdChars);

        public static RpcGetCharacterHeader Read(FrameReader r) => new RpcGetCharacterHeader(r.String(ClusterLimits.HexIdChars));
    }

    /// <summary>Report: evidence for the hub's aggregation. The kind is from a closed list; the hub clips the detail, forces the server id to the authenticated node and rate-limits the rows.</summary>
    public sealed class RpcReport : RpcBody
    {
        public ReportKind Kind { get; }
        /// <summary>The character the evidence is about ("" = none).</summary>
        public string CharacterId { get; }
        public string Detail { get; }

        public RpcReport(ReportKind kind, string characterId, string detail)
        {
            Kind = Check.Defined(kind, "kind");
            CharacterId = Check.Hex32(characterId, "characterId", allowEmpty: true);
            Detail = Check.Text(detail, "detail", ClusterLimits.MaxReportDetailChars);
        }

        public override RpcOp Op => RpcOp.Report;
        public override string LaneKey => "";

        public override void Write(FrameWriter w) => w.U8((byte)Kind).String(CharacterId, ClusterLimits.HexIdChars).String(Detail, ClusterLimits.MaxReportDetailChars);

        public static RpcReport Read(FrameReader r) => new RpcReport(Check.ReadEnum<ReportKind>(r, "kind"), r.String(ClusterLimits.HexIdChars), r.String(ClusterLimits.MaxReportDetailChars));
    }

    /// <summary>Reads the body of a request by its operation.</summary>
    public static class RpcBodies
    {
        public static RpcBody Read(RpcOp op, FrameReader r, SectionPolicy policy = null)
        {
            SectionPolicy p = ModelCodec.Policy(policy);
            switch (op)
            {
                case RpcOp.AcquireLease: return RpcAcquireLease.Read(r);
                case RpcOp.RenewLease: return RpcRenewLease.Read(r);
                case RpcOp.Save: return RpcSave.Read(r, p);
                case RpcOp.Release: return RpcRelease.Read(r, p);
                case RpcOp.SaveMany: return RpcSaveMany.Read(r, p);
                case RpcOp.BeginTransfer: return RpcBeginTransfer.Read(r, p);
                case RpcOp.AcceptTransfer: return RpcAcceptTransfer.Read(r);
                case RpcOp.AbortTransfer: return RpcAbortTransfer.Read(r);
                case RpcOp.GetCharacterHeader: return RpcGetCharacterHeader.Read(r);
                case RpcOp.Report: return RpcReport.Read(r);
                case RpcOp.AllocateRun: return RpcAllocateRun.Read(r);
                default: throw Check.Bad("operation");
            }
        }
    }

    // ====================================================================== results (hub -> node)
    /// <summary>The result of an operation that ran and succeeded (or, for SaveMany, failed at one item). Which type to expect is decided by the operation and the status: see <see cref="RpcResults"/>.</summary>
    public abstract class RpcResult : ILinkWire
    {
        public abstract void Write(FrameWriter w);
    }

    /// <summary>AcquireLease, AcceptTransfer and AbortTransfer: authority over the character.</summary>
    public sealed class RpcGrantResult : RpcResult
    {
        public LinkGrant Grant { get; }

        public RpcGrantResult(LinkGrant grant)
        {
            Grant = grant ?? throw Check.Bad("grant");
        }

        public override void Write(FrameWriter w) => Grant.Write(w);

        public static RpcGrantResult Read(FrameReader r, SectionPolicy policy = null) => new RpcGrantResult(LinkGrant.Read(r, policy));
    }

    /// <summary>RenewLease: the lease lives this much longer (a duration; the hub's TTL).</summary>
    public sealed class RpcRenewResult : RpcResult
    {
        public uint LeaseRemainingMs { get; }

        public RpcRenewResult(uint leaseRemainingMs)
        {
            LeaseRemainingMs = Check.AtMost(leaseRemainingMs, ClusterLimits.MaxDurationMs, "leaseRemainingMs");
        }

        public override void Write(FrameWriter w) => w.U32(LeaseRemainingMs);

        public static RpcRenewResult Read(FrameReader r) => new RpcRenewResult(r.U32());
    }

    /// <summary>Save: the new version (and how long the lease now lives: a save renews it).</summary>
    public sealed class RpcSaveResult : RpcResult
    {
        public long Version { get; }
        public uint LeaseRemainingMs { get; }

        public RpcSaveResult(long version, uint leaseRemainingMs)
        {
            Version = Check.Positive(version, "version");
            LeaseRemainingMs = Check.AtMost(leaseRemainingMs, ClusterLimits.MaxDurationMs, "leaseRemainingMs");
        }

        public override void Write(FrameWriter w) => w.I64(Version).U32(LeaseRemainingMs);

        public static RpcSaveResult Read(FrameReader r) => new RpcSaveResult(r.I64(), r.U32());
    }

    /// <summary>SaveMany that committed: the new version of each character, in the order of the items.</summary>
    public sealed class RpcSaveManyResult : RpcResult
    {
        public IReadOnlyList<long> Versions { get; }

        public RpcSaveManyResult(IReadOnlyList<long> versions)
        {
            if (versions == null || versions.Count == 0 || versions.Count > ClusterLimits.MaxSaveManyItems)
                throw Check.Bad("versions");
            var list = new List<long>(versions.Count);
            foreach (long v in versions)
                list.Add(Check.Positive(v, "version"));
            Versions = list;
        }

        public override void Write(FrameWriter w)
        {
            w.VarUInt((ulong)Versions.Count);
            foreach (long v in Versions)
                w.I64(v);
        }

        public static RpcSaveManyResult Read(FrameReader r)
        {
            int n = r.Count(ClusterLimits.MaxSaveManyItems, 8);
            var list = new List<long>(n);
            for (int i = 0; i < n; i++)
                list.Add(r.I64());
            return new RpcSaveManyResult(list);
        }
    }

    /// <summary>SaveMany that did not commit: which item stopped it (-1 = none in particular). Nothing was written.</summary>
    public sealed class RpcSaveManyFailure : RpcResult
    {
        public int FailedIndex { get; }

        public RpcSaveManyFailure(int failedIndex)
        {
            FailedIndex = (int)Check.InRange(failedIndex, -1, ClusterLimits.MaxSaveManyItems - 1, "failedIndex");
        }

        public override void Write(FrameWriter w) => w.I32(FailedIndex);

        public static RpcSaveManyFailure Read(FrameReader r) => new RpcSaveManyFailure(r.I32());
    }

    /// <summary>BeginTransfer: the transfer id, how long the ticket lives (a duration), the character's epoch and, for a dungeon destination, the run id (not secret, but only ever sent to the nodes that need it). No secret, no hash, no address.</summary>
    public sealed class RpcBeginTransferResult : RpcResult
    {
        public string TransferId { get; }
        public uint ExpiresInMs { get; }
        public long Epoch { get; }
        /// <summary>The run the character is going to ("" = a city destination).</summary>
        public string RunId { get; }

        public RpcBeginTransferResult(string transferId, uint expiresInMs, long epoch, string runId = "")
        {
            TransferId = Check.Hex32(transferId, "transferId");
            ExpiresInMs = Check.AtMost(expiresInMs, ClusterLimits.MaxDurationMs, "expiresInMs");
            Epoch = Check.Positive(epoch, "epoch");
            RunId = Check.RunId(runId, "runId", allowEmpty: true);
        }

        public override void Write(FrameWriter w) => w.String(TransferId, ClusterLimits.HexIdChars).U32(ExpiresInMs).I64(Epoch).String(RunId, ClusterLimits.MaxRunIdChars);

        public static RpcBeginTransferResult Read(FrameReader r) => new RpcBeginTransferResult(r.String(ClusterLimits.HexIdChars), r.U32(), r.I64(), r.String(ClusterLimits.MaxRunIdChars));
    }

    /// <summary>
    /// AllocateRun that the hub answered (status Ok): see <see cref="AllocateOutcome"/>. <c>Ok</c> carries the run id and the destination node id and no refusal; <c>Refused</c> carries a reason and no ids; <c>NoCapacity</c> and <c>Unknown</c> carry nothing else.
    /// </summary>
    public sealed class RpcAllocateRunResult : RpcResult
    {
        public AllocateOutcome Outcome { get; }
        public AllocateRefusal Refusal { get; }
        /// <summary>The hub-allocated run ("run:..."), only with <see cref="AllocateOutcome.Ok"/>.</summary>
        public string RunId { get; }
        /// <summary>The dungeon node that hosts it, only with <see cref="AllocateOutcome.Ok"/>.</summary>
        public string DestNodeId { get; }

        public RpcAllocateRunResult(AllocateOutcome outcome, AllocateRefusal refusal, string runId, string destNodeId)
        {
            Outcome = Check.Defined(outcome, "outcome");
            Refusal = Check.Defined(refusal, "refusal");
            RunId = Check.RunId(runId, "runId", allowEmpty: true);
            DestNodeId = Check.Id(destNodeId, "destNodeId", allowEmpty: true);
            if (outcome == AllocateOutcome.Refused ? refusal == AllocateRefusal.None : refusal != AllocateRefusal.None)
                throw Check.Bad("refusal");
            bool ok = outcome == AllocateOutcome.Ok;
            if (ok != (RunId.Length != 0) || ok != (DestNodeId.Length != 0))
                throw Check.Bad("run");
        }

        public static RpcAllocateRunResult Ok(string runId, string destNodeId) => new RpcAllocateRunResult(AllocateOutcome.Ok, AllocateRefusal.None, runId, destNodeId);

        public static RpcAllocateRunResult NoCapacity() => new RpcAllocateRunResult(AllocateOutcome.NoCapacity, AllocateRefusal.None, "", "");

        public static RpcAllocateRunResult Refused(AllocateRefusal refusal) => new RpcAllocateRunResult(AllocateOutcome.Refused, refusal, "", "");

        public static RpcAllocateRunResult Unknown() => new RpcAllocateRunResult(AllocateOutcome.Unknown, AllocateRefusal.None, "", "");

        public override void Write(FrameWriter w) => w.U8((byte)Outcome).U8((byte)Refusal).String(RunId, ClusterLimits.MaxRunIdChars).String(DestNodeId, ClusterLimits.MaxIdChars);

        public static RpcAllocateRunResult Read(FrameReader r) =>
            new RpcAllocateRunResult(Check.ReadEnum<AllocateOutcome>(r, "outcome"), Check.ReadEnum<AllocateRefusal>(r, "refusal"), r.String(ClusterLimits.MaxRunIdChars), r.String(ClusterLimits.MaxIdChars));
    }

    /// <summary>GetCharacterHeader: the character without its sections.</summary>
    public sealed class RpcHeaderResult : RpcResult
    {
        public LinkCharacter Header { get; }

        public RpcHeaderResult(LinkCharacter header)
        {
            if (header == null || header.SectionCount != 0)
                throw Check.Bad("header");
            Header = header;
        }

        public override void Write(FrameWriter w) => Header.Write(w);

        public static RpcHeaderResult Read(FrameReader r, SectionPolicy policy = null) => new RpcHeaderResult(LinkCharacter.Read(r, policy));
    }

    /// <summary>Which result body an operation has: decided by the operation and by whether the database said Ok.</summary>
    public static class RpcResults
    {
        /// <summary>The type of the result body of <paramref name="op"/> (null = no body). Only SaveMany has a body when the status is not Ok.</summary>
        public static Type Expected(RpcOp op, bool statusOk)
        {
            if (!statusOk)
                return op == RpcOp.SaveMany ? typeof(RpcSaveManyFailure) : null;
            switch (op)
            {
                case RpcOp.AcquireLease:
                case RpcOp.AcceptTransfer:
                case RpcOp.AbortTransfer:
                    return typeof(RpcGrantResult);
                case RpcOp.RenewLease: return typeof(RpcRenewResult);
                case RpcOp.Save: return typeof(RpcSaveResult);
                case RpcOp.SaveMany: return typeof(RpcSaveManyResult);
                case RpcOp.BeginTransfer: return typeof(RpcBeginTransferResult);
                case RpcOp.GetCharacterHeader: return typeof(RpcHeaderResult);
                case RpcOp.AllocateRun: return typeof(RpcAllocateRunResult);
                case RpcOp.Release:
                case RpcOp.Report:
                    return null;
                default: throw Check.Bad("operation");
            }
        }

        public static bool Matches(RpcOp op, bool statusOk, RpcResult body)
        {
            Type expected = Expected(op, statusOk);
            return body == null ? expected == null : body.GetType() == expected;
        }

        public static RpcResult Read(RpcOp op, bool statusOk, FrameReader r, SectionPolicy policy = null)
        {
            Type t = Expected(op, statusOk);
            if (t == null)
                return null;
            if (t == typeof(RpcGrantResult)) return RpcGrantResult.Read(r, policy);
            if (t == typeof(RpcRenewResult)) return RpcRenewResult.Read(r);
            if (t == typeof(RpcSaveResult)) return RpcSaveResult.Read(r);
            if (t == typeof(RpcSaveManyResult)) return RpcSaveManyResult.Read(r);
            if (t == typeof(RpcSaveManyFailure)) return RpcSaveManyFailure.Read(r);
            if (t == typeof(RpcBeginTransferResult)) return RpcBeginTransferResult.Read(r);
            if (t == typeof(RpcHeaderResult)) return RpcHeaderResult.Read(r, policy);
            if (t == typeof(RpcAllocateRunResult)) return RpcAllocateRunResult.Read(r);
            throw Check.Bad("operation");
        }
    }

    // ====================================================================== the envelopes
    /// <summary>
    /// Node to hub: one operation. <see cref="RequestId"/> counts up from 1 for the node's incarnation and is never reused; <see cref="DeadlineMs"/> is RELATIVE (how long the hub may still START it: a request that has waited longer is dropped
    /// and tombstoned); the lane key is the character id (or empty) and must match the body; <see cref="AckedUpTo"/> lets the hub forget the results of requests the node has fully processed.
    /// </summary>
    public sealed class LinkRequest : ClusterMessage
    {
        public ulong RequestId { get; }
        public uint DeadlineMs { get; }
        public ulong AckedUpTo { get; }
        public RpcBody Body { get; }
        public RpcOp Op => Body.Op;
        public string LaneKey => Body.LaneKey;

        public LinkRequest(ulong requestId, uint deadlineMs, ulong ackedUpTo, RpcBody body)
        {
            if (requestId == 0)
                throw Check.Bad("requestId");
            if (ackedUpTo >= requestId)
                throw Check.Bad("ackedUpTo");
            RequestId = requestId;
            DeadlineMs = Check.AtMost(deadlineMs, ClusterLimits.MaxRequestDeadlineMs, "deadlineMs");
            AckedUpTo = ackedUpTo;
            Body = body ?? throw Check.Bad("body");
        }

        public override LinkOpcode Opcode => LinkOpcode.Request;

        public override LinkTrafficClass TrafficClass => RpcOps.Get(Op).Traffic;

        public override void Write(FrameWriter w)
        {
            w.U64(RequestId).U32(DeadlineMs).U8((byte)Op).String(LaneKey, ClusterLimits.MaxIdChars).U64(AckedUpTo);
            Body.Write(w);
        }

        public static LinkRequest Read(FrameReader r, SectionPolicy policy = null)
        {
            ulong id = r.U64();
            uint deadline = r.U32();
            if (!RpcOps.TryGet(r.U8(), out RpcOpInfo info))
                throw Check.Bad("operation");
            string lane = r.String(ClusterLimits.MaxIdChars);
            ulong acked = r.U64();
            RpcBody body = RpcBodies.Read(info.Op, r, policy);
            if (!string.Equals(lane, body.LaneKey, StringComparison.Ordinal))
                throw Check.Bad("laneKey");
            return new LinkRequest(id, deadline, acked, body);
        }
    }

    /// <summary>
    /// Hub to node: the answer to a request. A request that did not run (<see cref="RpcOutcome.NotExecuted"/>, <see cref="RpcOutcome.InFlight"/>, <see cref="RpcOutcome.Expired"/>, <see cref="RpcOutcome.Busy"/>, <see cref="RpcOutcome.Refused"/>) carries
    /// the status Ok as a placeholder and no body; only a refusal carries a reason. A request that ran carries the database's status and, if the status is Ok, the result of its operation.
    /// </summary>
    public sealed class LinkResponse : ClusterMessage
    {
        public ulong RequestId { get; }
        /// <summary>The operation the request asked for (the node checks it against its own record of the request).</summary>
        public RpcOp Op { get; }
        public RpcOutcome Outcome { get; }
        public DbStatus Status { get; }
        public RefuseReason Refuse { get; }
        /// <summary>The result (null when there is none).</summary>
        public RpcResult Body { get; }

        public LinkResponse(ulong requestId, RpcOp op, RpcOutcome outcome, DbStatus status, RefuseReason refuse, RpcResult body)
        {
            if (requestId == 0)
                throw Check.Bad("requestId");
            RequestId = requestId;
            if (!RpcOps.TryGet((byte)op, out RpcOpInfo _))
                throw Check.Bad("operation");
            Op = op;
            Outcome = Check.Defined(outcome, "outcome");
            WireEnums.Encode(status);
            Status = status;
            Refuse = Check.Defined(refuse, "refusal");
            if (outcome == RpcOutcome.Refused ? refuse == RefuseReason.None : refuse != RefuseReason.None)
                throw Check.Bad("refusal");
            if (outcome == RpcOutcome.Executed)
            {
                if (!RpcResults.Matches(op, status == DbStatus.Ok, body))
                    throw Check.Bad("result");
            }
            else if (status != DbStatus.Ok || body != null)
                throw Check.Bad("result");
            Body = body;
        }

        /// <summary>The request ran.</summary>
        public static LinkResponse Executed(ulong requestId, RpcOp op, DbStatus status, RpcResult body) =>
            new LinkResponse(requestId, op, RpcOutcome.Executed, status, RefuseReason.None, body);

        /// <summary>The request did not run.</summary>
        public static LinkResponse NotRun(ulong requestId, RpcOp op, RpcOutcome outcome, RefuseReason refuse = RefuseReason.None) =>
            new LinkResponse(requestId, op, outcome, DbStatus.Ok, refuse, null);

        public override LinkOpcode Opcode => LinkOpcode.Response;

        public override void Write(FrameWriter w)
        {
            w.U64(RequestId).U8((byte)Op).U8((byte)Outcome).U8(WireEnums.Encode(Status)).U8((byte)Refuse);
            if (Body != null)
                Body.Write(w);
        }

        public static LinkResponse Read(FrameReader r, SectionPolicy policy = null)
        {
            ulong id = r.U64();
            if (!RpcOps.TryGet(r.U8(), out RpcOpInfo info))
                throw Check.Bad("operation");
            RpcOutcome outcome = Check.ReadEnum<RpcOutcome>(r, "outcome");
            DbStatus status = ModelCodec.ReadStatus(r);
            RefuseReason refuse = Check.ReadEnum<RefuseReason>(r, "refusal");
            RpcResult body = outcome == RpcOutcome.Executed ? RpcResults.Read(info.Op, status == DbStatus.Ok, r, policy) : null;
            return new LinkResponse(id, info.Op, outcome, status, refuse, body);
        }
    }

    /// <summary>
    /// Node to hub: "I got no answer for this request" (after T_rpc). The hub answers with <see cref="LinkResolved"/>.
    /// <para><b>Ordering.</b> The sender serves its traffic classes strictly in order, so a question that travels in a HIGHER class than the request it asks about overtakes it exactly when it is needed (the request still waits in the queue, or is a chunked
    /// message under way): the hub would then see a Resolve for an id it has never heard of and could not tell "still coming" from "I restarted and forgot". A resolve therefore travels in the class of the request it asks about
    /// (<see cref="LinkResolveRequest(ulong, RpcOp)"/>: first in first out inside a class), and the hub answers an id it has not seen with <c>NotExecuted</c> and tombstones it (bounded), as documented in CLUSTER_WIRE.md.
    /// A resolve built without the operation travels at the LOWEST class (it can never overtake anything).</para>
    /// </summary>
    public sealed class LinkResolveRequest : ClusterMessage
    {
        private readonly LinkTrafficClass trafficClass;

        public ulong RequestId { get; }

        public LinkResolveRequest(ulong requestId)
            : this(requestId, LinkTrafficClass.Admin)
        {
        }

        /// <summary>A question about a request of operation <paramref name="op"/>: it travels in that operation's class.</summary>
        public LinkResolveRequest(ulong requestId, RpcOp op)
            : this(requestId, RpcOps.Get(op).Traffic)
        {
        }

        private LinkResolveRequest(ulong requestId, LinkTrafficClass trafficClass)
        {
            if (requestId == 0)
                throw Check.Bad("requestId");
            RequestId = requestId;
            this.trafficClass = trafficClass;
        }

        public override LinkOpcode Opcode => LinkOpcode.ResolveRequest;

        /// <summary>The class of the request it asks about (the lowest class when the operation was not given; a decoded message carries the lowest class: only the sender's class matters).</summary>
        public override LinkTrafficClass TrafficClass => trafficClass;

        public override void Write(FrameWriter w) => w.U64(RequestId);

        public static LinkResolveRequest Read(FrameReader r) => new LinkResolveRequest(r.U64());
    }

    /// <summary>
    /// Hub to node: what became of a request. <see cref="ResolveState.Executed"/> carries the stored response (outcome Executed). <see cref="ResolveState.NotExecuted"/> means it never ran and, now, never will (it is tombstoned).
    /// <see cref="ResolveState.InFlight"/>: ask again. <see cref="ResolveState.Unknown"/>: the hub has no memory (it restarted): READ before repeating anything that is not idempotent.
    /// </summary>
    public sealed class LinkResolved : ClusterMessage
    {
        public ulong RequestId { get; }
        public ResolveState State { get; }
        /// <summary>The stored response; present exactly when <see cref="State"/> is Executed.</summary>
        public LinkResponse Result { get; }

        public LinkResolved(ulong requestId, ResolveState state, LinkResponse result)
        {
            if (requestId == 0)
                throw Check.Bad("requestId");
            RequestId = requestId;
            State = Check.Defined(state, "state");
            if (state == ResolveState.Executed)
            {
                if (result == null || result.Outcome != RpcOutcome.Executed || result.RequestId != requestId)
                    throw Check.Bad("result");
            }
            else if (result != null)
                throw Check.Bad("result");
            Result = result;
        }

        public override LinkOpcode Opcode => LinkOpcode.Resolved;

        public override void Write(FrameWriter w)
        {
            w.U64(RequestId).U8((byte)State);
            if (State == ResolveState.Executed)
            {
                w.U8((byte)Result.Op).U8(WireEnums.Encode(Result.Status));
                if (Result.Body != null)
                    Result.Body.Write(w);
            }
        }

        public static LinkResolved Read(FrameReader r, SectionPolicy policy = null)
        {
            ulong id = r.U64();
            ResolveState state = Check.ReadEnum<ResolveState>(r, "state");
            LinkResponse result = null;
            if (state == ResolveState.Executed)
            {
                if (!RpcOps.TryGet(r.U8(), out RpcOpInfo info))
                    throw Check.Bad("operation");
                DbStatus status = ModelCodec.ReadStatus(r);
                result = LinkResponse.Executed(id, info.Op, status, RpcResults.Read(info.Op, status == DbStatus.Ok, r, policy));
            }
            return new LinkResolved(id, state, result);
        }
    }
}
#endif
