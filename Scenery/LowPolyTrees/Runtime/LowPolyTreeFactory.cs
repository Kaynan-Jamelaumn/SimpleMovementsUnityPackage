using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Turns <see cref="LowPolyTreeBuilder"/> output into Unity objects: meshes, the palette texture, a lit material and
/// the tree object - a MeshFilter and MeshRenderer drawing the tree, and two exact colliders: a MeshCollider on the
/// wood (trunk, branches, roots) on the tree itself, and one on the leaves on its child "Leaves Collider". Each collider
/// is exactly its part of the drawn mesh, triangle for triangle. A small plant (a herb, flower, herb-sized mushroom or
/// vegetable: <see cref="LowPolyTreeCatalog.IsSmallPlant"/>) gets a trigger BoxCollider round it and its produce instead,
/// so characters walk through it and can still aim at it. Used by the tree generator in the editor, and usable at runtime to grow
/// trees without assets:
/// <code>
/// LowPolyTreeMeshData data = LowPolyTreeBuilder.Build(TreeSpecies.Maple, TreeFoliage.Autumn, seed: 7, TreeDetail.High);
/// Material material = LowPolyTreeFactory.CreateMaterial(LowPolyTreeFactory.CreatePaletteTexture(), emission: LowPolyTreeFactory.CreateEmissionTexture());
/// GameObject tree = LowPolyTreeFactory.CreateTree("Maple", LowPolyTreeFactory.CreateMesh(data, "Maple"), material, data, TreeSpecies.Maple, TreeFoliage.Autumn, 7);
/// </code>
/// (Create the textures and the material once and share them: every tree uses the same ones. The emission map is only
/// needed for <see cref="TreeFoliage.Glowing"/> trees, and is black everywhere else, so other trees do not glow.)
/// </summary>
public static class LowPolyTreeFactory
{
    public const string PaletteName = "LowPolyTreePalette";
    public const string EmissionName = "LowPolyTreeEmission";
    public const string MaterialName = "LowPolyTrees";
    /// <summary>The fruit's palette (<see cref="LowPolyFruitPalette"/>) and material, next to the trees'.</summary>
    public const string FruitPaletteName = "LowPolyFruitPalette";
    /// <summary>The fruit's emission map (<see cref="LowPolyFruitPalette.EmissionPixels"/>): the light of glowing produce.</summary>
    public const string FruitEmissionName = "LowPolyFruitEmission";
    public const string FruitMaterialName = "LowPolyFruit";
    /// <summary>How glossy the fruit are (the trees are matte): cherries, plums and berries shine a little.</summary>
    public const float FruitSmoothness = 0.35f;

    /// <summary>The name of the child object that holds a tree's leaves collider.</summary>
    public const string LeavesColliderName = "Leaves Collider";

    /// <summary>
    /// How bright glowing trees are: the emission colour the material gets (white times this, an HDR colour), so that
    /// their brightest faces are bright enough for bloom to pick up. Change the material's emission colour to tune it.
    /// </summary>
    public const float GlowStrength = 2f;

    // Property names of the lit shaders of the three render pipelines.
    private static readonly string[] BaseMaps = { "_BaseMap", "_BaseColorMap", "_MainTex" };
    private static readonly string[] Tints = { "_BaseColor", "_Color" };
    private static readonly string[] Smoothness = { "_Smoothness", "_Glossiness" };
    // Emission: Built-in Standard and URP Lit use the first pair, HDRP Lit the second.
    private const string EmissionMap = "_EmissionMap", EmissionColour = "_EmissionColor";
    private const string EmissiveMap = "_EmissiveColorMap", EmissiveColour = "_EmissiveColor";
    // MaterialGlobalIlluminationFlags.BakedEmissive by its value (newer Unity versions renamed the emissive flags): the
    // glow of trees marked static lights their surroundings in baked lighting.
    private const MaterialGlobalIlluminationFlags BakedEmission = (MaterialGlobalIlluminationFlags)2;

    /// <summary>A new mesh holding a tree.</summary>
    public static Mesh CreateMesh(LowPolyTreeMeshData data, string name)
    {
        var mesh = new Mesh { name = name };
        FillMesh(mesh, data);
        return mesh;
    }

