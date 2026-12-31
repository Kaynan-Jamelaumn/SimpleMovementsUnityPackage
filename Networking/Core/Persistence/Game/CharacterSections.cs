using System;
using System.Collections.Generic;
using GameNet.Persistence;
using HubWorld;
using UnityEngine;

namespace GameNet
{
    // What the database keeps of a character, section by section (each a short JSON text the database treats as opaque):
    //   profile      the character made on the creation screen (race, class, traits, look)       written at creation
    //   card         one line for the character list ("Elf · Ranger · Lv 7")
    //   progression  level, experience, points, the stat points spent, traits learned in play
    //   vitals       health, stamina, mana, hunger, thirst, rest, sanity...
    //   inventory    every item in the hotbar, the bag and the equipment slots, in its slot, with its uses and rounds, and the quick slots
    //   wallet       money (the currencies that are kept between sessions)
    //   location     the realm and the place the character was last seen
    //   knowledge    the crafting, alchemy, harvesting and agriculture journals and skills
    //   injuries     the body: every part's condition, injuries and illnesses with their treatment, missing limbs, immunities (base64 of the injury controller's own save, version byte first)
    //   runes        the rune user's soul: integrity, the absorbed runes, knowledge, spells, ability keys, the grimoire's serial (the soul's own JSON)
    //   effects      what runs on a clock: timed effects (heals, poisons, factors, speed), ability cooldowns and charges, temporary traits (TimedStateSections; rules in TimedStateRules)
    // injuries and runes were kept by side stores in the world file (InjurySaves, RuneSoulSaves); with a database they are sections of the record and the side stores are off, so a character is ONE record that travels with it.
    // Everything read from a section goes through SectionLimits first (the pure, tested shape check): the text may come from a database a compromised node wrote.
    // The capture and restore code is plain: it reads and writes through the components the game already has, and never touches a
    // thing it cannot name - what cannot be put back (an item that is gone from the Item Database) is KEPT in the section, not dropped.

    [Serializable]
    public class ProgressionData
    {
        public int version = 1;
        public int level = 1;
        public int experience;
        public int experienceToNext;
        public int skillPoints;
        public int attributePoints;
        public int statUpgradePoints;
        public int traitPoints = -1;
        public List<UpgradeData> upgrades = new List<UpgradeData>();
        public List<string> learnedTraits = new List<string>();
    }

    [Serializable]
    public class UpgradeData
    {
        public string stat = "";
        public float amount;
        public int level;
    }

    [Serializable]
    public class VitalsData
    {
        public int version = 1;
        // -1 = not captured (the component was missing)
        public float health = -1f;
        public float stamina = -1f;
        public float mana = -1f;
        public float hunger = -1f;
        public float thirst = -1f;
        public float sleep = -1f;
        public float sanity = -1f;
        public float bodyHeat = -1f;
        public float oxygen = -1f;
    }

    [Serializable]
    public class WalletEntry
    {
        public string currency = "";
        public int amount;
    }

    [Serializable]
    public class WalletData
    {
        public int version = 1;
        public List<WalletEntry> balances = new List<WalletEntry>();
        /// <summary>Balances of currencies this build does not know: kept, so they come back if the currency does.</summary>
        public List<WalletEntry> unknown = new List<WalletEntry>();
    }

    [Serializable]
    public class RuntimeItemData
    {
        public string id = "";
        public string definition = "";
    }

    [Serializable]
    public class InventoryData
    {
        public int version = 1;
        public InventorySnapshot snapshot = new InventorySnapshot();
        /// <summary>Definitions of items made at runtime (crafted) that the inventory holds, so a server that never saw them can rebuild them.</summary>
        public List<RuntimeItemData> runtime = new List<RuntimeItemData>();
        /// <summary>Stacks that could not be put back (an item no longer in the Item Database, no room): kept here and tried again at every load.</summary>
        public List<InventoryStackData> unresolved = new List<InventoryStackData>();
    }

