using UnityEngine;
using UnityEngine.Assertions;
/// <summary>
/// Applies gravity and camera-based rotation to the player, keeps it on the ground, and answers "is the player on the
/// ground?". Normally the <see cref="MovementStateMachine"/> calls <see cref="BeginStep"/>, <see cref="ApplyGravity(float)"/>
/// and <see cref="ApplyRotation(float, bool)"/> from its simulation step (so a network replay runs them again in the same
/// order); without a running movement machine they run on their own in FixedUpdate and LateUpdate as before.
/// </summary>
/// <remarks>
/// <para>The ground is felt with the round underside of the CharacterController, the shape that really rests on it, from
/// where the controller is (not from the drawn model, which is smoothed in a network session). A single thin ray from the
/// middle of the feet used to miss it on the edge of a step, on a slope and at the lip of a hole: the player was "in the
/// air" there, its fall speed grew while it stood still, and the falling animation started.</para>
/// <para>A character that stands on the ground when a step begins stays on it (<see cref="stayOnGround"/>): walking,
/// running, crouching, dashing and rolling follow bumps, slopes and steps down instead of leaving the ground at each one.
/// A drop higher than a step is still a fall. Jumps, knockbacks and climbing are not held down.</para>
/// <para>On something too steep to stand on (<see cref="maxStandingSlope"/>) the character slides down. The
/// CharacterController alone stops dead there and would hang in the air in a falling pose.</para>
/// </remarks>
public class PlayerMovementController : MonoBehaviour
{
    // Models and Controllers
    [Tooltip("The player's movement settings. Empty = found on this object.")]
    [SerializeField] private PlayerMovementModel model;
    [Tooltip("Camera settings (rotate with camera, first person). Empty = found on this object.")]
    [SerializeField] private PlayerCameraModel cameraModel;
    [Tooltip("Converts input into camera-relative directions. Empty = found on this object.")]
    [SerializeField] private PlayerCameraController cameraController;

    [Header("Ground")]
    [Tooltip("Layers counted as ground. The player's own colliders (hitboxes, weapons) and triggers never count.")]
    [SerializeField] private LayerMask groundLayers = ~0;
    [Tooltip("How far under the body (metres, on top of the CharacterController's Skin Width) the ground may be and still " +
             "count as standing on it.")]
    [SerializeField, Range(0.01f, 0.3f)] private float groundTolerance = 0.05f;
    [Tooltip("Walking, running, crouching, dashing and rolling stay on the ground over bumps, down slopes and down steps " +
             "(as high as the CharacterController's Step Offset). Off: the player leaves the ground for a moment at each one.")]
    [SerializeField] private bool stayOnGround = true;
    [Tooltip("Steepest surface the player can stand on (degrees); it slides down steeper ones. The CharacterController's " +
             "Slope Limit is the steepest it can walk UP.")]
    [SerializeField, Range(30f, 80f)] private float maxStandingSlope = 60f;

    /// <summary>Downward speed (m/s) while standing: keeps the controller pressed to the ground.</summary>
    private const float StandingSpeed = 1f;
    /// <summary>How fast (m/s) a body whose rim is still on the edge of a step is let down onto the next one.</summary>
    private const float StepDownSpeed = 4f;
    /// <summary>Longest horizontal move of one step the ground is followed over (more is a teleport).</summary>
    private const float LongestStep = 3f;

    private static RaycastHit[] hits = new RaycastHit[16];
    private Transform ownRoot;

    // What BeginStep saw, for the ApplyGravity of the same step only (nothing is remembered from one step to the next, so
    // a network replay gets the same result from the same snapshot).
    private bool stepFollows;
    private bool stepStood;
    private Vector3 stepStart;
    private GroundContact stepGround;

