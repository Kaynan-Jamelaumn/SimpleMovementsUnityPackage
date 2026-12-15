using System;
using System.Collections.Generic;
using System.Threading;

namespace GameNet.Persistence
{
    // Hand-offs: between the realms of one process (the player stays), and REDIRECTS to another server (the player leaves; a disconnect IS the redirect, so the source must not treat it as an abort).
    public sealed partial class SessionManager
    {
        // ================================================================== hand-offs
        /// <summary>
        /// The source side of a hand-off: commits the final state of the realm being left and freezes the character. <paramref name="destServer"/>
        /// null or this server = a hand-off between the realms of this process (the player stays). Another server = a REDIRECT: the player is about to leave for it, and
        /// <see cref="Close"/> then PARKS the session instead of taking the character back; the ticket gets the short <see cref="PersistenceOptions.RedirectTtlMs"/>.
        /// </summary>
        public TransferOutcome BeginTransfer(LiveCharacter s, string destRealm, IDictionary<string, string> sections, string destServer = null)
            => BeginTransferCore(s, destServer, destRealm, sections, 0, null, 0);

        /// <summary>
        /// A redirect with everything the hub decides: the destination's <paramref name="destGeneration"/> (a ticket for the previous incarnation of a restarted destination can never be used), the hash of the secret
        /// the hub made (<paramref name="protection"/>, null on a node: the hub's service adds it) and a ticket time to live (0 = <see cref="PersistenceOptions.RedirectTtlMs"/>).
        /// </summary>
        public TransferOutcome BeginRedirect(LiveCharacter s, string destServer, string destRealm, IDictionary<string, string> sections, long destGeneration = 0, TransferProtection protection = null, long ticketTtlMs = 0)
        {
            if (string.IsNullOrWhiteSpace(destServer) || destServer == ServerId)
                return new TransferOutcome { Status = DbStatus.Invalid, Message = "a redirect goes to another server" };
            return BeginTransferCore(s, destServer, destRealm, sections, destGeneration, protection, ticketTtlMs);
        }

        private TransferOutcome BeginTransferCore(LiveCharacter s, string destServer, string destRealm, IDictionary<string, string> sections, long destGeneration, TransferProtection protection, long ticketTtlMs)
        {
            NotInsideACell(nameof(BeginTransfer));
            Dictionary<string, string> copy = sections != null ? new Dictionary<string, string>(sections, StringComparer.Ordinal) : null;
            for (int round = 0; round < 3; round++)
            {
                bool completed = Execute(s.Cell, () => BeginCore(s, destServer, destRealm, copy, destGeneration, protection, ticketTtlMs, 0), WaitMs, true, out TransferOutcome r, out bool started);
                if (!completed)
                    return Done(started
                        ? new TransferOutcome { Status = DbStatus.Unavailable, InProgress = true, Message = "the hand-off is being committed: ask the session's state" }
                        : new TransferOutcome { Status = DbStatus.Throttled, Message = "busy: the character's queue is not empty" });
                if (!r.NeedsGroup)
                    return Done(r);
                SaveOutcome g = SettleGroupOf(s);
                if (g != null)
                    return Done(new TransferOutcome { Status = g.Status, Message = g.Message });
            }
            return Done(new TransferOutcome { Status = DbStatus.Unavailable, Message = "a trade of this character is still waiting to be stored" });
        }

