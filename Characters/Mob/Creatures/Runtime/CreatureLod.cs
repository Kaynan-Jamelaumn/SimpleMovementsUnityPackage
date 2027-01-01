using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Draws a creature with as few triangles as the picture needs. The LOD Group on the same object picks the mesh by how large the
/// creature is on the screen - about 45,000 triangles close up, under 2,000 far away. This adds what a LOD Group cannot know:
/// <list type="bullet">
/// <item><b>Hidden</b> behind a wall, a hill or a house, it is drawn with its coarsest mesh (its shadow may still be seen).</item>
/// <item><b>Mostly covered</b>, it is drawn one level coarser.</item>
/// <item>As soon as any part of it comes into view the fine mesh is back.</item>
/// </list>
/// It looks at a few points of the body in turn, one or two rays a frame, only while the creature is in the picture and near
/// enough for it to matter. Characters, triggers and things one can see through (glass, foliage, invisible walls) hide nothing.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(LODGroup))]
[AddComponentMenu("SimpleMovements/Mobs/Creature Level Of Detail")]
public class CreatureLod : MonoBehaviour
{
    [Tooltip("Draw it with its coarsest mesh while something solid hides it.")]
    [SerializeField] private bool lessWhenHidden = true;
    [Tooltip("Seen this much or less (a share of the points below), it is drawn one level coarser. 0 = only when it is hidden altogether.")]
    [SerializeField, Range(0f, 0.9f)] private float coveredShare = 0.34f;
    [Tooltip("Seconds it must be out of sight before its detail goes: passing a tree changes nothing.")]
    [SerializeField, Min(0f)] private float hiddenAfter = 0.25f;
    [Tooltip("Further away than this only its size on the screen counts (metres).")]
    [SerializeField, Min(0f)] private float checkWithin = 90f;
    [Tooltip("What can hide it. Nothing = Combat Settings ▸ Obstacle Layers.")]
    [SerializeField] private LayerMask hiddenBy = 0;
    [Tooltip("Points of its body to look for (bones: head, back, tail, feet). Empty = the corners of its size.")]
    [SerializeField] private Transform[] points = new Transform[0];

    /// <summary>Rays all creatures together may cast in one frame.</summary>
    public static int RaysPerFrame = 48;

    /// <summary>Off: only the LOD Groups decide (a graphics option, a comparison).</summary>
    public static bool HidingCounts = true;

    private static float detailDistance = 1f;
    private static readonly List<CreatureLod> all = new List<CreatureLod>();
    private static readonly RaycastHit[] hits = new RaycastHit[24];
    private static readonly Dictionary<Collider, bool> solid = new Dictionary<Collider, bool>();
    private static Camera view;
    private static int frame = -1, raysLeft;

