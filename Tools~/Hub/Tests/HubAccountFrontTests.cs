using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// The hub's ACCOUNT FRONT end to end: a real hub on a loopback socket, a real <see cref="NodeAgent"/> (the node side of the link, with its blind-relay gateway) and a real <see cref="AccountClient"/> that pinned the HUB's key and talks to the hub THROUGH the node.
    /// What these tests establish: a player can register, log in, make a character and enter the world through a node that never sees the password or the account name; the node sees pseudonyms only; a dungeon node cannot relay a login; the hub's decisions
    /// (grant, refusal in maintenance, a lost link) reach the client and the node as designed. They run the real code on both sides of the link (nothing is stubbed but the game itself: the "game" of these tests is a few lines that answer the node's EnterWorld event
    /// the way the city glue does).
    /// </summary>
    [TestFixture]
    public sealed class HubAccountFrontTests
    {
        private const string Password = "Tr0ub4dor&3-correct-horse";
        private const string AccountName = "alice_the_player";

        private sealed class Rig : IDisposable
        {
            public readonly HubServices Services = new HubServices();
            public HubRig Hub;
            public HubAccountFront Front;
            public AccountService Accounts;
            public readonly AccountSettings Settings = new AccountSettings { ServerName = "Front Test Realm", AllowRegistration = true };
            public readonly List<NodeAgent> Agents = new List<NodeAgent>();
            private long nextCaller = 100;

            public static Rig Start(Action<AccountSettings> settings = null, Action<AccountPolicy> policy = null, Action<HubRigOptions> options = null)
            {
                var r = new Rig();
                settings?.Invoke(r.Settings);
                var o = new HubRigOptions { Services = r.Services };
                options?.Invoke(o);
                o.BeforeStart = rig =>
                {
                    var p = new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0 };
                    policy?.Invoke(p);
                    r.Accounts = new AccountService(rig.Core.Context.Db, rig.Core.Clock, p);
                    r.Front = new HubAccountFront(rig.Core.Context, r.Accounts, rig.Identity, r.Settings, rig.Log, rig.Checked);
                    r.Services.Clients = r.Front;
                };
                r.Hub = HubRig.Start(o);
                return r;
            }

            public NodeAgent Node(string id = "city-1", NodeRole role = NodeRole.City, uint serial = 1)
            {
                NodeAgent a = VerifyDistNode.Start(Hub, id, role, serial);
                Agents.Add(a);
                return a;
            }

            public ServerTrust Pinned() => new ServerTrust(new[] { KeyText.Public(Hub.Identity.Current.Public) }, false, new MemoryKeyStore());

            /// <summary>A player's client wired to the node's relay: its frames go to the node, what the node hands back goes to it. Everything the node saw is recorded.</summary>
            public Player Connect(NodeAgent agent, string ip = "10.0.0.7")
            {
                long key = ++nextCaller;
                var p = new Player { Agent = agent, CallerKey = key };
                p.Client = new AccountClient("hub:7770", Pinned(), new DeterministicRandom("player-" + key));
                p.Client.Send = f =>
                {
                    lock (p.SeenByNode)
                        p.SeenByNode.Add(f);
                    agent.Gateway.OnClientFrame(key, f);
                };
                agent.Gateway.SendToClient += (k, f) =>
                {
                    if (k != key)
                        return;
                    lock (p.SeenByNode)
                        p.SeenByNode.Add(f);
                    p.Client.OnFrame(f);
                };
                agent.Gateway.LinkEvent += e =>
                {
                    if (e.ConnKey != p.WireKey)
                        return;
                    lock (p.Events)
                        p.Events.Add(e);
                    p.OnEvent?.Invoke(e);
                };
                agent.Gateway.OpenClient(key, ip, false);
                Assert.IsTrue(agent.Gateway.TryGetWireKey(key, out long wire), "the node did not open the client");
                p.WireKey = wire;
                p.Client.Start();
                return p;
            }

            public void Dispose()
            {
                foreach (NodeAgent a in Agents)
                    try { a.Dispose(); } catch (Exception) { }
                try { Front?.Dispose(); } catch (Exception) { }
                try { Hub?.Dispose(); } catch (Exception) { }
            }
        }

        private sealed class Player
        {
            public NodeAgent Agent;
            public long CallerKey;
            public long WireKey;
            public AccountClient Client;
            /// <summary>Every frame that crossed the node in either direction (what a malicious node could read, copy or change).</summary>
            public readonly List<byte[]> SeenByNode = new List<byte[]>();
            public readonly List<LinkGatewayEvent> Events = new List<LinkGatewayEvent>();
            public Action<LinkGatewayEvent> OnEvent;

            /// <summary>Pumps the node (its callbacks run here) and ticks the client until the condition holds.</summary>
            public bool Until(Func<bool> condition, int timeoutMs = 10_000)
            {
                return Wait.Until(() =>
                {
                    Agent.Pump();
                    Client.Tick();
                    return condition();
                }, timeoutMs, 3);
            }

            public byte[][] Frames()
            {
                lock (SeenByNode)
                    return SeenByNode.ToArray();
            }
        }

        private static string Describe(Player p) => "phase=" + p.Client.Phase + " busy=" + p.Client.Busy + " outcome=" + p.Client.Outcome + " retryAfterMs=" + p.Client.RetryAfterMs + " message='" + p.Client.Message + "' failure='" + p.Client.FailureReason + "' events=" + string.Join(",", p.Events.Select(e => e.Kind.ToString()));

        private static bool Contains(byte[] haystack, byte[] needle)
        {
            if (needle.Length == 0 || haystack.Length < needle.Length)
                return false;
            for (int i = 0; i <= haystack.Length - needle.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && haystack[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return true;
            }
            return false;
        }

        /// <summary>Answers the node's EnterWorld event the way the city glue does: AcquireLease under the pseudonym, then the answer for the player.</summary>
        private static void PlayTheCityGame(Player p, List<string> leaseResults = null)
        {
            p.OnEvent = e =>
            {
                if (e.Kind != LinkGatewayKind.EnterWorld)
                    return;
                HostIdentity id = p.Agent.Identity;
                DbResult<LeaseGrant> lease = p.Agent.Database.AcquireLease(e.CharacterId, e.Pseudonym, new HostRef(id.ServerId, id.Generation, "city"), 0, 0);
                leaseResults?.Add(lease.ToString());
                p.Agent.Gateway.ReportEnter(p.CallerKey, lease.IsOk, lease.IsOk ? "" : EnterTexts.Held);
            };
        }

        private static void RegisterAndCreate(Player p, string account = AccountName, string character = "Aria")
        {
            Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.Secure), "no secure channel through the node: " + p.Client.Phase + " " + p.Client.FailureReason);
            Assert.IsTrue(p.Client.Register(account, Password), "register was not sent");
            Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.LoggedIn), "registration did not log in: " + p.Client.Phase + " " + p.Client.FailureReason + " / " + p.Client.Message);
            Assert.IsTrue(p.Client.CreateCharacter(character, "{\"class\":\"ranger\"}"), "create was not sent"); // the hub's profile rule is the opaque one: printable text, two characters at least
            Assert.IsTrue(p.Until(() => p.Client.Characters.Length == 1), "the character was not created: " + p.Client.Message);
        }

        // ====================================================================================================================================================
        [TestCase(RigDb.LocalFile)]
        [TestCase(RigDb.Sqlite)]
        [TestCase(RigDb.Postgres)]
        public void ARegisteredPlayer_LogsInAndEntersTheWorld_ThroughANodeThatNeverSeesThePasswordOrTheName(RigDb provider)
        {
            using (var rig = Rig.Start(options: o => o.Db = provider))
            {
                NodeAgent node = rig.Node("city-1");
                Player p = rig.Connect(node);
                var leases = new List<string>();
                PlayTheCityGame(p, leases);
                RegisterAndCreate(p);

                Assert.IsTrue(p.Client.EnterWorld(p.Client.Characters[0].Id), "enter was not sent");
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.InWorld), "the player did not get into the world: " + p.Client.Phase + " / " + p.Client.Message + "\nleases: " + string.Join("; ", leases) + "\nlog:\n" + rig.Hub.Log.All() + "\nmetrics:\n" + string.Join("\n", rig.Hub.Metrics.Dump().Split('\n').Where(l => !l.EndsWith(" = 0/0"))) + "\nnode dropped=" + p.Agent.Gateway.Dropped);

                // the hub holds the lease, and it is the node's
                string characterId = p.Client.Characters[0].Id;
                CharacterRecord record = rig.Hub.RawDb.GetCharacter(characterId);
                Assert.IsNotNull(record.Lease, "no lease after an enter");
                Assert.AreEqual(node.Identity.ServerId, record.Lease.Host.ServerId);

                // the node saw a PSEUDONYM, never the account id or the name
                LinkGatewayEvent auth = p.Events.First(e => e.Kind == LinkGatewayKind.Authenticated);
                LinkGatewayEvent enter = p.Events.First(e => e.Kind == LinkGatewayKind.EnterWorld);
                Assert.AreEqual(auth.Pseudonym, enter.Pseudonym, "one account, one pseudonym on a node");
                Assert.IsNotEmpty(auth.Pseudonym);
                AccountRecord account = rig.Hub.RawDb.FindAccountByName(AccountName);
                Assert.IsNotNull(account);
                Assert.AreNotEqual(account.Id, auth.Pseudonym, "the node must not learn the account id");
                Assert.AreNotEqual(AccountName, auth.Pseudonym);
                Assert.AreNotEqual(0UL, enter.GrantId, "an enter carries the hub's grant");

                // nothing the node relayed (or could read) holds the password or the name, in the clear
                byte[] pw = Encoding.UTF8.GetBytes(Password);
                byte[] name = Encoding.UTF8.GetBytes(AccountName);
                byte[][] frames = p.Frames();
                Assert.Greater(frames.Length, 6, "the conversation did not cross the node");
                foreach (byte[] f in frames)
                {
                    Assert.IsFalse(Contains(f, pw), "the password crossed the node in the clear");
                    Assert.IsFalse(Contains(f, name), "the account name crossed the node in the clear");
                }
                foreach (LinkGatewayEvent e in p.Events)
                    Assert.IsFalse((e.Reason ?? "").Contains(AccountName) || (e.Pseudonym ?? "").Contains(AccountName), "an event told the node the account name");

                // and the hub's log never holds the password (it names a KNOWN account, as the single-process server's does: that is the operator's audit trail, and the node never sees it)
                Assert.IsFalse(rig.Hub.Log.Contains(Password), "the password is in the hub's log");
            }
        }

        [Test]
        public void ThePasswordCheck_RunsAtTheHub_AWrongPasswordIsRefusedAndTheNodeLearnsNothingMore()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent node = rig.Node("city-1");
                Player first = rig.Connect(node);
                RegisterAndCreate(first);
                first.Client.Logout(false);
                first.Until(() => first.Client.Phase == ClientPhase.Closed || first.Client.Phase == ClientPhase.Idle || first.Client.Phase == ClientPhase.Secure, 3000);

                Player second = rig.Connect(node, "10.0.0.8");
                Assert.IsTrue(second.Until(() => second.Client.Phase == ClientPhase.Secure), "no channel for the second player");
                Assert.IsTrue(second.Client.Login(AccountName, "not the right password 1!"));
                Assert.IsTrue(second.Until(() => !second.Client.Busy && second.Client.Message.Length > 0, 8000), "no answer to a wrong password");
                Assert.AreNotEqual(ClientPhase.LoggedIn, second.Client.Phase);
                Assert.IsFalse(second.Events.Any(e => e.Kind == LinkGatewayKind.Authenticated), "the node was told that a wrong password logged in");

                second.Until(() => false, 1_000); // the server carries out one login per 750 ms on a connection: an earlier one is only told to wait
                Assert.IsTrue(second.Client.Login(AccountName, Password), "the right password was not sent");
                Assert.IsTrue(second.Until(() => second.Client.Phase == ClientPhase.LoggedIn, 8000), "the right password was refused: " + Describe(second) + "\nlog:\n" + rig.Hub.Log.All() + "\nmetrics:\n" + string.Join("\n", rig.Hub.Metrics.Dump().Split('\n').Where(l => !l.EndsWith(" = 0/0"))) + "\nnode dropped=" + second.Agent.Gateway.Dropped);
                Assert.AreEqual(1, second.Events.Count(e => e.Kind == LinkGatewayKind.Authenticated));
            }
        }

        [Test]
        public void ADungeonNode_CannotRelayALoginOrARegistration_ThroughTheFront()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent dungeon = rig.Node("dungeon-1", NodeRole.Dungeon, 1);
                Player p = rig.Connect(dungeon);
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.Secure), "the channel itself opens (a redeem needs it): " + p.Client.Phase + " " + p.Client.FailureReason);
                // a compromised dungeon node (or a client on it) guessing passwords: the role table refuses before the password is looked at
                Assert.IsTrue(p.Client.Login(AccountName, Password));
                p.Until(() => false, 800);
                Assert.AreNotEqual(ClientPhase.LoggedIn, p.Client.Phase);
                Assert.IsFalse(p.Events.Any(e => e.Kind == LinkGatewayKind.Authenticated));
                Assert.IsNull(rig.Hub.RawDb.FindAccountByName(AccountName), "a registration or login reached the account service through a dungeon node");
                // a second connection tries to register (the first one is still waiting for the answer to its login, which never comes)
                Player q = rig.Connect(dungeon, "10.0.0.9");
                Assert.IsTrue(q.Until(() => q.Client.Phase == ClientPhase.Secure), "no channel for the second connection");
                Assert.IsTrue(q.Client.Register(AccountName, Password));
                q.Until(() => false, 500);
                Assert.AreNotEqual(ClientPhase.LoggedIn, q.Client.Phase);
                Assert.IsNull(rig.Hub.RawDb.FindAccountByName(AccountName), "a registration reached the account service through a dungeon node");
                Assert.GreaterOrEqual(rig.Hub.Metrics.Counter_("sm_account_violations_total{reason=\"wrong_state\"}"), 2, "the refusals were counted as violations of the role table, not silently lost");
                Assert.AreEqual(0, rig.Hub.Metrics.Counter_("sm_account_logins_total"), "no login was carried out");
            }
        }

        [Test]
        public void InMaintenance_APlayerCanLogIn_ButIsToldTheServerIsNotTakingPlayers_AndNoGrantIsLeftBehind()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent node = rig.Node("city-1");
                Player p = rig.Connect(node);
                PlayTheCityGame(p);
                RegisterAndCreate(p);
                rig.Hub.Core.Registry.SetMaintenance(true);
                Assert.IsTrue(p.Client.EnterWorld(p.Client.Characters[0].Id));
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.LoggedIn && p.Client.Message.Length > 0, 8000), "no refusal reached the player: " + p.Client.Phase);
                Assert.AreNotEqual(ClientPhase.InWorld, p.Client.Phase);
                Assert.IsNull(rig.Hub.RawDb.GetCharacter(p.Client.Characters[0].Id).Lease, "a lease was given in maintenance");
                Assert.IsFalse(p.Events.Any(e => e.Kind == LinkGatewayKind.EnterWorld), "the node was told to enter a player in maintenance");

                rig.Hub.Core.Registry.SetMaintenance(false);
                p.Until(() => false, 1_100); // one enter per second on a connection
                Assert.IsTrue(p.Client.EnterWorld(p.Client.Characters[0].Id));
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.InWorld, 8000), "the player could not enter after maintenance ended: " + Describe(p) + "\nlog:\n" + rig.Hub.Log.All() + "\nmetrics:\n" + string.Join("\n", rig.Hub.Metrics.Dump().Split('\n').Where(l => !l.EndsWith(" = 0/0"))) + "\nnode dropped=" + p.Agent.Gateway.Dropped);
            }
        }

        [Test]
        public void ARememberedDevice_ResumesThroughTheNode_WithoutTheNodeEverSeeingTheToken_AndTheTokenRotates()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent node = rig.Node("city-1");
                var store = new MemoryResumeTokenStore();
                Player first = rig.Connect(node, "10.0.0.7");
                first.Client.TokenStore = store;
                Assert.IsTrue(first.Until(() => first.Client.Phase == ClientPhase.Secure), Describe(first));
                Assert.IsTrue(first.Client.Register(AccountName, Password, "", true));
                Assert.IsTrue(first.Until(() => first.Client.Phase == ClientPhase.LoggedIn, 8000), Describe(first));
                byte[] token1 = store.Load(first.Client.ServerFingerprint);
                Assert.IsNotNull(token1, "no device token was stored");
                token1 = (byte[])token1.Clone();
                foreach (byte[] f in first.Frames())
                    Assert.IsFalse(Contains(f, token1), "the device token crossed the node in the clear");
                first.Client.Logout(false); // leave the device remembered

                // the same device, a new connection (the token is bound to its network: same /24): it logs in without a password
                Player second = rig.Connect(node, "10.0.0.7");
                second.Client.TokenStore = store;
                Assert.IsTrue(second.Until(() => second.Client.Phase == ClientPhase.Secure && second.Client.ResumeSupported), Describe(second));
                Assert.IsTrue(second.Client.TryAutoResume(), "nothing to resume with");
                Assert.IsTrue(second.Until(() => second.Client.Phase == ClientPhase.LoggedIn, 8000), "the device was not recognised: " + Describe(second));
                Assert.AreEqual(1, second.Events.Count(e => e.Kind == LinkGatewayKind.Authenticated));
                byte[] token2 = store.Load(second.Client.ServerFingerprint);
                Assert.IsNotNull(token2);
                CollectionAssert.AreNotEqual(token1, token2, "a resume token is replaced every time it is used");
                foreach (byte[] f in second.Frames())
                    Assert.IsFalse(Contains(f, token1) || Contains(f, token2), "a device token crossed the node in the clear");

                // the legitimate device uses its session (any request: this is how the server learns that the client HOLDS the new token, and retires the old one for good)
                ConfirmWithARequest(second);

                // a replay of the OLD token (a copy somebody kept) is refused and revokes the chain: the password is asked for again
                Player thief = rig.Connect(node, "10.0.0.7");
                var stolen = new MemoryResumeTokenStore();
                Assert.IsTrue(thief.Until(() => thief.Client.Phase == ClientPhase.Secure && thief.Client.ResumeSupported), Describe(thief));
                stolen.Save(thief.Client.ServerFingerprint, token1);
                thief.Client.TokenStore = stolen;
                Assert.IsTrue(thief.Client.TryAutoResume());
                Assert.IsTrue(thief.Until(() => !thief.Client.Busy, 8000), Describe(thief));
                Assert.AreNotEqual(ClientPhase.LoggedIn, thief.Client.Phase, "a replayed token logged somebody in");
                Assert.AreEqual(1, rig.Hub.Metrics.Counter_("sm_account_resume_replays_total"), "the replay was not recognised as one");
            }
        }

        /// <summary>The device's first request after a resume (the character list): the server then retires the token it replaced.</summary>
        private static void ConfirmWithARequest(Player p)
        {
            p.Until(() => false, 600); // the list request has its own minimum interval after the login
            Assert.IsTrue(p.Client.RefreshCharacters());
            Assert.IsTrue(p.Until(() => !p.Client.Busy, 5000), "the character list was not answered: " + Describe(p));
            p.Until(() => false, 300); // the confirmation runs on the server's work queue after that request
        }

        [Test]
        public void AnEarlyRetry_IsToldToWait_AndTheClientIsNotLeftWaitingForEver()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent node = rig.Node("city-1");
                Player p = rig.Connect(node);
                PlayTheCityGame(p);
                RegisterAndCreate(p);
                rig.Hub.Core.Registry.SetMaintenance(true);
                Assert.IsTrue(p.Client.EnterWorld(p.Client.Characters[0].Id));
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.LoggedIn && p.Client.Message.Length > 0, 8000), "no refusal reached the player: " + Describe(p));
                // the player clicks again at once ("try again in a moment"): inside the server's interval, so it is not carried out, but the answer comes
                Assert.IsTrue(p.Client.EnterWorld(p.Client.Characters[0].Id));
                Assert.IsTrue(p.Until(() => !p.Client.Busy, 5000), "the client was left waiting for an answer that never comes: " + Describe(p));
                Assert.AreEqual(ClientPhase.LoggedIn, p.Client.Phase, "an enter that was not carried out must not leave the client 'entering'");
                StringAssert.Contains("wait", p.Client.Message);
                Assert.IsFalse(p.Events.Any(e => e.Kind == LinkGatewayKind.EnterWorld), "an early enter must not reach the node");
            }
        }

        [Test]
        public void APasswordTypedIntoTheNameField_IsNeverWrittenToTheHubsLog()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent node = rig.Node("city-1");
                Player p = rig.Connect(node);
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.Secure));
                const string typedPassword = "Hunter2.Hunter2-secret";   // a valid account-name text: players do type the password into the name field
                Assert.IsTrue(p.Client.Login(typedPassword, "another-secret-1234"));
                Assert.IsTrue(p.Until(() => !p.Client.Busy && p.Client.Message.Length > 0, 8000), "no answer: " + Describe(p));
                Assert.IsFalse(rig.Hub.Log.Contains(typedPassword), "a password typed into the name field was written to the hub's log:\n" + rig.Hub.Log.All());
                Assert.IsFalse(rig.Hub.Log.Contains("another-secret-1234"));
                foreach (byte[] f in p.Frames())
                    Assert.IsFalse(Contains(f, Encoding.UTF8.GetBytes(typedPassword)), "it crossed the node in the clear");
            }
        }

        [Test]
        public void ANodeThatMakesUpAddresses_IsStoppedByItsOwnHandshakeBudget_AndAnotherNodeIsNotAffected()
        {
            // a node claims a different address for every connection, so no per-address budget ever applies to it: the NODE's own budget is the backstop (a PLACEHOLDER figure here: two per second, a burst of four)
            using (var rig = Rig.Start(options: o => o.TuneConfig = c => c.Limits.HandshakesPerSecondPerNode = 2))
            {
                NodeAgent liar = rig.Node("city-1", NodeRole.City, 1);
                NodeAgent honest = rig.Node("city-2", NodeRole.City, 2);
                var players = new List<Player>();
                for (int i = 0; i < 12; i++)
                    players.Add(rig.Connect(liar, "10.9." + i + ".1"));
                Func<bool> pumpAll = () =>
                {
                    liar.Pump();
                    foreach (Player p in players)
                        p.Client.Tick();
                    return rig.Hub.Metrics.Counter_("sm_account_hello_total{result=\"busy_upstream\"}") >= 1;
                };
                Assert.IsTrue(Wait.Until(pumpAll, 8000, 3), "the node's budget never refused a hello:\n" + rig.Hub.Metrics.Dump());
                Wait.Until(() =>
                {
                    pumpAll();
                    return false;
                }, 300, 3);
                double accepted = rig.Hub.Metrics.Counter_("sm_account_hello_total{result=\"accepted\"}");
                Assert.LessOrEqual(accepted, 6, "a burst of four plus what refilled while the test ran: never one handshake per made-up address (accepted " + accepted + ")");
                Assert.GreaterOrEqual(accepted, 3);

                // another node has a budget of its own
                Player fine = rig.Connect(honest, "10.8.0.1");
                Assert.IsTrue(fine.Until(() => fine.Client.Phase == ClientPhase.Secure), "an honest node was refused because of another node's behaviour: " + Describe(fine));
            }
        }

        [Test]
        public void WhenTheNodesLinkEnds_ItsClientsAreForgotten_AndTheFrontHoldsNothingForThem()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent node = rig.Node("city-1");
                Player p = rig.Connect(node);
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.Secure));
                Assert.IsTrue(Wait.Until(() => rig.Front.ClientCount == 1), "the front did not track the client");
                node.Dispose();
                Assert.IsTrue(Wait.Until(() => rig.Front.ClientCount == 0, 8000), "the front kept a connection of a node whose link ended");
                Assert.AreEqual(0, rig.Hub.Core.Grants.Outstanding, "a grant outlived its link");
            }
        }

        [Test]
        public void ADifferentNode_GivesTheSameAccountAnotherPseudonym()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent a = rig.Node("city-1", NodeRole.City, 1);
                NodeAgent b = rig.Node("city-2", NodeRole.City, 2);
                Player pa = rig.Connect(a);
                RegisterAndCreate(pa);
                string pseudonymA = pa.Events.First(e => e.Kind == LinkGatewayKind.Authenticated).Pseudonym;
                pa.Client.Logout(false);

                Player pb = rig.Connect(b, "10.0.0.9");
                Assert.IsTrue(pb.Until(() => pb.Client.Phase == ClientPhase.Secure));
                Assert.IsTrue(pb.Client.Login(AccountName, Password));
                Assert.IsTrue(pb.Until(() => pb.Client.Phase == ClientPhase.LoggedIn, 8000), pb.Client.Message);
                string pseudonymB = pb.Events.First(e => e.Kind == LinkGatewayKind.Authenticated).Pseudonym;
                Assert.AreNotEqual(pseudonymA, pseudonymB, "two nodes must not be able to tell that they serve the same account");
            }
        }

        [Test]
        public void AFrameForAConnectionTheFrontNeverOpened_IsIgnored_AndDoesNotBreakTheFront()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent node = rig.Node("city-1");
                NodeSession session = rig.Hub.Session("city-1");
                rig.Front.ClientFrame(session, 987654, new byte[] { 1, 2, 3 });
                rig.Front.ClientViolation(session, 987654, "x", 1);
                rig.Front.ClientClosed(session, 987654);
                rig.Front.EnterResult(session, 987654, LinkEnterReason.Ok);
                rig.Front.WorldLeft(session, 987654);
                Assert.AreEqual(0, rig.Front.ClientCount);
                Player p = rig.Connect(node);
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.Secure), "the front stopped working after stray calls");
            }
        }

        [Test]
        public void ANodeCannotTouchTheConnectionsOfAnotherNode_NeitherCloseThemNorStrikeThemNorAnswerTheirEnter()
        {
            using (var rig = Rig.Start())
            {
                NodeAgent a = rig.Node("city-1", NodeRole.City, 1);
                NodeAgent b = rig.Node("city-2", NodeRole.City, 2);
                Player p = rig.Connect(a);
                PlayTheCityGame(p);
                RegisterAndCreate(p);
                NodeSession other = rig.Hub.Session("city-2");
                // the hostile node knows the key of a connection of the other node (keys are small numbers): everything it sends about it is ignored
                rig.Front.ClientViolation(other, p.WireKey, "x", 1000);
                rig.Front.ClientClosed(other, p.WireKey);
                rig.Front.ClientFrame(other, p.WireKey, new byte[] { 1, 2, 3, 4 });
                rig.Front.EnterResult(other, p.WireKey, LinkEnterReason.Ok);
                rig.Front.WorldLeft(other, p.WireKey);
                Assert.AreEqual(1, rig.Front.ClientCount, "the connection is still the first node's");
                Assert.IsTrue(p.Client.Phase == ClientPhase.LoggedIn, "the player was disturbed: " + Describe(p));
                // and the player's own node still gets through
                p.Until(() => false, 1_100);
                Assert.IsTrue(p.Client.EnterWorld(p.Client.Characters[0].Id));
                Assert.IsTrue(p.Until(() => p.Client.Phase == ClientPhase.InWorld, 8000), "the player could not enter: " + Describe(p));
            }
        }

        [Test]
        public void TheFront_RefusesToBuildWithADevLogin()
        {
            using (var rig = Rig.Start())
            {
                var settings = new AccountSettings { AllowDevLoginForAll = true };
                Assert.Throws<HubStartException>(() => new HubAccountFront(rig.Hub.Core.Context, rig.Accounts, rig.Hub.Identity, settings));
            }
        }
    }
}
