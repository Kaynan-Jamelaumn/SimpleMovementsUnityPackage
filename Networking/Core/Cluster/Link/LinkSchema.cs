#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;

namespace GameNet.Cluster
{
    /// <summary>
    /// The layout of every message of the link as TEXT, built from the same <see cref="ClusterLimits"/> the codecs use. It is the source of the wire document (<c>CLUSTER_WIRE.md</c> is generated from it) and a test
    /// walks it against the real encoder's bytes (a field of another width, a missing field or a changed nesting makes the test fail), so the document cannot drift from the code.
    /// <para><b>Grammar.</b> Fields are separated by spaces: <c>name:type</c>. Integers are big endian. Types: <c>u8 u16 u32 u64 i32 i64 bool</c>; <c>status</c> (a database status, one byte); <c>enum(Name)</c> (one byte);
    /// <c>id&lt;N&gt;</c> (identifier text of 1 to N characters), <c>id?&lt;N&gt;</c> (the same or empty), <c>hex32</c> / <c>hex?32</c> (exactly 32 lower-case hex digits, or empty), <c>text&lt;N&gt;</c> (printable text up to N characters), <c>text+&lt;N&gt;</c> (not empty),
    /// <c>bytes&lt;N&gt;</c> / <c>bytes+&lt;N&gt;</c> (a length and that many bytes), <c>secname</c> (a section name from the game's allow-list). Text and bytes carry a LEB128 length first (see the frame writer).
    /// <c>list&lt;N&gt;{...}</c> is a LEB128 count (at most N) and that many items; <c>opt{...}</c> is a boolean byte and, when true, the group; <c>ref(Name)</c> is a named record; <c>when(field=Value){...}</c> is a group present only
    /// when an earlier enumeration field has that member; <c>rest(Name)</c> is the remainder of the message, laid out by the named table (the operation of a request, the operation and status of a response).</para>
    /// </summary>
    public static class LinkSchema
    {
        private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

        private static readonly Dictionary<string, string> RecordMap = BuildRecords();
        private static readonly Dictionary<LinkOpcode, string> MessageMap = BuildMessages();
        private static readonly Dictionary<RpcOp, string> BodyMap = BuildBodies();

        /// <summary>The named records (<c>ref(Name)</c>).</summary>
        public static IReadOnlyDictionary<string, string> Records => RecordMap;

        /// <summary>The layout of the body of an opcode (after the opcode byte); null for the reserved handshake opcodes.</summary>
        public static string Message(LinkOpcode opcode) => MessageMap.TryGetValue(opcode, out string s) ? s : null;

        /// <summary>The layout of a request's body (what follows the request's envelope).</summary>
        public static string RequestBody(RpcOp op) => BodyMap.TryGetValue(op, out string s) ? s : null;

        /// <summary>The layout of a response's result: for an operation and whether the status was Ok; null = no body.</summary>
        public static string Result(RpcOp op, bool statusOk)
        {
            if (!statusOk)
                return op == RpcOp.SaveMany ? "failedIndex:i32" : null;
            switch (op)
            {
                case RpcOp.AcquireLease:
                case RpcOp.AcceptTransfer:
                case RpcOp.AbortTransfer:
                    return "grant:ref(grant)";
                case RpcOp.RenewLease: return "leaseRemainingMs:u32";
                case RpcOp.Save: return "version:i64 leaseRemainingMs:u32";
                case RpcOp.SaveMany: return "versions:list<" + N(ClusterLimits.MaxSaveManyItems) + ">{version:i64}";
                case RpcOp.BeginTransfer: return "transferId:hex32 expiresInMs:u32 epoch:i64 runId:" + RunIdOpt;
                case RpcOp.AllocateRun: return "outcome:enum(AllocateOutcome) refusal:enum(AllocateRefusal) runId:" + RunIdOpt + " destNodeId:id?<" + N(ClusterLimits.MaxIdChars) + ">";
                case RpcOp.GetCharacterHeader: return "header:ref(character)";
                default: return null;
            }
        }

