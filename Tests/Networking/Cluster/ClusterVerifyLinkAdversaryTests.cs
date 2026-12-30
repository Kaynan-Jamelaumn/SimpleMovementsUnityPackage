#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;
using TestCompat = SimpleMovements.TestSupport.TestCompat;

namespace GameNet.Tests
{
    /// <summary>
    /// SECOND-ROUND adversarial verification of the node link wire (Link folder), written after the first round (ClusterVerifyWire*Tests) and kept separate from it. Every test asserts the behaviour a professional backend
    /// needs: a test that FAILS today names a defect (the comment says what, where and how to fix it); a test that passes is a regression pin for something that was attacked and held. Nothing here weakens a production check.
    /// Tests are named Verify_*.
    /// </summary>
    public class ClusterVerifyLinkAdversaryTests
    {
        private const string HexDigits = "0123456789abcdef";

        private static string Hex32(int seed)
        {
            var r = new Random(seed);
            var sb = new StringBuilder(32);
            for (int i = 0; i < 32; i++)
                sb.Append(HexDigits[r.Next(16)]);
            return sb.ToString();
        }

        private static string Nul(string before, string after) => before + (char)0 + after;

        // ================================================================================================ A. text the wire accepts but the storage cannot hold
        /// <summary>
        /// DEFECT (major). A section's text is validated as strict UTF-8 only (ModelCodec.SectionBytes / ReadSection / CheckSet), so U+0000 crosses the wire in every save (RpcSave, RpcRelease.finalSet, RpcSaveMany items,
        /// RpcBeginTransfer.finalSet). PostgreSQL's TEXT type cannot hold U+0000: the provider throws (22021) and SqlCharacterDatabase.InTransaction turns it into DbUnavailableException; see the next test for what that does to the
        /// hub. A game's JSON escapes U+0000 as \u0000, so no honest node ever sends a raw one: refuse it where hostile text enters (ModelCodec: Check.Utf8 / SectionBytes), and answer Invalid in SectionPolicy.CheckSet as well.
        /// </summary>
        [Test]
        public void Verify_SectionTextWithANulIsRefusedByTheWire()
        {
            var token = new LinkToken(Hex32(1), "city", 3);
            SaveSet Poison() => new SaveSet { Nonce = "n-1", Sections = { ["inventory"] = Nul("{\"a\":\"", "\"}") } };

            // and the READER (hand-made bytes, so no constructor is involved): a hostile node does not use our encoder
            var w = new FrameWriter();
            w.String("n-1", 64).VarUInt(1).String("inventory", 64).Bool(true);
            byte[] text = Encoding.UTF8.GetBytes(Nul("{\"a\":\"", "\"}"));
            w.Bytes(text, text.Length);
            byte[] bytes = w.ToArray();

            TestCompat.Multiple(() =>
            {
                Assert.Throws<ProtocolException>(() => new RpcSave(token, 1, Poison()), "RpcSave");
                Assert.Throws<ProtocolException>(() => new RpcRelease(token, 1, Poison()), "RpcRelease.finalSet");
                Assert.Throws<ProtocolException>(() => new RpcBeginTransfer(token, 1, Poison(), "dungeon-1", "run:" + Hex32(2)), "RpcBeginTransfer.finalSet");
                Assert.Throws<ProtocolException>(() => new RpcSaveMany(new[] { new LinkSaveItem(token, 1, Poison()) }), "RpcSaveMany");
                Assert.Throws<ProtocolException>(() => ModelCodec.ReadSaveSet(new FrameReader(bytes)), "ModelCodec.ReadSaveSet decodes a section with U+0000");
            });
        }

        /// <summary>
        /// DEFECT (major, needs PostgreSQL: SM_TEST_POSTGRES; skipped otherwise). The real consequence of the test above, end to end through the hub's database layer: a compromised node that holds ONE lease sends five saves
        /// with U+0000 in a section; each makes PostgreSQL fail, the provider says DbUnavailableException, PooledCharacterDatabase counts it as a CONNECTION failure (PooledCharacterDatabase.cs: <c>it.Error is DbUnavailableException</c>)
        /// and the lane's circuit breaker OPENS: every other node's calls on that lane (renewals, saves, accepts: 1/K of all players) now fail with Unavailable. Honest limits of the attack: the breaker opens after 5 CONSECUTIVE lane failures and
        /// any success resets the count, and the pool serves callers round robin, so on a busy lane another node's successful call lands between the poisoned ones: the attack needs a quiet lane (night, a small deployment, K large against
        /// few players); it can then be repeated every cool-down (5 requests per 2.5 s). Every poisoned call also costs the hub a failed PostgreSQL transaction and makes an honest-looking node retry the same save forever (E4: Unavailable is
        /// retry-with-backoff). This is "a hostile game server degrades the hub" with a 40-byte payload. Fix: the codec refuses U+0000 (previous test), the provider answers a text it cannot store with DbStatus.Invalid (never an exception), and
        /// the breaker only counts failures that are about the CONNECTION (the pool cannot tell a poison statement from a dead link when everything is DbUnavailableException).
        /// </summary>
        [Test]
        public void Verify_ANulInASectionCannotOpenTheDatabaseBreakerOfOtherPlayers()
        {
            string pg = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            if (string.IsNullOrEmpty(pg) || !SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                Assert.Ignore("Set SM_TEST_POSTGRES to run this test against PostgreSQL.");
            var options = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = pg };
            SqlCharacterDatabase.DropAll(options);
            var pool = new PooledCharacterDatabase(i => new SqlCharacterDatabase(options), new PoolOptions { Lanes = 1, BreakerFailures = 5, BreakerOpenMs = 60_000, BreakerJitterMs = 0, OpDeadlineMs = 10_000 });
            try
            {
                long now = 1_700_000_000_000;
                long generation = pool.RegisterIncarnation("city-1", Ids.New(), 0, now).Value.Generation;
                var host = new HostRef("city-1", generation, "city");
                AccountRecord mallory = pool.CreateAccount("mallory", "hash", now).Value;
                AccountRecord victim = pool.CreateAccount("victim", "hash", now).Value;
                CharacterRecord x = pool.CreateCharacter(mallory.Id, "Mal", new Dictionary<string, string> { ["inventory"] = "{}" }, 0, now).Value;
                CharacterRecord y = pool.CreateCharacter(victim.Id, "Vic", new Dictionary<string, string> { ["inventory"] = "{}" }, 0, now).Value;
                LeaseGrant gx = pool.AcquireLease(x.Id, mallory.Id, host, now, 30_000).Value;
                LeaseGrant gy = pool.AcquireLease(y.Id, victim.Id, host, now, 30_000).Value;

                int unavailable = 0;
                for (int i = 0; i < 6; i++)
                {
                    try
                    {
                        DbResult<long> r = pool.Save(gx.Token, gx.Record.Version, new SaveSet { Nonce = Ids.New(), Sections = { ["inventory"] = Nul("a", "b") } }, now, 30_000);
                        if (r.Status == DbStatus.Unavailable)
                            unavailable++;
                    }
                    catch (DbUnavailableException)
                    {
                        unavailable++;
                    }
                }
                TestContext.Progress.WriteLine("VPOISON " + unavailable + " of 6 poisoned saves answered Unavailable; breaker state " + pool.GetBreakerState(0));

                DbStatus renew;
                try
                {
                    renew = pool.RenewLease(gy.Token, now + 1000, 30_000);
                }
                catch (DbUnavailableException)
                {
                    renew = DbStatus.Unavailable;
                }
                TestContext.Progress.WriteLine("VPOISON an honest player's renewal on the same lane answered " + renew);
                TestCompat.Multiple(() =>
                {
                    Assert.AreNotEqual(BreakerState.Open, pool.GetBreakerState(0), "one node's poison text opened the breaker of the whole lane");
                    Assert.AreEqual(DbStatus.Ok, renew, "an honest player's lease renewal on the same lane failed because of another node's poison text");
                });
            }
            finally
            {
                pool.Dispose();
            }
        }

        /// <summary>
        /// DIFFERENTIAL over the storage providers: text that the wire accepts (strict UTF-8 of any code point, control characters and U+FEFF, U+FFFE, U+FFFF, U+2028 included) must be stored EXACTLY and read back exactly, also from the
        /// write-ahead log after a restart, or be refused with a status: never an exception, never a changed text. The in-memory provider, the on-disk WAL provider (closed and reopened), SQLite and (with SM_TEST_POSTGRES) PostgreSQL are
        /// compared. Fails today for exactly one input on one provider (U+0000 on PostgreSQL: the defect of the tests above), which this test names; everything else holds.
        /// </summary>
        [Test]
        public void Verify_WireLegalSectionTextIsStoredExactlyByEveryProvider()
        {
            var texts = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("nul", Nul("a", "b")),
                new KeyValuePair<string, string>("only nul", ((char)0).ToString()),
                new KeyValuePair<string, string>("bom first", (char)0xfeff + "x"),
                new KeyValuePair<string, string>("noncharacters", "a" + (char)0xffff + (char)0xfffe + "b"),
                new KeyValuePair<string, string>("line separator", "a" + (char)0x2028 + (char)0x2029 + "b"),
                new KeyValuePair<string, string>("crlf and lone cr", "a\r\nb\rc\n"),
                new KeyValuePair<string, string>("controls", "a" + (char)1 + (char)7 + (char)27 + (char)0x7f + (char)0x85 + "b"),
                new KeyValuePair<string, string>("astral", "a" + char.ConvertFromUtf32(0x1F600) + char.ConvertFromUtf32(0x10FFFF) + "b"),
                new KeyValuePair<string, string>("json escapes", "{\"a\":\"\\u0000\\n\\\"\"}"),
                new KeyValuePair<string, string>("empty", ""),
                new KeyValuePair<string, string>("trailing spaces", "a  \t "),
            };
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vlens-wal-" + Guid.NewGuid().ToString("N"));
            string sqliteFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vlens-" + Guid.NewGuid().ToString("N") + ".db");
            string pg = Environment.GetEnvironmentVariable("SM_TEST_POSTGRES");
            var problems = new List<string>();

