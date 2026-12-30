using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Bends the grass under something that moves: a cart, a car, a rolling stone, a door. Players, creatures, NPCs and the
/// animals of the pens need none, they bend it by themselves (<see cref="GrassTreading"/>). On one of them it takes the
/// place of that: with another size, or switched off (then that character bends nothing).
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Grass Bender")]
public sealed class GrassBender : MonoBehaviour
{
    [Tooltip("Half the width of what touches the grass, metres.")]
    [Range(0.05f, 8f)] public float radius = 0.5f;
    [Tooltip("Metres from the front to the back of what touches the grass, along this object's forward. 0 = round.")]
    [Min(0f)] public float length;
    [Tooltip("The lowest point, metres above this object's own position. A ball of 1 m with its position in the middle: -0.5.")]
    public float bottom;
    [Tooltip("How far it pushes the blades over.")]
    [Range(0f, 1f)] public float strength = 1f;

    internal static readonly List<GrassBender> All = new List<GrassBender>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => All.RemoveAll(bender => bender == null);

    private void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    private void OnDisable() => All.Remove(this);

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Vector3 at = transform.position + Vector3.up * bottom, ahead = GrassTreading.Flat(transform.forward) * (Mathf.Max(0f, length * 0.5f - radius));
        Gizmos.color = new Color(0.45f, 0.85f, 0.35f, 0.9f);
        Gizmos.DrawWireSphere(at + ahead, radius);
        if (ahead != Vector3.zero) Gizmos.DrawWireSphere(at - ahead, radius);
    }
#endif
}
