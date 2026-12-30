using System;

/// <summary>
/// Grass that is walked on: a map of the ground around the camera that knows, every 25 cm, which way the blades are pushed
/// and how hard they are pressed down. Bodies press it (<see cref="Press"/>), and what nobody touches any more springs
/// back, a little too far at first (<see cref="Advance"/>). The vertex shader reads the map (GrassTreadAt in
/// SimpleMovementsGrass.hlsl), so the number of tufts makes no difference here.
/// <para>The map lies still in the world and wraps around: when the camera walks on, only the rows it leaves behind are
/// wiped. Only the blocks somebody touched cost anything. Pure C#, unit-tested (GrassTreadTests).</para>
/// </summary>
public sealed class GrassTread
{
    /// <summary>Texels along one side, their size in metres, and texels along one side of a block.</summary>
    public const int Size = 256;
    public const float Texel = 0.25f;
    private const int BlockSize = 16, Blocks = Size / BlockSize;
    /// <summary>Metres after which the map repeats.</summary>
    public const float Span = Size * Texel;
    /// <summary>Metres around the camera where grass bends; it bends less and less over the last few. The map reaches at least 28.</summary>
    public const float Range = 27f;

    /// <summary>How fast bodies push blades over (per second), how fast these swing back (radians per second) and how much the swing is slowed.</summary>
    private const float PushRate = 25f, Swing = 3.6f, Damping = 0.45f;
    /// <summary>Share of the pressing down that is gone per second (e-fold). Slower than the swing dies away: while blades still move, their place is known.</summary>
    private const float RiseRate = 1.2f;
    private const float Still = 0.004f;
    /// <summary>Metres around a body where blades give way as well: they are pushed by those next to them.</summary>
    private const float Around = 0.35f;

    private struct Spot
    {
        public float X, Z, SpeedX, SpeedZ; // the lean, 1 = pushed right over
        public float Down;                 // 0..1
        public float Feet;                 // height of the feet that did it, world space
    }

    private readonly Spot[] spots = new Spot[Size * Size];
    private readonly bool[] awake = new bool[Blocks * Blocks];
    private int originX, originZ; // lowest block of the map, counted from the world's origin
    private bool placed;

    /// <summary>For the texture, four halves a texel, first row at the lowest z: lean x, lean z, down, down * (feet - base height).</summary>
    public readonly ushort[] Texels = new ushort[Size * Size * 4];

    /// <summary>Blocks somebody touched that are not still again.</summary>
    public int Awake { get; private set; }

    /// <summary>Forgets everything.</summary>
    public void Clear()
    {
        for (int b = 0; b < awake.Length; b++) if (awake[b]) Wipe(b);
        placed = false;
    }

    /// <summary>Brings the map to where the camera is. False when that is no place.</summary>
    public bool MoveTo(float x, float z)
    {
        if (!(Math.Abs(x) < 1e6f) || !(Math.Abs(z) < 1e6f)) return false;
        const float block = BlockSize * Texel;
        int toX = (int)Math.Round(x / block) - Blocks / 2, toZ = (int)Math.Round(z / block) - Blocks / 2;
        if (placed && toX == originX && toZ == originZ) return true;
        if (placed && Awake > 0)
            for (int bz = 0; bz < Blocks; bz++)
                for (int bx = 0; bx < Blocks; bx++)
                {
                    int at = bz * Blocks + bx;
                    // The same texels stand for another place now, unless that place was in the map before.
                    if (awake[at] && (Place(bx, originX) != Place(bx, toX) || Place(bz, originZ) != Place(bz, toZ))) Wipe(at);
                }
        originX = toX;
        originZ = toZ;
        return placed = true;
    }

    /// <summary>The block of the world that block <paramref name="b"/> of the map stands for.</summary>
    private static int Place(int b, int origin) => origin + ((b - origin) & (Blocks - 1));

    private void Wipe(int block)
    {
        int x0 = block % Blocks * BlockSize, z0 = block / Blocks * BlockSize;
        for (int z = z0; z < z0 + BlockSize; z++)
        {
            Array.Clear(spots, z * Size + x0, BlockSize);
            Array.Clear(Texels, (z * Size + x0) * 4, BlockSize * 4);
        }
        awake[block] = false;
        Awake--;
    }

