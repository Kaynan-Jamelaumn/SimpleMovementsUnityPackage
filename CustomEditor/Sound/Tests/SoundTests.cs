#if UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProceduralDungeon;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Changing over from one piece to the next, who is heard first, and that every place, thing and creature has its sound.</summary>
public class SoundTests
{
    private readonly List<Object> made = new List<Object>();

    [TearDown]
    public void CleanUp()
    {
        foreach (Object o in made)
            if (o != null)
                Object.DestroyImmediate(o);
        made.Clear();
    }

    private AudioClip Clip(string name, int seconds = 60)
    {
        AudioClip clip = AudioClip.Create(name, seconds * 1000, 1, 1000, false);
        made.Add(clip);
        return clip;
    }

    private FadingTrack Track(out AudioSource source)
    {
        var go = new GameObject("Track");
        made.Add(go);
        source = go.AddComponent<AudioSource>();
        return new FadingTrack(AudioCategory.Music, source);
    }

    private Soundscape Scape(string name, Action<Soundscape> fill = null)
    {
        var s = ScriptableObject.CreateInstance<Soundscape>();
        s.name = name;
        fill?.Invoke(s);
        made.Add(s);
        return s;
    }

    private static float Heard(AudioSource s) => s != null ? GameAudio.GetLevel(s) : 0f;

    [Test]
    public void OneThingTurnsTheMusicDownWithoutUndoingAnother()
    {
        FadingTrack track = Track(out AudioSource source);
        track.Play(Clip("Song"), 0.8f);
        Assert.AreEqual(0.8f, Heard(source), 0.01f);
        track.Turn("voice", 0.5f, 0f);
        track.Turn("pause", 0.5f, 0f);
        Assert.AreEqual(0.2f, Heard(source), 0.01f);
        track.Turn("voice", 1f, 0f);
        Assert.AreEqual(0.4f, Heard(source), 0.01f);
        track.Turn("pause", 1f, 1f);
        track.Tick(0.5f);
        Assert.AreEqual(0.6f, Heard(source), 0.01f);
        track.Tick(5f);
        Assert.AreEqual(0.8f, Heard(source), 0.01f);
    }

    [Test]
    public void TheNewPieceComesUpWhileTheOldOneGoesDown()
    {
        FadingTrack track = Track(out AudioSource first);
        AudioClip a = Clip("A"), b = Clip("B"), c = Clip("C");
        track.Play(a);
        track.Play(b, 1f, 2f);
        AudioSource second = track.Source;
        Assert.AreNotSame(first, second);
        Assert.AreSame(b, track.Clip);
        track.Tick(1f);
        Assert.AreEqual(Heard(first), Heard(second), 0.01f, "in the middle both are as loud");
        Assert.Greater(Heard(second), 0.65f, "and nothing sinks in between");
        // Another change in the middle of this one: the last piece asked for is the one that stays.
        track.Play(c, 1f, 2f);
        for (int i = 0; i < 30; i++)
            track.Tick(0.1f);
        Assert.AreSame(c, track.Clip);
        Assert.AreSame(c, track.Source.clip);
        Assert.AreEqual(1f, Heard(track.Source), 0.01f);
        Assert.AreEqual(0f, Heard(track.Source == first ? second : first), 0.01f);
        track.Stop(1f);
        track.Tick(2f);
        Assert.IsNull(track.Clip);
        Assert.AreEqual(0f, Heard(first) + Heard(second), 0.01f);
    }

