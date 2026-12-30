using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gives every tree of a field the colliders of its kind, at its place, turned and sized like it: one object per tree,
/// in the order of the trees. They never move, which is what physics is quickest with, and trees of one kind share the
/// mesh of a mesh collider.
/// </summary>
internal static class TreeColliders
{
    public const string RootName = "Tree Colliders";

    /// <summary>Makes them all, for the game that runs or (<paramref name="saved"/>) for the scene file. Null when none of the kinds has any.</summary>
    public static Transform Make(TreeField field, bool saved)
    {
        TreeFieldData data = field.Data;
        var templates = new GameObject[data.Kinds.Count];
        var kept = new List<Mesh>();
        bool any = false;
        for (int k = 0; k < templates.Length; k++)
        {
            templates[k] = data.Kinds[k] != null ? Template(data.Kinds[k], kept) : null;
            any |= templates[k] != null;
        }
        Transform root = null;
        if (any)
        {
            var holder = new GameObject(RootName) { layer = field.gameObject.layer };
            // Nothing is told to physics before everything is in place.
            holder.SetActive(false);
            root = holder.transform;
            root.SetParent(field.transform, false);
            if (kept.Count > 0 && !saved) holder.AddComponent<TreeColliderMeshes>().Meshes = kept;
            foreach (PlacedTree tree in data.Trees)
            {
                GameObject template = tree.kind < templates.Length ? templates[tree.kind] : null;
                // One without colliders gets an empty object: the numbers stay the same.
                GameObject made = template != null ? Object.Instantiate(template, root) : new GameObject();
                if (template == null) made.transform.SetParent(root, false);
                made.name = "Tree";
                Transform at = made.transform;
                at.localPosition = new Vector3(tree.x, tree.y, tree.z);
                at.localRotation = TreeStand.Turn(tree);
                at.localScale = new Vector3(tree.sizeX, tree.sizeY, tree.sizeZ);
                made.SetActive(true);
            }
            holder.SetActive(true);
        }
        foreach (GameObject template in templates) GrassType.Discard(template);
        return root;
    }

    /// <summary>
    /// An object with the colliders of a kind, switched off; null when it has none. The meshes that had to be made for it are
    /// added to <paramref name="kept"/>.
    /// </summary>
    internal static GameObject Template(TreeKind kind, List<Mesh> kept)
    {
        GameObject root = null;
        foreach (TreeShape shape in kind.UsedShapes())
        {
            Mesh mesh = null;
            if (shape.form == TreeShape.Form.Mesh)
            {
                mesh = MeshOf(shape, kind.name);
                if (mesh == null) continue;
                if (mesh != shape.mesh) kept.Add(mesh);
            }
            if (root == null)
            {
                root = new GameObject(kind.name) { layer = kind.Layer };
                root.SetActive(false);
            }
            GameObject on = root;
            if (shape.position != Vector3.zero || shape.rotation != Quaternion.identity || shape.scale != Vector3.one || shape.layer != root.layer)
            {
                on = new GameObject("Collider") { layer = shape.layer };
                on.transform.SetParent(root.transform, false);
            }
            Add(on, shape, mesh);
            // Physics tells the very object a collider is on.
            if (kind.shakes && !shape.trigger && on.GetComponent<TreeHit>() == null) on.AddComponent<TreeHit>();
        }
        return root;
    }

    /// <summary>Puts a collider on an object, which is moved to its place on the tree (when it is not the tree itself).</summary>
    internal static void Add(GameObject on, TreeShape shape, Mesh mesh)
    {
        if (on.transform.parent != null)
        {
            on.transform.localPosition = shape.position;
            on.transform.localRotation = shape.rotation;
            on.transform.localScale = shape.scale;
        }
        Collider made;
        switch (shape.form)
        {
            case TreeShape.Form.Box:
                var box = on.AddComponent<BoxCollider>();
                box.center = shape.centre;
                box.size = shape.size;
                made = box;
                break;
            case TreeShape.Form.Sphere:
                var sphere = on.AddComponent<SphereCollider>();
                sphere.center = shape.centre;
                sphere.radius = shape.radius;
                made = sphere;
                break;
            case TreeShape.Form.Capsule:
                var capsule = on.AddComponent<CapsuleCollider>();
                capsule.center = shape.centre;
                capsule.radius = shape.radius;
                capsule.height = shape.height;
                capsule.direction = shape.direction;
                made = capsule;
                break;
            default:
                var exact = on.AddComponent<MeshCollider>();
                exact.convex = shape.convex;
                exact.sharedMesh = mesh;
                made = exact;
                break;
        }
        made.sharedMaterial = shape.material;
        made.isTrigger = shape.trigger;
    }

    /// <summary>The mesh of a mesh collider; a new one when the kind only has its points. Null: it has none.</summary>
    internal static Mesh MeshOf(TreeShape shape, string name)
    {
        if (shape.mesh != null) return shape.mesh;
        if (shape.points == null || shape.triangles == null || shape.triangles.Length == 0) return null;
        var mesh = new Mesh { name = name + " Collider" };
        if (shape.points.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = shape.points;
        mesh.triangles = shape.triangles;
        return mesh;
    }

#if UNITY_EDITOR
    /// <summary>The outline of a collider of a tree that stands at this place.</summary>
    public static void Draw(TreeShape shape, Matrix4x4 place)
    {
        Gizmos.matrix = place * Matrix4x4.TRS(shape.position, shape.rotation, shape.scale);
        switch (shape.form)
        {
            case TreeShape.Form.Box:
                Gizmos.DrawWireCube(shape.centre, shape.size);
                break;
            case TreeShape.Form.Sphere:
                Gizmos.DrawWireSphere(shape.centre, shape.radius);
                break;
            case TreeShape.Form.Capsule:
                Vector3 along = shape.direction == 0 ? Vector3.right : shape.direction == 1 ? Vector3.up : Vector3.forward;
                Vector3 side = shape.direction == 1 ? Vector3.right : Vector3.up, other = Vector3.Cross(along, side);
                Vector3 end = along * Mathf.Max(0f, shape.height * 0.5f - shape.radius);
                Gizmos.DrawWireSphere(shape.centre + end, shape.radius);
                Gizmos.DrawWireSphere(shape.centre - end, shape.radius);
                foreach (Vector3 r in new[] { side, -side, other, -other })
                    Gizmos.DrawLine(shape.centre + end + r * shape.radius, shape.centre - end + r * shape.radius);
                break;
            default:
                if (shape.mesh != null) Gizmos.DrawWireMesh(shape.mesh);
                else if (shape.points != null && shape.triangles != null)
                    for (int i = 0; i + 2 < shape.triangles.Length; i += 3)
                    {
                        Vector3 a = shape.points[shape.triangles[i]], b = shape.points[shape.triangles[i + 1]], c = shape.points[shape.triangles[i + 2]];
                        Gizmos.DrawLine(a, b);
                        Gizmos.DrawLine(b, c);
                    }
                break;
        }
    }
#endif
}