        private TransferOutcome BeginCore(LiveCharacter s, string destServer, string destRealm, IDictionary<string, string> sections, long destGeneration, TransferProtection protection, long ticketTtlMs, int attempt)
        {
            SaveOutcome bad = Prepare(s, false);
            if (bad != null)
                return new TransferOutcome { Status = bad.Status, Message = bad.Message, NeedsGroup = bad.NeedsGroup };
            SaveSet set = Diff(s, sections, false);
            set.Nonce = Ids.New();
            bool redirect = destServer != null && destServer != ServerId;
            long ttl = ticketTtlMs > 0 ? ticketTtlMs : (redirect ? options.RedirectTtlMs : options.TransferTtlMs);
            var dest = new HostRef(destServer ?? ServerId, destGeneration, destRealm);
            var pending = new LiveCharacter.TransferPending { Nonce = set.Nonce, Set = set, Dest = dest, Redirect = redirect, TtlMs = ttl };
            long t0 = Mono;
            Remember(s, new LiveCharacter.SentWrite { Nonce = set.Nonce, Set = set, BaseVersion = s.Version, Transfer = pending, SentAt = t0 });
            DbResult<TransferTicket> r;
            try
            {
                r = db.BeginTransfer(s.Token, s.Version, set, dest, Now, ttl, protection);
            }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                if (e.OutcomeUnknown)
                    s.PendingTransfer = pending;
                else
                    Unremember(s, set.Nonce);
                return new TransferOutcome { Status = DbStatus.Unavailable, Message = e.Message };
            }
            if (!r.IsOk)
            {
                if (r.Status == DbStatus.Conflict)
                {
                    Count(c => { c.Conflicts++; c.SaveFailures++; });
                    Reconciled outcome = Reconcile(s, "a hand-off was refused with a version conflict");
                    if (outcome == Reconciled.Adopted && attempt < 1)
                        return BeginCore(s, destServer, destRealm, sections, destGeneration, protection, ticketTtlMs, attempt + 1);
                    Unremember(s, set.Nonce);
                    return new TransferOutcome { Status = s.State == SessionState.Lost ? DbStatus.Fenced : DbStatus.Conflict, Message = s.State == SessionState.Lost ? s.LostReason : r.Message };
                }
                Unremember(s, set.Nonce);
                SaveOutcome refused = Refused(s, r.Status, r.Message);
                return new TransferOutcome { Status = refused.Status, Message = refused.Message };
            }
            Applied(s, set, r.Value.Version, t0);
            s.State = SessionState.InTransit;
            s.TransferId = r.Value.TransferId;
            s.TransferRedirect = redirect;
            s.TransferTtlMs = ttl;
            s.TransferBeganMs = Mono; // AFTER the answer: the ticket's expiry is at least this far away from the database's own receipt, never earlier than our send
            RememberTransfer(s);
            Count(c => c.Transfers++);
            return new TransferOutcome { Status = DbStatus.Ok, Ticket = r.Value };
        }

        /// <summary>A hand-off that turned out to be stored although its answer was lost: the session is in transit.</summary>
        private void AdoptTransfer(LiveCharacter s, CharacterRecord row, LiveCharacter.TransferPending p)
        {
            s.State = SessionState.InTransit;
            s.TransferId = row.Transfer.Id;
            s.PendingTransfer = null;
            s.TransferRedirect = p.Redirect;
            s.TransferTtlMs = p.TtlMs;
            s.TransferBeganMs = Mono;
            RememberTransfer(s);
        }

        /// <summary>
        /// The destination side, for a hand-off inside this server: takes the character under the destination realm's host, with a new
        /// epoch. The session keeps its object; its token is replaced. Repeating it after an unanswered call is safe.
        /// </summary>
        public TransferOutcome CompleteTransfer(LiveCharacter s, string destRealm)
        {
            NotInsideACell(nameof(CompleteTransfer));
            return Done(Run(s.Cell, () => CompleteCore(s, destRealm)));
        }

