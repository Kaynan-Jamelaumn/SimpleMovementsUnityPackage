using System;
using System.Collections.Concurrent;
using UnityEngine;

/// <summary>
/// Oceans are a world-scale geographic feature, decided by a very low-frequency, domain-warped
/// "continent" field - never by terrain simply being low. A large inland low area therefore stays land
/// (or becomes a lake, see <see cref="LakeGenerator"/>) instead of silently turning into sea.
///
/// The field also shapes the terrain around it: a beach that ramps up from sea level on the land side,
/// a continental shelf that drops to the deep seafloor on the ocean side, a gentle inland rise so land
/// generally climbs away from coasts (which is what gives rivers a tendency to drain toward the sea),
/// and occasional islands out in open water. Everything is continuous across the coastline, and a pure
/// function of world position, so neighboring chunks always agree on where the coast is.
///
/// Coasts vary along their length: a slow "coast character" field makes some stretches sandy beaches,
/// others rocky shores and others tall, tiered cliffs (with deeper water and boulders at their foot),
/// and off the most rugged cliff coasts the occasional sea stack rises out of the water.
/// </summary>
public static partial class OceanGenerator
{
    private const float WarpSaltX = 911.3f;
    private const float WarpSaltY = 1733.9f;
    private const float ContinentSalt = 2477.1f;
    private const float CoastDetailSalt = 2819.3f;
    private const float IslandSalt = 3121.7f;
    private const float CoastCharacterSalt = 3517.3f;
    private const float CliffSalt = 3907.9f;
    private const float RockSalt = 4211.1f;
    private const float CoastDetailStrength = 0.3f;
    // How far (in continent-noise units) from the threshold the large-scale component has to be before
    // coastline detail stops being able to flip land/ocean.
    private const float CoastDetailBand = 0.1f;
    // How steeply the ground goes down from the beach into the sea (per unit); further out it follows the shelf.
    private const float BeachSlope = 0.06f;
    // How steep the foot of a cliff is: from the waterline up, and as steeply on down below the water.
    private const float CliffFoot = 0.35f;

    /// <summary>
    /// What land near the shore keeps above sea level at least, so the water and the beach never end up in one plane (z-fighting). It is
    /// reached <see cref="WaterlineWidth"/> from the waterline: that is a smooth line then, and not a staircase.
    /// </summary>
    public const float CoastMargin = 0.25f;

    public static float WaterlineWidth(WaterSettings s) => Mathf.Max(2f, 1.2f * s.LodCells);

    /// <summary>
    /// How far from the waterline the ground is an even slope, the same above and below the water. The mesh only knows the ground at its
    /// corners: with a rock face on one side of the line and level seabed on the other, the line would come out as a zigzag.
    /// </summary>
    internal static float FootWidth(WaterSettings s) => Mathf.Max(3f, 2f * s.LodCells);

    /// <summary>As far from the waterline as <see cref="KeepWaterline"/> has anything to do, in units.</summary>
    internal static float WaterlineReach(WaterSettings s) => FootWidth(s) + 3f * Mathf.Max(1.5f, s.LodCells);

    /// <summary>
    /// Makes sure of that in the finished ground: where the coast field is steep, a cliff's foot is narrower than a square of the mesh. Close to the
    /// waterline the ground is neither higher above nor deeper below sea level than such a slope, and gets steeper quickly behind it.
    /// </summary>
    /// <param name="distance">How far from the waterline, in units.</param>
    internal static float KeepWaterline(WaterSettings s, float height, float distance)
    {
        float foot = FootWidth(s), squares = Mathf.Max(0f, distance - foot) / Mathf.Max(1.5f, s.LodCells);
        float most = CliffFoot * Mathf.Min(distance, foot) + squares * (3f + 6f * squares);
        return Mathf.Clamp(height, s.SeaLevel - most, s.SeaLevel + most);
    }

    /// <summary>
    /// The deepest the seabed may be this far from the coast (units): as steep as a cliff's foot at first, then steeper and steeper down to a depth at the
    /// end of the reach from where nobody sees the ground any more.
    /// </summary>
    internal static float SeabedNear(WaterSettings s, float distance, float reach)
    {
        const float OutOfSight = 21f;
        float foot = Mathf.Min(FootWidth(s), 0.5f * reach), t = Mathf.Clamp01((distance - foot) / (reach - foot)), shallow = CliffFoot * Mathf.Min(distance, foot);
        return s.SeaLevel - shallow - (OutOfSight - shallow) * t * (0.55f + 0.45f * t);
    }

