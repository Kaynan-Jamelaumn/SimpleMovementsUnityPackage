using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A burst or a stream of low-poly puffs - flames, venom, web, dust - drawn by the "SimpleMovements/Creature Effect" shader: the
/// mesh holds the puffs, the shader moves them, and this tells it how long ago it started. Works in the ability system's pools:
/// it starts again whenever it is switched on.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
[AddComponentMenu("SimpleMovements/Mobs/Creature Effect")]
public class CreatureEffect : MonoBehaviour
{
    [Tooltip("How many puffs it is made of (8 triangles each).")]
    [SerializeField, Range(8, 400)] private int puffs = 120;

    private static readonly Dictionary<int, Mesh> meshes = new Dictionary<int, Mesh>();
    private static readonly int AgeId = Shader.PropertyToID("_Age");
    private static MaterialPropertyBlock block;

    private Renderer picture;
    private float age;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        meshes.Clear();
        block = null;
    }

    private void OnEnable()
    {
        GetComponent<MeshFilter>().sharedMesh = MeshOf(puffs);
        picture = GetComponent<Renderer>();
        age = 0f;
        Show();
    }

    private void LateUpdate()
    {
        age += Time.deltaTime;
        Show();
    }

    private void Show()
    {
        block ??= new MaterialPropertyBlock();
        picture.GetPropertyBlock(block);
        block.SetFloat(AgeId, age);
        picture.SetPropertyBlock(block);
    }

    /// <summary><paramref name="count"/> little octahedra in one mesh; each carries four numbers of its own the shader throws it with.</summary>
    private static Mesh MeshOf(int count)
    {
        if (meshes.TryGetValue(count, out Mesh mesh) && mesh != null)
            return mesh;
        Vector3[] corners = { Vector3.up, Vector3.forward, Vector3.right, Vector3.back, Vector3.left, Vector3.down };
        int[] faces = { 0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1, 5, 2, 1, 5, 3, 2, 5, 4, 3, 5, 1, 4 };
        var vertices = new Vector3[count * corners.Length];
        var seeds = new Vector4[vertices.Length];
        var triangles = new int[count * faces.Length];
        var random = new System.Random(7);
        for (int i = 0; i < count; i++)
        {
            // Evenly spread in time, so that a stream never stutters; everything else at random.
            var seed = new Vector4((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble(), (i + (float)random.NextDouble()) / count);
            for (int k = 0; k < corners.Length; k++)
            {
                vertices[i * corners.Length + k] = corners[k];
                seeds[i * corners.Length + k] = seed;
            }
            for (int k = 0; k < faces.Length; k++)
                triangles[i * faces.Length + k] = i * corners.Length + faces[k];
        }
        mesh = new Mesh { name = $"Creature Effect ({count} puffs)", hideFlags = HideFlags.DontSave, vertices = vertices, triangles = triangles };
        mesh.SetUVs(0, new List<Vector4>(seeds));
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 16f); // the shader moves them: never culled by their small mesh
        mesh.UploadMeshData(true);
        meshes[count] = mesh;
        return mesh;
    }
}
