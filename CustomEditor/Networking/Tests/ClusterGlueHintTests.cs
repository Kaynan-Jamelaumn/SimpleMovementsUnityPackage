#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The hand-off hint: a versioned, capped, invariant-culture text that tolerates hostile input (TryParse never throws).</summary>
    public class ClusterGlueHintTests
    {
        private static void WithCulture(string name, Action a)
        {
            CultureInfo old = Thread.CurrentThread.CurrentCulture;
            CultureInfo oldUi = Thread.CurrentThread.CurrentUICulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo(name);
                Thread.CurrentThread.CurrentUICulture = new CultureInfo(name);
                a();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = old;
                Thread.CurrentThread.CurrentUICulture = oldUi;
            }
        }

        [Test]
        public void RoundTrip_PreservesEveryField()
        {
            var h = new TravelHint(12.5f, -3.25f, 1000.125f, 359.5f, 42, RunEndKind.Completed);
            string text = h.ToText();
            Assert.AreEqual("h1|12.5|-3.25|1000.125|359.5|42|completed", text);
            Assert.IsTrue(TravelHint.TryParse(text, out TravelHint back));
            Assert.AreEqual(h.X, back.X);
            Assert.AreEqual(h.Y, back.Y);
            Assert.AreEqual(h.Z, back.Z);
            Assert.AreEqual(h.Yaw, back.Yaw);
            Assert.AreEqual(42, back.Cycle);
            Assert.AreEqual(RunEndKind.Completed, back.How);
            Assert.AreEqual(text, back.ToText());
        }

        [TestCase("de-DE")]
        [TestCase("fr-FR")]
        [TestCase("ar-SA")]
        [TestCase("tr-TR")]
        [TestCase("ru-RU")]
        [TestCase("ja-JP")]
        [TestCase("hi-IN")]
        [TestCase("fa-IR")]
        public void TheFormat_IsInvariant_UnderNonEnglishCultures(string culture)
        {
            WithCulture(culture, () =>
            {
                var h = new TravelHint(1234.5678f, -0.001f, 3.5e-5f, 90f, 7, RunEndKind.Failed);
                string text = h.ToText();
                Assert.AreEqual(new TravelHint(1234.5678f, -0.001f, 3.5e-5f, 90f, 7, RunEndKind.Failed).ToText(), text);
                StringAssert.DoesNotContain(",", text.Replace("|", ""), "no decimal comma");
                foreach (char c in text)
                    Assert.IsTrue(c < 128, "ASCII only under " + culture + ": " + text);
                Assert.IsTrue(TravelHint.TryParse(text, out TravelHint back), text);
                Assert.AreEqual(1234.5678f, back.X);
                Assert.AreEqual(-0.001f, back.Y);
                Assert.AreEqual(3.5e-5f, back.Z);
                Assert.IsTrue(TravelHint.TryParse("h1|1.5|2.5|3.5|4.5|1|left", out back));
                Assert.AreEqual(1.5f, back.X);
                Assert.IsFalse(TravelHint.TryParse("h1|1,5|2.5|3.5|4.5|1|left", out _), "a decimal comma is not the wire's number");
            });
        }

        [Test]
        public void TheNeutralHint_IsWrittenInsteadOfTextThatWouldNotParse()
        {
            var bad = new TravelHint(float.NaN, 0, 0, 0, 1, RunEndKind.Left);
            Assert.IsTrue(TravelHint.TryParse(bad.ToText(), out TravelHint back));
            Assert.AreEqual(0f, back.X);
            Assert.AreEqual(-1, back.Cycle);
            Assert.IsFalse(bad.IsValid());
            Assert.IsFalse(new TravelHint(0, 0, 0, 0, TravelHint.MaxCycle + 1, RunEndKind.Left).IsValid());
            Assert.IsFalse(new TravelHint(TravelHint.MaxCoordinate * 2, 0, 0, 0, 1, RunEndKind.Left).IsValid());
            Assert.IsFalse(new TravelHint(0, 0, 0, 0, 1, (RunEndKind)99).IsValid());
            Assert.IsTrue(TravelHint.TryParse(new TravelHint(0, 0, 0, 0, 1, (RunEndKind)99).ToText(), out _));
        }

        public static IEnumerable<string> Hostile()
        {
            yield return null;
            yield return "";
            yield return " ";
            yield return "h1";
            yield return "h1|";
            yield return "h1||||||";
            yield return "h2|1|2|3|4|5|left";
            yield return "H1|1|2|3|4|5|left";
            yield return "h1|1|2|3|4|5";
            yield return "h1|1|2|3|4|5|left|extra";
            yield return "h1|NaN|2|3|4|5|left";
            yield return "h1|Infinity|2|3|4|5|left";
            yield return "h1|-Infinity|2|3|4|5|left";
            yield return "h1|1e39|2|3|4|5|left";
            yield return "h1|1e400|2|3|4|5|left";
            yield return "h1|1000001|2|3|4|5|left";
            yield return "h1|-1000001|2|3|4|5|left";
            yield return "h1|1|2|3|4|-2|left";
            yield return "h1|1|2|3|4|1000000001|left";
            yield return "h1|1|2|3|4|99999999999999999999|left";
            yield return "h1|1|2|3|4|1.5|left";
            yield return "h1|1|2|3|4|0x10|left";
            yield return "h1|0x10|2|3|4|5|left";
            yield return "h1|1 |2|3|4|5|left";
            yield return "h1| 1|2|3|4|5|left";
            yield return "h1|1|2|3|4|5|LEFT";
            yield return "h1|1|2|3|4|5|";
            yield return "h1|1|2|3|4|5|sideways";
            yield return "h1|1|2|3|4|5|left\u0000";
            yield return "h1|١|2|3|4|5|left";            // an Arabic-Indic digit
            yield return "h1|１|2|3|4|5|left";            // a full-width digit
            yield return "h1|1,000|2|3|4|5|left";
            yield return "h1|1_0|2|3|4|5|left";
            yield return "h1|$1|2|3|4|5|left";
            yield return "h1|(1)|2|3|4|5|left";
            yield return "h1|1.2.3|2|3|4|5|left";
            yield return "h1|--1|2|3|4|5|left";
            yield return "h1|1e|2|3|4|5|left";
            yield return "h1|e5|2|3|4|5|left";
            yield return "h1|" + new string('9', 17) + "|2|3|4|5|left";
            yield return new string('h', 129);
            yield return "h1|1|2|3|4|5|left" + new string(' ', 120);
            yield return "{\"h\":1}";
            yield return "h1\n1|2|3|4|5|left";
        }

        [TestCaseSource(nameof(Hostile))]
        public void TryParse_Refuses_AndNeverThrows(string text)
        {
            TravelHint h = null;
            bool ok = true;
            Assert.DoesNotThrow(() => ok = TravelHint.TryParse(text, out h));
            Assert.IsFalse(ok, text);
            Assert.IsNotNull(h, "a neutral hint is returned, never null");
            Assert.IsTrue(h.IsValid());
            Assert.AreEqual(0f, h.X);
        }

        [Test]
        public void TheLongestAcceptedText_IsWithinTheCap()
        {
            var h = new TravelHint(-999999.99f, -999999.99f, -999999.99f, -999999.99f, 999999999, RunEndKind.Completed);
            Assert.LessOrEqual(h.ToText().Length, TravelHint.MaxChars);
            Assert.IsTrue(TravelHint.TryParse(h.ToText(), out _));
        }

        [Test]
        public void Fuzz_RandomTexts_NeverThrow_AndEveryAcceptedTextRoundTrips()
        {
            string alphabet = "h1|0123456789.-+eE NaIfty,١１\u0000$()_xleftcompdsil";
            int accepted = 0;
            for (int seed = 1; seed <= 60_000; seed++)
            {
                var rnd = new Random(seed);
                string text;
                if (rnd.Next(3) == 0)
                {
                    // near-valid: mutate a good text
                    var chars = new TravelHint(rnd.Next(-500, 500) / 8f, rnd.Next(-500, 500) / 8f, rnd.Next(-500, 500) / 8f, rnd.Next(0, 360), rnd.Next(-1, 100), (RunEndKind)rnd.Next(1, 5)).ToText().ToCharArray();
                    for (int m = rnd.Next(0, 3); m > 0; m--)
                        chars[rnd.Next(chars.Length)] = alphabet[rnd.Next(alphabet.Length)];
                    text = new string(chars);
                }
                else
                {
                    var sb = new StringBuilder();
                    for (int i = rnd.Next(0, 40); i > 0; i--)
                        sb.Append(alphabet[rnd.Next(alphabet.Length)]);
                    text = sb.ToString();
                }
                try
                {
                    if (TravelHint.TryParse(text, out TravelHint h))
                    {
                        accepted++;
                        Assert.IsTrue(h.IsValid(), "seed " + seed);
                        Assert.IsTrue(TravelHint.TryParse(h.ToText(), out TravelHint again), "seed " + seed + ": " + text);
                        Assert.AreEqual(h.ToText(), again.ToText(), "seed " + seed);
                        Assert.LessOrEqual(h.ToText().Length, TravelHint.MaxChars);
                    }
                }
                catch (AssertionException)
                {
                    throw;
                }
                catch (Exception e)
                {
                    Assert.Fail("seed " + seed + " threw " + e.GetType().Name + " for [" + text + "]");
                }
            }
            TestContext.WriteLine("hint fuzz: 60000 texts, " + accepted + " accepted");
            Assert.Greater(accepted, 1000);
        }

        [Test]
        public void ToString_IsTheText()
        {
            var h = new TravelHint(1, 2, 3, 4, 5, RunEndKind.Left);
            Assert.AreEqual(h.ToText(), h.ToString());
        }
    }
}
#endif