    [Serializable]
    public class LocationData
    {
        public int version = 1;
        public string realm = "city";
        public float x;
        public float y;
        public float z;
        public float yaw;
        public int zone;
        public int worldCycle = -1;
        public long savedUnixMs;
    }

    [Serializable]
    public class KnowledgeData
    {
        public int version = 1;
        public string craft = "";
        public string alchemy = "";
        public string agriculture = "";
        public string harvesting = "";
    }

    /// <summary>What a player's save has to remember from one save to the next (what could not be restored, the traits the profile gave).</summary>
    public sealed class PersistenceCarry
    {
        /// <summary>Names of the traits the profile (class, race, creation picks) gave: they are not "learned in play" and are not saved as such.</summary>
        public HashSet<string> BaselineTraits = new HashSet<string>(StringComparer.Ordinal);
        public List<InventoryStackData> UnresolvedStacks = new List<InventoryStackData>();
        /// <summary>The saved definitions of runtime items that could not be made again (kept with the stacks that name them, for the next save).</summary>
        public List<RuntimeItemData> UnresolvedRuntime = new List<RuntimeItemData>();
        public List<WalletEntry> UnknownBalances = new List<WalletEntry>();
    }

    /// <summary>The parts of a player's object the sections read and write (found once).</summary>
    public sealed class PlayerParts
    {
        public GameObject Root;
        public CombatEntity Entity;
        public PlayerStatusController Status;
        public ExperienceManager Xp;
        public TraitManager Traits;
        public InventoryManager Inventory;
        public CurrencyWallet Wallet;
        public InjuryController Injuries;
        public RuneMagic.RuneSoul Soul;

        public static PlayerParts Of(GameObject root, CombatEntity entity)
        {
            var p = new PlayerParts { Root = root, Entity = entity };
            p.Status = root != null ? root.GetComponentInChildren<PlayerStatusController>(true) : null;
            if (p.Status != null)
            {
                p.Xp = p.Status.XPManager;
                p.Traits = p.Status.TraitManager;
            }
            p.Inventory = root != null ? root.GetComponentInChildren<InventoryManager>(true) : null;
            if (p.Inventory == null && root != null)
                p.Inventory = InventoryManager.For(root.transform);
            p.Wallet = root != null ? CurrencyWallet.For(root.transform, false) : null;
            p.Injuries = root != null ? root.GetComponentInChildren<InjuryController>(true) : null;
            p.Soul = root != null ? root.GetComponentInChildren<RuneMagic.RuneSoul>(true) : null;
            return p;
        }

        /// <summary>The player's own components exist and have started (a character can be put into them).</summary>
        public bool IsReady => Status != null && Status.IsInitialized && Xp != null && Inventory != null && Inventory.IsReadyForRestore;
    }

    /// <summary>Captures and restores the sections of a player. Server side only. Every method is defensive: a part that fails is reported and skipped, never fatal.</summary>
    public static class CharacterSections
    {
        // ------------------------------------------------------------------ what a section must look like (pure checks in GameNet.Persistence.SectionLimits)
        /// <summary>
        /// Refuses (by throwing) a section whose text is not the shape the game writes, BEFORE a parser is asked to build objects from it. The load of a section that holds items or money fails with the reason (the character is
        /// released untouched, never overwritten); the optional ones are caught by their caller and restore the default.
        /// </summary>
        internal static void Require(string section, string json)
        {
            if (!GameNet.Persistence.SectionLimits.Accepts(section, json, out string problem))
                throw new InvalidOperationException("the '" + section + "' section is not usable: " + problem);
        }

        /// <summary>
        /// The capture side of the same rule: a section this server wrote must be one it can read back. Null (the section is left as stored) when the captured text would not pass, which also keeps a non-finite number (a NaN
        /// position) from ever being stored.
        /// </summary>
        public static string Checked(string section, string json)
        {
            if (json == null)
                return null;
            if (json.Length == 0)
                return json; // "nothing to keep" (a healthy body): stored as it is, clears the section
            if (GameNet.Persistence.SectionLimits.Accepts(section, json, out string problem))
                return json;
            Debug.LogWarning($"[Persistence] The '{section}' section was not stored: {problem}");
            return null;
        }

