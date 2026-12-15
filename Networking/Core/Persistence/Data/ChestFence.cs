using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    // CHESTS, DEPOSITS AND WITHDRAWALS (DESIGN2 3.5; R3_UNITY_PLAN section 6). A chest's contents are durable in ANOTHER store than the character (the world's file), and a chest window moves stacks between the two while it is
    // open. Two durable writes with no transaction between them can be ordered, nothing more, so the order is chosen so that a crash between them can only LOSE a stack (it is then in neither store, the audit row and
    // the log name it, and the player can be compensated), never DUPLICATE it:
    //
    //   WITHDRAWAL (chest -> character): the CHEST write first (the stack is gone from the chest durably), then the character. A crash between: the stack is in neither store.
    //   DEPOSIT (character -> chest): the CHARACTER commit first (the stack is gone from the character durably), then the chest. A crash between: the stack is in neither store.
    //
    // A window can do both (swap a stack, rearrange). The chest's durable image while a window is open is therefore the FENCED image (a stack stays in it only while the window still shows it unchanged in its slot:
    // a withdrawn stack is gone, a deposit is not there yet), and the window's close runs the three steps of <see cref="ChestSettlement"/>.

    /// <summary>The pure rules over a chest's slots, as opaque "slot keys" (null or "" = an empty slot; any other string names the stack in that slot: item, count and state).</summary>
    public static class ChestFence
    {
        /// <summary>Faults injected by mutation tests (never set in the game).</summary>
        [Flags]
        public enum Mutations
        {
            None = 0,
            /// <summary>The fenced image is the live window (a deposit becomes durable before the character is stored).</summary>
            FenceIsLive = 1,
            /// <summary>The fenced image is the opened image (a withdrawal is not durable before the character is stored).</summary>
            FenceIsOpened = 2,
        }

        public static Mutations Mutation;

        /// <summary>Is the slot empty?</summary>
        public static bool IsEmpty(string key) => string.IsNullOrEmpty(key);

        /// <summary>
        /// The chest's durable image while a window shows <paramref name="live"/> and the chest held <paramref name="opened"/> when it was opened: slot i keeps its opened stack only when the window still shows exactly
        /// that stack in slot i; everything else is empty (withdrawn, changed or moved stacks are in the window, deposits are not durable yet). Never contains a stack the window added.
        /// </summary>
        public static string[] Fenced(IReadOnlyList<string> opened, IReadOnlyList<string> live)
        {
            int n = Math.Max(opened != null ? opened.Count : 0, live != null ? live.Count : 0);
            var image = new string[n];
            for (int i = 0; i < n; i++)
            {
                string o = i < (opened?.Count ?? 0) ? opened[i] : null;
                string l = i < (live?.Count ?? 0) ? live[i] : null;
                if ((Mutation & Mutations.FenceIsLive) != 0)
                    image[i] = IsEmpty(l) ? "" : l;
                else if ((Mutation & Mutations.FenceIsOpened) != 0)
                    image[i] = IsEmpty(o) ? "" : o;
                else
                    image[i] = !IsEmpty(o) && string.Equals(o, l, StringComparison.Ordinal) ? o : "";
            }
            return image;
        }

        /// <summary>What a window changed: did a stack leave the chest, did one come in?</summary>
        public readonly struct Delta
        {
            public readonly bool Withdrawals;
            public readonly bool Deposits;

            public Delta(bool withdrawals, bool deposits)
            {
                Withdrawals = withdrawals;
                Deposits = deposits;
            }

            public bool None => !Withdrawals && !Deposits;
        }

        public static Delta Compare(IReadOnlyList<string> opened, IReadOnlyList<string> live)
        {
            int n = Math.Max(opened != null ? opened.Count : 0, live != null ? live.Count : 0);
            bool withdrawals = false, deposits = false;
            for (int i = 0; i < n; i++)
            {
                string o = i < (opened?.Count ?? 0) ? opened[i] : null;
                string l = i < (live?.Count ?? 0) ? live[i] : null;
                if (string.Equals(IsEmpty(o) ? "" : o, IsEmpty(l) ? "" : l, StringComparison.Ordinal))
                    continue;
                if (!IsEmpty(o))
                    withdrawals = true;
                if (!IsEmpty(l))
                    deposits = true;
            }
            return new Delta(withdrawals, deposits);
        }

        /// <summary>The two images are the same chest (slot by slot, empty = empty).</summary>
        public static bool Same(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            int n = Math.Max(a != null ? a.Count : 0, b != null ? b.Count : 0);
            for (int i = 0; i < n; i++)
            {
                string x = i < (a?.Count ?? 0) ? a[i] : null;
                string y = i < (b?.Count ?? 0) ? b[i] : null;
                if (!string.Equals(IsEmpty(x) ? "" : x, IsEmpty(y) ? "" : y, StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        /// <summary>A stable text for an image (used to know whether the durable image is already what it should be).</summary>
        public static string Signature(IReadOnlyList<string> image)
        {
            var sb = new System.Text.StringBuilder();
            if (image != null)
                for (int i = 0; i < image.Count; i++)
                    sb.Append(i).Append('=').Append(IsEmpty(image[i]) ? "" : image[i]).Append('\n');
            return sb.ToString();
        }
    }

    /// <summary>What the caller of a <see cref="ChestSettlement"/> does next.</summary>
    public enum ChestAction
    {
        /// <summary>Nothing to do (the window changed nothing).</summary>
        Nothing,
        /// <summary>Write the chest's FENCED image to the durable store NOW and report <see cref="ChestSettlement.WriteDone"/>. (Withdrawals leave the chest durably before the character is stored.)</summary>
        WriteFenced,
        /// <summary>Commit the character (the deposits have left its inventory, the withdrawals are in it) and report the status with <see cref="ChestSettlement.CommitDone"/>.</summary>
        CommitCharacter,
        /// <summary>The character's commit is acknowledged: write the chest's FINAL image (the deposits go in) and report <see cref="ChestSettlement.WriteDone"/>.</summary>
        WriteFinal,
        /// <summary>The character's commit is unknown: wait; report the end with <see cref="ChestSettlement.Settled"/> when the session layer has decided it.</summary>
        Wait,
        /// <summary>Undo the window in memory: the chest goes back to what it held when it was opened and the inventory to what it held then. Nothing durable changed that the revert cannot repair (see <see cref="ChestSettlement.DurableIsFenced"/>).</summary>
        RevertAll,
        /// <summary>Finished and the chest is settled.</summary>
        Done,
        /// <summary>Finished without writing the deposits (the character's state can never be known: the deposits are lost, never duplicated).</summary>
        DoneDepositsLost,
    }

    /// <summary>
    /// The steps that settle a closed chest window, as a pure state machine the Unity glue drives (it does the writes and the commit, this class says what comes next and what is allowed):
    /// <code>
    /// withdrawals only : WriteFenced(= the final image) -> Done                                      (the character is stored later by its own saves, which are fenced)
    /// deposits (+ withdrawals): [WriteFenced if withdrawals] -> CommitCharacter -> WriteFinal -> Done
    ///                           commit refused -> RevertAll;   commit unknown -> Wait -> Stored: WriteFinal | NotStored: RevertAll | Unknowable: DoneDepositsLost
    /// </code>
    /// Invariant (tested against every crash point): at every instant the durable chest and the durable character never both hold a stack that the window moved.
    /// </summary>
    public sealed class ChestSettlement
    {
        /// <summary>Faults injected by mutation tests (never set in the game).</summary>
        [Flags]
        public enum Mutations
        {
            None = 0,
            /// <summary>The chest's final image is written before the character is committed (deposit first).</summary>
            ChestBeforeCharacter = 1,
            /// <summary>The character is committed before the withdrawals leave the chest durably.</summary>
            CharacterBeforeFence = 2,
            /// <summary>An unknown commit is treated as stored (the deposits are written without knowing).</summary>
            UnknownIsStored = 4,
        }

        public Mutations Mutation;

        private enum Phase { New, Fencing, Committing, Waiting, Finalizing, Finished }

        private readonly ChestFence.Delta delta;
        private Phase phase = Phase.New;

        /// <summary>The fenced image was written durably (so a revert must write the opened image back).</summary>
        public bool DurableIsFenced { get; private set; }

        public ChestAction Current { get; private set; } = ChestAction.Nothing;

        public bool IsFinished => phase == Phase.Finished;

        /// <summary>The window put stacks into the chest (a character commit is part of the settlement).</summary>
        public bool HasDeposits => delta.Deposits;

        /// <summary>The window took stacks out of the chest.</summary>
        public bool HasWithdrawals => delta.Withdrawals;

        public ChestSettlement(IReadOnlyList<string> opened, IReadOnlyList<string> live) : this(ChestFence.Compare(opened, live)) { }

        public ChestSettlement(ChestFence.Delta delta)
        {
            this.delta = delta;
        }

        /// <summary>The first action.</summary>
        public ChestAction Begin()
        {
            if (phase != Phase.New)
                return Current;
            if (delta.None)
                return Finish(ChestAction.Nothing);
            if (!delta.Deposits)
            {
                // withdrawals only: the fenced image IS the final image
                phase = Phase.Fencing;
                return Current = ChestAction.WriteFenced;
            }
            if ((Mutation & Mutations.ChestBeforeCharacter) != 0)
            {
                phase = Phase.Finalizing;
                return Current = ChestAction.WriteFinal;
            }
            if (delta.Withdrawals && (Mutation & Mutations.CharacterBeforeFence) == 0)
            {
                phase = Phase.Fencing;
                return Current = ChestAction.WriteFenced;
            }
            phase = Phase.Committing;
            return Current = ChestAction.CommitCharacter;
        }

        /// <summary>The result of a write (<see cref="ChestAction.WriteFenced"/> or <see cref="ChestAction.WriteFinal"/>).</summary>
        public ChestAction WriteDone(bool ok)
        {
            switch (phase)
            {
                case Phase.Fencing:
                    if (!ok)
                    {
                        // nothing durable changed: undo the window in memory
                        phase = Phase.Finished;
                        return Current = ChestAction.RevertAll;
                    }
                    DurableIsFenced = true;
                    if (!delta.Deposits)
                        return Finish(ChestAction.Done);
                    phase = Phase.Committing;
                    return Current = ChestAction.CommitCharacter;
                case Phase.Finalizing:
                    // a write that failed leaves the durable chest at the fenced image (no deposits): the memory image is dirty and is written by the normal saves later. Never a duplicate.
                    return Finish(ChestAction.Done);
                default:
                    return Current;
            }
        }

        /// <summary>The character's commit answered (now, within the deadline).</summary>
        public ChestAction CommitDone(ValueMoveStatus status)
        {
            if (phase != Phase.Committing)
                return Current;
            switch (status)
            {
                case ValueMoveStatus.Committed:
                    phase = Phase.Finalizing;
                    return Current = ChestAction.WriteFinal;
                case ValueMoveStatus.NotCommitted:
                    phase = Phase.Finished;
                    return Current = ChestAction.RevertAll;
                default:
                    if ((Mutation & Mutations.UnknownIsStored) != 0)
                    {
                        phase = Phase.Finalizing;
                        return Current = ChestAction.WriteFinal;
                    }
                    phase = Phase.Waiting;
                    return Current = ChestAction.Wait;
            }
        }

        /// <summary>
        /// The commit was decided: now (the release / revert / unknowable action of the value move ran inside the commit call) or later (from the session layer's Pump). The one entry the glue needs:
        /// it works from either phase.
        /// </summary>
        public ChestAction Decided(ValueMoveEnd end)
        {
            if (phase == Phase.Committing)
                return end == ValueMoveEnd.Stored ? CommitDone(ValueMoveStatus.Committed)
                    : end == ValueMoveEnd.NotStored ? CommitDone(ValueMoveStatus.NotCommitted)
                    : Finish(ChestAction.DoneDepositsLost);
            return Settled(end);
        }

        /// <summary>The unknown commit was decided later (from the session layer's Pump).</summary>
        public ChestAction Settled(ValueMoveEnd end)
        {
            if (phase != Phase.Waiting)
                return Current;
            switch (end)
            {
                case ValueMoveEnd.Stored:
                    phase = Phase.Finalizing;
                    return Current = ChestAction.WriteFinal;
                case ValueMoveEnd.NotStored:
                    phase = Phase.Finished;
                    return Current = ChestAction.RevertAll;
                default:
                    return Finish(ChestAction.DoneDepositsLost);
            }
        }

        private ChestAction Finish(ChestAction last)
        {
            phase = Phase.Finished;
            return Current = last;
        }
    }
}
