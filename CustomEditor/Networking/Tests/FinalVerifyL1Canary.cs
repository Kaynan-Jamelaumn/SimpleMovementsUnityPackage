#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using GameNet.Accounts;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using GameNet.Telemetry;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// FINAL VERIFY, LENS 1: the CANARY. The whole login / register / change-password / resume / replay / log-out-everywhere / ban / database-failure life of an account is driven through the REAL components
    /// (AccountClient, SecureChannel, AccountSessionHandler, LocalAccountGateway, AccountService, a database on DISK, the real MetricsRegistry, a log sink that formats exactly like UnityLogSink does)
    /// with canary passwords and tokens, and then EVERY sink is searched: the log lines (raw and as the console would print them), the metrics (Prometheus text and JSON), the audit rows, every byte of every file the
    /// database wrote, the gateway events, the failure texts the client showed, and the text of every exception that escaped.
    /// </summary>
    public class FinalVerifyL1Canary
    {
        private const string CanaryPw = "CANARY-pw-7Hq29xLm";
        private const string CanaryNewPw = "CANARY-new-pw-4Wd81zNp";
        private const string CanaryWrongPw = "CANARY-wrong-pw-91Zk";
        private const string CanaryNameField = "CANARY.typed.in.name.5Rt";
        private const string CanaryDbSecret = "CANARY-db-secret-33Ab";
        private const string CanaryInvite = "CANARY-invite-72Qc";

        /// <summary>What <c>UnityLogSink</c> does with an event (UnityAdapters.cs): the line is built by <see cref="ConsoleLine.Format"/> and that is what reaches the console and the log file.</summary>
        private sealed class ConsoleLikeSink : ILogSink
        {
            public readonly List<string> Raw = new List<string>();
            public readonly List<string> Console = new List<string>();

            public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
            {
                lock (Raw)
                {
                    Raw.Add(level + "|" + category + "|" + message + "|" + string.Join(",", fields.Select(f => f.Key + "=" + f.Value)));
                    Console.Add(ConsoleLine.Format(level, category, message, fields));
                }
            }
        }

        /// <summary>A database that fails like a real driver does: with a message that quotes the connection settings.</summary>
        private sealed class FlakyDb : DelegatingDatabase
        {
            public volatile bool Down;

            public FlakyDb(ICharacterDatabase inner) : base(inner)
            {
            }

            public override AccountRecord FindAccountByName(string name)
            {
                if (Down)
                    throw new DbUnavailableException("could not connect: Host=db.internal;Username=sm;Password=" + CanaryDbSecret + ";Database=sm");
                return base.FindAccountByName(name);
            }
        }

        private sealed class Rig : IDisposable
        {
            public readonly ManualClock Clock = new ManualClock();
            public readonly ConsoleLikeSink Sink = new ConsoleLikeSink();
            public readonly MetricsRegistry Metrics = new MetricsRegistry();
            public readonly FlakyDb Db;
            public readonly AccountService Accounts;
            public readonly ServerIdentity Identity = ServerIdentity.Generate(new DeterministicRandom("l1-canary-identity"));
            public readonly LocalAccountGateway Gateway;
            public readonly List<GatewayEvent> Events = new List<GatewayEvent>();
            public readonly Dictionary<long, AccountClient> Clients = new Dictionary<long, AccountClient>();
            public readonly List<string> Exceptions = new List<string>();
            public readonly List<string> ClientTexts = new List<string>();
            public readonly byte[] PepperBytes = Enumerable.Range(0, 32).Select(i => (byte)(i * 11 + 7)).ToArray();

            public Rig(ICharacterDatabase inner)
            {
                Db = new FlakyDb(inner);
                Accounts = new AccountService(Db, Clock, new AccountPolicy
                {
                    PasswordIterations = PasswordHasher.MinIterations,
                    Pepper = new StaticPepper(new[] { PepperBytes }),
                    RegistrationsPerAddressPerHour = 0,
                    RegistrationsPerMinute = 0,
                    RegistrationsPerNetworkPerHour = 0,
                    HashAttemptsBurst = 0,
                    ResumeAttemptsBurst = 0,
                    ResumeGlobalPerSecond = 0,
                    TokenRandom = new DeterministicRandom("l1-canary-tokens"),
                });
                var ctx = new AccountHandlerContext
                {
                    Db = Db,
                    Accounts = Accounts,
                    Settings = new AccountSettings { ServerName = "Canary", MaxCharactersPerAccount = 3 },
                    Responder = new SecureResponder(Identity.Accepted),
                    ServerPublicKey = Identity.Current.Public,
                    AcceptedPublicKeys = new List<byte[]>(Identity.Accepted.Select(k => k.Public)),
                    Work = new AccountWorkQueue(true),
                    NowMs = () => Clock.NowMs,
                    Sink = Sink,
                    Metrics = Metrics,
                };
                ctx.Hellos = new HelloBudget(10_000, 20_000, 1_000, 1_000, () => Clock.NowMs);
                Gateway = new LocalAccountGateway(ctx, new ConnectionGuard(new ConnectionGuardOptions(), () => Clock.NowMs, null, Sink, Metrics));
                Gateway.SendToClient += (key, frame) =>
                {
                    if (Clients.TryGetValue(key, out AccountClient c))
                        c.OnFrame(frame);
                };
                Gateway.Event += e => Events.Add(e);
            }

            public AccountClient Connect(long key, string ip, IResumeTokenStore store = null)
            {
                var c = new AccountClient("canary", new ServerTrust(new[] { KeyText.Public(Identity.Current.Public) }, false, new MemoryKeyStore()), new DeterministicRandom("canary-client-" + key), "", () => Clock.NowMs);
                c.Send = f => Gateway.OnClientFrame(key, f);
                c.TokenStore = store;
                c.Changed += () => ClientTexts.Add(c.Message ?? "");
                Clients[key] = c;
                Gateway.OpenClient(key, ip, false);
                c.Start();
                return c;
            }

            /// <summary>A connection driven by hand: the handshake is done, the caller seals whatever bytes it likes.</summary>
            public Action<byte[]> Raw(long key, string ip)
            {
                var received = new List<byte[]>();
                var init = new SecureInitiator(Identity.Current.Public, null, new DeterministicRandom("canary-raw-" + key));
                Gateway.SendToClient += (k, f) =>
                {
                    if (k == key)
                        received.Add(f);
                };
                Gateway.OpenClient(key, ip, false);
                byte[] hello = init.CreateHello();
                Gateway.OnClientFrame(key, hello);
                var cookie = new byte[SecureChannelProtocol.CookieSize];
                Buffer.BlockCopy(received.Last(), 1, cookie, 0, cookie.Length);
                received.Clear();
                Gateway.OnClientFrame(key, SecureChannelProtocol.BuildCookieHello(cookie, hello));
                Assert.IsTrue(init.TryFinish(received[0], out SecureSession session));
                received.Clear();
                return plain => Gateway.OnClientFrame(key, session.Seal(plain));
            }

            public void Dispose()
            {
                Gateway.Dispose();
                Db.Dispose();
            }
        }

        private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

        private static IEnumerable<string> Spellings(byte[] secret)
        {
            yield return Convert.ToBase64String(secret);
            yield return Convert.ToBase64String(secret).TrimEnd('=');
            yield return BitConverter.ToString(secret).Replace("-", "");
            yield return BitConverter.ToString(secret).Replace("-", "").ToLowerInvariant();
            yield return BitConverter.ToString(secret);
        }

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

        private void Drive(Rig rig, Dictionary<string, byte[]> tokens)
        {
            var store = new MemoryResumeTokenStore();
            // 1. register (asks to be remembered), log out but keep the device
            AccountClient a = rig.Connect(1, "10.0.0.5", store);
            Assert.IsTrue(a.Register("carol", CanaryPw, "", true), a.Message);
            Assert.AreEqual(ClientPhase.LoggedIn, a.Phase);
            tokens["t0"] = store.Load(a.ServerFingerprint);
            Assert.IsNotNull(tokens["t0"]);
            a.Logout(false);
            rig.Gateway.CloseClient(1);
            rig.Clock.Advance(3_000);

            // 2. wrong passwords for a real account and an invented one; the password typed into the NAME field; the canary as an invitation code and inside a rejected registration
            AccountClient b = rig.Connect(2, "10.0.0.6");
            b.Login("carol", CanaryWrongPw);
            rig.Clock.Advance(1_000);
            b.Login("nobody-here", CanaryWrongPw);
            rig.Clock.Advance(1_000);
            b.Login(CanaryNameField, CanaryWrongPw);
            rig.Clock.Advance(2_000);
            b.Register("carol", CanaryNewPw, CanaryInvite); // taken
            rig.Clock.Advance(2_000);
            b.Register("dave", "dave-" + CanaryPw); // contains the account name: refused by the rules
            rig.Clock.Advance(2_000);
            b.Register(CanaryNameField + "\r\n[FAKE] password=" + CanaryWrongPw, CanaryNewPw); // an invalid name with an injection attempt
            rig.Gateway.CloseClient(2);
            rig.Clock.Advance(3_000);

            // 3. a remembered device resumes (the token rotates), uses its session, and a THIEF who holds the first token presents it: a replay, the device's tokens are revoked and the live session ended
            AccountClient c = rig.Connect(3, "10.0.0.5", store);
            Assert.IsTrue(c.TryAutoResume());
            Assert.AreEqual(ClientPhase.LoggedIn, c.Phase, c.Message);
            tokens["t1"] = store.Load(c.ServerFingerprint);
            rig.Clock.Advance(1_000);
            c.Ping(1); // the first request after a resume confirms the token: the one it replaced is now a tombstone
            rig.Clock.Advance(1_000);
            AccountClient thief = rig.Connect(4, "10.0.0.5");
            thief.Resume((byte[])tokens["t0"].Clone());
            rig.Gateway.CloseClient(4);
            rig.Gateway.CloseClient(3);
            rig.Clock.Advance(5_000);

            // 4. the owner logs in with the password (asks to be remembered), tries log-out-everywhere with a wrong password, changes the password, logs out everywhere with the new one
            AccountClient o = rig.Connect(5, "10.0.0.5", store);
            Assert.IsTrue(o.Login("carol", CanaryPw, true), o.Message);
            tokens["t2"] = store.Load(o.ServerFingerprint);
            rig.Clock.Advance(5_000);
            o.LogOutEverywhere(CanaryWrongPw);
            rig.Clock.Advance(5_000);
            o.ChangePassword(CanaryPw, CanaryNewPw);
            rig.Clock.Advance(5_000);
            o.LogOutEverywhere(CanaryNewPw);
            o.Logout(false);
            rig.Gateway.CloseClient(5);
            rig.Clock.Advance(3_000);

            // 5. a login with the new password asking to be remembered again, then a ban, then a login of the banned account
            AccountClient d = rig.Connect(9, "10.0.0.5", store);
            d.Login("carol", CanaryNewPw, true);
            tokens["t3"] = store.Load(d.ServerFingerprint);
            rig.Clock.Advance(3_000);
            Assert.IsTrue(rig.Db.BanAccount(rig.Db.FindAccountByName("carol").Id, 0, "operator note without secrets", rig.Clock.NowMs, "operator").IsOk);
            d.Logout(false);
            rig.Gateway.CloseClient(9);
            rig.Clock.Advance(3_000);
            AccountClient e = rig.Connect(6, "10.0.0.5");
            e.Login("carol", CanaryNewPw); // banned
            rig.Gateway.CloseClient(6);

            // 6. the database fails with a message that quotes its connection settings (password included)
            rig.Db.Down = true;
            rig.Clock.Advance(3_000);
            AccountClient f = rig.Connect(7, "10.0.0.8");
            f.Login("carol", CanaryNewPw);
            f.Register("erin", CanaryPw + "x");
            rig.Gateway.CloseClient(7);
            rig.Db.Down = false;

            // 7. a malformed frame and a junk resume token over a raw connection
            Action<byte[]> raw = rig.Raw(8, "10.0.0.9");
            raw(new FrameWriter().U8(AccountOps.Login).String(CanaryNameField, 64).String(CanaryWrongPw, 256).U8(42).U8(43).ToArray()); // trailing bytes: malformed
            raw(new FrameWriter().U8(AccountOps.Resume).Bytes(Utf8("CANARY-junk-token!").Take(16).ToArray(), 16).ToArray());
            rig.Gateway.CloseClient(8);
        }

        private void Search(Rig rig, string where, Dictionary<string, byte[]> tokens, string disk, List<string> exceptionTexts)
        {
            string stored = rig.Db.FindAccountByName("carol").PasswordHash;
            var secretTexts = new List<string> { CanaryPw, CanaryNewPw, CanaryWrongPw, CanaryNameField, CanaryDbSecret, CanaryInvite, stored, stored.Split('$')[3], Convert.ToBase64String(rig.PepperBytes), Hex.Encode(rig.PepperBytes) };
            foreach (KeyValuePair<string, byte[]> t in tokens)
                secretTexts.AddRange(Spellings(t.Value));
            secretTexts.Add(rig.Identity.Current.Private != null ? Convert.ToBase64String(rig.Identity.Current.Private) : "x");
            var haystack = new List<string>();
            haystack.AddRange(rig.Sink.Console);
            haystack.Add(PrometheusFormatter.Format(rig.Metrics.Snapshot(), 4_000_000));
            haystack.Add(JsonSnapshot.Format(rig.Metrics.Snapshot(), 4_000_000));
            haystack.AddRange(rig.Db.ReadAudit(100_000, null).Select(a => a.Kind + "|" + a.Detail + "|" + a.AccountId + "|" + a.CharacterId + "|" + a.ServerId));
            haystack.AddRange(rig.Events.Select(x => x.Reason + "|" + x.AccountName + "|" + x.CharacterId + "|" + x.TransferId + "|" + x.AccountId));
            haystack.AddRange(rig.ClientTexts);
            haystack.AddRange(rig.Exceptions);
            haystack.AddRange(exceptionTexts);
            string all = string.Join("\n", haystack);
            // POSITIVE CONTROLS: the flows really ran (a search of an empty haystack proves nothing)
            foreach (string must in new[] { "login refused", "registration refused", "already replaced", "password changed", "logged out everywhere", "logged in", "carol", "unavailable" })
                StringAssert.Contains(must, all, "control: the drive did not produce '" + must + "'");
            TestContext.Out.WriteLine(where + ": " + rig.Sink.Console.Count + " console lines; e.g. " + string.Join(" || ", rig.Sink.Console.Where(l => l.Contains("login_refused") || l.Contains("unavailable") || l.Contains("detail")).Take(4)));
            // a PARTIAL secret is a leak too (a field cut at 96 characters can end in the middle of one): every canary starts with the same marker
            if (all.IndexOf("CANARY", StringComparison.OrdinalIgnoreCase) >= 0)
                secretTexts.Add("CANARY");
            var leaked = secretTexts.Where(s => all.IndexOf(s, StringComparison.Ordinal) >= 0).Select(s => s.Length > 24 ? s.Substring(0, 24) + "..." : s).ToList();
            TestContext.Out.WriteLine(where + ": searched " + haystack.Count + " texts (" + all.Length + " chars): " + (leaked.Count == 0 ? "no secret found" : "LEAK of " + string.Join(", ", leaked)));
            CollectionAssert.IsEmpty(leaked, where + ": a secret reached a log line (as the console prints it), a metric, an audit row, a gateway event, a client text or an exception");
            // the RAW sink (before the console's last gate) is reported only for the record
            string raw = string.Join("\n", rig.Sink.Raw);
            string rawAll = string.Join("\n", rig.Sink.Raw);
            foreach (string line in rig.Sink.Raw.Where(l => l.IndexOf("CANARY", StringComparison.OrdinalIgnoreCase) >= 0).Take(3))
                TestContext.Out.WriteLine(where + ": RAW SINK LINE WITH A CANARY FRAGMENT: " + line);
            if (rawAll.IndexOf("CANARY", StringComparison.OrdinalIgnoreCase) >= 0)
                secretTexts.Add("CANARY");
            var rawLeaks = secretTexts.Where(s => raw.IndexOf(s, StringComparison.Ordinal) >= 0).Select(s => s.Length > 24 ? s.Substring(0, 24) + "..." : s).ToList();
            TestContext.Out.WriteLine(where + ": the raw log sink (before ConsoleLine) holds " + (rawLeaks.Count == 0 ? "nothing secret" : string.Join(", ", rawLeaks)));
            if (disk != null)
            {
                var onDisk = new List<string>();
                foreach (string file in Directory.GetFiles(disk, "*", SearchOption.AllDirectories))
                {
                    byte[] bytes;
                    if (Path.GetFileName(file) == "db.lock")
                        continue; // held open exclusively by the database (it holds no data)
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        bytes = new byte[fs.Length];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int n = fs.Read(bytes, read, bytes.Length - read);
                            if (n <= 0)
                                break;
                            read += n;
                        }
                    }
                    foreach (string s in new[] { CanaryPw, CanaryNewPw, CanaryWrongPw, CanaryNameField, CanaryDbSecret, CanaryInvite })
                        if (Contains(bytes, Utf8(s)))
                            onDisk.Add(Path.GetFileName(file) + " holds " + s);
                    foreach (KeyValuePair<string, byte[]> t in tokens)
                    {
                        if (Contains(bytes, t.Value))
                            onDisk.Add(Path.GetFileName(file) + " holds raw token " + t.Key);
                        foreach (string sp in Spellings(t.Value))
                            if (Contains(bytes, Utf8(sp)))
                                onDisk.Add(Path.GetFileName(file) + " holds token " + t.Key + " as text");
                    }
                    if (Contains(bytes, rig.PepperBytes))
                        onDisk.Add(Path.GetFileName(file) + " holds the pepper");
                }
                TestContext.Out.WriteLine(where + ": disk (" + disk + "): " + (onDisk.Count == 0 ? "no secret in any file" : string.Join("; ", onDisk)));
                CollectionAssert.IsEmpty(onDisk, where + ": a secret was written to disk");
            }
        }

        [Test]
        public void Verify_L1F12_Canary_LocalFileDatabaseOnDisk_NoPasswordTokenPepperOrDatabaseSecretAnywhere()
        {
            string dir = Path.Combine(Path.GetTempPath(), "smL1canary-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var rig = new Rig(LocalFileDatabase.Open(dir)))
                {
                    var tokens = new Dictionary<string, byte[]>();
                    Drive(rig, tokens);
                    Search(rig, "local file", tokens, dir, new List<string>());
                }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        [Test]
        public void Verify_L1F13_TheServersOwnLogLines_NeverCarryAFragmentOfASecretQuotedByADatabaseDriverException()
        {
            // The Unity console sink scrubs "password=..." (ConsoleLine), but the producer does not: AccountService.Unavailable puts the driver's exception text in AccountResult.Evidence, the session handler writes it as the
            // "detail" field cut to 96 characters (LogSanitizer.Field escapes control characters, it does not scrub). Any other sink (the hub's console, a file sink, a log shipper) receives a PART of the secret.
            using (var rig = new Rig(LocalFileDatabase.OpenInMemory()))
            {
                var tokens = new Dictionary<string, byte[]>();
                Drive(rig, tokens);
                string[] fragments = rig.Sink.Raw.Where(l => l.IndexOf("CANARY", StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                TestContext.Out.WriteLine("raw sink lines holding a fragment: " + fragments.Length + (fragments.Length > 0 ? "; e.g. " + fragments[0] : ""));
                CollectionAssert.IsEmpty(fragments, "a database exception that quotes its connection settings leaks the start of the password into every log sink that is not ConsoleLine");
            }
        }

        [Test]
        public void Verify_L1F12_Canary_PostgreSql_NoPasswordTokenPepperOrDatabaseSecretAnywhere()
        {
            string connection = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(connection) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to run");
            SqlCharacterDatabase.DropAll(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection });
            using (var rig = new Rig(new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = connection })))
            {
                var tokens = new Dictionary<string, byte[]>();
                Drive(rig, tokens);
                Search(rig, "postgresql", tokens, null, new List<string>());
                // the tables are LEFT in place: the caller dumps them (pg_dump) and searches the dump for "CANARY" and for the tokens' hex/base64
                TestContext.Out.WriteLine("postgresql: token t0 hex " + Hex.Encode(tokens["t0"]) + " t3 hex " + Hex.Encode(tokens["t3"]) + " pepper hex " + Hex.Encode(rig.PepperBytes));
            }
        }

        [Test]
        public void Verify_L1F12_Canary_SqliteOnDisk_NoPasswordTokenPepperOrDatabaseSecretAnywhere()
        {
            if (!SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                Assert.Ignore("No SQLite driver");
            string dir = Path.Combine(Path.GetTempPath(), "smL1canary-sql-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using (var rig = new Rig(new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + Path.Combine(dir, "canary.db") })))
                {
                    var tokens = new Dictionary<string, byte[]>();
                    Drive(rig, tokens);
                    Search(rig, "sqlite", tokens, dir, new List<string>());
                }
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
    }
}
#endif
