using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The leaves that fall from the trees near the player (<see cref="LeafFall"/>): more in a gust and when somebody hits a
/// tree. They have the colour of the tree at the place they come from, land on whatever is below, and fly up around feet
/// and wheels. Play Mode only; nothing is done while no tree is near. The player's Trees and Leaves setting makes them fewer
/// (Medium) or leaves them out (Low).
/// </summary>
internal static class TreeLeaves
{
    /// <summary>Most leaves at a time, in the air and on the ground.</summary>
    private const int Most = 600;
    /// <summary>
    /// Trees farther from the camera than this (metres) lose none: nobody would see them. Up to <see cref="AllUpTo"/> they
    /// lose all they should, from there on fewer and fewer.
    /// </summary>
    private const float Near = 32f, AllUpTo = 12f;
    /// <summary>Metres per second the wind carries a leaf along in a breeze.</summary>
    private const float WindSpeed = 1.3f;
    /// <summary>Seconds between two looks for the trees around.</summary>
    private const float LookEvery = 0.5f;
    private const int BatchSize = 200;

    private struct Tree
    {
        public TreeField Field;
        public int Spot;
        /// <summary>Leaves per second, of this one and all before it.</summary>
        public float Sum;
    }

    private static readonly int GiveId = Shader.PropertyToID("_TreeGive"), TintScaleId = Shader.PropertyToID("_TreeTintScale"),
        TintId = Shader.PropertyToID("_TreeTint"), LookId = Shader.PropertyToID("_TreeLook");
    private static readonly List<Tree> around = new List<Tree>();
    private static readonly List<int> near = new List<int>();
    private static readonly RaycastHit[] hits = new RaycastHit[8];
    private static readonly Matrix4x4[] matrices = new Matrix4x4[BatchSize];
    // Always the same length: the first one a property block gets sets it for good.
    private static readonly Vector4[] tints = new Vector4[BatchSize], looks = new Vector4[BatchSize];
    private static readonly Dictionary<Component, Vector3> bodies = new Dictionary<Component, Vector3>(ReferenceComparer<Component>.Instance);
    private static readonly Dictionary<Component, Vector3> bodiesBefore = new Dictionary<Component, Vector3>(ReferenceComparer<Component>.Instance);
    private static readonly LeafFall.Ground ground = Ground;

    private static LeafFall fall;
    private static Mesh mesh;
    private static Material material, materialOf;
    private static MaterialPropertyBlock block;
    private static Vector3 eye;
    private static uint random = 7;
    private static int frame = -1;
    private static float nextLook, due;

    /// <summary>How many leaves the player's graphics settings want to see, 0-1.</summary>
    private static float Share => SettingsMath.FallingLeaves(GameSettings.LeafQuality);

    /// <summary>Forgets every leaf and gives the memory back.</summary>
    internal static void Release()
    {
        fall?.Clear();
        around.Clear();
        bodies.Clear();
        bodiesBefore.Clear();
        GrassType.Discard(mesh);
        GrassType.Discard(material);
        mesh = null;
        material = materialOf = null;
        frame = -1;
        nextLook = due = 0f;
    }

    /// <summary>Moves them on, once a frame, before anything is drawn.</summary>
    internal static void Step(List<Camera> cameras)
    {
        if (!Application.isPlaying || frame == Time.frameCount) return;
        float share = Share;
        if (share <= 0f)
        {
            if (frame >= 0) Release();
            return;
        }
        Camera cam = GrassTreading.GameCamera(cameras);
        if (cam == null) return;
        frame = Time.frameCount;
        eye = cam.transform.position;
        float seconds = Time.deltaTime;
        if (!(seconds > 0f)) return;
        if (Time.time >= nextLook || nextLook > Time.time + LookEvery) FindTrees();

        ref readonly TreeBreeze breeze = ref TreeWind.Breeze;
        if (around.Count > 0)
        {
            // A share of those that are due does not come where the wind is weak just now.
            float all = around[around.Count - 1].Sum, windy = 0.3f + 0.7f * Mathf.Min(3f, breeze.Strength), gusty = 1f + breeze.Gusty;
            due = Mathf.Min(due + all * share * windy * gusty * Mathf.Min(seconds, 0.1f), 20f);
            for (; due >= 1f; due--)
            {
                Tree tree = Pick(all * GrassScatter.Next(ref random));
                if (!IsThere(tree.Field, tree.Spot)) continue;
                TreeCuller.Spot at = tree.Field.Stand.Culler.Spots[tree.Spot];
                float gust = breeze.Strength > 0f ? breeze.Gust(at.X, at.Z) / (breeze.Strength * gusty) : 1f;
                if (GrassScatter.Next(ref random) < gust) Drop(tree.Field, tree.Spot, Vector3.zero);
            }
        }
        if (fall == null || fall.Count == 0) return;
        Stir(seconds);
        fall.Step(seconds, breeze, WindSpeed, ground);
    }

