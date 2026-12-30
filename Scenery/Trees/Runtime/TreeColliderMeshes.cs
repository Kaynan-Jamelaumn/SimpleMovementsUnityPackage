using System.Collections.Generic;
using UnityEngine;

/// <summary>Gives the meshes back that were made for the mesh colliders of a <see cref="TreeField"/>, together with them.</summary>
[AddComponentMenu("")]
internal sealed class TreeColliderMeshes : MonoBehaviour
{
    internal List<Mesh> Meshes;

    private void OnDestroy()
    {
        if (Meshes == null) return;
        foreach (Mesh mesh in Meshes) GrassType.Discard(mesh);
        Meshes = null;
    }
}
