using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Where lightning strikes and where tornadoes run. Like the weather itself this follows from place, world seed and weather time alone:
/// every machine of a network session sees the same bolt at the same spot, and the server knows where a tornado is without anything
/// being sent. All places are world units.
/// </summary>
public static class WeatherEvents
{
    /// <summary>A lightning strike.</summary>
    public struct Strike
    {
        /// <summary>Weather time (s).</summary>
        public double Time;
        public float X, Z;
        /// <summary>How strong the thunderstorm is there (0-1).</summary>
        public float Storm;
        public uint Id;
    }

    /// <summary>The way of a tornado over the land.</summary>
    public struct Tornado
    {
        public uint Id;
        /// <summary>Weather time (s) at which it touches down, and how long it lasts.</summary>
        public double Start;
        public float Seconds;
        /// <summary>Where it touches down, and how fast it moves (units per second).</summary>
        public float X, Z, SpeedX, SpeedZ;
        /// <summary>0-1.</summary>
        public float Strength;

        /// <summary>Where its foot is at a weather time, and how strong it is then (it grows and dies away). False before and after.</summary>
        public bool At(double time, out Vector2 place, out float strength)
        {
            float t = (float)(time - Start), a = (Id & 0xFFFF) * 0.0001f;
            place = new Vector2(X + SpeedX * t, Z + SpeedZ * t);
            strength = 0f;
            if (t < 0f || t > Seconds)
                return false;
            // It does not go straight: it swings to the side, and hesitates.
            var ahead = new Vector2(SpeedX, SpeedZ);
            float speed = ahead.magnitude;
            ahead = speed > 0.01f ? ahead / speed : Vector2.right;
            var side = new Vector2(-ahead.y, ahead.x);
            place += side * (26f * Mathf.Sin(t * 0.061f + a * 7f) + 9f * Mathf.Sin(t * 0.17f + a * 13f)) + ahead * (11f * Mathf.Sin(t * 0.093f + a * 5f));
            strength = Strength * Soft(t / 12f) * Soft((Seconds - t) / 14f);
            return true;
        }

        private static float Soft(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }
    }

    /// <summary>The weather at a place (world x, z) at a weather time.</summary>
    public delegate WeatherState WeatherThere(float x, float z, double time);

    // ------------------------------------------------------------------ lightning

    private const float StrikeSquare = 800f;
    private const double StrikeStep = 0.5;
    /// <summary>The storm strength from which on there is lightning.</summary>
    public const float LeastThunder = 0.15f;

    /// <summary>
    /// All strikes no further than <paramref name="radius"/> from a place, after <paramref name="from"/> and until <paramref name="to"/>
    /// (of a longer time only the last 20 seconds: a clock that jumped does not bring all of its lightning at once).
    /// <paramref name="perMinute"/>: how many there are in 700 units around in the strongest storm.
    /// </summary>
    public static void Strikes(double from, double to, float x, float z, float radius, float perMinute, int seed, WeatherThere weather, List<Strike> found)
    {
        found.Clear();
        if (perMinute <= 0f || to <= from)
            return;
        float chance = perMinute / 60f * (float)StrikeStep * (StrikeSquare * StrikeSquare / (Mathf.PI * 700f * 700f));
        int x0 = Square(x - radius, StrikeSquare), x1 = Square(x + radius, StrikeSquare), z0 = Square(z - radius, StrikeSquare), z1 = Square(z + radius, StrikeSquare);
        long s0 = (long)Math.Floor(from / StrikeStep) - 1, s1 = (long)Math.Floor(to / StrikeStep);
        for (long s = Math.Max(s0, s1 - 40); s <= s1; s++)
            for (int cz = z0; cz <= z1; cz++)
                for (int cx = x0; cx <= x1; cx++)
                {
                    uint h = Hash(cx, cz, s, seed, 1);
                    float luck = Unit(h) / chance;
                    if (luck >= 1f)
                        continue;
                    double time = (s + Unit(Hash(cx, cz, s, seed, 2))) * StrikeStep;
                    if (time <= from || time > to)
                        continue;
                    float sx = (cx + Unit(Hash(cx, cz, s, seed, 3))) * StrikeSquare, sz = (cz + Unit(Hash(cx, cz, s, seed, 4))) * StrikeSquare;
                    if ((sx - x) * (sx - x) + (sz - z) * (sz - z) > radius * radius)
                        continue;
                    float thunder = weather(sx, sz, time).Thunder;
                    if (thunder >= LeastThunder && luck < thunder)
                        found.Add(new Strike { Time = time, X = sx, Z = sz, Storm = thunder, Id = h });
                }
    }

    // ------------------------------------------------------------------ tornadoes

    private const float TornadoSquare = 1500f;
    private const double TornadoStep = 220.0;
    /// <summary>The weather's tornado value from which on one touches down.</summary>
    public const float LeastTornado = 0.35f;