    private LODGroup group;
    private Renderer[][] meshes;
    private float[] heights;
    private float baseSize;
    private int forced = -1;
    private int level;
    private float covered = 1f;
    private Vector3 lastEye;
    private CreatureSight sight;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        all.Clear();
        solid.Clear();
        view = null;
        frame = -1;
        detailDistance = 1f;
        HidingCounts = true;
        RaysPerFrame = 48;
    }

    /// <summary>
    /// How far away the fine meshes are kept, for every creature: 2 = twice as far, 0.5 = half as far (a graphics option). It
    /// multiplies the project's own LOD Bias (Project Settings ▸ Quality).
    /// </summary>
    public static float DetailDistance
    {
        get => detailDistance;
        set
        {
            detailDistance = Mathf.Clamp(value, 0.1f, 10f);
            for (int i = 0; i < all.Count; i++)
                all[i].ApplyDetail();
        }
    }

    /// <summary>The level it is drawn with now (0 = the finest, -1 = too far away to be drawn).</summary>
    public int Level => forced >= 0 ? forced : level;

    /// <summary>Something solid hides it from the camera.</summary>
    public bool IsHidden => sight.Hidden(hiddenAfter);

    /// <summary>The share of it that was seen lately (0..1).</summary>
    public float SeenShare => covered;

    /// <summary>Triangles of the mesh it is drawn with now.</summary>
    public int Triangles => meshes != null && Level >= 0 && Level < meshes.Length ? TrianglesOf(meshes[Level]) : 0;

    private void Awake()
    {
        group = GetComponent<LODGroup>();
        LOD[] lods = group.GetLODs();
        meshes = new Renderer[lods.Length][];
        heights = new float[lods.Length];
        for (int i = 0; i < lods.Length; i++)
        {
            meshes[i] = lods[i].renderers ?? new Renderer[0];
            heights[i] = lods[i].screenRelativeTransitionHeight;
        }
        baseSize = group.size;
        sight.Reset(PointCount);
    }

    private void OnEnable()
    {
        all.Add(this);
        ApplyDetail();
        sight.Reset(PointCount);
    }

    private void OnDisable()
    {
        all.Remove(this);
        Force(-1);
    }

    private void ApplyDetail()
    {
        if (group != null && baseSize > 0f)
            group.size = baseSize * detailDistance;
    }

    private void LateUpdate()
    {
        Camera camera = ViewCamera();
        if (camera == null || meshes.Length < 2)
        {
            Force(-1);
            return;
        }
        Vector3 eye = camera.transform.position;
        Vector3 centre = transform.TransformPoint(group.localReferencePoint);
        float distance = Vector3.Distance(eye, centre);
        level = CreatureSight.LevelFor(ScreenHeight(camera, distance), heights);

        // Nothing to save, nothing to see, or nothing to find out.
        if (!lessWhenHidden || !HidingCounts || level < 0 || level >= meshes.Length - 1 || distance > checkWithin || !InPicture())
        {
            covered = 1f;
            sight.Reset(PointCount);
            Force(-1);
            return;
        }
        if ((eye - lastEye).sqrMagnitude > 9f)
            sight.Reset(PointCount); // the camera jumped: what was hidden from there may not be hidden from here
        lastEye = eye;

        sight.Wait(Time.deltaTime);
        // Out of sight it is looked for twice as often, so that it is whole again before it steps out.
        int looks = forced >= 0 ? 2 : 1;
        for (int i = 0; i < looks && TakeRay(); i++)
            sight.Look(CanSee(eye, PointAt(sight.Next)));
        covered = sight.Share;
        Force(CreatureSight.Choose(level, meshes.Length, sight.Hidden(hiddenAfter), covered, coveredShare));
    }

    private void Force(int to)
    {
        if (to == forced || group == null)
            return;
        forced = to;
        group.ForceLOD(to);
    }

    // ------------------------------------------------------------------ the picture
    private static Camera ViewCamera()
    {
        if (view == null || !view.isActiveAndEnabled)
            view = Camera.main;
        return view;
    }

    /// <summary>The share of the screen's height it fills, as its LOD Group works it out.</summary>
    private float ScreenHeight(Camera camera, float distance)
    {
        Vector3 scale = transform.lossyScale;
        float size = group.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
        float half = camera.orthographic ? camera.orthographicSize : distance * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        return half <= 1e-4f ? 1f : size * 0.5f / half * QualitySettings.lodBias;
    }

    private bool InPicture()
    {
        for (int i = 0; i < meshes.Length; i++)
            for (int k = 0; k < meshes[i].Length; k++)
                if (meshes[i][k] != null && meshes[i][k].isVisible)
                    return true;
        return false;
    }

    private static int TrianglesOf(Renderer[] renderers)
    {
        int n = 0;
        for (int i = 0; i < renderers.Length; i++)
        {
            Mesh mesh = renderers[i] is SkinnedMeshRenderer skinned ? skinned.sharedMesh
                : renderers[i] != null && renderers[i].TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            if (mesh != null)
                for (int s = 0; s < mesh.subMeshCount; s++)
                    n += (int)(mesh.GetIndexCount(s) / 3);
        }
        return n;
    }

    // ------------------------------------------------------------------ looking
    private int PointCount => points != null && points.Length > 0 ? Mathf.Min(points.Length, CreatureSight.MaxPoints) : 7;

    private Vector3 PointAt(int i)
    {
        if (points != null && points.Length > 0)
            return points[i] != null ? points[i].position : transform.position;
        // The middle, and the six ends of its size.
        float reach = baseSize * 0.42f;
        Vector3 offset = i == 0 ? Vector3.zero : i < 3 ? Vector3.forward * (i == 1 ? reach : -reach) : i < 5 ? Vector3.right * (i == 3 ? reach * 0.5f : -reach * 0.5f)
            : Vector3.up * (i == 5 ? reach * 0.5f : -reach * 0.3f);
        return transform.TransformPoint(group.localReferencePoint + offset);
    }

    private static bool TakeRay()
    {
        if (frame != Time.frameCount)
        {
            frame = Time.frameCount;
            raysLeft = RaysPerFrame;
        }
        return raysLeft-- > 0;
    }

    private bool CanSee(Vector3 eye, Vector3 point)
    {
        Vector3 way = point - eye;
        float distance = way.magnitude;
        if (distance < 0.3f)
            return true;
        int mask = hiddenBy.value != 0 ? hiddenBy.value : CombatSettings.Instance.obstacleLayers.value;
        int n = ScenePhysics.RaycastNonAlloc(eye, way / distance, hits, distance - 0.1f, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (hits[i].collider != null && Hides(hits[i].collider))
                return false;
        return true;
    }

    /// <summary>Can one not see through it? Remembered for each collider.</summary>
    private static bool Hides(Collider c)
    {
        if (solid.TryGetValue(c, out bool hides))
            return hides;
        if (solid.Count > 4096)
            solid.Clear(); // colliders come and go with the world around the player
        hides = c is TerrainCollider || (CombatEntity.Resolve(c) == null && HasSolidLook(c));
        solid[c] = hides;
        return hides;
    }

    private static bool HasSolidLook(Collider c)
    {
        Renderer r = c.GetComponentInParent<Renderer>();
        if (r == null) r = c.GetComponentInChildren<Renderer>();
        if (r == null)
        {
            // A collider beside its model: a building with levels of detail. Anything else without a picture is an invisible wall.
            LODGroup building = c.GetComponentInParent<LODGroup>();
            return building != null;
        }
        Material m = r.sharedMaterial;
        return m == null || m.renderQueue < (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (!Application.isPlaying || group == null)
            return;
        Gizmos.color = IsHidden ? new Color(1f, 0.35f, 0.2f) : new Color(0.4f, 1f, 0.5f);
        for (int i = 0; i < PointCount; i++)
            Gizmos.DrawWireSphere(PointAt(i), 0.06f);
    }
#endif
}