        private static float Finite(float value, float fallback) => float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;

        // ------------------------------------------------------------------ card
        public static string Card(CharacterSave profile, int level)
        {
            string summary = profile != null ? profile.Summary() : "";
            return string.IsNullOrEmpty(summary) ? "Lv " + level : summary + "  ·  Lv " + level;
        }

        // ------------------------------------------------------------------ progression
        public static string CaptureProgression(PlayerParts p, PersistenceCarry carry)
        {
            if (p.Xp == null)
                return null;
            var d = new ProgressionData
            {
                level = p.Xp.CurrentLevel, experience = p.Xp.CurrentExperience, experienceToNext = p.Xp.ExperienceToNextLevel,
                skillPoints = p.Xp.SkillPoints, attributePoints = p.Xp.AttributePoints, statUpgradePoints = p.Xp.StatUpgradePoints,
            };
            foreach (StatUpgradeRecord r in p.Xp.UpgradeHistory)
                d.upgrades.Add(new UpgradeData { stat = r.stat ?? "", amount = r.amount, level = r.level });
            if (p.Traits != null)
            {
                d.traitPoints = p.Traits.AvailableTraitPoints;
                foreach (ActiveTraitInfo info in p.Traits.AllTraitInfos)
                {
                    if (info == null || info.trait == null || !info.isActive || info.isTemporary)
                        continue;
                    string id = CharacterCatalog.Id(info.trait);
                    if (!string.IsNullOrEmpty(id) && !carry.BaselineTraits.Contains(id) && !d.learnedTraits.Contains(id))
                        d.learnedTraits.Add(id);
                }
            }
            return JsonUtility.ToJson(d);
        }

        public static void RestoreProgression(PlayerParts p, string json, PersistenceCarry carry)
        {
            if (p.Xp == null || string.IsNullOrEmpty(json))
                return;
            Require(SectionNames.Progression, json);
            ProgressionData d = JsonUtility.FromJson<ProgressionData>(json);
            if (d == null)
                return;
            var history = new List<StatUpgradeRecord>(d.upgrades.Count);
            foreach (UpgradeData u in d.upgrades)
                history.Add(new StatUpgradeRecord { stat = u.stat, amount = u.amount, level = u.level });
            p.Xp.RestoreProgression(d.level, d.experience, d.skillPoints, d.attributePoints, d.statUpgradePoints, history);
            if (p.Traits != null)
            {
                CharacterCatalog catalog = CharacterCatalog.Instance;
                foreach (string id in d.learnedTraits)
                {
                    Trait t = catalog != null ? catalog.FindTrait(id) : null;
                    if (t == null)
                    {
                        Debug.LogWarning($"[Persistence] The trait '{id}' this character learned is not in this build's catalog: it is not applied now (it stays in the character's record).", p.Root);
                        carry.BaselineTraits.Remove(id);
                        continue;
                    }
                    if (!p.Traits.HasTrait(t))
                        p.Traits.AddTrait(t, true);
                }
                if (d.traitPoints >= 0)
                    p.Traits.SetTraitPoints(d.traitPoints);
            }
        }

        // ------------------------------------------------------------------ vitals
        public static string CaptureVitals(PlayerParts p)
        {
            if (p.Status == null)
                return null;
            var d = new VitalsData
            {
                health = Value(p.Status.HpManager), stamina = Value(p.Status.StaminaManager), mana = Value(p.Status.ManaManager),
                hunger = Value(p.Status.HungerManager), thirst = Value(p.Status.ThirstManager), sleep = Value(p.Status.SleepManager),
                sanity = Value(p.Status.SanityManager), bodyHeat = Value(p.Status.BodyHeatManager), oxygen = Value(p.Status.OxygenManager),
            };
            return JsonUtility.ToJson(d);
        }

