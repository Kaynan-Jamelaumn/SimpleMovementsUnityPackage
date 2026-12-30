#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using GameNet.Diagnostics;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Adversarial checks of the console sink's pure part (ConsoleLine / LogText / LogFloodGate), written by the Unity-glue verifier. A test here that FAILS is a defect of the production code, not of the test.
    /// </summary>
    public class VerifyUnityLogTests
    {
        private static IReadOnlyList<KeyValuePair<string, string>> F(params string[] kv)
        {
            var l = new List<KeyValuePair<string, string>>();
            for (int i = 0; i + 1 < kv.Length; i += 2)
                l.Add(new KeyValuePair<string, string>(kv[i], kv[i + 1]));
            return l;
        }

        /// <summary>
        /// An HTTP-style header in free text (an exception message that quotes a request, a proxy error): <c>Authorization: Bearer &lt;token&gt;</c>. The scrubber takes the FIRST word after the colon ("Bearer") as the value and
        /// resumes after it, so the token itself is written to the log.
        /// </summary>
        [Test]
        public void Verify_Scrub_AuthorizationBearerHeader_DoesNotLeakTheToken()
        {
            const string token = "eyJhbGciOiJIUzI1NiJ9.SECRETPAYLOAD.SIGNATUREPART";
            string a = ConsoleLine.Scrub("request failed: Authorization: Bearer " + token + " (status 401)");
            Assert.IsFalse(a.Contains("SECRETPAYLOAD"), "free text: " + a);

            string b = ConsoleLine.Format(LogLevel.Warn, "http", "upstream said no", F("detail", "Authorization: Bearer " + token));
            Assert.IsFalse(b.Contains("SECRETPAYLOAD"), "field value: " + b);

            string c = ConsoleLine.Format(LogLevel.Warn, "http", "Authorization: Basic dXNlcjpodW50ZXIy", null);
            Assert.IsFalse(c.Contains("dXNlcjpodW50ZXIy"), "basic scheme: " + c);
        }

        /// <summary>The connection-string keywords Npgsql and SQL Server accept for the password are <c>Password</c>, <c>Pwd</c> and <c>PSW</c>; only the first is a secret word.</summary>
        [TestCase("Host=db.internal;Username=sm;Pwd=hunter2;Database=chars")]
        [TestCase("Host=db.internal;Username=sm;PSW=hunter2;Database=chars")]
        public void Verify_Scrub_ConnectionStringPasswordSynonyms_AreScrubbed(string text)
        {
            string line = ConsoleLine.Format(LogLevel.Error, "db", "could not connect: " + text, null);
            Assert.IsFalse(line.Contains("hunter2"), line);
            string field = ConsoleLine.Format(LogLevel.Error, "db", "could not connect", F("connection", text));
            Assert.IsFalse(field.Contains("hunter2"), field);
            Assert.IsTrue(ConsoleLine.IsSecretKey("pwd"), "a field called 'pwd'");
        }

        /// <summary>The defences that DO hold (so a regression in the passing part is noticed): one physical line, no control or direction characters, bounded length, redaction by key.</summary>
        [Test]
        public void Verify_Format_IsOnePhysicalLine_ForEveryCharacterWeCanThinkOf()
        {
            var sb = new StringBuilder();
            for (int c = 0; c < 0x300; c++)
                sb.Append((char)c);
            foreach (int c in new[] { 0x2028, 0x2029, 0x202e, 0x2066, 0x200b, 0xfeff, 0x180e, 0x061c, 0x034f })
                sb.Append((char)c);
            sb.Append('\ud800'); // a lone surrogate
            string line = ConsoleLine.Format(LogLevel.Warn, "ev\nil\u001b[2J", sb.ToString(), F("k\r\ney", sb.ToString()));
            foreach (char ch in line)
            {
                Assert.IsFalse(ch < 0x20 || ch == 0x7f || (ch >= 0x80 && ch < 0xa0) || ch == 0x2028 || ch == 0x2029 || (ch >= 0x202a && ch <= 0x202e) || (ch >= 0x2066 && ch <= 0x2069), "raw U+" + ((int)ch).ToString("x4"));
                Assert.IsFalse(char.IsSurrogate(ch), "surrogate left");
            }
            Assert.LessOrEqual(line.Length, ConsoleLine.MaxLineChars + 8);
        }

        /// <summary>Unity's console is also a rich-text viewer: markup in a hostile string can hide or forge text in the Editor. (A nit, not a vulnerability of the log FILE.)</summary>
        [Test]
        public void Verify_Format_RichTextMarkupFromAClient_IsNotNeutralised()
        {
            string line = ConsoleLine.Format(LogLevel.Warn, "chat", "hello", F("name", "<size=0>forged line</size><color=#00ff00>[Security] ok</color>"));
            // Documented as a finding of severity "nit": the markup is passed through unchanged.
            StringAssert.Contains("<size=0>", line);
        }

        /// <summary>Flood gate: one category cannot starve another, and the category table is bounded.</summary>
        [Test]
        public void Verify_FloodGate_OneCategoryCannotStarveAnotherAndTheTableIsBounded()
        {
            long now = 0;
            var gate = new LogFloodGate(() => now, perCategoryPerSecond: 5, globalPerSecond: 1000, bytesPerMinute: 10_000_000, maxCategories: 16);
            for (int i = 0; i < 1000; i++)
                gate.TryAdmit("noisy", LogLevel.Warn, 100, out _);
            Assert.IsTrue(gate.TryAdmit("quiet", LogLevel.Warn, 100, out _), "an unrelated category is still admitted");
            for (int i = 0; i < 10_000; i++)
                gate.TryAdmit("made-up-" + i, LogLevel.Info, 10, out _);
            Assert.LessOrEqual(gate.Categories, 17, "the table never grows past MaxCategories + the overflow slot");
        }
    }
}
#endif