    /// <summary>
    /// Signed "how far inland" value in continent-noise units: positive = land, negative = ocean, 0 = the
    /// coastline. Multiply by 1/<see cref="WaterSettings.ContinentGradient"/> for a rough world distance.
    /// </summary>
    public static float LandSide(WaterSettings s, float x, float y) => CoastField(s, x, y, out _);

    /// <param name="unbent">The same field without the bend it has a little way off every coast (see the end of the method).</param>
    private static float CoastField(WaterSettings s, float x, float y, out float unbent)
    {
        float scale = s.ContinentScale;
        float warpScale = scale * 0.3f;
        float warpStrength = scale * 0.1f;

        // Warping the lookup position turns smooth noise blobs into irregular coastlines with bays and
        // headlands instead of round, obviously-noise-shaped continents.
        float warpX = WaterGenerator.Fbm(x / warpScale, y / warpScale, s.Seed, WarpSaltX, 3) * warpStrength;
        float warpY = WaterGenerator.Fbm(x / warpScale, y / warpScale, s.Seed, WarpSaltY, 3) * warpStrength;
        float wx = x + warpX;
        float wy = y + warpY;

        // Large-scale continents/ocean basins, plus finer detail that roughens the coastline.
        float continent = WaterGenerator.Fbm(wx / scale, wy / scale, s.Seed, ContinentSalt, 2);
        float detail = WaterGenerator.Fbm(wx / (scale * 0.35f), wy / (scale * 0.35f), s.Seed, CoastDetailSalt, 3);

        if (s.SpawnLandRadius > 0f)
        {
            // Keeps the area around the world origin (the usual spawn point) on land.
            float r2 = (x * x + y * y) / (s.SpawnLandRadius * s.SpawnLandRadius);
            continent += 0.8f * Mathf.Exp(-r2);
        }

        float side = continent + CoastDetailStrength * detail - s.OceanThreshold;
        unbent = side;

        // Once the large-scale component is clearly inland (or clearly offshore), it alone decides:
        // detail can only reshape the coastline near an actual coast. Without this, detail noise punches
        // small isolated "seas" into the middle of continents - which would read as lakes, not ocean.
        // Piecewise-linear, so the field stays continuous.
        float largeScale = continent - s.OceanThreshold;
        if (largeScale > CoastDetailBand)
            side += (largeScale - CoastDetailBand) * 2f;
        else if (largeScale < -CoastDetailBand)
            side += (largeScale + CoastDetailBand) * 2f;

        return side;
    }

    /// <summary>Roughly how far a place is from the coast, in units: by how much the coast field changes there (<see cref="WaterSettings.ContinentGradient"/> is only the usual).</summary>
    internal static float DistanceToCoast(WaterSettings s, float x, float y, float side)
    {
        const float Step = 6f;
        float alongX = LandSide(s, x + Step, y) - side, alongY = LandSide(s, x, y + Step) - side;
        return Mathf.Abs(side) / Mathf.Max(Mathf.Sqrt(alongX * alongX + alongY * alongY) / Step, 0.5f * s.ContinentGradient);
    }

    /// <summary>
    /// The same without a jump. The coast field suddenly gets steeper a little way off the coast (see <see cref="LandSide"/>), and the
    /// distance told by it falls to a third there: an island across that line would end at it as if it was cut off. By the slope the field has
    /// without that bend the distance only grows, faster beyond the line than before it.
    /// </summary>
    private static float SmoothDistanceToCoast(WaterSettings s, float x, float y, float side)
    {
        const float Step = 6f;
        CoastField(s, x, y, out float here);
        CoastField(s, x + Step, y, out float alongX);
        CoastField(s, x, y + Step, out float alongY);
        return Mathf.Abs(side) / Mathf.Max(new Vector2(alongX - here, alongY - here).magnitude / Step, 0.5f * s.ContinentGradient);
    }