    /// <summary>Lets the blades swing back for <paramref name="seconds"/>. Exact for any length of step.</summary>
    public void Advance(float seconds)
    {
        if (Awake == 0 || !(seconds > 0f)) return;
        // A damped swing, solved: place and speed after the step are sums of place and speed before it.
        float slow = Damping * Swing, beat = Swing * (float)Math.Sqrt(1f - Damping * Damping);
        float fade = (float)Math.Exp(-slow * seconds), s = (float)Math.Sin(beat * seconds) / beat * fade, c = (float)Math.Cos(beat * seconds) * fade;
        float pp = c + slow * s, pv = s, vp = -Swing * Swing * s, vv = c - slow * s, rise = (float)Math.Exp(-RiseRate * seconds);
        for (int b = 0; b < awake.Length; b++)
        {
            if (!awake[b]) continue;
            float most = 0f;
            int x0 = b % Blocks * BlockSize, z0 = b / Blocks * BlockSize;
            for (int z = z0; z < z0 + BlockSize; z++)
                for (int i = z * Size + x0, end = i + BlockSize; i < end; i++)
                {
                    Spot p = spots[i];
                    if (p.Down == 0f) continue;
                    float x = p.X, y = p.Z;
                    p.X = pp * x + pv * p.SpeedX;
                    p.SpeedX = vp * x + vv * p.SpeedX;
                    p.Z = pp * y + pv * p.SpeedZ;
                    p.SpeedZ = vp * y + vv * p.SpeedZ;
                    p.Down *= rise;
                    if (p.Down < Still) p = default;
                    spots[i] = p;
                    if (p.Down > most) most = p.Down;
                }
            if (most == 0f) Wipe(b);
        }
    }

    /// <summary>
    /// A body lies on the grass, or came over it in the last <paramref name="seconds"/>, from (<paramref name="x0"/>,
    /// <paramref name="z0"/>) to (<paramref name="x1"/>, <paramref name="z1"/>): blades beside that line lean aside, and all
    /// of them the way the body moves. Call <see cref="Advance"/> for the same time first.
    /// </summary>
    /// <param name="speedX">Metres per second it moves, x.</param>
    /// <param name="speedZ">The same, z.</param>
    /// <param name="feet">Height of its lowest point, world space.</param>
    /// <param name="strength">0..1</param>
    public void Press(float x0, float z0, float x1, float z1, float speedX, float speedZ, float radius, float feet, float strength, float seconds)
    {
        if (!placed || !(seconds > 0f) || !(strength > 0f) || !(radius > 0f) || !(Math.Abs(feet) < 1e6f)) return;
        strength = Math.Min(strength, 1f);
        float reach = Math.Min(radius, 8f) + Around;
        float low = originX * BlockSize * Texel, high = low + Span, lowZ = originZ * BlockSize * Texel, highZ = lowZ + Span;
        // Texels, counted from the world's origin; their middles are half a texel in.
        if (!Rows(Math.Min(x0, x1) - reach, Math.Max(x0, x1) + reach, low, high, out int fromX, out int toX)) return;
        if (!Rows(Math.Min(z0, z1) - reach, Math.Max(z0, z1) + reach, lowZ, highZ, out int fromZ, out int toZ)) return;

        float wayX = x1 - x0, wayZ = z1 - z0, way = (float)Math.Sqrt(wayX * wayX + wayZ * wayZ);
        float speed = (float)Math.Sqrt(speedX * speedX + speedZ * speedZ);
        float along = speed > 1e-3f ? 0.8f * Math.Min(1f, speed / 1.5f) / speed : 0f; // from 1.5 m/s on it drags them along
        if (!(speed < 1e6f) || !(way < 1e6f)) return; // not a number, or no speed of a body
        float push = 1f - (float)Math.Exp(-PushRate * seconds);
        for (int tz = fromZ; tz <= toZ; tz++)
        {
            float z = (tz + 0.5f) * Texel;
            for (int tx = fromX; tx <= toX; tx++)
            {
                float x = (tx + 0.5f) * Texel;
                float t = way > 1e-4f ? GrassMath.Saturate(((x - x0) * wayX + (z - z0) * wayZ) / (way * way)) : 1f;
                float outX = x - (x0 + wayX * t), outZ = z - (z0 + wayZ * t), away = (float)Math.Sqrt(outX * outX + outZ * outZ);
                float down = GrassMath.Saturate((reach - away) / (0.55f * reach)) * strength;
                if (down < 0.02f) continue;

                // Aside, the more the farther from the middle; plus the way it went.
                float aside = Math.Min(1f, away / (0.4f * reach)) / Math.Max(away, 1e-4f);
                float leanX = outX * aside + speedX * along, leanZ = outZ * aside + speedZ * along;
                float lean = down / Math.Max(1f, (float)Math.Sqrt(leanX * leanX + leanZ * leanZ));
                leanX *= lean;
                leanZ *= lean;

                int block = ((tz & (Size - 1)) / BlockSize) * Blocks + (tx & (Size - 1)) / BlockSize;
                if (!awake[block])
                {
                    awake[block] = true;
                    Awake++;
                }
                ref Spot p = ref spots[(tz & (Size - 1)) * Size + (tx & (Size - 1))];
                // Only lightly touched, a blade that is down already stays mostly as it is.
                float share = push * Math.Min(1f, down / Math.Max(p.Down, 1e-4f));
                p.X += (leanX - p.X) * share;
                p.Z += (leanZ - p.Z) * share;
                p.SpeedX *= 1f - share;
                p.SpeedZ *= 1f - share;
                p.Feet = p.Down == 0f ? feet : p.Feet + (feet - p.Feet) * share;
                p.Down = Math.Max(p.Down, p.Down + (down - p.Down) * push);
            }
        }
    }