        private static float Value(StatusManager m) => m != null ? Finite(Mathf.Round(m.CurrentValue * 10f) / 10f, -1f) : -1f;

        public static void RestoreVitals(PlayerParts p, string json)
        {
            if (p.Status == null || string.IsNullOrEmpty(json))
                return;
            Require(SectionNames.Vitals, json);
            VitalsData d = JsonUtility.FromJson<VitalsData>(json);
            if (d == null)
                return;
            Set(p.Status.StaminaManager, d.stamina);
            Set(p.Status.ManaManager, d.mana);
            Set(p.Status.HungerManager, d.hunger);
            Set(p.Status.ThirstManager, d.thirst);
            Set(p.Status.SleepManager, d.sleep);
            Set(p.Status.SanityManager, d.sanity);
            Set(p.Status.BodyHeatManager, d.bodyHeat);
            Set(p.Status.OxygenManager, d.oxygen);
            // a character that was dead when it left comes back with a little health, not at zero
            HealthManager hp = p.Status.HpManager;
            if (hp != null && d.health >= 0f)
                hp.SetCurrentValue(d.health > 0f ? d.health : Mathf.Max(1f, hp.MaxValue * 0.25f));
        }

        private static void Set(StatusManager m, float value)
        {
            if (m != null && value >= 0f)
                m.SetCurrentValue(value);
        }

        // ------------------------------------------------------------------ wallet
        public static string CaptureWallet(PlayerParts p, PersistenceCarry carry)
        {
            if (p.Wallet == null)
                return null;
            var d = new WalletData();
            foreach (CurrencyBalance b in p.Wallet.Balances)
                if (b != null && b.currency != null && b.currency.KeepBetweenSessions)
                    d.balances.Add(new WalletEntry { currency = b.currency.NetworkKey, amount = b.amount });
            foreach (WalletEntry u in carry.UnknownBalances)
                d.unknown.Add(new WalletEntry { currency = u.currency, amount = u.amount });
            return JsonUtility.ToJson(d);
        }

        public static void RestoreWallet(PlayerParts p, string json, PersistenceCarry carry)
        {
            if (p.Wallet == null || string.IsNullOrEmpty(json))
                return;
            Require(SectionNames.Wallet, json);
            WalletData d = JsonUtility.FromJson<WalletData>(json);
            if (d == null)
                return;
            carry.UnknownBalances.Clear();
            foreach (WalletEntry e in d.balances)
            {
                CurrencyDefinition c = CurrencyDefinition.FindByKey(e.currency);
                if (c == null)
                    carry.UnknownBalances.Add(e);
                else
                    p.Wallet.SetBalance(c, e.amount);
            }
            foreach (WalletEntry e in d.unknown)
            {
                CurrencyDefinition c = CurrencyDefinition.FindByKey(e.currency);
                if (c == null)
                    carry.UnknownBalances.Add(e);
                else
                    p.Wallet.SetBalance(c, e.amount);
            }
        }

