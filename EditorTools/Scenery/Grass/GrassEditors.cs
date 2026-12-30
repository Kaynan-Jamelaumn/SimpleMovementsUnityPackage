#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Inspector of a <see cref="GrassType"/>: its settings, what its levels of detail are, and a way to build them again.</summary>
[CustomEditor(typeof(GrassType))]
[CanEditMultipleObjects]
public sealed class GrassTypeEditor : Editor
{
    private string report = "";

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        if (targets.Length > 1) return;
        var type = (GrassType)target;

        if (type.material != null && !GrassMaterials.IsGrass(type.material))
        {
            EditorGUILayout.HelpBox("The material needs the shader " + GrassMaterials.ShaderName + ".", MessageType.Error);
            if (GUILayout.Button("Make a Grass Material That Looks Like It"))
            {
                Undo.RecordObject(type, "Grass Material");
                type.material = GrassMaterials.For(type.material, type.name, out bool _);
                EditorUtility.SetDirty(type);
            }
        }

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Levels of Detail", EditorStyles.boldLabel);
        if (type.LevelCount == 0) EditorGUILayout.LabelField("Nothing is built yet: drop the prefab of a tuft on the Grass Painter window.", EditorStyles.wordWrappedMiniLabel);
        else
        {
            for (int l = 0; l < type.LevelCount; l++)
            {
                GrassType.Level level = type.GetLevel(l);
                string until = l < type.LevelCount - 1 ? "to " + (level.handOver * type.detail).ToString("0") + " m" : "to the end";
                EditorGUILayout.LabelField(level.TriangleCount.ToString("N0") + " triangles", until);
            }
            EditorGUILayout.LabelField(type.Solid
                ? "Not a tuft of blades: it is drawn as modelled, and shrinks away at the end of its distance."
                : "Metres on a screen of 1080 lines with a camera of 60 degrees; farther on larger screens and with narrower cameras.", EditorStyles.wordWrappedMiniLabel);
        }

        GameObject source = GrassTypeBuilder.SourceOf(type);
        using (new EditorGUI.DisabledScope(source == null))
        {
            if (GUILayout.Button(source != null ? "Build Again from " + source.name : "The Prefab It Was Made from Is Gone"))
            {
                var log = new StringBuilder();
                GrassTypeBuilder.Rebuild(type, log);
                report = log.ToString().TrimEnd();
            }
        }
        if (report.Length > 0) EditorGUILayout.HelpBox(report, MessageType.None);
    }
}

/// <summary>Inspector of a <see cref="GrassField"/>: its settings, how much is painted, and the way to the painter.</summary>
[CustomEditor(typeof(GrassField))]
public sealed class GrassFieldEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        var field = (GrassField)target;
        EditorGUILayout.Space(8f);
        if (field.Data != null)
        {
            var text = new StringBuilder();
            text.Append(field.Data.Count.ToString("N0")).Append(" tufts of ");
            int kinds = 0;
            foreach (GrassType type in field.Data.Types)
                if (type != null) text.Append(kinds++ > 0 ? ", " : "").Append(type.name);
            EditorGUILayout.LabelField(kinds > 0 ? text.ToString() : "Nothing is painted yet.", EditorStyles.wordWrappedMiniLabel);
        }
        if (GUILayout.Button("Open the Grass Painter", GUILayout.Height(24f))) GrassPainterWindow.Open(field);
    }
}
#endif
