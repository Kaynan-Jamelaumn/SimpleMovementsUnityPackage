#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Capacity;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class CapacityFileTests
    {
        private static CapacityFileLoadResult Load(string json, CapacityFileContext ctx = null) => CapacityFile.Parse(json, ctx ?? CapacityKit.Context());

        private static CapacityFileLoadResult AssertRefused(string json, string contains = null)
        {
            CapacityFileLoadResult r = Load(json);
            Assert.AreEqual(CapacityFileState.Refused, r.State, "expected the file to be refused; warnings: " + string.Join(" | ", r.Warnings));
            Assert.AreSame(CapacityFile.Empty, r.File, "a refused file contributes nothing");
            Assert.IsNotEmpty(r.Errors);
            if (contains != null)
                StringAssert.Contains(contains, string.Join(" | ", r.Errors));
            return r;
        }

        private static double Effective(CapacityFile f, double configured = 64) =>
            CapacityGovernor.Evaluate(CapacityKit.Class, new[] { new ConfiguredCapacity(CapacityUnit.Players, CapacityScope.Node, configured) }, f.Limits, 0.2).Effective(CapacityUnit.Players, CapacityScope.Node);

        // ------------------------------------------------------------------------------------------------ apply

        [Test]
        public void AValidReportBecomesALimitThatRaisesAboveThePlaceholder_ButOnlyLessTheMargin()
        {
            CapacityApplyResult r = CapacityFile.Empty.Apply(CapacityKit.Report(), CapacityKit.Context(), "2026-02-03T04:05:06Z", "first measurement");
            Assert.IsTrue(r.Ok, string.Join("; ", r.Reasons));
            CapacityFile f = r.File;
            Assert.AreEqual(1, f.Limits.Count);
            CapacityLimit l = f.Limits[0];
            Assert.AreEqual(CapacitySource.Report, l.Source);
            Assert.IsTrue(l.Validated);
            Assert.AreEqual("rep-1", l.ReportId);
            Assert.AreEqual(20, l.Value);
            Assert.AreEqual(CapacityKit.Class, l.Dimension.Class);
            Assert.AreEqual("2026-02-03T04:05:06Z", l.AppliedAtUtc);
            Assert.AreEqual(1, f.Reports.Count);
            Assert.AreEqual(16, Effective(CapacityFile.Empty), "before: the placeholder");
            Assert.AreEqual(16, Effective(f), "20 x 0.8 = 16: here the margin brings it back to the placeholder");
            Assert.AreEqual(16, Effective(f, 16));
            Assert.AreEqual(8, Effective(f, 8));
            CapacityFile bigger = CapacityKit.AppliedFile(CapacityKit.Report(value: 40));
            Assert.AreEqual(32, Effective(bigger), "40 x 0.8: above the placeholder, because a valid report supports it");
            Assert.AreEqual(20, Effective(bigger, 20));
        }

        [Test]
        public void AnInvalidReportChangesNothing_AndTheReasonsAreReturned()
        {
            CapacityFile start = CapacityKit.AppliedFile(CapacityKit.Report(value: 40));
            LoadReport bad = CapacityKit.Report("rep-2", value: 80);
            bad.GeneratorCpuShare = 0.95;
            CapacityApplyResult r = start.Apply(bad, CapacityKit.Context(), "x", "");
            Assert.IsFalse(r.Ok);
            Assert.AreSame(start, r.File);
            Assert.IsTrue(ReportReasons.Has(r.Reasons, ReportReasons.GeneratorCpu));
            Assert.AreEqual(32, Effective(r.File));
        }

        [Test]
        public void AReportOfAnotherClassOrBuildChangesNothing()
        {
            LoadReport otherClass = CapacityKit.Report("rep-2", value: 80);
            otherClass.Environment.MachineClass = "somebody-elses-machine";
            Assert.IsFalse(CapacityFile.Empty.Apply(otherClass, CapacityKit.Context(), "x", "").Ok);
            LoadReport otherBuild = CapacityKit.Report("rep-3", value: 80);
            otherBuild.BuildId = "old-build";
            Assert.IsFalse(CapacityFile.Empty.Apply(otherBuild, CapacityKit.Context(), "x", "").Ok);
            LoadReport container = CapacityKit.Report("rep-4", value: 80);
            container.Environment.ContainerOrVm = true;
            Assert.IsFalse(CapacityFile.Empty.Apply(container, CapacityKit.Context(), "x", "").Ok);
        }

        [Test]
        public void ARequiredKnownBoundRefusesALowerBoundReport()
        {
            var ctx = CapacityKit.Context(new ValidationOptions { RequiredBound = BoundKind.Known });
            Assert.IsFalse(CapacityFile.Empty.Apply(CapacityKit.Report(bound: BoundKind.Lower), ctx, "x", "").Ok);
            Assert.IsTrue(CapacityFile.Empty.Apply(CapacityKit.Report(bound: BoundKind.Known), ctx, "x", "").Ok);
        }

        [Test]
        public void ApplyingTheSameReportTwiceGivesTheSameFile_AndANewerReportSupersedes()
        {
            CapacityFile once = CapacityKit.AppliedFile();
            CapacityApplyResult twice = once.Apply(CapacityKit.Report(), CapacityKit.Context(), "2026-01-01T00:00:00Z", "test");
            Assert.IsTrue(twice.Ok);
            Assert.AreEqual(once.ToJson(), twice.File.ToJson());
            CapacityApplyResult newer = once.Apply(CapacityKit.Report("rep-2", value: 50), CapacityKit.Context(), "later", "");
            Assert.IsTrue(newer.Ok);
            Assert.AreEqual(1, newer.File.Limits.Count, "one limit per dimension and class");
            Assert.AreEqual(50, newer.File.Limits[0].Value);
            Assert.AreEqual("rep-2", newer.File.Limits[0].ReportId);
            Assert.AreEqual(1, newer.File.Reports.Count, "a summary that justifies nothing is dropped");
            CapacityApplyResult lower = newer.File.Apply(CapacityKit.Report("rep-3", value: 10), CapacityKit.Context(), "later", "");
            Assert.AreEqual(10, lower.File.Limits[0].Value, "re-measuring can move the limit down as well");
        }

        [Test]
        public void ClaimsForUnknownDimensionsAreIgnoredWithAWarning()
        {
            LoadReport r = CapacityKit.Report();
            foreach (LoadRun run in r.Runs)
            {
                run.Unit = CapacityUnit.Connections;
                run.Scope = CapacityScope.Hub;
            }
            r.Claims[0].Unit = CapacityUnit.Connections;
            r.Claims[0].Scope = CapacityScope.Hub;
            CapacityApplyResult res = CapacityFile.Empty.Apply(r, CapacityKit.Context(), "x", "");
            Assert.IsTrue(res.Ok, string.Join("; ", res.Reasons));
            Assert.AreEqual(0, res.File.Limits.Count);
            Assert.AreEqual(0, res.File.Reports.Count);
            Assert.AreEqual(1, res.Warnings.Count);
        }

        [Test]
        public void AnOperatorLimitLowersOnly_AndBadInputIsRefused()
        {
            CapacityFile f = CapacityKit.AppliedFile(CapacityKit.Report(value: 40));
            CapacityApplyResult r = f.WithOperatorLimit(CapacityKit.PlayersNode(), 10, "now", "cap for the weekend");
            Assert.IsTrue(r.Ok);
            Assert.AreEqual(10, Effective(r.File));
            Assert.AreEqual(5, Effective(r.File.WithOperatorLimit(CapacityKit.PlayersNode(), 5, "later", "").File), "an operator limit for the same dimension replaces the old one");
            CapacityApplyResult high = CapacityFile.Empty.WithOperatorLimit(CapacityKit.PlayersNode(), 500, "now", "");
            Assert.AreEqual(16, Effective(high.File), "an operator limit above the placeholder raises nothing");
            Assert.IsFalse(f.WithOperatorLimit(CapacityKit.PlayersNode(), double.NaN, "", "").Ok);
            Assert.IsFalse(f.WithOperatorLimit(CapacityKit.PlayersNode(), -1, "", "").Ok);
            Assert.IsFalse(f.WithOperatorLimit(CapacityKit.PlayersNode(), 1, "bad\ntext", "").Ok);
            Assert.IsFalse(f.WithOperatorLimit(CapacityKit.PlayersNode(), 1, "", new string('x', 201)).Ok);
            Assert.Throws<ArgumentNullException>(() => f.WithOperatorLimit(null, 1, "", ""));
        }

        [Test]
        public void RemovingAReportGoesBackToThePlaceholders()
        {
            CapacityFile f = CapacityKit.AppliedFile(CapacityKit.Report(value: 40));
            Assert.AreEqual(32, Effective(f));
            CapacityFile removed = f.RemoveReport("rep-1");
            Assert.AreEqual(0, removed.Limits.Count);
            Assert.AreEqual(0, removed.Reports.Count);
            Assert.AreEqual(16, Effective(removed));
            Assert.AreEqual(32, Effective(f.RemoveReport("nope")));
        }

        [Test]
        public void VerifyAgainstComparesTheFileWithTheOriginalReport()
        {
            LoadReport original = CapacityKit.Report();
            CapacityFile f = CapacityKit.AppliedFile(original);
            Assert.IsEmpty(f.VerifyAgainst(original));
            LoadReport edited = CapacityKit.Report();
            edited.Runs[0].Tick.P99Ms += 0.01;
            Assert.IsNotEmpty(f.VerifyAgainst(edited));
            LoadReport other = CapacityKit.Report("rep-other");
            Assert.IsNotEmpty(f.VerifyAgainst(other));
            Assert.IsNotEmpty(f.VerifyAgainst(null));
        }

        // ------------------------------------------------------------------------------------------------ round trip and loading

        [Test]
        public void TheFileRoundTripsAndTheGovernorSeesTheSameLimit()
        {
            CapacityFile f = CapacityKit.AppliedFile(CapacityKit.Report(value: 40, bound: BoundKind.Known));
            f = f.WithOperatorLimit(new CapacityDimension(CapacityUnit.Runs, CapacityScope.Node, ""), 1, "t", "n").File;
            string json = f.ToJson();
            CapacityFileLoadResult r = Load(json);
            Assert.AreEqual(CapacityFileState.Loaded, r.State, string.Join(" | ", r.Errors));
            Assert.IsEmpty(r.Warnings);
            Assert.AreEqual(json, r.File.ToJson(), "canonical");
            Assert.AreEqual(32, Effective(r.File));
            Assert.AreEqual(BoundKind.Known, r.File.Limits.First(l => l.Source == CapacitySource.Report).Bound);
        }

        [Test]
        public void AMissingFileIsAbsentNotAnError_AndAnEmptyContextChangesNothing()
        {
            string path = Path.Combine(Path.GetTempPath(), "cap_missing_" + Guid.NewGuid().ToString("N") + ".json");
            CapacityFileLoadResult r = CapacityFile.ReadFile(path, CapacityKit.Context());
            Assert.AreEqual(CapacityFileState.Absent, r.State);
            Assert.AreSame(CapacityFile.Empty, r.File);
            Assert.IsEmpty(r.Errors);
            Assert.AreEqual(16, Effective(r.File));
        }

        [Test]
        public void TheFileIsReadFromDisk_AndAHugeFileIsRefusedUnread()
        {
            string path = Path.Combine(Path.GetTempPath(), "cap_file_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                File.WriteAllText(path, CapacityKit.AppliedFile().ToJson());
                Assert.AreEqual(CapacityFileState.Loaded, CapacityFile.ReadFile(path, CapacityKit.Context()).State);
                File.WriteAllText(path, new string(' ', 10 * 1024 * 1024) + "{}");
                CapacityFileLoadResult huge = CapacityFile.ReadFile(path, CapacityKit.Context());
                Assert.AreEqual(CapacityFileState.Refused, huge.State);
                StringAssert.Contains("without reading it", huge.Errors[0]);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ------------------------------------------------------------------------------------------------ tampering

        private static string Json() => CapacityKit.AppliedFile(CapacityKit.Report(value: 40)).ToJson();

        [Test]
        public void AHandEditedLimitNumberIsRefusedAndThePlaceholdersRule()
        {
            string json = Json();
            Assert.IsTrue(json.Contains("\"value\":40,\"source\":\"report\""), json);
            CapacityFileLoadResult r = AssertRefused(json.Replace("\"value\":40,\"source\":\"report\"", "\"value\":400,\"source\":\"report\""), "hand-edited");
            Assert.AreEqual(16, Effective(r.File), "a refused file leaves the placeholder");
        }

        [Test]
        public void AHandEditedSummaryNumberFailsItsDigest()
        {
            string json = Json();
            AssertRefused(json.Replace("\"generatorCpuShare\":0.3", "\"generatorCpuShare\":0.1"), "digest");
            AssertRefused(json.Replace("\"calibrationMs\":120", "\"calibrationMs\":999"), "digest");
            AssertRefused(json.Replace("\"runCount\":4", "\"runCount\":9"), "digest");
            AssertRefused(json.Replace("\"buildId\":\"" + CapacityKit.Build + "\"", "\"buildId\":\"edited\""), "digest");
        }

        [Test]
        public void AClaimedValidatedLimitWithoutItsReportIsRefused()
        {
            CapacityFile f = CapacityKit.AppliedFile(CapacityKit.Report(value: 40));
            string json = f.ToJson();
            string noReports = json.Substring(0, json.IndexOf("\"reports\":[", StringComparison.Ordinal)) + "\"reports\":[]," + json.Substring(json.IndexOf("\"limits\":[", StringComparison.Ordinal));
            AssertRefused(noReports, "not in the file");
            AssertRefused(json.Replace("\"reportId\":\"rep-1\",\"appliedAtUtc\"", "\"reportId\":\"rep-404\",\"appliedAtUtc\""), "not in the file");
        }

        [Test]
        public void AnOperatorLimitCannotClaimToBeValidated()
        {
            string json = CapacityFile.Empty.WithOperatorLimit(CapacityKit.PlayersNode(), 4, "t", "").File.ToJson();
            AssertRefused(json.Replace("\"validated\":false", "\"validated\":true"), "cannot be validated");
        }

        [Test]
        public void ALimitWhoseClassOrBoundDoesNotMatchItsReportIsRefused()
        {
            string json = Json();
            AssertRefused(json.Replace("\"class\":\"" + CapacityKit.Class + "\",\"value\":40", "\"class\":\"other\",\"value\":40"), "does not match");
            AssertRefused(json.Replace("\"value\":40,\"source\":\"report\",\"validated\":true,\"reportId\":\"rep-1\",\"appliedAtUtc\":\"2026-01-01T00:00:00Z\",\"note\":\"test\",\"bound\":\"lower\"", "\"value\":40,\"source\":\"report\",\"validated\":true,\"reportId\":\"rep-1\",\"appliedAtUtc\":\"2026-01-01T00:00:00Z\",\"note\":\"test\",\"bound\":\"known\""), "does not match");
        }

        [Test]
        public void AForgeryThatRecomputesTheDigestsPassesTheChecks_BecauseADigestIsAChecksumNotASignature()
        {
            // The documented limit of the design: whoever can write the file AND recompute the digests can make it say anything that passes the policy.
            // This test pins that statement so nobody mistakes the digest for a signature. A forged report still has to pass the validator's policy numbers.
            LoadReport forged = CapacityKit.Report(value: 40);
            forged.Runs[0].Tick.P99Ms = 10; // made-up numbers, a valid-looking report
            CapacityApplyResult r = CapacityFile.Empty.Apply(forged, CapacityKit.Context(), "t", "");
            Assert.IsTrue(r.Ok, "a well-formed forged report is accepted: only the operator's trust protects against it");
        }

        [Test]
        public void AForgedDigestWithoutRecomputingTheContentIsRefused()
        {
            string json = Json();
            int i = json.IndexOf("\"summaryDigest\":\"", StringComparison.Ordinal) + "\"summaryDigest\":\"".Length;
            string forged = json.Substring(0, i) + new string('0', 64) + json.Substring(i + 64);
            AssertRefused(forged, "digest");
            string shortDigest = json.Substring(0, i) + "abc" + json.Substring(i + 64);
            AssertRefused(shortDigest, "digest");
        }

        [Test]
        public void StructuralDamageIsRefused()
        {
            string json = Json();
            AssertRefused(json.Replace("\"schema\":1,\"reports\"", "\"schema\":2,\"reports\""), "unsupported");
            AssertRefused(json.Substring(0, json.Length / 2), "JSON");
            AssertRefused("[]", "expected an object");
            AssertRefused("", "");
            AssertRefused(null, "no text");
            AssertRefused(json.Replace("\"limits\":[", "\"limits\":{\"a\":["), null);
            AssertRefused(json.Replace("\"source\":\"report\"", "\"source\":\"magic\""), "unknown source");
            AssertRefused(json.Replace("\"value\":40,\"source\"", "\"value\":-40,\"source\""), "negative"); // only the limit entry (the summary keeps its own digest)
            AssertRefused(json.Replace("\"schema\":1,\"reports\"", "\"schema\":1,\"schema\":1,\"reports\""), "Duplicate");
            AssertRefused(new string('[', 3000) + new string(']', 3000), "Nested");
            AssertRefused("{\"schema\":1,\"reports\":[],\"limits\":[],\"pad\":\"" + new string('a', 300000) + "\"}", "more than the limit");
        }

        [Test]
        public void TheSameReportTwiceInTheFileIsRefused()
        {
            string json = Json();
            int a = json.IndexOf("\"reports\":[", StringComparison.Ordinal) + "\"reports\":[".Length;
            int b = json.IndexOf("],\"limits\":[", StringComparison.Ordinal);
            string one = json.Substring(a, b - a);
            AssertRefused(json.Substring(0, a) + one + "," + one + json.Substring(b), "twice");
        }

        // ------------------------------------------------------------------------------------------------ warnings, not errors

        [Test]
        public void ALimitForAnUnknownDimensionIsIgnoredWithAWarning()
        {
            string json = Json().Replace("\"limits\":[", "\"limits\":[{\"unit\":\"gpus\",\"scope\":\"node\",\"class\":\"\",\"value\":3,\"source\":\"operator\",\"validated\":false,\"reportId\":\"\",\"appliedAtUtc\":\"\",\"note\":\"\",\"bound\":\"lower\"},");
            CapacityFileLoadResult r = Load(json);
            Assert.AreEqual(CapacityFileState.Loaded, r.State, string.Join(" | ", r.Errors));
            Assert.IsTrue(r.Warnings.Any(w => w.Contains("unknown dimension")), string.Join(" | ", r.Warnings));
            Assert.AreEqual(1, r.File.Limits.Count);
            Assert.AreEqual(32, Effective(r.File));
            string hubLimit = Json().Replace("\"limits\":[", "\"limits\":[{\"unit\":\"players\",\"scope\":\"hub\",\"class\":\"\",\"value\":3,\"source\":\"operator\",\"validated\":false,\"reportId\":\"\",\"appliedAtUtc\":\"\",\"note\":\"\",\"bound\":\"lower\"},");
            Assert.IsTrue(Load(hubLimit).Warnings.Any(w => w.Contains("unknown dimension")), "a dimension without a placeholder is unknown to the governor");
        }

        [Test]
        public void PlaceholderAndLiveLimitsInAFileAreIgnoredWithAWarning()
        {
            string live = "{\"unit\":\"players\",\"scope\":\"node\",\"class\":\"\",\"value\":1,\"source\":\"live\",\"validated\":false,\"reportId\":\"\",\"appliedAtUtc\":\"\",\"note\":\"\",\"bound\":\"lower\"}";
            CapacityFileLoadResult r = Load(Json().Replace("\"limits\":[", "\"limits\":[" + live + ","));
            Assert.AreEqual(CapacityFileState.Loaded, r.State);
            Assert.IsTrue(r.Warnings.Any(w => w.Contains("not stored in a capacity file")));
            Assert.AreEqual(32, Effective(r.File));
        }

        [Test]
        public void AReportThatNoLongerCountsIsDroppedWithItsLimits_NotTheWholeFile()
        {
            string json = Json();
            // after an upgrade the build id differs: the file is intact, the report is stale
            CapacityFileLoadResult newBuild = Load(json, new CapacityFileContext("build-test-2", CapacityKit.Dedicated));
            Assert.AreEqual(CapacityFileState.Loaded, newBuild.State, string.Join(" | ", newBuild.Errors));
            Assert.AreEqual(0, newBuild.File.Limits.Count);
            Assert.AreEqual(0, newBuild.File.Reports.Count);
            Assert.IsTrue(newBuild.Warnings.Any(w => w.Contains("build_id") && w.Contains("rep-1")), string.Join(" | ", newBuild.Warnings));
            Assert.AreEqual(16, Effective(newBuild.File));
            // another machine class
            CapacityFileLoadResult otherClass = Load(json, new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Dedicated("other")));
            Assert.AreEqual(0, otherClass.File.Limits.Count);
            Assert.IsTrue(otherClass.Warnings.Any(w => w.Contains("machine_class")));
            // a stricter calibration check: the machine is now much slower than the one measured
            CapacityFileLoadResult slow = Load(json, new CapacityFileContext(CapacityKit.Build, CapacityKit.Dedicated, new ValidationOptions { CurrentCalibrationMs = 1000 }));
            Assert.AreEqual(0, slow.File.Limits.Count);
            // a dedicated target and a report from a VM is dropped too (the file was applied for a shared class)
            CapacityFile shared = CapacityFile.Empty.Apply(Container(), new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Shared(CapacityKit.Class)), "t", "").File;
            Assert.AreEqual(1, shared.Limits.Count);
            CapacityFileLoadResult asDedicated = Load(shared.ToJson());
            Assert.AreEqual(0, asDedicated.File.Limits.Count);
            Assert.IsTrue(asDedicated.Warnings.Any(w => w.Contains("container")));
            Assert.AreEqual(1, Load(shared.ToJson(), new CapacityFileContext(CapacityKit.Build, MachineClassSpec.Shared(CapacityKit.Class))).File.Limits.Count);
        }

        private static LoadReport Container()
        {
            LoadReport r = CapacityKit.Report(value: 40);
            r.Environment.ContainerOrVm = true;
            return r;
        }

        [Test]
        public void OperatorLimitsSurviveAReportBeingDropped()
        {
            CapacityFile f = CapacityKit.AppliedFile(CapacityKit.Report(value: 40)).WithOperatorLimit(CapacityKit.PlayersNode(), 6, "t", "").File;
            CapacityFileLoadResult r = Load(f.ToJson(), new CapacityFileContext("build-test-2", CapacityKit.Dedicated));
            Assert.AreEqual(1, r.File.Limits.Count);
            Assert.AreEqual(CapacitySource.Operator, r.File.Limits[0].Source);
            Assert.AreEqual(6, Effective(r.File));
        }

        [Test]
        public void TheFileHoldsAtMostTheDocumentedNumberOfLimitsAndReports()
        {
            CapacityFile f = CapacityFile.Empty;
            for (int i = 0; i < CapacityFile.MaxLimits; i++)
            {
                // operator limits for the same dimension replace each other: use distinct classes
                CapacityApplyResult r = f.WithOperatorLimit(new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "c" + i), 1, "", "");
                Assert.IsTrue(r.Ok);
                f = r.File;
            }
            Assert.IsFalse(f.WithOperatorLimit(new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "one-more"), 1, "", "").Ok);
            string json = f.ToJson();
            Assert.Less(json.Length, MiniJson.MaxChars);
            Assert.AreEqual(CapacityFileState.Loaded, Load(json).State);
        }

        [Test]
        public void Fuzz_NoMutationOfAFileEverThrows_AndAnAcceptedOneNeverRaisesAboveThePlaceholderWithoutAValidReport()
        {
            string valid = CapacityKit.AppliedFile(CapacityKit.Report(value: 40)).WithOperatorLimit(CapacityKit.PlayersNode(), 30, "t", "n").File.ToJson();
            var rnd = new Random(42);
            const string junk = "{}[]\",:0123456789-+.eE tfnul\\u";
            int loaded = 0, refused = 0;
            for (int i = 0; i < 4000; i++)
            {
                var sb = new StringBuilder(valid);
                for (int e = 0; e < 1 + rnd.Next(3); e++)
                {
                    int pos = rnd.Next(sb.Length);
                    switch (rnd.Next(3))
                    {
                        case 0: sb[pos] = junk[rnd.Next(junk.Length)]; break;
                        case 1: sb.Remove(pos, Math.Min(rnd.Next(1, 12), sb.Length - pos)); break;
                        default: sb.Insert(pos, junk[rnd.Next(junk.Length)]); break;
                    }
                    if (sb.Length == 0)
                        sb.Append('{');
                }
                CapacityFileLoadResult r = null;
                string text = sb.ToString();
                Assert.DoesNotThrow(() => r = Load(text), text);
                if (r.State == CapacityFileState.Loaded)
                {
                    loaded++;
                    double eff = Effective(r.File, 1000);
                    bool hasValidatedReport = r.File.Limits.Any(l => l.Source == CapacitySource.Report && l.Validated);
                    if (!hasValidatedReport)
                        Assert.LessOrEqual(eff, 16, "no valid report: no raise (case " + i + "): " + text);
                    else
                        Assert.LessOrEqual(eff, 32, "a loaded report limit never exceeds the measured value less the margin: " + text);
                    foreach (CapacityLimit l in r.File.Limits.Where(l => l.Source == CapacitySource.Report))
                        Assert.AreEqual(40, l.Value, "a loaded report limit always equals the digest-protected number: " + text);
                }
                else
                {
                    refused++;
                    Assert.AreSame(CapacityFile.Empty, r.File);
                }
            }
            TestContext.Out.WriteLine("loaded " + loaded + ", refused " + refused);
            Assert.Greater(refused, 1000);
        }
    }
}
#endif
