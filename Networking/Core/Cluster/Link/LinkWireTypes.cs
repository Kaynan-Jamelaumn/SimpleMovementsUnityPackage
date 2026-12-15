#if SM_CLUSTER
using System;
using System.Collections.Generic;

namespace GameNet.Cluster
{
    /// <summary>
    /// Every concrete type that is part of the link's wire format, listed once. The schema tests walk this list (forbidden field names, immutability, a layout for each message) and also check that every type marked
    /// <see cref="ILinkWire"/> in the assembly is in it, so a new message cannot slip past the checks.
    /// </summary>
    public static class LinkWireTypes
    {
        /// <summary>The message classes, one per opcode that is decoded on an established link.</summary>
        public static readonly IReadOnlyList<Type> Messages = new[]
        {
            typeof(LinkHeartbeat), typeof(LinkHeartbeatAck), typeof(LinkNodeReport), typeof(LinkRequest), typeof(LinkResponse), typeof(LinkResolveRequest), typeof(LinkResolved),
            typeof(LinkShutdown), typeof(LinkReleaseCharacter), typeof(LinkTransferResolved), typeof(LinkPrepareRun), typeof(LinkCloseRun), typeof(LinkPolicy), typeof(LinkRunReady), typeof(LinkRunEnded),
            typeof(LinkClientOpen), typeof(LinkClientFrame), typeof(LinkClientClosed), typeof(LinkClientViolation), typeof(LinkEnterResult), typeof(LinkWorldLeft),
            typeof(LinkToClient), typeof(LinkGatewayEvent),
        };

        /// <summary>The bodies of requests.</summary>
        public static readonly IReadOnlyList<Type> Bodies = new[]
        {
            typeof(RpcAcquireLease), typeof(RpcRenewLease), typeof(RpcSave), typeof(RpcRelease), typeof(RpcSaveMany), typeof(RpcBeginTransfer), typeof(RpcAcceptTransfer),
            typeof(RpcAbortTransfer), typeof(RpcGetCharacterHeader), typeof(RpcReport), typeof(RpcAllocateRun),
        };

        /// <summary>The results of operations.</summary>
        public static readonly IReadOnlyList<Type> Results = new[]
        {
            typeof(RpcGrantResult), typeof(RpcRenewResult), typeof(RpcSaveResult), typeof(RpcSaveManyResult), typeof(RpcSaveManyFailure), typeof(RpcBeginTransferResult), typeof(RpcHeaderResult), typeof(RpcAllocateRunResult),
        };

        /// <summary>The records nested in messages.</summary>
        public static readonly IReadOnlyList<Type> Records = new[]
        {
            typeof(LinkLoad), typeof(LinkCapacity), typeof(LinkSessionInfo), typeof(LinkRunInfo), typeof(LinkToken), typeof(LinkSaveItem), typeof(LinkLease), typeof(LinkTransfer),
            typeof(LinkCharacter), typeof(LinkGrant),
        };

        public static IEnumerable<Type> All
        {
            get
            {
                foreach (Type t in Messages)
                    yield return t;
                foreach (Type t in Bodies)
                    yield return t;
                foreach (Type t in Results)
                    yield return t;
                foreach (Type t in Records)
                    yield return t;
            }
        }
    }
}
#endif
