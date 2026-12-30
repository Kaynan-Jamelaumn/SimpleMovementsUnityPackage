#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralCaves.EditorTools
{
    /// <summary>
    /// Inspector of a cave's resources: a chart of what is found how deep, and every deposit with its picture (see
    /// <see cref="CaveResourceList"/>).
    /// </summary>
    [CustomEditor(typeof(CaveResourceTable))]
    public class CaveResourceTableEditor : Editor
    {
        private CaveResourceList list;
        private UsedBy users;

        private void OnEnable()
        {
            list = new CaveResourceList(Repaint);
            users = new UsedBy(target, p => CaveSetupMenu.StageOf(p) != null ? CaveSetupMenu.StageOf(p).resources : null, (p, t) =>
            {
                // (The table is the stage's: that is what changes.)
                CaveMiningStage stage = CaveSetupMenu.StageOf(p);
                SMEditorGUI.Change(stage, "Resources", () => stage.resources = (CaveResourceTable)t);
            }, p => CaveSetupMenu.StageOf(p) != null);
        }

        private void OnDisable() => list?.Dispose();

        public override void OnInspectorGUI()
        {
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                list.Set((CaveResourceTable)target, users.First);
                list.DrawChart();
                GUILayout.Space(4f);
                list.DrawStacked(8f);
                users.Draw();
            }
        }
    }

    /// <summary>
    /// Inspector of what makes a dungeon a cave to mine in: which caves use it, what their rock holds how deep, and everything else
    /// about them in sections - depth, deposits, special chambers, rock formations, creatures, what is kept between visits.
    /// </summary>
    [CustomEditor(typeof(CaveMiningStage))]
    public class CaveMiningStageEditor : Editor
    {
        private const string Keys = "CaveStage.";

        private CaveDepthChart chart;
        private CavePlantList plants;
        private UsedBy users;
        private List<CaveResourceEntry> builtIn;
        private List<string> problems = new List<string>();
        private double lookAgain;

        private void OnEnable()
        {
            chart = new CaveDepthChart(Repaint);
            plants = new CavePlantList(Repaint);
            PropPictures.Made += Repaint;
            users = new UsedBy(target, CaveSetupMenu.StageOf, (p, t) =>
            {
                CaveMiningStage was = CaveSetupMenu.StageOf(p);
                p.customStages ??= new List<DungeonStageAsset>();
                p.customStages.RemoveAll(s => s == null || s == was);
                if (t != null)
                    p.customStages.Add((CaveMiningStage)t);
                lookAgain = 0.0;
            });
        }

        private void OnDisable()
        {
            chart?.Dispose();
            plants?.Dispose();
            PropPictures.Made -= Repaint;
        }

        private SerializedProperty P(string path) => serializedObject.FindProperty(path);

        private DungeonProfile cave;
        private float Cell => cave != null ? cave.cellSize : 1.5f;

        public override void OnInspectorGUI()
        {
            var stage = (CaveMiningStage)target;
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                serializedObject.Update();
                if (Event.current.type == EventType.Layout)
                    Look(stage);
                if (cave == null)
                    SMEditorGUI.Note("No cave uses it yet. It is what makes a dungeon a cave to mine in: give it to one at the end of this inspector, or make a whole cave.", MessageType.Info);
                else
                    DungeonCard.Draw(cave);
                DrawHolds(stage);
                DrawDepth(stage);
                DrawDeposits();
                DrawChambers(stage);
                DrawPlants(stage);
                DrawFormations();
                DrawCreatures(stage);
                DrawVisits();
                DrawPassages();
                if (SMEditorGUI.Section(Keys + "Everything", "Everything", null, false, "Every setting under its own name."))
                    DrawPropertiesExcluding(serializedObject, "m_Script");
                serializedObject.ApplyModifiedProperties();
                users.Draw();
            }
        }

        private void Look(CaveMiningStage stage)
        {
            chart.Set(Holds(stage), stage.depth, stage.chambers);
            if (EditorApplication.timeSinceStartup < lookAgain)
                return;
            lookAgain = EditorApplication.timeSinceStartup + 1.0;
            cave = users.First;
            problems = CaveSetupMenu.CheckRules("", stage.MakeRules()).Select(p => char.ToUpperInvariant(p[2]) + p.Substring(3)).ToList();
            if (cave != null && CaveMiningStage.CountIn(cave) > 1)
                problems.Add($"'{cave.name}' has more than one mining stage: only the first counts.");
        }

        /// <summary>The deposits of its table, or the built-in ones.</summary>
        private List<CaveResourceEntry> Holds(CaveMiningStage stage) =>
            stage.resources != null && stage.resources.entries != null && stage.resources.entries.Count > 0 ? stage.resources.entries : builtIn ??= CaveDefaults.Resources();

        // ------------------------------------------------------------------ what the rock holds

        private void DrawHolds(CaveMiningStage stage)
        {
            if (!SMEditorGUI.Section(Keys + "Holds", "What The Rock Holds", $"{Holds(stage).Count(e => e != null && e.enabled && e.weight > 0f)} kinds"))
                return;
            SMEditorGUI.AssetField(P("resources"), new GUIContent("Deposits", SMEditorGUI.TooltipOf(P("resources"))), () =>
            {
                CaveResourceTable made = CaveResourceTable.CreateDefault();
                AssetDatabase.CreateAsset(made, Beside(stage, stage.name + " Resources"));
                AssetDatabase.SaveAssets();
                return made;
            }, "Makes a table of its own with all the built-in deposits, to change them.");
            if (stage.resources == null || stage.resources.entries.Count == 0)
                SMEditorGUI.Explain("The built-in ones: every ore, stone, earth and gemstone of the Crafting Database.");
            foreach (string p in problems)
                SMEditorGUI.Note(p, MessageType.Warning);
            int hit = chart.Draw(-1);
            if (hit >= 0)
                Repaint();
            chart.DrawFound(6);
        }

        private static string Beside(Object asset, string name)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            string folder = string.IsNullOrEmpty(path) ? SMAssetsEditor.Folder(SMAssets.Dungeons) : System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            return AssetDatabase.GenerateUniqueAssetPath($"{folder}/{SMAssetsEditor.CleanFileName(name)}.asset");
        }

        // ------------------------------------------------------------------ how deep it counts

        private void DrawDepth(CaveMiningStage stage)
        {
            if (!SMEditorGUI.Section(Keys + "Depth", "How Deep It Is", $"to depth {CaveDepthChart.BottomOf(stage.depth):0.#}", false, "The depth of a place decides what its rock holds and how tough its creatures are."))
                return;
            CaveDepthSettings s = stage.depth;
            DungeonFields.Number(P("depth.perLevel"), "Each Floor Down", "deeper");
            DungeonFields.Number(P("depth.acrossLevel"), "Across A Floor", "deeper at its far end");
            DungeonFields.Number(P("depth.perDeeperCave"), "The Cave Below", "deeper than the one above");
            DungeonFields.Number(P("depth.perDifficulty"), "Harder Caves", "deeper for each point");
            SerializedProperty bands = P("depth.bandStarts");
            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Bands Begin", SMEditorGUI.TooltipOf(bands))));
            Vector3 v = bands.vector3Value;
            float wide = Mathf.Min(46f, (row.rest.width - 8f) / 3f);
            for (int i = 0; i < 3; i++)
            {
                Rect r = row.Left(wide);
                v[i] = Mathf.Max(0f, EditorGUI.FloatField(r, v[i]));
                SMEditorGUI.Tip(r, i == 0 ? "Where Medium begins. Above it is Shallow." : i == 1 ? "Where Deep begins." : "Where Abyssal begins.");
            }
            if (v != bands.vector3Value)
                bands.vector3Value = v;
            if (row.rest.width > 124f)
                GUI.Label(row.rest, SMEditorGUI.Text("medium, deep, abyssal"), SMEditorGUI.MutedLine);
            DungeonFields.Number(P("depth.maxDepth"), "Bottom", s.maxDepth <= 0f ? "0 = there is none" : "nothing counts as deeper");
            if (!(v.x <= v.y && v.y <= v.z))
                SMEditorGUI.Note("The bands have to begin one after the other: medium, then deep, then abyssal.", MessageType.Warning);

            // What that comes to in a cave as people find it.
            GUILayout.Space(4f);
            int floors = cave != null ? Mathf.Clamp(cave.sizeClasses != null && cave.sizeClasses.Length > 0 ? cave.sizeClasses.Max(c => Mathf.Max(c.floorCount.y, 0)) : cave.floorCount.y, 1, 6) : 4;
            var scale = new DepthScale(s, CaveDepthChart.BottomOf(s));
            for (int f = 0; f <= floors; f++)
            {
                bool below = f == floors;
                float from = Mathf.Min(scale.End, below ? s.perDeeperCave : f * s.perLevel), to = Mathf.Min(scale.End, from + s.acrossLevel);
                Rect line = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(false, 15f), SMEditorGUI.Text(below ? "Cave Below, Floor 0" : $"Floor {f}", below ? "The top floor of the cave that the deepest passage leads to." : "In an ordinary cave of normal difficulty."), SMEditorGUI.MutedLine);
                SMEditorGUI.Paint(line, SMEditorGUI.GrooveColor);
                float a = scale.At(from) * line.width, b = Mathf.Max(a + 3f, scale.At(to) * line.width);
                SMEditorGUI.Paint(new Rect(line.x + a, line.y + 3f, b - a, line.height - 6f), SMEditorGUI.Accent);
                scale.DrawLines(line);
                SMEditorGUI.Tip(line, $"Depth {from:0.##} to {to:0.##}: {s.Band(from)}{(s.Band(to) != s.Band(from) ? " to " + s.Band(to) : "")}.");
            }
            scale.DrawNames(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(false, 15f), SMEditorGUI.Text(" ")), -1f);
        }

        // ------------------------------------------------------------------ deposits, chambers

        private void Area(string path, string label)
        {
            SerializedProperty p = P(path);
            DungeonFields.Number(p, label, $"cells = {p.intValue * Cell * Cell:0} m²");
        }

        private void DrawDeposits()
        {
            if (!SMEditorGUI.Section(Keys + "Deposits", "How Many Deposits", $"{P("deposits.perHundredCells").floatValue:0.#} per {100f * Cell * Cell:0} m²", false))
                return;
            DungeonFields.Slider(P("deposits.perHundredCells"), "How Many", 0f, 6f, $"on {100f * Cell * Cell:0} m²", "Deposits for each 100 cells of an ordinary chamber. 0.8 to 2.5 is usual.");
            DungeonFields.Chance(P("deposits.morePerDepth"), "More With Depth", "How many more there are for each point of depth: about a floor down.");
            DungeonFields.Chance(P("deposits.wallShare"), "In The Walls", "The share of deposits in the walls; the others stand on the floor (where a deposit may be in both).");
            DungeonFields.Cells(P("deposits.spacing"), "Apart", Cell);
            DungeonFields.Range(P("deposits.wallHeight"), "Height In Walls", SMEditorGUI.TooltipOf(P("deposits.wallHeight")), "m off the floor");
            DungeonFields.Cells(P("deposits.clearOfArrival"), "Clear Way In", Cell);
            DungeonFields.Number(P("deposits.maxPerLevel"), "At Most", "on one floor");
            DungeonFields.Toggle(P("deposits.cavesOnly"), "Only In Caves");
        }

        private static void Head(string title, string about)
        {
            GUILayout.Space(4f);
            GUI.Label(EditorGUILayout.GetControlRect(false, 17f), SMEditorGUI.Text(title, about), EditorStyles.boldLabel);
            SMEditorGUI.Explain(about);
        }

        private void DrawChambers(CaveMiningStage stage)
        {
            if (!SMEditorGUI.Section(Keys + "Chambers", "Special Chambers", "veins, grottos, hoards", false))
                return;
            Head("Rich Veins", "Mining areas: a chamber whose walls are full of ore.");
            DungeonFields.Chance(P("chambers.richVeinChance"), "On A Floor");
            DungeonFields.Range(P("chambers.richVeinsPerLevel"), "How Many", SMEditorGUI.TooltipOf(P("chambers.richVeinsPerLevel")), "if it has any");
            Area("chambers.richVeinMinCells", "In Chambers From");
            DungeonFields.Number(P("chambers.richVeinDensity"), "Deposits", "× an ordinary chamber's", null, 1f);
            DungeonFields.Number(P("chambers.richVeinDepthBonus"), "Ores As From", "deeper");
            Head("Crystal Grottos", "Glowing crystals and gemstone veins, from the medium depths down.");
            DungeonFields.Chance(P("chambers.grottoChance"), "On A Floor");
            Area("chambers.grottoMinCells", "In Chambers From");
            DungeonFields.Number(P("chambers.grottoDensity"), "Deposits", "× an ordinary chamber's", null, 1f);
            DungeonFields.Number(P("chambers.grottoDepthBonus"), "Gems As From", "deeper");
            Head("Guarded Hoards", "What bosses, guardians and treasure rooms sit on; and rich veins with guardians of their own.");
            DungeonFields.Chance(P("chambers.guardedChance"), "Guarded Veins");
            DungeonFields.Number(P("chambers.hoardDensity"), "Deposits", "× an ordinary chamber's", null, 1f);
            DungeonFields.Number(P("chambers.hoardDepthBonus"), "Ores As From", "deeper");
        }

        // ------------------------------------------------------------------ what grows there

        private void DrawPlants(CaveMiningStage stage)
        {
            SerializedProperty on = P("plants.enabled");
            int kinds = stage.plants.kinds != null && stage.plants.kinds.Count > 0 ? stage.plants.kinds.Count(e => e != null && e.enabled && e.weight > 0f) : CaveDefaults.Plants().Count;
            if (!SMEditorGUI.Section(Keys + "Plants", "What Grows There", on.boolValue ? $"{kinds} kinds" : "nothing", true, "Herbs, mushrooms, moss and berries that players gather, for alchemy and to eat."))
                return;
            DungeonFields.Toggle(on, "Plants");
            if (!on.boolValue)
                return;
            string area = $"on {100f * Cell * Cell:0} m²";
            DungeonFields.Slider(P("plants.perHundredCells"), "How Many", 0f, 6f, area, "Patches of plants for each 100 cells of an ordinary chamber.");
            DungeonFields.Number(P("plants.grottoDensity"), "In Grottos", "× as many");
            DungeonFields.Cells(P("plants.spacing"), "Apart", Cell);
            DungeonFields.Number(P("plants.maxPerLevel"), "At Most", "on one floor");
            float back = P("plants.regrowScale").floatValue;
            DungeonFields.Number(P("plants.regrowScale"), "They Grow Back", back <= 0f ? "never" : Mathf.Approximately(back, 1f) ? "× the time each one says" : $"× their time ({(back < 1f ? "faster" : "slower")})");
            GUILayout.Space(3f);
            // (The list edits the stage by itself.)
            serializedObject.ApplyModifiedProperties();
            plants.Set(stage, cave);
            plants.Draw();
            serializedObject.Update();
        }

        // ------------------------------------------------------------------ rocks, creatures, visits, ways

        private void DrawFormations()
        {
            SerializedProperty on = P("formations.enabled");
            if (!SMEditorGUI.Section(Keys + "Formations", "Rock Formations", on.boolValue ? null : "none", false, "Stalagmites, columns, boulders, crystals, stalactites and rubble."))
                return;
            DungeonFields.Toggle(on, "Formations");
            if (!on.boolValue)
                return;
            string area = $"on {100f * Cell * Cell:0} m²";
            DungeonFields.Slider(P("formations.standingPerHundredCells"), "Standing", 0f, 8f, area);
            DungeonFields.Chance(P("formations.boulderShare"), "Of Them Boulders");
            DungeonFields.Slider(P("formations.stalactitesPerHundredCells"), "Hanging", 0f, 20f, area);
            DungeonFields.Slider(P("formations.rubblePerHundredCells"), "Rubble", 0f, 20f, area);
            DungeonFields.Slider(P("formations.grottoCrystalsPerHundredCells"), "Grotto Crystals", 0f, 24f, area);
            DungeonFields.Slider(P("formations.grottoLights"), "Grotto Lights", 0f, 6f);
            DungeonFields.Number(P("formations.grottoLightRange"), "Their Range", "m", null, 1f);
            DungeonFields.Cells(P("formations.minWallDistance"), "From Walls", Cell);
            DungeonFields.Cells(P("formations.spacing"), "Apart", Cell);
            DungeonFields.Number(P("formations.columnMaxCeiling"), "Columns Up To", "m high ceilings", null, 2f);
            DungeonFields.Number(P("formations.stalactiteMinCeiling"), "Hanging From", "m high ceilings on", null, 2.5f);
            DungeonFields.Number(P("formations.headRoom"), "Head Room", "m under hanging rock", null, 1.8f);
            DungeonFields.Toggle(P("formations.colliders"), "Solid");
        }

        private void DrawCreatures(CaveMiningStage stage)
        {
            SerializedProperty on = P("creatures.depthToughness");
            if (!SMEditorGUI.Section(Keys + "Creatures", "Creatures", on.boolValue ? "tougher with depth" : "the same everywhere", false))
                return;
            DungeonFields.Toggle(on, "Tougher Deeper");
            if (!on.boolValue)
                return;
            DungeonFields.Number(P("creatures.endurancePerBand"), "Endurance", "more in each band");
            DungeonFields.Number(P("creatures.defensePerBand"), "Defense", "more in each band");
            DungeonFields.Number(P("creatures.damagePercentPerBand"), "Damage", "% more in each band");
            CaveEnemySettings s = stage.creatures;
            SMEditorGUI.Explain($"In the abyss (three bands down): +{s.endurancePerBand * 3f:0.#} endurance, +{s.defensePerBand * 3f:0.#} defense, +{s.damagePercentPerBand * 3f:0.#} % damage. Which creatures there are is up to the cave's Mobs.");
        }

        private void DrawVisits()
        {
            SerializedProperty keep = P("persistence.keepState");
            if (!SMEditorGUI.Section(Keys + "Visits", "Between Visits", keep.boolValue ? "kept" : "new each time", false))
                return;
            DungeonFields.Toggle(keep, "Remember It");
            if (!keep.boolValue)
                return;
            DungeonFields.Number(P("persistence.creaturesReturnMinutes"), "Creatures Return", P("persistence.creaturesReturnMinutes").floatValue <= 0f ? "never" : "minutes of play after");
            DungeonFields.Number(P("persistence.lootReturnMinutes"), "Chests Refill", P("persistence.lootReturnMinutes").floatValue <= 0f ? "never" : "minutes of play after");
            float grow = P("persistence.regrowScale").floatValue;
            DungeonFields.Number(P("persistence.regrowScale"), "Deposits Grow", grow <= 0f ? "never again" : Mathf.Approximately(grow, 1f) ? "× the time each one says" : $"× their time ({(grow < 1f ? "faster" : "slower")})");
        }

        private void DrawPassages()
        {
            SerializedProperty on = P("passages.naturalPassages");
            if (!SMEditorGUI.Section(Keys + "Passages", "Ways In And Down", on.boolValue ? "rock passages" : "portals", false))
                return;
            DungeonFields.Toggle(on, "Rock Passages");
            SMEditorGUI.Explain("Up towards daylight, down into the dark - where the cave's theme has no portal of its own.");
            EditorGUI.BeginChangeCheck();
            Color c = EditorGUI.ColorField(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Daylight", SMEditorGUI.TooltipOf(P("passages.daylight"))), P("passages.daylight").colorValue);
            if (EditorGUI.EndChangeCheck())
                P("passages.daylight").colorValue = c;
            DungeonFields.Slider(P("passages.daylightIntensity"), "Its Strength", 0f, 8f);
            DungeonFields.Slider(P("passages.fadeSeconds"), "Fades Out In", 0.1f, 2f, "s");
            SMEditorGUI.AssetField(P("passages.passageSound"), new GUIContent("Sound", SMEditorGUI.TooltipOf(P("passages.passageSound"))), null);
        }
    }

    /// <summary>
    /// Inspector of a cave mouth in the world: which caves are behind it, how deep and how hard they are, who goes in together, and
    /// what the mouth looks like (it is only built when play begins).
    /// </summary>
    [CustomEditor(typeof(CaveEntrance))]
    public class CaveEntranceEditor : Editor
    {
        private const string Keys = "CaveMouth.";

        private readonly PropTurntable turntable = new PropTurntable();
        private DungeonsBehind behind;
        private Action later;

        private void OnEnable()
        {
            behind = new DungeonsBehind(serializedObject, "profile", "variants", p => CaveSetupMenu.StageOf(p) != null);
            PropPictures.Made += Repaint;
        }

        private void OnDisable()
        {
            PropPictures.Made -= Repaint;
            turntable.Dispose();
        }

        private SerializedProperty P(string path) => serializedObject.FindProperty(path);

        public override void OnInspectorGUI()
        {
            var entrance = (CaveEntrance)target;
            bool prefab = EditorUtility.IsPersistent(entrance) || EditorSceneManager.IsPreviewSceneObject(entrance);
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                serializedObject.Update();
                if (Event.current.type == EventType.Layout)
                    behind.Read();
                if (Application.isPlaying && !prefab)
                    DrawNow(entrance);
                DrawBehind();
                DrawWhich(entrance, prefab);
                DrawWho();
                DrawMouth(entrance);
                if (SMEditorGUI.Section(Keys + "Everything", "Everything", null, false, "Every setting under its own name."))
                    DrawPropertiesExcluding(serializedObject, "m_Script");
                serializedObject.ApplyModifiedProperties();
                Action now = later;
                later = null;
                now?.Invoke();
            }
        }

        private void DrawNow(CaveEntrance entrance)
        {
            if (!SMEditorGUI.Section(Keys + "Now", "Now", entrance.IsBuilt ? "built" : "not built"))
                return;
            GUI.Label(EditorGUILayout.GetControlRect(), entrance.EffectiveName, EditorStyles.boldLabel);
            CombatEntity local = PlayerLocator.Local;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
            float half = (row.rest.width - 4f) * 0.5f;
            if (GUI.Button(row.Left(half), SMEditorGUI.Text("Build It Again", "Builds the mouth anew with the settings below, on the ground as it is now.")))
                later += entrance.Build;
            using (new EditorGUI.DisabledScope(local == null || entrance.Portal == null || !GameNet.NetAuthority.IsServer))
                if (GUI.Button(row.rest, SMEditorGUI.Text("Send Me In", "The local player goes into the cave.")))
                    later += () => entrance.Portal.TryEnter(PlayerLocator.MovableRoot(local));
        }

        // ------------------------------------------------------------------ the caves behind it

        private void DrawBehind()
        {
            if (!SMEditorGUI.Section(Keys + "Behind", "What Is Behind It", behind.Count > 1 ? $"one of {behind.Count}" : null, true, "The cave it leads to. With several, each mouth leads to one of them, always the same."))
                return;
            if (behind.Count == 0)
                SMEditorGUI.Note("It leads nowhere yet: choose a cave, or make one.", MessageType.Warning);
            for (int i = 0; i < behind.All.Count; i++)
            {
                DungeonProfile p = behind.All[i];
                if (CaveSetupMenu.StageOf(p) == null && SMEditorGUI.Note($"'{p.name}' is no cave to mine in: it has no mining stage, so no ores, no rock formations and no way out into the daylight.", MessageType.Warning, "Give It One", "Makes a Cave Mining Stage with the built-in deposits and gives it to the dungeon."))
                    later += () => MakeACave(p);
            }
            behind.DrawCards(ref later);
            behind.DrawAdd(ref later, "Or drop caves here", menu => menu.AddItem(new GUIContent("New Cave..."), false, () =>
            {
                string folder = DungeonSetupMenu.PickAssetFolder("Folder for the cave assets", "Caves");
                if (folder == null)
                    return;
                CaveSetupMenu.CaveAssets made = CaveSetupMenu.CreateAssets(folder);
                AssetDatabase.SaveAssets();
                behind.Add(made.Profile);
                serializedObject.Update();
                if (P("manager").objectReferenceValue == null)
                    P("manager").objectReferenceValue = made.Manager;
                serializedObject.ApplyModifiedProperties();
            }));
            SMEditorGUI.AssetField(P("manager"), new GUIContent("Manager", SMEditorGUI.TooltipOf(P("manager"))), null);
            if (P("dungeonOrigin").vector3Value.y > -1000f && SMEditorGUI.Note("Its cave would be built close to the world, and stick out of the ground.", MessageType.Warning, "Move It Down", "Ten kilometres below the world."))
                P("dungeonOrigin").vector3Value = new Vector3(0f, -10000f, 0f);
        }

        private static void MakeACave(DungeonProfile p)
        {
            var stage = CreateInstance<CaveMiningStage>();
            AssetDatabase.CreateAsset(stage, DungeonParts.PathFor(p, p.name + " Mining Stage"));
            AssetDatabase.SaveAssets();
            SMEditorGUI.Change(p, "Mining stage", () => (p.customStages ??= new List<DungeonStageAsset>()).Add(stage));
        }

        private void DrawWhich(CaveEntrance entrance, bool prefab)
        {
            SerializedProperty named = P("caveName"), seed = P("seed");
            if (!SMEditorGUI.Section(Keys + "Which", "How Large, How Hard", prefab ? null : entrance.EffectiveName, true, "What the cave behind this mouth is like."))
                return;
            RequestFields.Size(P("size"), behind.First);
            RequestFields.Difficulty(P("difficulty"));
            DungeonFields.Toggle(P("worldDifficulty"), "Harder Far Out", SMEditorGUI.TooltipOf(P("worldDifficulty")));
            RequestFields.Seed(seed, "by its place");
            DungeonFields.Words(named, "Name");
            if (string.IsNullOrWhiteSpace(named.stringValue))
                SMEditorGUI.Explain(prefab ? "Each mouth gets a name by its place, always the same." : $"Without one it is called '{entrance.EffectiveName}', by its {(seed.intValue == 0 ? "place" : "seed")}.");
        }

        // (In the order of PortalSharing.)
        private static readonly string[] sharings = { "Every Group Gets Its Own", "Everybody Shares One" };
        private static readonly string[] sharingMeans =
        {
            "Who goes in together is among themselves. What they mine and slay is kept for the next visit all the same.",
            "Whoever goes in while a visit is going joins those who are inside.",
        };

        private void DrawWho()
        {
            int most = P("maxPlayers").intValue;
            if (!SMEditorGUI.Section(Keys + "Who", "Who Goes In", most == 0 ? "anybody" : most == 1 ? "one alone" : $"up to {most}", false, "How many players may be inside, and with whom."))
                return;
            DungeonFields.Number(P("maxPlayers"), "At Most", most == 0 ? "players (0 = any number)" : most == 1 ? "player: alone" : "players at once");
            DungeonFields.Choice(P("sharing"), "Together", sharings, sharingMeans);
            DungeonFields.Number(P("bringPartyWithin"), "Takes Along", P("bringPartyWithin").floatValue <= 0f ? "m (0 = nobody else)" : "m: party members this near");
        }

        // ------------------------------------------------------------------ the mouth

        private void DrawMouth(CaveEntrance entrance)
        {
            SerializedProperty build = P("buildMouth"), themed = P("useThemeMaterial");
            if (!SMEditorGUI.Section(Keys + "Mouth", "The Mouth", build.boolValue ? $"{entrance.width:0.#} × {entrance.height:0.#} m" : "your own", true))
                return;
            DungeonFields.Toggle(build, "Build One", "Makes the rock mouth: an arch of boulders, a short tunnel, a hill behind. Off = only the way in, for a mouth you modelled: put this where its tunnel ends.");
            if (!build.boolValue)
                SMEditorGUI.Explain("Only the way in: put this object where the tunnel of your own mouth ends, its blue arrow facing out.");
            else
            {
                DungeonTheme theme = behind.First != null ? behind.First.theme : null;
                Material rock = themed.boolValue && theme != null ? theme.caveWall : null;
                Color color = rock != null ? rock.color : entrance.rockColor;
                Rect picture = EditorGUILayout.GetControlRect(false, Mathf.Clamp(SMEditorGUI.Width * 0.5f, 130f, 220f));
                turntable.Draw(picture, $"mouth {entrance.width:0.0} {entrance.height:0.0} {entrance.depth:0.0} {entrance.EffectiveSeed} {ColorUtility.ToHtmlStringRGB(color)}", () => Mouth(entrance, color));
                SMEditorGUI.Explain("It is built when play begins, and fitted to the ground under it. Its blue arrow faces out.");
                DungeonFields.Slider(P("width"), "Wide", 1.6f, 8f, "m", SMEditorGUI.TooltipOf(P("width")));
                DungeonFields.Slider(P("height"), "High", 2.2f, 8f, "m", SMEditorGUI.TooltipOf(P("height")));
                DungeonFields.Slider(P("depth"), "Tunnel", 1.5f, 10f, "m");
                DungeonFields.Toggle(themed, "Rock Of The Cave", SMEditorGUI.TooltipOf(themed));
                if (rock == null)
                {
                    EditorGUI.BeginChangeCheck();
                    Color c = EditorGUI.ColorField(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Rock Colour", SMEditorGUI.TooltipOf(P("rockColor"))), P("rockColor").colorValue);
                    if (EditorGUI.EndChangeCheck())
                        P("rockColor").colorValue = c;
                }
            }
            DungeonFields.Slider(P("fadeSeconds"), "Goes Dark In", 0.1f, 3f, "s");
            SMEditorGUI.AssetField(P("sound"), new GUIContent("Sound", SMEditorGUI.TooltipOf(P("sound"))), null);
        }

        /// <summary>The mouth on level ground, in plain colours.</summary>
        private static PropDesign Mouth(CaveEntrance of, Color rock)
        {
            var d = new PropDesign(null, 1u, 0);
            CaveMouthBuilder.Meshes m = CaveMouthBuilder.Build(new CaveMouthBuilder.Shape { Style = CaveMouthBuilder.Style.Overworld, Width = of.width, Height = of.height, Depth = of.depth, Seed = of.EffectiveSeed });
            foreach (MeshBuffers part in new[] { m.Rock, m.Tunnel })
            {
                Put(part, CaveMouthBuilder.RockSurface, rock);
                Put(part, CaveMouthBuilder.DimSurface, CaveMaterials.Shade(rock, 0.42f));
                Put(part, CaveMouthBuilder.DarkSurface, CaveMaterials.Shade(rock, 0.12f));
                Put(part, CaveMouthBuilder.CurtainSurface, Color.black);
            }
            return d;

            void Put(MeshBuffers from, DungeonSurface surface, Color color)
            {
                List<int> corners = from.Triangles[(int)surface];
                d.Mesh.Paint(color);
                for (int i = 0; i + 2 < corners.Count; i += 3)
                    d.Mesh.Triangle(from.Vertices[corners[i]], from.Vertices[corners[i + 1]], from.Vertices[corners[i + 2]]);
            }
        }
    }

    /// <summary>A cave while players are in it: what it is, how much was mined, and what it remembers from earlier visits.</summary>
    [CustomEditor(typeof(CaveInstance))]
    public class CaveInstanceEditor : Editor
    {
        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            var cave = (CaveInstance)target;
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                GUI.Label(EditorGUILayout.GetControlRect(false, 20f), cave.DisplayName, SMEditorGUI.Title);
                SMEditorGUI.Explain((cave.IsBuilt ? "Built" : "Being built") + (cave.ChainDepth > 0 ? $", {cave.ChainDepth} cave{(cave.ChainDepth == 1 ? "" : "s")} below the first" : "") + (cave.IsReplica ? ", a copy of the server's" : "") + ".");
                Say("Deposits", $"{cave.DepositCount}");
                Say("Mined Now", $"{cave.LumpsMined} lumps");
                if (Application.isPlaying && PlayerLocator.Local != null)
                {
                    Vector3 at = PlayerLocator.Local.transform.position;
                    Say("The Player Is", $"{cave.DepthAt(at):0.0} deep ({cave.BandAt(at)})");
                }
                CaveStore.Record r = cave.Record;
                if (r == null || !SMEditorGUI.Section("CaveNow.Memory", "What It Remembers", $"visit {r.visits}"))
                    return;
                Say("Deposits Touched", $"{r.deposits.Count}");
                Say("Lumps Mined", $"{r.lumpsMined} in all visits");
                Say("Creatures Slain", $"{r.slain.Count}");
                Say("Chests Emptied", $"{r.taken.Count}");
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 22f), SMEditorGUI.Text("Forget It All", "The next visit finds the cave untouched. (What is built now stays as it is.)")))
                    CaveStore.Forget(cave.Key);
            }
        }

        private static void Say(string what, string value) => EditorGUI.LabelField(EditorGUILayout.GetControlRect(), what, value);
    }
}
#endif