        // ------------------------------------------------------------------ inventory
        public static string CaptureInventory(PlayerParts p, PersistenceCarry carry)
        {
            InventoryManager inv = p.Inventory;
            if (inv == null || !inv.IsReadyForRestore)
                return null;
            InventorySnapshot snap = inv.CaptureSnapshot(0);
            var own = new List<InventoryStackData>(snap.stacks != null ? snap.stacks.Length : 0);
            var runtimeIds = new List<string>();
            var data = new InventoryData { snapshot = snap };
            if (snap.stacks != null)
                foreach (InventoryStackData s in snap.stacks)
                {
                    // an open chest's window is the chest's, not the character's
                    if (s.area == (byte)InventoryArea.Storage)
                        continue;
                    InventoryStackData t = s;
                    t.cooldown = 0f; // shown only, changes every frame: it would make every save different
                    own.Add(t);
                    if (!string.IsNullOrEmpty(t.itemId) && ItemDatabase.IsRuntimeId(t.itemId))
                        runtimeIds.Add(t.itemId);
                }
            // The definitions of the runtime items held, and of every runtime item THEY name (what is packed in a bag, a bag in a
            // bag...), the named ones first: the restore makes them in this order.
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in ItemDatabase.RuntimeClosure(runtimeIds))
            {
                string definition = ItemDatabase.ExportRuntime(id);
                if (!string.IsNullOrEmpty(definition) && written.Add(id))
                    data.runtime.Add(new RuntimeItemData { id = id, definition = definition });
            }
            // what could not be made again last time keeps its definition until it can
            foreach (RuntimeItemData r in carry.UnresolvedRuntime)
                if (r != null && !string.IsNullOrEmpty(r.id) && written.Add(r.id))
                    data.runtime.Add(r);
            snap.stacks = own.ToArray();
            snap.storageSize = -1;
            snap.storageName = "";
            snap.ack = 0;
            foreach (InventoryStackData u in carry.UnresolvedStacks)
                data.unresolved.Add(u);
            string json = JsonUtility.ToJson(data);
            if (json.Length <= DefinitionText.PackAbove || data.runtime.Count == 0)
                return json;
            // forged things: a few of them would not fit into the record as they are
            for (int i = 0; i < data.runtime.Count; i++)
                data.runtime[i] = new RuntimeItemData { id = data.runtime[i].id, definition = DefinitionText.Pack(data.runtime[i].definition) };
            return JsonUtility.ToJson(data);
        }

        /// <summary>Empties the inventory (the starting kit a fresh player got). Wait a frame before <see cref="RestoreInventory"/>.</summary>
        public static void ClearInventory(PlayerParts p)
        {
            if (p.Inventory != null)
                p.Inventory.ClearAllForRestore();
        }

        /// <summary>
        /// How long a character was away, in real seconds: from the moment its record was last written (the time its location section
        /// carries) to <paramref name="nowMs"/>. 0 when the record says nothing (an old record) or the clock went backwards.
        /// </summary>
        public static double AwaySeconds(string locationJson, long nowMs)
        {
            if (string.IsNullOrEmpty(locationJson))
                return 0.0;
            try
            {
                LocationData d = JsonUtility.FromJson<LocationData>(locationJson);
                if (d == null || d.savedUnixMs <= 0 || nowMs <= d.savedUnixMs)
                    return 0.0;
                return (nowMs - d.savedUnixMs) / 1000.0;
            }
            catch (Exception)
            {
                return 0.0;
            }
        }

        /// <summary>
        /// Time away for the stacks that change with it (food that spoils: <see cref="IItemTimeAging"/>): each such stack is aged by
        /// what the item makes of it. Stacks of other items are left alone.
        /// </summary>
        private static void AgeAway(InventoryStackData[] stacks, double awaySeconds)
        {
            if (stacks == null || awaySeconds <= 0.0)
                return;
            for (int i = 0; i < stacks.Length; i++)
            {
                // a runtime item that keeps what changes in its own definition (food packed in a bag) is brought up to now: a new id
                if (ItemDatabase.IsRuntimeId(stacks[i].itemId))
                    stacks[i].itemId = ItemDatabase.AfterAway(stacks[i].itemId, awaySeconds);
                if (!(ItemDatabase.Item(stacks[i].itemId) is IItemTimeAging aging))
                    continue;
                var values = stacks[i].durabilities != null ? new List<int>(stacks[i].durabilities) : new List<int>();
                if (aging.AgeAway(values, Mathf.Max(1, stacks[i].count), awaySeconds))
                    stacks[i].durabilities = values.ToArray();
            }
        }

