#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Capacity;
using NUnit.Framework;

namespace GameNet.Tests
{
    public class CapacityModelTests
    {
        [Test]
        public void ThePlaceholdersAreTheStage1DefaultsInOnePlace()
        {
            Assert.AreEqual(16, CapacityPlaceholders.MaxPlayersPerNode);
            Assert.AreEqual(1, CapacityPlaceholders.ConcurrentRunsPerHost);
            Assert.AreEqual(0, CapacityPlaceholders.QueueLength);
            Assert.IsTrue(CapacityPlaceholders.TryGet(CapacityUnit.Players, CapacityScope.Node, out double p));
            Assert.AreEqual(16, p);
            Assert.IsTrue(CapacityPlaceholders.TryGet(CapacityUnit.Runs, CapacityScope.Node, out double r));
            Assert.AreEqual(1, r);
            Assert.IsTrue(CapacityPlaceholders.TryGet(CapacityUnit.Queue, CapacityScope.Node, out double q));
            Assert.AreEqual(0, q);
            Assert.IsFalse(CapacityPlaceholders.TryGet(CapacityUnit.Players, CapacityScope.Hub, out _));
            Assert.IsFalse(CapacityPlaceholders.TryGet(CapacityUnit.BytesPerSecond, CapacityScope.Node, out _));
        }

        [Test]
        public void TheKnownDimensionsAreExactlyTheOnesWithAPlaceholder()
        {
            IReadOnlyList<CapacityDimension> known = CapacityPlaceholders.Known("c");
            Assert.AreEqual(3, known.Count);
            CollectionAssert.AreEquivalent(new[] { "players_node", "runs_node", "queue_node" }, known.Select(d => d.Id).ToArray());
            foreach (CapacityUnit u in Enum.GetValues(typeof(CapacityUnit)))
                foreach (CapacityScope s in Enum.GetValues(typeof(CapacityScope)))
                    Assert.AreEqual(known.Any(d => d.Unit == u && d.Scope == s), CapacityPlaceholders.IsKnown(u, s), u + "/" + s);
            Assert.AreEqual(0, CapacityPlaceholders.Known("bad\nclass").Count);
        }

        [Test]
        public void ThePlaceholdersAsLimitsAreNeverValidated()
        {
            foreach (CapacityLimit l in CapacityPlaceholders.AsLimits("c"))
            {
                Assert.AreEqual(CapacitySource.Placeholder, l.Source);
                Assert.IsFalse(l.Validated);
                Assert.AreEqual("", l.ReportId);
            }
        }

