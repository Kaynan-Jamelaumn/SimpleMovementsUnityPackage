using System;
using System.Collections.Generic;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Hub
{
    // One method per node operation. For each: what the hub supplies itself (so that a node cannot), what it refuses, and its IDEMPOTENCY (what a duplicate of the same request id does, and what a NEW request id for the same thing does).
    // A duplicate of ANY request id never reaches this code: the ledger answers it (see RequestLedger). The statements below are about a node that sends a new request id after a lost answer or a hub restart.
    public sealed partial class DatabaseService
    {
        private const int SecretBytes = 32;

        private OpOutcome Run(WorkItem it, OpContext ctx)
        {
            LinkRequest req = it.Request;
            NodeSession s = it.Session;
            switch (req.Op)
            {
                case RpcOp.AcquireLease: return AcquireLease(s, (RpcAcquireLease)req.Body, ctx);
                case RpcOp.RenewLease: return RenewLease(s, (RpcRenewLease)req.Body, ctx);
                case RpcOp.Save: return Save(s, (RpcSave)req.Body, ctx);
                case RpcOp.Release: return Release(s, (RpcRelease)req.Body, ctx);
                case RpcOp.SaveMany: return SaveMany(s, (RpcSaveMany)req.Body, ctx);
                case RpcOp.BeginTransfer: return BeginTransfer(s, (RpcBeginTransfer)req.Body, ctx);
                case RpcOp.AcceptTransfer: return AcceptTransfer(s, (RpcAcceptTransfer)req.Body, ctx);
                case RpcOp.AbortTransfer: return AbortTransfer(s, (RpcAbortTransfer)req.Body, ctx);
                case RpcOp.GetCharacterHeader: return GetCharacterHeader(s, (RpcGetCharacterHeader)req.Body, ctx);
                case RpcOp.Report: return Report(s, (RpcReport)req.Body, ctx);
                case RpcOp.AllocateRun: return AllocateRun(s, (RpcAllocateRun)req.Body);
                default: return OpOutcome.Refused(RefuseReason.Invalid);
            }
        }

        private long LeaseTtlMs => hub.Timing.LeaseMs;

        /// <summary>The token of the node's request with the AUTHENTICATED server id and generation.</summary>
        private static LeaseToken TokenOf(NodeSession s, LinkToken t) => t.ToLeaseToken(s.NodeId, s.Generation);

        private string PseudonymOf(NodeSession s, string accountId) => hub.Pseudonyms.For(s.NodeId, accountId);

        private LinkGrant GrantFor(NodeSession s, LeaseGrant g, long now)
        {
            LinkGrant link = LinkGrant.FromLeaseGrant(g, PseudonymOf(s, g.Record.AccountId), now, hub.ServePolicy);
            if (link.VoidedLease.Length != 0)
                link = new LinkGrant(link.Character, "voided"); // the database's text names other hosts and epochs: what a node is told is the hub's own fixed word
            if (link.Character.DroppedSections.Count > 0)
                hub.Alarm("sections_dropped", s.NodeId, "stored sections the game does not write (or that are over a cap) were left out of what a node was shown");
            return link;
        }

        /// <summary>The section policy, enforced HERE before the provider (the provider enforces it again). A violation never reaches the database.</summary>
        private DbStatus CheckPolicy(SaveSet set, out string reason)
        {
            reason = "";
            if (set == null)
                return DbStatus.Ok;
            DbStatus st = hub.ServePolicy.CheckSet(set, out string message);
            if (st != DbStatus.Ok)
                reason = st == DbStatus.PolicyViolation ? "section policy" : (st == DbStatus.TooLarge ? "size cap" : "invalid save");
            return st;
        }

        private static bool IsPolicyStrike(DbStatus st) => st == DbStatus.PolicyViolation || st == DbStatus.TooLarge;

        /// <summary>Does this node (this process: server id and generation) hold the character, hold a ticket for it, or have a grant for it? What a node may read and report about.</summary>
        private bool Holds(NodeSession s, CharacterRecord header)
        {
            if (header == null)
                return false;
            LeaseInfo l = header.Lease;
            if (l != null && l.Host != null && l.State != LeaseState.None && string.Equals(l.Host.ServerId, s.NodeId, StringComparison.Ordinal) && l.Host.Generation == s.Generation)
                return true;
            TransferInfo t = header.Transfer;
            if (t != null && string.Equals(t.ToServer, s.NodeId, StringComparison.Ordinal) && (t.ToGeneration == 0 || t.ToGeneration == s.Generation))
                return true;
            return hub.Grants.HasOutstanding(s.Incarnation, header.Id);
        }

        // ====================================================================== AcquireLease
        /// <summary>
        /// <b>AcquireLease(characterId, realm)</b>, city only. The hub supplies: the host (this link's server id and generation), the account (from the GRANT the hub made for this connection, never from the node), its own clock and the lease TTL. The realm must be the node's own
        /// role realm (a city leases "city"). Without a usable grant the call is refused (<c>NotHeld</c>), unless the node ALREADY holds the lease: then it is handed the lease it has (below).
        /// <para><b>Idempotency: yes.</b> The grant is reserved, the database called, the grant CONSUMED on a definitive answer and UNRESERVED when the database could not answer (so the node may try again). The same host asking again for a lease it already holds (a repeat after a hub restart,
        /// where the dedupe table is gone) gets the SAME grant: the lease as stored, not extended (the node proves it with a RenewLease). A lease held by another host stays <c>Held</c>.</para>
        /// </summary>
        private OpOutcome AcquireLease(NodeSession s, RpcAcquireLease b, OpContext ctx)
        {
            if (hub.Registry.Maintenance)
                return OpOutcome.Refused(RefuseReason.Maintenance);
            if (s.Draining)
                return OpOutcome.Refused(RefuseReason.Draining);
            if (s.Frozen)
                return OpOutcome.Refused(RefuseReason.Frozen); // a node the hub distrusts is not given more characters to hold (it may still renew and release what it has)
            if (s.Role != LinkRole.City || !string.Equals(b.Realm, RealmIds.City, StringComparison.Ordinal))
                return OpOutcome.Refused(RefuseReason.Invalid); // the realm is derived from the link's role: a node cannot lease in a realm it does not host
            var host = new HostRef(s.NodeId, s.Generation, b.Realm);
            HubGrant grant = hub.Grants.TryReserve(s, b.CharacterId);
            if (grant == null)
            {
                // Ownership is decided from the HEADER (a few hundred bytes); the whole character is read only when it is going to be returned.
                CharacterRecord heldHeader = ctx.Db.GetCharacterHeader(b.CharacterId);
                if (!OwnsLease(heldHeader, host))
                    return OpOutcome.Refused(RefuseReason.NotHeld);
                return RepeatGrantOutcome(s, heldHeader, host, ctx);
            }
            DbResult<LeaseGrant> r;
            try
            {
                r = ctx.Db.AcquireLease(b.CharacterId, grant.AccountId, host, ctx.Now, LeaseTtlMs);
            }
            catch (Exception)
            {
                hub.Grants.Unreserve(grant); // the database could not answer: the grant is still good
                throw;
            }
            if (r.Status == DbStatus.Unavailable || r.Status == DbStatus.Throttled)
            {
                hub.Grants.Unreserve(grant);
                return OpOutcome.Ran(r.Status);
            }
            if (r.Status == DbStatus.Denied)
            {
                // the only reason a lease is Denied: another hub has claimed the database since this one did (two hubs must never both grant). Nothing was given; the operator must see it.
                hub.Grants.Unreserve(grant);
                hub.Alarm("hub_epoch", s.NodeId, "the database refused a lease because another hub claimed it: this hub no longer grants authority");
                return OpOutcome.Ran(r.Status);
            }
            if (r.IsOk)
            {
                LinkGrant link;
                try
                {
                    link = GrantFor(s, r.Value, ctx.Now);
                }
                catch (ProtocolException)
                {
                    // the lease was given but the record cannot be shown to a node: give it back at once rather than hold the character for a lease time
                    TryGiveBack(ctx, r.Value);
                    hub.Grants.Consume(grant);
                    hub.Alarm("grant_unshowable", s.NodeId, "a stored character could not be shown to a node: its lease was given back");
                    Safe(() => hub.Services.Enters.LeaseRefused(s, grant, DbStatus.Invalid));
                    return OpOutcome.Ran(DbStatus.Invalid);
                }
                if (!hub.Grants.Consume(grant))
                {
                    // The grant was revoked while the lease call ran (the account's session ended, it was banned or replaced): the hub no longer has a reason to give this node the character. The lease is given back at once.
                    TryGiveBack(ctx, r.Value);
                    Safe(() => hub.Services.Enters.LeaseRefused(s, grant, DbStatus.NotFound));
                    return OpOutcome.Refused(RefuseReason.NotHeld);
                }
                Safe(() => hub.Services.Enters.LeaseAcquired(s, grant, false));
                return OpOutcome.Ran(DbStatus.Ok, new RpcGrantResult(link));
            }
            if (r.Status == DbStatus.Held)
            {
                CharacterRecord heldHeader = ctx.Db.GetCharacterHeader(b.CharacterId);
                if (OwnsLease(heldHeader, host))
                {
                    OpOutcome again;
                    try
                    {
                        again = RepeatGrantOutcome(s, heldHeader, host, ctx);
                    }
                    catch (Exception)
                    {
                        hub.Grants.Unreserve(grant); // the database could not answer, or the record cannot be shown: the grant is still good
                        throw;
                    }
                    if (again.Outcome == RpcOutcome.Executed && again.Status == DbStatus.Ok)
                    {
                        hub.Grants.Consume(grant);
                        Safe(() => hub.Services.Enters.LeaseAcquired(s, grant, true));
                        return again;
                    }
                    if (again.Outcome == RpcOutcome.Executed && (again.Status == DbStatus.Throttled || again.Status == DbStatus.Unavailable))
                    {
                        hub.Grants.Unreserve(grant); // nothing was handed over: the grant is still good for the retry
                        return again;
                    }
                }
            }
            hub.Grants.Consume(grant);
            Safe(() => hub.Services.Enters.LeaseRefused(s, grant, r.Status));
            return OpOutcome.Ran(r.Status);
        }

        /// <summary>
        /// The node asks again for a lease it ALREADY holds (the answer was lost, or the hub restarted and forgot it). It is handed the character again, but: (1) the lease is EXTENDED first (the hub knows this node holds it: extending it is exactly a renew), so the grant carries a
        /// full lease time, which is what the node's freeze rule assumes of every grant (it acts for T_freeze after it SENT the request); (2) a repeat is a full read and a full answer, so it is paid from the node's repeated-output budget (small answers are free): a node that asks again
        /// and again with new request ids is told <c>Throttled</c>, not served a couple of megabytes each time.
        /// </summary>
        private OpOutcome RepeatGrantOutcome(NodeSession s, CharacterRecord header, HostRef host, OpContext ctx)
        {
            NodeBudgets budgets = s.Record.Budgets;
            if (budgets != null && !budgets.RepeatOutputAvailable)
                return OpOutcome.Ran(DbStatus.Throttled);
            var token = new LeaseToken(header.Id, header.Lease.Host.Clone(), header.Lease.Epoch);
            DbStatus renewed = ctx.Db.RenewLease(token, ctx.Now, LeaseTtlMs);
            if (renewed == DbStatus.Unavailable || renewed == DbStatus.Throttled)
                return OpOutcome.Ran(renewed);
            if (renewed != DbStatus.Ok)
                return OpOutcome.Refused(RefuseReason.NotHeld);
            CharacterRecord full = ctx.Db.GetCharacter(header.Id);
            if (!OwnsLease(full, host))
                return OpOutcome.Refused(RefuseReason.NotHeld);
            LinkGrant link = GrantFor(s, RepeatGrant(full), ctx.Now);
            if (budgets != null)
            {
                long bytes = 0;
                foreach (KeyValuePair<string, SectionData> kv in full.Sections)
                    bytes += kv.Value != null && kv.Value.Data != null ? kv.Value.Data.Length : 0;
                if (!budgets.IsFreeRepeat(bytes))
                    budgets.ChargeRepeat(bytes);
            }
            return OpOutcome.Ran(DbStatus.Ok, new RpcGrantResult(link));
        }

        private static bool OwnsLease(CharacterRecord rec, HostRef host) =>
            rec != null && !rec.IsDeleted && rec.Lease != null && rec.Lease.State == LeaseState.Active && rec.Lease.Host != null && rec.Lease.Host.Same(host);

        private static LeaseGrant RepeatGrant(CharacterRecord rec) =>
            new LeaseGrant { Token = new LeaseToken(rec.Id, rec.Lease.Host.Clone(), rec.Lease.Epoch), Record = rec, VoidedLease = null };

        private void TryGiveBack(OpContext ctx, LeaseGrant g)
        {
            try
            {
                ctx.Db.Release(g.Token, g.Record.Version, null, ctx.Now);
            }
            catch (Exception)
            {
                // the lease runs out by itself
            }
        }

        // ====================================================================== RenewLease
        /// <summary><b>RenewLease(token)</b>. The hub supplies the server id and generation (from the link), its clock and the TTL; it reports the TTL as a duration. <b>Idempotency: yes</b> (a renewal never shortens a lease; a repeat extends it to the same moment).</summary>
        private OpOutcome RenewLease(NodeSession s, RpcRenewLease b, OpContext ctx)
        {
            // A holder that was ASKED to release the character (the account signed in somewhere else) and keeps renewing it instead is refused once the grace has passed: the lease then runs out by itself (T_lease) and the takeover completes.
            // A holder that does not renew is not assumed dead (spec H), and one that renews for ever must not be able to keep the character for ever either.
            if (hub.Registry.TakeoverOverdue(s.NodeId, b.Token.CharacterId, ctx.Now))
                return OpOutcome.Refused(RefuseReason.NotHeld);
            DbStatus st = ctx.Db.RenewLease(TokenOf(s, b.Token), ctx.Now, LeaseTtlMs);
            return st == DbStatus.Ok ? OpOutcome.Ran(st, new RpcRenewResult((uint)Math.Min(LeaseTtlMs, ClusterLimits.MaxDurationMs))) : OpOutcome.Ran(st);
        }

        // ====================================================================== Save
        /// <summary>
        /// <b>Save(token, expectedVersion, set)</b>. The section policy is checked here first (allow-list, caps: a violation is a strike and never reaches the provider); a FROZEN node is refused (<c>Frozen</c>). The token's host is the link's.
        /// <b>Idempotency: no.</b> The version is a compare-and-swap: a second save with the same expected version is <c>Conflict</c>, never applied twice; the node's reconcile (the character's header: LastNonce) says whether the first one landed.
        /// </summary>
        private OpOutcome Save(NodeSession s, RpcSave b, OpContext ctx)
        {
            if (s.Frozen)
                return OpOutcome.Refused(RefuseReason.Frozen);
            DbStatus ps = CheckPolicy(b.Set, out string why);
            if (ps != DbStatus.Ok)
                return IsPolicyStrike(ps) ? OpOutcome.Struck(ps, "save: " + why) : OpOutcome.Ran(ps);
            SaveItem item = b.Item.ToSaveItem(s.NodeId, s.Generation);
            DbResult<long> r = ctx.Db.Save(item.Token, item.ExpectedVersion, item.Set, ctx.Now, LeaseTtlMs);
            if (!r.IsOk)
                return IsPolicyStrike(r.Status) ? OpOutcome.Struck(r.Status, "save: provider refused") : OpOutcome.Ran(r.Status);
            return OpOutcome.Ran(DbStatus.Ok, new RpcSaveResult(r.Value, (uint)Math.Min(LeaseTtlMs, ClusterLimits.MaxDurationMs)));
        }

        // ====================================================================== Release
        /// <summary>
        /// <b>Release(token, expectedVersion, finalSet)</b>. Allowed for a frozen node (it must be able to give characters back); the final set still passes the section policy. The coordinator of takeovers is told (<c>CharacterReleased</c>).
        /// <b>Idempotency: no</b> (the first release ends the lease; a second is <c>Fenced</c> because nobody holds the character any more: the node's reconcile reads "the lease is not ours" as done).
        /// </summary>
        private OpOutcome Release(NodeSession s, RpcRelease b, OpContext ctx)
        {
            DbStatus ps = CheckPolicy(b.FinalSet, out string why);
            if (ps != DbStatus.Ok)
                return IsPolicyStrike(ps) ? OpOutcome.Struck(ps, "release: " + why) : OpOutcome.Ran(ps);
            LeaseToken token = TokenOf(s, b.Token);
            SaveSet finalSet = b.FinalSet;
            if (s.Frozen && finalSet != null)
            {
                // A FROZEN node (its saves are refused: the hub no longer trusts what it writes) must still be able to give characters back, but its final set is not WRITTEN: the last ACCEPTED save stays. What it submitted is parked in the audit trail
                // (kind, sizes: never the text) for an operator, so a node that was frozen by mistake costs its players the last few seconds, and a node that was compromised cannot rewrite what it holds on its way out.
                ParkFinalSet(s, token.CharacterId, finalSet, ctx);
                finalSet = null;
            }
            DbStatus st = ctx.Db.Release(token, b.ExpectedVersion, finalSet, ctx.Now);
            if (st == DbStatus.Ok)
                hub.Registry.ClearTakeover(token.CharacterId);
            Safe(() => hub.Services.Enters.CharacterReleased(s, token.CharacterId, st));
            if (st != DbStatus.Ok && IsPolicyStrike(st))
                return OpOutcome.Struck(st, "release: provider refused");
            return OpOutcome.Ran(st);
        }

        private void ParkFinalSet(NodeSession s, string characterId, SaveSet set, OpContext ctx)
        {
            int sections = 0;
            long bytes = 0;
            if (set.Sections != null)
                foreach (KeyValuePair<string, string> kv in set.Sections)
                {
                    sections++;
                    bytes += kv.Value != null ? kv.Value.Length : 0;
                }
            hub.Alarm("final_set_parked", s.NodeId, "a frozen node released a character with a final set that was not written (" + sections.ToString(System.Globalization.CultureInfo.InvariantCulture) + " sections)");
            Safe(() => ctx.Db.Audit("node.final_set_parked", characterId, null, s.NodeId, "frozen node's final set not written: " + sections.ToString(System.Globalization.CultureInfo.InvariantCulture) + " sections, " + bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " chars", ctx.Now));
        }

        // ====================================================================== SaveMany
        /// <summary>
        /// <b>SaveMany(items)</b>: at most 8 characters in ONE transaction (a trade), run as a barrier across the lanes of its characters. Every item passes the section policy and the batch cap first; the failing item's index is returned; nothing is written unless all can be.
        /// <b>Idempotency: no</b> (compare-and-swap on every character's version).
        /// </summary>
        private OpOutcome SaveMany(NodeSession s, RpcSaveMany b, OpContext ctx)
        {
            if (s.Frozen)
                return OpOutcome.Refused(RefuseReason.Frozen);
            DbStatus batch = hub.ServePolicy.CheckBatch(b.Items.Count, out string batchMessage);
            if (batch != DbStatus.Ok)
                return OpOutcome.Struck(batch, "trade: too many characters", new RpcSaveManyFailure(-1));
            var items = new List<SaveItem>(b.Items.Count);
            for (int i = 0; i < b.Items.Count; i++)
            {
                DbStatus ps = CheckPolicy(b.Items[i].Set, out string why);
                if (ps != DbStatus.Ok)
                    return IsPolicyStrike(ps) ? OpOutcome.Struck(ps, "trade: " + why, new RpcSaveManyFailure(i)) : OpOutcome.Ran(ps, new RpcSaveManyFailure(i));
                items.Add(b.Items[i].ToSaveItem(s.NodeId, s.Generation));
            }
            DbResult<List<long>> r = ctx.Db.SaveMany(items, ctx.Now, LeaseTtlMs);
            if (!r.IsOk)
            {
                int index = r.Index >= 0 && r.Index < items.Count ? r.Index : -1;
                var failure = new RpcSaveManyFailure(index);
                return IsPolicyStrike(r.Status) ? OpOutcome.Struck(r.Status, "trade: provider refused", failure) : OpOutcome.Ran(r.Status, failure);
            }
            return OpOutcome.Ran(DbStatus.Ok, new RpcSaveManyResult(r.Value));
        }

        // ====================================================================== BeginTransfer
        /// <summary>
        /// <b>BeginTransfer(token, expectedVersion, finalSet, destNodeId | destRole=city, runId)</b>. The DESTINATION comes from the hub's registry (a Live, placeable node found by the node id, or the best live city node for <c>destRole=city</c>): its generation and realm are the hub's, the destination's
        /// address for the client is its allow-list entry's. The transfer id and the SECRET are made here (32 random bytes); only the secret's HASH goes to the database; the answer carries the transfer id, a duration, the epoch and the run id, never the secret, the hash or an address. The secret goes to the
        /// redirect service (<see cref="IRedirectService.TransferBegun"/>) for delivery to the client over its own channel. A frozen node is refused; the saga must be able to deliver (<see cref="IRedirectService.CanBegin"/>) and a dungeon entry must be authorized by the run service,
        /// both BEFORE the commit (nothing is frozen for a redirect nobody can deliver).
        /// <para><b>Idempotency: no.</b> The commit freezes the source in one step: a second BeginTransfer is <c>Frozen</c>. If the answer is lost the secret is lost with it: the ticket expires or the source aborts (documented: a hub restart in that window loses the hop).</para>
        /// </summary>
        private OpOutcome BeginTransfer(NodeSession s, RpcBeginTransfer b, OpContext ctx)
        {
            if (s.Frozen)
                return OpOutcome.Refused(RefuseReason.Frozen);
            DbStatus ps = CheckPolicy(b.FinalSet, out string why);
            if (ps != DbStatus.Ok)
                return IsPolicyStrike(ps) ? OpOutcome.Struck(ps, "transfer: " + why) : OpOutcome.Ran(ps);

            NodeSession dest = b.DestRole == LinkRole.City ? hub.Registry.PickPlaceable(LinkRole.City, s.NodeId) : hub.Registry.GetSession(b.DestNodeId);
            if (dest == null || !dest.Placeable || string.Equals(dest.NodeId, s.NodeId, StringComparison.Ordinal))
                return OpOutcome.Refused(RefuseReason.Invalid); // unknown, not accepting, or the node itself (a local hop is not a transfer)
            string realm;
            string runId = b.RunId;
            if (dest.Role == LinkRole.City)
            {
                if (runId.Length != 0)
                    return OpOutcome.Refused(RefuseReason.Invalid);
                realm = RealmIds.City;
            }
            else if (dest.Role == LinkRole.Dungeon && s.Role == LinkRole.City)
            {
                if (runId.Length == 0)
                    return OpOutcome.Refused(RefuseReason.Invalid);
                realm = RealmIds.Dungeon(runId);
            }
            else
                return OpOutcome.Refused(RefuseReason.Invalid); // the matrix: city -> city or dungeon, dungeon or zone -> city

            LeaseToken token = TokenOf(s, b.Token);
            CharacterRecord header = ctx.Db.GetCharacterHeader(token.CharacterId);
            if (header == null)
                return OpOutcome.Ran(DbStatus.NotFound);
            if (header.Lease == null || header.Lease.Host == null || !header.Lease.Host.SameProcess(token.Host))
                return OpOutcome.Ran(DbStatus.Fenced); // the node does not hold it: nothing about the account is looked at or told to anybody
            RedirectDecision decision = hub.Services.Redirects.CanBegin(s, token.CharacterId, header.AccountId);
            if (!decision.Allowed)
                return OpOutcome.Refused(decision.Refusal);
            if (dest.Role == LinkRole.Dungeon)
            {
                RunEntryDecision entry = hub.Services.Runs.AuthorizeEntry(s, dest, runId, token.CharacterId, header.AccountId);
                if (!entry.Allowed)
                    return OpOutcome.Refused(entry.Refusal);
            }

            string transferId = NewTransferId();
            byte[] secret = SystemRandom.Bytes(SecretBytes);
            try
            {
                string hash = RedirectSecret.Hash(transferId, secret);
                var destHost = new HostRef(dest.NodeId, dest.Generation, realm);
                SaveItem item = b.Item.ToSaveItem(s.NodeId, s.Generation);
                long ttl = hub.Timing.TransferTtlMs;
                DbResult<TransferTicket> r = ctx.Db.BeginTransfer(item.Token, item.ExpectedVersion, item.Set, destHost, ctx.Now, ttl, new TransferProtection(transferId, hash));
                if (!r.IsOk)
                    return IsPolicyStrike(r.Status) ? OpOutcome.Struck(r.Status, "transfer: provider refused") : OpOutcome.Ran(r.Status);
                uint expiresIn = (uint)Math.Max(0, Math.Min(r.Value.ExpiresMs - ctx.Now, ClusterLimits.MaxDurationMs));
                var begun = new TransferBegun
                {
                    Source = s, CharacterId = token.CharacterId, AccountId = header.AccountId, TransferId = r.Value.TransferId, Secret = (byte[])secret.Clone(),
                    DestNodeId = dest.NodeId, DestHost = dest.Entry != null ? dest.Entry.AdvertiseHost : "", DestPort = dest.Entry != null ? dest.Entry.AdvertisePort : 0,
                    DestGeneration = dest.Generation, DestRealm = realm, RunId = runId, ExpiresInMs = expiresIn, Epoch = token.Epoch,
                };
                hub.Metrics.Redirect("begun");
                try
                {
                    hub.Services.Redirects.TransferBegun(begun);
                }
                catch (Exception e)
                {
                    hub.Alarm("seam_fault", s.NodeId, "the redirect service threw while a transfer began (type " + e.GetType().Name + ")");
                    if (begun.Secret != null)
                        Array.Clear(begun.Secret, 0, begun.Secret.Length);
                }
                return OpOutcome.Ran(DbStatus.Ok, new RpcBeginTransferResult(r.Value.TransferId, expiresIn, token.Epoch, runId));
            }
            finally
            {
                Array.Clear(secret, 0, secret.Length);
            }
        }

        private static string NewTransferId() => Hex.Encode(SystemRandom.Bytes(16));

        // ====================================================================== AcceptTransfer
        /// <summary>
        /// <b>AcceptTransfer(characterId, transferId)</b>. The destination identity is the LINK's (server id, generation) and the realm is the TICKET's (made by the hub when the transfer began); the presented hash is the hub's: the stored hash of a ticket that a client REDEEMED through
        /// the hub (the redeem step is the proof; a ticket that was not redeemed is <c>Denied</c> by the database whatever a node says). A ticket that is not for this node and generation is refused (<c>NotHeld</c>) without touching the character.
        /// <b>Idempotency: yes</b> (the database gives a repeat by the same host the same grant while it still holds the character).
        /// </summary>
        private OpOutcome AcceptTransfer(NodeSession s, RpcAcceptTransfer b, OpContext ctx)
        {
            if (s.Frozen)
                return OpOutcome.Refused(RefuseReason.Frozen);
            TransferInfo t = ctx.Db.GetTransfer(b.TransferId);
            if (t == null || !string.Equals(t.ToServer, s.NodeId, StringComparison.Ordinal) || (t.ToGeneration != 0 && t.ToGeneration != s.Generation))
                return OpOutcome.Refused(RefuseReason.NotHeld);
            string presented = t.State == TransferState.Redeemed || t.State == TransferState.Accepted ? t.SecretHash : "";
            var dest = new HostRef(s.NodeId, s.Generation, t.ToRealm);
            DbResult<LeaseGrant> r = ctx.Db.AcceptTransfer(b.CharacterId, b.TransferId, dest, ctx.Now, LeaseTtlMs, presented);
            if (!r.IsOk)
                return OpOutcome.Ran(r.Status);
            LinkGrant link;
            try
            {
                link = GrantFor(s, r.Value, ctx.Now);
            }
            catch (ProtocolException)
            {
                TryGiveBack(ctx, r.Value);
                hub.Alarm("grant_unshowable", s.NodeId, "a stored character could not be shown to a node: its lease was given back");
                return OpOutcome.Ran(DbStatus.Invalid);
            }
            hub.Metrics.Redirect("accepted");
            Safe(() => hub.Services.Redirects.TransferAccepted(s, b.CharacterId, b.TransferId));
            return OpOutcome.Ran(DbStatus.Ok, new RpcGrantResult(link));
        }

        // ====================================================================== AbortTransfer
        /// <summary><b>AbortTransfer(token, transferId)</b>: the source takes the character back (a new epoch). <b>Idempotency: no</b> (it needs the character InTransit with that ticket; a repeat is <c>NotFound</c> or <c>Fenced</c>: the node's reconcile asks whether the lease is its own).</summary>
        private OpOutcome AbortTransfer(NodeSession s, RpcAbortTransfer b, OpContext ctx)
        {
            LeaseToken token = TokenOf(s, b.Token);
            DbResult<LeaseGrant> r = ctx.Db.AbortTransfer(token, b.TransferId, ctx.Now, LeaseTtlMs);
            if (!r.IsOk)
                return OpOutcome.Ran(r.Status);
            LinkGrant link;
            try
            {
                link = GrantFor(s, r.Value, ctx.Now);
            }
            catch (ProtocolException)
            {
                TryGiveBack(ctx, r.Value);
                hub.Alarm("grant_unshowable", s.NodeId, "a stored character could not be shown to a node: its lease was given back");
                return OpOutcome.Ran(DbStatus.Invalid);
            }
            hub.Metrics.Redirect("aborted");
            Safe(() => hub.Services.Redirects.TransferAborted(s, token.CharacterId, b.TransferId));
            return OpOutcome.Ran(DbStatus.Ok, new RpcGrantResult(link));
        }

        // ====================================================================== GetCharacterHeader
        /// <summary>
        /// <b>GetCharacterHeader(characterId)</b>, the reconcile read: ONLY for a character this node holds a lease for (as this server and generation), a ticket for (as the destination) or a grant for; anything else is <c>Refused(NotHeld)</c> and tells the node nothing (a character that does not
        /// exist and one it does not hold look the same). The answer has no sections, a pseudonym for the account and durations for the times. <b>Idempotency: yes</b> (a read).
        /// </summary>
        private OpOutcome GetCharacterHeader(NodeSession s, RpcGetCharacterHeader b, OpContext ctx)
        {
            CharacterRecord header = ctx.Db.GetCharacterHeader(b.CharacterId);
            if (header == null || header.IsDeleted || !(Holds(s, header) || IsFormerHolderOfFreeCharacter(s, header, ctx)))
                return OpOutcome.Refused(RefuseReason.NotHeld);
            LinkCharacter c = LinkCharacter.FromRecord(header, PseudonymOf(s, header.AccountId), ctx.Now, false, hub.ServePolicy);
            return OpOutcome.Ran(DbStatus.Ok, new RpcHeaderResult(c));
        }

        /// <summary>
        /// A Release that LANDED but whose answer was lost (a hub restart takes the ledger with it) must not read as "fenced" to the node: it reconciles by reading the header, and after the release nobody holds the character, so the plain rule would refuse it. The
        /// former holder may read the header of a character that NOBODY holds now when the newest lease or transfer row of its audit trail is THIS node's own release. The header has no sections; the read costs an audit read, so it is budgeted (a few a second).
        /// </summary>
        private bool IsFormerHolderOfFreeCharacter(NodeSession s, CharacterRecord header, OpContext ctx)
        {
            if (header.Lease != null || header.Transfer != null)
                return false;
            NodeBudgets budgets = s.Record.Budgets;
            if (budgets != null && !budgets.TryTakeProofRead())
                return false;
            List<AuditEntry> rows = ctx.Db.ReadAudit(16, header.Id); // newest first
            if (rows == null)
                return false;
            foreach (AuditEntry row in rows)
            {
                string kind = row.Kind ?? "";
                if (kind.StartsWith("lease.", StringComparison.Ordinal) || kind.StartsWith("transfer.", StringComparison.Ordinal))
                    return string.Equals(kind, AuditKinds.LeaseReleased, StringComparison.Ordinal) && string.Equals(row.ServerId, s.NodeId, StringComparison.Ordinal);
            }
            return false;
        }

        // ====================================================================== Report
        /// <summary>
        /// <b>Report(kind, characterId, detail)</b>: evidence is a HINT, never a decision. The kind is allow-listed (a closed enumeration mapped to <c>node.*</c> audit kinds the database does not reserve), the detail is clipped to 256 characters, the server id of the audit row is FORCED to the
        /// authenticated node, at most 20 rows a second per node are stored (the rest are counted, <c>Refused(Budget)</c>), and a character may only be named when the node holds it (<c>Refused(NotHeld)</c>). A conservation report counts as a strike. <b>Idempotency: yes</b> (a repeat adds a row,
        /// within the budget: evidence may be counted twice, never acted on twice).
        /// </summary>
        private OpOutcome Report(NodeSession s, RpcReport b, OpContext ctx)
        {
            if (!s.Record.ReportBucket.TryTake(1.0))
            {
                hub.Metrics.AuditDropped.Inc(); // counted, not stored
                System.Threading.Interlocked.Increment(ref auditDropped);
                return OpOutcome.Refused(RefuseReason.Budget);
            }
            string characterId = b.CharacterId;
            if (characterId.Length != 0)
            {
                CharacterRecord header = ctx.Db.GetCharacterHeader(characterId);
                if (header == null || !Holds(s, header))
                    return OpOutcome.Refused(RefuseReason.NotHeld);
            }
            string kind = AuditKindOf(b.Kind);
            string detail = b.Detail.Length > ClusterLimits.MaxReportDetailChars ? b.Detail.Substring(0, ClusterLimits.MaxReportDetailChars) : b.Detail;
            ctx.Db.Audit(kind, characterId.Length == 0 ? null : characterId, null, s.NodeId, detail, ctx.Now);
            if (b.Kind == ReportKind.ConservationDelta)
                return OpOutcome.Struck(DbStatus.Ok, "conservation report");
            return OpOutcome.Ran(DbStatus.Ok);
        }

        private static string AuditKindOf(ReportKind kind)
        {
            switch (kind)
            {
                case ReportKind.Evidence: return "node.evidence";
                case ReportKind.ConservationDelta: return "node.conservation";
                case ReportKind.ClientAbuse: return "node.client_abuse";
                case ReportKind.NodeAnomaly: return "node.anomaly";
                default: return "node.info";
            }
        }

        // ====================================================================== AllocateRun
        /// <summary>
        /// <b>AllocateRun(shareKey, presetKey, members)</b>: the run orchestrator's (task H2); the core runs it on the orchestration workers (it may wait for the host) behind the same exactly-once machinery. The default service has no orchestrator and answers NoCapacity.
        /// <b>Idempotency: yes</b> (the same share key returns the same run until it closes: the orchestrator's contract).
        /// </summary>
        private OpOutcome AllocateRun(NodeSession s, RpcAllocateRun b)
        {
            if (s.Role != LinkRole.City)
                return OpOutcome.Refused(RefuseReason.Role);
            if (hub.Registry.Maintenance)
                return OpOutcome.Refused(RefuseReason.Maintenance);
            if (s.Frozen)
                return OpOutcome.Refused(RefuseReason.Frozen);
            RpcAllocateRunResult result = hub.Services.Runs.Allocate(new RunAllocationRequest(s, RunKeys.Scope(s.NodeId, RealmIds.City, b.ShareKey), b.PresetKey, b.Members)); // the share key is scoped to THIS node: a node never reaches another city's run by naming its key
            return OpOutcome.Ran(DbStatus.Ok, result ?? RpcAllocateRunResult.NoCapacity());
        }

        // ====================================================================== helpers
        /// <summary>Calls a seam; an exception is logged and counted, never propagated (a seam must not turn a committed operation into a failure).</summary>
        private void Safe(Action seam)
        {
            try
            {
                seam();
            }
            catch (Exception e)
            {
                System.Threading.Interlocked.Increment(ref faults);
                hub.Alarm("seam_fault", null, "a service seam threw (type " + e.GetType().Name + ")");
            }
        }
    }
}
