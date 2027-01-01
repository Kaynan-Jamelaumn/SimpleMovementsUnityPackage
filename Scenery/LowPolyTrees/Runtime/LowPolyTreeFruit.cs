using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The fruit of a low poly fruit tree or berry bush, and its seasons. The generator puts it on every fruit tree's prefab
/// with the spots its fruit hang from (<see cref="TreeFruitPoint"/>) and the tree's mesh in each foliage it has (blossom,
/// green, autumn, bare, winter). It draws what it is told and keeps no rules of its own: a fruit tree's growth rules
/// (the game's <c>FruitTree</c> next to it, or your own) say what each spot shows and which foliage the tree wears.
/// <code>
/// fruit.ShowFoliage(TreeFoliage.Blossom);
/// looks[i] = new FruitLook(FruitShow.Fruit, growth: 0.6f, ripeness: 0.3f);   // a green, half-grown fruit
/// fruit.Show(looks);
/// fruit.Fall(i, new FruitLook(FruitShow.Fallen, 1f, 0.85f, fruit.GroundUnder(i)));   // it drops and lies there
/// </code>
/// The fruit are one mesh on the child "Fruit" (one draw for every fruit of the tree), built again only when what it
/// shows changes - while the game runs a few fruit a frame, so it shows a few frames later. A fruit that falls drops on its
/// own for a moment, then lies in the mesh with the rest. A tree on its own shows the ripe fruit saved with its prefab, a mesh
/// all copies of it share; it gets one of its own when it is told what to show, simpler from afar
/// (<see cref="DrawnDetail"/>), none at all where nobody sees it (<see cref="Rest"/>).
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("Low Poly Trees/Low Poly Tree Fruit")]
public class LowPolyTreeFruit : MonoBehaviour
{
    /// <summary>The name of the child that draws the fruit.</summary>
    public const string FruitChildName = "Fruit";

    /// <summary>The tree's mesh in one foliage.</summary>
    [Serializable]
    public struct FoliageMesh
    {
        public TreeFoliage Foliage;
        public Mesh Mesh;

        public FoliageMesh(TreeFoliage foliage, Mesh mesh)
        {
            Foliage = foliage;
            Mesh = mesh;
        }
    }

    [Tooltip("The fruit the tree bears (set by the generator).")]
    [SerializeField] private TreeFruit kind;
    [Tooltip("Which look of the fruit (apples: 0 red, 1 green, 2 golden; set by the generator from the tree's seed).")]
    [SerializeField] private int variety;
    [Tooltip("The tree's seed: it turns each fruit a little and decides which hang with a leaf.")]
    [SerializeField] private int seed;
    [Tooltip("How finely the fruit are made (the tree's detail).")]
    [SerializeField] private TreeDetail detail = TreeDetail.High;
    [Tooltip("Where the fruit hang (set by the generator: the same spots in every foliage and at every detail).")]
    [SerializeField] private TreeFruitPoint[] points = new TreeFruitPoint[0];
    [Tooltip("The material of the fruit (one that reads the fruit palette).")]
    [SerializeField] private Material fruitMaterial;
    [Tooltip("The lines round comic fruit: a second material on the same mesh. Empty: none.")]
    [SerializeField] private Material fruitInk;
    [Tooltip("The tree's mesh in each foliage it has: the seasons it can wear.")]
    [SerializeField] private FoliageMesh[] foliages = new FoliageMesh[0];
    [Tooltip("Show every spot's fruit ripe when the game starts, until something says what to show (a tree on its own, without growth rules).")]
    [SerializeField] private bool showRipeAtStart = true;
    [Tooltip("The leaves' exact collider is switched off while the tree is bare (no leaves) and on again when they grow back.")]
    [SerializeField] private bool leavesColliderFollowsFoliage = true;

