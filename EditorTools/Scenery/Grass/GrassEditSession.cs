#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One undoable change of a painted field: a brush stroke, a fill, a conversion. The tools work on <see cref="Canvas"/>;
/// <see cref="Apply"/> puts the tiles that changed back into the asset, where every view shows them at once.
/// <para>Undo keeps the tiles a session touched, not the whole field. A tile that is new stays in the asset when its first
/// stroke is undone: empty, and ready for the redo.</para>
/// </summary>
public sealed class GrassEditSession
{
    public GrassFieldData Data { get; }
    public GrassCanvas Canvas { get; }

    private readonly string undoName;
    private readonly int undoGroup;
    private readonly HashSet<GrassTileData> recorded = new HashSet<GrassTileData>(ReferenceComparer<GrassTileData>.Instance);

    public GrassEditSession(GrassFieldData data, string undoName)
    {
        Data = data;
        this.undoName = undoName;
        Canvas = new GrassCanvas((x, z) =>
        {
            GrassTileData tile = Data.Find(x, z);
            return tile != null ? tile.Read() : null;
        });
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName(undoName);
        undoGroup = Undo.GetCurrentGroup();
    }

    /// <summary>Puts what changed since the last call into the field.</summary>
    public void Apply() => Canvas.Flush(Write);

    /// <summary>Ends the change: one step in the Edit menu's Undo.</summary>
    public void Finish()
    {
        Apply();
        Canvas.Close();
        Undo.CollapseUndoOperations(undoGroup);
    }

    private void Write(int x, int z, GrassTile tile)
    {
        GrassTileData to = Data.FindOrCreate(x, z, out bool created);
        if (created)
        {
            to.hideFlags = HideFlags.HideInHierarchy;
            if (AssetDatabase.Contains(Data)) AssetDatabase.AddObjectToAsset(to, Data);
            EditorUtility.SetDirty(Data);
        }
        if (recorded.Add(to)) Undo.RegisterCompleteObjectUndo(to, undoName);
        to.Write(tile);
        EditorUtility.SetDirty(to);
    }

    /// <summary>An undo changes the tiles, and the views notice when they are drawn: here they are.</summary>
    [InitializeOnLoadMethod]
    private static void ShowUndo() => Undo.undoRedoPerformed += SceneView.RepaintAll;

    // ------------------------------------------------------------------ fields
    /// <summary>
    /// A new, empty field in <paramref name="scene"/>, with its asset in the project's grass folder. On a
    /// <paramref name="terrain"/> it is a child of it, so that it moves along.
    /// </summary>
    public static GrassField CreateField(Scene scene, Terrain terrain = null)
    {
        GrassFieldData data = CreateData(terrain != null ? terrain.name : scene.name);
        GameObject go = NewObject("Grass", scene, terrain);
        var field = go.AddComponent<GrassField>();
        field.Data = data;
        Undo.RegisterCreatedObjectUndo(go, "Create Grass Field");
        EditorSceneManager.MarkSceneDirty(go.scene);
        return field;
    }

    /// <summary>An object for a painted field: at the scene's origin, or at a Terrain's and under it.</summary>
    internal static GameObject NewObject(string name, Scene scene, Terrain terrain)
    {
        var go = new GameObject(name);
        if (scene.IsValid()) SceneManager.MoveGameObjectToScene(go, scene);
        if (terrain != null)
        {
            // Unity draws a Terrain without its rotation and scale: the field has none of its own either.
            Transform parent = terrain.transform;
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(terrain.GetPosition(), Quaternion.identity);
            Vector3 scale = parent.lossyScale;
            if (IsOne(scale.x) && IsOne(scale.y) && IsOne(scale.z)) go.transform.localScale = Vector3.one;
            else go.transform.SetParent(null, true);
            if (go.transform.parent == null) go.transform.localScale = Vector3.one;
        }
        return go;
    }

    /// <summary>The asset of a new field, named after the scene or Terrain it is for.</summary>
    public static GrassFieldData CreateData(string where)
    {
        var data = ScriptableObject.CreateInstance<GrassFieldData>();
        AssetDatabase.CreateAsset(data, SMAssetsEditor.UniquePath(SMAssets.Grass, (string.IsNullOrEmpty(where) ? "Untitled" : where) + " Grass Field.asset"));
        return data;
    }

    /// <summary>The number of a type in a field, which gets to know the type when it is new to it.</summary>
    public static int Use(GrassFieldData data, GrassType type)
    {
        int at = data.IndexOf(type);
        if (at >= 0) return at;
        at = data.Add(type);
        EditorUtility.SetDirty(data);
        return at;
    }

    private static bool IsOne(float v) => Mathf.Abs(v - 1f) < 1e-3f;

    /// <summary>The field that belongs to a terrain (one under it), or null.</summary>
    public static GrassField FieldOf(Terrain terrain) => terrain != null ? terrain.GetComponentInChildren<GrassField>(true) : null;
}
#endif
