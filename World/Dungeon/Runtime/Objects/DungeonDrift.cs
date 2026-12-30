using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Moves a part of a prop gently for ever: the planets of an orrery turn, a stone hovers, a chime swings. Only a look:
    /// it runs while a camera sees the part (it belongs on the object with the renderer), and nothing has to be sent in a network game.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DungeonDrift : MonoBehaviour
    {
        [Tooltip("How many degrees it turns in a second, round each of its own axes.")]
        public Vector3 turn;
        [Tooltip("How far it hovers up and down (metres).")]
        [Min(0f)] public float hover;
        [Tooltip("How far it swings to both sides (degrees).")]
        [Range(0f, 90f)] public float sway;
        [Tooltip("How long one breath of the hovering and the swinging takes (seconds).")]
        [Min(0.1f)] public float breath = 4f;

        private Vector3 place;
        private Quaternion stands;
        private float phase;
        private bool known;

        public void Set(Vector3 turn, float hover, float sway, float breath)
        {
            this.turn = turn;
            this.hover = hover;
            this.sway = sway;
            this.breath = Mathf.Max(0.1f, breath);
        }

        // Not in Awake: a part is put in its place after it was created.
        private void Start() => Remember();

        private void Remember()
        {
            if (known)
                return;
            known = true;
            place = transform.localPosition;
            stands = transform.localRotation;
            // Two of them side by side do not move as one.
            Vector3 p = transform.position;
            phase = Mathf.Repeat(Mathf.Abs(p.x * 12.9898f + p.y * 37.719f + p.z * 78.233f), 97f);
        }

        private void Update()
        {
            Remember();
            float t = Time.time + phase, wave = Mathf.Sin(t / breath * Mathf.PI * 2f);
            if (hover > 0f)
                transform.localPosition = place + new Vector3(0f, wave * hover, 0f);
            Vector3 angles = turn * Mathf.Repeat(t, 3600f);
            if (sway > 0f)
                angles += new Vector3(Mathf.Sin(t / breath * 4.4f) * sway * 0.5f, 0f, wave * sway);
            transform.localRotation = stands * Quaternion.Euler(angles);
        }

        private void OnBecameVisible() => enabled = true;

        private void OnBecameInvisible() => enabled = false;
    }
}