    private MeshFilter fruitFilter;
    private MeshRenderer fruitRenderer;
    private Mesh runtimeMesh;
    private readonly LowPolyFruitMesh building = new LowPolyFruitMesh();
    // What it was told to show; what its mesh shows (null: none was built yet), and how finely.
    private FruitLook[] wanted = new FruitLook[0];
    private FruitLook[] shown;
    private TreeDetail shownDetail;
    private bool told, resting;
    private TreeDetail? drawn;
    private readonly List<Falling> falling = new List<Falling>();
    private readonly Stack<GameObject> fallPool = new Stack<GameObject>();

    // (A class: its stage changes when a new mesh is there.)
    private sealed class Falling
    {
        public int Index;
        public GameObject Body;
        public Vector3 From, To;
        public Quaternion Spin;
        public float Started, Duration;
        /// <summary>The tree's mesh does not show it any more: it drops.</summary>
        public bool Off;
        /// <summary>It lies where it fell, until the mesh shows it there.</summary>
        public bool Down;
    }

    /// <summary>Called when a fruit that was falling lands (the tree, the spot).</summary>
    public event Action<LowPolyTreeFruit, int> Landed;

    /// <summary>
    /// Whether a fruit may come to rest on a collider (null: on any that stands still). The game says no to its characters: a
    /// fruit shaken from a tree does not stay in the air where somebody's head was.
    /// </summary>
    public static Func<Collider, bool> MayLieOn;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => MayLieOn = null;

    public TreeFruit Kind => kind;
    public int Variety => variety;
    public int Seed => seed;
    public TreeDetail Detail => detail;
    /// <summary>How finely the fruit are drawn now: the tree's own detail, or a simpler one from afar.</summary>
    public TreeDetail DrawnDetail
    {
        get => drawn ?? detail;
        set
        {
            if (value > detail)
                value = detail;
            if (value == DrawnDetail)
                return;
            drawn = value;
            if (told && !resting && !IsUpToDate)
                Rebuild(value == detail);
        }
    }
    /// <summary>Is nothing drawn, and nothing kept to draw (see <see cref="Rest"/>)?</summary>
    public bool Resting => resting;
    /// <summary>The spots the fruit hang from, in the tree's space.</summary>
    public IReadOnlyList<TreeFruitPoint> Points => points;
    public int Count => points != null ? points.Length : 0;
    public Material FruitMaterial => fruitMaterial;
    /// <summary>The material of the lines round comic fruit (null: they have none).</summary>
    public Material FruitInk => fruitInk;
    /// <summary>The foliages the tree can wear.</summary>
    public IReadOnlyList<FoliageMesh> Foliages => foliages;
    /// <summary>What each spot shows now (what it was last told).</summary>
    public IReadOnlyList<FruitLook> Looks => wanted;
    /// <summary>The foliage the tree wears now (its LowPolyTree's).</summary>
    public TreeFoliage Foliage => TryGetComponent(out LowPolyTree tree) ? tree.Foliage : TreeFoliage.Green;

    /// <summary>Sets the tree's fruit up (the generator, or code growing a tree at runtime).</summary>
    public void Configure(TreeFruit fruit, int fruitVariety, int treeSeed, TreeDetail treeDetail, TreeFruitPoint[] spots, Material material, FoliageMesh[] meshes)
    {
        kind = fruit;
        variety = fruitVariety;
        seed = treeSeed;
        detail = treeDetail;
        points = spots ?? new TreeFruitPoint[0];
        fruitMaterial = material;
        foliages = meshes ?? new FoliageMesh[0];
        wanted = new FruitLook[points.Length];
        shown = null;
    }

    /// <summary>
    /// Draws the fruit with these materials: <paramref name="ink"/> are the lines round comic fruit (null: none), see
    /// <see cref="LowPolyTreeLooks"/>.
    /// </summary>
    public void SetMaterials(Material material, Material ink)
    {
        fruitMaterial = material;
        fruitInk = ink;
        Transform child = transform.Find(FruitChildName);
        if (child != null && child.TryGetComponent(out MeshRenderer renderer))
            renderer.sharedMaterials = Materials();
    }