    /// <summary>
    /// The tornado of a square and a stretch of time, if there is one: each square of the land can have one every 220 seconds, where the
    /// weather allows it (<see cref="WeatherState.Tornado"/>).
    /// </summary>
    public static bool TornadoOf(int squareX, int squareZ, long number, int seed, WeatherThere weather, out Tornado tornado)
    {
        tornado = default;
        uint h = Hash(squareX, squareZ, number, seed, 11);
        double start = (number + Unit(Hash(squareX, squareZ, 0, seed, 12))) * TornadoStep;
        float x = (squareX + Unit(Hash(squareX, squareZ, number, seed, 13))) * TornadoSquare, z = (squareZ + Unit(Hash(squareX, squareZ, number, seed, 14))) * TornadoSquare;
        WeatherState there = weather(x, z, start + 3.0);
        if (there.Tornado < LeastTornado)
            return false;
        tornado = Along(h, start, x, z, there);
        return true;
    }

    private static Tornado Along(uint id, double start, float x, float z, in WeatherState there)
    {
        Vector2 wind = there.WindDirection.sqrMagnitude > 1e-6f ? there.WindDirection.normalized : Vector2.right;
        float speed = 5.5f + 0.12f * there.WindSpeed;
        return new Tornado
        {
            Id = id, Start = start, Seconds = 120f + 70f * Unit(id * 7919u + 17u), X = x, Z = z,
            SpeedX = wind.x * speed, SpeedZ = wind.y * speed, Strength = Mathf.Clamp01(0.35f + 0.8f * there.Tornado),
        };
    }

    /// <summary>
    /// The tornado of a forced weather (<see cref="WeatherSystem.ForceWeather"/>), which is everywhere at once: one after the other comes
    /// from upwind and passes the place where it was forced.
    /// </summary>
    public static bool ForcedTornado(double time, double since, Vector2 around, int seed, in WeatherState there, out Tornado tornado)
    {
        tornado = default;
        if (there.Tornado < LeastTornado || time < since)
            return false;
        const double Every = 200.0;
        long number = (long)Math.Floor((time - since) / Every);
        uint h = Hash(Mathf.RoundToInt(around.x), Mathf.RoundToInt(around.y), number, seed, 15);
        tornado = Along(h, since + number * Every, 0f, 0f, there);
        var ahead = new Vector2(tornado.SpeedX, tornado.SpeedZ);
        Vector2 side = new Vector2(-ahead.y, ahead.x).normalized;
        float past = Mathf.Lerp(30f, 85f, Unit(h * 31u)) * ((h & 1) == 0 ? 1f : -1f);
        Vector2 from = around - ahead * 26f + side * past; // about 170 to 200 units upwind
        tornado.X = from.x;
        tornado.Z = from.y;
        return true;
    }

    /// <summary>
    /// The tornadoes around places of interest (the viewer, players), found once and then kept while they last.
    /// </summary>
    public sealed class Watch
    {
        private readonly Dictionary<(int, int, long), Tornado?> looked = new Dictionary<(int, int, long), Tornado?>();
        private readonly List<(int, int, long)> old = new List<(int, int, long)>();

        public void Forget() => looked.Clear();

        /// <summary>Adds every tornado that lasts at a weather time and can be within <paramref name="radius"/> of a place.</summary>
        public void Around(float x, float z, float radius, double time, int seed, WeatherThere weather, List<Tornado> found)
        {
            // One that touched down two squares away may have come here by now.
            int cx = Square(x, TornadoSquare), cz = Square(z, TornadoSquare);
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int sx = cx + dx, sz = cz + dz;
                    long number = (long)Math.Floor(time / TornadoStep - Unit(Hash(sx, sz, 0, seed, 12)));
                    (int, int, long) key = (sx, sz, number);
                    if (!looked.TryGetValue(key, out Tornado? one))
                    {
                        one = TornadoOf(sx, sz, number, seed, weather, out Tornado made) ? made : (Tornado?)null;
                        looked[key] = one;
                    }
                    if (one.HasValue && one.Value.At(time, out Vector2 at, out _) && (at - new Vector2(x, z)).sqrMagnitude <= radius * radius && !Has(found, one.Value.Id))
                        found.Add(one.Value);
                }
            if (looked.Count <= 400)
                return;
            old.Clear();
            foreach ((int, int, long) key in looked.Keys)
                if (Math.Abs((key.Item3 + 1) * TornadoStep - time) > 3.0 * TornadoStep)
                    old.Add(key);
            foreach ((int, int, long) key in old)
                looked.Remove(key);
            if (looked.Count > 400)
                looked.Clear();
        }

        private static bool Has(List<Tornado> list, uint id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Id == id)
                    return true;
            return false;
        }
    }

    // ------------------------------------------------------------------ chance

    private static int Square(float at, float size) => Mathf.FloorToInt(at / size);

    /// <summary>A number between 0 and 1 (never 1) out of a hash.</summary>
    internal static float Unit(uint hash) => ((hash * 0x5BD1E995u ^ hash >> 13) & 0xFFFFFF) / 16777216f;

    internal static uint Hash(int x, int z, long time, int seed, int what)
    {
        unchecked
        {
            uint h = (uint)x * 0x8DA6B343u ^ (uint)z * 0xD8163841u ^ (uint)time * 0xCB1AB31Fu ^ (uint)(time >> 32) * 0x165667B1u ^ (uint)seed * 0x9E3779B1u ^ (uint)what * 0x85EBCA6Bu;
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            h *= 0x297A2D39u;
            h ^= h >> 15;
            return h;
        }
    }
}