        private TransferOutcome CompleteCore(LiveCharacter s, string destRealm)
        {
            if (s.State == SessionState.Lost)
                return new TransferOutcome { Status = DbStatus.Fenced, Message = s.LostReason };
            if (s.State != SessionState.InTransit && s.PendingTransfer != null)
            {
                SaveOutcome bad = ReconcileOrFail(s);
                if (bad != null)
                    return new TransferOutcome { Status = bad.Status, Message = bad.Message };
            }
            if (s.State != SessionState.InTransit)
                return new TransferOutcome { Status = DbStatus.Invalid, Message = "no hand-off is pending (the session is " + s.State + ")" };
            DbResult<LeaseGrant> r;
            HostRef dest = HostFor(destRealm);
            try
            {
                r = db.AcceptTransfer(s.CharacterId, s.TransferId, dest, Now, options.LeaseTtlMs, "");
            }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                return new TransferOutcome { Status = DbStatus.Unavailable, Message = e.Message };
            }
            if (!r.IsOk)
            {
                if (r.Status == DbStatus.Fenced || r.Status == DbStatus.NotFound || r.Status == DbStatus.Expired)
                {
                    Count(c => c.Fenced++);
                    MarkLost(s, "the hand-off could not be completed: " + r.Status + " " + r.Message);
                }
                return new TransferOutcome { Status = r.Status, Message = r.Message };
            }
            lock (gate)
                ForgetTransferLocked(s);
            s.Token = r.Value.Token;
            s.Host = r.Value.Token.Host;
            s.Version = r.Value.Record.Version;
            s.State = SessionState.Active;
            s.TransferId = "";
            s.TransferRedirect = false;
            ProveAuthority(s);   // the grant may be the replay of an earlier accept: it says nothing about how long the lease lives
            lock (s.LastSaved)
            {
                s.LastSaved.Clear();
                foreach (KeyValuePair<string, SectionData> kv in r.Value.Record.Sections)
                    s.LastSaved[kv.Key] = kv.Value.Data;
            }
            return new TransferOutcome { Status = DbStatus.Ok };
        }

        /// <summary>
        /// Takes the character back from a hand-off that did not complete (the destination never answered). A session that was PARKED (its player left) is then closed: the character is released with the state the
        /// hand-off stored.
        /// </summary>
        public TransferOutcome AbortTransfer(LiveCharacter s)
        {
            NotInsideACell(nameof(AbortTransfer));
            return Done(Run(s.Cell, () => AbortPublicCore(s)));
        }

        private TransferOutcome AbortPublicCore(LiveCharacter s)
        {
            if (s.State != SessionState.InTransit && s.State != SessionState.Parked)
                return new TransferOutcome { Status = DbStatus.Invalid, Message = "no hand-off is pending" };
            bool parked = s.State == SessionState.Parked;
            TransferOutcome o = AbortCore(s, !parked);
            if (!o.IsOk)
                return o;
            if (parked)
                FinishParked(s);
            else
                s.State = SessionState.Active;
            return o;
        }

        /// <summary>Takes the character back from a pending hand-off (the session's state is the caller's business).</summary>
        private TransferOutcome AbortCore(LiveCharacter s, bool prove = true)
        {
            if (s.AbortUnknown)
            {
                // an earlier abort got no answer: did it happen? A repeated abort with the old token would be refused, so look first
                TransferOutcome found = FindAbortedTransfer(s, prove);
                if (found != null)
                    return found;
            }
            DbResult<LeaseGrant> r;
            try
            {
                r = db.AbortTransfer(s.Token, s.TransferId, Now, options.LeaseTtlMs);
            }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                if (e.OutcomeUnknown)
                    s.AbortUnknown = true;
                return new TransferOutcome { Status = DbStatus.Unavailable, Message = e.Message };
            }
            if (!r.IsOk)
            {
                if (r.Status == DbStatus.Fenced || r.Status == DbStatus.NotFound)
                {
                    Count(c => c.Fenced++);
                    MarkLost(s, "the hand-off was completed by the destination: " + r.Message);
                }
                return new TransferOutcome { Status = r.Status, Message = r.Message };
            }
            lock (gate)
                ForgetTransferLocked(s);
            s.Token = r.Value.Token;
            s.Version = r.Value.Record.Version;
            s.TransferId = "";
            s.TransferRedirect = false;
            s.AbortUnknown = false;
            if (prove)
                ProveAuthority(s);   // a repeated abort returns the same grant without extending its lease
            return new TransferOutcome { Status = DbStatus.Ok };
        }

        /// <summary>
        /// The abort whose answer was lost: if the character is held by THIS host again, under a newer epoch, with no hand-off pending, the abort happened; the session takes the new epoch. Null when it did not happen
        /// (the abort is sent again) or the database cannot be asked (<see cref="TransferOutcome"/> says so).
        /// </summary>
        private TransferOutcome FindAbortedTransfer(LiveCharacter s, bool prove)
        {
            CharacterRecord row;
            try { row = db.GetCharacter(s.CharacterId); }
            catch (DbUnavailableException e)
            {
                Count(c => c.Unavailable++);
                return new TransferOutcome { Status = DbStatus.Unavailable, Message = "an abort is not settled and the database cannot be asked: " + e.Message };
            }
            Count(c => c.Reconciled++);
            if (row != null && row.Transfer == null && row.Lease != null && row.Lease.State == LeaseState.Active && row.Lease.Host.Same(s.Token.Host) && row.Lease.Epoch > s.Token.Epoch
                && row.LastTransfer != null && row.LastTransfer.Id == s.TransferId && row.LastTransfer.State == TransferState.Aborted)
            {
                lock (gate)
                    ForgetTransferLocked(s);
                s.Token = new LeaseToken(s.CharacterId, row.Lease.Host.Clone(), row.Lease.Epoch);
                s.Version = row.Version;
                s.TransferId = "";
                s.TransferRedirect = false;
                s.AbortUnknown = false;
                if (prove)
                    ProveAuthority(s);
                Note($"{s.Name}: an unanswered abort was found done (epoch {row.Lease.Epoch}).");
                return new TransferOutcome { Status = DbStatus.Ok };
            }
            s.AbortUnknown = false;   // it did not happen: the next attempt is a normal one
            return null;
        }

        /// <summary>
        /// The destination server took the character (its hand-off was begun here): this server forgets the session without touching the
        /// database (the lease is the destination's now). Do it only after the destination confirmed; until then <see cref="AbortTransfer"/>
        /// can still take the character back. Works on a parked session too.
        /// </summary>
        public void Detach(LiveCharacter s)
        {
            NotInsideACell(nameof(Detach));
            Run(s.Cell, () => { DetachCore(s); return true; });
            Done(true);
        }

        /// <summary>The hub reported <see cref="TransferResolution.Accepted"/> for this session's transfer (same as <see cref="Detach"/>).</summary>
        public void AcceptResolved(LiveCharacter s) => Detach(s);

        private bool DetachCore(LiveCharacter s)
        {
            if (s.State != SessionState.InTransit && s.State != SessionState.Parked)
                return false;
            lock (gate)
                ForgetTransferLocked(s);
            s.State = SessionState.Closed;
            Forget(s);
            Count(c => c.Detached++);
            return true;
        }

        // ================================================================== parked redirects
        /// <summary>
        /// The player left while the redirect ticket is out. The hand-off must NOT be aborted (the client is on its way to redeem it: an abort would kill the ticket and the destination's accept would find
        /// nothing - experiment E1): the session keeps its Begin state, records the transfer and a node-monotonic deadline (the ticket's time to live from when this server learned of it, plus a grace), and
        /// waits for the hub (<see cref="TransferResolved"/>). It is not renewed and not retried meanwhile, and it never captures a fresh state: what the hand-off stored is final.
        /// </summary>
        private SaveOutcome Park(LiveCharacter s)
        {
            s.State = SessionState.Parked;
            s.ParkedDeadlineMs = (Mutations & SessionMutations.ParkedAbortsEarly) != 0 ? s.TransferBeganMs : s.TransferBeganMs + s.TransferTtlMs + options.ParkedGraceMs;
            s.NextRetryMs = 0;
            s.Refusals = 0;
            Count(c => c.Parked++);
            Note($"{s.Name}: the player left while redirect {s.TransferId} is out: the session is parked (gives up in {Math.Max(0, s.ParkedDeadlineMs - Mono)} ms).");
            return new SaveOutcome { Status = DbStatus.Ok, Version = s.Version, Message = "parked: the hub resolves the redirect" };
        }

        /// <summary>The ticket's time is over by more than the grace and the hub has said nothing: take the character back and release it.</summary>
        private void GiveUpParked(LiveCharacter s)
        {
            TransferOutcome back = AbortCore(s, false);
            if (!back.IsOk)
            {
                if (s.State == SessionState.Lost)
                    Forget(s);
                else
                    BackOff(s);
                return;
            }
            Note($"{s.Name}: a parked redirect was given up after its ticket ran out; the character is taken back.");
            FinishParked(s);
        }

        /// <summary>A parked session's hand-off ended without the destination: the character is released as the hand-off left it.</summary>
        private void FinishParked(LiveCharacter s)
        {
            s.State = SessionState.Closing;
            s.ClosingSections = new Dictionary<string, string>(StringComparer.Ordinal);
            TryClose(s);
        }

        /// <summary>
        /// The hub (the redirect saga's coordinator) says how a redirect that began here ended. <c>Accepted</c>: the destination has the character, this session is forgotten. <c>Aborted</c> / <c>Expired</c>: this server takes the character
        /// back; a parked session is then released (its player is gone), one whose player is still here is active again. Repeating a resolution that was applied finds nothing and changes nothing.
        /// </summary>
        public TransferResolveResult TransferResolved(string transferId, TransferResolution outcome)
        {
            NotInsideACell(nameof(TransferResolved));
            LiveCharacter s;
            lock (gate)
                transfers.TryGetValue(transferId ?? "", out s);
            if (s == null)
                return Done(new TransferResolveResult { Found = false, Status = DbStatus.NotFound, Message = "no session of this server awaits that transfer (resolved already, or never begun here)" });
            return Done(Run(s.Cell, () => ResolveCore(s, transferId, outcome)));
        }

        private TransferResolveResult ResolveCore(LiveCharacter s, string transferId, TransferResolution outcome)
        {
            if (s.TransferId != transferId || (s.State != SessionState.InTransit && s.State != SessionState.Parked))
                return new TransferResolveResult { Found = false, Status = DbStatus.NotFound, Message = "the transfer was resolved already" };
            if (outcome == TransferResolution.Accepted)
            {
                DetachCore(s);
                Emit(() => Invoke(TransferSettled, s, TransferResolution.Accepted, "TransferSettled"));
                return new TransferResolveResult { Found = true, Status = DbStatus.Ok, Session = s };
            }
            bool parked = s.State == SessionState.Parked;
            TransferOutcome back = AbortCore(s, !parked);
            if (!back.IsOk)
            {
                if (s.State == SessionState.Lost)
                    Forget(s);
                else
                    BackOff(s);
                return new TransferResolveResult { Found = true, Status = back.Status, Message = back.Message, Session = s };
            }
            if (parked)
                FinishParked(s);
            else
                s.State = SessionState.Active;
            Emit(() => Invoke(TransferSettled, s, outcome, "TransferSettled"));
            return new TransferResolveResult { Found = true, Status = DbStatus.Ok, Session = s };
        }

        /// <summary>What this server knows about a transfer it began (for a client that reconnects to the source, or the hub after its own restart).</summary>
        public TransferStatusInfo TransferStatus(string transferId)
        {
            LiveCharacter s;
            lock (gate)
                transfers.TryGetValue(transferId ?? "", out s);
            if (s == null)
                return new TransferStatusInfo { Known = false, TransferId = transferId ?? "" };
            SessionState st = s.State;
            return new TransferStatusInfo
            {
                Known = true, TransferId = transferId, CharacterId = s.CharacterId, State = st, Redirect = s.TransferRedirect,
                RemainingMs = st == SessionState.Parked ? Math.Max(0, s.ParkedDeadlineMs - Mono) : 0,
            };
        }
    }
}
