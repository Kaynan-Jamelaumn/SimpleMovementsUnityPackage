using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// One field as one camera sees it. Every picture: finds the trees in view (<see cref="TreeCuller"/>), has the graphics card
/// leave out the hidden ones (SimpleMovementsTreeCull.compute) and draws what is left, with one draw call per kind, level
/// of detail and material, and the same again for the shadows.
/// </summary>
internal sealed class TreeFieldView : IDisposable
{
    /// <summary>TreePicked in SimpleMovementsTreeCommon.hlsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Picked
    {
        public uint Tree;
        public float Fade;
        public uint List;
        public float Shake;
        public const int Bytes = 16;
    }

    /// <summary>TreeList in SimpleMovementsTreeCommon.hlsl.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ListData
    {
        public uint Start, Args, Parts, Unused;
        public Vector4 Centre, Extents;
        public const int Bytes = 48;
    }

    private struct Used
    {
        /// <summary>Its number in the culler's lists, and where it starts.</summary>
        public int List, Start, Args;
    }

    /// <summary>Numbers of a draw call: index count, instance count, first index, base vertex, first instance.</summary>
    private const int ArgsPerDraw = 5;

    /// <summary>A plain buffer wherever there is such a thing: Direct3D 11 takes the numbers of a draw call from no structured one.</summary>
    private static readonly GraphicsBuffer.Target ArgsTarget = SystemInfo.graphicsDeviceType switch
    {
        GraphicsDeviceType.WebGPU => GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
        GraphicsDeviceType.OpenGLES3 => GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
        GraphicsDeviceType.OpenGLCore => GraphicsBuffer.Target.IndirectArguments | GraphicsBuffer.Target.Structured,
        _ => GraphicsBuffer.Target.IndirectArguments
    };

    private static readonly int
        TreesId = Shader.PropertyToID("_Trees"), PickedId = Shader.PropertyToID("_TreePicked"), ListsId = Shader.PropertyToID("_TreeLists"),
        DrawnId = Shader.PropertyToID("_TreeDrawn"), ArgsId = Shader.PropertyToID("_TreeArgs"), CountId = Shader.PropertyToID("_TreeCount"),
        ListStartId = Shader.PropertyToID("_TreeListStart"), GiveId = Shader.PropertyToID("_TreeGive"), StyleId = Shader.PropertyToID("_TreeStyle"), TintScaleId = Shader.PropertyToID("_TreeTintScale"),
        TintId = Shader.PropertyToID("_TreeTint"), LookId = Shader.PropertyToID("_TreeLook");

    // Only used while a view is being prepared: shared by all.
    private static Picked[] pickedData = Array.Empty<Picked>();
    private static ListData[] listData = Array.Empty<ListData>();
    private static uint[] argData = Array.Empty<uint>();

    private readonly TreeField grove; // not "field": inside a property that is a word of C# 14's own
    private readonly TreeStand stand;
    private GraphicsBuffer picked, lists, drawn, args;
    private Used[] used = Array.Empty<Used>();
    private MaterialPropertyBlock[] blocks = Array.Empty<MaterialPropertyBlock>();
    private int usedCount, viewLists, draws;

    public TreeFieldView(TreeField grove)
    {
        this.grove = grove;
        stand = grove.Stand;
    }

    public TreeField Field => grove;
    public TreeStand Stand => stand;
    /// <summary>Of the last picture: trees the CPU found in the view, and the draw calls' numbers on the graphics card.</summary>
    public int Found { get; private set; }
    /// <summary>What they would take with the models they were made from.</summary>
    public long OriginalTriangles { get; private set; }
    public GraphicsBuffer Args => args;