    private Material[] Materials() => fruitInk != null ? new[] { fruitMaterial, fruitInk } : new[] { fruitMaterial };

    private void Start()
    {
        // (The ripe fruit saved with the prefab does as well, and every copy of the tree shares it.)
        if (!told && showRipeAtStart && Application.isPlaying && !HasSavedFruit())
            ShowRipe();
    }

    private bool HasSavedFruit()
    {
        Transform child = transform.Find(FruitChildName);
        return child != null && child.TryGetComponent(out MeshFilter filter) && filter.sharedMesh != null && filter.sharedMesh.vertexCount > 0;
    }

    private void OnDestroy()
    {
        LowPolyFruitWorkshop.Forget(this);
        if (runtimeMesh != null)
            Destroy(runtimeMesh);
        foreach (Falling f in falling)
            Discard(f.Body);
        falling.Clear();
        while (fallPool.Count > 0)
            Discard(fallPool.Pop());
    }

    private static void Discard(GameObject body)
    {
        if (body == null)
            return;
        Destroy(body.GetComponent<MeshFilter>().sharedMesh);
        Destroy(body);
    }

    /// <summary>
    /// Draws no fruit and keeps no mesh, until it is told what to show again: a tree too far away for anybody to see them.
    /// </summary>
    public void Rest()
    {
        if (resting)
            return;
        resting = true;
        told = true;
        LowPolyFruitWorkshop.Forget(this);
        for (int i = falling.Count - 1; i >= 0; i--)
            Release(falling[i].Body);
        falling.Clear();
        while (fallPool.Count > 0)
            Discard(fallPool.Pop());
        EnsureRenderer();
        if (fruitRenderer != null)
            fruitRenderer.enabled = false;
        if (runtimeMesh != null)
        {
            if (fruitFilter != null && fruitFilter.sharedMesh == runtimeMesh)
                fruitFilter.sharedMesh = null;
            Destroy(runtimeMesh);
            runtimeMesh = null;
        }
        shown = null;
    }

    // ------------------------------------------------------------------ what it shows

    /// <summary>
    /// Shows each spot as <paramref name="looks"/> says (by index; spots past its end show nothing). The mesh is built
    /// again only if something visible changed: sizes and ripeness are compared at the steps the mesh can show.
    /// </summary>
    public void Show(IReadOnlyList<FruitLook> looks)
    {
        told = true;
        resting = false;
        int count = Count;
        if (wanted.Length != count)
            wanted = new FruitLook[count];
        for (int i = 0; i < count; i++)
        {
            FruitLook look = looks != null && i < looks.Count ? looks[i] : FruitLook.Nothing;
            look.Growth = Mathf.Round(Mathf.Clamp01(look.Growth) * 40f) / 40f;
            look.Ripeness = LowPolyFruitPalette.Column(look.Ripeness) / (float)(LowPolyFruitPalette.Columns - 1);
            if (look.Show != FruitShow.Fallen)
                look.Ground = Vector3.zero;
            wanted[i] = look;
        }
        // The first time it is told, it builds its own mesh, even of nothing (the prefab's saved mesh, every fruit ripe, goes).
        if (!IsUpToDate)
            Rebuild(DrawnDetail == detail);
    }

    /// <summary>Shows every spot's fruit ripe (a tree on its own, a showcase).</summary>
    public void ShowRipe()
    {
        var looks = new FruitLook[Count];
        for (int i = 0; i < looks.Length; i++)
            looks[i] = new FruitLook(FruitShow.Fruit, 1f, 0.78f + 0.08f * ((TreeRandom.Hash(seed, i, 77) & 0xFF) / 255f));
        Show(looks);
    }

    /// <summary>Shows no fruit at all.</summary>
    public void ShowNone() => Show(null);

