using System.Collections.Generic;
using UnityEngine;
using Unity.AI.Navigation;
using UnityEngine.AI;

namespace ProceduralDungeon
{
    /// <summary>
    /// Something that blocks a doorway and gets out of the way to open it: room gates, vault doors, shortcut doors. It sinks
    /// into the floor, rises into the ceiling (a portcullis) or swings open on its hinges (<see cref="opens"/>). While
    /// closed its collider blocks and its NavMeshObstacle carves the NavMesh (mobs path round it); open, neither does. It
    /// never closes on someone standing in it. The NavMesh is baked without it (NavMeshModifier: ignore from build).
    /// <para>Network sessions: the server's barriers decide; every <see cref="SetClosed"/> is published and a client's copy
    /// follows it (<see cref="ApplyNetState"/>) - its subclasses make no decision there.</para>
    /// </summary>
    public abstract class DungeonBarrier : MonoBehaviour, IDungeonNetState
    {
        public enum OpenMode
        {
            Sink,
            Rise,
            Swing,
        }

        [Tooltip("How it opens: Sink into the floor, Rise into the ceiling (a portcullis), or Swing: its leaves swing open, away from the player who opens it.")]
        public OpenMode opens = OpenMode.Sink;
        [Tooltip("How far it sinks or rises to open (meters). 0 = its collider's height.")]
        [Min(0f)] public float travel;
        [Tooltip("Opening / closing speed (meters per second).")]
        [Min(0.1f)] public float speed = 3f;
        [Tooltip("Swing: how far the leaves open (degrees).")]
        [Range(30f, 170f)] public float openAngle = 100f;
        [Tooltip("Swing: the parts of the model that swing. Empty = its children named \"Leaf...\"; when it has none either, the whole of it turns round its left edge.")]
        public Transform[] leafParts = new Transform[0];

        public bool IsClosed { get; private set; }

        private Vector3 raised;
        // 0 closed .. 1 open, what is seen; which way the leaves swing (1 = towards its +z side).
        private float open;
        private int towards = 1;
        private bool settled;
        private DungeonDoorLeaves leaves;
        private bool initialized;
        private Collider[] colliders;
        private NavMeshObstacle obstacle;
        private new DungeonSpawned tag;

        /// <summary>The dungeon this barrier belongs to (from its DungeonSpawned).</summary>
        protected DungeonInstance Dungeon => tag != null ? tag.Dungeon : (tag = GetComponent<DungeonSpawned>()) != null ? tag.Dungeon : null;

        /// <summary>The key id / area it belongs to (DungeonSpawned.link).</summary>
        protected int Link => tag != null || (tag = GetComponent<DungeonSpawned>()) != null ? tag.link : 0;

        /// <summary>
        /// The other half (or halves) of a wide doorway: barriers of the same kind right beside this one that belong to the
        /// same passage, room or key.
        /// </summary>
        protected IEnumerable<DungeonBarrier> Halves()
        {
            DungeonInstance dungeon = Dungeon;
            if (dungeon == null || dungeon.Layout == null)
                yield break;
            float near = dungeon.Layout.CellSize * 1.3f;
            foreach (DungeonSpawned other in dungeon.Spawned(tag.kind))
            {
                if (other == null || other == tag || other.floor != tag.floor || other.link != tag.link)
                    continue;
                Vector3 d = other.transform.position - transform.position;
                var half = d.x * d.x + d.z * d.z < near * near ? other.GetComponent<DungeonBarrier>() : null;
                if (half != null)
                    yield return half;
            }
        }

        /// <summary>
        /// May it tell the players something now? Once every so many <paramref name="seconds"/>, for all halves of a wide
        /// doorway together.
        /// </summary>
        protected bool MayTell(float seconds)
        {
            if (Time.time < nextWord)
                return false;
            nextWord = Time.time + seconds;
            foreach (DungeonBarrier half in Halves())
                half.nextWord = nextWord;
            return true;
        }

        private float nextWord;

