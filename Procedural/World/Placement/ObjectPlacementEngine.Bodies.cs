using System.Collections.Generic;
using UnityEngine;

// ObjectPlacementEngine, part 4: keeping objects of different types from growing into each other. Every object has a
// body - how wide it is at each height, measured from its meshes (see PrefabShape.Outline and PlacementType.Body) - and a
// spot is only taken when its body stays clear of the bodies of the types placed before it. Heights are compared where
// the two really stand, so a bush fits under a crown and a tree on a slope doesn't reach into the one below it; what has to
// stand near something (a mushroom at its tree) may stand as near as that asks for.
public static partial class ObjectPlacementEngine
{
    /// <summary>An object where it stands (or is expected to stand, just across the chunk's border).</summary>
    private struct Body
    {
        public int Type;
        public float X, Z, Scale;
        /// <summary>Height of the ground (or water) it stands on; NaN = unknown, then it counts as being at any height.</summary>
        public float Base;
        /// <summary>Which way it leans: how far its axis moves sideways per unit of height.</summary>
        public float LeanX, LeanZ;
    }

    /// <summary>The bodies around a chunk, by the squares of ground each covers.</summary>
    private sealed class BodyGrid
    {
        private const float CellSize = 4f;
        private readonly float originX, originZ;
        private readonly int side;
        private readonly int[] first;
        private readonly List<int> next = new List<int>(), at = new List<int>();
        private readonly List<Body> bodies = new List<Body>();

        public BodyGrid(ChunkInput input)
        {
            const float margin = PlacementPlan.MaxMargin;
            originX = input.OriginX - margin;
            originZ = input.OriginY - margin;
            side = Mathf.CeilToInt((input.Span + 2f * margin) / CellSize) + 1;
            first = new int[side * side];
            for (int i = 0; i < first.Length; i++)
                first[i] = -1;
        }

        public void Add(in Body body, float reach)
        {
            Range(body.X, body.Z, reach, out int x0, out int z0, out int x1, out int z1);
            int index = bodies.Count;
            bodies.Add(body);
            for (int z = z0; z <= z1; z++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    int cell = z * side + x;
                    next.Add(first[cell]);
                    at.Add(index);
                    first[cell] = next.Count - 1;
                }
            }
        }

        /// <summary>Does a body reach into one that is already there?</summary>
        public bool Touches(PlacementPlan plan, in Body body, float reach)
        {
            if (bodies.Count == 0)
                return false;
            Range(body.X, body.Z, reach, out int x0, out int z0, out int x1, out int z1);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    for (int link = first[z * side + x]; link >= 0; link = next[link])
                        if (Overlap(plan, bodies[at[link]], body))
                            return true;
            return false;
        }

