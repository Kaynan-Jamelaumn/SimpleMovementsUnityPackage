using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    // EFFECT-AFTER-ACK (DESIGN2 3.5). No consequence outside the character record (another record, a ground item, vendor stock, a chest, a corpse, mail) may be released before the commit
    // that removed the value from its source record has been ACKNOWLEDGED by the database. The pure pieces of that rule live here; the Unity glue (NetTrading, drops, deposits, sales) uses them
    // through PersistenceHooks.

    /// <summary>How a value-moving commit ended.</summary>
    public enum ValueMoveStatus
    {
        /// <summary>The database acknowledged the commit: the effect may be released (the item may be spawned, the partner told).</summary>
        Committed,
        /// <summary>Nothing was stored and nothing will be: the caller reverts what it did in memory and announces nothing.</summary>
        NotCommitted,
        /// <summary>The commit may or may not be stored (the answer is missing). The value stays in ESCROW: nothing is released, nothing is reverted, no further value move of these characters is allowed,
        /// and the session layer settles it later (<see cref="SessionManager.Pump"/>): <see cref="CommitBarrier"/> then releases or reverts exactly once.</summary>
        Unknown,
    }

    /// <summary>How an unknown value move ended, once the session layer found out.</summary>
    public enum ValueMoveEnd
    {
        /// <summary>It is stored: release the effect.</summary>
        Stored,
        /// <summary>It is certainly not stored: revert.</summary>
        NotStored,
        /// <summary>
        /// It cannot be known (the character was taken by another server after the commit was sent, and something else wrote it since): the characters are lost to this server. The caller must take the SAFE direction for its
        /// kind of move: a drop does not spawn the item (it may be lost, never duplicated); a pickup consumes the reserved world item (it may be lost, never duplicated).
        /// </summary>
        Unknowable,
    }

    /// <summary>The outcome of <see cref="SessionManager.CommitValueMove"/>.</summary>
    public sealed class ValueMoveOutcome
    {
        public ValueMoveStatus Status;
        /// <summary>What the database (or the session layer) said, when it said anything.</summary>
        public DbStatus Db;
        public string Message = "";
        /// <summary>Names the commit; <see cref="SessionManager.ValueMoveSettled"/> and <see cref="SessionManager.WhenSettled"/> use it for an <see cref="ValueMoveStatus.Unknown"/> outcome.</summary>
        public string MoveId = "";

        public bool IsCommitted => Status == ValueMoveStatus.Committed;

        public static ValueMoveOutcome Of(ValueMoveStatus status, DbStatus db, string message, string moveId) =>
            new ValueMoveOutcome { Status = status, Db = db, Message = message ?? "", MoveId = moveId ?? "" };

        public override string ToString() => Status + (Db != DbStatus.Ok ? " (" + Db + ")" : "") + (string.IsNullOrEmpty(Message) ? "" : ": " + Message);
    }

    /// <summary>
    /// One value move that has left its source record in memory (the value is in ESCROW: not in any record, not yet anywhere else) and waits for the database. Exactly ONE of the two actions
    /// runs, exactly once, whatever the order or the number of calls: <paramref name="release"/> when the commit is acknowledged, <paramref name="revert"/> when it is known not to be stored.
    /// </summary>
    public sealed class CommitBarrier
    {
        private readonly Action release;
        private readonly Action revert;
        private readonly Action unknowable;
        private int state; // 0 = waiting, 1 = released, 2 = reverted, 3 = unknowable

        /// <summary>How many times a second, contradicting answer arrived after the barrier was decided (a bug somewhere; never acted on).</summary>
        public int Contradictions { get; private set; }

        public string Id { get; }
        /// <summary>The quantity in escrow, in whatever unit the caller counts (items, coins): lets a conservation check add up what is in flight.</summary>
        public long Escrowed { get; }

        /// <param name="unknowable">What to do when the outcome can never be known (see <see cref="ValueMoveEnd.Unknowable"/>); null = nothing.</param>
        public CommitBarrier(string id, long escrowed, Action release, Action revert, Action unknowable = null)
        {
            Id = id ?? "";
            Escrowed = escrowed;
            this.release = release ?? throw new ArgumentNullException(nameof(release));
            this.revert = revert ?? throw new ArgumentNullException(nameof(revert));
            this.unknowable = unknowable;
        }

        public bool IsWaiting => state == 0;
        public bool WasReleased => state == 1;
        public bool WasReverted => state == 2;
        public bool WasUnknowable => state == 3;

        /// <summary>The database's answer: <see cref="ValueMoveEnd.Stored"/> releases the effect, <see cref="ValueMoveEnd.NotStored"/> reverts the move, <see cref="ValueMoveEnd.Unknowable"/> takes the safe direction. Only the first answer counts.</summary>
        public bool Decide(ValueMoveEnd end)
        {
            int want = end == ValueMoveEnd.Stored ? 1 : end == ValueMoveEnd.NotStored ? 2 : 3;
            int before = System.Threading.Interlocked.CompareExchange(ref state, want, 0);
            if (before != 0)
            {
                if (before != want)
                    Contradictions++;
                return false;
            }
            if (want == 1)
                release();
            else if (want == 2)
                revert();
            else if (unknowable != null)
                unknowable();
            return true;
        }

        /// <summary>The same for a caller that only knows stored / not stored.</summary>
        public bool Decide(bool stored) => Decide(stored ? ValueMoveEnd.Stored : ValueMoveEnd.NotStored);
    }

    /// <summary>The result of <see cref="ValueMove.Run"/>.</summary>
    public sealed class ValueMoveResult
    {
        public ValueMoveStatus Status;
        public ValueMoveOutcome Commit;
        /// <summary>Set for <see cref="ValueMoveStatus.Unknown"/>: the move is in escrow and this barrier decides it later.</summary>
        public CommitBarrier Barrier;

        public bool IsCommitted => Status == ValueMoveStatus.Committed;
        public bool Failed => Status == ValueMoveStatus.NotCommitted;
        public bool IsPending => Status == ValueMoveStatus.Unknown;
    }

    /// <summary>
    /// The rule and the helper the Unity glue uses for every action that moves value out of a character record (a trade, a drop, a deposit, a sale, a consuming craft):
    /// <code>
    /// string why = ValueMoveGuard.Check(sessions, session);                 // before: refuse while the character is not settled ("Saving...")
    /// ... change the character in memory (the value is now in escrow) ...
    /// ValueMoveResult r = ValueMove.Run(sessions, parts, escrowed, release: () => SpawnTheItem(), revert: () => PutItBack());
    /// </code>
    /// Nothing is released before the commit is acknowledged; a failed commit reverts and announces nothing; an unknown one waits in escrow.
    /// </summary>
    public static class ValueMove
    {
        /// <summary>The deadline a value-moving commit gets (the database's own timeout is longer): 1.5 s.</summary>
        public const long DefaultDeadlineMs = 1_500;

        /// <summary>
        /// Commits <paramref name="parts"/> (the characters' states AFTER the move) in one transaction and acts on the outcome: <paramref name="release"/> after an acknowledgement, <paramref name="revert"/>
        /// after a refusal, neither (yet) when the outcome is unknown - the returned barrier decides it when the session layer has found out (call <see cref="SessionManager.Pump"/>).
        /// </summary>
        public static ValueMoveResult Run(SessionManager sessions, IList<SessionManager.Part> parts, long escrowed, Action release, Action revert, long deadlineMs = 0, Action unknowable = null)
        {
            if (sessions == null) throw new ArgumentNullException(nameof(sessions));
            if (release == null) throw new ArgumentNullException(nameof(release));
            if (revert == null) throw new ArgumentNullException(nameof(revert));
            ValueMoveOutcome o = sessions.CommitValueMove(parts, deadlineMs);
            var result = new ValueMoveResult { Status = o.Status, Commit = o };
            switch (o.Status)
            {
                case ValueMoveStatus.Committed:
                    release();
                    break;
                case ValueMoveStatus.NotCommitted:
                    revert();
                    break;
                default:
                    var barrier = new CommitBarrier(o.MoveId, escrowed, release, revert, unknowable);
                    result.Barrier = barrier;
                    sessions.WhenSettled(o.MoveId, end => barrier.Decide(end));
                    break;
            }
            return result;
        }

        /// <summary>
        /// A value move between characters (a trade, a theft: both records change, nothing leaves for the world) with an EXACT undo. <paramref name="parts"/> are stored in ONE transaction. Committed: <see cref="ExchangeFlow.Done"/>.
        /// Not committed: <paramref name="undo"/> runs (it must undo exactly this exchange, the units that moved, never "put the record back to what is stored": other flows may have changed the characters since the
        /// last save) and the result is <see cref="ExchangeFlow.Undone"/>. Unknown (the answer was lost: the database may hold the new state): memory is not touched, <see cref="ExchangeFlow.Pending"/> is returned and
        /// <paramref name="late"/> is called from <see cref="SessionManager.Pump"/> once the session layer decided: <see cref="ValueMoveEnd.Stored"/> (keep), <see cref="ValueMoveEnd.NotStored"/> (<paramref name="undo"/> has run
        /// already) or <see cref="ValueMoveEnd.Unknowable"/> (the characters are lost to this server; keep memory). A move that was decided before this method returns is reported by its return value and never by <paramref name="late"/>.
        /// </summary>
        public static ExchangeFlow RunExchange(SessionManager sessions, IList<SessionManager.Part> parts, Action undo, Action<ValueMoveEnd> late, long deadlineMs = 0)
        {
            if (sessions == null) throw new ArgumentNullException(nameof(sessions));
            if (undo == null) throw new ArgumentNullException(nameof(undo));
            ValueMoveOutcome o = sessions.CommitValueMove(parts, deadlineMs);
            switch (o.Status)
            {
                case ValueMoveStatus.Committed:
                    return ExchangeFlow.Done;
                case ValueMoveStatus.NotCommitted:
                    undo();
                    return ExchangeFlow.Undone;
            }
            bool registered = false;
            ExchangeFlow immediate = ExchangeFlow.Pending;
            var barrier = new CommitBarrier(o.MoveId, 0,
                release: () => { if (registered) late?.Invoke(ValueMoveEnd.Stored); else immediate = ExchangeFlow.Done; },
                revert: () => { undo(); if (registered) late?.Invoke(ValueMoveEnd.NotStored); else immediate = ExchangeFlow.Undone; },
                unknowable: () => { if (registered) late?.Invoke(ValueMoveEnd.Unknowable); else immediate = ExchangeFlow.Done; });
            sessions.WhenSettled(o.MoveId, end => barrier.Decide(end));
            registered = true;
            return immediate;
        }
    }

    /// <summary>How <see cref="ValueMove.RunExchange"/> ended for the caller.</summary>
    public enum ExchangeFlow
    {
        /// <summary>Stored (acknowledged): keep the exchange, announce it.</summary>
        Done,
        /// <summary>Certainly not stored: the exchange was undone (exactly it, nothing else), announce nothing.</summary>
        Undone,
        /// <summary>The answer is missing: memory is LEFT as the exchange made it, nothing is announced yet, and the late callback decides (stored: keep; not stored: the exchange is undone, exactly it).</summary>
        Pending,
    }

    /// <summary>When a character may not start a value move: the rule of <see cref="ValueMove"/>.</summary>
    public static class ValueMoveGuard
    {
        /// <summary>The player-facing reason, never null from a refusal.</summary>
        public const string Saving = "Saving... try again in a moment.";

        /// <summary>
        /// Null = <paramref name="s"/> may move value now. Else why not: its session is not active, a trade of it waits to be stored, an earlier write is unanswered, a value move of it is in escrow, or its
        /// authority is doubtful (the database has not confirmed the lease for most of its life: another server may already hold the character).
        /// </summary>
        public static string Check(SessionManager sessions, LiveCharacter s)
        {
            if (sessions == null || s == null)
                return "The character database is not available.";
            return sessions.ValueMoveBlock(s);
        }

        /// <summary>The first refusal among several characters (null = all may).</summary>
        public static string Check(SessionManager sessions, params LiveCharacter[] characters)
        {
            foreach (LiveCharacter c in characters)
            {
                string why = Check(sessions, c);
                if (why != null)
                    return why;
            }
            return null;
        }
    }

    /// <summary>
    /// The conservation books of a simulation or a test: what is in the records, in the world's sinks (ground, vendor stock, chests) and in escrow must always add up. Pure bookkeeping, so
    /// the chaos simulation and the glue's own checks can share it.
    /// </summary>
    public sealed class ConservationLedger
    {
        private readonly Dictionary<string, long> sinks = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> escrow = new Dictionary<string, long>(StringComparer.Ordinal);

        public long Sink(string name) => sinks.TryGetValue(name, out long v) ? v : 0;

        public void AddToSink(string name, long amount)
        {
            long after = Sink(name) + amount;
            if (after < 0)
                throw new InvalidOperationException("sink '" + name + "' would go negative");
            sinks[name] = after;
        }

        public long TotalInSinks
        {
            get
            {
                long t = 0;
                foreach (long v in sinks.Values)
                    t += v;
                return t;
            }
        }

        public void HoldInEscrow(string moveId, long amount) => escrow[moveId] = (escrow.TryGetValue(moveId, out long v) ? v : 0) + amount;

        public long TakeFromEscrow(string moveId)
        {
            if (!escrow.TryGetValue(moveId, out long v))
                return 0;
            escrow.Remove(moveId);
            return v;
        }

        public long TotalInEscrow
        {
            get
            {
                long t = 0;
                foreach (long v in escrow.Values)
                    t += v;
                return t;
            }
        }

        public int EscrowCount => escrow.Count;
    }
}
