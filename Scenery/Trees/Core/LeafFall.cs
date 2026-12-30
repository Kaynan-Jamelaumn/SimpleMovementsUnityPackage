using System;

/// <summary>
/// Leaves on their way down: they rock from side to side, drift with the wind, land on whatever is below, lie there for a
/// while and are gone. A fixed number of them, so nothing is made or thrown away while the game runs. Pure C#, unit-tested
/// outside Unity (see LeafFallTests).
/// </summary>
public sealed class LeafFall
{
    /// <summary>The ground below a point: its height and its direction. False: there is none.</summary>
    public delegate bool Ground(float x, float y, float z, out float height, out float upX, out float upY, out float upZ);

    public struct Leaf
    {
        public float X, Y, Z;
        public float SpeedX, SpeedY, SpeedZ;
        /// <summary>Its turn around the vertical and how far it is tipped over, radians.</summary>
        public float Turn, Tip;
        /// <summary>The direction it lies along, once it lies.</summary>
        public float UpX, UpY, UpZ;
        /// <summary>Metres, and what is left of it: 0..1 while it appears and vanishes.</summary>
        public float Size, Shown;
        /// <summary>How long it is for its width, and its colour (as in <see cref="PlacedTree.Colour"/>).</summary>
        public float Long;
        public uint Colour;
        public bool Lies;

        internal float Phase, Rate, Sinks, Spin, Age, Life, GroundY, Lowest, LookAgain;
    }

    /// <summary>Metres per second a leaf sinks, at least and at most.</summary>
    public const float Slowest = 0.7f, Fastest = 1.5f;
    /// <summary>A leaf that falls farther than this has found no ground.</summary>
    private const float Deepest = 60f;

    private readonly Leaf[] leaves;
    private uint random;

    public LeafFall(int most, uint seed = 1u)
    {
        leaves = new Leaf[Math.Max(0, most)];
        random = seed;
    }

    /// <summary>The leaves in the air and on the ground: the first <see cref="Count"/> of them.</summary>
    public Leaf[] Leaves => leaves;
    public int Count { get; private set; }
    public int Most => leaves.Length;
    /// <summary>Seconds a leaf lies on the ground.</summary>
    public float Lies = 8f;

    /// <summary>Lets one go. False: there are as many as there may be.</summary>
    public bool Drop(float x, float y, float z, uint colour, float size, float longer, float speedX = 0f, float speedY = 0f, float speedZ = 0f)
    {
        if (Count >= leaves.Length) return false;
        leaves[Count++] = new Leaf
        {
            X = x, Y = y, Z = z, SpeedX = speedX, SpeedY = speedY, SpeedZ = speedZ, Colour = colour, Long = longer, Size = size * (0.75f + 0.5f * Next()), UpY = 1f, Lowest = y - Deepest,
            Turn = 6.2831853f * Next(), Phase = 6.2831853f * Next(), Rate = 2.6f + 1.8f * Next(), Sinks = Slowest + (Fastest - Slowest) * Next(), Spin = 2.4f * (Next() - 0.5f),
            Life = Lies * (0.6f + 0.8f * Next())
        };
        return true;
    }

    private float Next() => GrassScatter.Next(ref random);

    /// <summary>Moves all of them on. The wind is metres per second at a gust of 1.</summary>
    public void Step(float seconds, in TreeBreeze breeze, float windSpeed, Ground ground)
    {
        if (!(seconds > 0f)) return;
        seconds = Math.Min(seconds, 0.1f);
        for (int i = Count - 1; i >= 0; i--)
        {
            ref Leaf leaf = ref leaves[i];
            bool stays = leaf.Lies ? Lie(ref leaf, seconds, breeze) : Fall(ref leaf, seconds, breeze, windSpeed, ground);
            if (!stays) leaves[i] = leaves[--Count];
        }
    }