    /// <summary>What is under the character (from <see cref="Step"/> on it counts as standing on the ground).</summary>
    public enum Footing
    {
        /// <summary>Nothing within reach: in the air.</summary>
        None,
        /// <summary>It touches something too steep to stand on: it slides down.</summary>
        Steep,
        /// <summary>Between two steps: the rim of the body is on the edge of one, the next is right under its middle.</summary>
        Step,
        /// <summary>It stands on the ground.</summary>
        Standing,
    }

    /// <summary>A surface under the character's body.</summary>
    public struct GroundContact
    {
        /// <summary>Where the body would touch it (world).</summary>
        public Vector3 point;
        /// <summary>The way the surface pushes the body there. On the edge of a step it leans, although the step is flat.</summary>
        public Vector3 normal;
        /// <summary>Metres straight down until the CharacterController's capsule touches it (it stops a Skin Width before).</summary>
        public float gap;
        /// <summary>The collider it belongs to.</summary>
        public Collider collider;

        /// <summary>Shortest distance between the capsule and the surface: the Skin Width while standing.</summary>
        public float Clearance => gap * normal.y;
    }

    // The lower end of the CharacterController's capsule in the world.
    private struct Feet
    {
        public Vector3 ball;    // centre of the round lower end
        public float radius;
        public float skin;
        public float step;      // Step Offset
        public float headroom;  // capsule above the lower ball
    }

    /// <summary>Fills empty references from this object, its children and parents (inspector button).</summary>
    public void AutoAssignReferences()
    {
        if (model == null) model = GetComponentInParent<PlayerMovementModel>();
        if (cameraModel == null) cameraModel = GetComponentInParent<PlayerCameraModel>();
        if (cameraController == null) cameraController = GetComponentInParent<PlayerCameraController>();
        if (model == null) model = GetComponentInChildren<PlayerMovementModel>(true);
        if (cameraModel == null) cameraModel = GetComponentInChildren<PlayerCameraModel>(true);
        if (cameraController == null) cameraController = GetComponentInChildren<PlayerCameraController>(true);
    }

    /// <summary>How far under the body the ground still counts as standing on it (metres, on top of the Skin Width).</summary>
    public float GroundTolerance => groundTolerance;

    /// <summary>Does the player stay on the ground over bumps, slopes and steps (the inspector's Stay On Ground)?</summary>
    public bool StaysOnGround { get => stayOnGround; set => stayOnGround = value; }

    /// <summary>
    /// Set by the <see cref="MovementStateMachine"/> while it applies gravity and rotation from its simulation step:
    /// FixedUpdate and LateUpdate then leave them alone (they would apply twice, outside the simulated tick).
    /// </summary>
    [System.NonSerialized] public bool DrivenBySimulation;

    private void Awake()
    {
        model = this.CheckComponent(model, nameof(model));
        cameraModel = this.CheckComponent(cameraModel, nameof(cameraModel));
        cameraController = this.CheckComponent(cameraController, nameof(cameraController));
    }
    void FixedUpdate()
    {
        if (!DrivenBySimulation)
            ApplyGravity(Time.deltaTime);
    }

    private void LateUpdate()
    {
        if (!DrivenBySimulation)
            ApplyRotation();
    }

    public Vector3 PlayerForwardPosition() => model.PlayerTransform.rotation * Vector3.forward;

    // ------------------------------------------------------------------ the ground

    /// <summary>
    /// Is the player standing on something? Only looks at the place, not at the movement: it is still true in the first
    /// moment of a jump.
    /// </summary>
    public bool IsGrounded() => CheckGround(out _) >= Footing.Step;

