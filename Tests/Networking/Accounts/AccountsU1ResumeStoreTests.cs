#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The device side of "stay logged in": the file store of resume tokens (<see cref="FileResumeTokenStore"/>, which the Unity <c>ResumeTokenStore</c> wraps) and the operator's launch options for the token policy and the password list.
    /// Canaries: a token must never appear in a file name, a warning, an exception or a ToString; a launch problem must never echo a value.
    /// </summary>
    public class AccountsU1ResumeStoreTests
    {
        private string dir;

        private const string FpA = "1234-ABCD-5678-EF01-2345-6789-ABCD-EF01";
        private const string FpB = "FFFF-0000-1111-2222-3333-4444-5555-6666";

        [SetUp]
        public void Setup()
        {
            dir = Path.Combine(Path.GetTempPath(), "sm_resume_u1_" + Hex.Encode(SystemRandom.Bytes(6)));
        }

        [TearDown]
        public void Teardown()
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch (Exception)
            {
            }
        }

        private static byte[] Token(byte seed)
        {
            var t = new byte[AccountLimits.ResumeTokenBytes];
            for (int i = 0; i < t.Length; i++)
                t[i] = (byte)(seed + i * 7 + 0x5b);
            return t;
        }

        private string[] TokFiles() => Directory.Exists(dir) ? Directory.GetFiles(dir, "*.tok") : new string[0];

        // ------------------------------------------------------------------ the contract
        [Test]
        public void SaveThenLoad_ReturnsTheToken_PerServerIdentity_AndALoadedArrayIsACopy()
        {
            var store = new FileResumeTokenStore(dir);
            Assert.IsNull(store.Load(FpA), "nothing stored yet");
            Assert.IsFalse(Directory.Exists(dir), "reading creates nothing");
            store.Save(FpA, Token(1));
            store.Save(FpB, Token(2));
            Assert.AreEqual(Token(1), store.Load(FpA));
            Assert.AreEqual(Token(2), store.Load(FpB));
            byte[] got = store.Load(FpA);
            Array.Clear(got, 0, got.Length); // the client zeroes what it gets
            Assert.AreEqual(Token(1), store.Load(FpA), "the stored token is not the array the caller holds");
            Assert.IsTrue(store.Has(FpA));
            Assert.IsFalse(store.Has("0000-0000"));
            Assert.AreEqual(2, store.Count);
            store.Save(FpA, Token(9));
            Assert.AreEqual(Token(9), store.Load(FpA), "a new token replaces the old one (rotation)");
            Assert.AreEqual(2, store.Count);
            store.Clear(FpA);
            Assert.IsNull(store.Load(FpA));
            Assert.AreEqual(Token(2), store.Load(FpB));
        }

        [Test]
        public void TheFileHoldsAVersionByteTheTokenAndTheFingerprint_AndItsNameShowsNeither()
        {
            var store = new FileResumeTokenStore(dir);
            byte[] token = Token(3);
            store.Save(FpA, token);
            string file = TokFiles().Single();
            string name = Path.GetFileName(file);
            Assert.AreEqual(FileResumeTokenStore.FileNameFor(FpA), name);
            StringAssert.DoesNotContain(FpA.Replace("-", ""), name.ToUpperInvariant());
            StringAssert.DoesNotContain(Hex.Encode(token), name);
            byte[] raw = File.ReadAllBytes(file);
            Assert.AreEqual(FileResumeTokenStore.FormatVersion, raw[0]);
            Assert.AreEqual(token, raw.Skip(1).Take(token.Length).ToArray());
            Assert.AreEqual(FpA, Encoding.UTF8.GetString(raw, 1 + token.Length, raw.Length - 1 - token.Length));
            Assert.LessOrEqual(raw.Length, FileResumeTokenStore.MaxFileBytes);
        }

        [Test]
        public void AWrite_LeavesNoTemporaryFile_AndAFailedFolderIsSwallowed()
        {
            var store = new FileResumeTokenStore(dir);
            for (int i = 0; i < 5; i++)
                store.Save(FpA, Token((byte)i));
            Assert.AreEqual(1, Directory.GetFiles(dir).Length, "one file per server, no .tmp left behind");

            // the folder cannot be made (its name is a file): nothing throws, nothing is stored, the player just types the password next time
            string blocker = Path.Combine(dir, "blocked");
            File.WriteAllText(blocker, "x");
            var broken = new FileResumeTokenStore(Path.Combine(blocker, "sub"));
            Assert.DoesNotThrow(() => broken.Save(FpA, Token(1)));
            Assert.IsNull(broken.Load(FpA));
            Assert.DoesNotThrow(() => broken.Clear(FpA));
            Assert.AreEqual(0, broken.RetainOnly(new string[0]));
        }

        [Test]
        public void InvalidArguments_StoreNothing_AndCreateNoFolder()
        {
            var store = new FileResumeTokenStore(dir);
            store.Save(null, Token(1));
            store.Save("", Token(1));
            store.Save(FpA, null);
            store.Save(FpA, new byte[15]);
            store.Save(FpA, new byte[17]);
            store.Save(new string('F', FileResumeTokenStore.MaxFingerprintBytes + 1), Token(1));
            store.Save("line\nbreak", Token(1));
            Assert.IsFalse(Directory.Exists(dir));
            Assert.IsNull(store.Load(null));
            Assert.IsNull(store.Load(""));
            Assert.Throws<ArgumentException>(() => new FileResumeTokenStore(" "));
        }

        // ------------------------------------------------------------------ permissions
        [Test]
        public void OnUnix_TheFileIsOwnerOnly_AndSoIsTheFolder()
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                Assert.Ignore("Windows keeps a profile folder private by its ACL; nothing to chmod.");
            string warning = null;
            var store = new FileResumeTokenStore(dir, w => warning = w);
            store.Save(FpA, Token(4));
            Assert.IsNull(warning, "chmod works here: no warning");
            AssertMode("600", TokFiles().Single(), "the token file: read and write for the owner only");
            AssertMode("700", dir, "the folder: owner only");
            store.Save(FpA, Token(5)); // a replaced file keeps the mode
            AssertMode("600", TokFiles().Single(), "a replaced file keeps the mode");
        }

        /// <summary>
        /// The permission bits of a file or folder as octal text ("600"), or null when this machine cannot say. The framework's own reader (File.GetUnixFileMode) is .NET 7+ and does not exist in Unity's profile, so
        /// the check must not depend on it: where the framework has it, the answer is cross-checked against the portable reader (<see cref="StatMode"/>), which is what Unity runs.
        /// </summary>
        private static string Mode(string path)
        {
#if NET7_0_OR_GREATER
            string framework = Convert.ToString((int)File.GetUnixFileMode(path), 8);
            string portable = StatMode(path);
            if (portable != null)
                Assert.AreEqual(framework, portable, "the portable reader (stat) agrees with the framework's: " + path);
            return framework;
#else
            return StatMode(path);
#endif
        }

        /// <summary>The mode bits from the platform's <c>stat</c> (GNU: <c>-c %a</c>, BSD and macOS: <c>-f %Lp</c>), null when neither works.</summary>
        private static string StatMode(string path)
        {
            foreach (string format in new[] { "-c %a", "-f %Lp" })
            {
                try
                {
                    var info = new System.Diagnostics.ProcessStartInfo("stat", format + " \"" + path + "\"")
                    {
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(info))
                    {
                        string output = p.StandardOutput.ReadToEnd().Trim();
                        p.StandardError.ReadToEnd();
                        if (!p.WaitForExit(10_000))
                        {
                            try { p.Kill(); } catch (Exception) { }
                            continue;
                        }
                        if (p.ExitCode == 0 && output.Length > 0 && output.All(char.IsDigit))
                            return output;
                    }
                }
                catch (Exception)
                {
                    // no stat here (or it cannot start): try the other spelling
                }
            }
            return null;
        }

        private static void AssertMode(string expectedOctal, string path, string what)
        {
            string actual = Mode(path);
            if (actual == null)
                Assert.Inconclusive("This machine cannot report the permission bits (no File.GetUnixFileMode and no stat): " + what);
            Assert.AreEqual(expectedOctal, actual, what + " (" + path + ")");
        }

        // ------------------------------------------------------------------ a file that is not exactly ours is never used, and is deleted
        [Test]
        public void ADamagedOrForeignFile_IsNeverUsed_AndIsDeleted()
        {
            var store = new FileResumeTokenStore(dir);
            store.Save(FpA, Token(1));
            string file = TokFiles().Single();
            byte[] good = File.ReadAllBytes(file);

            var cases = new Dictionary<string, byte[]>
            {
                ["another version"] = new byte[] { 2 }.Concat(good.Skip(1)).ToArray(),
                ["no fingerprint"] = good.Take(1 + AccountLimits.ResumeTokenBytes).ToArray(),
                ["empty"] = new byte[0],
                ["too large"] = good.Concat(new byte[FileResumeTokenStore.MaxFileBytes]).ToArray(),
                ["fingerprint of another server"] = good.Take(1 + AccountLimits.ResumeTokenBytes).Concat(Encoding.UTF8.GetBytes(FpB)).ToArray(),
                ["not utf-8"] = good.Take(1 + AccountLimits.ResumeTokenBytes).Concat(new byte[] { 0xff, 0xfe, 0xfd }).ToArray(),
            };
            foreach (KeyValuePair<string, byte[]> c in cases)
            {
                File.WriteAllBytes(file, c.Value);
                Assert.IsNull(store.Load(FpA), c.Key);
                Assert.IsFalse(File.Exists(file), c.Key + ": a file that cannot be trusted is deleted, not kept");
            }
            store.Save(FpA, Token(1));
            Assert.AreEqual(Token(1), store.Load(FpA), "and the store works again");
        }

        // ------------------------------------------------------------------ bounded
        [Test]
        public void TheFolderIsBounded_ANewServerBeyondTheLimitIsNotStored_ButAKnownOneStillRotates()
        {
            var store = new FileResumeTokenStore(dir);
            for (int i = 0; i < FileResumeTokenStore.MaxFiles; i++)
                store.Save("FP-" + i.ToString("D4"), Token((byte)i));
            Assert.AreEqual(FileResumeTokenStore.MaxFiles, store.Count);
            store.Save("FP-EXTRA", Token(99));
            Assert.AreEqual(FileResumeTokenStore.MaxFiles, store.Count, "a hostile list of servers cannot grow the folder");
            Assert.IsNull(store.Load("FP-EXTRA"));
            store.Save("FP-0003", Token(77));
            Assert.AreEqual(Token(77), store.Load("FP-0003"), "a server that is already stored may still rotate its token");
        }

        // ------------------------------------------------------------------ a server key change
        [Test]
        public void RetainOnly_KeepsTheProvenKey_DeletesTheRest_AndNeverTouchesForeignFiles()
        {
            var store = new FileResumeTokenStore(dir);
            store.Save(FpA, Token(1));
            store.Save(FpB, Token(2));
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "mine");
            File.WriteAllText(Path.Combine(dir, "tdeadbeef.tok"), "a name that is not ours (wrong length)");
            string oldTemp = Path.Combine(dir, "w0011223344556677.tmp");
            File.WriteAllBytes(oldTemp, new byte[] { 1 });
            File.SetLastWriteTimeUtc(oldTemp, DateTime.UtcNow.AddHours(-1));
            string freshTemp = Path.Combine(dir, "w8899aabbccddeeff.tmp");
            File.WriteAllBytes(freshTemp, new byte[] { 1 });

            Assert.AreEqual(1, store.RetainOnly(new[] { FpB }), "the token of the key that is no longer proven goes");
            Assert.IsNull(store.Load(FpA));
            Assert.AreEqual(Token(2), store.Load(FpB));
            Assert.IsTrue(File.Exists(Path.Combine(dir, "notes.txt")), "foreign files are not ours to delete");
            Assert.IsTrue(File.Exists(Path.Combine(dir, "tdeadbeef.tok")));
            Assert.IsFalse(File.Exists(oldTemp), "the leftover of a crashed write is cleaned");
            Assert.IsTrue(File.Exists(freshTemp), "a temporary file of a write that may be running is not");

            Assert.AreEqual(1, store.ClearAll(), "forget everything on this device");
            Assert.AreEqual(0, store.Count);
            Assert.IsTrue(File.Exists(Path.Combine(dir, "notes.txt")));
            Assert.AreEqual(0, new FileResumeTokenStore(Path.Combine(dir, "does-not-exist")).RetainOnly(new[] { FpA }));
        }

        // ------------------------------------------------------------------ canaries
        [Test]
        public void TheTokenNeverAppearsInAWarningAnExceptionOrAToString()
        {
            var warnings = new List<string>();
            var store = new FileResumeTokenStore(dir, w => warnings.Add(w));
            byte[] token = Token(0x41);
            string hex = Hex.Encode(token), b64 = Convert.ToBase64String(token);
            store.Save(FpA, token);
            store.Load(FpA);
            store.Has(FpA);
            store.RetainOnly(new[] { FpB });

            var seen = new List<string> { store.ToString(), FileResumeTokenStore.PermissionWarning };
            seen.AddRange(warnings);
            // the same calls with a store that cannot work: whatever comes out of it (an exception would be the worst) holds no token
            var broken = new FileResumeTokenStore(Path.Combine(dir, "x" + new string('y', 5000)));
            try
            {
                broken.Save(FpA, token);
                broken.Load(FpA);
            }
            catch (Exception e)
            {
                seen.Add(e.ToString());
            }
            foreach (string text in seen)
            {
                StringAssert.DoesNotContain(hex, text.ToLowerInvariant());
                StringAssert.DoesNotContain(b64, text);
                StringAssert.DoesNotContain(dir, text, "no path either");
            }
            Assert.IsEmpty(TokFiles().Where(f => File.ReadAllText(f).Contains("password")));
        }

        [Test]
        public void TheStoreWorksUnderTheAccountClientContract_NoClientIsNeededToRoundTripARotation()
        {
            // what AccountClient does: Load -> Resume (zeroes the array) -> the server answers with a rotated token -> Save -> the old one is gone
            var store = new FileResumeTokenStore(dir);
            store.Save(FpA, Token(1));
            byte[] presented = store.Load(FpA);
            Array.Clear(presented, 0, presented.Length);
            store.Save(FpA, Token(2));
            Assert.AreEqual(Token(2), store.Load(FpA));
            Assert.AreEqual(1, TokFiles().Length);
            store.Clear(FpA);
            Assert.AreEqual(0, TokFiles().Length, "a refused resume (NeedPassword) forgets the token");
        }

        // ================================================================== the operator's launch options
        [Test]
        public void LaunchOptions_TokenPolicy_FromTheCommandLine_AppliesToThePolicy()
        {
            PersistenceLaunchOptions o = PersistenceLaunchOptions.Parse(new[] { "game", "-resume", "off", "-resumedays", "7", "-resumegrace=30", "-tokenbinding", "none", "-passwordlist", "/etc/sm/banned.txt" });
            Assert.IsEmpty(o.Problems);
            Assert.AreEqual(false, o.ResumeTokens);
            Assert.AreEqual(7, o.ResumeTokenDays);
            Assert.AreEqual(30, o.ResumeGraceSeconds);
            Assert.AreEqual(TokenBinding.None, o.TokenBinding);
            var policy = new AccountPolicy();
            o.ApplyTo(policy);
            Assert.IsFalse(policy.ResumeTokens);
            Assert.AreEqual(7 * 86_400_000L, policy.ResumeTokenTtlMs);
            Assert.AreEqual(30_000L, policy.ResumeReplayGraceMs);
            Assert.AreEqual(TokenBinding.None, policy.TokenBinding);
            Assert.AreEqual("/etc/sm/banned.txt", policy.PasswordListFile);

            PersistenceLaunchOptions on = PersistenceLaunchOptions.Parse(new[] { "-resume", "ON", "-tokenbinding", "PREFIX" });
            Assert.IsEmpty(on.Problems);
            var p2 = new AccountPolicy { ResumeTokens = false };
            on.ApplyTo(p2);
            Assert.IsTrue(p2.ResumeTokens);
            Assert.AreEqual(TokenBinding.Prefix, p2.TokenBinding);
        }

        [Test]
        public void LaunchOptions_NothingGiven_LeavesThePolicyAlone()
        {
            PersistenceLaunchOptions o = PersistenceLaunchOptions.Parse(new[] { "-db", "local", "-serverid", "x" }, k => null);
            Assert.IsEmpty(o.Problems);
            Assert.IsNull(o.ResumeTokens);
            Assert.IsNull(o.ResumeTokenDays);
            var policy = new AccountPolicy { PasswordListFile = "kept.txt" };
            var defaults = new AccountPolicy();
            o.ApplyTo(policy);
            Assert.AreEqual(defaults.ResumeTokens, policy.ResumeTokens);
            Assert.AreEqual(defaults.ResumeTokenTtlMs, policy.ResumeTokenTtlMs);
            Assert.AreEqual(defaults.ResumeReplayGraceMs, policy.ResumeReplayGraceMs);
            Assert.AreEqual(defaults.TokenBinding, policy.TokenBinding);
            Assert.AreEqual("kept.txt", policy.PasswordListFile, "an empty option does not wipe a list the code configured");
        }

        [Test]
        public void LaunchOptions_Environment_IsReadForWhatTheCommandLineDidNotGive_AndTheCommandLineWins()
        {
            var env = new Dictionary<string, string>
            {
                { "SM_RESUME_TOKENS", "off" }, { "SM_RESUME_TTL_DAYS", "14" }, { "SM_RESUME_GRACE_SECONDS", "60" }, { "SM_TOKEN_BINDING", "none" }, { "SM_PASSWORD_LIST", "env.txt" },
            };
            Func<string, string> get = k => env.TryGetValue(k, out string v) ? v : null;
            PersistenceLaunchOptions fromEnv = PersistenceLaunchOptions.Parse(new string[0], get);
            Assert.IsEmpty(fromEnv.Problems);
            Assert.AreEqual(false, fromEnv.ResumeTokens);
            Assert.AreEqual(14, fromEnv.ResumeTokenDays);
            Assert.AreEqual(60, fromEnv.ResumeGraceSeconds);
            Assert.AreEqual(TokenBinding.None, fromEnv.TokenBinding);
            Assert.AreEqual("env.txt", fromEnv.PasswordListFile);

            PersistenceLaunchOptions both = PersistenceLaunchOptions.Parse(new[] { "-resume", "on", "-resumedays", "3" }, get);
            Assert.IsEmpty(both.Problems);
            Assert.AreEqual(true, both.ResumeTokens, "the command line wins");
            Assert.AreEqual(3, both.ResumeTokenDays);
            Assert.AreEqual(60, both.ResumeGraceSeconds, "what the command line did not say comes from the environment");

            // a WRONG command-line value is a problem; it does not quietly fall back to the environment's value
            PersistenceLaunchOptions wrong = PersistenceLaunchOptions.Parse(new[] { "-resumedays", "abc" }, get);
            Assert.AreEqual(1, wrong.Problems.Count);
            Assert.IsNull(wrong.ResumeTokenDays);
        }

        [Test]
        public void LaunchOptions_AProblemNamesTheOptionAndWhatItAccepts_NeverTheValue()
        {
            const string canary = "hunter2-Canary-Secret";
            var env = new Dictionary<string, string> { { "SM_RESUME_GRACE_SECONDS", canary }, { "SM_TOKEN_BINDING", canary + "b" } };
            Func<string, string> get = k => env.TryGetValue(k, out string v) ? v : null;
            PersistenceLaunchOptions o = PersistenceLaunchOptions.Parse(new[] { "-resume", canary, "-resumedays", canary, "-resumedays2", canary }, get);
            Assert.GreaterOrEqual(o.Problems.Count, 4);
            foreach (string p in o.Problems)
            {
                StringAssert.DoesNotContain("hunter2", p);
                StringAssert.DoesNotContain("Canary", p);
            }
            Assert.IsTrue(o.Problems.Any(p => p.StartsWith("-resume takes on or off")));
            Assert.IsTrue(o.Problems.Any(p => p.StartsWith("-resumedays takes")));
            Assert.IsTrue(o.Problems.Any(p => p.StartsWith("SM_RESUME_GRACE_SECONDS takes")));
            Assert.IsTrue(o.Problems.Any(p => p.StartsWith("SM_TOKEN_BINDING takes")));

            // every malformed form is a problem, not a default
            foreach (string[] args in new[]
            {
                new[] { "-resume" }, new[] { "-resume", "maybe" }, new[] { "-resumedays", "0" }, new[] { "-resumedays", "367" }, new[] { "-resumedays", "-1" }, new[] { "-resumedays", "1.5" },
                new[] { "-resumedays", "99999999999" }, new[] { "-resumegrace", "3601" }, new[] { "-resumegrace", "" }, new[] { "-tokenbinding", "network" },
            })
            {
                PersistenceLaunchOptions bad = PersistenceLaunchOptions.Parse(args);
                Assert.AreEqual(1, bad.Problems.Count, string.Join(" ", args));
            }
            // and the boundaries are accepted
            foreach (string[] args in new[] { new[] { "-resumedays", "1" }, new[] { "-resumedays", "366" }, new[] { "-resumegrace", "0" }, new[] { "-resumegrace", "3600" } })
                Assert.IsEmpty(PersistenceLaunchOptions.Parse(args).Problems, string.Join(" ", args));
        }

        [Test]
        public void LaunchOptions_AppliedPolicy_IsValidatedByThePolicyItself()
        {
            // a grace as long as the lifetime is something the policy's own Validate refuses: the launch option does not bypass it
            PersistenceLaunchOptions o = PersistenceLaunchOptions.Parse(new[] { "-resumedays", "1", "-resumegrace", "3600" });
            var policy = new AccountPolicy();
            o.ApplyTo(policy);
            Assert.AreEqual(86_400_000L, policy.ResumeTokenTtlMs);
            Assert.AreEqual(3_600_000L, policy.ResumeReplayGraceMs);
            Assert.IsFalse(policy.Validate(false).Any(c => c.Level == CheckLevel.Fail), "an hour of grace on a day of lifetime is allowed (a warning)");
            Assert.IsTrue(policy.Validate(false).Any(c => c.Level == CheckLevel.Warn), "and the doctor warns about a grace over ten minutes");
            var off = new AccountPolicy();
            PersistenceLaunchOptions.Parse(new[] { "-resume", "off" }).ApplyTo(off);
            Assert.IsFalse(off.Validate(false).Any(c => c.Level == CheckLevel.Fail));
        }
    }
}
#endif
