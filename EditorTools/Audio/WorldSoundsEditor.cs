#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>The sounds of the open world, biome by biome: what is heard, a button to hear it, and one to make it one's own.</summary>
[CustomEditor(typeof(WorldSounds))]
internal sealed class WorldSoundsEditor : Editor
{
    [MenuItem(SMMenu.Sound + "Add World Sounds", false, SMMenu.Order.Sound + 1)]
    private static void Add()
    {
        var there = FindAnyObjectByType<WorldSounds>();
        if (there == null)
        {
            var terrain = FindAnyObjectByType<TerrainGenerator>();
            there = terrain != null ? Undo.AddComponent<WorldSounds>(terrain.gameObject) : new GameObject("World Sounds").AddComponent<WorldSounds>();
            if (terrain == null)
                Undo.RegisterCreatedObjectUndo(there.gameObject, "Add World Sounds");
        }
        Selection.activeObject = there.gameObject;
    }

    private static List<Biome> OfTheTerrain()
    {
        var found = new List<Biome>();
        var terrain = FindAnyObjectByType<TerrainGenerator>();
        if (terrain != null && terrain.BiomeDefinitions != null)
            foreach (BiomeInstance b in terrain.BiomeDefinitions)
                if (b != null && b.BiomePrefab != null && !found.Contains(b.BiomePrefab))
                    found.Add(b.BiomePrefab);
        return found;
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        SMEditorGUI.Explain("Biomes sound by themselves: the package chooses by their name and climate. Here you give them sounds of your own.");
        SerializedProperty list = serializedObject.FindProperty("biomes");
        bool builtIn = serializedObject.FindProperty("builtInForTheRest").boolValue;
        var own = new HashSet<Object>();
        int gone = -1;
        for (int i = 0; i < list.arraySize; i++)
        {
            SerializedProperty e = list.GetArrayElementAtIndex(i), biome = e.FindPropertyRelative("biome");
            var b = biome.objectReferenceValue as Biome;
            own.Add(b);
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                if (GUI.Button(SMEditorGUI.Middle(row.Right(58f)), SMEditorGUI.Text("Remove", "It sounds like the package has it again."), EditorStyles.miniButton))
                    gone = i;
                EditorGUI.PropertyField(row.rest, biome);
                string name = b != null ? ((Object)b).name : "Biome";
                SoundListening.Slot(e.FindPropertyRelative("day"), "By Day", "Heard by day.", builtIn ? WorldSounds.BuiltIn(b, false) : null, b, name + " Day");
                SoundListening.Slot(e.FindPropertyRelative("night"), "By Night", "Heard by night.", e.FindPropertyRelative("day").objectReferenceValue != null ? (Soundscape)e.FindPropertyRelative("day").objectReferenceValue : builtIn ? WorldSounds.BuiltIn(b, true) : null, b, name + " Night");
            }
        }
        if (gone >= 0)
            list.DeleteArrayElementAtIndex(gone);

        GUILayout.Space(4f);
        List<Biome> biomes = OfTheTerrain();
        GUILayout.Label(biomes.Count == 0 ? "No terrain in this scene" : "The other biomes of the terrain", EditorStyles.miniBoldLabel);
        foreach (Biome b in biomes)
        {
            if (own.Contains(b))
                continue;
            Soundscape heard = builtIn ? WorldSounds.BuiltIn(b, false) : null;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Own", "Gives it sounds of its own."), EditorStyles.miniButton))
            {
                list.InsertArrayElementAtIndex(list.arraySize);
                SerializedProperty e = list.GetArrayElementAtIndex(list.arraySize - 1);
                e.FindPropertyRelative("biome").objectReferenceValue = b;
                e.FindPropertyRelative("day").objectReferenceValue = SoundListening.Copy(heard, b, ((Object)b).name + " Day");
                e.FindPropertyRelative("night").objectReferenceValue = null;
            }
            SoundListening.Button(SMEditorGUI.Middle(row.Right(40f)), SoundListening.ClipOf(heard));
            EditorGUI.LabelField(row.rest, ((Object)b).name, heard != null ? $"\"{heard.name}\"" : "silent");
        }
        GUILayout.Space(4f);
        var world = (WorldSounds)target;
        SoundLibrary library = SoundLibrary.Instance;
        SoundListening.Slot(serializedObject.FindProperty("coast"), "Near The Sea", "On top of the biome's sounds.", builtIn && library != null ? library.Place("Sea Near") : null, null, "Coast");
        SoundListening.Slot(serializedObject.FindProperty("fight"), "In A Fight", "While mobs are after the player.", library != null && library.fightMusic ? library.Place("Fight") : null, null, "World Fight");
        EditorGUILayout.PropertyField(serializedObject.FindProperty("builtInForTheRest"));
        serializedObject.ApplyModifiedProperties();
    }
}
#endif
