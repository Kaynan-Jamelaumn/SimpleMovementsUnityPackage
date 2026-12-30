using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// A door on a loop that only opens from one side - its forward side, the side farther from the floor's way in.
    /// Players who come the long way round open it and get a quick way back; from the near side it stays shut. The two halves
    /// of a wide doorway open together.
    /// </summary>
    public class DungeonShortcutDoor : DungeonBarrier
    {
        [Tooltip("How close a player must come to open it (meters).")]
        [Min(0.5f)] public float reach = 2f;
        [Tooltip("It opens from its back instead (the half of a wide door that was turned round, so its hinge is on the outer side).")]
        public bool fromBehind;

        public bool IsOpen { get; private set; }

        private void Start() => Initialize(true);

        protected override void OnNetState(bool closed)
        {
            if (!closed)
                IsOpen = true;
        }

        public override void Open()
        {
            IsOpen = true;
            base.Open();
            foreach (DungeonBarrier half in Halves())
                if (half is DungeonShortcutDoor door && !door.IsOpen)
                    door.Open();
        }

        protected override void Update()
        {
            base.Update();
            if (IsOpen || IsReplica)
                return;
            CombatEntity player = DungeonPlayers.NearestAlive(transform.position, reach);
            if (player == null)
                return;
            Vector3 toPlayer = player.transform.position - transform.position;
            toPlayer.y = 0f;
            if (Vector3.Dot(toPlayer, fromBehind ? -transform.forward : transform.forward) > 0.1f)
            {
                Open();
                DungeonInstance d = Dungeon;
                if (d != null)
                    d.Stats.Bump(ref d.Stats.shortcutsOpened);
                DungeonMessages.Show(this, "A shortcut opens.");
            }
            else if (MayTell(8f))
            {
                DungeonMessages.Show(this, "It doesn't open from this side.");
            }
        }
    }
}