    /// <summary>
    /// Finds the trees a camera may see. <paramref name="sun"/>: which way its light goes; zero: there are no shadows.
    /// False when there is nothing to draw.
    /// </summary>
    public bool Find(in GrassEye eye, Vector3 sun)
    {
        TreeCuller culler = stand.Culler;
        for (int i = 0; i < 6; i++)
        {
            Vector3 n = eye.Planes[i].normal;
            culler.SetPlane(i, n.x, n.y, n.z, eye.Planes[i].distance);
        }
        float quality = Mathf.Max(0.01f, eye.Quality), casts = grove.Shadows ? eye.ShadowDistance : 0f;
        // The player's Trees and Leaves setting: simpler shapes take over nearer, and shadows end nearer.
        float simpler = Application.isPlaying ? SettingsMath.TreeDetail(GameSettings.LeafQuality) : 1f;
        float dark = Application.isPlaying ? SettingsMath.TreeShadows(GameSettings.LeafQuality) : 1f;
        // The way from the top of the tallest tree to flat ground, a little more for the hill behind it.
        float fall = sun == Vector3.zero || casts <= 0f ? 0f : Mathf.Min(1.3f * stand.Tallest / Mathf.Max(0.08f, -sun.y), casts * 1.5f);
        culler.SetEye(eye.Position.x, eye.Position.y, eye.Position.z, eye.Lens, sun.x, sun.y, sun.z, fall);
        for (int k = 0; k < culler.Kinds.Length; k++)
        {
            TreeKind kind = grove.Data.Kinds[k];
            if (kind == null || !kind.Ready)
            {
                culler.Kinds[k] = null;
                continue;
            }
            kind.SetLods(culler.Kinds[k] ??= new TreeLods(), grove.Detail * quality * simpler, Mathf.Min(kind.maxDistance * grove.Distance * quality, eye.Far),
                Mathf.Min(kind.shadowDistance * quality * dark, casts));
        }
        culler.Look();
        Found = culler.InView;
        return culler.InView + culler.InShadows > 0;
    }

    // ================================================================== lists on the graphics card

    /// <summary>
    /// Adds the graphics card's look at those trees to <paramref name="cmd"/> (<paramref name="hides"/>: is anything known
    /// to look for) and hands the draw calls to Unity. Right after <see cref="Find"/>.
    /// </summary>
    public void Draw(CommandBuffer cmd, in GrassEye eye, ComputeShader shader, int kernel, bool hides)
    {
        int count = Collect(hides, out int inView);
        hides &= inView > 0;
        picked = Fit(picked, count, Picked.Bytes, GraphicsBuffer.Target.Structured);
        args = Fit(args, draws * ArgsPerDraw, sizeof(uint), ArgsTarget);
        // Through the command buffer: in order with the pictures before this one.
        cmd.SetBufferData(picked, pickedData, 0, 0, count);
        cmd.SetBufferData(args, argData, 0, 0, draws * ArgsPerDraw);
        if (hides)
        {
            lists = Fit(lists, viewLists, ListData.Bytes, GraphicsBuffer.Target.Structured);
            drawn = Fit(drawn, inView, Picked.Bytes, GraphicsBuffer.Target.Structured);
            cmd.SetBufferData(lists, listData, 0, 0, viewLists);
            cmd.SetComputeBufferParam(shader, kernel, TreesId, stand.Buffer);
            cmd.SetComputeBufferParam(shader, kernel, PickedId, picked);
            cmd.SetComputeBufferParam(shader, kernel, ListsId, lists);
            cmd.SetComputeBufferParam(shader, kernel, DrawnId, drawn);
            cmd.SetComputeBufferParam(shader, kernel, ArgsId, args);
            const int most = 65535 * 64; // trees of one dispatch
            for (int first = 0; first < inView; first += most)
            {
                cmd.SetComputeVectorParam(shader, CountId, new Vector4(inView, first, 0f, 0f));
                cmd.DispatchCompute(shader, kernel, (Mathf.Min(most, inView - first) + 63) / 64, 1, 1);
            }
        }

        for (int u = 0; u < usedCount; u++)
        {
            bool view = u < viewLists;
            TreeKind kind = Prepare(used[u].List, view, eye, out RenderParams rp, out int level, out bool fading);
            MaterialPropertyBlock block = Block(u);
            block.SetBuffer(TreesId, stand.Buffer);
            block.SetBuffer(DrawnId, view && hides ? drawn : picked);
            block.SetFloat(ListStartId, used[u].Start);
            SetKind(block, kind);
            rp.matProps = block;
            int[] counts = kind.GetLevel(level).counts;
            for (int p = 0; p < counts.Length; p++)
            {
                Material material = p < kind.materials.Length ? TreeKind.Drawn(kind.materials[p], fading) : null;
                if (counts[p] == 0 || material == null) continue;
                rp.material = material;
                Graphics.RenderMeshIndirect(rp, kind.GetMesh(level), args, 1, used[u].Args + p);
            }
        }
    }

