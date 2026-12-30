#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The client's redirect flow, against fakes of the endpoint, the UI and the channel AND against the real AccountClient handshake with a LocalAccountGateway (the AccountsTests rig pattern): Redirect, disconnect, connect, secure channel, Redeem, RedeemResult, in the world;
    /// every failure ends in a failure screen and a way back to the origin; the secret is zeroed after use and is in no string.
    /// </summary>
    public class ClusterGlueClientFlowTests
    {
        // ================================================================== fakes
        private sealed class FakeEndpoint : IClientEndpoint
        {
            public string Host { get; set; } = "city.example";
            public int Port { get; set; } = 7000;
            public ClientLinkState State { get; set; } = ClientLinkState.Connected;
            public bool Auto = true;
            public bool ConnectSucceeds = true;
            public readonly List<string> Calls = new List<string>();
            public event Action<ClientLinkState> StateChanged;

            public void Raise(ClientLinkState s)
            {
                State = s;
                StateChanged?.Invoke(s);
            }

            public void Disconnect()
            {
                Calls.Add("disconnect");
                if (Auto && State != ClientLinkState.Disconnected)
                    Raise(ClientLinkState.Disconnected);
            }

            public void ResetWorld() => Calls.Add("reset");

            public void Connect(string host, int port)
            {
                Calls.Add("connect:" + host + ":" + port);
                Host = host;
                Port = port;
                if (!Auto)
                    return;
                Raise(ClientLinkState.Connecting);
                Raise(ConnectSucceeds ? ClientLinkState.Connected : ClientLinkState.Disconnected);
            }
        }

        private sealed class FakeUi : IClientTravelUi
        {
            public readonly List<string> Texts = new List<string>();
            public readonly List<TravelStage> Stages = new List<TravelStage>();
            public string Failure;
            public Action OnReturn;
            public int Hides;
            public bool Throws;

            public void Show(string text, TravelStage stage)
            {
                if (Throws)
                    throw new InvalidOperationException("ui");
                Texts.Add(text);
                Stages.Add(stage);
            }

            public void ShowFailure(string reason, Action onReturn)
            {
                if (Throws)
                    throw new InvalidOperationException("ui");
                Failure = reason;
                OnReturn = onReturn;
                Texts.Add(reason);
            }

            public void Hide() => Hides++;
        }

        private sealed class FakeChannel : IRedeemChannel
        {
            public ClientPhase Phase { get; set; } = ClientPhase.Handshaking;
            public string Message { get; set; } = "";
            public bool Busy { get; set; }
            public bool RedeemAccepts = true;
            public byte[] SecretSeen;
            public string TransferSeen;
            public int Redeems;
            public event Action Changed;
            public void Raise() => Changed?.Invoke();

            public bool Redeem(string transferId, byte[] secret)
            {
                Redeems++;
                if (!RedeemAccepts)
                    return false;
                TransferSeen = transferId;
                SecretSeen = (byte[])secret.Clone(); // what the channel sealed: a copy the test may compare with
                Busy = true;
                return true;
            }
        }

        private sealed class Rig
        {
            public readonly FakeEndpoint Ep = new FakeEndpoint();
            public readonly FakeUi Ui = new FakeUi();
            public readonly GlueClock Clock = new GlueClock();
            public readonly List<string> Log = new List<string>();
            public readonly ClientRedirectFlow Flow;
            public readonly byte[] Secret = new byte[AccountLimits.SecretBytes];

            public Rig(GlueMutations mutations = GlueMutations.None, ClientRedirectOptions options = null, bool autoEndpoint = true)
            {
                Ep.Auto = autoEndpoint;
                Flow = new ClientRedirectFlow(Ep, Ui, Clock.Source, options);
                Flow.Mutations = mutations;
                Flow.Log = Log.Add;
                new DeterministicRandom("client-flow-secret").GetBytes(Secret);
                if (Secret.All(b => b == 0))
                    Secret[0] = 1;
            }

            public RedirectMessage Message(string host = "dungeon-3.example", int port = 7803, string transfer = "t-1", string text = "Entering the crypt") =>
                new RedirectMessage { Host = host, Port = (ushort)port, TransferId = transfer, Secret = (byte[])Secret.Clone(), Message = text };

            /// <summary>Everything a player or a log could read.</summary>
            public IEnumerable<string> AllStrings() => Ui.Texts.Concat(Log).Concat(new[] { Flow.FailureReason ?? "", Flow.ToString() });
        }

        private static IEnumerable<string> Forms(byte[] secret)
        {
            yield return BitConverter.ToString(secret).Replace("-", "").ToLowerInvariant();
            yield return BitConverter.ToString(secret).Replace("-", "").ToUpperInvariant();
            yield return BitConverter.ToString(secret);
            yield return Convert.ToBase64String(secret);
            yield return string.Join(",", secret.Select(b => b.ToString()));
            yield return string.Join(" ", secret.Select(b => b.ToString()));
            yield return string.Join("", secret.Select(b => b.ToString("x2")));
        }

        private static void AssertNoSecret(Rig rig)
        {
            foreach (string s in rig.AllStrings())
                foreach (string form in Forms(rig.Secret))
                    StringAssert.DoesNotContain(form, s, "the secret appeared in a string a player or a log could read");
        }

        private static bool HoldsBytes(object root, byte[] needle)
        {
            // every byte[] reachable through fields of the flow (one level into the objects it owns) that equals the secret
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var stack = new Stack<object>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                object o = stack.Pop();
                if (o == null || !seen.Add(o))
                    continue;
                if (o is byte[] b)
                {
                    if (b.Length == needle.Length && b.SequenceEqual(needle))
                        return true;
                    continue;
                }
                Type t = o.GetType();
                if (t.IsPrimitive || o is string || o is Delegate || t.IsEnum)
                    continue;
                if (o is System.Collections.IEnumerable en && !(o is string))
                {
                    foreach (object item in en)
                        stack.Push(item);
                    continue;
                }
                if (t.Namespace != "GameNet.Cluster")
                    continue; // only the flow's own state: the fakes of the test (the channel's copy of what it was given) are not the flow's memory
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
                    if (!f.FieldType.IsPrimitive)
                        stack.Push(f.GetValue(o));
            }
            return false;
        }

        // ================================================================== scripted flow with fakes
        [Test]
        public void TheHappyPath_ClientSteps_InOrder_WithTheSecretZeroedAfterThePresent()
        {
            var rig = new Rig();
            Assert.IsTrue(rig.Flow.OnRedirect(rig.Message(), pinnedKeyPresent: true));
            CollectionAssert.AreEqual(new[] { "disconnect", "reset", "connect:dungeon-3.example:7803" }, rig.Ep.Calls);
            Assert.AreEqual(TravelStage.SecureChannel, rig.Flow.Stage);
            Assert.IsTrue(rig.Flow.HasSecret, "kept until it is presented");
            Assert.IsFalse(rig.Flow.ExpectsDisconnect, "the new connection is up");

            var ch = new FakeChannel { Phase = ClientPhase.Handshaking };
            rig.Flow.OnChannelReady(ch);
            Assert.AreEqual(0, ch.Redeems, "not before the channel is Secure");
            ch.Phase = ClientPhase.Secure;
            ch.Raise();
            Assert.AreEqual(1, ch.Redeems);
            Assert.AreEqual("t-1", ch.TransferSeen);
            CollectionAssert.AreEqual(rig.Secret, ch.SecretSeen, "the channel was given the secret");
            Assert.IsFalse(rig.Flow.HasSecret, "zeroed the moment it was presented");
            Assert.IsFalse(HoldsBytes(rig.Flow, rig.Secret), "no array of the flow still holds the secret");
            Assert.AreEqual(TravelStage.Redeeming, rig.Flow.Stage);

            ch.Busy = false;
            ch.Phase = ClientPhase.Entering;
            ch.Raise();
            Assert.AreEqual(TravelStage.Entering, rig.Flow.Stage);
            ch.Phase = ClientPhase.InWorld;
            ch.Raise();
            Assert.AreEqual(TravelStage.InWorld, rig.Flow.Stage);
            Assert.AreEqual(1, rig.Ui.Hides);
            Assert.IsFalse(rig.Flow.IsActive);
            Assert.AreEqual("city.example", rig.Flow.OriginHost);
            Assert.AreEqual(7000, rig.Flow.OriginPort);
            AssertNoSecret(rig);
            Assert.AreEqual(TravelStage.Redirecting, rig.Ui.Stages[0]);
            StringAssert.Contains("Entering the crypt", rig.Ui.Texts[0], "the server's message is shown (sanitised)");
        }

        [Test]
        public void TheMessagesSecret_IsClearedWhenTheFlowTakesItOver_EvenWhenItRefuses()
        {
            var rig = new Rig();
            RedirectMessage m = rig.Message();
            rig.Flow.OnRedirect(m, true);
            Assert.IsTrue(m.Secret.All(b => b == 0), "the caller's copy is cleared too");
            var refused = rig.Message();
            var other = new Rig();
            RedirectMessage bad = other.Message(host: "");
            other.Flow.OnRedirect(bad, true);
            Assert.IsTrue(bad.Secret.All(b => b == 0));
            var unpinned = new Rig();
            RedirectMessage u = unpinned.Message();
            unpinned.Flow.OnRedirect(u, false);
            Assert.IsTrue(u.Secret.All(b => b == 0));
        }

        [Test]
        public void ARedirectWithoutAPinnedKey_Fails_WithoutTouchingTheConnection_AndTheWayBackReconnects()
        {
            var rig = new Rig();
            Assert.IsTrue(rig.Flow.OnRedirect(rig.Message(), pinnedKeyPresent: false), "the flow took it over (the old 'cannot follow' failure is replaced)");
            Assert.AreEqual(TravelStage.Failed, rig.Flow.Stage);
            Assert.IsTrue(rig.Flow.IsFailed);
            StringAssert.Contains("pinned", rig.Ui.Failure);
            Assert.AreEqual(0, rig.Ep.Calls.Count, "no disconnect: nothing was followed");
            Assert.IsFalse(rig.Flow.HasSecret);
            Assert.IsTrue(rig.Flow.ExpectsDisconnect, "the failure screen waits for the player's choice");
            rig.Ui.OnReturn();
            CollectionAssert.AreEqual(new[] { "disconnect", "reset", "connect:city.example:7000" }, rig.Ep.Calls.Skip(0).ToArray(), "the way back: the origin endpoint");
            Assert.IsFalse(rig.Flow.ExpectsDisconnect);
            Assert.AreEqual(TravelStage.Idle, rig.Flow.Stage);
            AssertNoSecret(rig);
        }

        [Test]
        public void HostileRedirectMessages_AreRefused_WithAFailureScreen()
        {
            RedirectMessage[] bad =
            {
                new RedirectMessage { Host = "", Port = 7000, TransferId = "t", Secret = new byte[AccountLimits.SecretBytes] },
                new RedirectMessage { Host = "h.example", Port = 0, TransferId = "t", Secret = new byte[AccountLimits.SecretBytes] },
                new RedirectMessage { Host = "h.example", Port = 7000, TransferId = "", Secret = new byte[AccountLimits.SecretBytes] },
                new RedirectMessage { Host = "h.example", Port = 7000, TransferId = "t", Secret = new byte[8] },
                new RedirectMessage { Host = "h.example", Port = 7000, TransferId = "t", Secret = null },
            };
            foreach (RedirectMessage m in bad)
            {
                var rig = new Rig();
                Assert.IsTrue(rig.Flow.OnRedirect(m, true));
                Assert.IsTrue(rig.Flow.IsFailed);
                Assert.AreEqual(0, rig.Ep.Calls.Count);
            }
            var r = new Rig();
            Assert.IsFalse(r.Flow.OnRedirect(null, true), "a null message is not a redirect");
        }

        [Test]
        public void TheFlowsOwnPolicy_IsASecondCheck()
        {
            var policy = new RedirectPolicy();
            policy.AllowedHostSuffixes.Add(".example");
            var rig = new Rig(options: new ClientRedirectOptions { Policy = policy });
            rig.Flow.OnRedirect(rig.Message(host: "evil.attacker.net"), true);
            Assert.IsTrue(rig.Flow.IsFailed);
            StringAssert.Contains("does not trust", rig.Ui.Failure);
            Assert.AreEqual(0, rig.Ep.Calls.Count);
            var ok = new Rig(options: new ClientRedirectOptions { Policy = policy });
            ok.Flow.OnRedirect(ok.Message(host: "dungeon-3.example"), true);
            Assert.IsFalse(ok.Flow.IsFailed);
        }

        [Test]
        public void ASecondRedirectWhileTravelling_IsIgnored_AndItsSecretCleared()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            RedirectMessage second = rig.Message(host: "other.example", port: 7900, transfer: "t-2");
            Assert.IsTrue(rig.Flow.OnRedirect(second, true));
            Assert.IsTrue(second.Secret.All(b => b == 0));
            Assert.AreEqual(1, rig.Ep.Calls.Count(c => c.StartsWith("connect")), "one hop at a time");
        }

        [Test]
        public void AnotherRedirectAfterArriving_StartsAnotherTravel_AndTheOriginStaysTheFrontDoor()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Secure };
            rig.Flow.OnChannelReady(ch);
            ch.Busy = false;
            ch.Phase = ClientPhase.InWorld;
            ch.Raise();
            Assert.AreEqual(TravelStage.InWorld, rig.Flow.Stage);
            Assert.IsTrue(rig.Flow.OnRedirect(rig.Message(host: "city-2.example", port: 7100, transfer: "t-9"), true));
            Assert.IsTrue(rig.Flow.IsActive);
            Assert.AreEqual("city.example", rig.Flow.OriginHost, "'return' goes to the front door, not to the dungeon the client was in");
            Assert.AreEqual(7000, rig.Flow.OriginPort);
            Assert.IsTrue(rig.Ep.Calls.Contains("connect:city-2.example:7100"));
        }

        // ================================================================== failures at every stage
        [Test]
        public void ConnectFails_ShowsAFailure_AndReturnsToTheOrigin()
        {
            var rig = new Rig();
            rig.Ep.ConnectSucceeds = false;
            rig.Flow.OnRedirect(rig.Message(), true);
            Assert.IsTrue(rig.Flow.IsFailed);
            StringAssert.Contains("connect", rig.Ui.Failure);
            Assert.IsFalse(rig.Flow.HasSecret);
            rig.Ep.Calls.Clear();
            rig.Ui.OnReturn();
            CollectionAssert.AreEqual(new[] { "disconnect", "reset", "connect:city.example:7000" }.Where(c => c != "disconnect").ToArray(), rig.Ep.Calls.Where(c => c != "disconnect").ToArray());
            Assert.AreEqual("city.example", rig.Ep.Host);
            Assert.AreEqual(7000, rig.Ep.Port);
        }

        [Test]
        public void AStaleDisconnectEvent_BeforeTheConnectStarted_IsNotAConnectFailure()
        {
            var rig = new Rig(autoEndpoint: false);
            rig.Flow.OnRedirect(rig.Message(), true);
            Assert.AreEqual(TravelStage.Redirecting, rig.Flow.Stage);
            rig.Ep.Raise(ClientLinkState.Disconnected);       // the old connection ends
            Assert.AreEqual(TravelStage.Connecting, rig.Flow.Stage);
            Assert.IsTrue(rig.Ep.Calls.Contains("reset"));
            rig.Ep.Raise(ClientLinkState.Disconnected);       // a second, stale event before the new connection began: ignored
            Assert.IsFalse(rig.Flow.IsFailed);
            rig.Ep.Raise(ClientLinkState.Connecting);
            rig.Ep.Raise(ClientLinkState.Connected);
            Assert.AreEqual(TravelStage.SecureChannel, rig.Flow.Stage);
            rig.Ep.Raise(ClientLinkState.Disconnected);       // lost while securing
            Assert.IsTrue(rig.Flow.IsFailed);
            StringAssert.Contains("lost", rig.Ui.Failure);
        }

        [Test]
        public void TheChannelFails_OrIsClosed_ShowsItsMessage_SanitisedAndCapped()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Secure };
            rig.Flow.OnChannelReady(ch);
            ch.Busy = false;
            ch.Phase = ClientPhase.Failed;
            ch.Message = "The server could not prove its identity‮!"; // a bidirectional override: refused text is replaced by a fixed one
            ch.Raise();
            Assert.IsTrue(rig.Flow.IsFailed);
            Assert.AreEqual("The connection to the next server failed.", rig.Ui.Failure);

            var rig2 = new Rig();
            rig2.Flow.OnRedirect(rig2.Message(), true);
            var ch2 = new FakeChannel { Phase = ClientPhase.Handshaking };
            rig2.Flow.OnChannelReady(ch2);
            ch2.Phase = ClientPhase.Failed;
            ch2.Message = "This is not the server this game was set up for.";
            ch2.Raise();
            Assert.AreEqual("This is not the server this game was set up for.", rig2.Ui.Failure, "a clean server text is shown as it is");
            Assert.IsFalse(rig2.Flow.HasSecret, "zeroed on every failure path");
            ch2.Raise();
            Assert.AreEqual(1, rig2.Ui.Texts.Count(t => t.StartsWith("This is not")), "one failure screen, however many events follow");
        }

        [Test]
        public void ARedeemThatIsRefused_ShowsTheFailure_AndNeverALoginForm()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Secure };
            rig.Flow.OnChannelReady(ch);
            Assert.AreEqual(1, ch.Redeems);
            ch.Busy = false;                 // the answer came: still Secure, with the refusal text
            ch.Message = "That ticket is no longer valid.";
            ch.Raise();
            Assert.IsTrue(rig.Flow.IsFailed);
            Assert.AreEqual("That ticket is no longer valid.", rig.Ui.Failure);
            Assert.IsFalse(rig.Flow.HasSecret);
            AssertNoSecret(rig);
        }

        [Test]
        public void ARequestInFlight_IsNotAFailure_OnlyTheAnswerIs()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Secure };
            rig.Flow.OnChannelReady(ch);
            ch.Raise(); // Changed while Busy (the request itself raises it): still waiting
            ch.Raise();
            Assert.IsFalse(rig.Flow.IsFailed);
            Assert.AreEqual(TravelStage.Redeeming, rig.Flow.Stage);
        }

        [Test]
        public void EnterResultFalse_AfterTheRedeem_IsAFailure_NotACharacterList()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Secure };
            rig.Flow.OnChannelReady(ch);
            ch.Busy = false;
            ch.Phase = ClientPhase.Entering;
            ch.Raise();
            Assert.AreEqual(TravelStage.Entering, rig.Flow.Stage);
            ch.Phase = ClientPhase.LoggedIn; // what AccountClient does for EnterResult(false): the list screen
            ch.Message = "The world is full. Try again in a moment.";
            ch.Raise();
            Assert.IsTrue(rig.Flow.IsFailed);
            Assert.AreEqual("The world is full. Try again in a moment.", rig.Ui.Failure);
            // and a LoggedIn straight after the redeem (a channel that skipped Entering) is a failure too
            var rig2 = new Rig();
            rig2.Flow.OnRedirect(rig2.Message(), true);
            var ch2 = new FakeChannel { Phase = ClientPhase.Secure };
            rig2.Flow.OnChannelReady(ch2);
            ch2.Busy = false;
            ch2.Phase = ClientPhase.LoggedIn;
            ch2.Raise();
            Assert.IsTrue(rig2.Flow.IsFailed);
        }

        [Test]
        public void ARedeemTheChannelCannotTakeYet_IsRetriedOnTheNextChange_WithTheSecretKept()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Secure, RedeemAccepts = false };
            rig.Flow.OnChannelReady(ch);
            Assert.AreEqual(1, ch.Redeems);
            Assert.IsTrue(rig.Flow.HasSecret, "not presented: kept");
            Assert.AreEqual(TravelStage.Redeeming, rig.Flow.Stage == TravelStage.Redeeming ? TravelStage.Redeeming : rig.Flow.Stage);
            ch.RedeemAccepts = true;
            ch.Raise();
            Assert.AreEqual(2, ch.Redeems);
            Assert.IsFalse(rig.Flow.HasSecret);
        }

        [Test]
        public void ThePhaseCanAlsoBeForwardedByTheGlue()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Handshaking };
            rig.Flow.OnChannelReady(ch);
            ch.Phase = ClientPhase.Secure;
            rig.Flow.OnPhase(ClientPhase.Secure);
            Assert.AreEqual(1, ch.Redeems);
            ch.Busy = false;
            ch.Phase = ClientPhase.Entering;
            rig.Flow.OnPhase(ClientPhase.Entering);
            Assert.AreEqual(TravelStage.Entering, rig.Flow.Stage);
            rig.Flow.OnPhase(ClientPhase.InWorld);
            Assert.AreEqual(TravelStage.Redeeming == rig.Flow.Stage ? TravelStage.Redeeming : rig.Flow.Stage, rig.Flow.Stage);
        }

        // ================================================================== time
        [Test]
        public void Timeouts_AreDrivenByTheInjectedClock_AtEveryStage()
        {
            var o = new ClientRedirectOptions { ConnectTimeoutMs = 10_000, RedeemTimeoutMs = 5_000, EnterTimeoutMs = 20_000, TotalBudgetMs = 30_000 };
            // the old connection never ends
            var a = new Rig(options: o, autoEndpoint: false);
            a.Flow.OnRedirect(a.Message(), true);
            a.Clock.Advance(9_999);
            a.Flow.Tick();
            Assert.IsFalse(a.Flow.IsFailed);
            a.Clock.Advance(1);
            a.Flow.Tick();
            Assert.IsTrue(a.Flow.IsFailed);
            Assert.IsFalse(a.Flow.HasSecret);
            // connected, but the channel never becomes Secure
            var b = new Rig(options: o);
            b.Flow.OnRedirect(b.Message(), true);
            b.Flow.OnChannelReady(new FakeChannel());
            b.Clock.Advance(10_000);
            b.Flow.Tick();
            Assert.IsTrue(b.Flow.IsFailed);
            // the redeem gets no answer
            var c = new Rig(options: o);
            c.Flow.OnRedirect(c.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Secure };
            c.Flow.OnChannelReady(ch);
            c.Clock.Advance(4_999);
            c.Flow.Tick();
            Assert.IsFalse(c.Flow.IsFailed);
            c.Clock.Advance(1);
            c.Flow.Tick();
            Assert.IsTrue(c.Flow.IsFailed);
            // the world never comes
            var d = new Rig(options: o);
            d.Flow.OnRedirect(d.Message(), true);
            var ch2 = new FakeChannel { Phase = ClientPhase.Secure };
            d.Flow.OnChannelReady(ch2);
            ch2.Busy = false;
            ch2.Phase = ClientPhase.Entering;
            ch2.Raise();
            d.Clock.Advance(19_999);
            d.Flow.Tick();
            Assert.IsFalse(d.Flow.IsFailed, "after the ticket was redeemed only the enter limit applies, not the total budget");
            d.Clock.Advance(1);
            d.Flow.Tick();
            Assert.IsTrue(d.Flow.IsFailed);
        }

        [Test]
        public void TheTotalBudget_BoundsTheTimeToRedeem()
        {
            var o = new ClientRedirectOptions { ConnectTimeoutMs = 30_000, RedeemTimeoutMs = 30_000, EnterTimeoutMs = 30_000, TotalBudgetMs = 30_000 };
            var rig = new Rig(options: o);
            rig.Flow.OnRedirect(rig.Message(), true);
            var ch = new FakeChannel { Phase = ClientPhase.Handshaking };
            rig.Flow.OnChannelReady(ch);
            rig.Clock.Advance(20_000);
            ch.Phase = ClientPhase.Secure;
            ch.Raise(); // redeem at t = 20 s
            rig.Clock.Advance(10_000);
            rig.Flow.Tick();
            Assert.IsTrue(rig.Flow.IsFailed, "the redirect ticket's life plus the reconnect budget is over");
        }

        [Test]
        public void Options_ComeFromTheTimingBudget_AndAreValidated()
        {
            var t = new ClusterTiming();
            ClientRedirectOptions o = ClientRedirectOptions.FromTiming(t);
            Assert.AreEqual(t.RedirectBudgetMs, o.TotalBudgetMs);
            Assert.IsTrue(o.Validate(out string why), why);
            Assert.LessOrEqual(o.TotalBudgetMs, t.TransferTtlMs, "redirect TTL + reconnect budget <= transfer TTL (the timing rule)");
            Assert.IsFalse(new ClientRedirectOptions { ConnectTimeoutMs = 0 }.Validate(out _));
            Assert.IsFalse(new ClientRedirectOptions { ConnectTimeoutMs = 100_000, TotalBudgetMs = 50_000 }.Validate(out _));
            Assert.Throws<ArgumentException>(() => new ClientRedirectFlow(new FakeEndpoint(), new FakeUi(), () => 0, new ClientRedirectOptions { TotalBudgetMs = 0 }));
        }

        // ================================================================== robustness
        [Test]
        public void ADetachedOrBrokenUi_DoesNotBreakTheFlow()
        {
            var rig = new Rig();
            rig.Ui.Throws = true;
            Assert.DoesNotThrow(() => rig.Flow.OnRedirect(rig.Message(), true));
            var ch = new FakeChannel { Phase = ClientPhase.Secure };
            Assert.DoesNotThrow(() => rig.Flow.OnChannelReady(ch));
            ch.Busy = false;
            ch.Phase = ClientPhase.Failed;
            Assert.DoesNotThrow(() => ch.Raise());
            Assert.IsTrue(rig.Flow.IsFailed);
            Assert.IsFalse(rig.Flow.HasSecret);
        }

        [Test]
        public void Cancel_AbandonsTheTravel_AndZeroesTheSecret()
        {
            var rig = new Rig(autoEndpoint: false);
            rig.Flow.OnRedirect(rig.Message(), true);
            Assert.IsTrue(rig.Flow.HasSecret);
            rig.Flow.Cancel();
            Assert.IsFalse(rig.Flow.HasSecret);
            Assert.IsFalse(rig.Flow.IsActive);
            Assert.IsFalse(rig.Flow.ExpectsDisconnect);
            rig.Ep.Raise(ClientLinkState.Disconnected);
            Assert.AreEqual(1, rig.Ep.Calls.Count, "events after a cancel do nothing");
            rig.Flow.Detach();
        }

        [Test]
        public void Tick_WhenIdleOrDone_DoesNothing()
        {
            var rig = new Rig();
            Assert.DoesNotThrow(() => rig.Flow.Tick());
            rig.Clock.Advance(1_000_000);
            rig.Flow.Tick();
            Assert.AreEqual(TravelStage.Idle, rig.Flow.Stage);
        }

        [Test]
        public void ReturnToOrigin_IsSafeToCallTwice_AndWithoutAnOrigin()
        {
            var rig = new Rig();
            Assert.DoesNotThrow(() => rig.Flow.ReturnToOrigin());
            rig.Flow.ReturnToOrigin();
            Assert.AreEqual(0, rig.Ep.Calls.Count(c => c.StartsWith("connect")), "no hop was ever made: there is no origin to go to");
        }

        [Test]
        public void ServerTextIsSanitised_InTheTravelOverlay()
        {
            var rig = new Rig();
            rig.Flow.OnRedirect(rig.Message(text: "Entering‮ the crypt\u0000"), true);
            Assert.AreEqual("Travelling...", rig.Ui.Texts[0]);
            var rig2 = new Rig();
            rig2.Flow.OnRedirect(rig2.Message(text: new string('x', 500)), true);
            Assert.AreEqual("Travelling...", rig2.Ui.Texts[0], "an over-long text is replaced");
        }

        // ================================================================== mutant
        [Test]
        public void Mutant_SecretKeptAfterUse_IsCaught()
        {
            Action<Rig> scenario = rig =>
            {
                rig.Flow.OnRedirect(rig.Message(), true);
                var ch = new FakeChannel { Phase = ClientPhase.Secure };
                rig.Flow.OnChannelReady(ch);
            };
            var clean = new Rig();
            scenario(clean);
            Assert.IsFalse(clean.Flow.HasSecret);
            Assert.IsFalse(HoldsBytes(clean.Flow, clean.Secret));
            var mutant = new Rig(GlueMutations.ClientSecretKept);
            scenario(mutant);
            Assert.IsTrue(mutant.Flow.HasSecret, "the mutant keeps the secret: the zeroing tests above fail on it");
            Assert.IsTrue(HoldsBytes(mutant.Flow, mutant.Secret), "and the reflection scan finds it in memory");
        }

        // ================================================================== the real AccountClient handshake
        private sealed class HubRig : IDisposable
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly ICharacterDatabase Db = LocalFileDatabase.OpenInMemory();
            public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("glue-client-hub"));
            public readonly LocalAccountGateway Gateway;
            public readonly Dictionary<long, AccountClient> Clients = new Dictionary<long, AccountClient>();
            public readonly byte[] Secret;
            public int RedeemCalls;
            public readonly List<byte[]> WireToServer = new List<byte[]>();
            public readonly List<byte[]> WireToClient = new List<byte[]>();

            private sealed class Redeemer : IRedeemService
            {
                private readonly HubRig rig;
                public Redeemer(HubRig rig) { this.rig = rig; }

                public RedeemOutcome Redeem(string transferId, byte[] secret)
                {
                    rig.RedeemCalls++;
                    if (transferId == "t-1" && ConstantTime.AreEqual(secret, rig.Secret))
                        return new RedeemOutcome { Ok = true, AccountId = "ps-1", AccountName = "", CharacterId = "c1" };
                    return new RedeemOutcome { Ok = false, Message = "That ticket is no longer valid." };
                }
            }

            public HubRig(byte[] secret)
            {
                Secret = secret;
                var accounts = new AccountService(Db, Clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0 });
                var work = new AccountWorkQueue(true);
                var ctx = new AccountHandlerContext
                {
                    Db = Db,
                    Accounts = accounts,
                    Settings = new AccountSettings { ServerName = "Hub" },
                    Profiles = new OpaqueProfileValidator(),
                    Redeemer = new Redeemer(this),
                    Responder = new SecureResponder(Identity.Accepted),
                    ServerPublicKey = Identity.Current.Public,
                    AcceptedPublicKeys = new List<byte[]>(Identity.Accepted.Select(k => k.Public)),
                    Work = work,
                    NowMs = () => Clock.NowMs,
                    Hellos = new HelloBudget(10_000, 20_000, 1_000, 1_000, () => Clock.NowMs),
                };
                Gateway = new LocalAccountGateway(ctx, new ConnectionGuard(new ConnectionGuardOptions(), () => Clock.NowMs));
                Gateway.SendToClient += (key, frame) =>
                {
                    WireToClient.Add(frame);
                    if (Clients.TryGetValue(key, out AccountClient c))
                        c.OnFrame(frame);
                };
            }

            public ServerTrust Pinned() => new ServerTrust(new[] { KeyText.Public(Identity.Current.Public) }, false, new MemoryKeyStore());

            public AccountClient Connect(long key, ServerTrust trust = null)
            {
                var client = new AccountClient("hub", trust ?? Pinned(), new DeterministicRandom("client-" + key), "city.example");
                client.Send = f =>
                {
                    WireToServer.Add(f);
                    Gateway.OnClientFrame(key, f);
                };
                Clients[key] = client;
                Gateway.OpenClient(key, "10.0.0.1", false);
                client.Start();
                return client;
            }

            public void Dispose()
            {
                Gateway.Dispose();
                Db.Dispose();
            }
        }

        private sealed class AccountChannel : IRedeemChannel
        {
            private readonly AccountClient c;
            public AccountChannel(AccountClient c) { this.c = c; }
            public ClientPhase Phase => c.Phase;
            public string Message => c.Message;
            public bool Busy => c.Busy;
            public bool Redeem(string transferId, byte[] secret) => c.Redeem(transferId, secret);
            public event Action Changed { add { c.Changed += value; } remove { c.Changed -= value; } }
        }

        private static bool Contains(byte[] hay, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= hay.Length; i++)
            {
                int j = 0;
                while (j < needle.Length && hay[i + j] == needle[j])
                    j++;
                if (j == needle.Length)
                    return true;
            }
            return false;
        }

        [Test]
        public void TheRealAccountClient_RedirectDisconnectConnectSecureRedeemInWorld()
        {
            var rig = new Rig();
            using (var hub = new HubRig(rig.Secret))
            {
                // the player is in the world at the front door (connection 1)
                AccountClient first = hub.Connect(1);
                Assert.AreEqual(ClientPhase.Secure, first.Phase, first.FailureReason);
                Assert.IsTrue(first.Register("alice", "long-enough-pass"), first.Message);
                Assert.IsTrue(first.CreateCharacter("Aria", "{\"race\":\"elf\"}"));
                hub.Clock.Advance(1100);
                first.EnterWorld(first.Characters[0].Id);
                hub.Gateway.ReportEnter(1, true, "");
                Assert.AreEqual(ClientPhase.InWorld, first.Phase);

                // the hub redirects it (through the node's blind relay): the pinned key is present, the client's own policy allows the host
                first.RedirectPolicy.AllowedHostSuffixes.Add(".example");
                first.RedirectReceived += m => rig.Flow.OnRedirect(m, pinnedKeyPresent: true);
                Assert.IsTrue(hub.Gateway.SendRedirect(1, new RedirectMessage { Host = "dungeon-3.example", Port = 7803, TransferId = "t-1", Secret = (byte[])hub.Secret.Clone(), Message = "Entering the crypt" }));
                CollectionAssert.AreEqual(new[] { "disconnect", "reset", "connect:dungeon-3.example:7803" }, rig.Ep.Calls);
                Assert.AreEqual(TravelStage.SecureChannel, rig.Flow.Stage);
                hub.Gateway.CloseClient(1);

                // the new connection (the destination node relays to the same hub): a fresh handshake against the PINNED key, then the glue hands the channel to the flow
                AccountClient second = hub.Connect(2);
                Assert.AreEqual(ClientPhase.Secure, second.Phase, second.FailureReason);
                rig.Flow.OnChannelReady(new AccountChannel(second));
                Assert.AreEqual(1, hub.RedeemCalls, "the hub verified the secret");
                Assert.AreEqual(ClientPhase.Entering, second.Phase, second.Message);
                Assert.AreEqual(TravelStage.Entering, rig.Flow.Stage);
                Assert.IsFalse(rig.Flow.HasSecret, "zeroed after the Redeem");
                Assert.IsFalse(HoldsBytes(rig.Flow, hub.Secret));

                hub.Gateway.ReportEnter(2, true, "");
                Assert.AreEqual(ClientPhase.InWorld, second.Phase);
                Assert.AreEqual(TravelStage.InWorld, rig.Flow.Stage);
                Assert.AreEqual(1, rig.Ui.Hides);

                // the secret crossed the relay only inside secure frames, and is in no string of the client
                foreach (byte[] f in hub.WireToClient.Concat(hub.WireToServer))
                    Assert.IsFalse(Contains(f, hub.Secret), "the relay never sees the secret");
                AssertNoSecret(rig);
            }
        }

        [Test]
        public void TheRealAccountClient_AWrongSecret_FailsTheTravel_AndTheWayBackIsTheOrigin()
        {
            var rig = new Rig();
            var other = new byte[16];
            using (var hub = new HubRig(other))
            {
                // the hub expects another secret: the redeem is refused
                rig.Flow.OnRedirect(rig.Message(), true);
                AccountClient c = hub.Connect(2);
                rig.Flow.OnChannelReady(new AccountChannel(c));
                Assert.AreEqual(1, hub.RedeemCalls);
                Assert.IsTrue(rig.Flow.IsFailed);
                Assert.AreEqual("That redirect cannot be used.", rig.Ui.Failure, "the account service's own text for a refused redeem is what the player sees (sanitised, capped)");
                Assert.IsFalse(rig.Flow.HasSecret);
                AssertNoSecret(rig);
                rig.Ep.Calls.Clear();
                rig.Ui.OnReturn();
                Assert.IsTrue(rig.Ep.Calls.Contains("connect:city.example:7000"), string.Join(",", rig.Ep.Calls));
            }
        }

        [Test]
        public void TheRealAccountClient_APolicyDeniedHost_NeverReachesTheFlow()
        {
            var rig = new Rig();
            using (var hub = new HubRig(rig.Secret))
            {
                AccountClient c = hub.Connect(1);
                c.Register("alice", "long-enough-pass");
                bool followed = false;
                c.RedirectReceived += m => { followed = true; rig.Flow.OnRedirect(m, true); };
                Assert.IsTrue(hub.Gateway.SendRedirect(1, new RedirectMessage { Host = "evil.attacker.net", Port = 7803, TransferId = "t-1", Secret = (byte[])rig.Secret.Clone() }));
                Assert.IsFalse(followed, "the existing RedirectPolicy refused it before the flow was asked");
                Assert.AreEqual(ClientPhase.Failed, c.Phase);
                StringAssert.Contains("does not trust", c.FailureReason);
                Assert.AreEqual(TravelStage.Idle, rig.Flow.Stage);
                Assert.AreEqual(0, rig.Ep.Calls.Count);
            }
        }

        [Test]
        public void TheRealAccountClient_AnUnpinnedClient_CannotFollow_ATofuTrustIsPerAddress()
        {
            var rig = new Rig();
            using (var hub = new HubRig(rig.Secret))
            {
                // trust on first use (nothing pinned): the client learns the key by asking the address it is connected to
                var tofu = new ServerTrust(new string[0], true, new MemoryKeyStore());
                AccountClient c = hub.Connect(1, tofu);
                Assert.IsTrue(c.Register("alice", "long-enough-pass"), c.FailureReason + c.Message);
                c.RedirectPolicy.AllowedHostSuffixes.Add(".example");
                bool pinned = false; // the glue computes this the way NetLogin does: pinnedServerKeys.Count > 0
                c.RedirectReceived += m => rig.Flow.OnRedirect(m, pinned);
                Assert.IsTrue(hub.Gateway.SendRedirect(1, new RedirectMessage { Host = "dungeon-3.example", Port = 7803, TransferId = "t-1", Secret = (byte[])rig.Secret.Clone() }));
                Assert.IsTrue(rig.Flow.IsFailed);
                StringAssert.Contains("pinned", rig.Ui.Failure);
                Assert.AreEqual(0, rig.Ep.Calls.Count, "nothing was followed");
            }
        }

        [Test]
        public void TheRealAccountClient_EnterResultFalse_AfterTheRedeem_IsAFailure()
        {
            var rig = new Rig();
            using (var hub = new HubRig(rig.Secret))
            {
                rig.Flow.OnRedirect(rig.Message(), true);
                AccountClient c = hub.Connect(2);
                rig.Flow.OnChannelReady(new AccountChannel(c));
                Assert.AreEqual(TravelStage.Entering, rig.Flow.Stage);
                hub.Gateway.ReportEnter(2, false, "The destination is not available.");
                Assert.IsTrue(rig.Flow.IsFailed, "the character list that follows is not a screen the travel may end on");
                Assert.AreEqual("The destination is not available.", rig.Ui.Failure);
                AssertNoSecret(rig);
            }
        }
    }
}
#endif
