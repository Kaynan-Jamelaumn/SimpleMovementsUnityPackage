#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: what covers the ground of a biome - grass and small plants, drawn by the Grass Painter's system - and the
// biome's clearings and thick patches, which everything in it follows (see TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    private static string copiedCoverJson;

    // Last "Test Placement" run: the share of the test chunk each cover grows on.
    private static readonly Dictionary<GroundCover, float> CoverTestResults = new Dictionary<GroundCover, float>();

    // ------------------------------------------------------------------ the covers of one biome

    private void DrawGroundCovers(TerrainGenerator generator, int b, Biome biome, SerializedProperty covers)
    {
        List<GroundCover> defs = generator.BiomeDefinitions[b].groundCover;
        string names = string.Join(", ", defs.Where(c => c != null && c.enabled).Select(c => c.name));
        if (!Foldout($"biome/{b}/cover", $"Grass & Ground Cover ({covers.arraySize})" + (names.Length > 0 ? " - " + names : ""), false,
                "Grass, flowers and small plants that cover the ground: hundreds of thousands of tufts on the graphics card, without objects. Drawn by the Grass Painter's system."))
            return;
        EditorGUI.indentLevel++;
        if (!serializedObject.FindProperty("enableGroundCover").boolValue)
            EditorGUILayout.HelpBox("Ground cover is switched off for the whole world: Grass, Trees & Wind > Grow Ground Cover.", MessageType.Warning);

        for (int c = 0; c < covers.arraySize && c < defs.Count; c++)
            DrawGroundCover(generator, b, c, covers.GetArrayElementAtIndex(c), biome);

        DropBar(covers.arraySize == 0 ? "Drop prefabs of grass tufts, flowers or small plants here" : "Drop grass or small plants here: each joins the cover of its sort, or starts one",
            "Makes a kind of grass of each prefab with the Grass Painter, and a cover with the rules that suit it (meadow grass, flowers, reeds...); grass of the same sort grows as one mix. " +
            "Kinds of grass you have already work, too. To choose the cover yourself, drop them on it.", generator, b, DropTo.Cover);
        EditorGUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(new GUIContent("Add Cover ▾", "Adds a ground cover with the rules of a preset. Then drop its grass on it."), GUILayout.Width(120)))
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Empty"), false, () => AddCover(generator, b, new GroundCover()));
            menu.AddSeparator("");
            foreach (CoverPreset preset in CoverPresets.All)
            {
                CoverPreset chosen = preset;
                menu.AddItem(new GUIContent(preset.Menu), false, () => AddCover(generator, b, chosen.Make()));
            }
            menu.ShowAsContext();
        }
        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(copiedCoverJson)))
        {
            if (GUILayout.Button(new GUIContent("Paste As New", "Adds the copied ground cover (kinds and rules) to this biome."), GUILayout.Width(100)))
                AddCover(generator, b, CoverFrom(copiedCoverJson));
        }
        EditorGUILayout.EndHorizontal();
        EditorGUI.indentLevel--;
    }

    private void AddCover(TerrainGenerator generator, int b, GroundCover cover)
    {
        ChangeGenerator(generator, "Add Ground Cover", g =>
        {
            g.BiomeDefinitions[b].groundCover.Add(cover);
            ObjectFoldouts[$"cover/{b}/{g.BiomeDefinitions[b].groundCover.Count - 1}"] = true;
        });
        settingsChangedByButton = true;
    }

    private static GroundCover CoverFrom(string json)
    {
        var cover = new GroundCover();
        EditorJsonUtility.FromJsonOverwrite(json, cover);
        return cover;
    }

    private void DrawGroundCover(TerrainGenerator generator, int b, int c, SerializedProperty cover, Biome owner)
    {
        GroundCover def = generator.BiomeDefinitions[b].groundCover[c];
        string key = $"cover/{b}/{c}";

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;
        SerializedProperty enabled = cover.FindPropertyRelative("enabled");
        EditorGUILayout.PropertyField(enabled, GUIContent.none, GUILayout.Width(16f));
        GrassType first = def.kinds.Select(k => k?.type).FirstOrDefault(t => t != null);
        if (first != null)
            GUILayout.Label(new GUIContent(GrassPainterWindow.Preview(first), first.name), GUILayout.Width(18), GUILayout.Height(18));
        string summary = CoverSummary(def);
        bool open = Foldout(key, string.IsNullOrEmpty(def.name) ? "(no name)" : def.name, false, summary);
        List<string> warnings = CoverWarnings(generator, b, def, owner);
        WarningMark(warnings);
        GUILayout.Label(summary, EditorStyles.miniLabel, GUILayout.MinWidth(40));
        if (GUILayout.Button(new GUIContent("Presets ▾", "Replaces the rules with a preset's. Its kinds of grass and colour are kept."), EditorStyles.miniButton, GUILayout.Width(66)))
            ShowCoverPresets(generator, b, c);
        if (GUILayout.Button(new GUIContent("⋯", "Copy, paste, duplicate, move or remove this ground cover."), EditorStyles.miniButton, GUILayout.Width(22)))
            ShowCoverMenu(generator, b, c);
        EditorGUI.indentLevel = indent;
        EditorGUILayout.EndHorizontal();
        Rect header = GUILayoutUtility.GetLastRect();
        if (!open)
            TakeDrop(header, generator, b, DropTo.Cover, c);

        if (open)
        {
            EditorGUI.indentLevel = 1;
            using (new EditorGUI.DisabledScope(!enabled.boolValue))
            {
                Rel(cover, "name", "Name");
                DrawKinds(generator, b, c, cover.FindPropertyRelative("kinds"), key);
                DrawCoverInfo(generator, def, warnings);
                DrawCoverDensityGroup(cover, key);
                DrawBiomeGroup(cover, key, generator, owner);
                DrawHeightGroup(cover, key);
                DrawSlopeGroup(cover, key);
                DrawWaterGroup(cover, key, generator);
                DrawClimateGroup(cover, key);
                DrawFeatureGroup(cover, key);
                DrawOwnRulesGroup(cover, key);
                if (Foldout(key + "/seed", "Random Seed"))
                    DrawChildren(cover.FindPropertyRelative("seed"));
            }
            EditorGUI.indentLevel = indent;
        }
        EditorGUILayout.EndVertical();
    }

    /// <summary>The kinds of grass of a cover, and how much of each.</summary>
    private void DrawKinds(TerrainGenerator generator, int b, int c, SerializedProperty kinds, string key)
    {
        for (int k = 0; k < kinds.arraySize; k++)
        {
            SerializedProperty kind = kinds.GetArrayElementAtIndex(k), type = kind.FindPropertyRelative("type");
            var grass = type.objectReferenceValue as GrassType;
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(EditorGUI.indentLevel * 15f);
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            GUILayout.Label(grass != null ? new GUIContent(GrassPainterWindow.Preview(grass), grass.name) : GUIContent.none, GUILayout.Width(32), GUILayout.Height(32));
            EditorGUILayout.BeginVertical();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(type, GUIContent.none, GUILayout.MinWidth(80f));
            SerializedProperty share = kind.FindPropertyRelative("share");
            GUILayout.Label(new GUIContent("Share", share.tooltip), EditorStyles.miniLabel, GUILayout.Width(34f));
            EditorGUILayout.Slider(share, 0f, 1f, GUIContent.none, GUILayout.MinWidth(90f));
            if (GUILayout.Button(new GUIContent("✕", "Take this kind out of the mix."), EditorStyles.miniButton, GUILayout.Width(22)))
            {
                int gone = k;
                ChangeGenerator(generator, "Remove Kind Of Grass", g => g.BiomeDefinitions[b].groundCover[c].kinds.RemoveAt(gone));
                settingsChangedByButton = true;
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.EndHorizontal();
            if (Foldout($"{key}/kind/{k}", KindSummary(grass, kind), false, "Factors on the height and width of its tufts, and its own settings."))
            {
                MinMaxVector(kind.FindPropertyRelative("height"), "Height (x)");
                MinMaxVector(kind.FindPropertyRelative("width"), "Width (x)");
                using (new EditorGUI.DisabledScope(grass == null))
                    if (GUILayout.Button(new GUIContent("Settings Of This Grass", "Selects the kind of grass: its colours and wind (material), how far it is drawn, its detail and shadows. They count everywhere it grows, painted grass too."), EditorStyles.miniButton))
                        Selection.activeObject = grass;
            }
            EditorGUILayout.EndVertical();
            EditorGUI.indentLevel = indent;
            EditorGUILayout.EndHorizontal();
        }
        DropBar(kinds.arraySize == 0 ? "Drop the prefab of a grass tuft, a flower or a small plant here" : "Drop more kinds for this mix here",
            "Prefabs become a kind of grass (Grass Painter). Kinds of grass you have already work, too.", generator, b, DropTo.Cover, c);
    }

    private static string KindSummary(GrassType grass, SerializedProperty kind)
    {
        if (grass == null)
            return "(choose a kind of grass)";
        Vector2 height = Vector2.Scale(kind.FindPropertyRelative("height").vector2Value, grass.heightRange) * grass.Height;
        return $"{height.x:0.##}-{height.y:0.##} m tall, drawn up to {grass.maxDistance:0} m";
    }

    /// <summary>The two ends of a range that is stored as a vector.</summary>
    private static void MinMaxVector(SerializedProperty range, string label)
    {
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel(new GUIContent(label, range.tooltip));
        Vector2 value = range.vector2Value;
        EditorGUI.BeginChangeCheck();
        value.x = EditorGUILayout.FloatField(value.x, GUILayout.MinWidth(40));
        GUILayout.Label("to", GUILayout.Width(16));
        value.y = EditorGUILayout.FloatField(value.y, GUILayout.MinWidth(40));
        if (EditorGUI.EndChangeCheck())
            range.vector2Value = Vector2.Max(value, Vector2.one * 0.02f);
        EditorGUILayout.EndHorizontal();
    }

    private void DrawCoverDensityGroup(SerializedProperty cover, string key)
    {
        if (!Foldout(key + "/density", "Density & Look", true, "How thick it grows, where it thins out, its colour, and the room it leaves around objects."))
            return;
        EditorGUI.indentLevel++;
        Rel(cover, "density", "Density (tufts per m²)");
        Rel(cover, "patchiness", "Bare Patches");
        if (cover.FindPropertyRelative("patchiness").floatValue > 0f)
        {
            EditorGUI.indentLevel++;
            Rel(cover, "patchSize", "Patch Size");
            EditorGUI.indentLevel--;
        }
        DrawNoise(cover.FindPropertyRelative("densityNoise"), "Density Noise (larger areas)");
        DrawPatternRules(cover);
        EditorGUILayout.Space(2);
        Rel(cover, "tint", "Tint");
        Rel(cover, "gapToObjects", "Gap To Objects");
        EditorGUI.indentLevel--;
    }

    /// <summary>One line describing a cover's main rules.</summary>
    private static string CoverSummary(GroundCover def)
    {
        var parts = new List<string> { $"{def.density:0.##} / m²" };
        int kinds = def.kinds.Count(k => k != null && k.type != null && k.share > 0f);
        parts.Add(kinds == 0 ? "no grass yet" : kinds == 1 ? "1 kind" : kinds + " kinds");
        parts.Add(WaterWords(def.water, false));
        parts.Add(SlopeWords(def.slope.minSlope, def.slopeThreshold));
        if (def.pattern.clearings == ClearingResponse.Prefers) parts.Add("likes clearings");
        else if (def.pattern.clearings == ClearingResponse.OnlyThere) parts.Add("only in clearings");
        else if (def.pattern.clearings == ClearingResponse.StaysOut) parts.Add("not in clearings");
        return string.Join(" · ", parts);
    }

    /// <summary>What the cover adds up to, and anything that looks wrong.</summary>
    private void DrawCoverInfo(TerrainGenerator generator, GroundCover def, List<string> warnings)
    {
        var info = new StringBuilder();
        float world = generator.GroundCoverDensity, span = generator.ChunkSize - 1;
        float reach = 0f;
        foreach (GroundCoverKind kind in def.kinds)
            if (kind?.type != null && kind.share > 0f)
                reach = Mathf.Max(reach, kind.type.maxDistance * generator.GroundCoverDistance);
        info.Append($"Up to {def.density * world:0.##} tufts per m²{(Mathf.Approximately(world, 1f) ? "" : $" ({def.density:0.##} x {world:0.##}, the world's Density)")}, {def.density * world * span * span:N0} in a chunk it covers completely.");
        if (reach > 0f)
            info.Append($" Grows and is drawn within {reach:0} m of the player, on the graphics card; there are no objects and no colliders.");
        if (CoverTestResults.TryGetValue(def, out float share))
            info.Append($"\nLast test: {100f * share:0}% of the test chunk's ground, at full density.");

        EditorGUILayout.HelpBox(info.ToString(), MessageType.None);
        foreach (string warning in warnings)
            EditorGUILayout.HelpBox(warning, MessageType.Warning);
    }

    /// <summary>What keeps the cover from growing, or cannot work as it is set.</summary>
    private static List<string> CoverWarnings(TerrainGenerator generator, int b, GroundCover def, Biome owner)
    {
        var warnings = new List<string>();
        float world = generator.GroundCoverDensity;
        if (def.kinds.Count == 0 || !def.kinds.Exists(k => k?.type != null))
            warnings.Add("No kind of grass: nothing grows. Drop the prefab of a tuft, a flower or a small plant on the bar above.");
        else if (!def.kinds.Exists(k => k?.type != null && k.share > 0f))
            warnings.Add("The Share of every kind is 0: nothing grows.");
        foreach (GroundCoverKind kind in def.kinds)
            if (kind?.type != null && !kind.type.Ready)
                warnings.Add($"{kind.type.name} cannot be drawn: it has no shape or no material. Drop its prefab here again.");
        if (def.density * world > CoverLayer.DensestGrass)
            warnings.Add($"More than {CoverLayer.DensestGrass:0} tufts per m² are not planted.");
        else if (def.density * world > 30f)
            warnings.Add("Very dense: about 8 tufts per m² cover the ground. Wider blades (Settings Of This Grass > Blade Width) cover it for less work.");
        CheckRules(generator, owner, def.biomes, def.slope, def.slopeThreshold, def.water, def.featureDistances, def.pattern, generator.BiomeDefinitions[b].pattern, def.ownRules, warnings);
        return warnings;
    }

    private void ShowCoverPresets(TerrainGenerator generator, int b, int c)
    {
        var menu = new GenericMenu();
        foreach (CoverPreset preset in CoverPresets.All)
        {
            CoverPreset chosen = preset;
            menu.AddItem(new GUIContent(preset.Menu), false, () =>
            {
                ChangeGenerator(generator, "Apply " + chosen.Name + " Preset", g => g.BiomeDefinitions[b].groundCover[c] = chosen.Make(g.BiomeDefinitions[b].groundCover[c]));
                settingsChangedByButton = true;
            });
        }
        menu.ShowAsContext();
    }

    private void ShowCoverMenu(TerrainGenerator generator, int b, int c)
    {
        void Change(string name, System.Action<List<GroundCover>> change)
        {
            ChangeGenerator(generator, name, g => change(g.BiomeDefinitions[b].groundCover));
            settingsChangedByButton = true;
        }
        var menu = new GenericMenu();
        menu.AddItem(new GUIContent("Copy"), false, () => copiedCoverJson = EditorJsonUtility.ToJson(generator.BiomeDefinitions[b].groundCover[c]));
        if (!string.IsNullOrEmpty(copiedCoverJson))
            menu.AddItem(new GUIContent("Paste Rules (keep the grass)"), false, () => Change("Paste Ground Cover Rules", covers =>
            {
                GroundCover old = covers[c], pasted = CoverFrom(copiedCoverJson);
                pasted.name = old.name;
                pasted.kinds = old.kinds;
                pasted.tint = old.tint;
                covers[c] = pasted;
            }));
        else
            menu.AddDisabledItem(new GUIContent("Paste Rules (keep the grass)"));
        menu.AddItem(new GUIContent("Duplicate"), false, () => Change("Duplicate Ground Cover", covers => covers.Insert(c + 1, CoverFrom(EditorJsonUtility.ToJson(covers[c])))));
        menu.AddSeparator("");
        if (c > 0)
            menu.AddItem(new GUIContent("Move Up"), false, () => Change("Move Ground Cover", covers => Swap(covers, c, c - 1)));
        if (c < generator.BiomeDefinitions[b].groundCover.Count - 1)
            menu.AddItem(new GUIContent("Move Down"), false, () => Change("Move Ground Cover", covers => Swap(covers, c, c + 1)));
        for (int other = 0; other < generator.BiomeDefinitions.Length; other++)
        {
            if (other == b || generator.BiomeDefinitions[other]?.BiomePrefab == null)
                continue;
            int to = other;
            menu.AddItem(new GUIContent("Copy To Biome/" + generator.BiomeDefinitions[other].BiomePrefab.name), false, () => AddCover(generator, to, CoverFrom(EditorJsonUtility.ToJson(generator.BiomeDefinitions[b].groundCover[c]))));
        }
        menu.AddSeparator("");
        menu.AddItem(new GUIContent("Remove"), false, () => Change("Remove Ground Cover", covers => covers.RemoveAt(c)));
        menu.ShowAsContext();
    }

    // ------------------------------------------------------------------ clearings and thick patches

    /// <summary>World units one side of the little map covers, and its points per side.</summary>
    private const int PatternMapSize = 400, PatternMapPoints = 100;

    private sealed class PatternMap
    {
        public Texture2D Picture;
        public string Of;
    }

    private readonly Dictionary<int, PatternMap> patternMaps = new Dictionary<int, PatternMap>();

    private void DrawBiomePattern(TerrainGenerator generator, int b, Biome biome, SerializedProperty pattern)
    {
        VegetationPattern def = generator.BiomeDefinitions[b].pattern;
        PatternPreset now = PatternPresets.All.Find(p => Same(p.Make(), def));
        if (!Foldout($"biome/{b}/pattern", "Clearings & Patches - " + PatternSentence(def) + (now != null ? $" ({now.Name})" : ""), false,
                "Where the biome is open and where it is grown over. Everything in the biome follows it, each in its own way (In Clearings and Follow Thick Patches under an object's Density)."))
            return;
        EditorGUI.indentLevel++;
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel(new GUIContent("Start With", "Sets all five values."));
        if (EditorGUILayout.DropdownButton(new GUIContent(now != null ? now.Name : "Your Own", now != null ? now.Note : ""), FocusType.Keyboard, EditorStyles.miniPullDown))
        {
            var menu = new GenericMenu();
            foreach (PatternPreset preset in PatternPresets.All)
            {
                PatternPreset chosen = preset;
                menu.AddItem(new GUIContent(preset.Name + "     " + preset.Note), preset == now, () =>
                {
                    ChangeGenerator(generator, "Set Clearings & Patches", g => g.BiomeDefinitions[b].pattern = chosen.Make());
                    settingsChangedByButton = true;
                });
            }
            menu.ShowAsContext();
        }
        EditorGUILayout.EndHorizontal();

        Rel(pattern, "clearings", "Clearings (share)");
        using (new EditorGUI.DisabledScope(pattern.FindPropertyRelative("clearings").floatValue <= 0f))
        {
            Rel(pattern, "clearingSize", "Clearing Size");
            Rel(pattern, "clearingEdge", "Edge (sharp - loose)");
        }
        Rel(pattern, "patchiness", "Thick And Thin");
        using (new EditorGUI.DisabledScope(pattern.FindPropertyRelative("patchiness").floatValue <= 0f))
            Rel(pattern, "patchSize", "Patch Size");

        DrawPatternMap(generator, b, biome, def);
        EditorGUI.indentLevel--;
    }

    private static string PatternSentence(VegetationPattern def) =>
        (def.clearings <= 0f ? "no clearings" : $"{100f * def.clearings:0}% open") + (def.patchiness <= 0f ? ", even" : $", thick and thin ±{100f * def.patchiness:0}%");

    private static bool Same(VegetationPattern a, VegetationPattern b) =>
        Mathf.Approximately(a.clearings, b.clearings) && Mathf.Approximately(a.clearingSize, b.clearingSize) && Mathf.Approximately(a.clearingEdge, b.clearingEdge) &&
        Mathf.Approximately(a.patchiness, b.patchiness) && Mathf.Approximately(a.patchSize, b.patchSize);

    /// <summary>A small map of the pattern as it is in this world.</summary>
    private void DrawPatternMap(TerrainGenerator generator, int b, Biome biome, VegetationPattern def)
    {
        if (!patternMaps.TryGetValue(b, out PatternMap map))
            patternMaps[b] = map = new PatternMap();
        string of = $"{(biome != null ? biome.name : "")}|{generator.VoronoiSeed}|{def.clearings}|{def.clearingSize}|{def.clearingEdge}|{def.patchiness}|{def.patchSize}";
        if (map.Picture == null)
            map.Picture = new Texture2D(PatternMapPoints, PatternMapPoints, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        if (map.Of != of)
        {
            map.Of = of;
            var pattern = new BiomePattern(def, biome != null ? biome.name : "");
            var pixels = new Color[PatternMapPoints * PatternMapPoints];
            const float step = PatternMapSize / (float)PatternMapPoints;
            for (int y = 0; y < PatternMapPoints; y++)
                for (int x = 0; x < PatternMapPoints; x++)
                    pixels[y * PatternMapPoints + x] = GrowthColor(pattern, (x + 0.5f) * step - PatternMapSize * 0.5f, (y + 0.5f) * step - PatternMapSize * 0.5f, step, 1, generator.VoronoiSeed);
            map.Picture.SetPixels(pixels);
            map.Picture.Apply();
        }
        EditorGUILayout.BeginHorizontal();
        GUILayout.Space(EditorGUI.indentLevel * 15f);
        Rect at = GUILayoutUtility.GetRect(140f, 140f, GUILayout.Width(140f), GUILayout.Height(140f));
        GUI.DrawTexture(at, map.Picture, ScaleMode.ScaleToFit);
        EditorGUILayout.BeginVertical();
        EditorGUI.indentLevel -= 2;
        EditorGUILayout.LabelField($"{PatternMapSize} x {PatternMapSize} units around the middle of the world, if all of it were this biome:", EditorStyles.wordWrappedMiniLabel);
        Swatch(GrowthColor(1f, 0f), "Clearings");
        Swatch(GrowthColor(0f, 0f), "Thin growth");
        Swatch(GrowthColor(0f, 1f), "Thick growth");
        EditorGUI.indentLevel += 2;
        EditorGUILayout.EndVertical();
        EditorGUILayout.EndHorizontal();
        InlinePreviewButton("Show In The World", "Draws the World Preview around the Scene view with every biome's clearings and thick patches.", PreviewMode.Vegetation, 2000f, "growth/" + b);
    }

    /// <summary>The colour of a biome in the Vegetation view where nothing grows.</summary>
    private static readonly Color NothingGrows = new Color(0.52f, 0.5f, 0.48f);

    /// <summary>The colour of growth in the maps: sand for a clearing, else green, the thicker the darker.</summary>
    private static Color GrowthColor(float open, float thickness)
    {
        Color grown = Color.Lerp(new Color(0.62f, 0.74f, 0.36f), new Color(0.06f, 0.26f, 0.09f), thickness);
        return Color.Lerp(grown, new Color(0.89f, 0.83f, 0.6f), open);
    }

    /// <summary>
    /// The colour of a square of a biome in the maps: the average of <paramref name="spots"/> x spots in it. Also called on worker threads.
    /// </summary>
    private static Color GrowthColor(BiomePattern pattern, float x, float z, float size, int spots, int seed)
    {
        float open = 0f, thickness = 0f;
        for (int j = 0; j < spots; j++)
        {
            for (int i = 0; i < spots; i++)
            {
                float sx = x + ((i + 0.5f) / spots - 0.5f) * size, sz = z + ((j + 0.5f) / spots - 0.5f) * size;
                open += pattern.Clearing(sx, sz, seed);
                thickness += pattern.Thickness(sx, sz, seed);
            }
        }
        float share = 1f / (spots * spots);
        return GrowthColor(open * share, 0.5f + pattern.Patchiness * (thickness * share - 0.5f));
    }

    /// <summary>Does anything of this biome come up at all?</summary>
    private static bool HasGrowth(TerrainGenerator generator, BiomeInstance instance) =>
        generator.ShouldSpawnObjects && instance.runtimeObjects != null && instance.runtimeObjects.Exists(o => o != null && o.HasSource) ||
        generator.EnableGroundCover && instance.groundCover != null && instance.groundCover.Exists(c => c != null && c.enabled && c.HasGrass);

    private void ClearPatternMaps()
    {
        foreach (PatternMap map in patternMaps.Values)
            if (map.Picture != null)
                DestroyImmediate(map.Picture);
        patternMaps.Clear();
    }

    /// <summary>How something follows the clearings and thick patches of its biome.</summary>
    private static void DrawPatternRules(SerializedProperty obj)
    {
        SerializedProperty pattern = obj.FindPropertyRelative("pattern");
        Rel(pattern, "clearings", "In Clearings");
        Rel(pattern, "patches", "Follow Thick Patches");
    }

    private static void DrawNoise(SerializedProperty noise, string label)
    {
        Toggled(noise, "enabled", label, () =>
        {
            Rel(noise, "scale", "Patch Size");
            Rel(noise, "octaves", "Octaves");
            Rel(noise, "strength", "Strength");
            Rel(noise, "coverage", "Coverage");
        });
    }
}
#endif
