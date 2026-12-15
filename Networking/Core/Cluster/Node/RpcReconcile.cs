#if SM_CLUSTER
using System;
using GameNet.Persistence;

namespace GameNet.Cluster
{
    /// <summary>What a reconcile read (<c>GetCharacterHeader</c>) says about a request whose fate the hub forgot (it restarted: <c>Resolved(Unknown)</c>).</summary>
    internal enum ReconcileKind
    {
        /// <summary>The write is stored: <see cref="ReconcileVerdict.Synthesized"/> is the answer the hub would have given.</summary>
        Landed,
        /// <summary>Nothing of it is there and the lease is still the node's: sending it again (a new request id, the same nonce and expected version) is safe (a compare-and-swap that cannot apply twice).</summary>
        NotLanded,
        /// <summary>The lease is no longer the node's (another holder, or the character was released or restored): the write cannot land any more. The answer is <c>Fenced</c>.</summary>
        Gone,
        /// <summary>The character was handed off (the lease is the node's and in transit): the write cannot land. The answer is <c>Frozen</c>.</summary>
        Frozen,
        /// <summary>The version moved and one of THIS node's own earlier writes explains it: the write was refused as a conflict (the session layer adopts what landed).</summary>
        Conflict,
        /// <summary>The version moved, nothing this node wrote explains it and the lease is still the node's: another writer. Alarm, never loop.</summary>
        Corruption,
    }

    internal sealed class ReconcileVerdict
    {
        public ReconcileKind Kind;
        /// <summary>For <see cref="ReconcileKind.Landed"/>: the response the hub would have sent (never encoded, built locally).</summary>
        public LinkResponse Synthesized;
        public string Detail = "";
    }

    /// <summary>
    /// The operation-specific RECONCILE rules (CLUSTER_SPEC E3), as pure functions of the request, the header the hub shows and the node's own identity, so that every case can be tested without a socket.
    /// <para>Why a header read decides: the character's version, last nonce and lease are written by the same transaction as the write, and every write of this node carries a unique nonce. So "version == expected + 1 and last nonce == mine" is
    /// proof that MY write is the one that landed, and "version == expected and the lease is still mine" is proof that nothing of mine landed (and a repeat is a compare-and-swap that cannot apply twice, even if the first copy turned up later).</para>
    /// <para>What is NOT decided here: a SaveMany (several characters, one transaction), an AbortTransfer (the answer is a grant with the character) and a request that is idempotent (it is simply sent again): the session layer reconciles those by its own reads.</para>
    /// </summary>
    internal static class RpcReconcile
    {
        /// <summary>Does the header show the lease THIS node was granted for this token (epoch, process, realm)?</summary>
        public static bool IsOurLease(LinkCharacter header, LinkToken token, string serverId, long generation)
        {
            if (header == null || header.Lease == null || token == null)
                return false;
            if (header.Lease.Epoch != token.Epoch)
                return false;
            HostRef host = header.Lease.Host;
            return string.Equals(host.ServerId, serverId, StringComparison.Ordinal) && host.Generation == generation && string.Equals(host.Realm, token.Realm, StringComparison.Ordinal);
        }

        private static uint Remaining(LinkLease lease)
        {
            long r = lease == null ? 0 : lease.RemainingMs;
            if (r < 0)
                r = 0;
            if (r > ClusterLimits.MaxDurationMs)
                r = ClusterLimits.MaxDurationMs;
            return (uint)r;
        }

        /// <summary>Save(token, expectedVersion, set): see the class remarks.</summary>
        public static ReconcileVerdict ForSave(ulong requestId, LinkSaveItem item, LinkCharacter header, string serverId, long generation, Func<string, bool> isOurNonce)
        {
            if (!IsOurLease(header, item.Token, serverId, generation))
                return new ReconcileVerdict { Kind = ReconcileKind.Gone, Detail = "the lease is no longer this node's" };
            if (header.Lease.State == LeaseState.InTransit)
                return new ReconcileVerdict { Kind = ReconcileKind.Frozen, Detail = "the character was handed off" };
            string nonce = item.Set.Nonce;
            if (header.Version == item.ExpectedVersion + 1 && string.Equals(header.LastNonce, nonce, StringComparison.Ordinal))
            {
                var body = new RpcSaveResult(header.Version, Remaining(header.Lease));
                return new ReconcileVerdict { Kind = ReconcileKind.Landed, Synthesized = LinkResponse.Executed(requestId, RpcOp.Save, DbStatus.Ok, body), Detail = "the write is stored" };
            }
            if (header.Version == item.ExpectedVersion)
                return new ReconcileVerdict { Kind = ReconcileKind.NotLanded, Detail = "nothing of it is stored" };
            return Moved(header, isOurNonce);
        }

