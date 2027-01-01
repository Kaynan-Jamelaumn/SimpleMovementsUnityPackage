using UnityEngine;

/// <summary>
/// Lays a creature's model on the ground it stands on: the body tilts along the line between its front and its hind feet, so
/// a crocodile six metres long lies on a slope instead of sticking out of it. In the air and in water it banks into turns and
/// lifts or drops its nose as it climbs or dives. On the model (a child of the mob), never on the root; only what is seen
/// moves, on every machine alike.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Mobs/Creature Footing")]
public class CreatureFooting : MonoBehaviour
{
    [Tooltip("Metres from its middle to its front feet.")]
    [SerializeField, Min(0.05f)] private float front = 0.6f;
    [Tooltip("Metres from its middle to its hind feet.")]
    [SerializeField, Min(0.05f)] private float back = 0.6f;
    [Tooltip("Metres from its middle to the feet of one side.")]
    [SerializeField, Min(0.02f)] private float side = 0.2f;
    [Tooltip("It tilts no further than this (degrees).")]
    [SerializeField, Range(0f, 60f)] private float steepest = 35f;
    [Tooltip("Flying or swimming: how far it leans into a fast turn (degrees).")]
    [SerializeField, Range(0f, 60f)] private float bank = 12f;
    [Tooltip("Flying or swimming: how far its nose goes up or down with a steep climb or dive (degrees).")]
    [SerializeField, Range(0f, 60f)] private float climb = 15f;
    [Tooltip("How quickly the body follows (higher = snappier).")]
    [SerializeField, Min(1f)] private float follow = 7f;
    [Tooltip("Further from the camera than this it stands level (metres).")]
    [SerializeField, Min(1f)] private float within = 70f;

    private Transform root;
    private MobMovementStateMachine machine;
    private float pitch, roll, lift;               // now
    private float wantPitch, wantRoll, wantLift;   // where it is going
    private float next;
    private Vector3 lastPosition;
    private float lastYaw;

    private void OnEnable()
    {
        machine = GetComponentInParent<MobMovementStateMachine>();
        root = machine != null ? machine.transform : transform.parent;
        if (root == null)
        {
            enabled = false;
            return;
        }
        lastPosition = root.position;
        lastYaw = root.eulerAngles.y;
        next = Time.time + Random.value * 0.1f; // not every creature in the same frame
    }

    private void OnDisable()
    {
        transform.localRotation = Quaternion.identity;
        transform.localPosition = Vector3.zero;
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
            return;
        if (machine != null && machine.IsOffTheGround)
        {
            Vector3 moved = (root.position - lastPosition) / dt;
            float turn = Mathf.DeltaAngle(lastYaw, root.eulerAngles.y) / dt;
            wantRoll = -Mathf.Clamp(turn / 110f, -1f, 1f) * bank;
            float flat = new Vector2(moved.x, moved.z).magnitude;
            wantPitch = Mathf.Clamp(moved.y / (flat + 2f), -1f, 1f) * climb;
            wantLift = 0f;
            next = 0f;
        }
        else if (Time.time >= next)
        {
            next = Time.time + 0.1f;
            Feel();
        }
        lastPosition = root.position;
        lastYaw = root.eulerAngles.y;

        float t = 1f - Mathf.Exp(-follow * dt);
        pitch = Mathf.Lerp(pitch, wantPitch, t);
        roll = Mathf.Lerp(roll, wantRoll, t);
        lift = Mathf.Lerp(lift, wantLift, t);
        transform.localRotation = Quaternion.Euler(-pitch, 0f, roll);
        transform.localPosition = new Vector3(0f, lift, 0f);
    }

    /// <summary>Feels the ground under its feet.</summary>
    private void Feel()
    {
        wantPitch = wantRoll = wantLift = 0f;
        Camera camera = Camera.main;
        Vector3 at = root.position;
        if (camera != null && (camera.transform.position - at).sqrMagnitude > within * within)
            return;
        Vector3 scale = root.lossyScale;
        float f = front * Mathf.Abs(scale.z), b = back * Mathf.Abs(scale.z), s = side * Mathf.Abs(scale.x);
        Vector3 ahead = Vector3.ProjectOnPlane(root.forward, Vector3.up).normalized, right = Vector3.Cross(Vector3.up, ahead);
        Slope(HeightAt(at + ahead * f, at.y, f), HeightAt(at - ahead * b, at.y, b), HeightAt(at + right * s, at.y, s), HeightAt(at - right * s, at.y, s),
            f, b, s, steepest, out wantPitch, out wantRoll, out wantLift);
        if (Mathf.Abs(scale.y) > 1e-3f)
            wantLift /= Mathf.Abs(scale.y);
    }

    /// <summary>The ground's height at a point, as metres above <paramref name="y"/>; level where there is none, or a step it would not stand on.</summary>
    private static float HeightAt(Vector3 point, float y, float reach)
    {
        point.y = y;
        float most = Mathf.Max(0.35f, reach * 1.2f);
        return CombatQuery.GroundHeight(point, out float ground, most, most) && Mathf.Abs(ground - y) <= most ? ground - y : 0f;
    }

    /// <summary>
    /// How a body lies on four points of ground (metres above its middle): its nose up by <paramref name="pitch"/> and its right
    /// side up by <paramref name="roll"/> (degrees, no more than <paramref name="steepest"/>), raised by <paramref name="lift"/>
    /// where the ground under its middle is lower than the line between its feet.
    /// </summary>
    public static void Slope(float ahead, float behind, float right, float left, float front, float back, float side, float steepest, out float pitch, out float roll, out float lift)
    {
        float length = Mathf.Max(1e-3f, front + back);
        pitch = Mathf.Clamp(Mathf.Atan2(ahead - behind, length) * Mathf.Rad2Deg, -steepest, steepest);
        roll = Mathf.Clamp(Mathf.Atan2(right - left, Mathf.Max(1e-3f, 2f * side)) * Mathf.Rad2Deg, -steepest * 0.6f, steepest * 0.6f);
        lift = Mathf.Clamp(behind + (ahead - behind) * back / length, 0f, 0.25f * length);
    }
}
