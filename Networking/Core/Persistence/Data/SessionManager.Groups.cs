using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace GameNet.Persistence
{
    // Several characters at once (a trade, a value move). A GROUP JOB takes the cells of all its characters in one canonical order (by character id) with a deadline, so two trades that touch the same
    // characters in opposite orders can never deadlock, and nothing of those characters runs meanwhile. A group job never holds a cell while it waits for another one in a different order: it gives
    // everything back and starts again with the larger set.
    public sealed partial class SessionManager
    {
        /// <summary>One participant of <see cref="SaveTogether"/>.</summary>
        public struct Part
        {
            public LiveCharacter Session;
            public IDictionary<string, string> Sections;
        }

        private readonly Dictionary<string, Action<ValueMoveEnd>> moveWaiters = new Dictionary<string, Action<ValueMoveEnd>>(StringComparer.Ordinal);
        private readonly Dictionary<string, ValueMoveEnd> settledMoves = new Dictionary<string, ValueMoveEnd>(StringComparer.Ordinal);
        private readonly Queue<string> settledOrder = new Queue<string>();

        // ================================================================== taking the cells
        private bool AcquireClosure(IEnumerable<LiveCharacter> seed, long timeoutMs, out List<LiveCharacter> held)
        {
            var set = new HashSet<LiveCharacter>(seed);
            var watch = Stopwatch.StartNew();
            for (int round = 0; round < 6; round++)
            {
                var order = new List<LiveCharacter>(set);
                order.Sort((a, b) => string.CompareOrdinal(a.CharacterId, b.CharacterId));
                var mine = new List<LiveCharacter>(order.Count);
                bool ok = true;
                foreach (LiveCharacter m in order)
                {
                    long left = Math.Max(0, timeoutMs - watch.ElapsedMilliseconds);
                    if (!m.Cell.TryAcquire(left))
                    {
                        ok = false;
                        break;
                    }
                    mine.Add(m);
                }
                if (!ok)
                {
                    ReleaseAll(mine, true);
                    held = null;
                    return false;
                }
                // every trade a member is still part of must be held too (its settling touches all its members)
                List<LiveCharacter> extra = null;
                foreach (LiveCharacter m in order)
                {
                    LiveCharacter.TogetherGroup g = m.Group;
                    if (g == null)
                        continue;
                    foreach (LiveCharacter x in g.Members)
                        if (!set.Contains(x))
                            (extra ?? (extra = new List<LiveCharacter>())).Add(x);
                }
                if (extra == null)
                {
                    held = mine;
                    return true;
                }
                ReleaseAll(mine, true);
                foreach (LiveCharacter x in extra)
                    set.Add(x);
            }
            held = null;
            return false;
        }

        private static void ReleaseAll(List<LiveCharacter> held, bool onAcquiringThread)
        {
            for (int i = held.Count - 1; i >= 0; i--)
                held[i].Cell.Release(onAcquiringThread);
        }

        // ================================================================== trades
        /// <summary>
        /// Stores several characters in ONE transaction (a trade): all of them or none. Every section named is written (a trade changes
        /// what the characters hold, so nothing is skipped as "unchanged"). When the database cannot be reached the outcome is
        /// <see cref="DbStatus.Unavailable"/> and the trade stays WAITING: the characters cannot be saved alone until it is stored
        /// (<see cref="Pump"/> retries it); if it can never be stored, every participant is lost (see the class summary). With a pool, <see cref="DbStatus.Throttled"/> ("busy") means the
        /// cells of the characters could not be taken in time and NOTHING was done: the caller undoes its exchange. A game that must not release anything before the commit is acknowledged
        /// uses <see cref="CommitValueMove"/>.
        /// </summary>
        public SaveOutcome SaveTogether(IList<Part> parts)
        {
            NotInsideACell(nameof(SaveTogether));
            if (parts == null || parts.Count == 0)
                return SaveOutcome.Fail(DbStatus.Invalid, "nobody to save");
            var seen = new HashSet<LiveCharacter>();
            foreach (Part p in parts)
                if (p.Session == null || !seen.Add(p.Session))
                    return SaveOutcome.Fail(DbStatus.Invalid, "a character appears twice (or a part is empty)");
            if (!AcquireClosure(seen, options.GroupAcquireMs, out List<LiveCharacter> held))
            {
                Count(c => c.GroupBusy++);
                return Done(SaveOutcome.Fail(DbStatus.Throttled, "busy: the characters of the trade could not be taken in time; nothing was done"));
            }
            try
            {
                var group = new LiveCharacter.TogetherGroup
                {
                    Members = new List<LiveCharacter>(parts.Count), Sets = new List<SaveSet>(parts.Count), Nonce = Ids.New(),
                };
                foreach (Part p in parts)
                    group.Members.Add(p.Session);
                foreach (Part p in parts)
                {
                    SaveOutcome bad = Prepare(p.Session, true);
                    if (bad != null)
                    {
                        // The characters' states were already changed in memory (that is when this is called) but the trade cannot even be
                        // started: it must not survive for any of them (call Settle first and trade only when it says true).
                        FailGroup(group, "a trade was made on a character that was not settled (" + bad.Message + ")");
                        return Done(bad);
                    }
                }
                foreach (Part p in parts)
                {
                    SaveSet set = Diff(p.Session, p.Sections, true);
                    set.Nonce = group.Nonce;
                    group.Sets.Add(set);
                }
                return Done(CommitGroup(group));
            }
            finally
            {
                ReleaseAll(held, true);
            }
        }

        private SaveOutcome CommitGroup(LiveCharacter.TogetherGroup g)
        {
            var items = new List<SaveItem>(g.Members.Count);
            for (int i = 0; i < g.Members.Count; i++)
                items.Add(new SaveItem { Token = g.Members[i].Token, ExpectedVersion = g.Members[i].Version, Set = g.Sets[i] });
            long t0 = Mono;
            g.SentAt = t0;
            var watch = Stopwatch.StartNew();
            DbResult<List<long>> r;
            try
            {
                r = db.SaveMany(items, Now, options.LeaseTtlMs);
            }
            catch (DbUnavailableException e)
            {
                Count(c => { c.Unavailable++; c.SaveFailures++; });
                g.Unknown |= e.OutcomeUnknown;
                foreach (LiveCharacter m in g.Members)
                    m.Group = g;
                return SaveOutcome.Fail(DbStatus.Unavailable, e.Message);
            }
            double ms = watch.Elapsed.TotalMilliseconds;
            if (!r.IsOk)
            {
                // Refused for good: what the trade did in memory can never be stored, so it must not survive for any of them.
                if (r.Index >= 0 && r.Index < g.Members.Count)
                    Refused(g.Members[r.Index], r.Status, r.Message);
                else
                    Count(c => c.SaveFailures++);
                FailGroup(g, "the trade could not be stored (" + r.Status + ": " + r.Message + ")");
                return SaveOutcome.Fail(r.Status, r.Message);
            }
            for (int i = 0; i < g.Members.Count; i++)
            {
                g.Members[i].Group = null;
                Applied(g.Members[i], g.Sets[i], r.Value[i], t0);
            }
            Count(c =>
            {
                c.AtomicSaves++;
                c.TotalSaveMs += ms;
                c.LastSaveMs = ms;
                if (ms > c.MaxSaveMs) c.MaxSaveMs = ms;
            });
            return new SaveOutcome { Status = DbStatus.Ok, Version = r.Value[0], Wrote = true, SectionsWritten = g.Sets.Count };
        }

        private void FailGroup(LiveCharacter.TogetherGroup g, string reason, ValueMoveEnd end = ValueMoveEnd.NotStored)
        {
            Count(c => c.GroupsFailed++);
            foreach (LiveCharacter m in g.Members)
                m.Group = null;
            foreach (LiveCharacter m in g.Members)
                MarkLost(m, reason);
            if (g.IsValueMove)
                SettleMove(g.MoveId, end, g.Members);
        }

        /// <summary>
        /// Settles a trade that waits to be stored (called with every cell of the trade held): the unanswered commit is looked up, and stored (or found stored) now. Null when nothing is waiting any more.
        /// A value move that is found NOT stored is not sent again: it is discarded and its caller (who is holding the value in escrow) is told to revert.
        /// </summary>
        private SaveOutcome SettleGroupCore(LiveCharacter.TogetherGroup g)
        {
            if (g.Members.Count == 0)
                return null;
            if (g.IsValueMove)
                return SettleMoveGroup(g);
            LiveCharacter first = g.Members[0];
            foreach (LiveCharacter m in g.Members)
                if (m.State == SessionState.Lost)
                {
                    FailGroup(g, "a character of the trade was lost (" + m.LostReason + ")");
                    return SaveOutcome.Fail(DbStatus.Fenced, first.LostReason);
                }
            if (g.Unknown)
            {
                var versions = new List<long>(g.Members.Count);
                int stored = 0;
                try
                {
                    foreach (LiveCharacter m in g.Members)
                    {
                        CharacterRecord row = db.GetCharacter(m.CharacterId);
                        if (row == null || row.Lease == null || row.Lease.Epoch != m.Token.Epoch || !row.Lease.Host.Same(m.Token.Host))
                        {
                            FailGroup(g, "a character of the trade is no longer held by this server");
                            return SaveOutcome.Fail(DbStatus.Fenced, first.LostReason);
                        }
                        versions.Add(row.Version);
                        if (row.LastNonce == g.Nonce)
                            stored++;
                    }
                }
                catch (DbUnavailableException e)
                {
                    Count(c => c.Unavailable++);
                    return SaveOutcome.Fail(DbStatus.Unavailable, "a trade is not settled and the database cannot be asked: " + e.Message);
                }
                Count(c => c.Reconciled++);
                if (stored == g.Members.Count)
                {
                    for (int i = 0; i < g.Members.Count; i++)
                    {
                        g.Members[i].Group = null;
                        Applied(g.Members[i], g.Sets[i], versions[i], g.SentAt);
                    }
                    Note($"{first.Name}: an unanswered trade was found stored.");
                    return null;
                }
                if (stored != 0)
                {
                    FailGroup(g, "a trade is stored for some of its characters only (the database broke its own atomicity)");
                    return SaveOutcome.Fail(DbStatus.Conflict, first.LostReason);
                }
                g.Unknown = false; // none of it is stored: send it again
            }
            SaveOutcome r = CommitGroup(g);
            return r.IsOk ? null : r;
        }

        /// <summary>
        /// An unknown VALUE MOVE: looked up member by member. A member whose last nonce is the move's has it stored; one still at the version the commit was sent from does not YET (nothing else wrote it
        /// either); anything else, and a character that was taken from this server, is not knowable. The caller's effect follows: stored = release, not stored = revert, unknowable = the safe direction of its
        /// kind. Never sent again.
        /// <para>"Not stored YET" is a read, and a read decides nothing while the request may still be on its way (a hub's queue, a pool that abandoned a running call): if the commit landed AFTER the
        /// caller reverted, the item would exist twice (the record keeps it, the world has it again) and a trade would be stored that both players were told had failed. So a move found not stored is first
        /// made impossible: an empty write at every member's base version, in one atomic commit (a FENCE). If it is stored, the version has moved on and the held-back commit can never land (it expects the
        /// base version); if it conflicts, the move was stored after all and is found so on the next look. Only after the fence is stored is the move "not stored" and the caller told to revert.</para>
        /// </summary>
        private SaveOutcome SettleMoveGroup(LiveCharacter.TogetherGroup g)
        {
            LiveCharacter first = g.Members[0];
            int n = g.Members.Count;
            for (int look = 0; ; look++)
            {
                int stored = 0, notStored = 0, fenced = 0;
                bool allOurs = true;
                var versions = new long[n];
                try
                {
                    for (int i = 0; i < n; i++)
                    {
                        LiveCharacter m = g.Members[i];
                        CharacterRecord row = db.GetCharacter(m.CharacterId);
                        bool ours = row != null && row.Lease != null && row.Lease.Epoch == m.Token.Epoch && row.Lease.Host.Same(m.Token.Host) && m.State != SessionState.Lost;
                        allOurs &= ours;
                        if (row == null)
                            continue;
                        if (row.LastNonce == g.Nonce)
                            stored++;
                        else if (g.FenceNonce != null && row.LastNonce == g.FenceNonce && i < g.BaseVersions.Count && row.Version == g.BaseVersions[i] + 1)
                            fenced++;   // our own fence is there (its answer was lost): the move can never land
                        else if (i < g.BaseVersions.Count && row.Version == g.BaseVersions[i])
                            notStored++;
                        versions[i] = row.Version;
                    }
                }
                catch (DbUnavailableException e)
                {
                    Count(c => c.Unavailable++);
                    return SaveOutcome.Fail(DbStatus.Unavailable, "a value move is not settled and the database cannot be asked: " + e.Message);
                }
                Count(c => c.Reconciled++);
                ValueMoveEnd end = stored == n ? ValueMoveEnd.Stored : (notStored + fenced == n && (notStored == n || fenced == n) ? ValueMoveEnd.NotStored : ValueMoveEnd.Unknowable);
                if (allOurs && end == ValueMoveEnd.Stored)
                {
                    for (int i = 0; i < n; i++)
                    {
                        g.Members[i].Group = null;
                        Applied(g.Members[i], g.Sets[i], versions[i], g.SentAt);
                    }
                    Note($"{first.Name}: an unanswered value move was found stored.");
                    SettleMove(g.MoveId, ValueMoveEnd.Stored, g.Members);
                    return null;
                }
                if (allOurs && end == ValueMoveEnd.NotStored)
                {
                    if (fenced == n)
                    {
                        // the fence is stored (found by a look: its answer was lost): the move is final, and each member's record is at the version the fence made
                        for (int i = 0; i < n; i++)
                        {
                            g.Members[i].Group = null;
                            Applied(g.Members[i], new SaveSet { Nonce = g.FenceNonce }, versions[i], g.FenceSentAt);
                        }
                        Note($"{first.Name}: an unanswered value move was found NOT stored and fenced off (it can no longer be stored).");
                        SettleMove(g.MoveId, ValueMoveEnd.NotStored, g.Members);
                        return null;
                    }
                    SaveOutcome fence = FenceMove(g, out bool conflict, out string refusal);
                    if (fence == null)
                        return null;   // the fence is stored: the move is final and was settled
                    if (conflict && look < 3)
                        continue;      // the held-back commit landed between the look and the fence: look again, it is stored
                    if (refusal != null)
                    {
                        FailGroup(g, "a value move that was not stored could not be fenced off (" + refusal + ")", ValueMoveEnd.Unknowable);
                        return SaveOutcome.Fail(DbStatus.Fenced, first.LostReason);
                    }
                    return fence;
                }
                string why = end == ValueMoveEnd.Stored ? "a value move is stored but a character of it is no longer held by this server"
                           : end == ValueMoveEnd.NotStored ? "a value move was not stored and a character of it is no longer held by this server"
                           : "a value move cannot be found: its characters were taken or written by somebody else since";
                FailGroup(g, why, end);
                return SaveOutcome.Fail(DbStatus.Fenced, first.LostReason);
            }
        }

        /// <summary>
        /// Writes the fence of an unstored value move: no sections, at every member's base version, in one atomic commit. Null = it is stored and the move was settled as not stored (the members are at the
        /// versions the fence made). Otherwise the failure to return, with <paramref name="conflict"/> when a version was not the base any more (look again), or <paramref name="refusal"/> when the
        /// database says a member is no longer held by this server (the move cannot be made final).
        /// </summary>
        private SaveOutcome FenceMove(LiveCharacter.TogetherGroup g, out bool conflict, out string refusal)
        {
            conflict = false;
            refusal = null;
            int n = g.Members.Count;
            if (g.FenceNonce == null)
                g.FenceNonce = Ids.New();
            var items = new List<SaveItem>(n);
            for (int i = 0; i < n; i++)
                items.Add(new SaveItem { Token = g.Members[i].Token, ExpectedVersion = g.BaseVersions[i], Set = new SaveSet { Nonce = g.FenceNonce } });
            long t0 = Mono;
            g.FenceSentAt = t0;
            DbResult<List<long>> r;
            try
            {
                r = db.SaveMany(items, Now, options.LeaseTtlMs);
            }
            catch (DbUnavailableException e)
            {
                Count(c => { c.Unavailable++; c.SaveFailures++; });
                // the fence may or may not have landed: the next look recognises it by its nonce
                return SaveOutcome.Fail(DbStatus.Unavailable, "a value move that was not stored could not be fenced off yet: " + e.Message);
            }
            if (!r.IsOk)
            {
                if (r.Status == DbStatus.Conflict)
                {
                    conflict = true;
                    return SaveOutcome.Fail(DbStatus.Conflict, r.Message);
                }
                if (r.Status == DbStatus.Fenced || r.Status == DbStatus.NotFound || r.Status == DbStatus.Frozen)
                {
                    refusal = r.Status + ": " + r.Message;
                    return SaveOutcome.Fail(r.Status, r.Message);
                }
                Count(c => c.SaveFailures++);
                return SaveOutcome.Fail(r.Status, r.Message);   // Throttled, TooLarge...: nothing was written, the next retry tries again
            }
            for (int i = 0; i < n; i++)
            {
                g.Members[i].Group = null;
                Applied(g.Members[i], new SaveSet { Nonce = g.FenceNonce }, r.Value[i], t0);
            }
            Note($"{g.Members[0].Name}: an unanswered value move was found NOT stored and was fenced off (it can no longer be stored).");
            SettleMove(g.MoveId, ValueMoveEnd.NotStored, g.Members);
            return null;
        }

        /// <summary>Settles the trade <paramref name="s"/> is part of, from a thread that holds no cell (takes every member's cell first). Null when it is settled (or none waits).</summary>
        private SaveOutcome SettleGroupOf(LiveCharacter s, bool spaceRetries = false)
        {
            LiveCharacter.TogetherGroup g = s.Group;
            if (g == null)
                return null;
            if (!AcquireClosure(g.Members, options.GroupAcquireMs, out List<LiveCharacter> held))
            {
                Count(c => c.GroupBusy++);
                return SaveOutcome.Fail(DbStatus.Throttled, "busy: the characters of a trade could not be taken in time");
            }
            try
            {
                LiveCharacter.TogetherGroup again = s.Group;
                if (again == null)
                    return null;
                SaveOutcome r = SettleGroupCore(again);
                if (r != null || spaceRetries)
                {
                    long next = Mono + options.RetryIntervalMs;
                    foreach (LiveCharacter m in held)
                        m.NextRetryMs = next;
                }
                return r;
            }
            finally
            {
                ReleaseAll(held, true);
            }
        }

        private void RetryGroup(LiveCharacter s, LiveCharacter.TogetherGroup g)
        {
            try
            {
                SettleGroupOf(s, true);
            }
            catch (Exception e)
            {
                Count(c => c.Faults++);
                Note("settling a trade threw: " + e.Message);
            }
            finally
            {
                Volatile.Write(ref g.Retrying, 0);
            }
        }

        // ================================================================== effect after acknowledgement
        /// <summary>
        /// Null = <paramref name="s"/> may move value now (see <see cref="ValueMoveGuard"/>), else the reason to show. Advisory and cheap (it reads, it waits for nothing): <see cref="CommitValueMove"/> checks again
        /// inside the session's cell.
        /// </summary>
        public string ValueMoveBlock(LiveCharacter s)
        {
            if (s == null)
                return "The character database is not available.";
            switch (s.State)
            {
                case SessionState.Active:
                    break;
                case SessionState.Lost:
                    return "Your character is no longer available here.";
                case SessionState.Closed:
                case SessionState.Closing:
                    return "Your character is leaving.";
                default:
                    return "Your character is changing place.";
            }
            // EscrowMoveId: a value move of this character whose answer is late is still in flight (a pooled executor leaves no Group for it): Prepare would refuse the next capture, so the gate says so now
            if (s.Group != null || s.PendingNonce != null || s.PendingTransfer != null || s.EscrowMoveId != null)
                return ValueMoveGuard.Saving;
            if (IsAuthorityDoubtful(s))
                return "Reconnecting to the character database...";
            if (ValueMoveBreakerOpen)
                return "The character database is slow: try again in a moment.";
            return null;
        }

        // ------------------------------------------------------------------ the circuit breaker of value moves
        private int valueMoveMisses;
        private long valueMoveBreakerUntil;

        /// <summary>The breaker is open: value moves are refused at once (see <see cref="PersistenceOptions.ValueMoveBreakerMisses"/>).</summary>
        public bool ValueMoveBreakerOpen => options.ValueMoveBreakerMisses > 0 && Mono < Interlocked.Read(ref valueMoveBreakerUntil);

        private void NoteValueMoveAnswered() => Interlocked.Exchange(ref valueMoveMisses, 0);

        private void NoteValueMoveMissed()
        {
            if (options.ValueMoveBreakerMisses <= 0)
                return;
            if (Interlocked.Increment(ref valueMoveMisses) >= options.ValueMoveBreakerMisses)
            {
                Interlocked.Exchange(ref valueMoveBreakerUntil, Mono + options.ValueMoveBreakerMs);
                Interlocked.Exchange(ref valueMoveMisses, 0);
                Count(c => c.ValueMoveBreakerTrips++);
                Note("value moves are refused for " + options.ValueMoveBreakerMs + " ms: " + options.ValueMoveBreakerMisses + " in a row did not answer in time");
            }
        }

        /// <summary>
        /// The commit a drop, a deposit, a sale or a trade releases its effect after: <paramref name="parts"/> (the characters' states AFTER the move) are stored in one transaction, within a hard deadline
        /// (<paramref name="deadlineMs"/>, 0 = <see cref="PersistenceOptions.ValueMoveDeadlineMs"/>, 1.5 s). <see cref="ValueMoveStatus.Committed"/>: acknowledged, release the effect.
        /// <see cref="ValueMoveStatus.NotCommitted"/>: definitely not stored (refused, busy, the database failed before it executed): revert the exchange and announce nothing.
        /// <see cref="ValueMoveStatus.Unknown"/>: the answer is missing; the value stays in escrow and <see cref="WhenSettled"/> / <see cref="ValueMoveSettled"/> report the end. <see cref="ValueMove.Run"/> wraps all of it.
        /// <para>Inline executor: the commit runs on the calling thread (its length is the database's own timeout; the deadline can only be checked afterwards). With a pool it runs on a thread that may wait and the call returns at the deadline.</para>
        /// </summary>
        public ValueMoveOutcome CommitValueMove(IList<Part> parts, long deadlineMs = 0)
        {
            NotInsideACell(nameof(CommitValueMove));
            string moveId = Ids.New();
            if (parts == null || parts.Count == 0)
                return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Invalid, "nobody to save", moveId);
            var sessionsOfMove = new List<LiveCharacter>(parts.Count);
            var seen = new HashSet<LiveCharacter>();
            foreach (Part p in parts)
                if (p.Session == null || !seen.Add(p.Session))
                    return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Invalid, "a character appears twice (or a part is empty)", moveId);
                else
                    sessionsOfMove.Add(p.Session);
            Count(c => c.ValueMoves++);
            long deadline = deadlineMs > 0 ? deadlineMs : options.ValueMoveDeadlineMs;
            if (!Inline)
            {
                // fail fast: the caller (the main thread) would only wait out its whole deadline for a job that cannot start
                if (ValueMoveBreakerOpen)
                {
                    Count(c => c.GroupBusy++);
                    return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Throttled, "busy: the database has not been answering in time; nothing was done", moveId);
                }
                if (!exec.HasFreeBlockingThread)
                {
                    Count(c => c.GroupBusy++);
                    NoteValueMoveMissed();
                    return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Throttled, "busy: every thread for commits is waiting for the database; nothing was done", moveId);
                }
            }
            // the sections are copied: the caller may change its dictionaries after the call returned at the deadline
            var copy = new List<Part>(parts.Count);
            foreach (Part p in parts)
                copy.Add(new Part { Session = p.Session, Sections = p.Sections != null ? new Dictionary<string, string>(p.Sections, StringComparer.Ordinal) : null });
            if (Inline)
                return Open(Done(MoveOnCells(copy, moveId, null)), sessionsOfMove);
            var call = new CellCall<ValueMoveOutcome>();
            exec.ScheduleBlocking(() =>
            {
                try { MoveOnCells(copy, moveId, call); }
                catch (Exception e)
                {
                    Count(c => c.Faults++);
                    Note("a value move threw: " + e.Message);
                    if (!call.Fail(e))
                        SettleMove(moveId, ValueMoveEnd.NotStored, MembersOf(copy));
                }
            });
            if (call.Wait(deadline, exec))
            {
                NoteValueMoveAnswered();
                return Open(call.Result, sessionsOfMove);
            }
            if (call.TryCancel())
            {
                Count(c => c.GroupBusy++);
                NoteValueMoveMissed();
                return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Throttled, "busy: the move did not start in time; nothing was done", moveId);
            }
            if (call.TryAbandon())
            {
                // the commit is in flight and its answer is late: it may be stored. The value stays in escrow until the job (or the pump) decides it.
                Count(c => c.ValueMovesUnknown++);
                NoteValueMoveMissed();
                if ((Mutations & SessionMutations.TimeoutIsNotCommitted) != 0)
                    return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Unavailable, "the commit did not answer in time", moveId);
                return Open(ValueMoveOutcome.Of(ValueMoveStatus.Unknown, DbStatus.Unavailable, "the commit did not answer in time: it may be stored", moveId), sessionsOfMove);
            }
            return Open(call.Result, sessionsOfMove);
        }

        /// <summary>The game is told "unknown": until it has acted on the end, no capture it takes of these characters may be written.</summary>
        private static ValueMoveOutcome Open(ValueMoveOutcome outcome, List<LiveCharacter> members)
        {
            if (outcome.Status == ValueMoveStatus.Unknown)
                foreach (LiveCharacter m in members)
                    m.AnswerOpen = true;
            return outcome;
        }

        private static List<LiveCharacter> MembersOf(List<Part> parts)
        {
            var list = new List<LiveCharacter>(parts.Count);
            foreach (Part p in parts)
                list.Add(p.Session);
            return list;
        }

        /// <summary>Takes the cells and runs the move. <paramref name="call"/> null = on the caller's thread.</summary>
        private ValueMoveOutcome MoveOnCells(List<Part> parts, string moveId, CellCall<ValueMoveOutcome> call)
        {
            var members = new List<LiveCharacter>(parts.Count);
            foreach (Part p in parts)
                members.Add(p.Session);
            if (!AcquireClosure(members, options.GroupAcquireMs, out List<LiveCharacter> held))
            {
                Count(c => c.GroupBusy++);
                ValueMoveOutcome busy = ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Throttled, "busy: the characters of the move could not be taken in time; nothing was done", moveId);
                if (call != null && call.TryStart())
                    call.Finish(busy);
                return busy;
            }
            try
            {
                if (call != null && !call.TryStart())
                    return null; // the caller cancelled while the cells were being taken: nothing was done
                ValueMoveOutcome outcome = MoveHeld(parts, moveId);
                bool collected = call == null || call.Finish(outcome);
                if (collected)
                {
                    // the caller has the answer and will act on it at once: the captures it takes afterwards may be written
                    if (outcome.Status != ValueMoveStatus.Unknown)
                        ClearEscrow(members, moveId);
                }
                else if (outcome.Status != ValueMoveStatus.Unknown)
                {
                    // the caller gave up waiting and was told "unknown": this job decides it (and the escrow ends when the caller's continuation has run)
                    SettleMove(moveId, outcome.Status == ValueMoveStatus.Committed ? ValueMoveEnd.Stored : ValueMoveEnd.NotStored, members);
                }
                return outcome;
            }
            finally
            {
                ReleaseAll(held, true);
            }
        }

        private ValueMoveOutcome MoveHeld(List<Part> parts, string moveId)
        {
            var group = new LiveCharacter.TogetherGroup
            {
                Members = new List<LiveCharacter>(parts.Count), Sets = new List<SaveSet>(parts.Count), Nonce = Ids.New(), IsValueMove = true, MoveId = moveId,
            };
            foreach (Part p in parts)
                group.Members.Add(p.Session);
            foreach (Part p in parts)
            {
                SaveOutcome bad = Prepare(p.Session, true);
                if (bad != null)
                    return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, bad.Status, "a character of the move is not settled: " + bad.Message, moveId);
            }
            foreach (Part p in parts)
            {
                SaveSet set = Diff(p.Session, p.Sections, true);
                set.Nonce = group.Nonce;
                group.Sets.Add(set);
            }
            foreach (LiveCharacter m in group.Members)
                m.EscrowMoveId = moveId; // from here until the outcome is acted on, no capture of the game may be written
            return MoveCommit(group, moveId);
        }

        private static void ClearEscrow(IEnumerable<LiveCharacter> members, string moveId)
        {
            foreach (LiveCharacter m in members)
                Interlocked.CompareExchange(ref m.EscrowMoveId, null, moveId);
        }

        private ValueMoveOutcome MoveCommit(LiveCharacter.TogetherGroup group, string moveId)
        {
            var items = new List<SaveItem>(group.Members.Count);
            for (int i = 0; i < group.Members.Count; i++)
            {
                items.Add(new SaveItem { Token = group.Members[i].Token, ExpectedVersion = group.Members[i].Version, Set = group.Sets[i] });
                group.BaseVersions.Add(group.Members[i].Version);
            }
            long t0 = Mono;
            group.SentAt = t0;
            var watch = Stopwatch.StartNew();
            DbResult<List<long>> r;
            try
            {
                r = db.SaveMany(items, Now, options.LeaseTtlMs);
            }
            catch (DbUnavailableException e)
            {
                Count(c => { c.Unavailable++; c.SaveFailures++; });
                if (!e.OutcomeUnknown)
                    return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, DbStatus.Unavailable, e.Message, moveId);
                group.Unknown = true;
                foreach (LiveCharacter m in group.Members)
                    m.Group = group;
                Count(c => c.ValueMovesUnknown++);
                return ValueMoveOutcome.Of(ValueMoveStatus.Unknown, DbStatus.Unavailable, e.Message, moveId);
            }
            double ms = watch.Elapsed.TotalMilliseconds;
            if (!r.IsOk)
            {
                switch (r.Status)
                {
                    case DbStatus.Fenced:
                    case DbStatus.NotFound:
                    case DbStatus.Frozen:
                    case DbStatus.Conflict:
                        // the characters' states diverged from the database: they cannot go on from memory
                        if (r.Index >= 0 && r.Index < group.Members.Count)
                            Refused(group.Members[r.Index], r.Status, r.Message);
                        else
                            Count(c => c.SaveFailures++);
                        group.IsValueMove = false; // the caller is told directly; nothing is "settled later"
                        FailGroup(group, "the value move could not be stored (" + r.Status + ": " + r.Message + ")");
                        break;
                    default:
                        Count(c => c.SaveFailures++); // Throttled, Denied, TooLarge, PolicyViolation, ...: nothing was written and nobody is lost
                        break;
                }
                return ValueMoveOutcome.Of(ValueMoveStatus.NotCommitted, r.Status, r.Message, moveId);
            }
            for (int i = 0; i < group.Members.Count; i++)
            {
                group.Members[i].Group = null;
                Applied(group.Members[i], group.Sets[i], r.Value[i], t0);
            }
            Count(c =>
            {
                c.AtomicSaves++;
                c.TotalSaveMs += ms;
                c.LastSaveMs = ms;
                if (ms > c.MaxSaveMs) c.MaxSaveMs = ms;
            });
            return ValueMoveOutcome.Of(ValueMoveStatus.Committed, DbStatus.Ok, "", moveId);
        }

        // ================================================================== the end of an unknown move
        /// <summary>
        /// Calls <paramref name="continuation"/> (how it ended) when the unknown value move <paramref name="moveId"/> is decided: on the caller's thread, from <see cref="Pump"/> (or at once when it
        /// was decided already).
        /// </summary>
        public void WhenSettled(string moveId, Action<ValueMoveEnd> continuation)
        {
            if (continuation == null || string.IsNullOrEmpty(moveId))
                return;
            bool known;
            ValueMoveEnd end;
            lock (gate)
            {
                known = settledMoves.TryGetValue(moveId, out end);
                if (!known)
                    moveWaiters[moveId] = continuation;
            }
            if (known)
                continuation(end);
        }

        private void SettleMove(string moveId, ValueMoveEnd end, IEnumerable<LiveCharacter> members)
        {
            if (string.IsNullOrEmpty(moveId))
                return;
            Action<ValueMoveEnd> waiter = null;
            lock (gate)
            {
                if (settledMoves.ContainsKey(moveId))
                    return;
                settledMoves[moveId] = end;
                settledOrder.Enqueue(moveId);
                while (settledOrder.Count > 256)
                    settledMoves.Remove(settledOrder.Dequeue());
                if (moveWaiters.TryGetValue(moveId, out waiter))
                    moveWaiters.Remove(moveId);
            }
            var who = new List<LiveCharacter>(members);
            Emit(() =>
            {
                try
                {
                    Invoke(ValueMoveSettled, moveId, end, "ValueMoveSettled");
                    if (waiter != null)
                        waiter(end);
                }
                finally
                {
                    // the caller has acted on the outcome (released or reverted): captures may be written again
                    foreach (LiveCharacter m in who)
                    {
                        Interlocked.CompareExchange(ref m.EscrowMoveId, null, moveId);
                        m.AnswerOpen = false;
                    }
                }
            });
        }
    }
}