        /// <summary>Release(token, expectedVersion, finalSet): the lease still the node's = not done; released at the same epoch = done; anything else = the lease is gone.</summary>
        public static ReconcileVerdict ForRelease(ulong requestId, RpcRelease release, LinkCharacter header, string serverId, long generation)
        {
            if (header == null)
                return new ReconcileVerdict { Kind = ReconcileKind.Gone, Detail = "the character is not held by this node" };
            if (IsOurLease(header, release.Token, serverId, generation))
            {
                if (header.Lease.State == LeaseState.InTransit)
                    return new ReconcileVerdict { Kind = ReconcileKind.Frozen, Detail = "the character was handed off" };
                return new ReconcileVerdict { Kind = ReconcileKind.NotLanded, Detail = "the lease is still held" };
            }
            if (header.Lease == null && header.Epoch == release.Token.Epoch)
                return new ReconcileVerdict { Kind = ReconcileKind.Landed, Synthesized = LinkResponse.Executed(requestId, RpcOp.Release, DbStatus.Ok, null), Detail = "the lease was released" };
            return new ReconcileVerdict { Kind = ReconcileKind.Gone, Detail = "the lease is no longer this node's" };
        }

        /// <summary>BeginTransfer(token, expectedVersion, finalSet, dest...): landed = in transit under this write's nonce at the next version.</summary>
        public static ReconcileVerdict ForBegin(ulong requestId, RpcBeginTransfer begin, LinkCharacter header, string serverId, long generation, Func<string, bool> isOurNonce)
        {
            if (!IsOurLease(header, begin.Token, serverId, generation))
                return new ReconcileVerdict { Kind = ReconcileKind.Gone, Detail = "the lease is no longer this node's" };
            string nonce = begin.FinalSet.Nonce;
            if (header.Lease.State == LeaseState.InTransit)
            {
                if (header.Transfer != null && header.Version == begin.ExpectedVersion + 1 && string.Equals(header.LastNonce, nonce, StringComparison.Ordinal))
                {
                    long expires = Math.Max(0, Math.Min(ClusterLimits.MaxDurationMs, header.Transfer.ExpiresInMs));
                    var body = new RpcBeginTransferResult(header.Transfer.Id, (uint)expires, header.Epoch, RunIdOfRealm(header.Transfer.ToRealm));
                    return new ReconcileVerdict { Kind = ReconcileKind.Landed, Synthesized = LinkResponse.Executed(requestId, RpcOp.BeginTransfer, DbStatus.Ok, body), Detail = "the hand-off is stored" };
                }
                if (!string.IsNullOrEmpty(header.LastNonce) && isOurNonce(header.LastNonce))
                    return new ReconcileVerdict { Kind = ReconcileKind.Frozen, Detail = "an earlier hand-off of this node is stored" };
                return new ReconcileVerdict { Kind = ReconcileKind.Corruption, Detail = "the character is in transit under a write this node did not make" };
            }
            if (header.Version == begin.ExpectedVersion)
                return new ReconcileVerdict { Kind = ReconcileKind.NotLanded, Detail = "nothing of it is stored" };
            return Moved(header, isOurNonce);
        }

        /// <summary>The version moved and the write is not there: explained by one of this node's own writes, or two writers.</summary>
        private static ReconcileVerdict Moved(LinkCharacter header, Func<string, bool> isOurNonce)
        {
            if (!string.IsNullOrEmpty(header.LastNonce) && isOurNonce != null && isOurNonce(header.LastNonce))
                return new ReconcileVerdict { Kind = ReconcileKind.Conflict, Detail = "an earlier write of this node explains the version" };
            return new ReconcileVerdict { Kind = ReconcileKind.Corruption, Detail = "the stored version is explained by no write of this node while its lease is still held" };
        }

        /// <summary>The hub's run id of a dungeon realm (<c>"dungeon:" + runId</c>), empty for any other realm.</summary>
        public static string RunIdOfRealm(string realm)
        {
            const string prefix = "dungeon:";
            if (realm == null || realm.Length <= prefix.Length || realm.Length - prefix.Length > ClusterLimits.MaxRunIdChars || !realm.StartsWith(prefix, StringComparison.Ordinal))
                return "";
            return realm.Substring(prefix.Length);
        }
    }
}
#endif
