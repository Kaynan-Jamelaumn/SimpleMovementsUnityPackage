#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralCaves.EditorTools
{
    /// <summary>Words and colours for what a cave holds.</summary>
    internal static class CaveWords
    {
        /// <summary>(In the order of <see cref="CaveRarity"/>.)</summary>
        public static readonly string[] Rarities = { "Common", "Uncommon", "Rare", "Epic", "Legendary" };

        public static Color ColorOf(CaveRarity r) => r switch
        {
            CaveRarity.Common => new Color(0.45f, 0.45f, 0.45f),
            CaveRarity.Uncommon => new Color(0.27f, 0.52f, 0.3f),
            CaveRarity.Rare => new Color(0.24f, 0.43f, 0.74f),
            CaveRarity.Epic => new Color(0.5f, 0.32f, 0.7f),
            _ => new Color(0.76f, 0.48f, 0.14f),
        };

        /// <summary>The colour of what shows in the rock, a little lighter where it is nearly black (coal), to be seen in a list.</summary>
        public static Color ColorOf(CaveResourceEntry e)
        {
            Color c = CaveBuildSession.MineralColor(e);
            float light = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
            return light < 0.2f ? Color.Lerp(c, new Color(0.75f, 0.75f, 0.78f), 0.24f) : c;
        }

        public static string Meaning(CaveDepthBand band) => band switch
        {
            CaveDepthBand.Shallow => "The top of an ordinary cave: fuel, stone, the common ores, weak creatures.",
            CaveDepthBand.Medium => "A floor or two down: better ores, tougher creatures.",
            CaveDepthBand.Deep => "Far down, or in a far cave: silver, gold, gemstones, dangerous creatures.",
            _ => "The depths below the depths: the rarest metals and stones, the worst of what lives there.",
        };

        public static string Of(CaveMount mount) => mount == CaveMount.Wall ? "in the walls" : mount == CaveMount.Floor ? "on the floor" : mount == CaveMount.Any ? "in walls and on the floor" : "nowhere";

        public static string Range(IntRange r) => r.min == r.max ? $"{r.min}" : $"{r.min}-{r.max}";

        public static string Sentence(CaveResourceEntry e) =>
            $"{e.depth.min:0.#}-{e.depth.max:0.#} deep, most at {e.peakDepth:0.#}, {Of(e.mount)}" + (e.specialChambersOnly ? ", only in special chambers" : "") + $", {Range(e.lumps)} lumps";

        /// <summary>The same in few words, for a line of a list.</summary>
        public static string InShort(CaveResourceEntry e) =>
            $"{e.depth.min:0.#}-{e.depth.max:0.#} deep, " + (e.specialChambersOnly ? "special chambers" : e.mount == CaveMount.Wall ? "walls" : e.mount == CaveMount.Floor ? "floor" : "walls, floor") + $", {Range(e.lumps)} lumps";
    }

    /// <summary>What can come out of the ground: the materials of the Crafting Database that a lump may be.</summary>
    internal static class Minerals
    {
        public sealed class Material
        {
            public CraftStockKind Kind;
            public string Id, Name, About, Group;
        }

        private static List<Material> all;
        private static CraftRules of;
        private static List<CaveResourceEntry> builtIn;

        private static List<CaveResourceEntry> BuiltIn => builtIn ??= CaveDefaults.Resources();

        /// <summary>The Crafting Database's contents (null when it has none that work).</summary>
        public static CraftRules Rules
        {
            get
            {
                try
                {
                    return CraftDatabase.Instance != null ? CraftDatabase.Instance.Rules : null;
                }
                catch (Exception)
                {
                    return null;   // (it says itself what is wrong with it)
                }
            }
        }

        public static IReadOnlyList<Material> All
        {
            get
            {
                CraftRules r = Rules;
                if (all != null && ReferenceEquals(r, of))
                    return all;
                of = r;
                all = new List<Material>();
                if (r == null)
                    return all;
                foreach (CraftOreDefinition o in r.Ores)
                    Add(CraftStockKind.Ore, o.id, o.Name, o.description, "Ores");
                foreach (CraftGemDefinition g in r.Gems)
                    Add(CraftStockKind.Gem, g.id, g.Name, g.description, "Gemstones");
                foreach (CraftFuel f in r.Fuels)
                    Add(CraftStockKind.Fuel, f.id, f.Name, "", InTheGround(CraftStockKind.Fuel, f.id) ? "Stones, Earths, Coal" : "Other Fuels");
                foreach (CraftSupplyDefinition s in r.Supplies)
                    Add(CraftStockKind.Supply, s.id, s.Name, s.description, InTheGround(CraftStockKind.Supply, s.id) ? "Stones, Earths, Coal" : "Other Supplies");
                foreach (CraftQuenchant q in r.Quenchants)
                    if (InTheGround(CraftStockKind.Quenchant, q.id))
                        Add(CraftStockKind.Quenchant, q.id, "Rock Salt (for brine)", "", "Stones, Earths, Coal");
                return all;

                void Add(CraftStockKind kind, string id, string name, string about, string group) => all.Add(new Material { Kind = kind, Id = id, Name = name, About = about, Group = group });
            }
        }

        private static bool InTheGround(CraftStockKind kind, string id) => BuiltIn.Exists(e => e.kind == kind && e.craftId == id);

        /// <summary>The material a lump is (null = the Crafting Database has none of that name).</summary>
        public static Material Find(CraftStockKind kind, string id)
        {
            foreach (Material m in All)
                if (m.Kind == kind && m.Id == id)
                    return m;
            return null;
        }

        /// <summary>A deposit of a material: the built-in one, or an ordinary one of its kind.</summary>
        public static CaveResourceEntry Deposit(Material m)
        {
            CaveResourceEntry ready = BuiltIn.Find(e => e.kind == m.Kind && e.craftId == m.Id);
            if (ready != null)
                return ready.Clone();
            bool gem = m.Kind == CraftStockKind.Gem;
            return new CaveResourceEntry
            {
                name = m.Name, kind = m.Kind, craftId = m.Id, weight = gem ? 0.08f : 0.5f, rarity = gem ? CaveRarity.Rare : CaveRarity.Uncommon,
                depth = gem ? new FloatRange(1.5f, 5f) : new FloatRange(0.5f, 3.5f), peakDepth = gem ? 3f : 1.5f,
                lumps = gem ? new IntRange(2, 3) : new IntRange(5, 9), workPerLump = gem ? 42f : 30f, regrowMinutes = gem ? 50f : 25f,
                richVeinAffinity = gem ? 0.8f : 1.5f, grottoAffinity = gem ? 6f : 0.3f, gatherByHand = !gem, glow = gem ? 0.7f : 0f,
            };
        }

        /// <summary>The menu of all materials, in groups.</summary>
        public static void Menu(GenericMenu menu, string under, Func<Material, bool> on, Action<Material> chosen, Func<Material, bool> among = null)
        {
            foreach (IGrouping<string, Material> group in All.GroupBy(m => m.Group).OrderBy(g => g.Key.StartsWith("Other") ? 1 : 0))
                foreach (Material m in group.OrderBy(m => m.Name))
                {
                    if (among != null && !among(m))
                        continue;
                    Material it = m;
                    menu.AddItem(new GUIContent($"{under}{group.Key}/{m.Name.Replace('/', '-')}"), on != null && on(m), () => chosen(it));
                }
        }
    }

    /// <summary>Pictures of deposits: the rock with the mineral showing in it, as a cave makes them.</summary>
    internal static class DepositPictures
    {
        public static Texture Of(CaveResourceEntry e) => e.prefab != null ? PropPictures.Of(e.prefab) : PropPictures.Of(Key(e, 0), Maker(e, 0));

        public static void Draw(Rect r, PropTurntable turntable, CaveResourceEntry e)
        {
            if (e.prefab != null)
                turntable.Draw(r, e.prefab);
            else
                turntable.Draw(r, Key(e, 0), Maker(e, 0));
        }

        private static string Key(CaveResourceEntry e, int variant)
        {
            int shape = e.kind == CraftStockKind.Gem ? 2 : e.kind == CraftStockKind.Ore ? 0 : 1;
            return $"deposit {shape}.{variant}.{OnWall(e)} {ColorUtility.ToHtmlStringRGB(e.rockColor)} {ColorUtility.ToHtmlStringRGB(CaveBuildSession.MineralColor(e))} {e.glow:0.0}";
        }

        private static bool OnWall(CaveResourceEntry e) => (e.mount & CaveMount.Wall) != 0;

        private static Func<PropDesign> Maker(CaveResourceEntry e, int variant)
        {
            // (Colours as they are now: the entry may be changed before the picture is drawn.)
            CaveResourceEntry like = e.Clone();
            Color mineral = CaveBuildSession.MineralColor(e);
            return () =>
            {
                var d = new PropDesign(null, 1u, variant);
                CaveDepositArt.Shapes(like, variant, OnWall(like), out Mesh rock, out Mesh show);
                Put(d.Mesh.Paint(like.rockColor), rock);
                if (like.glow > 0.05f)
                    d.Mesh.Shine(mineral, 0.35f + like.glow * 0.6f);
                else
                    d.Mesh.Paint(mineral, like.kind == CraftStockKind.Gem ? PaintFinish.Glossy : PaintFinish.Matte);
                Put(d.Mesh, show);
                return d;
            };
        }

        /// <summary>The faces of a mesh, in the colour that was chosen last.</summary>
        public static void Put(PropMesh into, Mesh mesh)
        {
            if (mesh == null)
                return;
            Vector3[] at = mesh.vertices;
            int[] corners = mesh.triangles;
            for (int i = 0; i + 2 < corners.Length; i += 3)
                into.Triangle(at[corners[i]], at[corners[i + 1]], at[corners[i + 2]]);
        }
    }

    /// <summary>
    /// What the rock of a cave holds: every kind of deposit with its picture, how deep it is found, how often, where it sits and how
    /// hard it is to mine - under a chart of what is found at which depth.
    /// </summary>
    internal sealed class CaveResourceList : EntryView
    {
        private const string Keys = "Cave.";

        private readonly PropTurntable turntable = new PropTurntable();
        private readonly CaveDepthChart chart;
        private CaveResourceTable table;
        /// <summary>The mining stage of the cave that uses the table; one that is only made to try a table without a cave; the one last tried.</summary>
        private CaveMiningStage stage, spare, tried;
        private DungeonProfile profile;
        /// <summary>What a cave gets whose table is empty.</summary>
        private List<CaveResourceEntry> builtIn;

        public CaveResourceList(Action repaint) : base(repaint) => chart = new CaveDepthChart(repaint);

        public override void Dispose()
        {
            base.Dispose();
            turntable.Dispose();
            chart.Dispose();
            if (spare != null)
                Object.DestroyImmediate(spare);
        }

        /// <summary>The table to show; <paramref name="of"/> is a cave that uses it (null = none is known).</summary>
        public void Set(CaveResourceTable t, DungeonProfile of)
        {
            table = t;
            profile = of;
            stage = CaveSetupMenu.StageOf(of);
            if (t != null && t.entries == null)
                t.entries = new List<CaveResourceEntry>();
            SetOwner(t, "entries");
            if (t != null)
                chart.Set(t.entries.Count > 0 ? t.entries : builtIn ??= CaveDefaults.Resources(), stage != null ? stage.depth : new CaveDepthSettings(), stage != null ? stage.chambers : new CaveChamberSettings());
        }

        /// <summary>The chart of what is found how deep. A click in it chooses the kind that was clicked.</summary>
        public void DrawChart()
        {
            bool own = table.entries.Count > 0;
            int hit = chart.Draw(own ? Chosen : -1);
            if (hit >= 0 && own)
                Reveal(hit);
        }

        // ------------------------------------------------------------------ lines

        protected override IList Entries => table != null ? table.entries : null;

        private static bool IsOn(CaveResourceEntry e) => e.enabled && e.weight > 0f;

        protected override EntryRow RowOf(int index)
        {
            CaveResourceEntry e = table.entries[index];
            float share = chart.Share(index);
            var row = new EntryRow
            {
                Name = e.name,
                Sentence = CaveWords.InShort(e),
                Picture = DepositPictures.Of(e),
                Strip = CaveWords.ColorOf(e),
                On = IsOn(e),
                Mark = e.rarity == CaveRarity.Common ? null : CaveWords.Rarities[(int)e.rarity].ToLowerInvariant(),
                MarkTip = "How rare it is: guarded hoards hold more of what is rare.",
                MarkColor = CaveWords.ColorOf(e.rarity),
                Bar = share,
                BarText = share > 0f ? SMEditorGUI.Percent(share) : "-",
                BarTip = share > 0f ? $"Its share of the deposits {chart.Place}." : $"There is none {chart.Place}.",
                BarColor = SMEditorGUI.Accent,
                Problem = IsOn(e) ? ProblemOf(e) : null,
            };
            ShowCount(ref row, e.name);
            return row;
        }

        protected override string NameOf(object entry) => ((CaveResourceEntry)entry).name;

        protected override void Rename(object entry, string name) => ((CaveResourceEntry)entry).name = name;

        protected override void Switch(object entry, bool on)
        {
            var e = (CaveResourceEntry)entry;
            e.enabled = on;
            if (on && e.weight <= 0f)
                e.weight = 0.5f;
        }

        protected override string Nothing => "Nothing of its own: a cave with this table gets the built-in deposits.\nAdd some with the button below.";
        protected override string Tip => "Another ore, stone or gemstone.";

        protected override string Summary
        {
            get
            {
                if (table.entries.Count == 0)
                    return "the built-in ones";
                int on = table.entries.Count(e => e != null && IsOn(e)), here = Enumerable.Range(0, table.entries.Count).Count(i => chart.Share(i) > 0f);
                return $"{on} kinds, {here} of them {chart.Place}";
            }
        }

        private static string ProblemOf(CaveResourceEntry e)
        {
            if (e.itemOverride == null && Minerals.Rules != null && Minerals.Find(e.kind, e.craftId) == null)
                return $"It gives nothing: the Crafting Database has no '{e.craftId}'.";
            if (e.mount == CaveMount.None)
                return "It is never placed: neither walls nor the floor are ticked.";
            if (e.prefab != null && e.prefab.GetComponentInChildren<Collider>(true) == null)
                return "Nobody can mine it: its prefab has no collider.";
            return null;
        }

        protected override void DrawNotes()
        {
            if (table.entries.Count == 0)
                return;
            // (The check speaks of the asset by its name, which is at the top of the inspector anyway.)
            var rules = CaveRules.Create(table.entries, chart.Depths);
            foreach (string p in CaveSetupMenu.CheckRules("", rules))
                if (p.StartsWith(": no resource for") || p.StartsWith(": only"))
                    SMEditorGUI.Note(char.ToUpperInvariant(p[2]) + p.Substring(3), MessageType.Warning);
        }

        // ------------------------------------------------------------------ the chosen one

        protected override void DrawEntry(SerializedProperty p, int index)
        {
            CaveResourceEntry e = table.entries[index];
            Minerals.Material gives = Minerals.Find(e.kind, e.craftId);
            Portrait(r => DepositPictures.Draw(r, turntable, e), p.FindPropertyRelative("name"), gives != null ? gives.About : "", r =>
            {
                string name = e.itemOverride != null ? e.itemOverride.Name : gives != null ? gives.Name : e.craftId;
                if (EditorGUI.DropdownButton(r, SMEditorGUI.Text("gives: " + name, "What a lump of it is: a material of the Crafting Database."), FocusType.Keyboard))
                    MaterialMenu(r, index);
            });
            string wrong = ProblemOf(e);
            if (wrong != null)
                SMEditorGUI.Note(wrong, MessageType.Warning);

            float best = chart.BestShare(index);
            if (SMEditorGUI.Section(Keys + "Deep", "How Deep", $"{e.depth.min:0.#}-{e.depth.max:0.#}", true, "Depth is counted in floors, more or less: 0 is the top. Deeper and harder caves count as deeper."))
                DepthTrack.Draw(p, chart.Depths, chart.Bottom, CaveWords.ColorOf(e));
            if (SMEditorGUI.Section(Keys + "Often", "How Often", IsOn(e) ? $"up to {SMEditorGUI.Percent(best)}" : "never"))
                DrawOften(p, e, best);
            if (SMEditorGUI.Section(Keys + "Sits", "Where It Sits", CaveWords.Of(e.mount), false))
                DrawSits(p, e);
            if (SMEditorGUI.Section(Keys + "Mining", "Mining", $"{CaveWords.Range(e.lumps)} lumps", false))
                DrawMining(p, e);
            if (SMEditorGUI.Section(Keys + "Look", "Look", e.prefab != null ? "a prefab" : null, false))
                DrawLook(p, e);
        }

        private static void DrawOften(SerializedProperty p, CaveResourceEntry e, float best)
        {
            SerializedProperty weight = p.FindPropertyRelative("weight");
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Weight", SMEditorGUI.TooltipOf(weight))));
            SMEditorGUI.Number(row.Left(46f, 8f), weight, SMEditorGUI.TooltipOf(weight));
            SMEditorGUI.Bar(SMEditorGUI.Middle(row.rest, 14f), best, SMEditorGUI.Percent(best), null, $"Its share of the deposits where it is found most (depth {e.peakDepth:0.#}).");
            DungeonFields.Choice(p.FindPropertyRelative("rarity"), "Rarity", CaveWords.Rarities);
            DungeonFields.Toggle(p.FindPropertyRelative("specialChambersOnly"), "Only In Special", "Only in special chambers (rich veins, crystal grottos, guarded hoards), never in ordinary ones.");
            DungeonFields.Number(p.FindPropertyRelative("richVeinAffinity"), "In Rich Veins", "× as often");
            DungeonFields.Number(p.FindPropertyRelative("grottoAffinity"), "In Grottos", "× as often");
        }

        private static readonly string[] mounts = { "Walls", "Floor" };

        private void DrawSits(SerializedProperty p, CaveResourceEntry e)
        {
            SerializedProperty mount = p.FindPropertyRelative("mount");
            Rect all = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Sits In", SMEditorGUI.TooltipOf(mount)));
            for (int i = 0; i < 2; i++)
            {
                bool on = (mount.intValue & (1 << i)) != 0;
                if (GUI.Toggle(new Rect(all.x + all.width * 0.5f * i, all.y, all.width * 0.5f, all.height), on, mounts[i], i == 0 ? EditorStyles.miniButtonLeft : EditorStyles.miniButtonRight) == on)
                    continue;
                int next = mount.intValue ^ (1 << i);
                mount.intValue = next == 0 ? (int)CaveMount.Any ^ (1 << i) : next;   // (one of them it has to be)
            }
            DungeonFields.Range(p.FindPropertyRelative("veinSize"), "Together", SMEditorGUI.TooltipOf(p.FindPropertyRelative("veinSize")), "in one vein", 1);
            if (e.veinSize.max > 1)
                DungeonFields.Cells(p.FindPropertyRelative("veinSpread"), "Within", profile != null ? profile.cellSize : 1.5f);
            DungeonFields.Range(p.FindPropertyRelative("size"), "Size", SMEditorGUI.TooltipOf(p.FindPropertyRelative("size")), "m, more or less");
        }

        /// <summary>What a swing of a crafted pickaxe does, about.</summary>
        private const float Swing = 11.5f;

        private static void DrawMining(SerializedProperty p, CaveResourceEntry e)
        {
            SerializedProperty lumps = p.FindPropertyRelative("lumps"), by = p.FindPropertyRelative("gatherByHand");
            DungeonFields.Range(lumps, "Lumps", SMEditorGUI.TooltipOf(lumps), "in one deposit", 1);
            DungeonFields.Number(p.FindPropertyRelative("workPerLump"), "Work For One", $"= {Mathf.Max(1f, Mathf.Ceil(e.workPerLump / Swing)):0} swings", "Tool damage it takes to break one lump off. A crafted pickaxe does 8-15 with a swing.", 0.1f);
            DungeonFields.Number(p.FindPropertyRelative("minToolDamage"), "Pick Needed", e.minToolDamage <= 0f ? "any pick" : "tool damage or more");
            DungeonFields.Number(p.FindPropertyRelative("regrowMinutes"), "Grows Back", e.regrowMinutes <= 0f ? "never" : "minutes after");
            DungeonFields.Toggle(by, "By Hand", SMEditorGUI.TooltipOf(by));
            if (by.boolValue)
                DungeonFields.Number(p.FindPropertyRelative("looseStones"), "Loose Stones", "without a pick");
            SerializedProperty gem = p.FindPropertyRelative("gem"), chance = p.FindPropertyRelative("gemChance");
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Brings Out", SMEditorGUI.TooltipOf(gem)));
            Minerals.Material stone = Minerals.Find(CraftStockKind.Gem, gem.stringValue);
            if (EditorGUI.DropdownButton(r, SMEditorGUI.Text(gem.stringValue.Length == 0 ? "No Gemstone" : stone != null ? stone.Name : gem.stringValue + " (unknown)", SMEditorGUI.TooltipOf(gem)), FocusType.Keyboard))
                GemMenu(r, gem);
            if (gem.stringValue.Length > 0)
                DungeonFields.Chance(chance, "With A Lump");
            SMEditorGUI.AssetField(p.FindPropertyRelative("itemOverride"), new GUIContent("Own Item", SMEditorGUI.TooltipOf(p.FindPropertyRelative("itemOverride"))), null);
        }

        private static void DrawLook(SerializedProperty p, CaveResourceEntry e)
        {
            SerializedProperty prefab = p.FindPropertyRelative("prefab"), database = p.FindPropertyRelative("databaseColors");
            SMEditorGUI.AssetField(prefab, new GUIContent("Prefab", SMEditorGUI.TooltipOf(prefab)), null);
            if (e.prefab != null)
                return;
            Colour(p.FindPropertyRelative("rockColor"), "Rock");
            // (Fuels, stones and earths have no colour in the database: theirs is the entry's.)
            bool known = CaveBuildSession.DatabaseColor(e, out _);
            if (known)
                DungeonFields.Toggle(database, "Its Own Colour", "What shows in the rock has the colour the Crafting Database gives it. Off = the colour below.");
            if (!known || !database.boolValue)
                Colour(p.FindPropertyRelative("mineralColor"), "What Shows");
            DungeonFields.Slider(p.FindPropertyRelative("glow"), "Glows", 0f, 4f);
        }

        private static void Colour(SerializedProperty p, string label)
        {
            EditorGUI.BeginChangeCheck();
            Color c = EditorGUI.ColorField(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, SMEditorGUI.TooltipOf(p)), p.colorValue);
            if (EditorGUI.EndChangeCheck())
                p.colorValue = c;
        }

        // ------------------------------------------------------------------ menus

        private void MaterialMenu(Rect under, int index)
        {
            CaveResourceEntry e = table.entries[index];
            var menu = new GenericMenu();
            Minerals.Menu(menu, "", m => m.Kind == e.kind && m.Id == e.craftId, m => Change("Another material", () =>
            {
                // (A name that was only the old material's becomes the new one's.)
                Minerals.Material was = Minerals.Find(e.kind, e.craftId);
                if (was == null || string.Equals(e.name, was.Name, StringComparison.OrdinalIgnoreCase))
                    e.name = Free(m.Name);
                e.kind = m.Kind;
                e.craftId = m.Id;
            }));
            if (menu.GetItemCount() == 0)
                menu.AddDisabledItem(new GUIContent("The Crafting Database Has No Materials"));
            menu.DropDown(under);
        }

        private static void GemMenu(Rect under, SerializedProperty gem)
        {
            SerializedObject so = gem.serializedObject;
            string path = gem.propertyPath, now = gem.stringValue;
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("No Gemstone"), now.Length == 0, () => Take(""));
            menu.AddSeparator("");
            foreach (Minerals.Material m in Minerals.All.Where(m => m.Kind == CraftStockKind.Gem).OrderBy(m => m.Name))
            {
                string id = m.Id;
                menu.AddItem(new GUIContent(m.Name.Replace('/', '-')), id == now, () => Take(id));
            }
            menu.DropDown(under);

            void Take(string id)
            {
                so.Update();
                SerializedProperty p = so.FindProperty(path);
                if (p == null)
                    return;
                p.stringValue = id;
                SerializedProperty chance = so.FindProperty(path.Substring(0, path.LastIndexOf('.') + 1) + "gemChance");
                if (id.Length > 0 && chance != null && chance.floatValue <= 0f)
                    chance.floatValue = 0.08f;
                so.ApplyModifiedProperties();
            }
        }

        private bool Has(CraftStockKind kind, string id) => table.entries.Exists(e => e != null && e.kind == kind && e.craftId == id);

        protected override void Add(GenericMenu menu, Rect under)
        {
            List<CaveResourceEntry> missing = CaveDefaults.Resources().Where(e => !Has(e.kind, e.craftId)).ToList();
            Item(menu, missing.Count == 0 ? "All Built-In Ones Are There" : $"The Built-In Ones That Are Missing ({missing.Count})", missing.Count > 0, () => AddEntries(missing.Cast<object>().ToArray()));
            menu.AddSeparator("");
            Minerals.Menu(menu, "", null, m =>
            {
                CaveResourceEntry e = Minerals.Deposit(m);
                e.name = Free(e.name);
                AddEntries(e);
            }, m => !Has(m.Kind, m.Id));
            List<GameObject> chosen = SMEditorGUI.AssetsOf<GameObject>(Selection.objects, EditorUtility.IsPersistent);
            if (chosen.Count > 0)
                Item(menu, chosen.Count > 1 ? $"The {chosen.Count} Selected Prefabs" : "The Selected Prefab", true, () => AddPrefabs(chosen));
        }

        protected override void Drop(List<GameObject> prefabs) => Later(() => AddPrefabs(prefabs));

        /// <summary>Prefabs become deposits of what their names speak of ("Vein_Copper_01").</summary>
        private void AddPrefabs(List<GameObject> prefabs)
        {
            var more = new List<object>();
            foreach (GameObject g in prefabs)
            {
                List<string> words = PropGuess.WordsOf(g.name);
                Minerals.Material like = Minerals.All.Where(m => !m.Group.StartsWith("Other")).OrderByDescending(m => PropGuess.WordsOf(m.Name + " " + m.Id).Count(w => words.Contains(w))).FirstOrDefault();
                CaveResourceEntry e = like != null ? Minerals.Deposit(like) : new CaveResourceEntry();
                e.name = Free(PropGuess.NameOf(g.name));
                e.prefab = g;
                more.Add(e);
            }
            AddEntries(more.ToArray());
        }

        protected override void Tools(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Try It: Count Them In 12 Caves"), false, Try);
            menu.AddSeparator("");
            Sort("Sort/By Depth", l => l.OrderBy(e => e.peakDepth).ThenBy(e => e.depth.min));
            Sort("Sort/By Name", l => l.OrderBy(e => e.name, StringComparer.OrdinalIgnoreCase));
            Sort("Sort/By Rarity", l => l.OrderBy(e => (int)e.rarity).ThenBy(e => e.peakDepth));
            Sort("Sort/By Weight", l => l.OrderByDescending(e => IsOn(e) ? e.weight : -1f));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Back To The Built-In Ones..."), false, () =>
            {
                if (EditorUtility.DisplayDialog("Cave resources", $"Replace the {table.entries.Count} deposits of '{table.name}' with the built-in ones?", "Replace", "Cancel"))
                    Change("Built-in cave resources", () => table.entries = CaveDefaults.Resources());
            });

            void Sort(string name, Func<List<CaveResourceEntry>, IEnumerable<CaveResourceEntry>> by) =>
                menu.AddItem(new GUIContent(name), false, () => Change("Sort", () => table.entries = by(table.entries.Where(e => e != null).ToList()).ToList()));
        }

        // ------------------------------------------------------------------ trying

        protected override string Tried => "cave";

        protected override DungeonProfile ToTry(out bool madeForIt)
        {
            madeForIt = stage == null || stage.resources != table;
            tried = stage;
            if (!madeForIt)
                return profile;
            var made = ScriptableObject.CreateInstance<DungeonProfile>();
            CaveDefaults.ApplyProfile(made);
            if (spare == null)
                spare = ScriptableObject.CreateInstance<CaveMiningStage>();
            spare.hideFlags = HideFlags.HideAndDontSave;
            spare.resources = table;
            made.customStages = new List<DungeonStageAsset> { spare };
            tried = spare;
            return made;
        }

        protected override void Find(DungeonLayout layout, CompiledProfile compiled, Action<string> found)
        {
            CaveRules rules = tried.Rules;
            foreach (Placement p in layout.Placements)
                if (CavePlacements.IsDeposit(p) && rules.Resource(p.Entry) != null)
                    found(rules.Resource(p.Entry).name);
        }
    }
}
#endif
