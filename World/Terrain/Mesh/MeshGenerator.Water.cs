using System.Collections.Generic;
using UnityEngine;

// MeshGenerator, part 2 of 2: the water mesh (see MeshGenerator.cs).
public static partial class MeshGenerator
{
    /// <summary>
    /// Generates a chunk's water mesh from its water map (see <see cref="WaterGenerator"/>), using the same
    /// grid/LOD sampling as <see cref="GenerateTerrainMesh"/> so water vertices line up with the terrain
    /// mesh underneath.
    ///
    /// A quad is drawn as soon as ANY of its corners is wet. Its dry corners sit at the lower of the
    /// nearby water body's level (<see cref="WaterMapData.ShoreLevel"/>) and the terrain height. Rims,
    /// banks and coasts are kept above the water, so normally the flat water just slides under the land
    /// and the visible shoreline is exactly where terrain crosses the water surface - no gap between water
    /// and shore. If terrain were ever lower, the water meets it instead of floating. Quads past this
    /// chunk's own extent (the neighbor draws those too) are skipped, so transparent water is never
    /// blended twice along a chunk border.
    /// </summary>
    /// <param name="terrainGenerator">Terrain generator, for ScaleFactor.</param>
    /// <param name="heightMap">The chunk's terrain height map.</param>
    /// <param name="water">The chunk's water map. Null returns null.</param>
    /// <param name="lod">Must match the LOD the chunk's terrain mesh was built with, so shorelines line up.</param>
    /// <param name="globalOffset">The chunk's world offset, for world-space UVs that tile seamlessly across chunks.</param>
    /// <param name="looks">
    /// The looks the mesh is for (see <see cref="TerrainGenerator.GetWaterLooks"/>). With one of the custom water system among them, the same
    /// surface gets more points, and what that system wants to know at every one: see <see cref="WaterMeshBuilder"/>.
    /// Null, or only simple looks: the grid described above.
    /// </param>
    /// <returns>Water mesh data, or null if this chunk has no water at all.</returns>
    public static WaterMeshData GenerateWaterMesh(TerrainGenerator terrainGenerator, float[,] heightMap, WaterMapData water, int lod = 0, Vector2 globalOffset = default,
        WaterLooks looks = null)
    {
        if (water == null)
            return null;
        // A quad needs a wet corner: a map without a wet cell has no water mesh.
        if (water.HasSummary && water.WetCells == 0)
            return null;

        int mapWidth = heightMap.GetLength(0);
        int mapHeight = heightMap.GetLength(1);

        int lodFactor = lod > 0 ? lod * 2 : 1;
        if (looks != null && looks.IsDetailed)
        {
            WaterLattice lattice = water.Around != null && water.Around.Step == lodFactor ? water.Around : WaterLattice.Of(heightMap, water, lodFactor);
            return WaterMeshBuilder.Build(looks, water, lattice, terrainGenerator.ScaleFactor, globalOffset);
        }
        int meshWidth = (mapWidth - 1) / lodFactor;
        int meshHeight = (mapHeight - 1) / lodFactor;

        // Chunks are spaced (map size - 2) cells apart, so the last height map column/row is the next
        // chunk's first: quads reaching past it belong to the neighbor.
        int lastOwnedX = mapWidth - 2;
        int lastOwnedY = mapHeight - 2;

        // A quad whose wet corners differ in water height by more than this is a waterfall sheet (steeper
        // than ~50 degrees at this vertex spacing); gentler rapids stay river.
        float waterfallRise = 1.2f * lodFactor;
        float scaleFactor = terrainGenerator.ScaleFactor;
        const float uvScale = 1f / 20f;

        // First the quads that carry water, row by row (the order their triangles are listed in), and the grid
        // vertices they use - so only those vertices are stored, instead of the whole grid for a pond in a corner.
        int rowLength = meshWidth + 1;
        int gridVertices = rowLength * (meshHeight + 1);
        int[] slots = scratchWaterSlots;
        if (slots == null || slots.Length < gridVertices)
            scratchWaterSlots = slots = new int[gridVertices];
        System.Array.Clear(slots, 0, gridVertices);
        List<int> quads = scratchWaterQuads ?? (scratchWaterQuads = new List<int>());
        quads.Clear();
        int[] submeshQuads = new int[WaterMeshData.SubmeshCount];

        for (int y = 0; y < meshHeight; y++)
        {
            int heightMapY = Mathf.Min(y * lodFactor, mapHeight - 1);
            int nextHeightMapY = Mathf.Min((y + 1) * lodFactor, mapHeight - 1);
            if (nextHeightMapY > lastOwnedY)
                continue;
            for (int x = 0; x < meshWidth; x++)
            {
                int heightMapX = Mathf.Min(x * lodFactor, mapWidth - 1);
                int nextHeightMapX = Mathf.Min((x + 1) * lodFactor, mapWidth - 1);
                if (nextHeightMapX > lastOwnedX)
                    continue;

                WaterBodyType type = QuadWaterType(
                    water.Type[heightMapX, heightMapY],
                    water.Type[nextHeightMapX, heightMapY],
                    water.Type[heightMapX, nextHeightMapY],
                    water.Type[nextHeightMapX, nextHeightMapY]);
                if (type == WaterBodyType.None)
                    continue;
                if (IsWaterfall(water, heightMapX, heightMapY, nextHeightMapX, nextHeightMapY, waterfallRise))
                    type = WaterBodyType.Waterfall;

                int topLeft = y * rowLength + x;
                int submesh = WaterMeshData.SubmeshIndex(type);
                quads.Add(topLeft);
                quads.Add(submesh);
                submeshQuads[submesh]++;
                slots[topLeft] = slots[topLeft + 1] = slots[topLeft + rowLength] = slots[topLeft + rowLength + 1] = 1;
            }
        }

        if (quads.Count == 0)
            return null;

        // The used vertices keep their grid order; a slot holds its vertex's number + 1 (0 = not used).
        int used = 0;
        for (int i = 0; i < gridVertices; i++)
        {
            if (slots[i] != 0)
                slots[i] = ++used;
        }

        WaterMeshData meshData = new WaterMeshData(used, submeshQuads);
        // The mesh's bounds were always those of the whole grid (unused vertices counted too); they still are.
        Vector3 boundsMin = Vector3.zero, boundsMax = Vector3.zero;
        for (int y = 0; y <= meshHeight; y++)
        {
            for (int x = 0; x <= meshWidth; x++)
            {
                int heightMapX = Mathf.Min(x * lodFactor, mapWidth - 1);
                int heightMapY = Mathf.Min(y * lodFactor, mapHeight - 1);
                float terrain = heightMap[heightMapX, heightMapY];

                float waterHeight = WaterVertex(heightMap, water, heightMapX, heightMapY);

                Vector3 position = new Vector3(heightMapX * scaleFactor, waterHeight, heightMapY * scaleFactor);
                if (x == 0 && y == 0)
                {
                    boundsMin = boundsMax = position;
                }
                else
                {
                    boundsMin = Vector3.Min(boundsMin, position);
                    boundsMax = Vector3.Max(boundsMax, position);
                }

                int slot = slots[y * rowLength + x];
                if (slot == 0)
                    continue;
                int vertexIndex = slot - 1;

                meshData.vertices[vertexIndex] = position;
                meshData.uvs[vertexIndex] = new Vector2((globalOffset.x + heightMapX) * uvScale, (globalOffset.y + heightMapY) * uvScale);
                // For custom water shaders: r = water depth (0-1 over 10 units, 0 at the shoreline, e.g. for
                // foam/fade), g = water type (0.25 ocean, 0.5 lake, 0.75 pond, 1 river, 0 dry).
                float depth = Mathf.Clamp01((waterHeight - terrain) / 10f);
                meshData.colors[vertexIndex] = new Color(depth, (int)water.Type[heightMapX, heightMapY] / 4f, 0f, 1f);
                // Second UV channel: flow direction x speed, for shaders that scroll ripples downstream.
                meshData.flows[vertexIndex] = new Vector2(water.FlowX[heightMapX, heightMapY], water.FlowY[heightMapX, heightMapY]);
            }
        }
        meshData.SetBounds(new Bounds((boundsMin + boundsMax) * 0.5f, boundsMax - boundsMin));

        for (int q = 0; q < quads.Count; q += 2)
        {
            int corner = quads[q];
            int topLeft = slots[corner] - 1;
            int topRight = slots[corner + 1] - 1;
            int bottomLeft = slots[corner + rowLength] - 1;
            int bottomRight = slots[corner + rowLength + 1] - 1;

            // Same triangulation as the terrain mesh, so the water and terrain surfaces are
            // compared triangle-for-triangle and cross along clean straight shorelines.
            List<int> triangles = meshData.submeshTriangles[quads[q + 1]];
            bool otherWay = CutOtherWay(heightMap, corner % rowLength * lodFactor, corner / rowLength * lodFactor, lodFactor);
            triangles.Add(topLeft);
            triangles.Add(bottomLeft);
            triangles.Add(otherWay ? bottomRight : topRight);
            triangles.Add(otherWay ? topLeft : topRight);
            triangles.Add(otherWay ? bottomRight : bottomLeft);
            triangles.Add(otherWay ? topRight : bottomRight);
        }

        return meshData;
    }

