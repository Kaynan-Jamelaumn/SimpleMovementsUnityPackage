#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes the low poly tree OBJ files ready to use when Unity imports them (every OBJ in a folder that holds
/// LowPolyTrees.mtl). Each tree file has a "Wood" part (trunk, branches, roots, a mushroom's stem) and a "Leaves" part
/// ("Caps" on mushrooms, "Crystals" on crystal trees); fruit trees and berry bushes also have a "Fruit" part, their
/// ripe fruit. A small plant (herb, flower, fern, grass, reeds, water lily, vegetable) has one "Plant" part and, when it
/// bears something to pick, a "Produce" part (a herb-sized mushroom has only that: its mushrooms are all there is of it).
/// Unity imports the parts as child objects. On import:
/// <list type="bullet">
/// <item>the wood gets a Mesh Collider on its own mesh: exactly the drawn trunk, branches and roots, triangle for
/// triangle, never a hull round the tree, so characters walk right up to the bark and under the branches;</item>
/// <item>mushroom caps and crystals get one too (characters stand on them); leaves, needles and fronds do not, so
/// characters walk through the foliage. Fruit has none either. To make the leaves collide as well, tick Generate
/// Colliders in the model's import settings;</item>
/// <item>a small plant gets one trigger Box Collider round it (at least 0.3 m each way, standing on the ground) and no
/// mesh collider: characters walk through it, and rays that hit triggers - a player's aim - still find it;</item>
/// <item>the palette, glow, fruit and fruit glow textures next to the files are imported point filtered, uncompressed
/// and without mip maps, so the colours stay crisp.</item>
/// </list>
/// Files imported before this script was added: right-click their folder and choose Reimport.
/// </summary>
public class LowPolyTreeObjImport : AssetPostprocessor
{
    private const string MaterialFile = "LowPolyTrees.mtl";

    public override uint GetVersion() => 3;

    /// <summary>The least size of a small plant's trigger box each way, so a low patch is still easy to aim at.</summary>
    private const float PlantBoxMinimum = 0.3f;

    private bool InTreeFolder() => File.Exists(Path.Combine(Path.GetDirectoryName(assetPath) ?? "", MaterialFile));

    private void OnPostprocessModel(GameObject root)
    {
        if (!assetPath.EndsWith(".obj", StringComparison.OrdinalIgnoreCase) || !InTreeFolder())
            return;
        MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
        bool plant = IsPlantFile();
        foreach (MeshFilter filter in filters)
            plant |= IsPart(filter.transform, root.transform, "Plant") || IsPart(filter.transform, root.transform, "Produce");
        if (plant)
        {
            AddPlantBox(root, filters);
            return;
        }
        bool named = false;
        foreach (MeshFilter filter in filters)
            named |= IsPart(filter.transform, root.transform, "Wood") || IsPart(filter.transform, root.transform, "Leaves") ||
                     IsPart(filter.transform, root.transform, "Fruit");
        foreach (MeshFilter filter in filters)
        {
            // Foliage and fruit stay open; a file whose parts were not kept apart gets one collider on the whole tree.
            if (named && (IsPart(filter.transform, root.transform, "Leaves") || IsPart(filter.transform, root.transform, "Fruit")))
                continue;
            if (filter.sharedMesh == null || filter.GetComponent<MeshCollider>() != null)
                continue;
            var collider = filter.gameObject.AddComponent<MeshCollider>();
            collider.sharedMesh = filter.sharedMesh;
            collider.convex = false;
        }
    }

    /// <summary>
    /// True for a small plant's file: its first line says "low poly plant" (a plant of one part may come in as a single
    /// mesh on the model's root, without a child named Plant).
    /// </summary>
    private bool IsPlantFile()
    {
        try
        {
            using (var reader = new StreamReader(assetPath))
            {
                string first = reader.ReadLine();
                return first != null && first.Contains(": low poly plant,");
            }
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>A small plant: one trigger box round all its parts, on the model's root, and no mesh colliders.</summary>
    private static void AddPlantBox(GameObject root, MeshFilter[] filters)
    {
        bool any = false;
        var bounds = new Bounds();
        foreach (MeshFilter filter in filters)
        {
            if (filter.sharedMesh == null)
                continue;
            Bounds local = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.y : local.max.y,
                    (i & 4) == 0 ? local.min.z : local.max.z);
                Vector3 p = root.transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                if (!any)
                    bounds = new Bounds(p, Vector3.zero);
                else
                    bounds.Encapsulate(p);
                any = true;
            }
        }
        if (!any || root.GetComponent<BoxCollider>() != null)
            return;
        Vector3 size = new Vector3(Mathf.Max(bounds.size.x, PlantBoxMinimum), Mathf.Max(bounds.size.y, PlantBoxMinimum),
            Mathf.Max(bounds.size.z, PlantBoxMinimum));
        var box = root.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = size;
        box.center = new Vector3(bounds.center.x, bounds.min.y + size.y * 0.5f, bounds.center.z);
    }

    private void OnPreprocessTexture()
    {
        string file = Path.GetFileNameWithoutExtension(assetPath);
        if ((file != "LowPolyTreePalette" && file != "LowPolyTreeEmission" && file != "LowPolyFruitPalette" && file != "LowPolyFruitEmission") ||
            !InTreeFolder())
            return;
        var importer = (TextureImporter)assetImporter;
        importer.sRGBTexture = true;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.npotScale = TextureImporterNPOTScale.None;
    }

    /// <summary>True when the object, or one of its parents below the model's root, is named after the part.</summary>
    private static bool IsPart(Transform transform, Transform root, string part)
    {
        for (Transform t = transform; t != null && t != root; t = t.parent)
            if (t.name.StartsWith(part, StringComparison.OrdinalIgnoreCase))
                return true;
        return transform == root && transform.name.StartsWith(part, StringComparison.OrdinalIgnoreCase);
    }
}
#endif