    [Test]
    public void EachPartComesFromTheMostImportantPlaceThatHasIt()
    {
        object dungeon = new object(), room = new object(), fight = new object();
        AudioClip song = Clip("Song"), wind = Clip("Wind"), fire = Clip("Fire");
        Soundscape whole = Scape("Dungeon", s => { s.music = new[] { song }; s.ambience = wind; s.echo = SoundEcho.Hall; });
        Soundscape kitchen = Scape("Kitchen", s => s.ambience = fire);
        Soundscape battle = Scape("Battle", s => s.music = new[] { Clip("Drums") });
        Soundscape hush = Scape("Hush", s => s.silence = true);
        try
        {
            Soundscapes.Set(room, kitchen, Soundscapes.Room);
            Soundscapes.Set(dungeon, whole, Soundscapes.Dungeon);
            Assert.AreSame(whole, Soundscapes.MusicFrom, "a room without music keeps the dungeon's");
            Assert.AreSame(kitchen, Soundscapes.AirFrom);
            Assert.AreEqual(SoundEcho.Hall, Soundscapes.Echo);
            Soundscapes.Set(fight, battle, Soundscapes.Fight);
            Assert.AreSame(battle, Soundscapes.MusicFrom);
            Assert.AreSame(kitchen, Soundscapes.AirFrom, "the fire goes on in a fight");
            Soundscapes.Clear(fight);
            Soundscapes.Set(room, hush, Soundscapes.Room);
            Assert.AreSame(hush, Soundscapes.MusicFrom);
            Assert.AreSame(whole, Soundscapes.AirFrom);
            Soundscapes.Set(room, null, Soundscapes.Room);
            Assert.AreSame(whole, Soundscapes.MusicFrom);
        }
        finally
        {
            Soundscapes.Clear(dungeon);
            Soundscapes.Clear(room);
            Soundscapes.Clear(fight);
        }
        Assert.IsNull(Soundscapes.MusicFrom);
    }

    [Test]
    public void TheSameTakeIsNeverPlayedTwiceInARow()
    {
        var set = new SoundSet { clips = new[] { Clip("1"), null, Clip("2"), Clip("3") } };
        AudioClip last = null;
        for (int i = 0; i < 200; i++)
        {
            AudioClip now = set.Pick();
            Assert.IsNotNull(now);
            Assert.AreNotSame(last, now);
            last = now;
        }
        Assert.IsNull(new SoundSet().Pick());
    }

    [Test]
    public void EveryPlaceOfEveryDungeonHasItsSound()
    {
        SoundLibrary library = SoundLibrary.Instance;
        Assert.IsNotNull(library, "AudioSystem/Resources/SimpleMovements/Sound Library");
        var songs = new HashSet<AudioClip>();
        foreach (DungeonType type in Enum.GetValues(typeof(DungeonType)))
        {
            Soundscape s = DungeonSoundPlan.Everywhere(null, type);
            Assert.IsNotNull(s, type.ToString());
            Assert.IsTrue(s.HasMusic && s.HasAmbience && s.HasScattered && s.echo != SoundEcho.AsAround, type.ToString());
            Assert.IsTrue(songs.Add(s.music[0]), type + " has a theme song of its own");
        }
        foreach (FloorModifier twist in Enum.GetValues(typeof(FloorModifier)))
            if (twist != FloorModifier.None)
                Assert.IsNotNull(DungeonSoundPlan.Floor(null, DungeonType.Fortress, 1, 3, FloorStyle.Rooms, twist), twist.ToString());
        Assert.IsNotNull(DungeonSoundPlan.Floor(null, DungeonType.Fortress, 1, 3, FloorStyle.Caverns, FloorModifier.None), "a cave floor in a fortress");
        Assert.IsNull(DungeonSoundPlan.Floor(null, DungeonType.Fortress, 1, 3, FloorStyle.Rooms, FloorModifier.None));
        foreach (AreaRole role in Enum.GetValues(typeof(AreaRole)))
        {
            string place = DungeonSoundPlan.PlaceOf(role, "");
            if (place != null)
                Assert.IsNotNull(library.Place(place), role + ": " + place);
        }
        Assert.IsNotNull(DungeonSoundPlan.Fight(null, false));
        Assert.IsNotNull(DungeonSoundPlan.Fight(null, true));
        foreach (string place in new[] { "Meadow", "Forest", "Desert", "Snow", "Mountains", "Swamp", "Coast" })
            Assert.IsTrue(library.Place(place) != null && library.Place(place + " Night") != null, place);
        foreach (ThingSound what in Enum.GetValues(typeof(ThingSound)))
            Assert.IsNotNull(library.SoundOf(what), what.ToString());
        foreach (SoundGround ground in Enum.GetValues(typeof(SoundGround)))
            Assert.IsTrue(library.steps.Exists(s => s.ground == ground && s.sound.HasSound), ground.ToString());
    }

