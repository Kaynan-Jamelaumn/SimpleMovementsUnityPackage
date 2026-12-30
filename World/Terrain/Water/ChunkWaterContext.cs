using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Applies every water feature touching one chunk to that chunk's (padded) height map, in the stages
/// <see cref="HeightGenerator"/> calls it:
///
/// 1. <see cref="RecordLandSide"/> - where the coastline is (the shaping itself happens in <see cref="TerrainHeightSampler.ShapeLand"/>).
/// 2. <see cref="ApplyPreErosion"/> - lake/pond bowls and rims, river valleys and channels, carved
///    before erosion so thermal/hydraulic erosion weathers them into natural-looking shapes.
/// 3. <see cref="ApplyPostErosion"/> - hard guarantees re-applied after erosion (coastline above sea
///    level, lake rims above lake level, river banks above the river, river channels below it), so
///    erosion can never open a leak or fill a channel.
/// 4. <see cref="BuildWaterMap"/> - which cells are wet, with which surface height and water type.
///
/// Every step is a per-cell function of world position and the globally shared feature data, which is
/// why neighboring chunks agree along their shared border.
/// </summary>
public sealed class ChunkWaterContext
{
    // How high the rounded shoulder of a river's valley is at most, and as a share of its height above the river. (Between two rivers of different heights
    // the land steps by up to a quarter of it.)
    private const float MostShoulder = 4f, ShoulderShare = 0.6f;
    // How many times steeper than usual the coast field is at most.
    private const float SteepestCoast = 20f;
    /// <summary>
    /// Up to so many units from the coast its distance is measured. Every chunk is worked out at least so far beyond its border, whatever it is made for:
    /// the ground must be the same for everybody, with objects and without, on a server and on a client.
    /// </summary>
    internal const int CoastReach = 14;
    // What is higher than this above the sea off the coast is a rock, and stays one.
    private const float Rock = 1.5f;
    // Over so many units from the coast a river's bank goes down to the beach.
    private const float BankToBeach = 14f;

    private readonly WaterSettings settings;
    private readonly Vector2 origin;
    private readonly int size;
    private readonly float[] landSide;
    private readonly LakeFeature[] lakes;
    private readonly RiverRaster rivers;
    private readonly float coastClampLandSide, waterlineWidth, waterlineReach;
    // How far every cell is from the coast (CoastDistance); null = there is none in the area. It is only right as far as coastReach.
    private readonly float coastReach;
    private float[] coastDistance;

    /// <param name="strip">So many cells around it every chunk has at least: as far as that, neighbouring chunks see the same coast.</param>
    public ChunkWaterContext(WaterSettings settings, Vector2 origin, int size, List<LakeFeature> lakes, List<RiverPath> rivers, int strip)
    {
        this.settings = settings;
        this.origin = origin;
        this.size = size;
        this.lakes = lakes.ToArray();
        landSide = new float[size * size];

        if (rivers.Count > 0)
        {
            this.rivers = new RiverRaster(size * size);
            RiverGenerator.Rasterize(rivers, settings, origin, size, this.rivers);
        }

        // Land this close to the ocean (in continent-noise units) is kept above sea level after erosion.
        // Wider than the beach itself by two mesh vertices, so the water mesh's edge always lands on it.
        coastClampLandSide = (settings.BeachWidth + 2f * settings.LodCells) * settings.ContinentGradient;
        waterlineWidth = OceanGenerator.WaterlineWidth(settings);
        waterlineReach = OceanGenerator.WaterlineReach(settings);
        coastReach = strip >= 4 ? Mathf.Min(CoastReach, strip) : 0f;
    }

    /// <summary>
    /// Stores the continent field value (<see cref="OceanGenerator.LandSide"/>) the terrain sampler computed
    /// for a cell while shaping it (float.MaxValue when oceans are off), for the coastline guarantee and
    /// ocean detection below.
    /// </summary>
    public void RecordLandSide(int x, int y, float side)
    {
        landSide[y * size + x] = settings.OceansEnabled ? side : float.MaxValue;
    }

    public float ApplyPreErosion(int x, int y, float worldX, float worldY, float height)
    {
        for (int i = 0; i < lakes.Length; i++)
            height = lakes[i].ApplyTo(worldX, worldY, height);

        return rivers != null ? IntoValley(height, y * size + x) : height;
    }

