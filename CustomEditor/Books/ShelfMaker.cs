#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProceduralDungeon;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Makes shelves of models: puts a <see cref="BookShelf"/> on them, finds their boards (<see cref="ShelfBoards"/>), gives them a
/// collider, hides the books that are part of the model. For what is selected, in the scene or in the Project window, with
/// Tools ▸ SimpleMovements ▸ Books ▸ Make Shelves Of The Selected Models.
/// </summary>
public static class ShelfMaker
{
    private const string Menu = SMMenu.Root + "Books/Make Shelves Of The Selected Models";
    /// <summary>A model that is larger is no shelf but a room with shelves in it (metres).</summary>
    private const float Largest = 8f;

    // ------------------------------------------------------------------ the menu

    [MenuItem(Menu, true)]
    private static bool CanMake() => Selection.gameObjects.Length > 0;

    [MenuItem(Menu, false, SMMenu.Inventory + 3)]
    private static void MakeOfSelection()
    {
        List<GameObject> things = Selection.gameObjects.Where(g => !EditorUtility.IsPersistent(g)).ToList(), assets = Selection.gameObjects.Where(EditorUtility.IsPersistent).ToList();
        bool copies = true;
        if (assets.Any(a => !IsModelFile(a)))
        {
            int answer = EditorUtility.DisplayDialogComplex("Make Shelves",
                $"{(assets.Count == 1 ? $"\"{assets[0].name}\" is a prefab." : $"{assets.Count} of the selected things are prefabs or models.")} Shall new prefabs be made of them, or the prefabs themselves be changed? Changing them cannot be undone.",
                "Make New Ones", "Cancel", "Change Them");
            if (answer == 1)
                return;
            copies = answer == 0;
        }
        var made = new List<Object>();
        var said = new List<string>();
        foreach (GameObject g in things)
        {
            BookShelf shelf = Make(g, out string what);
            made.Add(shelf.gameObject);
            said.Add($"{g.name}: {what}");
        }
        foreach (GameObject a in assets)
        {
            GameObject prefab = OfPrefab(a, copies || IsModelFile(a), out string what);
            if (prefab != null)
                made.Add(prefab);
            said.Add($"{a.name}: {what}");
        }
        if (made.Count > 0)
        {
            Selection.objects = made.ToArray();
            EditorGUIUtility.PingObject(made[0]);
        }
        EditorUtility.DisplayDialog("Make Shelves", string.Join("\n", said.Take(12)) + (said.Count > 12 ? $"\n... and {said.Count - 12} more" : ""), "OK");
    }

    private static bool IsModelFile(GameObject asset) => PrefabUtility.GetPrefabAssetType(asset) == PrefabAssetType.Model;

    // ------------------------------------------------------------------ making

    /// <summary>Makes a shelf of something that stands in a scene, or of the contents of a prefab that is being changed.</summary>
    public static BookShelf Make(GameObject model, out string what)
    {
        BookShelf shelf = model.GetComponentInChildren<BookShelf>(true);
        if (shelf == null)
        {
            shelf = Add<BookShelf>(model);
            if (IsAskew(model.transform))
                shelf = GiveItsOwnObject(shelf);
        }
        List<Transform> loose = LooseBooks(shelf);
        what = FindBoards(shelf, out _);
        if (loose.Count > 0 && shelf.Shows == BookShelfShows.Books)
        {
            HideParts(loose);
            what += $" {loose.Count} of the model's own books were switched off.";
        }
        if (shelf.GetComponentInChildren<Collider>(true) == null)
            AddBox(shelf);
        return shelf;
    }

    /// <summary>A prefab with a shelf in it: a new one beside <paramref name="prefab"/>, or itself changed.</summary>
    internal static GameObject OfPrefab(GameObject prefab, bool copy, out string what)
    {
        string path = AssetDatabase.GetAssetPath(prefab);
        if (copy)
        {
            string folder = path.StartsWith("Assets/", StringComparison.Ordinal) ? Path.GetDirectoryName(path).Replace('\\', '/') : SMAssetsEditor.Folder(SMAssets.Dungeons);
            path = AssetDatabase.GetAssetPath(PieceFit.Copy(prefab, PieceNeeds.Foot | PieceNeeds.Collider, folder, "Shelf"));
        }
        string said = "";
        GameObject saved = Change(path, contents => Make(contents, out said));
        what = said;
        return saved;
    }

    /// <summary>
    /// A new prefab like <paramref name="prefab"/> with a <see cref="BookShelf"/> on it whose boards were found in its model; null when
    /// it has none.
    /// </summary>
    internal static GameObject WithBoards(GameObject prefab, out string what)
    {
        GameObject made = OfPrefab(prefab, true, out what);
        BookShelf shelf = made != null ? made.GetComponentInChildren<BookShelf>(true) : null;
        if (shelf != null && !IsFresh(shelf))
            return made;
        AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(made));
        return null;
    }

    /// <summary>A collection of books for one shelf, or a few of them, in the books' folder.</summary>
    public static BookCollectionSO NewCollection()
    {
        var made = ScriptableObject.CreateInstance<BookCollectionSO>();
        if (BookCollectionSO.Default != null)
            EditorUtility.CopySerialized(BookCollectionSO.Default, made);
        made.hideFlags = HideFlags.None;
        AssetDatabase.CreateAsset(made, SMAssetsEditor.UniquePath(SMAssets.Items + "/Books", "Book Collection.asset"));
        return made;
    }

    // ------------------------------------------------------------------ its boards

    /// <summary>The model a shelf stands in: what is below it, or what it is a part of itself.</summary>
    public static Transform ModelOf(BookShelf shelf)
    {
        Transform t = shelf.transform;
        if (HasModel(t) || t.parent == null || !HasModel(t.parent))
            return t;
        return DungeonModelParts.TryMeasure(t.parent, null, out Bounds b) && Mathf.Max(b.size.x, b.size.z) < Largest ? t.parent : t;
    }

    private static bool HasModel(Transform t) => t.GetComponentsInChildren<Renderer>(true).Any(r => (r.gameObject.hideFlags & HideFlags.DontSave) == 0);

    /// <summary>The parts of its model that are books by their name and can be seen.</summary>
    public static List<Transform> LooseBooks(BookShelf shelf) =>
        ModelOf(shelf).GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && r.transform != shelf.transform && (r.gameObject.hideFlags & HideFlags.DontSave) == 0 &&
            ShelfBoards.IsBooks(r.name) && (!r.TryGetComponent(out MeshFilter f) || f.sharedMesh != null)).Select(r => r.transform).ToList();

    /// <summary>
    /// Looks for the boards in a shelf's model and writes them down (it can be undone). Returns what was found in a sentence;
    /// <paramref name="top"/> is the model's own top, if books could stand there too.
    /// </summary>
    public static string FindBoards(BookShelf shelf, out BookBoard top)
    {
        top = null;
        Transform model = ModelOf(shelf);
        List<Vector3> corners = ShelfBoards.Corners(shelf.transform, null, model);
        if (corners.Count == 0)
            return "There is no model to look at.";
        if (shelf.HoldsOne)
        {
            BookBoard b = ShelfBoards.ForOneOpen(corners);
            if (b == null)
                return "Found neither a slanted nor a level top where a book could lie.";
            Write(shelf, new[] { b });
            return b.tilt > 0f ? $"Found a top that leans by {b.tilt:0}°, {b.position.y:0.##} m high." : $"Found a level top, {b.position.y:0.##} m high.";
        }
        ShelfBoards.Found found = ShelfBoards.In(corners);
        // A slanted top with hardly a board below it is a lectern (unless somebody has set it up for rows of books).
        if (found.Boards.Count == 0 || found.Boards.Count < 3 && IsFresh(shelf))
        {
            BookBoard desk = ShelfBoards.ForOneOpen(corners);
            if (desk != null && desk.tilt > 8f)
            {
                Write(shelf, new[] { desk }, BookShelfShows.OneOpenBook);
                return "It is a lectern: one open book lies on it.";
            }
            if (found.Boards.Count == 0)
                return "Found no board with room for books (15 cm wide, 9 cm deep and 15 cm high at least).";
        }
        Write(shelf, found.Boards, found.HasBooks && shelf.Shows == BookShelfShows.Books ? BookShelfShows.NothingBooksAreInTheModel : (BookShelfShows?)null);
        top = found.Top;
        int sides = found.Boards.Select(b => b.yaw).Distinct().Count();
        return $"Found {found.Boards.Count} board{(found.Boards.Count == 1 ? "" : "s")}, {found.Boards.Sum(b => b.width):0.#} m of books{(sides > 1 ? ", on both sides" : "")}." +
               (found.HasBooks ? " Books stand there already: the model keeps its own, and each can be read. (One that is taken goes on being seen.)" : "");
    }

    /// <summary>Does it still have the one board a new shelf begins with?</summary>
    public static bool IsFresh(BookShelf shelf)
    {
        IReadOnlyList<BookBoard> b = shelf.Boards;
        var first = new BookBoard();
        return b.Count == 1 && b[0] != null && b[0].position == Vector3.zero && b[0].width == first.width && b[0].depth == first.depth && b[0].height == first.height;
    }

    private static void Write(BookShelf shelf, IReadOnlyList<BookBoard> boards, BookShelfShows? shows = null)
    {
        var so = new SerializedObject(shelf);
        SerializedProperty all = so.FindProperty("boards");
        all.arraySize = boards.Count;
        for (int i = 0; i < boards.Count; i++)
            Write(all.GetArrayElementAtIndex(i), boards[i]);
        if (shows.HasValue)
            so.FindProperty("shows").intValue = (int)shows.Value;
        if (quiet)
            so.ApplyModifiedPropertiesWithoutUndo();
        else
            so.ApplyModifiedProperties();
    }

    /// <summary>Writes a board into its place in the list.</summary>
    internal static void Write(SerializedProperty to, BookBoard b)
    {
        to.FindPropertyRelative("position").vector3Value = b.position;
        to.FindPropertyRelative("yaw").floatValue = Mathf.Repeat(b.yaw + 180f, 360f) - 180f;
        to.FindPropertyRelative("tilt").floatValue = b.tilt;
        to.FindPropertyRelative("width").floatValue = b.width;
        to.FindPropertyRelative("depth").floatValue = b.depth;
        to.FindPropertyRelative("height").floatValue = b.height;
    }

    // ------------------------------------------------------------------ putting right

    /// <summary>Is an object turned over, stretched or far from life size? What a shelf stands on must be upright and in metres.</summary>
    public static bool IsAskew(Transform t)
    {
        Vector3 s = t.lossyScale;
        s = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        float least = Mathf.Min(s.x, s.y, s.z), most = Mathf.Max(s.x, s.y, s.z);
        return least < 0.5f || most > 2f || most > least * 1.3f || Vector3.Angle(t.up, Vector3.up) > 5f;
    }

    /// <summary>
    /// Moves a shelf from a model that is turned over or scaled to an object of its own below it, which is upright and in metres,
    /// with a collider round the model, and finds its boards.
    /// </summary>
    public static BookShelf GiveItsOwnObject(BookShelf shelf)
    {
        if (EditorUtility.IsPersistent(shelf))
        {
            // (A prefab's parts can only be changed in a copy of its contents.)
            GameObject saved = Change(AssetDatabase.GetAssetPath(shelf), contents =>
            {
                foreach (BookShelf s in contents.GetComponentsInChildren<BookShelf>(true))
                    if (IsAskew(s.transform))
                        GiveItsOwnObject(s);
            });
            Selection.activeObject = saved;
            return saved.GetComponentInChildren<BookShelf>(true);
        }
        Transform model = shelf.transform;
        var go = new GameObject("Shelf") { layer = model.gameObject.layer };
        if (!quiet)
            Undo.RegisterCreatedObjectUndo(go, "Shelf of its own");
        go.transform.SetParent(model, false);
        go.transform.rotation = PosedView.Heading(model);
        Quaternion turn = go.transform.localRotation;
        go.transform.localScale = new Vector3(Shrink(Vector3.right), Shrink(Vector3.up), Shrink(Vector3.forward));
        var fresh = Add<BookShelf>(go);
        EditorUtility.CopySerialized(shelf, fresh);
        if (quiet)
            Object.DestroyImmediate(shelf, true);
        else
            Undo.DestroyObjectImmediate(shelf);
        AddBox(fresh);
        FindBoards(fresh, out _);
        if (!quiet)
            Selection.activeGameObject = go;
        return fresh;

        float Shrink(Vector3 axis) => 1f / Mathf.Max(0.0001f, model.TransformVector(turn * axis).magnitude);
    }

    /// <summary>A collider round the model of a shelf, on the shelf's own object.</summary>
    private static void AddBox(BookShelf shelf)
    {
        List<Vector3> corners = ShelfBoards.Corners(shelf.transform, null, ModelOf(shelf));
        var box = Add<BoxCollider>(shelf.gameObject);
        if (corners.Count == 0)
            return;
        var b = new Bounds(corners[0], Vector3.zero);
        foreach (Vector3 c in corners)
            b.Encapsulate(c);
        box.center = b.center;
        box.size = b.size;
    }

    /// <summary>Switches parts of a model off (it can be undone).</summary>
    public static void HideParts(IEnumerable<Transform> parts)
    {
        foreach (Transform t in parts)
        {
            GameObject go = t.gameObject;
            if (!quiet)
                Undo.RecordObject(go, "Hide the model's books");
            go.SetActive(false);
            EditorUtility.SetDirty(go);
            if (PrefabUtility.IsPartOfPrefabInstance(go))
                PrefabUtility.RecordPrefabInstancePropertyModifications(go);
        }
    }

    // ------------------------------------------------------------------ in a scene, or in the contents of a prefab

    /// <summary>The contents of a prefab are being changed: they are thrown away when they are saved, so there is nothing to undo.</summary>
    private static bool quiet;

    private static T Add<T>(GameObject to) where T : Component => quiet ? to.AddComponent<T>() : Undo.AddComponent<T>(to);

    /// <summary>Changes what is in a prefab and saves it.</summary>
    internal static GameObject Change(string path, Action<GameObject> how)
    {
        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        bool was = quiet;
        quiet = true;
        try
        {
            how(contents);
            return PrefabUtility.SaveAsPrefabAsset(contents, path);
        }
        finally
        {
            quiet = was;
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }
}
#endif
