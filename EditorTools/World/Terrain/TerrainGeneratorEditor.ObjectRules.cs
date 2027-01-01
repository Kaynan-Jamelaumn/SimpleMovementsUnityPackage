#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: the Biomes section - each biome with everything that is in it: its objects, with every placement
// rule grouped, explained and checked, presets, auto-configuration from the prefab, copy/paste and a one-chunk placement
// test. Its grass and clearings are in .GroundCover.cs, its water in .WaterLooks.cs, dropping things on it in .Drops.cs
// (see TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    private static readonly Dictionary<string, bool> ObjectFoldouts = new Dictionary<string, bool>();
    private static string copiedObjectJson;

    // Last "Test Placement" run: per object definition, what happened in the test chunk.
    private static readonly Dictionary<BiomeObject, ObjectTestResult> TestResults = new Dictionary<BiomeObject, ObjectTestResult>();
    private static string testSummary;

    private sealed class ObjectTestResult
    {
        public int Placed, Tried;
        public int[] Rejected;
    }

    private static bool Foldout(string key, string label, bool defaultOpen = false, string tooltip = null, GUIStyle style = null)
    {
        if (!ObjectFoldouts.TryGetValue(key, out bool open))
            open = defaultOpen;
        open = EditorGUILayout.Foldout(open, new GUIContent(label, tooltip), true, style ?? EditorStyles.foldout);
        ObjectFoldouts[key] = open;
        return open;
    }

    // ------------------------------------------------------------------ biomes

    /// <summary>Contents of the "Biomes" section.</summary>
    private void DrawBiomesSection()
    {
        TerrainGenerator generator = (TerrainGenerator)target;
        EditorGUILayout.HelpBox(
            "Each biome points to a Biome asset (its land, climate and texture) and lists what is in it. Drop prefabs on a biome - trees, bushes, " +
            "rocks, mushrooms, grass, flowers: each gets the rules that suit it, chosen from its name, size and shape, and trees and grass are " +
            "drawn by your Tree Painter and Grass Painter. Open anything to change its rules; every field explains itself on hover.",
            MessageType.None);

        if (biomeDefinitionsProp.arraySize == 0)
            EditorGUILayout.HelpBox("No biomes yet: the terrain has nothing to be made of. Open the Biome Library below and pick some.", MessageType.Error);

        objectTags = AllTags(generator);
        for (int b = 0; b < biomeDefinitionsProp.arraySize; b++)
            DrawBiome(generator, b);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Biome Library...", "Ready-made biomes with pictures: grassland, forest, desert, dunes, swamp, mountains, tundra, magic woods, beaches, reefs... Pick some and add them, complete with everything in them."), GUILayout.Height(24)))
            BiomeLibraryWindow.Open(generator);
        if (GroundStyles.All.Count > 1)
            using (new EditorGUI.DisabledScope(biomeDefinitionsProp.arraySize == 0))
                if (GUILayout.Button(new GUIContent("Ground Style ▾", $"What the ground textures of all biomes look like: {string.Join(", ", GroundStyles.All)}. Where each texture shows stays as it is. " +
                        "For one biome alone: open it > Ground > Style."), GUILayout.Height(24), GUILayout.Width(112)))
                    GroundStyles.ShowMenu(GroundStyles.BiomesOf(generator), GroundChanged);
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(new GUIContent("Add Empty Biome", "Add an empty biome entry; then assign its Biome asset, or choose a ready-made one there.")))
        {
            ChangeGenerator(generator, "Add Biome", g => g.BiomeDefinitions = (g.BiomeDefinitions ?? new BiomeInstance[0]).Append(new BiomeInstance()).ToArray());
            settingsChangedByButton = true;
            GUIUtility.ExitGUI();
        }
        if (GUILayout.Button(new GUIContent("Test Placement", "Generates one chunk (where the Scene view is looking) and places everything in it, without entering Play mode. " +
            "Each object then shows how many it got and which rules rejected the rest, each ground cover how much of the ground it covers.")))
            RunPlacementTest(generator);
        EditorGUILayout.EndHorizontal();
        if (!string.IsNullOrEmpty(testSummary))
            EditorGUILayout.HelpBox(testSummary, MessageType.None);
    }

    /// <summary>One biome: its header, and when it is open everything in it.</summary>
    private void DrawBiome(TerrainGenerator generator, int b)
    {
        SerializedProperty biomeProp = biomeDefinitionsProp.GetArrayElementAtIndex(b);
        SerializedProperty prefabProp = biomeProp.FindPropertyRelative("BiomePrefab");
        SerializedProperty objectsProp = biomeProp.FindPropertyRelative("runtimeObjects");
        SerializedProperty coversProp = biomeProp.FindPropertyRelative("groundCover");
        Biome biome = prefabProp.objectReferenceValue as Biome;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        if (biome != null && biome.texture != null)
            GUILayout.Label(new GUIContent(biome.texture, $"{biome.name}'s ground texture ({biome.texture.name})."), GUILayout.Width(18), GUILayout.Height(18));
        string title = (biome != null ? biome.name : "(no biome asset)") + $"  -  {objectsProp.arraySize} object{(objectsProp.arraySize == 1 ? "" : "s")}" +
                       (coversProp.arraySize > 0 ? $", {coversProp.arraySize} ground cover{(coversProp.arraySize == 1 ? "" : "s")}" : "");
        bool open = Foldout($"biome/{b}", title, false, "Prefabs can be dropped here, too.", EditorStyles.foldout);
        if (biome != null && GUILayout.Button(new GUIContent("Show", $"Generates the world in the Scene view at the nearest place where there is {biome.name}."), EditorStyles.miniButton, GUILayout.Width(44)))
        {
            Biome wanted = biome;
            EditorApplication.delayCall += () => BiomeFinder.Show(generator, wanted);
        }
        if (GUILayout.Button(new GUIContent("▲", "Move this biome up."), EditorStyles.miniButton, GUILayout.Width(22)) && b > 0)
            MoveBiome(b, b - 1);
        if (GUILayout.Button(new GUIContent("▼", "Move this biome down."), EditorStyles.miniButton, GUILayout.Width(22)) && b < biomeDefinitionsProp.arraySize - 1)
            MoveBiome(b, b + 1);
        if (GUILayout.Button(new GUIContent("✕", "Remove this biome, with its objects and ground covers, from the generator."), EditorStyles.miniButton, GUILayout.Width(22)) &&
            EditorUtility.DisplayDialog("Remove biome", $"Remove '{title}' and everything listed in it from the generator?\n\nThe Biome asset stays.", "Remove", "Cancel"))
        {
            biomeDefinitionsProp.DeleteArrayElementAtIndex(b);
            RenumberFoldouts(n => n == b ? -1 : n > b ? n - 1 : n);
            BiomesChanged();
        }
        EditorGUILayout.EndHorizontal();
        TakeDrop(GUILayoutUtility.GetLastRect(), generator, b, DropTo.Whatever);

        if (open)
        {
            EditorGUILayout.PropertyField(prefabProp, new GUIContent("Biome Asset", "The Biome asset: its height shape, climate, erosion and water settings, and texture."));
            if (biome == null)
                DrawMissingBiome(generator, b);
            DropBar("Drop trees, bushes, rocks, plants or grass here", "Prefabs, kinds of trees (Tree Painter) and kinds of grass (Grass Painter). Each gets the rules that suit it: " +
                "see the message that appears, and change what you like.", generator, b, DropTo.Whatever);
            DrawDropReport(b);
            if (biome != null)
                DrawBiomeGround(generator, b, biome);
            DrawObjects(generator, b, biome, objectsProp);
            DrawGroundCovers(generator, b, biome, coversProp);
            DrawBiomePattern(generator, b, biome, biomeProp.FindPropertyRelative("pattern"));
            if (biome != null)
                DrawBiomeWater(generator, b, biome);
        }
        EditorGUILayout.EndVertical();
    }

    private void DrawMissingBiome(TerrainGenerator generator, int b)
    {
        EditorGUILayout.HelpBox("Assign a Biome asset, or make a new one. Until then this entry is left out of the world.", MessageType.Warning);
        EditorGUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(new GUIContent("Ready-Made Biome ▾", $"Makes this entry one of the biomes of the Biome Library, complete with land, climate, ground, trees, plants, rocks and grass. Its asset goes to {SMAssets.FolderPath(SMAssets.Biomes)}. " +
                "Empty makes only an asset, for a biome of your own."), GUILayout.Width(150)))
            ShowNewBiomeMenu(generator, b);
        EditorGUILayout.EndHorizontal();
    }

    private void MoveBiome(int from, int to)
    {
        biomeDefinitionsProp.MoveArrayElement(from, to);
        RenumberFoldouts(n => n == from ? to : n == to ? from : n);
        BiomesChanged();
    }

    /// <summary>What is unfolded in a biome goes with it when biomes change places. <paramref name="now"/>: a biome's new number, or -1.</summary>
    private static void RenumberFoldouts(Func<int, int> now)
    {
        KeyValuePair<string, bool>[] all = ObjectFoldouts.ToArray();
        ObjectFoldouts.Clear();
        foreach (KeyValuePair<string, bool> old in all)
        {
            string[] parts = old.Key.Split('/'); // "biome/2/objects", "obj/2/5/water", "cover/2/0"
            if (parts.Length > 1 && (parts[0] == "biome" || parts[0] == "obj" || parts[0] == "cover") && int.TryParse(parts[1], out int biome))
            {
                if (now(biome) < 0)
                    continue;
                parts[1] = now(biome).ToString();
            }
            ObjectFoldouts[string.Join("/", parts)] = old.Value;
        }
    }

    /// <summary>The list of biomes changed: what is drawn next must be read again.</summary>
    private void BiomesChanged()
    {
        serializedObject.ApplyModifiedProperties();
        settingsChangedByButton = true;
        dropReportBiome = -1;
        ClearPatternMaps();
        GUIUtility.ExitGUI();
    }

    /// <summary>The objects of one biome.</summary>
    private void DrawObjects(TerrainGenerator generator, int b, Biome biome, SerializedProperty objects)
    {
        if (!Foldout($"biome/{b}/objects", $"Objects ({objects.arraySize})", true, "Trees, bushes, rocks, plants, landmarks: everything that is placed one by one, with its own size, turn and rules."))
            return;
        EditorGUI.indentLevel++;
        for (int o = 0; o < objects.arraySize && o < generator.BiomeDefinitions[b].runtimeObjects.Count; o++)
            DrawBiomeObject(generator, b, o, objects.GetArrayElementAtIndex(o), biome);

        EditorGUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (objects.arraySize > 0 && GUILayout.Button(new GUIContent("Paint All Trees", "Draws every tree and bush of this biome as painted trees: thousands of them with wind, falling leaves and levels of detail for a fraction of the cost. " +
                "Trees with scripts of their own (fruit to pick) stay prefabs. Their rules do not change."), GUILayout.Width(110)))
        {
            PaintAllTrees(generator, b);
            GUIUtility.ExitGUI();
        }
        if (GUILayout.Button(new GUIContent("Add Object ▾", "Add an object to this biome, empty or from a preset."), GUILayout.Width(120)))
            ShowAddObjectMenu(generator, b);
        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(copiedObjectJson)))
        {
            if (GUILayout.Button(new GUIContent("Paste As New", "Add the copied object (prefab and rules) to this biome."), GUILayout.Width(100)))
                ChangeGenerator(generator, "Paste Biome Object", g =>
                {
                    var pasted = new BiomeObject();
                    EditorJsonUtility.FromJsonOverwrite(copiedObjectJson, pasted);
                    g.BiomeDefinitions[b].runtimeObjects.Add(pasted);
                });
        }
        EditorGUILayout.EndHorizontal();
        EditorGUI.indentLevel--;
    }

    // ------------------------------------------------------------------ one object

    private void DrawBiomeObject(TerrainGenerator generator, int b, int o, SerializedProperty obj, Biome owner)
    {
        BiomeObject def = generator.BiomeDefinitions[b].runtimeObjects[o];
        SerializedProperty prefab = obj.FindPropertyRelative("terrainObject");
        GameObject prefabObject = prefab.objectReferenceValue as GameObject;
        string key = $"obj/{b}/{o}";

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;
        string name = def.HasSource ? def.SourceName : "(no prefab)";
        Texture icon = prefabObject == null && def.IsPaintedTree ? TreePainterWindow.Preview(def.treeKind) : PrefabIcon(prefabObject);
        if (icon != null)
            GUILayout.Label(new GUIContent(icon, name), GUILayout.Width(18), GUILayout.Height(18));
        string summary = Summary(generator, def);
        bool open = Foldout(key, name, false, summary);
        List<string> warnings = ObjectWarnings(generator, b, def, owner);
        WarningMark(warnings);
        GUILayout.Label(summary, EditorStyles.miniLabel, GUILayout.MinWidth(40));
        if (GUILayout.Button(new GUIContent("Presets ▾", "Replace this object's rules with a preset (its prefab, how it is drawn and its Group Tag are kept)."), EditorStyles.miniButton, GUILayout.Width(66)))
            ShowPresetMenu(generator, b, o);
        if (GUILayout.Button(new GUIContent("⋯", "Copy, paste, duplicate, move or remove this object."), EditorStyles.miniButton, GUILayout.Width(22)))
            ShowObjectMenu(generator, b, o);
        EditorGUILayout.EndHorizontal();

        if (open)
        {
            EditorGUI.indentLevel = 1;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical();
            EditorGUILayout.PropertyField(prefab, new GUIContent("Prefab", "The prefab to place."));
            DrawDrawnAs(generator, b, o, obj, def, key);
            EditorGUILayout.EndVertical();
            if (prefabObject != null)
            {
                Texture preview = AssetPreview.GetAssetPreview(prefabObject);
                GUILayout.Label(preview != null ? new GUIContent(preview, $"{name} as it looks (Unity's asset preview).") : GUIContent.none, GUILayout.Width(64), GUILayout.Height(64));
                if (preview == null && AssetPreview.IsLoadingAssetPreviews())
                    Repaint();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(obj.FindPropertyRelative("groupTag"), new GUIContent("Group Tag", obj.FindPropertyRelative("groupTag").tooltip));
            if (GUILayout.Button(new GUIContent("Auto-Configure", "Sets Group Tag, footprint, tilt and ground-contact limits from the measured size and shape (tall and thin like a tree, flat like a rug, round like a rock...). Density and the other rules are left alone."), EditorStyles.miniButton, GUILayout.Width(100)))
                ChangeGenerator(generator, "Auto-Configure Biome Object", g =>
                {
                    PrefabShapeCache.Clear(); // measure again, in case the prefab changed
                    ObjectShaper.Shape(g.BiomeDefinitions[b].runtimeObjects[o]);
                });
            EditorGUILayout.EndHorizontal();

            DrawObjectInfo(generator, def, warnings);

            DrawDensityGroup(obj, key, generator, def);
            DrawBiomeGroup(obj, key, generator, owner);
            DrawHeightGroup(obj, key);
            DrawSlopeGroup(obj, key);
            DrawWaterGroup(obj, key, generator);
            DrawClimateGroup(obj, key);
            DrawFeatureGroup(obj, key);
            DrawClusterGroup(obj, key, generator, def);
            DrawRelationGroup(obj, key, generator, def);
            DrawOrientationGroup(obj, key);
            DrawGroundGroup(obj, key, def);
            DrawLimitGroup(obj, key);
            DrawOwnRulesGroup(obj, key);
            if (Foldout(key + "/seed", "Random Seed"))
                DrawChildren(obj.FindPropertyRelative("seed"));
        }
        EditorGUI.indentLevel = indent;
        EditorGUILayout.EndVertical();
    }

    /// <summary>A small picture of the prefab: its preview once Unity has rendered one, its type icon until then.</summary>
    private Texture PrefabIcon(GameObject prefab)
    {
        if (prefab == null)
            return null;
        Texture preview = AssetPreview.GetAssetPreview(prefab);
        if (preview != null)
            return preview;
        if (AssetPreview.IsLoadingAssetPreviews())
            Repaint();
        return AssetPreview.GetMiniThumbnail(prefab);
    }

    /// <summary>One line describing an object's main rules.</summary>
    private static string Summary(TerrainGenerator generator, BiomeObject def)
    {
        var parts = new List<string>();
        if (def.limits.mode == PlacementMode.Landmark)
            parts.Add(def.limits.unique ? "unique landmark" : "landmark");
        else
            parts.Add($"{def.probabilityToSpawn:0.##}%");
        if (def.drawnAs == PlacedObjectDrawing.PaintedTree)
            parts.Add("painted");
        parts.Add(WaterWords(def.water, true));
        parts.Add(SlopeWords(def.slope.minSlope, Mathf.Clamp(def.slopeThreshold * def.slopeAvoidance, 0f, 90f)));
        if (def.isClusterable)
            parts.Add("clusters");
        if (def.relations.Count > 0)
            parts.Add($"{def.relations.Count} relation{(def.relations.Count == 1 ? "" : "s")}");
        return string.Join(" · ", parts);
    }

    private static GUIContent warningIcon;

    /// <summary>A small sign in the header of something that has <paramref name="warnings"/>, with all of them in its tooltip.</summary>
    private static void WarningMark(List<string> warnings)
    {
        if (warnings.Count == 0)
            return;
        warningIcon ??= EditorGUIUtility.IconContent("console.warnicon.sml");
        GUILayout.Label(new GUIContent(warningIcon.image, "• " + string.Join("\n• ", warnings)), GUILayout.Width(18), GUILayout.Height(18));
    }

    /// <summary>What the object measures, what its rules add up to, and anything that looks wrong.</summary>
    private void DrawObjectInfo(TerrainGenerator generator, BiomeObject def, List<string> warnings)
    {
        var info = new StringBuilder();
        PrefabShape shape = ObjectShaper.ShapeOf(def);

        float maxScale = Mathf.Max(0.01f, Mathf.Max(def.scaleRange.x, def.scaleRange.y));
        float sizeRadius = 0.5f;
        if (shape != null && shape.TryGetSizeBox(out Vector3 min, out Vector3 max))
        {
            Vector3 size = Vector3.Scale(max - min, shape.RootScale);
            float halfX = Mathf.Max(Mathf.Abs(min.x), Mathf.Abs(max.x)) * Mathf.Abs(shape.RootScale.x);
            float halfZ = Mathf.Max(Mathf.Abs(min.z), Mathf.Abs(max.z)) * Mathf.Abs(shape.RootScale.z);
            sizeRadius = Mathf.Sqrt(halfX * halfX + halfZ * halfZ);
            info.Append($"Size: {size.x:0.##} x {size.y:0.##} x {size.z:0.##} (width x height x depth, scale 1)");
            info.Append(shape.HasBase ? $", base {(shape.BaseMax.x - shape.BaseMin.x) * shape.RootScale.x:0.##} x {(shape.BaseMax.z - shape.BaseMin.z) * shape.RootScale.z:0.##}" : "");
            info.Append(def.IsPaintedTree ? "" : shape.HasColliders ? ", has colliders" : ", no colliders");
            if (!def.IsPaintedTree && !shape.HasBase && def.ground.footprint == FootprintSource.Automatic)
                info.Append(shape.HasColliders ? ". Footprint: its colliders" : ". Footprint: its whole bounds");
        }
        else if (def.HasSource)
        {
            info.Append("No renderers or colliders found: the pivot is treated as a point on the ground.");
        }

        float spacing = def.minSpacing > 0f ? def.minSpacing : Mathf.Max(0.5f, 1.8f * sizeRadius * maxScale);
        float span = generator.ChunkSize - 1;
        if (def.limits.mode == PlacementMode.Scatter)
        {
            float raw = Mathf.Max(0f, def.probabilityToSpawn) * 0.01f * span * span;
            float cap = span * span / Mathf.Max(0.01f, spacing * spacing * 1.15f);
            info.Append($"\nSpacing: {spacing:0.##} units{(def.minSpacing > 0f ? "" : " (from its size)")}. " +
                        $"Up to ~{Mathf.Min(raw, cap):N0} per chunk before the other rules filter spots{(raw > cap ? " (capped by spacing - raising the chance won't add more)" : "")}.");
        }
        else
        {
            info.Append($"\nLandmark: {(def.limits.unique ? "one in the world" : $"up to {Mathf.Max(1, def.limits.maxPerRegion)} per {def.limits.regionSize:0} x {def.limits.regionSize:0} region")}.");
        }

        foreach (ObjectRelation relation in def.relations)
            if (relation.kind != RelationKind.RequiresNearby && !string.IsNullOrEmpty(relation.otherTag) && !objectTags.Contains(relation.otherTag))
                info.Append($"\nIts relationship to '{relation.otherTag}' does nothing: no object has that Group Tag (or prefab name).");

        if (TestResults.TryGetValue(def, out ObjectTestResult test))
        {
            info.Append($"\nLast test: {test.Placed} placed in the test chunk, {test.Tried} spots tried.");
            var top = Enumerable.Range(0, test.Rejected.Length).Where(s => test.Rejected[s] > 0).OrderByDescending(s => test.Rejected[s]).Take(3).ToList();
            if (top.Count > 0)
                info.Append(" Most rejected by: " + string.Join(", ", top.Select(s => StageName((ObjectPlacementEngine.Stage)s) + " " + test.Rejected[s])) + ".");
        }

        EditorGUILayout.HelpBox(info.ToString(), MessageType.None);
        foreach (string warning in warnings)
            EditorGUILayout.HelpBox(warning, MessageType.Warning);
    }

    /// <summary>What keeps the object from being placed, or cannot work as it is set.</summary>
    private List<string> ObjectWarnings(TerrainGenerator generator, int b, BiomeObject def, Biome owner)
    {
        var warnings = new List<string>();
        if (!def.HasSource)
            warnings.Add(def.drawnAs == PlacedObjectDrawing.PaintedTree ? "No Tree Kind and no prefab: nothing is placed." : "No prefab: nothing is placed.");
        else if (def.drawnAs == PlacedObjectDrawing.PaintedTree && def.treeKind == null)
            warnings.Add("No Tree Kind yet: copies of the prefab are placed instead. Press From Prefab.");
        else if (def.IsPaintedTree && !def.treeKind.Ready)
            warnings.Add($"{def.treeKind.name} cannot be drawn: it has no shape or no materials. Press From Prefab.");
        if (def.IsPaintedTree && def.terrainObject != null)
        {
            string script = TreeConverter.Special(def.terrainObject);
            if (script != null)
                warnings.Add($"Painted trees do not have what is on the prefab: {script}. If the game needs it (fruit to pick, wood to chop), set Drawn As to Prefab.");
        }
        if (def.probabilityToSpawn <= 0f && !(def.limits.mode == PlacementMode.Landmark && (def.limits.guaranteed || def.limits.unique)))
            warnings.Add("Probability To Spawn is 0: this object never spawns.");
        if (def.scaleRange.x > def.scaleRange.y)
            warnings.Add("Scale Range: x (min) is above y (max).");
        CheckRules(generator, owner, def.biomes, def.slope, Mathf.Clamp(def.slopeThreshold * def.slopeAvoidance, 0f, 90f), def.water, def.featureDistances, def.pattern,
            generator.BiomeDefinitions[b].pattern, def.ownRules, warnings);
        foreach (ObjectRelation relation in def.relations)
        {
            if (string.IsNullOrEmpty(relation.otherTag))
                warnings.Add("A relationship has no Other Tag.");
            else if (!objectTags.Contains(relation.otherTag) && relation.kind == RelationKind.RequiresNearby)
                warnings.Add($"It requires '{relation.otherTag}', but no object has that Group Tag (or prefab name): it is never placed.");
            else if (relation.otherTag == def.EffectiveTag && (relation.kind == RelationKind.CannotSpawnNear || relation.kind == RelationKind.PreventsNearby))
                warnings.Add($"'{relation.otherTag}' is this object's own tag - use Min Spacing for distance between copies.");
        }
        if (def.limits.mode == PlacementMode.Landmark && def.limits.unique && def.limits.uniqueSearchRadius < def.limits.regionSize)
            warnings.Add("Unique landmark: the search radius is smaller than one region - it may find no spot.");
        PrefabShape shape = ObjectShaper.ShapeOf(def);
        if (!def.IsPaintedTree && shape != null && !shape.HasBase && !shape.HasColliders && def.ground.footprint == FootprintSource.Automatic && def.ground.footprintScale > 0.5f)
        {
            Vector3 size = ObjectShaper.SizeOf(shape);
            if (size.y > 2f * Mathf.Max(size.x, size.z))
                warnings.Add("Tall object measured by its whole bounds (meshes not Read/Write-enabled, no colliders): trees will be rejected on slopes. Use Auto-Configure, lower Footprint Scale (Ground Contact) to about 0.25, or enable Read/Write on the model.");
        }
        return warnings;
    }

    // Every Group Tag there is, read once for all the objects that are drawn.
    private HashSet<string> objectTags = new HashSet<string>();

    private static HashSet<string> AllTags(TerrainGenerator generator)
    {
        var tags = new HashSet<string>();
        if (generator.BiomeDefinitions == null)
            return tags;
        foreach (BiomeInstance instance in generator.BiomeDefinitions)
            if (instance?.runtimeObjects != null)
                foreach (BiomeObject o in instance.runtimeObjects)
                    if (o != null && !string.IsNullOrEmpty(o.EffectiveTag))
                        tags.Add(o.EffectiveTag);
        return tags;
    }

    // ------------------------------------------------------------------ rule groups (most of them serve ground covers, too)

    private static bool IsCover(SerializedProperty obj) => obj.FindPropertyRelative("terrainObject") == null;

    private void DrawDensityGroup(SerializedProperty obj, string key, TerrainGenerator generator, BiomeObject def)
    {
        if (!Foldout(key + "/density", "Density", true, "How often it spawns, clearings and patches, per-chunk limit and priority."))
            return;
        EditorGUI.indentLevel++;
        Rel(obj, "probabilityToSpawn", "Probability To Spawn (%)");
        EditorGUILayout.LabelField($"   = about {Mathf.Max(0f, def.probabilityToSpawn):0.##} per 100 square units, {Mathf.Max(0f, def.probabilityToSpawn) * 0.01f * (generator.ChunkSize - 1) * (generator.ChunkSize - 1):N0} per chunk at most (before rules and spacing)", EditorStyles.miniLabel);
        DrawPatternRules(obj);
        DrawNoise(obj.FindPropertyRelative("densityNoise"), "Density Noise (patches of its own)");
        Rel(obj, "hasMaxNumberOfObjects", "Limit Per Chunk");
        if (obj.FindPropertyRelative("hasMaxNumberOfObjects").boolValue)
        {
            EditorGUI.indentLevel++;
            Rel(obj, "maxNumberOfThisObject", "Max Per Chunk");
            EditorGUI.indentLevel--;
        }
        Rel(obj, "placementPriority", "Placement Priority");
        EditorGUI.indentLevel--;
    }

    private void DrawBiomeGroup(SerializedProperty obj, string key, TerrainGenerator generator, Biome owner)
    {
        if (!Foldout(key + "/biomes", "Biomes & Borders", false, "Which biomes it may also grow in or must avoid, and how it treats biome borders."))
            return;
        EditorGUI.indentLevel++;
        SerializedProperty biomes = obj.FindPropertyRelative("biomes");
        BiomeMask(generator, biomes.FindPropertyRelative("alsoAllowedIn"), "Also Allowed In", owner);
        BiomeMask(generator, biomes.FindPropertyRelative("forbiddenIn"), "Forbidden In", null);
        Rel(biomes, "borderMode", "Border Mode");
        Rel(obj, "biomeCenterPreference", "Center Preference");
        Rel(biomes, "borderDistance", "Border Distance");
        BiomeMask(generator, biomes.FindPropertyRelative("incompatibleNeighbours"), "Incompatible Neighbours", owner);
        if (biomes.FindPropertyRelative("incompatibleNeighbours").arraySize > 0)
        {
            EditorGUI.indentLevel++;
            Rel(biomes, "incompatibleDistance", "Keep Away By");
            EditorGUI.indentLevel--;
        }
        if (!IsCover(obj))
            Rel(biomes, "footprintInBiome", "Whole Footprint In Biome");
        EditorGUI.indentLevel--;
    }

    private void DrawHeightGroup(SerializedProperty obj, string key)
    {
        if (!Foldout(key + "/height", "Height & Land Shape", false, "Altitude limits, height above water, and valleys / slopes / ridges."))
            return;
        EditorGUI.indentLevel++;
        SerializedProperty a = obj.FindPropertyRelative("altitude");
        Toggled(a, "limitAltitude", "Limit Altitude", () => MinMax(a, "minAltitude", "maxAltitude", "Altitude (world Y)"));
        Toggled(a, "limitRelativeAltitude", "Limit Height In Biome", () => MinMax(a, "minRelativeAltitude", "maxRelativeAltitude", "Band (0 = biome min, 1 = max)"));
        Rel(a, "useBiomeHeightBand", "Prefer Biome's Height Band");
        Toggled(a, "limitHeightAboveWater", "Limit Height Above Water", () => MinMax(a, "minHeightAboveWater", "maxHeightAboveWater", "Above water level"));
        Toggled(obj, "useCustomHeightPreference", "Preferred Height (soft)", () =>
        {
            MinMax(obj, "preferredMinHeight", "preferredMaxHeight", "Band");
            Rel(obj, "preferredOptimalHeight", "Most Likely At");
            Rel(obj, "heightPreferenceStrength", "Strictness");
        });

        EditorGUILayout.Space(2);
        Rel(a, "terrainPosition", "Land Shape");
        if (a.FindPropertyRelative("terrainPosition").enumValueIndex != (int)TerrainPosition.Any)
        {
            EditorGUI.indentLevel++;
            Rel(a, "terrainPositionRequired", "Required (hard)");
            if (!a.FindPropertyRelative("terrainPositionRequired").boolValue)
                Rel(a, "positionStrength", "Preference Strength");
            EditorGUI.indentLevel--;
        }
        Rel(a, "reliefRadius", "Shape Radius");
        Toggled(a, "limitRelief", "Limit Relief", () => MinMax(a, "minRelief", "maxRelief", "Relief"));
        Toggled(a, "limitRoughness", "Limit Roughness", () => MinMax(a, "minRoughness", "maxRoughness", "Roughness"));
        Toggled(a, "limitCurvature", "Limit Curvature", () => MinMax(a, "minCurvature", "maxCurvature", "Curvature"));
        EditorGUI.indentLevel--;
    }

    private void DrawSlopeGroup(SerializedProperty obj, string key)
    {
        if (!Foldout(key + "/slope", "Slope & Surface", false, "Steepness limits, preferred slope and allowed surface kinds."))
            return;
        EditorGUI.indentLevel++;
        Rel(obj, "slopeThreshold", "Max Slope (degrees)");
        if (!IsCover(obj))
        {
            Rel(obj, "slopeAvoidance", "Slope Avoidance (x)");
            float steepest = obj.FindPropertyRelative("slopeThreshold").floatValue * obj.FindPropertyRelative("slopeAvoidance").floatValue;
            EditorGUILayout.LabelField($"   = steepest allowed: {Mathf.Clamp(steepest, 0f, 90f):0}°", EditorStyles.miniLabel);
        }
        SerializedProperty s = obj.FindPropertyRelative("slope");
        Rel(s, "minSlope", "Min Slope");
        Rel(s, "surfaces", "Surfaces");
        Toggled(s, "usePreferredSlope", "Preferred Slope (soft)", () =>
        {
            MinMax(s, "preferredMinSlope", "preferredMaxSlope", "Range (degrees)");
            Rel(s, "slopeFalloff", "Falloff");
        });
        EditorGUI.indentLevel--;
    }

    private void DrawWaterGroup(SerializedProperty obj, string key, TerrainGenerator generator)
    {
        if (!Foldout(key + "/water", "Water", false, "Dry land, near/away from water, shoreline or in water - with distance and depth rules."))
            return;
        EditorGUI.indentLevel++;
        SerializedProperty w = obj.FindPropertyRelative("water");
        Rel(w, "placement", "Placement");
        var mode = (WaterPlacement)w.FindPropertyRelative("placement").enumValueIndex;
        if (mode != WaterPlacement.DryLand && mode != WaterPlacement.Anywhere)
            Rel(w, "bodies", "Water Bodies");
        switch (mode)
        {
            case WaterPlacement.NearWater:
                Rel(w, "maxWaterDistance", "Within (units, 0 = 10)");
                break;
            case WaterPlacement.AwayFromWater:
                Rel(w, "minWaterDistance", "At Least (units, 0 = 10)");
                break;
            case WaterPlacement.Shoreline:
                Rel(w, "maxShoreDistance", "Within Shore (units, 0 = 3)");
                break;
            case WaterPlacement.InWater:
                if (!IsCover(obj)) // grass always stands on the bottom
                {
                    Rel(w, "heightInWater", "Height In Water");
                    if (w.FindPropertyRelative("heightInWater").enumValueIndex == (int)WaterHeightMode.Submerged)
                        Rel(w, "submergedFraction", "Bottom (0) - Surface (1)");
                }
                MinMax(w, "minDepth", "maxDepth", "Depth (0 max = any)");
                MinMax(w, "minShoreDistance", "maxShoreDistance", "From Shore (0 max = any)");
                MinMax(w, "shallowDepth", "deepDepth", "Shallow below / deep above");
                Rel(w, "shallowWeight", "Shallow Chance");
                Rel(w, "mediumWeight", "Medium Chance");
                Rel(w, "deepWeight", "Deep Chance");
                Rel(w, "avoidFastFlow", "Avoid Fast Rivers");
                break;
        }
        if (mode == WaterPlacement.DryLand || mode == WaterPlacement.Shoreline)
            MinMax(w, "minWaterDistance", "maxWaterDistance", "Extra Water Distance (0 = none)");
        if (!generator.EnableWater && mode != WaterPlacement.DryLand && mode != WaterPlacement.Anywhere)
            EditorGUILayout.HelpBox("Water is off on the generator (Water section).", MessageType.Warning);
        EditorGUI.indentLevel--;
    }

    private void DrawClimateGroup(SerializedProperty obj, string key)
    {
        if (!Foldout(key + "/climate", "Climate", false, "Moisture, temperature and ground wetness ranges."))
            return;
        EditorGUI.indentLevel++;
        SerializedProperty c = obj.FindPropertyRelative("climate");
        Toggled(c, "useMoisture", "Limit Moisture", () => MinMax(c, "minMoisture", "maxMoisture", "Moisture (0 dry - 1 wet)"));
        Toggled(c, "useTemperature", "Limit Temperature", () => MinMax(c, "minTemperature", "maxTemperature", "Temperature (0 cold - 1 hot)"));
        Toggled(c, "useGroundWetness", "Limit Ground Wetness", () => MinMax(c, "minWetness", "maxWetness", "Wetness (0 dry - 1 shore)"));
        Rel(c, "softness", "Softness (0 = hard)");
        EditorGUI.indentLevel--;
    }

    private void DrawFeatureGroup(SerializedProperty obj, string key)
    {
        SerializedProperty list = obj.FindPropertyRelative("featureDistances");
        if (!Foldout(key + "/features", $"Distances To Features ({list.arraySize})", false, "Keep within or away from water bodies, cliffs, or roads/paths/settlements your game registers with PlacementFeatures."))
            return;
        EditorGUI.indentLevel++;
        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty rule = list.GetArrayElementAtIndex(i);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(rule.FindPropertyRelative("feature"), new GUIContent("Feature", rule.FindPropertyRelative("feature").tooltip));
            if (GUILayout.Button(new GUIContent("✕", "Remove this rule."), EditorStyles.miniButton, GUILayout.Width(22)))
            {
                list.DeleteArrayElementAtIndex(i);
                EditorGUILayout.EndHorizontal();
                break;
            }
            EditorGUILayout.EndHorizontal();
            EditorGUI.indentLevel++;
            if (rule.FindPropertyRelative("feature").enumValueIndex == (int)PlacementFeature.Custom)
                Rel(rule, "customTag", "Feature Tag");
            MinMax(rule, "minDistance", "maxDistance", "Distance (0 max = any)");
            Rel(rule, "soft", "Soft Edges");
            if (rule.FindPropertyRelative("soft").boolValue)
                Rel(rule, "softFalloff", "Falloff");
            EditorGUI.indentLevel--;
        }
        if (GUILayout.Button(new GUIContent("Add Distance Rule", "E.g. at least 20 units from roads, or within 30 of a river.")))
            list.InsertArrayElementAtIndex(list.arraySize);
        EditorGUI.indentLevel--;
    }

    private void DrawClusterGroup(SerializedProperty obj, string key, TerrainGenerator generator, BiomeObject def)
    {
        if (!Foldout(key + "/clusters", "Clusters & Spacing", false, "Groups (forests, rock fields), how close copies may be, and growth near others."))
            return;
        EditorGUI.indentLevel++;
        Rel(obj, "isClusterable", "Clusters");
        if (obj.FindPropertyRelative("isClusterable").boolValue)
        {
            EditorGUI.indentLevel++;
            Rel(obj, "clusterCount", "Clusters Per Chunk");
            Rel(obj, "clusterRadius", "Cluster Radius");
            SerializedProperty c = obj.FindPropertyRelative("clustering");
            Rel(c, "insideDensity", "Density Inside");
            Rel(c, "outsideDensity", "Density Outside");
            Rel(c, "desiredClusterSize", "Aim Per Cluster (0 = off)");
            Rel(c, "maxClusterSize", "Max Per Cluster (0 = any)");
            EditorGUI.indentLevel--;
        }
        SerializedProperty cl = obj.FindPropertyRelative("clustering");
        Rel(cl, "growthRadius", "Growth Radius (0 = off)");
        if (cl.FindPropertyRelative("growthRadius").floatValue > 0f)
        {
            EditorGUI.indentLevel++;
            Rel(cl, "growthPerNeighbour", "Growth Per Neighbour");
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.Space(2);
        Rel(obj, "minSpacing", "Min Spacing (0 = auto)");
        SerializedProperty sp = obj.FindPropertyRelative("spacing");
        Rel(sp, "softSpacing", "Soft Spacing (0 = off)");
        if (sp.FindPropertyRelative("softSpacing").floatValue > 0f)
        {
            EditorGUI.indentLevel++;
            Rel(sp, "softSpacingStrength", "Strength");
            EditorGUI.indentLevel--;
        }
        using (new EditorGUI.DisabledScope(generator.KeepObjectsApart <= 0f))
        {
            Rel(sp, "clearance", "Room To Other Objects (x)");
            Rel(sp, "extraRoom", "Extra Room");
        }
        if (generator.KeepObjectsApart <= 0f)
            EditorGUILayout.LabelField("   Objects > Keep Objects Apart is off.", EditorStyles.miniLabel);
        EditorGUI.indentLevel--;
    }

    private void DrawRelationGroup(SerializedProperty obj, string key, TerrainGenerator generator, BiomeObject def)
    {
        SerializedProperty list = obj.FindPropertyRelative("relations");
        if (!Foldout(key + "/relations", $"Relationships ({list.arraySize})", false, "How it relates to other objects by their Group Tag: exclusions, avoidance, attraction, requirements."))
            return;
        EditorGUI.indentLevel++;
        string[] tags = objectTags.OrderBy(t => t).ToArray();
        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty rel = list.GetArrayElementAtIndex(i);
            SerializedProperty tag = rel.FindPropertyRelative("otherTag");
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(rel.FindPropertyRelative("kind"), new GUIContent("Relationship", rel.FindPropertyRelative("kind").tooltip));
            if (GUILayout.Button(new GUIContent("✕", "Remove this relationship."), EditorStyles.miniButton, GUILayout.Width(22)))
            {
                list.DeleteArrayElementAtIndex(i);
                EditorGUILayout.EndHorizontal();
                break;
            }
            EditorGUILayout.EndHorizontal();
            EditorGUI.indentLevel++;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(tag, new GUIContent("Other Object", tag.tooltip));
            if (tags.Length > 0 && GUILayout.Button(new GUIContent("▾", "Pick one of the objects' Group Tags."), EditorStyles.miniButton, GUILayout.Width(22)))
            {
                var menu = new GenericMenu();
                foreach (string t in tags)
                {
                    string chosen = t;
                    menu.AddItem(new GUIContent(t), t == tag.stringValue, () =>
                    {
                        tag.serializedObject.Update();
                        tag.stringValue = chosen;
                        tag.serializedObject.ApplyModifiedProperties();
                    });
                }
                menu.ShowAsContext();
            }
            EditorGUILayout.EndHorizontal();
            Rel(rel, "radius", "Radius");
            var kind = (RelationKind)rel.FindPropertyRelative("kind").enumValueIndex;
            if (kind == RelationKind.Avoids || kind == RelationKind.AttractedTo)
                Rel(rel, "strength", "Strength");
            EditorGUILayout.LabelField("   " + RelationSentence(kind, def.EffectiveTag, tag.stringValue, rel.FindPropertyRelative("radius").floatValue), EditorStyles.miniLabel);
            EditorGUI.indentLevel--;
        }
        if (GUILayout.Button(new GUIContent("Add Relationship", "E.g. mushrooms require a tree within 4 units; rocks can't spawn within 2 units of a tree.")))
        {
            list.InsertArrayElementAtIndex(list.arraySize);
            SerializedProperty added = list.GetArrayElementAtIndex(list.arraySize - 1);
            added.FindPropertyRelative("otherTag").stringValue = "";
            added.FindPropertyRelative("radius").floatValue = 5f;
            added.FindPropertyRelative("strength").floatValue = 0.5f;
        }
        EditorGUI.indentLevel--;
    }

    private static string RelationSentence(RelationKind kind, string self, string other, float radius)
    {
        if (string.IsNullOrEmpty(other))
            other = "(choose an object)";
        switch (kind)
        {
            case RelationKind.CannotSpawnNear: return $"{self} never spawns within {radius:0.#} of {other}.";
            case RelationKind.PreventsNearby: return $"{other} never spawns within {radius:0.#} of {self}.";
            case RelationKind.Avoids: return $"{self} is less likely within {radius:0.#} of {other}.";
            case RelationKind.AttractedTo: return $"{self} is more likely within {radius:0.#} of {other}.";
            default: return $"{self} only spawns within {radius:0.#} of {other} (in the same chunk).";
        }
    }

    private void DrawOrientationGroup(SerializedProperty obj, string key)
    {
        if (!Foldout(key + "/orientation", "Orientation & Scale", false, "Rotation mode, tilt with the ground, random turn and size."))
            return;
        EditorGUI.indentLevel++;
        SerializedProperty r = obj.FindPropertyRelative("orientation");
        Rel(r, "mode", "Rotation");
        var mode = (OrientationMode)r.FindPropertyRelative("mode").enumValueIndex;
        if (mode != OrientationMode.Upright && mode != OrientationMode.FullyRandom)
        {
            Rel(r, "terrainAlignment", "Follow Ground Tilt");
            Rel(r, "maxTilt", "Max Tilt");
        }
        if (mode != OrientationMode.FullyRandom)
        {
            Rel(r, "yawJitter", mode == OrientationMode.RandomYaw || mode == OrientationMode.Upright ? "Random Turn" : "Turn Variation");
            Rel(r, "randomTilt", "Random Extra Tilt");
        }
        Rel(r, "maxNormalDeviation", "Max Angle From Ground Normal");
        Rel(obj, "scaleRange", "Scale Range (min, max)");
        EditorGUI.indentLevel--;
    }

    private void DrawGroundGroup(SerializedProperty obj, string key, BiomeObject def)
    {
        if (!Foldout(key + "/ground", "Ground Contact", false, "How it sits on the ground: anchor point, footprint, allowed sinking/floating."))
            return;
        EditorGUI.indentLevel++;
        SerializedProperty g = obj.FindPropertyRelative("ground");
        Rel(g, "anchor", "Anchor");
        if (g.FindPropertyRelative("anchor").enumValueIndex == (int)GroundAnchor.CustomHeight)
            Rel(g, "anchorHeight", "Anchor Height");
        Rel(g, "footprint", "Footprint");
        if (g.FindPropertyRelative("footprint").enumValueIndex == (int)FootprintSource.CustomRadius)
            Rel(g, "customRadius", "Radius");
        else
            Rel(g, "footprintScale", "Footprint Scale");
        Rel(g, "sinkDepth", "Sink Into Ground");
        Rel(g, "maxPenetration", "Max Buried");
        Rel(g, "maxFloating", "Max Floating");
        Rel(g, "minValidFootprint", "Valid Footprint Share");
        Rel(g, "verticalOffset", "Height Offset");
        Rel(g, "verifyAfterSpawn", "Verify After Spawn");
        float tolerance = def.ground.maxPenetration + def.ground.sinkDepth + def.ground.maxFloating;
        EditorGUILayout.LabelField($"   Ground under the footprint may vary by up to {tolerance:0.##} units.", EditorStyles.miniLabel);
        EditorGUI.indentLevel--;
    }

    private void DrawLimitGroup(SerializedProperty obj, string key)
    {
        if (!Foldout(key + "/limits", "Limits & Landmarks", false, "Per-region limits, and rare landmark placement (best spots per region, guaranteed, unique)."))
            return;
        EditorGUI.indentLevel++;
        SerializedProperty l = obj.FindPropertyRelative("limits");
        Rel(l, "mode", "Placement Mode");
        bool landmark = l.FindPropertyRelative("mode").enumValueIndex == (int)PlacementMode.Landmark;
        Rel(l, "regionSize", "Region Size");
        Rel(l, "maxPerRegion", landmark ? "Per Region (0 = 1)" : "Max Per Region (0 = any)");
        if (landmark)
        {
            Rel(l, "minDistanceBetween", "Min Distance Between");
            Rel(l, "guaranteed", "Guaranteed");
            Rel(l, "unique", "Unique In World");
            if (l.FindPropertyRelative("unique").boolValue)
            {
                EditorGUI.indentLevel++;
                Rel(l, "uniqueSearchCenter", "Search Center");
                Rel(l, "uniqueSearchRadius", "Search Radius");
                EditorGUI.indentLevel--;
            }
            Rel(l, "candidatesPerRegion", "Spots Tried Per Region");
            EditorGUILayout.HelpBox("Landmarks are chosen from the world's rough shape, then confirmed on the chunk's exact terrain. Their spots are known before " +
                                    "the chunks exist, so a quest or map marker can point at them.", MessageType.None);
        }
        EditorGUI.indentLevel--;
    }

    // ------------------------------------------------------------------ field helpers

    private static void Rel(SerializedProperty parent, string name, string label)
    {
        SerializedProperty p = parent.FindPropertyRelative(name);
        if (p != null)
            EditorGUILayout.PropertyField(p, new GUIContent(label, p.tooltip), true);
    }

    /// <summary>A toggle and, when on, what it enables (indented).</summary>
    private static void Toggled(SerializedProperty parent, string toggle, string label, Action drawWhenOn)
    {
        Rel(parent, toggle, label);
        SerializedProperty p = parent.FindPropertyRelative(toggle);
        if (p != null && p.boolValue)
        {
            EditorGUI.indentLevel++;
            drawWhenOn();
            EditorGUI.indentLevel--;
        }
    }

    /// <summary>A min and a max field on one row.</summary>
    private static void MinMax(SerializedProperty parent, string minName, string maxName, string label)
    {
        SerializedProperty min = parent.FindPropertyRelative(minName), max = parent.FindPropertyRelative(maxName);
        if (min == null || max == null)
            return;
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel(new GUIContent(label, min.tooltip + "\n" + max.tooltip));
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;
        EditorGUILayout.PropertyField(min, GUIContent.none, GUILayout.MinWidth(40));
        GUILayout.Label("to", GUILayout.Width(16));
        EditorGUILayout.PropertyField(max, GUIContent.none, GUILayout.MinWidth(40));
        EditorGUI.indentLevel = indent;
        EditorGUILayout.EndHorizontal();
    }

    private static void DrawChildren(SerializedProperty parent)
    {
        SerializedProperty it = parent.Copy(), end = parent.GetEndProperty();
        if (!it.NextVisible(true))
            return;
        while (!SerializedProperty.EqualContents(it, end))
        {
            EditorGUILayout.PropertyField(it, new GUIContent(ObjectNames.NicifyVariableName(it.name), it.tooltip), true);
            if (!it.NextVisible(false))
                break;
        }
    }

    /// <summary>A multi-select of the generator's biomes, stored in a Biome list.</summary>
    private static void BiomeMask(TerrainGenerator generator, SerializedProperty list, string label, Biome exclude)
    {
        var biomes = new List<Biome>();
        if (generator.BiomeDefinitions != null)
            foreach (BiomeInstance instance in generator.BiomeDefinitions)
                if (instance?.BiomePrefab != null && instance.BiomePrefab != exclude && !biomes.Contains(instance.BiomePrefab) && biomes.Count < 31)
                    biomes.Add(instance.BiomePrefab);

        int mask = 0;
        for (int i = 0; i < list.arraySize; i++)
        {
            int index = biomes.IndexOf(list.GetArrayElementAtIndex(i).objectReferenceValue as Biome);
            if (index >= 0)
                mask |= 1 << index;
        }
        int updated = EditorGUILayout.MaskField(new GUIContent(label, list.tooltip), mask, biomes.Select(x => x.name).ToArray());
        if (updated == mask)
            return;
        list.ClearArray();
        for (int i = 0; i < biomes.Count; i++)
        {
            if ((updated & (1 << i)) == 0)
                continue;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = biomes[i];
        }
    }

    // ------------------------------------------------------------------ menus and changes

    /// <summary>Applies a change straight to the generator's objects, with undo, outside the serialized properties.</summary>
    private void ChangeGenerator(TerrainGenerator generator, string undoName, Action<TerrainGenerator> change)
    {
        serializedObject.ApplyModifiedProperties();
        Undo.RecordObject(generator, undoName);
        change(generator);
        EditorUtility.SetDirty(generator);
        PrefabUtility.RecordPrefabInstancePropertyModifications(generator);
        serializedObject.Update();
        Repaint();
    }

    private void ShowAddObjectMenu(TerrainGenerator generator, int b)
    {
        var menu = new GenericMenu();
        menu.AddItem(new GUIContent("Empty"), false, () => ChangeGenerator(generator, "Add Biome Object", g => g.BiomeDefinitions[b].runtimeObjects.Add(new BiomeObject())));
        menu.AddSeparator("");
        foreach (ObjectPreset preset in ObjectPresets.All)
        {
            ObjectPreset chosen = preset;
            menu.AddItem(new GUIContent(preset.Menu), false, () => ChangeGenerator(generator, "Add " + chosen.Name, g =>
            {
                BiomeObject created = chosen.Make();
                created.groupTag = ObjectChooser.TagFor(chosen.Name) ?? "";
                g.BiomeDefinitions[b].runtimeObjects.Add(created);
                ObjectFoldouts[$"obj/{b}/{g.BiomeDefinitions[b].runtimeObjects.Count - 1}"] = true;
            }));
        }
        menu.ShowAsContext();
    }

    private void ShowPresetMenu(TerrainGenerator generator, int b, int o)
    {
        var menu = new GenericMenu();
        foreach (ObjectPreset preset in ObjectPresets.All)
        {
            ObjectPreset chosen = preset;
            menu.AddItem(new GUIContent(preset.Menu), false, () => ChangeGenerator(generator, "Apply " + chosen.Name + " Preset", g =>
            {
                g.BiomeDefinitions[b].runtimeObjects[o] = chosen.Make(g.BiomeDefinitions[b].runtimeObjects[o]);
            }));
        }
        menu.ShowAsContext();
    }

    private void ShowObjectMenu(TerrainGenerator generator, int b, int o)
    {
        var menu = new GenericMenu();
        menu.AddItem(new GUIContent("Copy"), false, () => copiedObjectJson = EditorJsonUtility.ToJson(generator.BiomeDefinitions[b].runtimeObjects[o]));
        if (!string.IsNullOrEmpty(copiedObjectJson))
        {
            menu.AddItem(new GUIContent("Paste Rules (keep prefab and tag)"), false, () => ChangeGenerator(generator, "Paste Object Rules", g =>
            {
                var pasted = new BiomeObject();
                EditorJsonUtility.FromJsonOverwrite(copiedObjectJson, pasted);
                ObjectPresets.KeepSource(g.BiomeDefinitions[b].runtimeObjects[o], pasted);
                g.BiomeDefinitions[b].runtimeObjects[o] = pasted;
            }));
        }
        else
        {
            menu.AddDisabledItem(new GUIContent("Paste Rules (keep prefab and tag)"));
        }
        menu.AddItem(new GUIContent("Duplicate"), false, () => ChangeGenerator(generator, "Duplicate Biome Object", g =>
        {
            var copy = new BiomeObject();
            EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(g.BiomeDefinitions[b].runtimeObjects[o]), copy);
            g.BiomeDefinitions[b].runtimeObjects.Insert(o + 1, copy);
        }));
        menu.AddSeparator("");
        if (o > 0)
            menu.AddItem(new GUIContent("Move Up"), false, () => ChangeGenerator(generator, "Move Biome Object", g => Swap(g.BiomeDefinitions[b].runtimeObjects, o, o - 1)));
        if (o < generator.BiomeDefinitions[b].runtimeObjects.Count - 1)
            menu.AddItem(new GUIContent("Move Down"), false, () => ChangeGenerator(generator, "Move Biome Object", g => Swap(g.BiomeDefinitions[b].runtimeObjects, o, o + 1)));
        for (int other = 0; other < generator.BiomeDefinitions.Length; other++)
        {
            if (other == b || generator.BiomeDefinitions[other]?.BiomePrefab == null)
                continue;
            int to = other;
            menu.AddItem(new GUIContent("Copy To Biome/" + generator.BiomeDefinitions[other].BiomePrefab.name), false, () => ChangeGenerator(generator, "Copy Biome Object", g =>
            {
                var copy = new BiomeObject();
                EditorJsonUtility.FromJsonOverwrite(EditorJsonUtility.ToJson(g.BiomeDefinitions[b].runtimeObjects[o]), copy);
                g.BiomeDefinitions[to].runtimeObjects.Add(copy);
            }));
            menu.AddItem(new GUIContent("Move To Biome/" + generator.BiomeDefinitions[other].BiomePrefab.name), false, () => ChangeGenerator(generator, "Move Biome Object", g =>
            {
                BiomeObject moved = g.BiomeDefinitions[b].runtimeObjects[o];
                g.BiomeDefinitions[b].runtimeObjects.RemoveAt(o);
                g.BiomeDefinitions[to].runtimeObjects.Add(moved);
            }));
        }
        menu.AddSeparator("");
        menu.AddItem(new GUIContent("Remove"), false, () => ChangeGenerator(generator, "Remove Biome Object", g => g.BiomeDefinitions[b].runtimeObjects.RemoveAt(o)));
        menu.ShowAsContext();
    }

    private static void Swap<T>(List<T> list, int a, int b) => (list[a], list[b]) = (list[b], list[a]);

    // ------------------------------------------------------------------ test placement

    private void RunPlacementTest(TerrainGenerator generator, Vector2? at = null)
    {
        TestResults.Clear();
        CoverTestResults.Clear();
        testSummary = null;
        if (!HasBiomes(generator))
        {
            testSummary = "Nothing to test: add a biome with its Biome asset first.";
            return;
        }
        try
        {
            EditorUtility.DisplayCancelableProgressBar("Test Placement", "Generating a chunk", 0.2f);
            Vector3 focus = at.HasValue ? new Vector3(at.Value.x, 0f, at.Value.y)
                : SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            int span = generator.ChunkSize - 1;
            int cx = Mathf.FloorToInt(focus.x / span), cz = Mathf.FloorToInt(focus.z / span);
            var offset = new Vector2(cx * span, cz * span);

            // (With the settings as they are now, and without taking another generator's rivers and lakes for its own.)
            WorldInScene.MakeRoomFor(generator);
            generator.RefreshGenerationCaches();
            float[,] heights = HeightGenerator.GenerateHeightMap(generator, offset, true, out _, out WaterMapData water, out PlacementFields fields);
            EditorUtility.DisplayCancelableProgressBar("Test Placement", "Finding biomes", 0.6f);
            Biome[,] biomeMap = generator.GenerateBiomeMap(offset, heights);
            EditorUtility.DisplayCancelableProgressBar("Test Placement", "Placing objects", 0.8f);
            PlacementPlan plan = generator.GetPlacementPlan();
            var input = new ObjectPlacementEngine.ChunkInput
            {
                OriginX = Mathf.RoundToInt(offset.x),
                OriginY = Mathf.RoundToInt(offset.y),
                Span = span,
                HeightMap = heights,
                BiomeMap = biomeMap,
                Water = water,
                Fields = fields,
                LodFactor = generator.LevelOfDetail > 0 ? generator.LevelOfDetail * 2 : 1,
            };
            var watch = System.Diagnostics.Stopwatch.StartNew();
            PlacementResult result = ObjectPlacementEngine.Place(plan, input);
            long ms = watch.ElapsedMilliseconds;

            bool objects = plan.Types.Length > 0 && result.Tried != null;
            if (!objects && result.Cover == null)
            {
                testSummary = "Nothing to place: no object has a prefab and a chance above 0 (or Should Spawn Objects is off), and no ground cover has a kind of grass (or Grow Ground Cover is off).";
                return;
            }
            for (int t = 0; objects && t < plan.Types.Length; t++)
            {
                TestResults[plan.Types[t].Def] = new ObjectTestResult
                {
                    Placed = result.Accepted[t],
                    Tried = result.Tried[t],
                    Rejected = result.Rejected[t],
                };
            }
            var biomeCounts = new Dictionary<string, int>();
            foreach (Biome biome in biomeMap)
            {
                string n = biome != null ? biome.name : "(none)";
                biomeCounts.TryGetValue(n, out int c);
                biomeCounts[n] = c + 1;
            }
            int cells = biomeMap.Length;
            var grass = new List<string>();
            for (int c = 0; result.Cover != null && c < plan.Covers.Length; c++)
            {
                GroundCover cover = plan.Covers[c].Def;
                float share = Mathf.Clamp01(result.Cover.Average(c) * plan.Covers[c].Density / Mathf.Max(0.001f, cover.density * generator.GroundCoverDensity));
                CoverTestResults[cover] = share;
                if (share > 0.005f)
                    grass.Add($"{cover.name} {100f * share:0}%");
            }
            testSummary = $"Test chunk ({cx}, {cz}) at world ({offset.x:0}, {offset.y:0}): {(objects ? result.Objects.Count : 0)} objects placed in {ms} ms" +
                          (result.Trees != null && result.Trees.Count > 0 ? $", {result.Trees.Count} of them painted trees" : "") + ".\nBiomes there: " +
                          string.Join(", ", biomeCounts.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {100f * p.Value / cells:0}%")) +
                          (result.Cover != null ? "\nGround cover: " + (grass.Count > 0 ? string.Join(", ", grass) + " of the ground" : "none here") : "") +
                          "\nEach object's and ground cover's box shows its own result. Move the Scene view to test another place.";
            foreach (string warning in plan.Warnings)
                testSummary += "\n" + warning;
        }
        catch (Exception e)
        {
            testSummary = "Test failed: " + e.Message;
            Debug.LogException(e);
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }
}
#endif