            void Run(string provider, Func<ICharacterDatabase> open, Func<ICharacterDatabase> reopen)
            {
                foreach (KeyValuePair<string, string> t in texts)
                {
                    ICharacterDatabase db = open();
                    try
                    {
                        long now = 1_700_000_000_000;
                        long gen = db.RegisterHost("city-1", now);
                        var host = new HostRef("city-1", gen, "city");
                        AccountRecord a = db.CreateAccount("acct", "hash", now).Value;
                        CharacterRecord c = db.CreateCharacter(a.Id, "Aria", new Dictionary<string, string> { ["inventory"] = "{}" }, 0, now).Value;
                        LeaseGrant g = db.AcquireLease(c.Id, a.Id, host, now, 30_000).Value;
                        DbResult<long> save;
                        try
                        {
                            save = db.Save(g.Token, g.Record.Version, new SaveSet { Nonce = Ids.New(), Sections = { ["inventory"] = t.Value } }, now, 30_000);
                        }
                        catch (Exception e)
                        {
                            problems.Add(provider + " / " + t.Key + ": THROWS " + e.GetType().Name + " (" + e.Message.Split('\n')[0] + ")");
                            continue;
                        }
                        if (save.Status != DbStatus.Ok)
                        {
                            if (save.Status == DbStatus.Unavailable)
                                problems.Add(provider + " / " + t.Key + ": answered Unavailable");
                            continue;
                        }
                        string back = db.GetCharacter(c.Id).Sections["inventory"].Data;
                        if (back != t.Value)
                            problems.Add(provider + " / " + t.Key + ": stored text differs (length " + t.Value.Length + " -> " + back.Length + ")");
                        if (reopen != null)
                        {
                            db.Dispose();
                            db = reopen();
                            string again = db.GetCharacter(c.Id).Sections["inventory"].Data;
                            if (again != t.Value)
                                problems.Add(provider + " / " + t.Key + ": text differs after a restart (length " + t.Value.Length + " -> " + again.Length + ")");
                        }
                    }
                    finally
                    {
                        db.Dispose();
                    }
                }
            }

            try
            {
                Run("memory", () => LocalFileDatabase.OpenInMemory(), null);
                int n = 0;
                Run("wal-on-disk", () => LocalFileDatabase.Open(folder + (++n), new LocalFileOptions { FlushToDisk = false }), null);
                // restart variant: one folder per text, closed and reopened
                int m = 0;
                string current = null;
                Run("wal-on-disk-reopened", () => LocalFileDatabase.Open(current = folder + "r" + (++m), new LocalFileOptions { FlushToDisk = false }), () => LocalFileDatabase.Open(current, new LocalFileOptions { FlushToDisk = false }));
                if (SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.Sqlite))
                {
                    int k = 0;
                    Run("sqlite", () => new SqlCharacterDatabase(new SqlOptions { Dialect = SqlDialectKind.Sqlite, ConnectionString = "Data Source=" + sqliteFile + (++k) }), null);
                }
                if (!string.IsNullOrEmpty(pg) && SqlCharacterDatabase.IsDriverAvailable(SqlDialectKind.PostgreSql))
                {
                    var options = new SqlOptions { Dialect = SqlDialectKind.PostgreSql, ConnectionString = pg };
                    Run("postgresql", () =>
                    {
                        SqlCharacterDatabase.DropAll(options);
                        return new SqlCharacterDatabase(options);
                    }, null);
                }
            }
            finally
            {
                try { foreach (string d in System.IO.Directory.GetDirectories(System.IO.Path.GetTempPath(), "vlens-wal-*")) System.IO.Directory.Delete(d, true); } catch (Exception) { }
                try { foreach (string f in System.IO.Directory.GetFiles(System.IO.Path.GetTempPath(), "vlens-*.db*")) System.IO.File.Delete(f); } catch (Exception) { }
            }
            TestContext.Progress.WriteLine("VSTORE " + (problems.Count == 0 ? "every provider stored every text exactly" : string.Join("; ", problems)));
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        /// <summary>
        /// REGRESSION PIN (passes today). The handshake phase has its own copy of the Shutdown reasons (HandshakeShutdownReason) next to the link's (ShutdownReason); both are written as the byte after 0x83 and read by different
        /// decoders. Nothing tied them: a member added to one would silently break the other (a node that reads the handshake copy of a reason the hub sent from the link's, or the reverse).
        /// </summary>
        [Test]
        public void Verify_TheHandshakeShutdownReasonsAreTheLinkShutdownReasons()
        {
            var link = new List<string>();
            foreach (object o in Enum.GetValues(typeof(ShutdownReason)))
                link.Add(o + "=" + Convert.ToInt32(o, CultureInfo.InvariantCulture));
            var handshake = new List<string>();
            foreach (object o in Enum.GetValues(typeof(HandshakeShutdownReason)))
                handshake.Add(o + "=" + Convert.ToInt32(o, CultureInfo.InvariantCulture));
            link.Sort(StringComparer.Ordinal);
            handshake.Sort(StringComparer.Ordinal);
            CollectionAssert.AreEqual(link, handshake);
            Assert.AreEqual((byte)LinkOpcode.Shutdown, HandshakeOps.Shutdown);
            foreach (ShutdownReason r in Enum.GetValues(typeof(ShutdownReason)))
            {
                byte[] viaLink = LinkCodec.Encode(new LinkShutdown(r));
                Assert.AreEqual(((HandshakeShutdownReason)(byte)r), HandshakeCodec.DecodeShutdown(viaLink).Reason, "a link Shutdown is read by the handshake decoder as the same reason");
            }
        }

        /// <summary>
        /// DEFECT (design, minor to major depending on the hub). A <c>ResolveRequest</c> is Control class, a Save/Release is Save class and the sender serves classes strictly in order (LinkMessageSender.DequeueLocked), so the question
        /// "what became of request N?" is delivered BEFORE request N itself whenever N is still waiting in the node's queue or is a chunked message under way: precisely the situation in which a node sends it (no answer after T_rpc: the
        /// hub reads slowly, the link is congested, a 4 MiB trade is ahead in the same class). The hub then sees Resolve(N) for an id it has never heard of and cannot tell "overtaken, still coming" from "I restarted and forgot":
        /// 'Unknown' makes the node run its reconcile read (GetCharacterHeader, Accept class: it overtakes the Save as well) and, finding nothing, resend a non-idempotent write while the original is still on its way;
        /// 'NotExecuted and tombstone' (spec E3) is safe only if the hub tombstones ids it has not yet seen. Nothing on the wire carries what the hub would need (a per-link send counter). Fix: a ResolveRequest travels in the class
        /// of the request it asks about (the node knows the operation), so it can never pass it; or the Resolve carries the highest id sent on this link.
        /// </summary>
        [Test]
        public void Verify_AResolveRequestNeverArrivesBeforeTheRequestItAsksAbout()
        {
            var token = new LinkToken(Hex32(9), "city", 3);
            foreach (int sectionChars in new[] { 2_000, 150_000 }) // one record, and a chunked message
            {
                var set = new SaveSet { Nonce = "n-5", Sections = { ["inventory"] = new string('x', sectionChars) } };
                var save = new LinkRequest(5, 5000, 0, new RpcSave(token, 1, set));
                var resolve = new LinkResolveRequest(5);
                var sender = new LinkMessageSender(ClusterLimits.MaxMessageBytes, 64L * 1024 * 1024, 1000);
                Assert.AreEqual(EnqueueResult.Queued, sender.Enqueue(LinkCodec.Encode(save), (LinkPriority)(int)save.TrafficClass));
                Assert.AreEqual(EnqueueResult.Queued, sender.Enqueue(LinkCodec.Encode(resolve), (LinkPriority)(int)resolve.TrafficClass));
                var receiver = new LinkMessageReceiver(ClusterLimits.MaxMessageBytes);
                var arrival = new List<LinkOpcode>();
                byte[] record;
                while ((record = sender.TryDequeue()) != null)
                {
                    byte[] message = receiver.Accept(record);
                    if (message != null)
                        arrival.Add((LinkOpcode)message[0]);
                }
                Assert.AreEqual(new[] { LinkOpcode.Request, LinkOpcode.ResolveRequest }, arrival.ToArray(),
                    "with a " + sectionChars + " character section the hub receives " + string.Join(", then ", arrival) + " although the Request was queued first (classes " + save.TrafficClass + " and " + resolve.TrafficClass + ")");
            }
        }

