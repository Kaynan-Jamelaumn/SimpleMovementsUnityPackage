using System;
using UnityEngine;
using UnityEngine.Events;

namespace ProceduralDungeon
{
    /// <summary>
    /// A lever on a wall. Pulling it either opens a secret door (the wine cellar's hidden room: the door in cell
    /// <see cref="DungeonSpawned.link"/> of its floor, which can't be found by searching) or shuts a gas chamber's
    /// valve (the <see cref="DungeonGasCloud"/> of area <see cref="DungeonSpawned.link"/>). Once.
    /// <para>Placed in a scene by hand it only raises <see cref="onPulled"/>: hook up what it moves there. With Uses 0 it can
    /// be pulled again and again, and its handle goes down and up.</para>
    /// </summary>
    public class DungeonLever : DungeonInteractable
    {
        public enum LeverAction { OpenSecretDoor, CloseGasValve }

        [Tooltip("What pulling it does (set by the builder).")]
        public LeverAction action = LeverAction.OpenSecretDoor;
        [Tooltip("The handle that tilts when pulled (child named \"Handle\" by default).")]
        public Transform handle;
        [Tooltip("Raised each time it is pulled. For a lever placed by hand: what it moves, for example Open or Toggle of a gate, or Open of a secret door.")]
        public UnityEvent onPulled = new UnityEvent();

        public static event Action<DungeonLever> AnyPulled;

        /// <summary>Pulled down (one that can be used again goes up with the next pull).</summary>
        public bool IsDown => (TimesUsed & 1) != 0;

        private Quaternion up = Quaternion.identity;

        private void Start()
        {
            if (handle == null)
                handle = transform.Find("Handle");
            if (handle != null)
                up = handle.localRotation;
        }

        protected override void Update()
        {
            base.Update();
            if (TimesUsed > 0 && handle != null)
                handle.localRotation = Quaternion.Slerp(handle.localRotation, IsDown ? Quaternion.Euler(-40f, 0f, 0f) : up, Time.deltaTime * 8f);
        }

        public override string PromptVerb => action == LeverAction.CloseGasValve ? "Shut" : "Pull";
        protected override float UseNoiseRadius => 9f;   // old iron grinding
        protected override string UsedUpReason => action == LeverAction.CloseGasValve ? "Already shut" : "Already pulled";

        protected override bool Use(CombatEntity player)
        {
            var tag = GetComponent<DungeonSpawned>();
            DungeonInstance d = Dungeon;
            if (tag != null && d != null)
                PullIn(d, tag);
            onPulled.Invoke();
            AnyPulled?.Invoke(this);
            return true;
        }

        /// <summary>What it does in a generated dungeon.</summary>
        private void PullIn(DungeonInstance d, DungeonSpawned tag)
        {
            if (action == LeverAction.OpenSecretDoor)
            {
                DungeonSecretDoor door = d.SecretDoorAt(tag.floor, tag.link);
                if (door != null && !door.IsOpen)
                {
                    door.Open();
                    DungeonMessages.Show(this, "Somewhere nearby, stone grinds against stone...", true);
                }
            }
            else
            {
                foreach (DungeonSpawned s in d.SpawnedIn(tag.floor, tag.link))
                {
                    var gas = s.GetComponent<DungeonGasCloud>();
                    if (gas != null)
                        gas.Shut();
                }
                DungeonMessages.Show(this, "The valve groans shut. The gas stops.", true);
            }
        }

        protected override void OnUsedUp() { }
    }
}