        [Test]
        public void ADimensionIsUnitScopeAndClass_AndTheClassIsAValidatedLabel()
        {
            var a = new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "x");
            Assert.AreEqual(a, new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "x"));
            Assert.AreNotEqual(a, new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "y"));
            Assert.AreNotEqual(a, new CapacityDimension(CapacityUnit.Runs, CapacityScope.Node, "x"));
            Assert.AreNotEqual(a, new CapacityDimension(CapacityUnit.Players, CapacityScope.Hub, "x"));
            Assert.IsTrue(a.SameKind(new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "other")));
            Assert.AreEqual("players_node", a.Id);
            Assert.AreEqual("bytespersecond_hub", new CapacityDimension(CapacityUnit.BytesPerSecond, CapacityScope.Hub, "").Id);
            Assert.IsTrue(a.IsCount);
            Assert.IsFalse(new CapacityDimension(CapacityUnit.BytesPerSecond, CapacityScope.Hub, "").IsCount);
            Assert.IsFalse(CapacityDimension.TryCreate(CapacityUnit.Players, CapacityScope.Node, " lead", out _));
            Assert.IsFalse(CapacityDimension.TryCreate(CapacityUnit.Players, CapacityScope.Node, "new\nline", out _));
            Assert.IsFalse(CapacityDimension.TryCreate(CapacityUnit.Players, CapacityScope.Node, new string('x', 65), out _));
            Assert.IsTrue(CapacityDimension.TryCreate(CapacityUnit.Players, CapacityScope.Node, new string('x', 64), out _));
            Assert.Throws<ArgumentException>(() => new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, "tab\t"));
            Assert.AreEqual("", new CapacityDimension(CapacityUnit.Players, CapacityScope.Node, null).Class);
        }

        [Test]
        public void TheWordsRoundTrip_AndUnknownWordsAreRefused()
        {
            foreach (CapacityUnit u in Enum.GetValues(typeof(CapacityUnit)))
            {
                Assert.IsTrue(CapacityWords.TryParse(CapacityWords.Text(u), out CapacityUnit back));
                Assert.AreEqual(u, back);
            }
            foreach (CapacityScope s in Enum.GetValues(typeof(CapacityScope)))
            {
                Assert.IsTrue(CapacityWords.TryParse(CapacityWords.Text(s), out CapacityScope back));
                Assert.AreEqual(s, back);
            }
            foreach (CapacitySource s in Enum.GetValues(typeof(CapacitySource)))
            {
                Assert.IsTrue(CapacityWords.TryParse(CapacityWords.Text(s), out CapacitySource back));
                Assert.AreEqual(s, back);
            }
            Assert.IsFalse(CapacityWords.TryParse("Players", out CapacityUnit _), "case sensitive");
            Assert.IsFalse(CapacityWords.TryParse("gpu", out CapacityUnit _));
            Assert.IsFalse(CapacityWords.TryParse(null, out CapacityScope _));
            Assert.IsFalse(CapacityWords.TryParse("exact", out BoundKind _));
        }

        [Test]
        public void ALimitKeepsWhatItWasGiven_AndAppliedAtIsTextNotATime()
        {
            var l = new CapacityLimit(CapacityKit.PlayersNode(), 12, CapacitySource.Operator, false, null, "last tuesday, after the patch", null);
            Assert.AreEqual("last tuesday, after the patch", l.AppliedAtUtc);
            Assert.AreEqual("", l.ReportId);
            Assert.AreEqual("", l.Note);
            Assert.AreEqual(BoundKind.Lower, l.Bound);
            Assert.Throws<ArgumentNullException>(() => new CapacityLimit(null, 1, CapacitySource.Operator, false, "", "", ""));
        }

        [Test]
        public void TheModuleNeverReadsAWallClock()
        {
            string root = CapacityTestRoot.Find();
            if (root == null)
                Assert.Ignore("repository root not found");
            string dir = System.IO.Path.Combine(root, "Networking", "Core", "Capacity");
            foreach (string f in System.IO.Directory.GetFiles(dir, "*.cs"))
            {
                string text = System.IO.File.ReadAllText(f);
                foreach (string banned in new[] { "DateTime.Now", "DateTime.UtcNow", "DateTimeOffset.Now", "DateTimeOffset.UtcNow", "Environment.TickCount", "UnityEngine" })
                    Assert.IsFalse(text.Contains(banned), System.IO.Path.GetFileName(f) + " uses " + banned);
            }
        }
    }

    internal static class CapacityTestRoot
    {
        public static string Find([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        {
            var starts = new List<string>();
            try
            {
                starts.Add(TestContext.CurrentContext.TestDirectory);
            }
            catch (Exception)
            {
            }
            if (!string.IsNullOrEmpty(here))
                starts.Add(System.IO.Path.GetDirectoryName(here));
            starts.Add(Environment.GetEnvironmentVariable("SM_REPO_ROOT"));
            foreach (string start in starts)
            {
                string dir = start;
                for (int depth = 0; depth < 12 && !string.IsNullOrEmpty(dir); depth++)
                {
                    if (System.IO.Directory.Exists(System.IO.Path.Combine(dir, "Networking", "Core", "Capacity")))
                        return dir;
                    dir = System.IO.Path.GetDirectoryName(dir);
                }
            }
            return null;
        }
    }
}
#endif
