#if UNITY_INCLUDE_TESTS || UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// FINAL VERIFY, LENS 1 (password secrecy and account takeover): the password SCHEME (pepper, wrapping, downgrade) as the running code uses it.
    /// Every test states what a correct system does; a test that FAILS is a defect (see the finding id in its name).
    /// </summary>
    public class FinalVerifyL1Scheme
    {
        private const string Pw = "correct-horse-battery-1";

        private static byte[] PepperBytes(int seed) => Enumerable.Range(0, 32).Select(i => (byte)(seed * 7 + i * 3 + 1)).ToArray();

        private static IPepperProvider Pepper(int seed) => new StaticPepper(new[] { PepperBytes(seed) });

        private static AccountPolicy Policy(IPepperProvider pepper, int iterations = PasswordHasher.MinIterations, bool requirePepper = false)
        {
            return new AccountPolicy
            {
                PasswordIterations = iterations,
                Pepper = pepper ?? NoPepper.Instance,
                RequirePepper = requirePepper,
                RegistrationsPerAddressPerHour = 0,
                RegistrationsPerMinute = 0,
                HashAttemptsBurst = 0,
                RegistrationsPerNetworkPerHour = 0,
            };
        }

        private static string RepoRoot()
        {
            string env = Environment.GetEnvironmentVariable("SM_REPO_ROOT");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "Networking", "Core")))
                return env;
            foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory, "/home/user/SimpleMovementsUnityPackage" })
            {
                string d = start;
                for (int i = 0; i < 12 && !string.IsNullOrEmpty(d); i++)
                {
                    if (Directory.Exists(Path.Combine(d, "Networking", "Core", "Security")))
                        return d;
                    d = Path.GetDirectoryName(d);
                }
            }
            Assert.Inconclusive("repository root not found (set SM_REPO_ROOT)");
            return null;
        }

        private static IEnumerable<string> ProductionSources(string root)
        {
            foreach (string top in new[] { "Networking", "CustomEditor", "Tools~" })
            {
                string dir = Path.Combine(root, top);
                if (!Directory.Exists(dir))
                    continue;
                foreach (string f in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
                {
                    string norm = f.Replace('\\', '/');
                    if (norm.Contains("/Tests/") || norm.Contains("/obj/") || norm.Contains("/bin/"))
                        continue;
                    yield return f;
                }
            }
        }

        // ================================================================== L1-F1: the pepper check and the minimum scheme are never used
        [Test]
        public void Verify_L1F1_AServiceStartedWithAPepper_RecordsAPepperCheckInTheDatabase()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, new ManualClock(), Policy(Pepper(1)));
                Assert.IsTrue(svc.Register("alice", Pw, "10.0.0.1").Ok);
                Assert.IsNotNull(db.GetPepperCheck(), "MetaKeys.PepperCheck says it exists 'so a lost or wrong pepper is noticed at start': nothing in AccountService / PersistenceService ever calls SetPepperCheck");
            }
        }

        [Test]
        public void Verify_L1F1_AServerStartedWithAWrongOrMissingPepperOnAPepperedDatabase_FailsClosedAtStart()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var first = new AccountService(db, clock, Policy(Pepper(1)));
                Assert.IsTrue(first.Register("alice", Pw, "10.0.0.1").Ok);
                string stored = db.FindAccountByName("alice").PasswordHash;
                StringAssert.StartsWith(PasswordHasher.SchemePepper + "$", stored);

                // the operator restarts the server with the pepper variable lost (not a strict dedicated server: a host, a dev build, RequirePepperOnDedicatedServers off)
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, clock, Policy(NoPepper.Instance)),
                    "a database whose hashes are peppered must not be served by a process that holds no pepper (the pepper check exists for exactly this)");
                // ... or with a different (mistyped / rotated without _OLD) pepper
                Assert.Throws<InvalidOperationException>(() => new AccountService(db, clock, Policy(Pepper(2))),
                    "a wrong pepper must be noticed at start, not look like 'everybody has a wrong password'");
            }
        }

        [Test]
        public void Verify_L1F1_WithThePepperLost_NewAccountsAreNotWrittenInTheWeakerUnpepperedScheme()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var first = new AccountService(db, clock, Policy(Pepper(1)));
                Assert.IsTrue(first.Register("alice", Pw, "10.0.0.1").Ok);
                // the same database, the pepper variable missing
                AccountService degraded = null;
                try
                {
                    degraded = new AccountService(db, clock, Policy(NoPepper.Instance));
                }
                catch (InvalidOperationException)
                {
                    return; // fail closed: fine
                }
                AccountResult r = degraded.Register("mallory", "another-secret-pw-77", "10.0.0.2");
                if (r.Ok)
                    StringAssert.StartsWith(PasswordHasher.SchemePepper + "$", db.FindAccountByName("mallory").PasswordHash,
                        "DOWNGRADE: with the pepper variable missing the server silently registers accounts with the weaker v1 hash (" + PasswordHasher.Scheme + "$...), which a stolen database can attack without the pepper");
            }
        }

        [Test]
        public void Verify_L1F1_TheMinimumSchemeHighWaterMark_IsRaisedOnceThePepperIsInUse()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var svc = new AccountService(db, new ManualClock(), Policy(Pepper(1)));
                Assert.IsTrue(svc.Register("alice", Pw, "10.0.0.1").Ok);
                Assert.Greater(db.GetMinScheme(), 0, "MetaKeys.MinScheme is 'a high-water mark that only goes up (no downgrade)': nothing ever raises or reads it");
            }
        }

        [Test]
        public void Verify_L1F1_NoProductionCodeReadsOrWritesThePepperCheckOrTheMinScheme()
        {
            string root = RepoRoot();
            var callers = new List<string>();
            foreach (string f in ProductionSources(root))
            {
                string name = Path.GetFileName(f);
                if (name.StartsWith("LocalFileDatabase") || name.StartsWith("SqlCharacterDatabase") || name == "PooledCharacterDatabase.cs" || name == "ICharacterDatabase.cs")
                    continue;
                string text = File.ReadAllText(f);
                foreach (string api in new[] { "GetPepperCheck(", "SetPepperCheck(", "GetMinScheme(", "RaiseMinScheme(" })
                    if (text.Contains(api))
                        callers.Add(name + " calls " + api);
            }
            CollectionAssert.IsNotEmpty(callers, "the downgrade protections of the password scheme are implemented in the providers and never called: a pepper that is lost, wrong or removed is not noticed, and a v1 hash is accepted for ever");
        }

        // ================================================================== L1-F2: dormant v1 hashes are never wrapped
        [Test]
        public void Verify_L1F2_TurningThePepperOn_LeavesEveryDormantV1HashUnpeppered()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                var clock = new ManualClock();
                var before = new AccountService(db, clock, Policy(null)); // a deployment that ran without a pepper (a host, an older build)
                for (int i = 0; i < 3; i++)
                    Assert.IsTrue(before.Register("dormant" + i, Pw + i, "10.0.0." + (i + 1)).Ok);
                foreach (string n in new[] { "dormant0", "dormant1", "dormant2" })
                    StringAssert.StartsWith(PasswordHasher.Scheme + "$", db.FindAccountByName(n).PasswordHash);

                // the operator sets SM_PASSWORD_PEPPER and restarts: the documented promise is that the pepper "makes a stolen database useless"
                var after = new AccountService(db, clock, Policy(Pepper(1), requirePepper: true));
                // somebody logs in (that account is upgraded, the others sleep)
                Assert.IsTrue(after.Login("dormant0", Pw + "0", "10.0.0.1").Ok);
                var stillWeak = new[] { "dormant1", "dormant2" }.Where(n => !db.FindAccountByName(n).PasswordHash.StartsWith(PasswordHasher.SchemePepper + "$", StringComparison.Ordinal)).ToList();
                CollectionAssert.IsEmpty(stillWeak,
                    "dormant accounts keep a v1 hash (PBKDF2 only, NO pepper) for ever: a stolen database cracks them without the pepper. PasswordHasher.WrapV1 can wrap them without the password but is never called");
            }
        }

        [Test]
        public void Verify_L1F2_WrapV1HasAProductionCaller_AndTheAccountInterfaceCanEnumerateAccountsToWrap()
        {
            string root = RepoRoot();
            var callers = new List<string>();
            foreach (string f in ProductionSources(root))
            {
                if (Path.GetFileName(f) == "AccountService.cs")
                    continue; // the definition
                if (File.ReadAllText(f).Contains("WrapV1("))
                    callers.Add(Path.GetFileName(f));
            }
            CollectionAssert.IsNotEmpty(callers, "PasswordHasher.WrapV1 ('run it over every account once after turning the pepper on') has no caller outside tests: no menu, no hub verb, no startup step");
            // and the interface a tool would use cannot list accounts (only LocalFileDatabase.AllAccounts exists, on the concrete class, for the editor's list)
            bool canEnumerate = typeof(IAccountDatabase).GetMethods().Any(m => m.Name.IndexOf("Accounts", StringComparison.Ordinal) >= 0 && m.Name.StartsWith("List", StringComparison.Ordinal) || m.Name == "AllAccounts");
            Assert.IsTrue(canEnumerate, "IAccountDatabase has no way to enumerate accounts: a PostgreSQL deployment cannot wrap its v1 hashes except by hand-written SQL");
        }

        // ================================================================== L1-F18: the length of a password is visible on the wire
        [Test]
        public void Verify_L1F18_TheSizeOfALoginFrameOnTheWire_DoesNotTellAnObserverHowLongThePasswordIs()
        {
            KeyPair server = Curve25519.GenerateKeyPair();
            var init = new SecureInitiator(server.Public);
            var resp = new SecureResponder(new List<KeyPair> { server });
            byte[] hello = init.CreateHello();
            Assert.IsTrue(resp.TryAccept(hello, out byte[] reply, out SecureSession serverSide));
            Assert.IsTrue(init.TryFinish(reply, out SecureSession client));
            var sizes = new SortedDictionary<int, List<int>>();
            for (int len = 8; len <= 64; len += 4)
            {
                string pw = new string('x', len - 2) + "9Z";
                int wire = client.Seal(AccountCodec.Login("someplayer", pw)).Length; // what a person on the network path sees
                if (!sizes.TryGetValue(wire, out List<int> l))
                    sizes[wire] = l = new List<int>();
                l.Add(len);
            }
            TestContext.Out.WriteLine("wire size -> password lengths: " + string.Join("; ", sizes.Select(kv => kv.Key + " bytes: " + string.Join(",", kv.Value))));
            Assert.AreEqual(1, sizes.Count, "AES-CBC pads to 16 bytes and the login frame is not padded to a fixed size: a passive observer learns the password length to within 16 characters (and, knowing the account name, much closer). " +
                sizes.Count + " different sizes for 8..64 character passwords");
        }

        // ================================================================== L1-F3: timing differences that tell a real account from an invented name
        private static long Median(List<long> xs)
        {
            xs.Sort();
            return xs[xs.Count / 2];
        }

        private static (long real, long fake) TimeLogins(AccountService svc, string realName, string realPw, int rounds)
        {
            var real = new List<long>();
            var fake = new List<long>();
            // warm up (JIT, decoy hash)
            svc.Login(realName, "wrong-password-0", "10.1.0.1");
            svc.Login("nobody-" + 0, "wrong-password-0", "10.1.0.2");
            var sw = new Stopwatch();
            for (int i = 0; i < rounds; i++)
            {
                sw.Restart();
                svc.Login(realName, "wrong-password-" + i, "10.2." + (i / 250) + "." + (i % 250 + 1));
                real.Add(sw.ElapsedTicks);
                sw.Restart();
                svc.Login("nobody-" + i, "wrong-password-" + i, "10.3." + (i / 250) + "." + (i % 250 + 1));
                fake.Add(sw.ElapsedTicks);
            }
            return (Median(real), Median(fake));
        }

        [Test]
        public void Verify_L1F3_AnAccountWithAnOlderIterationCount_CostsTheSameToCheckAsAnInventedName()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                const int legacy = 1000, current = 12000;
                db.CreateAccount("legacyuser", PasswordHasher.Hash(Pw, legacy, null), 1);
                var svc = new AccountService(db, new ManualClock(), Policy(null, current));
                // (24 rounds, not 120: ONE real account that is failed from 30 different addresses is answered by the throttle's own early refusal ("too many wrong passwords", no hash at all, the same as an invented name that has been
                // tried as often), so more rounds measure the throttle and not the iteration count. The invented names of this test are all different, which is why only the real account hits it.)
                (long real, long fake) = TimeLogins(svc, "legacyuser", Pw, 24);
                double ratio = (double)fake / Math.Max(1, real);
                TestContext.Out.WriteLine("median ticks: existing(legacy " + legacy + " it) = " + real + ", invented name (decoy " + current + " it) = " + fake + ", ratio " + ratio.ToString("0.0") + "  (Stopwatch ticks/s " + Stopwatch.Frequency + "; .NET 8 JIT, shared 4-core container)");
                Assert.Less(ratio, 1.5, "an account that was hashed with fewer iterations than the decoy answers a wrong password " + ratio.ToString("0.0") + "x faster than an invented name: the account exists. (Accounts of an older build keep their old count until their owner logs in: dormant ones for ever.)");
            }
        }

        [Test]
        public void Verify_L1F3_AnAccountWhosePepperIsNotHeld_CostsTheSameToCheckAsAnInventedName()
        {
            using (var db = LocalFileDatabase.OpenInMemory())
            {
                const int current = 12000;
                // hashed under a pepper this process no longer holds (a rotation without SM_PASSWORD_PEPPER_OLD, or one account restored from a backup). (The service is made FIRST: a database whose accounts are all under a pepper
                // this process does not hold is refused at start now, L1-F1; one stray account is what is left. 24 rounds: see the note of the test above.)
                var svc = new AccountService(db, new ManualClock(), Policy(Pepper(1), current));
                db.CreateAccount("rotateduser", PasswordHasher.Hash(Pw, current, Pepper(9)), 1);
                (long real, long fake) = TimeLogins(svc, "rotateduser", Pw, 24);
                double ratio = (double)fake / Math.Max(1, real);
                TestContext.Out.WriteLine("median ticks: existing (pepper not held) = " + real + ", invented = " + fake + ", ratio " + ratio.ToString("0.0") + "  (.NET 8 JIT, shared 4-core container)");
                Assert.Less(ratio, 1.5, "PasswordHasher.Verify returns at once when the stored pepper id is not held (AccountService.cs:180-182) while an invented name pays a full PBKDF2: " + ratio.ToString("0.0") + "x");
            }
        }
    }
}
#endif
