using UnityEngine;

// ObjectPlacementEngine, part 5: how much of each ground cover (grass, flowers, reeds) grows where in a chunk. The same
// rules as for objects, asked every two metres instead of at every tuft: hundreds of thousands of tufts read between those
// answers when they are planted, and check the ground they stand on themselves.
public static partial class ObjectPlacementEngine
{
    /// <summary>
    /// The shares of all ground covers in one chunk. Null when none of them grows there, or when
    /// <paramref name="token"/> was cancelled on the way. Safe to call for several chunks at once on different threads.
    /// </summary>
    public static CoverMap Cover(PlacementPlan plan, ChunkInput input, WorkToken token = null)
    {
        return plan != null && plan.HasCover && input != null && input.HeightMap != null
            ? Cover(plan, input, new PlacementEnvironment(plan, input), token)
            : null;
    }

    private static CoverMap Cover(PlacementPlan plan, ChunkInput input, PlacementEnvironment env, WorkToken token)
    {
        var map = new CoverMap(input.OriginX, input.OriginY, input.Span, plan.Covers.Length);
        int side = map.Side;

        // The biomes first: most covers belong to one, and most chunks have few.
        var biomes = new int[side * side];
        var present = new bool[plan.Biomes.Count];
        for (int j = 0; j < side; j++)
        {
            for (int i = 0; i < side; i++)
            {
                Biome biome = env.BiomeAtCell(input.OriginX + i * CoverMap.Step, input.OriginY + j * CoverMap.Step);
                int index = -1;
                if (biome != null && plan.BiomeIndex.TryGetValue(biome, out int found))
                    present[index = found] = true;
                biomes[j * side + i] = index;
            }
        }

        bool any = false;
        foreach (CoverLayer cover in plan.Covers)
        {
            if (token != null && token.IsCancelled)
                return null;
            bool grows = false;
            for (int b = 0; b < present.Length; b++)
                grows |= present[b] && cover.Site.AllowedBiome[b];
            if (!grows)
                continue;

            var shares = new byte[side * side];
            bool some = false;
            for (int j = 0; j < side; j++)
            {
                float z = input.OriginY + j * CoverMap.Step;
                for (int i = 0; i < side; i++)
                {
                    int biome = biomes[j * side + i];
                    if (biome < 0 || !cover.Site.AllowedBiome[biome])
                        continue;
                    byte share = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(CoverShare(plan, env, cover, biome, input.OriginX + i * CoverMap.Step, z)));
                    shares[j * side + i] = share;
                    some |= share != 0;
                }
            }
            if (!some)
                continue;
            map.Shares[cover.Index] = shares;
            any = true;
        }
        return any ? map : null;
    }

    private static float CoverShare(PlacementPlan plan, PlacementEnvironment env, CoverLayer cover, int biome, float x, float z)
    {
        float share = NoiseFactor(cover.Def.densityNoise, cover.Seed, cover.Salt, x, z);
        if (share > 0f)
            share *= plan.Patterns[biome].Factor(cover.Def.pattern, x, z, plan.WorldSeed) / cover.Peak;
        if (share <= 0f || !JudgeSite(plan, env, cover.Site, biome, x, z, out SiteInfo site, out _))
            return 0f;
        return share * site.Soft;
    }
}
