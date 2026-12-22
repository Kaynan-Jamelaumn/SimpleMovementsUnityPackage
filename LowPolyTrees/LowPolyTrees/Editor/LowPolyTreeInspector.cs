#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The Low Poly Tree inspector, and the tree's colliders drawn in the Scene view. Unity draws a MeshCollider's lines
/// only when it is convex, and ticking Convex to see one changes it: the collider becomes a hull round the whole tree,
/// leaves and all, that keeps characters from the trunk. So while a tree is selected its exact colliders are drawn here
/// instead - green the wood (trunk, branches, roots; a mushroom's stem), blue the leaves where they collide (mushroom
/// caps, crystals) - bright where they can be seen and faint through the leaves. The inspector turns the drawing on and
/// off (Show Colliders, for every tree), warns of a convex collider and unticks it, and tells of a tree made by an older
/// version, whose one collider is the whole tree, leaves included (generating the trees again gives it the exact ones).
/// A small plant (herb, flower, herb-sized mushroom, vegetable) has a trigger box instead, which Unity draws itself.
/// </summary>
[CustomEditor(typeof(LowPolyTree))]
[CanEditMultipleObjects]
public sealed class LowPolyTreeInspector : Editor
{
    private const string ShowCollidersKey = "LowPolyTrees.ShowColliders";
    /// <summary>The lines of the wood's collider (the green of Unity's colliders) and of the leaves' (blue).</summary>
    public static readonly Color WoodColour = new Color(0.57f, 0.96f, 0.54f, 1f), LeavesColour = new Color(0.45f, 0.75f, 1f, 1f);
    /// <summary>How strong the lines are where something is in front of them (the wood inside the leaves).</summary>
    private const float BehindAlpha = 0.3f;

    /// <summary>Draw the colliders of the selected trees in the Scene view (on unless turned off; kept per user).</summary>
    public static bool ShowColliders
    {
        get => EditorPrefs.GetBool(ShowCollidersKey, true);
        set
        {
            EditorPrefs.SetBool(ShowCollidersKey, value);
            SceneView.RepaintAll();
        }
    }

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUILayout.Space();

        bool show = ShowColliders;
        bool wanted = EditorGUILayout.Toggle(new GUIContent("Show Colliders",
            "Draw the selected trees' colliders in the Scene view: green the wood, blue the leaves where they collide " +
            "(mushroom caps, crystals). For every tree; Unity draws a mesh collider only when it is convex."), show);
        if (wanted != show)
            ShowColliders = wanted;
        if (wanted)
            EditorGUILayout.HelpBox("Scene view: green is the wood's collider, blue the leaves' (where they collide). Bright where you " +
                                    "can see it, faint inside the leaves. Leaves without a collider let characters through to the trunk.", MessageType.None);

        var convex = new List<MeshCollider>();
        bool older = false, plant = false;
        foreach (Object each in targets)
        {
            var tree = each as LowPolyTree;
            if (tree == null)
                continue;
            foreach (MeshCollider collider in CollidersOf(tree))
                if (collider.convex)
                    convex.Add(collider);
            older |= MadeBeforeWoodColliders(tree);
            plant |= tree.PlantCollider != null;
        }

        if (plant)
            EditorGUILayout.HelpBox("A small plant: its collider is a trigger box round it (Unity draws its lines, green, while it is " +
                                    "selected). Characters walk through it; the player's aim still finds it, to pick it.", MessageType.None);

        if (convex.Count > 0)
        {
            EditorGUILayout.HelpBox("Convex is ticked on this tree's Mesh Collider. Unity then swaps the exact shape for one hull round " +
                                    "the whole tree, leaves and all, which keeps characters away from the trunk. Untick it: Show " +
                                    "Colliders draws the exact collider instead.", MessageType.Warning);
            if (GUILayout.Button("Untick Convex"))
                foreach (MeshCollider collider in convex)
                {
                    Undo.RecordObject(collider, "Untick Convex");
                    collider.convex = false;
                }
        }

