#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// CANARY tests: a secret (a node secret, the cluster secret, a redirect-secret hash, an account id, a client's frame) is planted where the node could touch it, the node is driven through every kind of failure, and then EVERYTHING it ever said is searched for the canary:
    /// its log lines, its metric names, every exception and problem text, every event text, and every message the hub received. A secret may be on the wire only where it BELONGS (a client frame inside a client-frame message), and nowhere else, ever.
    /// </summary>
    [TestFixture]
    public class ClusterNodeCanaryTests
    {
        // ------------------------------------------------------------------------------------------------ helpers
        private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static IEnumerable<string> TextFormsOf(byte[] secret)
        {
            string hex = Hex.Encode(secret);
            yield return hex;
            yield return hex.ToUpperInvariant();
            yield return Convert.ToBase64String(secret);
            yield return Base64Url(secret);
        }

        private static bool ContainsBytes(byte[] haystack, byte[] needle)
        {
            if (needle.Length == 0 || haystack.Length < needle.Length)
                return false;
            for (int i = 0; i + needle.Length <= haystack.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && haystack[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return true;
            }
            return false;
        }

        private static string Why(string where, string form) => where + " contains the canary " + (form.Length > 12 ? form.Substring(0, 12) + "..." : form);

        private sealed class DeniedModeProbe : IFileModeProbe
        {
            public readonly int Mode;

            public DeniedModeProbe(int mode)
            {
                Mode = mode;
            }

            public bool TryGetMode(string path, out int mode)
            {
                mode = Mode;
                return true;
            }
        }

        private static string TempFile(string text)
        {
            string dir = Path.Combine(Path.GetTempPath(), "smnode-cred-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "node.cred");
            File.WriteAllText(path, text);
            return path;
        }

        private static void Cleanup(string path)
        {
            try
            {
                Directory.Delete(Path.GetDirectoryName(path), true);
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------------------------------------ the credentials file
        [Test]
        public void TheCredentialsFile_IsRead_CommentsAreSkipped_AndNothingPrintsTheSecret()
        {
            using (var rig = new NodeHubRig())
            {
                NodeCredentials creds = rig.City1();
                string secretHex = Hex.Encode(rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
                string path = TempFile("# the operator's note\n\n" + creds.ToText() + "\n");
                try
                {
                    var provider = new FileNodeCredentialsProvider(path);
                    Assert.IsTrue(provider.TryGet(out NodeCredentials loaded, out string problem), problem);
                    Assert.AreEqual("city-1", loaded.NodeId);
                    Assert.AreEqual(NodeRole.City, loaded.Role);
                    Assert.AreEqual(1u, loaded.Serial);
                    Assert.AreEqual("", problem);
                    Assert.IsFalse(loaded.ToString().Contains(secretHex), "ToString is redacted");
                    Assert.IsFalse(loaded.ToString().ToLowerInvariant().Contains(secretHex.Substring(0, 16)), "not even a prefix");
                    Assert.IsFalse(creds.ToString().Contains(secretHex));
                    CollectionAssert.AreEqual(creds.ComputeProof(new byte[32]), loaded.ComputeProof(new byte[32]), "the same secret: the same proof");
                }
                finally
                {
                    Cleanup(path);
                }
            }
        }

        [Test]
        public void EveryCredentialsProblem_IsAFixedSentence_NeverTheFileOrTheSecret()
        {
            using (var rig = new NodeHubRig())
            {
                string secretHex = Hex.Encode(rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
                string canary = "CANARY-" + Ids.New();
                var cases = new List<KeyValuePair<string, string>>
                {
                    // a near miss of the real secret (62 digits), a secret with a canary in the key id field, a role that does not exist, a serial that is not a number, too many fields
                    new KeyValuePair<string, string>("short secret", "smnode1:city-1:city:1:k1:" + secretHex.Substring(0, 62)),
                    new KeyValuePair<string, string>("non-hex secret", "smnode1:city-1:city:1:k1:" + secretHex.Substring(0, 60) + "zzzz"),
                    new KeyValuePair<string, string>("bad role", "smnode1:city-1:" + canary + ":1:k1:" + secretHex),
                    new KeyValuePair<string, string>("bad serial", "smnode1:city-1:city:" + canary + ":k1:" + secretHex),
                    new KeyValuePair<string, string>("extra field", "smnode1:city-1:city:1:k1:" + secretHex + ":" + canary),
                    new KeyValuePair<string, string>("bad prefix", "smnode9:city-1:city:1:k1:" + secretHex),
                    new KeyValuePair<string, string>("bad key id", "smnode1:city-1:city:1:" + canary + ":" + secretHex),
                    new KeyValuePair<string, string>("comments only", "# " + secretHex + "\n# " + canary + "\n"),
                };
                foreach (KeyValuePair<string, string> c in cases)
                {
                    string path = TempFile(c.Value);
                    try
                    {
                        var provider = new FileNodeCredentialsProvider(path);
                        bool ok = provider.TryGet(out NodeCredentials loaded, out string problem);
                        Assert.IsFalse(ok, c.Key + ": " + problem);
                        Assert.IsNull(loaded, c.Key);
                        Assert.IsNotEmpty(problem, c.Key);
                        foreach (string form in TextFormsOf(rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1)))
                            Assert.IsFalse(problem.Contains(form), c.Key + ": " + Why("the problem text", form));
                        Assert.IsFalse(problem.Contains(secretHex.Substring(0, 20)), c.Key + ": not even a prefix of the secret");
                        Assert.IsFalse(problem.Contains(canary), c.Key + ": the problem never echoes a field of the file");
                        Assert.IsFalse(problem.Contains(path), c.Key + ": nor the path");
                    }
                    finally
                    {
                        Cleanup(path);
                    }
                }
            }
        }

        [Test]
        public void ACredentialsFileOthersCanRead_IsRefused_UnlessTheOperatorAllowsIt_AndTheProblemSaysNothingAboutTheSecret()
        {
            using (var rig = new NodeHubRig())
            {
                NodeCredentials creds = rig.City1();
                string secretHex = Hex.Encode(rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
                string path = TempFile(creds.ToText() + "\n");
                try
                {
                    var strict = new FileNodeCredentialsProvider(path, probe: new DeniedModeProbe(0x1A4)); // 0644 even after the attempt to restrict it
                    Assert.IsFalse(strict.TryGet(out NodeCredentials none, out string problem));
                    Assert.IsNull(none);
                    StringAssert.Contains("owner-only", problem);
                    Assert.IsFalse(problem.Contains(secretHex));
                    var allowed = new FileNodeCredentialsProvider(path, allowInsecurePermissions: true, probe: new DeniedModeProbe(0x1A4));
                    Assert.IsTrue(allowed.TryGet(out NodeCredentials ok, out string p2), p2);
                    Assert.AreEqual("city-1", ok.NodeId);
                    var owner = new FileNodeCredentialsProvider(path, probe: new DeniedModeProbe(0x180));
                    Assert.IsTrue(owner.TryGet(out NodeCredentials ok2, out string p3), p3);
                    Assert.IsNotNull(ok2);
                }
                finally
                {
                    Cleanup(path);
                }
            }
        }

        [Test]
        public void TheEnvironment_IsNotASourceOfNodeSecrets_ExceptForADevelopmentLauncher_AndAMissingFileSaysSoWithoutEchoing()
        {
            using (var rig = new NodeHubRig())
            {
                NodeCredentials creds = rig.City1();
                string text = creds.ToText();
                string secretHex = Hex.Encode(rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
                string missing = Path.Combine(Path.GetTempPath(), "smnode-missing-" + Guid.NewGuid().ToString("N"), "node.cred");
                Func<string, string> env = n => n == "SM_NODE_CREDENTIALS" ? text : null;

                var production = new FileNodeCredentialsProvider(missing, env, "SM_NODE_CREDENTIALS");
                Assert.IsFalse(production.TryGet(out NodeCredentials c1, out string problem), "an environment variable is readable by every process of the user: not a source");
                Assert.IsNull(c1);
                StringAssert.Contains("environment", problem);
                Assert.IsFalse(problem.Contains(secretHex), "the problem names the variable, never its value");
                Assert.IsFalse(problem.Contains(text));
                Assert.IsFalse(problem.Contains(missing), "nor the path it looked at");

                var development = new FileNodeCredentialsProvider(missing, env, "SM_NODE_CREDENTIALS", allowDevelopmentEnvironment: true);
                Assert.IsTrue(development.TryGet(out NodeCredentials c2, out string p2), p2);
                Assert.AreEqual("city-1", c2.NodeId);

                var neither = new FileNodeCredentialsProvider(missing);
                Assert.IsFalse(neither.TryGet(out NodeCredentials c3, out string p3));
                Assert.IsNull(c3);
                Assert.IsNotEmpty(p3);
            }
        }

        [Test]
        public void AFileThatIsTooLarge_IsRefusedBeforeItIsParsed()
        {
            string path = TempFile(new string('x', 2000));
            try
            {
                var provider = new FileNodeCredentialsProvider(path);
                Assert.IsFalse(provider.TryGet(out NodeCredentials c, out string problem));
                Assert.IsNull(c);
                StringAssert.Contains("larger", problem);
            }
            finally
            {
                Cleanup(path);
            }
        }

        [Test]
        public void ANodeThatCannotReadItsCredentials_FailsToBuild_WithAProblemThatNamesNoSecret()
        {
            using (var rig = new NodeHubRig())
            {
                string secretHex = Hex.Encode(rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
                string path = TempFile("smnode1:city-1:city:1:k1:" + secretHex.Substring(0, 60) + "\n");
                try
                {
                    NodeOptions o = rig.NodeOptionsFor(rig.City1());
                    o.Credentials = new FileNodeCredentialsProvider(path);
                    Assert.IsFalse(NodeAgent.TryCreate(o, out NodeAgent agent, out List<string> problems));
                    Assert.IsNull(agent);
                    Assert.IsNotEmpty(problems);
                    foreach (string p in problems)
                        Assert.IsFalse(p.Contains(secretHex.Substring(0, 20)), "a problem never echoes the secret: " + p);
                    var ex = Assert.Throws<ArgumentException>(() => new NodeAgent(o));
                    Assert.IsFalse(ex.Message.Contains(secretHex.Substring(0, 20)), ex.Message);
                    Assert.IsFalse(ex.ToString().Contains(secretHex.Substring(0, 20)), "nor the stack trace");
                }
                finally
                {
                    Cleanup(path);
                }
            }
        }

        [Test]
        public void ValidationProblems_NeverEchoAValueOfTheOptions()
        {
            using (var rig = new NodeHubRig())
            {
                string canary = "CANARY-" + Ids.New();
                NodeOptions o = rig.NodeOptionsFor(rig.City1());
                o.NodeId = canary + " ;";                                   // not a node id
                o.BuildId = canary + " build";                              // not a build id
                o.IncarnationId = canary;                                   // not 32 hex digits
                o.PinnedHubKeys = new List<byte[]> { Encoding.ASCII.GetBytes(canary) };       // not 32 bytes
                List<string> problems = o.Validate();
                Assert.IsNotEmpty(problems);
                foreach (string p in problems)
                    Assert.IsFalse(p.Contains(canary), "a validation problem never echoes what it checked: " + p);
                Assert.IsFalse(NodeAgent.TryCreate(o, out NodeAgent agent, out List<string> p2));
                Assert.IsNull(agent);
                foreach (string p in p2)
                    Assert.IsFalse(p.Contains(canary), p);
                var ex = Assert.Throws<ArgumentException>(() => new NodeAgent(o));
                Assert.IsFalse(ex.Message.Contains(canary), ex.Message);
            }
        }

        // ------------------------------------------------------------------------------------------------ a whole busy life
        [Test]
        public void ABusyNode_ThroughEveryKindOfFailure_LeaksNoSecretIntoALogAMetricAnExceptionAnEventOrAFrame()
        {
            string accountCanary = "ACCOUNT-CANARY-" + Ids.New();
            string serverCanary = "SERVER-CANARY-" + Ids.New();
            string hashCanary = "HASH-CANARY-" + Ids.New();
            string frameCanary = "PASSWORD-CANARY-" + Ids.New();
            var texts = new ConcurrentQueue<string>();
            void Note(string s) => texts.Enqueue(s ?? "");
            void Try(Action a)
            {
                try
                {
                    a();
                }
                catch (Exception e)
                {
                    Note(e.ToString());
                }
            }

            var log = new NodeTestLog();
            var metrics = new NodeTestMetrics();
            using (var rig = new NodeHubRig())
            {
                NodeCredentials creds = rig.City1();
                byte[] nodeSecret = rig.Secrets.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1);
                byte[] secondSecret = rig.Secrets.DeriveNodeSecret("k1", "city-2", NodeRole.City, 2);
                byte[] wrongSecret = Enumerable.Range(0, 32).Select(i => (byte)(0x40 + i * 3)).ToArray();
                byte[] clusterCurrent = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
                byte[] clusterOld = Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray();
                var secrets = new List<byte[]> { nodeSecret, secondSecret, wrongSecret, clusterCurrent, clusterOld };
                Note(creds.ToString());

                NodeAgent agent = rig.StartAgent(creds, o =>
                {
                    o.LogSink = log;
                    o.Metrics = metrics;
                    o.ControlCallBudgetMs = 2500;
                    o.WriteCallBudgetMs = 3500;
                    o.OrphanTtlMs = 1500;
                });
                var others = new List<NodeAgent>();
                try
                {
                    agent.LinkChanged += c => Note(c.ToString());
                    agent.Fenced += e => Note(e.ToString());
                    agent.Terminal += e => Note(e.ToString());
                    agent.Rejected += r => Note(r.ToString());
                    agent.ShutdownRequested += s => Note(s.ToString());
                    agent.Corruption += c => Note(c.ToString());

                    NodeHubRig.Leased l = rig.Lease(agent);
                    Try(() => Note(agent.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "ok"), 0, 0).ToString()));
                    Try(() => Note(agent.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "stale"), 0, 0).ToString()));   // a conflict
                    Try(() => Note(agent.Database.Save(new LeaseToken(l.CharacterId, l.Host, l.Token.Epoch + 7), l.Version + 1, NodeKit.Set(Ids.New(), "inventory", "x"), 0, 0).ToString())); // a lease that is not ours: fenced
                    Try(() => Note(agent.Database.Save(null, 1, NodeKit.Set(Ids.New(), "inventory", "x"), 0, 0).ToString()));

                    // answers that did not run, refusals, hostile answers
                    foreach (RpcOutcome outcome in new[] { RpcOutcome.Busy, RpcOutcome.Expired, RpcOutcome.Refused })
                    {
                        RpcOutcome o2 = outcome;
                        int once = 0;
                        rig.Script = r => r.Request.Op == RpcOp.Save && System.Threading.Interlocked.Increment(ref once) == 1 ? new HubFault { Kind = HubFaultKind.AnswerNotRun, Outcome = o2, Refuse = RefuseReason.Frozen } : HubFault.None;
                        Try(() => Note(agent.Database.Save(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "n"), 0, 0).ToString()));
                    }
                    int hostile = 0;
                    rig.Script = r => r.Request.Op == RpcOp.RenewLease && System.Threading.Interlocked.Increment(ref hostile) == 1
                        ? new HubFault { Kind = HubFaultKind.Override, Override = q => LinkResponse.Executed(q.RequestId + 1000, q.Op, DbStatus.Ok, new RpcRenewResult(1000)) }
                        : HubFault.None;
                    Try(() => Note(agent.Database.RenewLease(l.Token, 0, 0).ToString()));
                    rig.Script = r => HubFault.None;

                    // reads, audits, hand-offs
                    Try(() => Note(agent.Database.GetCharacterHeader(l.CharacterId)?.ToString()));
                    Try(() => Note(agent.Database.GetCharacterHeader("not-an-id")?.ToString()));
                    Try(() => agent.Database.Audit("anticheat.evidence", l.CharacterId, accountCanary, serverCanary, "line one", 0));
                    Try(() => Note(agent.Database.AcceptTransfer(l.CharacterId, Ids.New(), l.Host, 0, 0, hashCanary).ToString()));
                    Try(() => Note(agent.Database.BeginTransfer(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "t"), new HostRef("@city", 0, "city"), 0, 0, new TransferProtection(Ids.New(), hashCanary)).ToString()));
                    Try(() => Note(agent.Database.AbortTransfer(l.Token, Ids.New(), 0, 0).ToString()));

                    // the link: killed, then the hub restarted
                    rig.KillLinks();
                    Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Live && agent.Hub.LinksEstablished >= 2, 15_000));
                    rig.Restart(20);
                    Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Live && agent.Hub.LinksEstablished >= 3, 15_000));
                    Try(() => Note(agent.Database.RenewLease(l.Token, 0, 0).ToString()));

                    // the relay: a client's frame (it holds a password in real life) goes through untouched, and is seen by nobody on the way
                    agent.Gateway.OpenClient(1, "203.0.113.5", false);
                    agent.Gateway.OnClientFrame(1, Encoding.ASCII.GetBytes(frameCanary));
                    Assert.IsTrue(NodeKit.WaitFor(() => rig.ReceivedOf<LinkClientFrame>().Count > 0, 10_000), "the frame reached the hub");
                    agent.Gateway.Violation(1, "bad frame", 1);
                    agent.Pump();

                    // a node with the wrong secret, one that pins the wrong key, and a second honest node
                    var wrong = NodeCredentials.Create("city-2", NodeRole.City, 2, "k1", wrongSecret);
                    NodeAgent bad = new NodeAgent(rig.NodeOptionsFor(wrong, o => { o.LogSink = log; o.Metrics = metrics; o.RefusalLimit = 2; }));
                    others.Add(bad);
                    bad.Rejected += r => Note(r.ToString());
                    bad.Terminal += e => Note(e.ToString());
                    bad.Start();
                    Assert.IsTrue(NodeKit.WaitFor(() => { bad.Pump(); return bad.State == NodeState.Stopping; }, 20_000), "repeated refusals end the process: " + bad.State);

                    byte[] otherKey = ServerIdentity.Generate().Current.Public;
                    NodeAgent pinned = new NodeAgent(rig.NodeOptionsFor(rig.Mint("city-2", NodeRole.City, 2), o => { o.LogSink = log; o.Metrics = metrics; o.UnauthenticatedVerdictLimitMs = 0; }, new[] { otherKey })); // 0 = a pin mismatch ends the node at once (the default waits out a long run of such answers)
                    others.Add(pinned);
                    pinned.Terminal += e => Note(e.ToString());
                    pinned.Start();
                    Assert.IsTrue(NodeKit.WaitFor(() => { pinned.Pump(); return pinned.State == NodeState.Stopping; }, 20_000), "a pin mismatch is terminal: " + pinned.State);
                    Note(bad.State.ToString());
                    Note(pinned.State.ToString());

                    // the hub tells the node to stop
                    rig.SendShutdown("city-1", ShutdownReason.Drain);
                    Assert.IsTrue(NodeKit.WaitFor(() => { agent.Pump(); return agent.DrainRequested; }, 10_000));
                }
                finally
                {
                    foreach (NodeAgent a in others)
                        a.Dispose();
                    agent.Dispose();
                }

                // ---------- search everything the node ever said
                string everything = log.All() + "\n" + string.Join("\n", metrics.Names()) + "\n" + string.Join("\n", texts.ToArray());
                Assert.IsNotEmpty(log.Lines, "the node did log (an empty log would prove nothing)");
                Assert.IsNotEmpty(metrics.Names(), "and count");
                foreach (byte[] secret in secrets)
                    foreach (string form in TextFormsOf(secret))
                        Assert.IsFalse(everything.IndexOf(form, StringComparison.Ordinal) >= 0, Why("the node's logs, metrics, exceptions or events", form));
                foreach (string canary in new[] { accountCanary, serverCanary, hashCanary, frameCanary })
                    Assert.IsFalse(everything.IndexOf(canary, StringComparison.Ordinal) >= 0, Why("the node's logs, metrics, exceptions or events", canary));

                // ---------- search everything the hub received: a secret is on the wire only where it belongs
                int frames = 0;
                foreach (ClusterMessage m in rig.ReceivedCopy())
                {
                    byte[] bytes = LinkCodec.Encode(m);
                    foreach (byte[] secret in secrets)
                    {
                        Assert.IsFalse(ContainsBytes(bytes, secret), "a secret's bytes are in a " + m.GetType().Name);
                        foreach (string form in TextFormsOf(secret))
                            Assert.IsFalse(ContainsBytes(bytes, Encoding.ASCII.GetBytes(form)), Why("a " + m.GetType().Name, form));
                    }
                    foreach (string canary in new[] { accountCanary, serverCanary, hashCanary })
                        Assert.IsFalse(ContainsBytes(bytes, Encoding.ASCII.GetBytes(canary)), Why("a " + m.GetType().Name, canary));
                    bool hasFrame = ContainsBytes(bytes, Encoding.ASCII.GetBytes(frameCanary));
                    if (hasFrame)
                    {
                        Assert.IsInstanceOf<LinkClientFrame>(m, "a client's frame travels only inside a client-frame message");
                        frames++;
                    }
                }
                Assert.AreEqual(1, frames, "the frame was relayed exactly once, untouched");
                foreach (string line in rig.ReportsCopy())
                {
                    Assert.IsFalse(line.Contains(accountCanary), "an audit report carries no account id: " + line);
                    Assert.IsFalse(line.Contains(serverCanary), "nor a server id: " + line);
                }
            }
        }

        [Test]
        public void ARedirectSecretHash_IsNeverSentByANode_ABeginTransferThatBringsOneIsInvalid_AndAnAcceptIgnoresIt()
        {
            using (var rig = new NodeHubRig())
            {
                NodeAgent agent = rig.StartAgent(rig.City1());
                try
                {
                    NodeHubRig.Leased l = rig.Lease(agent);
                    string hash = "HASH-CANARY-" + Ids.New();
                    int before = rig.ReceivedCopy().Count;
                    DbResult<TransferTicket> begin = agent.Database.BeginTransfer(l.Token, l.Version, NodeKit.Set(Ids.New(), "inventory", "t"), new HostRef("@city", 0, "city"), 0, 0, new TransferProtection(Ids.New(), hash));
                    Assert.AreEqual(DbStatus.Invalid, begin.Status, "a node never supplies a transfer secret (the hub makes it)");
                    Assert.IsFalse(begin.Message.Contains(hash));
                    Assert.AreEqual(0, rig.ReceivedOf<LinkRequest>().Count(r => r.Op == RpcOp.BeginTransfer) + rig.ExecutionsCopy().Count(e => e.Op == RpcOp.BeginTransfer), "nothing was sent for it");
                    Assert.AreEqual(before, rig.ReceivedCopy().Count, "not one message");
                    Assert.AreEqual(l.Version, rig.Db.GetCharacterHeader(l.CharacterId).Version, "nothing was written");

                    DbResult<LeaseGrant> accept = agent.Database.AcceptTransfer(l.CharacterId, Ids.New(), l.Host, 0, 0, hash);
                    Assert.IsFalse(accept.IsOk, "no such ticket");
                    foreach (ClusterMessage m in rig.ReceivedCopy())
                        Assert.IsFalse(ContainsBytes(LinkCodec.Encode(m), Encoding.ASCII.GetBytes(hash)), "the presented hash is the hub's business, never a node's: " + m.GetType().Name);
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }

        [Test]
        public void AnAuditLine_CarriesNeitherAccountNorServer_IsClippedAndCleanedOfControlCharacters()
        {
            using (var rig = new NodeHubRig())
            {
                NodeAgent agent = rig.StartAgent(rig.City1());
                try
                {
                    NodeHubRig.Leased l = rig.Lease(agent);
                    string accountCanary = "ACCOUNT-CANARY-" + Ids.New();
                    string serverCanary = "SERVER-CANARY-" + Ids.New();
                    string nasty = "first" + new string(new[] { (char)10, (char)13, (char)7, (char)0x202e, (char)0x200b }) + "second" + new string('x', 5000);
                    agent.Database.Audit("anomaly.test", l.CharacterId, accountCanary, serverCanary, nasty, 0);
                    Assert.IsTrue(NodeKit.WaitFor(() => rig.ReportsCopy().Count == 1, 10_000), "the report arrived");
                    string line = rig.ReportsCopy()[0];
                    string[] parts = line.Split(new[] { '|' }, 3);
                    Assert.AreEqual(nameof(ReportKind.NodeAnomaly), parts[0], "the free-form kind became one of the closed kinds");
                    Assert.AreEqual(l.CharacterId, parts[1]);
                    Assert.LessOrEqual(parts[2].Length, ClusterLimits.MaxReportDetailChars, "clipped");
                    foreach (char ch in parts[2])
                        Assert.IsTrue(LinkText.IsPlain(ch), "a control, bidirectional or zero-width character was replaced: U+" + ((int)ch).ToString("X4"));
                    Assert.IsFalse(line.Contains(accountCanary));
                    Assert.IsFalse(line.Contains(serverCanary));
                    Assert.Less(parts[2].Count(ch => ch == 'x'), 256, "the long tail is cut, not forwarded");
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }
    }
}
#endif
