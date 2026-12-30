using UnityEngine;

/// <summary>
/// On the colliders of a painted tree: a body that runs or drives into it makes it shake and lose leaves. Characters with a
/// Character Controller do not push things; what they swing at a tree calls <see cref="TreeField.Shake"/> itself.
/// </summary>
[AddComponentMenu("")]
internal sealed class TreeHit : MonoBehaviour
{
    /// <summary>Metres per second below which nobody notices, and at which a tree shakes as hard as it can.</summary>
    private const float Softest = 1.5f, Hardest = 12f;

    private void OnCollisionEnter(Collision collision)
    {
        float speed = collision.relativeVelocity.magnitude;
        if (speed >= Softest && TreeField.TryFind(this, out TreeField field, out int tree)) field.Shake(tree, speed / Hardest);
    }
}
