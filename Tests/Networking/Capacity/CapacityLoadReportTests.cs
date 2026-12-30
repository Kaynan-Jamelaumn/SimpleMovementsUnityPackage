#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Capacity;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class CapacityLoadReportTests
    {
        private static string ValidJson() => LoadReportJson.Write(CapacityKit.Report());

        private static void AssertRefused(string text, string mustContain = null)
        {
            LoadReportReadResult r = LoadReportJson.Read(text);
            Assert.IsFalse(r.Ok, "should be refused");
            Assert.IsNull(r.Report);
            Assert.IsNotEmpty(r.Errors);
            if (mustContain != null)
                StringAssert.Contains(mustContain, string.Join("\n", r.Errors));
        }

        [Test]
        public void AReportRoundTrips_AndTheJsonIsCanonical()
        {
            LoadReport rep = CapacityKit.Report();
            string json = LoadReportJson.Write(rep);
            LoadReportReadResult r = LoadReportJson.Read(json);
            Assert.IsTrue(r.Ok, string.Join("\n", r.Errors));
            Assert.IsEmpty(r.Warnings);
            Assert.AreEqual(json, LoadReportJson.Write(r.Report), "write(read(write(x))) must equal write(x)");
            Assert.AreEqual(rep.ReportId, r.Report.ReportId);
            Assert.AreEqual(4, r.Report.Runs.Count);
            Assert.AreEqual(CapacityKit.Class, r.Report.Environment.MachineClass);
            Assert.AreEqual(LoadVerdictOutcome.NoData, r.Report.Runs[0].Verdicts[1].Outcome);
            Assert.IsTrue(double.IsNaN(r.Report.Runs[0].Verdicts[1].Observed));
            Assert.AreEqual(rep.ComputeDigest(), r.Report.ComputeDigest());
            Assert.IsEmpty(LoadReportValidator.Validate(r.Report, CapacityKit.Build, CapacityKit.Dedicated));
        }

        [Test]
        public void TheDigestChangesWithAnyNumber()
        {
            LoadReport a = CapacityKit.Report();
            LoadReport b = CapacityKit.Report();
            Assert.AreEqual(a.ComputeDigest(), b.ComputeDigest());
            Assert.AreEqual(64, a.ComputeDigest().Length);
            b.Runs[2].Tick.P99Ms += 0.001;
            Assert.AreNotEqual(a.ComputeDigest(), b.ComputeDigest());
        }

        [Test]
        public void NumbersAreWrittenInTheInvariantCulture()
        {
            var old = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                LoadReport rep = CapacityKit.Report();
                rep.CalibrationMs = 123.456;
                string json = LoadReportJson.Write(rep);
                StringAssert.Contains("\"calibrationMs\":123.456", json);
                Assert.IsTrue(LoadReportJson.Read(json).Ok);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = old;
            }
        }

        [Test]
        public void ANonFiniteModelNumberIsWrittenAsNull_AndTheReaderRefusesIt()
        {
            foreach (double bad in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
            {
                LoadReport rep = CapacityKit.Report();
                rep.Runs[0].Tick.P99Ms = bad;
                string json = LoadReportJson.Write(rep);
                StringAssert.Contains("\"p99Ms\":null", json);
                AssertRefused(json, "runs[0].tick.p99Ms");
                Assert.IsNotEmpty(LoadReportValidator.Validate(rep, CapacityKit.Build, CapacityKit.Dedicated), "the validator refuses the model too");
            }
        }

        [Test]
        public void NaNAndInfinityLiteralsAndOverflowingNumbersAreRefused()
        {
            string valid = ValidJson();
            foreach (string literal in new[] { "NaN", "Infinity", "-Infinity", "1e999", "-1e999", "1e400" })
                AssertRefused(valid.Replace("\"calibrationMs\":120", "\"calibrationMs\":" + literal));
        }

        [Test]
        public void DuplicateMembersAreRefused()
        {
            string valid = ValidJson();
            AssertRefused(valid.Replace("\"calibrationMs\":120,", "\"calibrationMs\":120,\"calibrationMs\":1,"), "Duplicate member");
            AssertRefused(valid.Replace("\"buildId\":", "\"reportId\":\"other\",\"buildId\":"), "Duplicate member");
        }

        [Test]
        public void WrongTypesAreRefusedWithThePathAndThePlace()
        {
            string valid = ValidJson();
            AssertRefused(valid.Replace("\"calibrationMs\":120", "\"calibrationMs\":\"120\""), "calibrationMs");
            AssertRefused(valid.Replace("\"reportId\":\"rep-1\"", "\"reportId\":5"), "reportId");
            AssertRefused(valid.Replace("\"developmentBuild\":false", "\"developmentBuild\":\"no\""), "environment.developmentBuild");
            AssertRefused(valid.Replace("\"runs\":[", "\"runs\":{\"x\":["), "");
            AssertRefused(valid.Replace("\"environment\":{", "\"environment\":[{"), "");
            AssertRefused(valid.Replace("\"logicalCores\":8", "\"logicalCores\":8.5"), "whole number");
            AssertRefused(valid.Replace("\"logicalCores\":8", "\"logicalCores\":-1"), "out of range");
            AssertRefused(valid.Replace("\"logicalCores\":8", "\"logicalCores\":1e12"), "out of range");
            AssertRefused(valid.Replace("\"bound\":\"lower\"", "\"bound\":\"exact\""), "lower");
            AssertRefused(valid.Replace("\"unit\":\"players\"", "\"unit\":\"gpus\""), "unknown unit");
            AssertRefused(valid.Replace("\"outcome\":\"pass\"", "\"outcome\":\"ok\""), "pass");
            AssertRefused(valid.Replace("\"failures\":[]", "\"failures\":[1]"), "failures[0]");
            AssertRefused("[]", "expected an object");
            AssertRefused("42", "expected an object");
            AssertRefused("null", "expected an object");
            AssertRefused("", "");
            AssertRefused(null, "no text");
            AssertRefused("{", "JSON");
            string precise = string.Join("\n", LoadReportJson.Read(valid.Replace("\"calibrationMs\":120", "\"calibrationMs\":\"120\"")).Errors);
            StringAssert.Contains("line 1, column", precise);
        }

        [Test]
        public void MissingMembersAreNamed()
        {
            string valid = ValidJson();
            AssertRefused(valid.Replace("\"calibrationMs\":120,", ""), "calibrationMs (line");
            StringAssert.EndsWith("): missing", LoadReportJson.Read(valid.Replace("\"calibrationMs\":120,", "")).Errors[0]);
            AssertRefused(valid.Replace("\"claims\":[", "\"claimz\":["), "claims (line");
            AssertRefused("{}", "missing");
        }

        [Test]
        public void UnknownMembersAreWarningsNotErrors()
        {
            LoadReportReadResult r = LoadReportJson.Read(ValidJson().Replace("\"schema\":1,", "\"schema\":1,\"extra\":true,"));
            Assert.IsTrue(r.Ok);
            Assert.AreEqual(1, r.Warnings.Count);
            StringAssert.Contains("extra", r.Warnings[0]);
        }

        [Test]
        public void ControlCharactersAndOverlongStringsAreRefused()
        {
            string valid = ValidJson();
            AssertRefused(valid.Replace("\"os\":\"TestOS 1.0\"", "\"os\":\"a\\u0007b\""), "control character");
            AssertRefused(valid.Replace("\"os\":\"TestOS 1.0\"", "\"os\":\"" + new string('x', 201) + "\""), "too long");
            AssertRefused(valid.Replace("\"reportId\":\"rep-1\"", "\"reportId\":\"has space \""), "printable ASCII");
            AssertRefused(valid.Replace("\"reportId\":\"rep-1\"", "\"reportId\":\"caf\\u00e9\""), "printable ASCII");
        }

        [Test]
        public void DeepNestingIsRefusedNotARecursionCrash()
        {
            string deep = new string('[', 5000) + new string(']', 5000);
            AssertRefused(deep, "Nested");
            string deepObj = string.Concat(Enumerable.Repeat("{\"a\":", 3000)) + "1" + new string('}', 3000);
            AssertRefused(deepObj, "Nested");
        }

        [Test]
        public void ATenMegabyteTextIsRefusedWithoutBeingParsed()
        {
            string huge = "{\"x\":\"" + new string('a', 10 * 1024 * 1024) + "\"}";
            var sw = Stopwatch.StartNew();
            LoadReportReadResult r = LoadReportJson.Read(huge);
            sw.Stop();
            Assert.IsFalse(r.Ok);
            StringAssert.Contains("more than the limit", r.Errors[0]);
            Assert.Less(sw.ElapsedMilliseconds, 1000, "refusal must be immediate");
        }

        [Test]
        public void ATenMegabyteFileIsRefusedWithoutBeingRead()
        {
            string path = Path.Combine(Path.GetTempPath(), "cap_report_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                using (FileStream fs = File.Create(path))
                {
                    var chunk = new byte[1 << 20];
                    for (int i = 0; i < chunk.Length; i++)
                        chunk[i] = (byte)'a';
                    for (int i = 0; i < 10; i++)
                        fs.Write(chunk, 0, chunk.Length);
                }
                long before = GC.GetTotalMemory(true);
                LoadReportReadResult r = LoadReportJson.ReadFile(path);
                long after = GC.GetTotalMemory(false);
                Assert.IsFalse(r.Ok);
                StringAssert.Contains("refused without reading it", r.Errors[0]);
                Assert.Less(after - before, 4 * 1024 * 1024, "a refused file must not be loaded into memory");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void AFileOnDiskIsReadBack_AndAMissingFileIsAnErrorNotAnException()
        {
            string path = Path.Combine(Path.GetTempPath(), "cap_report_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, ValidJson());
                Assert.IsTrue(LoadReportJson.ReadFile(path).Ok);
                LoadReportReadResult missing = LoadReportJson.ReadFile(path + ".nope");
                Assert.IsFalse(missing.Ok);
                StringAssert.Contains("not found", missing.Errors[0]);
                Assert.IsFalse(LoadReportJson.ReadFile(null).Ok);
                Assert.IsFalse(LoadReportJson.ReadFile(Path.GetTempPath()).Ok, "a directory is not a report");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void TooManyRunsOrItemsAreRefused()
        {
            LoadReport rep = CapacityKit.Report();
            for (int i = 0; i < LoadReport.MaxRuns; i++)
                rep.Runs.Add(CapacityKit.Run("mixed", 20, 10));
            AssertRefused(LoadReportJson.Write(rep), "too many items");
            Assert.IsTrue(LoadReportValidator.Validate(rep, CapacityKit.Build, CapacityKit.Dedicated).Any(x => x.Contains("more than")), "the validator refuses the model too");
            LoadReport rep2 = CapacityKit.Report();
            for (int i = 0; i < LoadReport.MaxFailuresPerRun + 1; i++)
                rep2.Runs[0].Failures.Add("x");
            AssertRefused(LoadReportJson.Write(rep2), "failures");
        }

        [Test]
        public void ALargeButLegalReportStaysWithinTheLimits()
        {
            LoadReport rep = CapacityKit.Report();
            while (rep.Runs.Count < LoadReport.MaxRuns)
                rep.Runs.Add(CapacityKit.Run("other", 5 + rep.Runs.Count, 10));
            foreach (LoadRun r in rep.Runs)
            {
                while (r.Operations.Count < LoadReport.MaxOperationsPerRun)
                    r.Operations.Add(new OperationStats { Name = "op" + r.Operations.Count, Count = 5, CpuMsPerOp = 0.1, P50Ms = 1, P95Ms = 2, P99Ms = 3 });
                while (r.Verdicts.Count < LoadReport.MaxVerdictsPerRun)
                    r.Verdicts.Add(new LoadSloVerdict("obj" + r.Verdicts.Count, LoadVerdictOutcome.Pass, 1));
            }
            string json = LoadReportJson.Write(rep);
            Assert.Less(json.Length, GameNet.Telemetry.MiniJson.MaxChars, "the biggest legal report must fit the parser's limit");
            Assert.IsTrue(LoadReportJson.Read(json).Ok, string.Join("\n", LoadReportJson.Read(json).Errors));
        }

        [Test]
        public void Fuzz_NoMutationOfAValidReportEverThrows_AndEveryAcceptedOneRoundTrips()
        {
            string valid = ValidJson();
            var rnd = new Random(20260801);
            int accepted = 0;
            const string junk = "{}[]\",:0123456789-+.eE tfnul\\u";
            for (int i = 0; i < 3000; i++)
            {
                var sb = new StringBuilder(valid);
                int edits = 1 + rnd.Next(4);
                for (int e = 0; e < edits; e++)
                {
                    int pos = rnd.Next(sb.Length);
                    switch (rnd.Next(4))
                    {
                        case 0: sb[pos] = junk[rnd.Next(junk.Length)]; break;
                        case 1: sb.Remove(pos, Math.Min(rnd.Next(1, 20), sb.Length - pos)); break;
                        case 2: sb.Insert(pos, junk[rnd.Next(junk.Length)]); break;
                        default: sb.Length = pos; break;
                    }
                    if (sb.Length == 0)
                        sb.Append('{');
                }
                string text = sb.ToString();
                LoadReportReadResult r = null;
                Assert.DoesNotThrow(() => r = LoadReportJson.Read(text), text);
                Assert.IsFalse(r.Ok && r.Errors.Count > 0);
                if (r.Ok)
                {
                    accepted++;
                    Assert.IsTrue(LoadReportJson.Read(LoadReportJson.Write(r.Report)).Ok);
                    Assert.DoesNotThrow(() => LoadReportValidator.Validate(r.Report, CapacityKit.Build, CapacityKit.Dedicated));
                }
            }
            TestContext.Out.WriteLine("accepted mutations: " + accepted + " of 3000");
        }

        [Test]
        public void Fuzz_RandomTextNeverThrows()
        {
            var rnd = new Random(7);
            for (int i = 0; i < 2000; i++)
            {
                var chars = new char[rnd.Next(0, 300)];
                for (int k = 0; k < chars.Length; k++)
                    chars[k] = (char)rnd.Next(0, 0x2100);
                string text = new string(chars);
                Assert.DoesNotThrow(() => LoadReportJson.Read(text));
            }
        }

        [Test]
        public void TheSummaryOfAReportIsSealedAndRoundTripsThroughItsDigest()
        {
            LoadReportSummary s = LoadReportSummary.From(CapacityKit.Report());
            Assert.IsTrue(s.DigestMatches());
            Assert.AreEqual(1, s.Claims.Count);
            Assert.AreEqual(3, s.Claims[0].HeadlineRuns);
            Assert.IsTrue(s.Claims[0].KneeEvidence);
            Assert.Greater(s.Claims[0].HeadlineCv, 0);
            Assert.Less(s.Claims[0].HeadlineCv, 0.15);
            s.CalibrationMs += 1;
            Assert.IsFalse(s.DigestMatches());
        }
    }
}
#endif
