using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>How a prop stands in a room: what it blocks and what may share its place.</summary>
    public enum PropBody : byte
    {
        /// <summary>Stands on the floor, in the way.</summary>
        Solid = 0,
        /// <summary>Lies on the floor and is walked over (traps, bones, rugs, plates).</summary>
        Flat = 1,
        /// <summary>Hangs on a wall, its back against it (torches, banners, paintings).</summary>
        Wall = 2,
        /// <summary>Hangs from the ceiling or floats (chandeliers, pendulums, stalactites).</summary>
        Hanging = 3,
        /// <summary>Covers the floor: other things may stand on it (rugs).</summary>
        Cover = 4,
    }

    /// <summary>
    /// The room a prop takes: the box round it in meters, relative to its pivot, facing +z. The furnishing step uses it to
    /// put things right against the wall, side by side without overlapping, and never across a way through. The built-in props
    /// say how large they are (<see cref="PropModels"/>); prefabs are measured when the profile is compiled.
    /// </summary>
    public struct PropBox
    {
        public Vector3 Min, Max;
        public PropBody Body;

        public PropBox(float x0, float x1, float y0, float y1, float z0, float z1, PropBody body)
        {
            Min = new Vector3(x0, y0, z0);
            Max = new Vector3(x1, y1, z1);
            Body = body;
        }

        public float Width => Max.x - Min.x;
        public float Depth => Max.z - Min.z;
        /// <summary>From the pivot to its back (what goes against a wall).</summary>
        public float Back => -Min.z;

        /// <summary>
        /// The room a prefab (with all its <paramref name="versions"/>) takes, measured from its meshes - main thread only.
        /// It is treated like its <paramref name="placeholder"/> (stands, lies, hangs...), unless it plainly hangs well above
        /// the floor or lies flat on it. Without a prefab, or one without meshes, the placeholder's own size.
        /// Children named "Active" (a jet's flame, a vent's cloud) and inactive ones don't count.
        /// </summary>
        public static PropBox Measure(GameObject prefab, GameObject[] versions, DungeonPrimitive placeholder, PropPlacement placement, float height)
        {
            PropBox like = Of(placeholder);
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = -min;
            if (versions != null && versions.Length > 0)
            {
                foreach (GameObject v in versions)
                    if (v != null)
                        Grow(v.transform, Matrix4x4.Scale(v.transform.localScale), ref min, ref max);
            }
            else if (prefab != null)
                Grow(prefab.transform, Matrix4x4.Scale(prefab.transform.localScale), ref min, ref max);
            if (min.x > max.x)
                return like;

            var box = new PropBox { Min = min, Max = max, Body = like.Body };
            if (like.Body == PropBody.Solid || like.Body == PropBody.Flat)
            {
                bool wall = placement == PropPlacement.WallAdjacent || placement == PropPlacement.BackWall || placement == PropPlacement.Corner ||
                            placement == PropPlacement.CorridorWall || placement == PropPlacement.Flanking;
                if (min.y + height > 0.9f)
                    box.Body = wall ? PropBody.Wall : PropBody.Hanging;
                else if (max.y + height < 0.12f)
                    box.Body = PropBody.Flat;
            }
            return box;
        }

        private static void Grow(Transform t, Matrix4x4 toRoot, ref Vector3 min, ref Vector3 max)
        {
            Mesh mesh = null;
            Bounds bounds = default;
            if (t.TryGetComponent(out MeshFilter filter) && t.TryGetComponent(out MeshRenderer renderer) && renderer.enabled)
            {
                mesh = filter.sharedMesh;
                if (mesh != null)
                    bounds = mesh.bounds;
            }
            else if (t.TryGetComponent(out SkinnedMeshRenderer skin) && skin.enabled)
            {
                mesh = skin.sharedMesh;
                bounds = skin.localBounds;
            }
            if (mesh != null)
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    corner = toRoot.MultiplyPoint3x4(corner);
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                }
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                if (child.gameObject.activeSelf && child.name != "Active")
                    Grow(child, toRoot * Matrix4x4.TRS(child.localPosition, child.localRotation, child.localScale), ref min, ref max);
            }
        }

        /// <summary>The size of a built-in prop (see <see cref="PropModels"/>).</summary>
        public static PropBox Of(DungeonPrimitive kind) =>
            PropModels.TryGet(kind, out PropModels.Model model) ? model.Box : new PropBox(-0.4f, 0.4f, 0f, 1f, -0.4f, 0.4f, PropBody.Solid);
    }
}