    /// <summary>What the character stands on or leans against right now, and where it touches it.</summary>
    public Footing CheckGround(out GroundContact contact)
    {
        if (!TryGetFeet(out Feet feet))
            return CheckGroundByRay(out contact);

        float standing = Mathf.Cos(maxStandingSlope * Mathf.Deg2Rad);
        float near = feet.skin + groundTolerance;

        // A slightly slimmer body than the real one, so a wall it leans against is never in the way.
        if (Sweep(feet, feet.radius * 0.9f, near / standing, standing, out contact) && contact.Clearance <= near)
            return Footing.Standing;

        // Then its full width: only the rim of the body may still be on an edge, or it lies against a steep surface.
        if (!Sweep(feet, feet.radius + feet.skin * 0.9f, near / standing, 0.02f, out contact) || contact.Clearance > near)
            return Footing.None;
        if (contact.normal.y >= standing || IsWedged(feet, contact, standing))
            return Footing.Standing;
        return FloorUnderMiddle(feet, standing) ? Footing.Step : Footing.Steep;
    }

    /// <summary>
    /// Called at the start of a movement step, before anything moves the player: notes whether it stands on the ground,
    /// so <see cref="ApplyGravity(float)"/> at the end of the same step can keep it there.
    /// </summary>
    /// <param name="follow">False while something else decides the height: a knockback or leap, frozen controls, swimming.</param>
    public void BeginStep(bool follow)
    {
        stepFollows = follow && stayOnGround;
        stepStood = stepFollows && !model.SuspendGravity && model.VerticalVelocity <= 0f &&
                    CheckGround(out stepGround) >= Footing.Step;
        stepStart = model.Controller != null ? model.Controller.transform.position : transform.position;
    }

    // The ground a character that stood on it at the start of the step finds again below: a slope it walked down, or a
    // step no higher than it could walk up.
    private bool FindGroundBelow(out GroundContact below)
    {
        below = default;
        if (!TryGetFeet(out Feet feet))
            return false;
        float travelled = Mathf.Min(LongestStep, MovedThisStep().magnitude);
        float steepest = Mathf.Tan(maxStandingSlope * Mathf.Deg2Rad);
        float margin = feet.skin + groundTolerance;
        // Stairs: a fast run passes more than one step at a time.
        float steps = feet.step + Mathf.Min(travelled, feet.step);
        if (!Sweep(feet, feet.radius * 0.9f, Mathf.Max(steps, feet.step + travelled * steepest) + margin, 0.02f, out below))
            return false;
        float steepness = Steepness(below, feet.ball);
        if (steepness > steepest)
            return false; // nothing to stand on down there
        if (below.gap <= steps + margin)
            return true;
        // Further down than that only along a slope: the one it came from or the one it arrives on.
        steepness = Mathf.Max(steepness, Mathf.Min(steepest, Steepness(stepGround, stepStart)));
        return below.gap <= feet.step + travelled * steepness + margin;
    }

    // How far this step has moved the player so far, over the ground.
    private Vector2 MovedThisStep()
    {
        Vector3 moved = model.Controller.transform.position - stepStart;
        return new Vector2(moved.x, moved.z);
    }

    // Metres down per metre forward of the surface itself. A round body meets the edge of a step at a slant although the
    // step is flat, so the surface is looked at just behind the edge.
    private static float Steepness(in GroundContact contact, Vector3 middle)
    {
        if (contact.collider == null)
            return 0f;
        Vector3 normal = contact.normal;
        Vector3 inwards = contact.point - middle;
        inwards.y = 0f;
        inwards = inwards.sqrMagnitude > 1e-4f ? inwards.normalized * 0.03f : Vector3.zero;
        if (contact.collider.Raycast(new Ray(contact.point + inwards + Vector3.up * 0.15f, Vector3.down), out RaycastHit hit, 0.4f))
            normal = hit.normal;
        return normal.y > 0.01f ? new Vector2(normal.x, normal.z).magnitude / normal.y : 0f;
    }