        private static string Id => "id<" + N(ClusterLimits.MaxIdChars) + ">";
        private static string RunId => "id<" + N(ClusterLimits.MaxRunIdChars) + ">";
        private static string RunIdOpt => "id?<" + N(ClusterLimits.MaxRunIdChars) + ">";

        private static Dictionary<string, string> BuildRecords()
        {
            string id = Id;
            string sec = N(ClusterLimits.MaxSectionBytes);
            var m = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["host"] = "serverId:" + id + " generation:i64 realm:" + id,
                ["token"] = "characterId:hex32 realm:" + id + " epoch:i64",
                ["saveset"] = "nonce:" + id + " sections:list<" + N(ClusterLimits.MaxSectionsPerSave) + ">{name:secname text:opt{bytes<" + sec + ">}}",
                ["saveitem"] = "token:ref(token) expectedVersion:i64 set:ref(saveset)",
                ["lease"] = "host:ref(host) epoch:i64 state:enum(LeaseState) remainingMs:i64",
                ["transfer"] = "id:hex32 from:ref(host) toServer:" + id + " toRealm:" + id + " expiresInMs:i64 version:i64 toGeneration:i64 state:enum(TransferState)",
                ["character"] = "id:hex32 pseudonym:" + id + " name:text+<" + N(ClusterLimits.MaxCharacterNameChars) + "> version:i64 epoch:i64 lastNonce:id?<" + N(ClusterLimits.MaxIdChars) + "> lastTransferId:hex?32"
                    + " lease:opt{ref(lease)} transfer:opt{ref(transfer)} lastTransfer:opt{ref(transfer)}"
                    + " sections:list<" + N(ClusterLimits.MaxSectionsPerRecord) + ">{name:secname text:bytes<" + sec + "> version:i64}",
                ["grant"] = "voidedLease:text<" + N(ClusterLimits.MaxVoidedLeaseChars) + "> character:ref(character)",
                ["load"] = "players:u32 runsActive:u32 tickMsP99:u32 queueDepth:u32",
                ["capacity"] = "maxPlayers:u32 maxRuns:u32",
                ["session"] = "connKey:u64 characterId:hex32 state:enum(LinkSessionState) version:i64",
                ["run"] = "runId:" + RunId + " state:enum(RunState) members:list<" + N(ClusterLimits.MaxRunMembers) + ">{pseudonym:" + id + "}",
            };
            return m;
        }