    // ================================================================== where they come from

    private static void FindTrees()
    {
        nextLook = Time.time + LookEvery;
        around.Clear();
        float sum = 0f;
        foreach (TreeField field in TreeRenderer.Fields)
        {
            if (field == null || !field.FallingLeaves || field.Stand == null || field.Data == null) continue;
            TreeCuller.Spot[] spots = field.Stand.Culler.Spots;
            near.Clear();
            field.Stand.Culler.Near(eye.x, eye.z, Near, near);
            foreach (int i in near)
            {
                float x = spots[i].X - eye.x, z = spots[i].Z - eye.z, away = Mathf.Sqrt(x * x + z * z);
                TreeKind kind = spots[i].Kind < field.Data.Kinds.Count ? field.Data.Kinds[spots[i].Kind] : null;
                if (kind == null || !(kind.leavesPerMinute > 0f) || kind.LeafPoints.Count == 0) continue;
                sum += kind.leavesPerMinute * (1f / 60f) * Mathf.Clamp01(1f - 0.85f * (away - AllUpTo) / (Near - AllUpTo));
                around.Add(new Tree { Field = field, Spot = i, Sum = sum });
            }
        }
    }

    private static Tree Pick(float at)
    {
        int low = 0, high = around.Count - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (around[middle].Sum > at) high = middle;
            else low = middle + 1;
        }
        return around[low];
    }

    /// <summary>Is it still there since the last look?</summary>
    private static bool IsThere(TreeField field, int spot) =>
        field != null && field.Stand != null && field.Data != null && spot < field.Stand.Culler.Spots.Length && field.Stand.Culler.Spots[spot].Size > 0f &&
        field.Stand.Culler.Spots[spot].Kind < field.Data.Kinds.Count;

    private static void Drop(TreeField field, int spot, Vector3 speed)
    {
        TreeStand stand = field.Stand;
        TreeKind kind = field.Data.Kinds[stand.Culler.Spots[spot].Kind];
        if (kind == null || kind.LeafPoints.Count == 0) return;
        TreeStand.Placed tree = stand.Trees[spot];
        TreeKind.LeafPoint leaf = kind.LeafPoints[Mathf.Min(kind.LeafPoints.Count - 1, (int)(GrassScatter.Next(ref random) * kind.LeafPoints.Count))];
        Vector4 p = leaf.position;
        p.w = 1f;

        // The colour of the tree there, painted like the tree (TreePaint in SimpleMovementsTree.hlsl).
        Color colour = kind.LeafColour(leaf).linear;
        float much = (tree.Tint >> 24) / 255f;
        if (much > 0f)
        {
            Color paint = ((Color)new Color32((byte)tree.Tint, (byte)(tree.Tint >> 8), (byte)(tree.Tint >> 16), 255)).linear;
            float light = Mathf.Min(1.5f, (colour.r * 0.2126f + colour.g * 0.7152f + colour.b * 0.0722f) * kind.TintScale);
            colour = Color.Lerp(colour, paint * light, much);
        }
        colour = colour.gamma;
        MaterialFrom(leaf.material < kind.materials.Length ? kind.materials[leaf.material] : null);
        fall ??= new LeafFall(Most);
        fall.Drop(Vector4.Dot(tree.X, p), Vector4.Dot(tree.Y, p) - 0.05f, Vector4.Dot(tree.Z, p), PlacedTree.Colour(colour.r, colour.g, colour.b, 1f), kind.leafSize, kind.leafLong,
            speed.x, speed.y, speed.z);
    }

    /// <summary>Somebody hit a tree: some leaves come down at once.</summary>
    internal static void Burst(TreeField field, int tree, float strength)
    {
        if (!Application.isPlaying || field.Stand == null || frame < 0) return;
        int spot = field.Stand.SpotOf(tree);
        if (spot < 0 || !IsThere(field, spot)) return;
        TreeCuller.Spot at = field.Stand.Culler.Spots[spot];
        TreeKind kind = field.Data.Kinds[at.Kind];
        if (kind == null || !(kind.leavesPerMinute > 0f) || (new Vector2(at.X, at.Z) - new Vector2(eye.x, eye.z)).sqrMagnitude > 4f * Near * Near) return;
        for (int i = Mathf.RoundToInt(18f * Mathf.Clamp01(strength) * Share); i > 0; i--)
            Drop(field, spot, new Vector3(GrassScatter.Next(ref random) - 0.5f, -GrassScatter.Next(ref random), GrassScatter.Next(ref random) - 0.5f) * 1.6f);
    }

    // ================================================================== the ground, and who runs over it

    private static bool Ground(float x, float y, float z, out float height, out float upX, out float upY, out float upZ)
    {
        height = upX = upZ = 0f;
        upY = 1f;
        int count = Physics.RaycastNonAlloc(new Vector3(x, y, z), Vector3.down, hits, 60f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool any = false;
        for (int i = 0; i < count; i++)
        {
            // The colliders of a tree are around its leaves, not under them. Leaves do not lie on people, either.
            if (any && hits[i].point.y <= height || hits[i].collider is CharacterController || TreeField.TryFind(hits[i].collider, out _, out _)) continue;
            any = true;
            height = hits[i].point.y;
            upX = hits[i].normal.x;
            upY = hits[i].normal.y;
            upZ = hits[i].normal.z;
        }
        return any;
    }

    private static void Stir(float seconds)
    {
        bodiesBefore.Clear();
        foreach (KeyValuePair<Component, Vector3> body in bodies) bodiesBefore[body.Key] = body.Value;
        bodies.Clear();
        IReadOnlyList<CombatEntity> entities = CombatEntity.All;
        for (int i = 0; i < entities.Count; i++)
            if (entities[i] != null) Stir(entities[i], entities[i].BasePosition, entities[i].Radius + 0.35f, seconds);
        List<GrassBender> benders = GrassBender.All;
        for (int i = 0; i < benders.Count; i++)
            if (benders[i] != null) Stir(benders[i], benders[i].transform.position + Vector3.up * benders[i].bottom, benders[i].radius + 0.5f, seconds);
    }

    private static void Stir(Component body, Vector3 feet, float radius, float seconds)
    {
        float x = feet.x - eye.x, z = feet.z - eye.z;
        if (x * x + z * z > Near * Near) return;
        bodies[body] = feet;
        if (!bodiesBefore.TryGetValue(body, out Vector3 before)) return;
        Vector3 speed = (feet - before) / seconds;
        if (speed.sqrMagnitude < 60f * 60f) fall.Stir(feet.x, feet.y, feet.z, radius, speed.x, speed.z);
    }

    // ================================================================== drawing

    /// <summary>
    /// The leaves' material: a copy of a tree's own (so a build has exactly the shader it needs) without its textures; every
    /// leaf brings its colour.
    /// </summary>
    private static void MaterialFrom(Material original)
    {
        if (material != null && materialOf != null || original == null) return;
        GrassType.Discard(material);
        materialOf = original;
        material = new Material(original) { name = "Falling Leaves", hideFlags = HideFlags.HideAndDontSave, enableInstancing = true };
        foreach (string texture in new[] { "_BaseMap", "_BumpMap", "_EmissionMap" })
            if (material.HasProperty(texture)) material.SetTexture(texture, null);
        material.SetColor("_BaseColor", Color.white);
        material.SetColor("_EmissionColor", Color.black);
        material.SetFloat("_Cull", (float)CullMode.Off);
        material.SetFloat("_FlipBack", 1f);
        material.SetFloat("_Variation", 0f);
    }

    internal static void Draw(Camera cam)
    {
        if (fall == null || fall.Count == 0 || material == null || frame < 0 || cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView) return;
        if (mesh == null) mesh = Make();
        block ??= new MaterialPropertyBlock();
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        for (int first = 0; first < fall.Count; first += BatchSize)
        {
            int count = Mathf.Min(BatchSize, fall.Count - first);
            var bounds = new Bounds();
            for (int i = 0; i < count; i++)
            {
                LeafFall.Leaf leaf = fall.Leaves[first + i];
                var at = new Vector3(leaf.X, leaf.Y, leaf.Z);
                Quaternion turn = Quaternion.AngleAxis(leaf.Turn * Mathf.Rad2Deg, Vector3.up);
                turn = leaf.Lies ? Quaternion.FromToRotation(Vector3.up, new Vector3(leaf.UpX, leaf.UpY, leaf.UpZ)) * turn : turn * Quaternion.AngleAxis(leaf.Tip * Mathf.Rad2Deg, Vector3.forward);
                float size = leaf.Size * leaf.Shown;
                matrices[i] = Matrix4x4.TRS(at, turn, new Vector3(size, size, size * leaf.Long));
                Color paint = new Color32((byte)leaf.Colour, (byte)(leaf.Colour >> 8), (byte)(leaf.Colour >> 16), 255);
                tints[i] = linear ? paint.linear : paint;
                looks[i] = new Vector4(1f, 0.5f, 0f, 1f);
                if (i == 0) bounds = new Bounds(at, Vector3.one);
                else bounds.Encapsulate(at);
            }
            bounds.Expand(2f);
            block.SetVectorArray(TintId, tints);
            block.SetVectorArray(LookId, looks);
            block.SetVector(GiveId, Vector4.zero);
            block.SetFloat(TintScaleId, 1f);
            var rp = new RenderParams(material) { camera = cam, matProps = block, worldBounds = bounds, receiveShadows = true, shadowCastingMode = ShadowCastingMode.Off };
            Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, count);
        }
    }

    /// <summary>A leaf one metre long and wide: folded a little along its middle, pointed at both ends.</summary>
    private static Mesh Make()
    {
        var points = new[]
        {
            new Vector3(0f, 0f, -0.5f), new Vector3(0f, 0f, -0.12f), new Vector3(0f, 0f, 0.2f), new Vector3(0f, 0.02f, 0.5f),
            new Vector3(-0.5f, 0.14f, -0.1f), new Vector3(-0.34f, 0.1f, 0.22f), new Vector3(0.5f, 0.14f, -0.1f), new Vector3(0.34f, 0.1f, 0.22f)
        };
        var normals = new Vector3[points.Length];
        var tangents = new Vector4[points.Length];
        var uvs = new Vector2[points.Length];
        var wind = new Vector4[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            normals[i] = new Vector3(-points[i].x * 0.6f, 1f, 0f).normalized;
            tangents[i] = new Vector4(1f, 0f, 0f, 1f);
            uvs[i] = new Vector2(points[i].x + 0.5f, points[i].z + 0.5f);
            wind[i] = new Vector4(1f, 0f, 0f, 0f); // a leaf, not wood
        }
        var made = new Mesh { name = "Falling Leaf", hideFlags = HideFlags.HideAndDontSave, vertices = points, normals = normals, tangents = tangents, uv = uvs };
        var plain = new Color32[points.Length];
        for (int i = 0; i < plain.Length; i++) plain[i] = new Color32(TreeTint.None, TreeTint.None, TreeTint.None, 255);
        made.colors32 = plain;
        made.SetUVs(1, wind);
        made.triangles = new[] { 0, 4, 1, 4, 5, 1, 1, 5, 2, 5, 3, 2, 0, 1, 6, 6, 1, 7, 1, 2, 7, 7, 2, 3 };
        made.UploadMeshData(true);
        return made;
    }
}
