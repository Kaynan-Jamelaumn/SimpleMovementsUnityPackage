#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // FINAL VERIFY, LENS 3 (item and currency duplication or loss). The existing chaos simulation (PersistenceChaosTests) is reused with seed ranges that the shipped suites never run:
    // the shipped sweeps start at seed 100 (memory), 1..5 (named cases) and 1..12; these start far away, so a seed-dependent defect that the default seeds missed can show up.
    // SM_L3_FIRST / SM_L3_COUNT / SM_L3_STEPS widen or move a run (defaults: a quick pass).

    internal static class L3Env
    {
        public static int First(int fallback) => int.TryParse(Environment.GetEnvironmentVariable("SM_L3_FIRST"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        public static int Count(int fallback) => int.TryParse(Environment.GetEnvironmentVariable("SM_L3_COUNT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0 ? v : fallback;
        public static int Steps(int fallback) => int.TryParse(Environment.GetEnvironmentVariable("SM_L3_STEPS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 0 ? v : fallback;
    }

    public class Verify_L3WideMemoryChaos : ChaosTests
    {
        protected override ICharacterDatabase CreateDatabase() => LocalFileDatabase.OpenInMemory();

        [Test]
        public void Verify_NoItemIsDuplicatedOrLost_WideSeedsMemory()
        {
            int first = L3Env.First(700_000), count = L3Env.Count(400);
            TestContext.WriteLine($"memory chaos: seeds {first}..{first + count - 1}, {L3Env.Steps(1500)} steps each");
            RunSeeds(first, count, L3Env.Steps(1500));
        }
    }

    public class Verify_L3WideLocalFileChaos : ChaosTests
    {
        private string folder;

        protected override int Steps => L3Env.Steps(1200);

        protected override ICharacterDatabase CreateDatabase()
        {
            folder = Path.Combine(Path.GetTempPath(), "sm-l3chaos-" + Guid.NewGuid().ToString("N"));
            return LocalFileDatabase.Open(folder, new LocalFileOptions { FlushToDisk = false, CompactAtBytes = 64 * 1024 });
        }

        protected override void Cleanup()
        {
            try { if (folder != null && Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }

        [Test]
        public void Verify_NoItemIsDuplicatedOrLost_WideSeedsLocalFile()
        {
            int first = L3Env.First(800_000), count = L3Env.Count(60);
            TestContext.WriteLine($"local-file chaos: seeds {first}..{first + count - 1}, {Steps} steps each");
            RunSeeds(first, count, Steps);
        }
    }

    public class Verify_L3WidePostgresChaos : ChaosTests
    {
        protected override int Steps => L3Env.Steps(700);

        protected override ICharacterDatabase CreateDatabase()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to run the PostgreSQL tests.");
            SqlCharacterDatabase.DropAll(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection });
            return new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection });
        }

        [Test]
        public void Verify_NoItemIsDuplicatedOrLost_WideSeedsPostgres()
        {
            int first = L3Env.First(900_000), count = L3Env.Count(12);
            TestContext.WriteLine($"postgres chaos: seeds {first}..{first + count - 1}, {Steps} steps each");
            RunSeeds(first, count, Steps);
        }
    }
}
#endif
