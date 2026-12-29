#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

// TerrainGeneratorEditor: the looks of the water - which look of the custom water system (PaintedTerrain/Water) the oceans, lakes,
// ponds, rivers and waterfalls get, how big their waves are, and the look's own settings right here (see TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    /// <summary>One kind of water: its material field, its wave size field, and what it looks like while the material field is empty.</summary>
    private sealed class LookRow
    {
        public string Field, Label, Tip, Waves, Empty;
    }

    private static readonly LookRow[] LookRows =
    {
        new LookRow { Field = "oceanMaterial", Label = "Oceans", Waves = "oceanWaves", Empty = "As Default", Tip = "The look of the oceans." },
        new LookRow { Field = "lakeMaterial", Label = "Lakes", Waves = "lakeWaves", Empty = "As Default", Tip = "The look of the lakes. A biome can have lakes of its own: Biomes > a biome > Water Here." },
        new LookRow { Field = "pondMaterial", Label = "Ponds", Waves = "pondWaves", Empty = "As Lakes", Tip = "The look of the ponds. Empty: they look like the lakes. A biome can have ponds of its own: Biomes > a biome > Water Here." },
        new LookRow { Field = "riverMaterial", Label = "Rivers", Waves = "riverWaves", Empty = "As Default", Tip = "The look of the rivers. The water moves with the current when the look has Follow The Current switched on (Natural River has)." },
        new LookRow { Field = "waterfallMaterial", Label = "Waterfalls", Empty = "As Rivers", Tip = "The look of the steep water where a river drops. Empty: like the rivers, with white water." },
        new LookRow { Field = "waterMaterial", Label = "Default", Empty = "Plain", Tip = "The look of every kind of water without one of its own. Empty: a plain water made by the terrain generator itself, with a colour for each kind." },
    };

    // The ready-made looks, read again now and then: someone may add one.
    private static Material[] readyLooks = new Material[0];
    private static List<string> urpProblems = new List<string>();
    private static bool drawnWithUrp = true;
    private static double looksReadAt = -100.0;

    private readonly Dictionary<Material, Editor> lookEditors = new Dictionary<Material, Editor>();

    private static void ReadLooks(bool again = false)
    {
        double now = EditorApplication.timeSinceStartup;
        if (!again && now - looksReadAt < 5.0)
            return;
        looksReadAt = now;
        readyLooks = WaterLookTools.ReadyMade != null ? WaterLookTools.ReadyMade() : new Material[0];
        urpProblems = WaterLookTools.UrpProblems != null ? WaterLookTools.UrpProblems() : new List<string>();
        drawnWithUrp = WaterLookTools.UsesUrp == null || WaterLookTools.UsesUrp();
    }

    private static string LookName(Material look) => ObjectNames.NicifyVariableName(look.name.Replace("Water_", ""));

    private static bool IsReadyLook(Material look) => Array.IndexOf(readyLooks, look) >= 0;

    /// <summary>The look belongs to the custom water system: it has waves, foam, a view below the surface, and things float on it.</summary>
    private static bool IsCustomLook(Material look) => WaveReader.Has(look);

    /// <summary>The looks of all kinds of water, with everything that belongs to them.</summary>
    private void DrawWaterLooks(TerrainGenerator generator)
    {
        ReadLooks();
        EditorGUILayout.Space(4);
        EditorGUILayout.LabelField(new GUIContent("Looks", "The water is drawn by the project's custom water system (PaintedTerrain/Water): waves that really move, foam at the shore, colours by depth, light and haze below the surface, and things that float."), EditorStyles.miniBoldLabel);
        EditorGUI.indentLevel++;

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel(new GUIContent("Start With", "Sets the looks of all kinds of water at once. Change each of them below."));
        if (GUILayout.Button(new GUIContent("Natural", "Natural Ocean, Natural Lake (also for ponds) and Natural River (also for waterfalls)."), EditorStyles.miniButtonLeft))
            SetLooks("NaturalOcean", "NaturalLake", "NaturalRiver");
        if (GUILayout.Button(new GUIContent("Anime", "Ocean, Anime (lakes and ponds) and River (rivers and waterfalls): brighter colours and clear edges of foam."), EditorStyles.miniButtonMid))
            SetLooks("Ocean", "Anime", "River");
        if (GUILayout.Button(new GUIContent("Plain", "The water the terrain generator makes itself: flat, with ripples that are only shading. The cheapest; nothing floats on waves and there is no view below the surface."), EditorStyles.miniButtonRight))
            SetLooks(null, null, null);
        EditorGUILayout.EndHorizontal();

        bool custom = false;
        foreach (LookRow row in LookRows)
        {
            SerializedProperty slot = serializedObject.FindProperty(row.Field);
            Material look = slot.objectReferenceValue as Material;
            Material drawn = look != null ? look : EmptyLook(row);
            custom |= IsCustomLook(drawn);

            DrawLookField(slot, row.Label, row.Tip, row.Empty, "World " + row.Label);
            EditorGUI.indentLevel++;
            if (row.Waves != null)
                using (new EditorGUI.DisabledScope(!IsCustomLook(drawn)))
                    DrawProp(row.Waves, "Wave Size");
            DrawLookFoldout(row.Field, slot, "World " + row.Label);
            EditorGUI.indentLevel--;
        }

        using (new EditorGUI.DisabledScope(!custom))
            DrawProp("waterMeshDetail", "Surface Detail");
        if (custom)
            EditorGUILayout.LabelField("   " + SurfaceSentence(generator), EditorStyles.wordWrappedMiniLabel);
        EditorGUI.indentLevel--;
        if (custom)
            DrawUrpProblems();
    }

    /// <summary>What a kind of water looks like while its field is empty; null = the generator's own plain water.</summary>
    private Material EmptyLook(LookRow row)
    {
        Material Of(string field) => serializedObject.FindProperty(field).objectReferenceValue as Material;
        Material other = row.Field == "pondMaterial" ? Of("lakeMaterial") : row.Field == "waterfallMaterial" ? Of("riverMaterial") : null;
        return other != null ? other : Of("waterMaterial");
    }

    /// <summary>A material field with a list of the ready-made looks behind it.</summary>
    /// <param name="empty">What it is called when there is no material.</param>
    /// <param name="ownName">Name for a copy of the look.</param>
    private void DrawLookField(SerializedProperty slot, string label, string tip, string empty, string ownName)
    {
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PropertyField(slot, new GUIContent(label, tip + "\n\nChoose one of the ready-made looks in the list on the right, or use a material of your own."));
        Material look = slot.objectReferenceValue as Material;
        string now = look == null ? empty : IsReadyLook(look) ? LookName(look) : "Your Own";
        if (EditorGUILayout.DropdownButton(new GUIContent(now, "Choose a look."), FocusType.Keyboard, EditorStyles.miniPullDown, GUILayout.Width(112f)))
        {
            ReadLooks(true);
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(empty), look == null, () => SetLook(slot, null));
            menu.AddSeparator("");
            foreach (Material ready in readyLooks)
            {
                Material chosen = ready;
                menu.AddItem(new GUIContent(LookName(ready)), ready == look, () => SetLook(slot, chosen));
            }
            if (look != null)
            {
                menu.AddSeparator("");
                menu.AddItem(new GUIContent("Make My Own Copy"), false, () => CopyLook(slot, ownName));
                menu.AddItem(new GUIContent("Show In Project"), false, () => EditorGUIUtility.PingObject(look));
            }
            menu.ShowAsContext();
        }
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>"Edit This Look": the material's own settings, without leaving the generator.</summary>
    private void DrawLookFoldout(string key, SerializedProperty slot, string ownName)
    {
        Material look = slot.objectReferenceValue as Material;
        if (look == null || !Foldout("look/" + key, "Edit This Look", false, "The settings of this material: colours, depth, waves, foam, current, light below the surface."))
            return;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        if (IsReadyLook(look))
        {
            EditorGUILayout.HelpBox(LookName(look) + " is one of the ready-made looks. Changing it changes all water that has it, also water you made by hand. Make a copy to change only this.", MessageType.Info);
            if (GUILayout.Button(new GUIContent("Make My Own Copy", "Copies the material to " + SMAssets.FolderPath(SMAssets.Water) + " and uses the copy here.")))
                CopyLook(slot, ownName);
        }
        if (IsCustomLook(look) && WaterLookTools.IsPlainUnderwater != null && WaterLookTools.IsPlainUnderwater(look) && WaterLookTools.SwitchOnUnderwater != null &&
            GUILayout.Button(new GUIContent("Switch On The Underwater Effects", "Beams that objects block, darker and bluer with the depth, a gentle wobble, floating specks and bubbles. For all water with this look.")))
            WaterLookTools.SwitchOnUnderwater(look);

        if (!lookEditors.TryGetValue(look, out Editor editor) || editor == null)
        {
            lookEditors[look] = editor = Editor.CreateEditor(look);
            InternalEditorUtility.SetIsInspectorExpanded(look, true); // else a material inside another inspector stays closed
        }
        // A material's inspector sets its own widths, and starts at the left.
        float label = EditorGUIUtility.labelWidth, field = EditorGUIUtility.fieldWidth;
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;
        editor.OnInspectorGUI();
        EditorGUI.indentLevel = indent;
        EditorGUIUtility.labelWidth = label;
        EditorGUIUtility.fieldWidth = field;
        EditorGUILayout.EndVertical();
    }

    private void ClearLookEditors()
    {
        foreach (Editor editor in lookEditors.Values)
            if (editor != null)
                DestroyImmediate(editor);
        lookEditors.Clear();
    }

    // Called from menus, which come after the inspector was drawn.
    private void SetLook(SerializedProperty slot, Material look)
    {
        slot.serializedObject.Update();
        slot.objectReferenceValue = look;
        slot.serializedObject.ApplyModifiedProperties();
        settingsChangedByButton = true;
        Repaint();
    }

    private void SetLooks(string ocean, string lake, string river)
    {
        ReadLooks(true);
        Material Find(string name) => name == null ? null : readyLooks.FirstOrDefault(m => m.name == "Water_" + name);
        if (ocean != null && (Find(ocean) == null || Find(lake) == null || Find(river) == null))
        {
            EditorUtility.DisplayDialog("Water", "The ready-made looks were not found. They belong in PaintedTerrain/Water/Materials.", "OK");
            return;
        }
        serializedObject.FindProperty("oceanMaterial").objectReferenceValue = Find(ocean);
        serializedObject.FindProperty("lakeMaterial").objectReferenceValue = Find(lake);
        serializedObject.FindProperty("riverMaterial").objectReferenceValue = Find(river);
        foreach (string same in new[] { "pondMaterial", "waterfallMaterial", "waterMaterial" })
            serializedObject.FindProperty(same).objectReferenceValue = null;
        serializedObject.ApplyModifiedProperties();
        settingsChangedByButton = true;
    }

    /// <summary>Copies the look in a field to the project's own assets, and uses the copy.</summary>
    private void CopyLook(SerializedProperty slot, string name)
    {
        slot.serializedObject.Update();
        Material look = slot.objectReferenceValue as Material;
        if (look == null)
            return;
        var copy = new Material(look);
        AssetDatabase.CreateAsset(copy, SMAssetsEditor.UniquePath(SMAssets.Water, name + " Water.mat"));
        AssetDatabase.SaveAssets();
        SetLook(slot, copy);
        EditorGUIUtility.PingObject(copy);
    }

    /// <summary>How far apart the points of the surfaces are with these settings.</summary>
    private string SurfaceSentence(TerrainGenerator generator)
    {
        int terrain = levelOfDetailProp.intValue > 0 ? levelOfDetailProp.intValue * 2 : 1;
        float detail = serializedObject.FindProperty("waterMeshDetail").floatValue;
        var parts = new List<string>();
        foreach (LookRow row in LookRows)
        {
            Material look = serializedObject.FindProperty(row.Field).objectReferenceValue as Material;
            look = look != null ? look : EmptyLook(row);
            if (row.Waves == null || !IsCustomLook(look))
                continue;
            int spacing = WaterLooks.SpacingFor(terrain, look, serializedObject.FindProperty(row.Waves).floatValue, generator.ScaleFactor, detail);
            parts.Add($"{row.Label.ToLowerInvariant()} {spacing * generator.ScaleFactor:0.#} m");
        }
        return "Points of the surface: " + string.Join(", ", parts) + $" apart (the terrain's own: {terrain * generator.ScaleFactor:0.#} m).";
    }

    private void DrawUrpProblems()
    {
        if (!drawnWithUrp)
        {
            EditorGUILayout.HelpBox("The looks of the water system are made for the Universal Render Pipeline (URP), and this project does not draw with URP at the moment: the water is drawn plainly.", MessageType.Warning);
            return;
        }
        if (urpProblems.Count == 0)
            return;
        EditorGUILayout.HelpBox("The water is drawn more simply than it could be, because of the URP settings:\n• " + string.Join("\n• ", urpProblems) +
            "\n\nDepth Texture: foam around rocks and players, moving light on the ground, haze under water. Opaque Texture: what is under water looks bent.", MessageType.Info);
        if (WaterLookTools.SwitchOnUrp != null && GUILayout.Button(new GUIContent("Switch On What The Water Needs", "In every URP asset of the project. Costs a little graphics power in every scene.")))
        {
            WaterLookTools.SwitchOnUrp();
            ReadLooks(true);
        }
    }

    // ------------------------------------------------------------------ the water of one biome

    private readonly Dictionary<Biome, SerializedObject> biomeWaterObjects = new Dictionary<Biome, SerializedObject>();

    /// <summary>The lakes and ponds of one biome: how likely they are, and how they differ from those of the rest of the world.</summary>
    private void DrawBiomeWater(TerrainGenerator generator, int b, Biome biome)
    {
        if (!Foldout($"biome/{b}/water", "Water Here - " + BiomeWaterSummary(biome), false,
                "Whether lakes, ponds and river springs may be in this biome, and what its lakes and ponds look like: a green, still one for a swamp, a clear, deep one for the mountains. Stored in the Biome asset."))
            return;
        if (!biomeWaterObjects.TryGetValue(biome, out SerializedObject so) || so.targetObject == null)
            biomeWaterObjects[biome] = so = new SerializedObject(biome);
        so.Update();
        EditorGUI.indentLevel++;
        if (biome.placement == BiomePlacement.Ocean)
        {
            EditorGUILayout.HelpBox("This biome is the ground of the sea. The look of the oceans is the same everywhere: Water > Looks.", MessageType.None);
        }
        else
        {
            SerializedProperty allows = so.FindProperty("allowsWaterBodies");
            EditorGUILayout.PropertyField(allows, new GUIContent("Water Bodies", allows.tooltip));
            using (new EditorGUI.DisabledScope(!allows.boolValue))
            {
                DrawBiomeWaterBody(generator, so, biome, "lakeLikelihood", "Lakes", "lakeWater", "lakeMaterial");
                DrawBiomeWaterBody(generator, so, biome, "pondLikelihood", "Ponds", "pondWater", "pondMaterial");
                SerializedProperty springs = so.FindProperty("riverSpringLikelihood");
                EditorGUILayout.PropertyField(springs, new GUIContent("River Springs", springs.tooltip));
            }
            if (!generator.EnableWater)
                EditorGUILayout.HelpBox("Water is off on the generator (Water section).", MessageType.Warning);
        }
        EditorGUI.indentLevel--;
        if (so.ApplyModifiedProperties())
        {
            settingsChangedByButton = true;
            if (!Application.isPlaying) // the lakes of a running world stay as they are
                WaterGenerator.ClearCaches();
        }
    }

    private void DrawBiomeWaterBody(TerrainGenerator generator, SerializedObject so, Biome biome, string likelihood, string label, string body, string worldLook)
    {
        SerializedProperty chance = so.FindProperty(likelihood), water = so.FindProperty(body);
        EditorGUILayout.PropertyField(chance, new GUIContent(label, chance.tooltip));
        using (new EditorGUI.DisabledScope(chance.floatValue <= 0f))
        {
            EditorGUI.indentLevel++;
            SerializedProperty look = water.FindPropertyRelative("look");
            DrawLookField(look, "Look", look.tooltip, "As Everywhere", biome.name + " " + label);
            Material drawn = look.objectReferenceValue as Material;
            if (drawn == null)
                drawn = generator.GetWaterMaterial(body == "lakeWater" ? WaterBodyType.Lake : WaterBodyType.Pond);
            Rel(water, "size", "Size (x)");
            Rel(water, "depth", "Depth (x)");
            using (new EditorGUI.DisabledScope(!IsCustomLook(drawn)))
                Rel(water, "waves", "Waves (x)");
            DrawLookFoldout(biome.name + "/" + body, look, biome.name + " " + label);
            EditorGUI.indentLevel--;
        }
    }

    private static string BiomeWaterSummary(Biome biome)
    {
        if (biome.placement == BiomePlacement.Ocean)
            return "the sea";
        if (!biome.allowsWaterBodies)
            return "none";
        var text = new StringBuilder();
        void Add(string what, float likelihood, BiomeWater own)
        {
            text.Append(text.Length > 0 ? ", " : "").Append(what).Append(likelihood <= 0f ? " none" : Mathf.Approximately(likelihood, 1f) ? " as set" : $" x{likelihood:0.##}");
            if (likelihood > 0f && own != null && !own.IsUsual)
                text.Append(own.look != null ? $" ({LookName(own.look)})" : " (their own)");
        }
        Add("lakes", biome.lakeLikelihood, biome.lakeWater);
        Add("ponds", biome.pondLikelihood, biome.pondWater);
        Add("springs", biome.riverSpringLikelihood, null);
        return text.ToString();
    }
}
#endif