    /// <summary>
    /// Makes the tree wear <paramref name="foliage"/> (its mesh in that foliage), if it has it; false when it does not. A
    /// bare tree's leaves collider is switched off (see Leaves Collider Follows Foliage).
    /// </summary>
    public bool ShowFoliage(TreeFoliage foliage)
    {
        Mesh mesh = MeshOf(foliage);
        if (mesh == null)
            return false;
        if (TryGetComponent(out MeshFilter filter) && filter.sharedMesh != mesh)
            filter.sharedMesh = mesh;
        if (TryGetComponent(out LowPolyTree tree))
        {
            if (leavesColliderFollowsFoliage && tree.LeavesCollider != null)
                tree.LeavesCollider.enabled = LowPolyTreeCatalog.HasLeaves(foliage);
            if (tree.Foliage != foliage)
                tree.Set(tree.Species, foliage, tree.Seed, tree.Detail, tree.WoodTriangles, (int)(mesh.GetIndexCount(0) / 3), tree.WoodCollider, tree.LeavesCollider,
                    tree.PlantCollider);
        }
        // The lines round a comic tree's leaves come and go with them.
        if (TryGetComponent(out LowPolyTreeInk ink))
            ink.ShowLeaves(LowPolyTreeCatalog.HasLeaves(foliage));
        return true;
    }

    /// <summary>The tree's mesh in <paramref name="foliage"/> (null when it does not come in it).</summary>
    public Mesh MeshOf(TreeFoliage foliage)
    {
        if (foliages != null)
            foreach (FoliageMesh f in foliages)
                if (f.Foliage == foliage && f.Mesh != null)
                    return f.Mesh;
        return null;
    }

    /// <summary>Does the tree have a mesh for <paramref name="foliage"/>?</summary>
    public bool HasFoliage(TreeFoliage foliage) => MeshOf(foliage) != null;

    // ------------------------------------------------------------------ where things are

    /// <summary>A spot in the world (where its fruit's stalk meets the twig).</summary>
    public Vector3 WorldPoint(int index) => transform.TransformPoint(points[index].Position);

    /// <summary>Where the middle of spot <paramref name="index"/>'s fruit is in the world, at <paramref name="growth"/>.</summary>
    public Vector3 WorldFruitCentre(int index, float growth = 1f) => transform.TransformPoint(LowPolyFruitBuilder.FruitCentre(kind, points[index], growth));

    /// <summary>Where a fallen fruit of spot <paramref name="index"/> lies, in the world.</summary>
    public Vector3 WorldGround(int index) => transform.TransformPoint(index < wanted.Length && wanted[index].Show == FruitShow.Fallen ? wanted[index].Ground : GroundUnder(index));

    /// <summary>
    /// Where a fruit from spot <paramref name="index"/> comes to rest on the ground (in the tree's space): under the spot,
    /// rolled a little way off (round fruit roll further than berries; the same way every time for a spot), on whatever
    /// collider is below - the terrain, a rock - and never on the tree itself, or on anybody who stands under it. With nothing
    /// below, at the tree's foot.
    /// </summary>
    public Vector3 GroundUnder(int index)
    {
        Vector3 local = points[index].Position;
        float angle = (TreeRandom.Hash(seed, index, 4441) & 0xFFFF) / 65535f * Mathf.PI * 2f;
        float roll = Mathf.Lerp(0.05f, RollDistance(kind), (TreeRandom.Hash(seed, index, 4442) & 0xFFFF) / 65535f);
        local += new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * roll;
        Vector3 world = transform.TransformPoint(new Vector3(local.x, local.y + 0.5f, local.z));
        float best = float.PositiveInfinity;
        Vector3 hitPoint = Vector3.zero;
        // (Its own scene's physics: a scene may have some of its own.)
        int hits = gameObject.scene.GetPhysicsScene().Raycast(world, Vector3.down, RayHits, 200f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits; i++)
        {
            RaycastHit hit = RayHits[i];
            if (hit.collider == null || hit.collider.transform.IsChildOf(transform) || hit.distance >= best)
                continue;
            Rigidbody body = hit.collider.attachedRigidbody;
            if (hit.collider is CharacterController || body != null && !body.isKinematic || MayLieOn != null && !MayLieOn(hit.collider))
                continue;
            best = hit.distance;
            hitPoint = hit.point;
        }
        if (float.IsPositiveInfinity(best))
            return new Vector3(local.x, 0f, local.z);
        Vector3 ground = transform.InverseTransformPoint(hitPoint);
        return new Vector3(local.x, ground.y, local.z);
    }