    /// <summary>
    /// Height of the water mesh at a position of a chunk (cells from its corner), <see cref="float.NaN"/> where it has
    /// none. The mesh runs on under the shore, so the ground is only under water where it is lower than this - which is
    /// what a player sees, while the water map says it cell by cell.
    /// </summary>
    public static float WaterHeight(float[,] heightMap, WaterMapData water, int lodFactor, float x, float y)
    {
        if (water == null || (water.HasSummary && water.WetCells == 0))
            return float.NaN;
        int last = water.Size - 1;
        int x0 = Mathf.Clamp(Mathf.FloorToInt(x / lodFactor) * lodFactor, 0, last), y0 = Mathf.Clamp(Mathf.FloorToInt(y / lodFactor) * lodFactor, 0, last);
        int x1 = Mathf.Min(x0 + lodFactor, last), y1 = Mathf.Min(y0 + lodFactor, last);
        if (!water.IsWet(x0, y0) && !water.IsWet(x1, y0) && !water.IsWet(x0, y1) && !water.IsWet(x1, y1))
            return float.NaN;
        return OnQuad((x - x0) / lodFactor, (y - y0) / lodFactor, WaterVertex(heightMap, water, x0, y0), WaterVertex(heightMap, water, x1, y0),
            WaterVertex(heightMap, water, x0, y1), WaterVertex(heightMap, water, x1, y1), CutOtherWay(heightMap, x0, y0, lodFactor));
    }

