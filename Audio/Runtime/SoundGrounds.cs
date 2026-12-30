using System.Collections.Generic;
using ProceduralDungeon;
using UnityEngine;

/// <summary>
/// What the ground under somebody is made of, for the sound of steps: a <see cref="SoundGroundTag"/> on it, else the names of its
/// physics material, material and object ("Wooden Bridge"), else the kind of dungeon or the biome they stand in.
/// </summary>
public static class SoundGrounds
{
    private static readonly Dictionary<Collider, (SoundGround? ground, float at)> known = new Dictionary<Collider, (SoundGround?, float)>();
    private static readonly Dictionary<Biome, SoundGround> biomes = new Dictionary<Biome, SoundGround>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        known.Clear();
        biomes.Clear();
    }

    private static readonly (SoundGround ground, string[] words)[] Words =
    {
        (SoundGround.Water, new[] { "water", "puddle", "shallow" }),
        (SoundGround.Snow, new[] { "snow", "snowy", "frost", "ice", "icy", "frozen", "arctic", "glacier", "tundra", "polar", "winter" }),
        (SoundGround.Sand, new[] { "sand", "sandy", "desert", "beach", "dune", "dunes", "savanna", "savannah", "ash" }),
        (SoundGround.Grass, new[] { "grass", "grassland", "moss", "leaves", "meadow", "forest", "jungle", "plains", "prairie", "woods", "grove", "field" }),
        (SoundGround.Metal, new[] { "metal", "iron", "steel", "grate", "bronze", "copper" }),
        (SoundGround.Wood, new[] { "wood", "wooden", "plank", "planks", "bridge", "parquet", "timber", "crate", "log", "boardwalk" }),
        (SoundGround.Dirt, new[] { "dirt", "mud", "muddy", "soil", "earth", "swamp", "marsh", "road", "path", "farm", "gravel", "flesh", "fungal" }),
        (SoundGround.Stone, new[] { "stone", "rock", "rocky", "cobble", "cobblestone", "brick", "tile", "tiles", "marble", "concrete", "mountain", "mountains", "cave", "slate", "volcano", "volcanic", "cliff" }),
    };

    /// <summary>What a name says about a ground (null = nothing).</summary>
    public static SoundGround? Named(string name)
    {
        if (!string.IsNullOrEmpty(name))
            foreach ((SoundGround ground, string[] words) in Words)
                if (SoundWords.HasAny(name, words))
                    return ground;
        return null;
    }

    /// <summary>What most floors of a kind of dungeon are made of.</summary>
    public static SoundGround Of(DungeonType type)
    {
        switch (type)
        {
            case DungeonType.DeepCaves:
            case DungeonType.FungalHive:
            case DungeonType.OvergrownRuins: return SoundGround.Dirt;
            case DungeonType.FrozenDepths: return SoundGround.Snow;
            default: return SoundGround.Stone;
        }
    }

    /// <summary>What a biome's ground is made of: by its name, else by how warm and dry it is.</summary>
    public static SoundGround Of(Biome biome)
    {
        if (biome == null)
            return SoundGround.Dirt;
        if (!biomes.TryGetValue(biome, out SoundGround ground))
            biomes[biome] = ground = Named(biome.name) ?? Named(((Object)biome).name) ??
                (biome.idealTemperature < 0.2f ? SoundGround.Snow : biome.idealMoisture < 0.2f ? SoundGround.Sand : SoundGround.Grass);
        return ground;
    }

    /// <summary>The ground under a pair of feet.</summary>
    public static SoundGround Under(Vector3 feet, GameObject who = null)
    {
        SoundGround? said = null;
        DungeonInstance dungeon = null;
        if (ScenePhysics.Raycast(feet + Vector3.up * 0.4f, Vector3.down, out RaycastHit hit, 1.4f, ~0, QueryTriggerInteraction.Ignore) &&
            (who == null || !hit.collider.transform.IsChildOf(who.transform)))
        {
            dungeon = hit.collider.GetComponentInParent<DungeonInstance>();
            said = Of(hit.collider);
        }
        if (said.HasValue)
            return said.Value;
        if (dungeon != null && dungeon.Profile != null)
        {
            FloorModifier twist = dungeon.ModifierOf(dungeon.FloorAt(feet));
            return twist == FloorModifier.Frozen ? SoundGround.Snow : twist == FloorModifier.Overgrown ? SoundGround.Dirt : Of(dungeon.Profile.Type);
        }
        if (LoadedTerrain.WaterAt(feet.x, feet.z, out float surface) != WaterBodyType.None && surface > feet.y + 0.05f && surface < feet.y + 2f)
            return SoundGround.Water;
        Biome biome = LoadedTerrain.BiomeAt(feet.x, feet.z);
        return biome != null ? Of(biome) : SoundGround.Stone;
    }

    // What the object itself says. Remembered: names make garbage, and people walk on the same floor for a while.
    private static SoundGround? Of(Collider ground)
    {
        if (known.TryGetValue(ground, out (SoundGround? ground, float at) was) && Time.time - was.at < 20f)
            return was.ground;
        if (known.Count > 200)
            known.Clear();
        SoundGround? said = null;
        var tag = ground.GetComponentInParent<SoundGroundTag>();
        if (tag != null)
            said = tag.ground;
        else if (ground.GetComponentInParent<EndlessTerrain>() == null)
        {
            if (ground.sharedMaterial != null)
                said = Named(ground.sharedMaterial.name);
            if (!said.HasValue && ground.GetComponentInParent<DungeonInstance>() == null)
            {
                Renderer look = ground.GetComponent<Renderer>();
                said = look != null && look.sharedMaterial != null ? Named(look.sharedMaterial.name) : null;
            }
            said ??= Named(ground.name);
        }
        known[ground] = (said, Time.time);
        return said;
    }
}
