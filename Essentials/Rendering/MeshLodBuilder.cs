using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Makes lower-detail copies of a <see cref="Mesh"/> with <see cref="MeshSimplifier"/>.
///
/// The simplifier only ever moves a vertex onto another existing vertex, so a
/// LOD mesh is a subset of the original vertices with fewer triangles. Every
/// vertex attribute is copied as it is: normals, tangents, colours, all eight
/// UV channels, bone weights and bind poses, and blend shapes. Submeshes (and
/// so materials) stay in the same order. The LOD mesh keeps the original's
/// bounds, so all levels cull alike.
///
/// Before simplifying, vertices whose every attribute is identical are merged
/// (meshes with blend shapes are left as they are). Two vertices at one
/// position count as a seam for the simplifier, and exporters often split
/// vertices that did not need splitting, which would lock them in place.
///
/// No UnityEditor code: it also runs in a player, where the mesh must have
/// Read/Write turned on. In the Editor outside Play Mode every mesh can be read.
/// The Editor tool is Tools ▸ SimpleMovements ▸ Scene ▸ LOD and Occlusion Culling.
/// </summary>
public static class MeshLodBuilder
{
    /// <summary>How one LOD mesh is made.</summary>
    public sealed class Settings
    {
        /// <summary>Fraction of the triangles to keep (0..1).</summary>
        public float KeepRatio = 0.5f;

        /// <summary>
        /// Largest allowed shape error as a fraction of the mesh's largest
        /// bounds side (0.02 = 2%). Simplifying stops early rather than go above
        /// it, so a level can keep more triangles than asked. 0 means no limit.
        /// </summary>
        public float MaxError = 0.02f;

        /// <summary>Keep vertices on open borders where they are (for meshes that must meet other meshes).</summary>
        public bool LockBorders;

        /// <summary>Merge vertices whose every attribute is identical before simplifying.</summary>
        public bool WeldDuplicates = true;
    }

    /// <summary>The result of one simplification.</summary>
    public sealed class Outcome
    {
        /// <summary>The new mesh, or null when <see cref="Problem"/> says why none was made.</summary>
        public Mesh Mesh;
        public string Problem;
        public int SourceVertices, SourceTriangles, Vertices, Triangles, WeldedVertices;
        /// <summary>Largest accepted error, as a fraction of the mesh's largest bounds side.</summary>
        public double Error;
        public MeshSimplifier.Result Details;

        public bool Succeeded => Mesh != null;

        /// <summary>Triangles kept, as a fraction of the original.</summary>
        public float KeptFraction => SourceTriangles > 0 ? (float)Triangles / SourceTriangles : 1f;
    }

    /// <summary>
    /// A mesh read once, to make several levels from it. Each level is made
    /// from the original, so errors do not add up from level to level.
    /// </summary>
    public sealed class Prepared
    {
        internal Mesh Source;
        internal VertexData Data;
        internal int[][] Triangles;
        internal float[] Positions;
        internal int Welded;
        internal int TriangleCount;

        /// <summary>Why this mesh cannot be simplified, or null.</summary>
        public string Problem { get; internal set; }

        public Mesh SourceMesh => Source;
        public int SourceTriangles => TriangleCount;

        /// <summary>Vertices merged into an identical earlier vertex before simplifying.</summary>
        public int WeldedVertices => Welded;

        /// <summary>Makes one LOD mesh. The caller owns (and names) the returned mesh.</summary>
        public Outcome Simplify(Settings settings)
        {
            if (settings == null) settings = new Settings();
            var outcome = new Outcome
            {
                Problem = Problem,
                SourceVertices = Data != null ? Data.Count : 0,
                SourceTriangles = TriangleCount,
                WeldedVertices = Welded,
            };
            if (Problem != null) return outcome;

            float keep = float.IsNaN(settings.KeepRatio) ? 1f : Mathf.Clamp01(settings.KeepRatio);
            var options = new MeshSimplifier.Options
            {
                TargetRatio = keep,
                MaxError = float.IsNaN(settings.MaxError) ? 0.02f : Mathf.Max(0f, settings.MaxError),
                LockBorders = settings.LockBorders,
            };

            MeshSimplifier.Result result;
            try
            {
                result = MeshSimplifier.Simplify(Positions, Triangles, options);
            }
            catch (ArgumentException e)
            {
                outcome.Problem = "Mesh '" + Source.name + "': " + e.Message;
                return outcome;
            }

            int[] newToOld = MeshSimplifier.Compact(result.Indices, Data.Count, out int[][] remapped);
            outcome.Mesh = Build(Source, Data, newToOld, remapped);
            outcome.Details = result;
            outcome.Triangles = result.TriangleCount;
            outcome.Vertices = newToOld.Length;
            outcome.Error = result.Error;
            return outcome;
        }
    }

