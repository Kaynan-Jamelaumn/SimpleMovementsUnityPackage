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
    /// <summary>
    /// What grows in a cave: every plant with its picture, what is gathered from it, how deep it grows, how often, where, and when it
    /// is back. As long as a cave has none of its own the built-in ones are shown, to be looked at.
    /// </summary>
    internal sealed class CavePlantList : EntryView
    {
        private const string Keys = "CavePlant.";
        private static readonly Color Leaf = new Color(0.36f, 0.62f, 0.33f);

        private readonly PropTurntable turntable = new PropTurntable();
        /// <summary>The mining stage they belong to, and one with the built-in plants that is only made to be shown.</summary>
        private CaveMiningStage stage, spare;
        private DungeonProfile profile;

        public CavePlantList(Action repaint) : base(repaint)
        {
        }

        public override void Dispose()
        {
            base.Dispose();
            turntable.Dispose();
            if (spare != null)
                Object.DestroyImmediate(spare);
        }

        private static bool HasOwn(CaveMiningStage s) => s.plants != null && s.plants.kinds != null && s.plants.kinds.Count > 0;

        /// <summary>The stage whose plants are shown; <paramref name="cave"/> is a cave that uses it (null = none is known).</summary>
        public void Set(CaveMiningStage of, DungeonProfile cave)
        {
            stage = of;
            profile = cave;
            bool own = HasOwn(of);
            if (!own && spare == null)
            {
                spare = ScriptableObject.CreateInstance<CaveMiningStage>();
                spare.hideFlags = HideFlags.HideAndDontSave;
                spare.plants.kinds = CaveDefaults.Plants();
            }
            SetOwner(own ? of : spare, "plants.kinds");
        }

        /// <summary>Draws the list with the chosen plant under it.</summary>
        public void Draw()
        {
            if (HasOwn(stage))
            {
                DrawStacked(7f);
                return;
            }
            if (SMEditorGUI.Note("The built-in plants. They grow in caves and nowhere else.", MessageType.Info, "Change Them", "Copies them into this cave's settings: there each can be changed, switched off, taken out, and others can be added."))
            {
                SMEditorGUI.Change(stage, "Plants of its own", () => stage.plants.kinds = CaveDefaults.Plants());
                GUIUtility.ExitGUI();
            }
            DrawStacked(6f);
        }

        protected override bool ReadOnly => !HasOwn(stage);

        // ------------------------------------------------------------------ lines

        private List<CavePlantEntry> Kinds => Target is CaveMiningStage s ? s.plants.kinds : null;

        protected override IList Entries => Kinds;

        private static PropLook Look => PropLook.Of(DungeonType.DeepCaves);

        private static bool IsOn(CavePlantEntry e) => e.enabled && e.weight > 0f;

        /// <summary>A level it grows on, as far as that matters to it.</summary>
        private static FloorModifier LevelOf(CavePlantEntry e)
        {
            foreach (FloorModifier m in Enum.GetValues(typeof(FloorModifier)))
                if (e.levels.Allows(m))
                    return m;
            return FloorModifier.None;
        }

        /// <summary>Its share of all plants where it is most common.</summary>
        private float BestShare(CavePlantEntry e)
        {
            FloorModifier level = LevelOf(e);
            float sum = 0f;
            foreach (CavePlantEntry o in Kinds)
                if (o != null)
                    sum += o.WeightAt(e.peakDepth, CaveChamber.Ordinary, level);
            return sum > 0f ? e.WeightAt(e.peakDepth, CaveChamber.Ordinary, level) / sum : 0f;
        }

        /// <summary>What is gathered from it.</summary>
        private static IReadOnlyList<ThingsOn.Lot> LotsOf(CavePlantEntry e)
        {
            if (e.prefab == null)
                return ThingsOn.Model(e.model);
            IReadOnlyList<ThingsOn.Lot> on = ThingsOn.Prefabs(new[] { e.prefab });
            return on.Count > 0 || e.gives == null || (e.gives.item == null && string.IsNullOrWhiteSpace(e.gives.id)) ? on
                : new[] { new ThingsOn.Lot { Id = e.gives.id ?? "", Item = e.gives.item, Grows = true, Count = (e.count.min + e.count.max) * 0.5f, Least = e.count.min, Most = e.count.max } };
        }

        /// <summary>The same for the counts of a whole dungeon (see <see cref="ThingsOn.In"/>).</summary>
        [InitializeOnLoadMethod]
        private static void Install() => ThingsOn.Extensions.Add((profile, p) =>
        {
            if (!CavePlacements.IsPlant(p))
                return null;
            CaveMiningStage of = CaveSetupMenu.StageOf(profile);
            List<CavePlantEntry> kinds = of == null ? null : HasOwn(of) ? of.plants.kinds.Where(k => k != null).ToList() : builtIn ??= CaveDefaults.Plants();
            return kinds != null && p.Entry >= 0 && p.Entry < kinds.Count ? LotsOf(kinds[p.Entry]) : null;
        });

        private static List<CavePlantEntry> builtIn;

        private static string Where(CavePlantEntry e) => (e.mount & CaveMount.Wall) != 0 && (e.mount & CaveMount.Floor) == 0 ? "on walls" : CaveWords.Of(e.mount);

        protected override EntryRow RowOf(int index)
        {
            CavePlantEntry e = Kinds[index];
            float best = IsOn(e) ? BestShare(e) : 0f;
            ThingsOn.Lot gives = LotsOf(e).FirstOrDefault(l => l.CanBeTaken);
            // (The herb itself is easier to know in a small picture than the bed it grows in.)
            Sprite herb = gives != null ? gives.Picture : null;
            var row = new EntryRow
            {
                Name = e.name,
                Sentence = $"{e.depth.min:0.#}-{e.depth.max:0.#} deep, {Where(e)}" + (gives != null ? $": {gives.Name}" : ""),
                Picture = e.prefab != null ? PropPictures.Of(e.prefab) : herb != null ? herb.texture : PropPictures.Of(e.model, 0, Look),
                Strip = Leaf,
                On = IsOn(e),
                Mark = e.levels == FloorModifierMask.Any ? null : ObjectNames.NicifyVariableName(e.levels.ToString()).ToLowerInvariant(),
                MarkTip = "It only grows on levels of this kind.",
                MarkColor = new Color(0.3f, 0.45f, 0.62f),
                Bar = best,
                BarText = SMEditorGUI.Percent(best),
                BarTip = $"Its share of the plants where it is most common (depth {e.peakDepth:0.#}).",
                BarColor = Leaf,
                Problem = IsOn(e) ? ProblemOf(e) : null,
            };
            ShowCount(ref row, e.name);
            return row;
        }

        protected override string NameOf(object entry) => ((CavePlantEntry)entry).name;

        protected override void Rename(object entry, string name) => ((CavePlantEntry)entry).name = name;

        protected override void Switch(object entry, bool on)
        {
            var e = (CavePlantEntry)entry;
            e.enabled = on;
            if (on && e.weight <= 0f)
                e.weight = 0.5f;
        }

        protected override string Nothing => "Nothing grows here.";
        protected override string Tip => "Another plant.";

        protected override string Summary => $"{Kinds.Count(e => e != null && IsOn(e))} kinds";

        internal static string ProblemOf(CavePlantEntry e)
        {
            if (!LotsOf(e).Any(l => l.CanBeTaken))
                return e.prefab != null ? "Nobody can gather it: it does not say what one gets (Gives)." : "Nobody can gather it: nothing grows on this model.";
            if (e.mount == CaveMount.None)
                return "It is never placed: neither the floor nor the walls are chosen.";
            if (e.prefab == null && PropBox.Of(e.model).Body == PropBody.Wall != ((e.mount & CaveMount.Wall) != 0))
                return (e.mount & CaveMount.Wall) != 0 ? "This model stands on the ground, but it is to grow on walls." : "This model hangs on a wall, but it is to grow on the ground.";
            return null;
        }

        // ------------------------------------------------------------------ the chosen one

        protected override void DrawEntry(SerializedProperty p, int index)
        {
            CavePlantEntry e = Kinds[index];
            Portrait(turntable, e.prefab, e.model, Look, p.FindPropertyRelative("name"), e.prefab != null ? "Your own model." : "", r =>
            {
                string name = PropModels.TryGet(e.model, out PropModels.Model m) ? m.Name : ObjectNames.NicifyVariableName(e.model.ToString());
                using (new EditorGUI.DisabledScope(e.prefab != null))
                    if (EditorGUI.DropdownButton(r, SMEditorGUI.Text(name, "Which of the built-in plants it is."), FocusType.Keyboard))
                        ModelMenu(r, index);
            });
            string wrong = ProblemOf(e);
            if (wrong != null)
                SMEditorGUI.Note(wrong, MessageType.Warning);

            GUILayout.Label("What One Gathers", EditorStyles.miniBoldLabel);
            if (e.prefab != null && ThingsOn.Prefabs(new[] { e.prefab }).Count == 0)
            {
                FindList.One(p.FindPropertyRelative("gives"));
                DungeonFields.Range(p.FindPropertyRelative("count"), "How Many", SMEditorGUI.TooltipOf(p.FindPropertyRelative("count")), "of it", 1);
            }
            else
                ThingsOn.Draw(LotsOf(e));

            CaveDepthSettings depths = stage.depth ?? new CaveDepthSettings();
            if (SMEditorGUI.Section(Keys + "Deep", "How Deep", $"{e.depth.min:0.#}-{e.depth.max:0.#}", true, "Depth is counted in floors, more or less: 0 is the top. Deeper and harder caves count as deeper."))
                DepthTrack.Draw(p, depths, CaveDepthChart.BottomOf(depths), Leaf);
            float best = IsOn(e) ? BestShare(e) : 0f;
            if (SMEditorGUI.Section(Keys + "Often", "How Often", IsOn(e) ? $"up to {SMEditorGUI.Percent(best)}" : "never"))
            {
                SerializedProperty weight = p.FindPropertyRelative("weight");
                var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Weight", SMEditorGUI.TooltipOf(weight))));
                SMEditorGUI.Number(row.Left(46f, 8f), weight, SMEditorGUI.TooltipOf(weight));
                SMEditorGUI.Bar(SMEditorGUI.Middle(row.rest, 14f), best, SMEditorGUI.Percent(best), Leaf, $"Its share of the plants where it is most common (depth {e.peakDepth:0.#}).");
                DungeonFields.Number(p.FindPropertyRelative("grottoAffinity"), "In Grottos", "× as often");
                EditorGUILayout.PropertyField(p.FindPropertyRelative("levels"), new GUIContent("On Levels That Are"));
            }
            if (SMEditorGUI.Section(Keys + "Grows", "Where It Grows", Where(e), false))
            {
                SerializedProperty mount = p.FindPropertyRelative("mount");
                Rect all = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Grows On", SMEditorGUI.TooltipOf(mount)));
                bool wall = (mount.intValue & (int)CaveMount.Wall) != 0;
                if (GUI.Toggle(new Rect(all.x, all.y, all.width * 0.5f, all.height), !wall, "The Floor", EditorStyles.miniButtonLeft) == wall && wall)
                    mount.intValue = (int)CaveMount.Floor;
                if (GUI.Toggle(new Rect(all.x + all.width * 0.5f, all.y, all.width * 0.5f, all.height), wall, "Walls", EditorStyles.miniButtonRight) != wall && !wall)
                    mount.intValue = (int)CaveMount.Wall;
                SerializedProperty patches = p.FindPropertyRelative("patches");
                DungeonFields.Range(patches, "Together", SMEditorGUI.TooltipOf(patches), "near each other", 1);
                if (e.patches.max > 1)
                    DungeonFields.Cells(p.FindPropertyRelative("spread"), "Within", profile != null ? profile.cellSize : 1.5f);
                DungeonFields.Range(p.FindPropertyRelative("size"), "Size", SMEditorGUI.TooltipOf(p.FindPropertyRelative("size")), "× its model");
            }
            DungeonFields.Number(p.FindPropertyRelative("regrowMinutes"), "Grows Back", e.regrowMinutes <= 0f ? "never" : "minutes of play after");
            SMEditorGUI.AssetField(p.FindPropertyRelative("prefab"), new GUIContent("Own Model", SMEditorGUI.TooltipOf(p.FindPropertyRelative("prefab"))), null);
        }

        // ------------------------------------------------------------------ menus

        /// <summary>The built-in models with something on them that grows, the cave's own first.</summary>
        private static IEnumerable<PropModels.Model> Models => PropModels.All.Where(m => ThingsOn.Model(m.Kind).Any(l => l.Grows)).OrderBy(m => m.Group == PropModels.CavePlants ? 0 : 1).ThenBy(m => m.Group).ThenBy(m => m.Name);

        private static string MenuName(PropModels.Model m) => (m.Group == PropModels.CavePlants ? "" : "From Above Ground/") + m.Name.Replace('/', '-');

        private void ModelMenu(Rect under, int index)
        {
            CavePlantEntry e = Kinds[index];
            var menu = new GenericMenu();
            foreach (PropModels.Model m in Models)
            {
                PropModels.Model to = m;
                menu.AddItem(new GUIContent(MenuName(m)), m.Kind == e.model, () => Change("Another plant", () =>
                {
                    // (A name that was only the old model's becomes the new one's.)
                    if (PropModels.TryGet(e.model, out PropModels.Model was) && string.Equals(e.name, was.Name, StringComparison.OrdinalIgnoreCase))
                        e.name = Free(to.Name);
                    e.model = to.Kind;
                    e.mount = PropBox.Of(to.Kind).Body == PropBody.Wall ? CaveMount.Wall : CaveMount.Floor;
                }));
            }
            menu.DropDown(under);
        }

        protected override void Add(GenericMenu menu, Rect under)
        {
            List<CavePlantEntry> missing = CaveDefaults.Plants().Where(b => !Kinds.Exists(e => e != null && e.model == b.model && e.prefab == null)).ToList();
            Item(menu, missing.Count == 0 ? "All Built-In Ones Are There" : $"The Built-In Ones That Are Missing ({missing.Count})", missing.Count > 0, () => AddEntries(missing.Cast<object>().ToArray()));
            menu.AddSeparator("");
            foreach (PropModels.Model m in Models)
            {
                PropModels.Model of = m;
                menu.AddItem(new GUIContent(MenuName(m)), false, () =>
                {
                    CavePlantEntry e = CaveDefaults.Plants().Find(b => b.model == of.Kind) ?? new CavePlantEntry { name = of.Name, model = of.Kind, mount = PropBox.Of(of.Kind).Body == PropBody.Wall ? CaveMount.Wall : CaveMount.Floor };
                    e.name = Free(e.name);
                    AddEntries(e);
                });
            }
            List<GameObject> chosen = SMEditorGUI.AssetsOf<GameObject>(Selection.objects, EditorUtility.IsPersistent);
            if (chosen.Count > 0)
                Item(menu, chosen.Count > 1 ? $"The {chosen.Count} Selected Prefabs" : "The Selected Prefab", true, () => AddPrefabs(chosen));
        }

        protected override void Drop(List<GameObject> prefabs) => Later(() => AddPrefabs(prefabs));

        /// <summary>Prefabs become plants that give what their names speak of ("Nightcap_01").</summary>
        private void AddPrefabs(List<GameObject> prefabs)
        {
            var more = new List<object>();
            foreach (GameObject g in prefabs)
            {
                var e = new CavePlantEntry { name = Free(PropGuess.NameOf(g.name)), prefab = g, gives = new Find("") };
                if (ThingGuess.Of(g.name, out string id, out ItemSO item) || Named(g.name, out id))
                {
                    e.gives.item = item;
                    e.gives.id = item != null ? "" : id;
                }
                more.Add(e);
            }
            AddEntries(more.ToArray());
        }

        /// <summary>The herb a name speaks of.</summary>
        private static bool Named(string name, out string id)
        {
            List<string> words = PropGuess.WordsOf(name);
            GameItems.Entry herb = GameItems.All.Where(e => e.Group == "Herbs" && PropGuess.WordsOf(e.Name).Any(words.Contains)).OrderByDescending(e => PropGuess.WordsOf(e.Name).Count(words.Contains)).FirstOrDefault();
            id = herb?.Id ?? "";
            return herb != null;
        }

        protected override void Tools(GenericMenu menu)
        {
            menu.AddItem(new GUIContent("Try It: Count Them In 12 Caves"), false, Try);
            menu.AddSeparator("");
            Sort("Sort/By Depth", l => l.OrderBy(e => e.peakDepth).ThenBy(e => e.depth.min));
            Sort("Sort/By Name", l => l.OrderBy(e => e.name, StringComparer.OrdinalIgnoreCase));
            Sort("Sort/By Weight", l => l.OrderByDescending(e => IsOn(e) ? e.weight : -1f));
            menu.AddSeparator("");
            menu.AddItem(new GUIContent("Back To The Built-In Ones..."), false, () =>
            {
                if (EditorUtility.DisplayDialog("Cave plants", $"Take the {Kinds.Count} plants of '{stage.name}' out? The built-in ones grow there again.", "Take Them Out", "Cancel"))
                    SMEditorGUI.Change(stage, "Built-in cave plants", () => stage.plants.kinds.Clear());
            });

            void Sort(string name, Func<List<CavePlantEntry>, IEnumerable<CavePlantEntry>> by) =>
                menu.AddItem(new GUIContent(name), false, () => Change("Sort", () => stage.plants.kinds = by(Kinds.Where(e => e != null).ToList()).ToList()));
        }

        // ------------------------------------------------------------------ trying

        protected override string Tried => "cave";

        protected override DungeonProfile ToTry(out bool madeForIt)
        {
            madeForIt = profile == null;
            if (!madeForIt)
                return profile;
            var made = ScriptableObject.CreateInstance<DungeonProfile>();
            CaveDefaults.ApplyProfile(made);
            made.customStages = new List<DungeonStageAsset> { stage };
            return made;
        }

        protected override void Find(DungeonLayout layout, CompiledProfile compiled, Action<string> found)
        {
            CaveRules rules = stage.Rules;
            foreach (Placement p in layout.Placements)
                if (CavePlacements.IsPlant(p) && rules.Plant(p.Entry) != null)
                    found(rules.Plant(p.Entry).name);
        }
    }
}
#endif
