/// <summary>
/// Per-cell river data for one chunk (flattened, index = y * size + x), filled by <see cref="RiverGenerator.Rasterize"/>.
/// </summary>
public sealed class RiverRaster
{
    /// <summary>Pre-erosion valley/channel carve target (terrain is lowered to at most this).</summary>
    public readonly float[] Carve;
    /// <summary>Post-erosion channel profile (terrain is kept at or below this inside the channel and at its shore).</summary>
    public readonly float[] Channel;
    /// <summary>
    /// Post-erosion bank height: terrain at the shoreline and beside the channel is kept at or above this. Level beside the water, then
    /// falling away, so that a bank that had to be raised is a slope and not a wall.
    /// </summary>
    public readonly float[] Bank;
    /// <summary>Distance from the edge of the nearest river's water (negative in the water), +infinity when none is near.</summary>
    public readonly float[] Edge;
    /// <summary>Water level of the river here: inside a channel, and beside it for the shoreline (NaN where no river is near).</summary>
    public readonly float[] Level;
    /// <summary>Flow (direction x speed) of that river.</summary>
    public readonly float[] FlowX;
    public readonly float[] FlowY;
    /// <summary>Direction of that river's course here (unit vector, downstream).</summary>
    public readonly float[] DirX;
    public readonly float[] DirY;

    public RiverRaster(int count)
    {
        Carve = Filled(count, float.PositiveInfinity);
        Channel = Filled(count, float.PositiveInfinity);
        Bank = Filled(count, float.NegativeInfinity);
        Edge = Filled(count, float.PositiveInfinity);
        Level = Filled(count, float.NaN);
        FlowX = new float[count];
        FlowY = new float[count];
        DirX = new float[count];
        DirY = new float[count];
    }

    private static float[] Filled(int count, float value)
    {
        float[] array = new float[count];
        for (int i = 0; i < count; i++)
            array[i] = value;
        return array;
    }
}
