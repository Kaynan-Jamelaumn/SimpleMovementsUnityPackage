using UnityEngine;

/// <summary>
/// A part of a house that turns by itself while the game runs, about its own z axis: a windmill's sails, a water wheel.
/// Switch the component off and it stands still.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("Medieval Houses/Turning Part")]
public class TurningPart : MonoBehaviour
{
    [Tooltip("How fast it turns. Below zero: the other way round.")]
    [SerializeField] private float degreesPerSecond = 12f;
    [Tooltip("Begin at any angle, so that several mills do not turn in step.")]
    [SerializeField] private bool startAnywhere = true;

    /// <summary>How fast it turns, in degrees a second. Below zero: the other way round.</summary>
    public float DegreesPerSecond
    {
        get => degreesPerSecond;
        set => degreesPerSecond = value;
    }

    private void Awake()
    {
        if (startAnywhere) transform.Rotate(0f, 0f, Random.Range(0f, 360f), Space.Self);
    }

    private void Update() => transform.Rotate(0f, 0f, degreesPerSecond * Time.deltaTime, Space.Self);
}
