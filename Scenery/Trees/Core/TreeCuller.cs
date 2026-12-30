using System;
using System.Collections.Generic;

/// <summary>When a kind of tree changes to its next level of detail, and where it ends, for one camera.</summary>
public sealed class TreeLods
{
    public const int Most = 5;

    public int Levels;
    /// <summary>Effective metres for a tree of size 1 at which level i starts to fade into the next, and has.</summary>
    public readonly float[] From = new float[Most], To = new float[Most];
    /// <summary>Metres at which trees start to fade away, and are gone.</summary>
    public float FadeFrom, End;
    /// <summary>Metres up to which they cast shadows (0: none).</summary>
    public float Shadow;

    /// <summary>Share of its distance over which one level fades into the next.</summary>
    public const float Fade = 0.1f;

    /// <param name="handOver">Where each of the <paramref name="levels"/> hands over (see <see cref="TreeLevel.HandOver"/>).</param>
    /// <param name="detail">1: as made; 2: keeps detail twice as far.</param>
    public void Set(float[] handOver, int levels, float detail, float distance, float shadow)
    {
        Levels = Math.Min(Most, levels);
        detail = GrassMath.Clamp(detail, 0.01f, 100f, 1f);
        for (int l = 0; l < Most; l++)
        {
            float at = l < Levels - 1 ? handOver[l] * detail : GrassMath.Never;
            From[l] = at;
            To[l] = at >= GrassMath.Never ? at : at * (1f + Fade);
        }
        End = Math.Max(0f, distance);
        FadeFrom = End * 0.92f;
        Shadow = Math.Min(shadow, End);
    }
}

/// <summary>
/// Finds the trees a camera sees and how detailed each has to be. Trees stand in squares of 32 m, so that most of a forest
/// is left out without looking at single trees. Shadows are looked for with the way they fall: a tree behind the camera
/// whose shadow lies in the picture is found, one whose shadow falls elsewhere is not.
/// Pure C# (no UnityEngine types), unit-tested outside Unity (see TreeCullerTests).
/// </summary>
public sealed class TreeCuller
{
    public const float CellSize = 32f;
    /// <summary>Per kind: a list per level of trees as they are, one per level of trees that fade, one per level for the shadows.</summary>
    public const int ListsPerKind = 3 * TreeLods.Most;
    public const int Fading = TreeLods.Most, Shadows = 2 * TreeLods.Most;

    /// <summary>A tree as the culling sees it: a ball around it that the wind does not take it out of.</summary>
    public struct Spot
    {
        public float X, Y, Z, Radius;
        /// <summary>Factor on the size of its kind.</summary>
        public float Size;
        public int Kind;
        /// <summary>Its number in the field.</summary>
        public int Tree;
    }

    /// <summary>A tree that is drawn. The number is that of its <see cref="Spots"/>.</summary>
    public struct Seen
    {
        public int Spot;
        /// <summary>
        /// 1: all of it. From 0 to 1: this share of its pixels. From -1 to 0: the pixels that are left out where another
        /// level of it is drawn with the same number above 0 (the way Unity's LOD Groups count, too).
        /// </summary>
        public float Fade;
    }

    public sealed class List
    {
        public Seen[] Items = Array.Empty<Seen>();
        public int Count;
        /// <summary>The box around the balls of its trees.</summary>
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

        internal void Clear()
        {
            Count = 0;
            MinX = MinY = MinZ = float.PositiveInfinity;
            MaxX = MaxY = MaxZ = float.NegativeInfinity;
        }

        internal void Add(int spot, in Spot s, float fade)
        {
            if (Count == Items.Length) Array.Resize(ref Items, Math.Max(16, Count * 2));
            Items[Count++] = new Seen { Spot = spot, Fade = fade };
            MinX = Math.Min(MinX, s.X - s.Radius);
            MinY = Math.Min(MinY, s.Y - s.Radius);
            MinZ = Math.Min(MinZ, s.Z - s.Radius);
            MaxX = Math.Max(MaxX, s.X + s.Radius);
            MaxY = Math.Max(MaxY, s.Y + s.Radius);
            MaxZ = Math.Max(MaxZ, s.Z + s.Radius);
        }
    }

    /// <summary>The trees of one square: so many spots from the first one on, and the box around their balls.</summary>
    public struct Cell
    {
        public int First, Count;
        public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
    }

    private Cell[] cells = Array.Empty<Cell>();
    private int cellCount;
    private readonly float[] planes = new float[24];
    private float eyeX, eyeY, eyeZ;
    private GrassLens lens;
    private bool shadows;
    private float fallX, fallY, fallZ;

