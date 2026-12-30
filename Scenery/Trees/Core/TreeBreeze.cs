using System;

/// <summary>How the leaves of a kind of tree move in the wind. The numbers up to Swirl are those of _TreeStyle in SimpleMovementsTree.hlsl.</summary>
public enum TreeMovement
{
    /// <summary>Every leaf shakes by itself.</summary>
    Flutter = 0,
    /// <summary>A quick, fine tremble that comes and goes, like an aspen's.</summary>
    Shimmer = 1,
    /// <summary>The gusts run through the crown as waves, all leaves of a place together.</summary>
    Waves = 2,
    /// <summary>Leaves swing slowly to and fro, like a willow's.</summary>
    Hanging = 3,
    /// <summary>Leaves go round in small circles.</summary>
    Swirl = 4,
    /// <summary>The trunk and the branches move, and the leaves only with them.</summary>
    BranchesOnly = 5,
    /// <summary>Stands still in any wind.</summary>
    None = 6
}

/// <summary>
/// The wind in the trees: gusts that travel over the land, and how far they move a point of a tree. <see cref="Gust"/> and
/// <see cref="Move"/> are what TreeGust and TreeMove in SimpleMovementsTree.hlsl do: change both together. Falling leaves
/// ride the same gusts, and the culling asks how far a tree can reach (<see cref="Reach"/>). Pure C#, unit-tested outside
/// Unity (see TreeBreezeTests).
/// </summary>
public struct TreeBreeze
{
    /// <summary>Which way it blows (x, z; length 1).</summary>
    public float DirectionX, DirectionZ;
    /// <summary>0: still air, 1: a breeze, 3: a storm.</summary>
    public float Strength;
    /// <summary>Seconds of wind that have gone by; it goes faster in strong wind.</summary>
    public float Time;
    /// <summary>Metres the gusts have travelled (x, z).</summary>
    public float TravelledX, TravelledZ;
    /// <summary>Metres from one gust to the next.</summary>
    public float GustSize;
    /// <summary>0: as strong everywhere, 1: nothing between the gusts.</summary>
    public float Gusty;

    /// <summary>Lets seconds go by. <paramref name="speed"/>: metres per second the gusts travel.</summary>
    public void Blow(float seconds, float speed)
    {
        if (!(seconds > 0f)) return;
        // Leaves shake faster in a storm; the rate only follows the strength, so that nothing jumps when that changes.
        Time = Wrap(Time + seconds * (0.6f + 0.4f * Math.Min(3f, Math.Max(0f, Strength))), 6283.1853f);
        // Numbers stay small enough to be exact on the graphics card. Once in many hours the gusts start again somewhere else.
        TravelledX += DirectionX * speed * seconds;
        TravelledZ += DirectionZ * speed * seconds;
        if (Math.Abs(TravelledX) > 1e5f || Math.Abs(TravelledZ) > 1e5f) TravelledX = TravelledZ = 0f;
    }

    private static float Wrap(float v, float at) => v >= at ? v - at : v;

    /// <summary>The wind at a place: around its strength, more in a gust and less between them.</summary>
    public readonly float Gust(float x, float z)
    {
        float scale = 6.2831853f / Math.Max(1f, GustSize);
        float u = (x - TravelledX) * scale, v = (z - TravelledZ) * scale;
        double n = Math.Sin(u + 1.7 * Math.Sin(v * 0.61)) * Math.Sin(v * 0.83 + 1.3 * Math.Sin(u * 0.47));
        return Strength * (1f + Gusty * (float)n);
    }

    /// <summary>Wood gives way less and less: a storm bends a tree three times as far as a breeze, not ten times.</summary>
    public static float Push(float gust) => gust / (1f + 0.3f * gust);

    /// <summary>How a kind of tree gives way to the wind.</summary>
    public struct Give
    {
        /// <summary>How far the top leans in a breeze, as a share of its height.</summary>
        public float Bend;
        /// <summary>How far the ends of the branches move, metres.</summary>
        public float Sway;
        /// <summary>How far leaves shake, metres, and how often.</summary>
        public float Flutter, FlutterSpeed;
        /// <summary>The way they shake.</summary>
        public TreeMovement Movement;

        /// <summary>The same with only what this movement moves; <paramref name="factor"/>: how much of it.</summary>
        public readonly Give As(TreeMovement movement, float factor)
        {
            if (movement == TreeMovement.None) return default;
            bool leaves = movement != TreeMovement.BranchesOnly;
            return new Give
            {
                Bend = Bend * factor, Sway = Sway * factor, Flutter = leaves ? Flutter * factor : 0f, FlutterSpeed = FlutterSpeed,
                Movement = leaves ? movement : TreeMovement.Flutter
            };
        }
    }