    /// <summary>
    /// The land with a river's valley in it. Where the side of the valley comes out of the land it is rounded, over a height that grows with how far
    /// above the river that is: a valley ends in a shoulder, not in an edge cut with a knife. It never comes near the water's level.
    /// </summary>
    private float IntoValley(float height, int index)
    {
        float carve = rivers.Carve[index], apart = Mathf.Abs(height - carve), lower = Mathf.Min(height, carve);
        if (apart >= MostShoulder || float.IsNaN(rivers.Level[index]))
            return lower;
        float round = Mathf.Min(MostShoulder, ShoulderShare * (carve - rivers.Level[index] - settings.RiverBankFreeboard));
        return apart < round ? lower - (round - apart) * (round - apart) / (4f * round) : lower;
    }

    public void ApplyPostErosion(float[,] heights)
    {
        if (settings.OceansEnabled && coastReach > 0f)
            coastDistance = CoastDistance.Measure(landSide, size, coastReach);
        for (int y = 0; y < size; y++)
        {
            float worldY = origin.y + y;
            for (int x = 0; x < size; x++)
            {
                float worldX = origin.x + x;
                int index = y * size + x;
                float height = settings.OceansEnabled ? AtTheCoast(x, y, heights[x, y]) : heights[x, y];
                float side = landSide[index];

                bool insideLakeWater = false;
                for (int i = 0; i < lakes.Length; i++)
                {
                    height = lakes[i].KeepRim(worldX, worldY, height, rivers != null ? rivers.Carve[index] : float.PositiveInfinity, out bool inWater);
                    insideLakeWater |= inWater;
                }

                if (rivers != null)
                {
                    // Banks first, channel last: a river is allowed to cut through a lake rim or the
                    // coastline (that's an inlet/outlet/mouth), but nothing is allowed to fill its channel.
                    float bank = rivers.Bank[index];
                    if (bank > float.NegativeInfinity && side >= 0f && !insideLakeWater)
                    {
                        if (settings.OceansEnabled && side < BankToBeach * settings.ContinentGradient)
                            bank = Mathf.Lerp(Mathf.Min(bank, settings.SeaLevel + OceanGenerator.CoastMargin), bank, side / (BankToBeach * settings.ContinentGradient));
                        if (bank > height)
                            height += (bank - height) * RiverGenerator.BankShare(rivers.Edge[index], settings);
                    }

                    height = Mathf.Min(height, rivers.Channel[index]);
                }

                heights[x, y] = height;
            }
        }
    }

    /// <summary>
    /// The ground at a cell with the coast in it, whatever erosion has left there: it goes evenly through sea level exactly where the coastline is, so that this is a
    /// smooth line in the mesh, and does not drop away in one square right behind it.
    /// </summary>
    private float AtTheCoast(int x, int y, float height)
    {
        float side = landSide[y * size + x], fromCoast = Mathf.Abs(side) / settings.ContinentGradient, ground = height;
        if (fromCoast < SteepestCoast * Mathf.Max(waterlineReach, coastReach))
            fromCoast = FromCoast(x, y);
        float margin = OceanGenerator.CoastMargin * Mathf.Min(1f, fromCoast / waterlineWidth);
        if (side >= 0f && side < coastClampLandSide)
            height = Mathf.Max(height, settings.SeaLevel + margin);
        if (fromCoast < waterlineReach)
        {
            height = OceanGenerator.KeepWaterline(settings, height, fromCoast);
            if (side < 0f && ground < settings.SeaLevel + Rock)
                height = Mathf.Min(height, settings.SeaLevel - margin);
        }
        if (side < 0f && fromCoast < coastReach)
            height = Mathf.Max(height, OceanGenerator.SeabedNear(settings, fromCoast, coastReach));
        return height;
    }

    /// <summary>How far a cell is from the coastline, in units.</summary>
    private float FromCoast(int x, int y)
    {
        int index = y * size + x;
        if (coastDistance != null && coastDistance[index] < coastReach)
            return coastDistance[index];
        // Further away it is estimated, by how much the coast field changes there. (At the edge of the area the coast can also be just outside.)
        bool further = x >= coastReach && y >= coastReach && size - 1 - x >= coastReach && size - 1 - y >= coastReach;
        if (further && coastReach >= waterlineReach)
            return coastReach;
        float estimate = Mathf.Abs(landSide[index]) / CoastSlope(x, y);
        return further ? Mathf.Max(coastReach, estimate) : estimate;
    }