    private bool Fall(ref Leaf leaf, float seconds, in TreeBreeze breeze, float windSpeed, Ground ground)
    {
        leaf.Age += seconds;
        leaf.Shown = Math.Min(1f, leaf.Age * 3f);
        leaf.Phase += leaf.Rate * seconds;
        float rock = (float)Math.Sin(leaf.Phase), swing = (float)Math.Cos(leaf.Phase);
        float gust = breeze.Gust(leaf.X, leaf.Z), blow = windSpeed * TreeBreeze.Push(gust);
        // It slides to the side it is tipped to, sinks slower while it lies flat, and the wind takes it along.
        float goX = breeze.DirectionX * blow + (float)Math.Sin(leaf.Turn) * swing * 0.9f, goZ = breeze.DirectionZ * blow + (float)Math.Cos(leaf.Turn) * swing * 0.9f;
        float goY = -leaf.Sinks * (0.6f + 0.6f * Math.Abs(swing)) + 0.25f * Math.Max(0f, gust - 1f) * rock;
        float follow = Math.Min(1f, seconds * 3f);
        leaf.SpeedX += (goX - leaf.SpeedX) * follow;
        leaf.SpeedY += (goY - leaf.SpeedY) * follow;
        leaf.SpeedZ += (goZ - leaf.SpeedZ) * follow;
        leaf.Turn += leaf.Spin * (1f + 0.5f * gust) * seconds;
        leaf.Tip = 0.9f * rock;
        leaf.X += leaf.SpeedX * seconds;
        leaf.Y += leaf.SpeedY * seconds;
        leaf.Z += leaf.SpeedZ * seconds;

        // Now and then a look for how far away the ground is, for the wind takes leaves uphill, too. Near it, every time.
        if (leaf.Age >= leaf.LookAgain)
        {
            leaf.LookAgain = leaf.Age + 0.4f;
            leaf.GroundY = ground(leaf.X, leaf.Y, leaf.Z, out float y, out float _, out float _, out float _) ? y : leaf.Lowest;
        }
        if (leaf.Y > leaf.GroundY + 0.3f) return leaf.Y > leaf.Lowest;
        if (!ground(leaf.X, leaf.Y + 0.6f, leaf.Z, out float here, out float upX, out float upY, out float upZ)) here = leaf.Lowest;
        if (leaf.Y > here + 0.02f + Math.Max(0f, -leaf.SpeedY * seconds))
        {
            // Not there yet, or the ground goes down here.
            leaf.GroundY = here;
            return leaf.Y > leaf.Lowest;
        }
        if (here <= leaf.Lowest) return false;
        leaf.Lies = true;
        leaf.Y = here + 0.012f;
        leaf.UpX = upX;
        leaf.UpY = upY;
        leaf.UpZ = upZ;
        leaf.Tip = 0f;
        leaf.SpeedX = leaf.SpeedY = leaf.SpeedZ = 0f;
        return true;
    }

    private bool Lie(ref Leaf leaf, float seconds, in TreeBreeze breeze)
    {
        leaf.Life -= seconds;
        leaf.Shown = Math.Min(leaf.Shown + seconds * 3f, GrassMath.Saturate(leaf.Life * 1.5f));
        if (leaf.Life <= 0f) return false;
        // A strong gust picks some of them up again.
        if (breeze.Gust(leaf.X, leaf.Z) > 2f && Next() < seconds * 0.5f) Lift(ref leaf, breeze.DirectionX * 1.5f, 1.2f + Next(), breeze.DirectionZ * 1.5f);
        return true;
    }

    private static void Lift(ref Leaf leaf, float speedX, float speedY, float speedZ)
    {
        leaf.Lies = false;
        leaf.LookAgain = 0f;
        leaf.Lowest = leaf.Y - Deepest;
        leaf.Y += 0.03f;
        leaf.SpeedX = speedX;
        leaf.SpeedY = speedY;
        leaf.SpeedZ = speedZ;
        leaf.UpX = leaf.UpZ = 0f;
        leaf.UpY = 1f;
    }

    /// <summary>Somebody runs or drives through the leaves on the ground: they fly up around the feet. Speeds in metres per second.</summary>
    public void Stir(float x, float y, float z, float radius, float speedX, float speedZ)
    {
        float speed = (float)Math.Sqrt(speedX * speedX + speedZ * speedZ);
        if (!(speed > 1.5f)) return;
        for (int i = 0; i < Count; i++)
        {
            ref Leaf leaf = ref leaves[i];
            if (!leaf.Lies || Math.Abs(leaf.Y - y) > 0.6f) continue;
            float dx = leaf.X - x, dz = leaf.Z - z, d = (float)Math.Sqrt(dx * dx + dz * dz);
            if (d > radius) continue;
            float hard = Math.Min(speed, 12f) * (0.25f + 0.25f * Next()), out0 = d > 1e-3f ? 0.8f / d : 0f;
            Lift(ref leaf, speedX / speed * hard + dx * out0, 0.5f + 0.35f * hard, speedZ / speed * hard + dz * out0);
        }
    }

    public void Clear() => Count = 0;
}
