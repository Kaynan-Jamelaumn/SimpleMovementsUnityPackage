#if SM_LOADTEST && (UNITY_INCLUDE_TESTS || UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Capacity;
using GameNet.LoadTest;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class LoadTestOptionsTests
    {
        private static LoadTestOptions P(params string[] args) => LoadTestOptions.Parse(args, 0);

        [Test]
        public void WithoutTheFlagNothingIsRequested()
        {
            LoadTestOptions o = P("-batchmode", "-server", "-port", "7770", "-bots", "10");
            Assert.IsFalse(o.Requested, "no -loadtest: the kit must not start");
        }

        [Test]
        public void TheDocumentedCommandLineIsParsed()
        {
            LoadTestOptions o = P("-loadtest", "combat", "-bots", "40", "-ramp", "5.5", "-duration", "90", "-runs", "4", "-out", "r.json", "-slo", "my slo.json", "-machineclass", "8core-32gb", "-seed", "7", "-loadavg", "0.25", "-container", "no", "-botradius", "12");
            Assert.IsTrue(o.IsValid, string.Join("; ", o.Problems));
            Assert.IsTrue(o.Requested);
            Assert.AreEqual(LoadProfile.Combat, o.Profile);
            Assert.AreEqual(40, o.Bots);
            Assert.AreEqual(5.5, o.RampSeconds, 1e-9);
            Assert.AreEqual(90, o.DurationSeconds, 1e-9);
            Assert.AreEqual(4, o.Runs);
            Assert.AreEqual("r.json", o.OutPath);
            Assert.AreEqual("my slo.json", o.SloPath);
            Assert.AreEqual("8core-32gb", o.MachineClass);
            Assert.AreEqual(7, o.Seed);
            Assert.AreEqual(0.25, o.LoadAverage.Value, 1e-9);
            Assert.IsFalse(o.Container.Value);
            Assert.AreEqual(12, o.BotRadius, 1e-9);
        }

        [Test]
        public void TheEqualsFormAndAnyCaseWork()
        {
            LoadTestOptions o = P("-LoadTest=Dungeon", "--bots=8", "-OUT=x.json");
            Assert.IsTrue(o.IsValid, string.Join("; ", o.Problems));
            Assert.AreEqual(LoadProfile.Dungeon, o.Profile);
            Assert.AreEqual(8, o.Bots);
            Assert.AreEqual("x.json", o.OutPath);
        }

        [Test]
        public void TheDefaultsAreTheStageOnePlaceholderAndPolicyNumbers()
        {
            LoadTestOptions o = P("-loadtest");
            Assert.IsTrue(o.IsValid);
            Assert.AreEqual(LoadProfile.Mixed, o.Profile);
            Assert.AreEqual((int)CapacityPlaceholders.MaxPlayersPerNode, o.Bots, "the default load to TEST is the placeholder, which is not a measurement");
            Assert.AreEqual(3, o.Runs);
            Assert.GreaterOrEqual(o.DurationSeconds, LoadReportValidator.MinRunDurationSeconds, "the default run must be long enough for the validator");
        }

        [Test]
        public void ALoadtestFlagFollowedByAnotherFlagKeepsTheDefaultProfile()
        {
            LoadTestOptions o = P("-loadtest", "-bots", "5");
            Assert.AreEqual(LoadProfile.Mixed, o.Profile);
            Assert.AreEqual(5, o.Bots);
        }

        [Test]
        public void TheGamesOwnArgumentsAndTheirValuesAreIgnored()
        {
            LoadTestOptions o = P("-server", "-port", "7770", "-maxplayers", "64", "-name", "Bob", "-loadtest", "movement", "-logFile", "x.log", "-bots", "3");
            Assert.IsTrue(o.IsValid, string.Join("; ", o.Problems));
            Assert.AreEqual(3, o.Bots);
            Assert.AreEqual(LoadProfile.Movement, o.Profile);
        }

        [TestCase("-bots", "0")]
        [TestCase("-bots", "abc")]
        [TestCase("-bots", "2001")]
        [TestCase("-bots", "1.5")]
        [TestCase("-ramp", "-3")]
        [TestCase("-ramp", "NaN")]
        [TestCase("-ramp", "99999")]
        [TestCase("-duration", "0")]
        [TestCase("-duration", "Infinity")]
        [TestCase("-runs", "0")]
        [TestCase("-runs", "13")]
        [TestCase("-seed", "x")]
        [TestCase("-botradius", "1")]
        [TestCase("-loadavg", "-1")]
        [TestCase("-container", "maybe")]
        public void ABadValueIsAProblemNeverASilentDefault(string flag, string value)
        {
            LoadTestOptions o = P("-loadtest", flag, value);
            Assert.IsFalse(o.IsValid, flag + " " + value + " must be refused");
            Assert.IsTrue(o.Problems.Any(p => p.StartsWith(flag, StringComparison.Ordinal)), string.Join("; ", o.Problems));
        }

        [Test]
        public void AMissingValueIsAProblem()
        {
            LoadTestOptions o = P("-loadtest", "-bots");
            Assert.IsFalse(o.IsValid);
            o = P("-loadtest", "-out");
            Assert.IsFalse(o.IsValid);
            o = P("-loadtest", "-machineclass");
            Assert.IsFalse(o.IsValid);
        }

        [Test]
        public void AnUnknownProfileIsAProblem()
        {
            LoadTestOptions o = P("-loadtest", "stress");
            Assert.IsFalse(o.IsValid);
            StringAssert.Contains("unknown profile", o.Problems[0]);
        }

        [Test]
        public void PathsAndLabelsAreChecked()
        {
            Assert.IsFalse(P("-loadtest", "-out", "a\u0001b").IsValid);
            Assert.IsFalse(P("-loadtest", "-out", new string('x', LoadTestOptions.MaxPathChars + 1)).IsValid);
            Assert.IsFalse(P("-loadtest", "-machineclass", "has space ").IsValid, "a label has no leading or trailing space");
            Assert.IsFalse(P("-loadtest", "-machineclass", new string('x', 65)).IsValid);
            Assert.IsFalse(P("-loadtest", "-machineclass", "café").IsValid, "labels are printable ASCII");
        }

        [Test]
        public void ASmokeTestIsAllowedButWarnsThatItsReportWillBeRefused()
        {
            LoadTestOptions o = P("-loadtest", "-duration", "10", "-runs", "1");
            Assert.IsTrue(o.IsValid);
            Assert.IsTrue(o.Warnings.Any(w => w.Contains("-duration")), string.Join("; ", o.Warnings));
            Assert.IsTrue(o.Warnings.Any(w => w.Contains("-runs")));
            Assert.IsTrue(o.Warnings.Any(w => w.Contains("-machineclass")), "no machine class: the report would be refused");
        }

        [Test]
        public void NullAndNonsenseNeverThrow()
        {
            Assert.IsFalse(LoadTestOptions.Parse(null).Requested);
            var rng = new Random(20240607);
            string[] pool = { "-loadtest", "-bots", "-ramp", "-out", "-seed", "-", "--", "=", "-bots=", "-bots=-5", "9", "x", "", null, "-container", "yes", "-slo", "\u0000", "-runs", "1e3", "-loadavg", "0x10" };
            for (int i = 0; i < 3000; i++)
            {
                var args = new List<string>();
                int n = rng.Next(0, 9);
                for (int k = 0; k < n; k++)
                    args.Add(pool[rng.Next(pool.Length)]);
                LoadTestOptions o = LoadTestOptions.Parse(args, rng.Next(-2, 3));
                Assert.IsTrue(o.Bots >= 1 && o.Bots <= LoadTestOptions.MaxBots, "bots stay in range whatever is parsed");
                Assert.IsTrue(o.DurationSeconds > 0 && o.RampSeconds >= 0 && o.Runs >= 1 && o.Runs <= LoadTestOptions.MaxRuns);
            }
        }

        [Test]
        public void TheProfilesHaveStableReportIdsAndUnits()
        {
            Assert.AreEqual("bots-movement", LoadProfiles.ReportId(LoadProfile.Movement));
            Assert.AreEqual("bots-mixed", LoadProfiles.ReportId(LoadProfile.Mixed));
            Assert.AreEqual(CapacityUnit.Runs, LoadProfiles.UnitOf(LoadProfile.Dungeon));
            Assert.AreEqual(CapacityUnit.Players, LoadProfiles.UnitOf(LoadProfile.Combat));
            foreach (LoadProfile p in Enum.GetValues(typeof(LoadProfile)))
            {
                Assert.IsTrue(LoadProfiles.TryParse(LoadProfiles.Text(p), out LoadProfile back));
                Assert.AreEqual(p, back);
                Assert.LessOrEqual(LoadProfiles.ReportId(p).Length, LoadReport.MaxIdChars);
            }
        }

        [Test]
        public void TheBuildIdRule()
        {
            Assert.AreEqual("rel-1", LoadTestBuildId.Resolve("rel-1", "9.9"));
            Assert.AreEqual("v9.9", LoadTestBuildId.Resolve(null, "9.9"));
            Assert.AreEqual("v9.9", LoadTestBuildId.Resolve("  ", "9.9"));
            Assert.AreEqual("unversioned", LoadTestBuildId.Resolve("", null));
            Assert.AreEqual("a_b_c", LoadTestBuildId.Sanitize("a b/c"));
            Assert.LessOrEqual(LoadTestBuildId.Resolve(null, new string('1', 200)).Length, LoadTestBuildId.MaxChars);
        }
    }
}
#endif