    /// <summary>How much the coast field changes per unit here. (<see cref="WaterSettings.ContinentGradient"/> is only the usual.)</summary>
    private float CoastSlope(int x, int y)
    {
        float alongX = Side(x + 1, y) - Side(x - 1, y), alongY = Side(x, y + 1) - Side(x, y - 1);
        return Mathf.Max(0.5f * Mathf.Sqrt(alongX * alongX + alongY * alongY), 0.25f * settings.ContinentGradient);

        float Side(int i, int j) => i >= 0 && j >= 0 && i < size && j < size ? landSide[j * size + i] : OceanGenerator.LandSide(settings, origin.x + i, origin.y + j);
    }

    public WaterMapData BuildWaterMap(float[,] paddedHeights, int padding, int finalSize)
    {
        // Most chunks have no water in or near them: every cell is dry, with no level, flow or wetness. The map's
        // arrays are only made at the first cell that has something to record (the cells before it then hold just
        // what they would have been given), and a chunk without any such cell gets the one shared dry map.
        WaterMapData map = null;
        // What the map's users would otherwise scan every cell for on the main thread (see WaterMapData.HasSummary).
        int wetCells = 0;
        float lowestBed = float.MaxValue, highestSurface = float.MinValue;
        bool hasWetness = false;

        for (int y = 0; y < finalSize; y++)
        {
            int paddedY = y + padding;
            float worldY = origin.y + paddedY;
            for (int x = 0; x < finalSize; x++)
            {
                int paddedX = x + padding;
                float worldX = origin.x + paddedX;
                int index = paddedY * size + paddedX;
                float height = paddedHeights[paddedX, paddedY];

                CellWater cell = Classify(index, worldX, worldY, height);
                float wetness = cell.Type != WaterBodyType.None ? 1f : Wetness(cell.WetDistance, height - cell.WetLevel);
                if (map == null)
                {
                    if (cell.Type == WaterBodyType.None && float.IsNaN(cell.Surface) && float.IsNaN(cell.Shore)
                        && cell.FlowX == 0f && cell.FlowY == 0f && wetness == 0f)
                        continue;
                    map = WaterMapData.CreateDry(finalSize);
                }

                map.Type[x, y] = cell.Type;
                map.Surface[x, y] = cell.Surface;
                map.ShoreLevel[x, y] = cell.Shore;
                map.FlowX[x, y] = cell.FlowX;
                map.FlowY[x, y] = cell.FlowY;
                map.Wetness[x, y] = wetness;

                if (cell.Type != WaterBodyType.None)
                {
                    wetCells++;
                    if (cell.Surface > highestSurface) highestSurface = cell.Surface;
                    if (height < lowestBed) lowestBed = height;
                }
                if (!hasWetness && WaterMapData.WetnessTexel(wetness) != 0)
                    hasWetness = true;
            }
        }

        if (map == null)
            return WaterMapData.Dry(finalSize);
        LevelShores(map, paddedHeights, padding);
        map.SetSummary(wetCells, lowestBed, highestSurface, hasWetness);
        return map;
    }

    /// <summary>
    /// At a dry corner of the mesh's squares that touches water, the surface goes on under the land at the level of that water - not of any other
    /// one that counts as nearer (a pond higher up: distances are measured from its outline, those from the sea in the coast field), and not of
    /// none at all. Otherwise the surface climbs up the land to that corner, and a thorn of water stands on the shore.
    /// </summary>
    private void LevelShores(WaterMapData map, float[,] paddedHeights, int padding)
    {
        int step = settings.LodCells, n = map.Size;
        for (int y = 0; y < n; y += step)
            for (int x = 0; x < n; x += step)
            {
                if (map.Type[x, y] != WaterBodyType.None)
                    continue;
                float highest = float.NegativeInfinity;
                for (int cy = y - step; cy <= y + step; cy += step)
                    for (int cx = x - step; cx <= x + step; cx += step)
                    {
                        float level;
                        if (cx >= 0 && cy >= 0 && cx < n && cy < n)
                        {
                            if (map.Type[cx, cy] == WaterBodyType.None)
                                continue;
                            level = map.Surface[cx, cy];
                        }
                        else
                        {
                            int px = cx + padding, py = cy + padding;
                            if (px < 0 || py < 0 || px >= size || py >= size)
                                continue;
                            CellWater cell = Classify(py * size + px, origin.x + px, origin.y + py, paddedHeights[px, py]);
                            if (cell.Type == WaterBodyType.None)
                                continue;
                            level = cell.Surface;
                        }
                        highest = Mathf.Max(highest, level);
                    }
                if (highest > float.NegativeInfinity && !(map.ShoreLevel[x, y] <= highest))
                    map.ShoreLevel[x, y] = highest;
            }
    }