    /// <summary>Replaces a mesh's contents with a tree, keeping the mesh object (and every reference to it).</summary>
    public static void FillMesh(Mesh mesh, LowPolyTreeMeshData data)
    {
        mesh.Clear();
        mesh.indexFormat = data.Vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.vertices = data.Vertices;
        mesh.normals = data.Normals;
        mesh.uv = data.Uvs;
        mesh.colors32 = data.Colors;
        mesh.triangles = data.Triangles;
        mesh.RecalculateBounds();
    }

    /// <summary>
    /// A new collision mesh of one part of a tree, the wood or the leaves (see <see cref="FillColliderMesh"/>); null
    /// when the tree has none of that part (a dead tree has no leaves).
    /// </summary>
    public static Mesh CreateColliderMesh(LowPolyTreeMeshData data, TreePart part, string name)
    {
        if (data.TriangleCountOf(part) == 0)
            return null;
        var mesh = new Mesh { name = name };
        FillColliderMesh(mesh, data, part);
        return mesh;
    }

    /// <summary>
    /// Replaces a mesh's contents with one part of a tree for a MeshCollider: exactly that part's drawn triangles, as
    /// positions only, with the corners the flat-shaded drawn mesh repeats for each triangle shared instead
    /// (<see cref="LowPolyTreeMeshData.PartGeometry"/>). Keeps the mesh object (and every reference to it).
    /// </summary>
    public static void FillColliderMesh(Mesh mesh, LowPolyTreeMeshData data, TreePart part)
    {
        data.PartGeometry(part, out Vector3[] vertices, out int[] triangles);
        mesh.Clear();
        mesh.indexFormat = vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.vertices = vertices;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
    }

    /// <summary>
    /// A new tree object with its mesh, material and exact colliders (see <see cref="Configure"/>; the collision meshes
    /// are made from <paramref name="data"/>): the wood's always, the leaves' as <paramref name="leaves"/> says (by
    /// default only mushroom caps and crystals, so characters walk through foliage up to the trunk and branches). A small
    /// plant gets its trigger box instead.
    /// </summary>
    public static GameObject CreateTree(string name, Mesh mesh, Material material, LowPolyTreeMeshData data, TreeSpecies species, TreeFoliage foliage, int seed,
        TreeLeavesCollision leaves = TreeLeavesCollision.SolidOnly)
    {
        var tree = new GameObject(name);
        Mesh wood = LowPolyTreeCatalog.IsSmallPlant(species) ? null : CreateColliderMesh(data, TreePart.Wood, name + " Wood Collider");
        Mesh leafy = LowPolyTreeCatalog.LeavesCollide(species, leaves) ? CreateColliderMesh(data, TreePart.Leaves, name + " Leaves Collider") : null;
        Configure(tree, mesh, wood, leafy, material, data, species, foliage, seed);
        return tree;
    }

