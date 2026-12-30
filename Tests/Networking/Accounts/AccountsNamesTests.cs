#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// B2: name integrity at validation time. Lookalike names are built from NUMERIC code points ((char)0x0410 ...), never typed as literals, so that no editor or tool can turn them into the plain letter
    /// they imitate and silently weaken a test.
    /// </summary>
    public class AccountsNamesTests
    {
        private static string Cyr(params int[] codes) => new string(codes.Select(c => (char)c).ToArray());

        private static bool Valid(string name, out string reason) => NameRules.IsValidCharacterName(name, out reason);

        private static void AssertRefused(string name, string why)
        {
            Assert.IsFalse(Valid(name, out string reason), why + " (" + Describe(name) + ")");
            Assert.IsNotEmpty(reason);
        }

        private static string Describe(string s) => string.Join(" ", s.Select(c => "U+" + ((int)c).ToString("X4")));

        // ================================================================== the skeleton
        [Test]
        public void TheSkeleton_OfPlainAndDecoratedForms_IsTheSame()
        {
            string expected = NameSkeleton.Of("admin");
            Assert.AreEqual("admln", expected, "i and l and 1 are one shape");
            Assert.AreEqual(expected, NameSkeleton.Of("Admin"));
            Assert.AreEqual(expected, NameSkeleton.Of("ADMIN"));
            Assert.AreEqual(expected, NameSkeleton.Of("Adm1n"));
            Assert.AreEqual(expected, NameSkeleton.Of("adm!n"));
            Assert.AreEqual(expected, NameSkeleton.Of("4dm1n"));
            Assert.AreEqual(expected, NameSkeleton.Of("a d m i n"));
            Assert.AreEqual(expected, NameSkeleton.Of("ad_min"));
            Assert.AreEqual(expected, NameSkeleton.Of("ad-m.i'n"));
            Assert.AreEqual(expected, NameSkeleton.Of("ad" + (char)0x200B + "min"), "a zero-width space is not part of what is seen");
            Assert.AreEqual(expected, NameSkeleton.Of("ad" + (char)0x202E + "min"), "a direction override is not part of what is seen");
            Assert.AreEqual(expected, NameSkeleton.Of("adm" + (char)0x0131 + "n"), "dotless i");
        }

        [Test]
        public void TheSkeleton_MapsCyrillicLookalikes()
        {
            string expected = NameSkeleton.Of("admin");
            // \u0410 (U+0410) d m \u0456 (U+0456) n
            Assert.AreEqual(expected, NameSkeleton.Of(Cyr(0x0410) + "dm" + Cyr(0x0456) + "n"));
            // \u0430 (U+0430) \u0501 (U+0501) \u043C (U+043C) \u0456 (U+0456) \u043F (U+043F)
            Assert.AreEqual(expected, NameSkeleton.Of(Cyr(0x0430, 0x0501, 0x043C, 0x0456, 0x043F)));
            Assert.AreEqual(NameSkeleton.Of("scope"), NameSkeleton.Of(Cyr(0x0455, 0x0441, 0x043E, 0x0440, 0x0435)), "\u0455\u0441\u043E\u0440\u0435");
            Assert.AreEqual(NameSkeleton.Of("Hexa"), NameSkeleton.Of(Cyr(0x041D, 0x0415, 0x0425, 0x0410)), "\u041D\u0415\u0425\u0410");
            Assert.AreEqual(NameSkeleton.Of("Ivan"), NameSkeleton.Of(Cyr(0x0406) + "v" + Cyr(0x0430) + "n"));
        }

        [Test]
        public void TheSkeleton_MapsGreekLookalikes_ByTheirShape()
        {
            Assert.AreEqual(NameSkeleton.Of("ABEZHIKMNOPTYX"), NameSkeleton.Of(Cyr(0x0391, 0x0392, 0x0395, 0x0396, 0x0397, 0x0399, 0x039A, 0x039C, 0x039D, 0x039F, 0x03A1, 0x03A4, 0x03A5, 0x03A7)), "the capitals");
            Assert.AreEqual(NameSkeleton.Of("anoxue"), NameSkeleton.Of(Cyr(0x03B1, 0x03B7, 0x03BF, 0x03C7, 0x03C5, 0x03B5)), "\u03B1\u03B7\u03BF\u03C7\u03C5\u03B5");
            Assert.AreEqual(NameSkeleton.Of("Admin"), NameSkeleton.Of(Cyr(0x0391) + "dm" + Cyr(0x03B9) + "n"), "\u0391dm\u03B9n");
            Assert.AreEqual(NameSkeleton.Of("Hello"), NameSkeleton.Of(Cyr(0x0397, 0x03B5) + "llo"));
        }

        [Test]
        public void TheSkeleton_StripsDiacritics_FullWidth_SmallCapitals_AndMathematicalLetters()
        {
            string expected = NameSkeleton.Of("admin");
            Assert.AreEqual(expected, NameSkeleton.Of(Cyr(0x00C4) + "dm" + Cyr(0x00EF) + "n"), "\u00C4dm\u00EFn");
            Assert.AreEqual(expected, NameSkeleton.Of(Cyr(0x00E5, 0x1E0B) + "m" + Cyr(0x00EE) + Cyr(0x0144)), "\u00E5\u1E0Bm\u00EE\u0144");
            Assert.AreEqual(expected, NameSkeleton.Of(Cyr(0xFF21, 0xFF44, 0xFF4D, 0xFF49, 0xFF4E)), "full-width Admin");
            Assert.AreEqual(expected, NameSkeleton.Of(Cyr(0x1D00, 0x1D05, 0x1D0D, 0x026A, 0x0274)), "small capitals");
            // mathematical bold Admin: U+1D400 + 0 (A), then bold small d m i n: U+1D41A + 3, +12, +8, +13
            string bold = char.ConvertFromUtf32(0x1D400) + char.ConvertFromUtf32(0x1D41A + 3) + char.ConvertFromUtf32(0x1D41A + 12) + char.ConvertFromUtf32(0x1D41A + 8) + char.ConvertFromUtf32(0x1D41A + 13);
            Assert.AreEqual(expected, NameSkeleton.Of(bold));
            // a combining acute accent (decomposed form) is a mark: dropped
            Assert.AreEqual(expected, NameSkeleton.Of("a" + (char)0x0301 + "dmin"));
            Assert.AreEqual(NameSkeleton.Of("strasse"), NameSkeleton.Of("Stra" + (char)0x00DF + "e"));
            Assert.AreEqual(NameSkeleton.Of("aesir"), NameSkeleton.Of((char)0x00C6 + "sir"));
        }

        [Test]
        public void TheSkeleton_KeepsOtherScriptsApart_AndIsTotal()
        {
            string cjk = new string(new[] { (char)0x5C71, (char)0x7530 });
            Assert.AreEqual(cjk, NameSkeleton.Of(cjk), "a name in another script keeps its identity");
            Assert.AreNotEqual(NameSkeleton.Of(cjk), NameSkeleton.Of(new string(new[] { (char)0x5C71, (char)0x7530, (char)0x5C71 })));
            Assert.AreEqual("", NameSkeleton.Of(null));
            Assert.AreEqual("", NameSkeleton.Of(""));
            Assert.AreEqual("", NameSkeleton.Of(" -_'. "));
            // no input throws, and a megabyte is cut, not scanned
            Assert.DoesNotThrow(() => NameSkeleton.Of(new string((char)0xD800, 10)));
            Assert.DoesNotThrow(() => NameSkeleton.Of("a" + (char)0xDC00));
            string huge = new string('a', 1_000_000);
            Assert.AreEqual(NameSkeleton.MaxInput, NameSkeleton.Of(huge).Length);
            var rng = new Random(7);
            for (int i = 0; i < 2000; i++)
            {
                var chars = new char[rng.Next(0, 40)];
                for (int k = 0; k < chars.Length; k++)
                    chars[k] = (char)rng.Next(0, 0x10000);
                string s = new string(chars);
                string a = NameSkeleton.Of(s);
                Assert.AreEqual(a, NameSkeleton.Of(s), "deterministic");
                foreach (char c in a)
                    Assert.IsTrue((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c > 0x7f, "only letters and digits survive: " + Describe(s));
            }
        }

        [Test]
        public void TheSkeleton_IsIdempotent_ForPlainNames()
        {
            foreach (string n in new[] { "Aria", "Bob the Builder", "Zoe-Marie", "O'Neil", "J\u00FCrgen", "S\u00F8rensen" })
                Assert.AreEqual(NameSkeleton.Of(n), NameSkeleton.Of(NameSkeleton.Of(n)), n);
        }

        // ================================================================== reserved names
        [TestCase("admin")]
        [TestCase("Administrator")]
        [TestCase("gm")]
        [TestCase("GameMaster")]
        [TestCase("mod")]
        [TestCase("Moderator")]
        [TestCase("system")]
        [TestCase("Support")]
        [TestCase("staff")]
        [TestCase("Server")]
        [TestCase("root")]
        [TestCase("Owner")]
        [TestCase("dev")]
        [TestCase("Developer")]
        [TestCase("npc")]
        [TestCase("Guard")]
        [TestCase("null")]
        [TestCase("undefined")]
        public void EveryReservedWord_IsRefused_InAnyCase(string word)
        {
            AssertRefused(word, "the word itself");
            AssertRefused(word.ToUpperInvariant(), "upper case");
            AssertRefused(char.ToUpperInvariant(word[0]) + word.Substring(1), "capitalised");
        }

        [Test]
        public void ReservedNames_WrittenWithLookalikes_AreRefused()
        {
            AssertRefused(Cyr(0x0410) + "dm" + Cyr(0x0456) + "n", "Cyrillic A and i inside Latin letters (mixed script)");
            AssertRefused(Cyr(0x0430, 0x0501, 0x043C, 0x0456, 0x043F), "all-Cyrillic admin (not mixed: the skeleton catches it)");
            AssertRefused(Cyr(0x0391) + "dm" + Cyr(0x03B9) + "n", "Greek letters inside Latin (mixed)");
            AssertRefused(Cyr(0x039D, 0x03A1, 0x03F9), "all-Greek NPC: capital nu, rho and lunate sigma (not mixed: the skeleton catches it)");
            AssertRefused(Cyr(0xFF21, 0xFF44, 0xFF4D, 0xFF49, 0xFF4E), "full-width Admin");
            AssertRefused(Cyr(0x00C4) + "dm" + Cyr(0x00EF) + "n", "\u00C4dm\u00EFn");
            AssertRefused("Adm1n", "digit for a letter");
            AssertRefused("4dm1n", "two digits for letters");
            AssertRefused("G M", "a separator inside");
            AssertRefused("g-m", "hyphen inside");
            AssertRefused("m0d", "zero for o");
            AssertRefused("5taff", "five for s");
            AssertRefused("S3rv3r", "three for e");
            AssertRefused("r00t", "zeros");
            AssertRefused("Nu11", "ones for l");
            AssertRefused("Gu4rd", "four for a");
            AssertRefused("npC", "case");
            AssertRefused("Syst" + (char)0x0435 + "m", "a Cyrillic e inside Latin letters (mixed)");
            AssertRefused("Dev" + (char)0x00E9 + "loper", "an accented word that is the same word");
        }

        [Test]
        public void ANameThatContainsAReservedWord_AsAStandaloneWordOrPrefix_IsRefused()
        {
            AssertRefused("Admin Bob", "first word");
            AssertRefused("The Admin", "last word");
            AssertRefused("Bob-gm-Smith", "middle word");
            AssertRefused("gm-Anna", "gm- prefix");
            AssertRefused("Admin'Anna", "apostrophe separates words");
            AssertRefused("gm2", "reserved word and digits");
            AssertRefused("Admin1", "reserved word and a digit");
            AssertRefused("Mod77", "two digits");
            AssertRefused("AdminBob", "a long staff title as a prefix, run together");
            AssertRefused("Moderator77", "a long staff title as a prefix");
            AssertRefused("GameMasterJoe", "a long staff title as a prefix");
            AssertRefused("Administratorx", "a long staff title as a prefix");
            AssertRefused("Server Guard", "two reserved words");
            AssertRefused("Dev Smith", "a short reserved word as a word");
            AssertRefused("4dm1n-Bob", "a lookalike word then a word");
            // the underscore is no longer a character of a name at all
            AssertRefused("admin_Bob", "underscore");
            AssertRefused("gm_Anna", "underscore");
        }

        [Test]
        public void OrdinaryNames_ThatMerelyStartLikeAReservedWord_AreFine()
        {
            foreach (string ok in new[] { "Modena", "Guardian", "Rootbeer", "Devon", "Moderate", "Staffan", "Serverin", "Ownerless", "Nullius", "Admiral", "Gimli", "Systema", "Supportive", "Dave", "Mia", "Lili", "Ilias", "Aria", "Bob the Builder", "Zoe-Marie", "O'Neil", "Mary Jane" })
            {
                Assert.IsTrue(Valid(ok, out string reason), ok + ": " + reason);
            }
        }

        // ================================================================== the character set
        [Test]
        public void TheCharacterSet_IsLettersDigitsSpaceApostropheHyphen_AndNothingElse()
        {
            foreach (string ok in new[] { "Aria", "Ana-Maria", "D'Arcy", "R2 D2", "Bob 3", "S\u00F8rensen", "Zo\u00EB", "\u0141ukasz", "\u00C7elik", "\u00C5sa", "M\u00FCller" })
                Assert.IsTrue(Valid(ok, out string reason), ok + ": " + reason);
            foreach (string bad in new[]
            {
                "Bob_Smith", "Bob.Smith", "Bob@Smith", "Bob#1", "Bob<b>", "Bob;", "Bob\"", "Bob/", "Bob\\", "Bob,", "Bob!", "Bob?", "Bob&Alice", "Bob$", "100%", "a+b", "(Bob)", "[Bob]", "{Bob}", "Bob=",
                "Bob" + (char)0x00A0 + "Smith", "Bob" + (char)0x3000 + "Smith", "Bob\tSmith", "Bob\nSmith", "Bob" + (char)0x0000, "Bob" + (char)0x001B, "Bob" + (char)0x200B + "x",
                "Bob" + (char)0x202E + "x", "Bob" + (char)0x0301 + "x", "Bob" + (char)0x02B0 + "x", "Bob" + (char)0x2160, "Bob" + (char)0x00B2, "Bob" + (char)0x0663, "Bob" + (char)0xFE0F,
            })
                AssertRefused(bad, "a character outside the set");
            AssertRefused("--", "only separators");
            AssertRefused("'-'", "only separators");
            AssertRefused("12", "no letter");
            AssertRefused("Bob  Smith", "two spaces");
            AssertRefused("Bob -Smith", "a space then a hyphen");
            AssertRefused("Bob--Smith", "two hyphens");
            AssertRefused("Bob''Smith", "two apostrophes");
            Assert.IsFalse(Valid("A", out _));
            Assert.IsFalse(Valid(new string('a', 21), out _));
            Assert.IsFalse(Valid(null, out _));
            Assert.IsFalse(Valid("   ", out _));
            // an astral letter or emoji is refused (UTF-16 pairs are not letters here)
            Assert.IsFalse(Valid("Bob" + char.ConvertFromUtf32(0x1F600), out _));
            Assert.IsFalse(Valid(char.ConvertFromUtf32(0x1D400) + char.ConvertFromUtf32(0x1D41A), out _), "mathematical letters");
        }

        [Test]
        public void MixedScripts_AreRefused_ButOneScriptWithDigitsAndSeparatorsIsFine()
        {
            AssertRefused("Bob" + Cyr(0x0430), "Latin + Cyrillic");
            AssertRefused("Bob" + Cyr(0x03B1), "Latin + Greek");
            AssertRefused(Cyr(0x0430) + Cyr(0x03B1) + "b", "Cyrillic + Greek + Latin");
            AssertRefused(Cyr(0x0410, 0x0411) + " " + Cyr(0x0391, 0x0392), "Cyrillic word + Greek word");
            AssertRefused("Bob " + Cyr(0x5C71, 0x7530), "Latin + CJK");
            AssertRefused(Cyr(0xAC00, 0xAC01) + "x", "Hangul + Latin");
            Assert.IsTrue(Valid(Cyr(0x0418, 0x0432, 0x0430, 0x043D), out string r1), r1); // \u0418\u0432\u0430\u043D
            Assert.IsTrue(Valid(Cyr(0x0418, 0x0432, 0x0430, 0x043D) + " 2", out string r2), r2);
            Assert.IsTrue(Valid(Cyr(0x0391, 0x03BB, 0x03AD, 0x03BE, 0x03B1, 0x03BD, 0x03B4, 0x03C1, 0x03BF, 0x03C2), out string r3), r3); // \u0391\u03BB\u03AD\u03BE\u03B1\u03BD\u03B4\u03C1\u03BF\u03C2
            Assert.IsTrue(Valid(Cyr(0x5C71, 0x7530), out string r4), r4);
            Assert.IsTrue(Valid(Cyr(0x3084, 0x307E, 0x3060, 0x30A2, 0x30AB), out string r5), r5 + " (hiragana and katakana go together)");
            Assert.IsTrue(Valid(Cyr(0xD55C, 0xAD6D), out string r6), r6);
            Assert.IsTrue(Valid("Aria-" + "Zoe", out string r7), r7);
            Assert.IsTrue(NameScripts.IsMixed("a" + (char)0x0431));
            Assert.IsFalse(NameScripts.IsMixed("ab 12 -'"));
            Assert.IsFalse(NameScripts.IsMixed(null));
        }

        [Test]
        public void TheReasons_AreShortFixedTexts_ThatDoNotEchoTheName()
        {
            string[] inputs = { "admin", "Bob_X", "Bob" + (char)0x0430, "12", "Bob  X", "A" };
            foreach (string input in inputs)
            {
                Assert.IsFalse(Valid(input, out string reason));
                Assert.Less(reason.Length, 120);
                StringAssert.DoesNotContain("Bob", reason, "a reason never echoes the name");
                StringAssert.DoesNotContain("admin", reason);
            }
        }

        // ================================================================== account names do not change
        [Test]
        public void AccountNames_StayAsciiLettersDigitsDotUnderscoreHyphen()
        {
            Assert.IsTrue(NameRules.IsValidAccountName("alice_01", out _));
            Assert.IsTrue(NameRules.IsValidAccountName("a.b-c_d", out _));
            Assert.IsTrue(NameRules.IsValidAccountName("admin", out _), "account names are not game names: reserved words are a CHARACTER-name rule");
            Assert.IsFalse(NameRules.IsValidAccountName("al" + (char)0x0456 + "ce", out _), "a Cyrillic i");
            Assert.IsFalse(NameRules.IsValidAccountName("alice" + (char)0x00E9, out _));
            Assert.IsFalse(NameRules.IsValidAccountName("a b c", out _));
        }

        [Test]
        public void ADatabase_RefusesALookalikeOrReservedCharacterName_AtCreation()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                AccountRecord a = db.CreateAccount("alice", PasswordHasher.Hash("long-enough-pass", PasswordHasher.MinIterations), 1000).Value;
                var sections = new Dictionary<string, string> { { SectionNames.Profile, "{}" }, { SectionNames.Card, "x" } };
                foreach (string bad in new[] { "Admin", "Adm1n", Cyr(0x0410) + "dmin", "GM Joe" })
                {
                    DbResult<CharacterRecord> r = db.CreateCharacter(a.Id, bad, sections, 5, 2000);
                    Assert.IsFalse(r.IsOk, bad);
                }
                Assert.IsTrue(db.CreateCharacter(a.Id, "Aria", sections, 5, 3000).IsOk);
            }
        }
    }
}
#endif
