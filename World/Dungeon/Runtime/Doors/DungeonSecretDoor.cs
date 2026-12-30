using System;
using UnityEngine;
using UnityEngine.AI;

namespace ProceduralDungeon
{
    /// <summary>
    /// A wall section that hides a passage. It slides into the floor when the player stays close to it for
    /// <see cref="holdTime"/> seconds (searching the wall, unless it isn't <see cref="searchable"/>), or when
    /// <see cref="Open"/> is called (a lever, a key, a spell). Mobs path through once it's open (it carves the NavMesh only while closed).
    /// </summary>
    public class DungeonSecretDoor : MonoBehaviour, IDungeonNetState
    {
        [Tooltip("Opens by searching the wall. Off: only Open() opens it (the wine cellar's hidden lever).")]
        public bool searchable = true;
        [Tooltip("How close a player must stand to the wall to search it (meters). Any player can find it (multiplayer-safe).")]
        [Min(0f)] public float searchDistance = 1.8f;
        [Tooltip("Seconds the player must stay that close before the wall opens.")]
        [Min(0f)] public float holdTime = 1.5f;
        [Tooltip("How fast the wall sinks into the floor (meters per second).")]
        [Min(0.1f)] public float openSpeed = 1.2f;

        public bool IsOpen { get; private set; }

        /// <summary>The other half of a wide secret door: they open together (set by the builder).</summary>
        public DungeonSecretDoor Twin { get; set; }

        public event Action<DungeonSecretDoor> Opened;

        private float held;
        private Vector3 closed;
        private float height = 3f;
        private NavMeshObstacle obstacle;

        private void Start()
        {
            closed = transform.localPosition;
            var col = GetComponent<Collider>();
            if (col != null)
                height = col.bounds.size.y + 0.1f;
            obstacle = GetComponent<NavMeshObstacle>();
        }

        private void Update()
        {
            if (IsOpen)
            {
                transform.localPosition = Vector3.MoveTowards(transform.localPosition, closed + Vector3.down * height, openSpeed * Time.deltaTime);
                return;
            }
            if (!searchable || DungeonNet.IsReplica(this))
                return;   // a client's copy opens when the server's does
            // Any living player searching the wall (not "the object tagged Player": several players may be inside).
            bool searching = PlayerLocator.AnyWithin(transform.position, searchDistance);
            held = searching ? held + Time.deltaTime : Mathf.Max(0f, held - Time.deltaTime);
            if (held >= holdTime)
                Open();
        }

        public void Open()
        {
            if (IsOpen || DungeonNet.IsReplica(this))
                return;
            OpenThis();
            if (Twin != null && !Twin.IsOpen)
            {
                Twin.OpenThis();
                Twin.Opened?.Invoke(Twin);
            }
            DungeonInstance dungeon = GetComponentInParent<DungeonInstance>();
            if (dungeon != null)
                dungeon.Stats.Bump(ref dungeon.Stats.secretsFound);
            // Found by searching (a lever that opens one says so itself).
            if (searchable && held >= holdTime)
                DungeonMessages.Show(this, "The wall gives way: a hidden passage!", true);
            Opened?.Invoke(this);
        }

        private void OpenThis()
        {
            ShowOpen();
            DungeonNet.Publish(this, 1);
        }

        private void ShowOpen()
        {
            IsOpen = true;
            if (Twin == null || !Twin.IsOpen)
                DungeonSounds.Play(ThingSound.SecretDoor, this);
            if (obstacle == null)
                obstacle = GetComponent<NavMeshObstacle>();
            if (obstacle != null)
                obstacle.enabled = false;
        }

        /// <summary>A client's copy: the server's wall opened (it sinks here too).</summary>
        public void ApplyNetState(int state, byte[] payload)
        {
            if (state > 0 && !IsOpen)
                ShowOpen();
        }
    }
}