        private void Range(float x, float z, float reach, out int x0, out int z0, out int x1, out int z1)
        {
            x0 = Mathf.Clamp(Mathf.FloorToInt((x - reach - originX) / CellSize), 0, side - 1);
            x1 = Mathf.Clamp(Mathf.FloorToInt((x + reach - originX) / CellSize), 0, side - 1);
            z0 = Mathf.Clamp(Mathf.FloorToInt((z - reach - originZ) / CellSize), 0, side - 1);
            z1 = Mathf.Clamp(Mathf.FloorToInt((z + reach - originZ) / CellSize), 0, side - 1);
        }
    }

    /// <summary>How far a body reaches from its spot, whatever the height, with its share of the room between two.</summary>
    private static float Reach(PlacementPlan plan, PlacementType type, in Body body)
    {
        float reach = plan.KeepApart * Mathf.Min(type.BodyCap, type.BodyReach * body.Scale) + type.ExtraRoom;
        float lean = Mathf.Abs(body.LeanX) + Mathf.Abs(body.LeanZ);
        return lean > 0f ? reach + lean * type.BodySlice * type.Body.Length * body.Scale : reach;
    }

    /// <summary>Do two objects of different types come closer than their widths at some height they share?</summary>
    private static bool Overlap(PlacementPlan plan, in Body a, in Body b)
    {
        if (a.Type == b.Type)
            return false;   // copies of one type keep Min Spacing
        PlacementType ta = plan.Types[a.Type], tb = plan.Types[b.Type];
        float keep = plan.KeepApart, room = Mathf.Max(ta.ExtraRoom, tb.ExtraRoom);
        float most = keep * (Mathf.Min(ta.BodyCap, ta.BodyReach * a.Scale) + Mathf.Min(tb.BodyCap, tb.BodyReach * b.Scale)) + room;
        // Something that has to stand near the other may stand as near as that asks for.
        float limit = Mathf.Min(CompanionLimit(ta, b.Type), CompanionLimit(tb, a.Type));
        most = Mathf.Min(most, limit);

        float dx = b.X - a.X, dz = b.Z - a.Z;
        bool lean = a.LeanX != 0f || a.LeanZ != 0f || b.LeanX != 0f || b.LeanZ != 0f;
        bool heights = !float.IsNaN(a.Base) && !float.IsNaN(b.Base);
        if (!lean || !heights)
        {
            float d2 = dx * dx + dz * dz;
            if (d2 >= most * most)
                return false;
            if (!heights)
                return true;
        }
        if (room > 0f)
        {
            // Extra room is free ground around an object: also on a slope, where what stands beside it may be all below its foot.
            float free = Mathf.Min(limit, keep * (Mathf.Min(ta.BodyCap, ta.LowReach * a.Scale) + Mathf.Min(tb.BodyCap, tb.LowReach * b.Scale)) + room);
            float dy = b.Base - a.Base;
            if (dx * dx + dy * dy + dz * dz < free * free)
                return true;
        }

        float stepA = ta.BodySlice * a.Scale, stepB = tb.BodySlice * b.Scale;
        float bottomA = a.Base + ta.BodyLift + ta.BodyBottom * a.Scale, bottomB = b.Base + tb.BodyLift + tb.BodyBottom * b.Scale;
        float low = Mathf.Max(bottomA, bottomB), high = Mathf.Min(bottomA + stepA * ta.Body.Length, bottomB + stepB * tb.Body.Length);
        if (!(low < high))
            return false;   // one is above the other
        // Leaning, their axes come closer or part evenly with the height: how they are at the foot of a, and where they are closest.
        float partX = b.LeanX - a.LeanX, partZ = b.LeanZ - a.LeanZ, parting = partX * partX + partZ * partZ;
        float footX = dx - b.LeanX * (b.Base - a.Base), footZ = dz - b.LeanZ * (b.Base - a.Base);
        float closest = parting > 1e-8f ? a.Base - (footX * partX + footZ * partZ) / parting : low;

        int i = Mathf.Clamp((int)((low - bottomA) / stepA), 0, ta.Body.Length - 1), j = Mathf.Clamp((int)((low - bottomB) / stepB), 0, tb.Body.Length - 1);
        float from = low;
        while (i < ta.Body.Length && j < tb.Body.Length && from < high)
        {
            float topA = bottomA + (i + 1) * stepA, topB = bottomB + (j + 1) * stepB;
            float to = Mathf.Min(high, Mathf.Min(topA, topB));
            float reachA = ta.Body[i], reachB = tb.Body[j];
            if (reachA >= 0f && reachB >= 0f)
            {
                float need = Mathf.Min(limit, keep * (Mathf.Min(ta.BodyCap, reachA * a.Scale) + Mathf.Min(tb.BodyCap, reachB * b.Scale)) + room);
                float up = Mathf.Clamp(closest, from, to) - a.Base, x = footX + partX * up, z = footZ + partZ * up;
                if (x * x + z * z < need * need)
                    return true;
            }
            if (topA <= topB)
                i++;
            if (topB <= topA)
                j++;
            from = to;
        }
        return false;
    }

    /// <summary>The most room two types keep when one of them must stand near the other (Requires Nearby): half of that distance.</summary>
    private static float CompanionLimit(PlacementType type, int other)
    {
        float limit = float.PositiveInfinity;
        List<RelationCheck> checks = type.Checks;
        for (int c = 0; c < checks.Count; c++)
            if (checks[c].Kind == RelationKind.RequiresNearby && System.Array.IndexOf(checks[c].Others, other) >= 0)
                limit = Mathf.Min(limit, 0.5f * checks[c].Radius);
        return limit;
    }

    /// <summary>The placement scale of a spot (0.01 or more).</summary>
    private static float SpotScale(PlacementType type, in Candidate c)
    {
        Vector2 range = type.Def.scaleRange;
        return Mathf.Max(0.01f, Mathf.Lerp(Mathf.Min(range.x, range.y), Mathf.Max(range.x, range.y), Rand(type, c, StreamScale)));
    }

    /// <summary>
    /// The body of an object at a spot: standing upright before its site was judged (<paramref name="judged"/> false), as
    /// it was turned after that.
    /// </summary>
    private static Body BodyAt(ChunkState state, PlacementType type, in Candidate c, bool judged)
    {
        var body = new Body { Type = type.Index, X = c.X, Z = c.Z, Scale = c.Scale, Base = StandingHeight(state.Env, type, c.X, c.Z) };
        if (judged && type.Def.orientation.mode != OrientationMode.FullyRandom)
        {
            const float leastMove = 0.02f; // a lean that moves not even the top by this much (world units) is none
            Vector3 up = c.Rotation * Vector3.up;
            // Lying objects have no lean worth the name; what leans more than 60 degrees counts as leaning that much.
            float per = 1f / Mathf.Max(0.5f, up.y), height = type.BodySlice * type.Body.Length * c.Scale;
            if ((Mathf.Abs(up.x) + Mathf.Abs(up.z)) * per * height > leastMove)
            {
                body.LeanX = up.x * per;
                body.LeanZ = up.z * per;
            }
        }
        return body;
    }

    /// <summary>The height an object of this type stands (or floats) at; NaN where the chunk's data doesn't reach.</summary>
    private static float StandingHeight(PlacementEnvironment env, PlacementType type, float x, float z)
    {
        if (!env.Covers(x, z, 1f))
            return float.NaN;
        float ground = env.SurfaceHeight(x, z);
        WaterRules water = type.Def.water;
        if (water.placement != WaterPlacement.InWater || water.heightInWater == WaterHeightMode.OnBottom)
            return ground;
        float surface = env.WaterHeight(x, z);
        if (float.IsNaN(surface))
            return ground;
        return water.heightInWater == WaterHeightMode.OnSurface ? surface : Mathf.Lerp(ground, surface, Mathf.Clamp01(water.submergedFraction));
    }

    /// <summary>Is there room for an object at a spot, next to the types placed before it?</summary>
    private static bool HasRoom(ChunkState state, PlacementType type, in Candidate c, bool judged)
    {
        if (type.Body == null)
            return true;
        Body body = BodyAt(state, type, c, judged);
        // Upright, it had room already.
        if (judged && body.LeanX == 0f && body.LeanZ == 0f)
            return true;
        return !state.Bodies.Touches(state.Plan, body, Reach(state.Plan, type, body));
    }

    private static void AddBody(ChunkState state, PlacementType type, in Candidate c, bool judged)
    {
        // Nothing placed later looks at it.
        if (type.Body == null || type.BodyMargin <= 0f)
            return;
        Body body = BodyAt(state, type, c, judged);
        state.Bodies.Add(body, Reach(state.Plan, type, body));
    }

    /// <summary>
    /// The objects of this type the neighbouring chunks are expected to place near the border, for the types placed after
    /// it. The neighbours' exact results can't be known here, but their spots can be judged by the same rules as this
    /// chunk's own - on the strip of ground around the chunk its data covers - so the guess is rarely wrong. (Relationships
    /// and Min Spacing don't rely on it: they respect every possible spot.)
    /// </summary>
    /// <param name="spots">The type's spots next door that passed its rules.</param>
    /// <param name="rim">This chunk's possible spots near its border: what the neighbours see of it.</param>
    private static void ExpectNextDoor(ChunkState state, PlacementType type, List<Candidate> spots, SpatialHash rim)
    {
        if (spots.Count == 0)
            return;
        var all = new SpatialHash();
        foreach (Candidate c in spots)
            all.Add(new Entry { X = c.X, Z = c.Z, Type = type.Index, Priority = c.Priority });
        foreach (Candidate c in spots)
            if (!all.Outranks(c, type.HardSpacing) && !rim.Outranks(c, type.HardSpacing))
                AddBody(state, type, c, c.Judged);
    }
}