        // ================================================================================================ B. free text from a node that reaches a client
        /// <summary>
        /// DEFECT (major). LinkEnterResult.Message is free text (printable, up to 240 characters) written by the NODE. The hub hands it to the account gateway (IAccountGateway.ReportEnter(connKey, ok, message)) which seals it into
        /// the client's EnterResult over the client's secure channel (AccountSessionHandler.ReportEnter -> AccountCodec.EnterResult, only truncated, never replaced). The client pinned the HUB's key and trusts what arrives on that
        /// channel, so a compromised game server can show a player hub-authenticated text on the character screen ("Session expired: re-enter your password at ..."). DESIGN2 section 5 says client-visible errors are enum
        /// codes only. Fix: the node sends a closed reason code (enum), the hub maps it to its own text.
        /// </summary>
        [Test]
        public void Verify_AnEnterResultFromANodeCarriesNoFreeTextForThePlayer()
        {
            var texts = new List<string>();
            foreach (PropertyInfo p in typeof(LinkEnterResult).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (p.PropertyType == typeof(string))
                    texts.Add(p.Name);
            Assert.IsEmpty(texts, "LinkEnterResult carries node-written text to the player: " + string.Join(",", texts));
        }

        // ================================================================================================ C. timing: relations that let an unsafe budget validate
        /// <summary>
        /// DEFECT (minor). ClusterTiming.ForNode(lease, renew, hb, rpc) copies the four values the hub announces in Welcome and leaves every HUB-ONLY value (T_dead, slack, reconnect cap, hub start...) at its default. A hub whose
        /// own budget is valid (here: a 60 s lease with T_dead 70 s, which its operator had to raise, as the doc says) therefore announces values for which the node's Validate() reports 'dead-min' although the node does not use
        /// T_dead at all. The first-round finding Verify_AWelcomeThatBreaksTheTimingBudget... proposes that the node validates what the hub announces through exactly this method: it would refuse every hub that does not run the
        /// defaults. Fix: ForNode must set the hub-only values to the least restrictive consistent ones (DeadMs = MinDeadMs) or the node must validate only the node-side rules.
        /// </summary>
        [Test]
        public void Verify_TheNodesViewOfALegalHubTimingIsLegal()
        {
            var hub = new ClusterTiming { LeaseMs = 60_000, RenewMs = 20_000 };
            hub.DeadMs = (int)hub.MinDeadMs + 1000;
            Assert.IsEmpty(hub.Validate(), "the hub's own timing is the control: it is consistent");
            ClusterTiming node = ClusterTiming.ForNode(hub.LeaseMs, hub.RenewMs, hub.HeartbeatMs, hub.RpcMs);
            List<TimingViolation> v = node.Validate();
            Assert.IsEmpty(v, "the node's view of a consistent hub is inconsistent: " + string.Join("; ", v));
        }

        /// <summary>
        /// DEFECT (minor, same root cause). The restart relation (RuleRestartBudget: reconnect cap + hub start + authentication must fit T_freeze - T_renew - pump) needs eight numbers, Welcome announces four (T_lease, T_renew, T_hb,
        /// T_rpc) and the node's reconnect cap is its OWN option (SecureTcpOptions.ReconnectCapMs, default 10 s) that nothing derives from them. A hub run with a 30 s lease and a tuned budget (cap 4 s, start 3 s, auth 2 s: valid) is
        /// joined by nodes that use the default cap and then have 10 + 3 + 2 = 15 s of reconnect against a restart tolerance of 13 s: the promise "a hub restart is invisible" is broken by a number the hub cannot tell the node.
        /// Fix: Welcome carries the cap (or the node clamps its own cap to what the announced lease allows) and ForNode takes it.
        /// </summary>
        [Test]
        public void Verify_TheNodesReconnectCapFollowsTheHubsLeaseNotItsOwnDefault()
        {
            var hub = new ClusterTiming { LeaseMs = 30_000, RenewMs = 10_000, ReconnectCapMs = 4_000, HubStartMs = 3_000, AuthMs = 2_000 };
            Assert.IsEmpty(hub.Validate(), "the hub's tuned budget is the control: it is consistent");
            var node = new SecureTcpOptions();
            long needed = node.ReconnectCapMs + hub.HubStartMs + hub.AuthMs;
            Assert.LessOrEqual(needed, hub.RestartToleranceMs, "a node with the default options needs " + needed + " ms to reconnect, the announced lease tolerates " + hub.RestartToleranceMs + " ms");
        }

        /// <summary>
        /// DEFECT (minor, safety relation). RuleDeadMin requires T_dead >= T_freeze + 2 x T_rpc + slack, where slack is a free constant (default 4 s) NOT tied to the clock-rate error or the pump latency, both of which grow with
        /// T_freeze. The node may act until its freeze time measured on ITS clock, which in the hub's time is at least T_freeze x (1 + skew) + pump (first-order bound, valid whichever way the ppm is defined; the node's clock being slow by 'skew'). The hub may declare the node dead
        /// (and void its leases by a generation bump when a process registers) at T_dead after the last message it heard, which is not earlier than the node's last proof of authority. With every other value at its default and a
        /// one-hour lease Validate() accepts a T_dead that is 15 s SHORTER than the node's last possible action: a split-brain window the relation was written to exclude. Fix: MinDeadMs must include the skew and the pump
        /// (ceil(T_freeze x (1 + ppm/1e6)) + pump + 2 x T_rpc), or SlackMs must be derived from them.
        /// </summary>
        [Test]
        public void Verify_ValidateNeverAcceptsADeadLimitBeforeTheNodesLastPossibleAction()
        {
            var t = new ClusterTiming { LeaseMs = 3_600_000 };
            t.DeadMs = (int)t.MinDeadMs;
            double lastAction = t.FreezeMs * (1.0 + t.ClockSkewPpm / 1e6) + t.PumpMs; // the first-order bound: it holds under either reading of the ppm
            bool validates = t.Validate().Count == 0;
            TestContext.Progress.WriteLine("VTIMING lease " + t.LeaseMs + ": T_dead " + t.DeadMs + " ms, the node's last possible action " + Math.Round(lastAction) + " ms after its last proof; Validate() " + (validates ? "accepts" : "refuses"));
            Assert.IsTrue(!validates || t.DeadMs >= lastAction, "Validate() accepts T_dead " + t.DeadMs + " ms although a node with a " + t.ClockSkewPpm + " ppm slow clock and a " + t.PumpMs + " ms late pump may still act " + Math.Round(lastAction) + " ms after its last proof");
        }

        /// <summary>
        /// DEFECT (minor, definition-dependent, same family). RuleFreezeMargin charges the clock-rate error as T_freeze x ppm / 1e6. That is exact only if ppm is the hub's rate relative to the NODE's clock (hub/node - 1); if it is the node's
        /// error relative to the hub (1 - node/hub), which is how ClusterTiming.ClockSkewPpm reads ("the relative error between a node and the hub"), a node whose clock is slow by ppm stops acting after T_freeze / (1 - ppm/1e6) of hub time
        /// and the allowance is too small by that factor. ClockSkewPpm may be up to 1,000,000 (MaxSkewPpm), so with a 400 s lease and 20% Validate() accepts a budget in which the node acts 1 s after the hub's lease has ended. Fix: say
        /// which way ppm is defined in the doc comment, use SkewAllowanceMs = ceil(T_freeze x ppm / (1e6 - ppm)) for the pessimistic reading, and cap MaxSkewPpm well below 1e6 (say 100,000).
        /// </summary>
        [Test]
        public void Verify_ValidateChargesTheClockRateErrorExactly()
        {
            var t = new ClusterTiming { LeaseMs = 400_000, RenewMs = 60_000, ClockSkewPpm = 200_000 };
            t.DeadMs = (int)t.MinDeadMs + 120_000;
            double lastActionInHubTime = t.FreezeMs / (1.0 - t.ClockSkewPpm / 1e6) + t.PumpMs;
            bool validates = t.Validate().Count == 0;
            Assert.IsTrue(!validates || lastActionInHubTime <= t.LeaseMs, "Validate() accepts a budget in which the node may act " + Math.Round(lastActionInHubTime) + " ms after its last proof but the hub's lease ends after " + t.LeaseMs + " ms");
        }

        /// <summary>
        /// REGRESSION PIN (passes today): Validate(), Describe() and ThrowIfInvalid() never throw, whatever the values (int extremes included), and a budget with any value outside its range is never reported as consistent.
        /// The arithmetic is 64-bit; 200,000 random vectors, a third of them made of int.MinValue / -1 / 0 / int.MaxValue.
        /// </summary>
        [Test]
        public void Verify_TimingValidationNeverThrowsAndNeverAcceptsAnOutOfRangeValue()
        {
            var r = new Random(20261127);
            int[] extremes = { int.MinValue, -1, 0, 1, 2, 999, 1_000, 86_400_000, 86_400_001, int.MaxValue };
            int Pick() => r.Next(3) == 0 ? extremes[r.Next(extremes.Length)] : r.Next(0, 3) == 0 ? r.Next(-1000, 200_000) : r.Next(1, 120_000);
            for (int i = 0; i < 200_000; i++)
            {
                var t = new ClusterTiming
                {
                    LeaseMs = Pick(), RenewMs = Pick(), RpcMs = Pick(), HeartbeatMs = Pick(), DeadMs = Pick(), SlackMs = Pick(), ReconnectCapMs = Pick(), HubStartMs = Pick(), AuthMs = Pick(),
                    PumpMs = Pick(), ClockSkewPpm = Pick(), RedirectTtlMs = Pick(), ClientReconnectMs = Pick(), TransferTtlMs = Pick(), DbOpDeadlineMs = Pick(),
                };
                List<TimingViolation> v;
                try
                {
                    v = t.Validate();
                    t.Describe();
                    if (v.Count != 0)
                        Assert.Throws<InvalidOperationException>(() => t.ThrowIfInvalid());
                    else
                        t.ThrowIfInvalid();
                }
                catch (Exception e) when (!(e is AssertionException))
                {
                    Assert.Fail("iteration " + i + ": " + e.GetType().Name + " for lease " + t.LeaseMs + " renew " + t.RenewMs + " rpc " + t.RpcMs + " hb " + t.HeartbeatMs + " dead " + t.DeadMs);
                    return;
                }
                bool inRange = t.LeaseMs >= 1 && t.RenewMs >= 1 && t.RpcMs >= 1 && t.HeartbeatMs >= 1 && t.DeadMs >= 1 && t.SlackMs >= 0 && t.ReconnectCapMs >= 1 && t.HubStartMs >= 0 && t.AuthMs >= 1 && t.PumpMs >= 0
                    && t.ClockSkewPpm >= 0 && t.RedirectTtlMs >= 1 && t.ClientReconnectMs >= 0 && t.TransferTtlMs >= 1 && t.DbOpDeadlineMs >= 1
                    && t.LeaseMs <= ClusterTiming.MaxBaseMs && t.RenewMs <= ClusterTiming.MaxBaseMs && t.RpcMs <= ClusterTiming.MaxBaseMs && t.HeartbeatMs <= ClusterTiming.MaxBaseMs && t.DeadMs <= ClusterTiming.MaxBaseMs
                    && t.SlackMs <= ClusterTiming.MaxBaseMs && t.ReconnectCapMs <= ClusterTiming.MaxBaseMs && t.HubStartMs <= ClusterTiming.MaxBaseMs && t.AuthMs <= ClusterTiming.MaxBaseMs && t.PumpMs <= ClusterTiming.MaxBaseMs
                    && t.ClockSkewPpm <= ClusterTiming.MaxSkewPpm && t.RedirectTtlMs <= ClusterTiming.MaxBaseMs && t.ClientReconnectMs <= ClusterTiming.MaxBaseMs && t.TransferTtlMs <= ClusterTiming.MaxBaseMs
                    && t.DbOpDeadlineMs <= ClusterTiming.MaxBaseMs;
                if (!inRange)
                    Assert.IsNotEmpty(v, "iteration " + i + ": a value outside its range was accepted");
            }
        }

        // ================================================================================================ D. two numbers for one role; ids that cannot be realms
        /// <summary>
        /// DEFECT (minor, latent fail-open). The transport authenticates a node as <c>NodeRole</c> (None 0, City 1, Dungeon 2, Zone 3) and the link's ACL takes a <c>LinkRole</c> (City 1, Dungeon 2, Zone 4: bit flags). There is no
        /// conversion function anywhere; the obvious cast <c>(LinkRole)(int)node.Role</c> maps a zone node to City|Dungeon (3), and a role that never got set maps to LinkRole.None, which first-round finding
        /// Verify_DecodeFromNodeRefusesARoleOfNone shows is accepted by every ACL check. Two enumerations for one concept must agree numerically or be converted in ONE place (LinkAcl.FromNodeRole).
        /// </summary>
        [Test]
        public void Verify_NodeRoleAndLinkRoleAgreeNumerically()
        {
            Assert.AreEqual((int)NodeRole.City, (int)LinkRole.City, "city");
            Assert.AreEqual((int)NodeRole.Dungeon, (int)LinkRole.Dungeon, "dungeon");
            Assert.AreEqual((int)NodeRole.Zone, (int)LinkRole.Zone, "zone: NodeRole.Zone is " + (int)NodeRole.Zone + ", LinkRole.Zone is " + (int)LinkRole.Zone + " (a cast gives " + (LinkRole)(int)NodeRole.Zone + ")");
        }

        /// <summary>
        /// DEFECT (minor, latent). A run id may be any identifier of up to 64 characters on the wire (PrepareRun, RunReady, RunEnded, NodeReport, BeginTransfer, GatewayEvent), but the dungeon's realm is
        /// RealmIds.Dungeon(runId) = "dungeon:" + runId and a realm (LinkToken.Realm, HostRef.Realm) may only be 64 characters: a run id of 57 to 64 characters passes PrepareRun and then the node can never build a token for its
        /// own characters (every save, renewal and release is refused at construction). The hub's own ids ("run:" + 32 hex) are 36 characters, so only a hub bug or a hostile node reaches it, but the limits must be derived from
        /// each other. Fix: cap run ids at 64 - len("dungeon:") = 56, or better refuse anything that is not exactly "run:" + 32 lower-case hex.
        /// </summary>
        [Test]
        public void Verify_EveryRunIdTheWireAcceptsYieldsARealmTheWireAccepts()
        {
            var bad = new List<int>();
            for (int n = 1; n <= ClusterLimits.MaxIdChars; n++)
            {
                string runId = new string('r', n);
                try
                {
                    new LinkPrepareRun(runId, "crypt", new[] { "p1" }, 1, 1000);
                }
                catch (ProtocolException)
                {
                    continue; // the wire refuses this run id: fine
                }
                try
                {
                    new LinkToken(Hex32(5), RealmIds.Dungeon(runId), 1);
                }
                catch (ProtocolException)
                {
                    bad.Add(n);
                }
            }
            Assert.IsEmpty(bad, "run ids of these lengths pass PrepareRun but give a realm the wire refuses: " + string.Join(",", bad));
        }

        // ================================================================================================ E. enumeration numbers are not pinned by the existing tests
        /// <summary>
        /// REGRESSION PIN (passes today), kept as a second, independent line of defence. The small enumerations are already frozen by ClusterLinkAclTests.TheFrozenNumbersOfTheSmallEnumerations (a first version of this test claimed
        /// they were not: the mutation experiment disproved it, see the report); what that test does not tie are the WireEnums MAPPINGS of the persistence enumerations (DbStatus, LeaseState, TransferState, RunState, TransferResolution)
        /// and the golden bytes pin 'Ok' only, so a renumbered DbStatus.Held would pass every test but a hand-checked CLUSTER_WIRE.md. This table is typed from CLUSTER_WIRE.md section 6; a change here needs a ProtocolVersion bump.
        /// </summary>
        [Test]
        public void Verify_EveryNumberOfEveryWireEnumerationIsPinned()
        {
            void Pin<T>(params object[] pairs) where T : struct, Enum
            {
                Assert.AreEqual(pairs.Length / 2, Enum.GetValues(typeof(T)).Length, typeof(T).Name + ": a member was added or removed");
                for (int i = 0; i < pairs.Length; i += 2)
                    Assert.AreEqual(Convert.ToInt32(pairs[i + 1], CultureInfo.InvariantCulture), Convert.ToInt32(Enum.Parse(typeof(T), (string)pairs[i]), CultureInfo.InvariantCulture), typeof(T).Name + "." + pairs[i]);
            }

            Pin<RpcOp>("AcquireLease", 1, "RenewLease", 2, "Save", 3, "Release", 4, "SaveMany", 5, "BeginTransfer", 6, "AcceptTransfer", 7, "AbortTransfer", 8, "GetCharacterHeader", 9, "Report", 10, "AllocateRun", 11);
            Pin<RpcOutcome>("Executed", 1, "NotExecuted", 2, "InFlight", 3, "Expired", 4, "Busy", 5, "Refused", 6);
            Pin<RefuseReason>("None", 0, "Frozen", 1, "NotHeld", 2, "Role", 3, "Draining", 4, "Maintenance", 5, "Invalid", 6, "Budget", 7);
            Pin<ResolveState>("Executed", 1, "NotExecuted", 2, "InFlight", 3, "Unknown", 4);
            Pin<ShutdownReason>("Fenced", 1, "Drain", 2, "Maintenance", 3, "Revoked", 4, "HubStopping", 5);
            Pin<AllocateOutcome>("Ok", 1, "NoCapacity", 2, "Refused", 3, "Unknown", 4);
            Pin<AllocateRefusal>("None", 0, "MemberNotConnected", 1, "MemberInRun", 2, "BadPreset", 3, "Draining", 4, "Maintenance", 5, "Budget", 6);
            Pin<RunEndKind>("Completed", 1, "Failed", 2, "Left", 3, "Empty", 4);
            Pin<ReportKind>("Evidence", 1, "ConservationDelta", 2, "ClientAbuse", 3, "NodeAnomaly", 4, "Info", 5);
            Pin<LinkSessionState>("Active", 1, "InTransit", 2, "Closing", 3, "Closed", 4, "Lost", 5, "Parked", 6);
            Pin<LinkGatewayKind>("Authenticated", 0, "EnterWorld", 1, "LeaveWorld", 2, "Redeemed", 3, "Kick", 4, "Closed", 5);
            Pin<LaneKind>("None", 0, "Character", 1, "Barrier", 2);
            Pin<LinkTrafficClass>("Control", 0, "Accept", 1, "Save", 2, "Login", 3, "Admin", 4);

            var dbStatus = new Dictionary<DbStatus, byte>
            {
                [DbStatus.Ok] = 0, [DbStatus.NotFound] = 1, [DbStatus.Exists] = 2, [DbStatus.Invalid] = 3, [DbStatus.Held] = 4, [DbStatus.InTransit] = 5, [DbStatus.Fenced] = 6, [DbStatus.Conflict] = 7, [DbStatus.Frozen] = 8,
                [DbStatus.Expired] = 9, [DbStatus.LimitReached] = 10, [DbStatus.Banned] = 11, [DbStatus.Unavailable] = 12, [DbStatus.Throttled] = 13, [DbStatus.Denied] = 14, [DbStatus.TooLarge] = 15, [DbStatus.PolicyViolation] = 16,
            };
            foreach (KeyValuePair<DbStatus, byte> kv in dbStatus)
            {
                Assert.AreEqual(kv.Value, WireEnums.Encode(kv.Key), "DbStatus." + kv.Key);
                Assert.IsTrue(WireEnums.TryDecode(kv.Value, out DbStatus back) && back == kv.Key, "DbStatus decode " + kv.Value);
            }
            Assert.AreEqual(dbStatus.Count, Enum.GetValues(typeof(DbStatus)).Length, "a DbStatus member without a pinned wire number");
            Assert.AreEqual(1, WireEnums.Encode(LeaseState.Active));
            Assert.AreEqual(2, WireEnums.Encode(LeaseState.InTransit));
            Assert.AreEqual(1, WireEnums.Encode(TransferState.Begun));
            Assert.AreEqual(2, WireEnums.Encode(TransferState.Delivered));
            Assert.AreEqual(3, WireEnums.Encode(TransferState.Redeemed));
            Assert.AreEqual(4, WireEnums.Encode(TransferState.Accepted));
            Assert.AreEqual(5, WireEnums.Encode(TransferState.Aborted));
            Assert.AreEqual(0, WireEnums.Encode(RunState.Preparing));
            Assert.AreEqual(1, WireEnums.Encode(RunState.Open));
            Assert.AreEqual(2, WireEnums.Encode(RunState.Active));
            Assert.AreEqual(3, WireEnums.Encode(RunState.Closed));
            Assert.AreEqual(1, WireEnums.Encode(TransferResolution.Accepted));
            Assert.AreEqual(2, WireEnums.Encode(TransferResolution.Aborted));
            Assert.AreEqual(3, WireEnums.Encode(TransferResolution.Expired));
        }
    }

