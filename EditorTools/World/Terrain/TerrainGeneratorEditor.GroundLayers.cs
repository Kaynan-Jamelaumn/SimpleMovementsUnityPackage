#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: what the ground of a biome is made of - its first texture and the layers over it (patches, slopes, heights, near water), with
// a picture of how they mix (see TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    private readonly Dictionary<Biome, SerializedObject> biomeGroundObjects = new Dictionary<Biome, SerializedObject>();

    /// <summary>The ground of one biome. Stored in its Biome asset.</summary>
    private void DrawBiomeGround(TerrainGenerator generator, int b, Biome biome)
    {
        if (!Foldout($"biome/{b}/ground", "Ground - " + GroundSummary(biome), false,
                "The textures of this biome's ground and where each of them shows: soil in patches, rock on the slopes, snow on the peaks, mud by the water. Stored in the Biome asset."))
            return;
        if (!biomeGroundObjects.TryGetValue(biome, out SerializedObject so) || so.targetObject == null)
            biomeGroundObjects[biome] = so = new SerializedObject(biome);
        so.Update();
        EditorGUI.indentLevel++;

        float repeat = serializedObject.FindProperty("terrainTextureSize").floatValue;
        DrawGroundPreview(GroundPreview.Of(biome, repeat > 0f ? repeat : generator.TerrainTextureWorldSize));
        SerializedProperty first = so.FindProperty("texture"), layers = so.FindProperty("groundLayers"), more = so.FindProperty("textureVariations");
        EditorGUILayout.PropertyField(first, new GUIContent("First Texture", "It lies everywhere. The layers below cover parts of it."));

        for (int i = 0; i < layers.arraySize; i++)
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            Rect head = EditorGUILayout.GetControlRect(false, 18f);
            GUI.Label(head, SMEditorGUI.Text($"      Layer {i + 1}" + (i >= GroundLayer.Most ? " - not drawn: " + GroundLayer.Most + " are the most" : ""), "A later layer lies on top of the ones before it."), EditorStyles.miniBoldLabel);
            bool up = GUI.Button(new Rect(head.xMax - 72f, head.y, 24f, 16f), new GUIContent("▲", "Move it up: below the one before it."), EditorStyles.miniButton);
            bool down = GUI.Button(new Rect(head.xMax - 48f, head.y, 24f, 16f), new GUIContent("▼", "Move it down: over the one after it."), EditorStyles.miniButton);
            bool remove = GUI.Button(new Rect(head.xMax - 24f, head.y, 24f, 16f), new GUIContent("✕", "Remove this layer."), EditorStyles.miniButton);
            EditorGUILayout.PropertyField(layers.GetArrayElementAtIndex(i), GUIContent.none);
            EditorGUILayout.EndVertical();
            if (up && i > 0)
                layers.MoveArrayElement(i, i - 1);
            else if (down && i < layers.arraySize - 1)
                layers.MoveArrayElement(i, i + 1);
            else if (remove)
                layers.DeleteArrayElementAtIndex(i--);
        }

        EditorGUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GroundStyles.All.Count > 1 && GroundStyles.HasStyles(biome) && GUILayout.Button(new GUIContent($"Style: {GroundStyles.StyleOf(biome) ?? "several"} ▾", "Shows the same grounds in another style. Where each of them shows stays as it is."), GUILayout.Width(130)))
            GroundStyles.ShowMenu(new[] { biome }, GroundChanged);
        if (GUILayout.Button(new GUIContent("Ready-Made Ground ▾", "Takes the textures and layers of a biome of the Biome Library."), GUILayout.Width(150)))
            ShowReadyGrounds(biome);
        using (new EditorGUI.DisabledScope(layers.arraySize >= GroundLayer.Most))
            if (GUILayout.Button(new GUIContent("Add Layer ▾", "Adds another texture: in patches, on slopes, high up, low down or near water."), GUILayout.Width(110)))
                ShowAddLayer(biome);
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.PropertyField(more, new GUIContent("More Of The Same Kind", more.tooltip), true);
        DrawGroundHints(generator, biome);

        EditorGUI.indentLevel--;
        if (so.ApplyModifiedProperties())
            settingsChangedByButton = true;
    }

    /// <summary>Textures were changed from a menu.</summary>
    private void GroundChanged()
    {
        settingsChangedByButton = true;
        Repaint();
    }

    private static void DrawGroundPreview(Texture2D picture)
    {
        if (picture == null)
            return;
        Rect area = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect(false, Mathf.Clamp(EditorGUIUtility.currentViewWidth * 0.36f, 90f, 170f)));
        float width = Mathf.Min(area.width, area.height * picture.width / picture.height);
        var r = new Rect(area.x, area.y, width, width * picture.height / picture.width);
        if (Event.current.type == EventType.Repaint)
            GUI.DrawTexture(r, picture, ScaleMode.StretchToFill, false);
        SMEditorGUI.Tip(r, "The ground from above, about 66 units across: a plain with a pond on the left, a hill on the right. Mixed as the terrain mixes it.");
    }

    private static string GroundSummary(Biome biome)
    {
        if (biome.texture == null)
            return "no texture";
        List<GroundLayer> layers = GroundTable.LayersOf(biome);
        return layers.Count == 0 ? biome.texture.name : biome.texture.name + " + " + string.Join(", ", layers.ConvertAll(l => l.texture.name));
    }

    private void DrawGroundHints(TerrainGenerator generator, Biome biome)
    {
        List<GroundLayer> layers = GroundTable.LayersOf(biome);
        if ((TerrainShaderMode)serializedObject.FindProperty("terrainShader").enumValueIndex == TerrainShaderMode.ProjectShader)
            EditorGUILayout.HelpBox("The project's own terrain shader is chosen (Terrain Material section). It draws only the first texture: the layers need the package's shader.", MessageType.Warning);
        else if (layers.Count > 0 && !generator.EnableTextureVariations)
            EditorGUILayout.HelpBox("Texture Variations are off (their section above): only the first texture is drawn.", MessageType.Warning);
        Texture2D first = biome.texture;
        GroundLayer other = first == null ? null : layers.Find(l => l.texture.width != first.width || l.texture.height != first.height || l.texture.format != first.format || l.texture.mipmapCount != first.mipmapCount);
        if (other != null)
            EditorGUILayout.HelpBox($"{other.texture.name} ({other.texture.width} x {other.texture.height} {other.texture.format}) and {first.name} ({first.width} x {first.height} {first.format}) have " +
                "different sizes or import settings: all ground textures are then converted to one size, which takes more memory. Give them the same settings.", MessageType.Info);
    }

    private void ShowAddLayer(Biome biome)
    {
        var menu = new GenericMenu();
        void Add(string label, GroundPlace place) => menu.AddItem(new GUIContent(label), false, () =>
        {
            Undo.RecordObject(biome, "Add Ground Layer");
            biome.groundLayers ??= new List<GroundLayer>();
            biome.groundLayers.Add(GroundPresets.Usual(place));
            EditorUtility.SetDirty(biome);
            settingsChangedByButton = true;
            Repaint();
        });
        Add("In Patches (soil, moss, flowers...)", GroundPlace.Patches);
        Add("On Slopes (rock)", GroundPlace.Slopes);
        Add("High Up (snow)", GroundPlace.High);
        Add("Low Down (mud, deep sand)", GroundPlace.Low);
        Add("Near Water (mud, wet sand)", GroundPlace.Wet);
        menu.ShowAsContext();
    }

    private void ShowReadyGrounds(Biome biome)
    {
        var menu = new GenericMenu();
        foreach (BiomeRecipe recipe in BiomeLibrary.All)
        {
            BiomeRecipe chosen = recipe;
            menu.AddItem(new GUIContent(BiomeLibrary.NameOf(recipe.Shelf) + "/" + recipe.Name), false, () =>
            {
                Undo.RecordObject(biome, "Ready-Made Ground");
                BiomeMaker.Forget();
                BiomeMaker.GiveGround(chosen, biome, null, GroundStyles.StyleFor(biome));
                EditorUtility.SetDirty(biome);
                settingsChangedByButton = true;
                Repaint();
            });
        }
        menu.ShowAsContext();
    }
}
#endif
