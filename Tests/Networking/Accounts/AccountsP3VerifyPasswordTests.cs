#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the password policy of the accounts P3 work (breached list, normalisation, operator file, name rules). Tests named Verify_* that FAIL are findings; the ones that pass are
    /// evidence that a thing was tried hard and held. Every random test prints its seed. Nothing here edits production code.
    /// </summary>
    public class AccountsP3VerifyPasswordTests
    {
        /// <summary>Bytes this thread has allocated so far (GC.GetAllocatedBytesForCurrentThread is not in .NET Standard 2.1: reached by reflection; -1 when the runtime cannot say).</summary>
        private static long Allocated()
        {
            System.Reflection.MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
            return m == null ? -1 : (long)m.Invoke(null, null);
        }

        private static string Temp(byte[] bytes)
        {
            string p = Path.Combine(Path.GetTempPath(), "p3v-list-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllBytes(p, bytes);
            return p;
        }

        private static string Temp(string text) => Temp(new UTF8Encoding(false).GetBytes(text));

        // ================================================================== the operator file
        /// <summary>FINDING: a UTF-8 byte order mark (what Windows Notepad and Excel "CSV UTF-8" write) is kept as a character of the first line, so the first entry of the operator's list silently never matches.</summary>
        [Test]
        public void Verify_OperatorFileWithABomLoadsItsFirstEntryToo()
        {
            var bytes = new List<byte> { 0xEF, 0xBB, 0xBF };
            bytes.AddRange(Encoding.ASCII.GetBytes("hunter2hunter2\r\nsecondentryword\r\n"));
            string path = Temp(bytes.ToArray());
            try
            {
                Assert.IsTrue(BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem), problem);
                Assert.IsTrue(list.IsListed("secondentryword"), "the second line is read");
                Assert.IsTrue(list.IsListed("hunter2hunter2"), "the FIRST line of a file with a byte order mark must be listed too (it is " + (list.OperatorEntries) + " entries in all: the first one carries U+FEFF)");
            }
            finally { File.Delete(path); }
        }

        /// <summary>A file with old-Mac line ends (a lone CR) is ONE long line: every word on it is silently lost.</summary>
        [Test]
        public void Verify_OperatorFileWithLoneCarriageReturnLineEndsLoadsItsEntries()
        {
            string path = Temp("firstsecretword\rsecondsecretword\rthirdsecretword\r");
            try
            {
                bool ok = BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem);
                Assert.IsTrue(ok ? list.IsListed("secondsecretword") : problem.Length > 0,
                    "a lone-CR file must either load its entries or be a startup problem; it loaded " + (ok ? list.OperatorEntries + " entries and no problem" : "nothing"));
            }
            finally { File.Delete(path); }
        }

        /// <summary>A file that contributes nothing (empty, only blank lines, only lines longer than the longest password) is "successfully" loaded with 0 entries and no warning: the operator thinks a policy is in force that is not.</summary>
        [TestCase("")]
        [TestCase("\n\n   \r\n\t\n")]
        public void Verify_AnOperatorFileThatContributesNothingIsNotSilent(string content)
        {
            string path = Temp(content);
            try
            {
                var policy = new AccountPolicy { PasswordListFile = path };
                List<CheckResult> checks = policy.Validate(true);
                CheckResult list = checks.First(c => c.Name.Contains("password list"));
                Assert.AreNotEqual(CheckLevel.Ok, list.Level, "an empty list file must warn (it says: " + list.Message + ")");
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void Verify_OperatorFileWithOnlyOverlongLinesIsNotSilent()
        {
            string path = Temp(string.Join("\n", Enumerable.Range(0, 50).Select(i => "a-very-long-passphrase-entry-" + i + new string('x', 140))));
            try
            {
                bool ok = BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem);
                Assert.IsTrue(!ok || list.OperatorEntries > 0, "50 lines were dropped silently because each is longer than " + BreachedPasswords.MaxEntryChars + " characters; the loader reported success with 0 entries");
            }
            finally { File.Delete(path); }
        }

        /// <summary>One line of 4.9 MB (no newline at all): bounded memory and time, no partial load.</summary>
        [Test]
        public void Verify_OperatorFileOneHugeLineIsBoundedInTimeAndMemory()
        {
            string path = Temp(new string('q', 4_900_000));
            try
            {
                long before = Allocated();
                var sw = Stopwatch.StartNew();
                bool ok = BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem);
                sw.Stop();
                long allocated = Allocated() - before;
                TestContext.Out.WriteLine("4.9 MB single line: ok=" + ok + " entries=" + (ok ? list.OperatorEntries : -1) + " time=" + sw.ElapsedMilliseconds + " ms allocated=" + (allocated / 1024) + " KiB");
                Assert.Less(sw.ElapsedMilliseconds, 5_000);
                if (allocated >= 0)
                    Assert.Less(allocated, 64L * 1024 * 1024, "allocation stays a small multiple of the file");
            }
            finally { File.Delete(path); }
        }

        /// <summary>Five megabytes of distinct eight-character lines: the largest honest-looking hostile file. Bounded time and memory, every entry loaded.</summary>
        [Test]
        public void Verify_OperatorFileAtTheLimitOfUniqueLinesIsBoundedAndLoadsEveryEntry()
        {
            var sb = new StringBuilder(BreachedPasswords.MaxOperatorFileBytes);
            int n = 0;
            while (sb.Length + 9 < BreachedPasswords.MaxOperatorFileBytes - 16)
            {
                sb.Append("zq").Append((n++).ToString("D6", CultureInfo.InvariantCulture)).Append('\n');
            }
            string path = Temp(sb.ToString());
            try
            {
                long gc0 = GC.GetTotalMemory(true);
                var sw = Stopwatch.StartNew();
                bool ok = BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem);
                sw.Stop();
                long held = GC.GetTotalMemory(true) - gc0;
                TestContext.Out.WriteLine("5 MB unique lines: entries=" + n + " ok=" + ok + " load=" + sw.ElapsedMilliseconds + " ms retained=" + (held / (1024 * 1024)) + " MiB");
                Assert.IsTrue(ok, problem);
                Assert.AreEqual(n, list.OperatorEntries);
                Assert.IsTrue(list.IsListed("zq" + (n - 1).ToString("D6", CultureInfo.InvariantCulture)));
                Assert.Less(sw.ElapsedMilliseconds, 5_000);
                Assert.Less(held, 200L * 1024 * 1024);
                GC.KeepAlive(list);
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void Verify_OperatorFileSpecialFilesAreBoundedInTimeAndLoadNothing()
        {
            foreach (string special in new[] { "/dev/zero", "/dev/urandom", "/proc/self/maps", "/proc/self/environ" })
            {
                if (!File.Exists(special))
                    continue;
                var sw = Stopwatch.StartNew();
                bool ok = BreachedPasswords.TryLoadWithOperatorFile(special, out PasswordBlocklist list, out string problem);
                sw.Stop();
                TestContext.Out.WriteLine(special + ": ok=" + ok + " problem='" + problem + "' time=" + sw.ElapsedMilliseconds + " ms");
                Assert.Less(sw.ElapsedMilliseconds, 5_000, special);
                Assert.IsTrue(!ok || list.OperatorEntries == 0, special + " loaded " + (ok ? list.OperatorEntries : 0) + " entries");
            }
        }

        [Test]
        public void Verify_OperatorFileSymlinkToAHugeFileIsRefusedAndToASmallOneWorks()
        {
            string big = Temp(new byte[BreachedPasswords.MaxOperatorFileBytes + 1000]);
            string small = Temp("symlinkedword99\n");
            string link1 = Path.Combine(Path.GetTempPath(), "p3v-link-" + Guid.NewGuid().ToString("N"));
            string link2 = Path.Combine(Path.GetTempPath(), "p3v-link-" + Guid.NewGuid().ToString("N"));
            try
            {
#if NET6_0_OR_GREATER
                try
                {
                    File.CreateSymbolicLink(link1, big); // lint-ok: guarded by NET6_0_OR_GREATER, the Unity profile never compiles it
                    File.CreateSymbolicLink(link2, small); // lint-ok: guarded by NET6_0_OR_GREATER
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is PlatformNotSupportedException)
                {
                    Assert.Ignore("no symbolic links here");
                }
#else
                Assert.Ignore("symbolic links need .NET 6");
#endif
                Assert.IsFalse(BreachedPasswords.TryLoadWithOperatorFile(link1, out _, out string p1), "a link to a 5 MB+ file");
                StringAssert.Contains("larger", p1);
                Assert.IsTrue(BreachedPasswords.TryLoadWithOperatorFile(link2, out PasswordBlocklist l2, out string p2), p2);
                Assert.IsTrue(l2.IsListed("symlinkedword99"));
            }
            finally { File.Delete(link1); File.Delete(link2); File.Delete(big); File.Delete(small); }
        }

        [Test]
        public void Verify_OperatorFileBinaryGarbageThatIsValidUtf8IsBounded()
        {
            // every byte below 0x80 is valid UTF-8: random "binary" that happens to be ASCII-only is accepted as a list
            var rng = new Random(424242);
            var bytes = new byte[100_000];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = (byte)rng.Next(0, 128);
            string path = Temp(bytes);
            try
            {
                bool ok = BreachedPasswords.TryLoadWithOperatorFile(path, out PasswordBlocklist list, out string problem);
                TestContext.Out.WriteLine("seed 424242, 100 KB of random 7-bit bytes: ok=" + ok + " entries=" + (ok ? list.OperatorEntries : -1) + " problem=" + problem);
                int withControl = ok ? list.AllEntries().Count(e => e.Any(c => c < 32 && c != '\t')) : 0;
                TestContext.Out.WriteLine("entries holding control characters: " + withControl + " (informational: a binary file that is pure 7-bit ASCII is accepted as a list)");
                Assert.Less(withControl, 1000);
            }
            finally { File.Delete(path); }
        }

        // ================================================================== false positives
        private static List<string> Vocabulary()
        {
            var words = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string f in new[] { "GPL-3", "GPL-2", "Apache-2.0", "GFDL-1.3", "Artistic", "BSD", "MPL-2.0", "LGPL-3" })
            {
                string p = "/usr/share/common-licenses/" + f;
                if (!File.Exists(p))
                    continue;
                string text = File.ReadAllText(p).ToLowerInvariant();
                var cur = new StringBuilder();
                foreach (char c in text + " ")
                {
                    if (c >= 'a' && c <= 'z')
                        cur.Append(c);
                    else
                    {
                        if (cur.Length >= 4 && cur.Length <= 10)
                            words.Add(cur.ToString());
                        cur.Clear();
                    }
                }
            }
            if (words.Count < 500)
                foreach (string w in BreachedPasswords.EmbeddedEntries().Where(w => w.All(char.IsLetter)))
                    words.Add(w);
            return words.ToList();
        }

        [Test]
        public void Verify_ManyRandomPassphrasesAndRandomStringsAreNotRefused()
        {
            int seed = 20261127;
            TestContext.Out.WriteLine("seed " + seed);
            var rng = new Random(seed);
            List<string> english = Vocabulary();
            List<string> breachedWords = BreachedPasswords.EmbeddedEntries().Where(w => w.All(char.IsLetter)).ToList();
            string[] seps = { " ", "-", "", ".", "_", ", " };
            int refused = 0, refusedSeparated = 0, total = 0;
            var reasons = new Dictionary<string, int>();
            var examples = new List<string>();
            for (int i = 0; i < 100_000; i++)
            {
                List<string> vocab = (i & 1) == 0 ? english : breachedWords; // the second half is the harshest: every word is itself a common password
                int count = 3 + rng.Next(3);
                string sep = seps[rng.Next(seps.Length)];
                var parts = new List<string>();
                for (int k = 0; k < count; k++)
                {
                    string w = vocab[rng.Next(vocab.Count)];
                    if (rng.Next(4) == 0)
                        w = char.ToUpperInvariant(w[0]) + w.Substring(1);
                    parts.Add(w);
                }
                string p = string.Join(sep, parts);
                if (rng.Next(3) == 0)
                    p += rng.Next(0, 1000).ToString(CultureInfo.InvariantCulture);
                if (p.Length > PasswordRules.MaxLength)
                    continue;
                total++;
                if (!PasswordRules.IsAcceptable("playerone", p, out string reason))
                {
                    refused++;
                    if (sep.Length > 0 && sep != ".")
                        refusedSeparated++;
                    reasons[reason] = reasons.TryGetValue(reason, out int c) ? c + 1 : 1;
                    if (examples.Count < 8)
                        examples.Add(p + " -> " + reason);
                }
            }
            TestContext.Out.WriteLine("passphrases of 3-5 words: " + total + " checked, " + refused + " refused (" + refusedSeparated + " with a visible separator). " + string.Join("; ", reasons.Select(kv => kv.Key + " x" + kv.Value)));
            foreach (string e in examples)
                TestContext.Out.WriteLine("  refused: " + e);
            Assert.AreEqual(0, refused, "a strong passphrase must never be refused");

            int strRefused = 0;
            const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789!@#$%^&*()-_=+[]{};:,.<>/?";
            var strExamples = new List<string>();
            for (int i = 0; i < 100_000; i++)
            {
                var sb = new StringBuilder(12);
                for (int k = 0; k < 12; k++)
                    sb.Append(alphabet[rng.Next(alphabet.Length)]);
                if (!PasswordRules.IsAcceptable("playerone", sb.ToString(), out string reason))
                {
                    strRefused++;
                    if (strExamples.Count < 5)
                        strExamples.Add(sb + " -> " + reason);
                }
            }
            TestContext.Out.WriteLine("random 12-character strings: 100000 checked, " + strRefused + " refused");
            foreach (string e in strExamples)
                TestContext.Out.WriteLine("  refused: " + e);
            Assert.AreEqual(0, strRefused);
        }

        /// <summary>FINDING (low): a short but legal account name (4 characters) refuses every passphrase that merely contains it as a substring. Printed, not asserted: how often?</summary>
        [Test]
        public void Verify_HowOftenDoesAFourLetterAccountNameRefuseAnHonestPassphrase()
        {
            var rng = new Random(7);
            List<string> english = Vocabulary();
            string[] names = { "test", "user", "alex", "mike", "john", "love", "king", "star", "that", "ever", "ther", "here", "time", "name", "play", "game", "dark", "wolf", "tion", "1234" };
            var report = new StringBuilder();
            double worst = 0;
            string worstName = "";
            foreach (string name in names)
            {
                int refused = 0, n = 20_000;
                for (int i = 0; i < n; i++)
                {
                    int count = 3 + rng.Next(3);
                    var parts = new List<string>();
                    for (int k = 0; k < count; k++)
                        parts.Add(english[rng.Next(english.Count)]);
                    string p = string.Join("-", parts);
                    if (!PasswordRules.IsAcceptable(name, p, out string reason) && reason.Contains("account name"))
                        refused++;
                }
                double rate = 100.0 * refused / n;
                report.Append(name).Append('=').Append(rate.ToString("0.00", CultureInfo.InvariantCulture)).Append("% ");
                if (rate > worst)
                {
                    worst = rate;
                    worstName = name;
                }
            }
            TestContext.Out.WriteLine("passphrases of 3-5 common English words refused as 'contains the account name' per 4-letter name: " + report);
            Assert.Less(worst, 5.0, "the name '" + worstName + "' alone refuses " + worst.ToString("0.0", CultureInfo.InvariantCulture) + "% of honest passphrases");
        }

        [Test]
        public void Verify_AShortNameDoesNotMakeEveryPasswordContainingItFail()
        {
            Assert.IsTrue(PasswordRules.IsAcceptable("al", "alphabet-soup-with-salad-9", out string r1), r1);
            Assert.IsTrue(PasswordRules.IsAcceptable("Bob", "violet-bob-lantern-42", out string r2), r2);
            Assert.IsTrue(PasswordRules.IsAcceptable("ab_", "tab_tab_tab-k9", out string r3), r3);
            // the unicode rules: a name is ASCII; a password that contains the ASCII-lowered name still counts
            Assert.IsFalse(PasswordRules.IsAcceptable("Thorgrim", "xx-THORGRIM-yy-77", out _));
        }

        // ================================================================== case folding, culture, unicode
        [Test]
        public void Verify_TheRulesAreTheSameUnderTurkishAndGermanCulture()
        {
            string[] samples = { "PASSWORD123", "Password1!", "pAsSwOrD", "I-LOVE-YOU-1", "QWERTYUIOP", "ıllıı-dotless-lantern-9", "İSTANBUL-lantern-42", "Thorgrim", "ABCDEFGH", "STRASSE-lantern-77" };
            CultureInfo saved = CultureInfo.CurrentCulture, savedUi = CultureInfo.CurrentUICulture;
            try
            {
                var invariant = new List<string>();
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                foreach (string s in samples)
                    invariant.Add(PasswordRules.IsAcceptable("thorgrim", s, out string r) + "|" + r + "|" + BreachedPasswords.Embedded.IsListed(s));
                foreach (string culture in new[] { "tr-TR", "de-DE", "az-Latn-AZ", "lt-LT" })
                {
                    CultureInfo c;
                    try { c = new CultureInfo(culture); }
                    catch (CultureNotFoundException) { continue; }
                    CultureInfo.CurrentCulture = c;
                    CultureInfo.CurrentUICulture = c;
                    for (int i = 0; i < samples.Length; i++)
                        Assert.AreEqual(invariant[i], PasswordRules.IsAcceptable("thorgrim", samples[i], out string r) + "|" + r + "|" + BreachedPasswords.Embedded.IsListed(samples[i]), culture + ": " + samples[i]);
                }
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
                CultureInfo.CurrentUICulture = savedUi;
            }
        }

        /// <summary>FINDING (low): compatibility forms of a listed password (full-width Latin, as typed with a CJK IME left in full-width mode) are not folded, so they pass the list.</summary>
        [Test]
        public void Verify_FullWidthVariantsOfAListedPasswordAreRefused()
        {
            string fullWidth = new string("password123".Select(c => c >= '!' && c <= '~' ? (char)(c + 0xFEE0) : c).ToArray());
            Assert.IsFalse(PasswordRules.IsAcceptable("somebody", fullWidth, out _), "U+FF50.. (the full-width spelling of 'password123') is the same password after NFKC and must be refused like it");
        }

        // ================================================================== normalisation of the password itself (CH25)
        /// <summary>FINDING: CH25 asks for passwords to be canonicalised (NFKC, then UTF-8) before hashing. They are not: the same visible password typed as NFC and as NFD (macOS file dialogs, some IMEs and Android keyboards) is two different passwords, so a player with an accented password can be locked out of their account on a second device.</summary>
        [Test]
        public void Verify_ThePasswordIsCanonicalisedBeforeHashing_NfcAndNfdLogInTheSame()
        {
            string nfc = "café-lantern-pass-42";
            string nfd = nfc.Normalize(NormalizationForm.FormD);
            Assert.AreNotEqual(nfc, nfd, "the two spellings differ in code points");
            using (ICharacterDatabase db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, new ManualClock(1_000_000_000L), new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0, HashAttemptsBurst = 0 });
                Assert.IsTrue(svc.Register("jose", nfc, "10.0.0.1").Ok);
                AccountResult r = svc.Login("jose", nfd, "10.0.0.2");
                Assert.IsTrue(r.Ok, "the same password typed in decomposed form was refused: " + r.Message);
            }
        }

        // ================================================================== cost
        [Test]
        public void Verify_ACheckAllocatesAndCostsLittle_EvenForTheLongestHostilePassword()
        {
            string[] samples =
            {
                "Tr1cky-Lantern!9", new string('a', 127) + "1", string.Concat(Enumerable.Repeat("ab12", 32)), string.Concat(Enumerable.Repeat("p@ssw0rd!", 15)).Substring(0, 128),
                "correct horse battery staple 12", new string('9', 128),
            };
            foreach (string s in samples)
                PasswordRules.IsAcceptable("playerone", s, out _); // warm up: builds the list
            long worstBytes = 0;
            double worstUs = 0;
            foreach (string s in samples)
            {
                const int N = 20_000;
                long a0 = Allocated();
                var sw = Stopwatch.StartNew();
                for (int i = 0; i < N; i++)
                    PasswordRules.IsAcceptable("playerone", s, out _);
                sw.Stop();
                long perCall = (Allocated() - a0) / N;
                double us = sw.Elapsed.TotalMilliseconds * 1000.0 / N;
                TestContext.Out.WriteLine("len " + s.Length + ": " + perCall + " bytes and " + us.ToString("0.0", CultureInfo.InvariantCulture) + " us per check");
                worstBytes = Math.Max(worstBytes, perCall);
                worstUs = Math.Max(worstUs, us);
            }
            Assert.Less(worstBytes, 16 * 1024, "bytes allocated per check");
            Assert.Less(worstUs, 500.0, "microseconds per check");
        }

        [Test]
        public void Verify_TheLazyBuildIsThreadSafeAndTheSetIsReadOnlyForManyReaders()
        {
            var errors = new System.Collections.Concurrent.ConcurrentBag<string>();
            Parallel.For(0, 64, new ParallelOptions { MaxDegreeOfParallelism = 16 }, t =>
            {
                var rng = new Random(t);
                for (int i = 0; i < 20_000; i++)
                {
                    string p = (i % 3 == 0 ? "Password" : "Pa55-" + rng.Next()) + (i % 7);
                    bool a = PasswordRules.IsAcceptable("n" + t, p, out string reason);
                    if (!a && reason.Length == 0)
                        errors.Add("empty reason");
                }
            });
            CollectionAssert.IsEmpty(errors);
            Assert.AreEqual(10_000, BreachedPasswords.Embedded.Count);
        }

        [Test]
        public void Verify_TheRefusalTextsLeakNeitherThePasswordNorTheList()
        {
            string[] passwords = { "Passw0rd123!", "xx-thorgrim-yy-77", "abcdefgh", "ababababab", "iloveyou2024", "monkey-123" };
            foreach (string p in passwords)
            {
                if (PasswordRules.IsAcceptable("thorgrim", p, out string reason))
                    continue;
                Assert.Less(reason.Length, 80, reason);
                StringAssert.DoesNotContain(p.ToLowerInvariant(), reason.ToLowerInvariant());
                Assert.IsFalse(reason.Any(char.IsDigit), "no number in a reason: " + reason);
            }
            // the same answer for the embedded list and for the small set: no way to tell which list a word is on
            Assert.IsFalse(PasswordRules.IsAcceptable("x", "password", out string a));
            Assert.IsFalse(PasswordRules.IsAcceptable("x", "football99", out string b));
            Assert.AreEqual(a, b);
        }
    }
}
#endif