    /// <summary>
    /// A second, differently built fuzzer for the link's decoders (the first-round ClusterVerifyWireFuzzTests drives the layout TEXT; this one drives the OBJECT MODEL): it builds valid messages of every family with its own
    /// generator, encodes them, and attacks the bytes with field-agnostic structural mutations (bit flip, boundary byte, varint inflation, overlong varint, insertion, deletion, range duplication = stuttering, range swap,
    /// truncation, appending, zeroing, splice of two messages, opcode substitution = type confusion) plus three exhaustive sweeps: every opcode byte on every valid body, every single-bit flip of every small message, every
    /// prefix and every one-byte extension. Oracles: a decode never throws and never counts an unexpected decoder fault; never takes more than a second; never allocates more than a bounded multiple of its input;
    /// what is accepted re-encodes to bytes that decode to the same bytes again (a fixed point) and satisfies the ACL it was decoded under; a message embedded at an offset of a larger buffer decodes exactly as alone and is not
    /// allowed to read a byte beyond its count. Seeds are printed on failure (SM_VFUZZ_SEED, SM_VFUZZ_ITER override).
    /// </summary>
    public class ClusterVerifyLinkAdversaryFuzzTests
    {
        private const string IdChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_:.";
        private const string HexDigits = "0123456789abcdef";

        private static int EnvInt(string name, int fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;
        }

        // ================================================================================================ the generator (its own: nothing is shared with LinkGen)
        private sealed class Gen
        {
            public readonly Random R;

            public Gen(int seed)
            {
                R = new Random(seed);
            }

            public int N(int min, int max) => min + R.Next(max - min + 1);

            public long L(long min, long max) => min + (long)(R.NextDouble() * (max - min));

            public bool Coin(double p = 0.5) => R.NextDouble() < p;

            public T Pick<T>(IList<T> l) => l[R.Next(l.Count)];

            public string Hex(int n)
            {
                var sb = new StringBuilder(n);
                for (int i = 0; i < n; i++)
                    sb.Append(HexDigits[R.Next(16)]);
                return sb.ToString();
            }

            public string Id(int min, int max)
            {
                int n = N(min, max);
                var sb = new StringBuilder(n);
                for (int i = 0; i < n; i++)
                    sb.Append(IdChars[R.Next(IdChars.Length)]);
                return sb.ToString();
            }

            public string Text(int min, int max)
            {
                int n = N(min, max);
                var sb = new StringBuilder(n);
                string spare = "  .,;:!?-'\"()";
                while (sb.Length < n)
                {
                    int k = R.Next(12);
                    if (k < 6)
                        sb.Append((char)('a' + R.Next(26)));
                    else if (k < 8)
                        sb.Append((char)('0' + R.Next(10)));
                    else if (k == 8)
                        sb.Append(spare[R.Next(spare.Length)]);
                    else if (k == 9)
                        sb.Append((char)(0xe0 + R.Next(0x1f)));
                    else if (k == 10)
                        sb.Append((char)(0x3041 + R.Next(80)));
                    else
                        sb.Append((char)('A' + R.Next(26)));
                }
                string t = sb.ToString();
                return Validate.Text(t, min, max) ? t : new string('x', n);
            }