    /// <summary>Why <paramref name="mesh"/> cannot be simplified, or null when it can.</summary>
    public static string WhyNot(Mesh mesh)
    {
        if (mesh == null) return "No mesh.";
        if (!CanRead(mesh))
            return "Mesh '" + mesh.name + "' cannot be read. Turn on Read/Write in its import settings (or make LODs in the Editor outside Play Mode).";
        if (mesh.vertexCount == 0) return "Mesh '" + mesh.name + "' has no vertices.";
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            MeshTopology topology = mesh.GetTopology(s);
            if (topology != MeshTopology.Triangles)
                return "Mesh '" + mesh.name + "' submesh " + s + " is made of " + topology + "; only triangles can be simplified.";
        }
        return null;
    }

    /// <summary>True when scripts may read this mesh's vertices now.</summary>
    public static bool CanRead(Mesh mesh)
    {
        if (mesh == null) return false;
        if (mesh.isReadable) return true;
        // The Editor reads every mesh outside Play Mode (that is how its own tools work).
        return Application.isEditor && !Application.isPlaying;
    }

    /// <summary>Reads a mesh once so several levels can be made from it.</summary>
    public static Prepared Prepare(Mesh source, bool weldDuplicates = true)
    {
        var prepared = new Prepared { Source = source, Problem = WhyNot(source) };
        if (prepared.Problem != null) return prepared;

        var data = VertexData.Read(source);
        int count = data.Count;
        if (count != source.vertexCount)
        {
            prepared.Problem = "Mesh '" + source.name + "': could only read " + count + " of its " + source.vertexCount + " vertices.";
            return prepared;
        }

        int subCount = source.subMeshCount;
        var triangles = new int[subCount][];
        var buffer = new List<int>();
        int indexTotal = 0;
        for (int s = 0; s < subCount; s++)
        {
            buffer.Clear();
            source.GetIndices(buffer, s);
            triangles[s] = buffer.ToArray();
            indexTotal += triangles[s].Length;
        }
        if (indexTotal < 3)
        {
            prepared.Problem = "Mesh '" + source.name + "' has no triangles.";
            return prepared;
        }

        if (weldDuplicates && source.blendShapeCount == 0)
        {
            int[] canonical = data.DuplicateMap(out int welded);
            if (welded > 0)
            {
                foreach (int[] list in triangles)
                    for (int i = 0; i < list.Length; i++)
                        list[i] = canonical[list[i]];
            }
            prepared.Welded = welded;
        }

        var positions = new float[count * 3];
        for (int i = 0; i < count; i++)
        {
            Vector3 p = data.Positions[i];
            positions[3 * i] = p.x;
            positions[3 * i + 1] = p.y;
            positions[3 * i + 2] = p.z;
        }

        prepared.Data = data;
        prepared.Triangles = triangles;
        prepared.Positions = positions;
        prepared.TriangleCount = indexTotal / 3;
        return prepared;
    }

    /// <summary>Makes one LOD mesh from <paramref name="source"/>. The caller owns (and names) the returned mesh.</summary>
    public static Outcome Simplify(Mesh source, Settings settings = null)
    {
        if (settings == null) settings = new Settings();
        return Prepare(source, settings.WeldDuplicates).Simplify(settings);
    }

    // ------------------------------------------------------------------ building

    static Mesh Build(Mesh source, VertexData data, int[] newToOld, int[][] triangles)
    {
        int count = newToOld.Length;
        var mesh = new Mesh { name = source.name + " (LOD)" };
        mesh.indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;

        mesh.SetVertices(Pick(data.Positions, newToOld));
        if (data.Normals.Count == data.Count) mesh.SetNormals(Pick(data.Normals, newToOld));
        if (data.Tangents.Count == data.Count) mesh.SetTangents(Pick(data.Tangents, newToOld));
        if (data.ColorsAre32)
        {
            if (data.Colors32.Count == data.Count) mesh.SetColors(Pick(data.Colors32, newToOld));
        }
        else if (data.Colors.Count == data.Count)
        {
            mesh.SetColors(Pick(data.Colors, newToOld));
        }
        for (int channel = 0; channel < VertexData.UvChannels; channel++)
        {
            List<Vector4> uvs = data.Uvs[channel];
            if (uvs != null && uvs.Count == data.Count)
                WriteUvs(mesh, channel, data.UvDimensions[channel], Pick(uvs, newToOld));
        }

        mesh.subMeshCount = triangles.Length;
        for (int s = 0; s < triangles.Length; s++)
            mesh.SetTriangles(triangles[s], s, false);

        if (data.BonesPerVertex != null) CopySkin(source, mesh, data, newToOld);
        if (source.blendShapeCount > 0) CopyBlendShapes(source, mesh, newToOld);

        mesh.bounds = source.bounds;
        return mesh;
    }

    static List<T> Pick<T>(List<T> source, int[] newToOld)
    {
        var picked = new List<T>(newToOld.Length);
        for (int i = 0; i < newToOld.Length; i++) picked.Add(source[newToOld[i]]);
        return picked;
    }

    static void WriteUvs(Mesh mesh, int channel, int dimension, List<Vector4> uvs)
    {
        if (dimension <= 2)
        {
            var list = new List<Vector2>(uvs.Count);
            foreach (Vector4 uv in uvs) list.Add(new Vector2(uv.x, uv.y));
            mesh.SetUVs(channel, list);
        }
        else if (dimension == 3)
        {
            var list = new List<Vector3>(uvs.Count);
            foreach (Vector4 uv in uvs) list.Add(new Vector3(uv.x, uv.y, uv.z));
            mesh.SetUVs(channel, list);
        }
        else
        {
            mesh.SetUVs(channel, uvs);
        }
    }

    static void CopySkin(Mesh source, Mesh mesh, VertexData data, int[] newToOld)
    {
        int total = 0;
        for (int i = 0; i < newToOld.Length; i++) total += data.BonesPerVertex[newToOld[i]];
        if (total == 0) return;

        var perVertex = new NativeArray<byte>(newToOld.Length, Allocator.Temp);
        var weights = new NativeArray<BoneWeight1>(total, Allocator.Temp);
        try
        {
            int at = 0;
            for (int i = 0; i < newToOld.Length; i++)
            {
                int old = newToOld[i];
                byte bones = data.BonesPerVertex[old];
                perVertex[i] = bones;
                int start = data.BoneStart[old];
                for (int b = 0; b < bones; b++) weights[at++] = data.BoneWeights[start + b];
            }
            mesh.SetBoneWeights(perVertex, weights);
        }
        finally
        {
            perVertex.Dispose();
            weights.Dispose();
        }

        Matrix4x4[] poses = source.bindposes;
        if (poses != null && poses.Length > 0) mesh.bindposes = poses;
    }

    static void CopyBlendShapes(Mesh source, Mesh mesh, int[] newToOld)
    {
        int sourceCount = source.vertexCount;
        int count = newToOld.Length;
        var deltaVertices = new Vector3[sourceCount];
        var deltaNormals = new Vector3[sourceCount];
        var deltaTangents = new Vector3[sourceCount];
        var newVertices = new Vector3[count];
        var newNormals = new Vector3[count];
        var newTangents = new Vector3[count];

        for (int shape = 0; shape < source.blendShapeCount; shape++)
        {
            string shapeName = source.GetBlendShapeName(shape);
            int frames = source.GetBlendShapeFrameCount(shape);
            for (int frame = 0; frame < frames; frame++)
            {
                float weight = source.GetBlendShapeFrameWeight(shape, frame);
                source.GetBlendShapeFrameVertices(shape, frame, deltaVertices, deltaNormals, deltaTangents);
                for (int i = 0; i < count; i++)
                {
                    int old = newToOld[i];
                    newVertices[i] = deltaVertices[old];
                    newNormals[i] = deltaNormals[old];
                    newTangents[i] = deltaTangents[old];
                }
                mesh.AddBlendShapeFrame(shapeName, weight, newVertices, newNormals, newTangents);
            }
        }
    }

    // ------------------------------------------------------------------ reading

    /// <summary>Every vertex attribute of a mesh, read once.</summary>
    internal sealed class VertexData
    {
        public const int UvChannels = 8;

        public readonly List<Vector3> Positions = new List<Vector3>();
        public readonly List<Vector3> Normals = new List<Vector3>();
        public readonly List<Vector4> Tangents = new List<Vector4>();
        public readonly List<Color> Colors = new List<Color>();
        public readonly List<Color32> Colors32 = new List<Color32>();
        public bool ColorsAre32;
        public readonly List<Vector4>[] Uvs = new List<Vector4>[UvChannels];
        public readonly int[] UvDimensions = new int[UvChannels];

        /// <summary>Bones per vertex, or null when the mesh is not skinned.</summary>
        public byte[] BonesPerVertex;
        public BoneWeight1[] BoneWeights;
        public int[] BoneStart;

        public int Count => Positions.Count;

        public static VertexData Read(Mesh mesh)
        {
            var data = new VertexData();
            mesh.GetVertices(data.Positions);
            int count = data.Positions.Count;

            if (mesh.HasVertexAttribute(VertexAttribute.Normal)) mesh.GetNormals(data.Normals);
            if (mesh.HasVertexAttribute(VertexAttribute.Tangent)) mesh.GetTangents(data.Tangents);
            if (mesh.HasVertexAttribute(VertexAttribute.Color))
            {
                // Keep 8-bit colours 8-bit, so the LOD mesh is not four times larger per colour.
                data.ColorsAre32 = mesh.GetVertexAttributeFormat(VertexAttribute.Color) == VertexAttributeFormat.UNorm8;
                if (data.ColorsAre32) mesh.GetColors(data.Colors32);
                else mesh.GetColors(data.Colors);
            }
            for (int channel = 0; channel < UvChannels; channel++)
            {
                VertexAttribute attribute = VertexAttribute.TexCoord0 + channel;
                if (!mesh.HasVertexAttribute(attribute)) continue;
                data.UvDimensions[channel] = Mathf.Clamp(mesh.GetVertexAttributeDimension(attribute), 2, 4);
                var uvs = new List<Vector4>(count);
                mesh.GetUVs(channel, uvs);
                data.Uvs[channel] = uvs;
            }

            NativeArray<byte> perVertex = mesh.GetBonesPerVertex();
            if (count > 0 && perVertex.Length == count)
            {
                NativeArray<BoneWeight1> weights = mesh.GetAllBoneWeights();
                var start = new int[count];
                int at = 0;
                for (int i = 0; i < count; i++)
                {
                    start[i] = at;
                    at += perVertex[i];
                }
                if (at == weights.Length)
                {
                    data.BonesPerVertex = perVertex.ToArray();
                    data.BoneWeights = weights.ToArray();
                    data.BoneStart = start;
                }
            }
            return data;
        }

        /// <summary>
        /// For every vertex, the first vertex with exactly the same attributes
        /// (itself when it is the first). <paramref name="merged"/> counts the
        /// vertices that map to an earlier one.
        /// </summary>
        public int[] DuplicateMap(out int merged)
        {
            int count = Count;
            var map = new int[count];
            var first = new Dictionary<int, int>(count, new SameVertex(this));
            merged = 0;
            for (int i = 0; i < count; i++)
            {
                if (first.TryGetValue(i, out int earlier))
                {
                    map[i] = earlier;
                    merged++;
                }
                else
                {
                    first.Add(i, i);
                    map[i] = i;
                }
            }
            return map;
        }
    }

    /// <summary>Compares two vertices of one mesh exactly, attribute by attribute (-0 equals +0).</summary>
    sealed class SameVertex : IEqualityComparer<int>
    {
        readonly VertexData d;

        public SameVertex(VertexData data) { d = data; }

        public bool Equals(int a, int b)
        {
            if (a == b) return true;
            if (!Same(d.Positions[a], d.Positions[b])) return false;
            if (d.Normals.Count == d.Count && !Same(d.Normals[a], d.Normals[b])) return false;
            if (d.Tangents.Count == d.Count && !Same(d.Tangents[a], d.Tangents[b])) return false;
            if (d.ColorsAre32)
            {
                if (d.Colors32.Count == d.Count)
                {
                    Color32 x = d.Colors32[a], y = d.Colors32[b];
                    if (x.r != y.r || x.g != y.g || x.b != y.b || x.a != y.a) return false;
                }
            }
            else if (d.Colors.Count == d.Count)
            {
                Color x = d.Colors[a], y = d.Colors[b];
                if (x.r != y.r || x.g != y.g || x.b != y.b || x.a != y.a) return false;
            }
            for (int channel = 0; channel < VertexData.UvChannels; channel++)
            {
                List<Vector4> uvs = d.Uvs[channel];
                if (uvs != null && uvs.Count == d.Count && !Same(uvs[a], uvs[b])) return false;
            }
            if (d.BonesPerVertex != null)
            {
                int bones = d.BonesPerVertex[a];
                if (bones != d.BonesPerVertex[b]) return false;
                int sa = d.BoneStart[a], sb = d.BoneStart[b];
                for (int i = 0; i < bones; i++)
                {
                    BoneWeight1 x = d.BoneWeights[sa + i], y = d.BoneWeights[sb + i];
                    if (x.boneIndex != y.boneIndex || x.weight != y.weight) return false;
                }
            }
            return true;
        }

        public int GetHashCode(int v)
        {
            Vector3 p = d.Positions[v];
            int hash = Hash(p.x);
            hash = hash * 31 + Hash(p.y);
            hash = hash * 31 + Hash(p.z);
            List<Vector4> uv0 = d.Uvs[0];
            if (uv0 != null && uv0.Count == d.Count)
            {
                hash = hash * 31 + Hash(uv0[v].x);
                hash = hash * 31 + Hash(uv0[v].y);
            }
            return hash;
        }

        // Unity's == on vectors is approximate; welding must be exact.
        static bool Same(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        static bool Same(Vector4 a, Vector4 b) => a.x == b.x && a.y == b.y && a.z == b.z && a.w == b.w;
        static int Hash(float f) => f == 0f ? 0 : f.GetHashCode();
    }
}