    private static readonly RaycastHit[] RayHits = new RaycastHit[16];

    /// <summary>How far a fruit of a kind may roll from under its spot when it falls (metres, in the tree's space).</summary>
    public static float RollDistance(TreeFruit kind)
    {
        switch (kind)
        {
            case TreeFruit.Apple:
            case TreeFruit.Orange:
            case TreeFruit.Peach:
            case TreeFruit.Coconut: return 0.7f;
            case TreeFruit.Pear:
            case TreeFruit.Plum:
            case TreeFruit.Lemon: return 0.45f;
            default: return 0.15f;
        }
    }

    // ------------------------------------------------------------------ falling

    /// <summary>
    /// Spot <paramref name="index"/>'s fruit drops from the tree to <paramref name="landed"/> (normally a
    /// <see cref="FruitShow.Fallen"/> look at <see cref="GroundUnder"/>): it falls on its own for a moment, turning, then
    /// lies in the fruit mesh as <paramref name="landed"/> says. Showing the tree again in the meantime keeps it falling.
    /// </summary>
    public void Fall(int index, FruitLook landed)
    {
        if (index < 0 || index >= Count)
            return;
        FruitLook from = index < wanted.Length ? wanted[index] : FruitLook.Nothing;
        told = true;
        bool rested = resting;
        resting = false;
        if (wanted.Length != Count)
            Array.Resize(ref wanted, Count);
        wanted[index] = landed;
        StopFalling(index);
        if (rested || from.Show != FruitShow.Fruit || !isActiveAndEnabled || !Application.isPlaying)
        {
            Rebuild(true);
            return;
        }
        GameObject body = FallingBody();
        var single = new LowPolyFruitMesh();
        LowPolyFruitBuilder.Add(single, kind, variety, DrawnDetail, points[index], from, seed, index);
        Vector3 centre = LowPolyFruitBuilder.FruitCentre(kind, points[index], from.Growth);
        for (int v = 0; v < single.Vertices.Count; v++)
            single.Vertices[v] -= centre;
        Mesh mesh = body.GetComponent<MeshFilter>().sharedMesh;
        LowPolyTreeFactory.FillFruitMesh(mesh, single);
        // (Seen as soon as the tree is drawn without it.)
        body.transform.localPosition = centre;
        body.transform.localRotation = Quaternion.identity;
        LowPolyFruitBuilder.Body(kind, out _, out float radius);
        Vector3 to = landed.Show == FruitShow.Fallen ? landed.Ground + Vector3.up * (radius * Mathf.Max(0.05f, points[index].Size) * Mathf.Clamp(landed.Growth, 0.12f, 1f)) : centre;
        // As long as a fall from that height takes in the world (the tree may be scaled).
        float height = Mathf.Max(0.05f, (centre.y - to.y) * Mathf.Abs(transform.lossyScale.y));
        float duration = Mathf.Sqrt(2f * height / 9.81f);
        float a = (TreeRandom.Hash(seed, index, 4443) & 0xFF) / 255f;
        falling.Add(new Falling
        {
            Index = index, Body = body, From = centre, To = to, Started = Time.time, Duration = duration,
            Spin = Quaternion.Euler(240f * (a - 0.5f), 400f * a, 300f * (0.5f - a)),
        });
        Rebuild(true);
    }

