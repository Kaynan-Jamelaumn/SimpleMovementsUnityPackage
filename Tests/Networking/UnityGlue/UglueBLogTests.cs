#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Diagnostics;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The Unity console's last gate: redaction, one physical line, a length cap, and a flood gate per category.</summary>
    public class ConsoleLineTests
    {
        private static IReadOnlyList<KeyValuePair<string, string>> F(params string[] kv)
        {
            var l = new List<KeyValuePair<string, string>>();
            for (int i = 0; i + 1 < kv.Length; i += 2)
                l.Add(new KeyValuePair<string, string>(kv[i], kv[i + 1]));
            return l;
        }

        [TestCase("password")]
        [TestCase("Password")]
        [TestCase("secret")]
        [TestCase("token")]
        [TestCase("session_token")]
        [TestCase("Session-Token")]
        [TestCase("pepper")]
        [TestCase("privatekey")]
        [TestCase("private_key")]
        [TestCase("PrivateKey")]
        [TestCase("proof")]
        [TestCase("cookie")]
        [TestCase("grant")]
        [TestCase("grantId")]
        [TestCase("apiKey")]
        [TestCase("Authorization")]
        [TestCase("resume.token")]
        [TestCase("credential")]
        [TestCase("redirect secret")]
        public void SecretKeysAreRedacted(string key)
        {
            string line = ConsoleLine.Format(LogLevel.Warn, "acct", "login", F(key, "hunter2-the-value", "user", "ada"));
            Assert.IsFalse(line.Contains("hunter2"), line);
            StringAssert.Contains(key + "=***", line);
            StringAssert.Contains("user=ada", line);
        }

        [TestCase("nonce")]
        [TestCase("name")]
        [TestCase("character")]
        [TestCase("reason")]
        [TestCase("count")]
        public void OrdinaryKeysAreNotRedacted_AndANonceIsFine(string key)
        {
            string line = ConsoleLine.Format(LogLevel.Info, "x", "m", F(key, "visible"));
            StringAssert.Contains(key + "=visible", line);
        }

        [Test]
        public void SecretsInsideFreeTextAreScrubbed()
        {
            foreach (string text in new[]
            {
                "login failed with password=hunter2 for ada",
                "bad request {\"password\":\"hunter2\",\"user\":\"ada\"}",
                "token: hunter2, retrying",
                "PASSWORD = 'hunter2'",
                "(secret=hunter2)",
                "x privateKey=hunter2;y",
                "passwordHash=hunter2 ok",
                "Cookie:hunter2",
            })
            {
                string line = ConsoleLine.Format(LogLevel.Error, "c", text, null);
                Assert.IsFalse(line.Contains("hunter2"), text + " -> " + line);
                StringAssert.Contains("***", line);
            }
            // the same in a field VALUE under an innocent key
            string v = ConsoleLine.Format(LogLevel.Warn, "c", "m", F("detail", "exception said pepper=hunter2 again"));
            Assert.IsFalse(v.Contains("hunter2"), v);
        }

        [Test]
        public void ScrubLeavesPlainTextAndEmptyValuesAlone()
        {
            Assert.AreEqual("a normal line about tokens and passwords", ConsoleLine.Scrub("a normal line about tokens and passwords"));
            Assert.AreEqual("password=", ConsoleLine.Scrub("password="));
            Assert.AreEqual("password= ", ConsoleLine.Scrub("password= "));
            Assert.AreEqual("", ConsoleLine.Scrub(null));
            Assert.AreEqual("nonce=abc", ConsoleLine.Scrub("nonce=abc"));
        }

        [Test]
        public void TheLineIsOnePhysicalLine_WhateverTheInput()
        {
            string line = ConsoleLine.Format(LogLevel.Warn, "ca\ntegory", "hello\nFORGED [Security] line\r\n\u001b[31mred\u202e", F("k\ney", "v\nx\u0000y\u2028z"));
            foreach (char c in line)
            {
                Assert.IsFalse(c < 0x20, "control character in: " + line);
                Assert.IsFalse(c == 0x7f || c == 0x2028 || c == 0x2029 || (c >= 0x202a && c <= 0x202e), "separator or override in: " + line);
            }
            StringAssert.Contains("\\n", line);
        }

        [Test]
        public void TheLineIsCapped_ErrorsAllowedMore()
        {
            string huge = new string('a', 100_000);
            string warn = ConsoleLine.Format(LogLevel.Warn, "c", huge, F("k", huge));
            string err = ConsoleLine.Format(LogLevel.Error, "c", huge, F("k", huge));
            Assert.LessOrEqual(warn.Length, ConsoleLine.MaxLineChars + 8);
            Assert.LessOrEqual(err.Length, ConsoleLine.MaxErrorLineChars + 8);
            Assert.Greater(err.Length, warn.Length);
            StringAssert.EndsWith("...", warn);
        }

        [Test]
        public void ManyFieldsAreCounted_NotAllWritten()
        {
            var fields = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < 500; i++)
                fields.Add(new KeyValuePair<string, string>("k" + i, "v" + i));
            string line = ConsoleLine.Format(LogLevel.Info, "c", "m", fields);
            StringAssert.Contains("k0=v0", line);
            Assert.IsFalse(line.Contains("k499"), "the 500th field is not written");
        }

        [Test]
        public void ASecretThatIsNotInAKeyedFieldButInSealedFreeText_IsScrubbedBySeal()
        {
            string sealedLine = ConsoleLine.Seal("[Persistence] connection string Password=hunter2;Host=db\nnext line");
            Assert.IsFalse(sealedLine.Contains("hunter2"));
            Assert.IsFalse(sealedLine.Contains("\n"));
        }

        [Test]
        public void FormattingHostileInputNeverThrows_Fuzz()
        {
            var rng = new Random(20240601);
            string alphabet = "abc =:;,'\"\\{}()[]\n\r\t\u0000\u001b\u202e\ud800password token secret proof=cookie:grant";
            for (int round = 0; round < 3000; round++)
            {
                var sb = new System.Text.StringBuilder();
                int n = rng.Next(0, 300);
                for (int i = 0; i < n; i++)
                    sb.Append(alphabet[rng.Next(alphabet.Length)]);
                string text = sb.ToString();
                string line = null;
                Assert.DoesNotThrow(() => line = ConsoleLine.Format((LogLevel)rng.Next(0, 5), text, text, F(text, text, "password", text)));
                Assert.LessOrEqual(line.Length, ConsoleLine.MaxErrorLineChars + 8);
                foreach (char c in line)
                    Assert.IsFalse(c < 0x20);
                Assert.DoesNotThrow(() => ConsoleLine.Scrub(text));
            }
        }
    }

    public class LogFloodGateTests
    {
        private long now;
        private LogFloodGate Gate(int perCategory = 5, int global = 1000, long bytes = 1_000_000, int categories = 16) =>
            new LogFloodGate(() => now, perCategory, global, bytes, categories);

        [Test]
        public void ACategoryGetsItsRateEachSecond_TheRestIsCounted()
        {
            LogFloodGate g = Gate(perCategory: 5);
            int admitted = 0;
            for (int i = 0; i < 100; i++)
                if (g.TryAdmit("net", LogLevel.Warn, 50, out _))
                    admitted++;
            Assert.AreEqual(5, admitted);
            Assert.AreEqual(95, g.Refused);
            now += 1000;
            Assert.IsTrue(g.TryAdmit("net", LogLevel.Warn, 50, out long suppressed));
            Assert.AreEqual(95, suppressed, "the next line carries the number of lines left out");
            Assert.IsTrue(g.TryAdmit("net", LogLevel.Warn, 50, out suppressed));
            Assert.AreEqual(0, suppressed);
        }

        [Test]
        public void OneFloodingCategoryDoesNotStarveAnother()
        {
            LogFloodGate g = Gate(perCategory: 5);
            for (int i = 0; i < 1000; i++)
                g.TryAdmit("spam", LogLevel.Info, 10, out _);
            Assert.IsTrue(g.TryAdmit("quiet", LogLevel.Info, 10, out _));
        }

        [Test]
        public void ErrorsAndSecurityEventsGetMore_ButStillBounded()
        {
            LogFloodGate g = Gate(perCategory: 5);
            int info = 0, err = 0;
            for (int i = 0; i < 50; i++)
                if (g.TryAdmit("a", LogLevel.Info, 10, out _)) info++;
            now += 1000;
            for (int i = 0; i < 50; i++)
                if (g.TryAdmit("a", LogLevel.Error, 10, out _)) err++;
            Assert.AreEqual(5, info);
            Assert.AreEqual(10, err);
        }

        [Test]
        public void TheGlobalRateBoundsAllCategoriesTogether()
        {
            LogFloodGate g = Gate(perCategory: 50, global: 30, categories: 200);
            int admitted = 0;
            for (int i = 0; i < 200; i++)
                if (g.TryAdmit("c" + (i % 100), LogLevel.Info, 10, out _))
                    admitted++;
            Assert.AreEqual(30, admitted);
        }

        [Test]
        public void TheMinuteBudgetBoundsTheDiskWhateverTheRate()
        {
            LogFloodGate g = Gate(perCategory: 100, global: 100, bytes: 100_000);
            long written = 0;
            // 10 minutes of the maximum permitted rate with 1000-character lines
            for (int second = 0; second < 600; second++)
            {
                now = second * 1000L;
                for (int i = 0; i < 100; i++)
                    if (g.TryAdmit("hostile", LogLevel.Warn, 1000, out _))
                        written += 1000;
            }
            // the floor of 1024 bytes a minute means at most 100 KB a minute: 10 minutes <= 1 MB (plus one line)
            Assert.LessOrEqual(written, 10 * 100_000 + 1000);
            Assert.Greater(g.RefusedForBudget, 0);
        }

        [Test]
        public void TheCategoryTableIsBounded_AMadeUpCategoryCannotGrowIt()
        {
            LogFloodGate g = Gate(categories: 16);
            for (int i = 0; i < 10_000; i++)
                g.TryAdmit("player-" + i, LogLevel.Info, 10, out _);
            Assert.LessOrEqual(g.Categories, 17, "16 categories and one shared overflow slot");
        }

        [Test]
        public void TheEndOfAFloodIsReportedEvenIfNoFurtherLineComes()
        {
            LogFloodGate g = Gate(perCategory: 2);
            for (int i = 0; i < 10; i++)
                g.TryAdmit("flood", LogLevel.Warn, 10, out _);
            Assert.AreEqual(0, g.TakeSuppressed().Count, "still inside the window of the flood");
            now += 1500;
            List<KeyValuePair<string, long>> left = g.TakeSuppressed();
            Assert.AreEqual(1, left.Count);
            Assert.AreEqual("flood", left[0].Key);
            Assert.AreEqual(8, left[0].Value);
            Assert.AreEqual(0, g.TakeSuppressed().Count, "reported once");
        }

        [Test]
        public void AClockThatGoesBackNeverLocksAnyoneOut()
        {
            LogFloodGate g = Gate(perCategory: 1);
            now = 100_000;
            Assert.IsTrue(g.TryAdmit("a", LogLevel.Info, 10, out _));
            Assert.IsFalse(g.TryAdmit("a", LogLevel.Info, 10, out _));
            now = 5; // stepped back
            Assert.IsTrue(g.TryAdmit("a", LogLevel.Info, 10, out _));
        }

        [Test]
        public void ManyThreadsAtOnce_NeverExceedTheLimit()
        {
            LogFloodGate g = new LogFloodGate(() => 0, perCategoryPerSecond: 50, globalPerSecond: 10_000, bytesPerMinute: 100_000_000, maxCategories: 8);
            int admitted = 0;
            var threads = new List<Thread>();
            for (int t = 0; t < 8; t++)
            {
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 1000; i++)
                        if (g.TryAdmit("same", LogLevel.Info, 10, out _))
                            Interlocked.Increment(ref admitted);
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                th.Join();
            Assert.AreEqual(50, admitted);
        }
    }
}
#endif