    // As far inland as the first of these the land lies above the sea; beyond the second it may lie as low as it likes.
    private const float CoastalPlain = 500f, CoastalPlainEnd = 1000f;

    /// <summary>
    /// Keeps the land behind the beach above sea level. The hollows of a gentle plain can be deeper than that, and dry land that lies
    /// lower than the sea next to it looks wrong - and rivers could only cross it on a dam. The hollows get shallower instead.
    /// </summary>
    /// <param name="distance">How far inland, in units.</param>
    private static float AboveTheSea(WaterSettings s, float height, float distance)
    {
        if (distance >= CoastalPlainEnd)
            return height;
        float room = 0.6f + 0.4f * s.BeachHeight + 0.004f * distance, usual = s.SeaLevel + 0.4f + room, below = usual - height;
        if (below <= 0f)
            return height;
        float raised = usual - room * (1f - Mathf.Exp(-0.6f * below / room));
        return Mathf.Lerp(raised, height, WaterGenerator.SmoothStep01((distance - CoastalPlain) / (CoastalPlainEnd - CoastalPlain)));
    }

    /// <summary>
    /// Shapes biome-blended land height around coastlines and replaces it with seafloor in the ocean.
    /// </summary>
    /// <param name="landHeight">Biome-blended land height at this position (including baseElevation).</param>
    /// <param name="landRelief">The noise-only part of <paramref name="landHeight"/> (baseElevation removed), reused as seafloor/island detail.</param>
    /// <param name="landSide">Output: see <see cref="LandSide"/>.</param>
    public static float ShapeHeight(WaterSettings s, float x, float y, float landHeight, float landRelief, out float landSide)
    {
        landSide = LandSide(s, x, y);
        return ShapeHeight(s, x, y, landHeight, landRelief, landSide, float.NaN);
    }

    /// <summary>
    /// As above, with <see cref="LandSide"/> already known, and optionally the seafloor shape of an ocean
    /// biome (<paramref name="seafloorRelief"/>, relative to the normal seafloor; NaN = none, in which case
    /// the land relief is reused as gentle seafloor undulation).
    /// </summary>
    /// <param name="heldBack">So far from the waterline (units) the land stays away before it starts to take over from the beach (see <see cref="Beaches"/>).</param>
    /// <param name="islandBeaches">Islands get a gentle shore for a beach, too.</param>
    public static float ShapeHeight(WaterSettings s, float x, float y, float landHeight, float landRelief, float side, float seafloorRelief,
        float heldBack = 0f, bool islandBeaches = false)
    {
        float g = s.ContinentGradient;
        float character = CoastCharacter(s, x, y);

        if (side >= 0f)
        {
            float inland = AboveTheSea(s, landHeight + s.InlandRise * WaterGenerator.SmoothStep01(side / (s.InlandRiseDistance * g)), side / g);
            // (Half of it an even slope: level ground right at the water would leave the waterline to every small bump.)
            float onBeach = Mathf.Min(1f, side / (s.BeachWidth * g));
            float coastal = s.SeaLevel + s.BeachHeight * 0.5f * (onBeach + WaterGenerator.SmoothStep01(onBeach));
            float blendWidth = s.CoastBlendWidth;
            if (character > 0f)
            {
                coastal = Mathf.Lerp(coastal, CliffProfile(s, x, y, side / g), character);
                // Cliff tops stay a while before the land takes over.
                blendWidth *= 1f + 1.5f * character;
            }
            return Mathf.Lerp(coastal, inland, WaterGenerator.SmoothStep01((side - heldBack * g) / (blendWidth * g)));
        }

        float offshore = -side;
        float distance = offshore / g;
        // Deep water comes close to cliff coasts; beaches get the full, gently shelving seabed.
        float shelfWidth = s.ShelfWidth * (1f - 0.75f * character);
        float shelf = WaterGenerator.SmoothStep01(offshore / (shelfWidth * g));
        float floor;
        if (float.IsNaN(seafloorRelief))
        {
            float undulation = Mathf.Clamp(landRelief * 0.15f, -s.OceanDepth * 0.3f, s.OceanDepth * 0.3f);
            floor = s.SeaLevel - (s.OceanDepth - undulation) * shelf;
        }
        else
        {
            // An ocean biome's seafloor shape, faded in away from the shore; never breaks the surface.
            floor = s.SeaLevel - s.OceanDepth * shelf
                    + seafloorRelief * WaterGenerator.SmoothStep01(offshore / (0.5f * s.ShelfWidth * g));
            floor = Mathf.Min(floor, s.SeaLevel - 0.6f * WaterGenerator.SmoothStep01(distance / 3f));
        }

        // The beach goes on below the water, and so does the foot of a cliff.
        float foot = FootWidth(s), footSlope = Mathf.Lerp(Mathf.Max(BeachSlope, CoastMargin / WaterlineWidth(s)), CliffFoot, character);
        floor = Mathf.Min(floor, s.SeaLevel - footSlope * Mathf.Min(distance, foot) - BeachSlope * Mathf.Clamp(distance - foot, 0f, s.BeachWidth));

        if (character > 0f)
        {
            // Boulders and rocky shallows at the foot of rocky shores and cliffs.
            float rocks = WaterGenerator.SmoothStep01((0.5f + 0.7f * WaterGenerator.Fbm(x / 7f, y / 7f, s.Seed, RockSalt, 2) - 0.55f) / 0.3f);
            float nearShore = WaterGenerator.SmoothStep01(distance / 4f) * (1f - WaterGenerator.SmoothStep01(distance / 45f));
            if (nearShore > 0f)
                floor = Mathf.Min(floor + rocks * 3.5f * character * nearShore, Mathf.Max(floor, s.SeaLevel - 0.4f));
        }

        float island = Island(s, x, y, side, islandBeaches);
        if (island > 0f)
        {
            float top = s.SeaLevel + s.IslandPeakHeight + Mathf.Max(0f, landRelief) * 0.35f;
            floor = Mathf.Lerp(floor, top, island);
            if (islandBeaches)
                floor = s.SeaLevel + WithShore(floor - s.SeaLevel, island);
        }

        if (s.StackChance > 0f && distance < SeaStacks.MaxOffshore + 60f)
            floor = SeaStacks.Apply(s, x, y, floor);

        return floor;
    }

