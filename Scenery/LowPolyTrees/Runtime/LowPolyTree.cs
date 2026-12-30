using UnityEngine;

/// <summary>
/// On every generated low poly tree: what the tree is, and its two exact colliders. The MeshCollider on the tree is its
/// wood (trunk, branches, roots); the one on its child "Leaves Collider" is its leaves. Each is exactly its part of the
/// drawn mesh, so together they match the drawn shape triangle for triangle, and the collider a raycast hit says what
/// was hit:
/// <code>
/// if (Physics.Raycast(ray, out RaycastHit hit) &amp;&amp; LowPolyTree.TryGetPart(hit, out LowPolyTree tree, out TreePart part))
///     Debug.Log(part == TreePart.Wood ? "hit the trunk" : "hit the leaves");
/// </code>
/// To let characters walk through the leaves while the trunk still blocks them, put the "Leaves Collider" child on a
/// layer that does not collide with them (or generate the trees with Leaves Collide off). A small plant (a herb, flower,
/// mushroom or vegetable) has neither: a trigger box round it (<see cref="PlantCollider"/>) that characters walk
/// through and aims still find.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("Low Poly Trees/Low Poly Tree")]
public sealed class LowPolyTree : MonoBehaviour
{
    [SerializeField, Tooltip("The kind of tree (set by the generator).")]
    private TreeSpecies species;
    [SerializeField, Tooltip("The colour of its leaves (set by the generator).")]
    private TreeFoliage foliage;
    [SerializeField, Tooltip("The seed it was built from (set by the generator).")]
    private int seed;
    [SerializeField, Tooltip("How finely it was made: Low is the classic look with few, large facets; High has more, smaller ones; " +
                             "Ultra smaller ones still (set by the generator). The same seed gives the same tree at every detail.")]
    private TreeDetail detail;
    [SerializeField, Tooltip("The mesh's first triangles, up to this count, are wood (trunk, branches, roots); the rest are leaves.")]
    private int woodTriangles;
    [SerializeField, Tooltip("The number of triangles in the tree's mesh.")]
    private int triangles;
    [SerializeField, Tooltip("The collider of the wood: exactly the drawn trunk, branches and roots (set by the generator).")]
    private MeshCollider woodCollider;
    [SerializeField, Tooltip("The collider of the leaves, on the child \"Leaves Collider\": exactly the drawn leaves (set by the " +
                             "generator; none on a tree without leaves, or when the leaves were made not to collide).")]
    private MeshCollider leavesCollider;
    [SerializeField, Tooltip("A small plant's collider: a trigger box round it, walked through and still aimed at (set by the generator; " +
                             "none on a tree).")]
    private BoxCollider plantCollider;

    public TreeSpecies Species => species;
    public TreeFoliage Foliage => foliage;
    public int Seed => seed;
    public TreeDetail Detail => detail;
    public int WoodTriangles => woodTriangles;
    public int Triangles => triangles;
    /// <summary>The wood's collider (trunk, branches, roots; a mushroom's stem), on the tree itself.</summary>
    public MeshCollider WoodCollider => woodCollider;
    /// <summary>The leaves' collider (and fruit, flowers, a mushroom's cap), on the child "Leaves Collider"; null when there is none.</summary>
    public MeshCollider LeavesCollider => leavesCollider;
    /// <summary>A small plant's trigger box (it has no wood or leaves collider); null on a tree.</summary>
    public BoxCollider PlantCollider => plantCollider;

    /// <summary>Records what the tree is and which collider is which (the generator calls this).</summary>
    public void Set(TreeSpecies treeSpecies, TreeFoliage treeFoliage, int treeSeed, TreeDetail treeDetail, int wood, int total,
        MeshCollider wooden, MeshCollider leafy, BoxCollider plant = null)
    {
        species = treeSpecies;
        foliage = treeFoliage;
        seed = treeSeed;
        detail = treeDetail;
        woodTriangles = wood;
        triangles = total;
        woodCollider = wooden;
        leavesCollider = leafy;
        plantCollider = plant;
    }

    /// <summary>The part a triangle of the tree's drawn mesh belongs to.</summary>
    public TreePart PartOf(int triangleIndex) => triangleIndex < woodTriangles ? TreePart.Wood : TreePart.Leaves;

    /// <summary>
    /// The tree and the part of it a raycast hit: the leaves when it hit the leaves collider, the wood when it hit the wood
    /// collider. False when the hit was not on a low poly tree's collider. (A tree made by an older version, with one
    /// collider on its drawn mesh, is told apart by the triangle the ray hit.)
    /// </summary>
    public static bool TryGetPart(RaycastHit hit, out LowPolyTree tree, out TreePart part)
    {
        part = TreePart.Wood;
        Collider collider = hit.collider;
        tree = collider != null ? collider.GetComponentInParent<LowPolyTree>() : null;
        if (tree == null)
            return false;
        if ((tree.leavesCollider != null && collider == tree.leavesCollider) || (tree.plantCollider != null && collider == tree.plantCollider))
        {
            // A small plant is soft all through: its leaves.
            part = TreePart.Leaves;
            return true;
        }
        if (tree.woodCollider != null && collider == tree.woodCollider)
            return true;
        // One collider on the whole drawn mesh: the triangle says.
        if (collider is MeshCollider whole && hit.triangleIndex >= 0 && tree.TryGetComponent(out MeshFilter filter) &&
            whole.sharedMesh != null && whole.sharedMesh == filter.sharedMesh)
        {
            part = tree.PartOf(hit.triangleIndex);
            return true;
        }
        tree = null;
        return false;
    }
}
