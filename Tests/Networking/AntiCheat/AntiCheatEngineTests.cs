#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using GameNet.AntiCheat;
using GameNet.Diagnostics;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The engine: modes, evidence (bounded, escaped, invariant), metrics with fixed labels, and the contract with enforcement and sinks.</summary>
    public class AntiCheatEngineTests
    {
        private AntiCheatClock clock;

        [SetUp]
        public void SetUp() => clock = new AntiCheatClock(20_000_000);

        // ============================================================================================ modes

        [Test]
        public void ConstructedWithNoSettings_IsOff_AndDoesNothing()
        {
            var enf = new AcEnforcement();
            var sink = new AcSink();
            var m = new AcMetrics();
            var e = new AntiCheatEngine();
            Assert.AreEqual(AntiCheatMode.Off, e.Mode);
            var also = new AntiCheatEngine(null, enf, sink, m);
            Assert.AreEqual(AntiCheatMode.Off, also.Mode, "an enforcement and a sink do not turn it on");
            for (int i = 0; i < 1000; i++)
            {
                Assert.IsTrue(e.Report(AcKit.Impossible("a")).IsNone);
                Assert.IsTrue(also.Report(AcKit.Impossible("a")).IsNone);
                also.Report(new InputSampleEvent("a", i, 5, 500));
                also.Report(new ValueBalanceEvent("a", "gold", i));
                also.Report(new TransferEvent("a", "b", "gold", 1));
                also.Report(new LoginEvent("a", "x", 1, 1));
            }
            Assert.AreEqual(0, e.TrackedSubjects);
            Assert.AreEqual(0, also.TrackedSubjects);
            Assert.AreEqual(0, also.Stats.Events);
            Assert.AreEqual(0, enf.Total);
            Assert.AreEqual(0, sink.Count);
        }

        [Test]
        public void ConstructedWithSettings_DefaultsToShadow()
        {
            Assert.AreEqual(AntiCheatMode.Shadow, new AntiCheatEngine(new AntiCheatSettings()).Mode);
            Assert.AreEqual(AntiCheatMode.Shadow, new AntiCheatSettings().Mode);
        }

        [Test]
        public void EnforceWithoutAnEnforcement_ActsAsShadow()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce));
            Assert.AreEqual(AntiCheatMode.Enforce, e.Mode);
            Assert.AreEqual(AntiCheatMode.Shadow, e.EffectiveMode);
            AntiCheatDecision d = AcKit.DriveUntil(e, clock, "x", 1, AntiCheatAction.Flag);
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested);
            Assert.AreEqual(AntiCheatAction.None, d.Action);
            Assert.IsTrue(e.Doctor().Exists(l => l.Contains("no enforcement attached")));
        }

        [Test]
        public void TheModeCanBeSwitchedAtRunTime_AndAShadowKickDoesNotCountForTheLadderInEnforce()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Shadow), enf);
            AntiCheatDecision d = AcKit.DriveUntil(e, clock, "s", 5, AntiCheatAction.Kick);
            Assert.AreEqual(AntiCheatAction.Kick, d.Suggested);
            Assert.AreEqual(0, enf.Total, "shadow: no calls");

            e.Mode = AntiCheatMode.Enforce;
            clock.Advance(10 * 60_000);
            AntiCheatDecision first = AntiCheatDecision.None;
            for (int i = 0; i < 300 && first.Suggested < AntiCheatAction.Kick; i++)
            {
                clock.Advance(4_000);
                first = e.Report(AcKit.Impossible("s", 5));
            }
            Assert.AreEqual(AntiCheatAction.Kick, first.Suggested, "the first real action after switching is a kick, not a ban built on a would-be kick");
            Assert.AreEqual(AntiCheatAction.Kick, first.Action);
            Assert.AreEqual(1, enf.KickCount);
            Assert.AreEqual(0, enf.BanCount);

            e.Mode = AntiCheatMode.Off;
            int before = enf.Total;
            e.Report(AcKit.Impossible("s", 5));
            Assert.AreEqual(before, enf.Total);
        }

        // ============================================================================================ enforcement and sink contract

        [Test]
        public void AnEnforcementThatThrows_IsSwallowed_Counted_AndDoesNotBreakTheReporter()
        {
            var enf = new AcEnforcement { Throw = true };
            var m = new AcMetrics();
            var log = new AcLog();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf, null, m, log);
            AntiCheatDecision d = AcKit.DriveUntil(e, clock, "t", 9, AntiCheatAction.Flag);
            Assert.AreEqual(AntiCheatAction.Flag, d.Action);
            Assert.IsTrue(d.EnforcementFailed);
            Assert.AreEqual(1.0, m.Sum("sm_anticheat_enforcement_errors_total", "action=\"flag\""));
            Assert.AreEqual(0, e.InternalErrors);
            Assert.IsTrue(log.Contains("enforcement failed"));
        }

        [Test]
        public void ASinkThatThrows_IsSwallowed_AndCounted()
        {
            var sink = new AcSink { Throw = true };
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(), null, sink, m);
            AntiCheatDecision d = AcKit.DriveUntil(e, clock, "t", 9, AntiCheatAction.Flag);
            Assert.AreEqual(AntiCheatAction.Flag, d.Suggested);
            Assert.AreEqual(1.0, m.Value("sm_anticheat_evidence_dropped_total"));
            Assert.AreEqual(0, e.InternalErrors);
        }

        [Test]
        public void EnforcementAndSink_AreCalledOutsideTheEnginesLocks_SoTheyMayReportAgain()
        {
            var enf = new AcEnforcement();
            AntiCheatEngine e = null;
            int reentries = 0;
            enf.OnCall = () =>
            {
                if (reentries++ < 50)
                    e.Report(AcKit.Impossible("someone-else", 2)); // would deadlock if the engine held a lock (or throw on a non-reentrant one)
            };
            e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            AcKit.DriveUntil(e, clock, "re", 1, AntiCheatAction.Flag);
            Assert.Greater(reentries, 0);
            Assert.AreEqual(0, e.InternalErrors);
        }

        [Test]
        public void AnEnforcementWithoutTheOriginInterface_StillWorks()
        {
            var enf = new AcPlainEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf);
            AcKit.DriveUntil(e, clock, "p", 4, AntiCheatAction.Kick);
            Assert.GreaterOrEqual(enf.Kicks, 1);
        }

        // ============================================================================================ evidence

        [Test]
        public void Evidence_IsBoundedPerSubject_ByCountAndByBytes()
        {
            var s = AcKit.Settings();
            s.EvidenceRecordsPerSubject = 4;
            s.EvidenceBytesPerSubject = 1024;
            s.EvidenceCoalesceMs = 0;
            AntiCheatEngine e = AcKit.Engine(clock, s);
            for (int i = 0; i < 500; i++)
            {
                clock.Advance(1);
                e.Report(new InvalidRequestEvent("many", "rpc." + i, InvalidRequestTier.PossibleUnderLagOrRace, 1, 1, 3));
            }
            IReadOnlyList<EvidenceRecord> ev = e.GetEvidence("many");
            Assert.LessOrEqual(ev.Count, 4, "the ring keeps the newest four");
            Assert.AreEqual("rpc.499", ev[ev.Count - 1].Detail.Substring(4, 7), "and it is the newest ones");

            var s2 = AcKit.Settings();
            s2.EvidenceRecordsPerSubject = 64;
            s2.EvidenceBytesPerSubject = 1024; // about five entries' worth of text
            s2.EvidenceCoalesceMs = 0;
            AntiCheatEngine e2 = AcKit.Engine(clock, s2);
            for (int i = 0; i < 500; i++)
            {
                clock.Advance(1);
                e2.Report(new InvalidRequestEvent("bytes", new string((char)('a' + i % 26), 40), InvalidRequestTier.PossibleUnderLagOrRace, 1, 1, 3));
            }
            Assert.Less(e2.GetEvidence("bytes").Count, 12, "the byte budget, not the count, is what limits it");
            Assert.Greater(e2.GetEvidence("bytes").Count, 0);
        }

        [Test]
        public void ARepeatedFinding_IsMergedIntoTheNewestEntry_AFloodCannotPushUsefulEvidenceOut()
        {
            var s = AcKit.Settings();
            s.EvidenceRecordsPerSubject = 4;
            AntiCheatEngine e = AcKit.Engine(clock, s);
            e.Report(AcKit.Impossible("flood", 3, "trade.offer")); // the useful record
            for (int i = 0; i < 10_000; i++)
            {
                clock.Advance(2);
                e.Report(AcKit.Impossible("flood", 3, "trade.offer"));
            }
            IReadOnlyList<EvidenceRecord> ev = e.GetEvidence("flood");
            Assert.AreEqual(1, ev.Count, "one entry, merged");
            Assert.AreEqual(10_001, ev[0].Count);
            StringAssert.Contains("rpc=trade.offer", ev[0].Detail);
        }

        [Test]
        public void EvidenceLines_AreValidJson_Escaped_AndBounded_WhateverTheInput()
        {
            var sink = new AcSink();
            var s = AcKit.Settings();
            s.EvidenceLineMaxChars = 700;
            s.FlagCooldownMs = 0;
            AntiCheatEngine e = AcKit.Engine(clock, s, null, sink);
            string[] hostile =
            {
                "plain", "quote\"inside", "back\\slash", "new\nline", "esc" + (char)27 + "[31mred", new string('x', 5000), "tab\there", "nul" + (char)0 + "byte",
                "bidi" + (char)0x202E + "text", "emoji" + char.ConvertFromUtf32(0x1F600), "lone" + (char)0xD800 + "high", "lone" + (char)0xDC00 + "low", "ls" + (char)0x2028 + "ps" + (char)0x2029, "", "{\"json\":\"in subject\"}",
            };
            foreach (string subject in hostile)
            {
                for (int i = 0; i < 3; i++)
                {
                    clock.Advance(1000);
                    e.Report(new InvalidRequestEvent(subject.Length == 0 ? "empty-not-null" : subject, "rpc" + (char)10 + "\"x\"" + (char)27, InvalidRequestTier.Impossible, 1, 1, 6));
                }
            }
            Assert.Greater(sink.Count, 5);
            foreach (EvidenceRecord r in sink.Snapshot())
            {
                Assert.LessOrEqual(r.Json.Length, 700, "bounded");
                Assert.IsTrue(AcJson.IsCleanLine(r.Json), "one clean line: no raw control character, no lone surrogate");
                Assert.IsTrue(AcJson.TryParse(r.Json, out object parsed, out string err), err + " in " + r.Json);
                var o = (Dictionary<string, object>)parsed;
                Assert.IsTrue(o.ContainsKey("subject") && o.ContainsKey("detector") && o.ContainsKey("action") && o.ContainsKey("score"));
            }
        }

        [Test]
        public void EvidenceNumbers_AreCultureIndependent_TurkishAndBrazilian()
        {
            foreach (string culture in new[] { "tr-TR", "pt-BR", "de-DE", "fr-FR" })
            {
                AcKit.WithCulture(culture, () =>
                {
                    var sink = new AcSink();
                    var local = new AntiCheatClock(1_000_000);
                    AntiCheatEngine e = AcKit.Engine(local, AcKit.Settings(), null, sink);
                    // fractional scores and an I-with-dot culture: both must come out the same everywhere
                    e.Report(new InvalidRequestEvent("IiIi", "inventory.move", InvalidRequestTier.PossibleUnderLagOrRace, 1, 1, 6));
                    for (int i = 0; i < 4; i++)
                    {
                        local.Advance(1500);
                        e.Report(AcKit.Impossible("IiIi"));
                    }
                    Assert.GreaterOrEqual(sink.Count, 1, culture);
                    string json = sink.Snapshot()[0].Json;
                    Assert.IsTrue(AcJson.TryParse(json, out object parsed, out string err), culture + ": " + err + " " + json);
                    var o = (Dictionary<string, object>)parsed;
                    Assert.AreEqual("invalid_request", o["detector"], culture);
                    Assert.IsInstanceOf<double>(o["score"]);
                    Assert.Greater((double)o["score"], 2.9, culture);
                    Assert.AreEqual("3.0", (3.0).ToString("0.0", CultureInfo.InvariantCulture));
                    Assert.AreEqual("input_cadence", AntiCheatNames.Detector(DetectorId.InputCadence), "enum names do not go through the culture (the Turkish dotless i)");
                });
            }
        }

        [Test]
        public void EvidenceKeepsTheCoreFields_AndTheDecisionRefersToIt()
        {
            var sink = new AcSink();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), new AcEnforcement(), sink);
            AntiCheatDecision d = AcKit.DriveUntil(e, clock, "who", 12, AntiCheatAction.Flag);
            EvidenceRecord r = sink.Snapshot()[0];
            Assert.AreEqual(d.EvidenceId, r.Id);
            Dictionary<string, object> o = AcJson.Object(r.Json);
            Assert.AreEqual("who", o["subject"]);
            Assert.AreEqual("enforce", o["mode"]);
            Assert.AreEqual(true, o["applied"]);
            Assert.AreEqual("flag", o["action"]);
            Assert.AreEqual("invalid_request", o["detector"]);
            Assert.AreEqual("impossible_request", o["reason"]);
            Assert.AreEqual(12.0, o["conn"]);
            var recent = (List<object>)o["recent"];
            Assert.GreaterOrEqual(recent.Count, 1);
            Assert.Greater((double)o["ts"], 1_700_000_000_000.0, "a wall-clock stamp");
        }

        // ============================================================================================ metrics

        [Test]
        public void Metrics_AreAllRegisteredAtConstruction_WithFixedLabelSets_NothingIsBuiltFromAPlayersInput()
        {
            var m = new AcMetrics();
            var sink = new AcSink();
            var enf = new AcEnforcement();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), enf, sink, m);
            List<string> before = m.Names;
            Assert.Greater(before.Count, 40);
            // now hostile traffic with every kind of invented text
            for (int i = 0; i < 5000; i++)
            {
                clock.Advance(500);
                string name = "acct\"{}=," + i + (char)10;
                e.Report(new InvalidRequestEvent(name, "rpc{" + i + "}", InvalidRequestTier.Impossible, 1, 1, i));
                e.Report(new ValueBalanceEvent(name, "kind" + i, i * 1000L));
                e.Report(new ValueCreatedEvent("src" + i, "kind" + i, 5, name));
                e.Report(new TransferEvent(name, "to" + i, "kind" + i, 5));
                e.Report(new LoginEvent(name, "addr" + i, i, i));
                e.Report(new AimSampleEvent(name, 9000, 10, true, 50, i));
                e.Report(new ViewClaimEvent(name, 350, 10, i));
                e.Report(new InputSampleEvent(name, i, 9, 999, i));
            }
            List<string> after = m.Names;
            CollectionAssert.AreEquivalent(before, after, "no metric name appeared at run time: the label sets are fixed");
            var allowedKeys = new HashSet<string> { "detector", "action", "mode", "reason", "table" };
            foreach (string name in after)
            {
                int brace = name.IndexOf('{');
                if (brace < 0)
                    continue;
                string labels = name.Substring(brace + 1, name.Length - brace - 2);
                foreach (string pair in labels.Split(','))
                {
                    string key = pair.Substring(0, pair.IndexOf('='));
                    Assert.IsTrue(allowedKeys.Contains(key), name);
                    string value = pair.Substring(pair.IndexOf('=') + 1).Trim('"');
                    StringAssert.IsMatch("^[a-z_]+$", value, name);
                }
            }
        }

        [Test]
        public void TheCatalog_AndTheCode_Agree_OnEveryMetric()
        {
            var m = new AcMetrics();
            var e = AcKit.Engine(clock, AcKit.Settings(), null, null, m);
            var agg = new AntiCheatAggregator(AcKit.Settings(), null, null, m);
            var catalog = new Dictionary<string, AntiCheatMetricInfo>(StringComparer.Ordinal);
            foreach (AntiCheatMetricInfo info in AntiCheatCatalog.Metrics)
                catalog[info.Name] = info;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string full in m.Names)
            {
                int brace = full.IndexOf('{');
                string bare = brace < 0 ? full : full.Substring(0, brace);
                Assert.IsTrue(catalog.ContainsKey(bare), "registered but not in the catalog: " + bare);
                seen.Add(bare);
                var keys = new HashSet<string>(StringComparer.Ordinal);
                if (brace >= 0)
                    foreach (string pair in full.Substring(brace + 1, full.Length - brace - 2).Split(','))
                        keys.Add(pair.Substring(0, pair.IndexOf('=')));
                CollectionAssert.AreEquivalent(catalog[bare].LabelKeys, new List<string>(keys), "label keys of " + bare);
            }
            foreach (string name in catalog.Keys)
                Assert.IsTrue(seen.Contains(name), "in the catalog but never registered: " + name);
            foreach (AntiCheatMetricInfo info in AntiCheatCatalog.Metrics)
                foreach (string key in info.LabelKeys)
                    CollectionAssert.DoesNotContain(new[] { "account", "ip", "address", "character", "subject", "node", "user", "name", "conn" }, key, "a label key must never identify somebody");
        }

        [Test]
        public void ShadowCounters_AreTheWouldBeActions_TheFalsePositiveEstimate()
        {
            var m = new AcMetrics();
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Shadow), new AcEnforcement(), null, m);
            for (int who = 0; who < 5; who++)
                AcKit.DriveUntil(e, clock, "bad" + who, 100 + who, AntiCheatAction.Kick);
            Assert.AreEqual(5.0, m.Sum("sm_anticheat_actions_total", "action=\"kick\"", "mode=\"shadow\""));
            Assert.AreEqual(5.0, m.Sum("sm_anticheat_actions_total", "action=\"flag\"", "mode=\"shadow\""));
            Assert.AreEqual(0.0, m.Sum("sm_anticheat_actions_total", "mode=\"enforce\""));
            Assert.AreEqual(1.0, m.Value("sm_anticheat_mode"));
        }

        // ============================================================================================ state, bounds, operators

        [Test]
        public void Subjects_AreBounded_ForAMillionInventedKeys_AndADecidedSubjectSurvives()
        {
            var s = AcKit.Settings();
            s.MaxSubjects = 256;
            s.Shards = 4;
            AntiCheatEngine e = AcKit.Engine(clock, s);
            AcKit.DriveUntil(e, clock, "keeper", 3, AntiCheatAction.Flag);
            for (int i = 0; i < 200_000; i++)
            {
                clock.Advance(1);
                e.Report(AcKit.Impossible("fake" + i, 9));
            }
            Assert.LessOrEqual(e.TrackedSubjects, 256);
            Assert.IsNotNull(e.GetSubject("keeper"), "a subject that was flagged is the last to be forgotten: inventing quiet keys cannot wash it out");
            Assert.Greater(e.Stats.Evictions, 100_000);
        }

        [Test]
        public void SubjectKeys_AreBounded_ALongKeyIsNotStoredWhole()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            string huge = new string('k', 1_000_000);
            e.Report(AcKit.Impossible(huge));
            e.Report(AcKit.Impossible(huge));
            Assert.AreEqual(1, e.TrackedSubjects);
            SubjectSnapshot snap = e.GetSubject(huge);
            Assert.IsNotNull(snap);
            Assert.LessOrEqual(snap.Subject.Length, AntiCheatSubject.MaxLength);
            Assert.AreEqual(4.0, snap.TotalScore, 1e-9);
            string other = new string('k', 999_999) + "z";
            Assert.AreNotEqual(AntiCheatSubject.Normalize(huge), AntiCheatSubject.Normalize(other), "two different long keys do not collapse into one");
        }

        [Test]
        public void GetEvidence_ReturnsCopies_AndTopListsTheWorstSubjects()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            for (int i = 0; i < 5; i++)
                for (int k = 0; k <= i; k++)
                    e.Report(AcKit.Impossible("s" + i));
            List<SubjectSnapshot> top = e.Top(3);
            Assert.AreEqual(3, top.Count);
            Assert.AreEqual("s4", top[0].Subject);
            Assert.GreaterOrEqual(top[0].TotalScore, top[1].TotalScore);
            IReadOnlyList<EvidenceRecord> a = e.GetEvidence("s4");
            IReadOnlyList<EvidenceRecord> b = e.GetEvidence("s4");
            Assert.AreNotSame(a, b);
            Assert.AreEqual(0, e.GetEvidence("nobody").Count);
            Assert.IsNull(e.GetSubject("nobody"));
            Assert.IsNull(e.GetSubject(null));
        }

        [Test]
        public void OperatorClear_ForgetsASubject_AndNeedsAnOperatorId()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            e.Report(AcKit.Impossible("c"));
            Assert.IsFalse(e.OperatorClear("c", null));
            Assert.IsFalse(e.OperatorClear("c", ""));
            Assert.IsNotNull(e.GetSubject("c"));
            Assert.IsTrue(e.OperatorClear("c", "op-alice"));
            Assert.IsNull(e.GetSubject("c"));
        }

        [Test]
        public void Doctor_StatesThatNothingWasMeasured_AndListsEveryPlaceholder()
        {
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings());
            List<string> lines = e.Doctor();
            Assert.IsTrue(lines.Exists(l => l.Contains("NOTHING BELOW HAS BEEN MEASURED")));
            Assert.Greater(lines.FindAll(l => l.Contains("[PLACEHOLDER]")).Count, 60);
            Assert.IsTrue(lines.Exists(l => l.StartsWith("InvalidKickScore = 9 ", StringComparison.Ordinal)), "numbers are printed in the invariant culture");
        }

        [Test]
        public void TheOffEngine_AllocatesNothingPerReport()
        {
            var e = new AntiCheatEngine();
            var ev = new InputSampleEvent("a", 1, 1, 0, 1);
            for (int i = 0; i < 1000; i++)
                e.Report(ev);
            long before = AcKit.AllocatedBytes();
            for (int i = 0; i < 1_000_000; i++)
                e.Report(ev);
            long after = AcKit.AllocatedBytes();
            if (before >= 0)
                Assert.AreEqual(0, after - before, "Off costs nothing");
        }

        // ============================================================================================ the reference outbox

        [Test]
        public void TheOutbox_TakesEverythingWithoutActing_UntilThePumpDrainsIt()
        {
            var box = new AntiCheatOutbox(maxActions: 8, maxEvidence: 8);
            AntiCheatEngine e = AcKit.Engine(clock, AcKit.Settings(AntiCheatMode.Enforce), box, box);
            AcKit.DriveUntil(e, clock, "queued", 31, AntiCheatAction.Kick);
            Assert.AreEqual(2, box.PendingActions, "a flag and a kick are waiting: nothing has been carried out yet");
            Assert.GreaterOrEqual(box.PendingEvidence, 2);
            Assert.IsTrue(box.TryDequeue(out QueuedAction first));
            Assert.AreEqual(QueuedActionKind.Flag, first.Kind);
            Assert.AreEqual("queued", first.Subject);
            Assert.IsTrue(box.TryDequeue(out QueuedAction second));
            Assert.AreEqual(QueuedActionKind.Kick, second.Kind);
            Assert.AreEqual(31, second.ConnKey);
            StringAssert.StartsWith("ac:", second.Reason);
            Assert.IsFalse(box.TryDequeue(out QueuedAction none));
            Assert.IsNull(none);
            Assert.IsTrue(box.TryDequeue(out EvidenceRecord ev));
            Assert.IsTrue(AcJson.TryParse(ev.Json, out _, out _));
        }

        [Test]
        public void TheOutbox_IsBounded_ActionsDropTheNewest_EvidenceDropsTheOldest()
        {
            var box = new AntiCheatOutbox(maxActions: 3, maxEvidence: 3);
            for (int i = 0; i < 10; i++)
                box.Flag("s" + i, "ac:IR");
            Assert.AreEqual(3, box.PendingActions);
            Assert.AreEqual(7, box.DroppedActions);
            box.TryDequeue(out QueuedAction a);
            Assert.AreEqual("s0", a.Subject, "the oldest actions are kept: order matters for actions");
            for (int i = 0; i < 10; i++)
                box.Write(new EvidenceRecord(i, 0, "s", DetectorId.Aim, AntiCheatAction.Flag, false, AntiCheatMode.Shadow, "r", 1, 1, "d", 1, null, null, "{}"));
            Assert.AreEqual(3, box.PendingEvidence);
            Assert.AreEqual(7, box.DroppedEvidence);
            box.TryDequeue(out EvidenceRecord r);
            Assert.AreEqual(7, r.Id, "the newest evidence is kept");
            box.Write(null); // ignored
            Assert.AreEqual(2, box.PendingEvidence);
            box.Kick("node-1", 5, "ac:IR");
            box.TempBan("x", 1000, "AAAA0000", "ac:IR");
            Assert.AreEqual(3, box.PendingActions);
        }

        [Test]
        public void TheOutbox_IsThreadSafe_NothingIsLostOrDuplicatedWithinItsBounds()
        {
            var box = new AntiCheatOutbox(100_000, 100_000);
            var tasks = new System.Threading.Tasks.Task[8];
            for (int t = 0; t < tasks.Length; t++)
            {
                int id = t;
                tasks[t] = System.Threading.Tasks.Task.Run(() =>
                {
                    for (int i = 0; i < 5000; i++)
                    {
                        box.Kick("n" + id, i, "ac:IR");
                        box.Write(new EvidenceRecord(i, 0, "s", DetectorId.Aim, AntiCheatAction.Flag, false, AntiCheatMode.Shadow, "r", 1, 1, "d", 1, null, null, "{}"));
                    }
                });
            }
            Assert.IsTrue(System.Threading.Tasks.Task.WaitAll(tasks, 60_000));
            Assert.AreEqual(40_000, box.PendingActions);
            Assert.AreEqual(40_000, box.PendingEvidence);
            Assert.AreEqual(0, box.DroppedActions + box.DroppedEvidence);
            var perThread = new Dictionary<string, int>();
            while (box.TryDequeue(out QueuedAction a))
            {
                perThread.TryGetValue(a.Origin, out int n);
                perThread[a.Origin] = n + 1;
            }
            Assert.AreEqual(8, perThread.Count);
            foreach (int n in perThread.Values)
                Assert.AreEqual(5000, n);
        }
    }
}
#endif