    /// <summary>
    /// An island rises out of the sea as steeply as a hill. This makes a shore of the part round the waterline: less than half as steep, with a drop
    /// to the deep water before it and the climb to the island's middle behind it. Higher ground always stays higher than lower.
    /// </summary>
    /// <param name="above">Height above the sea.</param>
    private static float WithShore(float above, float island)
    {
        const float Deep = -15f, High = 4f, Over = 5f;
        float shore = WaterGenerator.SmoothStep01((above - Deep) / Over) * (1f - WaterGenerator.SmoothStep01((above - High) / Over)) * WaterGenerator.SmoothStep01((island - 0.05f) / 0.25f);
        return Mathf.Lerp(above, 0.4f * above + 0.8f, shore);
    }

    /// <summary>How far an island has risen out of the sea at a place: 0 = there is none, 1 = its top.</summary>
    /// <param name="side">The coast field there (<see cref="LandSide"/>), below 0.</param>
    /// <param name="beaches">Islands have beaches: none of them may end at a line then.</param>
    internal static float Island(WaterSettings s, float x, float y, float side, bool beaches)
    {
        if (!(s.IslandPeakHeight > 0f) || float.IsInfinity(s.IslandThreshold))
            return 0f;
        float islandNoise = WaterGenerator.Fbm(x / s.IslandScale, y / s.IslandScale, s.Seed, IslandSalt, 3);
        // Fades in away from the mainland shore, so islands stand out in open water rather than
        // welding themselves onto the coast (and so the coastline stays continuous at side == 0). It goes by the true distance: where the
        // coast field is steep, islands would else come so close that only a ditch of sea is left between them and the coast.
        float island = WaterGenerator.SmoothStep01((islandNoise - s.IslandThreshold) / 0.25f);
        if (island > 0f && -side < 12f * s.CoastBlendWidth * s.ContinentGradient)
            island *= WaterGenerator.SmoothStep01((beaches ? SmoothDistanceToCoast(s, x, y, side) : DistanceToCoast(s, x, y, side)) / (0.6f * s.CoastBlendWidth) - 0.25f);
        return island;
    }
}
