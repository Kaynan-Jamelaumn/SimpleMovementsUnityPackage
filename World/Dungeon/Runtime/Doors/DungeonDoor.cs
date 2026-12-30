using UnityEngine;
using UnityEngine.AI;

namespace ProceduralDungeon
{
    /// <summary>
    /// An ordinary door in a doorway of a generated dungeon. The player's Interact input opens and closes it (its prompt says
    /// which); it always swings away from whoever opens it. Mobs that come through open it too and it falls shut behind
    /// them. A player without an Interact input opens it by walking up to it.
    /// <para>The model: pivot at the bottom centre of the doorway, spanning along X, one or two parts that swing, with a
    /// collider: its <see cref="leafParts"/>, else its children named "Leaf..." (see <see cref="DungeonDoorLeaves"/>). The builder places the theme's Door
    /// and Double Door and adds this script when the prefab has none. It is not in the way of the NavMesh.</para>
    /// <para>Network sessions: the server opens and closes it; clients' copies follow
    /// (<see cref="DungeonInteractable"/>).</para>
    /// </summary>
    public class DungeonDoor : DungeonInteractable
    {
        [Header("Door")]
        [Tooltip("Name in the prompt.")]
        public string doorName = "Door";
        [Tooltip("How far the leaves swing (degrees).")]
        [Range(30f, 170f)] public float openAngle = 95f;
        [Tooltip("The parts of the model that swing. Empty = its children named \"Leaf...\"; when it has none either, the whole door turns round its left edge. " +
                 "They turn round their outer edge, wherever their pivots are.")]
        public Transform[] leafParts = new Transform[0];
        [Tooltip("Seconds it takes to open or close.")]
        [Min(0.05f)] public float swingTime = 0.65f;
        [Tooltip("Mobs that walk up to it open it.")]
        public bool mobsOpen = true;
        [Tooltip("How near a walking mob must come (meters).")]
        [Min(0.5f)] public float mobDistance = 1.9f;
        [Tooltip("A door opened by a mob falls shut again when nobody is near.")]
        public bool closesBehindMobs = true;
        [Tooltip("Seconds after which a door opened by a player falls shut when nobody is near (0 = it stays open).")]
        [Min(0f)] public float closeAfter;
        [Tooltip("Optional sounds.")]
        public AudioClip openSound, closeSound;

        // 0 closed, 1 open towards its +z side, -1 open towards its -z side.
        private int side;
        private float open;   // -1..1, what is seen
        private DungeonDoorLeaves leaves;
        private bool solid = true, byMob;
        private float nextLook, quiet;

        public DungeonDoor()
        {
            uses = 0;
            cooldown = 0.35f;
            holdToUse = 0.25f;
            useDistance = 2f;
        }

        public bool IsOpen => side != 0;

        /// <summary>The door in the other half of a wide doorway: they open and close together (set by the builder).</summary>
        public DungeonDoor Other { get; set; }

        public override string PromptName => doorName;
        public override string PromptVerb => IsOpen ? "Close" : "Open";
        protected override float UseNoiseRadius => 7f;

        private DungeonDoorLeaves Leaves
        {
            get
            {
                if (leaves == null)
                {
                    leaves = new DungeonDoorLeaves(transform, leafParts);
                    doorway = transform.localPosition;
                }
                return leaves;
            }
        }

        /// <summary>The middle of the doorway (a door without leaves of its own moves out of it).</summary>
        private Vector3 Doorway => Leaves.HasLeaves ? transform.position : transform.parent != null ? transform.parent.TransformPoint(doorway) : doorway;

        private Vector3 doorway;

        /// <summary>The state a door is built in, at once: open towards its +z side (1), its -z side (-1), or closed (0).</summary>
        public void StartOpen(int towards)
        {
            side = towards;
            open = towards;
            Leaves.Set(open * openAngle);
        }

        /// <summary>Opens it, away from whoever is near (for buttons and events: a lever's On Pulled, a pressure plate's On Pressed).</summary>
        public void Open()
        {
            if (IsOpen || DungeonNet.IsReplica(this))
                return;
            CombatEntity near = DungeonPlayers.NearestAlive(transform.position, 6f);
            if (near != null)
                Move(near, false);
            else
            {
                Turn(1);
                byMob = false;
                if (Other != null)
                {
                    // (The other half of a wide doorway may be turned round: they open to the same side.)
                    Other.Turn(Vector3.Dot(transform.forward, Other.transform.forward) >= 0f ? 1 : -1, false);
                    Other.byMob = false;
                    DungeonNet.Publish(Other, Other.NetState);
                }
            }
            DungeonNet.Publish(this, NetState);
        }

        /// <summary>Closes it, unless somebody stands in it (for buttons and events).</summary>
        public void Close()
        {
            if (!IsOpen || DungeonNet.IsReplica(this) || InTheWay())
                return;
            Move(null, false);
            DungeonNet.Publish(this, NetState);
        }

        /// <summary>Opens it when it is closed, closes it when it is open (for buttons and events).</summary>
        public void Toggle()
        {
            if (IsOpen)
                Close();
            else
                Open();
        }

        protected override bool CanUse(CombatEntity player, out string reason)
        {
            reason = "";
            if (!IsOpen || !InTheWay())
                return true;
            reason = "Something is in the way";
            return false;
        }

        protected override bool Use(CombatEntity player)
        {
            if (IsOpen && InTheWay())
                return false;
            Move(IsOpen ? null : player, false);
            return true;
        }

