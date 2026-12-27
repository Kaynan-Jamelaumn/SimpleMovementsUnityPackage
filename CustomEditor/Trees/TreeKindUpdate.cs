#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Trees that were converted by an earlier version of the Tree Painter keep that version's mistakes until they are built
/// again. Asks once, after the project was opened or its scripts were changed, whether to do that now.
/// </summary>
internal static class TreeKindUpdate
{
    /// <summary>Asked for these rules: a later update without a restart in between asks again.</summary>
    private static readonly string Asked = "SimpleMovements.TreeKindUpdate." + TreeMaterials.Rules;

    [InitializeOnLoadMethod]
    private static void Begin()
    {
        if (!Application.isBatchMode && !SessionState.GetBool(Asked, false)) EditorApplication.delayCall += Ask;
    }

    private static void Ask()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return; // the next time then
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || TreeMaterials.Shader == null)
        {
            EditorApplication.delayCall += Ask;
            return;
        }
        SessionState.SetBool(Asked, true);
        List<TreeKind> old = Old();
        if (old.Count == 0 || !EditorUtility.DisplayDialog("Tree Painter", old.Count + (old.Count == 1 ? " kind of tree was" : " kinds of trees were") + " converted by an earlier version of the Tree Painter, "
            + "which got some colours wrong.\n\nBuild them again now? Painted trees and settings stay. Changes you made to the converted materials are lost.", "Build Again", "Later")) return;
        Debug.Log(Update(old));
    }

    /// <summary>The project's kinds an earlier version made and that can be built again.</summary>
    internal static List<TreeKind> Old()
    {
        var old = new List<TreeKind>();
        foreach (string found in AssetDatabase.FindAssets("t:" + nameof(TreeKind)))
        {
            var kind = AssetDatabase.LoadAssetAtPath<TreeKind>(AssetDatabase.GUIDToAssetPath(found));
            if (TreeKindBuilder.IsOld(kind) && TreeKindBuilder.AssetOf(kind) != null) old.Add(kind);
        }
        return old;
    }

    internal static string Update(List<TreeKind> old)
    {
        var log = new StringBuilder();
        int done = TreeKindBuilder.RebuildAll(old, log);
        SceneView.RepaintAll();
        return "Tree Painter: built " + done + " of " + old.Count + " kinds of trees again.\n" + log.ToString().TrimEnd();
    }
}
#endif