    /// <summary>
    /// Water and ground at the corners of the mesh's squares in the chunk and in a strip around it, as wide as the padding allows
    /// (see <see cref="WaterLattice"/>). Corners are what <see cref="BuildWaterMap"/> makes of them - also those of the strip, which the
    /// neighbouring chunks have in their maps.
    /// </summary>
    /// <param name="map">The chunk's own map.</param>
    /// <param name="step">Cells between two corners.</param>
    /// <param name="margin">Cells of the strip that are wanted.</param>
    public WaterLattice BuildLattice(float[,] paddedHeights, int padding, WaterMapData map, int step, int margin)
    {
        var lattice = new WaterLattice(step, (map.Size - 2) / step, Mathf.Min(margin, padding) / step) { Lakes = lakes };
        lattice.Fill(paddedHeights, padding, map);
        int last = lattice.Squares + lattice.Ring;
        for (int y = -lattice.Ring; y <= last; y++)
        {
            for (int x = -lattice.Ring; x <= last; x++)
            {
                if (x == 0 && y >= 0 && y <= lattice.Squares)
                    x = lattice.Squares + 1; // the chunk's own corners are done
                if (x > last)
                    break;
                int paddedX = x * step + padding, paddedY = y * step + padding;
                float ground = paddedHeights[paddedX, paddedY];
                CellWater cell = Classify(paddedY * size + paddedX, origin.x + paddedX, origin.y + paddedY, ground);
                lattice.Set(x, y, ground, cell.Type, cell.Surface, cell.Shore);
            }
        }
        lattice.LevelShores();
        lattice.NoteCuts(paddedHeights, padding);
        return lattice;
    }

    /// <summary>
    /// Fills the water part of an object-placement environment (see <see cref="PlacementFields"/>) for the area
    /// it covers - the chunk plus a margin, which must lie within this context's padded area. Cells use exactly
    /// the classification <see cref="BuildWaterMap"/> gives them.
    /// </summary>
    /// <param name="offset">Index in this context's padded grid of the fields' first cell (padding - margin).</param>
    public void FillPlacementFields(PlacementFields fields, float[,] paddedHeights, int offset)
    {
        int n = fields.Size;
        for (int y = 0; y < n; y++)
        {
            int paddedY = y + offset;
            float worldY = origin.y + paddedY;
            for (int x = 0; x < n; x++)
            {
                int paddedX = x + offset;
                float worldX = origin.x + paddedX;
                int index = paddedY * size + paddedX;
                CellWater cell = Classify(index, worldX, worldY, paddedHeights[paddedX, paddedY]);

                int i = y * n + x;
                fields.WaterType[i] = (byte)cell.Type;
                fields.WaterSurface[i] = cell.Surface;
                fields.NearestWaterLevel[i] = cell.Type != WaterBodyType.None ? cell.Surface : cell.WetLevel;
                fields.FeatureDistance[(int)WaterBodyType.Ocean][i] = cell.OceanDistance;
                fields.FeatureDistance[(int)WaterBodyType.Lake][i] = cell.LakeDistance;
                fields.FeatureDistance[(int)WaterBodyType.Pond][i] = cell.PondDistance;
                fields.FeatureDistance[(int)WaterBodyType.River][i] = cell.RiverDistance;
                fields.RiverDirX[i] = cell.RiverDirX;
                fields.RiverDirY[i] = cell.RiverDirY;
            }
        }
    }

    /// <summary>Everything the water step decides about one cell.</summary>
    private struct CellWater
    {
        public WaterBodyType Type;
        public float Surface;
        public float Shore;
        public float FlowX, FlowY;
        /// <summary>Distance to the nearest water's edge (lake outline, coast, river channel) and that water's level, for wetness.</summary>
        public float WetDistance, WetLevel;
        /// <summary>Distance to each kind of water from the global feature data (negative inside it, +infinity when none is near).</summary>
        public float OceanDistance, LakeDistance, PondDistance, RiverDistance;
        /// <summary>Direction of the nearest river (unit vector along its course), zero when none is near.</summary>
        public float RiverDirX, RiverDirY;
    }

