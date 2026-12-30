#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Adversarial checks of the pure section guards (SectionLimits, BoundedJson, SectionBytes, InjurySaveShape), written by the Unity-glue verifier.
    /// </summary>
    public class VerifyUnitySectionTests
    {
        private static readonly JsonLimits Wide = new JsonLimits { MaxChars = 1 << 20, MaxDepth = 64, MaxArrayItems = 100_000, MaxObjectKeys = 100_000, MaxStringChars = 1 << 20, MaxTokens = 1_000_000, MaxNumberChars = 4096 };

        /// <summary>
        /// The strict reference parser of the differential test. It is hand-written (RFC 8259, plus what a UTF-16 text needs: no lone surrogate, no raw control character in a string, nesting at most 64 deep, nothing after the
        /// value) because the framework's own strict parser (System.Text.Json) is not part of Unity's profile and this file compiles inside the Unity Editor. Where the framework has System.Text.Json, a second test
        /// (<c>Verify_TheStrictReference_AgreesWithSystemTextJson</c>) proves on the same corpus that this reference says exactly what the framework's parser says, so the oracle itself is checked.
        /// </summary>
        private static bool Reference(string json) => UglueStrictJson.IsValid(json, 64);

        private sealed class UglueStrictJson
        {
            private readonly string s;
            private readonly int maxDepth;
            private int i;

            private UglueStrictJson(string text, int maxDepth)
            {
                s = text;
                this.maxDepth = maxDepth;
            }

            public static bool IsValid(string text, int maxDepth)
            {
                if (text == null)
                    return false;
                var p = new UglueStrictJson(text, maxDepth);
                p.Space();
                if (!p.Value(0))
                    return false;
                p.Space();
                return p.i == p.s.Length;
            }

            private void Space()
            {
                while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r'))
                    i++;
            }

            private bool Value(int depth)
            {
                if (i >= s.Length)
                    return false;
                switch (s[i])
                {
                    case '{': return Obj(depth + 1);
                    case '[': return Arr(depth + 1);
                    case '"': return Str();
                    case 't': return Word("true");
                    case 'f': return Word("false");
                    case 'n': return Word("null");
                    default: return Num();
                }
            }

            private bool Word(string w)
            {
                if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0)
                    return false;
                i += w.Length;
                return true;
            }

            private bool Obj(int depth)
            {
                if (depth > maxDepth)
                    return false;
                i++; // {
                Space();
                if (i < s.Length && s[i] == '}')
                {
                    i++;
                    return true;
                }
                while (true)
                {
                    Space();
                    if (i >= s.Length || s[i] != '"' || !Str())
                        return false;
                    Space();
                    if (i >= s.Length || s[i] != ':')
                        return false;
                    i++;
                    Space();
                    if (!Value(depth))
                        return false;
                    Space();
                    if (i >= s.Length)
                        return false;
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == '}')
                    {
                        i++;
                        return true;
                    }
                    return false;
                }
            }

            private bool Arr(int depth)
            {
                if (depth > maxDepth)
                    return false;
                i++; // [
                Space();
                if (i < s.Length && s[i] == ']')
                {
                    i++;
                    return true;
                }
                while (true)
                {
                    Space();
                    if (!Value(depth))
                        return false;
                    Space();
                    if (i >= s.Length)
                        return false;
                    if (s[i] == ',')
                    {
                        i++;
                        continue;
                    }
                    if (s[i] == ']')
                    {
                        i++;
                        return true;
                    }
                    return false;
                }
            }

            private bool Str()
            {
                i++; // opening quote
                while (i < s.Length)
                {
                    char c = s[i];
                    if (c == '"')
                    {
                        i++;
                        return true;
                    }
                    if (c < 0x20)
                        return false;
                    if (c == '\\')
                    {
                        i++;
                        if (i >= s.Length)
                            return false;
                        char e = s[i];
                        if (e == 'u')
                        {
                            if (i + 4 >= s.Length)
                                return false;
                            for (int k = 1; k <= 4; k++)
                                if (!Uri.IsHexDigit(s[i + k]))
                                    return false;
                            i += 5;
                            continue;
                        }
                        if ("\"\\/bfnrt".IndexOf(e) < 0)
                            return false;
                        i++;
                        continue;
                    }
                    if (char.IsHighSurrogate(c))
                    {
                        if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1]))
                            return false; // a lone surrogate is not text
                        i += 2;
                        continue;
                    }
                    if (char.IsLowSurrogate(c))
                        return false;
                    i++;
                }
                return false; // no closing quote
            }

            private bool Num()
            {
                int start = i;
                if (i < s.Length && s[i] == '-')
                    i++;
                if (i >= s.Length)
                    return false;
                if (s[i] == '0')
                    i++;
                else if (s[i] >= '1' && s[i] <= '9')
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                        i++;
                else
                    return false;
                if (i < s.Length && s[i] == '.')
                {
                    i++;
                    int d = i;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                        i++;
                    if (i == d)
                        return false;
                }
                if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
                {
                    i++;
                    if (i < s.Length && (s[i] == '+' || s[i] == '-'))
                        i++;
                    int d = i;
                    while (i < s.Length && s[i] >= '0' && s[i] <= '9')
                        i++;
                    if (i == d)
                        return false;
                }
                return i > start;
            }
        }

