#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// FINAL VERIFY, lens 2: model-based fuzz of the REAL connection guard and the RPC guard core (fake clocks), plus file / process hardening checks on the pure persistence code.
    /// A test that FAILS is a finding; a test that passes is a negative result (it says what was tried).
    /// </summary>
    public class FinalVerifyL2Guards
    {
        private static int Seed()
        {
            int seed = Environment.GetEnvironmentVariable("FV2_SEED") is string s && int.TryParse(s, out int v) ? v : Environment.TickCount;
            TestContext.Progress.WriteLine("seed " + seed + " (set FV2_SEED to replay)");
            return seed;
        }

        // ================================================================== the connection guard: the books must balance whatever the order of calls
        [Test]
        public void Verify_Fuzz_ConnectionGuard_ModelInvariants_AndNoException()
        {
            var rnd = new Random(Seed());
            string[] addresses =
            {
                "203.0.113.1", "203.0.113.2", "203.0.113.3", "198.51.100.9", "::ffff:203.0.113.1", "[2001:db8:1:2:3:4:5:6]:1000", "2001:db8:1:2:ffff::1", "2001:db8:1:3::1", "fe80::1%eth0", "127.0.0.1", "::1", "0.0.0.0", "", "garbage", "999.1.1.1", "10.0.0.1:99999",
            };
            for (int round = 0; round < 40; round++)
            {
                var clock = new ManualClock();
                var o = new ConnectionGuardOptions { MaxPreAuthTotal = rnd.Next(2, 30), MaxPreAuthPerIp = rnd.Next(1, 8), MaxConnectionsPerIp = rnd.Next(2, 12), SharedAccountMinAgeMs = 0 };
                var guard = new ConnectionGuard(o, () => clock.NowMs);
                var model = new Dictionary<long, (string addr, bool auth, bool local)>();
                long nextKey = 1;
                for (int step = 0; step < 3000; step++)
                {
                    int op = rnd.Next(14);
                    long key = model.Count > 0 && rnd.Next(4) != 0 ? model.Keys.ElementAt(rnd.Next(model.Count)) : nextKey + 100_000;
                    try
                    {
                        switch (op)
                        {
                            case 0:
                            case 1:
                            case 2:
                            {
                                long k = nextKey++;
                                string addr = addresses[rnd.Next(addresses.Length)];
                                bool local = rnd.Next(30) == 0;
                                GuardVerdict v = guard.Admit(k, addr, local, out long evicted);
                                if (evicted != ConnectionGuard.NoEviction)
                                {
                                    Assert.IsTrue(model.ContainsKey(evicted), "an eviction names a connection the guard held");
                                    model.Remove(evicted);
                                }
                                if (v == GuardVerdict.Allow)
                                    model[k] = (AddressKey.ForConnection(addr, local).Key, false, local);
                                break;
                            }
                            case 3: guard.OnProven(key); break;
                            case 4: guard.OnStateChanged(key, (ConnectionStage)rnd.Next(6)); break;
                            case 5:
                                guard.OnAuthenticated(key, rnd.Next(3) == 0 ? null : "acct" + rnd.Next(10), rnd.Next(2) == 0);
                                if (model.TryGetValue(key, out var m1))
                                    model[key] = (m1.addr, true, m1.local);
                                break;
                            case 6:
                            {
                                GuardVerdict v = guard.OnFrame(key, rnd.Next(3) == 0 ? rnd.Next(-5, 1 << 20) : rnd.Next(0, 3000));
                                if ((v == GuardVerdict.Kick || v == GuardVerdict.Ban) && model.ContainsKey(key)) { guard.OnDisconnect(key); model.Remove(key); }
                                break;
                            }
                            case 7:
                            {
                                GuardVerdict v = guard.Strike(key, "fuzz", rnd.Next(5) == 0 ? double.NaN : rnd.NextDouble() * 12 - 1);
                                if ((v == GuardVerdict.Kick || v == GuardVerdict.Ban) && model.ContainsKey(key)) { guard.OnDisconnect(key); model.Remove(key); }
                                break;
                            }
                            case 8: guard.OnKicked(key, "fuzz"); break;
                            case 9:
                                guard.OnDisconnect(key);
                                model.Remove(key);
                                break;
                            case 10: guard.OnCookieRequest(key); guard.OnHandshakeAttempt(key); break;
                            case 11: guard.OnBusyAnswered(key); break;
                            case 12:
                                foreach (long k in guard.Overdue())
                                {
                                    Assert.IsTrue(model.ContainsKey(k), "an overdue connection is one the guard holds");
                                    guard.OnDisconnect(k);
                                    model.Remove(k);
                                }
                                break;
                            default:
                                clock.Advance(rnd.Next(0, 3) == 0 ? rnd.Next(0, 90_000) : rnd.Next(0, 300));
                                if (rnd.Next(20) == 0)
                                    guard.Defense.Set((DefenseLevel)rnd.Next(3));
                                break;
                        }
                    }
                    catch (Exception e) when (!(e is AssertionException))
                    {
                        Assert.Fail("round " + round + " step " + step + " op " + op + ": " + e);
                    }
                    // the books
                    Assert.AreEqual(model.Count, guard.Connections, "round " + round + " step " + step + " op " + op + ": connections");
                    Assert.AreEqual(model.Values.Count(x => !x.auth), guard.PreAuthConnections, "round " + round + " step " + step + " op " + op + ": pre-authentication connections");
                    Assert.LessOrEqual(guard.PreAuthConnections - model.Values.Count(x => !x.auth && x.local), o.MaxPreAuthTotal, "round " + round + " step " + step + ": the pre-authentication pool never exceeds its ceiling (the host's own client is exempt)");
                    if (step % 50 == 0)
                        foreach (string a in model.Values.Select(x => x.addr).Distinct())
                        {
                            Assert.AreEqual(model.Values.Count(x => x.addr == a), guard.ConnectionsOf(a), "connections of " + a);
                            Assert.AreEqual(model.Values.Count(x => x.addr == a && !x.auth), guard.PreAuthOf(a), "pre-auth of " + a);
                        }
                }
                // everything that is left goes away: nothing may stay behind
                foreach (long k in model.Keys.ToList())
                    guard.OnDisconnect(k);
                Assert.AreEqual(0, guard.Connections);
                Assert.AreEqual(0, guard.PreAuthConnections);
                foreach (string a in addresses)
                {
                    string key = AddressKey.Parse(a).Key;
                    Assert.AreEqual(0, guard.ConnectionsOf(key), a);
                    Assert.AreEqual(0, guard.PreAuthOf(key), a);
                }
                // unbannable keys are never banned
                Assert.AreEqual(0, guard.BanAddress("127.0.0.1", 60_000, "x"));
                Assert.AreEqual(0, guard.BanAddress("", 60_000, "x"));
                Assert.AreEqual(0, guard.BanAddress("garbage", 60_000, "x"));
                Assert.IsFalse(guard.Bans.IsBanned("loopback", out _));
            }
        }

        // ================================================================== the RPC guard core
        [Test]
        public void Verify_RpcGuard_StrangerIsKicked_AfterSixCalls_AndNothingRunsMeanwhile()
        {
            long now = 1000;
            var core = new RpcGuardCore(() => now);
            RpcDefinition rpc = core.Define("fv2.call", burst: 100, perSecond: 100);
            int allowed = 0;
            RpcVerdict last = RpcVerdict.Allow;
            for (int i = 0; i < 20 && last != RpcVerdict.Kick; i++)
            {
                last = core.Enter(7, rpc, authenticated: false);
                if (last == RpcVerdict.Allow)
                    allowed++;
                now += 10;
            }
            Assert.AreEqual(0, allowed, "a connection that has not logged in runs no handler");
            Assert.AreEqual(RpcVerdict.Kick, last);
        }

        [Test]
        public void Verify_RpcGuard_FloodThatPausesEveryOtherSecond_IsStillKicked()
        {
            long now = 5000;
            var core = new RpcGuardCore(() => now);
            RpcDefinition rpc = core.Define("fv2.flood", burst: 4, perSecond: 2);
            bool kicked = false;
            for (int second = 0; second < 40 && !kicked; second++)
            {
                if (second % 2 == 0)
                    for (int i = 0; i < 200 && !kicked; i++)
                        kicked = core.Enter(3, rpc, true) == RpcVerdict.Kick;
                now += 1000;
            }
            Assert.IsTrue(kicked, "a pulsing flood (a second on, a second off) is removed in under 40 s");
        }

        [Test]
        public void Verify_RpcGuard_SpreadingAFloodOverManyCalls_DoesNotEvadeTheKick()
        {
            long now = 5000;
            var core = new RpcGuardCore(() => now);
            var defs = Enumerable.Range(0, 40).Select(i => core.Define("fv2.spread" + i, burst: 2, perSecond: 1)).ToList();
            bool kicked = false;
            for (int second = 0; second < 30 && !kicked; second++)
            {
                for (int i = 0; i < 300 && !kicked; i++)
                    kicked = core.Enter(9, defs[i % defs.Count], true) == RpcVerdict.Kick;
                now += 1000;
            }
            Assert.IsTrue(kicked, "a flood spread over forty different calls is still one flood");
        }

        [Test]
        public void Verify_RpcGuard_TableIsBounded_UnderManyConnectionIds()
        {
            long now = 1;
            var core = new RpcGuardCore(() => now, new RpcGuardOptions { MaxConnections = 64 });
            RpcDefinition rpc = core.Define("fv2.table", burst: 5, perSecond: 5);
            for (int id = 0; id < 100_000; id++)
            {
                core.Enter(id, rpc, true);
                now++;
            }
            Assert.LessOrEqual(core.TrackedConnections, 64);
        }

        // ================================================================== production refusal list: no combination of facts may relax a production server unless a developer asked for it
        [Test]
        public void Verify_DeploymentPolicy_Exhaustive_NoProductionServerIsRelaxedByAccident()
        {
            int combos = 0;
            for (int bits = 0; bits < (1 << 13); bits++)
            {
                var f = new DeploymentFacts
                {
                    IsEditor = (bits & 1) != 0,
                    IsDevelopmentBuild = (bits & 2) != 0,
                    IsDedicatedServer = (bits & 4) != 0,
                    IsHost = (bits & 8) != 0 && (bits & 4) == 0, // a process is a dedicated server or a host, never both
                    InsecureDevRequested = (bits & 16) != 0,
                    AccountsConfigured = (bits & 32) != 0,
                    UnauthenticatedCharactersAcknowledged = (bits & 64) != 0,
                    PepperPresent = (bits & 128) != 0,
                    RequirePepperSetting = (bits & 256) != 0,
                    DevLoginForAllRequested = (bits & 512) != 0,
                    DevLoginForHostRequested = (bits & 1024) != 0,
                    ServerKeyProvided = (bits & 2048) != 0,
                    CreateServerKeyAllowed = (bits & 4096) != 0,
                };
                combos++;
                foreach (bool encrypted in new[] { false, true })
                    foreach (bool unencryptedAck in new[] { false, true })
                    {
                        f.TransportEncryptedAsserted = encrypted;
                        f.UnencryptedTransportAcknowledged = unencryptedAck;
                        DeploymentDecision d = DeploymentPolicy.Evaluate(f);
                        bool developer = f.IsEditor || (f.IsDevelopmentBuild && f.InsecureDevRequested);
                        string what = " facts: editor=" + f.IsEditor + " dev=" + f.IsDevelopmentBuild + " dedicated=" + f.IsDedicatedServer + " host=" + f.IsHost + " insecureFlag=" + f.InsecureDevRequested + " accounts=" + f.AccountsConfigured
                                      + " pepper=" + f.PepperPresent + "/" + f.RequirePepperSetting + " devAll=" + f.DevLoginForAllRequested + " key=" + f.ServerKeyProvided + "/" + f.CreateServerKeyAllowed + " enc=" + encrypted + "/" + unencryptedAck;
                        if (!developer)
                        {
                            Assert.IsFalse(d.DevLoginForAllHonoured, "dev login for everybody honoured without a developer in control." + what);
                            Assert.IsFalse(d.InsecureDevActive, what);
                            if (f.IsDedicatedServer)
                            {
                                if (!f.AccountsConfigured && !f.UnauthenticatedCharactersAcknowledged)
                                    Assert.IsFalse(d.CanStart, "a production server without accounts starts." + what);
                                if (f.AccountsConfigured && f.RequirePepperSetting && !f.PepperPresent)
                                    Assert.IsFalse(d.CanStart, "a production server without a pepper starts." + what);
                                if (!encrypted && !unencryptedAck)
                                    Assert.IsFalse(d.CanStart, "a production server with an unencrypted transport starts without anyone saying so." + what);
                                if (f.AccountsConfigured && !f.ServerKeyProvided && !f.CreateServerKeyAllowed)
                                    Assert.IsFalse(d.CanStart, "a production server without an identity key starts." + what);
                                if (f.DevLoginForAllRequested)
                                    Assert.IsFalse(d.CanStart, "a production server with dev login for all connections starts." + what);
                            }
                        }
                    }
            }
            TestContext.Progress.WriteLine(combos * 4 + " fact combinations checked");
        }

        // ================================================================== log text: whatever a client sends, a log line gets no raw control character
        [Test]
        public void Verify_LogText_Fuzz_NoRawControlCharacterEverReachesALogLine()
        {
            var rnd = new Random(Seed());
            for (int i = 0; i < 100_000; i++)
            {
                int n = rnd.Next(0, 300);
                var chars = new char[n];
                for (int k = 0; k < n; k++)
                    chars[k] = rnd.Next(4) == 0 ? (char)rnd.Next(0, 0x300) : rnd.Next(2) == 0 ? (char)rnd.Next(0x2000, 0x2070) : (char)rnd.Next(0xD7F0, 0xE010);
                string text = new string(chars);
                string clean = GameNet.Diagnostics.LogText.Clean(text, rnd.Next(4, 120));
                foreach (char c in clean)
                    Assert.IsFalse(GameNet.Diagnostics.LogText.NeedsEscape(c), "raw U+" + ((int)c).ToString("X4") + " in a cleaned log value");
                Assert.LessOrEqual(clean.Length, 4 * 120 + 8, "a cleaned value is bounded (every escape is at most six characters)");
            }
        }

#if NET7_0_OR_GREATER // File.GetUnixFileMode / UnixFileMode exist from .NET 7 (the container runs .NET 8); Unity's profile does not have them, so these tests are compiled only here
        private static class Umask0
        {
            [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "umask")]
            private static extern uint UmaskNative(uint mask);

            public static uint Set(uint mask) => UmaskNative(mask);
        }

        // ================================================================== the identity key file (a SECRET) on a folder that already exists
        [Test]
        public void Verify_ServerIdentityFile_IsNeverReadableByOthers_EvenForAMoment()
        {
            if (!(Environment.OSVersion.Platform == PlatformID.Unix))
                Assert.Ignore("Unix permissions only");
            string dir = Path.Combine(Path.GetTempPath(), "fv2-key-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir); // an EXISTING folder with the default mode (the usual case: ~/.config, /var/lib/game, a deploy folder)
            try
            {
                string file = Path.Combine(dir, "server.key");
                // The process umask is what decides the mode of a NEW file, so the check is made under the most permissive umask there is (0): a key written with File.WriteAllText would then be created 0666 and only
                // restricted afterwards. While the key is being made a second thread watches the file: it must NEVER be seen with a group or other bit.
                uint oldMask = Umask0.Set(0);
                var loose = new List<UnixFileMode>();
                var stop = new System.Threading.CancellationTokenSource();
                var watcher = new System.Threading.Thread(() =>
                {
                    while (!stop.IsCancellationRequested)
                    {
                        try
                        {
                            if (File.Exists(file))
                            {
                                UnixFileMode seen = File.GetUnixFileMode(file);
                                if ((seen & (UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
                                    lock (loose)
                                        loose.Add(seen);
                            }
                        }
                        catch (Exception) { }
                    }
                });
                bool ok;
                string problem;
                bool created;
                ServerIdentity identity;
                try
                {
                    watcher.Start();
                    ok = ServerIdentity.TryLoad(n => null, "X", file, true, out identity, out problem, out created);
                    System.Threading.Thread.Sleep(50);
                }
                finally
                {
                    stop.Cancel();
                    watcher.Join();
                    Umask0.Set(oldMask);
                }
                Assert.IsTrue(ok, problem);
                Assert.IsTrue(created);
                UnixFileMode finalMode = File.GetUnixFileMode(file);
                TestContext.Progress.WriteLine("final mode of the key file made under umask 0: " + finalMode + "; loose modes ever observed: " + loose.Count);
                Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, finalMode, "the key file ends owner-only");
                lock (loose)
                    Assert.AreEqual(0, loose.Count, "the key file must never exist with a group or other permission, not even for a moment (it was written with File.WriteAllText and only AFTERWARDS chmod'ed; first seen as " + (loose.Count > 0 ? loose[0].ToString() : "") + ")");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        [Test]
        public void Verify_ServerIdentityFile_LoadedWithLooseMode_IsNotTightenedOrRefused()
        {
            if (!(Environment.OSVersion.Platform == PlatformID.Unix))
                Assert.Ignore("Unix permissions only");
            string dir = Path.Combine(Path.GetTempPath(), "fv2-key2-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "server.key");
                ServerIdentity made = ServerIdentity.Generate(new DeterministicRandom("fv2-loose-key"));
                File.WriteAllText(file, made.ToPrivateText());
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead); // 0644: a private key anybody can read
                bool ok = ServerIdentity.TryLoad(n => null, "X", file, false, out ServerIdentity identity, out string problem, out _);
                UnixFileMode after = File.GetUnixFileMode(file);
                TestContext.Progress.WriteLine("loaded a 0644 private key file: ok=" + ok + ", mode afterwards " + after + (ok ? "" : ", problem: " + problem));
                Assert.IsTrue(!ok || after == (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                    "a server private key file that every account can read is used as it is (the cluster secrets loader tightens or refuses such a file; this loader does neither)");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        // ================================================================== backup: the operator's connection string becomes pg_dump's command line
        [Test]
        public void Verify_PgDumpBackup_ArgumentsAreQuoted_NoOptionInjectionFromTheConnectionString()
        {
            if (!(Environment.OSVersion.Platform == PlatformID.Unix))
                Assert.Ignore("needs a shell script as the fake pg_dump");
            string dir = Path.Combine(Path.GetTempPath(), "fv2-pgdump-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string argsFile = Path.Combine(dir, "args.txt");
                string script = Path.Combine(dir, "fake_pg_dump.sh");
                File.WriteAllText(script, "#!/bin/sh\nfor a in \"$@\"; do printf '%s\\n' \"$a\" >> '" + argsFile + "'; done\nexit 1\n");
                File.SetUnixFileMode(script, (UnixFileMode)0x1C0);
                var backup = new PgDumpBackup(Path.Combine(dir, "backups"), script, 20_000);
                var request = new BackupRequest
                {
                    Dialect = SqlDialectKind.PostgreSql,
                    ConnectionString = "Host=db.internal;Port=5432;Username=game;Password=secret;Database=game -f /etc/cron.d/evil",
                    NowMs = 1_700_000_000_000L,
                };
                backup.Backup(request);
                string[] args = File.Exists(argsFile) ? File.ReadAllLines(argsFile) : new string[0];
                TestContext.Progress.WriteLine("pg_dump was started with these arguments: " + string.Join(" | ", args));
                int fs = args.Count(a => a == "-f");
                Assert.AreEqual(1, fs, "a database name that contains '-f /etc/cron.d/evil' must stay ONE argument (the dump file would be written wherever the last -f says)");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
#endif
    }
}
#endif
