using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Data structure for a chunk's water mesh - see <see cref="MeshGenerator.GenerateWaterMesh"/>. Uses the
/// exact same vertex grid (width/depth/LOD sampling) as <see cref="MeshData"/>, so water vertices always
/// line up with the terrain mesh underneath, and one submesh per water type (ocean, lake, pond, river,
/// plus waterfalls - the steep sheets where a river drops) so each type can get its own material. Only the
/// grid vertices a water quad uses are stored (in grid order); the mesh keeps the bounds of the whole grid.
///
/// Made for looks of the custom water system (<see cref="WaterMeshBuilder"/>), its quads are cut into smaller ones, it has one
/// submesh for every look in the chunk (<see cref="LookNumbers"/>), and a third UV channel with what the water shader wants to know.
/// </summary>
public class WaterMeshData
{
    /// <summary>Submeshes of a simple water mesh, and kinds of water that are drawn.</summary>
    public const int SubmeshCount = 5;

    public Vector3[] vertices;
    public Vector2[] uvs;
    public Color[] colors;
    // Second UV channel: water flow direction x speed (world X/Z) - see WaterMapData.FlowX.
    public Vector2[] flows;
    /// <summary>
    /// Third UV channel, for the custom water system: depth (metres), distance to the shore (metres, below 0 on land), wave size, metres between the
    /// points + 64 x place in the wave table. The same as in the mesh of a <see cref="WaterBasin"/>. Null for simple looks.
    /// </summary>
    public readonly Vector4[] basin;
    public readonly List<int>[] submeshTriangles;

    /// <summary>The looks the mesh was made for, and which of them each submesh has (null: submesh by type, see <see cref="SubmeshIndex"/>).</summary>
    public readonly WaterLooks Looks;
    public readonly int[] LookNumbers;

    /// <summary>The surface has more points than the terrain's mesh.</summary>
    public readonly bool IsFiner;

    /// <summary>What is drawn where (null for simple looks).</summary>
    public DrawnWater Drawn { get; internal set; }

    private readonly Vector3[] normals;

    // The bounds the mesh is given instead of those of its own vertices (see SetBounds).
    private Bounds bounds;
    private bool hasBounds;

    /// <summary>Room for every vertex of a (width + 1) x (depth + 1) grid.</summary>
    public WaterMeshData(int width, int depth) : this((width + 1) * (depth + 1), null)
    {
    }

    /// <summary>Room for <paramref name="vertexCount"/> vertices; <paramref name="submeshQuads"/>: how many quads each submesh will get, when known.</summary>
    public WaterMeshData(int vertexCount, int[] submeshQuads)
    {
        vertices = new Vector3[vertexCount];
        uvs = new Vector2[vertexCount];
        colors = new Color[vertexCount];
        flows = new Vector2[vertexCount];
        submeshTriangles = new List<int>[SubmeshCount];
        for (int i = 0; i < SubmeshCount; i++)
            submeshTriangles[i] = submeshQuads != null ? new List<int>(submeshQuads[i] * 6) : new List<int>();
    }

    /// <summary>A finished surface for these looks: one submesh for each of <paramref name="lookNumbers"/>. Works the normals out, too: for a worker thread.</summary>
    internal WaterMeshData(Vector3[] vertices, Vector2[] uvs, Color[] colors, Vector2[] flows, Vector4[] basin, List<int>[] submeshTriangles, int[] lookNumbers,
        WaterLooks looks, bool isFiner)
    {
        this.vertices = vertices;
        this.uvs = uvs;
        this.colors = colors;
        this.flows = flows;
        this.basin = basin;
        this.submeshTriangles = submeshTriangles;
        LookNumbers = lookNumbers;
        Looks = looks;
        IsFiner = isFiner;
        normals = new Vector3[vertices.Length];
        foreach (List<int> triangles in submeshTriangles)
            for (int t = 0; t < triangles.Count; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                Vector3 face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                normals[a] += face;
                normals[b] += face;
                normals[c] += face;
            }
        for (int i = 0; i < normals.Length; i++)
        {
            float length = normals[i].magnitude;
            normals[i] = length > 1e-12f ? normals[i] / length : Vector3.up;
        }
    }

    /// <summary>
    /// The bounds <see cref="BuildMesh"/> gives the mesh. The water mesh used to hold the chunk's whole vertex grid,
    /// dry corners included, and its bounds were that grid's; with only the used vertices stored, the generator
    /// passes the grid's bounds here so the mesh is culled and sorted exactly as before.
    /// </summary>
    public void SetBounds(Bounds value)
    {
        bounds = value;
        hasBounds = true;
    }

    /// <summary>Submesh (and material slot) of a water type: 0 = ocean, 1 = lake, 2 = pond, 3 = river, 4 = waterfall.</summary>
    public static int SubmeshIndex(WaterBodyType type)
    {
        return Mathf.Clamp((int)type - 1, 0, SubmeshCount - 1);
    }

    public static WaterBodyType SubmeshType(int index)
    {
        return (WaterBodyType)(index + 1);
    }

    public Mesh BuildMesh()
    {
        if (normals != null)
            return Upload();
        Mesh mesh = new Mesh();
        mesh.name = "Water Mesh";
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.colors = colors;
        mesh.uv2 = flows;
        mesh.subMeshCount = SubmeshCount;
        for (int i = 0; i < SubmeshCount; i++)
            mesh.SetTriangles(submeshTriangles[i], i);
        mesh.RecalculateNormals();
        if (hasBounds)
            mesh.bounds = bounds;
        else
            mesh.RecalculateBounds();
        return mesh;
    }

    // Everything was worked out on a worker thread: only uploads.
    private Mesh Upload()
    {
        const UnityEngine.Rendering.MeshUpdateFlags flags = UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices |
            UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds | UnityEngine.Rendering.MeshUpdateFlags.DontNotifyMeshUsers;
        var mesh = new Mesh { name = "Water Mesh", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(vertices, 0, vertices.Length, flags);
        mesh.SetNormals(normals, 0, normals.Length, flags);
        mesh.SetUVs(0, uvs, 0, uvs.Length, flags);
        mesh.SetColors(colors, 0, colors.Length, flags);
        mesh.SetUVs(1, flows, 0, flows.Length, flags);
        mesh.SetUVs(2, basin, 0, basin.Length, flags);
        mesh.subMeshCount = submeshTriangles.Length;
        for (int i = 0; i < submeshTriangles.Length; i++)
            mesh.SetTriangles(submeshTriangles[i], i, false);
        mesh.bounds = bounds;
        return mesh;
    }
}
