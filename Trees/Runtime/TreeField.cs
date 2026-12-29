using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>When the trees of a field have colliders.</summary>
public enum TreeColliderTime
{
    [InspectorName("While Playing (made on load)")] WhilePlaying,
    [InspectorName("In The Scene (saved, for baking a NavMesh)")] InScene,
    None
}

/// <summary>
/// A painted wood. It draws itself: every camera leaves out the trees it cannot see (outside the picture, behind a house or
/// a hill) and draws the rest as simply as their size on the screen allows (see <see cref="TreeRenderer"/>). The trees have
/// the colliders of their prefabs, sway in the wind and lose leaves. Paint it with the Tree Painter window (Tools ▸
/// SimpleMovements ▸ Scene).
/// <para>Trees are numbered as in <see cref="TreeFieldData.Trees"/>. Scripts can find the tree a collider belongs to
/// (<see cref="TryFind"/>), shake one (<see cref="Shake"/>) and take one away (<see cref="SetStanding"/>).</para>
/// <para>The painted trees of a generated world are in a field like this, too (see GeneratedTrees): the same calls work with
/// them. A tree there keeps its number as long as its chunk is shown.</para>
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Tree Field")]
public sealed class TreeField : MonoBehaviour
{
    [Tooltip("What is painted: an asset the Tree Painter window makes.")]
    [SerializeField] private TreeFieldData data;

    [Header("Drawing")]
    [Tooltip("Factor on the Max Distance of every kind of tree in this field.")]
    [Range(0.1f, 3f)] [SerializeField] private float distance = 1f;
    [Tooltip("How far away detail is kept: 1 = simpler shapes take over where nobody can tell. Lower saves work on weak graphics cards.")]
    [Range(0.25f, 3f)] [SerializeField] private float detail = 1f;
    [SerializeField] private bool shadows = true;
    [Tooltip("Leave out trees hidden behind houses, hills and other trees. Needs nothing baked. Works in Play Mode and in builds.")]
    [SerializeField] private bool occlusion = true;

    [Header("Wind (of the first Tree Field in the scene)")]
    [Tooltip("Which way it blows (x, z).")]
    [SerializeField] private Vector2 windDirection = new Vector2(0.77f, 0.64f);
    [Tooltip("0 = still air, 1 = a breeze, 3 = a storm.")]
    [Range(0f, 3f)] [SerializeField] private float windStrength = 1f;
    [Tooltip("0 = as strong everywhere, 1 = nothing between the gusts.")]
    [Range(0f, 1f)] [SerializeField] private float gustiness = 0.5f;
    [Tooltip("Metres from one gust to the next.")]
    [Range(5f, 200f)] [SerializeField] private float gustSize = 45f;
    [Tooltip("Metres per second the gusts travel.")]
    [Range(0f, 30f)] [SerializeField] private float gustSpeed = 6f;
    [Tooltip("The Weather System's wind blows: its direction, and stronger or weaker than set here.")]
    [SerializeField] private bool followWeather;

    [Header("Life")]
    [Tooltip("Trees near the camera lose leaves: they fall, drift with the wind, lie on the ground for a while and fly up when somebody runs through them. How many: in each kind of tree.")]
    [SerializeField] private bool fallingLeaves = true;
    [Tooltip("While Playing: every tree gets its colliders when the game starts, nothing is saved in the scene. In The Scene: they are saved as ordinary objects, so that a NavMesh can be baked around them.")]
    [SerializeField] private TreeColliderTime colliders = TreeColliderTime.WhilePlaying;
    [SerializeField, HideInInspector] private Transform savedColliders;

    /// <summary>What is painted. Set while the game runs, the trees get their colliders at once.</summary>
    public TreeFieldData Data
    {
        get => data;
        set
        {
            if (ReferenceEquals(data, value)) return;
            data = value;
            foreach (TreeBatch group in Groups) AddKinds(group);
            if (Stand != null) MakeColliders();
        }
    }

    public float Distance { get => distance; set => distance = Mathf.Clamp(value, 0.1f, 3f); }
    public float Detail { get => detail; set => detail = Mathf.Clamp(value, 0.25f, 3f); }
    public bool Shadows { get => shadows; set => shadows = value; }
    public bool Occlusion { get => occlusion; set => occlusion = value; }
    public Vector2 WindDirection { get => windDirection; set => windDirection = value; }
    public float WindStrength { get => windStrength; set => windStrength = Mathf.Clamp(value, 0f, 3f); }
    public float Gustiness { get => gustiness; set => gustiness = Mathf.Clamp01(value); }
    public float GustSize { get => gustSize; set => gustSize = Mathf.Clamp(value, 5f, 200f); }
    public float GustSpeed { get => gustSpeed; set => gustSpeed = Mathf.Clamp(value, 0f, 30f); }
    public bool FollowWeather { get => followWeather; set => followWeather = value; }
    public bool FallingLeaves { get => fallingLeaves; set => fallingLeaves = value; }
    /// <summary>Set before the field is enabled.</summary>
    public TreeColliderTime Colliders { get => colliders; internal set => colliders = value; }

    /// <summary>The trees as they are drawn.</summary>
    [NonSerialized] internal TreeStand Stand;
    [NonSerialized] private Transform madeColliders;
    [NonSerialized] private List<TreeBatch> groups;

    /// <summary>Trees that joined the painted ones while the game runs.</summary>
    internal IReadOnlyList<TreeBatch> Groups => groups ?? (IReadOnlyList<TreeBatch>)Array.Empty<TreeBatch>();

    /// <summary>What holds the trees' colliders (one child per tree), or null.</summary>
    public Transform ColliderRoot => madeColliders != null ? madeColliders : savedColliders;

