#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One undoable change of a painted wood: a brush stroke, a fill, a conversion. The tools work on <see cref="Grove"/>;
/// <see cref="Apply"/> puts it back into the asset, where every view shows it at once.
/// </summary>
public sealed class TreeEditSession
{
    public TreeField Field { get; }
    public TreeGrove Grove { get; }

    private readonly TreeFieldData data;
    private readonly string undoName;
    private readonly int undoGroup;
    private bool recorded;

    public TreeEditSession(TreeField field, string undoName)
    {
        Field = field;
        data = field.Data;
        this.undoName = undoName;
        Grove = new TreeGrove(data.Trees);
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName(undoName);
        undoGroup = Undo.GetCurrentGroup();
    }

    /// <summary>Puts the trees into the field. After every change, so that it can be seen.</summary>
    public void Apply()
    {
        if (!recorded) Undo.RegisterCompleteObjectUndo(data, undoName);
        recorded = true;
        data.SetTrees(Grove.Trees);
        EditorUtility.SetDirty(data);
    }

    /// <summary>Ends the change: one step in the Edit menu's Undo.</summary>
    public void Finish()
    {
        if (recorded && Field != null)
        {
            Field.SaveColliders();
            EditorSceneManager.MarkSceneDirty(Field.gameObject.scene);
        }
        Undo.CollapseUndoOperations(undoGroup);
    }

    /// <summary>An undo changes the trees, and the views notice when they are drawn: here they are.</summary>
    [InitializeOnLoadMethod]
    private static void ShowUndo() => Undo.undoRedoPerformed += SceneView.RepaintAll;

    // ------------------------------------------------------------------ fields
    /// <summary>
    /// A new, empty field in <paramref name="scene"/>, with its asset in the project's tree folder. On a
    /// <paramref name="terrain"/> it is a child of it, so that it moves along.
    /// </summary>
    public static TreeField CreateField(Scene scene, Terrain terrain = null)
    {
        TreeFieldData data = CreateData(terrain != null ? terrain.name : scene.name);
        GameObject go = GrassEditSession.NewObject("Trees", scene, terrain);
        go.SetActive(false); // it looks at its data when it starts
        var field = go.AddComponent<TreeField>();
        field.Data = data;
        go.SetActive(true);
        Undo.RegisterCreatedObjectUndo(go, "Create Tree Field");
        EditorSceneManager.MarkSceneDirty(go.scene);
        return field;
    }

    /// <summary>The asset of a new field, named after the scene or Terrain it is for.</summary>
    public static TreeFieldData CreateData(string where)
    {
        var data = ScriptableObject.CreateInstance<TreeFieldData>();
        AssetDatabase.CreateAsset(data, SMAssetsEditor.UniquePath(SMAssets.Trees, (string.IsNullOrEmpty(where) ? "Untitled" : where) + " Tree Field.asset"));
        return data;
    }

    /// <summary>The number of a kind in a field, which gets to know the kind when it is new to it.</summary>
    public static int Use(TreeFieldData data, TreeKind kind)
    {
        int at = data.IndexOf(kind);
        if (at >= 0) return at;
        at = data.Add(kind);
        EditorUtility.SetDirty(data);
        return at;
    }

    /// <summary>The field that belongs to a Terrain (one under it), or null.</summary>
    public static TreeField FieldOf(Terrain terrain) => terrain != null ? terrain.GetComponentInChildren<TreeField>(true) : null;

    /// <summary>Metres in the world per metre of a field.</summary>
    public static float ScaleOf(TreeField field)
    {
        Vector3 s = field.transform.lossyScale;
        return Mathf.Max(1e-4f, Mathf.Pow(Mathf.Abs(s.x * s.y * s.z), 1f / 3f));
    }

    public static GrassSpace SpaceOf(TreeField field) => new GrassSpace(field.transform, ScaleOf(field));

    /// <summary>The ground of a field, for the painting tools: the colliders of painted trees are not in the way.</summary>
    public static GrassSurface SurfaceOf(TreeField field) => new GrassSurface(field.gameObject, SpaceOf(field)) { Ignore = IsTree };

    internal static bool IsTree(Collider collider) => TreeField.TryFind(collider, out TreeField _, out int _);
}
#endif
