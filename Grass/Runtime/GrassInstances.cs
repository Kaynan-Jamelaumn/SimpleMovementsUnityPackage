using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws a field on devices without compute shaders (WebGL 2, old phones): the CPU finds the cells in view, and every cell
/// is drawn as instances in the level of detail of its nearest tuft. The levels of detail, the thinning and the fading are
/// the same as on the graphics card (the vertex shader works them out per tuft); what a house hides is drawn anyway.
/// </summary>
internal sealed class GrassInstances
{
    /// <summary>Tufts of one draw call: what fits into the smallest graphics cards' buffers with room to spare.</summary>
    private const int BatchSize = 511;
    /// <summary>Pictures after which a cell nobody looked at is forgotten.</summary>
    private const int KeepFor = 600;

    private sealed class Batch
    {
        public Matrix4x4[] Matrices;
        public MaterialPropertyBlock Block;
    }

    private sealed class Cell
    {
        public Batch[] Batches;
        public int LastPicture;
    }

    private static readonly int
        TuftId = Shader.PropertyToID("_GrassTuft"), SwitchesId = Shader.PropertyToID("_GrassSwitches"), EndsId = Shader.PropertyToID("_GrassEnds"),
        ShadowEndsId = Shader.PropertyToID("_GrassShadowEnds");
    // A property block copies them; every array has the same length because the first one sent sets it for good.
    private static readonly Vector4[] tuftData = new Vector4[BatchSize];
    private static readonly List<int> old = new List<int>();

    private readonly Dictionary<int, Cell> cells = new Dictionary<int, Cell>();
    private int version = -1, cleaned;
    private Matrix4x4 placed;

    /// <summary>Draws the cells the view has just found.</summary>
    public void Draw(GrassView view, in GrassEye eye, int picture)
    {
        GrassFieldBuffers buffers = view.Buffers;
        if (version != buffers.Version || placed != view.ToWorld)
        {
            cells.Clear();
            version = buffers.Version;
            placed = view.ToWorld;
        }
        GrassCuller culler = buffers.Culler;
        for (int t = 0; t < buffers.Lods.Length; t++)
        {
            GrassLodProfile lods = buffers.Lods[t];
            if (lods == null) continue;
            GrassType type = view.Field.Data.Types[t];
            var rp = new RenderParams(type.Drawn) { camera = eye.Camera, layer = view.Field.gameObject.layer, receiveShadows = true };
            for (int i = culler.TypeFirstCell[t]; i < culler.TypeFirstCell[t + 1]; i++)
            {
                GrassCuller.Found found = culler.Cells[i];
                Cell cell = Get(view, found.Cell);
                cell.LastPicture = picture;
                rp.worldBounds = GrassView.ToWorldBounds(buffers.CellBounds(found.Cell), view.ToWorld);
                int lod = lods.Lod(found.Near, out _), shadowLod = GrassCuller.ShadowLod(lod, lods.LodCount);
                for (int b = 0, left = found.Count; left > 0 && b < cell.Batches.Length; b++, left -= BatchSize)
                {
                    Batch batch = cell.Batches[b];
                    MaterialPropertyBlock block = batch.Block;
                    block.SetVector(EndsId, new Vector4(lods.ThinStart, lods.MinDensity, lods.FadeStart, lods.FadeEnd));
                    block.SetVector(ShadowEndsId, new Vector4(lods.ShadowStart, lods.ShadowEnd, lods.LodCount, type.Solid ? 1f : 0f));
                    block.SetVector(GrassView.EyeId, eye.Position);
                    block.SetVector(GrassView.LensId, new Vector4(eye.Lens.Scale, eye.Lens.Constant, 0f, 0f));
                    block.SetVector(GrassView.WindId, buffers.Wind[t]);
                    block.SetVector(GrassView.WindLeanId, buffers.WindLean);
                    rp.matProps = block;
                    int count = Mathf.Min(left, batch.Matrices.Length);
                    if ((found.Flags & GrassCuller.InView) != 0)
                    {
                        rp.shadowCastingMode = ShadowCastingMode.Off;
                        Draw(rp, type, lods, lod, batch, count);
                    }
                    if ((found.Flags & GrassCuller.NearShadow) != 0)
                    {
                        rp.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                        Draw(rp, type, lods, shadowLod, batch, count);
                    }
                }
            }
        }
        if (picture - cleaned > KeepFor) Clean(picture);
    }