    /// <summary>
    /// Draws a group of trees with the painted ones until it is taken away again. They have no colliders. The field's
    /// <see cref="Data"/> gets to know their kinds: it has to be one that was made while the game runs, not an asset.
    /// </summary>
    internal void Add(TreeBatch group)
    {
        if (group.Count == 0 || group.Field != null) return;
        group.Field = this;
        AddKinds(group);
        (groups ??= new List<TreeBatch>()).Add(group);
        Stand?.Add(group);
    }

    internal void Remove(TreeBatch group)
    {
        if (groups == null || !groups.Remove(group)) return;
        Stand?.Remove(group);
        group.Field = null;
    }

    private void AddKinds(TreeBatch group)
    {
        if (data == null) return;
        foreach (TreeKind kind in group.Kinds) data.Add(kind);
    }

    private void OnEnable()
    {
        Stand = new TreeStand(this);
        TreeRenderer.Add(this);
        MakeColliders();
    }

    private void MakeColliders()
    {
        if (madeColliders != null) GrassType.Discard(madeColliders.gameObject);
        madeColliders = Application.isPlaying && colliders == TreeColliderTime.WhilePlaying && data != null ? TreeColliders.Make(this, false) : null;
    }

    private void OnDisable()
    {
        TreeRenderer.Remove(this);
        Stand?.Dispose();
        Stand = null;
        if (madeColliders != null) GrassType.Discard(madeColliders.gameObject);
        madeColliders = null;
    }

    // ================================================================== for scripts

    /// <summary>The tree a collider belongs to (what a raycast hit, what something ran into).</summary>
    public static bool TryFind(Component collider, out TreeField field, out int tree)
    {
        field = null;
        tree = -1;
        if (collider == null) return false;
        for (Transform at = collider.transform; at != null; at = at.parent)
        {
            if (at.TryGetComponent(out TreeStandIn standIn)) return standIn.TryFind(out field, out tree);
            if (at.parent == null) return false;
            field = TreeRenderer.OwnerOf(at.parent);
            if (field == null) continue;
            tree = at.GetSiblingIndex();
            return field.data != null && tree < field.data.Trees.Count;
        }
        return false;
    }

    /// <summary>Where a tree stands in the world.</summary>
    public Matrix4x4 PlaceOf(int tree) =>
        transform.localToWorldMatrix * TreeStand.Place(Stand != null && Stand.TryGet(tree, out PlacedTree found) ? found : data.Trees[tree]);

    /// <summary>Makes a tree shake for a moment and lose some leaves: somebody hit it. <paramref name="strength"/>: 0..1.</summary>
    public void Shake(int tree, float strength = 1f)
    {
        if (Stand == null || !Stand.TryGet(tree, out _)) return;
        Stand.Shake(tree, Mathf.Clamp01(strength));
        if (fallingLeaves) TreeLeaves.Burst(this, tree, strength);
    }

    /// <summary>
    /// Takes a tree away, with its colliders, or puts it back: for trees that are felled. Lasts until the field is loaded
    /// again; whoever saves games keeps the numbers of the trees that are gone.
    /// <para>A tree of a generated world is removed for good (<see cref="EndlessTerrain.RemovePlacedObjectById"/>): it stays away
    /// when its chunk comes back, and goes on every machine of a network game when the server fells it.</para>
    /// </summary>
    public void SetStanding(int tree, bool standing)
    {
        if (Stand == null || !Stand.TryGet(tree, out _)) return;
        TreeBatch group = Stand.GroupOf(tree, out int number);
        if (group != null && group.Felled != null)
        {
            if (!standing) group.Felled(number);
            return;
        }
        Stand.SetStanding(tree, standing);
        Transform root = ColliderRoot;
        if (root != null && tree < root.childCount) root.GetChild(tree).gameObject.SetActive(standing);
    }

    public bool IsStanding(int tree) => Stand == null || Stand.IsStanding(tree);

    // ================================================================== editing

#if UNITY_EDITOR
    /// <summary>Puts the colliders into the scene, or takes them out, as the setting says. For the editor tools.</summary>
    public void SaveColliders()
    {
        if (Application.isPlaying || PrefabUtility.IsPartOfPrefabInstance(this)) return;
        if (savedColliders != null) Undo.DestroyObjectImmediate(savedColliders.gameObject);
        Transform made = colliders == TreeColliderTime.InScene && data != null ? TreeColliders.Make(this, true) : null;
        if (made != null) Undo.RegisterCreatedObjectUndo(made.gameObject, "Tree Colliders");
        if (made == savedColliders) return;
        Undo.RecordObject(this, "Tree Colliders");
        savedColliders = made;
    }

    private void OnDrawGizmosSelected()
    {
        if (Stand == null || data == null) return;
        Camera cam = Camera.current;
        Vector3 eye = cam != null ? cam.transform.position : transform.position;
        Gizmos.color = new Color(0.55f, 1f, 0.55f, 0.8f);
        Matrix4x4 field = transform.localToWorldMatrix;
        int left = 300;
        // The colliders the trees will have, near the view.
        foreach (PlacedTree tree in data.Trees)
        {
            TreeKind kind = tree.kind < data.Kinds.Count ? data.Kinds[tree.kind] : null;
            Matrix4x4 place = field * TreeStand.Place(tree);
            if (kind == null || (place.MultiplyPoint3x4(Vector3.zero) - eye).sqrMagnitude > 60f * 60f || left-- <= 0) continue;
            foreach (TreeShape shape in kind.UsedShapes()) TreeColliders.Draw(shape, place);
        }
        Gizmos.matrix = Matrix4x4.identity;
    }
#endif
}
