#if UNITY_EDITOR
using System;
using UnityEngine;

/// <summary>From the world to a painted field's own space and back (a field may be moved, turned and scaled).</summary>
public readonly struct GrassSpace
{
    public readonly Matrix4x4 ToWorld, ToField;
    /// <summary>Metres in the world per metre of the field, and its turn around the vertical (radians).</summary>
    public readonly float Scale, Turn;

    public GrassSpace(GrassField field) : this(field.transform, field.Scale) { }

    public GrassSpace(Transform field, float scale)
    {
        ToWorld = field.localToWorldMatrix;
        ToField = ToWorld.inverse;
        Scale = scale;
        Turn = Mathf.Atan2(ToWorld.m02, ToWorld.m22);
    }

    /// <summary>
    /// A tuft that stands somewhere in the world. <paramref name="yaw"/> in radians; <paramref name="height"/> and
    /// <paramref name="width"/>: factors on the size of its type.
    /// </summary>
    public GrassTuft Tuft(Vector3 position, float yaw, float height, float width, Vector3 normal)
    {
        Vector3 at = ToField.MultiplyPoint3x4(position), up = ToField.MultiplyVector(normal).normalized;
        GrassTuft tuft = GrassTuft.At(at.x, at.y, at.z);
        tuft.Yaw = yaw - Turn;
        tuft.Height = height / Scale;
        tuft.Width = width / Scale;
        tuft.NormalX = up.x;
        tuft.NormalZ = up.z;
        // The same tuft gets the same number again, whenever it is converted.
        uint state = GrassScatter.Hash((uint)Mathf.RoundToInt(at.x * 1000f), (uint)Mathf.RoundToInt(at.z * 1000f), 17u);
        tuft.Random = GrassScatter.Next(ref state);
        return tuft;
    }
}

/// <summary>
/// Finds the ground under the places of a field for the painting tools: on one surface (the Terrain or collider a stroke
/// began on) or on whatever is there, not on steep slopes, and not where something stands on or lies over the ground - a
/// house, a road, a rock.
/// </summary>
public sealed class GrassSurface
{
    /// <summary>Grass grows on this collider only (null: on everything in <see cref="Layers"/>).</summary>
    public Collider Only { get; set; }
    public LayerMask Layers { get; set; } = Physics.DefaultRaycastLayers;
    /// <summary>Steepest ground, degrees.</summary>
    public float MaxSlope { get; set; } = 50f;
    /// <summary>Free metres a tuft needs above it (0: do not look).</summary>
    public float Headroom { get; set; } = 2f;
    /// <summary>The height in the field's space from which the ground is looked for, downwards.</summary>
    public float Top { get; set; } = 1000f;

    /// <summary>Colliders that are not there for this tool (null: every one is).</summary>
    public Predicate<Collider> Ignore { get; set; }

    private readonly PhysicsScene physics;
    private readonly GrassSpace space;
    private readonly Vector3 up;
    private readonly Collider[] around = new Collider[8];

    public GrassSurface(GrassField field) : this(field.gameObject, new GrassSpace(field)) { }

    public GrassSurface(GameObject field, in GrassSpace space)
    {
        physics = field.scene.GetPhysicsScene();
        this.space = space;
        up = space.ToWorld.MultiplyVector(Vector3.up).normalized;
        Physics.SyncTransforms(); // objects moved a moment ago
    }

    /// <summary>Is there ground for grass at this place? (A <see cref="GrassGround"/>.)</summary>
    public bool Find(float x, float z, out float y, out float normalX, out float normalZ)
    {
        y = normalX = normalZ = 0f;
        if (!Drop(x, z, out Vector3 point, out Vector3 normal, out Collider ground)) return false;
        if (Vector3.Angle(normal, Vector3.up) > MaxSlope || Covered(point, ground)) return false;
        Vector3 at = space.ToField.MultiplyPoint3x4(point), n = space.ToField.MultiplyVector(normal).normalized;
        y = at.y;
        normalX = n.x;
        normalZ = n.z;
        return true;
    }

    /// <summary>The ground at a place of the field, in the world, whatever its slope and whatever stands on it.</summary>
    public bool Drop(float x, float z, out Vector3 point, out Vector3 normal, out Collider ground)
    {
        Vector3 from = space.ToWorld.MultiplyPoint3x4(new Vector3(x, Top, z));
        ground = Only;
        if (Only is TerrainCollider only) return OnTerrain(only, from, out point, out normal);
        var ray = new Ray(from, -up);
        RaycastHit hit;
        if (Only != null ? !Only.Raycast(ray, out hit, Mathf.Infinity)
            : !Raycast(physics, from, -up, Mathf.Infinity, Layers, Ignore, out hit))
        {
            point = normal = default;
            return false;
        }
        ground = hit.collider;
        // A Terrain's trees belong to its collider: grass stands beneath them, not on them.
        if (ground is TerrainCollider terrain) return OnTerrain(terrain, from, out point, out normal);
        point = hit.point;
        normal = hit.normal;
        return true;
    }

    /// <summary>The first thing on the way that is not ignored.</summary>
    public static bool Raycast(in PhysicsScene physics, Vector3 from, Vector3 way, float length, int layers, Predicate<Collider> ignore, out RaycastHit hit)
    {
        for (int tries = 0; tries < 64; tries++)
        {
            if (!physics.Raycast(from, way, out hit, length, layers, QueryTriggerInteraction.Ignore)) return false;
            if (ignore == null || !ignore(hit.collider)) return true;
            // On from there, a hair behind it.
            float step = hit.distance + 0.001f;
            from += way * step;
            length -= step;
        }
        hit = default;
        return false;
    }

    /// <summary>The surface of a Terrain at a place in the world (false: beside it, or in a hole).</summary>
    public static bool OnTerrain(TerrainCollider collider, Vector3 at, out Vector3 point, out Vector3 normal)
    {
        point = at;
        normal = Vector3.up;
        var terrain = collider.GetComponent<Terrain>();
        TerrainData data = terrain != null ? terrain.terrainData : collider.terrainData;
        if (data == null) return false;
        Vector3 origin = terrain != null ? terrain.GetPosition() : collider.transform.position, size = data.size;
        float u = (at.x - origin.x) / size.x, v = (at.z - origin.z) / size.z;
        if (!(u >= 0f && u <= 1f && v >= 0f && v <= 1f)) return false;
        int holes = data.holesResolution;
        if (data.IsHole(Mathf.Clamp((int)(u * holes), 0, holes - 1), Mathf.Clamp((int)(v * holes), 0, holes - 1))) return false;
        point.y = origin.y + data.GetInterpolatedHeight(u, v);
        normal = data.GetInterpolatedNormal(u, v);
        return true;
    }

    private bool Covered(Vector3 point, Collider ground)
    {
        if (Headroom <= 0f) return false;
        // The first thing from above should be the ground itself. A road may lie only a finger above it.
        if (Raycast(physics, point + up * Headroom, -up, Headroom + 0.02f, Physics.DefaultRaycastLayers, Ignore, out RaycastHit hit)
            && (hit.collider != ground || (hit.point - point).sqrMagnitude > 0.01f)) return true;
        // Rays do not see a solid they start in (the box around a house).
        int count = physics.OverlapSphere(point + up * 0.12f, 0.03f, around, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
            if (around[i] != ground && (Ignore == null || !Ignore(around[i]))) return true;
        return false;
    }
}
#endif