        /// <summary>Sets the starting state at once (no animation).</summary>
        protected void Initialize(bool closed)
        {
            if (initialized)
                return;
            initialized = true;
            raised = transform.localPosition;
            colliders = GetComponentsInChildren<Collider>(true);
            if (travel <= 0f)
            {
                // Sink by the height of what blocks (its solid colliders), so it disappears under the floor.
                float tallest = 0f;
                foreach (Collider c in colliders)
                    if (!c.isTrigger)
                        tallest = Mathf.Max(tallest, HeightOf(c));
                // No collider to measure: what is seen of it.
                if (tallest <= 0f)
                    foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
                        tallest = Mathf.Max(tallest, r.bounds.max.y - transform.position.y);
                travel = tallest > 0f ? tallest + 0.1f : 3f;
            }
            PrepareForNavMesh(gameObject);
            obstacle = GetComponent<NavMeshObstacle>();
            IsClosed = closed;
            open = closed ? 0f : 1f;
            Show();
            Apply(closed);
        }

        private void Show()
        {
            switch (opens)
            {
                case OpenMode.Swing:
                    if (leaves == null)
                        leaves = new DungeonDoorLeaves(transform, leafParts);
                    leaves.Set(open * open * (3f - 2f * open) * openAngle * towards);
                    break;
                case OpenMode.Rise:
                    transform.localPosition = raised + Vector3.up * (travel * open);
                    break;
                default:
                    transform.localPosition = raised + Vector3.down * (travel * open);
                    break;
            }
        }

        /// <summary>
        /// Height of a collider. A switched-off collider reports empty bounds - and the builder switches off the colliders
        /// of gates and shifting walls, which start open - so those are measured from their own shape instead.
        /// </summary>
        private static float HeightOf(Collider c)
        {
            if (c.enabled && c.gameObject.activeInHierarchy)
            {
                float y = c.bounds.size.y;
                if (y > 0f)
                    return y;
            }
            float scale = Mathf.Abs(c.transform.lossyScale.y);
            switch (c)
            {
                case BoxCollider box: return Mathf.Abs(box.size.y) * scale;
                case CapsuleCollider capsule: return capsule.direction == 1 ? Mathf.Max(capsule.height, capsule.radius * 2f) * scale : capsule.radius * 2f * scale;
                case SphereCollider sphere: return sphere.radius * 2f * scale;
                case MeshCollider mesh: return mesh.sharedMesh != null ? mesh.sharedMesh.bounds.size.y * scale : 0f;
                default: return 0f;
            }
        }

        /// <summary>
        /// Keeps a barrier out of the NavMesh bake and gives it an obstacle the size of its collider (carving while closed).
        /// The builder calls it as soon as the barrier exists, before the floor's NavMesh is baked.
        /// </summary>
        public static void PrepareForNavMesh(GameObject go)
        {
            // (Explicit null checks: in the editor GetComponent returns a "fake null" that ?? doesn't see.)
            var modifier = go.GetComponent<NavMeshModifier>();
            if (modifier == null)
                modifier = go.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            var obstacle = go.GetComponent<NavMeshObstacle>();
            if (obstacle != null)
                return;
            obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.carving = true;
            var box = go.GetComponent<BoxCollider>();
            if (box != null)
            {
                obstacle.center = box.center;
                obstacle.size = box.size;
                return;
            }
            // Its colliders are on its children (door leaves): an obstacle round all of them.
            var bounds = new Bounds();
            bool any = false;
            foreach (BoxCollider part in go.GetComponentsInChildren<BoxCollider>(true))
            {
                if (part.isTrigger)
                    continue;
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = part.center + Vector3.Scale(part.size * 0.5f, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    corner = go.transform.InverseTransformPoint(part.transform.TransformPoint(corner));
                    if (any)
                        bounds.Encapsulate(corner);
                    else
                        bounds = new Bounds(corner, Vector3.zero);
                    any = true;
                }
            }
            if (!any)
                return;
            obstacle.center = bounds.center;
            obstacle.size = bounds.size;
        }

