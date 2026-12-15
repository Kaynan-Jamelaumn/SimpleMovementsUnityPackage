using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    // EFFECT-AFTER-ACK for the world -> record direction (DESIGN2 3.5): a pickup. The safe order is
    //   reserve the world item (nobody else can take those units) -> add to the inventory (memory) -> commit the record -> destroy the world item on ack,
    //   un-reserve (and revert the inventory) when the commit certainly did not happen, keep the reservation while the outcome is unknown.
    // The same bookkeeping serves a vendor's shared stock line. This class is PURE bookkeeping (no Unity): the Unity glue keeps the world's quantity, this class decides who may take how much of it.

    /// <summary>How a reservation ended.</summary>
    public enum ReservationEnd
    {
        /// <summary>The record that received the units is stored: the units leave the world for good.</summary>
        Stored,
        /// <summary>The commit certainly is not stored: the units stay in the world, nothing was taken.</summary>
        NotStored,
        /// <summary>It can never be known (the character was taken and written since): the units leave the world (a loss, never a duplicate).</summary>
        Unknowable,
    }

    public enum ReservationState { Held, Stored, Cancelled, Consumed }

    /// <summary>One reservation: <see cref="Amount"/> units of the world item <see cref="Item"/> held for <see cref="Owner"/> until the commit that adds them to the owner's record is decided.</summary>
    public sealed class PickupTicket
    {
        public long Id { get; internal set; }
        public string Item { get; internal set; }
        public long Owner { get; internal set; }
        public int Amount { get; internal set; }
        /// <summary>Monotonic milliseconds when it was taken (for <see cref="PickupReservations.Expired"/>).</summary>
        public long At { get; internal set; }
        /// <summary>The ticket holds every unit that is on the ground: when it ends in a take, the world item itself goes away.</summary>
        public bool Whole { get; internal set; }
        public ReservationState State { get; internal set; }

        public bool IsHeld => State == ReservationState.Held;
    }

    /// <summary>What <see cref="PickupReservations.Resolve"/> tells the caller to do to the world.</summary>
    public readonly struct PickupResolution
    {
        /// <summary>False: the ticket was decided already (a second answer is ignored, whatever it says).</summary>
        public readonly bool Applied;
        /// <summary>Units to take out of the world now (Stored or Unknowable); when <see cref="DestroyWorldItem"/> the item itself goes.</summary>
        public readonly int RemoveFromWorld;
        public readonly bool DestroyWorldItem;
        /// <summary>Units given back to the world (NotStored): the item is takeable again.</summary>
        public readonly int Released;

        public PickupResolution(bool applied, int remove, bool destroy, int released)
        {
            Applied = applied;
            RemoveFromWorld = remove;
            DestroyWorldItem = destroy;
            Released = released;
        }

        public static readonly PickupResolution None = new PickupResolution(false, 0, false, 0);
    }

    /// <summary>
    /// Who holds which units of a shared world item (or a vendor's stock line) while a pickup's commit is pending. Rules:
    /// two reservations of the same units are impossible (reserved + wanted never exceeds what is on the ground), one owner holds at most one ticket per item (a double click is refused),
    /// a ticket is decided exactly once (the first answer counts), and a ticket that nobody decides is handed back to the caller as <see cref="Expired"/> to be consumed (never released: the
    /// units may be stored already).
    /// </summary>
    public sealed class PickupReservations
    {
        /// <summary>The most tickets held at once (a hostile client cannot grow the table: each owner needs a ticket per item and the guard limits their rate).</summary>
        public const int MaxTickets = 8192;

        /// <summary>Faults injected by mutation tests (never set in the game).</summary>
        [Flags]
        public enum Mutations
        {
            None = 0,
            /// <summary>Ignore what other tickets hold: two owners can reserve the same units.</summary>
            IgnoreReserved = 1,
            /// <summary>An answer that arrives a second time is applied again.</summary>
            ResolveTwice = 2,
            /// <summary>An unknown outcome is treated as NotStored by <see cref="Expired"/> callers (not applied here: the test harness reads it).</summary>
            ExpiryReleases = 4,
            /// <summary>One owner may hold several tickets of one item (no double-click protection).</summary>
            AllowSecondTicket = 8,
        }

        public Mutations Mutation;

        private readonly Dictionary<long, PickupTicket> byId = new Dictionary<long, PickupTicket>();
        private readonly Dictionary<string, int> reservedOf = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<(string item, long owner), long> holder = new Dictionary<(string, long), long>();
        private long nextId = 1;

        public int Count => byId.Count;

        /// <summary>Units of <paramref name="item"/> that are reserved right now.</summary>
        public int Reserved(string item) => item != null && reservedOf.TryGetValue(item, out int n) ? n : 0;

        public bool IsReserved(string item) => Reserved(item) > 0;

        /// <summary>The units of <paramref name="item"/> a new owner could still reserve when <paramref name="worldQuantity"/> are on the ground.</summary>
        public int Free(string item, int worldQuantity) => Math.Max(0, worldQuantity - ((Mutation & Mutations.IgnoreReserved) != 0 ? 0 : Reserved(item)));

        /// <summary>
        /// Reserves up to <paramref name="wanted"/> units of <paramref name="item"/> for <paramref name="owner"/>. <paramref name="worldQuantity"/> is what lies on the ground NOW (reserved units included: they leave the
        /// ground only when a ticket ends in a take). Null = nothing could be reserved (nothing free, owner already holds a ticket on it, a bad argument, the table is full).
        /// </summary>
        public PickupTicket TryReserve(string item, int worldQuantity, long owner, int wanted, long nowMs)
        {
            if (string.IsNullOrEmpty(item) || worldQuantity <= 0 || wanted <= 0)
                return null;
            if (byId.Count >= MaxTickets)
                return null;
            if ((Mutation & Mutations.AllowSecondTicket) == 0 && holder.ContainsKey((item, owner)))
                return null;
            int free = Free(item, worldQuantity);
            if (free <= 0)
                return null;
            int granted = Math.Min(wanted, free);
            bool whole = granted == worldQuantity && Reserved(item) == 0;
            var t = new PickupTicket { Id = nextId++, Item = item, Owner = owner, Amount = granted, At = nowMs, Whole = whole, State = ReservationState.Held };
            byId[t.Id] = t;
            reservedOf[item] = Reserved(item) + granted;
            holder[(item, owner)] = t.Id;
            return t;
        }

        /// <summary>
        /// The inventory took fewer units than were reserved (it was nearly full): the ticket shrinks to <paramref name="actual"/> and the difference is free again. False when the ticket is not held or
        /// <paramref name="actual"/> is not in 1..Amount (a ticket for nothing is cancelled with <see cref="Resolve"/> instead).
        /// </summary>
        public bool Shrink(PickupTicket t, int actual)
        {
            if (t == null || !t.IsHeld || actual < 1 || actual > t.Amount)
                return false;
            int diff = t.Amount - actual;
            if (diff > 0)
            {
                Subtract(t.Item, diff);
                t.Amount = actual;
                t.Whole = false; // part of the ground item stays: the item itself does not go away
            }
            return true;
        }

        /// <summary>Decides a ticket. Exactly the first answer counts; the caller applies the returned change to the world and then releases or reverts its inventory side.</summary>
        public PickupResolution Resolve(PickupTicket t, ReservationEnd end) => Resolve(t, end, -1);

        /// <summary>
        /// <see cref="Resolve(PickupTicket, ReservationEnd)"/> for a caller that knows how many of the ticket's units are still in the owner's bag when a NotStored answer arrives (<paramref name="unitsStillHeld"/>, -1 = all of
        /// them / not known). Units that were USED meanwhile (drunk, crafted with) cannot come back from the bag, so they must not come back to the world either: the returned change takes them out of the world
        /// (<see cref="PickupResolution.RemoveFromWorld"/>), the rest is released. Without this the used units exist twice (the effect was gained and the item lies on the ground again).
        /// </summary>
        public PickupResolution Resolve(PickupTicket t, ReservationEnd end, int unitsStillHeld)
        {
            if (t == null)
                return PickupResolution.None;
            if (!t.IsHeld && (Mutation & Mutations.ResolveTwice) == 0)
                return PickupResolution.None;
            bool again = !t.IsHeld;
            int amount = t.Amount;
            bool whole = t.Whole;
            if (!again)
            {
                Subtract(t.Item, amount);
                byId.Remove(t.Id);
                if (holder.TryGetValue((t.Item, t.Owner), out long id) && id == t.Id)
                    holder.Remove((t.Item, t.Owner));
            }
            switch (end)
            {
                case ReservationEnd.Stored:
                    t.State = ReservationState.Stored;
                    return new PickupResolution(true, amount, whole, 0);
                case ReservationEnd.Unknowable:
                    t.State = ReservationState.Consumed;
                    return new PickupResolution(true, amount, whole, 0);
                default:
                {
                    t.State = ReservationState.Cancelled;
                    int held = unitsStillHeld < 0 || unitsStillHeld > amount ? amount : unitsStillHeld;
                    int used = amount - held;
                    return new PickupResolution(true, used, whole && held == 0, held);
                }
            }
        }

        /// <summary>
        /// The tickets older than <paramref name="maxAgeMs"/>: their outcome never arrived. The caller resolves each as <see cref="ReservationEnd.Unknowable"/> (consume: the units may be stored already, so
        /// giving them back to the ground could duplicate them).
        /// </summary>
        public List<PickupTicket> Expired(long nowMs, long maxAgeMs)
        {
            var list = new List<PickupTicket>();
            foreach (PickupTicket t in byId.Values)
                if (nowMs - t.At >= maxAgeMs)
                    list.Add(t);
            return list;
        }

        private void Subtract(string item, int n)
        {
            int left = Reserved(item) - n;
            if (left > 0)
                reservedOf[item] = left;
            else
                reservedOf.Remove(item);
        }
    }
}