    /// <summary>
    /// Makes <paramref name="tree"/> a low poly tree. Its MeshFilter draws <paramref name="mesh"/>, and its MeshRenderer
    /// gets <paramref name="material"/> when it has none. Its MeshCollider uses <paramref name="woodCollider"/>, the wood
    /// alone (trunk, branches, roots; a mushroom's stem), and a MeshCollider on its child "Leaves Collider" uses
    /// <paramref name="leavesCollider"/>, the leaves alone (and fruit, flowers, a mushroom's cap). Both collision meshes
    /// come from <see cref="FillColliderMesh"/>, so together they are exactly the drawn shape. Both colliders are
    /// non-convex, so they follow every branch and leaf cluster instead of a hull round them - made so again each time,
    /// even where Convex was ticked by hand (to see the collider, say: a convex one is a hull round the whole tree, leaves
    /// and all, that keeps characters from the trunk; the inspector draws the exact colliders instead). With no leaves collider
    /// (a tree without leaves, or leaves that should not collide: foliage, by default) the child loses its collider, and goes if nothing else
    /// was put on it. Its <see cref="LowPolyTree"/> records what the tree is and which collider is which. Components already
    /// there are reused, so anything else on the object (other components, children, a material or collider settings
    /// chosen by hand other than Convex, the leaves collider's layer) is kept.
    /// </summary>
    public static void Configure(GameObject tree, Mesh mesh, Mesh woodCollider, Mesh leavesCollider, Material material, LowPolyTreeMeshData data,
        TreeSpecies species, TreeFoliage foliage, int seed)
    {
        MeshFilter filter = tree.GetComponent<MeshFilter>();
        if (filter == null)
            filter = tree.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;

        MeshRenderer renderer = tree.GetComponent<MeshRenderer>();
        if (renderer == null)
            renderer = tree.AddComponent<MeshRenderer>();
        if (renderer.sharedMaterial == null)
            renderer.sharedMaterial = material;

        // A herb, flower, mushroom or vegetable is walked through, not into: a trigger box round it to aim at
        // (and pick from), no solid collider. Only the colliders made here are swapped (the ones the Low Poly Tree
        // records); a collider added by hand stays.
        bool small = LowPolyTreeCatalog.IsSmallPlant(species);
        LowPolyTree info = tree.GetComponent<LowPolyTree>();
        BoxCollider box = info != null ? info.PlantCollider : null;
        MeshCollider wood;
        if (small)
        {
            if (info != null && info.WoodCollider != null)
                Object.DestroyImmediate(info.WoodCollider);
            wood = null;
            if (box == null)
                box = tree.AddComponent<BoxCollider>();
            ShapePlantBox(box, data, LowPolyTreeCatalog.Fruit(species));
        }
        else
        {
            if (box != null)
                Object.DestroyImmediate(box);
            box = null;
            wood = info != null && info.WoodCollider != null ? info.WoodCollider : tree.GetComponent<MeshCollider>();
            if (wood == null)
                wood = tree.AddComponent<MeshCollider>();
            wood.convex = false;
            wood.sharedMesh = woodCollider;
        }

        MeshCollider leaves = null;
        Transform child = tree.transform.Find(LeavesColliderName);
        if (leavesCollider != null && !small)
        {
            if (child == null)
            {
                child = new GameObject(LeavesColliderName).transform;
                child.gameObject.layer = tree.layer;
                child.SetParent(tree.transform, false);
            }
            leaves = child.GetComponent<MeshCollider>();
            if (leaves == null)
                leaves = child.gameObject.AddComponent<MeshCollider>();
            leaves.convex = false;
            leaves.sharedMesh = leavesCollider;
        }
        else if (child != null)
        {
            MeshCollider old = child.GetComponent<MeshCollider>();
            if (old != null)
                Object.DestroyImmediate(old);
            if (child.childCount == 0 && child.GetComponents<Component>().Length == 1)
                Object.DestroyImmediate(child.gameObject);
        }

        if (info == null)
            info = tree.AddComponent<LowPolyTree>();
        info.Set(species, foliage, seed, data.Detail, data.WoodTriangleCount, data.TriangleCount, wood, leaves, box);
    }

    /// <summary>The smallest a small plant's trigger box is (metres): even a lone chanterelle is easy to aim at.</summary>
    public const float PlantBoxMinimum = 0.3f;

    /// <summary>
    /// Makes <paramref name="box"/> a small plant's collider: a trigger (characters walk through it; aiming and picking
    /// still find it) round the plant's bounds and, given the <paramref name="produce"/> it bears, round its produce
    /// where it grows (above the ground) too - all there is of a mushroom - at least <see cref="PlantBoxMinimum"/>
    /// across and high.
    /// </summary>
    public static void ShapePlantBox(BoxCollider box, LowPolyTreeMeshData data, TreeFruit produce = TreeFruit.None)
    {
        bool any = data.TriangleCount > 0;
        Vector3 min = any ? data.Min : Vector3.zero, max = any ? data.Max : Vector3.zero;
        if (produce != TreeFruit.None && data.FruitPoints != null)
        {
            // Each one as a cube of its size round its middle, which lies half its size off its spot, the way it grows.
            float reach = LowPolyFruitBuilder.Size(produce);
            foreach (TreeFruitPoint point in data.FruitPoints)
            {
                float half = reach * point.Size * 0.5f;
                Vector3 middle = point.Position + point.Hang * half;
                Vector3 low = middle - Vector3.one * half, high = middle + Vector3.one * half;
                low.y = Mathf.Max(low.y, 0f);
                min = any ? Vector3.Min(min, low) : low;
                max = any ? Vector3.Max(max, high) : high;
                any = true;
            }
        }
        Vector3 size = max - min;
        size = new Vector3(Mathf.Max(size.x, PlantBoxMinimum), Mathf.Max(size.y, PlantBoxMinimum), Mathf.Max(size.z, PlantBoxMinimum));
        Vector3 centre = (min + max) * 0.5f;
        box.isTrigger = true;
        box.size = size;
        // Standing on the ground: a box grown to the minimum grows upwards.
        box.center = new Vector3(centre.x, min.y + size.y * 0.5f, centre.z);
    }

