#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The "effects" section (timed effects, ability cooldowns, temporary traits): what a relog keeps, and that it keeps no more than that. The rules are plain C# (<see cref="TimedStateRules"/>);
    /// the routine model these tests use is the status managers' own: a procedural effect gives one tick at its start and one every tick while it runs, each of amount × tick / duration.
    /// </summary>
    public class PersistenceTimedStateTests
    {
        // ------------------------------------------------------------------ a model of StatusManager.ApplyEffectRoutine (ideal ticks: k·tick < duration)
        private static int Ticks(double duration, double tick) => (int)Math.Ceiling(duration / tick - 1e-4);
        private static double PerTick(double amount, double duration, double tick) => amount / (duration / tick);
        private static double Total(double amount, double duration, double tick) => Ticks(duration, tick) * PerTick(amount, duration, tick);
        /// <summary>What a procedural effect has given <paramref name="elapsed"/> seconds after its start (the tick at its start included).</summary>
        private static double GivenBy(double amount, double duration, double tick, double elapsed)
        {
            int all = Ticks(duration, tick);
            int given = Math.Min(all, (int)Math.Floor(Math.Max(0, elapsed) / tick + 1e-4) + 1);
            return given * PerTick(amount, duration, tick);
        }

        private static SavedEffect Effect(float amount, float duration, float remaining, float tick, bool procedural, bool modifier, bool stackable = false) => new SavedEffect
        {
            owner = "Health", routine = "ApplyHpEffectRoutine", name = "Herbal Salve", amount = amount, duration = duration, remaining = remaining, tick = tick,
            procedural = procedural, modifier = modifier, stackable = stackable,
        };

        private static List<TimedStateRules.ResumePart> Plan(SavedEffect e)
        {
            var parts = new List<TimedStateRules.ResumePart>();
            int n = TimedStateRules.Plan(e, parts);
            Assert.AreEqual(parts.Count, n, "Plan returns how many parts it added");
            return parts;
        }

        // ------------------------------------------------------------------ the section is one the database takes
        [Test]
        public void TheEffectsSection_IsOnTheAllowList_WithLimitsBelowTheCap()
        {
            Assert.AreEqual("effects", GameSections.Effects);
            CollectionAssert.Contains(GameSections.All, GameSections.Effects);
            CollectionAssert.Contains(SectionPolicy.GameSections, GameSections.Effects);
            Assert.IsTrue(SectionPolicy.ForGame().AllowedNames.Contains(GameSections.Effects));
            Assert.IsTrue(CharacterRules.IsValidSectionName(GameSections.Effects));
            JsonLimits l = SectionLimits.JsonFor(GameSections.Effects);
            Assert.IsNotNull(l, "the section is shape-checked before JsonUtility reads it");
            Assert.LessOrEqual(l.MaxChars, SectionPolicy.DefaultMaxSectionBytes);
            Assert.LessOrEqual(l.MaxDepth, JsonLimits.HardMaxDepth);
            Assert.GreaterOrEqual(l.MaxArrayItems, Math.Max(TimedStateRules.MaxEffects, Math.Max(TimedStateRules.MaxCooldowns, TimedStateRules.MaxTraits)));
        }

        private static string F(float f) => f.ToString("R", CultureInfo.InvariantCulture);

        /// <summary>The fullest section the game can write, in the shape Unity's JsonUtility writes it.</summary>
        private static string Fullest()
        {
            string longName = new string('n', TimedStateRules.MaxNameChars);
            string longId = new string('i', TimedStateRules.MaxIdChars);
            var b = new StringBuilder("{\"version\":1,\"savedUnixMs\":1765500000000,\"effects\":[");
            for (int i = 0; i < TimedStateRules.MaxEffects; i++)
                b.Append(i > 0 ? "," : "").Append("{\"owner\":\"BodyHeat\",\"routine\":\"ApplyStaminaDamageFactorEffectRoutine\",\"name\":\"").Append(longName)
                 .Append("\",\"amount\":").Append(F(-123456.789f)).Append(",\"duration\":").Append(F(604799.9f)).Append(",\"remaining\":").Append(F(302400.12f))
                 .Append(",\"tick\":").Append(F(0.02f)).Append(",\"procedural\":true,\"stackable\":false,\"modifier\":true}");
            b.Append("],\"cooldowns\":[");
            for (int i = 0; i < TimedStateRules.MaxCooldowns; i++)
                b.Append(i > 0 ? "," : "").Append("{\"ability\":\"").Append(longId).Append("\",\"slot\":").Append(i).Append(",\"cooling\":true,\"phaseRemaining\":").Append(F(1.5e-3f))
                 .Append(",\"phaseLength\":").Append(F(30f)).Append(",\"charges\":99,\"rechargeRemaining\":").Append(F(86399.99f)).Append(",\"lockedRemaining\":").Append(F(12.25f)).Append("}");
            b.Append("],\"traits\":[");
            for (int i = 0; i < TimedStateRules.MaxTraits; i++)
                b.Append(i > 0 ? "," : "").Append("{\"trait\":\"").Append(longId).Append("\",\"remaining\":").Append(F(3600f)).Append("}");
            return b.Append("]}").ToString();
        }

        [Test]
        public void TheFullestSectionTheGameWrites_PassesItsLimits_AndHostileShapesDoNot()
        {
            string full = Fullest();
            Assert.IsTrue(SectionLimits.Accepts(GameSections.Effects, full, out string problem), problem);
            Assert.IsTrue(SectionLimits.Accepts(GameSections.Effects, "{\"version\":1,\"savedUnixMs\":0,\"effects\":[],\"cooldowns\":[],\"traits\":[]}", out problem), problem);
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Effects, "{\"effects\":[" + string.Join(",", Enumerable.Repeat("{}", 5000)) + "]}", out _), "a list far beyond the caps");
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Effects, "{\"a\":{\"b\":{\"c\":{\"d\":{\"e\":1}}}}}", out _), "nesting the game never writes");
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Effects, "{\"effects\":[{\"name\":\"" + new string('x', 5000) + "\"}]}", out _), "a string far beyond a name");
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Effects, "{\"effects\":[{\"amount\":NaN}]}", out _));
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Effects, new string(' ', 70 * 1024) + "{}", out _));
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Effects, null, out _));
        }

        // ------------------------------------------------------------------ names and numbers
        [Test]
        public void Identifiers_RoutineNames_AndTextAreStrict()
        {
            Assert.IsTrue(TimedStateRules.IsIdentifier("Health"));
            Assert.IsTrue(TimedStateRules.IsIdentifier("_x9"));
            Assert.IsFalse(TimedStateRules.IsIdentifier("9x"));
            Assert.IsFalse(TimedStateRules.IsIdentifier("Body Heat"));
            Assert.IsFalse(TimedStateRules.IsIdentifier("a.b"));
            Assert.IsFalse(TimedStateRules.IsIdentifier(""));
            Assert.IsFalse(TimedStateRules.IsIdentifier(null));
            Assert.IsFalse(TimedStateRules.IsIdentifier(new string('a', 65)));

            Assert.IsTrue(TimedStateRules.IsRoutineName("ApplyHpRegenEffectRoutine"));
            Assert.IsTrue(TimedStateRules.IsRoutineName("ApplyWeightIncreaseEffectRoutine"));
            Assert.IsFalse(TimedStateRules.IsRoutineName("ApplyRoutine"), "nothing between the two words");
            Assert.IsFalse(TimedStateRules.IsRoutineName("Update"));
            Assert.IsFalse(TimedStateRules.IsRoutineName("ApplyDamage"));
            Assert.IsFalse(TimedStateRules.IsRoutineName("<AddHp>b__12_0"), "a lambda's generated name");
            Assert.IsFalse(TimedStateRules.IsRoutineName("Apply Hp Routine"));

            Assert.IsTrue(TimedStateRules.IsCleanText("Poison (Nightshade)", 96));
            Assert.IsTrue(TimedStateRules.IsCleanText("Veneno \ud83d\udc0d", 96), "a paired surrogate is a character");
            Assert.IsFalse(TimedStateRules.IsCleanText("line\nbreak", 96));
            Assert.IsFalse(TimedStateRules.IsCleanText("nul\u0000", 96));
            Assert.IsFalse(TimedStateRules.IsCleanText("del\u007f", 96));
            Assert.IsFalse(TimedStateRules.IsCleanText("half \ud83d", 96));
            Assert.IsFalse(TimedStateRules.IsCleanText("\udc0d half", 96));
            Assert.IsFalse(TimedStateRules.IsCleanText(new string('x', 97), 96));
            Assert.IsFalse(TimedStateRules.IsCleanText("", 96));
        }

        [Test]
        public void AnEffectTheGameCouldNotHaveMade_IsNotSane()
        {
            Assert.IsTrue(TimedStateRules.IsSane(Effect(50, 10, 4, 1, true, false)));
            Assert.IsTrue(TimedStateRules.IsSane(Effect(-30, 60, 60, 0, false, true)), "a debuff, applied at once, untouched");
            Assert.IsFalse(TimedStateRules.IsSane((SavedEffect)null));
            Assert.IsFalse(TimedStateRules.IsSane(Effect(float.NaN, 10, 4, 1, true, false)));
            Assert.IsFalse(TimedStateRules.IsSane(Effect(1e7f, 10, 4, 1, true, false)), "an amount beyond any the game makes");
            Assert.IsFalse(TimedStateRules.IsSane(Effect(5, float.PositiveInfinity, 4, 1, true, false)));
            Assert.IsFalse(TimedStateRules.IsSane(Effect(5, 0, 0, 1, true, false)), "no length");
            Assert.IsFalse(TimedStateRules.IsSane(Effect(5, TimedStateRules.MaxSeconds + 1, 4, 1, true, false)), "longer than a week");
            Assert.IsFalse(TimedStateRules.IsSane(Effect(5, 10, 11, 1, true, false)), "more left than its length");
            Assert.IsFalse(TimedStateRules.IsSane(Effect(5, 10, -1, 1, true, false)));
            Assert.IsFalse(TimedStateRules.IsSane(Effect(5, 10, 4, 0.001f, true, false)), "a tick of a thousandth of a second would run thousands of times a second");
            Assert.IsFalse(TimedStateRules.IsSane(Effect(5, 10, 4, 4000, false, false)));
            SavedEffect e = Effect(5, 10, 4, 1, true, false);
            e.routine = "Kill";
            Assert.IsFalse(TimedStateRules.IsSane(e), "only an effect routine may be started");
            e = Effect(5, 10, 4, 1, true, false);
            e.owner = "Health; drop";
            Assert.IsFalse(TimedStateRules.IsSane(e));
            e = Effect(5, 10, 4, 1, true, false);
            e.name = "two\r\nlines";
            Assert.IsFalse(TimedStateRules.IsSane(e));
        }

        // ------------------------------------------------------------------ what comes back
        [Test]
        public void AnEffectThatAddedItsAmountAtItsStart_IsNotStartedAgain_ItIsInTheVitals()
        {
            CollectionAssert.IsEmpty(Plan(Effect(80, 30, 20, 1, procedural: false, modifier: false)), "an instant heal that then only waited: starting it again would heal twice");
        }

        [Test]
        public void AModifierAppliedAtOnce_ComesBackWhole_ForTheTimeItHadLeft()
        {
            List<TimedStateRules.ResumePart> p = Plan(Effect(0.5f, 60, 20, 1, procedural: false, modifier: true, stackable: true));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(0.5f, p[0].amount, 1e-6);
            Assert.AreEqual(20f, p[0].duration, 1e-6);
            Assert.IsFalse(p[0].procedural);
            Assert.IsTrue(p[0].stackable, "stackable as it was");
        }

        [Test]
        public void AnEffectSpreadOverTicks_ComesBackWithTheTicksItOwed_EachTheSameSize()
        {
            // 100 over 10 s, a tick a second: 10 ticks of 10. Saved 4.5 s in: ticks 0..4 given (50), 5 owed
            List<TimedStateRules.ResumePart> p = Plan(Effect(100, 10, 5.5f, 1, procedural: true, modifier: false));
            Assert.AreEqual(1, p.Count);
            Assert.IsTrue(p[0].procedural);
            Assert.AreEqual(5f, p[0].duration, 1e-5, "five ticks fit in five seconds");
            Assert.AreEqual(50f, p[0].amount, 1e-4);
            Assert.AreEqual(5, Ticks(p[0].duration, p[0].tick));
            Assert.AreEqual(10.0, PerTick(p[0].amount, p[0].duration, p[0].tick), 1e-4, "each tick as big as before");

            // saved exactly on a tick (5 s in): that tick counts as given
            p = Plan(Effect(100, 10, 5f, 1, procedural: true, modifier: false));
            Assert.AreEqual(40f, p[0].amount, 1e-4);

            // nothing owed after the last tick
            CollectionAssert.IsEmpty(Plan(Effect(100, 10, 0.5f, 1, procedural: true, modifier: false)));
            CollectionAssert.IsEmpty(Plan(Effect(100, 10, 0.01f, 1, procedural: true, modifier: false)));
            CollectionAssert.IsEmpty(Plan(Effect(100, 10, 0f, 1, procedural: true, modifier: false)));

            // a tick due in the effect's last instant is still owed: 100 over 4.03 s, a tick a second (ticks at 0..4), saved at 3.99 s, before the tick at 4
            p = Plan(Effect(100, 4.03f, 0.04f, 1, procedural: true, modifier: false));
            Assert.AreEqual(1, p.Count);
            Assert.AreEqual(1, Ticks(p[0].duration, p[0].tick));
            Assert.AreEqual(PerTick(100, 4.03, 1), Total(p[0].amount, p[0].duration, p[0].tick), 1e-3);
            // a modifier with that little left is about to be given back: not started again
            CollectionAssert.IsEmpty(Plan(Effect(0.5f, 60, 0.04f, 1, procedural: false, modifier: true)));
            CollectionAssert.IsEmpty(Plan(Effect(0.5f, 60, 0.04f, 1, procedural: true, modifier: true)));
        }

        [Test]
        public void ALengthThatIsNotAWholeNumberOfTicks_ComesBackTheSameWay()
        {
            // 100 over 10 s, a tick every 3 s: the managers give ticks at 0, 3, 6, 9 of 30 each (120 in all: the routine's own arithmetic, kept as it is)
            Assert.AreEqual(120.0, Total(100, 10, 3), 1e-6);
            foreach (float elapsed in new[] { 0.5f, 1f, 2f, 3.5f, 5.9f, 6f, 8.99f })
            {
                List<TimedStateRules.ResumePart> p = Plan(Effect(100, 10, 10 - elapsed, 3, procedural: true, modifier: false));
                double resumed = p.Sum(x => Total(x.amount, x.duration, x.tick));
                Assert.AreEqual(120.0, GivenBy(100, 10, 3, elapsed) + resumed, 1e-3, "at " + elapsed);
                foreach (TimedStateRules.ResumePart x in p)
                {
                    Assert.LessOrEqual(x.duration, 10 - elapsed + 1e-4, "never longer than the time it had left");
                    Assert.AreEqual(30.0, PerTick(x.amount, x.duration, x.tick), 1e-3);
                }
            }
        }

        [Test]
        public void AModifierThatBuildsUp_ComesBackAsWhatItHeld_PlusTheTicksStillToCome()
        {
            // a heal factor building up 1 a second to 10 over 10 s; saved 4.5 s in: it held 5
            List<TimedStateRules.ResumePart> p = Plan(Effect(10, 10, 5.5f, 1, procedural: true, modifier: true));
            Assert.AreEqual(2, p.Count);
            Assert.IsFalse(p[0].procedural);
            Assert.AreEqual(5f, p[0].amount, 1e-4, "what it held, at once");
            Assert.AreEqual(5.5f, p[0].duration, 1e-5, "until the effect's own end");
            Assert.IsTrue(p[1].procedural);
            Assert.IsTrue(p[1].stackable, "the second part must not replace the first");
            Assert.AreEqual(5.0, Total(p[1].amount, p[1].duration, p[1].tick), 1e-4, "the build-up still to come");
            Assert.LessOrEqual(p[1].duration, 5.5f);
            Assert.AreEqual(10.0, p[0].amount + Total(p[1].amount, p[1].duration, p[1].tick), 1e-4, "at its height it holds what the original would have");
        }

        [Test]
        public void ARandomEffectSavedAtARandomMoment_GivesExactlyWhatItOwed()
        {
            var rng = new Random(20261212);
            for (int i = 0; i < 20_000; i++)
            {
                float tick = (float)(0.05 + rng.NextDouble() * 5);
                float duration = (float)(tick * (1 + rng.NextDouble() * 40));
                float amount = (float)((rng.NextDouble() - 0.5) * 2000);
                float elapsed = (float)(rng.NextDouble() * duration);
                float remaining = duration - elapsed;
                List<TimedStateRules.ResumePart> p = Plan(Effect(amount, duration, remaining, tick, procedural: true, modifier: false));
                double resumed = p.Sum(x => Total(x.amount, x.duration, x.tick));
                double expected = Total(amount, duration, tick) - GivenBy(amount, duration, tick, elapsed);
                Assert.AreEqual(expected, resumed, Math.Max(1e-3, Math.Abs(PerTick(amount, duration, tick)) * 1e-3), $"#{i}: {amount} over {duration}s, tick {tick}, saved at {elapsed}");
                foreach (TimedStateRules.ResumePart x in p)
                    Assert.LessOrEqual(x.duration, remaining + 1e-3, $"#{i}");
            }
        }

        [Test]
        public void RelogEverySecond_DuringAHeal_DoesNotHealMore_AndDuringAPoison_DoesNotHurtLess()
        {
            foreach (float amount in new[] { 100f, -100f })
            {
                // the effect as the managers would track it, saved and resumed again and again
                float cur = amount, dur = 10f, tick = 1f;
                float elapsedInPart = 0f;
                double given = 0;
                var rng = new Random(7);
                for (int relog = 0; relog < 200 && dur > 0f; relog++)
                {
                    float played = (float)Math.Min(dur, 0.2 + rng.NextDouble() * 1.3);
                    elapsedInPart = played;
                    given += GivenBy(cur, dur, tick, elapsedInPart);
                    List<TimedStateRules.ResumePart> p = Plan(Effect(cur, dur, dur - elapsedInPart, tick, procedural: true, modifier: false));
                    if (p.Count == 0)
                        break;
                    cur = p[0].amount;
                    dur = p[0].duration;
                }
                Assert.AreEqual(amount, given, 1e-3, amount > 0 ? "a heal relogged over and over heals exactly its amount" : "a poison relogged over and over hurts exactly its amount");
            }
        }

        [Test]
        public void AnInsaneEntry_PlansNothing()
        {
            CollectionAssert.IsEmpty(Plan(Effect(float.NaN, 10, 4, 1, true, true)));
            CollectionAssert.IsEmpty(Plan(null));
            SavedEffect e = Effect(5, 10, 4, 1, true, true);
            e.routine = "Destroy";
            CollectionAssert.IsEmpty(Plan(e));
            Assert.AreEqual(0, TimedStateRules.Plan(Effect(5, 10, 4, 1, true, false), null));
        }

        // ------------------------------------------------------------------ cooldowns run on the wall clock
        private static SavedCooldown Cooldown(bool cooling = false, float phase = 0f, int charges = 1, float recharge = 0f, float locked = 0f) => new SavedCooldown
        {
            ability = "0f8e2c1d9a7b4e3f8c6d5a4b3c2d1e0f", slot = 2, cooling = cooling, phaseRemaining = phase, phaseLength = cooling ? 30f : 0f,
            charges = charges, rechargeRemaining = recharge, lockedRemaining = locked,
        };

        [Test]
        public void ACooldown_KeepsRunningWhileThePlayerIsAway()
        {
            TimedStateRules.CooldownNow n = TimedStateRules.Age(Cooldown(cooling: true, phase: 30f, charges: 1), 1, 30f, 10);
            Assert.IsTrue(n.cooling);
            Assert.AreEqual(20f, n.phaseRemaining, 1e-4);
            Assert.AreEqual(30f, n.phaseLength, 1e-4);
            n = TimedStateRules.Age(Cooldown(cooling: true, phase: 30f, charges: 1), 1, 30f, 40);
            Assert.IsFalse(n.cooling, "it ended while the player was away");
            Assert.AreEqual(0f, n.phaseRemaining);
            n = TimedStateRules.Age(Cooldown(locked: 100f), 1, 30f, 30);
            Assert.AreEqual(70f, n.lockedRemaining, 1e-4);
            n = TimedStateRules.Age(Cooldown(locked: 100f), 1, 30f, 100);
            Assert.AreEqual(0f, n.lockedRemaining, "a relog never resets a cooldown, and never extends one either");
        }

        [Test]
        public void Charges_ComeBackForEveryRechargeThatEndedWhileAway()
        {
            void Check(int charges, float recharge, double away, int wantCharges, float wantRecharge)
            {
                TimedStateRules.AdvanceCharges(charges, 3, recharge, 20f, away, out int c, out float r);
                Assert.AreEqual(wantCharges, c, $"charges after {away}s");
                Assert.AreEqual(wantRecharge, r, 1e-3, $"recharge left after {away}s");
            }
            Check(1, 5f, 0, 1, 5f);
            Check(1, 5f, 6, 2, 19f);
            Check(1, 5f, 24.9, 2, 0.1f);
            Check(1, 5f, 25, 3, 0f);
            Check(1, 5f, 1e9, 3, 0f);
            Check(0, 0f, 0, 0, 20f); // a missing charge with no timer: its recharge started at the save
            Check(0, 0f, 45, 2, 15f);
            Check(-1, 0f, 0, 3, 0f); // not counted: full
            Check(7, 0f, 0, 3, 0f);  // more than the slot holds now: clamped
            TimedStateRules.AdvanceCharges(1, 3, 5f, 0f, 0, out int full, out float none);
            Assert.AreEqual(3, full, "no recharge length: everything is back");
            Assert.AreEqual(0f, none);
            TimedStateRules.AdvanceCharges(1, 3, float.NaN, 20f, double.NaN, out int c2, out float r2);
            Assert.AreEqual(1, c2);
            Assert.AreEqual(20f, r2, 1e-4);
        }

        [Test]
        public void AMissingCharge_NeverComesBackWithoutATimer()
        {
            // the slot restarts a missing charge's WHOLE recharge when it finds no timer: the aged state always carries one
            TimedStateRules.CooldownNow n = TimedStateRules.Age(Cooldown(charges: 0, recharge: 10f), 2, 10f, 10.0);
            Assert.AreEqual(1, n.charges);
            Assert.GreaterOrEqual(n.rechargeRemaining, 0.01f);
            n = TimedStateRules.Age(Cooldown(charges: 0, recharge: 10f), 2, 10f, 20.0);
            Assert.AreEqual(2, n.charges);
            Assert.AreEqual(0f, n.rechargeRemaining);
            n = TimedStateRules.Age(Cooldown(charges: 0, recharge: 10f), 2, 10f, 10.0 - 1e-9);
            Assert.AreEqual(0, n.charges);
            Assert.AreEqual(0.01f, n.rechargeRemaining, "a sliver of a recharge left is kept as a timer, not lost");
        }

        [Test]
        public void TheAwayTime_IsZeroWhenUnknownOrBackwards_AndCapped()
        {
            Assert.AreEqual(0.0, TimedStateRules.AwaySeconds(0, 1_765_500_000_000));
            Assert.AreEqual(0.0, TimedStateRules.AwaySeconds(1_765_500_000_000, 1_765_400_000_000), "a clock that went backwards");
            Assert.AreEqual(90.0, TimedStateRules.AwaySeconds(1_765_500_000_000, 1_765_500_090_000), 1e-9);
            Assert.AreEqual(TimedStateRules.MaxAwaySeconds, TimedStateRules.AwaySeconds(1, long.MaxValue));
            Assert.AreEqual(0f, TimedStateRules.AfterAway(5f, 10));
            Assert.AreEqual(5f, TimedStateRules.AfterAway(5f, -10), "negative away time counts as none");
            Assert.AreEqual(0f, TimedStateRules.AfterAway(float.NaN, 0));
            Assert.AreEqual(5f, TimedStateRules.RemainingOf(10f, 5f));
            Assert.AreEqual(10f, TimedStateRules.RemainingOf(10f, -3f));
            Assert.AreEqual(0f, TimedStateRules.RemainingOf(10f, 30f));
            Assert.AreEqual(0f, TimedStateRules.RemainingOf(float.NaN, 1f));
        }

        // ------------------------------------------------------------------ a record written by something else
        [Test]
        public void Sanitize_DropsWhatTheGameCouldNotHaveWritten_AndCapsEveryList()
        {
            var d = new TimedStateData { savedUnixMs = -5 };
            for (int i = 0; i < 70; i++)
                d.effects.Add(Effect(5, 10, 4, 1, true, false));
            d.effects.Insert(3, Effect(float.NaN, 10, 4, 1, true, false));
            d.effects.Insert(5, null);
            d.cooldowns.Add(Cooldown(cooling: true, phase: 3f));
            d.cooldowns.Add(Cooldown(cooling: true, phase: 4f)); // the same slot again
            var other = Cooldown(charges: 0, recharge: 4f);
            other.slot = 3;
            d.cooldowns.Add(other);
            var bad = Cooldown();
            bad.phaseRemaining = float.PositiveInfinity;
            d.cooldowns.Add(bad);
            d.traits.Add(new SavedTimedTrait { trait = "Adrenaline", remaining = 30f });
            d.traits.Add(new SavedTimedTrait { trait = "", remaining = 30f });
            d.traits.Add(new SavedTimedTrait { trait = "Forever", remaining = TimedStateRules.MaxSeconds * 2 });
            int dropped = TimedStateRules.Sanitize(d);
            Assert.AreEqual(TimedStateRules.MaxEffects, d.effects.Count);
            Assert.IsTrue(d.effects.All(TimedStateRules.IsSane));
            Assert.AreEqual(2, d.cooldowns.Count, "one per slot");
            Assert.AreEqual(3f, d.cooldowns[0].phaseRemaining, "the first one kept");
            Assert.AreEqual(1, d.traits.Count);
            Assert.AreEqual(0, d.savedUnixMs);
            Assert.AreEqual((72 - TimedStateRules.MaxEffects) + 2 + 2, dropped);

            var empty = new TimedStateData { effects = null, cooldowns = null, traits = null };
            Assert.AreEqual(0, TimedStateRules.Sanitize(empty));
            Assert.IsNotNull(empty.effects);
            Assert.IsNotNull(empty.cooldowns);
            Assert.IsNotNull(empty.traits);
            Assert.AreEqual(0, TimedStateRules.Sanitize(null));
        }

        [Test]
        public void ACooldownOrTraitTheGameCouldNotHaveMade_IsNotSane()
        {
            Assert.IsTrue(TimedStateRules.IsSane(Cooldown(cooling: true, phase: 3f)));
            var c = Cooldown();
            c.charges = TimedStateRules.MaxCharges + 1;
            Assert.IsFalse(TimedStateRules.IsSane(c));
            c = Cooldown();
            c.slot = 300;
            Assert.IsFalse(TimedStateRules.IsSane(c));
            c = Cooldown();
            c.lockedRemaining = -1f;
            Assert.IsFalse(TimedStateRules.IsSane(c));
            c = Cooldown();
            c.ability = "line\nbreak";
            Assert.IsFalse(TimedStateRules.IsSane(c));
            Assert.IsFalse(TimedStateRules.IsSane((SavedCooldown)null));
            Assert.IsTrue(TimedStateRules.IsSane(new SavedTimedTrait { trait = "Berserk", remaining = 12f }));
            Assert.IsFalse(TimedStateRules.IsSane(new SavedTimedTrait { trait = "Berserk", remaining = float.NaN }));
            Assert.IsFalse(TimedStateRules.IsSane(new SavedTimedTrait { trait = new string('t', 129), remaining = 12f }));
            Assert.IsFalse(TimedStateRules.IsSane((SavedTimedTrait)null));
        }
    }
}
#endif
