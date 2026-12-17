using System;
using System.Collections.Generic;
using GameNet.Persistence;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The one small door the gameplay call sites use for EFFECT-AFTER-ACK (DESIGN2 3.5): a drop, a pickup, a sale, a deposit. It adds three things to <see cref="PersistenceHooks"/> and nothing else:
    /// the picture the move is undone to, the suppression of the same move while it is pending (a double click), the per-character budget of moves (<see cref="ValueMoveBudget"/>) and the table of pickup reservations.
    /// Every decision is made by the pure classes (<see cref="PendingMoves"/>, <see cref="PickupReservations"/>); this file only passes things between them and Unity. When persistence is not running (<see cref="Active"/>
    /// is false), or the character is not played from the database, <see cref="Begin"/> returns null and <see cref="Commit"/> releases the effect AT ONCE: the game behaves exactly as it did before accounts.
    /// <code>
    /// ValueMoves.Move mv = ValueMoves.Begin(player, "drop:Bag:3", false, out string why);   // null + why = refused ("Saving...", too fast, cannot be saved); null + no why = not a database character
    /// if (why != null) { tell(why); return; }
    /// ... change the character in memory (the value is now in escrow) ...
    /// ValueMoves.Commit(mv, amount, release: () => spawn(), revert: () => mv.Restore() /* or put it back */);
    /// </code>
    /// Server side only, on the Unity main thread (the commit waits at most the value-move deadline, 1.5 s; the persistence continuations are raised from the session layer's Pump on the main thread).
    /// </summary>
    public static class ValueMoves
    {
        /// <summary>A pending move or a reservation whose outcome never arrived is forgotten after this long (consumed, never released: see <see cref="PickupReservations.Expired"/>).</summary>
        public const long StuckAfterMs = 10 * 60 * 1000;

        private static PendingMoves pending = new PendingMoves();
        private static PickupReservations reservations = new PickupReservations();
        private static readonly Dictionary<long, Action<int>> consumeOnExpiry = new Dictionary<long, Action<int>>();
        private static ValueMoveBudget budget;
        private static ValueMoveBudget writeBudget;
        private static Picture currentPicture;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            pending = new PendingMoves();
            reservations = new PickupReservations();
            consumeOnExpiry.Clear();
            budget = null;
            writeBudget = null;
            currentPicture = null;
        }

        /// <summary>
        /// A database is configured for this server: value moves are committed before their effect is released. Deliberately NOT "the hooks are set": a server whose database is configured but whose hooks are missing
        /// (the login relay was unhooked while players are still online) must not silently go back to the unguarded path, so <see cref="Begin"/> refuses there.
        /// </summary>
        public static bool Active => PersistenceHooks.ServerManaged;

        /// <summary>A picture of the inventory taken BEFORE a drag began (see <see cref="TakePicture"/>); a move that begins while it is current uses it.</summary>
        public sealed class Picture : IDisposable
        {
            internal CombatEntity Who;
            internal object Snapshot;

            public void Dispose()
            {
                if (ReferenceEquals(currentPicture, this))
                    currentPicture = null;
            }
        }

        /// <summary>
        /// The server drags an item out of its slot (the slot is empty from then on) BEFORE it drops it: a picture taken after that would not hold the item. Call this before the drag starts and dispose it after the drop:
        /// <see cref="Begin"/> then undoes to this picture. Null (nothing to do) when persistence is off or the character is not played from the database.
        /// </summary>
        public static Picture TakePicture(GameObject player)
        {
            if (!Active || player == null)
                return null;
            CombatEntity who = CombatEntity.Resolve(player);
            if (who == null)
                return null;
            object snapshot = PersistenceHooks.TakeValueMoveSnapshot(who, false);
            if (snapshot == null || ReferenceEquals(snapshot, PersistenceHooks.SnapshotRefused))
                return null; // not a database character, or one that Begin will refuse by itself
            currentPicture = new Picture { Who = who, Snapshot = snapshot };
            return currentPicture;
        }

        /// <summary>One value move that has begun (see <see cref="Begin"/>).</summary>
        public sealed class Move
        {
            internal CombatEntity Who;
            internal object Snapshot;
            internal long Owner;
            internal string Key;
            internal int Ended;

            /// <summary>
            /// Puts the inventory (and the money when the move asked for it) back to what it was BEFORE the move, and marks it unsaved. FALSE when it did not: the inventory or the money changed since the move was committed, and
            /// an older picture would resurrect units that already left (a duplicate). The caller then undoes only its own units, or accepts the loss.
            /// </summary>
            public bool Restore() => PersistenceHooks.TryRestoreValueMoveSnapshot(Who, Snapshot);

            /// <summary>The character of this move (for a message to the player).</summary>
            public CombatEntity Character => Who;

            internal bool End()
            {
                if (System.Threading.Interlocked.Exchange(ref Ended, 1) != 0)
                    return false;
                pending.End(Owner, Key);
                return true;
            }
        }

        private static long OwnerOf(CombatEntity who) => who != null ? UnityVersionCompat.IdNumber(who) : 0;

        /// <summary>
        /// A character may cause only a few DURABLE WORLD WRITES a second (a chest window that changed something closes with up to two whole-world writes, an animal collection writes the animals' book): these write
        /// a whole file on the main thread, so one hostile client cycling open, take, close would otherwise force many a second. Null = go ahead (also without persistence); else the short text to show. Charged
        /// once per call; separate from the budget of the value moves themselves.
        /// </summary>
        public static string DurableWriteBudget(GameObject player)
        {
            if (!Active || player == null)
                return null;
            CombatEntity who = CombatEntity.Resolve(player);
            if (who == null)
                return null;
            if (writeBudget == null)
                writeBudget = new ValueMoveBudget(MonotonicClock.NowMs, ValueMoveBudget.WriteBurst, ValueMoveBudget.WritePerSecond);
            return writeBudget.TryStart(OwnerOf(who)) ? null : ValueMoveBudget.Refusal;
        }

        /// <summary>
        /// May <paramref name="player"/> start the value move named <paramref name="key"/> now? Null result with <paramref name="refusal"/> null: yes, but there is nothing to commit (persistence is off or the character is
        /// not played from the database): go on as before. Null result with a <paramref name="refusal"/>: no, tell the player that short fixed text. A <see cref="Move"/>: yes; the character's inventory (and money) was
        /// photographed for the revert and the move is pending until <see cref="Commit"/> decides it.
        /// </summary>
        public static Move Begin(GameObject player, string key, bool includeMoney, out string refusal, bool budgeted = true) => BeginCore(player, key, includeMoney, null, budgeted, out refusal);

        /// <summary>
        /// <see cref="Begin"/> for a move that began EARLIER than its commit (a chest window: the deposits and withdrawals happened over a whole window): <paramref name="snapshot"/> is the picture taken when it
        /// began (see <see cref="PersistenceHooks.TakeValueMoveSnapshot"/>), the revert goes back to it.
        /// </summary>
        public static Move BeginWithSnapshot(GameObject player, string key, object snapshot, out string refusal) => BeginCore(player, key, false, snapshot, true, out refusal);

        private static Move BeginCore(GameObject player, string key, bool includeMoney, object given, bool budgeted, out string refusal)
        {
            refusal = null;
            if (!Active || player == null)
                return null;
            CombatEntity who = CombatEntity.Resolve(player);
            if (who == null)
                return null;
            try
            {
                if (PersistenceHooks.ValueMoveCommit == null || PersistenceHooks.ValueMoveSnapshot == null)
                {
                    // a database is configured (Active) but the hooks are not there (the login relay was unhooked while players are still online): never fall back to the unguarded path. With accounts required every
                    // player is a database character (ServerManaged), so there is nobody this could wrongly refuse.
                    refusal = "The character database is not available.";
                    return null;
                }
                long now = MonotonicClock.NowMs();
                pending.Expire(now, StuckAfterMs);
                SweepReservations(now);
                string why = PersistenceHooks.CheckValueMove(who);
                if (why != null)
                {
                    refusal = why;
                    return null;
                }
                object snapshot = given;
                if (snapshot == null && !includeMoney && currentPicture != null && currentPicture.Who == who)
                    snapshot = currentPicture.Snapshot;
                if (snapshot == null)
                {
                    // the picture is taken first and the budget second: a character that is not played from the database costs nothing
                    snapshot = PersistenceHooks.TakeValueMoveSnapshot(who, includeMoney);
                    if (snapshot == null)
                        return null; // not a database character
                }
                if (ReferenceEquals(snapshot, PersistenceHooks.SnapshotRefused))
                {
                    refusal = PersistenceHooks.CannotBeSaved; // a character of the database whose inventory cannot be captured: refused, never let through unguarded
                    return null;
                }
                if (budgeted)
                {
                    if (budget == null)
                        budget = new ValueMoveBudget(MonotonicClock.NowMs);
                    if (!budget.TryStart(OwnerOf(who)))
                    {
                        refusal = ValueMoveBudget.Refusal;
                        return null;
                    }
                }
                long owner = OwnerOf(who);
                if (!pending.TryBegin(owner, key ?? "", now))
                {
                    refusal = "One moment: that is still being saved.";
                    return null;
                }
                return new Move { Who = who, Snapshot = snapshot, Owner = owner, Key = key ?? "" };
            }
            catch (Exception e)
            {
                // no exception may escape into a request: the move is refused, nothing changed yet
                Debug.LogException(e);
                refusal = "Not now.";
                return null;
            }
        }

        /// <summary>
        /// The character changed in memory: store it and run <paramref name="release"/> (the effect outside the record: spawn the item, stock the vendor, fill the chest) only after the commit is acknowledged,
        /// <paramref name="revert"/> when it certainly is not stored, <paramref name="unknowable"/> (may be null) when the outcome can never be known, and none of them YET when it is unknown (the session layer decides it
        /// later, exactly once). <paramref name="move"/> null: no database character, <paramref name="release"/> runs at once. No exception leaves this method or a continuation.
        /// </summary>
        public static ValueMoveStatus Commit(Move move, long escrowed, Action release, Action revert, Action unknowable = null)
        {
            if (move == null)
            {
                Run(release, "release");
                return ValueMoveStatus.Committed;
            }
            ValueMoveStatus status;
            try
            {
                status = PersistenceHooks.CommitValueMove(move.Who, escrowed,
                    () => { move.End(); Run(release, "release"); },
                    () => { move.End(); Run(revert, "revert"); },
                    () => { move.End(); Run(unknowable, "unknowable"); });
            }
            catch (Exception e)
            {
                // An exception out of the database phase: nothing was registered that could ever decide this move, and whether it was stored is not known. The only safe direction is the one that never duplicates: the
                // unknowable action (a drop is not spawned, a pickup consumes the reserved world item). Logged as an error: the item may need compensation.
                Debug.LogError($"[ValueMoves] a value move threw while it was being stored; its outcome is unknown and it is treated as unknowable (nothing is duplicated): {e.Message}");
                Debug.LogException(e);
                move.End();
                Run(unknowable, "unknowable");
                return ValueMoveStatus.Unknown;
            }
            if (status != ValueMoveStatus.Unknown)
                move.End(); // decided: the same move may begin again
            return status;
        }

        private static void Run(Action action, string what)
        {
            if (action == null)
                return;
            try
            {
                action();
            }
            catch (Exception e)
            {
                Debug.LogError($"[ValueMoves] the {what} action of a value move threw: {e.Message}");
                Debug.LogException(e);
            }
        }

        // ------------------------------------------------------------------ pickups
        /// <summary>A reservation of units of a world item (see <see cref="PickupReservations"/>): the glue holds the world's quantity. <paramref name="consumeIfNeverDecided"/> is given the units of the TICKET (never the whole world stack) when nobody decided it for ten minutes.</summary>
        public static PickupTicket Reserve(string worldItemKey, int worldQuantity, GameObject owner, int wanted, Action<int> consumeIfNeverDecided)
        {
            long now = MonotonicClock.NowMs();
            SweepReservations(now);
            CombatEntity who = owner != null ? CombatEntity.Resolve(owner) : null;
            PickupTicket t = reservations.TryReserve(worldItemKey, worldQuantity, OwnerOf(who), wanted, now);
            if (t != null && consumeIfNeverDecided != null)
                consumeOnExpiry[t.Id] = consumeIfNeverDecided;
            return t;
        }

        /// <summary>The inventory took fewer units than reserved.</summary>
        public static bool Shrink(PickupTicket ticket, int actual) => reservations.Shrink(ticket, actual);

        /// <summary>Decides a ticket (exactly once). The returned change is what the caller applies to the world.</summary>
        public static PickupResolution Resolve(PickupTicket ticket, ReservationEnd end) => Resolve(ticket, end, -1);

        /// <summary>
        /// <see cref="Resolve(PickupTicket, ReservationEnd)"/> for a NotStored answer when the caller knows how many of the ticket's units are still in the bag (<paramref name="unitsStillHeld"/>, -1 = all): units used meanwhile
        /// leave the world as well (see <see cref="PickupReservations.Resolve(PickupTicket, ReservationEnd, int)"/>).
        /// </summary>
        public static PickupResolution Resolve(PickupTicket ticket, ReservationEnd end, int unitsStillHeld)
        {
            if (ticket != null)
                consumeOnExpiry.Remove(ticket.Id);
            return reservations.Resolve(ticket, end, unitsStillHeld);
        }

        private static void SweepReservations(long now)
        {
            if (reservations.Count == 0)
                return;
            foreach (PickupTicket t in reservations.Expired(now, StuckAfterMs))
            {
                Debug.LogWarning($"[ValueMoves] a pickup of '{t.Item}' ({t.Amount}) was never decided: the world item is consumed (never released: it may be stored).");
                PickupResolution r = reservations.Resolve(t, ReservationEnd.Unknowable);
                if (consumeOnExpiry.TryGetValue(t.Id, out Action<int> consume))
                {
                    consumeOnExpiry.Remove(t.Id);
                    int units = r.RemoveFromWorld; // only the units of the ticket: never the units that were never part of the move
                    Run(() => consume(units), "expiry");
                }
            }
        }
    }
}
