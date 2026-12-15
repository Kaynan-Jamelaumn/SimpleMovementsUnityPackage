#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// ACL and timing verification written from the SPEC text (CLUSTER_SPEC D6, F, O5; DESIGN2 4.4, 4.8), not from the production tables: the expected (role x opcode) and (role x account op) tables below are typed
    /// by hand and compared with the code for every byte value and every role value.
    /// </summary>
    public class ClusterVerifyWireAclTimingTests
    {
        private static readonly LinkRole[] AllRoleValues = Enumerable.Range(0, 8).Select(i => (LinkRole)i).ToArray();
        private const LinkRole City = LinkRole.City, Dungeon = LinkRole.Dungeon, Zone = LinkRole.Zone;

        /// <summary>Which roles may SEND each node-to-hub opcode on an established link (spec F, C2, O5): nothing else may be sent by anybody.</summary>
        private static readonly Dictionary<byte, LinkRole> SpecSenders = new Dictionary<byte, LinkRole>
        {
            [0x10] = City | Dungeon | Zone, // Heartbeat
            [0x11] = City | Dungeon | Zone, // NodeReport
            [0x12] = City | Dungeon | Zone, // Request (the operation has its own table)
            [0x13] = City | Dungeon | Zone, // ResolveRequest
            [0x14] = Dungeon,               // RunReady
            [0x15] = Dungeon,               // RunEnded
            [0x20] = City | Dungeon | Zone, // ClientOpen
            [0x21] = City | Dungeon | Zone, // ClientFrame
            [0x22] = City | Dungeon | Zone, // ClientClosed
            [0x23] = City | Dungeon | Zone, // ClientViolation
            [0x24] = City | Dungeon | Zone, // EnterResult
            [0x25] = City,                  // WorldLeft
        };

        /// <summary>Operations by role (E5, O2): a lease is taken (with a grant) only by the city, a run is asked for only by the city.</summary>
        private static LinkRole SpecOpRoles(RpcOp op) => op == RpcOp.AcquireLease || op == RpcOp.AllocateRun ? City : City | Dungeon | Zone;

        /// <summary>Client account operations that may be relayed through a node of the role (DESIGN2 4.4, D6).</summary>
        private static LinkRole SpecAccountRoles(byte op)
        {
            switch (op)
            {
                case AccountOps.Login: case AccountOps.Register: case AccountOps.ListCharacters: case AccountOps.CreateCharacter:
                case AccountOps.DeleteCharacter: case AccountOps.EnterWorld: case AccountOps.LeaveWorld: case AccountOps.ChangePassword:
                case AccountOps.Resume: case AccountOps.LogOutEverywhere:
                    return City;
                case AccountOps.Logout: case AccountOps.Ping: case AccountOps.Redeem:
                    return City | Dungeon | Zone;
                default:
                    return LinkRole.None; // DevLogin and every server-to-client op: nobody
            }
        }

        [Test]
        public void Verify_OpcodeAclMatchesTheSpecForEveryByteAndEveryRoleValue()
        {
            var wrong = new List<string>();
            foreach (LinkRole role in AllRoleValues)
                for (int op = 0; op < 256; op++)
                {
                    bool single = role == City || role == Dungeon || role == Zone;
                    bool expected = single && SpecSenders.TryGetValue((byte)op, out LinkRole senders) && (senders & role) == role;
                    if (LinkAcl.Accepts(role, (byte)op) != expected)
                        wrong.Add(role + " 0x" + op.ToString("x2", CultureInfo.InvariantCulture) + " expected " + expected);
                }
            Assert.IsEmpty(wrong, string.Join("; ", wrong.Take(10)));
        }

        [Test]
        public void Verify_OperationAclMatchesTheSpecForEveryByteAndEveryRoleValue()
        {
            var wrong = new List<string>();
            foreach (LinkRole role in AllRoleValues)
                for (int op = 0; op < 256; op++)
                {
                    bool single = role == City || role == Dungeon || role == Zone;
                    bool known = Enum.IsDefined(typeof(RpcOp), (byte)op);
                    bool expected = single && known && (SpecOpRoles((RpcOp)op) & role) == role;
                    if (LinkAcl.AcceptsRpc(role, (byte)op) != expected)
                        wrong.Add(role + " rpc " + op + " expected " + expected);
                }
            Assert.IsEmpty(wrong, string.Join("; ", wrong.Take(10)));
        }

        [Test]
        public void Verify_AccountRelayAclMatchesTheSpecForEveryByteAndEveryRoleValue()
        {
            var wrong = new List<string>();
            foreach (LinkRole role in AllRoleValues)
                for (int op = 0; op < 256; op++)
                {
                    bool single = role == City || role == Dungeon || role == Zone;
                    bool expected = single && (SpecAccountRoles((byte)op) & role) == role && SpecAccountRoles((byte)op) != LinkRole.None;
                    if (LinkAcl.MayRelayAccountOp(role, (byte)op) != expected)
                        wrong.Add(role + " account op 0x" + op.ToString("x2", CultureInfo.InvariantCulture) + " expected " + expected);
                }
            Assert.IsEmpty(wrong, string.Join("; ", wrong.Take(10)));
        }

        [Test]
        public void Verify_ADungeonNodeCanRelayNeitherLoginNorRegisterNorChangePassword_AndNoNodeCanRelayDevLogin()
        {
            foreach (LinkRole role in new[] { Dungeon, Zone })
                foreach (byte op in new[] { AccountOps.Login, AccountOps.Register, AccountOps.ChangePassword, AccountOps.CreateCharacter, AccountOps.DeleteCharacter, AccountOps.ListCharacters, AccountOps.EnterWorld, AccountOps.LeaveWorld })
                    Assert.IsFalse(LinkAcl.MayRelayAccountOp(role, op), role + " may relay 0x" + op.ToString("x2", CultureInfo.InvariantCulture));
            foreach (LinkRole role in AllRoleValues)
                Assert.IsFalse(LinkAcl.MayRelayAccountOp(role, AccountOps.DevLogin), "DevLogin for " + role);
        }

        [Test]
        public void Verify_EveryAccountOpOfTheAccountProtocolIsInTheTable_SoNothingNewIsRelayableByOmission()
        {
            // a new op added to AccountOps must be a conscious row of the ACL (default is "nobody": safe, but the table must say so)
            var inTable = new HashSet<byte>(LinkAcl.AccountOpRows.Select(r => r.Op));
            foreach (System.Reflection.FieldInfo f in typeof(AccountOps).GetFields())
                if (f.IsLiteral && f.FieldType == typeof(byte))
                    Assert.IsTrue(inTable.Contains((byte)f.GetRawConstantValue()), "AccountOps." + f.Name + " has no row in LinkAcl");
        }

        [Test]
        public void Verify_NoNodeCanSendAHubToNodeOpcode_AndEveryEntryPointRefusesIt()
        {
            foreach (LinkOpcodeInfo row in LinkOpcodes.Rows.Where(r => r.Direction == LinkDirection.HubToNode))
                foreach (LinkRole role in AllRoleValues)
                {
                    byte[] bytes = { row.Value, 0, 0, 0, 0, 0, 0, 0, 0 };
                    Assert.IsFalse(LinkAcl.Accepts(role, row.Value), role + " may send " + row.Name);
                    Assert.IsFalse(LinkCodec.TryDecode(bytes, 0, bytes.Length, LinkDirection.NodeToHub, role, null, out _, out _), role + " got " + row.Name + " decoded as node-to-hub");
                }
        }

        [Test]
        public void Verify_ADungeonNodeCannotAskForACityOnlyOperation_EvenWithAWellFormedBody()
        {
            var bodies = new RpcBody[]
            {
                new RpcAcquireLease(new string('a', 32), "city"),
                new RpcAllocateRun("k", "p", new[] { "m" }),
            };
            foreach (RpcBody b in bodies)
            {
                byte[] bytes = LinkCodec.Encode(new LinkRequest(3, 1000, 0, b));
                foreach (LinkRole role in new[] { Dungeon, Zone })
                {
                    Assert.IsFalse(LinkCodec.TryDecode(bytes, 0, bytes.Length, LinkDirection.NodeToHub, role, null, out _, out LinkDecodeError e), role + " " + b.Op);
                    Assert.AreEqual(LinkDecodeError.NotAllowed, e);
                }
                Assert.IsTrue(LinkCodec.TryDecode(bytes, 0, bytes.Length, LinkDirection.NodeToHub, City, null, out _, out _), "the city may ask for " + b.Op);
            }
        }

        // ================================================================================================ timing: a search for configurations that Validate() accepts and that break an independent safety property
        private static int LogUniform(Random r, int lo, int hi) => (int)Math.Round(Math.Exp(Math.Log(lo) + r.NextDouble() * (Math.Log(hi) - Math.Log(lo))));

        [Test]
        public void Verify_AnyTimingThatValidatesHasNoSplitBrainWindowAndKeepsItsOrdering()
        {
            var rnd = new Random(20260612);
            int valid = 0;
            var broken = new Dictionary<string, string>();
            for (int i = 0; i < 400_000; i++)
            {
                var t = new ClusterTiming
                {
                    LeaseMs = LogUniform(rnd, 3_000, 400_000),
                    RenewMs = LogUniform(rnd, 500, 120_000),
                    RpcMs = LogUniform(rnd, 200, 60_000),
                    HeartbeatMs = LogUniform(rnd, 200, 30_000),
                    SlackMs = rnd.Next(0, 20_000),
                    ReconnectCapMs = LogUniform(rnd, 500, 60_000),
                    HubStartMs = rnd.Next(0, 30_000),
                    AuthMs = LogUniform(rnd, 200, 20_000),
                    PumpMs = rnd.Next(0, 10_000),
                    ClockSkewPpm = rnd.Next(0, 100_000),
                    RedirectTtlMs = LogUniform(rnd, 1_000, 120_000),
                    ClientReconnectMs = LogUniform(rnd, 1_000, 120_000),
                    TransferTtlMs = LogUniform(rnd, 5_000, 400_000),
                    DbOpDeadlineMs = LogUniform(rnd, 100, 60_000),
                };
                t.DeadMs = rnd.Next(2) == 0 ? (int)t.MinDeadMs : (int)t.MinDeadMs + rnd.Next(0, 30_000);
                if (t.Validate().Count != 0)
                    continue;
                valid++;
                string cfg = " [lease " + t.LeaseMs + " renew " + t.RenewMs + " rpc " + t.RpcMs + " hb " + t.HeartbeatMs + " pump " + t.PumpMs + " dead " + t.DeadMs + " slack " + t.SlackMs + " ppm " + t.ClockSkewPpm + "]";
                void Prop(string name, bool holds)
                {
                    if (!holds && !broken.ContainsKey(name))
                        broken[name] = cfg;
                }
                // 1. the node stops acting (freeze + its own latency + clock-rate error) before the hub's lease can end: no split brain
                Prop("freeze+pump+skew <= lease", t.FreezeMs + t.PumpMs + t.SkewAllowanceMs <= t.LeaseMs);
                // 2. the hub declares a node dead only after it must have frozen and its last resolve window passed
                Prop("dead >= freeze + 2 rpc + slack", t.DeadMs >= t.FreezeMs + 2L * t.RpcMs + t.SlackMs);
                // 3. a lost renewal can be retried and resolved before the freeze
                Prop("renew + 2 rpc + pump <= freeze", t.RenewMs + 2L * t.RpcMs + t.PumpMs <= t.FreezeMs);
                // 4. a hub restart that the nodes survive
                Prop("restart needed <= restart tolerance", t.RestartNeededMs <= t.RestartToleranceMs);
                // 5. the hub keeps a result at least as long as a request can still be started, answered and resolved
                Prop("dedupe retention >= 3 rpc", t.DedupeRetentionMs >= 3L * t.RpcMs);
                // 6. suspect before dead, dead after at least one idle timeout
                Prop("idle timeout < dead", t.IdleTimeoutMs < t.DeadMs);
                // 7. a request may wait its deadline in the queue and then take the database's own deadline: the node's resolve (T_rpc) must not be later than the first answer could be
                Prop("renew is not due before the previous one's deadline ends", t.RenewMs >= t.DbOpDeadlineMs);
                // 8. THE ONE THAT FAILS TODAY: a node whose pump is as late as the budget says still heartbeats inside the hub's idle timeout
                Prop("idle timeout >= heartbeat + pump", t.IdleTimeoutMs >= t.HeartbeatMs + t.PumpMs);
            }
            TestContext.Progress.WriteLine("VTIMING " + valid + " of 400000 random configurations validate");
            Assert.Greater(valid, 2000, "the search space is too far from valid configurations to prove anything");
            // properties 1..7 must hold for everything that validates; 8 is the known gap (also asserted on its own in ClusterVerifyWireFindingsTests)
            var unexpected = broken.Where(kv => kv.Key != "idle timeout >= heartbeat + pump").ToList();
            Assert.IsEmpty(unexpected, "configurations that validate but break a property:\n" + string.Join("\n", unexpected.Select(kv => "  " + kv.Key + kv.Value)));
            if (broken.ContainsKey("idle timeout >= heartbeat + pump"))
                TestContext.Progress.WriteLine("VTIMING known gap (asserted by Verify_ValidateRefusesAPumpDelayThatTheIdleTimeoutCannotSurvive): idle < heartbeat + pump for" + broken["idle timeout >= heartbeat + pump"]);
        }

        [Test]
        public void Verify_TheTransportDefaultsAreTheTimingDefaults()
        {
            var t = new ClusterTiming();
            var o = new SecureTcpOptions();
            Assert.AreEqual(t.IdleTimeoutMs, o.IdleTimeoutMs, "the idle timeout of the transport is 3 x T_hb of the timing budget");
            Assert.AreEqual(t.ReconnectCapMs, o.ReconnectCapMs);
            Assert.AreEqual(t.AuthMs, o.PreAuthTimeoutMs);
            Assert.AreEqual(ClusterLimits.MaxMessageBytes, o.MaxMessageBytes, "one message ceiling for the codec and the transport");
            Assert.AreEqual(ClusterProtocol.ProtocolVersion, o.ProtocolVersion);
            Assert.AreEqual(BuildId.Current, o.BuildId);
        }

        [Test]
        public void Verify_TheDefaultBuildIdIsOnlyAFallbackAndSaysSo()
        {
            // two builds of different code with the same protocol version carry the same default build id: the "same build" rule only holds when the operator sets SM_BUILD_ID.
            // The fallback must be recognisable as such, so that a production start can refuse it.
            string fallback = BuildId.Resolve(null, null);
            StringAssert.StartsWith("p", fallback);
            Assert.AreEqual(fallback, BuildId.Resolve("", "1.0.0"), "the fallback does not depend on the code at all");
            Assert.IsTrue(typeof(BuildId).GetMethod("IsFallback") != null || typeof(BuildId).GetProperty("IsFallback") != null, "BuildId has no way to tell that the id is the protocol-version fallback (a production deployment cannot refuse to start on it)");
        }
    }
}
#endif
