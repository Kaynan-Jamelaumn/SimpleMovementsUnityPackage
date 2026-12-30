using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Turns the main camera a little while it draws, and only then: the picture shakes, spins and jolts with what the
/// character's eyes and body do, while the camera itself - what the game aims with, what the camera scripts move - is
/// never touched. The crosshair stays on the true aim and the world moves around it, which is what makes shaking eyes
/// or a sneeze hard to fight through.
/// <para>The turn is put on in the render pipeline's begin-camera event (before culling and before the view matrix is
/// taken) and taken off in its end event; cameras parented under the main camera (an overlay camera of a URP camera
/// stack, a weapon camera) turn with it. Also draws the second picture of double vision with a camera of its own.</para>
/// </summary>
internal static class SightCamera
{
    private static Quaternion offset = Quaternion.identity, weather = Quaternion.identity;
    private static bool hooked;

    private static Transform appliedTo;
    private static Camera appliedFor;
    private static Quaternion savedRotation;
    private static Quaternion appliedRotation;

    private static readonly Dictionary<Camera, Transform> rootOf = new Dictionary<Camera, Transform>(ReferenceComparer<Camera>.Instance);
    private static int rootsFrame;

    /// <summary>The camera that draws the second picture of double vision, and the one whose view it copies.</summary>
    public static Camera Ghost, GhostSource;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Unhook();
        offset = weather = Quaternion.identity;
        appliedTo = null;
        appliedFor = null;
        rootOf.Clear();
        Ghost = null;
        GhostSource = null;
    }

    /// <summary>The turn the picture gets on top of the camera's own (identity = none).</summary>
    public static Quaternion Offset
    {
        get => offset;
        set
        {
            offset = value;
            if (!hooked && (!IsIdentity(value) || Ghost != null))
                Hook();
        }
    }

    /// <summary>What the weather adds to it: gusts, a tornado, lightning next to the player (identity = none).</summary>
    public static Quaternion Weather
    {
        get => weather;
        set
        {
            weather = value;
            if (!hooked && !IsIdentity(value))
                Hook();
        }
    }

    private static Quaternion Turn => offset * weather;

    /// <summary>Is the picture turned at all?</summary>
    public static bool Turned => !IsIdentity(offset) || !IsIdentity(weather);

    private static bool IsIdentity(Quaternion q) => Mathf.Abs(q.x) < 1e-6f && Mathf.Abs(q.y) < 1e-6f && Mathf.Abs(q.z) < 1e-6f;

    /// <summary>
    /// Where <paramref name="world"/> is drawn on the screen of <paramref name="cam"/>, turned picture included (for
    /// labels drawn over the world: names over players stay on their heads while the picture shakes).
    /// </summary>
    public static Vector3 ScreenPoint(Camera cam, Vector3 world)
    {
        if (cam == null)
            return Vector3.zero;
        if (!Turned || !GameSettings.IsMainView(cam))
            return cam.WorldToScreenPoint(world);
        // The turned camera sees P where the plain camera sees C + q·o⁻¹·q⁻¹·(P - C).
        Transform t = cam.transform;
        Vector3 c = t.position;
        Quaternion q = t.rotation;
        Vector3 seen = c + q * (Quaternion.Inverse(Turn) * (Quaternion.Inverse(q) * (world - c)));
        return cam.WorldToScreenPoint(seen);
    }

    /// <summary>Puts the camera back if a render did not end (an exception in between): called once a frame.</summary>
    public static void Settle()
    {
        if (appliedTo == null)
            return;
        // Something moved it since (its own scripts): theirs stays. Otherwise back to where it was.
        if (appliedTo.localRotation == appliedRotation)
            appliedTo.localRotation = savedRotation;
        appliedTo = null;
        appliedFor = null;
    }

    public static void Hook()
    {
        if (hooked)
            return;
        hooked = true;
        RenderPipelineManager.beginCameraRendering += OnBegin;
        RenderPipelineManager.endCameraRendering += OnEnd;
        RenderPipelineManager.endContextRendering += OnEndContext;
#if !UNITY_7000_0_OR_NEWER
        Camera.onPreCull += OnPreCull; // the Built-in render pipeline (gone from Unity 7000 on)
        Camera.onPostRender += OnPostRender;
#endif
    }

    public static void Unhook()
    {
        if (!hooked)
            return;
        hooked = false;
        RenderPipelineManager.beginCameraRendering -= OnBegin;
        RenderPipelineManager.endCameraRendering -= OnEnd;
        RenderPipelineManager.endContextRendering -= OnEndContext;
#if !UNITY_7000_0_OR_NEWER
        Camera.onPreCull -= OnPreCull;
        Camera.onPostRender -= OnPostRender;
#endif
    }

    private static void OnBegin(ScriptableRenderContext context, Camera cam) => Begin(cam);
    private static void OnEnd(ScriptableRenderContext context, Camera cam) => End(cam);
    private static void OnEndContext(ScriptableRenderContext context, List<Camera> cameras) => Settle();
#if !UNITY_7000_0_OR_NEWER
    private static void OnPreCull(Camera cam) => Begin(cam);
    private static void OnPostRender(Camera cam) => End(cam);
#endif

    /// <summary>
    /// Turns the camera for the picture it is about to draw. What works out in the same event what a camera sees (the
    /// grass) calls it first: whose turn comes first in that event is a matter of chance. A second call changes nothing.
    /// </summary>
    internal static void Begin(Camera cam)
    {
        if (cam == null)
            return;
        if (Ghost != null && cam == Ghost)
        {
            PoseGhost();
            return;
        }
        if (!Turned || appliedTo != null)
            return;
        Transform root = RootOf(cam);
        if (root == null)
            return;
        savedRotation = root.localRotation;
        root.rotation = root.rotation * Turn;
        appliedRotation = root.localRotation;
        appliedTo = root;
        appliedFor = cam;
    }

    private static void End(Camera cam)
    {
        if (appliedTo == null || cam != appliedFor)
            return;
        appliedTo.localRotation = savedRotation;
        appliedTo = null;
        appliedFor = null;
    }

    /// <summary>The main camera that <paramref name="cam"/> is or is parented under (null: neither).</summary>
    private static Transform RootOf(Camera cam)
    {
        if (cam.cameraType != CameraType.Game)
            return null;
        if (GameSettings.IsMainView(cam))
            return cam.transform;
        if (cam.targetTexture != null)
            return null;
        // Looked up once a second per camera: parents rarely change.
        if (Time.frameCount - rootsFrame > 60)
        {
            rootsFrame = Time.frameCount;
            rootOf.Clear();
        }
        if (rootOf.TryGetValue(cam, out Transform found))
            return found;
        found = null;
        Transform parent = cam.transform.parent;
        Camera above = parent != null ? parent.GetComponentInParent<Camera>() : null;
        if (above != null && GameSettings.IsMainView(above))
            found = above.transform;
        rootOf[cam] = found;
        return found;
    }

    /// <summary>The double-vision camera sees exactly what the main camera draws (turn included).</summary>
    private static void PoseGhost()
    {
        Camera source = GhostSource;
        if (source == null)
            return;
        Transform from = source.transform;
        Ghost.transform.SetPositionAndRotation(from.position, from.rotation * Turn);
    }
}
