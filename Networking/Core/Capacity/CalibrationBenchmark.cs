using System;
using System.Diagnostics;

namespace GameNet.Capacity
{
    /// <summary>
    /// A fixed, deterministic CPU workload timed on a <see cref="Stopwatch"/>. It exists so that two load reports can be put side by side ("the machine that measured this report ran the same fixed loop in X ms, this one in Y ms").
    /// THE ONLY CLAIM it supports is exactly that sentence about this one loop on this one machine at this moment: it is not a benchmark of the game, not a score, not a prediction of any capacity, and a noisy machine gives a noisy number
    /// (that is why <see cref="Run()"/> reports the median of several repetitions after a warm-up, and the validator also demands a quiet machine).
    /// The loop mixes 64-bit integer arithmetic, floating-point arithmetic and strided reads of a 256 KiB table, and consumes its result, so a compiler cannot remove it.
    /// </summary>
    public static class CalibrationBenchmark
    {
        /// <summary>Iterations of the fixed loop in one timed repetition. Part of the definition of the loop: changing it makes old and new calibration numbers incomparable.</summary>
        public const int FixedIterations = 6_000_000;

        /// <summary>Timed repetitions of <see cref="Run()"/> (the median is returned) after one untimed warm-up of a tenth of the size.</summary>
        public const int Repetitions = 5;

        /// <summary>The smallest time <see cref="Run(int,int)"/> ever returns (every repetition is floored at it): a calibration below it cannot have come from this benchmark.</summary>
        public const double FloorMilliseconds = 1e-6;

        private const int TableSize = 65_536; // 65 536 ints = 256 KiB

        /// <summary>Runs the fixed loop and returns the median time of <see cref="Repetitions"/> repetitions in milliseconds (always &gt; 0 and finite).</summary>
        public static double Run() => Run(FixedIterations, Repetitions);

        /// <summary>A smaller or larger version (tests, slow machines). The result is only comparable with another run of the SAME iteration count.</summary>
        public static double Run(int iterations, int repetitions)
        {
            if (iterations < 1)
                iterations = 1;
            if (repetitions < 1)
                repetitions = 1;
            if (repetitions > 101)
                repetitions = 101;
            Work(Math.Max(1, iterations / 10)); // warm-up (JIT, caches)
            var times = new double[repetitions];
            for (int i = 0; i < repetitions; i++)
            {
                long t0 = Stopwatch.GetTimestamp();
                Work(iterations);
                long t1 = Stopwatch.GetTimestamp();
                times[i] = Math.Max(FloorMilliseconds, (t1 - t0) * 1000.0 / Stopwatch.Frequency);
            }
            Array.Sort(times);
            return times[repetitions / 2];
        }

        /// <summary>The value the fixed loop computes for <paramref name="iterations"/> iterations. It depends only on the iteration count (a test pins it, so a change of the loop cannot go unnoticed).</summary>
        public static ulong Checksum(int iterations) => Work(iterations);

        private static ulong sink; // written once per run so the work is observable

        private static ulong Work(int iterations)
        {
            var table = new int[TableSize];
            ulong x = 0x9E3779B97F4A7C15UL;
            for (int i = 0; i < TableSize; i++)
            {
                x = x * 6364136223846793005UL + 1442695040888963407UL;
                table[i] = (int)(x >> 33);
            }
            double f = 1.0;
            ulong acc = 0;
            int idx = 0;
            for (int i = 0; i < iterations; i++)
            {
                x = x * 6364136223846793005UL + 1442695040888963407UL;
                x ^= x >> 29;
                idx = (idx + 4099 + (int)(x & 63)) & (TableSize - 1);
                acc += (ulong)table[idx] ^ x;
                f = f * 1.0000001 + 0.0000003;
                if (f > 1000.0)
                    f -= 999.0;
            }
            acc ^= (ulong)(long)(f * 1000.0);
            sink = acc;
            return acc;
        }
    }
}
