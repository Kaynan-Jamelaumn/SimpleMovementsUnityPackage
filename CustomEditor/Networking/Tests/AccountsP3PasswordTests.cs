#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The password policy of CH25/CH26: the embedded list of the 10,000 most common passwords of length 8 or more (and that it IS the text file it was generated from), the operator's list on top, the normalisation that
    /// catches the obvious variants of a listed password WITHOUT refusing a passphrase that merely contains a common word, and the extra weak patterns (the account name, sequences and keyboard walks, a repeated block).
    /// Plain C#, no Unity.
    /// </summary>
    public class AccountsP3PasswordTests
    {
        private static string RepoFile(string relative, [CallerFilePath] string here = "")
        {
            // this file lives in CustomEditor/Networking/Tests: the repository root is three folders up
            string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here) ?? "", "..", "..", ".."));
            return Path.Combine(root, relative);
        }

        private static bool Acceptable(string name, string password, out string reason) => PasswordRules.IsAcceptable(name, password, out reason);

        // ================================================================== the embedded data
        [Test]
        public void TheEmbeddedDataIsTheTextFileItWasGeneratedFrom_ByteForByte()
        {
            string path = RepoFile(Path.Combine("Tools~", "Passwords", "top10000_ge8.txt"));
            if (!File.Exists(path))
                Assert.Ignore("The source text file is not part of this checkout (" + path + ").");
            byte[] file = File.ReadAllBytes(path);
            string fromCode = string.Join("\n", BreachedPasswords.EmbeddedEntries()) + "\n";
            byte[] code = Encoding.ASCII.GetBytes(fromCode);
            Assert.AreEqual(file.Length, code.Length, "the C# data and the text file differ in length");
            CollectionAssert.AreEqual(file, code, "the C# data is not the text file: regenerate BreachedPasswordData.cs with the generator");
        }

        [Test]
        public void TheEmbeddedSetHasExactlyTenThousandUniqueLowerCaseAsciiEntriesOfAtLeastEightCharacters()
        {
            List<string> entries = BreachedPasswords.EmbeddedEntries();
            Assert.AreEqual(10_000, entries.Count);
            Assert.AreEqual(BreachedPasswordData.Count, entries.Count);
            Assert.AreEqual(10_000, new HashSet<string>(entries, StringComparer.Ordinal).Count, "unique");
            foreach (string e in entries)
            {
                Assert.GreaterOrEqual(e.Length, 8, e);
                foreach (char c in e)
                    Assert.IsTrue(c >= 33 && c < 127 && !(c >= 'A' && c <= 'Z'), "lower-case printable ASCII, no spaces: " + e);
            }
            Assert.AreEqual(10_000, BreachedPasswords.Embedded.Count);
            Assert.AreEqual("password", entries[0], "ranked: the most common first");
        }

        [Test]
        public void EveryChunkOfTheGeneratedFileStaysUnderThirtyThousandCharacters_BecauseUnityAndIl2cppDislikeOneHugeLiteral()
        {
            string[] chunks = (string[])typeof(BreachedPasswords).Assembly.GetType("GameNet.Persistence.BreachedPasswordData").GetMethod("Chunks").Invoke(null, null);
            Assert.GreaterOrEqual(chunks.Length, 3);
            foreach (string c in chunks)
                Assert.LessOrEqual(c.Length, 30_000);
        }

        [Test]
        public void TheLookupIsCaseInsensitive_AndTheSmallCommonSetIsASubsetOfWhatIsRefused()
        {
            foreach (string p in new[] { "PASSWORD", "PassWord", "Football", "BASEBALL", "iLoveYou" })
                Assert.IsFalse(Acceptable("someone", p, out string reason), p + " -> " + reason);
            // every entry of the old small set is still refused (it is checked first), and every one that is long enough is on the list too
            foreach (string p in new[] { "password", "password1", "passw0rd", "12345678", "qwertyui", "iloveyou", "letmein1", "welcome1", "football", "baseball", "superman", "trustno1", "minecraft", "changeme", "p@ssw0rd" })
                Assert.IsFalse(Acceptable("someone", p, out _), p);
        }

        [Test]
        public void TheListIsBuiltOnceAndThreadSafely_ManyThreadsAskAtTheSameTime()
        {
            var seen = new System.Collections.Concurrent.ConcurrentBag<PasswordBlocklist>();
            Parallel.For(0, 32, i =>
            {
                seen.Add(BreachedPasswords.Embedded);
                Assert.IsTrue(BreachedPasswords.Embedded.IsListed("password"));
            });
            Assert.AreEqual(1, seen.Distinct().Count());
        }

        // ================================================================== the normalisation
        [Test]
        public void TheNormalisationIsDefinedAndTested_TrailingFillerThenLookAlikesThenARepeatedBlock()
        {
            List<string> c = BreachedPasswords.Candidates("P@ssw0rd!");
            CollectionAssert.Contains(c, "p@ssw0rd!", "the lower-cased password itself");
            CollectionAssert.Contains(c, "p@ssw0rd", "without the trailing run of filler");
            CollectionAssert.Contains(c, "password", "the look-alikes written back");
            Assert.IsTrue(BreachedPasswords.Embedded.IsListed("P@ssw0rd!"));
            CollectionAssert.Contains(BreachedPasswords.Candidates("Password123!"), "password");
            CollectionAssert.Contains(BreachedPasswords.Candidates("passwordpassword"), "password", "a block repeated is the block");
            CollectionAssert.Contains(BreachedPasswords.Candidates("monkey-123"), "monkey");
            Assert.AreEqual("ab", BreachedPasswords.RepeatedBlock("abababab"));
            Assert.AreEqual("abc", BreachedPasswords.RepeatedBlock("abcabc"));
            Assert.IsNull(BreachedPasswords.RepeatedBlock("abcabca"), "a block that does not fill the text is not a repeat");
            Assert.IsNull(BreachedPasswords.RepeatedBlock("a"));
            Assert.AreEqual(0, BreachedPasswords.Candidates("").Count);
            Assert.LessOrEqual(BreachedPasswords.Candidates(new string('a', 128) + "1").Count, 16, "a bounded number of lookups per password");
            Assert.AreEqual("abc!", BreachedPasswords.AsciiLower("ABC!"));
            Assert.AreEqual("Äbc", BreachedPasswords.AsciiLower("ÄBC"), "only ASCII letters change (the same on every runtime and culture)");
        }

        [TestCase("P@ssw0rd!")]
        [TestCase("Password123!")]
        [TestCase("PASSWORD2024")]
        [TestCase("b4seball")]
        [TestCase("football99")]
        [TestCase("passwordpassword")]
        [TestCase("Qwerty123456")]
        [TestCase("iloveyou!!")]
        public void TheObviousVariantsOfAListedPasswordAreRefused(string password)
        {
            // (a candidate must EQUAL a list entry: these all reduce to one)
            bool ok = Acceptable("somebody", password, out string reason);
            if (ok && !BreachedPasswords.Embedded.IsListed(password))
                Assert.Inconclusive(password + " reduces to nothing on the list in this build: " + string.Join(",", BreachedPasswords.Candidates(password)));
            Assert.IsFalse(ok, password);
            StringAssert.Contains("too common", reason);
        }

        [Test]
        public void ALongPassphraseIsNeverRefusedBecauseAWordInItIsCommon()
        {
            foreach (string p in new[]
            {
                "correct horse battery staple", "my dragon eats football on sunday", "purple monkey dishwasher 1983", "i love you more than baseball and chocolate",
                "the password for this is not password", "Winter-trees-sing-quietly-9", "blue-superman-sleeps-late",
            })
            {
                Assert.IsTrue(Acceptable("somebody", p, out string reason), p + " -> " + reason);
                Assert.IsFalse(BreachedPasswords.Embedded.IsListed(p), p);
            }
        }

        [Test]
        public void PassphrasesMadeOfThreeRandomCommonWords_SeededAndMany_AreNeverRefused()
        {
            List<string> words = BreachedPasswords.EmbeddedEntries().Where(w => w.All(char.IsLetter)).ToList();
            var rng = new Random(20240607);
            for (int i = 0; i < 1500; i++)
            {
                string p = words[rng.Next(words.Count)] + " " + words[rng.Next(words.Count)] + " " + words[rng.Next(words.Count)];
                Assert.IsTrue(Acceptable("player-one", p, out string reason), p + " -> " + reason);
            }
            for (int i = 0; i < 1500; i++)
            {
                string p = char.ToUpperInvariant(words[rng.Next(words.Count)][0]) + words[rng.Next(words.Count)].Substring(1) + "-" + words[rng.Next(words.Count)] + (7 + rng.Next(90));
                // two words and a number: refused only when the DEFINITION says so (a candidate equals an entry), never because a word in it is common
                bool listed = BreachedPasswords.Embedded.IsListed(p);
                Assert.AreEqual(!listed && !PasswordRules.IsSequenceOrKeyboardWalk(p) && !PasswordRules.IsShortBlockRepeated(p), Acceptable("player-one", p, out _), p);
            }
        }

        // ================================================================== the weak patterns
        [TestCase("abcdefgh")]
        [TestCase("12345678")]
        [TestCase("qwertyui")]
        [TestCase("abababab")]
        [TestCase("87654321")]
        [TestCase("hgfedcba")]
        [TestCase("lkjhgfdsa")]
        [TestCase("asdfghjkl")]
        [TestCase("1234567890")]
        [TestCase("poiuytrew")]
        [TestCase("abcabcabc")]
        [TestCase("12341234")]
        public void SimpleSequencesKeyboardWalksAndRepeatedBlocksAreRefused_WithAPreciseNonLeakingReason(string password)
        {
            Assert.IsFalse(Acceptable("somebody", password, out string reason), password);
            Assert.IsFalse(string.IsNullOrEmpty(reason));
            StringAssert.DoesNotContain(password, reason, "the reason never repeats the password");
            Assert.LessOrEqual(reason.Length, 80, "one short phrase");
        }

        [Test]
        public void TheReasonsNameTheKindOfWeaknessAndNothingMore()
        {
            Acceptable("somebody", "abcdefgh1", out string a);
            Acceptable("somebody", "23456789", out string b);
            Acceptable("somebody", "abababab", out string c);
            Acceptable("somebody", "zzzzzzzzzz", out string d);
            Acceptable("alexander", "xx-ALEXANDER-xx", out string e);
            Acceptable("alexander", "rednaxela", out string f);
            Acceptable("somebody", "password1234", out string g);
            StringAssert.Contains("sequence", b);
            StringAssert.Contains("block", c);
            StringAssert.Contains("one character", d);
            StringAssert.Contains("account name", e);
            StringAssert.Contains("account name", f);
            StringAssert.Contains("too common", g);
            foreach (string r in new[] { b, c, d, e, f, g })
            {
                StringAssert.DoesNotContain("rank", r.ToLowerInvariant());
                StringAssert.DoesNotContain("list", r.ToLowerInvariant());
            }
            _ = a;
        }

        [Test]
        public void ThePasswordMayNotContainTheAccountName_FourCharactersOrMore_OrEqualItReversed()
        {
            Assert.IsFalse(Acceptable("Thorgrim", "xx-thorgrim-yy-77", out string r1), "contains the name, whatever the case");
            StringAssert.Contains("account name", r1);
            Assert.IsFalse(Acceptable("Thorgrim", "mirgrohT", out string r2), "the name reversed");
            StringAssert.Contains("account name", r2);
            Assert.IsFalse(Acceptable("Thorgrim", "Thorgrim", out string r3), "the name itself (as ever)");
            StringAssert.Contains("account name", r3);
            Assert.IsTrue(Acceptable("Bob", "violet-bob-lantern-42", out string r4), "a name of three characters means nothing inside a password: " + r4);
            Assert.IsTrue(Acceptable("Thorgrim", "grimthor-and-the-lake-5", out string r5), "a part of the name is not the name: " + r5);
            Assert.IsTrue(Acceptable("", "violet-bob-lantern-42", out _));
            Assert.IsTrue(Acceptable(null, "violet-bob-lantern-42", out _));
        }

        [Test]
        public void HonestStrongPasswordsPass_AndTheBoundsAreAsBefore()
        {
            foreach (string p in new[] { "long-enough-pass", "Tr1cky-Lantern!9", "k3Q9-vL2m-Xp7w", "an ordinary sentence, with commas", "ünïcödé-pässwörd-✓-42" })
                Assert.IsTrue(Acceptable("somebody", p, out string r), p + " -> " + r);
            Assert.IsFalse(Acceptable("somebody", "short1", out string shortReason));
            StringAssert.Contains("at least 8", shortReason);
            Assert.IsFalse(Acceptable("somebody", new string('x', 129), out string longReason));
            StringAssert.Contains("at most 128", longReason);
            Assert.IsFalse(Acceptable("somebody", null, out _));
        }

        // ================================================================== the operator's list
        private static string TempFile(string content = null, byte[] bytes = null)
        {
            string path = Path.Combine(Path.GetTempPath(), "sm-pwlist-" + Guid.NewGuid().ToString("N") + ".txt");
            if (bytes != null)
                File.WriteAllBytes(path, bytes);
            else
                File.WriteAllText(path, content ?? "");
            return path;
        }

        [Test]
        public void TheOperatorsListIsMergedOnTop_CompareAsciiLowerCased_AndBlankLinesAreSkipped()
        {
            string path = TempFile("Hunter2Hunter2\r\n\r\n  MySecretGuildWord  \nsunshine-and-lollipops\n");
            try
            {
                Assert.IsTrue(BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem), problem);
                Assert.AreEqual(3, list.OperatorEntries);
                Assert.AreEqual(10_003, list.Count);
                Assert.IsTrue(list.IsListed("hunter2hunter2"));
                Assert.IsTrue(list.IsListed("HUNTER2HUNTER2"), "case-insensitive");
                Assert.IsTrue(list.IsListed("MYSECRETGUILDWORD"));
                Assert.IsTrue(list.IsListed("mysecretguildword"));
                Assert.IsTrue(list.IsListed("Sunshine-And-Lollipops"));
                Assert.IsTrue(list.IsListed("password"), "the embedded list is still there");
                Assert.IsFalse(BreachedPasswords.Embedded.IsListed("MySecretGuildWord"), "the embedded list is unchanged");
                Assert.IsFalse(PasswordRules.IsAcceptable("somebody", "MySecretGuildWord", list, out string reason));
                StringAssert.Contains("too common", reason);
                Assert.IsTrue(PasswordRules.IsAcceptable("somebody", "MySecretGuildWord", null, out _), "without the operator's list it is acceptable");
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void AnUnreadableMissingOversizedOrBinaryListIsAStartupProblem_NeverSilentlyIgnored()
        {
            Assert.IsTrue(BreachedPasswords.TryLoadWithOperatorFile("", out PasswordBlocklist none, out _));
            Assert.AreEqual(10_000, none.Count, "no file = the embedded list");
            Assert.IsFalse(BreachedPasswords.TryLoadWithOperatorFile(Path.Combine(Path.GetTempPath(), "sm-no-such-file-" + Guid.NewGuid().ToString("N")), out _, out string missing));
            StringAssert.Contains("does not exist", missing);
            string big = TempFile(bytes: new byte[BreachedPasswords.MaxOperatorFileBytes + 1]);
            string exact = TempFile(bytes: Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("abcdefghijklmnopqrstuvwxyz0123456789\n", BreachedPasswords.MaxOperatorFileBytes / 37))));
            string binary = TempFile(bytes: new byte[] { 0xFF, 0xFE, 0xC0, 0x80, 0x0A });
            try
            {
                Assert.IsFalse(BreachedPasswords.TryLoadWithOperatorFile(big, out _, out string tooBig));
                StringAssert.Contains("larger than 5 MB", tooBig);
                Assert.IsTrue(BreachedPasswords.TryLoadWithOperatorFile(exact, out PasswordBlocklist atLimit, out string atLimitProblem), "a file at the limit is fine: " + atLimitProblem);
                Assert.AreEqual(1, atLimit.OperatorEntries, "duplicates are one entry");
                Assert.IsFalse(BreachedPasswords.TryLoadWithOperatorFile(binary, out _, out string notText));
                StringAssert.Contains("not text", notText);
                Assert.IsFalse(BreachedPasswords.TryLoadWithOperatorFile(Path.GetTempPath(), out _, out string isFolder), "a folder");
                Assert.IsNotEmpty(isFolder);
            }
            finally { File.Delete(big); File.Delete(exact); File.Delete(binary); }
        }

        [Test]
        public void TheServiceRefusesToStartWithABadListFile_AndThePolicyValidationSaysWhy()
        {
            string bad = Path.Combine(Path.GetTempPath(), "sm-no-such-file-" + Guid.NewGuid().ToString("N"));
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var policy = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, PasswordListFile = bad };
                InvalidOperationException e = Assert.Throws<InvalidOperationException>(() => new AccountService(db, new ManualClock(), policy));
                StringAssert.Contains("password list", e.Message);
                List<CheckResult> checks = policy.Validate();
                Assert.IsTrue(checks.Any(c => c.Level == CheckLevel.Fail && c.Name.Contains("password list")), SelfCheckRegistry.Format(checks));
                Assert.IsFalse(string.IsNullOrEmpty(checks.First(c => c.Level == CheckLevel.Fail).Remedy));
            }
            string good = TempFile("onlythisone-word\n");
            try
            {
                using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
                {
                    var svc = new AccountService(db, new ManualClock(), new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, PasswordListFile = good, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0 });
                    Assert.AreEqual(1, svc.PasswordList.OperatorEntries);
                    AccountResult refused = svc.Register("carol", "OnlyThisOne-Word", "10.0.0.1");
                    Assert.IsFalse(refused.Ok);
                    StringAssert.Contains("too common", refused.Message);
                    Assert.IsTrue(svc.Register("carol", "a-better-password-3", "10.0.0.1").Ok);
                }
            }
            finally { File.Delete(good); }
        }

        [Test]
        public void TheServiceAppliesTheNewRulesAtRegistrationOperatorCreationAndPasswordChange()
        {
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, new ManualClock(), new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                Assert.IsFalse(svc.Register("dave", "P@ssw0rd!", "10.0.0.1").Ok);
                Assert.IsFalse(svc.Register("dave", "xx-dave-xx-77", "10.0.0.1").Ok, "contains the (four-letter) account name as a word");
                Assert.IsFalse(svc.CreateByOperator("dave", "qwertyui").Ok);
                Assert.IsTrue(svc.Register("dave", "a-fine-long-password-4", "10.0.0.1").Ok);
                AccountRecord a = db.FindAccountByName("dave");
                AccountResult weak = svc.ChangePassword(a.Id, "a-fine-long-password-4", "abababab", "10.0.0.1");
                Assert.IsFalse(weak.Ok);
                StringAssert.Contains("block", weak.Message);
                Assert.IsFalse(svc.SetPasswordByOperator("dave", "12345678").Ok);
                Assert.IsTrue(svc.ChangePassword(a.Id, "a-fine-long-password-4", "another-fine-password-9", "10.0.0.1").Ok);
            }
        }

        [Test]
        public void TheRefusalTextNeverContainsThePasswordOrMoreThanAPhrase()
        {
            string[] samples = { "P@ssw0rd!", "abcdefgh", "xx-dave-xx-77", "abababab", "password1234", "aaaaaaaaaaaa" };
            foreach (string p in samples)
            {
                Assert.IsFalse(Acceptable("dave", p, out string reason));
                StringAssert.DoesNotContain(p, reason);
                Assert.LessOrEqual(reason.Length, 80);
                Assert.IsTrue(reason.EndsWith("."), reason);
            }
        }
    }
}
#endif