    /// <summary>
    /// Which way a quad of the terrain's mesh is cut in two: along its (1, 0)-(0, 1) diagonal (false) or along (0, 0)-(1, 1) (true) - whichever
    /// follows the ground better: with the ground in the middle of the quad known, the diagonal that passes closer to it; without it the one whose ends
    /// differ less. With the same cut everywhere, whatever runs along the other diagonal - a brook, a shore, the edge of a cliff - comes
    /// out as a row of teeth.
    /// </summary>
    /// <param name="middle">Ground in the middle of the quad; NaN = the quad is a single cell.</param>
    public static bool CutOtherWay(float h00, float h10, float h01, float h11, float middle)
    {
        if (float.IsNaN(middle))
            return Mathf.Abs(h00 - h11) < Mathf.Abs(h10 - h01);
        return Mathf.Abs(0.5f * (h00 + h11) - middle) < Mathf.Abs(0.5f * (h10 + h01) - middle);
    }

    /// <summary>The same for the quad of a height map whose lowest corner is (x, y), with corners every <paramref name="step"/> cells.</summary>
    public static bool CutOtherWay(float[,] heightMap, int x, int y, int step)
    {
        int lastX = heightMap.GetLength(0) - 1, lastY = heightMap.GetLength(1) - 1, x1 = Mathf.Min(x + step, lastX), y1 = Mathf.Min(y + step, lastY);
        return CutOtherWay(heightMap[x, y], heightMap[x1, y], heightMap[x, y1], heightMap[x1, y1],
            step > 1 ? heightMap[Mathf.Min(x + step / 2, lastX), Mathf.Min(y + step / 2, lastY)] : float.NaN);
    }