    /// <summary>All trees, those of one square after the other (see <see cref="SetTrees(Spot[],Cell[],int,int)"/> about room between them).</summary>
    public Spot[] Spots { get; private set; } = Array.Empty<Spot>();
    /// <summary>One per kind; null: not drawn.</summary>
    public TreeLods[] Kinds { get; private set; } = Array.Empty<TreeLods>();
    /// <summary><see cref="ListsPerKind"/> per kind.</summary>
    public List[] Lists { get; private set; } = Array.Empty<List>();
    /// <summary>Trees of the last look that are in the picture, and that are drawn into the shadow maps.</summary>
    public int InView { get; private set; }
    public int InShadows { get; private set; }

    /// <summary>Takes over all trees of a field (sorts them by squares) with so many kinds.</summary>
    public void SetTrees(List<Spot> trees, int kinds)
    {
        Sort(trees, out Spot[] spots, out Cell[] squares);
        SetTrees(spots, squares, squares.Length, kinds);
    }

    /// <summary>
    /// Takes over trees that are sorted already. Only the spots of the first <paramref name="count"/> squares are ever looked
    /// at: between them there may be room for others.
    /// </summary>
    public void SetTrees(Spot[] spots, Cell[] squares, int count, int kinds)
    {
        Spots = spots;
        cells = squares;
        cellCount = count;
        if (Kinds.Length != kinds) Kinds = new TreeLods[kinds];
        if (Lists.Length == kinds * ListsPerKind) return;
        Lists = new List[kinds * ListsPerKind];
        for (int l = 0; l < Lists.Length; l++) Lists[l] = new List();
    }

    /// <summary>Sorts trees by squares. On any thread.</summary>
    public static void Sort(List<Spot> trees, out Spot[] spots, out Cell[] squares)
    {
        var order = new int[trees.Count];
        var keys = new long[trees.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
            keys[i] = ((long)Math.Floor(trees[i].X / CellSize) << 32) + (long)Math.Floor(trees[i].Z / CellSize);
        }
        Array.Sort(keys, order);
        spots = new Spot[order.Length];
        var found = new List<Cell>();
        for (int i = 0; i < spots.Length; i++)
        {
            Spot s = spots[i] = trees[order[i]];
            bool first = i == 0 || keys[i] != keys[i - 1];
            Cell c = first ? new Cell
            {
                First = i, MinX = float.PositiveInfinity, MinY = float.PositiveInfinity, MinZ = float.PositiveInfinity,
                MaxX = float.NegativeInfinity, MaxY = float.NegativeInfinity, MaxZ = float.NegativeInfinity
            } : found[found.Count - 1];
            c.Count++;
            c.MinX = Math.Min(c.MinX, s.X - s.Radius);
            c.MinY = Math.Min(c.MinY, s.Y - s.Radius);
            c.MinZ = Math.Min(c.MinZ, s.Z - s.Radius);
            c.MaxX = Math.Max(c.MaxX, s.X + s.Radius);
            c.MaxY = Math.Max(c.MaxY, s.Y + s.Radius);
            c.MaxZ = Math.Max(c.MaxZ, s.Z + s.Radius);
            if (first) found.Add(c);
            else found[found.Count - 1] = c;
        }
        squares = found.ToArray();
    }

    /// <summary>Adds the spots of the trees within <paramref name="radius"/> metres of a place, as seen from above.</summary>
    public void Near(float x, float z, float radius, List<int> into)
    {
        for (int i = 0; i < cellCount; i++)
        {
            ref Cell c = ref cells[i];
            if (c.MinX > x + radius || c.MaxX < x - radius || c.MinZ > z + radius || c.MaxZ < z - radius) continue;
            for (int s = c.First; s < c.First + c.Count; s++)
            {
                float dx = Spots[s].X - x, dz = Spots[s].Z - z;
                if (Spots[s].Size > 0f && dx * dx + dz * dz <= radius * radius) into.Add(s);
            }
        }
    }

    /// <summary>One of the six sides of the view: inside where x * nx + y * ny + z * nz + d is positive.</summary>
    public void SetPlane(int i, float nx, float ny, float nz, float d)
    {
        planes[i * 4] = nx;
        planes[i * 4 + 1] = ny;
        planes[i * 4 + 2] = nz;
        planes[i * 4 + 3] = d;
    }

