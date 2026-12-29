#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: the "Grass, Trees & Wind" section (how the whole world draws its grass and painted trees), how an object is
// drawn (its prefab or painted trees), rules of your own, and the checks that objects and ground covers share (see
// TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    private bool showVegetation;

    // ------------------------------------------------------------------ the section

    /// <summary>Contents of the "Grass, Trees & Wind" section.</summary>
    private void DrawVegetationSection(TerrainGenerator generator)
    {
        EditorGUILayout.HelpBox(
            "How the world's grass and painted trees are drawn. What grows where is set per biome: Biomes > a biome > Grass & Ground Cover, and an object's Drawn As. " +
            "Both use your painters: their kinds of grass and trees, their materials, wind, falling leaves and levels of detail.",
            MessageType.None);

        EditorGUILayout.LabelField("Grass & Ground Cover", EditorStyles.miniBoldLabel);
        EditorGUI.indentLevel++;
        DrawProp("enableGroundCover", "Grow Ground Cover");
        using (new EditorGUI.DisabledScope(!serializedObject.FindProperty("enableGroundCover").boolValue))
        {
            DrawProp("groundCoverDensity", "Density (x)");
            DrawProp("groundCoverDistance", "Distance (x)");
            DrawProp("groundCoverDetail", "Detail (x)");
            DrawProp("groundCoverShadows", "Shadows");
        }
        DrawWhereUsed(CountCovers(generator, out int coverBiomes), "ground cover", coverBiomes, "Drop prefabs of grass on a biome to grow some.");
        EditorGUI.indentLevel--;

        EditorGUILayout.Space(2);
        EditorGUILayout.LabelField("Painted Trees", EditorStyles.miniBoldLabel);
        EditorGUI.indentLevel++;
        DrawProp("paintedTreeDistance", "Distance (x)");
        DrawProp("paintedTreeDetail", "Detail (x)");
        DrawProp("paintedTreeShadows", "Shadows");
        DrawProp("paintedTreeLeaves", "Falling Leaves");
        DrawWhereUsed(CountPaintedTrees(generator, out int treeBiomes), "painted tree", treeBiomes, "Drop prefabs of trees on a biome, or set Drawn As of an object to Painted Tree.");
        EditorGUILayout.LabelField(generator.FullObjectDistance > 0f && (generator.FarObjectPartsSetting & FarObjectParts.Colliders) != 0
            ? $"Their colliders exist up to Full Object Distance ({generator.FullObjectDistance:0} units, see Objects) around every player: they stop players and cars, and shake when hit."
            : "Their colliders exist in every loaded chunk (Objects > Full Object Distance is off, or keeps colliders).", EditorStyles.wordWrappedMiniLabel);
        EditorGUI.indentLevel--;

        EditorGUILayout.Space(2);
        EditorGUILayout.LabelField("Wind", EditorStyles.miniBoldLabel);
        EditorGUI.indentLevel++;
        DrawProp("vegetationFollowsWeather", "Follow The Weather");
        EditorGUI.indentLevel--;

        ResetButtons("vegetation", VegetationRecommended, VegetationFields, null);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Grass Painter", "The window that paints grass by hand, on a Terrain or on meshes. Its kinds of grass are the ones used here.")))
            GrassPainterWindow.Open();
        if (GUILayout.Button(new GUIContent("Tree Painter", "The window that paints trees by hand. Its kinds of trees are the ones used here; wind and colliders of a kind are set there, too.")))
            TreePainterWindow.Open();
        EditorGUILayout.EndHorizontal();
        if (Application.isPlaying)
            DrawVegetationNumbers();
    }

    private static void DrawWhereUsed(int count, string what, int biomes, string how)
    {
        EditorGUILayout.LabelField(count == 0 ? $"   No {what} yet. {how}" : $"   {count} {what}{(count == 1 ? "" : "s")} in {biomes} biome{(biomes == 1 ? "" : "s")}.", EditorStyles.wordWrappedMiniLabel);
    }

    private static int CountCovers(TerrainGenerator generator, out int biomes) => Count(generator, i => i.groundCover?.Count(c => c != null && c.HasGrass) ?? 0, out biomes);

    private static int CountPaintedTrees(TerrainGenerator generator, out int biomes) => Count(generator, i => i.runtimeObjects?.Count(o => o != null && o.IsPaintedTree) ?? 0, out biomes);

    private static int Count(TerrainGenerator generator, Func<BiomeInstance, int> of, out int biomes)
    {
        int all = 0;
        biomes = 0;
        if (generator.BiomeDefinitions == null)
            return 0;
        foreach (BiomeInstance instance in generator.BiomeDefinitions)
        {
            int here = instance != null ? of(instance) : 0;
            all += here;
            biomes += here > 0 ? 1 : 0;
        }
        return all;
    }

    /// <summary>What the running world has of it.</summary>
    private void DrawVegetationNumbers()
    {
        var text = new StringBuilder();
        foreach (EndlessTerrain terrain in UnityVersionCompat.FindObjectsByType<EndlessTerrain>(FindObjectsInactive.Exclude))
        {
            if (terrain.GroundCover != null)
                text.Append($"Grass: {terrain.GroundCover.Tufts:N0} tufts in {terrain.GroundCover.Tiles} tiles of 64 x 64 m around the player, {terrain.GroundCover.Planting} being planted\n");
            if (terrain.PaintedTrees != null)
                text.Append($"Painted trees: {terrain.PaintedTrees.Count:N0} in the loaded chunks\n");
        }
        EditorGUILayout.HelpBox(text.Length > 0 ? text.ToString().TrimEnd() : "Nothing has grown yet.", MessageType.None);
        Repaint();
    }

    // ------------------------------------------------------------------ how an object is drawn

    private void DrawDrawnAs(TerrainGenerator generator, int b, int o, SerializedProperty obj, BiomeObject def, string key)
    {
        SerializedProperty drawn = obj.FindPropertyRelative("drawnAs"), kind = obj.FindPropertyRelative("treeKind");
        EditorGUI.BeginChangeCheck();
        Rel(obj, "drawnAs", "Drawn As");
        bool painted = drawn.enumValueIndex == (int)PlacedObjectDrawing.PaintedTree;
        if (EditorGUI.EndChangeCheck() && painted && kind.objectReferenceValue == null && def.terrainObject != null)
        {
            PaintObject(generator, b, o);
            GUIUtility.ExitGUI(); // an asset was made: this event's layout is gone
        }
        if (!painted)
            return;

        EditorGUI.indentLevel++;
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PropertyField(kind, new GUIContent("Tree Kind", kind.tooltip));
        using (new EditorGUI.DisabledScope(def.terrainObject == null))
        {
            if (GUILayout.Button(new GUIContent("From Prefab", "Uses the kind of tree that was made from the prefab, or makes it: levels of detail, materials, wind and colliders."), EditorStyles.miniButton, GUILayout.Width(80f)))
            {
                PaintObject(generator, b, o);
                GUIUtility.ExitGUI();
            }
        }
        EditorGUILayout.EndHorizontal();
        if (kind.objectReferenceValue is TreeKind tree)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"{tree.Height:0.#} m tall, {tree.LevelCount} levels of detail, drawn up to {tree.maxDistance:0} m, colliders: {ColliderWords(tree)}", EditorStyles.wordWrappedMiniLabel);
            if (GUILayout.Button(new GUIContent("Settings", "Selects the kind of tree: distances, wind, falling leaves, colliders, materials. They count everywhere it stands, painted trees too."), EditorStyles.miniButton, GUILayout.Width(62f)))
                Selection.activeObject = tree;
            EditorGUILayout.EndHorizontal();
            if (TreeKindBuilder.IsOld(tree))
            {
                EditorGUILayout.HelpBox("This kind of tree was made by an earlier version of the Tree Painter, with worse colours and trunks.", MessageType.Info);
                if (GUILayout.Button(new GUIContent("Build It Again", "Builds its shapes and levels of detail anew from its prefab. Its settings stay; changes you made to its materials are lost."), EditorStyles.miniButton))
                {
                    var log = new StringBuilder();
                    TreeKindBuilder.RebuildAll(new[] { tree }, log);
                    Debug.Log("Built again: " + log.ToString().TrimEnd(), tree);
                    GUIUtility.ExitGUI();
                }
            }
        }
        SerializedProperty paint = obj.FindPropertyRelative("leafPaint");
        float amount = paint.FindPropertyRelative("amount").floatValue;
        if (Foldout(key + "/leaves", amount > 0f ? $"Leaf Colours ({100f * amount:0}%)" : "Leaf Colours (as they are)", false, "Paints the leaves in another colour, each tree a little different: autumn woods, a strange forest. As the Tree Painter's Leaf Colour."))
        {
            EditorGUI.indentLevel++;
            Rel(paint, "amount", "Amount");
            using (new EditorGUI.DisabledScope(amount <= 0f))
            {
                Rel(paint, "from", "From");
                Rel(paint, "to", "To");
                Rel(paint, "groupSize", "Group Size (0 = each its own)");
            }
            EditorGUI.indentLevel--;
        }
        EditorGUI.indentLevel--;
    }

    private static string ColliderWords(TreeKind tree)
    {
        switch (tree.colliders)
        {
            case TreeColliderKind.None: return "none";
            case TreeColliderKind.Trunk: return "the trunk";
            case TreeColliderKind.Wood: return "trunk and branches";
            default: return tree.Shapes.Count == 0 ? "none (its prefab has none)" : "as in the prefab";
        }
    }

    // ------------------------------------------------------------------ rules of your own

    private readonly Dictionary<PlacementRule, SerializedObject> ownRules = new Dictionary<PlacementRule, SerializedObject>();

    /// <summary>The Own Rules of an object or a ground cover, each with its settings.</summary>
    private void DrawOwnRulesGroup(SerializedProperty obj, string key)
    {
        SerializedProperty list = obj.FindPropertyRelative("ownRules");
        if (!Foldout(key + "/own", $"Own Rules ({list.arraySize})", false, "Rules the groups above do not have: a curve over height, slope, distance to water and more (Placement Curve), or a script of yours derived from PlacementRule. Each lowers the chance of a spot, or rules it out."))
            return;
        EditorGUI.indentLevel++;
        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty slot = list.GetArrayElementAtIndex(i);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(slot, new GUIContent("Rule", "An asset. Several objects can share one."));
            if (GUILayout.Button(new GUIContent("✕", "Remove this rule. Its asset stays."), EditorStyles.miniButton, GUILayout.Width(22)))
            {
                slot.objectReferenceValue = null; // some versions of Unity only empty a filled slot at first
                list.DeleteArrayElementAtIndex(i);
                EditorGUILayout.EndHorizontal();
                break;
            }
            EditorGUILayout.EndHorizontal();
            if (slot.objectReferenceValue is PlacementRule rule)
            {
                EditorGUI.indentLevel++;
                DrawRule(rule);
                EditorGUI.indentLevel--;
            }
        }
        if (GUILayout.Button(new GUIContent("Add Rule ▾", "A rule the project has, or a new one. Your own scripts derived from PlacementRule appear here by themselves.")))
            ShowRuleMenu(list);
        EditorGUI.indentLevel--;
    }

    /// <summary>The settings of a rule asset, whatever script it has.</summary>
    private void DrawRule(PlacementRule rule)
    {
        if (!ownRules.TryGetValue(rule, out SerializedObject so) || so.targetObject == null)
            ownRules[rule] = so = new SerializedObject(rule);
        so.Update();
        SerializedProperty it = so.GetIterator();
        for (bool enter = true; it.NextVisible(enter); enter = false)
            if (it.name != "m_Script")
                EditorGUILayout.PropertyField(it, new GUIContent(it.displayName, it.tooltip), true);
        if (so.ApplyModifiedProperties())
            settingsChangedByButton = true;
    }

    private void ShowRuleMenu(SerializedProperty list)
    {
        var menu = new GenericMenu();
        foreach (string guid in AssetDatabase.FindAssets("t:" + nameof(PlacementRule)))
        {
            var rule = AssetDatabase.LoadAssetAtPath<PlacementRule>(AssetDatabase.GUIDToAssetPath(guid));
            if (rule != null)
                menu.AddItem(new GUIContent(rule.name + "  (" + ObjectNames.NicifyVariableName(rule.GetType().Name) + ")"), false, () => AddRule(list, rule));
        }
        if (menu.GetItemCount() > 0)
            menu.AddSeparator("");
        foreach (Type type in TypeCache.GetTypesDerivedFrom<PlacementRule>().Where(t => !t.IsAbstract && !t.IsGenericTypeDefinition).OrderBy(t => t.Name))
        {
            Type chosen = type;
            string name = type == typeof(PlacementCurveRule) ? "Placement Curve" : ObjectNames.NicifyVariableName(type.Name);
            menu.AddItem(new GUIContent("New " + name), false, () =>
            {
                ScriptableObject made = CreateInstance(chosen);
                AssetDatabase.CreateAsset(made, SMAssetsEditor.UniquePath(SMAssets.PlacementRules, name + ".asset"));
                AssetDatabase.SaveAssets();
                AddRule(list, (PlacementRule)made);
            });
        }
        menu.ShowAsContext();
    }

    // Called from a menu, which comes after the inspector was drawn.
    private void AddRule(SerializedProperty list, PlacementRule rule)
    {
        list.serializedObject.Update();
        list.InsertArrayElementAtIndex(list.arraySize);
        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = rule;
        list.serializedObject.ApplyModifiedProperties();
        settingsChangedByButton = true;
        Repaint();
    }

    // ------------------------------------------------------------------ words and checks for objects and covers

    private static string WaterWords(WaterRules water, bool floats)
    {
        switch (water.placement)
        {
            case WaterPlacement.DryLand: return "dry land";
            case WaterPlacement.Anywhere: return "anywhere";
            case WaterPlacement.NearWater: return "near water";
            case WaterPlacement.AwayFromWater: return "away from water";
            case WaterPlacement.Shoreline: return "shoreline";
            default: return floats ? "in water (" + ObjectNames.NicifyVariableName(water.heightInWater.ToString()).ToLowerInvariant() + ")" : "in water";
        }
    }

    private static string SlopeWords(float min, float max) => min > 0f ? $"slope {min:0}-{max:0}°" : $"slope ≤ {max:0}°";

    /// <summary>Looks for rules that no spot can meet, and for settings that do nothing.</summary>
    private static void CheckRules(TerrainGenerator generator, Biome owner, BiomeRules biomes, SlopeRules slope, float maxSlope, WaterRules water, List<FeatureDistanceRule> features,
        PatternRules pattern, VegetationPattern biomePattern, List<PlacementRule> own, List<string> warnings)
    {
        if (slope.minSlope > maxSlope)
            warnings.Add($"Min Slope ({slope.minSlope:0}°) is above the maximum ({maxSlope:0}°): no ground qualifies.");
        if (slope.surfaces == 0)
            warnings.Add("No surface kinds allowed (Slope > Surfaces): no ground qualifies.");
        bool wantsWater = water.placement != WaterPlacement.DryLand && water.placement != WaterPlacement.Anywhere;
        if (wantsWater && !generator.EnableWater)
            warnings.Add("Water is turned off on the generator, so this water rule can never be met.");
        if (wantsWater && water.bodies == 0)
            warnings.Add("No water bodies chosen (Water > Bodies).");
        if (water.placement == WaterPlacement.InWater && water.maxDepth > 0f && water.minDepth > water.maxDepth)
            warnings.Add("Water > Depth: min is above max.");
        if (owner != null && biomes.forbiddenIn.Contains(owner))
            warnings.Add("Its own biome is in Forbidden In: it can only grow in its Also Allowed In biomes.");
        foreach (FeatureDistanceRule rule in features)
        {
            if (rule.feature == PlacementFeature.Custom && string.IsNullOrEmpty(rule.customTag))
                warnings.Add("A Custom distance rule has no tag.");
            if (rule.maxDistance > 0f && rule.minDistance > rule.maxDistance)
                warnings.Add($"Distance rule ({rule.feature}): min is above max.");
        }
        if (pattern.clearings == ClearingResponse.OnlyThere && biomePattern.clearings <= 0f)
            warnings.Add("It grows only in clearings, but this biome has none: Clearings & Patches > Clearings.");
        if (own.Exists(r => r == null))
            warnings.Add("An Own Rule is empty; it does nothing.");
    }
}
#endif
