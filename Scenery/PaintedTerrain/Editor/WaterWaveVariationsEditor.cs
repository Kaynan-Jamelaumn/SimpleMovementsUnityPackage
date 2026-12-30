using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>The Inspector of <see cref="WaterWaveVariations"/>: a checkbox and sliders for every variation.</summary>
[CustomEditor(typeof(WaterWaveVariations)), CanEditMultipleObjects]
public sealed class WaterWaveVariationsEditor : Editor
{
    private SerializedProperty variations, strength, chaos, fadeTime;

    private void OnEnable()
    {
        foreach (Object o in targets)
            ((WaterWaveVariations)o).Get(WaveKind.MainSwell); // makes sure that there are six
        variations = serializedObject.FindProperty("variations");
        strength = serializedObject.FindProperty("strength");
        chaos = serializedObject.FindProperty("chaos");
        fadeTime = serializedObject.FindProperty("fadeTime");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        EditorGUILayout.PropertyField(strength);
        EditorGUILayout.PropertyField(chaos);
        EditorGUILayout.PropertyField(fadeTime);
        EditorGUILayout.LabelField("Variations", EditorStyles.boldLabel);
        for (int i = 0; i < Mathf.Min(variations.arraySize, WaveVariation.Count); i++)
            WaveVariationGUI.Fields(variations.GetArrayElementAtIndex(i), i);
        serializedObject.ApplyModifiedProperties();

        if (GUILayout.Button(new GUIContent("Take The Waves Of The Material", "Starts again from what the water's material says.")))
            foreach (Object o in targets)
            {
                Undo.RecordObject(o, "Take Waves Of The Material");
                ((WaterWaveVariations)o).TakeFromMaterial();
                EditorUtility.SetDirty(o);
                PrefabUtility.RecordPrefabInstancePropertyModifications(o);
            }
        if (targets.Any(o => !WaveVariation.Has(((WaterWaveVariations)o).GetComponent<Renderer>().sharedMaterial)))
            EditorGUILayout.HelpBox("The material of this object has no wave variations: choose one with the shader SimpleMovements/Anime Water.", MessageType.Warning);
    }
}