            public string SectionText(int maxChars)
            {
                int n = N(0, maxChars);
                var sb = new StringBuilder();
                while (sb.Length < n)
                {
                    int k = R.Next(14);
                    if (k == 0 && sb.Length + 2 <= n)
                        sb.Append(char.ConvertFromUtf32(0x1F600 + R.Next(60)));
                    else if (k == 1)
                        sb.Append('\n');
                    else if (k == 2)
                        sb.Append('"');
                    else if (k == 3)
                        sb.Append((char)(0x4e00 + R.Next(500)));
                    else if (k == 4)
                        sb.Append((char)(1 + R.Next(31))); // control characters other than NUL: legal text today
                    else
                        sb.Append((char)(' ' + R.Next(90)));
                }
                return sb.ToString();
            }

            public SaveSet Set(int maxSections, int maxChars)
            {
                var set = new SaveSet { Nonce = Id(1, 40) };
                int n = N(0, maxSections);
                var names = new List<string>(SectionPolicy.GameSections);
                for (int i = 0; i < n && names.Count > 0; i++)
                {
                    string name = names[R.Next(names.Count)];
                    names.Remove(name);
                    set.Sections[name] = Coin(0.15) ? null : SectionText(maxChars);
                }
                return set;
            }

            public LinkToken Token(string characterId = null) => new LinkToken(characterId ?? Hex(32), Pick(new[] { "city", "world", "dungeon:" + Id(1, 30) }), L(1, 1_000_000));

            public HostRef Host() => new HostRef(Id(1, 30), L(1, 1000), Pick(new[] { "city", "world", "dungeon:" + Id(1, 20) }));

            public LinkTransfer Transfer(long version, TransferState state) =>
                new LinkTransfer(Hex(32), Host(), Id(1, 30), Id(1, 30), L(-50_000, 50_000), version, L(0, 100), state);

            public LinkCharacter Character(bool withSections, int variant)
            {
                long version = L(1, 5000);
                long epoch = L(1, 900);
                LinkLease lease = null;
                LinkTransfer transfer = null;
                if (variant == 0)
                    lease = new LinkLease(Host(), epoch, LeaseState.Active, L(1, 60_000));
                else if (variant == 1)
                {
                    lease = new LinkLease(Host(), epoch, LeaseState.InTransit, L(-5000, 60_000));
                    transfer = Transfer(version, Pick(new[] { TransferState.Begun, TransferState.Delivered, TransferState.Redeemed }));
                }
                else if (variant == 2)
                    lease = new LinkLease(Host(), epoch, LeaseState.Active, L(-60_000, 60_000));
                LinkTransfer last = Coin(0.3) ? Transfer(L(1, version), Coin() ? TransferState.Accepted : TransferState.Aborted) : null;
                var sections = new List<SectionData>();
                if (withSections)
                {
                    var names = new List<string>(SectionPolicy.GameSections);
                    int n = N(0, 6);
                    for (int i = 0; i < n; i++)
                    {
                        string name = names[R.Next(names.Count)];
                        names.Remove(name);
                        sections.Add(new SectionData { Name = name, Data = SectionText(1500), Version = L(0, version) });
                    }
                }
                return new LinkCharacter(Hex(32), Id(1, 30), Text(1, 30), version, epoch, Coin() ? Id(1, 40) : "", Coin() ? Hex(32) : "", lease, transfer, last, sections);
            }

            public LinkGrant Grant() => new LinkGrant(Character(true, 0), Coin(0.3) ? Text(0, 60) : "");

            public List<string> Members(int min, int max)
            {
                int n = N(min, max);
                var l = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                while (l.Count < n)
                {
                    string m = Id(1, 30);
                    if (seen.Add(m))
                        l.Add(m);
                }
                return l;
            }

            public RpcBody Body(RpcOp op)
            {
                switch (op)
                {
                    case RpcOp.AcquireLease: return new RpcAcquireLease(Hex(32), Pick(new[] { "city", "dungeon:" + Id(1, 20) }));
                    case RpcOp.RenewLease: return new RpcRenewLease(Token());
                    case RpcOp.Save: return new RpcSave(Token(), L(0, 1000), Set(5, 800));
                    case RpcOp.Release: return new RpcRelease(Token(), L(0, 1000), Coin() ? Set(5, 800) : null);
                    case RpcOp.SaveMany:
                    {
                        int n = N(1, 4);
                        var items = new List<LinkSaveItem>();
                        for (int i = 0; i < n; i++)
                            items.Add(new LinkSaveItem(Token(), L(0, 1000), Set(4, 500)));
                        return new RpcSaveMany(items);
                    }
                    case RpcOp.BeginTransfer:
                    {
                        int k = N(0, 2);
                        if (k == 0)
                            return new RpcBeginTransfer(Token(), L(0, 1000), Set(4, 500), Id(1, 20), "", LinkRole.None);
                        if (k == 1)
                            return new RpcBeginTransfer(Token(), L(0, 1000), Set(4, 500), Id(1, 20), "run:" + Hex(32), LinkRole.None);
                        return new RpcBeginTransfer(Token(), L(0, 1000), Set(4, 500), "", "", LinkRole.City);
                    }
                    case RpcOp.AcceptTransfer: return new RpcAcceptTransfer(Hex(32), Hex(32));
                    case RpcOp.AbortTransfer: return new RpcAbortTransfer(Token(), Hex(32));
                    case RpcOp.GetCharacterHeader: return new RpcGetCharacterHeader(Hex(32));
                    case RpcOp.Report: return new RpcReport(Pick(new[] { ReportKind.Evidence, ReportKind.ConservationDelta, ReportKind.ClientAbuse, ReportKind.NodeAnomaly, ReportKind.Info }), Coin() ? Hex(32) : "", Text(0, 200));
                    default:
                    {
                        List<string> members = Members(1, 16);
                        return new RpcAllocateRun(Id(1, 64), Id(1, 64), members);
                    }
                }
            }

            public RpcResult Result(RpcOp op, bool ok)
            {
                if (!ok)
                    return op == RpcOp.SaveMany ? new RpcSaveManyFailure(N(-1, 7)) : null;
                switch (op)
                {
                    case RpcOp.AcquireLease:
                    case RpcOp.AcceptTransfer:
                    case RpcOp.AbortTransfer:
                        return new RpcGrantResult(Grant());
                    case RpcOp.RenewLease: return new RpcRenewResult((uint)L(0, 86_400_000));
                    case RpcOp.Save: return new RpcSaveResult(L(1, 1_000_000), (uint)L(0, 86_400_000));
                    case RpcOp.SaveMany:
                    {
                        var l = new List<long>();
                        int n = N(1, 8);
                        for (int i = 0; i < n; i++)
                            l.Add(L(1, 100_000));
                        return new RpcSaveManyResult(l);
                    }
                    case RpcOp.BeginTransfer: return new RpcBeginTransferResult(Hex(32), (uint)L(0, 86_400_000), L(1, 900), Coin() ? "run:" + Hex(32) : "");
                    case RpcOp.GetCharacterHeader: return new RpcHeaderResult(Character(false, N(0, 2)));
                    case RpcOp.AllocateRun:
                        switch (N(0, 3))
                        {
                            case 0: return RpcAllocateRunResult.Ok("run:" + Hex(32), Id(1, 30));
                            case 1: return RpcAllocateRunResult.NoCapacity();
                            case 2: return RpcAllocateRunResult.Refused((AllocateRefusal)N(1, 6));
                            default: return RpcAllocateRunResult.Unknown();
                        }
                    default: return null;
                }
            }

            public ClusterMessage Response(RpcOp op)
            {
                ulong id = (ulong)L(1, 1_000_000);
                int k = N(0, 3);
                if (k == 0)
                    return LinkResponse.Executed(id, op, DbStatus.Ok, Result(op, true));
                if (k == 1)
                {
                    DbStatus bad = Pick(new[] { DbStatus.NotFound, DbStatus.Held, DbStatus.Fenced, DbStatus.Conflict, DbStatus.Unavailable, DbStatus.Throttled, DbStatus.TooLarge, DbStatus.PolicyViolation });
                    return LinkResponse.Executed(id, op, bad, Result(op, false));
                }
                RpcOutcome outcome = Pick(new[] { RpcOutcome.NotExecuted, RpcOutcome.InFlight, RpcOutcome.Expired, RpcOutcome.Busy, RpcOutcome.Refused });
                return LinkResponse.NotRun(id, op, outcome, outcome == RpcOutcome.Refused ? (RefuseReason)N(1, 7) : RefuseReason.None);
            }

            public ClusterMessage Resolved(RpcOp op)
            {
                ulong id = (ulong)L(1, 1_000_000);
                int k = N(0, 3);
                if (k == 0)
                    return new LinkResolved(id, ResolveState.Executed, LinkResponse.Executed(id, op, DbStatus.Ok, Result(op, true)));
                if (k == 1)
                    return new LinkResolved(id, ResolveState.Executed, LinkResponse.Executed(id, op, DbStatus.Conflict, Result(op, false)));
                return new LinkResolved(id, Pick(new[] { ResolveState.NotExecuted, ResolveState.InFlight, ResolveState.Unknown }), null);
            }

            public byte[] Bytes(int min, int max)
            {
                var b = new byte[N(min, max)];
                R.NextBytes(b);
                if (b.Length > 0 && Coin(0.5))
                    b[0] = 0; // a frame that does not look like random noise in its first byte
                return b;
            }

            public ClusterMessage Gateway()
            {
                LinkGatewayKind kind = (LinkGatewayKind)N(0, 5);
                long key = L(1, 1_000_000);
                string reason = Coin() ? Text(0, 100) : "";
                switch (kind)
                {
                    case LinkGatewayKind.Authenticated: return new LinkGatewayEvent(key, kind, Id(1, 30), "", "", "", 0, reason, false);
                    case LinkGatewayKind.EnterWorld: return new LinkGatewayEvent(key, kind, Id(1, 30), Hex(32), "", "", (ulong)L(1, 1_000_000), reason, false);
                    case LinkGatewayKind.Redeemed: return new LinkGatewayEvent(key, kind, Id(1, 30), Hex(32), Hex(32), Coin() ? "run:" + Hex(32) : "", 0, reason, false);
                    default: return new LinkGatewayEvent(key, kind, "", "", "", "", 0, reason, kind == LinkGatewayKind.Closed && Coin());
                }
            }