    private static void Draw(in RenderParams rp, GrassType type, GrassLodProfile lods, int lod, Batch batch, int count)
    {
        bool last = lod >= GrassMath.MaxLods - 1;
        batch.Block.SetVector(SwitchesId, new Vector4(last ? GrassMath.Never : lods.MorphStart[lod], last ? GrassMath.Never : lods.Switch[lod],
            type.Solid ? 1f : 0f, type.bladeWidth));
        Graphics.RenderMeshInstanced(rp, type.GetMesh(lod), 0, batch.Matrices, count);
    }

    private Cell Get(GrassView view, int index)
    {
        if (cells.TryGetValue(index, out Cell known)) return known;
        GrassFieldBuffers buffers = view.Buffers;
        GrassCell cell = buffers.CellList[index];
        uint[] packed = buffers.PackedOf(index, out int start);
        var made = new Cell { Batches = new Batch[(cell.count + BatchSize - 1) / BatchSize] };
        Matrix4x4 toWorld = view.ToWorld;
        float scale = view.Scale, turn = Mathf.Atan2(toWorld.m02, toWorld.m22);
        for (int b = 0; b < made.Batches.Length; b++)
        {
            int first = b * BatchSize, count = Mathf.Min(BatchSize, cell.count - first);
            var matrices = new Matrix4x4[count];
            for (int i = 0; i < count; i++)
            {
                GrassTuft tuft = GrassPacking.Unpack(packed, (start + first + i) * GrassPacking.Stride, cell);
                matrices[i] = Place(tuft, toWorld, scale, turn);
                tuftData[i] = new Vector4(tuft.R, tuft.G, tuft.B,
                    Mathf.Round(Mathf.Clamp01(tuft.Random) * 255f) + GrassMath.Rank(first + i, cell.count));
            }
            var block = new MaterialPropertyBlock();
            block.SetVectorArray(TuftId, tuftData);
            made.Batches[b] = new Batch { Matrices = matrices, Block = block };
        }
        return cells[index] = made;
    }

    /// <summary>A tuft's matrix: upright, its roots on the slope of the ground (as GrassGet in SimpleMovementsGrass.hlsl).</summary>
    private static Matrix4x4 Place(in GrassTuft tuft, in Matrix4x4 toWorld, float scale, float turn)
    {
        Vector3 root = toWorld.MultiplyPoint3x4(new Vector3(tuft.X, tuft.Y, tuft.Z));
        Vector3 up = toWorld.MultiplyVector(new Vector3(tuft.NormalX, Mathf.Sqrt(Mathf.Max(0f, 1f - tuft.NormalX * tuft.NormalX - tuft.NormalZ * tuft.NormalZ)), tuft.NormalZ)).normalized;
        float s = Mathf.Sin(tuft.Yaw + turn) * tuft.Width * scale, c = Mathf.Cos(tuft.Yaw + turn) * tuft.Width * scale, slope = 1f / Mathf.Max(up.y, 0.35f);
        var m = Matrix4x4.identity;
        m.m00 = c;
        m.m10 = -(c * up.x - s * up.z) * slope;
        m.m20 = -s;
        m.m11 = tuft.Height * scale;
        m.m02 = s;
        m.m12 = -(s * up.x + c * up.z) * slope;
        m.m22 = c;
        m.m03 = root.x;
        m.m13 = root.y;
        m.m23 = root.z;
        return m;
    }

    private void Clean(int picture)
    {
        cleaned = picture;
        old.Clear();
        foreach (KeyValuePair<int, Cell> entry in cells)
            if (picture - entry.Value.LastPicture > KeepFor) old.Add(entry.Key);
        foreach (int index in old) cells.Remove(index);
    }
}
