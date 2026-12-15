#if FISHNET
using System;
using System.Collections;
using System.Collections.Generic;
using FishNet.Connection;
using GameNet.Persistence;
using GameNet.Security;
using HubWorld;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Keeps one player's character in the database (server side; added to the player's root when it is spawned for a character,
    /// <see cref="NetLogin"/> does it - nothing to put on the prefab).
    /// <list type="bullet">
    /// <item><b>Loading.</b> The character's profile is applied through the same rules a client's character always went through, then - once the
    /// player's own components have started - its progression, inventory, money, vitals, knowledge and place are put back. The player is
    /// frozen meanwhile, and <b>nothing is saved until all of it is back</b>: a character that fails to load is released untouched, never
    /// overwritten with a half-loaded one.</item>
    /// <item><b>Saving.</b> Every <see cref="PersistenceSettings.autosaveSeconds"/>, and a moment after something that matters changes (an item,
    /// money, a level); only what changed is written. A server that cannot confirm its lease with the database for most of its lifetime freezes the
    /// player until it can.</item>
    /// <item><b>Moving.</b> Leaving the city, the world or a dungeon is a hand-off in the database (<see cref="SessionManager.BeginTransfer"/>
    /// when the travel starts, <see cref="SessionManager.CompleteTransfer"/> when the player arrives): the state of the realm left is committed first and
    /// nothing can write the character in between.</item>
    /// <item><b>Trading.</b> Both players of a trade are stored in ONE transaction, right after the items changed places.</item>
    /// <item><b>Leaving.</b> When the player despawns (disconnect, quit, kick) its final state is stored and the lease released.</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public class PlayerPersistence : MonoBehaviour
    {
        public enum Phase { Waiting, Restoring, Active, Failed, Closed }

        private static readonly List<PlayerPersistence> all = new List<PlayerPersistence>();

        /// <summary>Every player this server keeps in the database.</summary>
        public static IReadOnlyList<PlayerPersistence> All => all;

        public Phase CurrentPhase { get; private set; } = Phase.Waiting;
        public LiveCharacter Session { get; private set; }
        public NetPlayer Net { get; private set; }
        public CombatEntity Entity { get; private set; }
        public NetworkConnection Connection { get; private set; }

        private PersistenceSettings settings;
        private PlayerParts parts;
        private CharacterSave profile;
        private readonly PersistenceCarry carry = new PersistenceCarry();
        private PlayerRealmState realmState;
        private Coroutine restoring;
        private float dirtyAt = -1f;
        private float nextAutosave;
        private float nextSave;
        private bool doubtFrozen;
        private bool subscribed;
        private string welcomeNote;
        /// <summary>Counts every change of the inventory or the money (a value move compares it to the count at its commit: nothing else changed since, so its picture is still exact).</summary>
        private long changeStamp;
        /// <summary><see cref="changeStamp"/> when the value move in flight was committed (-1 = none).</summary>
        private long moveStamp = -1;
        /// <summary>Counts the value moves (and trades) of this character that reached their commit: a picture records it when it is taken, so a restore can tell whether ITS move was committed (then <see cref="moveStamp"/> is the rule) or not yet (nothing was stored: the picture is exact while the caller undoes synchronously).</summary>
        private long moveSerial;

        /// <summary>The picture of <see cref="SnapshotForMove"/>: the sections, and how many value moves had reached their commit when it was taken.</summary>
        private sealed class Picture : Dictionary<string, string>
        {
            public long Serial;
            public Picture() : base(StringComparer.Ordinal) { }
        }
        private bool captureFailureLogged;

        /// <summary>Players whose persistence was closed (they left, or lost their character): a value move that reaches them late (a chest window closing as the object is destroyed) is NOT stored, never "not a database character".</summary>
        private static readonly HashSet<CombatEntity> closedEntities = new HashSet<CombatEntity>();

        /// <summary>This player WAS played from the database and its persistence is closed.</summary>
        internal static bool WasClosed(CombatEntity entity) => entity != null && closedEntities.Contains(entity);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            all.Clear();
            closedEntities.Clear();
        }

        /// <summary>The persistence of the player <paramref name="entity"/> (null when it is not kept in the database).</summary>
        public static PlayerPersistence Of(CombatEntity entity)
        {
            if (entity == null)
                return null;
            for (int i = 0; i < all.Count; i++)
                if (all[i] != null && all[i].Entity == entity)
                    return all[i];
            return null;
        }

        // ================================================================== loading
        /// <summary>The character of <paramref name="session"/> was chosen for this connection: load it into this player.</summary>
        public void Begin(LiveCharacter session, CharacterRecord record, NetworkConnection conn)
        {
            Session = session;
            Connection = conn;
            Net = GetComponent<NetPlayer>();
            Entity = Net != null && Net.Entity != null ? Net.Entity : CombatEntity.Resolve(gameObject);
            settings = PersistenceService.Settings;
            session.Tag = this;
            if (!all.Contains(this))
                all.Add(this);
            PersistenceService.SaveCompleted -= OnSaveCompleted;
            PersistenceService.SaveCompleted += OnSaveCompleted; // a pooled executor saves behind the call: its failures arrive here
            CurrentPhase = Phase.Restoring;

            profile = CharacterSave.Decode(record.Section(SectionNames.Profile));
            if (profile == null)
            {
                Fail("This character's profile is missing or damaged.");
                return;
            }
            profile.id = record.Id; // the database's id is the player's lasting key (PlayerKeys)
            if (Net != null)
                Net.AcceptFromDatabase(profile);
            Freeze(true);
            SetWalletLocked(true);
            restoring = StartCoroutine(Restore(record));
        }

        private bool ProfileApplied()
        {
            parts = PlayerParts.Of(gameObject, Entity);
            AppliedCharacter applied = GetComponentInChildren<AppliedCharacter>(true);
            return parts.IsReady && Net != null && Net.Character != null && applied != null && applied.Save != null;
        }

        private IEnumerator Restore(CharacterRecord record)
        {
            float giveUp = Time.unscaledTime + Mathf.Max(5f, settings != null ? settings.restoreTimeoutSeconds : 30f);
            while (!ProfileApplied())
            {
                if (Time.unscaledTime > giveUp)
                {
                    Fail("The character could not be loaded in time (its player did not start).");
                    yield break;
                }
                yield return null;
            }
            yield return null; // the applier finishes the class, the traits and the look
            yield return null;
            carry.BaselineTraits.Clear();
            if (parts.Traits != null)
                foreach (ActiveTraitInfo info in parts.Traits.AllTraitInfos)
                    if (info != null && info.trait != null && info.isActive && !info.isTemporary)
                        carry.BaselineTraits.Add(CharacterCatalog.Id(info.trait));

            string error = Step("progression", record, (json) => CharacterSections.RestoreProgression(parts, json, carry), SectionNames.Progression);
            if (error != null) { Fail(error); yield break; }

            if (record.Section(SectionNames.Inventory) != null)
            {
                error = Run("clearing the starting items", () => CharacterSections.ClearInventory(parts));
                if (error != null) { Fail(error); yield break; }
                yield return null; // the cleared items are gone before the saved ones are placed
                // what the character carries kept spoiling while it was away (by the share of that time the settings count)
                double away = CharacterSections.AwaySeconds(record.Section(SectionNames.Location), UnixTime.NowMs());
                error = Step("inventory", record, (json) => CharacterSections.RestoreInventory(parts, json, carry, away), SectionNames.Inventory);
                if (error != null) { Fail(error); yield break; }
            }
            error = Step("money", record, (json) => CharacterSections.RestoreWallet(parts, json, carry), SectionNames.Wallet);
            if (error != null) { Fail(error); yield break; }
            // the body and the soul come back before the vitals (they change what the vitals may be); a section that cannot be used plays the default: neither is worth refusing a character for
            Run("injuries", () => CharacterSections.RestoreInjuries(parts, record.Section(GameSections.Injuries)));
            Run("runes", () => CharacterSections.RestoreRunes(parts, record.Section(GameSections.Runes)));
            error = Step("vitals", record, (json) => CharacterSections.RestoreVitals(parts, json), SectionNames.Vitals);
            if (error != null) { Fail(error); yield break; }

            // what follows is not worth refusing a character for: a failure is logged and the character plays without it
            if (settings == null || settings.saveKnowledge)
                Step("knowledge", record, (json) => CharacterSections.RestoreKnowledge(parts, json), SectionNames.Knowledge);
            string location = record.Section(SectionNames.Location);
            if (location != null)
            {
                string note = null;
                Run("location", () => note = CharacterSections.RestoreLocation(parts, location));
                welcomeNote = note;
            }
            // last: a resumed heal or poison ticks on the restored vitals, and the abilities the traits and items gave exist before their cooldowns are set
            string timed = record.Section(GameSections.Effects);
            if (!string.IsNullOrEmpty(timed))
                Run("timed effects", () => TimedStateSections.Restore(parts, timed, UnixTime.NowMs()));
            yield return null;
            Activate();
        }

        private string Step(string what, CharacterRecord record, Action<string> apply, string section)
        {
            string json = record.Section(section);
            if (string.IsNullOrEmpty(json))
                return null; // a new character: its starting state stands
            return Run(what, () => apply(json));
        }

        private string Run(string what, Action action)
        {
            try
            {
                action();
                return null;
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
                return $"The character could not be loaded ({what}: {e.Message}).";
            }
        }

        private void Activate()
        {
            restoring = null;
            CurrentPhase = Phase.Active;
            SetWalletLocked(false);
            Freeze(false);
            Subscribe();
            float now = Time.unscaledTime;
            nextAutosave = now + AutosaveSeconds * (0.5f + UnityEngine.Random.value * 0.5f);
            dirtyAt = now + 1f; // a new character's starting state is stored soon
            Debug.Log($"[Persistence] '{Session.Name}' loaded (version {Session.Version}).");
            if (!string.IsNullOrEmpty(welcomeNote) && Entity != null)
                HubWorldMessages.Send(Entity, welcomeNote, HubMessageKind.Info);
        }

        /// <summary>The character cannot be played: it is released WITHOUT storing anything, and the player is sent back to the login screen.</summary>
        private void Fail(string reason)
        {
            if (CurrentPhase == Phase.Failed || CurrentPhase == Phase.Closed)
                return;
            Debug.LogError($"[Persistence] {(Session != null ? Session.Name : "?")}: {reason} Nothing was saved over the stored character.");
            CurrentPhase = Phase.Failed;
            if (restoring != null)
                StopCoroutine(restoring);
            restoring = null;
            SetWalletLocked(false);
            if (Entity != null)
                HubWorldMessages.Send(Entity, reason, HubMessageKind.Warning);
            SessionManager m = PersistenceService.Sessions;
            if (m != null && Session != null)
                m.Close(Session, null);
            StartCoroutine(Kick(1.5f));
        }

        private IEnumerator Kick(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            if (Connection != null && Connection.IsActive && !Connection.IsLocalClient)
                Connection.Disconnect(true);
        }

        // ================================================================== saving
        private float AutosaveSeconds => settings != null ? settings.autosaveSeconds : 30f;

        /// <summary>Something that matters changed (an item, money, a level): it is saved in a moment.</summary>
        public void MarkDirty()
        {
            if (CurrentPhase != Phase.Active || dirtyAt >= 0f)
                return;
            dirtyAt = Time.unscaledTime + (settings != null ? settings.changeSaveDelaySeconds : 2f);
        }

        /// <summary>A session that is Lost for this long while its connection is still there is disconnected (the one event that announced the loss may have been swallowed).</summary>
        private const long LostWatchdogMs = 2000;

        private void Update()
        {
            // LEVEL-triggered: a lost session is noticed every frame until it is dealt with, not only when its one event arrives (events are queued and raised from the pump, and a handler can fail)
            if (Session != null && Session.State == SessionState.Lost && CurrentPhase != Phase.Closed)
            {
                if (CurrentPhase != Phase.Failed)
                    OnSessionLost(string.IsNullOrEmpty(Session.LostReason) ? "the session is lost" : Session.LostReason);
                else if (Session.LostAtMs > 0 && MonotonicClock.NowMs() - Session.LostAtMs > LostWatchdogMs && Connection != null && Connection.IsActive && !Connection.IsLocalClient)
                    Connection.Disconnect(true); // the watchdog: a player whose character is lost does not stay connected
            }
            if (CurrentPhase != Phase.Active)
                return;
            SessionManager m = PersistenceService.Sessions;
            if (m == null || Session == null)
                return;
            if (realmState == null && Entity != null)
            {
                realmState = PlayerRealmState.Of(Entity);
                if (realmState != null)
                    realmState.RealmChanged += OnRealmChanged;
            }
            // a server that cannot reach the database for most of a lease's life may already have lost this character: it freezes the player
            bool doubt = m.IsAuthorityDoubtful(Session);
            if (doubt != doubtFrozen)
            {
                doubtFrozen = doubt;
                Freeze(doubt);
                if (Entity != null)
                    HubWorldMessages.Send(Entity, doubt ? "Reconnecting to the character database..." : "Connected again.", doubt ? HubMessageKind.Warning : HubMessageKind.Info);
            }
            float now = Time.unscaledTime;
            if (now < nextSave)
                return;
            if (dirtyAt >= 0f && now >= dirtyAt)
                SaveNow("change");
            else if (now >= nextAutosave)
                SaveNow("autosave");
        }

        /// <summary>Captures the character and stores what changed. Null when the player is not in a state to be saved (loading, handed off, lost).</summary>
        public SaveOutcome SaveNow(string reason)
        {
            SessionManager m = PersistenceService.Sessions;
            if (CurrentPhase != Phase.Active || m == null || Session == null || Session.State != SessionState.Active)
                return null;
            float now = Time.unscaledTime;
            SaveOutcome r = m.Save(Session, CaptureAll());
            nextSave = now + 1f;
            dirtyAt = -1f;
            nextAutosave = now + AutosaveSeconds * (0.9f + UnityEngine.Random.value * 0.2f);
            if (!r.IsOk)
                dirtyAt = now + 3f; // tried again soon (the pump settles whatever the database did not answer)
            if (settings != null && settings.logSaves)
                Debug.Log($"[Persistence] Saved '{Session.Name}' ({reason}): {r.Status}, {r.SectionsWritten} section(s), version {r.Version}.");
            else if (!r.IsOk && !IsTransient(r.Status) && r.Status != DbStatus.Fenced && r.Status != DbStatus.Frozen)
                Debug.LogWarning($"[Persistence] Saving '{Session.Name}' ({reason}) was refused: {r.Status} {r.Message}");
            return r;
        }

        /// <summary>
        /// A save that was queued behind the call (a pooled executor) finished. One that the database could not take for a reason that says nothing about the character (unreachable, busy) is tried again in a moment, as an inline save
        /// would have been: the queued outcome returned "ok" to <see cref="SaveNow"/>, which cleared the dirty mark.
        /// </summary>
        private void OnSaveCompleted(LiveCharacter session, SaveOutcome outcome)
        {
            if (!ReferenceEquals(session, Session) || outcome == null || outcome.IsOk || CurrentPhase != Phase.Active)
                return;
            if (IsTransient(outcome.Status))
                dirtyAt = Time.unscaledTime + 3f;
            else if (outcome.Status != DbStatus.Fenced && outcome.Status != DbStatus.Frozen)
                Debug.LogWarning($"[Persistence] Saving '{Session.Name}' was refused: {outcome.Status} {outcome.Message}");
        }

        /// <summary>The database did not do it for a reason that says nothing about the character (it is unreachable, busy, or refused the caller): try again, do not warn.</summary>
        private static bool IsTransient(DbStatus status) => status == DbStatus.Unavailable || status == DbStatus.Throttled || status == DbStatus.Denied;

        /// <summary>The whole character as sections (only the parts the player has).</summary>
        public Dictionary<string, string> CaptureAll()
        {
            var d = new Dictionary<string, string>();
            if (parts == null)
                parts = PlayerParts.Of(gameObject, Entity);
            int level = parts.Xp != null ? parts.Xp.CurrentLevel : 1;
            d[SectionNames.Card] = CharacterSections.Card(profile, level);
            Put(d, SectionNames.Progression, () => CharacterSections.CaptureProgression(parts, carry));
            Put(d, SectionNames.Vitals, () => CharacterSections.CaptureVitals(parts));
            Put(d, SectionNames.Inventory, CaptureInventoryFenced);
            Put(d, SectionNames.Wallet, () => CharacterSections.CaptureWallet(parts, carry));
            Put(d, SectionNames.Location, () => CharacterSections.CaptureLocation(parts, UnixTime.NowMs()));
            if (settings == null || settings.saveKnowledge)
                Put(d, SectionNames.Knowledge, () => CharacterSections.CaptureKnowledge(parts));
            // the body and the soul are sections of the record (their old side stores are off while a database runs): one record travels with the character
            Put(d, GameSections.Injuries, () => CharacterSections.CaptureInjuries(parts));
            Put(d, GameSections.Runes, () => CharacterSections.CaptureRunes(parts));
            // what runs on a clock: a poison is not cured by a relog, and a cooldown is not reset by one
            Put(d, GameSections.Effects, () => TimedStateSections.Capture(parts, UnixTime.NowMs()));
            return d;
        }

        /// <summary>What a trade changes: the items and the money.</summary>
        public Dictionary<string, string> CaptureTradeSections()
        {
            var d = new Dictionary<string, string>();
            if (parts == null)
                parts = PlayerParts.Of(gameObject, Entity);
            Put(d, SectionNames.Inventory, CaptureInventoryFenced);
            Put(d, SectionNames.Wallet, () => CharacterSections.CaptureWallet(parts, carry));
            return d;
        }

        /// <summary>
        /// The inventory for the database, unless a fence says it must not be written now (a chest window is open: the inventory on disk stays as it was when the window opened, see ChestFence):
        /// then null - the section is not written this time, and a value move that needs it is not committed.
        /// </summary>
        private string CaptureInventoryFenced() => PersistenceHooks.CaptureBlock(Entity) == null ? CharacterSections.CaptureInventory(parts, carry) : null;

        /// <summary>
        /// Does a capture hold every section the record already holds (the inventory and the money)? A value move whose capture misses one would "commit" nothing and release its effect: it is refused instead.
        /// </summary>
        private bool CaptureIsComplete(Dictionary<string, string> captured)
        {
            if (Session == null || captured == null)
                return false;
            return (captured.ContainsKey(SectionNames.Inventory) || Session.SavedSection(SectionNames.Inventory) == null)
                && (captured.ContainsKey(SectionNames.Wallet) || Session.SavedSection(SectionNames.Wallet) == null);
        }

        private static void Put(Dictionary<string, string> into, string section, Func<string> capture)
        {
            try
            {
                // what is written must be what can be read back (the same pure shape check the load uses): else the section is left as stored
                string json = CharacterSections.Checked(section, capture());
                if (json != null)
                    into[section] = json;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Persistence] Could not capture '{section}': {e.Message}");
            }
        }

        // ================================================================== what marks a character dirty
        private void Subscribe()
        {
            if (subscribed || parts == null)
                return;
            subscribed = true;
            if (parts.Inventory != null)
                parts.Inventory.InventoryChanged += OnInventoryChanged;
            if (parts.Xp != null)
            {
                parts.Xp.OnLevelUp += OnNumber;
                parts.Xp.OnLevelDown += OnNumber;
                parts.Xp.OnStatUpgraded += OnText;
            }
            if (parts.Wallet != null)
                parts.Wallet.BalanceChanged += OnBalance;
        }

        private void Unsubscribe()
        {
            if (!subscribed)
                return;
            subscribed = false;
            if (parts != null)
            {
                if (parts.Inventory != null)
                    parts.Inventory.InventoryChanged -= OnInventoryChanged;
                if (parts.Xp != null)
                {
                    parts.Xp.OnLevelUp -= OnNumber;
                    parts.Xp.OnLevelDown -= OnNumber;
                    parts.Xp.OnStatUpgraded -= OnText;
                }
                if (parts.Wallet != null)
                    parts.Wallet.BalanceChanged -= OnBalance;
            }
            if (realmState != null)
                realmState.RealmChanged -= OnRealmChanged;
            realmState = null;
        }

        private void OnInventoryChanged()
        {
            changeStamp++;
            MarkDirty();
        }

        private void OnNumber(int _) => MarkDirty();
        private void OnText(string _) => MarkDirty();
        private void OnBalance(CurrencyDefinition currency, int before, int after)
        {
            changeStamp++;
            MarkDirty();
        }

        // ================================================================== moving between realms
        private void OnRealmChanged(RealmKind previous, RealmKind current)
        {
            SessionManager m = PersistenceService.Sessions;
            if (CurrentPhase != Phase.Active || m == null || Session == null || previous == current)
                return;
            if (current == RealmKind.Transit)
            {
                // leaving a realm: its final state is committed and the character frozen until the destination has it
                RealmKind to = realmState != null ? realmState.Destination : RealmKind.None;
                TransferOutcome o = m.BeginTransfer(Session, RealmOf(to), CaptureAll());
                if (!o.IsOk && !IsTransient(o.Status))
                    Debug.LogWarning($"[Persistence] '{Session.Name}': the hand-off out of {previous} was refused: {o.Status} {o.Message}");
                return;
            }
            if (current == RealmKind.None)
                return;
            string realm = RealmOf(current);
            if (Session.State == SessionState.InTransit)
            {
                TransferOutcome o = m.CompleteTransfer(Session, realm);
                if (!o.IsOk && !IsTransient(o.Status))
                    Debug.LogWarning($"[Persistence] '{Session.Name}': arriving in the {realm} was refused: {o.Status} {o.Message}");
                return;
            }
            // a direct change (the world into a dungeon) or one whose first half could not be stored: both halves now
            if (Session.State == SessionState.Active && Session.Host != null && Session.Host.Realm != realm)
            {
                TransferOutcome begin = m.BeginTransfer(Session, realm, CaptureAll());
                if (begin.IsOk)
                    m.CompleteTransfer(Session, realm);
            }
            dirtyAt = Time.unscaledTime; // the new place is stored at once
        }

        private string RealmOf(RealmKind kind)
        {
            switch (kind)
            {
                case RealmKind.World:
                    return RealmIds.World;
                case RealmKind.Dungeon:
                {
                    GameObject mover = Entity != null ? PlayerLocator.MovableRoot(Entity) : null;
                    ProceduralDungeon.DungeonRun run = mover != null ? ProceduralDungeon.DungeonSession.RunOf(mover) : null;
                    return RealmIds.Dungeon(run != null ? run.Id.ToString() : "0");
                }
                default:
                    return RealmIds.City;
            }
        }

        // ================================================================== trading
        internal static string GuardTrade(CombatEntity a, CombatEntity b)
        {
            PlayerPersistence pa = Of(a), pb = Of(b);
            if (pa == null || pb == null)
                return null;
            SessionManager m = PersistenceService.Sessions;
            if (m == null)
                return "The character database is not available.";
            foreach (PlayerPersistence p in new[] { pa, pb })
            {
                if (p.CurrentPhase != Phase.Active || p.Session == null)
                    return "A character is still loading.";
                string fenced = PersistenceHooks.CaptureBlock(p.Entity);   // a chest window is open: close it first
                if (fenced != null)
                    return fenced;
                string saving = ValueMoveGuard.Check(m, p.Session);   // unsettled trade, unanswered write, value move in escrow, doubtful authority: "Saving..."
                if (saving != null)
                    return saving;
                if (!m.Settle(p.Session, out string reason))
                    return "A character could not be saved just now: the trade is cancelled (" + reason + ").";
            }
            return null;
        }

        /// <summary>
        /// The two characters' items and money changed places in memory (a trade, a theft): they are stored in ONE transaction within the value-move deadline (1.5 s) and the answer says what the caller does:
        /// <see cref="ExchangeFlow.Done"/> (acknowledged: announce), <see cref="ExchangeFlow.Undone"/> (certainly not stored: <paramref name="undo"/> ran, it undid EXACTLY this exchange and nothing else - never "back to
        /// the last stored state", which would undo every other flow since the last save), <see cref="ExchangeFlow.Pending"/> (the answer was lost and the database may hold the new state: memory is LEFT as the
        /// exchange made it, no further value move of these characters is allowed meanwhile, and <paramref name="late"/> is called from the pump once it is known; for "not stored" <paramref name="undo"/> has run already).
        /// </summary>
        internal static ExchangeFlow TradeDone(CombatEntity a, CombatEntity b, Action undo, Action<ValueMoveEnd> late)
        {
            PlayerPersistence pa = Of(a), pb = Of(b);
            SessionManager m = PersistenceService.Sessions;
            if (pa == null || pb == null || m == null || pa.Session == null || pb.Session == null)
                return ExchangeFlow.Done; // not players of the database: nothing to store
            Action safeUndo = () => SafeRun(undo, "undo of a trade");
            Action<ValueMoveEnd> safeLate = end =>
            {
                try { late?.Invoke(end); }
                catch (Exception e) { Debug.LogException(e); }
            };
            Dictionary<string, string> ca, cb;
            try
            {
                ca = pa.CaptureTradeSections();
                cb = pb.CaptureTradeSections();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                ca = cb = null;
            }
            if (ca == null || cb == null || !pa.CaptureIsComplete(ca) || !pb.CaptureIsComplete(cb))
            {
                Debug.LogWarning("[Persistence] A trade was not stored (a character could not be captured completely): it is undone and nothing is announced.");
                safeUndo();
                return ExchangeFlow.Undone;
            }
            pa.moveStamp = pa.changeStamp;
            pb.moveStamp = pb.changeStamp;
            pa.moveSerial++;
            pb.moveSerial++;
            try
            {
                ExchangeFlow flow = ValueMove.RunExchange(m, new[]
                {
                    new SessionManager.Part { Session = pa.Session, Sections = ca },
                    new SessionManager.Part { Session = pb.Session, Sections = cb },
                }, safeUndo, safeLate, ValueMove.DefaultDeadlineMs);
                if (flow == ExchangeFlow.Undone)
                    Debug.LogWarning("[Persistence] A trade was not stored: exactly that exchange was undone and nothing is announced.");
                else if (flow == ExchangeFlow.Pending)
                    Debug.LogWarning("[Persistence] A trade's commit was not answered in time: both characters stay as the trade left them (no value move of them is allowed meanwhile) and the outcome is announced when the database answers.");
                return flow;
            }
            catch (Exception e)
            {
                // an exception from the database phase: whether anything was stored is not known and no decision can be registered: memory stays as it is (the next saves store it consistently), nothing is undone
                Debug.LogException(e);
                return ExchangeFlow.Pending;
            }
        }

        private static void SafeRun(Action action, string what)
        {
            if (action == null)
                return;
            try
            {
                action();
            }
            catch (Exception e)
            {
                Debug.LogError($"[Persistence] The {what} threw: {e.Message}");
                Debug.LogException(e);
            }
        }

        /// <summary>Why <paramref name="who"/> may not move value out of its record now (a drop, a deposit, a sale), or null.</summary>
        internal static string GuardValueMove(CombatEntity who)
        {
            PlayerPersistence p = Of(who);
            SessionManager m = PersistenceService.Sessions;
            if (p == null)
                return WasClosed(who) ? "Your character is leaving." : null;
            if (m == null)
                return null;
            if (p.CurrentPhase != Phase.Active || p.Session == null)
                return "Your character is still loading.";
            string fenced = PersistenceHooks.CaptureBlock(who);   // a chest window is open: close it first
            return fenced ?? ValueMoveGuard.Check(m, p.Session);
        }

        /// <summary>
        /// A drop, a deposit or a sale: the item already left the record in memory (it is in ESCROW). The character is stored within the deadline and <paramref name="release"/> (spawn the item, stock the vendor, fill the
        /// chest) runs only after the commit is acknowledged; a commit that is certainly not stored runs <paramref name="revert"/> (the item goes back); an unknown one does neither until the session layer finds out.
        /// </summary>
        internal static ValueMoveStatus CommitValueMove(CombatEntity who, long escrowed, Action release, Action revert, Action unknowable)
        {
            PlayerPersistence p = Of(who);
            SessionManager m = PersistenceService.Sessions;
            if (p == null && WasClosed(who))
            {
                // the character WAS played from the database and its persistence is closed (a chest window that closes as the player object is destroyed): its record is final, nothing can be stored, so nothing is released
                Debug.LogWarning("[Persistence] A value move reached a character whose persistence is closed: it is not stored and is undone.");
                SafeRun(revert, "revert of a value move");
                return ValueMoveStatus.NotCommitted;
            }
            if (p == null || m == null || p.Session == null)
            {
                if (release != null)
                    release();
                return ValueMoveStatus.Committed;
            }
            Dictionary<string, string> captured;
            try
            {
                captured = p.CaptureTradeSections();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                captured = null;
            }
            if (captured == null || !p.CaptureIsComplete(captured))
            {
                // the inventory (or the money) could not be captured (a fence holds, the inventory is not ready): nothing would be stored, so nothing may be released
                Debug.LogWarning($"[Persistence] A value move of '{p.Session.Name}' was refused: the character could not be captured completely.");
                SafeRun(revert, "revert of a value move");
                return ValueMoveStatus.NotCommitted;
            }
            // from here nothing else may change this character's inventory or money without the picture of the move becoming inexact (see RestoreMoveSnapshot)
            p.moveStamp = p.changeStamp;
            p.moveSerial++;
            ValueMoveResult r = ValueMove.Run(m, new[] { new SessionManager.Part { Session = p.Session, Sections = captured } }, escrowed,
                release ?? (() => { }), revert ?? (() => { }), ValueMove.DefaultDeadlineMs, unknowable);
            return r.Status;
        }

        /// <summary>
        /// The picture a value move is undone to (the inventory, and the money when asked) as it is now. Null when <paramref name="who"/> is not played from the database. <see cref="PersistenceHooks.SnapshotRefused"/> when it IS but
        /// its inventory (or money) cannot be captured now: the move must be refused, never let through unguarded (it would release its effect with nothing stored, and that record can never be saved either).
        /// </summary>
        internal static object SnapshotForMove(CombatEntity who, bool includeMoney)
        {
            PlayerPersistence p = Of(who);
            if (p == null || p.Session == null || p.CurrentPhase != Phase.Active)
                return null;
            Dictionary<string, string> all = p.CaptureTradeSections();
            if (!p.CaptureIsComplete(all))
            {
                if (!p.captureFailureLogged)
                {
                    p.captureFailureLogged = true;
                    Debug.LogError($"[Persistence] '{p.Session.Name}' cannot be captured (an inventory or wallet section is missing, too big or damaged): every drop, pickup and sale of this character is refused until it can. Nothing is lost; check the character's inventory.");
                }
                return PersistenceHooks.SnapshotRefused;
            }
            p.captureFailureLogged = false;
            var picture = new Picture { Serial = p.moveSerial };
            if (all.TryGetValue(SectionNames.Inventory, out string inventory))
                picture[SectionNames.Inventory] = inventory;
            if (includeMoney && all.TryGetValue(SectionNames.Wallet, out string wallet))
                picture[SectionNames.Wallet] = wallet;
            return picture;
        }

        /// <summary>
        /// Puts the inventory (and money) back to a <see cref="SnapshotForMove"/> picture: the move that changed them was not stored. True when it was put back. FALSE when the inventory or the money changed since the move was
        /// committed (another flow, an item used while the answer was missing): putting an older picture back would resurrect units that already left or were used (a duplicate), so nothing is done and an error is logged;
        /// the caller falls back to undoing exactly its own units or accepts the loss (never a duplicate). The result is saved with the next save.
        /// </summary>
        internal static bool RestoreMoveSnapshot(CombatEntity who, object snapshot)
        {
            PlayerPersistence p = Of(who);
            if (p == null || !(snapshot is Dictionary<string, string> picture))
                return false;
            // A move whose commit has not begun stored nothing: its picture is exact as long as it is put back at once (the stamp of an EARLIER move says nothing about this one). Once a commit began after the picture,
            // the rule is the stamp of that commit: anything that changed the inventory or the money since makes the picture inexact.
            bool committedSince = !(snapshot is Picture pic) || pic.Serial != p.moveSerial;
            if (committedSince && p.moveStamp >= 0 && p.moveStamp != p.changeStamp)
            {
                Debug.LogError($"[Persistence] '{(p.Session != null ? p.Session.Name : "?")}': a value move that was not stored cannot be put back exactly, because the inventory or the money changed since: the older picture is NOT restored (it would duplicate items). The units of the move are lost or must be compensated.");
                return false;
            }
            return p.RevertTo(picture);
        }

        /// <summary>
        /// <see cref="RestoreMoveSnapshot"/> for a caller that verified the picture is still exact by its own rule (a chest window: every item's count equals the picture's plus what the window moved). The inventory goes back
        /// to the picture; the moves committed since are not consulted.
        /// </summary>
        internal static bool RestoreVerifiedSnapshot(CombatEntity who, object snapshot)
        {
            PlayerPersistence p = Of(who);
            if (p == null || !(snapshot is Dictionary<string, string> picture))
                return false;
            return p.RevertTo(picture);
        }

        /// <summary>
        /// Puts the inventory and the money back to what the database holds. A TIME MACHINE: it also undoes every flow since the last successful save (a theft, an item put into a workshop, loot), so it must never be used
        /// to undo a value move (those undo exactly their own units, see <see cref="ValueMove.RunExchange"/> and <see cref="RestoreMoveSnapshot"/>). For an operator tool or a character that must be reloaded.
        /// </summary>
        public void RevertToStored() => RevertTo(null);

        private Dictionary<string, string> revertPicture;

        /// <summary>
        /// <see cref="RevertToStored"/>, or (with a <paramref name="picture"/> taken before a value move) back to the memory as it was before that move: the inventory and the money only, nothing else rolls back.
        /// </summary>
        private bool RevertTo(Dictionary<string, string> picture)
        {
            if (Session == null || Session.State == SessionState.Lost)
                return false;
            if (reverting)
            {
                // another revert is still running: this one waits for it and runs after it (it is never dropped: its units would be lost)
                queuedReverts.Enqueue(picture);
                return true;
            }
            if (CurrentPhase != Phase.Active)
                return false; // loading, failed or closed: a character that is not playing has nothing to put back
            reverting = true;
            if (restoring != null)
                StopCoroutine(restoring);
            revertPicture = picture;
            CurrentPhase = Phase.Restoring;
            Freeze(true);
            SetWalletLocked(true);
            restoring = StartCoroutine(RevertRoutine());
            return true;
        }

        private bool reverting;
        private readonly Queue<Dictionary<string, string>> queuedReverts = new Queue<Dictionary<string, string>>();

        private IEnumerator RevertRoutine()
        {
            Dictionary<string, string> picture = revertPicture;
            revertPicture = null;
            string inventory = picture != null ? (picture.TryGetValue(SectionNames.Inventory, out string pi) ? pi : null) : Session.SavedSection(SectionNames.Inventory);
            string wallet = picture != null ? (picture.TryGetValue(SectionNames.Wallet, out string pw) ? pw : null) : Session.SavedSection(SectionNames.Wallet);
            string error = null;
            if (inventory != null)
            {
                error = Run("clearing the items of a trade that was not stored", () => CharacterSections.ClearInventory(parts));
                if (error != null) { Fail(error); yield break; }
                yield return null; // the cleared items are gone before the stored ones are placed
                error = Run("inventory", () => CharacterSections.RestoreInventory(parts, inventory, carry));
                if (error != null) { Fail(error); yield break; }
            }
            if (wallet != null)
            {
                error = Run("money", () => CharacterSections.RestoreWallet(parts, wallet, carry));
                if (error != null) { Fail(error); yield break; }
            }
            restoring = null;
            reverting = false;
            CurrentPhase = Phase.Active;
            SetWalletLocked(false);
            Freeze(false);
            dirtyAt = -1f;
            MarkDirty(); // what was put back may differ from what is stored: saved with the next save (a revert never leaves the stored record as the only copy of the truth)
            if (queuedReverts.Count > 0)
                RevertTo(queuedReverts.Dequeue());
        }

        // ================================================================== leaving
        /// <summary>The player object is going away (disconnect, quit, kick): its final state is stored and the lease released.</summary>
        public void OnPlayerStopping()
        {
            if (CurrentPhase == Phase.Closed)
                return;
            SessionManager m = PersistenceService.Sessions;
            CloseOpenStorage();
            Unsubscribe();
            if (m != null && Session != null)
            {
                Dictionary<string, string> final = null;
                if (CurrentPhase == Phase.Active)
                    final = CaptureAll();
                // loading, failed or lost: nothing is written (a partial state must never replace the stored one)
                m.Close(Session, final);
            }
            Finish();
        }

        /// <summary>
        /// A chest window that is still open is closed BEFORE the final capture, while the session is still active: the close settles the chest (deposits are committed to the character first, withdrawals are
        /// already durable in the chest) with the ordinary value-move rules. After the session is closed that would not be possible and a deposit would have to be given up.
        /// </summary>
        private void CloseOpenStorage()
        {
            try
            {
                InventoryManager inv = parts != null ? parts.Inventory : null;
                // also when the character is no longer Active (failed, lost): the window is closed WITH the usual gate, which refuses the settlement of a character that cannot be stored and gives the deposits back
                if (inv != null && inv.IsStorageOpened)
                    inv.CloseStorage(inv.OpenedStorage);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        /// <summary>This server still holds the character for a player nobody plays any more: let it go.</summary>
        public void ForceClose()
        {
            OnPlayerStopping();
        }

        /// <summary>The database says this server no longer holds the character.</summary>
        public void OnSessionLost(string reason)
        {
            if (CurrentPhase == Phase.Closed || CurrentPhase == Phase.Failed)
                return;
            Debug.LogError($"[Persistence] '{(Session != null ? Session.Name : "?")}' was lost: {reason}");
            CurrentPhase = Phase.Failed;
            Unsubscribe();
            if (restoring != null)
                StopCoroutine(restoring);
            restoring = null;
            Freeze(true);
            if (Entity != null)
                HubWorldMessages.Send(Entity, "Your character is being played from another place (or could not be saved): you are being disconnected.", HubMessageKind.Warning);
            StartCoroutine(Kick(1.5f));
        }

        private void Finish()
        {
            CurrentPhase = Phase.Closed;
            all.Remove(this);
            if (Entity != null)
            {
                if (closedEntities.Count > 64)
                    closedEntities.RemoveWhere(e => e == null);
                closedEntities.Add(Entity); // a value move that reaches this player later is NOT stored (see WasClosed)
            }
            PersistenceService.SaveCompleted -= OnSaveCompleted;
            if (Session != null && ReferenceEquals(Session.Tag, this))
                Session.Tag = null;
        }

        private void OnDestroy()
        {
            if (CurrentPhase != Phase.Closed)
            {
                try
                {
                    OnPlayerStopping();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    Finish();
                }
            }
            all.Remove(this);
        }

        // ================================================================== controls
        private void Freeze(bool on)
        {
            if (Entity == null)
                return;
            if (!on)
            {
                // the hub world's own hold (a travel, a client that has not arrived) is not ours to release
                PlayerRealmState s = PlayerRealmState.Of(Entity);
                if (s != null && (s.InTransit || s.AwaitingArrival))
                    return;
            }
            RealmTravel.SetControls(Entity, !on);
        }

        private void SetWalletLocked(bool on)
        {
            CurrencyWallet w = parts != null ? parts.Wallet : CurrencyWallet.For(transform, false);
            if (w != null)
                w.awaitingRestore = on; // nothing is spent or earned while the saved balances are not back
        }
    }
}
#endif
