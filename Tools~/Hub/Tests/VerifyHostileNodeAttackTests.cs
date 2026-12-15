using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    /// <summary>
    /// ADVERSARIAL VERIFICATION of the hub core, round 2, part 2: a COMPROMISED NODE that holds a valid node secret and knows the rules. These tests drive the very code a link's reader thread calls (<see cref="UnitHub"/>, <see cref="FakeNode"/>: no sockets) and
    /// a real in-memory database (the same <c>CharacterRules</c> every provider runs). A test that FAILS here is a finding; its message says what the hub did. Names start with Verify_. Every number printed comes from the run that printed it
    /// (4-core shared container, .NET 8 JIT); every bound that is not the design's own is labelled PLACEHOLDER.
    /// </summary>
    [TestFixture]
    public class VerifyHostileNodeAttackTests
    {
        private UnitHub hub;

        [TearDown]
        public void TearDown()
        {
            hub?.Dispose();
            hub = null;
        }

        private static readonly string[] FaultAlarms = { "op_fault", "worker_fault", "system_fault", "seam_fault", "housekeeping_fault", "listener_fault", "encode_failed", "grant_unshowable" };

        private void AssertNoFaults(string when)
        {
            foreach (string k in FaultAlarms)
                Assert.AreEqual(0, hub.Metrics.Counter_("sm_hub_alarms_total{kind=\"" + k + "\"}"), when + ": the hub raised the alarm '" + k + "' (an unexpected exception inside the hub)\n" + hub.Log.All());
            Assert.AreEqual(0, hub.Core.Database.Stats.Faults, when + ": the database service counted a fault");
        }

        private static string Noise(Random rng, int chars)
        {
            var bytes = new byte[chars * 3 / 4 + 3];
            rng.NextBytes(bytes);
            string s = Convert.ToBase64String(bytes);
            return s.Substring(0, Math.Min(chars, s.Length));
        }

        private static readonly string[] GameSectionNames = { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge", "injuries", "runes" };

        /// <summary>Strikes a node by sending saves that carry a section the game does not write (each one is a policy strike: five inside a minute freeze the node). Returns when the registry says it is frozen.</summary>
        private void FreezeByStrikes(FakeNode node, LinkToken token, long version)
        {
            for (int i = 0; i < hub.Core.Context.Limits.FreezeStrikes; i++)
            {
                LinkResponse r = node.CallWild(new RpcSave(token, version, Seed.Set("profile", "{}")), "profile", "wild" + i);
                Assert.IsNotNull(r, "strike " + i + ": no answer");
                Assert.AreEqual(DbStatus.PolicyViolation, r.Status, "strike " + i + ": " + Seed.Describe(r));
            }
            Assert.IsTrue(Wait.Until(() => hub.Core.Registry.IsFrozen(node.NodeId), 8000), "the node was not frozen after " + hub.Core.Context.Limits.FreezeStrikes + " strikes");
        }

        // ====================================================================== the freeze
        /// <summary>
        /// THE FREEZE IS A WRITE DOOR. A node the hub has frozen (it tripped the section policy five times: the hub no longer believes what it writes) is refused Save, SaveMany and BeginTransfer, but "renew and release stay allowed", and a Release carries a FINAL SET:
        /// a full write of the character, in the same transaction that ends the lease. A frozen node that holds a victim's character can therefore still put any policy-conformant content into it, on its way out. A frozen node may give a character BACK; it must not
        /// be able to rewrite it on the way (the hub should release with no final set and keep the last accepted save).
        /// </summary>
        [Test]
        public void Verify_AFrozenNode_CannotStillRewriteACharacterItHolds_ThroughRelease()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord victim = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, victim, "Victim", new Dictionary<string, string> { { "profile", "{\"gold\":10}" }, { "card", "level 1" } });
            LinkGrant g = Seed.Enter(hub, node, victim, ch);
            LinkToken token = Seed.Token(g);
            long version = g.Character.Version;
            FreezeByStrikes(node, token, version);

            LinkResponse save = node.Call(new RpcSave(token, version, Seed.Set("profile", "{\"gold\":999999}")));
            Assert.AreEqual(RpcOutcome.Refused, save.Outcome, "a frozen node's Save: " + Seed.Describe(save));
            Assert.AreEqual(RefuseReason.Frozen, save.Refuse);
            Assert.AreEqual(DbStatus.Ok, node.Call(new RpcRenewLease(token)).Status, "renew stays allowed (spec E6)");

            LinkResponse release = node.Call(new RpcRelease(token, version, Seed.Set("profile", "{\"gold\":999999}")));
            string stored = hub.RawDb.GetCharacter(ch.Id).Section("profile");
            Assert.AreNotEqual("{\"gold\":999999}", stored,
                "a FROZEN node (its saves are refused: the hub no longer trusts what it writes) rewrote the victim's character through Release: answer " + Seed.Describe(release) + ", stored profile is now " + stored);
        }

        // ====================================================================== history and audit: what the holder can overwrite
        /// <summary>
        /// THE ROLLBACK SAFETY NET IS WRITABLE BY THE ATTACKER. The hub's answer to "a compromised node corrupts the characters it holds" is the history (an operator restores a clean version). But history is a RING of 64 rows per character (older rows go as new ones come) and a row
        /// is written at every 20th version: 1,300 saves of garbage, which one link commits in a few seconds (the write rate has no budget), push every row of the clean past out of the ring. Nothing before the attack can be restored any more.
        /// </summary>
        [Test]
        public void Verify_TheHolderOfACharacter_CannotEraseItsHistoryInSeconds()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct, "Hero", new Dictionary<string, string> { { "profile", "{\"gold\":10}" } });
            // an honest session: one save and the logout (a Release leaves a history row of the good state)
            LinkGrant g1 = Seed.Enter(hub, node, acct, ch);
            LinkResponse s1 = node.Call(new RpcSave(Seed.Token(g1), g1.Character.Version, Seed.Set("profile", "{\"gold\":12}")));
            Assert.AreEqual(DbStatus.Ok, s1.Status, Seed.Describe(s1));
            long v1 = ((RpcSaveResult)s1.Body).Version;
            LinkResponse rel = node.Call(new RpcRelease(Seed.Token(g1), v1, Seed.Set("profile", "{\"gold\":12}")));
            Assert.AreEqual(DbStatus.Ok, rel.Status, Seed.Describe(rel));
            long goodVersion = hub.RawDb.GetCharacter(ch.Id).Version;
            Assert.IsTrue(hub.RawDb.ListHistory(ch.Id, 1000).Any(h => h.Version == goodVersion), "the logout left no history row of the good state");
            Assert.AreEqual("{\"gold\":12}", hub.RawDb.GetHistory(ch.Id, goodVersion).Sections["profile"]);

            // the compromised session: garbage, as fast as the link goes
            LinkGrant g2 = Seed.Enter(hub, node, acct, ch);
            LinkToken t2 = Seed.Token(g2);
            long version = g2.Character.Version;
            const int saves = 1500;
            var sw = Stopwatch.StartNew();
            ulong last = 0;
            for (int i = 0; i < saves; i++)
            {
                if (i > 0 && i % 100 == 0)
                {
                    Assert.IsNotNull(node.WaitResponse(last, 30_000), "the hub stopped answering at save " + i);
                    node.AckedUpTo = last;
                }
                last = node.Send(new RpcSave(t2, version + i, Seed.Set("profile", "{\"gold\":" + (1_000_000 + i) + "}")), 30_000);
            }
            LinkResponse end = node.WaitResponse(last, 60_000);
            Assert.IsNotNull(end);
            long ms = sw.ElapsedMilliseconds;
            CharacterRecord now = hub.RawDb.GetCharacter(ch.Id);
            List<HistoryEntry> rows = hub.RawDb.ListHistory(ch.Id, 1000);
            bool goodSurvives = rows.Any(h => h.Version == goodVersion);
            TestContext.Out.WriteLine("MEASURE " + saves + " garbage saves of one link in " + ms + " ms (" + (saves * 1000L / Math.Max(1, ms)) + " saves/s): character version " + goodVersion + " -> " + now.Version + "; history rows now " + rows.Count + ", oldest kept version " + rows.Min(h => h.Version) + "; the clean state (version " + goodVersion + ") survives: " + goodSurvives + " (4-core shared container, .NET 8 JIT, in-memory provider)");
            Assert.IsTrue(goodSurvives,
                saves + " saves of garbage, committed in " + ms + " ms by one link, pushed the clean past out of the history ring (rows kept: " + rows.Count + ", oldest version " + rows.Min(h => h.Version) + "; the clean state was version " + goodVersion + "): an operator can no longer restore anything from before the attack");
        }

        /// <summary>
        /// The same ring, emptied the other way, and with a record of how much the hub writes for it: hand-offs. BeginTransfer (history row "begin" + audit row transfer.begun) and AbortTransfer (audit row transfer.aborted, a new epoch) need no grant and nothing but
        /// a placeable destination: a loop of them is bounded by nothing. The audit trail rows of a state change are NEVER dropped by the provider (only refusals and node reports have the 20 rows a second budget).
        /// </summary>
        [Test]
        public void Verify_ABeginAndAbortLoop_CannotWriteUnlimitedAuditAndHistoryRows()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            FakeNode dest = FakeNode.Connect(hub, "city-2");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct, "Hero");
            LinkGrant g = Seed.Enter(hub, node, acct, ch);
            long goodVersion = hub.RawDb.GetCharacter(ch.Id).Version;
            int auditBefore = hub.RawDb.ReadAudit(1_000_000, null).Count;
            LinkToken token = Seed.Token(g);
            long version = g.Character.Version;
            int cycles = 0;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 80; i++)
            {
                LinkResponse b = node.Call(new RpcBeginTransfer(token, version, Seed.Set(), "city-2", ""));
                if (b == null || b.Status != DbStatus.Ok)
                    break;
                string transferId = ((RpcBeginTransferResult)b.Body).TransferId;
                LinkResponse a = node.Call(new RpcAbortTransfer(token, transferId));
                if (a == null || a.Status != DbStatus.Ok)
                    break;
                LinkGrant back = ((RpcGrantResult)a.Body).Grant;
                token = Seed.Token(back);
                version = back.Character.Version;
                cycles++;
            }
            long ms = sw.ElapsedMilliseconds;
            int rows = hub.RawDb.ReadAudit(1_000_000, null).Count - auditBefore;
            List<HistoryEntry> history = hub.RawDb.ListHistory(ch.Id, 1000);
            TestContext.Out.WriteLine("MEASURE " + cycles + " begin+abort cycles of one link in " + ms + " ms: " + rows + " audit rows written (" + (rows * 1000L / Math.Max(1, ms)) + " rows/s), history rows kept " + history.Count + ", oldest version " + history.Min(h => h.Version) + " (the clean state was " + goodVersion + ") (4-core shared container, .NET 8 JIT, in-memory provider)");
            Assert.GreaterOrEqual(cycles, 60, "the loop could not run (the saga refused?): " + cycles + " cycles");
            // PLACEHOLDER bound: the same 20 rows a second the provider gives node reports and refusals, plus the burst of one window
            long allowed = 20 + 20 * (ms / 1000 + 1);
            Assert.LessOrEqual(rows, allowed, cycles + " hand-off cycles by one node wrote " + rows + " audit rows in " + ms + " ms: state-change rows are never budgeted (PLACEHOLDER bound " + allowed + ")");
        }

        /// <summary>The trade door: SaveMany of the node's own characters writes an "AtomicSave" audit row and a history row per character, every time, with no budget: a compromised node fills the audit trail and rolls the history ring at the speed of the database.</summary>
        [Test]
        public void Verify_ATradeLoop_CannotWriteUnlimitedAuditRows()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord a = Seed.Character(hub.RawDb, acct, "TradeA"), b = Seed.Character(hub.RawDb, acct, "TradeB");
            LinkGrant ga = Seed.Enter(hub, node, acct, a), gb = Seed.Enter(hub, node, acct, b);
            LinkToken ta = Seed.Token(ga), tb = Seed.Token(gb);
            long va = ga.Character.Version, vb = gb.Character.Version;
            int auditBefore = hub.RawDb.ReadAudit(1_000_000, null).Count;
            const int trades = 300;
            var sw = Stopwatch.StartNew();
            ulong last = 0;
            for (int i = 0; i < trades; i++)
            {
                if (i > 0 && i % 100 == 0)
                {
                    Assert.IsNotNull(node.WaitResponse(last, 30_000));
                    node.AckedUpTo = last;
                }
                var items = new List<LinkSaveItem>
                {
                    new LinkSaveItem(ta, va + i, Seed.Set("wallet", "{\"i\":" + i + "}")),
                    new LinkSaveItem(tb, vb + i, Seed.Set("wallet", "{\"i\":" + i + "}")),
                };
                last = node.Send(new RpcSaveMany(items), 30_000);
            }
            LinkResponse end = node.WaitResponse(last, 60_000);
            Assert.IsNotNull(end);
            long ms = sw.ElapsedMilliseconds;
            int rows = hub.RawDb.ReadAudit(1_000_000, null).Count - auditBefore;
            TestContext.Out.WriteLine("MEASURE " + trades + " trades of one link in " + ms + " ms: " + rows + " audit rows (" + (rows * 1000L / Math.Max(1, ms)) + " rows/s), versions " + va + " -> " + hub.RawDb.GetCharacter(a.Id).Version + " (4-core shared container, .NET 8 JIT, in-memory provider)");
            long allowed = 20 + 20 * (ms / 1000 + 1);
            Assert.LessOrEqual(rows, allowed, trades + " trades by one node wrote " + rows + " audit rows in " + ms + " ms (PLACEHOLDER bound " + allowed + " = the provider's 20 rows a second for node reports)");
        }

        /// <summary>
        /// The hub's OWN audit rows travel the node-audit door, whose budget (20 lines a second) is the provider's, not the node's. A node that spends the budget with its reports (all of them answered Executed/Ok) and then misbehaves gets frozen
        /// without the freeze appearing in the audit trail (the alarm and the metric stand, the row that an operator reading the trail would look for does not).
        /// </summary>
        [Test]
        public void Verify_AFloodOfReports_CannotHideTheHubsOwnFreezeRowFromTheAuditTrail()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode node = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct, "Hero");
            LinkGrant g = Seed.Enter(hub, node, acct, ch);
            for (int i = 0; i < hub.Core.Context.Limits.AuditRowsPerSecondPerNode; i++)
                Assert.AreEqual(DbStatus.Ok, node.Call(new RpcReport(ReportKind.Info, "", "noise " + i)).Status, "report " + i);
            FreezeByStrikes(node, Seed.Token(g), g.Character.Version);
            Thread.Sleep(200);
            List<AuditEntry> rows = hub.RawDb.ReadAudit(100_000, null);
            Assert.IsTrue(rows.Any(a => a.Kind == "node.frozen" && a.ServerId == "rogue-1" || a.Kind == "node.frozen" && a.Detail.Contains("rogue-1")),
                "the hub froze the node (alarm counted: " + hub.Metrics.Counter_("sm_hub_alarms_total{kind=\"node_frozen\"}") + ") but there is no node.frozen row in the audit trail: the flood of the node's own reports used up the budget the hub's row needed (rows from nodes: " + rows.Count(a => a.Kind.StartsWith("node.", StringComparison.Ordinal)) + ")");
        }

        // ====================================================================== priority classes
        /// <summary>
        /// STRICT PRIORITY WITH SLOW AGING IS A LEVER. RenewLease, AcceptTransfer and AbortTransfer are class 0, the highest, and anyone may send them with any token (a database call each). A node that keeps a few hundred of them queued keeps every worker busy with class 0,
        /// and a request of a lower class waits until it has AGED to class 0: one class per 2 s, so a save (class 1) waits about 2 s, a login or a read (class 2) about 4 s and a report (class 3) about 6 s, whoever the sender is. The round robin between nodes only
        /// applies inside a class. (The database call takes 1 ms here, like a database on the same network.)
        /// </summary>
        [Test]
        public void Verify_ACheapHighPriorityFlood_CannotDelayAnotherNodesRequestsByWholeSeconds()
        {
            hub = UnitHub.Create(wrapDb: true, tuneOptions: o => o.TimeSource = SystemTimeSource.Instance);
            hub.TestDb.Hook = m =>
            {
                if (m == "RenewLease" || m == "Save" || m == "GetCharacterHeader")
                    Thread.Sleep(1);
            };
            hub.StartWorkers();
            FakeNode flooder = FakeNode.Connect(hub, "rogue-1");
            FakeNode good = FakeNode.Connect(hub, "city-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct, "Hero");
            LinkGrant g = Seed.Enter(hub, good, acct, ch);
            LinkToken token = Seed.Token(g);
            long version = g.Character.Version;

            long Measure(Func<LinkResponse> call)
            {
                var sw = Stopwatch.StartNew();
                LinkResponse r = call();
                Assert.IsNotNull(r, "no answer");
                return sw.ElapsedMilliseconds;
            }

            var baseline = new List<long>();
            for (int i = 0; i < 20; i++)
            {
                baseline.Add(Measure(() =>
                {
                    LinkResponse r = good.Call(new RpcSave(token, version, Seed.Set("profile", "{\"b\":1}")));
                    version = ((RpcSaveResult)r.Body).Version;
                    return r;
                }));
            }
            baseline.Sort();
            long baseMedian = baseline[baseline.Count / 2];

            var stop = new ManualResetEventSlim(false);
            long sent = 0;
            var flood = new Thread(() =>
            {
                try
                {
                    while (!stop.IsSet)
                    {
                        if (sent - flooder.Link.SentCount >= 240)
                        {
                            Thread.Sleep(0);
                            continue;
                        }
                        flooder.Send(new RpcRenewLease(new LinkToken(Ids.New(), "city", 1)), 60_000, null, flooder.NextRequestId - 1);
                        sent++;
                    }
                }
                catch (Exception)
                {
                }
            }) { IsBackground = true };
            flood.Start();
            Thread.Sleep(300);
            long saveMs = 0, headerMs = 0, reportMs = 0;
            long worst = 0;
            try
            {
                var probes = new List<Thread>();
                probes.Add(new Thread(() => headerMs = Measure(() => good.Call(new RpcGetCharacterHeader(Ids.New()), 60_000, 60_000)))); // its own lane: a lane runs its requests in order, and the save must not queue behind the read
                probes.Add(new Thread(() => reportMs = Measure(() => good.Call(new RpcReport(ReportKind.Info, "", "probe"), 60_000, 60_000))));
                foreach (Thread t in probes)
                    t.Start();
                saveMs = Measure(() =>
                {
                    LinkResponse r = good.Call(new RpcSave(token, version, Seed.Set("profile", "{\"a\":1}")), 60_000, 60_000);
                    version = ((RpcSaveResult)r.Body).Version;
                    return r;
                });
                foreach (Thread t in probes)
                    t.Join(30_000);
                worst = saveMs;
            }
            finally
            {
                stop.Set();
                flood.Join(5000);
            }
            TestContext.Out.WriteLine("MEASURE neighbour's latency while one node keeps ~240 RenewLease (class 0) queued: save " + saveMs + " ms (alone: median " + baseMedian + " ms), read (class 2) " + headerMs + " ms, report (class 3) " + reportMs + " ms; the flooder sent " + sent + " renewals (4-core shared container, .NET 8 JIT, database call = 1 ms)");
            Assert.Less(worst, 500, "a save of another node waited " + saveMs + " ms (alone it takes ~" + baseMedian + " ms) because one node kept class 0 busy; reads waited " + headerMs + " ms and reports " + reportMs + " ms (PLACEHOLDER bound 500 ms)");
        }

        // ====================================================================== database read amplification without a grant
        private string MakeBig(FakeNode node, AccountRecord acct)
        {
            CharacterRecord ch = Seed.Character(hub.RawDb, acct, "Big" + Guid.NewGuid().ToString("N").Substring(0, 6));
            LinkGrant g = Seed.Enter(hub, node, acct, ch);
            long version = g.Character.Version;
            for (int k = 0; k < 4; k++)
            {
                SaveSet set = SaveSet.Of(Seed.Nonce(), new Dictionary<string, string>
                {
                    { GameSectionNames[2 * k], new string((char)('a' + 2 * k), 262_000) },
                    { GameSectionNames[2 * k + 1], new string((char)('b' + 2 * k), 262_000) },
                });
                LinkResponse r = node.Call(new RpcSave(Seed.Token(g), version, set), 5000, 20_000);
                Assert.AreEqual(DbStatus.Ok, r.Status, "growing the character, save " + k + ": " + Seed.Describe(r));
                version = ((RpcSaveResult)r.Body).Version;
            }
            return ch.Id;
        }

        /// <summary>
        /// A node with NO grant and NO lease asks for a character it knows the id of (a player of its own that left, a name it saw): the answer is NotHeld, a few bytes. But to answer, the hub first READS THE WHOLE CHARACTER from the database (the full record with every
        /// section, up to 2 MiB) to see whether the node happens to own the lease already. The header (no sections) says the same. Every refused request is a full read.
        /// </summary>
        [Test]
        public void Verify_AnAcquireLeaseThatIsRefused_NeverReadsTheWholeCharacter()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode owner = FakeNode.Connect(hub, "city-1");
            FakeNode rogue = FakeNode.Connect(hub, "rogue-1");
            AccountRecord acct = Seed.Account(hub.RawDb);
            string bigId = MakeBig(owner, acct);
            int before = hub.TestDbCalls("GetCharacter");
            const int attempts = 25;
            for (int i = 0; i < attempts; i++)
            {
                rogue.AckedUpTo = rogue.NextRequestId - 1;
                LinkResponse r = rogue.Call(new RpcAcquireLease(bigId, RealmIds.City));
                Assert.AreEqual(RpcOutcome.Refused, r.Outcome, "attempt " + i + ": " + Seed.Describe(r));
            }
            int reads = hub.TestDbCalls("GetCharacter") - before;
            TestContext.Out.WriteLine("MEASURE " + attempts + " refused AcquireLease requests (about 100 bytes each) for a character of ~2 MiB: " + reads + " full database reads of the character (4-core shared container, .NET 8 JIT)");
            Assert.AreEqual(0, reads, attempts + " refused requests made " + reads + " FULL reads of a ~2 MiB character: ownership is decidable from the header");
        }

        // ====================================================================== the takeover assumption
        /// <summary>
        /// SPEC H: "a holder that does not answer in time is NOT assumed dead: the lease simply runs out (T_lease) and the client waits". That assumes a holder that stops renewing. A COMPROMISED holder that keeps renewing (it is allowed to, any time) and ignores the
        /// ReleaseCharacter of the takeover keeps the character for ever: the account can never play it anywhere else, however long it waits, and the hub has no way to take it back except an operator's fence of the whole host (which also ends every other player there).
        /// </summary>
        [Test]
        public void Verify_ACompromisedHolder_CannotKeepACharacterForEver_ByRenewingAndIgnoringTheTakeover()
        {
            hub = UnitHub.Create();
            hub.StartWorkers();
            FakeNode holder = FakeNode.Connect(hub, "rogue-1");
            FakeNode other = FakeNode.Connect(hub, "city-2");
            AccountRecord acct = Seed.Account(hub.RawDb);
            CharacterRecord ch = Seed.Character(hub.RawDb, acct, "Hostage");
            LinkGrant g = Seed.Enter(hub, holder, acct, ch);
            LinkToken token = Seed.Token(g);
            // the account logs in again, on another node: the takeover step asks the holder to give the character back
            Assert.IsTrue(hub.Core.Registry.SendReleaseCharacter("rogue-1", ch.Id, g.Token.Epoch));
            Assert.AreEqual(1, holder.All<LinkReleaseCharacter>().Count, "the holder was not asked to release");
            long lease = hub.Core.Context.Timing.LeaseMs;
            int renewed = 0;
            for (int i = 0; i < 40; i++) // 40 renewals a third of a lease apart: 10 minutes of hub time at the default timing
            {
                hub.Time.Advance(lease / 3);
                if (holder.Call(new RpcRenewLease(token)).Status == DbStatus.Ok)
                    renewed++;
            }
            Seed.Grant(hub, other, acct, ch);
            LinkResponse take = other.Call(new RpcAcquireLease(ch.Id, RealmIds.City));
            TestContext.Out.WriteLine("MEASURE the holder renewed " + renewed + " times over " + (40 * lease / 3000) + " s of hub time after it was asked to release; the other node's AcquireLease with a grant: " + Seed.Describe(take));
            Assert.AreEqual(DbStatus.Ok, take.Status, "the hub could not take the character from a holder that renewed " + renewed + " times over " + (40 * (lease / 3) / 60_000) + " minutes after being asked to release it: " + Seed.Describe(take));
        }

        // ====================================================================== trades with a foreign character
        /// <summary>
        /// A trade (SaveMany) of the node's OWN character and another node's character, in both orders: one transaction, nothing is written for either, the failing item is named, and the victim's lease and data are untouched.
        /// </summary>
        [Test]
        public void Verify_ATradeThatNamesAForeignCharacter_WritesNothing_NotEvenTheRoguesOwnItem()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode victimNode = FakeNode.Connect(hub, "city-1");
            FakeNode rogue = FakeNode.Connect(hub, "rogue-1");
            AccountRecord va = Seed.Account(hub.RawDb), ra = Seed.Account(hub.RawDb);
            CharacterRecord prize = Seed.Character(hub.RawDb, va, "Prize"), mine = Seed.Character(hub.RawDb, ra, "Mine");
            LinkGrant gp = Seed.Enter(hub, victimNode, va, prize), gm = Seed.Enter(hub, rogue, ra, mine);
            LinkToken forged = new LinkToken(prize.Id, "city", gp.Token.Epoch); // the victim's real realm and epoch: the host is forced to the rogue's own
            CharacterRecord prizeBefore = hub.RawDb.GetCharacter(prize.Id), mineBefore = hub.RawDb.GetCharacter(mine.Id);
            foreach (bool foreignFirst in new[] { false, true })
            {
                var own = new LinkSaveItem(Seed.Token(gm), gm.Character.Version, Seed.Set("profile", "{\"traded\":true}"));
                var foreign = new LinkSaveItem(forged, gp.Character.Version, Seed.Set("profile", "{\"stolen\":true}"));
                LinkResponse r = rogue.Call(new RpcSaveMany(foreignFirst ? new[] { foreign, own } : new[] { own, foreign }));
                Assert.AreEqual(RpcOutcome.Executed, r.Outcome, Seed.Describe(r));
                Assert.AreNotEqual(DbStatus.Ok, r.Status, "a trade naming another node's character was committed (foreignFirst=" + foreignFirst + ")");
                var failure = r.Body as RpcSaveManyFailure;
                Assert.IsNotNull(failure, "no failing index");
                Assert.AreEqual(foreignFirst ? 0 : 1, failure.FailedIndex, "the failing item (foreignFirst=" + foreignFirst + ")");
                CharacterRecord prizeNow = hub.RawDb.GetCharacter(prize.Id), mineNow = hub.RawDb.GetCharacter(mine.Id);
                Assert.AreEqual(prizeBefore.Version, prizeNow.Version, "the victim moved");
                Assert.AreEqual(prizeBefore.Section("profile"), prizeNow.Section("profile"));
                Assert.AreEqual(mineBefore.Version, mineNow.Version, "the rogue's own item was written although the trade failed");
                Assert.AreEqual(mineBefore.Section("profile"), mineNow.Section("profile"));
                Assert.AreEqual(prizeBefore.Lease.ExpiresMs, prizeNow.Lease.ExpiresMs, "the victim's lease was touched");
            }
            AssertNoFaults("foreign trade");
        }

        // ====================================================================== reports cannot forge the audit trail
        /// <summary>
        /// A node's Report is a HINT. Whatever it writes in the detail (a line that looks like the database's own lease.granted row, naming another node), the row that is stored has a kind from the closed list of node kinds, the server id of the AUTHENTICATED node,
        /// no account, and the character only when the node holds it; a report about another node's character is refused and writes nothing; and the victim's own audit trail never gains a row from the rogue.
        /// </summary>
        [Test]
        public void Verify_AReportCannotForgeAnAuditKind_AServerId_OrACharacterTheNodeDoesNotHold()
        {
            hub = UnitHub.Create(wrapDb: true);
            hub.StartWorkers();
            FakeNode victimNode = FakeNode.Connect(hub, "city-1");
            FakeNode rogue = FakeNode.Connect(hub, "rogue-1");
            AccountRecord va = Seed.Account(hub.RawDb);
            CharacterRecord prize = Seed.Character(hub.RawDb, va, "Prize");
            LinkGrant gp = Seed.Enter(hub, victimNode, va, prize);
            string forged = "lease.granted character=" + prize.Id + " server=city-1 epoch " + gp.Token.Epoch + " FORGED";
            foreach (ReportKind kind in Enum.GetValues(typeof(ReportKind)))
            {
                LinkResponse r = rogue.Call(new RpcReport(kind, "", forged));
                Assert.AreEqual(RpcOutcome.Executed, r.Outcome, kind + ": " + Seed.Describe(r));
            }
            LinkResponse about = rogue.Call(new RpcReport(ReportKind.Evidence, prize.Id, "about the victim " + prize.Id));
            Assert.AreEqual(RpcOutcome.Refused, about.Outcome, "a report about another node's character: " + Seed.Describe(about));
            Assert.AreEqual(RefuseReason.NotHeld, about.Refuse);
            var allowedKinds = new HashSet<string> { "node.evidence", "node.conservation", "node.client_abuse", "node.anomaly", "node.info" };
            List<AuditEntry> mine = hub.RawDb.ReadAudit(100_000, null).Where(a => a.Detail.Contains("FORGED") || a.Detail.Contains("about the victim")).ToList();
            Assert.AreEqual(Enum.GetValues(typeof(ReportKind)).Length, mine.Count, "rows written by the rogue's reports: " + string.Join("; ", mine.Select(a => a.ToString())));
            foreach (AuditEntry a in mine)
            {
                Assert.IsTrue(allowedKinds.Contains(a.Kind), "an audit row with kind '" + a.Kind + "' was written by a node's report");
                Assert.AreEqual("rogue-1", a.ServerId, "the row names another server than the authenticated node: " + a);
                Assert.AreEqual("", a.AccountId ?? "", "a node's report wrote an account: " + a);
                Assert.AreEqual("", a.CharacterId ?? "", "a report without a character named one: " + a);
                Assert.LessOrEqual(a.Detail.Length, ClusterLimits.MaxReportDetailChars);
            }
            Assert.IsFalse(hub.RawDb.ReadAudit(100_000, prize.Id).Any(a => a.ServerId == "rogue-1"), "the victim's own trail gained a row from the rogue");
            AssertNoFaults("reports");
        }
    }
}
