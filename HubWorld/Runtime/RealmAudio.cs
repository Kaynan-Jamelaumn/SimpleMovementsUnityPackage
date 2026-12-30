using UnityEngine;

namespace HubWorld
{
    /// <summary>
    /// The music and ambience of where this machine's player is: the City, the World (optionally per zone ring around
    /// the city - calm in the Safe Zone, tense in the Dangerous Zone) or a dungeon. It says so to the <see cref="Soundscapes"/>,
    /// which change over whenever the player changes realm or zone. A dungeon with sounds of its own (every one has, unless they
    /// were taken out) is heard before Dungeon Music; what is empty here takes the package's sounds.
    /// <para>Put one in the City scene (Tools ▸ SimpleMovements ▸ Scene ▸ Create Realm Music); it survives scene changes
    /// with the SoundManager. Each machine plays the music of its own player; a dedicated server plays nothing.</para>
    /// </summary>
    public class RealmAudio : MonoBehaviour
    {
        [Header("City")]
        public AudioClip cityMusic;
        public AudioClip cityAmbience;

        [Header("World")]
        [Tooltip("Music in the open world (used for every ring without its own music below).")]
        public AudioClip worldMusic;
        [Tooltip("Music per zone ring around the city, in ring order (0 = Safe Zone, 1 = Frontier...). Empty entries use World Music.")]
        public AudioClip[] worldZoneMusic = new AudioClip[0];
        public AudioClip worldAmbience;

        [Header("Dungeons")]
        public AudioClip dungeonMusic;
        public AudioClip dungeonAmbience;

        [Header("Fading")]
        [Tooltip("Seconds of cross-fade between two pieces of music.")]
        [Min(0f)] public float fadeTime = 2.5f;
        [Tooltip("Seconds between two checks of the player's realm and zone.")]
        [Min(0.1f)] public float checkInterval = 0.5f;

        private AudioClip currentMusic, currentAmbience;
        private Soundscape current;
        private float nextCheck;

        private void Awake()
        {
            if (GameNet.NetAuthority.IsHeadless)
            {
                enabled = false;
                return;
            }
            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            if (Time.unscaledTime < nextCheck)
                return;
            nextCheck = Time.unscaledTime + checkInterval;
            Pick(out AudioClip music, out AudioClip ambience);
            if (music == currentMusic && ambience == currentAmbience)
                return;
            currentMusic = music;
            currentAmbience = ambience;
            Soundscape was = current;
            current = music != null || ambience != null ? Soundscape.Of(music, ambience, fadeTime) : null;
            Soundscapes.Set(this, current, Soundscapes.Realm);
            if (was != null)
                Destroy(was);
        }

        private void OnDisable()
        {
            Soundscapes.Clear(this);
            currentMusic = currentAmbience = null;
        }

        private void Pick(out AudioClip music, out AudioClip ambience)
        {
            music = currentMusic;
            ambience = currentAmbience;
            CombatEntity local = PlayerLocator.Local;
            if (local == null)
                return;
            if (ProceduralDungeon.DungeonSession.RunOf(local.gameObject) != null)
            {
                music = dungeonMusic;
                ambience = dungeonAmbience;
                return;
            }
            PlayerRealmState s = PlayerRealmState.Of(local);
            RealmKind realm = s != null ? s.Realm : RealmKind.City;
            switch (realm)
            {
                case RealmKind.World:
                    music = WorldMusicAt(local.transform.position);
                    ambience = worldAmbience;
                    break;
                case RealmKind.Dungeon:
                    music = dungeonMusic;
                    ambience = dungeonAmbience;
                    break;
                case RealmKind.City:
                    music = cityMusic;
                    ambience = cityAmbience;
                    if (music == null && ambience == null && SoundLibrary.Instance != null && SoundLibrary.Instance.world)
                    {
                        Soundscape city = SoundLibrary.Instance.Place("City");
                        music = city != null && city.HasMusic ? city.music[0] : null;
                        ambience = city != null ? city.ambience : null;
                    }
                    break;
                default:
                    break; // travelling: keep what plays
            }
        }

        private AudioClip WorldMusicAt(Vector3 position)
        {
            HubWorldDirector director = HubWorldDirector.Instance;
            if (director != null && director.Zones != null && worldZoneMusic != null && worldZoneMusic.Length > 0)
            {
                int ring = director.Zones.At(position).index;
                if (ring >= 0)
                {
                    AudioClip c = worldZoneMusic[Mathf.Min(ring, worldZoneMusic.Length - 1)];
                    if (c != null)
                        return c;
                }
            }
            return worldMusic;
        }
    }
}
