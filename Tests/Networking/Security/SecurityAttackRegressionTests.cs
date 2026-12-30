#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Twelve attacks on the connection guard, the gateway and the work queue, each written so that it FAILS on the code as it was before the pre-authentication hardening (it was run against a copy of that code:
    /// 12 of 12 fail there, 12 of 12 pass now). They use only API that exists in both versions. Every one is a short story: an address that cannot be read, a /64 that rotates, a mapped spelling that
    /// evades a ban, a spoofed source that frames a victim, an honest client that stalled, a gate that parks threads, a name that forges a log line, a one-byte query answered with 34 bytes, a hello that is
    /// answered with a Diffie-Hellman for nobody, a frame of 9,000 bytes before any handshake, a silent socket, and a queue that accepts everything.
    /// </summary>
    public class SecurityAttackRegressionTests
    {
        private sealed class Clock { public long Now = 10_000_000; public long Read() => Now; }

        private sealed class MiniRig : IDisposable
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly ICharacterDatabase Db = LocalFileDatabase.OpenInMemory();
            public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("mini-rig"));
            public readonly LocalAccountGateway Gateway;
            public readonly List<GatewayEvent> Events = new List<GatewayEvent>();
            public readonly Dictionary<long, List<byte[]>> Replies = new Dictionary<long, List<byte[]>>();

            public MiniRig()
            {
                var accounts = new AccountService(Db, Clock, new AccountPolicy { PasswordIterations = PasswordHasher.MinIterations, RegistrationsPerAddressPerHour = 0, RegistrationsPerMinute = 0 });
                var ctx = new AccountHandlerContext
                {
                    Db = Db, Accounts = accounts, Settings = new AccountSettings(), Responder = new SecureResponder(Identity.Accepted), ServerPublicKey = Identity.Current.Public,
                    AcceptedPublicKeys = new List<byte[]>(Identity.Accepted.Select(k => k.Public)), Work = new AccountWorkQueue(true), NowMs = () => Clock.NowMs,
                };
                Gateway = new LocalAccountGateway(ctx, new ConnectionGuard(new ConnectionGuardOptions(), () => Clock.NowMs));
                Gateway.SendToClient += (k, f) => { if (!Replies.TryGetValue(k, out List<byte[]> l)) Replies[k] = l = new List<byte[]>(); l.Add(f); };
                Gateway.Event += e => Events.Add(e);
            }

            public bool Kicked(long key) => Events.Any(e => e.Kind == GatewayEventKind.Kick && e.ConnKey == key);
            public List<byte[]> Take(long key) { List<byte[]> l = Replies.TryGetValue(key, out List<byte[]> x) ? x : new List<byte[]>(); Replies[key] = new List<byte[]>(); return l; }
            public void Dispose() { Gateway.Dispose(); Db.Dispose(); }
        }

        [Test]
        public void A01_AnUnreadableAddress_IsNotExemptFromEveryLimit()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions { MaxConnectionsPerIp = 1, MaxPreAuthPerIp = 1, MaxConnectionsUnknownAddress = 3, MaxPreAuthUnknownAddress = 3 }, clock.Read);
            int admitted = 0;
            for (int i = 0; i < 20; i++)
                if (g.OnConnect(i, "") == GuardVerdict.Allow)
                    admitted++;
            Assert.AreEqual(3, admitted, "all connections whose address cannot be read share ONE small pool (the old guard treated an empty address as loopback and exempted it from every per-address limit)");
        }

        [Test]
        public void A02_AnIpv6Attacker_RotatingItsLowerHalf_IsOneAddress()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions { MaxPreAuthPerIp = 3, MaxConnectionsPerIp = 8 }, clock.Read);
            int admitted = 0;
            for (int i = 0; i < 1000; i++)
                if (g.OnConnect(i, "2001:db8:aaaa:bbbb:" + (i >> 8).ToString("x") + ":" + (i & 255).ToString("x") + ":1:2") == GuardVerdict.Allow)
                    admitted++;
            Assert.AreEqual(3, admitted, "a thousand addresses of one /64 are one subscriber");
        }

        [Test]
        public void A03_AnIpv4MappedAddress_IsBannedWithItsPlainForm()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            g.Bans.Ban("5.6.7.8", 60_000, "test");
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(1, "5.6.7.8"));
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(2, "::ffff:5.6.7.8"), "the mapped spelling must not evade the ban");
        }

        [Test]
        public void A04_ASpoofedSource_ThatNeverCompletedARoundTrip_CannotGetAVictimBanned()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            for (int i = 0; i < 3; i++)
            {
                g.OnConnect(i, "198.51.100.7"); // claims the victim's address
                g.Strike(i, "bad frame", 100);  // and misbehaves
            }
            Assert.IsFalse(g.Bans.IsBanned("198.51.100.7", out _), "the victim must not be banned for what somebody else did in its name");
        }

        [Test]
        public void A05_AnHonestClientThatStalledAndSendsItsQueuedFrames_IsNotKickedOrBanned()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            g.OnConnect(1, "198.51.100.20");
            for (int i = 0; i < 500; i++)
            {
                GuardVerdict v = g.OnFrame(1);
                Assert.That(v == GuardVerdict.Allow || v == GuardVerdict.RateLimited, "frame " + i + " gave " + v);
            }
        }

        [Test]
        public void A06_TheDefaultHashingGate_NeverParksAThread()
        {
            HashingGate gate = HashingGate.CreateDefault();
            int slots = Math.Max(1, Environment.ProcessorCount / 2);
            var release = new ManualResetEventSlim(false);
            var inside = new CountdownEvent(slots);
            var holders = new List<Thread>();
            for (int i = 0; i < slots; i++)
            {
                var t = new Thread(() => gate.TryRun(() => { inside.Signal(); release.Wait(2500); return 1; }, out int _)) { IsBackground = true };
                holders.Add(t);
                t.Start();
            }
            Assert.IsTrue(inside.Wait(5000));
            var watch = Stopwatch.StartNew();
            bool ran = gate.TryRun(() => 1, out int _);
            watch.Stop();
            release.Set();
            foreach (Thread t in holders)
                t.Join(5000);
            Assert.IsFalse(ran, "every slot is busy: the answer is 'busy'");
            Assert.Less(watch.ElapsedMilliseconds, 500, "and it comes at once: the old gate parked the calling thread (up to 32 of them) until a slot was free");
        }

        private sealed class Sink : ILogSink
        {
            public readonly List<string> Lines = new List<string>();
            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields) => Lines.Add(message + "|" + string.Join(",", fields.Select(f => f.Key + "=" + f.Value)));
        }

        [Test]
        public void A07_AClientControlledName_CannotForgeALogLine()
        {
            var sink = new Sink();
            new SMLog(sink, "t").Security("login refused", "account", "bob\n[Security] forged: admin logged in");
            Assert.IsFalse(sink.Lines[0].Contains("\n"), "one event is one line");
        }

        [Test]
        public void A08_AOneByteKeyQuery_IsNeverAnsweredWithMoreThanItsOwnSize()
        {
            using (var rig = new MiniRig())
            {
                rig.Gateway.OpenClient(1, "198.51.100.30", false);
                rig.Gateway.OnClientFrame(1, new[] { SecureChannelProtocol.TypeKeyQuery });
                foreach (byte[] r in rig.Take(1))
                    Assert.LessOrEqual(r.Length, 1, "an unproven peer sent one byte and got " + r.Length + " back (amplification towards a spoofed victim)");
            }
        }

        [Test]
        public void A09_AFirstHello_IsNotAnsweredWithAHandshake()
        {
            using (var rig = new MiniRig())
            {
                int handshakes = 0;
                for (int i = 0; i < 20; i++)
                {
                    rig.Gateway.OpenClient(100 + i, "198.51.100." + (i + 1), false);
                    byte[] hello = new SecureInitiator(rig.Identity.Current.Public, null, new DeterministicRandom("flood")).CreateHello();
                    rig.Gateway.OnClientFrame(100 + i, hello);
                    foreach (byte[] r in rig.Take(100 + i))
                        if (r.Length > 0 && r[0] == SecureChannelProtocol.TypeReply)
                            handshakes++;
                }
                Assert.AreEqual(0, handshakes, "twenty hellos from twenty addresses that have not proven they can receive: no Diffie-Hellman for any of them (the old server did all twenty)");
            }
        }

        [Test]
        public void A10_AnOversizedFrameBeforeAnyHandshake_IsAKickAtOnce()
        {
            using (var rig = new MiniRig())
            {
                rig.Gateway.OpenClient(1, "198.51.100.40", false);
                rig.Gateway.OnClientFrame(1, new byte[9000]);
                Assert.IsTrue(rig.Kicked(1), "9,000 bytes before the channel is up: refused on its length, then kicked");
            }
        }

        [Test]
        public void A11_ASilentConnection_IsDroppedAfterThreeSeconds()
        {
            var clock = new Clock();
            var g = new ConnectionGuard(new ConnectionGuardOptions(), clock.Read);
            g.OnConnect(1, "198.51.100.50");
            clock.Now += 3500;
            CollectionAssert.Contains(g.Overdue(), 1L, "a socket that has said nothing for 3.5 s (the old limit was 10 s)");
        }

        [Test]
        public void A12_TheWorkQueue_RefusesWhenFull_InsteadOfQueueingWithoutLimit()
        {
            var queue = new AccountWorkQueue(false);
            var release = new ManualResetEventSlim(false);
            int accepted = 0, refused = 0;
            try
            {
                for (int i = 0; i < 400; i++)
                {
                    try
                    {
                        queue.Run(() => { release.Wait(3000); return 1; }, r => { });
                        accepted++;
                    }
                    catch (Exception e) when (e.GetType().Name == "BusyException")
                    {
                        refused++;
                    }
                }
            }
            finally
            {
                release.Set();
                if ((object)queue is IDisposable d)
                    d.Dispose();
            }
            Assert.Greater(refused, 0, "a flood of slow work is refused beyond a small bound; accepted " + accepted + " (the old queue took everything and parked thread-pool threads on it)");
            Assert.Less(accepted, 100);
        }
    }
}
#endif
