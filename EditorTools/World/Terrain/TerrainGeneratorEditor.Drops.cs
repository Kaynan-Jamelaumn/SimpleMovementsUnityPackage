#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// TerrainGeneratorEditor: putting prefabs, trees and grass into a biome by dropping them on it. What each becomes is chosen from its
// name, size and scripts (see ObjectChooser); the painters' own builders make the trees and the grass (see TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    private enum DropTo
    {
        /// <summary>Each becomes what suits it.</summary>
        Whatever,
        /// <summary>Everything is grass or a small plant, for the cover it was dropped on or a new one.</summary>
        Cover,
    }

    // What the last drop on a biome became.
    private string dropReport;
    private int dropReportBiome = -1;
    private MessageType dropReportType;

    /// <summary>A bar to drop things on.</summary>
    private void DropBar(string text, string tip, TerrainGenerator generator, int b, DropTo to, int cover = -1)
    {
        Rect area = EditorGUI.IndentedRect(GUILayoutUtility.GetRect(0f, 26f, GUILayout.ExpandWidth(true)));
        bool over = area.Contains(Event.current.mousePosition) && Accepts(DragAndDrop.objectReferences);
        Color before = GUI.backgroundColor;
        if (over)
            GUI.backgroundColor = new Color(0.55f, 0.85f, 1f);
        GUI.Box(area, new GUIContent(text, tip), DropStyle);
        GUI.backgroundColor = before;
        TakeDrop(area, generator, b, to, cover);
    }

    private static GUIStyle dropStyle;
    private static GUIStyle DropStyle => dropStyle ??= new GUIStyle(EditorStyles.helpBox) { alignment = TextAnchor.MiddleCenter, wordWrap = true };

    private static bool Accepts(Object[] dragged)
    {
        if (dragged != null)
            foreach (Object o in dragged)
                if (o is GameObject || o is TreeKind || o is GrassType)
                    return true;
        return false;
    }

    private void TakeDrop(Rect area, TerrainGenerator generator, int b, DropTo to, int cover = -1)
    {
        Event e = Event.current;
        if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !area.Contains(e.mousePosition) || !Accepts(DragAndDrop.objectReferences))
            return;
        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        bool now = e.type == EventType.DragPerform;
        e.Use();
        if (!now)
            return;
        DragAndDrop.AcceptDrag();
        PutIntoBiome(generator, b, DragAndDrop.objectReferences, to, cover);
        GUIUtility.ExitGUI(); // the lists changed and assets were made: this event's layout is gone
    }

    /// <summary>Finds out what the things are, makes the trees and grass of those that become some, and puts all of it into the biome.</summary>
    private void PutIntoBiome(TerrainGenerator generator, int b, IReadOnlyList<Object> things, DropTo to, int cover)
    {
        Biome biome = generator.BiomeDefinitions[b].BiomePrefab;
        var plants = new List<BiomePlant>();
        var problems = new StringBuilder();
        try
        {
            for (int i = 0; i < things.Count; i++)
            {
                if (things[i] == null)
                    continue;
                EditorUtility.DisplayProgressBar("Terrain Generator", things[i].name, i / (float)things.Count);
                BiomePlant plant = PlantOf(things[i], to, biome != null ? biome.name : null, problems);
                if (plant != null)
                    plants.Add(plant);
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.SaveAssets();

        var report = new StringBuilder();
        if (plants.Count > 0)
        {
            PrefabShapeCache.Clear(); // measure again, in case a prefab changed
            ChangeGenerator(generator, "Add To Biome", g =>
            {
                BiomeInstance instance = g.BiomeDefinitions[b];
                if (to == DropTo.Cover && cover >= 0 && cover < instance.groundCover.Count)
                    AddToMix(instance.groundCover[cover], plants, report);
                else
                    BiomeFiller.Add(instance, plants, report);
            });
            settingsChangedByButton = true;
        }
        dropReport = (report.Length > 0 ? "Added:\n" + report + "Change any of it below: Drawn As, Presets and every single rule." : "") +
                     (report.Length > 0 && problems.Length > 0 ? "\n\n" : "") + (problems.Length > 0 ? "Not added:\n" + problems.ToString().TrimEnd() : "");
        dropReportBiome = b;
        dropReportType = problems.Length > 0 ? MessageType.Warning : MessageType.Info;
        ObjectFoldouts[$"biome/{b}"] = true;
        if (plants.Exists(p => p.Choice.Form == PlantForm.Cover))
            ObjectFoldouts[$"biome/{b}/cover"] = true;
        Repaint();
    }

    private static void AddToMix(GroundCover cover, List<BiomePlant> plants, StringBuilder report)
    {
        foreach (BiomePlant plant in plants)
        {
            if (plant.Grass == null)
                continue;
            bool there = cover.kinds.Exists(k => k != null && k.type == plant.Grass);
            if (!there)
                cover.kinds.Add(new GroundCoverKind { type = plant.Grass });
            report.Append("• ").Append(plant.Name).Append(there ? " is in this mix already.\n" : " was added to the mix.\n");
        }
    }

    /// <summary>What a dropped thing becomes, with its tree or grass built. Null: nothing can be made of it (<paramref name="problems"/> says why).</summary>
    private static BiomePlant PlantOf(Object thing, DropTo to, string biome, StringBuilder problems)
    {
        if (thing is TreeKind tree)
        {
            if (to == DropTo.Cover)
            {
                problems.Append("• ").Append(tree.name).Append(" is a kind of tree, not of grass.\n");
                return null;
            }
            return new BiomePlant { Name = tree.name, Prefab = TreeKindBuilder.AssetOf(tree), Kind = tree, Choice = ObjectChooser.TreeFor(tree.name, tree.Height, biome) };
        }
        if (thing is GrassType grass)
            return new BiomePlant { Name = grass.name, Grass = grass, Choice = CoverChoice(grass.name, biome) };
        if (!(thing is GameObject dropped))
            return null;

        GameObject prefab = GrassTypeBuilder.AssetOf(dropped);
        if (prefab == null)
        {
            problems.Append("• ").Append(dropped.name).Append(" is no prefab: make one of it first (drag it into the Project window).\n");
            return null;
        }
        PlantChoice choice = to == DropTo.Cover ? CoverChoice(prefab.name, biome)
            : ObjectChooser.Choose(prefab.name, ObjectShaper.SizeOf(PrefabShapeCache.Get(prefab)), TreeConverter.Special(prefab), GrassTypeBuilder.TrianglesOf(prefab), biome);
        var plant = new BiomePlant { Name = prefab.name, Prefab = prefab, Choice = choice };
        var log = new StringBuilder();
        if (choice.Form == PlantForm.PaintedTree)
        {
            plant.Kind = Build(prefab, log, () => TreeKindBuilder.FindOrMake(prefab, log));
            if (plant.Kind == null)
                choice.Note = "no painted tree could be made of it: " + Reason(log, prefab.name);
        }
        else if (choice.Form == PlantForm.Cover)
        {
            plant.Grass = Build(prefab, log, () => GrassTypeBuilder.FindOrMake(prefab, 1f, log));
            if (plant.Grass == null)
            {
                problems.Append("• ").Append(prefab.name).Append(": no grass could be made of it: ").Append(Reason(log, prefab.name)).Append('\n');
                return null;
            }
        }
        return plant;
    }

    private static PlantChoice CoverChoice(string name, string biome) =>
        new PlantChoice { Form = PlantForm.Cover, Preset = ObjectChooser.CoverFor(name, biome), What = "grass or a small plant" };

    /// <summary>One thing that cannot be built must not keep the others from it.</summary>
    private static T Build<T>(GameObject prefab, StringBuilder log, Func<T> build) where T : Object
    {
        try
        {
            return build();
        }
        catch (Exception problem) when (!(problem is ExitGUIException))
        {
            Debug.LogException(problem, prefab);
            log.Append("failed: ").Append(problem.Message);
            return null;
        }
    }

    /// <summary>The builders write "• Name: what happened."; only what happened.</summary>
    private static string Reason(StringBuilder log, string name) =>
        log.Length > 0 ? log.ToString().Trim().Replace("• " + name + ": ", "") : "it has no mesh.";

    /// <summary>What the last drop on this biome became.</summary>
    private void DrawDropReport(int b)
    {
        if (dropReportBiome != b || string.IsNullOrEmpty(dropReport))
            return;
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.HelpBox(dropReport, dropReportType);
        if (GUILayout.Button(new GUIContent("✕", "Close this message."), EditorStyles.miniButton, GUILayout.Width(22f)))
            dropReport = null;
        EditorGUILayout.EndHorizontal();
    }

    // ------------------------------------------------------------------ trees of objects that are there already

    /// <summary>Makes the kind of tree of an object from its prefab, and draws its copies as painted trees.</summary>
    private void PaintObject(TerrainGenerator generator, int b, int o)
    {
        GameObject prefab = generator.BiomeDefinitions[b].runtimeObjects[o].terrainObject;
        if (prefab == null)
            return;
        var log = new StringBuilder();
        TreeKind kind;
        try
        {
            EditorUtility.DisplayProgressBar("Terrain Generator", prefab.name + ": building its levels of detail", 0.5f);
            kind = Build(prefab, log, () => TreeKindBuilder.FindOrMake(prefab, log));
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.SaveAssets();
        if (kind == null)
        {
            EditorUtility.DisplayDialog("Painted Tree", prefab.name + " stays a prefab, no painted tree could be made of it: " + Reason(log, prefab.name), "OK");
            ChangeGenerator(generator, "Draw As Prefab", g => g.BiomeDefinitions[b].runtimeObjects[o].drawnAs = PlacedObjectDrawing.Prefab);
            return;
        }
        ChangeGenerator(generator, "Draw As Painted Tree", g =>
        {
            BiomeObject def = g.BiomeDefinitions[b].runtimeObjects[o];
            def.drawnAs = PlacedObjectDrawing.PaintedTree;
            def.treeKind = kind;
        });
        settingsChangedByButton = true;
    }

    /// <summary>The objects of a biome that are trees and bushes, but copies of their prefabs so far.</summary>
    private static List<int> UnpaintedTrees(BiomeInstance instance)
    {
        var found = new List<int>();
        for (int o = 0; o < instance.runtimeObjects.Count; o++)
        {
            BiomeObject def = instance.runtimeObjects[o];
            if (def == null || def.terrainObject == null || def.drawnAs != PlacedObjectDrawing.Prefab)
                continue;
            Vector3 size = ObjectShaper.SizeOf(PrefabShapeCache.Get(def.terrainObject));
            if (ObjectChooser.Choose(def.terrainObject.name, size, TreeConverter.Special(def.terrainObject)).Form == PlantForm.PaintedTree)
                found.Add(o);
        }
        return found;
    }

    private void PaintAllTrees(TerrainGenerator generator, int b)
    {
        List<int> trees = UnpaintedTrees(generator.BiomeDefinitions[b]);
        if (trees.Count == 0)
        {
            EditorUtility.DisplayDialog("Painted Trees", "Every tree and bush of this biome that can be drawn as painted trees is drawn that way already. Trees with scripts (fruit to pick, for example) stay prefabs, because painted trees have none.", "OK");
            return;
        }
        var log = new StringBuilder();
        var kinds = new Dictionary<int, TreeKind>();
        try
        {
            for (int i = 0; i < trees.Count; i++)
            {
                GameObject prefab = generator.BiomeDefinitions[b].runtimeObjects[trees[i]].terrainObject;
                EditorUtility.DisplayProgressBar("Terrain Generator", prefab.name + ": building its levels of detail", i / (float)trees.Count);
                TreeKind kind = Build(prefab, log, () => TreeKindBuilder.FindOrMake(prefab, log));
                if (kind != null)
                    kinds[trees[i]] = kind;
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.SaveAssets();
        ChangeGenerator(generator, "Draw As Painted Trees", g =>
        {
            foreach (KeyValuePair<int, TreeKind> made in kinds)
            {
                BiomeObject def = g.BiomeDefinitions[b].runtimeObjects[made.Key];
                def.drawnAs = PlacedObjectDrawing.PaintedTree;
                def.treeKind = made.Value;
            }
        });
        settingsChangedByButton = true;
        dropReport = $"{kinds.Count} of {trees.Count} are drawn as painted trees now. Their rules did not change." + (log.Length > 0 ? "\n" + log.ToString().TrimEnd() : "");
        dropReportBiome = b;
        dropReportType = kinds.Count < trees.Count ? MessageType.Warning : MessageType.Info;
    }
}
#endif