    /// <summary>The height of a mesh quad at (u, v) in 0-1, from its corners, cut the one way or the other (<see cref="CutOtherWay(float, float, float, float, float)"/>).</summary>
    public static float OnQuad(float u, float v, float h00, float h10, float h01, float h11, bool otherWay)
    {
        if (!otherWay)
            return OnQuad(u, v, h00, h10, h01, h11);
        return u >= v ? h00 + u * (h10 - h00) + v * (h11 - h10) : h00 + v * (h01 - h00) + u * (h11 - h01);
    }

    /// <summary>
    /// The height of a mesh quad at (u, v) in 0-1, from its corners: split along its (1, 0)-(0, 1) diagonal, like every
    /// quad of the terrain and water meshes.
    /// </summary>
    public static float OnQuad(float u, float v, float h00, float h10, float h01, float h11)
    {
        return u + v <= 1f
            ? h00 + u * (h10 - h00) + v * (h01 - h00)
            : h11 + (1f - u) * (h01 - h11) + (1f - v) * (h10 - h11);
    }

    /// <summary>Height of a water mesh vertex: the water's surface, or at a dry one the lower of the nearby water's level and the ground.</summary>
    private static float WaterVertex(float[,] heightMap, WaterMapData water, int x, int y)
    {
        if (water.IsWet(x, y))
            return water.Surface[x, y];
        float terrain = heightMap[x, y], shore = water.ShoreLevel[x, y];
        return float.IsNaN(shore) ? terrain : Mathf.Min(shore, terrain);
    }

    // Per-thread working memory for GenerateWaterMesh: which grid vertices are used, and the water quads found.
    [System.ThreadStatic] private static int[] scratchWaterSlots;
    [System.ThreadStatic] private static List<int> scratchWaterQuads;

    /// <summary>True when the quad's wet corners span more than <paramref name="rise"/> in water height.</summary>
    private static bool IsWaterfall(WaterMapData water, int x0, int y0, int x1, int y1, float rise)
    {
        float min = float.MaxValue, max = float.MinValue;
        Consider(water, x0, y0, ref min, ref max);
        Consider(water, x1, y0, ref min, ref max);
        Consider(water, x0, y1, ref min, ref max);
        Consider(water, x1, y1, ref min, ref max);
        return max - min > rise;
    }

    private static void Consider(WaterMapData water, int x, int y, ref float min, ref float max)
    {
        if (!water.IsWet(x, y))
            return;
        float surface = water.Surface[x, y];
        if (surface < min) min = surface;
        if (surface > max) max = surface;
    }

    /// <summary>
    /// Which type a quad renders as when its corners touch different water bodies: the lowest enum value
    /// wins (ocean, lake, pond, river), so e.g. a river mouth quad is drawn as the body it flows into.
    /// </summary>
    internal static WaterBodyType QuadWaterType(WaterBodyType a, WaterBodyType b, WaterBodyType c, WaterBodyType d)
    {
        WaterBodyType best = WaterBodyType.None;
        best = PreferWaterType(best, a);
        best = PreferWaterType(best, b);
        best = PreferWaterType(best, c);
        best = PreferWaterType(best, d);
        return best;
    }

    private static WaterBodyType PreferWaterType(WaterBodyType current, WaterBodyType candidate)
    {
        if (candidate == WaterBodyType.None)
            return current;
        if (current == WaterBodyType.None || candidate < current)
            return candidate;
        return current;
    }
}