    /// <summary>
    /// How far a point of a tree is moved. x, y, z: where it is in the world without wind; rootX...: the tree's foot;
    /// <paramref name="flutter"/> to <paramref name="up"/>: the four numbers of <see cref="TreeLevel.Wind"/>, 0..1;
    /// <paramref name="random"/>: the tree's own number; <paramref name="size"/>: its scale; <paramref name="shake"/>: 1 when
    /// somebody has just hit it.
    /// </summary>
    public readonly void Move(in Give give, float x, float y, float z, float rootX, float rootY, float rootZ, float flutter, float number, float along, float up,
        float random, float size, float shake, out float moveX, out float moveY, out float moveZ)
    {
        float push = Push(Gust(rootX, rootZ)), high = Math.Max(0f, y - rootY), turn = random * 6.2831853f, t = Time;
        // The trunk leans over and swings, more towards its top.
        float lean = give.Bend * push * (0.7f + 0.3f * Sin(t * 0.93f + turn)) * up * high;
        float across = give.Bend * push * 0.25f * Sin(t * 0.71f + turn * 1.7f) * up * high + shake * 0.035f * Sin(t * 23f) * up * high;
        // The branches go up and down, not all at once.
        float phase = t * 1.7f + turn + x * 0.9f + z * 0.77f, sway = give.Sway * push * along * size;
        lean += sway * (0.4f + 0.4f * Sin(phase * 0.83f));
        float rise = sway * 0.6f * Sin(phase);
        moveX = DirectionX * lean - DirectionZ * across;
        moveZ = DirectionZ * lean + DirectionX * across;
        moveY = rise - 0.5f * (moveX * moveX + moveZ * moveZ) / Math.Max(high, 0.5f);
        if (!(flutter > 0f)) return;
        // Leaves shake, each at its own time; one that somebody has hit always shakes this way.
        float own = number * 6.2831853f + x * 1.9f + y * 2.3f + z * 1.7f, q = t * give.FlutterSpeed + own;
        float shakeX = Sin(q), shakeY = 0.7f * Sin(q * 1.31f + 1f), shakeZ = Sin(q * 0.87f + 2.1f);
        float wayX = shakeX, wayY = shakeY, wayZ = shakeZ;
        switch (give.Movement)
        {
            case TreeMovement.Shimmer:
            {
                float comes = 0.5f + 0.5f * Sin(t * 0.9f + x * 0.35f + y * 0.2f + z * 0.41f), quick = t * give.FlutterSpeed * 3.2f;
                comes = 0.2f + 0.5f * comes * comes;
                wayX = comes * Sin(quick + own);
                wayY = comes * Sin(quick * 1.23f + own + 1f);
                wayZ = comes * Sin(quick * 1.11f + own + 2.1f);
                break;
            }
            case TreeMovement.Waves:
            {
                // They travel with the gusts, so nothing jumps when the wind turns.
                float short0 = 0.18f * give.FlutterSpeed, u = (x - TravelledX) * short0, v = (z - TravelledZ) * short0;
                float a = Sin(u + 1.3f * Sin(v * 0.7f) + y * 0.5f), b = Sin(v + 1.3f * Sin(u * 0.7f) + y * 0.5f + 1f);
                wayX = DirectionX * 1.3f * (a + b) + 0.5f * shakeX;
                wayY = 1.1f * (a - b) + 0.5f * shakeY;
                wayZ = DirectionZ * 1.3f * (a + b) + 0.5f * shakeZ;
                break;
            }
            case TreeMovement.Hanging:
            {
                float s = t * give.FlutterSpeed * 0.36f + number * 1.6f + x * 0.5f + z * 0.4f;
                float swing = Sin(s), along0 = 1.6f + 3.1f * swing, aside = 1.7f * Sin(s * 0.73f + 1.3f);
                wayX = DirectionX * along0 - DirectionZ * aside;
                wayY = swing * swing;
                wayZ = DirectionZ * along0 + DirectionX * aside;
                break;
            }
            case TreeMovement.Swirl:
            {
                float round = t * give.FlutterSpeed * 0.8f + own;
                wayX = 1.6f * Sin(round + 1.5707963f);
                wayY = 0.55f * Sin(round * 0.5f + 1f);
                wayZ = 1.6f * Sin(round);
                break;
            }
        }
        float shiver = give.Flutter * flutter, blown = Math.Min(1f, 0.25f * Strength + 0.6f * push);
        moveX += shiver * (blown * wayX + 2f * shake * shakeX);
        moveY += shiver * (blown * wayY + 2f * shake * shakeY);
        moveZ += shiver * (blown * wayZ + 2f * shake * shakeZ);
    }

    /// <summary>How many times <see cref="Give.Flutter"/> a leaf can get away, blown and hit at once.</summary>
    private static float Most(TreeMovement movement) => movement == TreeMovement.Waves ? 7f : movement == TreeMovement.Hanging ? 8.8f : 5.2f;

    /// <summary>The farthest any point of a tree this tall (metres) can get from its place.</summary>
    public readonly float Reach(in Give give, float height, float size)
    {
        float push = Push(Math.Max(0f, Strength) * (1f + Math.Abs(Gusty)));
        float bend = Math.Abs(give.Bend) * push * height * 1.04f + 0.035f * height, sway = Math.Abs(give.Sway) * push * size;
        return bend + sway + Math.Abs(give.Flutter) * Most(give.Movement);
    }

    private static float Sin(float v) => (float)Math.Sin(v);
}
