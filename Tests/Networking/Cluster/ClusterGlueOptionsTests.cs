#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>Launch options, exit codes and the process-wide facts: every option and alias, the forbidden combinations, and the rule that a secret on the command line is a Problem whose VALUE is never echoed.</summary>
    public class ClusterGlueOptionsTests
    {
        private static readonly string Pin = KeyText.Public(Curve25519.GenerateKeyPair(new DeterministicRandom("glue-hub-key")).Public);
        private const string Canary = "CANARY-9f3a7c1e5b";

        private static ClusterLaunchOptions P(params string[] args) => ClusterLaunchOptions.Parse(args, null);
        private static ClusterLaunchOptions PE(Dictionary<string, string> env, params string[] args) => ClusterLaunchOptions.Parse(args, k => env.TryGetValue(k, out string v) ? v : null);

        private static string Joined(ClusterLaunchOptions o) => string.Join(" | ", o.Validate());

        [SetUp]
        [TearDown]
        public void ResetRuntime() => ClusterRuntime.ResetForTests();

        // ================================================================== defaults
        [Test]
        public void NoArguments_IsASingleProcess_WithNoProblems()
        {
            foreach (ClusterLaunchOptions o in new[] { P(), ClusterLaunchOptions.Parse(null, null), P("-batchmode", "-nographics", "-port", "7770", "-host"), P("-role", "single"), P("-role=none") })
            {
                Assert.AreEqual(NodeRole.None, o.Role);
                Assert.IsFalse(o.IsCluster);
                Assert.IsEmpty(o.Validate(), string.Join("|", o.Validate()));
                Assert.AreEqual(0, o.EffectiveMaxRuns);
            }
        }

        [Test]
        public void Single_KeepsTodaysOptions_ByteForByte_NoClusterRuleApplies()
        {
            ClusterLaunchOptions o = P("-host", "-db", "local", "-dbconn", "Host=x;Password=pw", "-offline", "-serverid", "city-1", "-dbpassword", "x");
            Assert.IsEmpty(o.Validate());
            Assert.AreEqual("city-1", o.NodeId, "-serverid names the node id in a single process too (the persistence option)");
        }

        // ================================================================== every option
        [Test]
        public void ADungeonNode_WithEveryOption_Parses()
        {
            ClusterLaunchOptions o = P("-role", "dungeon", "-hub", "hub.example.com:7000", "-nodeid", "dungeon-3", "-hubkey", Pin, "-nodecred", "/etc/sm/dungeon-3.cred", "-maxruns", "4");
            Assert.IsEmpty(o.Validate(), Joined(o));
            Assert.AreEqual(NodeRole.Dungeon, o.Role);
            Assert.AreEqual("hub.example.com", o.HubHost);
            Assert.AreEqual(7000, o.HubPort);
            Assert.AreEqual("hub.example.com:7000", o.HubEndpointText);
            Assert.AreEqual("dungeon-3", o.NodeId);
            CollectionAssert.AreEqual(new[] { Pin }, o.HubKeySources);
            Assert.AreEqual("/etc/sm/dungeon-3.cred", o.NodeCredPath);
            Assert.AreEqual(4, o.MaxRuns);
            Assert.AreEqual(4, o.EffectiveMaxRuns);
        }

        [Test]
        public void ACityNode_AcceptsEveryArgumentSpelling_AndCase()
        {
            foreach (string[] args in new[]
            {
                new[] { "-role=city", "-hub=10.0.0.5:7000", "-serverid=city-1", "-hubkey=" + Pin, "-nodecred=/c" },
                new[] { "--role", "city", "--hub", "10.0.0.5:7000", "--nodeid", "city-1", "--hubkey", Pin, "--nodecred", "/c" },
                new[] { "+ROLE", "CITY", "-Hub", "10.0.0.5:7000", "-NODEID", "city-1", "-HubKey", Pin, "-NodeCred", "/c" },
            })
            {
                ClusterLaunchOptions o = P(args);
                Assert.IsEmpty(o.Validate(), string.Join(" ", args) + " => " + Joined(o));
                Assert.AreEqual(NodeRole.City, o.Role);
                Assert.AreEqual("city-1", o.NodeId);
                Assert.AreEqual(0, o.EffectiveMaxRuns);
            }
        }

        [Test]
        public void DungeonDefault_MaxRuns_IsOne_AndZoneIsAProblem()
        {
            ClusterLaunchOptions o = P("-role", "dungeon", "-hub", "h:7", "-hubkey", Pin, "-nodecred", "/c");
            Assert.AreEqual(ClusterLaunchOptions.DefaultMaxRuns, o.EffectiveMaxRuns);
            ClusterLaunchOptions z = P("-role", "zone", "-hub", "h:7", "-hubkey", Pin, "-nodecred", "/c");
            Assert.IsNotEmpty(z.Validate());
            StringAssert.Contains("zone", Joined(z));
            Assert.AreEqual(NodeRole.None, z.Role, "a refused role does not become a role");
        }

        [Test]
        public void EnvironmentFallbacks_AreUsed_AndAnArgumentWins()
        {
            var env = new Dictionary<string, string>
            {
                ["SM_ROLE"] = "dungeon", ["SM_HUB"] = "[::1]:7100", ["SM_NODE_ID"] = "dungeon-9", ["SM_HUB_KEY"] = Pin,
                ["SM_NODE_CRED_FILE"] = "/run/secrets/cred", ["SM_MAX_RUNS"] = "3",
            };
            ClusterLaunchOptions o = PE(env);
            Assert.IsEmpty(o.Validate(), Joined(o));
            Assert.AreEqual(NodeRole.Dungeon, o.Role);
            Assert.AreEqual("::1", o.HubHost);
            Assert.AreEqual(7100, o.HubPort);
            Assert.AreEqual("[::1]:7100", o.HubEndpointText);
            Assert.AreEqual("dungeon-9", o.NodeId);
            Assert.AreEqual("/run/secrets/cred", o.NodeCredPath);
            Assert.AreEqual(3, o.MaxRuns);
            ClusterLaunchOptions arg = PE(env, "-role", "city", "-hub", "other:9", "-nodeid", "city-2", "-maxruns", "9");
            Assert.AreEqual(NodeRole.City, arg.Role);
            Assert.AreEqual("other", arg.HubHost);
            Assert.AreEqual("city-2", arg.NodeId);
            Assert.IsNotEmpty(arg.Validate().Where(p => p.Contains("-maxruns")), "-maxruns is for a dungeon only");
            ClusterLaunchOptions sid = PE(new Dictionary<string, string> { ["SM_SERVER_ID"] = "srv-1" });
            Assert.AreEqual("srv-1", sid.NodeId, "SM_SERVER_ID is the alias");
            ClusterLaunchOptions keyFile = PE(new Dictionary<string, string> { ["SM_ROLE"] = "city", ["SM_HUB_KEY_FILE"] = "/keys/hub.pub" });
            CollectionAssert.AreEqual(new[] { "/keys/hub.pub" }, keyFile.HubKeySources);
            ClusterLaunchOptions throwing = ClusterLaunchOptions.Parse(new string[0], k => throw new InvalidOperationException());
            Assert.AreEqual(NodeRole.None, throwing.Role, "an environment that throws is an empty one");
        }

        [Test]
        public void TheCredentialsEnvironmentName_IsIndirect_AndItsValueIsNeverStored()
        {
            string secretText = "smnode1:city-1:city:1:k1:" + new string('a', 64);
            var env = new Dictionary<string, string> { ["SM_NODE_CRED"] = secretText };
            ClusterLaunchOptions o = PE(env, "-role", "city");
            Assert.AreEqual("SM_NODE_CRED", o.NodeCredEnv);
            Assert.IsTrue(o.CredentialsEnvironmentPresent);
            Assert.IsFalse(AnyField(o, secretText), "only the NAME and the fact of presence are kept");
            ClusterLaunchOptions named = P("-role", "city", "-nodecredenv", "MY_CRED_VAR");
            Assert.AreEqual("MY_CRED_VAR", named.NodeCredEnv);
            ClusterLaunchOptions viaEnv = PE(new Dictionary<string, string> { ["SM_NODE_CRED_ENV"] = "OTHER_VAR", ["OTHER_VAR"] = secretText }, "-role", "city");
            Assert.AreEqual("OTHER_VAR", viaEnv.NodeCredEnv);
            Assert.IsTrue(viaEnv.CredentialsEnvironmentPresent);
        }

        private static bool AnyField(ClusterLaunchOptions o, string needle)
        {
            foreach (var f in typeof(ClusterLaunchOptions).GetFields())
            {
                object v = f.GetValue(o);
                if (v is string s && s.Contains(needle))
                    return true;
                if (v is IEnumerable<string> list && list.Any(x => x != null && x.Contains(needle)))
                    return true;
            }
            return false;
        }

        // ================================================================== endpoints
        [TestCase("host:7000", "host", 7000)]
        [TestCase("hub.example.com:65535", "hub.example.com", 65535)]
        [TestCase("10.1.2.3:1", "10.1.2.3", 1)]
        [TestCase("[::1]:7000", "::1", 7000)]
        [TestCase("[fd00:1::5]:8080", "fd00:1::5", 8080)]
        public void Endpoints_Accepted(string text, string host, int port)
        {
            Assert.IsTrue(ClusterLaunchOptions.TryParseEndpoint(text, out string h, out int p, out string why), why);
            Assert.AreEqual(host, h);
            Assert.AreEqual(port, p);
        }

        [TestCase("")]
        [TestCase("host")]
        [TestCase("host:")]
        [TestCase(":7000")]
        [TestCase("host:0")]
        [TestCase("host:65536")]
        [TestCase("host:-1")]
        [TestCase("host:7a")]
        [TestCase("host:+7")]
        [TestCase("host:700000")]
        [TestCase("::1:7000")]
        [TestCase("[::1]7000")]
        [TestCase("[::1")]
        [TestCase("[::1]:")]
        [TestCase("[]:7000")]
        [TestCase("[1.2.3.4]:7")]
        [TestCase("[::1%eth0]:7")]
        [TestCase("a b:7")]
        [TestCase("http://host:7")]
        [TestCase("user@host:7")]
        [TestCase("host/path:7")]
        [TestCase("host:7:8")]
        [TestCase("-host:7")]
        [TestCase(".host:7")]
        [TestCase("host.:7")]
        [TestCase("ho..st:7")]
        [TestCase("höst:7")]
        public void Endpoints_Refused(string text)
        {
            Assert.IsFalse(ClusterLaunchOptions.TryParseEndpoint(text, out string h, out int p, out string why), text);
            Assert.AreEqual("", h);
            Assert.AreEqual(0, p);
            if (text.Length >= 8)
                StringAssert.DoesNotContain(text, why, "the reason never echoes the text");
        }

        [Test]
        public void ATooLongEndpoint_IsRefused()
        {
            Assert.IsFalse(ClusterLaunchOptions.TryParseEndpoint(new string('a', 300) + ":7", out _, out _, out _));
            Assert.IsFalse(ClusterLaunchOptions.TryParseEndpoint(new string('a', 254) + ":7", out _, out _, out _));
        }

        // ================================================================== problems
        [Test]
        public void ACluster_NeedsHub_Key_AndCredentials()
        {
            ClusterLaunchOptions o = P("-role", "city");
            string all = Joined(o);
            StringAssert.Contains("-hub", all);
            StringAssert.Contains("-hubkey", all);
            StringAssert.Contains("credentials", all);
            Assert.AreEqual(3, o.Validate().Count);
            ClusterLaunchOptions withEnv = PE(new Dictionary<string, string> { ["SM_NODE_CRED"] = "x" }, "-role", "city", "-hub", "h:7", "-hubkey", Pin);
            Assert.IsEmpty(withEnv.Validate(), "credentials from the (development) environment are enough for the options to be complete");
        }

        [Test]
        public void BadValues_AreProblems_AndNeverEchoed()
        {
            string[][] cases =
            {
                new[] { "-role", "wizard" + Canary },
                new[] { "-role" },
                new[] { "-role", "city", "-hub" },
                new[] { "-role", "city", "-hub", "no-port-" + Canary },
                new[] { "-role", "city", "-nodeid", "bad id!" + Canary },
                new[] { "-role", "city", "-nodeid", new string('n', 65) },
                new[] { "-role", "city", "-nodeid", "a", "-serverid", "b" },
                new[] { "-role", "dungeon", "-maxruns", "0" },
                new[] { "-role", "dungeon", "-maxruns=-5" },
                new[] { "-role", "dungeon", "-maxruns", "257" },
                new[] { "-role", "dungeon", "-maxruns", "abc" + Canary },
                new[] { "-role", "dungeon", "-maxruns", "٣" },
                new[] { "-role", "city", "-hubkey", "smpub1:" + Canary },
                new[] { "-role", "city", "-hubkey", "smprv1:" + Canary },
                new[] { "-role", "city", "-role", "dungeon" },
                new[] { "-hub", "h:7" },
                new[] { "-hubkey", Pin },
                new[] { "-nodecred", "/x" },
                new[] { "-maxruns", "3" },
            };
            foreach (string[] args in cases)
            {
                ClusterLaunchOptions o = P(args);
                List<string> problems = o.Validate();
                Assert.IsNotEmpty(problems, string.Join(" ", args));
                StringAssert.DoesNotContain(Canary, string.Join("\n", problems), "a value is never echoed: " + string.Join(" ", args));
            }
        }

        [Test]
        public void NodeIdsAndCredentials_MustAgree_TheCredentialsDecide()
        {
            ClusterLaunchOptions o = P("-role", "dungeon", "-nodeid", "dungeon-1");
            using (NodeCredentials same = NodeCredentials.Create("dungeon-1", NodeRole.Dungeon, 1, "k1", new byte[32]))
            using (NodeCredentials otherId = NodeCredentials.Create("dungeon-2", NodeRole.Dungeon, 1, "k1", new byte[32]))
            using (NodeCredentials otherRole = NodeCredentials.Create("dungeon-1", NodeRole.City, 1, "k1", new byte[32]))
            {
                Assert.IsTrue(o.CheckCredentials(same, out string why), why);
                Assert.IsFalse(o.CheckCredentials(otherId, out why));
                Assert.IsFalse(o.CheckCredentials(otherRole, out why));
                Assert.IsFalse(o.CheckCredentials(null, out why));
                ClusterLaunchOptions noId = P("-role", "dungeon");
                Assert.IsTrue(noId.CheckCredentials(otherId, out why), "no -nodeid: the credentials name the node");
            }
        }

        // ================================================================== forbidden combinations
        [TestCase("-host")]
        [TestCase("-offline")]
        [TestCase("-client")]
        [TestCase("-nodb")]
        [TestCase("-nopersistence")]
        [TestCase("-db")]
        [TestCase("-dbtype")]
        [TestCase("-dbpath")]
        [TestCase("-dbconn")]
        [TestCase("-dbconnection")]
        [TestCase("-dbwhatever")]
        public void ClusterRoles_RefuseTheSingleProcessOptions(string option)
        {
            foreach (string role in new[] { "city", "dungeon" })
            {
                ClusterLaunchOptions o = P("-role", role, "-hub", "h:7", "-hubkey", Pin, "-nodecred", "/c", option, "value");
                Assert.IsNotEmpty(o.Validate().Where(p => p.Contains("cannot be combined")), role + " " + option);
            }
        }

        // ================================================================== secrets
        public static IEnumerable<string[]> SecretArgs()
        {
            yield return new[] { "-nodesecret=" + Canary };
            yield return new[] { "-nodesecret", Canary };
            yield return new[] { "--NodeSecret", Canary };
            yield return new[] { "-dbpassword", Canary };
            yield return new[] { "-dbpassword=" + Canary };
            yield return new[] { "-password", Canary };
            yield return new[] { "-clustersecret", Canary };
            yield return new[] { "-hubsecret=" + Canary };
            yield return new[] { "-pepper", Canary };
            yield return new[] { "-nodetoken", Canary };
            yield return new[] { "-redeemsecret", Canary };
            yield return new[] { "-nodecred", "smnode1:city-1:city:1:k1:" + Canary };
            yield return new[] { "-nodecred=smnode1:city-1:city:1:k1:" + Canary };
            yield return new[] { "-x" + Canary + "secret", "1" };
            yield return new[] { "-hubkey", "smprv1:" + Canary };
        }

        [TestCaseSource(nameof(SecretArgs))]
        public void ASecretInArgv_IsAProblem_AndTheSecretIsNeverEchoed(string[] secretArgs)
        {
            var args = new List<string> { "-role", "city", "-hub", "h:7", "-hubkey", Pin, "-nodecred", "/c" };
            args.AddRange(secretArgs);
            ClusterLaunchOptions o = P(args.ToArray());
            List<string> problems = o.Validate();
            Assert.IsNotEmpty(problems, string.Join(" ", secretArgs).Replace(Canary, "<canary>"));
            string text = string.Join("\n", problems) + "\n" + o + "\n" + string.Join("\n", o.ParseProblems);
            StringAssert.DoesNotContain(Canary, text);
            Assert.IsFalse(AnyField(o, Canary), "the secret is not kept in any field either");
        }

        [Test]
        public void ClusterSecretNames_AreRefused_EvenInASingleProcess_OtherNamesAreNot()
        {
            Assert.IsNotEmpty(P("-nodesecret", Canary).Validate());
            Assert.IsNotEmpty(P("-clustersecret", Canary).Validate());
            Assert.IsEmpty(P("-dbpassword", "x").Validate(), "a single process keeps today's options");
            StringAssert.DoesNotContain(Canary, Joined(P("-nodesecret", Canary)));
        }

        [Test]
        public void TheValueOfASecretOption_IsConsumed_AndTheOptionsAroundItStillParse()
        {
            ClusterLaunchOptions o = P("-nodesecret", Canary, "-role", "city", "-hub", "h:7");
            Assert.AreEqual(NodeRole.City, o.Role);
            Assert.AreEqual("h", o.HubHost);
            Assert.IsNotEmpty(o.Validate().Where(p => p.Contains("secret")));
            StringAssert.DoesNotContain(Canary, Joined(o));
            ClusterLaunchOptions two = P("-role", "city", "-nodesecret", "-role", "dungeon");
            Assert.IsNotEmpty(two.Validate().Where(p => p.Contains("twice")), "an option after a secret option with no value is an option, and a role given twice is a Problem");
        }

        // ================================================================== loading keys and credentials
        [Test]
        public void TryLoadHubKeys_ReadsLiteralsAndFiles_AndRefusesPrivateKeysAndGarbage()
        {
            string pin2 = KeyText.Public(Curve25519.GenerateKeyPair(new DeterministicRandom("second")).Public);
            ClusterLaunchOptions o = P("-role", "city", "-hubkey", Pin + "," + pin2);
            Assert.IsTrue(o.TryLoadHubKeys(out List<byte[]> pins, out string why), why);
            Assert.AreEqual(2, pins.Count);
            ClusterLaunchOptions f = P("-role", "city", "-hubkey", "/keys/hub.pub");
            Assert.IsTrue(f.TryLoadHubKeys(out pins, out why, path => "# the hub key\n" + Pin + "\n\n" + pin2 + "\n"), why);
            Assert.AreEqual(2, pins.Count);
            Assert.IsFalse(f.TryLoadHubKeys(out pins, out why, path => KeyText.PrivatePrefix + "AAAA"));
            StringAssert.DoesNotContain("AAAA", why);
            Assert.IsFalse(f.TryLoadHubKeys(out pins, out why, path => throw new IOException("no")));
            Assert.IsFalse(f.TryLoadHubKeys(out pins, out why, path => "garbage " + Canary));
            StringAssert.DoesNotContain(Canary, why);
            Assert.IsFalse(f.TryLoadHubKeys(out pins, out why, path => ""));
            Assert.IsFalse(f.TryLoadHubKeys(out pins, out why, path => new string('x', 20_000)));
            Assert.IsFalse(P("-role", "city").TryLoadHubKeys(out pins, out why), "no key at all");
        }

        [Test]
        public void TryLoadCredentials_FromAFile_ChecksRoleAndId_AndNeverEchoesTheSecret()
        {
            string dir = Path.Combine(Path.GetTempPath(), "glue-cred-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var secretBytes = new byte[32];
                new DeterministicRandom("cred").GetBytes(secretBytes);
                string path = Path.Combine(dir, "node.cred");
                using (NodeCredentials c = NodeCredentials.Create("dungeon-1", NodeRole.Dungeon, 3, "k1", secretBytes))
                    File.WriteAllText(path, c.ToText());
                ClusterLaunchOptions ok = P("-role", "dungeon", "-nodecred", path, "-nodeid", "dungeon-1");
                Assert.IsTrue(ok.TryLoadCredentials(k => null, out NodeCredentials loaded, out string why, allowInsecurePermissions: true), why);
                Assert.AreEqual("dungeon-1", loaded.NodeId);
                loaded.Dispose();
                ClusterLaunchOptions wrongRole = P("-role", "city", "-nodecred", path);
                Assert.IsFalse(wrongRole.TryLoadCredentials(k => null, out loaded, out why, allowInsecurePermissions: true));
                Assert.IsNull(loaded);
                ClusterLaunchOptions wrongId = P("-role", "dungeon", "-nodecred", path, "-nodeid", "dungeon-2");
                Assert.IsFalse(wrongId.TryLoadCredentials(k => null, out loaded, out why, allowInsecurePermissions: true));
                string hex = BitConverter.ToString(secretBytes).Replace("-", "").ToLowerInvariant();
                StringAssert.DoesNotContain(hex, why);
                ClusterLaunchOptions missing = P("-role", "dungeon", "-nodecred", Path.Combine(dir, "nope"));
                Assert.IsFalse(missing.TryLoadCredentials(k => null, out loaded, out why, allowInsecurePermissions: true));
                // the environment is only read for a development launcher
                string text = File.ReadAllText(path);
                ClusterLaunchOptions envOnly = P("-role", "dungeon");
                Assert.IsFalse(envOnly.TryLoadCredentials(k => k == "SM_NODE_CRED" ? text : null, out loaded, out why, allowInsecurePermissions: true));
                Assert.IsTrue(envOnly.TryLoadCredentials(k => k == "SM_NODE_CRED" ? text : null, out loaded, out why, allowInsecurePermissions: true, allowDevelopmentEnvironment: true), why);
                loaded.Dispose();
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        // ================================================================== fuzz
        [Test]
        public void Parse_NeverThrows_AndNeverEchoesACanary_ForRandomArguments()
        {
            string[] pool = { "-role", "-hub", "-nodeid", "-serverid", "-hubkey", "-nodecred", "-maxruns", "-nodecredenv", "-host", "-db", "-dbconn", "-nodesecret", "-password", "--", "-", "+", "=", "-=", "-role=", "city", "dungeon", "zone", "single",
                "h:7", "[::1]:7", Pin, "x", "", null, "-5", "99999999999999999999", Canary, "-" + Canary, "-nodesecret=" + Canary, "smnode1:a:b:c:d:" + Canary, "\u0000", new string('z', 500) };
            for (int seed = 1; seed <= 4000; seed++)
            {
                var rnd = new Random(seed);
                var args = new List<string>();
                int n = rnd.Next(0, 14);
                for (int i = 0; i < n; i++)
                    args.Add(pool[rnd.Next(pool.Length)]);
                ClusterLaunchOptions o = null;
                try
                {
                    o = P(args.ToArray());
                    string text = string.Join("\n", o.Validate()) + o.HubEndpointText;
                    // a canary may only reach the output if it came in as a VALUE that is legitimately kept (a host name, a key source); the Problems never contain it
                    StringAssert.DoesNotContain(Canary, string.Join("\n", o.Validate()), "seed " + seed + ": " + string.Join(" ", args.Select(a => a ?? "<null>")));
                }
                catch (Exception e)
                {
                    Assert.Fail("seed " + seed + " threw " + e.GetType().Name + " for " + string.Join(" ", args.Select(a => a ?? "<null>")));
                }
            }
        }

        // ================================================================== the process facts
        [Test]
        public void ClusterRuntime_FollowsTheRole_AndResets()
        {
            Assert.IsFalse(ClusterRuntime.IsCluster);
            Assert.IsTrue(ClusterRuntime.LoadsCity);
            Assert.IsTrue(ClusterRuntime.HostsRuns);
            Assert.AreEqual("", ClusterRuntime.CurrentRealmName);

            ClusterRuntime.Configure(P("-role", "city"));
            Assert.IsTrue(ClusterRuntime.IsCluster);
            Assert.IsTrue(ClusterRuntime.LoadsCity);
            Assert.IsFalse(ClusterRuntime.HostsRuns, "a city node never hosts runs");
            Assert.AreEqual("city", ClusterRuntime.CurrentRealmName);

            ClusterRuntime.Configure(P("-role", "dungeon"));
            Assert.IsFalse(ClusterRuntime.LoadsCity, "a dungeon node never loads the city");
            Assert.IsTrue(ClusterRuntime.HostsRuns);
            Assert.AreEqual("dungeon", ClusterRuntime.CurrentRealmName);
            Assert.AreEqual(NodeRole.Dungeon, ClusterRuntime.Role);

            Assert.IsFalse(ClusterRuntime.Fenced);
            ClusterRuntime.MarkFenced();
            ClusterRuntime.SetDraining(true);
            Assert.IsTrue(ClusterRuntime.Fenced);
            Assert.IsTrue(ClusterRuntime.Draining);
            ClusterRuntime.MarkFenced();
            Assert.IsTrue(ClusterRuntime.Fenced, "idempotent");
            ClusterRuntime.Configure(P("-role", "city"));
            Assert.IsTrue(ClusterRuntime.Fenced, "a reconfiguration never unfences a fenced node (verification F12)");
            ClusterRuntime.ResetForTests();
            Assert.IsFalse(ClusterRuntime.Fenced, "only ResetForTests starts from a fresh, unfenced state");
            Assert.IsFalse(ClusterRuntime.IsCluster);
            Assert.IsFalse(ClusterRuntime.Draining);
            Assert.Throws<ArgumentNullException>(() => ClusterRuntime.Configure(null));
        }

        [Test]
        public void ClusterRuntime_CanBeReadFromOtherThreads_WhileItChanges()
        {
            ClusterRuntime.Configure(P("-role", "city"));
            bool stop = false;
            int bad = 0;
            var readers = Enumerable.Range(0, 3).Select(i => new System.Threading.Thread(() =>
            {
                while (!System.Threading.Volatile.Read(ref stop))
                {
                    NodeRole r = ClusterRuntime.Role;
                    if (r != NodeRole.City && r != NodeRole.Dungeon)
                        System.Threading.Interlocked.Increment(ref bad);
                    _ = ClusterRuntime.Fenced;
                    _ = ClusterRuntime.CurrentRealmName;
                }
            })).ToList();
            readers.ForEach(t => t.Start());
            for (int i = 0; i < 2000; i++)
            {
                ClusterRuntime.SetDraining(i % 2 == 0);
                if (i % 50 == 0)
                    ClusterRuntime.Configure(P("-role", i % 100 == 0 ? "dungeon" : "city"));
            }
            System.Threading.Volatile.Write(ref stop, true);
            readers.ForEach(t => t.Join());
            Assert.AreEqual(0, bad);
        }

        // ================================================================== exit codes
        [Test]
        public void ExitCodes_AreDistinct_AndTheSupervisorRule_IsRestartOnlyWhatHeals()
        {
            Assert.AreEqual(5, ClusterExitCodes.All.Count);
            Assert.AreEqual(5, ClusterExitCodes.All.Distinct().Count());
            Assert.AreEqual(0, ClusterExitCodes.Ok);
            Assert.AreEqual(2, ClusterExitCodes.Configuration);
            Assert.AreEqual(3, ClusterExitCodes.Fenced);
            Assert.AreEqual(4, ClusterExitCodes.HubRefused);
            Assert.AreEqual(5, ClusterExitCodes.HubUnreachable);
            Assert.IsTrue(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.Fenced));
            Assert.IsTrue(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.HubUnreachable));
            Assert.IsFalse(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.HubRefused), "a restart loop against a refusing hub only hammers it");
            Assert.IsFalse(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.Configuration));
            Assert.IsFalse(ClusterExitCodes.SupervisorShouldRestart(ClusterExitCodes.Ok));
            foreach (int c in ClusterExitCodes.All)
                Assert.AreNotEqual("unknown exit code", ClusterExitCodes.Describe(c));
            Assert.AreEqual("unknown exit code", ClusterExitCodes.Describe(77));
        }

        [Test]
        public void ConnectOutcomes_MapToExitCodes_OnlyTheTerminalOnesEndTheProcess()
        {
            foreach (ConnectOutcome o in Enum.GetValues(typeof(ConnectOutcome)))
            {
                int code = ClusterExitCodes.ForConnectOutcome(o);
                switch (o)
                {
                    case ConnectOutcome.RejectedFenced: Assert.AreEqual(ClusterExitCodes.Fenced, code); break;
                    case ConnectOutcome.NoPinnedKey: Assert.AreEqual(ClusterExitCodes.Configuration, code); break;
                    case ConnectOutcome.PinMismatch:
                    case ConnectOutcome.ChannelVersionMismatch:
                    case ConnectOutcome.RejectedVersion:
                    case ConnectOutcome.RejectedAuth:
                    case ConnectOutcome.AclMismatch: Assert.AreEqual(ClusterExitCodes.HubRefused, code, o.ToString()); break;
                    default: Assert.AreEqual(-1, code, o + " is retried"); break;
                }
            }
            Assert.AreEqual(ClusterExitCodes.Fenced, ClusterExitCodes.ForConnectOutcome(ConnectOutcome.HubShutdown, HandshakeShutdownReason.Fenced));
            Assert.AreEqual(ClusterExitCodes.Fenced, ClusterExitCodes.ForConnectOutcome(ConnectOutcome.HubShutdown, HandshakeShutdownReason.Revoked));
            Assert.AreEqual(-1, ClusterExitCodes.ForConnectOutcome(ConnectOutcome.HubShutdown, HandshakeShutdownReason.HubStopping));
            Assert.AreEqual(-1, ClusterExitCodes.ForConnectOutcome(ConnectOutcome.HubShutdown, HandshakeShutdownReason.Drain));
        }
    }
}
#endif