    [Test]
    public void OwnSoundsAreHeardBeforeThePackages()
    {
        Soundscape own = Scape("Own", s => s.silence = true), deep = Scape("Deep"), chapel = Scape("Chapel");
        var table = ScriptableObject.CreateInstance<DungeonSoundTable>();
        made.Add(table);
        table.everywhere = own;
        table.floors.Add(new DungeonSoundTable.FloorSound { floors = new Vector2Int(2, 3), sounds = deep });
        table.rooms.Add(new DungeonSoundTable.RoomSound { tag = "Chapel", sounds = chapel });
        Assert.AreSame(own, DungeonSoundPlan.Everywhere(table, DungeonType.Crypt));
        Assert.IsNull(DungeonSoundPlan.Floor(table, DungeonType.Crypt, 0, 4, FloorStyle.Rooms, FloorModifier.None));
        Assert.AreSame(deep, DungeonSoundPlan.Floor(table, DungeonType.Crypt, 1, 4, FloorStyle.Rooms, FloorModifier.Flooded));
        Assert.AreSame(deep, DungeonSoundPlan.Floor(table, DungeonType.Crypt, 2, 4, FloorStyle.Rooms, FloorModifier.None));
        Assert.IsNull(DungeonSoundPlan.Floor(table, DungeonType.Crypt, 3, 4, FloorStyle.Rooms, FloorModifier.None));
        Assert.AreSame(chapel, DungeonSoundPlan.Room(table, AreaRole.None, "chapel"));
        Assert.IsNotNull(DungeonSoundPlan.Room(table, AreaRole.Rest, ""), "the package's for what is left empty");
        table.builtInForTheRest = false;
        Assert.IsNull(DungeonSoundPlan.Room(table, AreaRole.Rest, ""));
        Assert.IsNull(DungeonSoundPlan.Fight(table, true));
    }

    [Test]
    public void CreaturesAreRecognizedByTheirNames()
    {
        SoundLibrary library = SoundLibrary.Instance;
        foreach ((string name, string voice) in new[]
        {
            ("Forest_Wolf(Clone)", "Beast"), ("DarkSpiderQueen", "Insect"), ("Skeleton Archer 2", "Skeleton"), ("Giant Rat", "Small"), ("Frost Giant", "Giant"), ("GreenSlime", "Slime"), ("Bone Dragon", "Dragon"),
            ("Bandit", "Human"), ("Cave Bat", "Bird"), ("Stone Golem", "Golem"), ("Mountain Troll", "Giant"), ("Goblins", "Small"),
        })
            Assert.AreEqual(voice, library.VoiceNamed(name)?.name, name);
        Assert.AreEqual("Human", library.VoiceNamed("Pirate Antelope").name, "no rat and no ant in it");
        Assert.IsNull(library.VoiceNamed("Xyzzy"));
        Assert.IsNull(library.VoiceFor("Xyzzy", 1.2f, true), "a peaceful stranger does not growl");
        Assert.AreEqual("Giant", library.VoiceFor("Xyzzy", 4f, false).name);
        foreach (CreatureVoice v in library.voices)
            Assert.IsTrue(v.idle.HasSound && v.alert.HasSound && v.attack.HasSound && v.hurt.HasSound && v.death.HasSound && v.words.Any(), v.name);
        Assert.Less(library.voices[0].PitchOf(library.voices[0].height * 2f), 1f, "a large one sounds deeper");
    }
}
#endif
