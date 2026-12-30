#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// What a section must look like before the game parses it. The text comes from a database a compromised node could have written: every length and count is bounded, nothing throws, and a state the game itself writes always passes.
    /// </summary>
    public class SectionShapeTests
    {
        private static readonly Random Rng = new Random(424242);

        // ------------------------------------------------------------------ a writer of the injury layout, mirroring InjuryController.CaptureSave (the test of the contract)
        private static byte[] InjuryState(int parts, int injuries, int immunities, string label = "bandaged", float condition = 0.75f)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)1);
                w.Write(parts);
                for (int i = 0; i < parts; i++)
                {
                    w.Write("part" + i);
                    w.Write(condition);
                    w.Write(i % 3 == 0);
                    w.Write(i % 3 == 0 ? "part" + (i + 1) : "");
                }
                w.Write(injuries);
                for (int i = 0; i < injuries; i++)
                {
                    w.Write("part" + (i % Math.Max(1, parts)));
                    w.Write("cut");
                    w.Write((byte)(i % 4));
                    w.Write((byte)1);
                    w.Write(12.5f); w.Write(1.5f); w.Write(2.5f); w.Write(0.25f);
                    w.Write((byte)3);
                    w.Write(0.5f); w.Write(1f); w.Write(0.1f);
                    w.Write(label);
                    w.Write((byte)2);
                }
                w.Write(immunities);
                for (int i = 0; i < immunities; i++)
                {
                    w.Write("flu" + i);
                    w.Write(300f);
                }
                w.Flush();
                return ms.ToArray();
            }
        }

        [Test]
        public void AStateTheGameWrites_AlwaysPasses()
        {
            foreach ((int p, int i, int m) in new[] { (0, 0, 0), (1, 0, 0), (20, 0, 0), (20, 5, 2), (30, 40, 10), (InjurySaveShape.MaxParts, InjurySaveShape.MaxInjuries / 8, 20) })
            {
                byte[] bytes = InjuryState(p, i, m);
                Assert.IsTrue(InjurySaveShape.Validate(bytes, out string problem), $"{p}/{i}/{m}: {problem}");
                string text = SectionBytes.Encode(bytes, InjurySaveShape.MaxBytes);
                Assert.IsNotNull(text);
                Assert.IsTrue(SectionLimits.Accepts(GameSections.Injuries, text, out problem), problem);
            }
        }

        [Test]
        public void AnInjuryStateThatIsWrong_IsRefusedWithAReason()
        {
            byte[] good = InjuryState(10, 3, 2);
            Assert.IsTrue(InjurySaveShape.Validate(good, out _));

            byte[] wrongVersion = (byte[])good.Clone();
            wrongVersion[0] = 2;
            Assert.IsFalse(InjurySaveShape.Validate(wrongVersion, out string p1));
            StringAssert.Contains("version", p1);

            byte[] truncated = good.Take(good.Length - 3).ToArray();
            Assert.IsFalse(InjurySaveShape.Validate(truncated, out string p2));
            StringAssert.Contains("early", p2);

            byte[] trailing = good.Concat(new byte[] { 1, 2, 3 }).ToArray();
            Assert.IsFalse(InjurySaveShape.Validate(trailing, out string p3));
            StringAssert.Contains("trailing", p3);

            Assert.IsFalse(InjurySaveShape.Validate(InjuryState(InjurySaveShape.MaxParts + 1, 0, 0), out string p4));
            StringAssert.Contains("body parts", p4);
            Assert.IsFalse(InjurySaveShape.Validate(InjuryState(1, InjurySaveShape.MaxInjuries + 1, 0), out string p5), "the file would be over the size cap first or the count: either way it is refused");
            Assert.IsFalse(InjurySaveShape.Validate(InjuryState(1, 1, 0, label: new string('x', InjurySaveShape.MaxLabelBytes + 1)), out string p6));
            StringAssert.Contains("label", p6);
            Assert.IsFalse(InjurySaveShape.Validate(InjuryState(1, 1, 0, condition: float.NaN), out string p7));
            StringAssert.Contains("condition", p7);
            Assert.IsFalse(InjurySaveShape.Validate(InjuryState(1, 1, 0, condition: float.PositiveInfinity), out _));
            Assert.IsFalse(InjurySaveShape.Validate(InjuryState(1, 1, 0, condition: 1e30f), out _));
            Assert.IsFalse(InjurySaveShape.Validate(null, out _));
            Assert.IsFalse(InjurySaveShape.Validate(new byte[0], out _));
        }

        [Test]
        public void ANegativeOrHugeCountIsRefused_NotAllocated()
        {
            byte[] good = InjuryState(2, 0, 0);
            foreach (int count in new[] { -1, int.MinValue, int.MaxValue, 1_000_000, 4097 })
            {
                byte[] bad = (byte[])good.Clone();
                BitConverter.GetBytes(count).CopyTo(bad, 1);
                Assert.IsFalse(InjurySaveShape.Validate(bad, out string problem), count + " parts");
                Assert.IsNotEmpty(problem);
            }
        }

        [Test]
        public void AStringLengthThatLiesIsRefused()
        {
            // a string whose 7-bit length says 2 GB, and one whose length runs past the end
            var evil = new List<byte> { 1, 1, 0, 0, 0 };
            evil.AddRange(new byte[] { 0xff, 0xff, 0xff, 0xff, 0x07 });
            evil.AddRange(Enumerable.Repeat((byte)'a', 40));
            Assert.IsFalse(InjurySaveShape.Validate(evil.ToArray(), out string p1));
            StringAssert.Contains("too long", p1);
            var endless = new List<byte> { 1, 1, 0, 0, 0, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80 };
            endless.AddRange(Enumerable.Repeat((byte)0, 20));
            Assert.IsFalse(InjurySaveShape.Validate(endless.ToArray(), out string p2));
            StringAssert.Contains("malformed", p2);
        }

        [Test]
        public void TheInjuryValidatorSurvivesRandomBytes_MutationsAndTruncations()
        {
            byte[] good = InjuryState(12, 6, 3);
            int passed = 0;
            for (int round = 0; round < 20_000; round++)
            {
                byte[] data;
                switch (round % 4)
                {
                    case 0:
                        data = new byte[Rng.Next(0, 400)];
                        Rng.NextBytes(data);
                        break;
                    case 1:
                        data = (byte[])good.Clone();
                        for (int k = 0; k < 1 + Rng.Next(4); k++)
                            data[Rng.Next(data.Length)] = (byte)Rng.Next(256);
                        break;
                    case 2:
                        data = good.Take(Rng.Next(0, good.Length)).ToArray();
                        break;
                    default:
                        data = good.Concat(new byte[Rng.Next(1, 8)]).ToArray();
                        break;
                }
                bool ok = false;
                Assert.DoesNotThrow(() => ok = InjurySaveShape.Validate(data, out _));
                if (ok)
                    passed++;
            }
            Assert.Less(passed, 20_000);
            Assert.IsTrue(InjurySaveShape.Validate(good, out _));
        }

        // ------------------------------------------------------------------ base64
        [Test]
        public void Base64IsStrict_AndBoundedBeforeItIsDecoded()
        {
            byte[] data = { 1, 2, 3, 4, 5, 6, 7 };
            string text = SectionBytes.Encode(data, 100);
            Assert.IsTrue(SectionBytes.TryDecode(text, 100, out byte[] back, out _));
            CollectionAssert.AreEqual(data, back);
            Assert.IsNull(SectionBytes.Encode(new byte[101], 100));
            Assert.IsNull(SectionBytes.Encode(null, 100));
            foreach (string bad in new[] { "", null, "AAA", "AA A", "AA==AA==", "A===", "AAA=\n", "AAAA ", "@@@@", "AAAA" + new string('A', 400), "====", "AA=A" })
                Assert.IsFalse(SectionBytes.TryDecode(bad, 100, out _, out _), "[" + bad + "]");
            Assert.IsFalse(SectionBytes.TryDecode(new string('A', 4000), 100, out _, out string tooLong));
            StringAssert.Contains("longer", tooLong);
        }

        [Test]
        public void Base64OfRandomTextNeverThrows_Fuzz()
        {
            string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/= \n-_\u0000\u00e9";
            for (int round = 0; round < 20_000; round++)
            {
                var sb = new StringBuilder();
                int n = Rng.Next(0, 80);
                for (int i = 0; i < n; i++)
                    sb.Append(alphabet[Rng.Next(alphabet.Length)]);
                Assert.DoesNotThrow(() => SectionBytes.TryDecode(sb.ToString(), 40, out _, out _));
            }
        }

        // ------------------------------------------------------------------ JSON
        private static readonly JsonLimits Small = new JsonLimits { MaxChars = 4096, MaxDepth = 5, MaxArrayItems = 10, MaxObjectKeys = 10, MaxStringChars = 50, MaxTokens = 200, MaxNumberChars = 12 };

        [TestCase("{}")]
        [TestCase("[]")]
        [TestCase("  {\"a\":1,\"b\":[1,2,3],\"c\":{\"d\":\"x\\n\\u00e9\\\"\"}}  ")]
        [TestCase("{\"x\":-0.5e-3,\"y\":1E+5,\"z\":0,\"t\":true,\"f\":false,\"n\":null}")]
        [TestCase("\"a string\"")]
        [TestCase("12")]
        public void WellFormedJsonWithinTheLimitsPasses(string json)
        {
            Assert.IsTrue(BoundedJson.Check(json, Small, out string problem), problem);
        }

        [TestCase("", "the text ends early")]
        [TestCase("{", "")]
        [TestCase("{\"a\":}", "")]
        [TestCase("{\"a\":1,}", "")]
        [TestCase("{a:1}", "key")]
        [TestCase("[1,2", "")]
        [TestCase("[1 2]", "")]
        [TestCase("{\"a\":NaN}", "unexpected")]
        [TestCase("{\"a\":Infinity}", "")]
        [TestCase("{\"a\":-Infinity}", "number")]
        [TestCase("{\"a\":01}", "")]
        [TestCase("{\"a\":1.}", "")]
        [TestCase("{\"a\":.5}", "")]
        [TestCase("{\"a\":1e}", "")]
        [TestCase("{\"a\":\"\\q\"}", "escape")]
        [TestCase("{\"a\":\"\\u12\"}", "")]
        [TestCase("{\"a\":\"\\uZZZZ\"}", "hex")]
        [TestCase("{\"a\":\"line\nbreak\"}", "control")]
        [TestCase("{\"a\":1} extra", "after")]
        [TestCase("{\"a\":1}{\"b\":2}", "after")]
        [TestCase("{\"a\":tru}", "")]
        [TestCase("\u0000", "")]
        public void MalformedJsonIsRefused(string json, string reasonFragment)
        {
            Assert.IsFalse(BoundedJson.Check(json, Small, out string problem), json);
            Assert.IsNotEmpty(problem);
            if (reasonFragment.Length > 0)
                StringAssert.Contains(reasonFragment, problem);
        }

        [Test]
        public void AnUnpairedSurrogateInsideAStringIsRefused()
        {
            string high = "{\"a\":\"" + (char)0xD800 + "\"}";
            string low = "{\"a\":\"" + (char)0xDC00 + "x\"}";
            string pair = "{\"a\":\"" + char.ConvertFromUtf32(0x1F600) + "\"}";
            Assert.IsFalse(BoundedJson.Check(high, Small, out string p1));
            StringAssert.Contains("surrogate", p1);
            Assert.IsFalse(BoundedJson.Check(low, Small, out _));
            Assert.IsTrue(BoundedJson.Check(pair, Small, out string p2), p2);
        }

        [Test]
        public void EveryLimitIsEnforced()
        {
            Assert.IsFalse(BoundedJson.Check("[[[[[[1]]]]]]", Small, out string deep), "depth");
            StringAssert.Contains("deep", deep);
            Assert.IsTrue(BoundedJson.Check("[[[[[1]]]]]", Small, out _), "depth 5 is allowed");
            Assert.IsFalse(BoundedJson.Check("[1,2,3,4,5,6,7,8,9,10,11]", Small, out string items), "items");
            StringAssert.Contains("items", items);
            Assert.IsFalse(BoundedJson.Check("{" + string.Join(",", Enumerable.Range(0, 11).Select(i => "\"k" + i + "\":1")) + "}", Small, out string keys), "keys");
            StringAssert.Contains("keys", keys);
            Assert.IsFalse(BoundedJson.Check("\"" + new string('a', 60) + "\"", Small, out string str), "string");
            StringAssert.Contains("string", str);
            Assert.IsFalse(BoundedJson.Check("1234567890123", Small, out string num), "number");
            StringAssert.Contains("number", num);
            Assert.IsFalse(BoundedJson.Check("[" + string.Join(",", Enumerable.Repeat("[1,2,3,4,5,6,7,8,9]", 10)) + "]", new JsonLimits { MaxChars = 4096, MaxDepth = 5, MaxArrayItems = 10, MaxTokens = 50 }, out string tokens), "tokens");
            StringAssert.Contains("values", tokens);
            Assert.IsFalse(BoundedJson.Check(new string(' ', 5000) + "{}", Small, out string size), "chars");
            StringAssert.Contains("characters", size);
            Assert.IsFalse(BoundedJson.Check(null, Small, out _));
        }

        [Test]
        public void ADepthBombDoesNotOverflowTheStack()
        {
            string bomb = new string('[', 200_000) + new string(']', 200_000);
            Assert.IsFalse(BoundedJson.Check(bomb, new JsonLimits { MaxChars = 1_000_000, MaxDepth = 100_000 }, out string problem));
            StringAssert.Contains("deep", problem, "the checker's own hard depth stops it, whatever the caller allowed");
            string objects = string.Concat(Enumerable.Repeat("{\"a\":", 100_000)) + "1" + new string('}', 100_000);
            Assert.IsFalse(BoundedJson.Check(objects, new JsonLimits { MaxChars = 10_000_000, MaxDepth = 1_000_000 }, out _));
        }

        [Test]
        public void ARandomOrMutatedTextNeverThrows_Fuzz()
        {
            string seed = "{\"version\":1,\"runes\":[{\"id\":\"a\",\"v\":1.5e-3,\"ok\":true,\"s\":\"x\\u00e9\\n\"},null],\"soul\":{\"n\":-12}}";
            string alphabet = "{}[]\",:\\/ \n\ttruefalsn0123456789.eE+-uabc\ud800\u0000";
            int accepted = 0;
            for (int round = 0; round < 30_000; round++)
            {
                string text;
                if (round % 3 == 0)
                {
                    var sb = new StringBuilder();
                    int n = Rng.Next(0, 120);
                    for (int i = 0; i < n; i++)
                        sb.Append(alphabet[Rng.Next(alphabet.Length)]);
                    text = sb.ToString();
                }
                else if (round % 3 == 1)
                {
                    var chars = seed.ToCharArray();
                    for (int k = 0; k < 1 + Rng.Next(3); k++)
                        chars[Rng.Next(chars.Length)] = alphabet[Rng.Next(alphabet.Length)];
                    text = new string(chars);
                }
                else
                    text = seed.Substring(0, Rng.Next(0, seed.Length));
                bool ok = false;
                Assert.DoesNotThrow(() => ok = BoundedJson.Check(text, JsonLimits_Runes, out _));
                if (ok)
                    accepted++;
            }
            Assert.IsTrue(BoundedJson.Check(seed, JsonLimits_Runes, out string problem), problem);
            Assert.Less(accepted, 30_000);
        }

        private static JsonLimits JsonLimits_Runes => SectionLimits.JsonFor(GameSections.Runes);

        // ------------------------------------------------------------------ the policy per section
        [Test]
        public void EverySectionTheGameWritesIsOnTheDatabasesAllowList_AndHasAValidName()
        {
            var policy = SectionPolicy.ForGame();
            foreach (string name in GameSections.All)
            {
                Assert.IsTrue(CharacterRules.IsValidSectionName(name), name);
                Assert.IsTrue(policy.AllowedNames.Contains(name), name + " is missing from SectionPolicy.GameSections");
            }
            CollectionAssert.AreEquivalent(SectionPolicy.GameSections, GameSections.All);
            var set = new SaveSet();
            set.Sections[GameSections.Injuries] = "AAAA";
            set.Sections[GameSections.Runes] = "{}";
            Assert.AreEqual(DbStatus.Ok, policy.CheckSet(set, out string message), message);
            set.Sections["invented"] = "x";
            Assert.AreEqual(DbStatus.PolicyViolation, policy.CheckSet(set, out _));
        }

        [Test]
        public void EverySectionHasLimitsBelowTheDatabasesCap()
        {
            foreach (string name in GameSections.All)
            {
                JsonLimits l = SectionLimits.JsonFor(name);
                if (l == null)
                    continue;
                Assert.LessOrEqual(l.MaxChars, SectionPolicy.DefaultMaxSectionBytes, name);
                Assert.LessOrEqual(l.MaxDepth, JsonLimits.HardMaxDepth, name);
            }
            Assert.IsNull(SectionLimits.JsonFor(GameSections.Injuries));
            Assert.IsNull(SectionLimits.JsonFor(SectionNames.Card));
        }

        [Test]
        public void ARuneSoulTheGameWrites_PassesItsLimits_AndHostileOnesDoNot()
        {
            // the shape Unity's JsonUtility writes for RuneSoulState (lists of objects, floats, strings)
            var runes = new StringBuilder("{\"version\":6,\"soul\":{\"initialized\":true,\"integrity\":100.0,\"deepDamage\":0.0},\"runes\":[");
            for (int i = 0; i < 300; i++)
                runes.Append(i > 0 ? "," : "").Append("{\"instanceId\":\"r").Append(i).Append("\",\"definition\":\"fire\",\"level\":3,\"xp\":1.25E-05}");
            runes.Append("],\"pendingEnergy\":0.0,\"grimoireSerial\":\"abc123\",\"grimoireGiven\":true}");
            Assert.IsTrue(SectionLimits.Accepts(GameSections.Runes, runes.ToString(), out string problem), problem);

            string manyRunes = "{\"runes\":[" + string.Join(",", Enumerable.Repeat("{}", 5000)) + "]}";
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Runes, manyRunes, out _), "more runes than any soul could hold");
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Runes, "{\"soul\":{\"integrity\":NaN}}", out _));
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Runes, "{\"a\":\"\u0000\"}", out _), "a NUL is refused as the database refuses it");
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Runes, new string('x', 300_000), out _));
            Assert.IsFalse(SectionLimits.Accepts(GameSections.Runes, null, out _));
        }

        [Test]
        public void TheWalletAndInventorySectionsAreCheckedToo()
        {
            Assert.IsTrue(SectionLimits.Accepts(SectionNames.Wallet, "{\"version\":1,\"balances\":[{\"currency\":\"gold\",\"amount\":1200}],\"unknown\":[]}", out string p1), p1);
            Assert.IsFalse(SectionLimits.Accepts(SectionNames.Wallet, "{\"balances\":[" + string.Join(",", Enumerable.Repeat("{\"amount\":1}", 600)) + "]}", out _));
            Assert.IsFalse(SectionLimits.Accepts(SectionNames.Wallet, "{\"balances\":[{\"amount\":Infinity}]}", out _));
            Assert.IsTrue(SectionLimits.Accepts(SectionNames.Inventory, "{\"version\":1,\"snapshot\":{\"stacks\":[{\"itemId\":\"sword\",\"count\":1}]},\"runtime\":[],\"unresolved\":[]}", out string p2), p2);
            Assert.IsFalse(SectionLimits.Accepts(SectionNames.Vitals, "{\"health\":1,\"x\":" + new string('1', 100) + "}", out _));
        }
    }
}
#endif