    /// <summary>The camera, and the way shadows fall (<paramref name="fall"/> metres along the sunlight; 0: no sun).</summary>
    public void SetEye(float x, float y, float z, GrassLens with, float sunX, float sunY, float sunZ, float fall)
    {
        eyeX = x;
        eyeY = y;
        eyeZ = z;
        lens = with;
        shadows = fall > 0f;
        fallX = sunX * fall;
        fallY = sunY * fall;
        fallZ = sunZ * fall;
    }

    /// <summary>Fills the <see cref="Lists"/>. <see cref="Kinds"/> must be set up for this camera.</summary>
    public void Look()
    {
        InView = InShadows = 0;
        foreach (List list in Lists) list.Clear();
        float far = 0f;
        foreach (TreeLods kind in Kinds)
            if (kind != null) far = Math.Max(far, kind.End);
        for (int i = 0; i < cellCount; i++)
        {
            ref Cell c = ref cells[i];
            float dx = Math.Max(0f, Math.Max(c.MinX - eyeX, eyeX - c.MaxX)), dy = Math.Max(0f, Math.Max(c.MinY - eyeY, eyeY - c.MaxY)), dz = Math.Max(0f, Math.Max(c.MinZ - eyeZ, eyeZ - c.MaxZ));
            if (dx * dx + dy * dy + dz * dz > far * far) continue;
            if (!Outside(c, out bool within, out bool shadowOutside)) LookAt(c, within, true);
            else if (shadows && !shadowOutside) LookAt(c, false, false);
        }
    }

    /// <summary>Is the box of a square beside the view? And the way its shadows fall?</summary>
    private bool Outside(in Cell c, out bool within, out bool shadowOutside)
    {
        bool outside = false;
        within = true;
        shadowOutside = false;
        float cx = 0.5f * (c.MinX + c.MaxX), cy = 0.5f * (c.MinY + c.MaxY), cz = 0.5f * (c.MinZ + c.MaxZ);
        float ex = c.MaxX - cx, ey = c.MaxY - cy, ez = c.MaxZ - cz;
        for (int p = 0; p < 24; p += 4)
        {
            float middle = planes[p] * cx + planes[p + 1] * cy + planes[p + 2] * cz + planes[p + 3];
            float reach = Math.Abs(planes[p]) * ex + Math.Abs(planes[p + 1]) * ey + Math.Abs(planes[p + 2]) * ez;
            if (middle < -reach) outside = true;
            if (middle < reach) within = false;
            if (middle + Math.Max(0f, planes[p] * fallX + planes[p + 1] * fallY + planes[p + 2] * fallZ) < -reach) shadowOutside = true;
        }
        return outside;
    }

    private void LookAt(in Cell c, bool within, bool view)
    {
        for (int i = c.First; i < c.First + c.Count; i++)
        {
            ref Spot s = ref Spots[i];
            TreeLods lods = Kinds[s.Kind];
            if (lods == null || !(s.Size > 0f)) continue;
            float dx = s.X - eyeX, dy = s.Y - eyeY, dz = s.Z - eyeZ, away = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (away >= lods.End) continue;
            bool seen = view, casts = shadows && away - s.Radius < lods.Shadow;
            if (!within)
                for (int p = 0; p < 24 && (seen || casts); p += 4)
                {
                    float middle = planes[p] * s.X + planes[p + 1] * s.Y + planes[p + 2] * s.Z + planes[p + 3];
                    if (middle >= -s.Radius) continue;
                    seen = false;
                    if (middle + planes[p] * fallX + planes[p + 1] * fallY + planes[p + 2] * fallZ < -s.Radius) casts = false;
                }
            if (!seen && !casts) continue;

            float e = lens.Effective(away) / s.Size;
            int level = 0;
            while (level < lods.Levels - 1 && e >= lods.To[level]) level++;
            float turned = level < lods.Levels - 1 && e > lods.From[level] ? (e - lods.From[level]) / (lods.To[level] - lods.From[level]) : 0f;
            int list = s.Kind * ListsPerKind;
            if (casts)
            {
                Lists[list + Shadows + level + (turned > 0.5f ? 1 : 0)].Add(i, s, 1f);
                InShadows++;
            }
            if (!seen) continue;
            InView++;
            float stay = away > lods.FadeFrom ? (lods.End - away) / Math.Max(1e-3f, lods.End - lods.FadeFrom) : 1f;
            if (stay < 1f) Lists[list + Fading + (turned > 0.5f ? level + 1 : level)].Add(i, s, stay);
            else if (turned > 0f)
            {
                Lists[list + Fading + level].Add(i, s, 1f - turned);
                Lists[list + Fading + level + 1].Add(i, s, turned - 1f);
            }
            else Lists[list + level].Add(i, s, 1f);
        }
    }
}