        private bool InTheWay() => SomeoneInDoorway() || (Other != null && Other.SomeoneInDoorway());

        /// <summary>Opens it away from somebody, or closes it (nobody) - with the other half of a wide doorway.</summary>
        private void Move(CombatEntity opener, bool mob)
        {
            Turn(opener != null ? AwayFrom(opener.transform.position) : 0);
            byMob = opener != null && mob;
            if (Other == null)
                return;
            Other.Turn(opener != null ? Other.AwayFrom(opener.transform.position) : 0, false);
            Other.byMob = byMob;
            DungeonNet.Publish(Other, Other.NetState);
        }

        /// <summary>The side the closed door opens to for somebody standing at <paramref name="who"/>: the other one.</summary>
        private int AwayFrom(Vector3 who) => transform.InverseTransformPoint(who).z > 0f ? -1 : 1;

        private void Turn(int towards, bool heard = true)
        {
            if (side == towards)
                return;
            side = towards;
            quiet = 0f;
            AudioClip clip = towards != 0 ? openSound : closeSound;
            if (!heard)
                return;
            if (clip != null)
                GameAudio.Play(clip, Doorway + Vector3.up * 1.2f);
            else
                DungeonSounds.Play(towards != 0 ? ThingSound.DoorOpen : ThingSound.DoorClose, this);
        }

        protected override int NetState => side == 0 ? 0 : side > 0 ? 1 : 2;

        protected override void OnNetState(int state, byte[] payload) => Turn(state == 0 ? 0 : state == 1 ? 1 : -1);

        protected override void Update()
        {
            // Standing next to it only ever opens it (for players without an Interact input).
            if (!IsOpen)
                base.Update();
            Swing();
            if (!DungeonNet.IsReplica(this))
                LookForMobs();
        }

        private void Swing()
        {
            float before = open;
            open = Mathf.MoveTowards(open, side, Time.deltaTime / Mathf.Max(0.05f, swingTime));
            bool still = Mathf.Approximately(open, before);
            if (!still)
            {
                float a = Mathf.Abs(open);
                Leaves.Set(Mathf.Sign(open) * a * a * (3f - 2f * a) * openAngle);
            }
            // Nothing is pushed by a moving leaf, and it only gets solid again where nobody stands.
            bool wanted = still && Mathf.Approximately(open, side);
            if (wanted == solid || (wanted && (IsOpen ? SomeoneAtLeaves() : SomeoneInDoorway())))
                return;
            solid = wanted;
            foreach (Collider c in Leaves.Colliders)
                if (c != null)
                    c.enabled = solid;
        }

        private void LookForMobs()
        {
            if ((nextLook -= Time.deltaTime) > 0f)
                return;
            nextLook = 0.25f;
            Vector3 middle = Doorway;
            bool near = false;
            CombatEntity mob = null;
            foreach (CombatEntity e in DungeonPlayers.EachCombatant)
            {
                if (e == null || !e.IsAlive)
                    continue;
                Vector3 d = e.transform.position - middle;
                if (Mathf.Abs(d.y) > 2.5f)
                    continue;
                d.y = 0f;
                float distance = d.sqrMagnitude;
                near |= distance < 3f * 3f;
                if (mobsOpen && !IsOpen && mob == null && distance < mobDistance * mobDistance && e.Kind != CombatEntity.EntityKind.Player && ComesThrough(e, -d))
                    mob = e;
            }
            if (mob != null)
            {
                Move(mob, true);
                DungeonNet.Publish(this, NetState);
                return;
            }
            float after = byMob ? (closesBehindMobs ? 1.5f : 0f) : closeAfter;
            quiet = IsOpen && !near && after > 0f ? quiet + 0.25f : 0f;
            if (quiet <= 0f || quiet < after || InTheWay())
                return;
            Move(null, false);
            DungeonNet.Publish(this, NetState);
        }

        /// <summary>Is this mob on its way through (rather than standing or grazing beside the door)?</summary>
        private static bool ComesThrough(CombatEntity mob, Vector3 toDoor)
        {
            NavMeshAgent agent = mob.GetComponentInParent<NavMeshAgent>();
            if (agent == null)
                agent = mob.GetComponentInChildren<NavMeshAgent>();
            if (agent == null)
                return true;
            Vector3 v = agent.velocity;
            v.y = 0f;
            return v.sqrMagnitude > 0.15f * 0.15f && Vector3.Dot(v.normalized, toDoor.normalized) > 0.3f;
        }

        /// <summary>A character stands where the closed leaves are.</summary>
        private bool SomeoneInDoorway()
        {
            Vector3 middle = Doorway;
            foreach (CombatEntity e in DungeonPlayers.EachCombatant)
            {
                if (e == null || !e.IsAlive)
                    continue;
                Vector3 at = e.transform.position;
                if (Mathf.Abs(at.y - middle.y) < 2.5f && Leaves.DistanceTo(at) < 0.75f)
                    return true;
            }
            return false;
        }

        /// <summary>A character stands where an open leaf is.</summary>
        private bool SomeoneAtLeaves()
        {
            foreach (CombatEntity e in DungeonPlayers.EachCombatant)
            {
                if (e == null || !e.IsAlive)
                    continue;
                for (int i = 0; i < Leaves.Count; i++)
                {
                    Vector3 d = e.transform.position - Leaves.Middle(i, 0.55f);
                    if (Mathf.Abs(d.y) < 2.5f && d.x * d.x + d.z * d.z < 0.8f * 0.8f)
                        return true;
                }
            }
            return false;
        }
    }
}
