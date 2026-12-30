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
        [Tooltip("Degrees the handle turns when it is pulled, upwards. 0 = from where it rests to 40 degrees above level.")]
        public float handleTurn;
        [Tooltip("Raised each time it is pulled. For a lever placed by hand: what it moves, for example Open or Toggle of a gate, or Open of a secret door.")]
        public UnityEvent onPulled = new UnityEvent();

        public static event Action<DungeonLever> AnyPulled;

        /// <summary>Pulled down (one that can be used again goes up with the next pull).</summary>
        public bool IsDown => (TimesUsed & 1) != 0;

        private Quaternion up = Quaternion.identity, down = Quaternion.identity;

        private void Start()
        {
            if (handle == null)
                handle = DungeonModelParts.Find(transform, "Handle");
            if (handle == null)
                return;
            up = handle.localRotation;
            down = Pulled(handle, transform, handleTurn);
        }

        /// <summary>How a handle is turned (in its parent) once it is pulled. <paramref name="turn"/>: see <see cref="handleTurn"/>.</summary>
        public static Quaternion Pulled(Transform handle, Transform lever, float turn)
        {
            Quaternion rests = handle.localRotation;
            bool straight = Mathf.Abs(rests.y) < 0.02f && Mathf.Abs(rests.z) < 0.02f && Mathf.Abs(Mathf.DeltaAngle(0f, rests.eulerAngles.x)) <= 60f;
            if (turn == 0f && straight)
                return Quaternion.Euler(-40f, 0f, 0f);
            // (Many models come out of their programs with every part lying on its back: turned from there, round the lever's own X.)
            Vector3 axis = lever.right;
            if (handle.parent != null)
                axis = handle.parent.InverseTransformDirection(axis);
            return Quaternion.AngleAxis(turn == 0f ? -80f : -turn, axis) * rests;
        }

        protected override void Update()
        {
            base.Update();
            if (TimesUsed != heard)
            {
                // (Seen on every machine: a client's copy hears of it by the number of uses.)
                if (TimesUsed > heard && heard >= 0)
                    DungeonSounds.Play(ThingSound.Lever, this);
                heard = TimesUsed;
            }
            if (TimesUsed > 0 && handle != null)
                handle.localRotation = Quaternion.Slerp(handle.localRotation, IsDown ? down : up, Time.deltaTime * 8f);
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

        // (-1: not looked yet. A lever that was pulled before the player came is not heard.)
        private int heard = -1;

        protected override void OnUsedUp() { }
    }
}