    /// <summary>The palette as a texture: point filtered, no mipmaps, sRGB (see <see cref="LowPolyTreePalette"/>).</summary>
    public static Texture2D CreatePaletteTexture() => CreateTexture(PaletteName, LowPolyTreePalette.Pixels());

    /// <summary>
    /// The emission map: the palette's layout, black except where a glowing colour is (see
    /// <see cref="LowPolyTreePalette.Emission"/>). Point filtered, no mipmaps, sRGB.
    /// </summary>
    public static Texture2D CreateEmissionTexture() => CreateTexture(EmissionName, LowPolyTreePalette.EmissionPixels());

    /// <summary>
    /// The fruit's palette as a texture (see <see cref="LowPolyFruitPalette"/>: a ramp from unripe to rotten for each
    /// fruit's skin, flesh, stalk and flower). Point filtered, no mipmaps, sRGB.
    /// </summary>
    public static Texture2D CreateFruitPaletteTexture() =>
        CreateTexture(FruitPaletteName, LowPolyFruitPalette.Pixels(), LowPolyFruitPalette.Width, LowPolyFruitPalette.Height);

    /// <summary>
    /// The fruit's emission map: the fruit palette's layout, black except the ramps of glowing produce (moonfruit,
    /// glowberries, glowing mushrooms and flowers; see <see cref="LowPolyFruitPalette.Emission"/>). Point filtered, no
    /// mipmaps, sRGB.
    /// </summary>
    public static Texture2D CreateFruitEmissionTexture() =>
        CreateTexture(FruitEmissionName, LowPolyFruitPalette.EmissionPixels(), LowPolyFruitPalette.Width, LowPolyFruitPalette.Height);

    /// <summary>
    /// The fruit's material: like the trees' (<see cref="CreateMaterial"/>) on the fruit's palette, a little glossy; with
    /// an <paramref name="emission"/> map (<see cref="CreateFruitEmissionTexture"/>) glowing produce glows.
    /// </summary>
    public static Material CreateFruitMaterial(Texture2D fruitPalette, Shader shader = null, Texture2D emission = null)
    {
        var material = new Material(shader != null ? shader : LitShader()) { name = FruitMaterialName };
        ApplyDefaults(material, fruitPalette, emission);
        SetSmoothness(material, FruitSmoothness);
        return material;
    }

    /// <summary>Sets the smoothness of the lit shaders of the three render pipelines.</summary>
    public static void SetSmoothness(Material material, float smoothness)
    {
        foreach (string property in Smoothness)
            if (material.HasProperty(property))
                material.SetFloat(property, smoothness);
    }

    /// <summary>Puts built fruit (<see cref="LowPolyFruitBuilder"/>) in <paramref name="mesh"/>.</summary>
    public static void FillFruitMesh(Mesh mesh, LowPolyFruitMesh data)
    {
        mesh.Clear();
        mesh.indexFormat = data.Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(data.Vertices);
        mesh.SetNormals(data.Normals);
        mesh.SetUVs(0, data.Uvs);
        mesh.SetColors(data.Colors);
        mesh.SetTriangles(data.Triangles, 0);
        mesh.RecalculateBounds();
    }

    private static Texture2D CreateTexture(string name, Color32[] pixels) =>
        CreateTexture(name, pixels, LowPolyTreePalette.Width, LowPolyTreePalette.Height);

