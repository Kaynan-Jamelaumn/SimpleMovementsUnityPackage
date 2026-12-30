using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Makes a light flicker like a flame (torches, braziers). A model's flame can be given too: it dances to the same
    /// beat (its pivot belongs at its foot).
    /// </summary>
    [RequireComponent(typeof(Light))]
    public class DungeonFlicker : MonoBehaviour
    {
        [Tooltip("How much the light's intensity flickers (share of its base intensity).")]
        [Range(0f, 1f)] public float amount = 0.25f;
        [Tooltip("How fast it flickers.")]
        public float speed = 7f;
        [Tooltip("Optional. The flame's own object (pivot at its foot): it grows and shrinks a little with the light.")]
        public Transform flame;

        /// <summary>Share of its brightness it burns with (a lamp fading out in the distance: see <see cref="DungeonLampLimiter"/>).</summary>
        public float Dim { get; set; } = 1f;

        private Light target;
        private float baseIntensity;
        private float offset;
        private Vector3 flameScale;

        private void Awake()
        {
            target = GetComponent<Light>();
            baseIntensity = target.intensity;
        }

        // In Start, not Awake: the light is created before the builder puts it in place (every torch read the same
        // position there, so they all flickered together) and before it is given its flame.
        private void Start()
        {
            if (flame != null)
                flameScale = flame.localScale;
            Vector3 p = transform.position;
            offset = Mathf.Abs(p.x * 12.9898f + p.z * 78.233f) % 100f;
        }

        private void Update()
        {
            float n = Mathf.PerlinNoise(offset, Time.time * speed);
            target.intensity = baseIntensity * Dim * (1f - amount + amount * 2f * n);
            if (flame != null)
            {
                float tall = 0.86f + 0.3f * n, wide = 1.05f - 0.12f * n;
                flame.localScale = new Vector3(flameScale.x * wide, flameScale.y * tall, flameScale.z * wide);
            }
        }
    }
}
