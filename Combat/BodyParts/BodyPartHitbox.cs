using UnityEngine;

/// <summary>
/// Marks a collider as a body part (a sphere on the head bone, capsules on the limbs) for exact hit locations: arrows
/// and blades that touch it hit that part. Optional - without hitboxes the part comes from the hit's height and side.
/// Put it on a child collider of the character (a bone); the collider is made a trigger so it never blocks movement.
/// Its layer must be one of Combat Settings ▸ Character Layers for projectiles to find it.
/// </summary>
[RequireComponent(typeof(Collider))]
public class BodyPartHitbox : MonoBehaviour
{
    [Tooltip("Name of the body part (as in the character's Body Part Profile: Head, UpperTorso, LeftForearm, RightShin..., or a simple profile's Arms, Legs). " +
             "Arms or Legs with a detailed profile: the segment of the Humanoid bone it hangs on.")]
    public string part = "Head";
    [Tooltip("Make the collider a trigger (recommended: hitboxes must not push the character or its CharacterController).")]
    public bool forceTrigger = true;

    private Collider col;
    private BodyPartController owner;

    public Collider Collider => col != null ? col : (col = GetComponent<Collider>());

    private static readonly (HumanBodyBones bone, string segment)[] Segments =
    {
        (HumanBodyBones.Head, "Head"), (HumanBodyBones.Neck, "Neck"),
        (HumanBodyBones.LeftHand, "LeftHand"), (HumanBodyBones.LeftLowerArm, "LeftForearm"), (HumanBodyBones.LeftUpperArm, "LeftUpperArm"),
        (HumanBodyBones.RightHand, "RightHand"), (HumanBodyBones.RightLowerArm, "RightForearm"), (HumanBodyBones.RightUpperArm, "RightUpperArm"),
        (HumanBodyBones.LeftFoot, "LeftFoot"), (HumanBodyBones.LeftLowerLeg, "LeftShin"), (HumanBodyBones.LeftUpperLeg, "LeftThigh"),
        (HumanBodyBones.RightFoot, "RightFoot"), (HumanBodyBones.RightLowerLeg, "RightShin"), (HumanBodyBones.RightUpperLeg, "RightThigh"),
    };

    private string segment;

    /// <summary>
    /// The segment of the Humanoid bone it hangs on ("LeftForearm", "RightShin", "Head"), so a hitbox named only "Arms"
    /// still knows which arm and which half of it. Empty on the trunk and on other rigs.
    /// </summary>
    public string Segment
    {
        get
        {
            if (segment == null)
            {
                Animator a = GetComponentInParent<Animator>(true);
                if (a == null || a.avatar == null || !a.isHuman || a.GetBoneTransform(HumanBodyBones.Hips) == null)
                    return ""; // no Humanoid (yet)
                segment = "";
                for (Transform t = transform; t != null && t != a.transform && segment.Length == 0; t = t.parent)
                    foreach ((HumanBodyBones bone, string limb) in Segments)
                        if (a.GetBoneTransform(bone) == t)
                        {
                            segment = limb;
                            break;
                        }
            }
            return segment;
        }
    }

    private void Awake()
    {
        col = GetComponent<Collider>();
        if (forceTrigger && col != null)
            col.isTrigger = true;
    }

    private void OnEnable()
    {
        owner = GetComponentInParent<BodyPartController>();
        if (owner != null)
            owner.RegisterHitbox(this);
    }

    private void OnDisable()
    {
        if (owner != null)
            owner.UnregisterHitbox(this);
        owner = null;
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Collider c = Collider;
        if (c == null)
            return;
        BodyPartController owner = GetComponentInParent<BodyPartController>();
        BodyPartController.DrawHitbox(this, owner != null ? BodyPartController.PartColor(owner.Profile, part) : new Color(1f, 0.4f, 0.2f));
    }
#endif
}