        /// <summary>Closes or opens it (animated).</summary>
        public void SetClosed(bool closed)
        {
            bool moves = initialized && IsClosed != closed;
            Initialize(closed);
            IsClosed = closed;
            settled = false;
            if (moves)
                Sound(closed);
            if (!closed && opens == OpenMode.Swing)
            {
                CombatEntity player = DungeonPlayers.NearestAlive(transform.position, 4f);
                towards = player != null && transform.InverseTransformPoint(player.transform.position).z > 0f ? -1 : 1;
            }
            DungeonNet.Publish(this, closed ? 1 : towards > 0 ? 0 : 2);
        }

        /// <summary>What it sounds like when it opens and closes (once for all halves of a wide doorway).</summary>
        protected virtual ThingSound SoundOf(bool closing) =>
            opens == OpenMode.Swing ? (closing ? ThingSound.DoorClose : ThingSound.DoorOpen) : closing ? ThingSound.GateClose : ThingSound.GateOpen;

        private float soundedAt = -1f;

        private void Sound(bool closing)
        {
            if (Time.time - soundedAt < 0.3f)
                return;
            soundedAt = Time.time;
            foreach (DungeonBarrier half in Halves())
                half.soundedAt = soundedAt;
            DungeonSounds.Play(SoundOf(closing), this);
        }

        /// <summary>Opens it (for buttons and events: a lever's On Pulled, a pressure plate's On Pressed).</summary>
        public virtual void Open() => SetClosed(false);

        /// <summary>Closes it (for buttons and events).</summary>
        public void Close() => SetClosed(true);

        /// <summary>Opens it when it is closed, closes it when it is open (for buttons and events).</summary>
        public void Toggle()
        {
            if (IsClosed)
                Open();
            else
                Close();
        }

        /// <summary>
        /// A client's copy follows the server's barrier (a state that arrives before it started is applied at once, so
        /// players who come later see doors that opened long ago as open).
        /// </summary>
        public void ApplyNetState(int state, byte[] payload)
        {
            bool closed = state == 1;
            if (!closed)
                towards = state == 2 ? -1 : 1;
            bool moves = initialized && IsClosed != closed;
            Initialize(closed);
            IsClosed = closed;
            settled = false;
            if (moves)
                Sound(closed);
            OnNetState(closed);
        }

        /// <summary>A client's copy received the server's state (subclasses update their own flags).</summary>
        protected virtual void OnNetState(bool closed)
        {
        }

        /// <summary>Is this barrier part of a client's copy (no decisions here: the server's state is followed)?</summary>
        protected bool IsReplica => DungeonNet.IsReplica(this);

        protected virtual void Update()
        {
            if (!initialized || settled)
                return;
            float target = IsClosed ? 0f : 1f;
            // Never close on someone standing in the doorway: wait until it's clear.
            if (IsClosed && open > 0f && Occupied())
                return;
            // (A swinging door takes a second.)
            open = Mathf.MoveTowards(open, target, Time.deltaTime * (opens == OpenMode.Swing ? 1f : speed / Mathf.Max(0.1f, travel)));
            Show();
            Apply(IsClosed && open < 0.5f);
            settled = open == target;
        }

        private void Apply(bool blocking)
        {
            if (colliders != null)
                foreach (Collider c in colliders)
                    if (c != null && !c.isTrigger)
                        c.enabled = blocking;
            if (obstacle != null)
                obstacle.enabled = blocking;
        }

        /// <summary>A character (player or mob) stands in the doorway.</summary>
        private bool Occupied()
        {
            foreach (CombatEntity e in DungeonPlayers.EachCombatant)
            {
                if (e == null || !e.IsAlive)
                    continue;
                Vector3 d = e.transform.position - transform.position;
                if (Mathf.Abs(d.y) < 3f && new Vector2(d.x, d.z).sqrMagnitude < 0.8f * 0.8f)
                    return true;
            }
            return false;
        }
    }
}
