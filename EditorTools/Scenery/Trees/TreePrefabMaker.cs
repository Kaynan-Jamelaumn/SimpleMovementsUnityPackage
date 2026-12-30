#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes an ordinary prefab of a <see cref="TreeKind"/>: the new model with its levels of detail (a LOD Group), the
/// materials that move in the wind, and its colliders. For single trees that are placed by hand, carry scripts or are made
/// while the game runs; a wood is drawn many times cheaper by a <see cref="TreeField"/>.
/// </summary>
public static class TreePrefabMaker
{
    private static readonly int GiveId = Shader.PropertyToID("_TreeGive"), StyleId = Shader.PropertyToID("_TreeStyle");

    /// <summary>Makes the prefab, or makes it again: its objects in scenes change with it.</summary>
    public static GameObject Make(TreeKind kind)
    {
        string path = SMAssetsEditor.Folder(SMAssets.Trees) + "/" + SMAssetsEditor.CleanFileName(kind.name) + " Prefab.prefab";
        var root = new GameObject(kind.name) { layer = kind.Layer };
        try
        {
            // The meshes are kept inside the prefab: it has to be there first.
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            var old = new Dictionary<string, UnityEngine.Object>();
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is Mesh || o is Material) old[o.name] = o;

            var materials = new Material[kind.materials.Length];
            for (int m = 0; m < materials.Length; m++) materials[m] = MaterialFor(kind, kind.materials[m], prefab, old);

            var lods = new LOD[kind.LevelCount];
            for (int l = 0; l < lods.Length; l++)
            {
                var level = new GameObject("LOD" + l) { layer = kind.Layer };
                level.transform.SetParent(root.transform, false);
                level.AddComponent<MeshFilter>().sharedMesh = Keep(kind.MakeMesh(l), "LOD" + l, prefab, old);
                var renderer = level.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                lods[l] = new LOD(0f, new Renderer[] { renderer });
            }
            var group = root.AddComponent<LODGroup>();
            group.fadeMode = LODFadeMode.CrossFade;
            group.animateCrossFading = true;
            // LOD Groups count in shares of the screen's height: half of it is as high as the distance times the tangent of
            // half the camera's angle. The kind's distances are those of a camera of 60 degrees.
            float size = Mathf.Max(kind.Bounds.size.x, Mathf.Max(kind.Bounds.size.y, kind.Bounds.size.z)), last = 1f;
            for (int l = 0; l < lods.Length; l++)
            {
                float until = l < lods.Length - 1 ? Mathf.Min(kind.GetLevel(l).handOver * kind.detail, kind.maxDistance) : kind.maxDistance;
                lods[l].screenRelativeTransitionHeight = last = Mathf.Clamp(size / (2f * Mathf.Tan(30f * Mathf.Deg2Rad) * until), 0.0005f, last * 0.98f);
            }
            group.SetLODs(lods);
            group.RecalculateBounds();

            int shapes = 0;
            foreach (TreeShape shape in kind.UsedShapes()) AddCollider(root, shape, "Collider " + shapes++, prefab, old);
            foreach (UnityEngine.Object o in old.Values) AssetDatabase.RemoveObjectFromAsset(o); // of levels it no longer has
            PrefabUtility.SaveAsPrefabAsset(root, path);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    /// <summary>The kind's own material when it moves the way the kind does; else a copy that does.</summary>
    private static Material MaterialFor(TreeKind kind, Material from, GameObject prefab, Dictionary<string, UnityEngine.Object> old)
    {
        TreeBreeze.Give own = kind.Give;
        var give = new Vector4(own.Bend, own.Sway, own.Flutter, own.FlutterSpeed);
        float style = (float)own.Movement;
        if (from == null || !from.HasProperty(GiveId) || (from.GetVector(GiveId) - give).sqrMagnitude < 1e-8f && from.GetFloat(StyleId) == style) return from;
        var copy = new Material(from) { name = from.name };
        copy.SetVector(GiveId, give);
        copy.SetFloat(StyleId, style);
        return Keep(copy, from.name, prefab, old);
    }

    /// <summary>Puts an asset into the prefab's file, in the place of the one of that name: what refers to that keeps it.</summary>
    private static T Keep<T>(T made, string name, GameObject prefab, Dictionary<string, UnityEngine.Object> old) where T : UnityEngine.Object
    {
        made.name = name;
        if (old.TryGetValue(name, out UnityEngine.Object there) && there is T same)
        {
            old.Remove(name);
            EditorUtility.CopySerialized(made, same);
            UnityEngine.Object.DestroyImmediate(made);
            return same;
        }
        AssetDatabase.AddObjectToAsset(made, prefab);
        return made;
    }

    private static void AddCollider(GameObject root, TreeShape shape, string name, GameObject prefab, Dictionary<string, UnityEngine.Object> old)
    {
        GameObject on = root;
        if (shape.position != Vector3.zero || shape.rotation != Quaternion.identity || shape.scale != Vector3.one || shape.layer != root.layer)
        {
            on = new GameObject(name) { layer = shape.layer };
            on.transform.SetParent(root.transform, false);
        }
        Mesh own = null;
        if (shape.form == TreeShape.Form.Mesh && shape.mesh == null)
        {
            own = TreeColliders.MeshOf(shape, name);
            if (own != null) own = Keep(own, name, prefab, old);
        }
        TreeColliders.Add(on, shape, own != null ? own : shape.mesh);
    }
}
#endif