        if (older)
            EditorGUILayout.HelpBox("Made by an older version: its one collider is the whole tree, leaves included. Run " +
                                    LowPolyTreeEditorSetup.Menu.TrimEnd('/').Replace("/", " > ") + " > Generate Default Trees " +
                                    "(or the generator window) again: the prefabs are updated in place, with a collider on the " +
                                    "wood alone.", MessageType.Info);
    }

    /// <summary>
    /// True for a tree generated before the wood had a collider of its own: its one collider is on its drawn mesh. Such a
    /// tree's Low Poly Tree has no wood collider recorded.
    /// </summary>
    public static bool MadeBeforeWoodColliders(LowPolyTree tree)
    {
        if (tree.WoodCollider != null)
            return false;
        var collider = tree.GetComponent<MeshCollider>();
        var filter = tree.GetComponent<MeshFilter>();
        return collider != null && filter != null && collider.sharedMesh != null && collider.sharedMesh == filter.sharedMesh;
    }

    /// <summary>The tree's colliders: the one on the tree (the wood), then its leaves' (on the child "Leaves Collider").</summary>
    private static IEnumerable<MeshCollider> CollidersOf(LowPolyTree tree)
    {
        var wood = tree.GetComponent<MeshCollider>();
        if (wood != null)
            yield return wood;
        MeshCollider leaves = tree.LeavesCollider;
        if (leaves == null)
        {
            Transform child = tree.transform.Find(LowPolyTreeFactory.LeavesColliderName);
            if (child != null)
                leaves = child.GetComponent<MeshCollider>();
        }
        if (leaves != null && leaves != wood)
            yield return leaves;
    }

    [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
    private static void DrawColliders(LowPolyTree tree, GizmoType type)
    {
        if (!ShowColliders)
            return;
        Camera camera = Camera.current;
        Matrix4x4 matrix = Handles.matrix;
        Color colour = Handles.color;
        CompareFunction zTest = Handles.zTest;
        try
        {
            foreach (MeshCollider collider in CollidersOf(tree))
            {
                // A convex collider Unity draws itself (as the hull it is).
                if (!collider.enabled || collider.convex || collider.sharedMesh == null)
                    continue;
                Vector3[] lines = LinesOf(collider.sharedMesh);
                if (lines == null || lines.Length == 0)
                    continue;

                // Lifted a hair towards the camera, so lines lying on the drawn surface are not lost in it.
                Matrix4x4 local = collider.transform.localToWorldMatrix;
                if (camera != null)
                {
                    Vector3 centre = collider.bounds.center;
                    float lift = 0.002f * Vector3.Distance(camera.transform.position, centre);
                    local = Matrix4x4.Translate((camera.transform.position - centre).normalized * lift) * local;
                }
                Handles.matrix = local;
                Color line = collider.gameObject == tree.gameObject ? WoodColour : LeavesColour;

                Handles.zTest = CompareFunction.Greater;
                Handles.color = new Color(line.r, line.g, line.b, BehindAlpha);
                Handles.DrawLines(lines);
                Handles.zTest = CompareFunction.LessEqual;
                Handles.color = line;
                Handles.DrawLines(lines);
            }
        }
        finally
        {
            Handles.matrix = matrix;
            Handles.color = colour;
            Handles.zTest = zTest;
        }
    }

    private struct Lines
    {
        public int Vertices, Indices;
        public Bounds Bounds;
        public Vector3[] Segments;
    }

    private static readonly Dictionary<Mesh, Lines> Cache = new Dictionary<Mesh, Lines>();

    /// <summary>
    /// Every edge of <paramref name="mesh"/>'s triangles once, as pairs of points (for Handles.DrawLines); null when the
    /// mesh cannot be read. Kept until the mesh changes.
    /// </summary>
    public static Vector3[] LinesOf(Mesh mesh)
    {
        if (!mesh.isReadable)
            return null;
        int indices = 0;
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
            indices += (int)mesh.GetIndexCount(sub);
        if (Cache.TryGetValue(mesh, out Lines cached) && cached.Vertices == mesh.vertexCount && cached.Indices == indices &&
            cached.Bounds == mesh.bounds)
            return cached.Segments;

        Vector3[] vertices = mesh.vertices;
        int[] triangles = mesh.triangles;
        var seen = new HashSet<(Vector3, Vector3)>();
        var segments = new List<Vector3>(triangles.Length * 2);
        for (int t = 0; t + 2 < triangles.Length; t += 3)
            for (int side = 0; side < 3; side++)
            {
                Vector3 a = vertices[triangles[t + side]], b = vertices[triangles[t + (side + 1) % 3]];
                // The same edge from either triangle, by position: drawn meshes repeat corners for each triangle.
                if (Before(b, a))
                    (a, b) = (b, a);
                if (seen.Add((a, b)))
                {
                    segments.Add(a);
                    segments.Add(b);
                }
            }

        if (Cache.Count > 256)
            Cache.Clear();
        Vector3[] result = segments.ToArray();
        Cache[mesh] = new Lines { Vertices = mesh.vertexCount, Indices = indices, Bounds = mesh.bounds, Segments = result };
        return result;
    }

    private static bool Before(Vector3 a, Vector3 b) =>
        a.x < b.x || (a.x == b.x && (a.y < b.y || (a.y == b.y && a.z < b.z)));
}
#endif