    /// <summary>Puts the culler's lists into one array: those in view first, then those for shadows. Returns how many trees.</summary>
    private int Collect(bool hides, out int inView)
    {
        TreeCuller culler = stand.Culler;
        int most = culler.InView * 2 + culler.InShadows, n = 0;
        if (pickedData.Length < most) pickedData = new Picked[most + most / 4];
        usedCount = viewLists = draws = inView = 0;
        OriginalTriangles = 0;
        for (int shadows = 0; shadows < 2; shadows++)
        {
            for (int l = 0; l < culler.Lists.Length; l++)
            {
                TreeCuller.List list = culler.Lists[l];
                if (list.Count == 0 || l % TreeCuller.ListsPerKind >= TreeCuller.Shadows != (shadows == 1)) continue;
                TreeKind kind = grove.Data.Kinds[l / TreeCuller.ListsPerKind];
                TreeKind.Level level = kind.GetLevel(l % TreeLods.Most);
                if (usedCount == used.Length) Array.Resize(ref used, used.Length + 16);
                if (listData.Length < usedCount + 1) Array.Resize(ref listData, listData.Length + 32);
                if (argData.Length < (draws + level.counts.Length) * ArgsPerDraw) Array.Resize(ref argData, argData.Length * 2 + level.counts.Length * ArgsPerDraw);
                used[usedCount] = new Used { List = l, Start = n, Args = draws };
                Vector3 centre = kind.Bounds.center, extents = kind.Bounds.extents;
                listData[usedCount] = new ListData
                {
                    Start = (uint)n, Args = (uint)draws, Parts = (uint)level.counts.Length,
                    Centre = new Vector4(centre.x, centre.y, centre.z, TreeWind.Breeze.Reach(kind.Give, kind.Height, 1f)), Extents = extents
                };
                for (int p = 0, first = 0; p < level.counts.Length; first += level.counts[p++], draws++)
                {
                    int at = draws * ArgsPerDraw;
                    argData[at] = (uint)level.counts[p];
                    // The look for hidden trees counts for itself.
                    argData[at + 1] = hides && shadows == 0 ? 0u : (uint)list.Count;
                    argData[at + 2] = (uint)first;
                    argData[at + 3] = argData[at + 4] = 0;
                }
                for (int i = 0; i < list.Count; i++)
                {
                    TreeCuller.Seen seen = list.Items[i];
                    if (shadows == 0 && seen.Fade > 0f) OriginalTriangles += kind.SourceTriangles; // the other half of one that fades is the same tree
                    pickedData[n++] = new Picked { Tree = (uint)seen.Spot, Fade = seen.Fade, List = (uint)usedCount, Shake = stand.ShakeOf(seen.Spot) };
                }
                usedCount++;
            }
            if (shadows > 0) continue;
            viewLists = usedCount;
            inView = n;
        }
        return n;
    }

    /// <summary>How a list is drawn.</summary>
    private TreeKind Prepare(int number, bool view, in GrassEye eye, out RenderParams rp, out int level, out bool fading)
    {
        TreeCuller.List list = stand.Culler.Lists[number];
        TreeKind kind = grove.Data.Kinds[number / TreeCuller.ListsPerKind];
        int form = number % TreeCuller.ListsPerKind;
        level = form % TreeLods.Most;
        fading = form >= TreeCuller.Fading && form < TreeCuller.Shadows;
        var bounds = new Bounds();
        bounds.SetMinMax(new Vector3(list.MinX, list.MinY, list.MinZ), new Vector3(list.MaxX, list.MaxY, list.MaxZ));
        rp = new RenderParams(null)
        {
            camera = eye.Camera, layer = grove.gameObject.layer, receiveShadows = true, worldBounds = bounds,
            shadowCastingMode = view ? ShadowCastingMode.Off : ShadowCastingMode.ShadowsOnly
        };
        return kind;
    }

    private MaterialPropertyBlock Block(int u)
    {
        if (blocks.Length <= u) Array.Resize(ref blocks, u + 8);
        return blocks[u] ??= new MaterialPropertyBlock();
    }

    private static void SetKind(MaterialPropertyBlock block, TreeKind kind)
    {
        TreeBreeze.Give give = kind.Give;
        block.SetVector(GiveId, new Vector4(give.Bend, give.Sway, give.Flutter, give.FlutterSpeed));
        block.SetFloat(StyleId, (float)give.Movement);
        block.SetFloat(TintScaleId, kind.TintScale);
    }

