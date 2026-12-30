using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace ProceduralDungeon
{
    /// <summary>
    /// A pressure plate of a puzzle room. A player stepping on it tells the room's <see cref="DungeonPuzzle"/>; the
    /// puzzle lights it (its Light children, and its children named "Lit": glowing runes) to show the order and to mark it
    /// done. Its place in the order is DungeonSpawned.link.
    /// <para>Placed in a scene by hand it lights up while somebody stands on it: hook up what it moves at
    /// <see cref="onPressed"/> and <see cref="onReleased"/>.</para>
    /// </summary>
    public class DungeonPressurePlate : MonoBehaviour
    {
        [Tooltip("How close (meters, horizontal) a player must stand to press it.")]
        [Min(0.2f)] public float radius = 0.75f;
        [Tooltip("How far the plate sinks when pressed (meters).")]
        public float sink = 0.05f;
        [Tooltip("Raised when a player steps on it. For a plate placed by hand: what it moves, for example Open of a gate.")]
        public UnityEvent onPressed = new UnityEvent();
        [Tooltip("Raised when the last player leaves it, for example Close of a gate that is only open while somebody stands here.")]
        public UnityEvent onReleased = new UnityEvent();

        /// <summary>Its place in the order (from DungeonSpawned.link).</summary>
        public int Order => (tag != null || (tag = GetComponent<DungeonSpawned>()) != null) ? tag.link : 0;

        public bool IsPressed { get; private set; }
        public bool IsLit { get; private set; }

        internal DungeonPuzzle Puzzle;

        private new DungeonSpawned tag;
        private Light[] lights;
        private readonly List<GameObject> litParts = new List<GameObject>();
        private Vector3 rest;
        private bool restKnown;

        private void Awake()
        {
            tag = GetComponent<DungeonSpawned>();
            lights = GetComponentsInChildren<Light>(true);
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
                if (t != transform && t.name == "Lit")
                    litParts.Add(t.gameObject);
            SetLit(false);
        }

        // The plate is created (Awake) before the builder puts it in its room, and a pooled prefab comes back somewhere
        // else: where it rests is read on its first frame in place, each time it is switched on.
        private void OnEnable()
        {
            restKnown = false;
            IsPressed = false;
        }

        public void SetLit(bool lit)
        {
            IsLit = lit;
            if (lights != null)
                foreach (Light l in lights)
                    if (l != null)
                        l.enabled = lit;
            foreach (GameObject part in litParts)
                if (part != null && part.activeSelf != lit)
                    part.SetActive(lit);
        }

        private void Update()
        {
            if (!restKnown)
            {
                rest = transform.localPosition;
                restKnown = true;
            }
            CombatEntity player = DungeonPlayers.NearestAlive(transform.position, radius);
            bool pressed = player != null;
            if (pressed != IsPressed)
            {
                IsPressed = pressed;
                if (pressed)
                    DungeonSounds.Play(ThingSound.Plate, this);
                if (tag == null)
                    SetLit(pressed);   // (placed by hand: no puzzle lights it)
                else if (pressed && Puzzle != null)
                    Puzzle.Pressed(this, player);
                (pressed ? onPressed : onReleased).Invoke();
            }
            transform.localPosition = Vector3.MoveTowards(transform.localPosition, rest + Vector3.down * (pressed ? sink : 0f), Time.deltaTime);
        }
    }
}
