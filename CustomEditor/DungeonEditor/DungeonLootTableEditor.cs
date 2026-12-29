#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Inspector of a loot table: the chests, urns and crates of a dungeon with pictures (see <see cref="DungeonLootList"/>).</summary>
    [CustomEditor(typeof(DungeonLootTable))]
    public sealed class DungeonLootTableEditor : Editor
    {
        private DungeonLootList list;
        private UsedBy users;

        private void OnEnable()
        {
            list = new DungeonLootList(Repaint);
            users = new UsedBy(target, p => p.population != null ? p.population.loot : null, (p, t) => (p.population ??= new PopulationSettings()).loot = (DungeonLootTable)t);
        }

        private void OnDisable() => list?.Dispose();

        public override void OnInspectorGUI()
        {
            list.Set((DungeonLootTable)target, users.First);
            list.DrawStacked();
            users.Draw();
        }
    }

    /// <summary>What players can open or break for loot: what it looks like, what comes out, how often and where it stands.</summary>
    internal sealed class DungeonLootList : EntryView
    {
        private readonly PropTurntable turntable = new PropTurntable();
        private DungeonLootTable table;
        private DungeonProfile profile;

        public DungeonLootList(Action repaint) : base(repaint)
        {
        }

        public override void Dispose()
        {
            base.Dispose();
            turntable.Dispose();
        }

        /// <summary>The table to show; <paramref name="of"/> is a dungeon that uses it (null = none is known).</summary>
        public void Set(DungeonLootTable t, DungeonProfile of)
        {
            table = t;
            profile = of;
            if (t != null && t.entries == null)
                t.entries = new List<LootEntry>();
            SetOwner(t, "entries");
        }

        private PropLook Look => profile != null ? PropLook.Of(DungeonTypes.Of(profile), profile.theme) : PropLook.Of(DungeonType.Classic, null);

        // ------------------------------------------------------------------ lines

        protected override IList Entries => table != null ? table.entries : null;

        private static bool IsOn(LootEntry e) => e.enabled && e.weight > 0f;

        private float Share(LootEntry e)
        {
            float sum = 0f;
            foreach (LootEntry o in table.entries)
                if (o != null && IsOn(o))
                    sum += o.weight;
            return sum > 0f && IsOn(e) ? e.weight / sum : 0f;
        }

        /// <summary>The colour of a tier: grey, bronze, silver, gold, blue.</summary>
        internal static Color TierColor(int tier) => tier <= 0 ? new Color(0.42f, 0.42f, 0.42f) : tier == 1 ? new Color(0.62f, 0.42f, 0.24f) : tier == 2 ? new Color(0.5f, 0.56f, 0.64f) : tier == 3 ? new Color(0.72f, 0.56f, 0.16f) : new Color(0.28f, 0.5f, 0.78f);

        protected override EntryRow RowOf(int index)
        {
            LootEntry e = table.entries[index];
            float share = Share(e);
            var row = new EntryRow
            {
                Name = e.name,
                Sentence = DungeonWords.Sentence(e),
                Picture = e.prefab != null ? PropPictures.Of(e.prefab) : PropPictures.Of(e.placeholder, 0, Look),
                On = IsOn(e),
                Mark = e.tier > 0 ? $"tier {e.tier}" : null,
                MarkTip = WhereTier(e.tier),
                MarkColor = TierColor(e.tier),
                Bar = share,
                BarText = SMEditorGUI.Percent(share),
                BarTip = "Its share, where all of them may be.",
                BarColor = SMEditorGUI.Accent,
                Problem = IsOn(e) ? ProblemOf(e) : null,
            };
            ShowCount(ref row, e.name);
            return row;
        }

        protected override string NameOf(object entry) => ((LootEntry)entry).name;

        protected override void Rename(object entry, string name) => ((LootEntry)entry).name = name;

        protected override void Switch(object entry, bool on)
        {
            var e = (LootEntry)entry;
            e.enabled = on;
            if (on && e.weight <= 0f)
                e.weight = 1f;
        }

        protected override string Nothing => "Nothing to loot: only what stands in the props.\nAdd chests with the button below, or drop prefabs here.";
        protected override string Tip => "Adds a chest, an urn, a crate...";

        protected override string Summary
        {
            get
            {
                int on = table.entries.Count(e => e != null && IsOn(e));
                return on == table.entries.Count ? $"{on} kinds" : $"{on} of {table.entries.Count} in use";
            }
        }

        protected override void DrawNotes()
        {
            List<LootEntry> used = table.entries.Where(e => e != null && IsOn(e)).ToList();
            if (used.Count > 0 && used.TrueForAll(e => e.tier > 0))
                SMEditorGUI.Note("Ordinary rooms near the entrance get nothing: there is no kind of tier 0.", MessageType.Info);
        }

        // ------------------------------------------------------------------ what it does

        /// <summary>The built-in models with something in them.</summary>
        private static readonly DungeonPrimitive[] Containers = { DungeonPrimitive.Chest, DungeonPrimitive.Urn, DungeonPrimitive.Barrel, DungeonPrimitive.Crate, DungeonPrimitive.WineBarrel };

        private static bool Opens(LootEntry e) => e.prefab != null && e.prefab.GetComponentInChildren<DungeonChest>(true) != null || (e.prefab == null || Given(e)) && e.placeholder == DungeonPrimitive.Chest;
        private static bool Breaks(LootEntry e) => e.prefab != null && e.prefab.GetComponentInChildren<DungeonBreakable>(true) != null || (e.prefab == null || Given(e)) && e.placeholder != DungeonPrimitive.Chest && Array.IndexOf(Containers, e.placeholder) >= 0;

        /// <summary>Does its prefab get what its model does?</summary>
        private static bool Given(LootEntry e) => e.addMechanics && e.prefab != null && e.prefab.GetComponentInChildren<DungeonInteractable>(true) == null && e.prefab.GetComponentInChildren<DungeonBreakable>(true) == null;

        private static string About(LootEntry e)
        {
            if (Opens(e))
                return (e.prefab == null ? "" : Given(e) ? "Your prefab, made a chest. " : "Your prefab, with a Dungeon Chest. ") + "Opens when a player uses it.";
            if (Breaks(e))
                return (e.prefab == null ? "" : Given(e) ? "Your prefab, made to break. " : "Your prefab, with a Dungeon Breakable. ") + "Breaks when it is hit or kicked.";
            if (e.prefab != null)
                return "Your prefab, as it is: it has neither a Dungeon Chest nor a Dungeon Breakable. Right for something to pick up.";
            return "This model can't be opened or broken.";
        }

        private static ItemDropTable Usual(LootEntry e) => Opens(e) ? ItemDropManager.Instance.chestTable : ItemDropManager.Instance.breakableTable;

        private static string ProblemOf(LootEntry e)
        {
            bool works = Opens(e) || Breaks(e);
            if (!works)
                return e.prefab == null ? "Nothing comes out of it: this model can't be opened or broken." : null;
            ItemDropTable t = e.dropTable != null ? e.dropTable : Usual(e);
            if (t == null)
                return e.prefab != null ? null : "It is empty: it has no drop table.";   // (a prefab may have its own drops)
            return t.guaranteed.Count + t.pool.Count + t.groups.Count == 0 ? $"It is empty: there is nothing in '{t.Name}'." : null;
        }

        /// <summary>Where chests of a tier are found (see PopulationStage.PickLoot).</summary>
        private static string WhereTier(int tier) => tier switch
        {
            0 => "Common: in every room.",
            1 => "In treasure rooms, vaults, challenges and with bosses; in other rooms from half way to the exit on.",
            2 => "In vaults and with bosses; in treasure rooms and challenges from half way to the exit on.",
            3 => "In vaults and with bosses, from half way to the exit on.",
            _ => "Only in vaults and with bosses of dungeons with a higher difficulty.",
        };

        // ------------------------------------------------------------------ the chosen one

        protected override void DrawEntry(SerializedProperty p, int index)
        {
            LootEntry e = table.entries[index];
            SerializedProperty prefab = p.FindPropertyRelative("prefab"), model = p.FindPropertyRelative("placeholder");
            Portrait(turntable, e.prefab, e.placeholder, Look, p.FindPropertyRelative("name"), About(e), r =>
            {
                string name = PropModels.TryGet(e.placeholder, out PropModels.Model m) ? m.Name : "Nothing";
                if (EditorGUI.DropdownButton(r, SMEditorGUI.Text((e.prefab != null ? "works like: " : "") + name, e.prefab != null ? "What it does when it has no Dungeon Chest and no Dungeon Breakable of its own." : "Another model."), FocusType.Keyboard))
                    ModelMenu(r, model);
            });
            var own = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (e.prefab == null && BuiltInModel.Of(e.placeholder) is BuiltInModel builtIn)
            {
                string path = prefab.propertyPath;
                BuiltInVersions.Button(own.Right(64f), builtIn, Look, made => SetPrefab(path, made));
            }
            EditorGUI.ObjectField(own.rest, prefab, new GUIContent("Prefab", SMEditorGUI.TooltipOf(prefab)));
            if (e.prefab != null && !Opens(e) && !Breaks(e))
                EditorGUILayout.PropertyField(p.FindPropertyRelative("addMechanics"), new GUIContent("Make It Work"));
            if (Opens(e) || Breaks(e))
                DungeonFields.Drops(p.FindPropertyRelative("dropTable"), e.name, Usual(e), Opens(e) ? "chests" : "things that break");

            if (SMEditorGUI.Section("Loot.HowOften", "How Often", IsOn(e) ? SMEditorGUI.Percent(Share(e)) + " of them" : "never"))
            {
                SerializedProperty weight = p.FindPropertyRelative("weight"), tier = p.FindPropertyRelative("tier");
                var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Weight", SMEditorGUI.TooltipOf(weight))));
                SMEditorGUI.Number(row.Left(46f, 8f), weight, SMEditorGUI.TooltipOf(weight));
                SMEditorGUI.Bar(SMEditorGUI.Middle(row.rest, 14f), Share(e), SMEditorGUI.Percent(Share(e)), null, "Its share, where all of them may be.");
                row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Tier", SMEditorGUI.TooltipOf(tier))));
                SMEditorGUI.Whole(row.Left(46f, 8f), tier, 0, SMEditorGUI.TooltipOf(tier));
                SMEditorGUI.Paint(SMEditorGUI.Middle(row.Left(12f, 6f), 12f), TierColor(e.tier));
                GUI.Label(row.rest, e.tier == 0 ? "common" : "better drops", SMEditorGUI.MutedLine);
                SMEditorGUI.Explain(WhereTier(e.tier) + (e.tier > 0 ? " Its drop table is rolled for this tier: more rolls, and what is only for higher tiers." : ""));
            }
            if (SMEditorGUI.Section("Loot.Where", "Where", DungeonWords.Of(e.placement).Name))
            {
                Place(p.FindPropertyRelative("placement"));
                DungeonFields.Rooms(p.FindPropertyRelative("roles"), null, "Any room");
                DungeonFields.Zones(p.FindPropertyRelative("styles"));
                DungeonFields.Floors(p.FindPropertyRelative("minFloor"), p.FindPropertyRelative("maxFloor"));
                DungeonFields.Progress(p.FindPropertyRelative("progress"));
            }
        }

        private static readonly PropPlacement[] places =
        {
            PropPlacement.WallAdjacent, PropPlacement.Corner, PropPlacement.Center, PropPlacement.Anywhere, PropPlacement.DeadEnd, PropPlacement.Doorway, PropPlacement.Corridor, PropPlacement.Chokepoint, PropPlacement.Transition,
        };
        private static readonly string[] placeNames = places.Select(p => DungeonWords.Of(p).Name).ToArray();

        private static void Place(SerializedProperty placement)
        {
            int now = Array.IndexOf(places, (PropPlacement)placement.intValue);
            int next = EditorGUILayout.Popup(SMEditorGUI.Text("Stands", SMEditorGUI.TooltipOf(placement)), now, placeNames);
            if (next != now && next >= 0)
                placement.intValue = (int)places[next];
        }

        private void ModelMenu(Rect under, SerializedProperty model)
        {
            string path = model.propertyPath;
            var now = (DungeonPrimitive)model.intValue;
            var menu = new GenericMenu();
            foreach (DungeonPrimitive k in Containers)
                menu.AddItem(new GUIContent(PropModels.TryGet(k, out PropModels.Model m) ? m.Name : k.ToString()), k == now, () => SetModel(path, k));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Another Model..."), Array.IndexOf(Containers, now) < 0, () => PropModelPicker.Open(under, now, Look, k => SetModel(path, k)));
            menu.DropDown(under);
        }

        private void SetPrefab(string path, GameObject made)
        {
            if (Owner == null || Owner.targetObject == null)
                return;
            Owner.Update();
            SerializedProperty p = Owner.FindProperty(path);
            if (p == null)
                return;
            p.objectReferenceValue = made;
            Owner.ApplyModifiedProperties();
            Repaint();
        }

        private void SetModel(string path, DungeonPrimitive k)
        {
            Owner.Update();
            SerializedProperty p = Owner.FindProperty(path);
            if (p == null)
                return;
            p.intValue = (int)k;
            Owner.ApplyModifiedProperties();
            Repaint();
        }

        // ------------------------------------------------------------------ menus

        private static readonly string[] RareWords = { "gold", "golden", "ornate", "rare", "royal", "epic", "legendary", "magic", "boss" };

        /// <summary>An entry for a prefab: a chest or something that breaks, by what it has on it or by its name.</summary>
        private static LootEntry For(GameObject prefab)
        {
            string name = PropGuess.NameOf(prefab.name);
            DungeonPrimitive like = prefab.GetComponentInChildren<DungeonChest>(true) != null ? DungeonPrimitive.Chest : PropGuess.KindOf(prefab.name);
            if (Array.IndexOf(Containers, like) < 0)
                like = prefab.GetComponentInChildren<DungeonBreakable>(true) != null ? DungeonPrimitive.Barrel : DungeonPrimitive.Chest;
            bool rare = PropGuess.WordsOf(prefab.name).Exists(w => Array.IndexOf(RareWords, w) >= 0);
            return new LootEntry { name = name, prefab = prefab, placeholder = like, tier = rare ? 1 : 0, weight = rare ? 0.6f : 1f };
        }

        protected override void Drop(List<GameObject> prefabs) => Later(() => AddPrefabs(prefabs));

        private void AddPrefabs(List<GameObject> prefabs)
        {
            var more = new List<object>();
            foreach (GameObject g in prefabs)
            {
                LootEntry e = For(g);
                e.name = Free(e.name);
                more.Add(e);
            }
            AddEntries(more.ToArray());
        }

        private static List<LootEntry> BuiltIn() => DungeonDefaults.Loot().Select(i => new LootEntry
        {
            name = i.Name, placeholder = i.Placeholder, weight = i.Weight, tier = i.Tier, progress = i.Progress, styles = i.Styles, placement = i.Placement, minFloor = i.MinFloor, maxFloor = i.MaxFloor,
            roles = new List<AreaRole>(i.Roles ?? new AreaRole[0]),
        }).ToList();

        protected override void Add(GenericMenu menu, Rect under)
        {
            Item(menu, "The Built-In Ones (Chest, Ornate Chest, Urn)", true, () =>
            {
                List<LootEntry> more = BuiltIn();
                more.ForEach(e => e.name = Free(e.name));
                AddEntries(more.Cast<object>().ToArray());
            });
            foreach (DungeonPrimitive k in Containers)
            {
                string name = PropModels.TryGet(k, out PropModels.Model m) ? m.Name : k.ToString();
                menu.AddItem(new GUIContent("A Model/" + name), false, () => AddEntries(new LootEntry { name = Free(name), placeholder = k, weight = k == DungeonPrimitive.Chest ? 1f : 0.4f }));
            }
            List<GameObject> chosen = SMEditorGUI.AssetsOf<GameObject>(Selection.objects, EditorUtility.IsPersistent);
            Item(menu, chosen.Count > 1 ? $"The {chosen.Count} Selected Prefabs" : "The Selected Prefab", chosen.Count > 0, () => AddPrefabs(chosen));
        }

        protected override void Tools(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Try It: Count Them In 12 Dungeons"), false, Try);
            menu.AddSeparator("");
            LootEntry[] empty = table.entries.Where(e => e != null && e.dropTable == null && (Opens(e) || Breaks(e))).ToArray();
            Item(menu, empty.Length > 0 ? $"Make A Drop Table For Each Without One ({empty.Length})" : "Make A Drop Table For Each Without One", empty.Length > 0, () =>
            {
                var made = empty.Select(e => (e, (ItemDropTable)DungeonFields.NewDropTable(e.name))).ToList();
                Change("Make drop tables", () => made.ForEach(m => m.e.dropTable = m.Item2));
            });
            menu.AddItem(new GUIContent("Sort/By Name"), false, () => Change("Sort", () => table.entries = table.entries.OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).ToList()));
            menu.AddItem(new GUIContent("Sort/By Tier"), false, () => Change("Sort", () => table.entries = table.entries.OrderBy(e => e.tier).ThenByDescending(e => e.weight).ToList()));
            menu.AddItem(new GUIContent("Sort/By Weight"), false, () => Change("Sort", () => table.entries = table.entries.OrderByDescending(e => IsOn(e) ? e.weight : -1f).ToList()));
        }

        // ------------------------------------------------------------------ trying

        protected override DungeonProfile ToTry(out bool madeForIt)
        {
            madeForIt = profile == null || profile.population == null || profile.population.loot != table;
            if (!madeForIt)
                return profile;
            var made = ScriptableObject.CreateInstance<DungeonProfile>();
            made.population.loot = table;
            return made;
        }

        protected override void Find(DungeonLayout layout, CompiledProfile compiled, Action<string> found)
        {
            foreach (Placement p in layout.Placements)
                if (p.Table == PlacementTable.Loot && p.Entry >= 0 && p.Entry < compiled.Loot.Count)
                    found(compiled.Loot[p.Entry].Name);
        }
    }

    /// <summary>How much loot a dungeon has: the numbers of its profile, in rows.</summary>
    internal static class LootAmounts
    {
        /// <summary>Draws them; the caller applies the changes.</summary>
        public static void Draw(SerializedObject profile)
        {
            SerializedProperty p = profile.FindProperty("population");
            Between(p, "treasureRoomLoot", "In A Treasure Room");
            Between(p, "vaultLoot", "In A Vault");
            Between(p, "bossLoot", "From A Boss");
            Between(p, "challengeLoot", "From A Challenge", "Guardians, ambushes, puzzles, trap rooms, thrones, nests.");
            Share(p, "deadEndLootChance", "In Dead Ends");
            Share(p, "roomLootChance", "In Other Rooms");
        }

        private static void Between(SerializedProperty of, string field, string label, string tooltip = null)
        {
            SerializedProperty p = of.FindPropertyRelative(field);
            DungeonFields.Range(p, label, tooltip ?? SMEditorGUI.TooltipOf(p));
        }

        private static void Share(SerializedProperty of, string field, string label) => DungeonFields.Chance(of.FindPropertyRelative(field), label);
    }
}
#endif
