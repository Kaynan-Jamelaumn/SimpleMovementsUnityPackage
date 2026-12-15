using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>One secret the test knows, in every spelling a log line, a metric label, an audit row or a message could carry it.</summary>
    public sealed class Canary
    {
        public string Name { get; }
        public byte[] Raw { get; }

        public Canary(string name, byte[] raw)
        {
            Name = name;
            Raw = raw;
        }

        public static Canary OfText(string name, string text) => new Canary(name, Encoding.UTF8.GetBytes(text));

        /// <summary>The raw bytes and their hex (both cases), base64 and URL-safe base64 spellings, as UTF-8 bytes.</summary>
        public IEnumerable<byte[]> Forms()
        {
            yield return Raw;
            string hex = Hex.Encode(Raw);
            yield return Encoding.UTF8.GetBytes(hex);
            yield return Encoding.UTF8.GetBytes(hex.ToUpperInvariant());
            string b64 = Convert.ToBase64String(Raw);
            yield return Encoding.UTF8.GetBytes(b64);
            yield return Encoding.UTF8.GetBytes(b64.TrimEnd('=').Replace('+', '-').Replace('/', '_'));
        }
    }

    /// <summary>Looks for canaries in text and in bytes. Every leak found is named with its source and spelling, never printed in full.</summary>
    public static class SecretScan
    {
        public static List<string> InBytes(string source, byte[] data, IEnumerable<Canary> canaries)
        {
            var found = new List<string>();
            if (data == null)
                return found;
            foreach (Canary c in canaries)
            {
                int form = 0;
                foreach (byte[] f in c.Forms())
                {
                    form++;
                    if (f.Length > 0 && IndexOf(data, f) >= 0)
                        found.Add(source + " holds canary " + c.Name + " (spelling " + form + ")");
                }
            }
            return found;
        }

        public static List<string> InText(string source, string text, IEnumerable<Canary> canaries) => InBytes(source, Encoding.UTF8.GetBytes(text ?? ""), canaries);

        public static int IndexOf(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return i;
            }
            return -1;
        }
    }

    /// <summary>
    /// CANARY SECRETS (the product goal: a hub never leaks what it holds). Every secret the hub knows is planted as a recognisable canary; the hub then serves a full life of a character and every kind of failure, and nothing it WROTE or SENT may contain a canary: not its log, not its metrics,
    /// not the audit rows, not a single message to a node, and not the database files (a transfer secret is stored as a hash only). A scan that cannot find a planted canary proves nothing, so the scan itself is tested too.
    /// </summary>
    [TestFixture]
    public class CoreSecretsTests
    {
        private static List<Canary> Canaries(HubRig rig, params string[] nodeIds)
        {
            var list = new List<Canary>
            {
                new Canary("cluster secret k1", Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray()),
                new Canary("cluster secret k0", Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray()),
                new Canary("hub identity private key", rig.Identity.Current.Private),
                Canary.OfText("hub identity private text", rig.Identity.ToPrivateText()),
            };
            foreach (string id in nodeIds)
            {
                NodeRole role = id.StartsWith("dungeon", StringComparison.Ordinal) ? NodeRole.Dungeon : NodeRole.City;
                uint serial = id == "city-2" ? 2u : id == "rogue-1" ? 3u : 1u;
                list.Add(new Canary("node secret of " + id, rig.Secrets.DeriveNodeSecret("k1", id, role, serial)));
            }
            return list;
        }

        private static void Redeem(HubRig rig, TransferBegun tb, string destNodeId)
        {
            NodeSession dest = rig.Session(destNodeId);
            DbResult<RedeemGrant> r = rig.RawDb.RedeemTransfer(tb.TransferId, RedirectSecret.Hash(tb.TransferId, tb.Secret), new HostRef(destNodeId, dest.Generation, tb.DestRealm), "binding-" + tb.TransferId, rig.Clock.NowMs, dest.Incarnation, 1);
            Assert.IsTrue(r.IsOk, r.ToString());
        }

        // ====================================================================== the scan itself
        [Test]
        public void TheScan_FindsEverySpellingOfAPlantedCanary_SoACleanResultMeansSomething()
        {
            byte[] secret = Enumerable.Range(0, 32).Select(i => (byte)(i * 7 + 3)).ToArray();
            var canary = new Canary("planted", secret);
            Assert.AreEqual(5, canary.Forms().Count());
            int spelling = 0;
            foreach (byte[] form in canary.Forms())
            {
                // (the standard and the URL-safe base64 spellings overlap when the secret has no '+' or '/': both are found, so "at least one")
                Assert.GreaterOrEqual(SecretScan.InBytes("bytes", Concat(new byte[] { 1, 2, 3 }, form, new byte[] { 9 }), new[] { canary }).Count, 1, "spelling " + spelling + " was not found in bytes");
                if (spelling++ > 0) // the textual spellings are found in text too
                    Assert.GreaterOrEqual(SecretScan.InText("text", "line " + Encoding.UTF8.GetString(form) + " end", new[] { canary }).Count, 1, "spelling " + (spelling - 1) + " was not found in text");
            }
            Assert.AreEqual(0, SecretScan.InText("clean", "an ordinary log line about node city-1 and 3 saves", new[] { canary }).Count);
            Assert.AreEqual(0, SecretScan.InBytes("clean", new byte[] { 1, 2, 3, 4 }, new[] { canary }).Count);

            // and through the real sinks: a canary written to the log, to a metric name and to an audit row is found there
            using (HubRig rig = HubRig.Start())
            {
                rig.Log.Write(GameNet.Diagnostics.LogLevel.Info, "test", "planted " + Hex.Encode(secret), null);
                rig.Metrics.Counter("planted_" + Hex.Encode(secret)).Inc();
                rig.RawDb.Audit("test.planted", "", "", "city-1", "planted " + Hex.Encode(secret), UnixTime.NowMs());
                Assert.AreEqual(1, SecretScan.InText("log", rig.Log.All(), new[] { canary }).Count);
                Assert.AreEqual(1, SecretScan.InText("metrics", rig.Metrics.Dump(), new[] { canary }).Count);
                Assert.AreEqual(1, SecretScan.InText("audit", rig.AuditText(), new[] { canary }).Count);
            }
        }

        private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

        // ====================================================================== the hub's whole output
        [Test]
        public void AfterALifeOfACharacterAndEveryKindOfFailure_NoSecretIsInTheLog_TheMetrics_TheAudit_OrAnyMessageANodeReceived()
        {
            string passwordHash = "pbkdf2-sha256$CANARY-PASSWORD-" + Guid.NewGuid().ToString("N");
            string accountName = "canary-account-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            string exceptionText = "CANARY-EXCEPTION-TEXT-" + Guid.NewGuid().ToString("N");
            using (HubRig rig = HubRig.Start(new HubRigOptions { WrapDb = db => new TestDatabase(db) }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode b = rig.ConnectedNode("city-2");
                TestNode rogue = rig.ConnectedNode("rogue-1");
                DbResult<AccountRecord> ar = rig.RawDb.CreateAccount(accountName, passwordHash, UnixTime.NowMs());
                Assert.IsTrue(ar.IsOk, ar.ToString());
                AccountRecord acct = ar.Value;
                CharacterRecord hero = rig.NewCharacter(acct);

                // ---- a full life: enter, save, renew, hop to another city, accept, save, release
                LinkGrant ga = rig.Enter(a, acct, hero);
                long version = ga.Character.Version;
                for (int i = 0; i < 4; i++)
                {
                    LinkResponse s = a.Call(new RpcSave(TestNode.TokenOf(ga), version, Seed.Set("profile", "{\"i\":" + i + "}")));
                    Assert.AreEqual(DbStatus.Ok, s.Status, TestNode.Describe(s));
                    version = ((RpcSaveResult)s.Body).Version;
                }
                Assert.AreEqual(DbStatus.Ok, a.Call(new RpcRenewLease(TestNode.TokenOf(ga))).Status);
                LinkResponse begin = a.Call(new RpcBeginTransfer(TestNode.TokenOf(ga), version, Seed.Set("profile", "{\"final\":1}"), "city-2", "", LinkRole.None));
                Assert.AreEqual(DbStatus.Ok, begin.Status, TestNode.Describe(begin));
                TransferBegun tb = rig.Services.Transfers.Last();
                byte[] transferSecret = (byte[])tb.Secret.Clone();
                Redeem(rig, tb, "city-2");
                LinkResponse accept = b.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId));
                LinkGrant gb = TestNode.GrantOf(accept);
                long vb = gb.Character.Version;
                LinkResponse sb = b.Call(new RpcSave(TestNode.TokenOf(gb), vb, Seed.Set("profile", "{\"b\":1}")));
                Assert.AreEqual(DbStatus.Ok, sb.Status, TestNode.Describe(sb));
                Assert.AreEqual(DbStatus.Ok, b.Call(new RpcRelease(TestNode.TokenOf(gb), ((RpcSaveResult)sb.Body).Version, Seed.Set("profile", "{\"done\":1}"))).Status);

                // ---- failures: a wrong secret, a revoked node, garbage, a forbidden message, policy violations until frozen, a node closing mid-request, a database that throws
                byte[] wrong = Enumerable.Range(0, 32).Select(i => (byte)(255 - i * 3)).ToArray();
                var wrongNode = new TestNode(NodeCredentials.Create("dungeon-1", NodeRole.Dungeon, 1, "k1", wrong), "127.0.0.1", rig.Port, new[] { rig.Identity.Current.Public }, rig.NodeOptions());
                ConnectResult bad = wrongNode.Connect();
                Assert.IsFalse(bad.Connected, "a node with the wrong secret must not connect");
                TestNode revoked = rig.Node("gone-1", NodeRole.City, 1);
                Assert.IsFalse(revoked.Connect().Connected, "a revoked node must not connect");

                TestNode vandal = rig.Node("dungeon-1", NodeRole.Dungeon, 1);
                Assert.IsTrue(vandal.Connect().Connected);
                rig.WaitGate("dungeon-1");
                vandal.SendBytes(new byte[] { 0xEE, 0x01, 0x02, 0x03 }, LinkPriority.Control);
                Assert.IsTrue(vandal.WaitClosed(), "garbage closes the link");
                Assert.IsTrue(vandal.Connect().Connected);
                rig.WaitGate("dungeon-1");
                vandal.SendMessage(new LinkWorldLeft(5)); // WorldLeft answers a city's LeaveWorld event: a message a dungeon node may not send
                Assert.IsTrue(Wait.Until(() => vandal.Closes.Count >= 2), "a message the role may not send closes the link");
                Assert.IsTrue(vandal.Connect().Connected);
                rig.WaitGate("dungeon-1");
                Assert.IsNotNull(vandal.Call(new RpcAcceptTransfer(hero.Id, new string('b', 32))));

                AccountRecord otherAcct = rig.NewAccount();
                CharacterRecord other = rig.NewCharacter(otherAcct);
                LinkGrant go = rig.Enter(rogue, otherAcct, other, 77);
                for (int i = 0; i < 6; i++)
                    rogue.CallWild(new RpcSave(TestNode.TokenOf(go), go.Character.Version, Seed.Set()), "profile", "not_a_game_section_" + i);
                Assert.IsTrue(Wait.Until(() => rig.Core.Registry.IsFrozen("rogue-1")), "the rogue is frozen");

                CharacterRecord third = rig.NewCharacter(acct);
                LinkGrant g3 = rig.Enter(a, acct, third, 5);
                rig.TestDb.Hook = m =>
                {
                    if (m == "Save")
                        throw new InvalidOperationException(exceptionText);
                };
                ulong faultedId = a.Request(new RpcSave(TestNode.TokenOf(g3), g3.Character.Version, Seed.Set()), 5000);
                LinkResponse faulted = a.WaitResponse(faultedId, 1500);
                rig.TestDb.Hook = null;
                if (faulted != null)
                    Assert.AreNotEqual(DbStatus.Ok, faulted.Status);
                else
                {
                    // A non-idempotent write that hit an unexpected exception AFTER the database call began has an UNKNOWN outcome (DIST-1): no answer is true, so none is sent. The node asks what became of it and is told Unknown (it reads before it repeats).
                    LinkResolved resolved = a.ResolveAndWait(faultedId, RpcOp.Save);
                    Assert.IsNotNull(resolved, "the node asked what became of its request and got an answer, not a hang");
                    Assert.AreEqual(ResolveState.Unknown, resolved.State);
                }

                // ---- nothing the hub wrote or sent contains a canary
                var canaries = Canaries(rig, "city-1", "city-2", "rogue-1", "dungeon-1", "gone-1");
                canaries.Add(new Canary("wrong node secret", wrong));
                canaries.Add(new Canary("transfer secret", transferSecret));
                canaries.Add(Canary.OfText("password hash", passwordHash));
                canaries.Add(Canary.OfText("exception text", exceptionText));

                var leaks = new List<string>();
                leaks.AddRange(SecretScan.InText("log", rig.Log.All(), canaries));
                leaks.AddRange(SecretScan.InText("metrics", rig.Metrics.Dump() + "\n" + string.Join("\n", rig.Metrics.Names()), canaries));
                leaks.AddRange(SecretScan.InText("audit", rig.AuditText(), canaries));
                foreach (TestNode n in new[] { a, b, rogue, vandal })
                {
                    int i = 0;
                    foreach (byte[] raw in n.RawReceived)
                        leaks.AddRange(SecretScan.InBytes(n.NodeId + " message " + i++, raw, canaries));
                    leaks.AddRange(SecretScan.InText(n.NodeId + " welcome", n.Welcome == null ? "" : n.Welcome.ToString(), canaries));
                }
                Assert.IsEmpty(leaks, string.Join("\n", leaks));

                // the scan really read something
                Assert.Greater(rig.Log.Lines.Count, 3, "the hub logged nothing at all: the scan would be vacuous");
                Assert.Greater(rig.Metrics.Names().Count, 5);
                Assert.Greater(a.RawReceived.Count, 5);
                Assert.AreEqual(0, rig.Checked.UnknownNames + rig.Checked.UnknownLabels + rig.Checked.KindMismatches + rig.Checked.MalformedNames, "every metric the hub emitted is in the catalog");
            }
        }

        [Test]
        public void ARawNodeMessageIsNeverEchoed_AMalformedRequestCostsTheLinkAndNeverShowsUpInTheLog()
        {
            using (HubRig rig = HubRig.Start())
            {
                TestNode n = rig.ConnectedNode("city-1");
                string marker = "CANARY-PAYLOAD-" + Guid.NewGuid().ToString("N");
                byte[] junk = Encoding.UTF8.GetBytes(marker);
                n.SendBytes(Concat(new byte[] { 0xEE }, junk), LinkPriority.Control);
                Assert.IsTrue(n.WaitClosed());
                Assert.IsTrue(Wait.Until(() => rig.Log.Contains("protocol_violation")), "the violation is logged");
                var leaks = SecretScan.InText("log", rig.Log.All(), new[] { Canary.OfText("payload", marker) });
                Assert.IsEmpty(leaks, "the log echoes what a node sent");
                leaks = SecretScan.InText("metrics", rig.Metrics.Dump(), new[] { Canary.OfText("payload", marker) });
                Assert.IsEmpty(leaks);
            }
        }

        // ====================================================================== the transfer secret: made by the hub, stored as a hash
        [TestCase(RigDb.LocalFile)]
        [TestCase(RigDb.Sqlite)]
        [TestCase(RigDb.Postgres)]
        public void TheTransferSecret_IsNeverStored_OnlyItsHashIs_AndNoNodeReceivesIt(RigDb kind)
        {
            using (HubRig rig = HubRig.Start(new HubRigOptions { Db = kind }))
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode b = rig.ConnectedNode("city-2");
                AccountRecord acct = rig.NewAccount();
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(a, acct, hero);
                LinkResponse begin = a.Call(new RpcBeginTransfer(TestNode.TokenOf(g), g.Character.Version, Seed.Set("profile", "{\"x\":1}"), "city-2", "", LinkRole.None));
                Assert.AreEqual(DbStatus.Ok, begin.Status, TestNode.Describe(begin));
                TransferBegun tb = rig.Services.Transfers.Last();
                var secret = new Canary("transfer secret", (byte[])tb.Secret.Clone());
                string hash = RedirectSecret.Hash(tb.TransferId, tb.Secret);
                Redeem(rig, tb, "city-2");
                Assert.AreEqual(DbStatus.Ok, b.Call(new RpcAcceptTransfer(hero.Id, tb.TransferId)).Status);

                TransferInfo t = rig.RawDb.GetTransfer(tb.TransferId);
                Assert.AreEqual(hash, t.SecretHash, "the database holds the hash the hub computed");
                var leaks = new List<string>();
                foreach (TestNode n in new[] { a, b })
                    foreach (byte[] raw in n.RawReceived)
                        leaks.AddRange(SecretScan.InBytes(n.NodeId + " message", raw, new[] { secret }));
                leaks.AddRange(SecretScan.InText("audit", rig.AuditText(), new[] { secret }));
                leaks.AddRange(SecretScan.InText("log", rig.Log.All(), new[] { secret }));

                if (kind != RigDb.Postgres)
                {
                    bool hashStored = false;
                    bool idStored = false;
                    foreach (byte[] file in rig.DataFileContents())
                    {
                        leaks.AddRange(SecretScan.InBytes("a database file", file, new[] { secret }));
                        hashStored |= SecretScan.IndexOf(file, Encoding.UTF8.GetBytes(hash)) >= 0;
                        idStored |= SecretScan.IndexOf(file, Encoding.UTF8.GetBytes(tb.TransferId)) >= 0;
                    }
                    Assert.IsTrue(idStored, "the scan reads the files the ticket is in (the transfer id is there)");
                    Assert.IsTrue(hashStored, "the hash of the secret is stored");
                }
                Assert.IsEmpty(leaks, string.Join("\n", leaks));
            }
        }

        // ====================================================================== the account's secrets stay behind the hub
        [Test]
        public void ANodeLearnsAPseudonymOfTheAccount_NeverTheAccountIdItsNameOrItsPasswordHash()
        {
            string passwordHash = "pbkdf2-sha256$CANARY-PASSWORD-" + Guid.NewGuid().ToString("N");
            string accountName = "canary-account-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            using (HubRig rig = HubRig.Start())
            {
                TestNode a = rig.ConnectedNode("city-1");
                TestNode other = rig.ConnectedNode("city-2");
                AccountRecord acct = rig.RawDb.CreateAccount(accountName, passwordHash, UnixTime.NowMs()).Value;
                CharacterRecord hero = rig.NewCharacter(acct);
                LinkGrant g = rig.Enter(a, acct, hero);
                Assert.AreEqual(DbStatus.Ok, a.Call(new RpcSave(TestNode.TokenOf(g), g.Character.Version, Seed.Set())).Status);
                string mine = rig.Core.Context.Pseudonyms.For("city-1", acct.Id);
                string theirs = rig.Core.Context.Pseudonyms.For("city-2", acct.Id);
                Assert.AreEqual(mine, g.Character.Pseudonym, "the holder is shown ITS pseudonym of the account");
                Assert.AreNotEqual(mine, theirs, "another node would be shown another one: nodes cannot correlate accounts");

                var secrets = new[] { Canary.OfText("account id", acct.Id), Canary.OfText("account name", accountName), Canary.OfText("password hash", passwordHash), Canary.OfText("pseudonym of city-2", theirs) };
                foreach (byte[] raw in a.RawReceived)
                    Assert.IsEmpty(SecretScan.InBytes("city-1 message", raw, secrets));
                foreach (byte[] raw in other.RawReceived)
                    Assert.IsEmpty(SecretScan.InBytes("city-2 message", raw, secrets));
                Assert.IsEmpty(SecretScan.InText("log", rig.Log.All(), secrets));
                Assert.IsEmpty(SecretScan.InText("metrics", rig.Metrics.Dump(), secrets));
            }
        }

        // ====================================================================== opening the database never logs the connection
        [Test]
        public void OpeningADatabaseThatCannotBeReached_NamesTheKindOfFailure_NeverTheConnectionStringOrItsPassword()
        {
            string password = "CANARY-DBPASSWORD-" + Guid.NewGuid().ToString("N");
            var lines = new List<string>();
            var cfg = new HubConfig { DbKind = HubDbKind.PostgreSql };
            var secrets = new HubSecrets { DbConnection = "Host=127.0.0.1;Port=1;Username=u;Password=" + password + ";Database=d;Timeout=1;Command Timeout=1" };
            string message = "";
            try
            {
                IHubDatabase db = HubDatabases.Open(cfg, secrets, null, lines.Add);
                db.Dispose();
            }
            catch (Exception e)
            {
                message = e.GetType().Name + ": " + e.Message;
            }
            Assert.IsEmpty(SecretScan.InText("exception", message, new[] { Canary.OfText("password", password) }));
            Assert.IsEmpty(SecretScan.InText("log", string.Join("\n", lines), new[] { Canary.OfText("password", password) }));
        }
    }
}