    private static bool Rows(float from, float to, float low, float high, out int first, out int last)
    {
        first = last = 0;
        if (!(from < high) || !(to > low)) return false;
        first = (int)Math.Floor(Math.Max(from, low) / Texel);
        last = Math.Min((int)Math.Floor(to / Texel), (int)Math.Round(high / Texel) - 1);
        return last >= first;
    }

    /// <summary>What a place of the ground is like: the lean and how far down (0 where nobody was).</summary>
    public void Read(float x, float z, out float leanX, out float leanZ, out float down)
    {
        Spot p = spots[((int)Math.Floor(z / Texel) & (Size - 1)) * Size + ((int)Math.Floor(x / Texel) & (Size - 1))];
        leanX = p.X;
        leanZ = p.Z;
        down = p.Down;
    }

    /// <summary>Writes what moves into <see cref="Texels"/>; heights are kept from <paramref name="baseHeight"/>, near the camera's, where halves are exact.</summary>
    public void Fill(float baseHeight)
    {
        for (int b = 0; b < awake.Length; b++)
        {
            if (!awake[b]) continue;
            int x0 = b % Blocks * BlockSize, z0 = b / Blocks * BlockSize;
            for (int z = z0; z < z0 + BlockSize; z++)
                for (int i = z * Size + x0, end = i + BlockSize; i < end; i++)
                {
                    Spot p = spots[i];
                    Texels[i * 4] = Half(p.X);
                    Texels[i * 4 + 1] = Half(p.Z);
                    Texels[i * 4 + 2] = Half(p.Down);
                    Texels[i * 4 + 3] = Half(p.Down * (p.Feet - baseHeight));
                }
        }
    }

    /// <summary>A number as the graphics card's 16 bits. What is too small becomes 0, what is too large the largest.</summary>
    public static ushort Half(float value)
    {
        int bits = BitConverter.SingleToInt32Bits(value), sign = (bits >> 16) & 0x8000, size = bits & 0x7fffffff;
        if (size < 0x38800000) return 0;                       // below 6e-5
        if (size >= 0x477ff000) return (ushort)(sign | 0x7bff); // 65504
        return (ushort)(sign | ((size - 0x38000000 + 0x1000) >> 13));
    }
}