            /// <summary>One valid message of every family (bodies and results in all their variants).</summary>
            public List<ClusterMessage> Round()
            {
                var l = new List<ClusterMessage>();
                l.Add(new LinkHeartbeat((ulong)L(1, 1_000_000), (ulong)L(0, 1_000_000), new LinkLoad((uint)L(0, 5000), (uint)L(0, 90), (uint)L(0, 5000), (uint)L(0, 50_000))));
                l.Add(new LinkHeartbeatAck((ulong)L(1, 1_000_000), (ulong)L(1, 1_000_000)));
                var sessions = new List<LinkSessionInfo>();
                int ns = N(0, 30);
                for (int i = 0; i < ns; i++)
                    sessions.Add(new LinkSessionInfo(i + 1, Hex(32), (LinkSessionState)N(1, 6), L(1, 5000)));
                var runs = new List<LinkRunInfo>();
                int nr = N(0, 4);
                for (int i = 0; i < nr; i++)
                    runs.Add(new LinkRunInfo("run:" + Hex(32), (RunState)N(0, 3), Members(0, 6)));
                l.Add(new LinkNodeReport(Hex(32), L(1, 500), sessions, runs, new LinkCapacity((uint)L(0, 500), (uint)L(0, 20))));
                foreach (RpcOp op in Enum.GetValues(typeof(RpcOp)))
                {
                    ulong id = (ulong)L(2, 1_000_000);
                    l.Add(new LinkRequest(id, (uint)L(0, 60_000), (ulong)L(0, (long)id - 1), Body(op)));
                    l.Add(Response(op));
                    l.Add(Resolved(op));
                }
                l.Add(new LinkResolveRequest((ulong)L(1, 1_000_000)));
                l.Add(new LinkShutdown((ShutdownReason)N(1, 5)));
                l.Add(new LinkReleaseCharacter(Hex(32), L(1, 900)));
                l.Add(new LinkTransferResolved(Hex(32), Hex(32), Pick(new[] { TransferResolution.Accepted, TransferResolution.Aborted, TransferResolution.Expired })));
                List<string> members = Members(1, 16);
                l.Add(new LinkPrepareRun("run:" + Hex(32), Id(1, 64), members, N(members.Count, 64), (uint)L(0, 600_000)));
                l.Add(new LinkCloseRun("run:" + Hex(32)));
                l.Add(new LinkPolicy((ulong)L(1, 1_000_000), Coin(), Coin(), Members(0, 40)));
                l.Add(new LinkRunReady("run:" + Hex(32)));
                l.Add(new LinkRunEnded("run:" + Hex(32), (RunEndKind)N(1, 4)));
                l.Add(new LinkClientOpen(L(1, 1_000_000), Coin() ? "203.0.113." + N(1, 254) : Text(0, 60)));
                l.Add(new LinkClientFrame(L(1, 1_000_000), Bytes(1, 600)));
                l.Add(new LinkClientClosed(L(1, 1_000_000)));
                l.Add(new LinkClientViolation(L(1, 1_000_000), Text(1, 60), (ushort)L(0, 10_000)));
                l.Add(new LinkEnterResult(L(1, 1_000_000), (LinkEnterReason)N(0, 5)));
                l.Add(new LinkWorldLeft(L(1, 1_000_000)));
                l.Add(new LinkToClient(L(1, 1_000_000), Bytes(1, 600)));
                l.Add(Gateway());
                return l;
            }
        }

        // ================================================================================================ the oracle
        private static string HexOf(byte[] b)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < b.Length && i < 300; i++)
                sb.Append(b[i].ToString("x2", CultureInfo.InvariantCulture));
            if (b.Length > 300)
                sb.Append("...(" + b.Length + " bytes)");
            return sb.ToString();
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        private sealed class Oracle
        {
            public readonly List<string> Failures = new List<string>();
            public long Decodes;
            public long Accepted;
            public long NonCanonical;
            public long WorstAllocPerByte;
            public long WorstTicks;
            private static readonly LinkRole[] Roles = { LinkRole.None, LinkRole.City, LinkRole.Dungeon, LinkRole.Zone };
            private static readonly LinkDirection[] Dirs = { LinkDirection.NodeToHub, LinkDirection.HubToNode };

            private void Fail(string what, byte[] input, string why)
            {
                if (Failures.Count < 12)
                    Failures.Add(what + ": " + why + "  input=" + HexOf(input));
            }

            /// <summary>Attacks <paramref name="input"/> through the entry points; <paramref name="full"/> = every role and direction, otherwise the two directions with no role and the city.</summary>
            public void Run(byte[] input, string what, bool full)
            {
                long faults = LinkCodec.UnexpectedDecodeFaults;
                foreach (LinkDirection d in Dirs)
                    foreach (LinkRole role in Roles)
                    {
                        if (!full && role != LinkRole.None && role != LinkRole.City)
                            continue;
                        long a0 = VAlloc.Bytes();
                        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                        bool ok;
                        ClusterMessage m;
                        LinkDecodeError error;
                        try
                        {
                            ok = LinkCodec.TryDecode(input, 0, input.Length, d, role, null, out m, out error);
                        }
                        catch (Exception e)
                        {
                            Fail(what, input, "TryDecode THREW " + e.GetType().Name);
                            continue;
                        }
                        long ticks = System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                        long alloc = a0 < 0 ? 0 : VAlloc.Bytes() - a0;
                        Decodes++;
                        WorstTicks = Math.Max(WorstTicks, ticks);
                        if (ticks > System.Diagnostics.Stopwatch.Frequency)
                            Fail(what, input, "a decode took more than a second");
                        long perByte = alloc / Math.Max(1, input.Length);
                        if (input.Length >= 64)
                            WorstAllocPerByte = Math.Max(WorstAllocPerByte, perByte);
                        if (alloc > 12L * input.Length + 64 * 1024)
                            Fail(what, input, "a decode of " + input.Length + " bytes allocated " + alloc);
                        if (!ok)
                        {
                            if (m != null || error == LinkDecodeError.None)
                                Fail(what, input, "refused but message=" + (m != null) + " error=" + error);
                            continue;
                        }
                        Accepted++;
                        if (m == null)
                            Fail(what, input, "accepted but no message");
                        else
                            CheckAccepted(input, m, d, role, what);
                    }
                if (LinkCodec.UnexpectedDecodeFaults != faults)
                {
                    Fail(what, input, "UnexpectedDecodeFaults moved (a decoder threw something that is not a ProtocolException)");
                    faults = LinkCodec.UnexpectedDecodeFaults;
                }
            }

            private void CheckAccepted(byte[] input, ClusterMessage m, LinkDirection d, LinkRole role, string what)
            {
                byte[] e;
                try
                {
                    e = LinkCodec.Encode(m);
                }
                catch (Exception ex)
                {
                    Fail(what, input, "an ACCEPTED " + m.Opcode + " cannot be re-encoded (" + ex.GetType().Name + ")");
                    return;
                }
                var inv = new List<string>();
                VInvariants.Check(m, m.Opcode.ToString(), inv);
                if (inv.Count > 0)
                    Fail(what, input, "an accepted message breaks an invariant: " + string.Join("; ", inv));
                if (!SameBytes(e, input))
                    NonCanonical++;
                if (!LinkCodec.TryDecode(e, d, out ClusterMessage m2, out LinkDecodeError err2))
                {
                    Fail(what, input, "the re-encoding of an accepted " + m.Opcode + " is refused (" + err2 + ")");
                    return;
                }
                byte[] e2;
                try
                {
                    e2 = LinkCodec.Encode(m2);
                }
                catch (Exception ex)
                {
                    Fail(what, input, "second re-encode threw " + ex.GetType().Name);
                    return;
                }
                if (!SameBytes(e, e2))
                    Fail(what, input, "re-encoding is not a fixed point for " + m.Opcode);
                if (role != LinkRole.None)
                {
                    if (d != LinkDirection.NodeToHub)
                        Fail(what, input, "a role was applied to a hub-to-node message and it was accepted");
                    if (!LinkAcl.Accepts(role, m.Opcode))
                        Fail(what, input, role + " was allowed to send " + m.Opcode + " against the table");
                    if (m is LinkRequest r && !LinkAcl.Accepts(role, r.Op))
                        Fail(what, input, role + " was allowed the operation " + r.Op + " against the table");
                }
                if (m.Opcode == LinkOpcode.NodeHello || m.Opcode == LinkOpcode.Welcome || m.Opcode == LinkOpcode.Reject)
                    Fail(what, input, "a handshake opcode was decoded on an established link");
                if (!LinkOpcodes.TryGet((byte)m.Opcode, out LinkOpcodeInfo info) || info.Direction != d)
                    Fail(what, input, m.Opcode + " accepted in the wrong direction " + d);
            }
        }

        private static byte[] Encode(ClusterMessage m) => LinkCodec.Encode(m);

        // ================================================================================================ mutation operators
        private static byte[] Mutate(byte[] src, Gen g, List<byte[]> others)
        {
            var b = new List<byte>(src);
            int ops = g.N(1, 3);
            for (int k = 0; k < ops; k++)
            {
                if (b.Count == 0)
                {
                    b.Add((byte)g.R.Next(256));
                    continue;
                }
                int pos = g.R.Next(b.Count);
                switch (g.R.Next(14))
                {
                    case 0: b[pos] = (byte)(b[pos] ^ (1 << g.R.Next(8))); break;
                    case 1: b[pos] = g.Pick(new byte[] { 0, 1, 2, 0x7e, 0x7f, 0x80, 0x81, 0xfe, 0xff }); break;
                    case 2: // varint inflation: a huge LEB128 length where a byte was
                    {
                        b.RemoveAt(pos);
                        var inflate = new List<byte> { 0xff, 0xff, 0xff, 0x7f };
                        if (g.Coin(0.3)) inflate = new List<byte> { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x01 };
                        if (g.Coin(0.2)) inflate = new List<byte> { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x7f };
                        b.InsertRange(pos, inflate);
                        break;
                    }
                    case 3: { int n = g.N(1, 8); var ins = new byte[n]; g.R.NextBytes(ins); b.InsertRange(pos, ins); break; }
                    case 4: { int n = Math.Min(g.N(1, 8), b.Count - pos); b.RemoveRange(pos, n); break; }
                    case 5: { int n = Math.Min(g.N(1, 24), b.Count - pos); b.InsertRange(pos, b.GetRange(pos, n)); break; } // stuttering
                    case 6:
                    {
                        int n = Math.Min(g.N(1, 12), (b.Count - pos) / 2);
                        if (n > 0)
                        {
                            List<byte> x = b.GetRange(pos, n), y = b.GetRange(pos + n, n);
                            b.RemoveRange(pos, 2 * n);
                            b.InsertRange(pos, y);
                            b.InsertRange(pos + n, x);
                        }
                        break;
                    }
                    case 7: b.RemoveRange(pos, b.Count - pos); break;
                    case 8: { int n = g.N(1, 16); var ap = new byte[n]; g.R.NextBytes(ap); b.AddRange(ap); break; }
                    case 9: { int n = Math.Min(g.N(1, 10), b.Count - pos); for (int i = 0; i < n; i++) b[pos + i] = 0; break; }
                    case 10: // splice the tail of another valid message
                    {
                        byte[] o = others[g.R.Next(others.Count)];
                        int from = o.Length > 1 ? g.R.Next(o.Length) : 0;
                        b.RemoveRange(pos, b.Count - pos);
                        for (int i = from; i < o.Length; i++) b.Add(o[i]);
                        break;
                    }
                    case 11: b[0] = (byte)g.R.Next(256); break; // type confusion
                    case 12: b.InsertRange(pos, new byte[] { 0x80, 0x00 }); break; // an over-long zero where a length may be
                    default: b[pos] = (byte)(b[pos] | 0x80); break; // a continuation bit
                }
            }
            return b.ToArray();
        }

