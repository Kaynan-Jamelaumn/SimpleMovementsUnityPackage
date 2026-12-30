using UnityEngine;

/// <summary>
/// The voice of a kind of creature: what it sounds like when it stands about, notices somebody, attacks, is hurt and dies. One
/// asset for all wolves, one for all skeletons; a <see cref="CharacterSounds"/> plays it, higher for a small one and deeper for a
/// large one. Mobs without a voice of their own get a fitting one by their name (<see cref="SoundLibrary.VoiceFor"/>).
/// <para>Create ▸ SimpleMovements ▸ Audio ▸ Creature Voice.</para>
/// </summary>
[CreateAssetMenu(menuName = "SimpleMovements/Audio/Creature Voice", fileName = "Creature Voice")]
public class CreatureVoice : ScriptableObject
{
    [Tooltip("Words in the name of a mob that say it has this voice (\"wolf\", \"hound\").")]
    public string[] words = new string[0];
    [Tooltip("How tall such a creature usually is (metres): one twice as tall sounds deeper.")]
    [Min(0.1f)] public float height = 1.8f;

    [Header("What it says")]
    [Tooltip("Now and then while nothing happens.")]
    public SoundSet idle = new SoundSet();
    [Tooltip("When it notices an enemy.")]
    public SoundSet alert = new SoundSet { maxDistance = 45f };
    public SoundSet attack = new SoundSet { maxDistance = 35f };
    public SoundSet hurt = new SoundSet { maxDistance = 35f };
    public SoundSet death = new SoundSet { maxDistance = 45f };

    [Tooltip("Seconds between two idle sounds: one between the two values is picked each time.")]
    public Vector2 idleEvery = new Vector2(9f, 24f);
    [Tooltip("Its steps are heard: off for what glides, flies or has no feet.")]
    public bool hasFeet = true;
    [Tooltip("Metres between two steps of one of its usual size.")]
    [Min(0.2f)] public float stepLength = 1.4f;

    /// <summary>How much higher or deeper one that is <paramref name="tall"/> metres tall sounds.</summary>
    public float PitchOf(float tall) => tall <= 0f || height <= 0f ? 1f : Mathf.Clamp(Mathf.Pow(height / tall, 0.4f), 0.65f, 1.5f);
}