    private static GraphicsBuffer Fit(GraphicsBuffer buffer, int count, int stride, GraphicsBuffer.Target target)
    {
        count = Math.Max(1, count);
        if (buffer != null && buffer.IsValid() && buffer.count >= count) return buffer;
        buffer?.Dispose();
        return new GraphicsBuffer(target, count + count / 4, stride);
    }

    // ================================================================== instances from the CPU

    /// <summary>Trees of one draw call: what fits into the smallest graphics cards' buffers with room to spare.</summary>
    private const int BatchSize = 255;
    private static readonly Matrix4x4[] matrices = new Matrix4x4[BatchSize];
    // Always the same length: the first one a property block gets sets it for good.
    private static readonly Vector4[] tints = new Vector4[BatchSize], looks = new Vector4[BatchSize];

    /// <summary>
    /// Draws the trees found on a device without compute shaders (WebGL 2, old phones): the same lists, sent anew for every
    /// picture. What a house hides is drawn anyway.
    /// </summary>
    public void DrawInstances(in GrassEye eye)
    {
        TreeCuller culler = stand.Culler;
        for (int l = 0; l < culler.Lists.Length; l++)
        {
            TreeCuller.List list = culler.Lists[l];
            if (list.Count == 0) continue;
            TreeKind kind = Prepare(l, l % TreeCuller.ListsPerKind < TreeCuller.Shadows, eye, out RenderParams rp, out int level, out bool fading);
            int[] counts = kind.GetLevel(level).counts;
            for (int first = 0; first < list.Count; first += BatchSize)
            {
                int count = Mathf.Min(BatchSize, list.Count - first);
                for (int i = 0; i < count; i++)
                {
                    TreeCuller.Seen seen = list.Items[first + i];
                    TreeStand.Placed tree = stand.Trees[seen.Spot];
                    Matrix4x4 m = Matrix4x4.identity;
                    m.SetRow(0, tree.X);
                    m.SetRow(1, tree.Y);
                    m.SetRow(2, tree.Z);
                    matrices[i] = m;
                    Color paint = new Color32((byte)tree.Tint, (byte)(tree.Tint >> 8), (byte)(tree.Tint >> 16), (byte)(tree.Tint >> 24));
                    tints[i] = QualitySettings.activeColorSpace == ColorSpace.Linear ? paint.linear : paint;
                    looks[i] = new Vector4(seen.Fade, tree.Random, stand.ShakeOf(seen.Spot), tree.Size);
                }
                MaterialPropertyBlock block = Block(0);
                block.SetVectorArray(TintId, tints);
                block.SetVectorArray(LookId, looks);
                SetKind(block, kind);
                rp.matProps = block;
                for (int p = 0; p < counts.Length; p++)
                {
                    Material material = p < kind.materials.Length ? TreeKind.Drawn(kind.materials[p], fading) : null;
                    if (counts[p] == 0 || material == null) continue;
                    rp.material = material;
                    Graphics.RenderMeshInstanced(rp, kind.GetMesh(level), p, matrices, count);
                }
            }
        }
    }

    // ================================================================== numbers

    /// <summary>Adds up the draw calls' numbers, back from the graphics card. As of the last picture.</summary>
    public void Count(NativeArray<uint> numbers, ref TreeRenderer.Numbers to)
    {
        for (int u = 0; u < usedCount; u++)
        {
            int number = used[u].List;
            TreeKind kind = grove != null && grove.Data != null ? grove.Data.Kinds[number / TreeCuller.ListsPerKind] : null;
            if (kind == null || (used[u].Args + 1) * ArgsPerDraw > numbers.Length) continue;
            long trees = numbers[used[u].Args * ArgsPerDraw + 1], triangles = trees * kind.GetLevel(number % TreeLods.Most).TriangleCount;
            if (u < viewLists)
            {
                to.Triangles += triangles;
                to.Drawn += (int)trees;
                to.DrawCalls += kind.GetLevel(number % TreeLods.Most).counts.Length;
            }
            else
            {
                to.ShadowTriangles += triangles;
                to.Shadows += (int)trees;
            }
        }
    }

    public void Dispose()
    {
        picked?.Dispose();
        lists?.Dispose();
        drawn?.Dispose();
        args?.Dispose();
        picked = lists = drawn = args = null;
    }
}
