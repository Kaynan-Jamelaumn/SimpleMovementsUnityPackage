using System;
using System.Collections.Generic;
using ProceduralDungeon;
using UnityEngine;

/// <summary>
/// What makes the game sound without being set up: the open world's soundscape, the music of a fight, and voices for mobs that
/// have none. Runs by itself wherever the <see cref="SoundLibrary"/> is in the project; its switches turn each part off.
/// Sounds only, on this machine only: nothing here changes the game.
/// </summary>
internal sealed class SoundAround : MonoBehaviour
{
    /// <summary>How far away the sea is heard, and mobs count as a fight (metres).</summary>
    private const float SeaWithin = 28f, FightWithin = 45f, VoicesWithin = 60f;
    /// <summary>Seconds a mob must be after the player before the music changes, and the music goes on after the last one.</summary>
    private const float FightAfter = 0.7f, FightGoesOn = 7f;

    private readonly object fight = new object(), land = new object(), sea = new object();
    private float next, fightSince = -1f, lastFoe = -100f;
    private bool boss, fighting;
    private Transform told;
    private static readonly HashSet<CombatEntity> looked = new HashSet<CombatEntity>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Begin()
    {
        looked.Clear();
        if (!GameAudio.Enabled || SoundLibrary.Instance == null)
            return;
        var go = new GameObject("[Sound Around]");
        DontDestroyOnLoad(go);
        go.AddComponent<SoundAround>();
        // The things that happen in the game sound too (its empty slots take the library's sounds).
        if (FindAnyObjectByType<GameCues>() == null)
            go.AddComponent<GameCues>();
    }

    private void Update()
    {
        if (Time.unscaledTime < next)
            return;
        next = Time.unscaledTime + 0.4f;
        SoundLibrary library = SoundLibrary.Instance;
        CombatEntity player = PlayerLocator.Local;
        if (library == null || player == null)
        {
            Soundscapes.Clear(fight);
            Soundscapes.Clear(land);
            Soundscapes.Clear(sea);
            fighting = false;
            return;
        }
        if (told != player.transform && SoundManager.Instance != null)
        {
            told = player.transform;
            SoundManager.Instance.SetPlayerTransform(told);
        }
        Vector3 at = player.transform.position;
        DungeonSounds dungeon = DungeonSounds.Current;
        World(dungeon == null, at);
        Mobs(library, player, at, dungeon);
    }

    // ------------------------------------------------------------------ the open world

    private void World(bool outside, Vector3 at)
    {
        Biome biome = outside ? LoadedTerrain.BiomeAt(at.x, at.z) : null;
        if (biome == null)
        {
            Soundscapes.Clear(land);
            Soundscapes.Clear(sea);
            return;
        }
        WorldSounds own = WorldSounds.Active;
        bool night = WorldTime.IsNight;
        Soundscapes.Set(land, own != null ? own.Of(biome, night) : WorldSounds.BuiltIn(biome, night), Soundscapes.World);
        Soundscape coast = null;
        if (NearTheSea(at))
            coast = own != null && own.coast != null ? own.coast : own == null || own.builtInForTheRest ? Place("Sea Near") : null;
        Soundscapes.Set(sea, coast, Soundscapes.World + 2);
    }

    private static Soundscape Place(string name)
    {
        SoundLibrary library = SoundLibrary.Instance;
        return library != null && library.world ? library.Place(name) : null;
    }

    private static bool NearTheSea(Vector3 at)
    {
        for (int i = 0; i < 9; i++)
        {
            float angle = i * Mathf.PI / 4f, far = i == 8 ? 0f : SeaWithin;
            if (LoadedTerrain.WaterAt(at.x + Mathf.Cos(angle) * far, at.z + Mathf.Sin(angle) * far, out _) == WaterBodyType.Ocean)
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ mobs: their voices, and the fight

    private void Mobs(SoundLibrary library, CombatEntity player, Vector3 at, DungeonSounds dungeon)
    {
        bool foe = false;
        IReadOnlyList<CombatEntity> all = CombatEntity.All;
        for (int i = 0; i < all.Count; i++)
        {
            CombatEntity e = all[i];
            if (e == null || e.Kind != CombatEntity.EntityKind.Mob || e.gameObject.scene != player.gameObject.scene)
                continue;
            float away = (e.transform.position - at).sqrMagnitude;
            if (away > VoicesWithin * VoicesWithin)
                continue;
            if (library.creatures && looked.Add(e))
                GiveVoice(e);
            if (away > FightWithin * FightWithin || !e.IsAlive || !player.IsAlive)
                continue;
            var mob = e.GetComponent<MobMovementStateMachine>();
            if (mob == null || mob.VisibleTarget != player)
                continue;
            foe = true;
            var spawned = e.GetComponent<DungeonSpawned>();
            boss |= spawned != null && spawned.kind == PlacementKind.Boss;
        }
        if (looked.Count > 400)
            looked.RemoveWhere(e => e == null);

        float now = Time.time;
        if (foe)
        {
            if (fightSince < 0f)
                fightSince = now;
            lastFoe = now;
        }
        else if (!fighting || now - lastFoe > FightGoesOn || !player.IsAlive)
        {
            fightSince = -1f;
            boss = false;
        }
        fighting = fightSince >= 0f && now - fightSince >= (boss ? 0f : FightAfter);
        Soundscape sounds = !fighting ? null
            : dungeon != null ? dungeon.Fight(boss)
            : WorldSounds.Active != null && WorldSounds.Active.fight != null ? WorldSounds.Active.fight
            : library.fightMusic ? library.Place(boss ? "Boss Fight" : "Fight") : null;
        Soundscapes.Set(fight, sounds, boss ? Soundscapes.Boss : Soundscapes.Fight);
    }

    private static void GiveVoice(CombatEntity e)
    {
        if (e.GetComponentInChildren<CharacterSounds>(true) == null)
            e.gameObject.AddComponent<CharacterSounds>();
    }
}