        /// <summary>
        /// Puts a saved inventory back, slot by slot, into an EMPTY inventory (<see cref="ClearInventory"/>). Anything that cannot be
        /// placed is kept for the next save. <paramref name="awaySeconds"/> is the time the character was away (see
        /// <see cref="AwaySeconds"/>): food in the stacks spoils by the share of it the settings count. Leave it 0 when the picture
        /// is recent (the undo of a trade).
        /// </summary>
        public static void RestoreInventory(PlayerParts p, string json, PersistenceCarry carry, double awaySeconds = 0.0)
        {
            InventoryManager inv = p.Inventory;
            if (inv == null || string.IsNullOrEmpty(json))
                return;
            Require(SectionNames.Inventory, json);
            InventoryData d = JsonUtility.FromJson<InventoryData>(json);
            if (d == null || d.snapshot == null)
                return;
            // in the saved order: the items a definition names come before it
            var unmade = new List<RuntimeItemData>();
            int room = DefinitionText.MostOfAll;
            foreach (RuntimeItemData r in d.runtime)
                if (r != null && !string.IsNullOrEmpty(r.id) && ItemDatabase.Item(r.id) == null && ItemDatabase.ImportRuntime(r.id, DefinitionText.Unpack(r.definition, ref room) ?? "") == null)
                    unmade.Add(r);

            // what could not be restored last time is tried again, in whatever slot has room
            var stacks = new List<InventoryStackData>(d.snapshot.stacks ?? new InventoryStackData[0]);
            foreach (InventoryStackData u in d.unresolved)
                stacks.Add(u);
            d.snapshot.stacks = stacks.ToArray();
            AgeAway(d.snapshot.stacks, awaySeconds);

            var notPlaced = new List<InventoryStackData>();
            inv.RestoreFromSnapshot(d.snapshot, notPlaced);
            carry.UnresolvedStacks = notPlaced;
            carry.UnresolvedRuntime = unmade;
            if (notPlaced.Count > 0)
                Debug.LogWarning($"[Persistence] {notPlaced.Count} stack(s) of the saved inventory could not be put back (item not in the Item Database, or no room); they stay in the character's record.", p.Root);
        }

        // ------------------------------------------------------------------ location
        public static string CaptureLocation(PlayerParts p, long nowMs)
        {
            if (p.Entity == null)
                return null;
            GameObject mover = PlayerLocator.MovableRoot(p.Entity);
            Vector3 at = mover != null ? mover.transform.position : p.Entity.Position;
            PlayerRealmState state = PlayerRealmState.Of(p.Entity);
            var d = new LocationData
            {
                realm = RealmName(state != null ? state.Realm : RealmKind.City), x = Finite(at.x, 0f), y = Finite(at.y, 0f), z = Finite(at.z, 0f),
                yaw = Finite(mover != null ? mover.transform.eulerAngles.y : 0f, 0f), zone = state != null ? state.Zone.index : 0,
                worldCycle = state != null ? state.WorldCycle : -1, savedUnixMs = nowMs,
            };
            return JsonUtility.ToJson(d);
        }

        /// <summary>
        /// Where a character wakes up: back where it left the city if it was in the city and there is ground there; otherwise at the
        /// city's spawn point (the world and the dungeons it left do not exist any more: the world is a new one every cycle and a run
        /// ends with its server). Returns a note for the player, or null.
        /// </summary>
        public static string RestoreLocation(PlayerParts p, string json)
        {
            if (p.Entity == null || string.IsNullOrEmpty(json))
                return null;
            Require(SectionNames.Location, json);
            LocationData d = JsonUtility.FromJson<LocationData>(json);
            if (d == null)
                return null;
            if (d.realm != "city")
                return "You were out of the city when you left: you wake up in the city.";
            RealmScene city = RealmScene.Find(RealmKind.City);
            if (city == null)
                return null;
            var at = new Vector3(d.x, d.y, d.z);
            if (!RealmTravel.TryFindGroundIn(at, city.Scene, out float height))
                return null;
            RealmTravel.Place(p.Entity, new Pose(new Vector3(at.x, height + 0.15f, at.z), Quaternion.Euler(0f, d.yaw, 0f)));
            return null;
        }

