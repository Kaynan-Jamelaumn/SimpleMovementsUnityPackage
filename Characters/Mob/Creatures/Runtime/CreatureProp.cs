using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A thing a creature throws or calls up - a goblin's knife, a treeman's roots - in the style the creatures are drawn in now. It
/// can turn in flight, or grow out of the ground, stand a while and sink back. Works in the ability system's pools: it starts
/// again whenever it is switched on.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Mobs/Creature Prop")]
public class CreatureProp : MonoBehaviour
{
    [Tooltip("What turns and grows (a child, so that whatever moves this object is left alone).")]
    [SerializeField] private Transform model;
    [Tooltip("Degrees a second it turns about each of its own axes.")]
    [SerializeField] private Vector3 spin = Vector3.zero;
    [Tooltip("Seconds it takes to come out of the ground, and to sink back. 0 = it is simply there.")]
    [SerializeField, Min(0f)] private float grow = 0f;
    [Tooltip("Seconds it stands in between.")]
    [SerializeField, Min(0f)] private float stand = 1.6f;

    private static readonly List<Renderer> buffer = new List<Renderer>();
    private float age;

    private void OnEnable()
    {
        age = 0f;
        Material style = CreatureStyles.CurrentMaterial;
        if (style != null)
        {
            GetComponentsInChildren(true, buffer);
            foreach (Renderer r in buffer) r.sharedMaterial = style;
            buffer.Clear();
        }
        Pose();
    }

    private void LateUpdate()
    {
        age += Time.deltaTime;
        Pose();
    }

    private void Pose()
    {
        if (model == null)
            return;
        if (spin != Vector3.zero)
            model.localRotation = Quaternion.Euler(spin * age);
        if (grow > 0f)
            model.localScale = Size(age, grow, stand);
    }

    /// <summary>How large it is after <paramref name="age"/> seconds: up quickly, thin at first, and down again.</summary>
    public static Vector3 Size(float age, float grow, float stand)
    {
        float up = Mathf.SmoothStep(0f, 1f, age / grow), down = Mathf.SmoothStep(0f, 1f, (age - grow - stand) / (grow * 2f));
        float tall = Mathf.Max(0.001f, up * (1f - down)), wide = Mathf.Lerp(0.55f, 1f, tall);
        return new Vector3(wide, tall, wide);
    }
}
