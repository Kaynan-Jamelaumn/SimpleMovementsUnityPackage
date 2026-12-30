using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Keeps a part of a model moving: a crystal that turns and floats over its pedestal, the runes round a portal, the
    /// swirl in its ring. Only to look at (every client moves its own), and only while a camera sees it: put it on the
    /// object with the Renderer.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonMotion : MonoBehaviour
    {
        [Tooltip("Degrees per second around its own axes.")]
        public Vector3 spin;
        [Tooltip("How far it floats up and down (meters).")]
        [Min(0f)] public float bob;
        [Tooltip("Seconds from top to top.")]
        [Min(0.1f)] public float bobTime = 3.5f;
        [Tooltip("How much it swells and shrinks (share of its size).")]
        [Range(0f, 0.5f)] public float swell;
        [Tooltip("Seconds for one swelling.")]
        [Min(0.1f)] public float swellTime = 2.4f;

        private Vector3 size;
        private float lift, offset;

        private void Awake()
        {
            size = transform.localScale;
            if (GetComponent<Renderer>() != null)
                enabled = false;   // until it is seen
        }

        private void Start()
        {
            Vector3 p = transform.position;
            offset = Mathf.Abs(p.x * 7.13f + p.z * 3.71f) % 10f;
        }

        private void OnBecameVisible() => enabled = true;
        private void OnBecameInvisible() => enabled = false;

        private void Update()
        {
            if (spin != Vector3.zero)
                transform.Rotate(spin * Time.deltaTime, Space.Self);
            float time = Time.time + offset;
            if (bob > 0f)
            {
                // (Added to where it is, so whatever else moves it - a model fitted to its room - is kept.)
                float now = Mathf.Sin(time * 2f * Mathf.PI / Mathf.Max(0.1f, bobTime)) * bob;
                transform.localPosition += Vector3.up * (now - lift);
                lift = now;
            }
            if (swell > 0f)
                transform.localScale = size * (1f + Mathf.Sin(time * 2f * Mathf.PI / Mathf.Max(0.1f, swellTime)) * swell);
        }
    }
}