        private static List<byte[]> Corpus(int seed, int rounds, out List<string> names)
        {
            var g = new Gen(seed);
            var list = new List<byte[]>();
            names = new List<string>();
            for (int i = 0; i < rounds; i++)
                foreach (ClusterMessage m in g.Round())
                {
                    list.Add(Encode(m));
                    names.Add(m.Opcode + (m is LinkRequest r ? "/" + r.Op : ""));
                }
            return list;
        }

        // ================================================================================================ the tests
        [Test]
        public void Verify_Adversary_EveryGeneratedMessageRoundTripsExactlyAndIsAFixedPoint()
        {
            int seed = EnvInt("SM_VFUZZ_SEED", 7001);
            var failures = new List<string>();
            var g = new Gen(seed);
            int total = 0;
            for (int round = 0; round < 400; round++)
                foreach (ClusterMessage m in g.Round())
                {
                    total++;
                    byte[] e = Encode(m);
                    LinkDirection d = (byte)m.Opcode < 0x80 ? LinkDirection.NodeToHub : LinkDirection.HubToNode;
                    if (!LinkCodec.TryDecode(e, d, out ClusterMessage back, out LinkDecodeError err))
                    {
                        failures.Add("seed " + seed + " round " + round + " " + m.Opcode + ": a valid message is refused (" + err + ")  " + HexOf(e));
                        continue;
                    }
                    if (!SameBytes(Encode(back), e))
                        failures.Add("seed " + seed + " round " + round + " " + m.Opcode + ": decode(encode(m)) re-encodes to other bytes  " + HexOf(e));
                }
            TestContext.Progress.WriteLine("VFUZZ round trips: " + total + " generated messages of all families, " + failures.Count + " failures");
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        [Test]
        public void Verify_Adversary_StructuralMutationOfEveryFamily()
        {
            int seed = EnvInt("SM_VFUZZ_SEED", 7002);
            int iterations = EnvInt("SM_VFUZZ_ITER", 250_000);
            List<byte[]> corpus = Corpus(seed, 40, out List<string> names);
            var g = new Gen(seed + 1);
            var oracle = new Oracle();
            long before = LinkCodec.UnexpectedDecodeFaults;
            for (int i = 0; i < iterations && oracle.Failures.Count < 12; i++)
            {
                int k = g.R.Next(corpus.Count);
                byte[] input = Mutate(corpus[k], g, corpus);
                oracle.Run(input, "seed " + seed + " iteration " + i + " base " + names[k], full: i % 4 == 0);
            }
            TestContext.Progress.WriteLine("VFUZZ mutation: " + iterations + " inputs, " + oracle.Decodes + " decodes, " + oracle.Accepted + " accepted (" + oracle.NonCanonical + " with another spelling than the canonical one), worst decode " +
                (oracle.WorstTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F2", CultureInfo.InvariantCulture) + " ms, worst allocation " + oracle.WorstAllocPerByte + " bytes per input byte (inputs of 64+ bytes)");
            Assert.AreEqual(before, LinkCodec.UnexpectedDecodeFaults, "unexpected decoder faults");
            Assert.IsEmpty(oracle.Failures, string.Join("\n", oracle.Failures));
        }

        [Test]
        public void Verify_Adversary_EveryOpcodeByteOnEveryValidBody()
        {
            int seed = EnvInt("SM_VFUZZ_SEED", 7003);
            List<byte[]> corpus = Corpus(seed, 6, out List<string> names);
            var oracle = new Oracle();
            long before = LinkCodec.UnexpectedDecodeFaults;
            for (int k = 0; k < corpus.Count && oracle.Failures.Count < 12; k++)
                for (int op = 0; op < 256; op++)
                {
                    byte[] input = (byte[])corpus[k].Clone();
                    input[0] = (byte)op;
                    oracle.Run(input, "seed " + seed + " base " + names[k] + " as opcode 0x" + op.ToString("x2", CultureInfo.InvariantCulture), full: false);
                }
            TestContext.Progress.WriteLine("VFUZZ type confusion: " + corpus.Count + " bodies x 256 opcodes, " + oracle.Decodes + " decodes, " + oracle.Accepted + " accepted");
            Assert.AreEqual(before, LinkCodec.UnexpectedDecodeFaults);
            Assert.IsEmpty(oracle.Failures, string.Join("\n", oracle.Failures));
        }

        [Test]
        public void Verify_Adversary_EverySingleBitFlipAndEveryPrefixAndEveryExtensionOfSmallMessages()
        {
            int seed = EnvInt("SM_VFUZZ_SEED", 7004);
            List<byte[]> corpus = Corpus(seed, 3, out List<string> names);
            var oracle = new Oracle();
            var g = new Gen(seed);
            long before = LinkCodec.UnexpectedDecodeFaults;
            int sweeps = 0;
            for (int k = 0; k < corpus.Count && oracle.Failures.Count < 12; k++)
            {
                byte[] b = corpus[k];
                // every prefix: a strict prefix of a message is never a message
                if (b.Length <= 4000)
                    for (int n = 0; n < b.Length; n++)
                    {
                        var prefix = new byte[n];
                        Buffer.BlockCopy(b, 0, prefix, 0, n);
                        if (LinkCodec.TryDecode(prefix, LinkDirection.NodeToHub, out _, out _) || LinkCodec.TryDecode(prefix, LinkDirection.HubToNode, out _, out _))
                            oracle.Failures.Add("seed " + seed + " base " + names[k] + ": the prefix of " + n + " of " + b.Length + " bytes is accepted as a message  " + HexOf(prefix));
                    }
                // every one-byte extension
                for (int v = 0; v < 256; v += 17)
                {
                    var ext = new byte[b.Length + 1];
                    Buffer.BlockCopy(b, 0, ext, 0, b.Length);
                    ext[b.Length] = (byte)v;
                    if (LinkCodec.TryDecode(ext, LinkDirection.NodeToHub, out _, out _) || LinkCodec.TryDecode(ext, LinkDirection.HubToNode, out _, out _))
                        oracle.Failures.Add("seed " + seed + " base " + names[k] + ": a message with a trailing byte " + v + " is accepted  " + HexOf(ext));
                }
                // every single bit (big messages: 600 random bits)
                int bits = b.Length * 8;
                int step = bits <= 4800 ? 1 : 0;
                int count = step == 1 ? bits : 600;
                for (int i = 0; i < count; i++)
                {
                    int bit = step == 1 ? i : g.R.Next(bits);
                    var m = (byte[])b.Clone();
                    m[bit / 8] ^= (byte)(1 << (bit % 8));
                    oracle.Run(m, "seed " + seed + " base " + names[k] + " bit " + bit, full: false);
                    sweeps++;
                }
            }
            TestContext.Progress.WriteLine("VFUZZ sweeps: " + corpus.Count + " messages, " + sweeps + " single-bit flips, all prefixes and extensions; " + oracle.Decodes + " decodes, " + oracle.Accepted + " accepted");
            Assert.AreEqual(before, LinkCodec.UnexpectedDecodeFaults);
            Assert.IsEmpty(oracle.Failures, string.Join("\n", oracle.Failures));
        }

        [Test]
        public void Verify_Adversary_AMessageInsideALargerBufferIsReadAloneAndNeverBeyondItsCount()
        {
            int seed = EnvInt("SM_VFUZZ_SEED", 7005);
            var g = new Gen(seed);
            var failures = new List<string>();
            int checkedCount = 0;
            for (int round = 0; round < 60 && failures.Count < 10; round++)
                foreach (ClusterMessage m in g.Round())
                {
                    byte[] e = Encode(m);
                    LinkDirection d = (byte)m.Opcode < 0x80 ? LinkDirection.NodeToHub : LinkDirection.HubToNode;
                    int before = g.N(0, 40), after = g.N(1, 40);
                    var buffer = new byte[before + e.Length + after];
                    g.R.NextBytes(buffer);
                    Buffer.BlockCopy(e, 0, buffer, before, e.Length);
                    checkedCount++;
                    if (!LinkCodec.TryDecodeDirectionOnly(buffer, before, e.Length, d, null, out ClusterMessage inner, out LinkDecodeError err) || !SameBytes(Encode(inner), e))
                        failures.Add("seed " + seed + " " + m.Opcode + " embedded at " + before + ": " + (err != LinkDecodeError.None ? err.ToString() : "decodes to something else"));
                    // the count is the message: one byte less must be refused even though the bytes follow in the buffer, and one byte more (a following byte) must be refused
                    if (e.Length > 1 && LinkCodec.TryDecodeDirectionOnly(buffer, before, e.Length - 1, d, null, out _, out _))
                        failures.Add("seed " + seed + " " + m.Opcode + ": decoded with its last byte outside the count");
                    if (LinkCodec.TryDecodeDirectionOnly(buffer, before, e.Length + 1, d, null, out _, out _))
                        failures.Add("seed " + seed + " " + m.Opcode + ": decoded with a foreign byte inside the count");
                    // hostile bounds never throw
                    foreach (int[] bad in new[] { new[] { -1, 3 }, new[] { buffer.Length, 1 }, new[] { buffer.Length + 1, 0 }, new[] { 0, buffer.Length + 1 }, new[] { int.MaxValue, 2 }, new[] { 1, int.MaxValue }, new[] { -5, int.MaxValue } })
                    {
                        try
                        {
                            if (LinkCodec.TryDecodeDirectionOnly(buffer, bad[0], bad[1], d, null, out _, out _))
                                failures.Add("accepted bad bounds " + bad[0] + "," + bad[1]);
                        }
                        catch (Exception ex)
                        {
                            failures.Add("bad bounds " + bad[0] + "," + bad[1] + " threw " + ex.GetType().Name);
                        }
                    }
                }
            TestContext.Progress.WriteLine("VFUZZ embedding: " + checkedCount + " messages embedded at random offsets, " + failures.Count + " failures");
            Assert.IsEmpty(failures, string.Join("\n", failures));
        }

        /// <summary>
        /// The most expensive LEGAL messages (what a hostile but authenticated node can make the hub decode over and over): the cost of one decode in time and allocation must stay small against its size. Numbers are printed
        /// (4-core shared container, .NET 8 JIT); the assertions are generous (one second, ten times the input) so they only catch a real blow-up.
        /// </summary>
        [Test]
        public void Verify_Adversary_TheMostExpensiveLegalMessagesDecodeInBoundedTimeAndMemory()
        {
            var g = new Gen(42);
            string Big(int utf8Bytes, bool multibyte)
            {
                // multibyte: U+65E5 is 3 bytes in UTF-8, so utf8Bytes / 3 characters fill the section exactly
                return multibyte ? new string((char)0x65e5, utf8Bytes / 3) : new string('x', utf8Bytes);
            }

            var cases = new List<KeyValuePair<string, ClusterMessage>>();
            foreach (bool multibyte in new[] { false, true })
            {
                string tag = multibyte ? "3-byte text" : "ASCII text";
                var items = new List<LinkSaveItem>();
                for (int i = 0; i < 8; i++)
                {
                    var set = new SaveSet { Nonce = "n" + i };
                    set.Sections["inventory"] = Big(258_000, multibyte);
                    set.Sections["wallet"] = Big(258_000, multibyte);
                    items.Add(new LinkSaveItem(new LinkToken(g.Hex(32), "city", 5), 3, set));
                }
                cases.Add(new KeyValuePair<string, ClusterMessage>("SaveMany 8 items, " + tag, new LinkRequest(9, 5000, 0, new RpcSaveMany(items))));

                var sections = new List<SectionData>();
                string[] names = { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge" };
                foreach (string n in names)
                    sections.Add(new SectionData { Name = n, Data = Big(262_000, multibyte), Version = 2 });
                var c = new LinkCharacter(g.Hex(32), "ps", "Hero", 3, 1, "", "", new LinkLease(new HostRef("city-1", 1, "city"), 1, LeaseState.Active, 30_000), null, null, sections);
                cases.Add(new KeyValuePair<string, ClusterMessage>("Response(AcquireLease) 2 MiB character, " + tag, LinkResponse.Executed(5, RpcOp.AcquireLease, DbStatus.Ok, new RpcGrantResult(new LinkGrant(c, "")))));
            }
            var report = new List<LinkSessionInfo>();
            for (int i = 1; i <= ClusterLimits.MaxReportSessions; i++)
                report.Add(new LinkSessionInfo(i, g.Hex(32), LinkSessionState.Active, 3));
            var runs = new List<LinkRunInfo>();
            for (int i = 0; i < ClusterLimits.MaxReportRuns; i++)
                runs.Add(new LinkRunInfo("run:" + g.Hex(32), RunState.Open, g.Members(16, 16)));
            cases.Add(new KeyValuePair<string, ClusterMessage>("NodeReport 4096 sessions + 256 runs x 16 members", new LinkNodeReport(g.Hex(32), 3, report, runs, new LinkCapacity(100, 4))));
            var bans = new List<string>();
            for (int i = 0; i < ClusterLimits.MaxBannedPseudonyms; i++)
                bans.Add(g.Id(64, 64));
            cases.Add(new KeyValuePair<string, ClusterMessage>("Policy 1024 bans", new LinkPolicy(5, false, false, bans)));

            foreach (KeyValuePair<string, ClusterMessage> kv in cases)
            {
                byte[] bytes = LinkCodec.Encode(kv.Value);
                LinkDirection d = bytes[0] < 0x80 ? LinkDirection.NodeToHub : LinkDirection.HubToNode;
                LinkCodec.TryDecode(bytes, d, out _, out _); // warm up
                long a0 = VAlloc.Bytes();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                bool ok = LinkCodec.TryDecode(bytes, d, out ClusterMessage m, out LinkDecodeError e);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                long alloc = a0 < 0 ? 0 : VAlloc.Bytes() - a0;
                TestContext.Progress.WriteLine("VMAX " + kv.Key + ": " + bytes.Length + " bytes, decoded in " + ms.ToString("F1", CultureInfo.InvariantCulture) + " ms, " + alloc + " bytes allocated (" + (alloc / (double)bytes.Length).ToString("F1", CultureInfo.InvariantCulture) + "x)");
                Assert.IsTrue(ok, kv.Key + " is legal but refused: " + e);
                Assert.Less(ms, 1000, kv.Key + " time");
                Assert.LessOrEqual(alloc, 10L * bytes.Length + 64 * 1024, kv.Key + " allocation");
            }
        }

        [Test]
        public void Verify_Adversary_ConcurrentDecodersShareNothingMutable()
        {
            int seed = EnvInt("SM_VFUZZ_SEED", 7006);
            List<byte[]> corpus = Corpus(seed, 8, out List<string> names);
            long before = LinkCodec.UnexpectedDecodeFaults;
            var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
            // expected result of each input, computed alone
            var alone = new string[corpus.Count];
            for (int i = 0; i < corpus.Count; i++)
            {
                LinkDirection d = corpus[i][0] < 0x80 ? LinkDirection.NodeToHub : LinkDirection.HubToNode;
                alone[i] = LinkCodec.TryDecode(corpus[i], d, out ClusterMessage m, out LinkDecodeError e) ? HexOf(Encode(m)) : e.ToString();
            }
            var threads = new List<System.Threading.Thread>();
            for (int t = 0; t < 8; t++)
            {
                int id = t;
                var th = new System.Threading.Thread(() =>
                {
                    var g = new Gen(seed + 100 + id);
                    for (int n = 0; n < 6000; n++)
                    {
                        int i = g.R.Next(corpus.Count);
                        bool mutate = g.Coin(0.5);
                        byte[] input = mutate ? Mutate(corpus[i], g, corpus) : corpus[i];
                        LinkDirection d = input.Length > 0 && input[0] < 0x80 ? LinkDirection.NodeToHub : LinkDirection.HubToNode;
                        try
                        {
                            bool ok = LinkCodec.TryDecode(input, d, out ClusterMessage m, out LinkDecodeError e);
                            if (!mutate)
                            {
                                string got = ok ? HexOf(Encode(m)) : e.ToString();
                                if (got != alone[i])
                                    errors.Enqueue("thread " + id + " " + names[i] + ": decoded differently under concurrency");
                            }
                        }
                        catch (Exception ex)
                        {
                            errors.Enqueue("thread " + id + " threw " + ex.GetType().Name);
                        }
                    }
                });
                threads.Add(th);
                th.Start();
            }
            foreach (System.Threading.Thread th in threads)
                th.Join();
            Assert.AreEqual(before, LinkCodec.UnexpectedDecodeFaults);
            Assert.IsEmpty(errors, string.Join("\n", errors));
        }
    }

    /// <summary>Bytes allocated by the current thread, looked up by name (Unity's profile has no such API; -1 = the runtime cannot say) and called through a delegate so that measuring does not allocate.</summary>
    internal static class VAlloc
    {
        private static readonly Func<long> Reader = Make();

        public static long Bytes() => Reader();

        private static Func<long> Make()
        {
            System.Reflection.MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static, null, Type.EmptyTypes, null);
            if (m == null)
                return () => -1;
            return (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), m);
        }
    }

    /// <summary>
    /// Invariants of DECODED objects, written here (not taken from the constructors): walks the whole object graph of an accepted message by reflection and checks what no decoded value may violate, whatever its constructor
    /// said. Strings are printable text (section text, <c>Data</c>, excepted), signed numbers are not negative (except the three durations that may be: RemainingMs, ExpiresInMs, FailedIndex), enumerations are defined members,
    /// counts of lists stay within the one limit of the link, no string is longer than the longest text the link allows.
    /// </summary>
    internal static class VInvariants
    {
        private static readonly HashSet<string> SignedAllowed = new HashSet<string>(StringComparer.Ordinal) { "RemainingMs", "ExpiresInMs", "FailedIndex" };

        public static void Check(object o, string path, List<string> errors, int depth = 0)
        {
            if (o == null || depth > 8 || errors.Count > 5)
                return;
            Type t = o.GetType();
            if (t.IsPrimitive || o is string || o is byte[] || t.IsEnum)
                return;
            if (o is System.Collections.IDictionary)
                return; // section sets: names and texts are checked by the allow-list, not here
            if (o is System.Collections.IEnumerable list)
            {
                int n = 0;
                foreach (object item in list)
                {
                    n++;
                    if (item is string s)
                        Text(s, path + "[]", errors);
                    else if (item is long l && l < 0)
                        errors.Add(path + "[] holds a negative number");
                    else
                        Check(item, path + "[]", errors, depth + 1);
                }
                if (n > ClusterLimits.MaxReportSessions)
                    errors.Add(path + " has " + n + " items");
                return;
            }
            foreach (System.Reflection.PropertyInfo p in t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length != 0)
                    continue;
                object v;
                try { v = p.GetValue(o); } catch (Exception) { continue; }
                Member(p.Name, p.PropertyType, v, path, errors, depth);
            }
            foreach (System.Reflection.FieldInfo f in t.GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                Member(f.Name, f.FieldType, f.GetValue(o), path, errors, depth);
        }

        private static void Text(string s, string where, List<string> errors)
        {
            if (!Validate.Text(s, 0, 4096))
                errors.Add(where + " is not printable text");
        }

        private static void Member(string name, Type type, object v, string path, List<string> errors, int depth)
        {
            string where = path + "." + name;
            if (v == null)
                return;
            if (v is string s)
            {
                if (name != "Data")
                    Text(s, where, errors);
                return;
            }
            if (type.IsEnum)
            {
                if (!Enum.IsDefined(type, v))
                    errors.Add(where + " holds an undefined " + type.Name);
                return;
            }
            if (v is long || v is int)
            {
                if (Convert.ToInt64(v, CultureInfo.InvariantCulture) < 0 && !SignedAllowed.Contains(name) && name != "FailedIndex")
                    errors.Add(where + " is negative");
                return;
            }
            if (v is bool || v is byte || v is ushort || v is uint || v is ulong || v is byte[] || type.IsPrimitive)
                return;
            Check(v, where, errors, depth + 1);
        }
    }
}
#endif
