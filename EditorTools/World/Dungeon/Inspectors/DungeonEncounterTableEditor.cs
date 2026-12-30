#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Inspector of an encounter table: the mobs of a dungeon with pictures (see <see cref="DungeonMobList"/>).</summary>
    [CustomEditor(typeof(DungeonEncounterTable))]
    public sealed class DungeonEncounterTableEditor : Editor
    {
        private DungeonMobList list;
        private UsedBy users;

        private void OnEnable()
        {
            list = new DungeonMobList(Repaint);
            users = new UsedBy(target, p => p.population != null ? p.population.encounters : null, (p, t) => (p.population ??= new PopulationSettings()).encounters = (DungeonEncounterTable)t);
        }

        private void OnDisable() => list?.Dispose();

        public override void OnInspectorGUI()
        {
            list.Set((DungeonEncounterTable)target, users.First);
            list.DrawStacked();
            users.Draw();
        }
    }

    /// <summary>The mobs of a dungeon: which there are, how many stand together, where, and which are bosses.</summary>
    internal sealed class DungeonMobList : EntryView
    {
        private static readonly Color BossColor = new Color(0.72f, 0.2f, 0.2f);

        private readonly PropTurntable turntable = new PropTurntable();
        private DungeonEncounterTable table;
        private DungeonProfile profile;

        public DungeonMobList(Action repaint) : base(repaint)
        {
        }

        public override void Dispose()
        {
            base.Dispose();
            turntable.Dispose();
        }

        /// <summary>The table to show; <paramref name="of"/> is a dungeon that uses it (null = none is known).</summary>
        public void Set(DungeonEncounterTable t, DungeonProfile of)
        {
            table = t;
            profile = of;
            if (t != null && t.entries == null)
                t.entries = new List<EncounterEntry>();
            SetOwner(t, "entries");
        }

        private PropLook Look => profile != null ? PropLook.Of(DungeonTypes.Of(profile), profile.theme) : PropLook.Of(DungeonType.Classic, null);

        // ------------------------------------------------------------------ lines

        protected override IList Entries => table != null ? table.entries : null;

        private static bool IsOn(EncounterEntry e) => e.enabled && e.weight > 0f;

        /// <summary>Its share: a boss's among the bosses, a mob's among the others.</summary>
        private float Share(EncounterEntry e)
        {
            float sum = 0f;
            foreach (EncounterEntry o in table.entries)
                if (o != null && IsOn(o) && o.boss == e.boss)
                    sum += o.weight;
            return sum > 0f && IsOn(e) ? e.weight / sum : 0f;
        }

        protected override EntryRow RowOf(int index)
        {
            EncounterEntry e = table.entries[index];
            float share = Share(e);
            var row = new EntryRow
            {
                Name = e.name,
                Sentence = DungeonWords.Sentence(e),
                Picture = e.prefab != null ? PropPictures.Of(e.prefab) : PropPictures.Of(e.placeholder, 0, Look),
                Strip = e.boss ? BossColor : Color.clear,
                On = IsOn(e),
                Mark = e.boss ? "boss" : e.tier > 0 ? $"tier {e.tier}" : null,
                MarkTip = e.boss ? "Only in boss rooms." : "Its drops are rolled for this tier, and your own code may read it (Dungeon Spawned).",
                MarkColor = e.boss ? BossColor : DungeonLootList.TierColor(e.tier),
                Bar = share,
                BarText = SMEditorGUI.Percent(share),
                BarTip = e.boss ? "Its share of the bosses." : "Its share of the groups, where all of them may be.",
                BarColor = SMEditorGUI.Accent,
                Problem = IsOn(e) ? ProblemOf(e) : null,
            };
            ShowCount(ref row, e.name);
            return row;
        }

        protected override string NameOf(object entry) => ((EncounterEntry)entry).name;

        protected override void Rename(object entry, string name) => ((EncounterEntry)entry).name = name;

        protected override void Switch(object entry, bool on)
        {
            var e = (EncounterEntry)entry;
            e.enabled = on;
            if (on && e.weight <= 0f)
                e.weight = 1f;
        }

        protected override string Nothing => "No mobs yet: the dungeon is empty.\nDrop your mob prefabs here.";
        protected override string Tip => "Adds a mob.";

        protected override string Summary
        {
            get
            {
                int bosses = table.entries.Count(e => e != null && e.boss && IsOn(e)), mobs = table.entries.Count(e => e != null && !e.boss && IsOn(e)), off = table.entries.Count - bosses - mobs;
                return $"{mobs} mob{(mobs == 1 ? "" : "s")}, {bosses} boss{(bosses == 1 ? "" : "es")}" + (off > 0 ? $", {off} off" : "");
            }
        }

        protected override void DrawNotes()
        {
            if (table.entries.Count == 0)
                return;
            if (!table.entries.Exists(e => e != null && e.boss && IsOn(e)))
                SMEditorGUI.Note("No boss: the boss room stays empty. Tick Boss for one of them.", MessageType.Warning);
            if (!table.entries.Exists(e => e != null && !e.boss && IsOn(e)))
                SMEditorGUI.Note("Only bosses: there are no mobs in the other rooms.", MessageType.Warning);
        }

        // ------------------------------------------------------------------ what is known about a prefab

        private static float HealthOf(GameObject prefab)
        {
            var health = prefab != null ? prefab.GetComponentInChildren<HealthManager>(true) : null;
            return health != null ? health.MaxValue : 0f;
        }

        private static string ProblemOf(EncounterEntry e) =>
            e.prefab != null && e.prefab.GetComponentInChildren<NavMeshAgent>(true) == null ? "It has no Nav Mesh Agent: it is placed, but can't walk." : null;

        private static string About(EncounterEntry e)
        {
            if (e.prefab == null)
                return "A stand-in made of simple shapes, until you choose a prefab.";
            float health = HealthOf(e.prefab);
            var mob = e.prefab.GetComponentInChildren<Mob>(true);
            return "Your prefab" + (health > 0f ? $", {health:0} health" : "") + (mob != null && mob.ProfileAsset != null ? $", behaves like '{mob.ProfileAsset.name}'" : "") + ".";
        }

        private static readonly string[] BossWords = { "boss", "king", "queen", "lord", "dragon", "titan", "overlord", "warlord", "archlich", "demon", "colossus" };
        private static readonly string[] PackWords = { "rat", "bat", "wolf", "spider", "goblin", "kobold", "imp", "slime", "swarm", "hound", "dog", "zombie", "skeleton", "bandit", "crab", "bug", "beetle" };

        /// <summary>An entry for a mob prefab: a boss or a pack animal by its name, its cost by its health.</summary>
        public static EncounterEntry For(GameObject prefab)
        {
            List<string> words = PropGuess.WordsOf(prefab.name);
            var mob = prefab.GetComponentInChildren<Mob>(true);
            if (mob != null && mob.ProfileAsset != null)
                words.AddRange(PropGuess.WordsOf(mob.ProfileAsset.name));
            bool boss = words.Exists(w => Array.IndexOf(BossWords, w) >= 0), pack = !boss && words.Exists(w => Array.IndexOf(PackWords, w) >= 0);
            string name = PropGuess.NameOf(prefab.name);
            if (name.StartsWith("Mob ", StringComparison.OrdinalIgnoreCase) && name.Length > 5)
                name = name.Substring(4);
            var e = new EncounterEntry { name = name, prefab = prefab, boss = boss, packSize = pack ? new IntRange(2, 4) : new IntRange(1, 1) };
            if (boss)
                e.placeholder = DungeonPrimitive.PlaceholderBoss;
            e.cost = CostOf(prefab, out int tier);
            e.tier = boss ? Mathf.Max(2, tier) : tier;
            if (boss)
                e.clearance = 2f;
            return e;
        }

        /// <summary>Its points by its health: a mob with 100 is worth 1.</summary>
        private static int CostOf(GameObject prefab, out int tier)
        {
            int cost = Mathf.Clamp(Mathf.RoundToInt(HealthOf(prefab) / 100f), 1, 12);
            tier = cost >= 7 ? 2 : cost >= 3 ? 1 : 0;
            return cost;
        }

        // ------------------------------------------------------------------ the chosen one

        private static readonly DungeonPrimitive[] StandIns = { DungeonPrimitive.PlaceholderMob, DungeonPrimitive.PlaceholderBoss };
        private static readonly string[] standInNames = { "Stand-In: Mob", "Stand-In: Boss" };

        protected override void DrawEntry(SerializedProperty p, int index)
        {
            EncounterEntry e = table.entries[index];
            SerializedProperty prefab = p.FindPropertyRelative("prefab"), model = p.FindPropertyRelative("placeholder"), boss = p.FindPropertyRelative("boss");
            bool isBoss = boss.boolValue;   // (as it was in the layout pass)
            Portrait(turntable, e.prefab, e.placeholder, Look, p.FindPropertyRelative("name"), About(e), r =>
            {
                if (e.prefab == null)
                {
                    int now = Mathf.Max(0, Array.IndexOf(StandIns, (DungeonPrimitive)model.intValue)), next = EditorGUI.Popup(r, now, standInNames);
                    if (next != now)
                        model.intValue = (int)StandIns[next];
                }
                else if (GUI.Button(r, SMEditorGUI.Text("Cost From Health", "Sets its cost and its tier by the health of the prefab: 100 = 1 point."), EditorStyles.miniButton))
                {
                    p.FindPropertyRelative("cost").intValue = CostOf(e.prefab, out int tier);
                    p.FindPropertyRelative("tier").intValue = isBoss ? Mathf.Max(2, tier) : tier;
                }
            });
            EditorGUILayout.ObjectField(prefab, new GUIContent("Prefab", SMEditorGUI.TooltipOf(prefab)));
            string wrong = ProblemOf(e);
            if (wrong != null)
                SMEditorGUI.Note(wrong, MessageType.Warning);
            EditorGUILayout.PropertyField(boss, new GUIContent("Boss"));

            if (SMEditorGUI.Section("Mob.HowOften", isBoss ? "How Often" : "How Often, How Many", IsOn(e) ? $"{SMEditorGUI.Percent(Share(e))} of the {(isBoss ? "bosses" : "groups")}" : "never"))
            {
                SerializedProperty weight = p.FindPropertyRelative("weight"), tier = p.FindPropertyRelative("tier"), cost = p.FindPropertyRelative("cost"), spread = p.FindPropertyRelative("packRadius");
                var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Weight", SMEditorGUI.TooltipOf(weight))));
                SMEditorGUI.Number(row.Left(46f, 8f), weight, SMEditorGUI.TooltipOf(weight));
                SMEditorGUI.Bar(SMEditorGUI.Middle(row.rest, 14f), Share(e), SMEditorGUI.Percent(Share(e)), null, isBoss ? "Its share of the bosses." : "Its share of the groups, where all of them may be.");
                if (!isBoss)
                {
                    DungeonFields.Range(p.FindPropertyRelative("packSize"), "Together", "How many stand in a group.", null, 1);
                    float cell = profile != null ? profile.cellSize : 1.5f;
                    using (new EditorGUI.DisabledScope(e.packSize.max <= 1 && e.packSize.min <= 1))
                    {
                        row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Apart", SMEditorGUI.TooltipOf(spread))));
                        SMEditorGUI.Number(row.Left(46f, 8f), spread, SMEditorGUI.TooltipOf(spread));
                        GUI.Label(row.rest, $"cells = up to {e.packRadius * cell:0.#} m", SMEditorGUI.MutedLine);
                    }
                    row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Cost", SMEditorGUI.TooltipOf(cost))));
                    SMEditorGUI.Whole(row.Left(46f, 8f), cost, 1, SMEditorGUI.TooltipOf(cost));
                    GUI.Label(row.rest, "points of a room's budget", SMEditorGUI.MutedLine);
                    SMEditorGUI.Explain(MobAmounts.Budget(profile, cost.intValue));
                }
                row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Tier", SMEditorGUI.TooltipOf(tier))));
                SMEditorGUI.Whole(row.Left(46f, 8f), tier, 0, SMEditorGUI.TooltipOf(tier));
                GUI.Label(row.rest, tier.intValue == 0 ? "ordinary drops" : "better drops", SMEditorGUI.MutedLine);
            }
            if (SMEditorGUI.Section("Mob.Where", "Where"))
            {
                if (!isBoss)
                    DungeonFields.Rooms(p.FindPropertyRelative("roles"), null, "Any room");
                DungeonFields.Zones(p.FindPropertyRelative("styles"));
                DungeonFields.Floors(p.FindPropertyRelative("minFloor"), p.FindPropertyRelative("maxFloor"));
                DungeonFields.Progress(p.FindPropertyRelative("progress"));
                if (!isBoss)
                {
                    SerializedProperty clear = p.FindPropertyRelative("clearance");
                    var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("From The Walls", SMEditorGUI.TooltipOf(clear))));
                    SMEditorGUI.Number(row.Left(46f, 8f), clear, SMEditorGUI.TooltipOf(clear));
                    GUI.Label(row.rest, "cells", SMEditorGUI.MutedLine);
                }
            }
        }

        // ------------------------------------------------------------------ menus

        protected override void Drop(List<GameObject> prefabs) => Later(() => AddPrefabs(prefabs));

        private void AddPrefabs(List<GameObject> prefabs)
        {
            var more = new List<object>();
            foreach (GameObject g in prefabs)
            {
                EncounterEntry e = For(g);
                e.name = Free(e.name);
                more.Add(e);
            }
            AddEntries(more.ToArray());
        }

        private static List<EncounterEntry> BuiltIn() => DungeonDefaults.PlaceholderEncounters().Select(i => new EncounterEntry
        {
            name = i.Name.Replace("Placeholder ", ""), placeholder = i.Placeholder, boss = i.Boss, weight = i.Weight, cost = i.Cost, packSize = i.PackSize, packRadius = i.PackRadius, minFloor = i.MinFloor, maxFloor = i.MaxFloor,
            progress = i.Progress, styles = i.Styles, clearance = i.Clearance, tier = i.Tier,
        }).ToList();

        protected override void Add(GenericMenu menu, Rect under)
        {
            List<GameObject> chosen = SMEditorGUI.AssetsOf<GameObject>(Selection.objects, EditorUtility.IsPersistent);
            Item(menu, chosen.Count > 1 ? $"The {chosen.Count} Selected Prefabs" : "The Selected Prefab", chosen.Count > 0, () => AddPrefabs(chosen));
            List<SpawnableMob> world = WorldMobs();
            Item(menu, world.Count > 0 ? $"The Mobs Of The Open World ({world.Count})" : "The Mobs Of The Open World (No Endless Terrain In The Scene)", world.Count > 0, () =>
                AddEntries(world.Where(m => !table.entries.Exists(e => e != null && e.prefab == m.mobPrefab)).Select(m => (object)SpawnableMobImport.ToEncounter(m, profile != null ? profile.cellSize : 1.5f)).ToArray()));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Stand-Ins (Mob, Brute, Boss)"), false, () =>
            {
                List<EncounterEntry> more = BuiltIn();
                more.ForEach(e => e.name = Free(e.name));
                AddEntries(more.Cast<object>().ToArray());
            });
            menu.AddItem(new GUIContent("An Empty Entry"), false, () => AddEntries(new EncounterEntry { name = Free("Mob") }));
        }

        /// <summary>The mobs of the world in the open scene (read through serialization: the world's code needs no change for it).</summary>
        private static List<SpawnableMob> WorldMobs()
        {
            var mobs = new List<SpawnableMob>();
            var terrain = Object.FindAnyObjectByType<EndlessTerrain>();
            SerializedProperty list = terrain != null ? new SerializedObject(terrain).FindProperty("mobSettings.prefabs") : null;
            for (int i = 0; list != null && list.isArray && i < list.arraySize; i++)
            {
                SerializedProperty e = list.GetArrayElementAtIndex(i), p;
                var mob = new SpawnableMob { mobPrefab = e.FindPropertyRelative("mobPrefab")?.objectReferenceValue as GameObject };
                if (mob.mobPrefab == null)
                    continue;
                if ((p = e.FindPropertyRelative("spawnWeight")) != null)
                    mob.spawnWeight = p.floatValue;
                if ((p = e.FindPropertyRelative("rarityLevel")) != null)
                    mob.rarityLevel = p.intValue;
                if ((p = e.FindPropertyRelative("isPackAnimal")) != null)
                    mob.isPackAnimal = p.boolValue;
                if ((p = e.FindPropertyRelative("preferredPackSize")) != null)
                    mob.preferredPackSize = p.intValue;
                if ((p = e.FindPropertyRelative("packSpreadRadius")) != null)
                    mob.packSpreadRadius = p.floatValue;
                mobs.Add(mob);
            }
            return mobs;
        }

        protected override void Tools(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Try It: Count Them In 12 Dungeons"), false, Try);
            menu.AddSeparator("");
            Item(menu, "Set All Costs From Health", table.entries.Exists(e => e != null && HealthOf(e.prefab) > 0f), () => Change("Costs from health", () =>
            {
                foreach (EncounterEntry e in table.entries)
                    if (e != null && HealthOf(e.prefab) > 0f)
                    {
                        e.cost = CostOf(e.prefab, out int tier);
                        e.tier = e.boss ? Mathf.Max(2, tier) : tier;
                    }
            }));
            menu.AddItem(new GUIContent("Sort/By Name"), false, () => Change("Sort", () => table.entries = table.entries.OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).ToList()));
            menu.AddItem(new GUIContent("Sort/By Cost, Bosses Last"), false, () => Change("Sort", () => table.entries = table.entries.OrderBy(e => e.boss).ThenBy(e => e.cost).ToList()));
            menu.AddItem(new GUIContent("Sort/By Weight"), false, () => Change("Sort", () => table.entries = table.entries.OrderBy(e => e.boss).ThenByDescending(e => IsOn(e) ? e.weight : -1f).ToList()));
        }

        // ------------------------------------------------------------------ trying

        protected override DungeonProfile ToTry(out bool madeForIt)
        {
            madeForIt = profile == null || profile.population == null || profile.population.encounters != table;
            if (!madeForIt)
                return profile;
            var made = ScriptableObject.CreateInstance<DungeonProfile>();
            made.population.encounters = table;
            return made;
        }

        protected override void Find(DungeonLayout layout, CompiledProfile compiled, Action<string> found)
        {
            foreach (Placement p in layout.Placements)
                if (p.Table == PlacementTable.Encounters && p.Entry >= 0 && p.Entry < compiled.Encounters.Count)
                    found(compiled.Encounters[p.Entry].Name);
        }
    }

    /// <summary>How many mobs a dungeon has: the numbers of its profile, in rows.</summary>
    internal static class MobAmounts
    {
        /// <summary>Draws them; the caller applies the changes.</summary>
        public static void Draw(SerializedObject profile)
        {
            var of = (DungeonProfile)profile.targetObject;
            SerializedProperty p = profile.FindProperty("population");
            SerializedProperty density = p.FindPropertyRelative("encounterDensity"), deeper = profile.FindProperty("difficultyPerFloor");
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("How Many", SMEditorGUI.TooltipOf(density))));
            SMEditorGUI.Number(row.Left(46f, 8f), density, SMEditorGUI.TooltipOf(density));
            GUI.Label(row.rest, "points in 100 cells of room", SMEditorGUI.MutedLine);
            SMEditorGUI.Explain(Budget(of, 1));
            row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Harder Each Floor", SMEditorGUI.TooltipOf(deeper))));
            SMEditorGUI.Part(row.Left(46f, 8f), deeper, SMEditorGUI.TooltipOf(deeper));
            GUI.Label(row.rest, "more than the floor above", SMEditorGUI.MutedLine);
            DungeonFields.Chance(p.FindPropertyRelative("corridorEncounterChance"), "In Long Corridors");
            Metres(p.FindPropertyRelative("safeRadius"), "Safe Entrance", of.cellSize);
            Metres(p.FindPropertyRelative("packSpacing"), "Between Groups", of.cellSize);
            Metres(p.FindPropertyRelative("mobFurnitureClearance"), "From Furniture", of.cellSize);
        }

        private static void Metres(SerializedProperty p, string label, float cell)
        {
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, SMEditorGUI.TooltipOf(p))));
            SMEditorGUI.Number(row.Left(46f, 8f), p, SMEditorGUI.TooltipOf(p));
            GUI.Label(row.rest, $"cells = {p.floatValue * cell:0.#} m", SMEditorGUI.MutedLine);
        }

        /// <summary>"A room of 12 × 12 m has 1.1 points at the entrance and 2.6 at the end" - and how many of these that makes.</summary>
        public static string Budget(DungeonProfile profile, int cost)
        {
            float cell = profile != null ? profile.cellSize : 1.5f, density = profile != null && profile.population != null ? profile.population.encounterDensity : new PopulationSettings().encounterDensity;
            float deeper = profile != null ? profile.difficultyPerFloor * Mathf.Max(0, (profile.floorCount.x + profile.floorCount.y) / 2 - 1) : 0.3f;
            float points = density * (144f / (cell * cell)) / 100f;
            float first = points * 0.75f, last = points * (1f + deeper) * 1.25f;
            string of = cost <= 1 ? $"{first:0.#} mobs of 1 point near the entrance, {last:0.#} near the exit" : $"{first / cost:0.#} of these near the entrance, {last / cost:0.#} near the exit";
            return $"A room of 12 × 12 m has {of}. An arena has twice as many.";
        }
    }
}
#endif