    private CellWater Classify(int index, float worldX, float worldY, float height)
    {
        CellWater cell = new CellWater
        {
            Type = WaterBodyType.None,
            Surface = float.NaN,
            Shore = float.NaN,
            WetDistance = float.PositiveInfinity,
            WetLevel = float.NaN,
            OceanDistance = float.PositiveInfinity,
            LakeDistance = float.PositiveInfinity,
            PondDistance = float.PositiveInfinity,
            RiverDistance = float.PositiveInfinity,
        };

        // The shore level of a dry cell is that of the nearest water: a pond may lie higher than the brook that runs by.
        float shoreDistance = float.PositiveInfinity;
        for (int i = 0; i < lakes.Length; i++)
        {
            LakeFeature lake = lakes[i];
            if (!lake.TryGetLocal(worldX, worldY, out float rho, out float beyond))
                continue;

            float level = lake.WaterLevel;
            if (lake.IsInWaterZone(rho) && height < level)
            {
                cell.Type = lake.Type;
                cell.Surface = level;
                break;
            }

            if (lake.IsInShoreZone(beyond) && beyond < shoreDistance)
            {
                shoreDistance = beyond;
                cell.Shore = level;
            }
        }

        float side = landSide[index];

        // Nearest water for wetness: how far away it is (world units from its edge) and its level.
        for (int i = 0; i < lakes.Length; i++)
        {
            LakeFeature lake = lakes[i];
            if (!lake.TryGetLocal(worldX, worldY, out _, out float lakeBeyond))
                continue;

            if (lake.Type == WaterBodyType.Pond)
                cell.PondDistance = Mathf.Min(cell.PondDistance, lakeBeyond);
            else
                cell.LakeDistance = Mathf.Min(cell.LakeDistance, lakeBeyond);

            if (lakeBeyond < cell.WetDistance)
            {
                cell.WetDistance = lakeBeyond;
                cell.WetLevel = lake.WaterLevel;
            }
        }
        if (settings.OceansEnabled && side < float.MaxValue)
        {
            float coastDistance = side / settings.ContinentGradient;
            cell.OceanDistance = coastDistance;
            if (coastDistance < cell.WetDistance)
            {
                cell.WetDistance = coastDistance;
                cell.WetLevel = settings.SeaLevel;
            }
        }
        if (rivers != null)
        {
            cell.RiverDistance = rivers.Edge[index];
            cell.RiverDirX = rivers.DirX[index];
            cell.RiverDirY = rivers.DirY[index];
            if (rivers.Edge[index] < cell.WetDistance)
            {
                cell.WetDistance = rivers.Edge[index];
                cell.WetLevel = rivers.Level[index];
            }
        }

        if (cell.Type == WaterBodyType.None && settings.OceansEnabled && side < 0f && height < settings.SeaLevel
            && !(WorldAreas.Count > 0 && WorldAreas.Within(WorldAreaRules.NoWater, worldX, worldY)))
        {
            cell.Type = WaterBodyType.Ocean;
            cell.Surface = settings.SeaLevel;
        }

        if (cell.Type == WaterBodyType.None && rivers != null && rivers.Edge[index] <= 0f && height < rivers.Level[index])
        {
            cell.Type = WaterBodyType.River;
            cell.Surface = rivers.Level[index];
            cell.FlowX = rivers.FlowX[index];
            cell.FlowY = rivers.FlowY[index];
        }
        else if (cell.Type != WaterBodyType.None && rivers != null && rivers.Edge[index] < 0f)
        {
            // A river's current goes on a little way into the lake or sea.
            float still = Mathf.Min(1f, -0.2f * rivers.Edge[index]);
            cell.FlowX = rivers.FlowX[index] * still;
            cell.FlowY = rivers.FlowY[index] * still;
        }

        if (cell.Type != WaterBodyType.None)
        {
            cell.Shore = cell.Surface;
        }
        else
        {
            if (rivers != null && rivers.Edge[index] < shoreDistance && !float.IsNaN(rivers.Level[index]))
            {
                shoreDistance = rivers.Edge[index];
                cell.Shore = rivers.Level[index];
            }
            if (settings.OceansEnabled && side < coastClampLandSide * 2f && side < shoreDistance * settings.ContinentGradient)
                cell.Shore = settings.SeaLevel;
        }

        return cell;
    }

    /// <summary>1 at the water's edge, fading to 0 with distance from it and with height above its level.</summary>
    private float Wetness(float distance, float heightAbove)
    {
        if (float.IsInfinity(distance) || float.IsNaN(heightAbove))
            return 0f;
        float near = 1f - WaterGenerator.SmoothStep01(Mathf.Max(0f, distance) / settings.WetnessDistance);
        float low = 1f - WaterGenerator.SmoothStep01(Mathf.Max(0f, heightAbove) / settings.WetnessHeight);
        return near * low;
    }
}
