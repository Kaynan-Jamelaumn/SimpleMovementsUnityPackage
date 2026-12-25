using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The meshes of an architecture prefab as plain data, read once on the main thread so the worker can copy the piece
    /// into a floor's mesh as often as it needs, fitted to each wall. In the prefab's own space (its root's pivot is the
    /// origin).
    /// </summary>
    public sealed class PieceMesh
    {
        public struct Part
        {
            public Vector3[] Vertices, Normals;
            public Vector2[] Uvs;
            public int[] Triangles;
            /// <summary>Index in <see cref="WallKitInfo.Materials"/>.</summary>
            public int Material;
        }

        public readonly List<Part> Parts = new List<Part>();
        public Bounds Bounds;
        /// <summary>The height it is made for, and the band that is stretched when it has to be taller or lower (see <see cref="DungeonFit"/>).</summary>
        public float Height = 1f, StretchFrom, StretchTo = 1f;
        public string Name;

        /// <summary>
        /// Height <paramref name="y"/> of the piece when it is fitted to <paramref name="height"/>: what is below the band
        /// stays, what is above it moves, the band between is stretched.
        /// </summary>
        public float Fit(float y, float height) => DungeonFit.Map(y, Height, StretchFrom, StretchTo, height);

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
                    int index = materials.IndexOf(used[s]);
                    if (index < 0)
                    {
                        index = materials.Count;
                        materials.Add(used[s]);
                    }
                    piece.Parts.Add(Compact(vertices, normals, uvs, mesh.GetTriangles(s), index));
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

    /// <summary>Something for the upper part of tall walls (a blind window, a relief), ready for the worker.</summary>
    public sealed class WallFeatureInfo
    {
        public PieceMesh Piece;
        public float Weight, Chance, Bottom, MinWallHeight;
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
    /// The theme's architecture: the pieces that dress the generated walls (see <see cref="WallDetails"/>). Read on the main
    /// thread when the profile is compiled, used by the worker.
    /// </summary>
    public sealed class WallKitInfo
    {
        public PieceMesh Base, Top, Pilaster, Corner, Pillar, DoorFrame, DoubleDoorFrame;
        public readonly List<WallFeatureInfo> Features = new List<WallFeatureInfo>();
        /// <summary>The pieces' materials (after the dungeon's own surfaces in a mesh's list of triangles).</summary>
        public readonly List<Material> Materials = new List<Material>();
        public bool Arches;
        /// <summary>How thick an arch is along the room (meters).</summary>
        public float ArchWidth = 0.35f;
        /// <summary>Wished distance between two pilasters in rooms and in corridors (meters).</summary>
        public float Bay = 4.2f, CorridorBay = 6f;
        /// <summary>Width of a module (plinths, cornices, door frames), scaled to the cells.</summary>
        public float ModuleSize = 1.5f;

        public bool IsUsed => Base != null || Top != null || Pilaster != null || Corner != null || Pillar != null || DoorFrame != null ||
                              DoubleDoorFrame != null || Features.Count > 0 || Arches;

        /// <summary>Things standing at walls keep clear of the pilasters.</summary>
        public bool HasPilasters => Pilaster != null;

        public static WallKitInfo From(DungeonTheme t, List<string> warnings)
        {
            var kit = new WallKitInfo();
            if (t == null)
                return kit;
            kit.Base = PieceMesh.Read(t.wallBase, "Wall Base", kit.Materials, warnings);
            kit.Top = PieceMesh.Read(t.wallTop, "Wall Top", kit.Materials, warnings);
            kit.Pilaster = PieceMesh.Read(t.pilaster, "Pilaster", kit.Materials, warnings);
            kit.Corner = PieceMesh.Read(t.wallCorner, "Wall Corner", kit.Materials, warnings);
            kit.Pillar = PieceMesh.Read(t.pillar, "Pillar", kit.Materials, warnings);
            kit.DoorFrame = PieceMesh.Read(t.doorFrame, "Door Frame", kit.Materials, warnings);
            kit.DoubleDoorFrame = PieceMesh.Read(t.doubleDoorFrame, "Double Door Frame", kit.Materials, warnings);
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
                        Weight = f.weight,
                        Chance = Mathf.Clamp01(f.chance),
                        Bottom = Mathf.Max(0f, f.bottom),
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
            return kit;
        }
    }
}