    // The first thing a ball in the lower end of the capsule meets on its way down over about reach metres.
    private bool Sweep(in Feet feet, float radius, float reach, float minUp, out GroundContact contact)
    {
        contact = default;
        // Starts a step above the feet (inside the body), so ground a little inside them is found as well.
        float lift = Mathf.Max(0f, Mathf.Min(feet.step, feet.headroom));
        float slimmer = feet.radius - radius;
        int n = SweepAll(feet.ball + Vector3.up * lift, radius, Vector3.down, lift + reach + 2f * Mathf.Max(0f, slimmer));
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < n; i++)
        {
            RaycastHit h = hits[i];
            // Distance 0: it was already inside the ball at the start (a wall or a character pressed against it).
            if (h.collider == null || h.distance <= 0f || h.distance >= nearest || h.normal.y < minUp || IsOwn(h.collider))
                continue;
            nearest = h.distance;
            contact.point = h.point;
            contact.normal = h.normal;
            contact.gap = Mathf.Max(0f, h.distance - lift - slimmer / h.normal.y);
            contact.collider = h.collider;
        }
        return contact.collider != null;
    }

    private int SweepAll(Vector3 origin, float radius, Vector3 direction, float distance)
    {
        int n;
        while ((n = ScenePhysics.SphereCastNonAlloc(origin, radius, direction, hits, distance, groundLayers, QueryTriggerInteraction.Ignore)) == hits.Length
               && hits.Length < 256)
            hits = new RaycastHit[hits.Length * 2];
        return n;
    }

    // Something to stand on right under the middle of the body, at most a step below the feet.
    private bool FloorUnderMiddle(in Feet feet, float standing)
    {
        int n = ScenePhysics.RaycastNonAlloc(feet.ball, Vector3.down, hits, feet.radius + feet.skin + groundTolerance + feet.step, groundLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
            if (hits[i].collider != null && hits[i].normal.y >= standing && !IsOwn(hits[i].collider))
                return true;
        return false;
    }

    // Held between two steep sides (a crack between rocks): sliding down one of them runs into the other at once.
    private bool IsWedged(in Feet feet, in GroundContact steep, float standing)
    {
        Vector3 slide = SlideDirection(steep.normal);
        int n = SweepAll(feet.ball, feet.radius * 0.9f, slide, feet.radius * 0.1f + feet.skin * 2f + groundTolerance);
        for (int i = 0; i < n; i++)
            if (hits[i].collider != null && hits[i].distance > 0f && hits[i].normal.y < standing &&
                Vector3.Dot(hits[i].normal, slide) < -0.1f && !IsOwn(hits[i].collider))
                return true;
        return false;
    }

    private static Vector3 SlideDirection(Vector3 normal) => Vector3.ProjectOnPlane(Vector3.down, normal).normalized;

    private bool TryGetFeet(out Feet feet)
    {
        feet = default;
        CharacterController cc = model != null ? model.Controller : null;
        if (cc == null)
            return false;
        Transform t = cc.transform;
        Vector3 scale = t.lossyScale;
        feet.radius = Mathf.Max(0.01f, cc.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z)));
        float height = Mathf.Max(feet.radius * 2f, cc.height * Mathf.Abs(scale.y));
        feet.ball = t.TransformPoint(cc.center) + Vector3.down * (height * 0.5f - feet.radius);
        feet.skin = Mathf.Max(0.001f, cc.skinWidth);
        feet.step = Mathf.Max(0f, cc.stepOffset);
        feet.headroom = height - feet.radius * 2f;
        return true;
    }

    // Without a CharacterController (a preview, a half set up prefab): a ray from the shell object.
    private Footing CheckGroundByRay(out GroundContact contact)
    {
        contact = default;
        Transform feet = model != null && model.PlayerShellObject != null ? model.PlayerShellObject.transform : transform;
        if (!ScenePhysics.Raycast(feet.position + Vector3.up * 0.3f, Vector3.down, out RaycastHit hit, 0.3f + groundTolerance, groundLayers, QueryTriggerInteraction.Ignore))
            return Footing.None;
        contact.point = hit.point;
        contact.normal = hit.normal;
        contact.gap = Mathf.Max(0f, hit.distance - 0.3f);
        contact.collider = hit.collider;
        return Footing.Standing;
    }

    private bool IsOwn(Collider c)
    {
        if (ownRoot == null)
            ownRoot = MovementGuard.CommonRoot(model.Controller.transform, transform);
        return c.transform.IsChildOf(ownRoot);
    }

    // ------------------------------------------------------------------ rotation

    /// <summary>Turns the body to the active camera's yaw while moving in rotate-with-camera mode (reads the camera).</summary>
    public void ApplyRotation()
    {
        if (cameraModel == null || cameraModel.CameraTransform == null)
            return;
        ApplyRotation(cameraModel.CameraTransform.eulerAngles.y, cameraModel.PlayerShouldRotateByCameraAngle || cameraModel.IsFirstPerson);
    }

    /// <summary>
    /// Turns the body to <paramref name="cameraYaw"/> (degrees) while the player moves with
    /// <paramref name="rotateWithCamera"/> on - the camera values come with the movement input, so the server and a
    /// replay turn the body exactly like the owner's machine did.
    /// </summary>
    public void ApplyRotation(float cameraYaw, bool rotateWithCamera)
    {
        if (model.Movement2D.sqrMagnitude == 0) return;

        if (rotateWithCamera)
            model.PlayerTransform.rotation = Quaternion.Euler(0.0f, cameraYaw, 0.0f);
    }

    // ------------------------------------------------------------------ gravity

    /// <summary>
    /// One gravity step of <paramref name="dt"/> seconds. On the ground the vertical speed rests at -1 and the controller
    /// is put down onto the ground (also onto a step or a slope further down, when it stood on the ground at
    /// <see cref="BeginStep"/>); in the air gravity accumulates and the controller falls; on something too steep it slides
    /// down. Bumping into a ceiling ends the way up.
    /// </summary>
    public void ApplyGravity(float dt)
    {
        bool follows = stepFollows, stood = stepStood;
        stepFollows = stepStood = false;
        if (model.SuspendGravity || !(dt > 0f))
            return; // a trait (wall climb) is holding the player, or the game is paused

        GroundContact ground = default;
        Footing footing = Footing.None;
        if (model.VerticalVelocity <= 0f)
        {
            footing = CheckGround(out ground);
            if (footing < Footing.Step && stood && FindGroundBelow(out GroundContact below))
            {
                footing = Footing.Standing;
                ground = below;
            }
        }

        CharacterController cc = model.Controller;
        // A switched-off controller (travel, teleport in progress) cannot move and would only log a warning.
        bool canMove = cc != null && cc.enabled && cc.gameObject.activeInHierarchy;

        if (footing >= Footing.Step)
        {
            model.VerticalVelocity = -StandingSpeed;
            if (!canMove)
                return;
            Vector3 slideDown = SlideDirection(ground.normal);
            // Off the edge of a step, unless it is just climbing it.
            if (footing == Footing.Step && follows && Vector2.Dot(MovedThisStep(), new Vector2(slideDown.x, slideDown.z)) >= 0f)
                cc.Move(slideDown * (StepDownSpeed * dt));
            else // always pushed a little into the ground: that is what makes the controller report "grounded" itself
                cc.Move(Vector3.down * Mathf.Max(StandingSpeed * dt, follows ? ground.gap : 0f));
            return;
        }

        model.VerticalVelocity += model.Gravity * model.GravityMultiplier * dt;
        if (!canMove)
            return;
        Vector3 move = Vector3.up * (model.VerticalVelocity * dt);
        if (footing == Footing.Steep && model.VerticalVelocity < 0f)
        {
            Vector3 slide = SlideDirection(ground.normal);
            move = slide * Vector3.Dot(move, slide);
        }
        CollisionFlags touched = cc.Move(move);
        if (model.VerticalVelocity > 0f && (touched & CollisionFlags.Above) != 0)
            model.VerticalVelocity = 0f;
    }


}