#if NET5_0_OR_GREATER
        /// <summary>The framework's strict parser, where the framework has one (not in Unity): the oracle of the oracle.</summary>
        private static bool FrameworkStrict(string json)
        {
            try
            {
                using (System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions { MaxDepth = 64 }))
                    return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>The hand-written reference says what the framework's strict parser says, on the same corpus the differential test uses (and on hand-picked edge cases).</summary>
        [Test]
        public void Verify_TheStrictReference_AgreesWithSystemTextJson()
        {
            string[] edge =
            {
                "", " ", "{", "}", "[", "]", "{}", "[]", "[,]", "[1,]", "{\"a\":1,}", "{\"a\"}", "{a:1}", "'a'", "\"a\"", "\"a", "\"\\u12\"", "\"\\u12G4\"", "\"\\x\"", "\"\\ud83d\"", "\"\\ude00\"",
                "\"\t\"", "\"\u2028\"", "01", "-", "-0", "1.", ".5", "1e", "1e+", "1E5", "1.0e-5", "+1", "0x10", "NaN", "Infinity", "-Infinity", "true", "tru", "nulll", "null ", " null", "[1 2]", "{\"a\":1 \"b\":2}", "{\"a\":1}{}",
                "\"\ud83d\"", "\"\ude00\"", "\"\ud83d\ude00\"", "// c\n1", "/* c */1", "\ufeff{}",
            };
            foreach (string text in edge)
                Assert.AreEqual(FrameworkStrict(text), Reference(text), "[" + Escape(text) + "]");
            string deep64 = new string('[', 64) + new string(']', 64), deep65 = new string('[', 65) + new string(']', 65);
            Assert.AreEqual(FrameworkStrict(deep64), Reference(deep64), "depth 64");
            Assert.AreEqual(FrameworkStrict(deep65), Reference(deep65), "depth 65");
            var rnd = new Random(8100001);
            for (int n = 0; n < 200_000; n++)
            {
                string text = Mutate(rnd, Seeds[rnd.Next(Seeds.Length)]);
                if (FrameworkStrict(text) != Reference(text))
                    Assert.Fail("the reference and System.Text.Json disagree about [" + Escape(text) + "]: framework " + FrameworkStrict(text) + ", reference " + Reference(text) + " (seed 8100001, iteration " + n + ")");
            }
        }
#endif

        private static readonly string[] Seeds =
        {
            "{}", "[]", "{\"a\":1}", "[1,2,3]", "{\"x\":1.5E-05,\"y\":-3.4028235E+38,\"z\":0,\"w\":-0.0}", "{\"s\":\"a\\nb\\u00e9\\\"q\\\\\"}",
            "{\"snapshot\":{\"stacks\":[{\"itemId\":\"sword\",\"count\":1,\"durabilities\":[100],\"durability\":87.5,\"rotated\":false}],\"quickSlots\":[\"\",\"\"]},\"runtime\":[],\"unresolved\":[]}",
            "[true,false,null,[[],{}],{\"k\":[1,{\"n\":null}]}]", "  \t\r\n{\"a\" : [ 1 , 2 ] }\n",
        };

        private static readonly string Alphabet = "{}[]\",:\\ 0123456789.eE+-tfnulrsa\n\t/" + (char)0xe9 + (char)0x2028 + char.ConvertFromUtf32(0x1F600) + (char)1;

        private static string Mutate(Random rnd, string s)
        {
            var sb = new StringBuilder(s);
            int edits = 1 + rnd.Next(4);
            for (int e = 0; e < edits; e++)
            {
                switch (rnd.Next(4))
                {
                    case 0 when sb.Length > 0:
                        sb.Remove(rnd.Next(sb.Length), 1);
                        break;
                    case 1:
                        sb.Insert(rnd.Next(sb.Length + 1), Alphabet[rnd.Next(Alphabet.Length)]);
                        break;
                    case 2 when sb.Length > 0:
                        sb[rnd.Next(sb.Length)] = Alphabet[rnd.Next(Alphabet.Length)];
                        break;
                    default:
                        if (sb.Length > 1)
                            sb.Length = rnd.Next(sb.Length);
                        break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// BoundedJson is what stands between a database a compromised node wrote and JsonUtility: it must never ACCEPT what a strict parser refuses. (It may refuse more: NaN words, raw control characters.) Seed 8100000.
        /// </summary>
        [Test]
        public void Verify_BoundedJson_NeverAcceptsWhatAStrictParserRefuses_Differential()
        {
            var rnd = new Random(8100000);
            int accepted = 0, refused = 0, strictOnly = 0;
            for (int i = 0; i < 300_000; i++)
            {
                string text = Mutate(rnd, Seeds[rnd.Next(Seeds.Length)]);
                bool mine = BoundedJson.Check(text, Wide, out string problem);
                bool strict = Reference(text);
                if (mine && !strict)
                    Assert.Fail("BoundedJson ACCEPTED text that a strict JSON parser refuses: [" + Escape(text) + "] (seed 8100000, iteration " + i + ")");
                if (!mine && strict)
                    strictOnly++; // refused by us, accepted by the reference: only legal for the extra rules (none apply to the seeds' alphabet except a raw control char the reference allows?)
                if (mine) accepted++; else refused++;
            }
            TestContext.WriteLine("accepted " + accepted + ", refused " + refused + ", refused-but-valid " + strictOnly);
        }

        /// <summary>Every JSON text the game's own writer can produce must pass (else a legitimate section is never stored). Unity writes floats with E notation and a leading zero exponent.</summary>
        [TestCase("{\"x\":1E-05}")]
        [TestCase("{\"x\":1e-05}")]
        [TestCase("{\"x\":1.0E+20}")]
        [TestCase("{\"x\":-3.4028234663852886E+38}")]
        [TestCase("{\"x\":0.1,\"y\":-0}")]
        [TestCase("{\"name\":\"Caf\\u00e9 \\ud83d\\ude00\",\"a\":[1,2,3]}")]
        public void Verify_SectionLimits_AcceptsTheTextTheGameWrites(string json)
        {
            foreach (string section in new[] { SectionNames.Inventory, SectionNames.Wallet, SectionNames.Progression, SectionNames.Vitals, SectionNames.Location, GameSections.Runes })
                Assert.IsTrue(SectionLimits.Accepts(section, json, out string problem), section + ": " + problem);
        }

        /// <summary>
        /// The ceilings of the inventory section against what a player can legitimately hold: a stack of N units carries one durability per unit, so durable stackables multiply the array sizes. This documents WHERE the
        /// ceiling is (units of durable items per inventory), it does not claim a defect: the point is that an inventory over it is neither saved nor can be moved (see the Unity-side finding about a null snapshot).
        /// </summary>
        [Test]
        public void Verify_SectionLimits_InventoryCeiling_IsReachedByDurableStackables()
        {
            int firstFailingUnits = -1;
            for (int units = 1000; units <= 120_000; units += 1000)
            {
                var sb = new StringBuilder("{\"version\":1,\"snapshot\":{\"stacks\":[");
                int stacks = Math.Max(1, units / 99);
                for (int s = 0; s < stacks; s++)
                {
                    if (s > 0) sb.Append(',');
                    sb.Append("{\"itemId\":\"arrow_iron\",\"count\":99,\"area\":1,\"index\":").Append(s).Append(",\"durabilities\":[");
                    for (int d = 0; d < 99; d++) { if (d > 0) sb.Append(','); sb.Append("100"); }
                    sb.Append("],\"durability\":100,\"loadedRounds\":0,\"rotated\":false}");
                }
                sb.Append("]},\"runtime\":[],\"unresolved\":[]}");
                if (!SectionLimits.Accepts(SectionNames.Inventory, sb.ToString(), out _))
                {
                    firstFailingUnits = units;
                    break;
                }
            }
            TestContext.WriteLine("the inventory section stops being accepted at about " + firstFailingUnits + " durable units");
            Assert.Greater(firstFailingUnits, 0, "the ceiling exists (and is far above any real inventory)");
        }

        /// <summary>The injury shape check against bytes written exactly as InjuryController.CaptureSave writes them (BinaryWriter), at the largest legal body.</summary>
        [Test]
        public void Verify_InjuryShape_AcceptsALargeButLegalState_AndRefusesTheEdges()
        {
            byte[] Build(int parts, int injuries, int immunities, int label)
            {
                using (var ms = new MemoryStream())
                using (var w = new BinaryWriter(ms))
                {
                    w.Write((byte)1);
                    w.Write(parts);
                    for (int i = 0; i < parts; i++) { w.Write("part_" + i); w.Write(37.5f); w.Write(false); w.Write(""); }
                    w.Write(injuries);
                    for (int i = 0; i < injuries; i++)
                    {
                        w.Write("part_0"); w.Write("laceration"); w.Write((byte)1); w.Write((byte)0);
                        w.Write(1f); w.Write(2f); w.Write(3f); w.Write(0.5f); w.Write((byte)3);
                        w.Write(1f); w.Write(1f); w.Write(0f); w.Write(new string('x', label)); w.Write((byte)0);
                    }
                    w.Write(immunities);
                    for (int i = 0; i < immunities; i++) { w.Write("flu" + i); w.Write(120f); }
                    w.Flush();
                    return ms.ToArray();
                }
            }
            Assert.IsTrue(InjurySaveShape.Validate(Build(40, 200, 20, 20), out string p1), p1);
            Assert.IsTrue(InjurySaveShape.Validate(Build(InjurySaveShape.MaxParts, 100, InjurySaveShape.MaxImmunities, InjurySaveShape.MaxLabelBytes), out string p2), p2);
            Assert.IsFalse(InjurySaveShape.Validate(Build(InjurySaveShape.MaxParts + 1, 0, 0, 0), out _));
            Assert.IsFalse(InjurySaveShape.Validate(Build(1, InjurySaveShape.MaxInjuries + 1, 0, 0), out _));
        }

        /// <summary>The real reader (RestoreSave) allows up to 4096 parts/injuries/immunities and a record of any size; the shape check refuses beyond far smaller numbers. A state the game itself can write above them is silently never stored.</summary>
        [Test]
        public void Verify_InjuryShape_Ceilings_AreBelowWhatTheGameReaderAccepts()
        {
            Assert.Less(InjurySaveShape.MaxInjuries, 4096, "the shape ceiling for injuries is below the reader's own 4096 (documented in InjuryController.RestoreSave)");
            Assert.Less(InjurySaveShape.MaxParts, 4096);
        }

        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
                sb.Append(c < 0x20 || c > 0x7e ? "\\u" + ((int)c).ToString("x4") : c.ToString());
            return sb.ToString();
        }
    }
}
#endif