    /// <summary>Is spot <paramref name="index"/>'s fruit falling right now?</summary>
    public bool IsFalling(int index)
    {
        foreach (Falling f in falling)
            if (f.Index == index && !f.Down)
                return true;
        return false;
    }

    private void Update()
    {
        LowPolyFruitWorkshop.Work();
        if (falling.Count == 0)
            return;
        float now = Time.time;
        List<int> landed = null;
        for (int i = falling.Count - 1; i >= 0; i--)
        {
            Falling f = falling[i];
            if (!f.Off || f.Down)
                continue;
            float t = f.Duration > 0f ? (now - f.Started) / f.Duration : 1f;
            if (t >= 1f || f.Body == null)
            {
                f.Down = true;
                (landed ??= new List<int>()).Add(f.Index);
                t = 1f;
            }
            if (f.Body == null)
                continue;
            // Straight down under gravity (it speeds up), drifting to where it rolls to, turning as it goes.
            float drop = t * t;
            Vector3 p = new Vector3(Mathf.Lerp(f.From.x, f.To.x, t), Mathf.Lerp(f.From.y, f.To.y, drop), Mathf.Lerp(f.From.z, f.To.z, t));
            f.Body.transform.localPosition = p;
            f.Body.transform.localRotation = Quaternion.SlerpUnclamped(Quaternion.identity, f.Spin, t);
        }
        if (landed == null)
            return;
        // Drawn with the rest from now on.
        Rebuild(true);
        foreach (int index in landed)
            Landed?.Invoke(this, index);
    }

    private void StopFalling(int index)
    {
        for (int i = falling.Count - 1; i >= 0; i--)
            if (falling[i].Index == index)
            {
                Release(falling[i].Body);
                falling.RemoveAt(i);
            }
    }

    private GameObject FallingBody()
    {
        while (fallPool.Count > 0)
        {
            GameObject pooled = fallPool.Pop();
            if (pooled != null)
                return pooled;
        }
        var body = new GameObject("Falling Fruit");
        body.layer = gameObject.layer;
        body.transform.SetParent(transform, false);
        body.AddComponent<MeshFilter>().sharedMesh = new Mesh { name = "Falling Fruit" };
        MeshRenderer renderer = body.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = Materials();
        body.SetActive(false);
        return body;
    }

    private void Release(GameObject body)
    {
        if (body == null)
            return;
        body.SetActive(false);
        fallPool.Push(body);
    }

    // ------------------------------------------------------------------ the mesh

    /// <summary>What the mesh draws at a spot: what was wanted, but not a fruit that is in the air.</summary>
    internal FruitLook ToDraw(int index)
    {
        if (index >= wanted.Length)
            return FruitLook.Nothing;
        foreach (Falling f in falling)
            if (f.Index == index && !f.Down)
                return FruitLook.Nothing;
        return wanted[index];
    }

    /// <summary>Does the mesh show what it should?</summary>
    private bool IsUpToDate
    {
        get
        {
            if (shown == null || shown.Length != wanted.Length || shownDetail != DrawnDetail || runtimeMesh == null || fruitFilter == null || fruitFilter.sharedMesh != runtimeMesh)
                return false;
            for (int i = 0; i < shown.Length; i++)
                if (!shown[i].Equals(ToDraw(i)))
                    return false;
            return true;
        }
    }

    /// <summary>The mesh is out of date: it is built again, by and by while the game runs, else at once.</summary>
    private void Rebuild(bool soon)
    {
        if (Application.isPlaying && isActiveAndEnabled)
        {
            LowPolyFruitWorkshop.Ask(this, soon);
            return;
        }
        LowPolyFruitWorkshop.Forget(this);
        building.Clear();
        var looks = new FruitLook[Mathf.Min(wanted.Length, Count)];
        for (int i = 0; i < looks.Length; i++)
        {
            looks[i] = ToDraw(i);
            LowPolyFruitBuilder.Add(building, kind, variety, DrawnDetail, points[i], looks[i], seed, i);
        }
        Take(building, looks, DrawnDetail);
    }

