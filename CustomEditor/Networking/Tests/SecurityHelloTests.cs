#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The handshake as an attack surface: retry cookies, the hello budgets, the version byte, the handshake slots, amplification, replay and spoofed sources. A hello is cheap to send and costs the server three
    /// X25519 multiplications to answer; every test here is a way to make it do that work for somebody who should not get it. Plain C#; one manual clock.
    /// </summary>
    public class SecurityHelloTests
    {
        private static readonly HelloCost MeasuredElsewhere = HelloCost.FromScalarMultMicros(868); // the figure the design review measured (.NET 8 JIT, 4 cores); used for deterministic budget arithmetic only

        // ================================================================== retry cookies
        [Test]
        public void ACookie_IsBoundToItsConnectionAndItsAddress_AndNothingElseIsAccepted()
        {
            var clock = new ManualClock();
            var cookies = new RetryCookies(() => clock.NowMs, new DeterministicRandom("cookie-bind"));
            byte[] cookie = cookies.Issue(7, "198.51.100.1");
            Assert.AreEqual(16, cookie.Length);
            Assert.IsTrue(cookies.Verify(cookie, 0, 7, "198.51.100.1"));
            CollectionAssert.AreEqual(cookie, cookies.Issue(7, "198.51.100.1"), "stateless: the same inputs give the same cookie (nothing is remembered per connection)");
            Assert.IsFalse(cookies.Verify(cookie, 0, 8, "198.51.100.1"), "another connection");
            Assert.IsFalse(cookies.Verify(cookie, 0, 7, "198.51.100.2"), "another address");
            Assert.IsFalse(cookies.Verify(cookie, 0, 7, ""), "no address");
            Assert.IsFalse(cookies.Verify(cookie, 0, long.MinValue, "198.51.100.1"));
            Assert.IsFalse(cookies.Verify(null, 0, 7, "198.51.100.1"));
            Assert.IsFalse(cookies.Verify(cookie, 1, 7, "198.51.100.1"), "a cookie read from the wrong offset");
            Assert.IsFalse(cookies.Verify(new byte[16], 0, 7, "198.51.100.1"));
            Assert.IsFalse(cookies.Verify(new byte[15], 0, 7, "198.51.100.1"));
            for (int bit = 0; bit < 128; bit++)
            {
                byte[] flipped = (byte[])cookie.Clone();
                flipped[bit / 8] ^= (byte)(1 << (bit % 8));
                Assert.IsFalse(cookies.Verify(flipped, 0, 7, "198.51.100.1"), "bit " + bit);
            }
            // the cookie is found inside a bigger frame at an offset
            var frame = new byte[40];
            Buffer.BlockCopy(cookie, 0, frame, 5, 16);
            Assert.IsTrue(cookies.Verify(frame, 5, 7, "198.51.100.1"));
            Assert.AreNotEqual(Hex.Encode(cookie), Hex.Encode(cookies.Issue(7, "198.51.100.1x")), "the address is part of what is authenticated, whatever follows it");
            // an IPv6 /64 key and an IPv4 key never collide
            Assert.AreNotEqual(Hex.Encode(cookies.Issue(1, "1.2.3.4")), Hex.Encode(cookies.Issue(1, "2001:0db8:0000:0000/64")));
        }

        [Test]
        public void TheSecret_RotatesEveryMinute_ThePreviousOneStillWorks_AndNothingOlderIsAccepted()
        {
            var clock = new ManualClock();
            var cookies = new RetryCookies(() => clock.NowMs, new DeterministicRandom("cookie-rotate"));
            byte[] first = cookies.Issue(1, "a");
            clock.Advance(59_999);
            Assert.IsTrue(cookies.Verify(first, 0, 1, "a"), "within a minute");
            CollectionAssert.AreEqual(first, cookies.Issue(1, "a"), "the secret has not rotated yet");
            clock.Advance(1); // 60 s: the secret rotates when it is next used
            byte[] second = cookies.Issue(1, "a");
            CollectionAssert.AreNotEqual(first, second, "a new secret");
            Assert.IsTrue(cookies.Verify(first, 0, 1, "a"), "the previous secret is still accepted");
            Assert.IsTrue(cookies.Verify(second, 0, 1, "a"));
            clock.Advance(60_000); // another rotation: the first secret is gone
            Assert.IsFalse(cookies.Verify(first, 0, 1, "a"), "two rotations later");
            Assert.IsTrue(cookies.Verify(second, 0, 1, "a"), "the second one is the previous now");
            // an idle server: no rotation happened for hours; the old secrets are NOT resurrected
            byte[] stale = cookies.Issue(1, "a");
            clock.Advance(10 * 3_600_000L);
            Assert.IsFalse(cookies.Verify(stale, 0, 1, "a"), "a cookie from hours ago is refused even though nobody rotated in between");
            Assert.IsFalse(cookies.Verify(second, 0, 1, "a"));
            // a clock that goes back (only a test's clock can) neither breaks outstanding cookies nor keeps a secret "from the future"
            byte[] now = cookies.Issue(1, "a");
            clock.Advance(-5_000_000);
            Assert.IsTrue(cookies.Verify(now, 0, 1, "a"));
            cookies.Reset();
            Assert.IsFalse(cookies.Verify(now, 0, 1, "a"), "Reset retires every outstanding cookie");
        }

        [Test]
        public void TheSecrets_ComeFromTheRandomSource_TwoServersNeverAgree_AndNoGuessGetsThrough()
        {
            var clock = new ManualClock();
            var a = new RetryCookies(() => clock.NowMs, new DeterministicRandom("server-a"));
            var b = new RetryCookies(() => clock.NowMs, new DeterministicRandom("server-b"));
            var a2 = new RetryCookies(() => clock.NowMs, new DeterministicRandom("server-a"));
            var system1 = new RetryCookies(() => clock.NowMs);
            var system2 = new RetryCookies(() => clock.NowMs);
            CollectionAssert.AreNotEqual(a.Issue(1, "x"), b.Issue(1, "x"));
            CollectionAssert.AreEqual(a.Issue(1, "x"), a2.Issue(1, "x"), "the deterministic source (tests only) gives repeatable secrets");
            CollectionAssert.AreNotEqual(system1.Issue(1, "x"), system2.Issue(1, "x"), "the default is the operating system's cryptographic generator: two servers never share a secret");
            byte[] real = a.Issue(1, "x");
            var rng = new DeterministicRandom("guesses");
            var guess = new byte[16];
            for (int i = 0; i < 200_000; i++)
            {
                rng.GetBytes(guess);
                Assert.IsFalse(a.Verify(guess, 0, 1, "x"), "guess " + i);
            }
            Assert.IsTrue(a.Verify(real, 0, 1, "x"));
        }

        [Test]
        public void Cookies_AreThreadSafe_WhileTheSecretRotates()
        {
            long now = 1_000_000;
            var cookies = new RetryCookies(() => Interlocked.Read(ref now), new DeterministicRandom("cookie-threads"));
            int failures = 0;
            var threads = new List<Thread>();
            for (int t = 0; t < 6; t++)
            {
                int id = t;
                var th = new Thread(() =>
                {
                    for (int i = 0; i < 20_000; i++)
                    {
                        byte[] c = cookies.Issue(id, "addr" + id);
                        // a cookie is valid in the period it was issued and the next: the simulated time must not run faster than a thread can be descheduled
                        if (!cookies.Verify(c, 0, id, "addr" + id))
                            Interlocked.Increment(ref failures);
                        if (i % 500 == 0)
                            Interlocked.Add(ref now, 1_500);
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(60_000));
            Assert.AreEqual(0, failures);
        }

        // ================================================================== the hello budget
        [Test]
        public void TheGlobalBudget_IsSizedFromAMeasuredCost_AtMostAQuarterOfOneCore_Burst_AndSustained()
        {
            var clock = new ManualClock();
            HelloBudget budget = HelloBudget.FromCost(MeasuredElsewhere, 0.25, 2.0, () => clock.NowMs);
            Assert.AreEqual(3 * 868, MeasuredElsewhere.HelloMicros, 1e-9);
            Assert.AreEqual(0.25 * 1_000_000 / (3 * 868), budget.PerSecond, 1e-6, "a quarter of a core divided by the cost of a hello (about 96 a second)");
            Assert.AreEqual(budget.PerSecond * 2, budget.Burst, 1e-6);
            // drain it from many different addresses (the per-address bucket never binds)
            int admitted = 0;
            long address = 0;
            for (int second = 0; second < 10; second++)
            {
                for (int i = 0; i < 1000; i++)
                    if (budget.TryAcquire("addr" + address++, false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                        admitted++;
                clock.Advance(1000);
            }
            double expected = budget.Burst + budget.PerSecond * 9; // the burst at the start, then nine refills (the tenth second's refill comes after the last attempt)
            Assert.AreEqual(expected, admitted, 2.0, "burst + rate x time");
            double cpuSeconds = admitted * MeasuredElsewhere.HelloMicros / 1e6;
            Assert.LessOrEqual(cpuSeconds, 0.25 * 10 + budget.Burst * MeasuredElsewhere.HelloMicros / 1e6 + 0.01, "over ten seconds the hellos took at most a quarter of one core (plus the one-off burst)");
            // the configured share matters
            Assert.AreEqual(0.5 * 1_000_000 / (3 * 868), HelloBudget.FromCost(MeasuredElsewhere, 0.5).PerSecond, 1e-6);
            // a freak measurement cannot lock everybody out or switch the limit off
            // (verification finding V7: the floor is half a hello a second, it was two: on a runtime where a hello costs 300 ms the floor of two admitted 60% of a core, not the configured quarter)
            Assert.AreEqual(HelloBudget.MinPerSecond, HelloBudget.FromCost(HelloCost.FromScalarMultMicros(1e9)).PerSecond, 1e-9);
            Assert.AreEqual(10_000.0, HelloBudget.FromCost(HelloCost.FromScalarMultMicros(0.0001)).PerSecond, 1e-9);
        }

        [Test]
        public void ThePerAddressBudget_IsOneHelloPerTwoSecondsBurstTwo_AndADistantAddressIsNotAffected()
        {
            var clock = new ManualClock();
            HelloBudget budget = HelloBudget.FromCost(MeasuredElsewhere, 0.25, 2.0, () => clock.NowMs);
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("a", false, false, DefenseLevel.Normal));
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("a", false, false, DefenseLevel.Normal));
            Assert.AreEqual(HelloVerdict.BusyAddress, budget.TryAcquire("a", false, false, DefenseLevel.Normal));
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("b", false, false, DefenseLevel.Normal), "another address has its own bucket");
            clock.Advance(1999);
            Assert.AreEqual(HelloVerdict.BusyAddress, budget.TryAcquire("a", false, false, DefenseLevel.Normal));
            clock.Advance(1);
            Assert.AreEqual(HelloVerdict.Allow, budget.TryAcquire("a", false, false, DefenseLevel.Normal), "one per two seconds");
            Assert.AreEqual(HelloVerdict.BusyAddress, budget.TryAcquire("a", false, false, DefenseLevel.Normal));
            // a shared address (several accounts log in from it) may do four times as many
            int shared = 0;
            for (int i = 0; i < 50; i++)
                if (budget.TryAcquire("household", false, true, DefenseLevel.Normal) == HelloVerdict.Allow)
                    shared++;
            Assert.AreEqual(8, shared, "burst two x four");
            clock.Advance(2000);
            shared = 0;
            for (int i = 0; i < 50; i++)
                if (budget.TryAcquire("household", false, true, DefenseLevel.Normal) == HelloVerdict.Allow)
                    shared++;
            Assert.AreEqual(4, shared, "one per two seconds x four");
            // one address cannot burn the global budget: its refused hellos took nothing from it
            HelloBudget other = HelloBudget.FromCost(MeasuredElsewhere, 0.25, 2.0, () => clock.NowMs);
            for (int i = 0; i < 100_000; i++)
                other.TryAcquire("attacker", false, false, DefenseLevel.Normal);
            int others = 0;
            for (int i = 0; i < 1000; i++)
                if (other.TryAcquire("honest" + i, false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                    others++;
            Assert.GreaterOrEqual(others, (int)other.Burst - 2, "the global bucket is still (almost) full: only the attacker's first two hellos used it");
        }

        [Test]
        public void TheDefenceLevel_HalvesAndQuartersTheGlobalBudget_AndUnderAttackKeepsAReserveLaneForTrustedAddresses()
        {
            int Burst(DefenseLevel level, bool trusted)
            {
                var clock = new ManualClock();
                var b = new HelloBudget(40, 80, 1000, 1000, () => clock.NowMs);
                int n = 0;
                for (int i = 0; i < 1000; i++)
                    if (b.TryAcquire("addr" + i, trusted, false, level) == HelloVerdict.Allow)
                        n++;
                return n;
            }
            Assert.AreEqual(80, Burst(DefenseLevel.Normal, false));
            Assert.AreEqual(40, Burst(DefenseLevel.Elevated, false), "halved");
            Assert.AreEqual(20, Burst(DefenseLevel.UnderAttack, false), "quartered");
            Assert.AreEqual(80, Burst(DefenseLevel.Normal, true), "trust means nothing when nobody is attacking");
            Assert.AreEqual(40, Burst(DefenseLevel.Elevated, true));
            Assert.AreEqual(20 + 20, Burst(DefenseLevel.UnderAttack, true), "a trusted address may also use the reserve lane (a quarter of the normal burst) once the quartered budget is spent");
            // the sustained rate follows the same factors
            var c = new ManualClock();
            var sustained = new HelloBudget(40, 80, 1000, 1000, () => c.NowMs);
            for (int i = 0; i < 100; i++)
                sustained.TryAcquire("x" + i, false, false, DefenseLevel.UnderAttack);
            c.Advance(1000);
            int afterOneSecond = 0;
            for (int i = 0; i < 100; i++)
                if (sustained.TryAcquire("y" + i, false, false, DefenseLevel.UnderAttack) == HelloVerdict.Allow)
                    afterOneSecond++;
            Assert.AreEqual(10, afterOneSecond, "40 a second / 4 under attack");
        }

        [Test]
        public void UnreadableAndLoopbackAddresses_ShareOneBucketAtHalfOfTheGlobalBudget_AndTheHostsOwnClientIsNeverLimited()
        {
            var clock = new ManualClock();
            var b = new HelloBudget(10, 20, 2, 0.5, () => clock.NowMs);
            int unknown = 0;
            for (int i = 0; i < 100; i++)
                if (b.TryAcquire(AddressKey.UnknownKey, false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                    unknown++;
            Assert.AreEqual(10, unknown, "ALL unreadable addresses together may use half of the burst (they are not one client, but they are not nobody either)");
            Assert.AreEqual(HelloVerdict.Allow, b.TryAcquire("198.51.100.1", false, false, DefenseLevel.Normal), "an address that can be read is not starved by them");
            int loopback = 0;
            for (int i = 0; i < 100; i++)
                if (b.TryAcquire(AddressKey.LoopbackKey, false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                    loopback++;
            Assert.AreEqual(0, loopback, "loopback claims draw on the SAME pooled bucket, which the unreadable addresses just used up");
            clock.Advance(1000);
            loopback = 0;
            for (int i = 0; i < 100; i++)
                if (b.TryAcquire(AddressKey.LoopbackKey, false, false, DefenseLevel.Normal) == HelloVerdict.Allow)
                    loopback++;
            Assert.AreEqual(5, loopback, "the pooled bucket refills at half of the global rate (five a second)");
            // the host's own client: always
            for (int i = 0; i < 1000; i++)
                Assert.AreEqual(HelloVerdict.Allow, b.TryAcquire("local", false, false, DefenseLevel.UnderAttack, exempt: true));
        }

        [Test]
        public void TheCostProbe_TimesRealScalarMultiplications_AndTheBudgetFollowsIt()
        {
            HelloCost cost = HelloCostProbe.Measure(7, 20);
            TestContext.Out.WriteLine("MEASURED on this machine (.NET " + Environment.Version + ", " + Environment.ProcessorCount + " cores): " + cost);
            Assert.AreEqual(7, cost.Samples);
            Assert.Greater(cost.ScalarMultMicros, 20, "a managed X25519 scalar multiplication takes well over 20 microseconds");
            Assert.Less(cost.ScalarMultMicros, 1_000_000, "and well under a second");
            Assert.AreEqual(3 * cost.ScalarMultMicros, cost.HelloMicros, 1e-9);
            HelloCost cached = HelloCostProbe.Cached;
            Assert.AreEqual(cached.ScalarMultMicros, HelloCostProbe.Cached.ScalarMultMicros, "measured once per process");
            HelloBudget budget = HelloBudget.FromCost(cost);
            if (budget.PerSecond > 2.0 && budget.PerSecond < 10_000.0)
                Assert.AreEqual(0.25, budget.PerSecond * cost.HelloMicros / 1e6, 1e-6, "a quarter of one core");
            TestContext.Out.WriteLine("Hello budget from it: " + budget.PerSecond.ToString("0.0") + " hellos/s, burst " + budget.Burst.ToString("0"));
            Assert.Throws<ArgumentOutOfRangeException>(() => new HelloBudget(0, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new HelloBudget(1, 0));
        }

        // ================================================================== the protocol at the gateway
        private static byte[] Hello(string seed, byte[] serverPublic, byte[] prologue = null) => new SecureInitiator(serverPublic, prologue, new DeterministicRandom(seed)).CreateHello();

        [Test]
        public void AFirstHello_CostsTheServerOnlyAnHmac_AndIsAnsweredWithAShorterCookie_NoCurveWork()
        {
            using (var rig = new GatewayRig())
            {
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.1");
                byte[] hello = Hello("first", rig.Identity.Current.Public);
                byte[] answer = raw.FirstHello(hello);
                Assert.AreEqual(SecureChannelProtocol.CookieReplySize, answer.Length);
                Assert.Less(answer.Length, hello.Length, "the answer is SHORTER than the hello");
                Assert.AreEqual(SecureChannelProtocol.TypeCookie, answer[0]);
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed, "no handshake slot was used: no Diffie-Hellman");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"cookie\"}"));
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}"));
                // only the cookie hello reaches the curve work
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                Assert.AreEqual(1, rig.Ctx.HandshakeGate.Completed, "now one handshake ran");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}"));
            }
        }

        [Test]
        public void ASpoofedSourceThatCannotReadItsCookie_NeverMakesTheServerDoAHandshake_HoweverMuchItSends()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthTotal = 100_000; o.MaxPreAuthPerIp = 100_000; o.MaxConnectionsPerIp = 100_000; o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9; o.MaxPreAuthPerCoarse = 100_000; }))
            {
                byte[] hello = Hello("spoof", rig.Identity.Current.Public);
                var rng = new DeterministicRandom("spoof-cookies");
                var guess = new byte[SecureChannelProtocol.CookieSize];
                long request = 0, reply = 0;
                for (int i = 0; i < 2000; i++)
                {
                    GatewayRig.Raw raw = rig.Open(i, "198.51.100." + (i % 250 + 1)); // the attacker claims many addresses, none of which it can receive at
                    rng.GetBytes(guess);
                    byte[] frame = SecureChannelProtocol.BuildCookieHello(guess, hello); // it guesses the cookie it never received
                    raw.Send(frame);
                    request += frame.Length;
                    foreach (byte[] r in raw.Drain())
                    {
                        reply += r.Length;
                        Assert.LessOrEqual(r.Length, frame.Length, "no reply is larger than its request");
                        Assert.AreEqual(SecureChannelProtocol.TypeCookie, r[0], "all it ever gets is a (fresh) cookie, to an address it cannot read");
                    }
                    rig.Gateway.CloseClient(i);
                }
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed, "two thousand forged cookie hellos: not one Diffie-Hellman");
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_hello_total{result=\"accepted\"}"));
                Assert.Less(reply, request / 4.0, "the server answered with far fewer bytes than it was sent");
            }
        }

        [Test]
        public void ACookieStolenFromAnotherConnectionOrAddress_IsNotAccepted_AndAReplayedHelloCannotBeReused()
        {
            using (var rig = new GatewayRig())
            {
                byte[] hello = Hello("steal", rig.Identity.Current.Public);
                GatewayRig.Raw victim = rig.Open(1, "198.51.100.10");
                victim.FirstHello(hello);
                byte[] cookie = victim.Cookie;
                Assert.IsNotNull(cookie);
                // an attacker on ANOTHER address replays the victim's cookie hello
                GatewayRig.Raw elsewhere = rig.Open(2, "203.0.113.99");
                byte[] stolen = SecureChannelProtocol.BuildCookieHello(cookie, hello);
                elsewhere.Send(stolen);
                List<byte[]> answers = elsewhere.Drain();
                Assert.AreEqual(1, answers.Count);
                Assert.AreEqual(SecureChannelProtocol.TypeCookie, answers[0][0], "refused: all it gets is a cookie for ITS OWN address");
                // ...and on another connection from the SAME address (a different connection key)
                GatewayRig.Raw sameAddress = rig.Open(3, "198.51.100.10");
                sameAddress.Send(stolen);
                Assert.AreEqual(SecureChannelProtocol.TypeCookie, sameAddress.Drain()[0][0]);
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed, "no handshake for the thief");
                // the real owner completes; the same frame replayed on the SAME connection afterwards ends the session
                victim.Send(stolen);
                Assert.AreEqual(1, rig.Ctx.HandshakeGate.Completed);
                victim.Drain();
                victim.Send(stolen);
                Assert.IsTrue(rig.Kicked(1), "a second cookie hello on an established channel is an attack or a bug: the session ends");
                Assert.AreEqual(1, rig.Ctx.HandshakeGate.Completed, "and cost no more curve work");
            }
        }

        [Test]
        public void AHelloOfAnotherVersion_IsToldToUpdate_InOneByte_BeforeAnyWork_AndTheClientDoesNotTryAnotherKey()
        {
            using (var rig = new GatewayRig())
            {
                // plain and inside a cookie hello
                byte[] hello = Hello("old", rig.Identity.Current.Public);
                byte[] outdated = (byte[])hello.Clone();
                outdated[1] = 9;
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.20");
                byte[] answer = raw.FirstHello(outdated);
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, answer, "one byte, no cookie");
                Assert.IsNull(raw.Cookie);
                raw.FirstHello(hello); // a good first hello gets its cookie
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, outdated));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeOutdated }, raw.Drain().Single());
                Assert.AreEqual(0, rig.Ctx.HandshakeGate.Completed, "refused before any elliptic-curve work");
                Assert.IsFalse(rig.Kicked(1), "an old client is not an attacker: it is told, and stays connected");
                Assert.AreEqual(2, rig.Metrics.Value("sm_account_hello_total{result=\"outdated\"}"));

                // the client: it fails with an update message and does NOT try its second pinned key
                byte[] otherKey = Curve25519.GenerateKeyPair(new DeterministicRandom("other-key")).Public;
                var trust = new ServerTrust(new[] { KeyText.Public(rig.Identity.Current.Public), KeyText.Public(otherKey) }, false, new MemoryKeyStore());
                rig.TamperToServer = (key, f) =>
                {
                    if (f[0] == SecureChannelProtocol.TypeHello || f[0] == SecureChannelProtocol.TypeCookieHello)
                    {
                        var g = (byte[])f.Clone();
                        g[f[0] == SecureChannelProtocol.TypeHello ? 1 : 2 + SecureChannelProtocol.CookieSize] = 9; // an old client: its version byte
                        return g;
                    }
                    return f;
                };
                int before = rig.ToServer.Count;
                AccountClient c = rig.Connect(2, "198.51.100.21", false, trust);
                Assert.AreEqual(ClientPhase.Failed, c.Phase);
                StringAssert.Contains("Update the game", c.FailureReason);
                Assert.AreEqual(1, rig.ToServer.Count - before, "one hello was sent: the first rejection that says 'version' ends it, no second key, no cookie");
            }
        }

        [Test]
        public void NoReplyToAPeerThatHasNotProvenItself_IsEverLargerThanTheRequestThatCausedIt()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthTotal = 100_000; o.MaxPreAuthPerIp = 100_000; o.MaxConnectionsPerIp = 100_000; o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9; o.MaxPreAuthPerCoarse = 100_000; o.PreLoginFrameBurst = 1e6; o.PreLoginFramesPerSecond = 1e6; o.PreLoginBytesBurst = 1e9; o.PreLoginBytesPerSecond = 1e9; }))
            {
                byte[] hello = Hello("amp", rig.Identity.Current.Public);
                byte[] stranger = Hello("amp2", Curve25519.GenerateKeyPair(new DeterministicRandom("not-our-key")).Public);
                var cases = new List<byte[]>();
                cases.Add(SecureChannelProtocol.BuildKeyQuery());
                cases.Add(hello);
                var wrongVersion = (byte[])hello.Clone();
                wrongVersion[1] = 77;
                cases.Add(wrongVersion);
                cases.Add(new byte[SecureChannelProtocol.HelloSize]);
                cases.Add(new byte[SecureChannelProtocol.KeyQuerySize]);
                cases.Add(new byte[SecureChannelProtocol.CookieHelloSize]);
                long key = 0;
                long checkedReplies = 0;
                int maxReplies = 0;
                void Drive(byte[] frame, string why)
                {
                    GatewayRig.Raw raw = rig.Open(++key, "203.0.113." + (key % 250 + 1));
                    raw.Send(frame);
                    List<byte[]> replies = raw.Drain();
                    maxReplies = Math.Max(maxReplies, replies.Count);
                    foreach (byte[] r in replies)
                    {
                        checkedReplies++;
                        Assert.LessOrEqual(r.Length, frame.Length, why + ": a " + frame.Length + " byte request got a " + r.Length + " byte reply");
                    }
                    rig.Gateway.CloseClient(key);
                }
                foreach (byte[] c in cases)
                    Drive(c, "case type " + c[0]);
                // a cookie hello with a VALID cookie (the peer proved its address): refused for a stranger's key with one byte; accepted with the reply (81) <= the request (103)
                GatewayRig.Raw proven = rig.Open(++key, "198.51.100.200");
                proven.FirstHello(stranger);
                proven.Send(SecureChannelProtocol.BuildCookieHello(proven.Cookie, stranger));
                foreach (byte[] r in proven.Drain())
                    Assert.LessOrEqual(r.Length, SecureChannelProtocol.CookieHelloSize);
                GatewayRig.Raw proven2 = rig.Open(++key, "198.51.100.201");
                proven2.FirstHello(hello);
                proven2.Send(SecureChannelProtocol.BuildCookieHello(proven2.Cookie, hello));
                foreach (byte[] r in proven2.Drain())
                    Assert.LessOrEqual(r.Length, SecureChannelProtocol.CookieHelloSize, "the handshake reply is smaller than the cookie hello that asked for it");
                // a fuzz of every permitted size with random content and every first byte
                var rng = new DeterministicRandom("amp-fuzz");
                int[] sizes = { SecureChannelProtocol.KeyQuerySize, SecureChannelProtocol.HelloSize, SecureChannelProtocol.CookieHelloSize };
                var one = new byte[1];
                var picks = new byte[4];
                for (int i = 0; i < 3000; i++)
                {
                    rng.GetBytes(picks);
                    int size = sizes[picks[0] % 3];
                    var frame = new byte[size];
                    rng.GetBytes(frame);
                    // mostly the frame type that fits the size (so that it gets AN ANSWER to measure), sometimes any type at all, defined or not
                    frame[0] = picks[1] < 180 ? (size == SecureChannelProtocol.KeyQuerySize ? SecureChannelProtocol.TypeKeyQuery : size == SecureChannelProtocol.HelloSize ? SecureChannelProtocol.TypeHello : SecureChannelProtocol.TypeCookieHello) : (byte)(picks[2] % 9);
                    if (size == SecureChannelProtocol.CookieHelloSize && picks[3] < 200)
                    {
                        frame[1 + SecureChannelProtocol.CookieSize] = SecureChannelProtocol.TypeHello; // a well-formed cookie hello with a random (so: wrong) cookie...
                        frame[2 + SecureChannelProtocol.CookieSize] = picks[3] < 100 ? SecureChannelProtocol.VersionByte : (byte)picks[3]; // ...and sometimes another version
                    }
                    if (size == SecureChannelProtocol.HelloSize && picks[3] < 128)
                        frame[1] = SecureChannelProtocol.VersionByte;
                    Drive(frame, "fuzz " + i);
                }
                Assert.Greater(checkedReplies, 1000, "the fuzz produced replies to check");
                Assert.AreEqual(0, rig.Metrics.Value("sm_account_amplification_blocked_total"), "the safety net (which withholds an oversized reply) was never needed: the replies are small by construction");
            }
        }

        [Test]
        public void WhenTheHelloBudgetIsSpent_TheAnswerIsOneByteBusy_NoCurveWork_TheClientIsNotKicked_AndRetriesOnceAfterAFewSeconds()
        {
            using (var rig = new GatewayRig(null, null, true, false))
            {
                // one hello in the bucket, refilling at 0.4 a second (a token every 2.5 s)
                rig.Ctx.Hellos = new HelloBudget(0.4, 1, 1000, 1000, () => rig.Clock.NowMs);
                AccountClient first = rig.Connect(1, "198.51.100.30");
                Assert.AreEqual(ClientPhase.Secure, first.Phase, first.FailureReason);
                long slots = rig.Ctx.HandshakeGate.Completed;
                int before = rig.ToServer.Count;
                AccountClient busy = rig.Connect(2, "198.51.100.31");
                Assert.AreEqual(ClientPhase.Handshaking, busy.Phase, "waiting, not failed");
                StringAssert.Contains("busy", busy.Message);
                Assert.AreEqual(2, rig.ToServer.Count - before, "hello, cookie hello");
                Assert.AreEqual(slots, rig.Ctx.HandshakeGate.Completed, "a refused hello cost no curve work");
                Assert.IsFalse(rig.Kicked(2), "a busy answer is not a kick");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_global\"}"));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, rig.ToClient.Last(), "one byte");
                // the retry: not at once, not in a loop, once after 2.5 to 3 seconds
                busy.Tick();
                rig.Clock.Advance(2400);
                busy.Tick();
                Assert.AreEqual(2, rig.ToServer.Count - before, "nothing is sent before the delay has passed");
                rig.Clock.Advance(700); // 3.1 s: the retry is due and the bucket has refilled one token
                busy.Tick();
                Assert.AreEqual(3, rig.ToServer.Count - before, "exactly one more frame: the cookie hello again (the cookie is still good: no new round trip)");
                Assert.AreEqual(ClientPhase.Secure, busy.Phase, busy.FailureReason);
                busy.Tick();
                Assert.AreEqual(3, rig.ToServer.Count - before, "and it does not retry again");
            }
        }

        [Test]
        public void ASecondBusy_EndsTheAttempt_WithAClearMessage_AndNoRetryStorm()
        {
            using (var rig = new GatewayRig(null, null, true, false))
            {
                rig.Ctx.Hellos = new HelloBudget(0.0001, 1, 1000, 1000, () => rig.Clock.NowMs); // one hello, and practically never another
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(1, "198.51.100.40").Phase);
                int before = rig.ToServer.Count;
                AccountClient c = rig.Connect(2, "198.51.100.41");
                Assert.AreEqual(ClientPhase.Handshaking, c.Phase);
                rig.Clock.Advance(3100);
                c.Tick();
                Assert.AreEqual(ClientPhase.Failed, c.Phase, "the second 'busy' is final");
                StringAssert.Contains("busy", c.FailureReason);
                StringAssert.Contains("Try again", c.FailureReason);
                int sent = rig.ToServer.Count - before;
                Assert.AreEqual(3, sent, "hello, cookie hello, ONE retry: never more");
                for (int i = 0; i < 100; i++)
                {
                    rig.Clock.Advance(10_000);
                    c.Tick();
                }
                Assert.AreEqual(sent, rig.ToServer.Count - before, "a failed client sends nothing, however long it is left");
            }
        }

        [Test]
        public void OneAddress_CannotBurnTheGlobalBudget_AndTheHostsOwnClientIsNeverLimited()
        {
            using (var rig = new GatewayRig(o => { o.MaxPreAuthPerIp = 1000; o.MaxConnectionsPerIp = 1000; o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9; o.MaxPreAuthPerCoarse = 1000; }, null, true, false))
            {
                rig.Ctx.Hellos = HelloBudget.FromCost(MeasuredElsewhere, 0.25, 2.0, () => rig.Clock.NowMs);
                byte[] hello = Hello("one-address", rig.Identity.Current.Public);
                int accepted = 0, busy = 0;
                for (int i = 0; i < 50; i++)
                {
                    GatewayRig.Raw raw = rig.Open(i, "198.51.100.50");
                    raw.FirstHello(hello);
                    raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                    byte[] a = raw.Drain()[0];
                    if (a[0] == SecureChannelProtocol.TypeReply)
                        accepted++;
                    else if (a.Length == 1 && a[0] == SecureChannelProtocol.TypeBusy)
                        busy++;
                    rig.Gateway.CloseClient(i);
                }
                Assert.AreEqual(2, accepted, "one hello per two seconds, burst two, from ONE address");
                Assert.AreEqual(48, busy);
                Assert.AreEqual(2, rig.Ctx.HandshakeGate.Completed);
                Assert.AreEqual(48, rig.Metrics.Value("sm_account_hello_total{result=\"busy_address\"}"));
                // everybody else is untouched
                AccountClient other = rig.Connect(100, "198.51.100.51");
                Assert.AreEqual(ClientPhase.Secure, other.Phase);
                // the host's own client does not draw on any budget, even an empty one
                rig.Ctx.Hellos = new HelloBudget(0.0001, 1, 1, 0.0001, () => rig.Clock.NowMs);
                rig.Ctx.Hellos.TryAcquire("x", false, false, DefenseLevel.Normal);
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(101, "127.0.0.1", true).Phase, "local");
                Assert.AreEqual(ClientPhase.Secure, rig.Connect(102, "127.0.0.1", true).Phase, "and again");
            }
        }

        [Test]
        public void HandshakeSlots_HaveNoWaitingQueue_ABusySlotAnswersBusyAtOnce_AndNoThreadIsEverParked()
        {
            using (var rig = new GatewayRig(null, ctx => ctx.HandshakeGate = new HashingGate(1, 0)))
            {
                HashingGate slots = rig.Ctx.HandshakeGate;
                var inside = new ManualResetEventSlim(false);
                var release = new ManualResetEventSlim(false);
                var holder = new Thread(() => slots.TryRun(() =>
                {
                    inside.Set();
                    release.Wait(10_000);
                    return 1;
                }, out int _)) { IsBackground = true };
                holder.Start();
                Assert.IsTrue(inside.Wait(5000));
                byte[] hello = Hello("slot", rig.Identity.Current.Public);
                GatewayRig.Raw raw = rig.Open(1, "198.51.100.60");
                raw.FirstHello(hello);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                watch.Stop();
                Assert.Less(watch.ElapsedMilliseconds, 1000, "the call returned at once: it did not wait for the slot");
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, raw.Drain().Single());
                Assert.AreEqual(0, slots.Waiting, "nobody is waiting");
                Assert.IsFalse(rig.Kicked(1));
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_slot\"}"));
                release.Set();
                Assert.IsTrue(holder.Join(5000));
                // the slot is free: the same client's next attempt works (it still has its cookie)
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                Assert.AreEqual(SecureChannelProtocol.TypeReply, raw.Drain()[0][0]);
            }
        }

        [Test]
        public void AnUpstreamHandshakeBudget_IsTakenFirst_RefusesWithOneByteAndNoWork_AndIsGivenBackWhenTheAddressRefuses()
        {
            // the hub's account front gives every NODE a handshake budget of its own (a node may lie about the addresses of its clients): it is taken before the per-address and global budgets, so a node that makes up addresses cannot spend the
            // global budget on them; and it is given back when the address budget refuses, so ONE address cannot use up the budget of a node whose other clients are fine
            using (var rig = new GatewayRig(o => { o.MaxPreAuthPerIp = 1000; o.MaxConnectionsPerIp = 1000; o.ConnectBurstPerAddress = 1e9; o.ConnectPerSecondPerAddress = 1e9; o.ConnectBurstPerCoarse = 1e9; o.ConnectPerSecondPerCoarse = 1e9; o.MaxPreAuthPerCoarse = 1000; }, null, true, false))
            {
                int taken = 0, refunded = 0;
                bool allow = true;
                rig.Ctx.TakeUpstreamHandshake = k =>
                {
                    taken++;
                    return allow;
                };
                rig.Ctx.RefundUpstreamHandshake = k => refunded++;
                rig.Ctx.Hellos = new HelloBudget(10_000, 20_000, 1, 0.0001, () => rig.Clock.NowMs); // every ADDRESS: one hello, and practically never another
                byte[] hello = Hello("upstream", rig.Identity.Current.Public);

                // both budgets allow: the handshake is carried out and nothing is given back
                GatewayRig.Raw first = rig.Open(1, "198.51.100.60");
                first.FirstHello(hello);
                first.Send(SecureChannelProtocol.BuildCookieHello(first.Cookie, hello));
                Assert.AreEqual(SecureChannelProtocol.TypeReply, first.Drain()[0][0]);
                Assert.AreEqual(1, taken);
                Assert.AreEqual(0, refunded);

                // the same ADDRESS again: its budget refuses, so the upstream token it was given is taken back
                GatewayRig.Raw second = rig.Open(2, "198.51.100.60");
                second.FirstHello(hello);
                second.Send(SecureChannelProtocol.BuildCookieHello(second.Cookie, hello));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, second.Drain().Single());
                Assert.AreEqual(2, taken);
                Assert.AreEqual(1, refunded, "a hello that cost no work must not cost the node its token");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_address\"}"));

                // the upstream budget is empty: one byte, no handshake work, the ADDRESS's own budget is untouched, and there is nothing to give back
                allow = false;
                long completed = rig.Ctx.HandshakeGate.Completed;
                GatewayRig.Raw third = rig.Open(3, "198.51.100.61");
                third.FirstHello(hello);
                third.Send(SecureChannelProtocol.BuildCookieHello(third.Cookie, hello));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, third.Drain().Single());
                Assert.AreEqual(3, taken);
                Assert.AreEqual(1, refunded);
                Assert.AreEqual(completed, rig.Ctx.HandshakeGate.Completed, "no elliptic-curve work was done");
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_upstream\"}"));
                Assert.IsFalse(rig.Kicked(3), "a busy answer is not an offence");

                // that address still has its hello: the upstream refusal did not spend it
                allow = true;
                GatewayRig.Raw fourth = rig.Open(4, "198.51.100.61");
                fourth.FirstHello(hello);
                fourth.Send(SecureChannelProtocol.BuildCookieHello(fourth.Cookie, hello));
                Assert.AreEqual(SecureChannelProtocol.TypeReply, fourth.Drain()[0][0]);
            }
        }

        [Test]
        public void WhenTheWorkQueueIsFull_ANewHelloIsAnsweredBusy_AndALoginIsAnsweredBusy_NeitherIsKicked()
        {
            using (var rig = new GatewayRig())
            {
                Assert.IsTrue(rig.Accounts.CreateByOperator("alice", "long-enough-pass").Ok);
                AccountClient c = rig.Connect(1, "198.51.100.71");
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                // a tiny work queue that we saturate: one worker, one waiting place
                var tiny = new AccountWorkQueue(false, 1, 1);
                var release = new ManualResetEventSlim(false);
                var started = new ManualResetEventSlim(false);
                tiny.Run(() =>
                {
                    started.Set();
                    release.Wait(10_000);
                    return 1;
                }, r => { });
                Assert.IsTrue(started.Wait(5000));
                tiny.Run(() => 1, r => { });
                AccountWorkQueue inline = rig.Ctx.Work;
                rig.Ctx.Work = tiny;

                // a login finds no room: the client is told "busy", with a time to wait, and STAYS CONNECTED
                Assert.IsTrue(c.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.Secure, c.Phase);
                StringAssert.Contains("busy", c.Message);
                Assert.Greater(c.RetryAfterMs, 0);
                Assert.IsFalse(c.Busy, "the client is free to try again");
                Assert.IsFalse(rig.Kicked(1));
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_busy_total{op=\"login\"}"));

                // a hello finds no room: one byte, no kick
                byte[] hello = Hello("queue", rig.Identity.Current.Public);
                GatewayRig.Raw raw = rig.Open(2, "198.51.100.70");
                raw.FirstHello(hello);
                raw.Send(SecureChannelProtocol.BuildCookieHello(raw.Cookie, hello));
                CollectionAssert.AreEqual(new[] { SecureChannelProtocol.TypeBusy }, raw.Drain().Single(), "no room in the queue: busy, at once");
                Assert.IsFalse(rig.Kicked(2));
                Assert.AreEqual(1, rig.Metrics.Value("sm_account_hello_total{result=\"busy_queue\"}"));

                // room again: the same client logs in
                release.Set();
                Assert.IsTrue(SpinWait.SpinUntil(() => { tiny.Pump(100, 0); return tiny.Pending == 0; }, 5000));
                rig.Ctx.Work = inline;
                rig.Clock.Advance(800);
                Assert.IsTrue(c.Login("alice", "long-enough-pass"));
                Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
                tiny.Dispose();
            }
        }

        [Test]
        public void AClientThatIsAskedForANewCookieAgainAndAgain_GivesUpAfterTwoRounds()
        {
            var trust = new ServerTrust(new[] { KeyText.Public(Curve25519.GenerateKeyPair(new DeterministicRandom("k")).Public) }, false, new MemoryKeyStore());
            var client = new AccountClient("x", trust, new DeterministicRandom("c"));
            int sent = 0;
            client.Send = f =>
            {
                sent++;
                if (sent < 50)
                    client.OnFrame(SecureChannelProtocol.BuildCookieReply(new byte[16])); // a hostile or broken server that always asks for another cookie
            };
            client.Start();
            Assert.AreEqual(ClientPhase.Failed, client.Phase);
            Assert.AreEqual(3, sent, "the hello, and the cookie hello twice: no endless loop");
            StringAssert.Contains("retry cookie", client.FailureReason);
        }

        [Test]
        public void ARealCookieHandshake_WithTheRealClientAndServer_NeedsExactlyTwoRoundTripsAndTheFramesHaveTheDocumentedSizes()
        {
            using (var rig = new GatewayRig())
            {
                AccountClient c = rig.Connect(1, "198.51.100.80");
                Assert.AreEqual(ClientPhase.Secure, c.Phase, c.FailureReason);
                Assert.AreEqual(2, rig.ToServer.Count, "hello, cookie hello");
                Assert.AreEqual(SecureChannelProtocol.HelloSize, rig.ToServer[0].Length);
                Assert.AreEqual(SecureChannelProtocol.CookieHelloSize, rig.ToServer[1].Length);
                Assert.AreEqual(SecureChannelProtocol.CookieReplySize, rig.ToClient[0].Length, "the cookie");
                Assert.AreEqual(SecureChannelProtocol.ReplySize, rig.ToClient[1].Length, "the handshake reply");
                Assert.AreEqual(86, rig.ToServer[0].Length);
                Assert.AreEqual(103, rig.ToServer[1].Length);
                Assert.AreEqual(17, rig.ToClient[0].Length);
                Assert.AreEqual(81, rig.ToClient[1].Length);
            }
        }
    }
}
#endif
