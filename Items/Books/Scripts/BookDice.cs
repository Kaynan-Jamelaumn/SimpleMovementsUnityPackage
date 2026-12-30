using System.Collections.Generic;

/// <summary>
/// Dice that always fall the same way for the same seed, on every machine: a shelf and the books the game writes itself are the
/// same for everybody who looks at them.
/// </summary>
public sealed class BookDice
{
    private ulong state;

    public BookDice(uint seed, uint use = 0)
    {
        state = ((ulong)seed << 32) ^ (use * 0x9E3779B97F4A7C15UL) ^ 0x5D588B656C078965UL;
        Next();
        Next();
    }

    /// <summary>The next 32 random bits.</summary>
    public uint Next()
    {
        state += 0x9E3779B97F4A7C15UL;
        ulong z = state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (uint)((z ^ (z >> 31)) >> 32);
    }

    /// <summary>0 to 1 (never 1).</summary>
    public float Value() => (Next() >> 8) / 16777216f;

    /// <summary>A number between two others.</summary>
    public float Between(float min, float max) => min + (max - min) * Value();

    /// <summary>A whole number, both ends included.</summary>
    public int Between(int min, int max) => max <= min ? min : min + (int)(Next() % (uint)(max - min + 1));

    public bool Chance(float p) => Value() < p;

    /// <summary>One of a list (nothing for an empty one).</summary>
    public T Pick<T>(IReadOnlyList<T> from) => from == null || from.Count == 0 ? default : from[(int)(Next() % (uint)from.Count)];

    /// <summary>One number out of a text (the same everywhere, unlike string.GetHashCode).</summary>
    public static uint SeedOf(string text)
    {
        uint h = 2166136261;
        if (text != null)
            foreach (char c in text)
                h = (h ^ c) * 16777619;
        return h;
    }

    /// <summary>One seed out of two numbers.</summary>
    public static uint Mix(uint a, uint b)
    {
        uint h = a ^ (b * 0x9E3779B9u);
        h = (h ^ (h >> 16)) * 0x85EBCA6Bu;
        h = (h ^ (h >> 13)) * 0xC2B2AE35u;
        return h ^ (h >> 16);
    }
}
