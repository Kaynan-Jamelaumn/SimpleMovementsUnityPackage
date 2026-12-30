using System;
using System.Collections.Generic;

/// <summary>
/// The current of a river that was made by filling a hole: how fast and where to the water runs at every place of a
/// <see cref="WaterShape"/>. It enters at one end and leaves at the other, follows the bends, runs around islands, is quicker where
/// the river is narrow and slow at the banks. Only for the picture: characters are not carried along.
/// </summary>
public static class WaterCurrent
{
    /// <summary>Deeper than this makes no difference to the current (m).</summary>
    private const float DeepEnough = 3f;
    private const int Rounds = 300;
    /// <summary>How far every round goes past the plain mean: the fastest for shapes of about <see cref="Points"/> points.</summary>
    private const double Step = 1.93;
    /// <summary>A current is soft: about so many points are enough to work it out, whatever the size of the water.</summary>
    private const int Points = 6000;

    /// <summary>
    /// The way of the current at every grid point: x and z in turns, on average as long as 1; 0 on dry points.
    /// </summary>
    /// <param name="direction">Where it runs to, in degrees: 0 = along +x, 90 = along +z. In a long, narrow shape the water
    /// always runs from one end to the other, and this only says from which: a rough direction will do.</param>
    public static float[] Follow(WaterShape shape, float direction)
    {
        int width = shape.Width, length = shape.Length, wet = 0;
        for (int z = 0; z < length; z++)
            for (int x = 0; x < width; x++)
                if (shape.DepthOf(x, z) > 0f)
                    wet++;
        // On every 2nd, 3rd ... point only, unless the water is so narrow somewhere that it would be cut in two.
        float[] rough = null;
        int step = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(wet / (double)Points)));
        for (; rough == null; step--)
            rough = Follow(shape, step, direction, step > 1);
        step++;

        // Back to all points. Banks slow the water down.
        int across = (width - 1) / step + 1, down = (length - 1) / step + 1;
        float[] shore = shape.ShoreDistances();
        var flow = new float[width * length * 2];
        double total = 0.0;
        for (int z = 0; z < length; z++)
            for (int x = 0; x < width; x++)
            {
                if (shape.DepthOf(x, z) <= 0f)
                    continue;
                float vx = 0f, vz = 0f, all = 0f;
                for (int oz = -1; oz <= 2; oz++)
                    for (int ox = -1; ox <= 2; ox++)
                    {
                        int cx = x / step + ox, cz = z / step + oz;
                        if (cx < 0 || cz < 0 || cx >= across || cz >= down || shape.DepthOf(cx * step, cz * step) <= 0f)
                            continue;
                        float ax = Math.Abs(cx - x / (float)step), az = Math.Abs(cz - z / (float)step);
                        float near = Math.Max(0f, 1f - ax) * Math.Max(0f, 1f - az) + 1e-4f / (1f + ax * ax + az * az); // the second part: where all close ones are land
                        vx += rough[(cz * across + cx) * 2] * near;
                        vz += rough[(cz * across + cx) * 2 + 1] * near;
                        all += near;
                    }
                if (all <= 0f)
                    continue;
                int i = z * width + x;
                flow[i * 2] = vx / all;
                flow[i * 2 + 1] = vz / all;
                total += Math.Sqrt(flow[i * 2] * flow[i * 2] + flow[i * 2 + 1] * flow[i * 2 + 1]);
            }
        float scale = total > 0.0 ? (float)(wet / total) : 0f;
        for (int i = 0; i < width * length; i++)
        {
            float vx = flow[i * 2] * scale, vz = flow[i * 2 + 1] * scale, speed = (float)Math.Sqrt(vx * vx + vz * vz);
            float s = Math.Min(1f, shore[i] / 1.5f) * 0.65f + 0.35f;
            if (speed > 2.2f)
                s *= 2.2f / speed;
            flow[i * 2] = vx * s;
            flow[i * 2 + 1] = vz * s;
        }
        return flow;
    }

    // The same on every so many-th point. Null when the water falls apart at that spacing.
    private static float[] Follow(WaterShape shape, int step, float direction, bool mustHold)
    {
        int width = (shape.Width - 1) / step + 1, length = (shape.Length - 1) / step + 1, n = width * length;
        var flow = new float[n * 2];
        var number = new int[n]; // 1 + place in the list of wet points
        var wet = new List<int>();
        for (int i = 0; i < n; i++)
            if (shape.DepthOf(i % width * step, i / width * step) > 0f)
            {
                wet.Add(i);
                number[i] = wet.Count;
            }
        int count = wet.Count;
        if (count < 9)
            return mustHold ? null : flow;

        // The four neighbours of every wet point (left, right, down, up; -1 = land) and how much water fits through to them.
        var next = new int[count * 4];
        var pass = new float[count * 4];
        var depth = new float[count];
        for (int k = 0; k < count; k++)
            depth[k] = Math.Max(0.1f, Math.Min(DeepEnough, shape.DepthOf(wet[k] % width * step, wet[k] / width * step)));
        for (int k = 0; k < count; k++)
        {
            int x = wet[k] % width, z = wet[k] / width;
            for (int side = 0; side < 4; side++)
            {
                int nx = x + (side == 0 ? -1 : side == 1 ? 1 : 0), nz = z + (side == 2 ? -1 : side == 3 ? 1 : 0);
                int other = nx < 0 || nz < 0 || nx >= width || nz >= length ? -1 : number[nz * width + nx] - 1;
                next[k * 4 + side] = other;
                pass[k * 4 + side] = other < 0 ? 0f : 0.5f * (depth[k] + depth[other]);
            }
        }

        // Where it comes from and where it goes.
        double angle = direction * Math.PI / 180.0;
        float dx = (float)Math.Cos(angle), dz = (float)Math.Sin(angle);
        int from = 0, to = 0;
        for (int k = 1; k < count; k++)
        {
            if (Along(k) < Along(from)) from = k;
            if (Along(k) > Along(to)) to = k;
        }
        int[] steps = Steps(next, count, new List<int> { to });
        if (mustHold)
        {
            int apart = 0;
            foreach (int s in steps)
                if (s < 0)
                    apart++;
            if (apart > count / 50)
                return null;
        }
        int far = Farthest(steps), end = Farthest(Steps(next, count, new List<int> { far }));
        float longest = Steps(next, count, new List<int> { far })[end];
        bool river = longest * longest > 7f * count; // much longer than wide
        if (river)
        {
            bool turned = Along(far) > Along(end);
            from = turned ? end : far;
            to = turned ? far : end;
        }
        int mouth = Math.Max(1, (int)(river ? 0.5f * count / longest : 0.12f * Math.Sqrt(count)));
        List<int> source = Around(from), drain = Around(to);

        // First guess: the narrower the water at some distance from the source, the quicker it has to run there.
        steps = Steps(next, count, source);
        int last = 0;
        foreach (int s in steps)
            last = Math.Max(last, s);
        var room = new double[last + 1];
        for (int k = 0; k < count; k++)
            if (steps[k] >= 0)
                room[steps[k]] += depth[k];
        var level = new double[last + 1];
        for (int s = 1; s <= last; s++)
            level[s] = level[s - 1] + 1.0 / Math.Max(0.1, room[s]);
        double highest = double.MaxValue;
        foreach (int k in drain)
            if (steps[k] >= 0)
                highest = Math.Min(highest, level[steps[k]]);
        if (highest <= 0.0 || highest == double.MaxValue)
            return flow; // everything is source: far too small
        var push = new double[count];
        var given = new bool[count];
        for (int k = 0; k < count; k++)
            push[k] = steps[k] < 0 ? 0.0 : Math.Min(1.0, level[steps[k]] / highest);
        foreach (int k in drain)
        {
            push[k] = 1.0;
            given[k] = true;
        }
        foreach (int k in source)
        {
            push[k] = 0.0;
            given[k] = true;
        }

        // Then evened out until as much water leaves every place as gets there (successive over-relaxation).
        for (int round = 0; round < Rounds; round++)
        {
            double most = 0.0;
            for (int k = 0; k < count; k++)
            {
                if (given[k])
                    continue;
                double sum = 0.0, all = 0.0;
                for (int side = k * 4; side < k * 4 + 4; side++)
                {
                    int other = next[side];
                    if (other < 0)
                        continue;
                    sum += pass[side] * push[other];
                    all += pass[side];
                }
                if (all <= 0.0)
                    continue;
                double change = Step * (sum / all - push[k]);
                push[k] += change;
                most = Math.Max(most, Math.Abs(change));
            }
            if (most < 1e-6)
                break;
        }

        // The current runs up that slope.
        var vx = new float[count];
        var vz = new float[count];
        for (int k = 0; k < count; k++)
        {
            vx[k] = (float)((Rise(k, 1) - Rise(k, 0)));
            vz[k] = (float)((Rise(k, 3) - Rise(k, 2)));
        }
        // Inside the two ends it runs as it does next to them.
        for (int round = 0; round < mouth * 3; round++)
            for (int k = 0; k < count; k++)
            {
                if (!given[k])
                    continue;
                float x = 0f, z = 0f;
                int all = 0;
                for (int side = k * 4; side < k * 4 + 4; side++)
                    if (next[side] >= 0)
                    {
                        x += vx[next[side]];
                        z += vz[next[side]];
                        all++;
                    }
                vx[k] = x / Math.Max(1, all);
                vz[k] = z / Math.Max(1, all);
            }
        Soften(vx, next, count);
        Soften(vz, next, count);
        for (int k = 0; k < count; k++)
        {
            flow[wet[k] * 2] = vx[k];
            flow[wet[k] * 2 + 1] = vz[k];
        }
        return flow;

        float Along(int k) => wet[k] % width * dx + wet[k] / width * dz;

        double Rise(int k, int side)
        {
            int other = next[k * 4 + side];
            return other < 0 ? 0.0 : push[other] - push[k];
        }

        List<int> Around(int middle)
        {
            int[] away = Steps(next, count, new List<int> { middle });
            var found = new List<int>();
            for (int k = 0; k < count; k++)
                if (away[k] >= 0 && away[k] <= mouth)
                    found.Add(k);
            return found;
        }
    }

    /// <summary>How many steps through the water every point is away from the nearest of the given ones (-1 = cannot be reached).</summary>
    private static int[] Steps(int[] next, int count, List<int> start)
    {
        var steps = new int[count];
        for (int k = 0; k < count; k++)
            steps[k] = -1;
        var line = new List<int>(count);
        foreach (int k in start)
        {
            steps[k] = 0;
            line.Add(k);
        }
        for (int i = 0; i < line.Count; i++)
            for (int side = line[i] * 4; side < line[i] * 4 + 4; side++)
            {
                int other = next[side];
                if (other < 0 || steps[other] >= 0)
                    continue;
                steps[other] = steps[line[i]] + 1;
                line.Add(other);
            }
        return steps;
    }

    private static int Farthest(int[] steps)
    {
        int best = 0;
        for (int k = 1; k < steps.Length; k++)
            if (steps[k] > steps[best])
                best = k;
        return best;
    }

    // The grid's corners at the bank do not show in the current then.
    private static void Soften(float[] v, int[] next, int count)
    {
        for (int round = 0; round < 3; round++)
        {
            var before = (float[])v.Clone();
            for (int k = 0; k < count; k++)
            {
                float sum = before[k] * 2f, all = 2f;
                for (int side = k * 4; side < k * 4 + 4; side++)
                    if (next[side] >= 0)
                    {
                        sum += before[next[side]];
                        all++;
                    }
                v[k] = sum / all;
            }
        }
    }
}