    private static Texture2D CreateTexture(string name, Color32[] pixels, int width, int height)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    /// <summary>The lit shader of the render pipeline in use: URP's Lit, HDRP's Lit or the Built-in pipeline's Standard.</summary>
    public static Shader LitShader()
    {
        RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
        Shader shader;
        if (pipeline == null)
            shader = Shader.Find("Standard");
        else if (pipeline.GetType().Name.Contains("Universal"))
            shader = Shader.Find("Universal Render Pipeline/Lit");
        else if (pipeline.GetType().Name.Contains("HDRenderPipeline"))
            shader = Shader.Find("HDRP/Lit");
        else
            shader = null;
        // Another pipeline, or the shader was stripped from the build: the first lit shader there is.
        if (shader == null)
            shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
            shader = Shader.Find("HDRP/Lit");
        if (shader == null)
            shader = Shader.Find("Standard");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        return shader;
    }

    /// <summary>True for the lit shaders <see cref="LitShader"/> picks between (not for a custom shader).</summary>
    public static bool IsStockLitShader(Shader shader) =>
        shader != null && (shader.name == "Standard" || shader.name == "Universal Render Pipeline/Lit" || shader.name == "HDRP/Lit");

    /// <summary>
    /// The trees' material: the palette as the base map, a white tint, matte, not metallic, GPU instancing on; with an
    /// <paramref name="emission"/> map (<see cref="CreateEmissionTexture"/>), glowing trees glow (see <see cref="SetEmission"/>).
    /// </summary>
    public static Material CreateMaterial(Texture2D palette, Shader shader = null, Texture2D emission = null)
    {
        var material = new Material(shader != null ? shader : LitShader()) { name = MaterialName };
        ApplyDefaults(material, palette, emission);
        return material;
    }

    /// <summary>
    /// Sets the palette, a white tint, low smoothness, no metal and GPU instancing on a material, and the emission map
    /// when one is given.
    /// </summary>
    public static void ApplyDefaults(Material material, Texture2D palette, Texture2D emission = null)
    {
        SetPalette(material, palette);
        if (emission != null)
            SetEmission(material, emission);
        foreach (string property in Tints)
            if (material.HasProperty(property))
                material.SetColor(property, Color.white);
        foreach (string property in Smoothness)
            if (material.HasProperty(property))
                material.SetFloat(property, 0.1f);
        if (material.HasProperty("_Metallic"))
            material.SetFloat("_Metallic", 0f);
        material.enableInstancing = true;
    }

    /// <summary>Puts the palette in every base map slot the material's shader has.</summary>
    public static void SetPalette(Material material, Texture2D palette)
    {
        foreach (string property in BaseMaps)
            if (material.HasProperty(property))
                material.SetTexture(property, palette);
    }

    /// <summary>
    /// Turns emission on with <paramref name="emission"/> as the emission map, in the slots of the Built-in, URP and HDRP
    /// lit shaders (HDRP's emission is set to look the same whatever the camera's exposure). The emission colour is set
    /// to white times <see cref="GlowStrength"/> only while it is black, so a strength chosen by hand is kept.
    /// </summary>
    public static void SetEmission(Material material, Texture2D emission)
    {
        bool any = false;
        if (material.HasProperty(EmissionMap))
        {
            material.SetTexture(EmissionMap, emission);
            material.EnableKeyword("_EMISSION");
            if (material.HasProperty(EmissionColour) && material.GetColor(EmissionColour).maxColorComponent <= 0f)
                material.SetColor(EmissionColour, Color.white * GlowStrength);
            any = true;
        }
        if (material.HasProperty(EmissiveMap))
        {
            material.SetTexture(EmissiveMap, emission);
            material.EnableKeyword("_EMISSIVE_COLOR_MAP");
            if (material.HasProperty(EmissiveColour) && material.GetColor(EmissiveColour).maxColorComponent <= 0f)
            {
                material.SetColor(EmissiveColour, Color.white * GlowStrength);
                if (material.HasProperty("_EmissiveColorLDR"))
                    material.SetColor("_EmissiveColorLDR", Color.white);
                if (material.HasProperty("_EmissiveExposureWeight"))
                    material.SetFloat("_EmissiveExposureWeight", 0f);
            }
            any = true;
        }
        if (any)
            material.globalIlluminationFlags = BakedEmission;
    }
}
