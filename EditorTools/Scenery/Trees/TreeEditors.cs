#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Inspector of a <see cref="TreeKind"/>: its settings, what its levels of detail are, what its materials are, and ways to
/// build it again and to make a prefab of it.
/// </summary>
[CustomEditor(typeof(TreeKind))]
[CanEditMultipleObjects]
public sealed class TreeKindEditor : Editor
{
    private string report = "";

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        if (targets.Length > 1) return;
        var kind = (TreeKind)target;
        for (int m = 0; m < kind.materials.Length; m++)
        {
            if (TreeMaterials.IsTree(kind.materials[m])) continue;
            EditorGUILayout.HelpBox((kind.materials[m] != null ? kind.materials[m].name : "Material " + m) + " needs the shader " + TreeMaterials.ShaderName + ".", MessageType.Error);
            if (GUILayout.Button("Make a Tree Material That Looks Like It"))
            {
                Undo.RecordObject(kind, "Tree Material");
                kind.materials[m] = TreeMaterials.For(kind.materials[m], kind.name, out bool _);
                EditorUtility.SetDirty(kind);
            }
        }

        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField("Levels of Detail", EditorStyles.boldLabel);
        if (kind.LevelCount == 0) EditorGUILayout.LabelField("Nothing is built yet: drop the prefab of a tree on the Tree Painter window.", EditorStyles.wordWrappedMiniLabel);
        else
        {
            EditorGUILayout.LabelField("As modelled", kind.SourceTriangles.ToString("N0") + " triangles" + (kind.HiddenTriangles > 0 ? ", " + kind.HiddenTriangles.ToString("N0") + " of them inside" : ""));
            for (int l = 0; l < kind.LevelCount; l++)
            {
                TreeKind.Level level = kind.GetLevel(l);
                string until = l < kind.LevelCount - 1 ? "to " + (level.handOver * kind.detail).ToString("0") + " m" : "to the end";
                EditorGUILayout.LabelField(level.TriangleCount.ToString("N0") + " triangles", until);
            }
            EditorGUILayout.LabelField("Metres for a tree of size 1 on a screen of 1080 lines with a camera of 60 degrees; farther on larger screens, with narrower cameras and for larger trees.",
                EditorStyles.wordWrappedMiniLabel);
        }

        GameObject source = TreeKindBuilder.AssetOf(kind);
        DrawRoles(kind);
        using (new EditorGUI.DisabledScope(source == null))
        {
            if (GUILayout.Button(new GUIContent(source != null ? "Build Again from " + source.name : "The Prefab It Was Made from Is Gone",
                "Its shape, levels of detail and colours, from the prefab. Changes you made to its converted materials are lost; everything else stays.")))
            {
                var log = new StringBuilder();
                EditorUtility.DisplayProgressBar("Tree Painter", kind.name, 0.5f);
                try
                {
                    TreeKindBuilder.Rebuild(kind, log, new System.Collections.Generic.HashSet<Material>());
                }
                finally
                {
                    EditorUtility.ClearProgressBar();
                }
                report = log.ToString().TrimEnd();
                SceneView.RepaintAll();
            }
        }
        using (new EditorGUI.DisabledScope(!kind.Ready))
        {
            if (GUILayout.Button(new GUIContent("Make a Prefab", "The new model as an ordinary prefab with a LOD Group, colliders and wind, for single trees you place by hand.")))
            {
                GameObject made = TreePrefabMaker.Make(kind);
                EditorGUIUtility.PingObject(made);
                report = "• " + AssetDatabase.GetAssetPath(made);
            }
        }
        if (report.Length > 0) EditorGUILayout.HelpBox(report, MessageType.None);
    }

    private static void DrawRoles(TreeKind kind)
    {
        if (kind.materials.Length < 2 && kind.roles.Length == 0) return;
        EditorGUILayout.Space(8f);
        EditorGUILayout.LabelField(new GUIContent("What Is What", "Leaves flutter and fall; wood only bends. If the painter guessed wrong, say it here and build again."), EditorStyles.boldLabel);
        for (int m = 0; m < kind.materials.Length; m++)
        {
            TreeRole now = m < kind.roles.Length ? kind.roles[m] : TreeRole.Auto;
            var then = (TreeRole)EditorGUILayout.EnumPopup(kind.materials[m] != null ? kind.materials[m].name : "Material " + m, now);
            if (then == now) continue;
            Undo.RecordObject(kind, "Tree Material Role");
            if (kind.roles.Length != kind.materials.Length) System.Array.Resize(ref kind.roles, kind.materials.Length);
            kind.roles[m] = then;
            EditorUtility.SetDirty(kind);
        }
    }
}

/// <summary>Inspector of a <see cref="TreeField"/>: its settings, how much is painted, and the way to the painter.</summary>
[CustomEditor(typeof(TreeField))]
public sealed class TreeFieldEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var field = (TreeField)target;
        TreeColliderTime before = field.Colliders;
        DrawDefaultInspector();
        if (field.Colliders != before) field.SaveColliders();
        EditorGUILayout.Space(8f);
        if (field.Data != null)
        {
            var text = new StringBuilder();
            text.Append(field.Data.Trees.Count.ToString("N0")).Append(" trees of ");
            int kinds = 0;
            foreach (TreeKind kind in field.Data.Kinds)
                if (kind != null) text.Append(kinds++ > 0 ? ", " : "").Append(kind.name);
            EditorGUILayout.LabelField(kinds > 0 ? text.ToString() : "Nothing is painted yet.", EditorStyles.wordWrappedMiniLabel);
            if (field.Colliders == TreeColliderTime.InScene)
            {
                EditorGUILayout.LabelField("The painter keeps the colliders in the scene up to date. After changes to a kind of tree:", EditorStyles.wordWrappedMiniLabel);
                using (new EditorGUI.DisabledScope(Application.isPlaying))
                    if (GUILayout.Button("Make the Colliders Again")) field.SaveColliders();
            }
        }
        if (GUILayout.Button("Open the Tree Painter", GUILayout.Height(24f))) TreePainterWindow.Open(field);
    }
}
#endif