        public static string RealmName(RealmKind realm)
        {
            switch (realm)
            {
                case RealmKind.World: return "world";
                case RealmKind.Dungeon: return "dungeon";
                case RealmKind.Transit: return "transit";
                default: return "city";
            }
        }

        // ------------------------------------------------------------------ injuries
        /// <summary>The "injuries" section: <c>""</c> = healthy (clears what was stored), null = leave the stored section as it is (see <see cref="InjurySaves.CaptureForRecord"/>).</summary>
        public static string CaptureInjuries(PlayerParts p)
        {
            return p.Injuries != null ? InjurySaves.CaptureForRecord(p.Injuries) : null;
        }

        /// <summary>Puts the stored injuries back. A section that cannot be used restores the default (healthy) instead of failing the login: injuries are not worth refusing a character for.</summary>
        public static void RestoreInjuries(PlayerParts p, string text)
        {
            if (p.Injuries != null)
                InjurySaves.RestoreFromRecord(p.Injuries, text);
        }

        // ------------------------------------------------------------------ runes
        /// <summary>The "runes" section: the soul's state as JSON; null when this player has no soul worth keeping (the stored section is left as it is).</summary>
        public static string CaptureRunes(PlayerParts p)
        {
            return p.Soul != null ? RuneMagic.RuneSoulSaves.CaptureForRecord(p.Soul) : null;
        }

        /// <summary>
        /// Puts the stored soul back (always called, with null for a new character, so that the soul knows it is back: its grimoire is not given before that). A section that cannot be used restores a fresh soul instead of
        /// failing the login.
        /// </summary>
        public static void RestoreRunes(PlayerParts p, string json)
        {
            if (p.Soul != null)
                RuneMagic.RuneSoulSaves.RestoreFromRecord(p.Soul, json);
        }

        // ------------------------------------------------------------------ knowledge
        public static string CaptureKnowledge(PlayerParts p)
        {
            if (p.Root == null)
                return null;
            var d = new KnowledgeData();
            CraftKnowledge craft = p.Root.GetComponentInChildren<CraftKnowledge>(true);
            if (craft != null) d.craft = Safe(craft.Export);
            AlchemyKnowledge alchemy = p.Root.GetComponentInChildren<AlchemyKnowledge>(true);
            if (alchemy != null) d.alchemy = Safe(alchemy.Export);
            AgriKnowledge agriculture = p.Root.GetComponentInChildren<AgriKnowledge>(true);
            if (agriculture != null) d.agriculture = Safe(agriculture.Export);
            HarvestKnowledge harvesting = p.Root.GetComponentInChildren<HarvestKnowledge>(true);
            if (harvesting != null) d.harvesting = Safe(harvesting.Export);
            return JsonUtility.ToJson(d);
        }

        public static void RestoreKnowledge(PlayerParts p, string json)
        {
            if (p.Root == null || string.IsNullOrEmpty(json))
                return;
            Require(SectionNames.Knowledge, json);
            KnowledgeData d = JsonUtility.FromJson<KnowledgeData>(json);
            if (d == null)
                return;
            if (!string.IsNullOrEmpty(d.craft)) { CraftKnowledge k = CraftKnowledge.For(p.Root.transform); if (k != null) k.Import(d.craft); }
            if (!string.IsNullOrEmpty(d.alchemy)) { AlchemyKnowledge k = AlchemyKnowledge.For(p.Root.transform); if (k != null) k.Import(d.alchemy); }
            if (!string.IsNullOrEmpty(d.agriculture)) { AgriKnowledge k = AgriKnowledge.For(p.Root.transform); if (k != null) k.Import(d.agriculture); }
            if (!string.IsNullOrEmpty(d.harvesting)) { HarvestKnowledge k = HarvestKnowledge.For(p.Root.transform); if (k != null) k.Import(d.harvesting); }
        }

        private static string Safe(Func<string> export)
        {
            try
            {
                return export() ?? "";
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Persistence] A journal could not be read: " + e.Message);
                return "";
            }
        }
    }
}