    /// <summary>A new mesh is ready (its shape is copied): it is shown from now on.</summary>
    internal void Take(LowPolyFruitMesh shape, FruitLook[] looks, TreeDetail finely)
    {
        EnsureRenderer();
        if (fruitFilter == null)
            return;
        if (runtimeMesh == null)
            runtimeMesh = new Mesh { name = name + " Fruit" };
        LowPolyTreeFactory.FillFruitMesh(runtimeMesh, shape);
        fruitFilter.sharedMesh = runtimeMesh;
        fruitRenderer.enabled = shape.TriangleCount > 0;
        if (shown == null || shown.Length != looks.Length)
            shown = new FruitLook[looks.Length];
        Array.Copy(looks, shown, looks.Length);
        shownDetail = finely;
        for (int i = falling.Count - 1; i >= 0; i--)
        {
            Falling f = falling[i];
            if (f.Down)
            {
                // The mesh shows it on the ground now.
                Release(f.Body);
                falling.RemoveAt(i);
            }
            else if (!f.Off)
            {
                f.Off = true;
                f.Started = Time.time;
                f.Body.SetActive(true);
            }
        }
    }

    /// <summary>The child "Fruit" with its MeshFilter and MeshRenderer (made when missing).</summary>
    private void EnsureRenderer()
    {
        if (fruitFilter != null)
            return;
        Transform child = transform.Find(FruitChildName);
        if (child == null)
        {
            child = new GameObject(FruitChildName).transform;
            child.gameObject.layer = gameObject.layer;
            child.SetParent(transform, false);
        }
        fruitFilter = child.GetComponent<MeshFilter>();
        if (fruitFilter == null)
            fruitFilter = child.gameObject.AddComponent<MeshFilter>();
        fruitRenderer = child.GetComponent<MeshRenderer>();
        if (fruitRenderer == null)
            fruitRenderer = child.gameObject.AddComponent<MeshRenderer>();
        if (fruitRenderer.sharedMaterial == null)
            fruitRenderer.sharedMaterials = Materials();
    }

    /// <summary>
    /// Makes the child "Fruit" draw <paramref name="mesh"/> until the game says what to show (the generator saves one,
    /// every fruit ripe, with the prefab, so the fruit shows in the editor too).
    /// </summary>
    public void SetEditorMesh(Mesh mesh)
    {
        fruitFilter = null;
        EnsureRenderer();
        fruitFilter.sharedMesh = mesh;
        fruitRenderer.enabled = mesh != null;
        fruitFilter = null;
        fruitRenderer = null;
    }

    /// <summary>
    /// The fruit mesh of every spot showing <paramref name="look"/> (the generator saves one, ripe, with the prefab, so the
    /// fruit shows in the editor too).
    /// </summary>
    public static void BuildAll(LowPolyFruitMesh into, TreeFruit fruit, int fruitVariety, TreeDetail treeDetail, IReadOnlyList<TreeFruitPoint> spots, int treeSeed, Func<int, FruitLook> look)
    {
        into.Clear();
        if (spots == null)
            return;
        for (int i = 0; i < spots.Count; i++)
            LowPolyFruitBuilder.Add(into, fruit, fruitVariety, treeDetail, spots[i], look(i), treeSeed, i);
    }

    /// <summary>A ripe look for spot <paramref name="index"/> of a tree (a little riper or less, spot by spot).</summary>
    public static FruitLook RipeLook(int treeSeed, int index) =>
        new FruitLook(FruitShow.Fruit, 1f, 0.78f + 0.08f * ((TreeRandom.Hash(treeSeed, index, 77) & 0xFF) / 255f));
}
