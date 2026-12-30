using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The meshes of an architecture prefab (or of a built-in piece) as plain data, read once on the main thread so the
    /// worker can copy the piece into a floor's mesh as often as it needs, fitted to each wall. In the prefab's own space
    /// (its root's pivot is the origin).
    /// </summary>
    public sealed class PieceMesh
    {
        public struct Part
        {
            public Vector3[] Vertices, Normals;
            public Vector2[] Uvs;
            public int[] Triangles;
            /// <summary>Index in <see cref="WallKitInfo.Materials"/>; below 0 one of the dungeon's own surfaces (see <see cref="Own"/>).</summary>
            public int Material;
        }

        /// <summary>The number of a surface of the dungeon itself: parts made of it look like the walls they are built into, whatever the theme gives those.</summary>
        public static int Own(DungeonSurface surface) => -1 - (int)surface;

        public readonly List<Part> Parts = new List<Part>();
        /// <summary>Other versions of the piece that take turns with it along a wall (null = there is only this one).</summary>
        public PieceMesh[] Others;
        public Bounds Bounds;
        /// <summary>The part of it that is in the way of people and furniture: what is lower than <see cref="Reach"/> (braces up at a head are not).</summary>
        public Bounds Foot;
        /// <summary>The width of the cells it is made for (meters; 0 = the theme's Module Size).</summary>
        public float Module;
        /// <summary>What closes a moulding where the wall ends on its left (-x) and on its right (null = nothing: it has ends of its own).</summary>
        public PieceMesh Left, Right;
        /// <summary>The height it is made for, and the band that is stretched when it has to be taller or lower (see <see cref="DungeonFit"/>).</summary>
        public float Height = 1f, StretchFrom, StretchTo = 1f;
        public string Name;

        /// <summary>How high somebody, or a piece of furniture, reaches (meters).</summary>
        private const float Reach = 2.2f;

        /// <summary>
        /// Height <paramref name="y"/> of the piece when it is fitted to <paramref name="height"/>: what is below the band
        /// stays, what is above it moves, the band between is stretched.
        /// </summary>
        public float Fit(float y, float height) => DungeonFit.Map(y, Height, StretchFrom, StretchTo, height);

        /// <summary>The version for a place: always the same one there, no two neighbours by rule.</summary>
        public PieceMesh For(int seed, int place, int side)
        {
            if (Others == null || Others.Length == 0)
                return this;
            int which = Mathf.Min((int)(PlacementRandom.Value(seed, 0x50494543, place, side, 3) * (Others.Length + 1)), Others.Length);
            return which == 0 ? this : Others[which - 1];
        }

        /// <summary>A built-in model as a piece. On the main thread only (its paints are materials).</summary>
        public static PieceMesh Of(PropMesh model, string name, List<Material> materials)
        {
            if (model == null || model.IsEmpty)
                return null;
            var piece = new PieceMesh { Name = name, Bounds = model.Bounds };
            Vector3[] vertices = Copy(model.Points), normals = Copy(model.Normals);
            Vector2[] uvs = Copy(model.UVs);
            foreach (PaintFinish finish in model.UsedFinishes())
            {
                int material = finish == PaintFinish.Wall ? Own(DungeonSurface.BuiltWall) : finish == PaintFinish.Trim ? Own(DungeonSurface.Trim) : IndexOf(materials, PropPaint.Of(finish));
                piece.Parts.Add(Compact(vertices, normals, uvs, Copy(model.Triangles(finish)), material));
            }
            piece.Height = Mathf.Max(0.01f, piece.Bounds.max.y);
            piece.StretchTo = piece.Height;
            piece.MeasureFoot();
            return piece;
        }

        private void MeasureFoot()
        {
            bool any = false;
            Foot = Bounds;
            foreach (Part part in Parts)
                foreach (int i in part.Triangles)
                {
                    Vector3 v = part.Vertices[i];
                    if (v.y > Reach)
                        continue;
                    if (!any)
                        Foot = new Bounds(v, Vector3.zero);
                    else
                        Foot.Encapsulate(v);
                    any = true;
                }
        }

        private static T[] Copy<T>(IReadOnlyList<T> from)
        {
            var to = new T[from.Count];
            for (int i = 0; i < to.Length; i++)
                to[i] = from[i];
            return to;
        }

        private static int IndexOf(List<Material> materials, Material material)
        {
            int index = materials.IndexOf(material);
            if (index < 0)
            {
                index = materials.Count;
                materials.Add(material);
            }
            return index;
        }

        /// <summary>Reads a prefab's meshes; null (with a warning) when there is nothing to read.</summary>
        public static PieceMesh Read(GameObject prefab, string slot, List<Material> materials, List<string> warnings)
        {
            if (prefab == null)
                return null;
            var piece = new PieceMesh { Name = prefab.name };
            Matrix4x4 toRoot = Matrix4x4.Scale(prefab.transform.localScale) * prefab.transform.worldToLocalMatrix;
            bool any = false;
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (mesh == null || renderer == null)
                    continue;
                if (!mesh.isReadable)
                {
                    warnings?.Add($"Theme: {slot} '{prefab.name}' is left out: its mesh '{mesh.name}' can't be read (switch on Read/Write in the model's import settings).");
                    return null;
                }
                Matrix4x4 m = toRoot * filter.transform.localToWorldMatrix;
                Vector3[] vertices = mesh.vertices, normals = mesh.normals;
                Vector2[] uvs = mesh.uv;
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i] = m.MultiplyPoint3x4(vertices[i]);
                if (normals.Length != vertices.Length)
                    normals = new Vector3[vertices.Length];
                for (int i = 0; i < normals.Length; i++)
                    normals[i] = m.MultiplyVector(normals[i]).normalized;
                if (uvs.Length != vertices.Length)
                    uvs = new Vector2[vertices.Length];
                Material[] used = renderer.sharedMaterials;
                for (int s = 0; s < mesh.subMeshCount && s < used.Length; s++)
                {
                    if (used[s] == null)
                        continue;
                    piece.Parts.Add(Compact(vertices, normals, uvs, mesh.GetTriangles(s), IndexOf(materials, used[s])));
                }
                foreach (Vector3 v in vertices)
                {
                    if (!any)
                        piece.Bounds = new Bounds(v, Vector3.zero);
                    else
                        piece.Bounds.Encapsulate(v);
                    any = true;
                }
            }
            if (piece.Parts.Count == 0)
            {
                warnings?.Add($"Theme: {slot} '{prefab.name}' has no mesh with a material; it is left out.");
                return null;
            }
            piece.Height = Mathf.Max(0.01f, piece.Bounds.max.y);
            piece.StretchTo = piece.Height;
            DungeonFit fit = prefab.GetComponent<DungeonFit>();
            if (fit != null)
            {
                piece.Height = Mathf.Max(0.01f, fit.height);
                piece.StretchFrom = fit.stretchFrom;
                piece.StretchTo = fit.stretchTo;
            }
            piece.MeasureFoot();
            return piece;
        }

        /// <summary>One material's triangles with only the vertices they use.</summary>
        private static Part Compact(Vector3[] vertices, Vector3[] normals, Vector2[] uvs, int[] triangles, int material)
        {
            var map = new Dictionary<int, int>();
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var u = new List<Vector2>();
            var t = new int[triangles.Length];
            for (int i = 0; i < triangles.Length; i++)
            {
                int old = triangles[i];
                if (!map.TryGetValue(old, out int now))
                {
                    now = v.Count;
                    map[old] = now;
                    v.Add(vertices[old]);
                    n.Add(normals[old]);
                    u.Add(uvs[old]);
                }
                t[i] = now;
            }
            return new Part { Vertices = v.ToArray(), Normals = n.ToArray(), Uvs = u.ToArray(), Triangles = t, Material = material };
        }
    }

    /// <summary>Something that adorns the walls here and there (a blind window, a relief, a crack), ready for the worker.</summary>
    public sealed class WallFeatureInfo
    {
        public PieceMesh Piece;
        /// <summary>The same thing made for higher walls, the lowest first (null = there is only the one).</summary>
        public PieceMesh[] Taller;
        public WallSpot Spot;
        public float Weight, Chance, Bottom, MinWallHeight;
        /// <summary>Where the wall leaves room it grows up to this height (its piece says which part is stretched). 0 = it keeps its size.</summary>
        public float Tallest;
        /// <summary>Another row of them on every storey of a high wall (see <see cref="WallKitInfo.Storey"/>).</summary>
        public bool EveryStorey;
        /// <summary>Anywhere: its pivot is somewhere between <see cref="Bottom"/> and this height.</summary>
        public float Highest;
        public AreaRole[] Roles;
        public string AreaTag;
        public bool Corridors;

        public bool Suits(Area area) =>
            area == null ? Corridors
            : (Roles.Length == 0 && string.IsNullOrEmpty(AreaTag)) ||
              System.Array.IndexOf(Roles, area.Role) >= 0 && area.Role != AreaRole.None ||
              (!string.IsNullOrEmpty(AreaTag) && string.Equals(AreaTag, area.Tag, System.StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The architecture that dresses the generated walls (see <see cref="WallDetails"/>): the theme's pieces, and the
    /// built-in ones of the kind of dungeon (<see cref="WallSet"/>) where they are wanted. Put together on the main thread
    /// when the profile is compiled, used by the worker.
    /// </summary>
    public sealed class WallKitInfo
    {
        public PieceMesh Base, Band, Top, Pilaster, Corner, Pillar, DoorFrame, DoubleDoorFrame;
        /// <summary>A beam under the ceiling from one pilaster to the one across: made for one meter along x, stretched to its span.</summary>
        public PieceMesh Beam;
        public readonly List<WallFeatureInfo> Features = new List<WallFeatureInfo>();
        /// <summary>The pieces' materials (after the dungeon's own surfaces in a mesh's list of triangles).</summary>
        public readonly List<Material> Materials = new List<Material>();
        public bool Arches;
        /// <summary>How thick an arch is along the room (meters).</summary>
        public float ArchWidth = 0.35f;
        /// <summary>What the underside of an arch is made of.</summary>
        public DungeonSurface ArchSurface = DungeonSurface.Trim;
        /// <summary>Wished distance between two pilasters in rooms and in corridors (meters).</summary>
        public float Bay = 4.2f, CorridorBay = 6f;
        /// <summary>Width of a module (plinths, cornices, door frames), scaled to the cells.</summary>
        public float ModuleSize = 1.5f;
        /// <summary>How high above the floor the band runs along the walls (meters).</summary>
        public float BandHeight = 3.5f;
        /// <summary>A high wall has another band every so many meters, with another row of windows above it (0 = only one).</summary>
        public float Storey;
        public bool BandInCorridors;
        /// <summary>Two kinds of features may take turns from bay to bay of a room (the built-in ones; a theme's own come one kind to a room).</summary>
        public bool TakingTurns;

        /// <summary>A band needs this much wall above it.</summary>
        public const float AboveBand = 1f;

        public bool IsUsed => Base != null || Band != null || Top != null || Pilaster != null || Corner != null || Pillar != null || DoorFrame != null ||
                              DoubleDoorFrame != null || Beam != null || Features.Count > 0 || Arches;

        /// <summary>Things standing at walls keep clear of the pilasters.</summary>
        public bool HasPilasters => Pilaster != null;

        /// <summary>How much wider and deeper a piece has to be than it was made.</summary>
        public float ScaleOf(PieceMesh piece, float cellSize) => cellSize / (piece.Module > 0f ? piece.Module : ModuleSize);

        public static WallKitInfo From(DungeonTheme t, List<string> warnings)
        {
            var kit = new WallKitInfo();
            if (t == null)
                return kit;
            kit.Base = PieceMesh.Read(t.wallBase, "Wall Base", kit.Materials, warnings);
            kit.Band = PieceMesh.Read(t.wallBand, "Wall Band", kit.Materials, warnings);
            kit.Top = PieceMesh.Read(t.wallTop, "Wall Top", kit.Materials, warnings);
            kit.Pilaster = PieceMesh.Read(t.pilaster, "Pilaster", kit.Materials, warnings);
            kit.Corner = PieceMesh.Read(t.wallCorner, "Wall Corner", kit.Materials, warnings);
            kit.Pillar = PieceMesh.Read(t.pillar, "Pillar", kit.Materials, warnings);
            kit.DoorFrame = PieceMesh.Read(t.doorFrame, "Door Frame", kit.Materials, warnings);
            kit.DoubleDoorFrame = PieceMesh.Read(t.doubleDoorFrame, "Double Door Frame", kit.Materials, warnings);
            kit.Beam = PieceMesh.Read(t.ceilingBeam, "Ceiling Beam", kit.Materials, warnings);
            if (t.wallFeatures != null)
                foreach (DungeonTheme.WallFeature f in t.wallFeatures)
                {
                    if (f == null || f.prefab == null || f.weight <= 0f || f.chance <= 0f)
                        continue;
                    PieceMesh piece = PieceMesh.Read(f.prefab, "Wall Feature", kit.Materials, warnings);
                    if (piece == null)
                        continue;
                    kit.Features.Add(new WallFeatureInfo
                    {
                        Piece = piece,
                        Spot = f.spot,
                        Weight = f.weight,
                        Chance = Mathf.Clamp01(f.chance),
                        Bottom = Mathf.Max(0f, f.bottom),
                        Highest = Mathf.Max(f.bottom, f.highest),
                        MinWallHeight = Mathf.Max(f.minWallHeight, f.bottom + piece.Bounds.max.y + 0.2f),
                        Roles = f.roles != null ? f.roles.ToArray() : new AreaRole[0],
                        AreaTag = f.areaTag ?? "",
                        Corridors = f.corridors,
                    });
                }
            kit.Arches = t.arches;
            kit.ArchWidth = Mathf.Clamp(t.archWidth, 0.1f, 1f);
            kit.Bay = Mathf.Max(1f, t.bayLength);
            kit.CorridorBay = Mathf.Max(1.5f, t.corridorBayLength);
            kit.ModuleSize = Mathf.Max(0.1f, t.moduleSize);
            kit.BandHeight = Mathf.Max(0.5f, t.bandHeight);
            return kit;
        }

        /// <summary>
        /// The built-in pieces go wherever the theme has none. On the main thread only (their paints are materials).
        /// </summary>
        public void Fill(WallSet set)
        {
            bool bare = !IsUsed;
            Base ??= Built(set, WallPart.Foot);
            if (Band == null)
            {
                Band = Built(set, WallPart.Band);
                BandHeight = set.BandHeight;
                Storey = set.Storey;
                BandInCorridors = set.BandInCorridors;
            }
            Top ??= Built(set, WallPart.Top);
            Corner ??= Built(set, WallPart.Corner);
            Pillar ??= Built(set, WallPart.Pillar);
            DoorFrame ??= Built(set, WallPart.DoorFrame);
            DoubleDoorFrame ??= Built(set, WallPart.WideDoorFrame);
            BuiltInFeatures(set);
            // (Half columns, beams and arches belong together: they come from one hand.)
            if (Pilaster == null && !Arches && Beam == null)
            {
                Pilaster = Built(set, WallPart.HalfColumn);
                Beam = Built(set, WallPart.Beam);
                Arches = set.Arches;
                ArchWidth = set.ArchWidth;
                ArchSurface = set.ArchSurface;
                Bay = set.Bay;
                CorridorBay = set.CorridorBay;
            }
            if (bare)
                ModuleSize = set.Cell;
        }

        /// <summary>
        /// The set's windows, reliefs and cracks for every spot the theme has nothing for. Pieces of the same name are one
        /// thing, made for walls of different heights.
        /// </summary>
        private void BuiltInFeatures(WallSet set)
        {
            var own = new HashSet<WallSpot>();
            foreach (WallFeatureInfo f in Features)
                own.Add(f.Spot);
            TakingTurns = !own.Contains(WallSpot.Bays);
            var names = new List<string>();
            foreach (WallPiece w in set.Pieces)
                if (w.Part == WallPart.Feature && !own.Contains(w.Spot) && !names.Contains(w.Name))
                    names.Add(w.Name);
            foreach (string name in names)
            {
                WallPiece like = null;
                var heights = new List<float>();
                foreach (WallPiece w in set.Pieces)
                    if (w.Part == WallPart.Feature && w.Name == name)
                    {
                        like ??= w;
                        if (!heights.Contains(w.Height))
                            heights.Add(w.Height);
                    }
                heights.Sort();
                var pieces = new List<PieceMesh>();
                foreach (float height in heights)
                    if (Built(set, WallPart.Feature, name, height) is PieceMesh piece)
                        pieces.Add(piece);
                if (pieces.Count == 0)
                    continue;
                Features.Add(new WallFeatureInfo
                {
                    Piece = pieces[0], Taller = pieces.Count > 1 ? pieces.GetRange(1, pieces.Count - 1).ToArray() : null,
                    Spot = like.Spot, Weight = like.Weight, Chance = like.Chance, Bottom = like.Bottom, Highest = Mathf.Max(like.Bottom, like.Highest),
                    MinWallHeight = like.Bottom + pieces[0].Bounds.max.y + like.Above, Tallest = like.Tallest, EveryStorey = like.EveryStorey,
                    Roles = like.Roles ?? new AreaRole[0], AreaTag = like.Tag ?? "", Corridors = like.Corridors,
                });
            }
        }

        /// <summary>The set's piece for a part of the walls, with its versions (null = it has none there).</summary>
        private PieceMesh Built(WallSet set, WallPart part, string name = null, float height = 0f)
        {
            PieceMesh first = null;
            var others = new List<PieceMesh>();
            foreach (WallPiece w in set.Pieces)
                if (w.Part == part && (name == null || (w.Name == name && w.Height == height)) && Built(w) is PieceMesh piece)
                {
                    if (first == null)
                        first = piece;
                    else
                        others.Add(piece);
                }
            if (others.Count > 0)
                first.Others = others.ToArray();
            return first;
        }

        private PieceMesh Built(WallPiece w)
        {
            PieceMesh piece = PieceMesh.Of(w.Design.Mesh, w.Name, Materials);
            if (piece == null)
                return null;
            piece.Module = w.Cell;
            piece.Left = PieceMesh.Of(w.End(WallSet.LeftEnd), w.Name, Materials);
            piece.Right = PieceMesh.Of(w.End(WallSet.RightEnd), w.Name, Materials);
            if (w.Height > 0f)
            {
                piece.Height = w.Height;
                piece.StretchFrom = w.StretchFrom;
                piece.StretchTo = w.StretchTo;
            }
            return piece;
        }
    }
}
