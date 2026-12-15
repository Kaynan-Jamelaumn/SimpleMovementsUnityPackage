using System;
using System.Collections.Generic;
using GameNet.Persistence;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The few places where the network layer asks the persistence layer something (and where it tells it). Always compiled, with no
    /// Fish-Net types, so the gameplay and the network scripts never reference the database directly. The hooks are installed by the login relay
    /// whenever it exists, but every one of them does nothing for a player that is not played from the database (<see cref="IsPersistent"/>), and the value-move
    /// door (<c>ValueMoves.Active</c>) is open only while <see cref="ServerManaged"/> is true: with no database configured the game behaves as it did before accounts.
    /// </summary>
    public static class PersistenceHooks
    {
        /// <summary>
        /// A database is configured for this server (accounts are required). While true a player's character comes from the database
        /// only: what a client sends about its character or name is ignored, and no player is spawned before a character was chosen.
        /// </summary>
        public static bool ServerManaged;

        /// <summary>
        /// The knowledge journals (crafting, alchemy, harvesting, agriculture) travel inside the character's record: a database runs AND it is told to save knowledge (Persistence Settings > Save Knowledge). Then the old per-name
        /// journal files are not used (one source of truth). With Save Knowledge off the journals keep their own files, exactly as before the database.
        /// </summary>
        public static bool KnowledgeInRecord
        {
            get
            {
                if (!ServerManaged)
                    return false;
                PersistenceSettings settings = PersistenceSettings.Instance;
                return settings == null || settings.saveKnowledge;
            }
        }

        /// <summary>
        /// Asked before two players trade: null = go ahead, else why not ("Your last trade is still being saved."). Every character of a trade
        /// must be settled in the database before their items change places in memory.
        /// </summary>
        public static Func<CombatEntity, CombatEntity, string> TradeGuard;

        /// <summary>
        /// The items and money of two players changed places (a trade, a theft): both are stored together, in one transaction, within a hard deadline. Arguments: the two characters, the action that undoes EXACTLY this
        /// exchange (never "back to the stored record": other flows may have changed the characters since the last save) and the callback for a LATE decision. The answer says what to do now: Done (acknowledged: announce),
        /// Undone (the undo has run: announce nothing), Pending (the answer is missing: memory is left as the exchange made it, nothing is announced yet, and the callback is called later with how it ended; for
        /// "not stored" the undo has run already).
        /// </summary>
        public static Func<CombatEntity, CombatEntity, Action, Action<ValueMoveEnd>, ExchangeFlow> TradeCompleted;

        /// <summary>
        /// Asked before a character moves value out of its record (a drop, a deposit, a sale, a consuming craft): null = go ahead, else why not ("Saving..."). The same rule as <see cref="TradeGuard"/>, for one character
        /// (see <see cref="ValueMoveGuard"/> in the persistence data layer).
        /// </summary>
        public static Func<CombatEntity, string> ValueMoveGuard;

        /// <summary>
        /// Commits the character after a value move and acts on the outcome (EFFECT AFTER ACK, DESIGN2 3.5): arguments are the character, how much is in escrow, the action that releases the effect (spawn the item, stock the
        /// vendor), the one that reverts the move and the one for an outcome that can never be known (null = nothing: a drop does not spawn, a pickup consumes the reserved world item). Returns how the commit ended; an
        /// unknown outcome releases or reverts LATER, exactly once. A character that is not played from the database releases at once.
        /// </summary>
        public static ValueMoveCommitFn ValueMoveCommit;

        /// <summary>The commit of a value move (see <see cref="ValueMoveCommit"/>).</summary>
        public delegate ValueMoveStatus ValueMoveCommitFn(CombatEntity who, long escrowed, Action release, Action revert, Action unknowable);

        /// <summary>
        /// Takes the picture a value move can be undone to: the character's inventory (and money, when the flag is set) AS IT IS NOW, before the move changes it. Null = the character is not played from the database (nothing
        /// to commit or to undo). The picture is opaque: only <see cref="ValueMoveRestore"/> reads it.
        /// </summary>
        public static Func<CombatEntity, bool, object> ValueMoveSnapshot;

        /// <summary>
        /// What <see cref="ValueMoveSnapshot"/> returns for a character that IS played from the database but whose inventory cannot be captured or validated now (too big, damaged, not ready): the move is REFUSED, never
        /// let through unguarded (the old path would release its effect with nothing stored, and the record could never be saved either).
        /// </summary>
        public static readonly object SnapshotRefused = new object();

        /// <summary>The text for a move refused because of <see cref="SnapshotRefused"/>.</summary>
        public const string CannotBeSaved = "Your character cannot be saved right now, so nothing can change hands. Tell the server operator if this stays.";

        /// <summary>
        /// The operator accepts flows that cannot be kept in order with the character record (workshops, farms: they keep their own files, and a crash between the two writes can duplicate or lose an item). Off by default:
        /// while a database runs those flows are refused (see <see cref="UnorderedFlow"/>).
        /// </summary>
        public static bool AllowUnorderedFlows;

        /// <summary>Puts a character's inventory (and money) back to a picture taken by <see cref="ValueMoveSnapshot"/>: the move that changed them was not stored. The state is marked unsaved (the stored one may be older). Answers false when it did NOT (the inventory or money changed since the move, so the older picture would duplicate items).</summary>
        public static Func<CombatEntity, object, bool> ValueMoveRestore;

        /// <summary>
        /// <see cref="ValueMoveRestore"/> for a caller that has PROVED the picture is still exact (a chest window checks that every item's count equals the picture's plus what the window moved): the stamp rule of
        /// <see cref="ValueMoveRestore"/> (which cannot know about the window's own changes) is not applied.
        /// </summary>
        public static Func<CombatEntity, object, bool> ValueMoveRestoreVerified;

        private static readonly List<Func<CombatEntity, string>> captureFences = new List<Func<CombatEntity, string>>();

        /// <summary>
        /// Registers a fence on the character's INVENTORY: while it answers a text, the inventory of that character is NOT captured for the database (the section is simply not written) and no value move of it may begin
        /// (the text is what the player is told). Used by chest windows: while a window is open the character's inventory on disk stays as it was when the window opened, so a stack that is in the window (in neither
        /// place) can never exist on disk twice (see ChestFence). Null = no objection.
        /// </summary>
        public static void AddCaptureFence(Func<CombatEntity, string> fence)
        {
            if (fence != null && !captureFences.Contains(fence))
                captureFences.Add(fence);
        }

        public static void RemoveCaptureFence(Func<CombatEntity, string> fence)
        {
            if (fence != null)
                captureFences.Remove(fence);
        }

        /// <summary>Null when the inventory of <paramref name="who"/> may be captured and moved now (always null when no fence is registered); else the short reason.</summary>
        public static string CaptureBlock(CombatEntity who)
        {
            for (int i = 0; i < captureFences.Count; i++)
            {
                try
                {
                    string why = captureFences[i](who);
                    if (why != null)
                        return why;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    return "Not now."; // a fence that fails is a fence that holds
                }
            }
            return null;
        }

        /// <summary>
        /// Something that is part of a persistent character's record changed on the server (an injury, a rune, a debt repaid): the character is stored soon. Set by the login relay; null = nothing to tell (no accounts).
        /// Call through <see cref="NotifyChanged"/>.
        /// </summary>
        public static Action<CombatEntity> CharacterChanged;

        /// <summary>The most players IN THE WORLD this server allows (set by the bootstrap that owns the number; null = unknown). The network library is told to accept a few connections more (players still logging in); the guard's pre-authentication ceiling is sized from this.</summary>
        public static Func<int> InWorldCap;

        /// <summary>A line for the server's status log (saves, failures, timings); null when there is nothing to say.</summary>
        public static Func<string> StatusLine;

        /// <summary>Is <paramref name="player"/> played from a database character?</summary>
        public static Func<GameObject, bool> IsPersistent;

        /// <summary>Set by the login relay while it exists in the scene: without it nobody could log in, so the server says so and (in the editor) goes on without accounts.</summary>
        public static Func<bool> LoginRelayPresent;

        /// <summary>
        /// Set by the login relay: what is wrong with where it sits, or null. The login relay is the one object a connection that has not logged in observes, so no other relay may share its NetworkObject (it would
        /// replicate its state to strangers: every party, every duel, every door's lock).
        /// </summary>
        public static Func<string> LoginRelayPlacementProblem;

        /// <summary>
        /// Has this connection (Fish-Net client id) logged in? Set by the login relay. While accounts are on, a connection that has not sees NOTHING of the world (no scene is loaded for it,
        /// no object is replicated to it, no gameplay request of it is processed): it is only a stranger holding a socket open. Null = no accounts, everybody is "logged in".
        /// </summary>
        public static Func<int, bool> ConnectionAuthenticated;

        /// <summary>True when this connection may see and act in the world (always true without accounts).</summary>
        public static bool MayEnterWorld(int clientId)
        {
            if (!ServerManaged)
                return true;
            Func<int, bool> gate = ConnectionAuthenticated;
            return gate != null && gate(clientId);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ServerManaged = false;
            TradeGuard = null;
            TradeCompleted = null;
            ValueMoveGuard = null;
            ValueMoveCommit = null;
            ValueMoveSnapshot = null;
            ValueMoveRestore = null;
            ValueMoveRestoreVerified = null;
            AllowUnorderedFlows = false;
            CharacterChanged = null;
            InWorldCap = null;
            captureFences.Clear();
            StatusLine = null;
            IsPersistent = null;
            LoginRelayPresent = null;
            LoginRelayPlacementProblem = null;
            ConnectionAuthenticated = null;
        }

        /// <summary>Null = the trade may go ahead (also when persistence is not running).</summary>
        public static string CheckTrade(CombatEntity a, CombatEntity b)
        {
            Func<CombatEntity, CombatEntity, string> guard = TradeGuard;
            return guard != null ? guard(a, b) : null;
        }

        /// <summary>
        /// The trade (or theft) of two players was made in memory: store it atomically. <see cref="ExchangeFlow.Done"/> = acknowledged (announce it); <see cref="ExchangeFlow.Undone"/> = it could not be stored and
        /// <paramref name="undo"/> has run: announce nothing; <see cref="ExchangeFlow.Pending"/> = the answer is missing, memory stays as it is and <paramref name="late"/> is called when it is known (see
        /// <see cref="TradeCompleted"/>). Done when persistence is not running (nothing to store, <paramref name="undo"/> never runs).
        /// </summary>
        public static ExchangeFlow NotifyTrade(CombatEntity a, CombatEntity b, Action undo, Action<ValueMoveEnd> late)
        {
            Func<CombatEntity, CombatEntity, Action, Action<ValueMoveEnd>, ExchangeFlow> done = TradeCompleted;
            return done == null ? ExchangeFlow.Done : done(a, b, undo, late);
        }

        /// <summary>
        /// A flow that keeps value in a store of its own (a workshop file, a soil file) and cannot be put in order with the character's record: null = go ahead; else why not. Null when no database runs, when
        /// <paramref name="who"/> is not played from the database, or when the operator accepted such flows (<see cref="AllowUnorderedFlows"/>).
        /// </summary>
        public static string UnorderedFlow(CombatEntity who)
        {
            if (!ServerManaged || AllowUnorderedFlows || who == null)
                return null;
            Func<GameObject, bool> persistent = IsPersistent;
            if (persistent == null || !persistent(who.gameObject))
                return null;
            return "This is not available while the character database runs: what it holds could be lost or doubled if the server crashed.";
        }

        /// <summary>Tells the persistence layer that <paramref name="who"/>'s record changed (stored in a moment). A no-op without persistence, and never throws.</summary>
        public static void NotifyChanged(CombatEntity who)
        {
            Action<CombatEntity> changed = CharacterChanged;
            if (changed == null || who == null)
                return;
            try
            {
                changed(who);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        /// <summary>Null = <paramref name="who"/> may move value now (also when persistence is not running).</summary>
        public static string CheckValueMove(CombatEntity who)
        {
            Func<CombatEntity, string> guard = ValueMoveGuard;
            if (guard == null)
                return ServerManaged ? NoDatabaseHooks : null; // a database is configured but the login relay is unhooked: never fall back to the unguarded path (the same rule as ValueMoves.Begin)
            return guard(who);
        }

        /// <summary>What a value move is told while accounts are required but the persistence hooks are missing (the login relay was unhooked while players are online).</summary>
        public const string NoDatabaseHooks = "The character database is not available.";

        /// <summary>
        /// Stores the character after a value move and releases <paramref name="release"/> only once that is acknowledged (else <paramref name="revert"/>). Without persistence nothing is stored and the effect is released at once.
        /// </summary>
        public static ValueMoveStatus CommitValueMove(CombatEntity who, long escrowed, Action release, Action revert, Action unknowable = null)
        {
            ValueMoveCommitFn commit = ValueMoveCommit;
            if (commit != null)
                return commit(who, escrowed, release, revert, unknowable);
            if (ServerManaged)
            {
                // a database is configured but the hook is missing: nothing can be stored, so nothing may be released (the move is undone), exactly as ValueMoves.Begin refuses it
                Debug.LogWarning("[Persistence] A value move was refused: the character database hooks are not installed.");
                try { revert?.Invoke(); }
                catch (Exception e) { Debug.LogException(e); }
                return ValueMoveStatus.NotCommitted;
            }
            if (release != null)
                release();
            return ValueMoveStatus.Committed;
        }

        /// <summary>The picture to undo a value move to (null when persistence is not running or the character is not played from the database).</summary>
        public static object TakeValueMoveSnapshot(CombatEntity who, bool includeMoney)
        {
            Func<CombatEntity, bool, object> take = ValueMoveSnapshot;
            if (take == null || who == null)
                return null;
            try
            {
                return take(who, includeMoney);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return IsPlayedFromDatabase(who) ? SnapshotRefused : null; // a player of the database whose picture cannot be taken is refused, never let through
            }
        }

        private static bool IsPlayedFromDatabase(CombatEntity who)
        {
            Func<GameObject, bool> persistent = IsPersistent;
            return persistent != null && who != null && persistent(who.gameObject);
        }

        /// <summary>Undoes a value move to <paramref name="snapshot"/> (does nothing when it is null). False when nothing was put back (see <see cref="ValueMoveRestore"/>).</summary>
        public static bool TryRestoreValueMoveSnapshot(CombatEntity who, object snapshot)
        {
            Func<CombatEntity, object, bool> restore = ValueMoveRestore;
            if (restore == null || who == null || snapshot == null || ReferenceEquals(snapshot, SnapshotRefused))
                return false;
            try
            {
                return restore(who, snapshot);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>Puts the inventory back to <paramref name="snapshot"/> WITHOUT the "nothing changed since the commit" rule: only for a caller that has verified the picture is still exact (see <see cref="ValueMoveRestoreVerified"/>). False when it was not done.</summary>
        public static bool TryRestoreVerifiedSnapshot(CombatEntity who, object snapshot)
        {
            Func<CombatEntity, object, bool> restore = ValueMoveRestoreVerified;
            if (restore == null || who == null || snapshot == null || ReferenceEquals(snapshot, SnapshotRefused))
                return false;
            try
            {
                return restore(who, snapshot);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>Undoes a value move to <paramref name="snapshot"/> (does nothing when it is null). Use <see cref="TryRestoreValueMoveSnapshot"/> to learn whether it was done.</summary>
        public static void RestoreValueMoveSnapshot(CombatEntity who, object snapshot) => TryRestoreValueMoveSnapshot(who, snapshot);
    }
}