        private static Dictionary<LinkOpcode, string> BuildMessages()
        {
            string id = Id;
            string msg = N(ClusterLimits.MaxMessageChars);
            var m = new Dictionary<LinkOpcode, string>
            {
                [LinkOpcode.Heartbeat] = "seq:u64 ackedUpTo:u64 load:ref(load)",
                [LinkOpcode.NodeReport] = "incarnationId:hex32 generation:i64 sessions:list<" + N(ClusterLimits.MaxReportSessions) + ">{ref(session)} runs:list<" + N(ClusterLimits.MaxReportRuns) + ">{ref(run)} capacity:ref(capacity)",
                [LinkOpcode.Request] = "requestId:u64 deadlineMs:u32 op:enum(RpcOp) laneKey:id?<" + N(ClusterLimits.MaxIdChars) + "> ackedUpTo:u64 body:rest(request)",
                [LinkOpcode.ResolveRequest] = "requestId:u64",
                [LinkOpcode.RunReady] = "runId:" + RunId,
                [LinkOpcode.RunEnded] = "runId:" + RunId + " how:enum(RunEndKind)",
                [LinkOpcode.ClientOpen] = "connKey:u64 claimedIp:text<" + N(ClusterLimits.MaxClaimedIpChars) + ">",
                [LinkOpcode.ClientFrame] = "connKey:u64 frame:bytes+<" + N(ClusterLimits.MaxClientFrameBytes) + ">",
                [LinkOpcode.ClientClosed] = "connKey:u64",
                [LinkOpcode.ClientViolation] = "connKey:u64 reason:text+<" + N(ClusterLimits.MaxReasonChars) + "> weightMilli:u16",
                [LinkOpcode.EnterResult] = "connKey:u64 reason:enum(LinkEnterReason)",
                [LinkOpcode.WorldLeft] = "connKey:u64",
                [LinkOpcode.Shutdown] = "reason:enum(ShutdownReason)",
                [LinkOpcode.HeartbeatAck] = "echoSeq:u64 hubSeq:u64",
                [LinkOpcode.Response] = "requestId:u64 op:enum(RpcOp) outcome:enum(RpcOutcome) dbStatus:status refuse:enum(RefuseReason) body:rest(result)",
                [LinkOpcode.Resolved] = "requestId:u64 state:enum(ResolveState) stored:when(state=Executed){op:enum(RpcOp) dbStatus:status body:rest(result)}",
                [LinkOpcode.ReleaseCharacter] = "characterId:hex32 epoch:i64",
                [LinkOpcode.TransferResolved] = "transferId:hex32 characterId:hex32 outcome:enum(TransferResolution)",
                [LinkOpcode.PrepareRun] = "runId:" + RunId + " mode:id<" + N(ClusterLimits.MaxRunKeyChars) + "> members:list<" + N(ClusterLimits.MaxRunMembers) + ">{pseudonym:" + id + "} maxPlayers:u32 expiresInMs:u32",
                [LinkOpcode.CloseRun] = "runId:" + RunId,
                [LinkOpcode.Policy] = "seq:u64 maintenance:bool draining:bool banned:list<" + N(ClusterLimits.MaxBannedPseudonyms) + ">{pseudonym:" + id + "}",
                [LinkOpcode.ToClient] = "connKey:u64 frame:bytes+<" + N(ClusterLimits.MaxToClientFrameBytes) + ">",
                [LinkOpcode.GatewayEvent] = "connKey:u64 kind:enum(LinkGatewayKind) pseudonym:id?<" + N(ClusterLimits.MaxIdChars) + "> characterId:hex?32 transferId:hex?32 runId:" + RunIdOpt + " grantId:u64 reason:text<" + msg + "> abuse:bool",
            };
            return m;
        }

        private static Dictionary<RpcOp, string> BuildBodies()
        {
            string id = Id;
            return new Dictionary<RpcOp, string>
            {
                [RpcOp.AcquireLease] = "characterId:hex32 realm:" + id,
                [RpcOp.RenewLease] = "token:ref(token)",
                [RpcOp.Save] = "item:ref(saveitem)",
                [RpcOp.Release] = "token:ref(token) expectedVersion:i64 finalSet:opt{ref(saveset)}",
                [RpcOp.SaveMany] = "items:list<" + N(ClusterLimits.MaxSaveManyItems) + ">{ref(saveitem)}",
                [RpcOp.BeginTransfer] = "item:ref(saveitem) destNodeId:id?<" + N(ClusterLimits.MaxIdChars) + "> runId:" + RunIdOpt + " destRole:enum(LinkRole)",
                [RpcOp.AcceptTransfer] = "characterId:hex32 transferId:hex32",
                [RpcOp.AbortTransfer] = "token:ref(token) transferId:hex32",
                [RpcOp.GetCharacterHeader] = "characterId:hex32",
                [RpcOp.Report] = "kind:enum(ReportKind) characterId:hex?32 detail:text<" + N(ClusterLimits.MaxReportDetailChars) + ">",
                [RpcOp.AllocateRun] = "shareKey:id<" + N(ClusterLimits.MaxRunKeyChars) + "> presetKey:id<" + N(ClusterLimits.MaxRunKeyChars) + "> members:list<" + N(ClusterLimits.MaxRunMembers) + ">{pseudonym:" + id + "}",
            };
        }
    }
}
#endif
