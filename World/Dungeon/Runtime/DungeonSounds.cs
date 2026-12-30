using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Has the dungeon this machine's player is in sound like its floor and the room they are in (see
    /// <see cref="DungeonSoundTable"/>). Added to the dungeon root by the builder, on the server's dungeon and on a client's copy
    /// alike; each machine only plays what its own player hears.
    /// </summary>
    [RequireComponent(typeof(DungeonInstance))]
    public class DungeonSounds : MonoBehaviour
    {
        /// <summary>Seconds in a room before its mood is heard, and after leaving it before it goes: walking through a door and back changes nothing.</summary>
        private const float ComesAfter = 1.2f, GoesAfter = 3f;

        private DungeonInstance dungeon;
        private readonly object floorKey = new object(), roomKey = new object();
        private float next, since;
        private Soundscape heard, wanted;
        private bool inside;

        /// <summary>The dungeon this machine's player is in (null = none).</summary>
        public static DungeonSounds Current { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Current = null;

        private DungeonSoundTable Table => dungeon != null && dungeon.Profile != null ? dungeon.Profile.Sounds : null;

        private void Awake() => dungeon = GetComponent<DungeonInstance>();

        private void Update()
        {
            if (Time.unscaledTime < next)
                return;
            next = Time.unscaledTime + 0.3f;
            CombatEntity player = PlayerLocator.Local;
            if (dungeon == null || dungeon.Layout == null || dungeon.Profile == null || player == null || !DungeonFloorAtmosphere.LocalPlayerInside(dungeon))
            {
                Leave();
                return;
            }
            Current = this;
            DungeonType type = dungeon.Profile.Type;
            Soundscapes.Set(this, DungeonSoundPlan.Everywhere(Table, type), Soundscapes.Dungeon);
            if (!inside)
            {
                inside = true;
                SoundLibrary.Play(ThingSound.Portal, player.Center, 0.8f);
            }
            Vector3 at = player.transform.position;
            int floor = dungeon.FloorAt(at);
            if (floor < 0 || floor >= dungeon.FloorCount)
                return;
            FloorSpec spec = dungeon.Layout.Floors[floor].Spec;
            Soundscape ofFloor = DungeonSoundPlan.Floor(Table, type, floor, dungeon.FloorCount, spec.Style, spec.Modifier);
            Soundscape ofRoom = null;
            if (dungeon.TryGetArea(at, out Area area) && area != null)
            {
                ofRoom = DungeonSoundPlan.Room(Table, area.Role, area.Tag);
                if (ofFloor == null && (area.Kind == AreaKind.Cavern || area.Style == ZoneStyle.Cavern))
                    ofRoom = ofRoom != null ? ofRoom : DungeonSoundPlan.Caves(Table, type);
            }
            Soundscapes.Set(floorKey, ofFloor, Soundscapes.Floor);
            if (ofRoom != wanted)
            {
                wanted = ofRoom;
                since = Time.time;
            }
            if (wanted != heard && Time.time - since >= (wanted != null ? ComesAfter : GoesAfter))
            {
                heard = wanted;
                Soundscapes.Set(roomKey, heard, Soundscapes.Room);
            }
        }

        private void Leave()
        {
            if (Current == this)
                Current = null;
            inside = false;
            heard = wanted = null;
            Soundscapes.Clear(this);
            Soundscapes.Clear(floorKey);
            Soundscapes.Clear(roomKey);
        }

        private void OnDisable() => Leave();

        /// <summary>The music of a fight here.</summary>
        internal Soundscape Fight(bool boss) => DungeonSoundPlan.Fight(Table, boss);

        /// <summary>
        /// Plays the sound of a thing where it is: the one its dungeon has for it, else the package's. Things placed by hand
        /// outside of a dungeon sound, too.
        /// </summary>
        public static void Play(ThingSound what, Component thing, float volume = 1f)
        {
            if (thing == null || !GameAudio.Enabled || !Application.isPlaying || GameCues.Has(what))
                return;
            var dungeon = thing.GetComponentInParent<DungeonInstance>();
            DungeonSoundTable table = dungeon != null && dungeon.Profile != null ? dungeon.Profile.Sounds : null;
            Vector3 at = thing.transform.position + Vector3.up;
            SoundSet own = table != null ? table.SoundOf(what) : null;
            if (own != null)
                own.Play(at, volume);
            else if (table == null || table.builtInForTheRest)
                SoundLibrary.Play(dungeon != null && dungeon.Profile != null ? DungeonSoundPlan.MadeOf(what, dungeon.Profile.Type) : what, at, volume);
        }
    }
}
