using UnityEngine;

/// <summary>
/// What a chunk's water mesh shows where: which look, and how much of its waves. Made together with the mesh
/// (<see cref="WaterMeshBuilder"/>), for whoever has to know the moving surface (see <see cref="GeneratedWater"/>).
/// </summary>
public sealed class DrawnWater
{
    /// <summary>The looks its mesh was made for.</summary>
    public readonly WaterLooks Looks;
    private readonly int step, squares;
    private readonly byte[] look;  // of every square: its number in Looks.All + 1; 0 = no water
    private readonly byte[] share; // at every corner: how much of the waves there is, 0-255. null = everywhere all of them
    private readonly bool[] otherWay; // how every square is cut in two (see MeshGenerator.CutOtherWay); null with share

    internal DrawnWater(WaterLooks looks, int step, int squares, byte[] look, byte[] share, bool[] otherWay)
    {
        this.otherWay = otherWay;
        Looks = looks;
        this.step = step;
        this.squares = squares;
        this.look = look;
        this.share = share;
    }

    /// <summary>The look at a place of the chunk (cells from its corner), null where no water is drawn.</summary>
    /// <param name="waves">How much of the look's waves there is here: 0 where another kind of water begins.</param>
    public WaterLooks.Look At(float x, float y, out float waves)
    {
        waves = 1f;
        float u = x / step, v = y / step;
        int qx = Mathf.Clamp(Mathf.FloorToInt(u), 0, squares - 1), qy = Mathf.Clamp(Mathf.FloorToInt(v), 0, squares - 1);
        int number = look[qy * squares + qx];
        if (number == 0)
            return null;
        if (share != null)
        {
            int i = qy * (squares + 1) + qx;
            waves = MeshGenerator.OnQuad(Mathf.Clamp01(u - qx), Mathf.Clamp01(v - qy), share[i], share[i + 1], share[i + squares + 1], share[i + squares + 2],
                otherWay[qy * squares + qx]) / 255f;
        }
        return Looks.All[number - 1];
    }
}

/// <summary>
/// The surface of the generated terrain's water as it is drawn, waves included, from the loaded chunks: for the view below it
/// and for things that float. (Where a character swims is a question of the still water: <see cref="WaterQuery"/>.) Main thread only.
/// </summary>
internal static class GeneratedWater
{
    /// <summary>The water drawn at a place, and what its mesh is like there.</summary>
    private struct Place
    {
        public LoadedTerrain.Chunk Chunk;
        public WaterLooks.Look Look;
        public float Level, Depth, Share;
    }

    private static bool TryFind(float x, float z, out Place place)
    {
        place = default;
        if (!LoadedTerrain.TryGetChunk(x, z, out LoadedTerrain.Chunk chunk) || chunk.Drawn == null)
            return false;
        float cx = x - chunk.OriginX, cz = z - chunk.OriginZ;
        place.Chunk = chunk;
        place.Look = chunk.Drawn.At(cx, cz, out place.Share);
        if (place.Look == null)
            return false;
        place.Level = MeshGenerator.WaterHeight(chunk.Heights, chunk.Water, Mathf.Max(1, chunk.LodFactor), cx, cz);
        place.Depth = place.Level - LoadedTerrain.SurfaceHeight(chunk, x, z);
        return place.Depth > 0f; // false for NaN, too
    }

    /// <summary>Height of the surface at a world position, waves included. False where no water is drawn.</summary>
    internal static bool TryGetSurface(float x, float z, out float surface)
    {
        surface = float.NaN;
        if (!TryFind(x, z, out Place place))
            return false;
        surface = place.Level;
        if (place.Look.Waves != null && place.Look.Waves.Read(out WaterWaves.Settings waves, out float near))
            surface += place.Share * WaterWaves.HeightAt(waves, place.Look.WaveSize, place.Depth, near, x, z, Time.time);
        return true;
    }

    /// <summary>What <see cref="UnderwaterView"/> needs to know of the water around a camera.</summary>
    internal static bool TryGetView(Vector3 eye, out WaterView view)
    {
        view = default;
        if (!LoadedTerrain.TryGetChunk(eye.x, eye.z, out LoadedTerrain.Chunk chunk) || chunk.Drawn == null || chunk.Drawn.Looks.Underwater == null)
            return false;
        if (chunk.Water.HasSummary && eye.y > chunk.Water.HighestSurface + 12f) // high above all of it: most cameras, most of the time
            return false;
        if (!TryFind(eye.x, eye.z, out Place place) || place.Look.Waves == null || !place.Look.Waves.Read(out WaterWaves.Settings waves, out float near))
            return false;
        view = new WaterView
        {
            Shader = chunk.Drawn.Looks.Underwater, Look = place.Look.Material, Waves = waves, Size = place.Look.WaveSize, Share = place.Share,
            NearCell = near, Slot = place.Look.Waves.Slot, Level = place.Level, Depth = place.Depth, Deepest = DeepestAround(chunk), Layer = 0,
        };
        return true;
    }

    // How far down one can look: the bottom of this chunk and of those next to it.
    private static float DeepestAround(LoadedTerrain.Chunk chunk)
    {
        float deepest = float.MaxValue;
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                if (LoadedTerrain.TryGetChunk(chunk.Coord + new Vector2Int(x, y), out LoadedTerrain.Chunk near) && near.Water != null && near.Water.HasSummary)
                    deepest = Mathf.Min(deepest, near.Water.LowestBed);
        return deepest;
    }
}
