using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// A vault door. It opens for any player who comes close while the party holds its key (a <see cref="DungeonKey"/>
    /// with the same id, found elsewhere on the floor - see <see cref="DungeonKeyRing"/>), or when <see cref="Unlock"/>
    /// is called. Without the key it tells the player to look for it. Placed in a scene by hand it works the same way: any
    /// key with its <see cref="keyId"/> opens it.
    /// </summary>
    public class DungeonLockedDoor : DungeonBarrier
    {
        [Tooltip("How close a player must come to try the door (meters).")]
        [Min(0.5f)] public float reach = 2.2f;
        [Tooltip("Name of the key in messages.")]
        public string keyName = "Vault Key";
        [Tooltip("For keys and doors placed by hand: the number of the key that opens it (a generated dungeon numbers its own).")]
        public int keyId;

        public bool IsUnlocked { get; private set; }

        private void Start() => Initialize(true);

        protected override void Update()
        {
            base.Update();
            if (IsUnlocked || IsReplica)
                return;
            CombatEntity player = DungeonPlayers.NearestAlive(transform.position, reach);
            if (player == null)
                return;
            DungeonInstance dungeon = Dungeon;
            if (DungeonKeyRing.Has(dungeon, dungeon != null ? Link : keyId))
            {
                Unlock();
                DungeonMessages.Show(this, $"The {keyName} opens the vault.");
            }
            else if (MayTell(6f))
            {
                DungeonMessages.Show(this, dungeon != null ? $"Locked. The {keyName} must be somewhere on this floor." : $"Locked. It needs the {keyName}.");
            }
        }

        protected override void OnNetState(bool closed)
        {
            if (!closed)
                IsUnlocked = true;
        }

        public override void Open() => Unlock();

        protected override ThingSound SoundOf(bool closing) => closing ? base.SoundOf(true) : ThingSound.Unlock;

        public void Unlock()
        {
            if (IsUnlocked)
                return;
            IsUnlocked = true;
            SetClosed(false);
            // (A wide vault door has two halves.)
            foreach (DungeonBarrier half in Halves())
                if (half is DungeonLockedDoor door)
                    door.Unlock();
        }
    }
}
