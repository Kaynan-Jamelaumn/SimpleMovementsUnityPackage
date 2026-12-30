#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using GameNet.AntiCheat;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The model: modes, the settings (every threshold documented as a placeholder), names, subjects, the catalog of detectors and what they cannot see.</summary>
    public class AntiCheatModelTests
    {
        // ============================================================================================ settings

        private static bool IsNumeric(Type t) => t == typeof(double) || t == typeof(int) || t == typeof(long) || t == typeof(double[]);

        [Test]
        public void EveryNumericSetting_SaysWhereItsNumberComesFrom_NothingIsPassedOffAsMeasured()
        {
            int placeholders = 0, fromDesign = 0, limits = 0;
            var missing = new List<string>();
            foreach (FieldInfo f in typeof(AntiCheatSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!IsNumeric(f.FieldType))
                    continue;
                var a = (TunableAttribute)Attribute.GetCustomAttribute(f, typeof(TunableAttribute));
                if (a == null)
                {
                    missing.Add(f.Name);
                    continue;
                }
                Assert.IsFalse(string.IsNullOrWhiteSpace(a.Note), f.Name + " needs a note: why this number and how to calibrate it");
                Assert.GreaterOrEqual(a.Note.Length, 25, f.Name);
                if (a.Kind == TunableKind.Placeholder)
                    placeholders++;
                else if (a.Kind == TunableKind.FromDesign)
                    fromDesign++;
                else
                    limits++;
            }
            CollectionAssert.IsEmpty(missing, "numeric settings without a Placeholder / FromDesign / Limit tag: " + string.Join(", ", missing));
            Assert.Greater(placeholders, 60, "most numbers are guesses, and the code says so");
            Assert.GreaterOrEqual(fromDesign, 8);
            Assert.GreaterOrEqual(limits, 8);
            foreach (FieldInfo f in typeof(ValueKindPolicy).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                var a = (TunableAttribute)Attribute.GetCustomAttribute(f, typeof(TunableAttribute));
                Assert.IsNotNull(a, "ValueKindPolicy." + f.Name);
                Assert.AreEqual(TunableKind.Placeholder, a.Kind);
            }
        }

        [Test]
        public void TheDesignsOwnNumbers_AreTheDefaults()
        {
            var s = new AntiCheatSettings();
            Assert.AreEqual(2.0, s.ImpossibleWeight, "design: the impossible tier is weight 2");
            Assert.AreEqual(0.1, s.PossibleWeight, "design: the possible-under-lag tier is weight 0.1");
            Assert.AreEqual(30, s.ViewClaimWindow, "design: the median of the last 30 claims");
            Assert.AreEqual(0.5, s.ViewClaimRttFactor, "design: RTT/2");
            Assert.AreEqual(250.0, s.ViewClaimMarginMs, "the design said + 100 ms; an honest claim already holds 66-100 ms of interpolation, the quantisation to a tick and the path asymmetry (abuse review F11, false-positive lens), so the placeholder is wider");
            Assert.AreEqual(86_400_000L, s.TempBanDurationMs, "design: a 24 hour temporary ban");
            Assert.AreEqual(3, s.MaxAutoBansPerHour, "design: three automatic temporary bans per hour");
            Assert.AreEqual(3, s.NodeMaxAutoBansPerHour, "design: a per-node cap of three per hour");
            Assert.IsTrue(s.RequireKickBeforeBan);
            Assert.AreEqual(AntiCheatMode.Shadow, s.Mode, "design: Shadow when the asset exists");
        }

        [Test]
        public void ADefaultSettingsObject_IsValid_AndNormalizesToItself()
        {
            var s = new AntiCheatSettings();
            Assert.AreEqual(0, s.Validate().Count);
            AntiCheatSettings n = s.Normalized();
            foreach (FieldInfo f in typeof(AntiCheatSettings).GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (f.FieldType == typeof(double) || f.FieldType == typeof(int) || f.FieldType == typeof(long) || f.FieldType == typeof(bool))
                    Assert.AreEqual(f.GetValue(s), f.GetValue(n), f.Name);
        }

        [Test]
        public void TheEngine_WorksOnACopy_ALaterChangeByTheCallerChangesNothing()
        {
            var s = new AntiCheatSettings { MaxSubjects = 1000 };
            s.AimDistanceEdgesMeters = new[] { 10.0, 20.0 };
            s.AimMaxPlausibleHitRate = new[] { 0.9, 0.9, 0.9 };
            s.ValueKinds["x"] = new ValueKindPolicy { FlagAmount = 5 };
            var e = new AntiCheatEngine(s);
            s.MaxSubjects = 64;
            s.AimDistanceEdgesMeters[0] = 1;
            s.ValueKinds["x"].FlagAmount = 999;
            s.ValueKinds.Clear();
            Assert.AreEqual(1000, e.Settings.MaxSubjects);
            Assert.AreEqual(10.0, e.Settings.AimDistanceEdgesMeters[0]);
            Assert.AreEqual(5, e.Settings.KindPolicy("x").FlagAmount);
        }

        [Test]
        public void Describe_ListsEveryTunable_WithItsKind_InTheInvariantCulture()
        {
            foreach (string culture in new[] { "tr-TR", "pt-BR" })
                AcKit.WithCulture(culture, () =>
                {
                    List<string> lines = new AntiCheatSettings().Describe();
                    Assert.Greater(lines.Count, 80);
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("ImpossibleWeight = 2  [DESIGN]", StringComparison.Ordinal)), culture);
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("PossibleWeight = 0.1  [DESIGN]", StringComparison.Ordinal)), culture);
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("AimMaxPlausibleHitRate = {0.97, 0.95, 0.9, 0.85}  [PLACEHOLDER]", StringComparison.Ordinal)), culture + ": " + string.Join("|", lines.FindAll(l => l.StartsWith("AimMax", StringComparison.Ordinal))));
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("MaxSubjects = 32768  [LIMIT]", StringComparison.Ordinal)), culture);
                });
        }

        [Test]
        public void Describe_AlsoListsThePerKindValueThresholds_TheOnlyNumbersThatCanBanForALedgerSignal()
        {
            var s = new AntiCheatSettings();
            s.ValueKinds["rare.sword"] = new ValueKindPolicy { Tolerance = 0, FlagAmount = 2, HighConfidenceAmount = 5 };
            foreach (string culture in new[] { "tr-TR", "pt-BR" })
                AcKit.WithCulture(culture, () =>
                {
                    List<string> lines = s.Describe();
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("DefaultValueKind.HighConfidenceAmount = 100000  [PLACEHOLDER]", StringComparison.Ordinal)), culture + ": " + string.Join("|", lines.FindAll(l => l.StartsWith("DefaultValueKind", StringComparison.Ordinal))));
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("DefaultValueKind.Tolerance = 100  [PLACEHOLDER]", StringComparison.Ordinal)), culture);
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("DefaultValueKind.FlagAmount = 1000  [PLACEHOLDER]", StringComparison.Ordinal)), culture);
                    Assert.IsTrue(lines.Exists(l => l.StartsWith("ValueKinds[rare.sword].HighConfidenceAmount = 5  [PLACEHOLDER]", StringComparison.Ordinal)), culture);
                });
            // and a doctor printout (what an operator reads) carries them: no ban threshold is hidden from the person who has to calibrate it
            Assert.IsTrue(new AntiCheatEngine(s).Doctor().Exists(l => l.StartsWith("DefaultValueKind.HighConfidenceAmount", StringComparison.Ordinal)));
        }

        [Test]
        public void EveryNumericPolicyField_IsMarkedAsAPlaceholderOrALimit()
        {
            foreach (FieldInfo f in typeof(ValueKindPolicy).GetFields(BindingFlags.Public | BindingFlags.Instance))
                Assert.IsTrue(f.GetCustomAttributes(typeof(TunableAttribute), false).Length > 0, "ValueKindPolicy." + f.Name + " must say whether it is a measurement or a guess");
        }

        // ============================================================================================ names, ceilings, subjects

        [Test]
        public void EveryEnumValue_HasAFixedName_AndNamesAreLowercaseIdentifiers()
        {
            foreach (DetectorId d in Enum.GetValues(typeof(DetectorId)))
                StringAssert.IsMatch("^[a-z_]+$", AntiCheatNames.Detector(d));
            foreach (AntiCheatAction a in Enum.GetValues(typeof(AntiCheatAction)))
                StringAssert.IsMatch("^[a-z_]+$", AntiCheatNames.Action(a));
            foreach (AntiCheatMode m in Enum.GetValues(typeof(AntiCheatMode)))
                StringAssert.IsMatch("^[a-z_]+$", AntiCheatNames.Mode(m));
            foreach (ScoreComponent c in Enum.GetValues(typeof(ScoreComponent)))
                StringAssert.IsMatch("^[a-z_]+$", AntiCheatNames.Component(c));
            Assert.AreEqual(AntiCheatNames.DetectorCount, Enum.GetValues(typeof(DetectorId)).Length);
            Assert.AreEqual(AntiCheatNames.ComponentCount, Enum.GetValues(typeof(ScoreComponent)).Length);
            Assert.AreEqual("unknown", AntiCheatNames.Detector((DetectorId)200));
            Assert.AreEqual("unknown", AntiCheatNames.Action((AntiCheatAction)200));
            Assert.AreEqual("unknown", AntiCheatNames.Mode((AntiCheatMode)200));
        }

        [Test]
        public void TheCeilings_AreFixedInCode_OnlyTwoComponentsMayKickOrBan()
        {
            var may = new List<ScoreComponent>();
            foreach (ScoreComponent c in Enum.GetValues(typeof(ScoreComponent)))
                if (AntiCheatNames.CeilingOf(c) >= AntiCheatAction.Kick)
                    may.Add(c);
            CollectionAssert.AreEquivalent(new[] { ScoreComponent.InvalidImpossible, ScoreComponent.SourceMajor }, may);
            Assert.AreEqual(AntiCheatAction.Flag, AntiCheatNames.CeilingOf(ScoreComponent.Aim));
            Assert.AreEqual(AntiCheatAction.Flag, AntiCheatNames.CeilingOf(ScoreComponent.InputCadence));
            Assert.AreEqual(AntiCheatAction.Flag, AntiCheatNames.CeilingOf(ScoreComponent.ViewClaim));
            Assert.AreEqual(AntiCheatAction.Flag, AntiCheatNames.CeilingOf(ScoreComponent.MuleGraph));
            Assert.AreEqual(AntiCheatAction.None, AntiCheatNames.CeilingOf(ScoreComponent.InvalidPossible));
            // there is no permanent ban in the action set at all
            CollectionAssert.AreEquivalent(new[] { "None", "Flag", "Kick", "TempBan" }, Enum.GetNames(typeof(AntiCheatAction)));
        }

        [Test]
        public void EveryComponent_BelongsToOneDetector()
        {
            Assert.AreEqual(DetectorId.InvalidRequest, AntiCheatNames.DetectorOf(ScoreComponent.InvalidImpossible));
            Assert.AreEqual(DetectorId.InvalidRequest, AntiCheatNames.DetectorOf(ScoreComponent.InvalidPossible));
            Assert.AreEqual(DetectorId.SourceLedger, AntiCheatNames.DetectorOf(ScoreComponent.SourceMajor));
            Assert.AreEqual(DetectorId.SourceLedger, AntiCheatNames.DetectorOf(ScoreComponent.SourceMinor));
            Assert.AreEqual(DetectorId.MuleGraph, AntiCheatNames.DetectorOf(ScoreComponent.MuleGraph));
            Assert.AreEqual(DetectorId.Aim, AntiCheatNames.DetectorOf(ScoreComponent.Aim));
        }

        [Test]
        public void Subjects_AreOpaqueKeys_ALongOneIsBoundedStably()
        {
            Assert.IsNull(AntiCheatSubject.Normalize(null));
            Assert.IsNull(AntiCheatSubject.Normalize(""));
            string k = "account-key-123";
            Assert.AreSame(k, AntiCheatSubject.Normalize(k), "a normal key is used as it is: no allocation");
            string longKey = new string('a', 500);
            string n1 = AntiCheatSubject.Normalize(longKey);
            Assert.AreEqual(n1, AntiCheatSubject.Normalize(new string('a', 500)), "stable");
            Assert.LessOrEqual(n1.Length, AntiCheatSubject.MaxLength);
            Assert.AreNotEqual(n1, AntiCheatSubject.Normalize(new string('a', 499) + "b"));
            Assert.AreEqual("conn:42", AntiCheatSubject.ForConnection(42));
            Assert.IsTrue(AntiCheatSubject.IsConnection("conn:42"));
            Assert.IsFalse(AntiCheatSubject.IsConnection("acct-42"));
            Assert.IsFalse(AntiCheatSubject.IsConnection(null));
            Assert.AreEqual("", AntiCheatSubject.BoundedKey(null, 10));
            Assert.AreEqual("abc", AntiCheatSubject.BoundedKey("abc", 10));
            Assert.AreEqual("(long)", AntiCheatSubject.BoundedKey(new string('x', 11), 10));
            AcKit.WithCulture("tr-TR", () => Assert.AreEqual("conn:1234567", AntiCheatSubject.ForConnection(1234567), "no thousands separator, whatever the culture"));
        }

        [Test]
        public void TheDecision_IsSmall_AndNothingByDefault()
        {
            AntiCheatDecision none = AntiCheatDecision.None;
            Assert.IsTrue(none.IsNone);
            Assert.AreEqual(AntiCheatAction.None, none.Action);
            Assert.AreEqual(AntiCheatAction.None, none.Suggested);
            Assert.AreEqual("", none.Reason);
            Assert.AreEqual("", none.Subject);
            Assert.AreEqual(0, none.EvidenceId);
            Assert.IsFalse(none.Permanent);
            Assert.IsNotNull(none.ToString());
            var d = new AntiCheatDecision(AntiCheatAction.None, AntiCheatAction.Kick, DetectorId.Aim, "r", 1.5, 1.0, 7, false, false, "who");
            StringAssert.Contains("suggested kick", d.ToString());
            Assert.IsFalse(d.IsNone);
        }

        // ============================================================================================ the catalog: what each detector cannot see

        [Test]
        public void EveryDetector_IsDescribed_WithWhatItCannotSee()
        {
            var seen = new HashSet<DetectorId>();
            foreach (DetectorInfo d in AntiCheatCatalog.Detectors)
            {
                seen.Add(d.Id);
                Assert.GreaterOrEqual(d.Watches.Length, 60, d.Name);
                Assert.GreaterOrEqual(d.CannotSee.Length, 80, d.Name + ": the blind spots are part of the documentation");
                Assert.IsNotNull(d.Name);
            }
            Assert.AreEqual(6, seen.Count);
            Assert.IsFalse(seen.Contains(DetectorId.Operator), "the operator is not a detector");
            foreach (DetectorId id in new[] { DetectorId.InvalidRequest, DetectorId.InputCadence, DetectorId.ViewClaim, DetectorId.Aim, DetectorId.SourceLedger, DetectorId.MuleGraph })
                Assert.IsTrue(seen.Contains(id), id.ToString());
            Assert.IsTrue(AntiCheatCatalog.Describe().Exists(l => l.StartsWith("  CANNOT SEE:", StringComparison.Ordinal)));
        }

        [Test]
        public void TheCatalogsCeilings_MatchTheCode()
        {
            foreach (DetectorInfo d in AntiCheatCatalog.Detectors)
            {
                AntiCheatAction max = AntiCheatAction.None;
                foreach (ScoreComponent c in Enum.GetValues(typeof(ScoreComponent)))
                    if (AntiCheatNames.DetectorOf(c) == d.Id && AntiCheatNames.CeilingOf(c) > max)
                        max = AntiCheatNames.CeilingOf(c);
                Assert.AreEqual(max, d.MayAct, d.Name);
            }
            Assert.AreEqual(AntiCheatAction.Flag, FindInfo(DetectorId.Aim).MayAct, "the aim monitor is report-only forever");
        }

        private static DetectorInfo FindInfo(DetectorId id)
        {
            foreach (DetectorInfo d in AntiCheatCatalog.Detectors)
                if (d.Id == id)
                    return d;
            return null;
        }

        // ============================================================================================ the module is pure

        [Test]
        public void TheModule_DependsOnlyOnTheSharedDiagnosticsContracts()
        {
            Assembly asm = typeof(AntiCheatEngine).Assembly;
            foreach (AssemblyName r in asm.GetReferencedAssemblies())
                StringAssert.DoesNotContain("UnityEngine", r.Name, "pure C#: no UnityEngine");
            foreach (Type t in asm.GetTypes())
            {
                if (t.Namespace != "GameNet.AntiCheat")
                    continue;
                foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                    Assert.IsFalse(f.FieldType.FullName != null && f.FieldType.FullName.StartsWith("GameNet.Security", StringComparison.Ordinal), t.Name + "." + f.Name + " must not depend on the Security module");
            }
        }

        [Test]
        public void TheEventSet_IsClosed_OneStructAndOneReportOverloadPerKind()
        {
            Type[] events = { typeof(InvalidRequestEvent), typeof(InputSampleEvent), typeof(ViewClaimEvent), typeof(AimSampleEvent), typeof(ValueCreatedEvent), typeof(ValueBalanceEvent), typeof(TransferEvent), typeof(LoginEvent) };
            Assert.AreEqual(Enum.GetValues(typeof(AntiCheatEventKind)).Length, events.Length);
            var kinds = new HashSet<AntiCheatEventKind>();
            kinds.Add(new InvalidRequestEvent("a", "r", InvalidRequestTier.Impossible, 1, 1).EventKind);
            kinds.Add(new InputSampleEvent("a", 1, 1, 0).EventKind);
            kinds.Add(new ViewClaimEvent("a", 1, 1).EventKind);
            kinds.Add(new AimSampleEvent("a", 1, 1, true, 1).EventKind);
            kinds.Add(new ValueCreatedEvent("s", "k", 1, "a").EventKind);
            kinds.Add(new ValueBalanceEvent("a", "k", 1).EventKind);
            kinds.Add(new TransferEvent("a", "b", "k", 1).EventKind);
            kinds.Add(new LoginEvent("a", "x", 1).EventKind);
            Assert.AreEqual(8, kinds.Count, "every event type has its own kind");
            foreach (Type t in events)
            {
                Assert.IsTrue(t.IsValueType, t.Name + " is a struct: reporting allocates nothing");
                Assert.IsTrue(Array.Exists(t.GetCustomAttributes(false), a => a.GetType().Name == "IsReadOnlyAttribute"), t.Name + " is a readonly struct");
            }
            MethodInfo[] reports = typeof(IAntiCheatReporter).GetMethods();
            Assert.AreEqual(events.Length, reports.Length, "the reporter interface has one Report overload per event kind and nothing else");
            foreach (Type t in events)
                Assert.IsTrue(Array.Exists(reports, m => m.Name == "Report" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.GetElementType() == t), t.Name);
        }
    }
}
#endif
