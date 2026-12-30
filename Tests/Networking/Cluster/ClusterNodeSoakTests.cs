#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Persistence;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// A seeded, randomised FAULT-INJECTION SOAK of the node against the fake hub: many threads, tens of thousands of requests, a hub that drops requests and answers, delays, holds, closes the link at every message boundary, and a chaos thread that kills links
    /// and restarts the hub (which then forgets everything it knew about requests). What must hold at the end, whatever the interleaving:
    /// <list type="number">
    /// <item>no request id ever executed twice at the hub (exactly-once per request id);</item>
    /// <item>no WRITE (a nonce) was applied more than once, and every write a caller was told had landed IS in the database, with the version and text the caller was given: no acknowledged save is lost;</item>
    /// <item>no write the callers did not know about landed (every Ok execution at the hub is one a caller adopted);</item>
    /// <item>nothing the node holds grew without bound, and nothing is left in flight.</item>
    /// </list>
    /// The seed is printed; <c>SM_NODE_SOAK_SEED</c> and <c>SM_NODE_SOAK_RPCS</c> override the defaults (a random seed, 50,000 calls). The seed fixes the FAULT each request ordinal gets and each thread's choices; the interleaving of threads is the operating system's.
    /// </summary>
    [TestFixture]
    [Category("Soak")]
    public class ClusterNodeSoakTests
    {
        private static int EnvInt(string name, int fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) && n > 0 ? n : fallback;
        }

        /// <summary>The fault the request with this ordinal gets: a pure function of the seed (about 12% of requests are faulted).</summary>
        private static HubFault FaultFor(int seed, int ordinal)
        {
            var rng = new Random(unchecked(seed * 1_000_003 + ordinal * 7919));
            double x = rng.NextDouble();
            if ((x -= 0.88) < 0)
                return HubFault.None;
            if ((x -= 0.020) < 0)
                return HubFault.Of(HubFaultKind.DropRequest);
            if ((x -= 0.020) < 0)
                return HubFault.Of(HubFaultKind.ExecuteDropResponse);
            if ((x -= 0.020) < 0)
                return HubFault.Of(HubFaultKind.DelayResponse, 60 + rng.Next(80));
            if ((x -= 0.015) < 0)
                return HubFault.Of(HubFaultKind.CloseBeforeExecute);
            if ((x -= 0.015) < 0)
                return HubFault.Of(HubFaultKind.CloseAfterExecute);
            if ((x -= 0.015) < 0)
                return HubFault.Of(HubFaultKind.CloseAfterResponse);
            return HubFault.Of(HubFaultKind.Hold, 80 + rng.Next(60));
        }

        private sealed class Owned
        {
            public string Id;
            public LeaseToken Token;
            public long Version;
            public string LastText = "";
            public string LastNonce = "";
            /// <summary>Every nonce this owner has sent for this character, and the text it was meant to write: a write that landed late (a request the caller gave up on, that the hub ran afterwards) is found by its nonce.</summary>
            public readonly Dictionary<string, string> Sent = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        private sealed class Report
        {
            public readonly ConcurrentQueue<string> Failures = new ConcurrentQueue<string>();
            public readonly ConcurrentDictionary<string, byte> Landed = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            public long Calls;
            public long Saves;
            public long SaveManys;
            public long Releases;
            public long Reads;
            public long Renews;
            public long Acquires;
            public long Reports;
            public long Retries;
            public long Unknowns;
        }

        [Test]
        [Timeout(1_200_000)]
        public void FiftyThousandCalls_WithRandomLinkClosesAndHubRestarts_NoRequestRunsTwice_NoAcknowledgedSaveIsLost()
        {
            int total = EnvInt("SM_NODE_SOAK_RPCS", 50_000);
            int seed = EnvInt("SM_NODE_SOAK_SEED", (int)(DateTime.UtcNow.Ticks & 0x3fffffff));
            string tag = "[seed " + seed + ", " + total + " calls]";
            TestContext.Out.WriteLine("SOAK seed=" + seed + " calls=" + total);
            Console.Error.WriteLine("SOAK seed=" + seed + " calls=" + total);

            using (var rig = new NodeHubRig())
            {
                rig.TRpcMs = 40;
                rig.THbMs = 500;
                // SM_NODE_SOAK_WRITE_BUDGET_MS / SM_NODE_SOAK_CONTROL_BUDGET_MS shorten the callers' patience (a stress knob: a short budget makes callers give up on requests the hub is still running, over and over, which is exactly what a starved machine does)
                int writeBudget = EnvInt("SM_NODE_SOAK_WRITE_BUDGET_MS", 6000);
                int controlBudget = EnvInt("SM_NODE_SOAK_CONTROL_BUDGET_MS", 2500);
                NodeAgent agent = rig.StartAgent(rig.City1(), o =>
                {
                    o.ControlCallBudgetMs = controlBudget;
                    o.WriteCallBudgetMs = writeBudget;
                    o.OrphanTtlMs = 3000;
                });
                try
                {
                    const int Workers = 12;
                    const int PerWorker = 4;
                    var owned = new List<List<Owned>>();
                    for (int w = 0; w < Workers; w++)
                    {
                        var mine = new List<Owned>();
                        for (int k = 0; k < PerWorker; k++)
                        {
                            NodeHubRig.Leased l = rig.Lease(agent);
                            mine.Add(new Owned { Id = l.CharacterId, Token = l.Token, Version = l.Version });
                        }
                        owned.Add(mine);
                    }

                    rig.Script = r => FaultFor(seed, r.Ordinal);
                    var report = new Report();
                    long done = 0;
                    var cts = new CancellationTokenSource();
                    HostIdentity id = agent.Identity;
                    var host = new HostRef(id.ServerId, id.Generation, "city");

                    var chaos = new Thread(() =>
                    {
                        var rng = new Random(seed ^ 0x5a5a5a);
                        while (!cts.IsCancellationRequested)
                        {
                            Thread.Sleep(20 + rng.Next(100));
                            try
                            {
                                if (rng.NextDouble() < 0.012)
                                    rig.Restart(rng.Next(25));
                                else
                                    rig.KillLinks();
                            }
                            catch (Exception)
                            {
                                // the chaos thread must never fail the test by itself
                            }
                        }
                    }) { IsBackground = true, Name = "soak-chaos" };

                    var threads = new List<Thread>();
                    for (int w = 0; w < Workers; w++)
                    {
                        int wid = w;
                        var t = new Thread(() =>
                        {
                            var rng = new Random(seed + 17 * wid + 1);
                            try
                            {
                                WorkerLoop(agent.Database, host, owned[wid], wid, rng, report, ref done, total, cts.Token);
                            }
                            catch (Exception e)
                            {
                                report.Failures.Enqueue("worker " + wid + " crashed: " + e);
                                cts.Cancel();
                            }
                        }) { IsBackground = true, Name = "soak-worker-" + wid };
                        threads.Add(t);
                    }

                    var clock = Stopwatch.StartNew();
                    chaos.Start();
                    foreach (Thread t in threads)
                        t.Start();
                    foreach (Thread t in threads)
                        Assert.IsTrue(t.Join(TimeSpan.FromMinutes(18)), "a worker is stuck " + tag);
                    cts.Cancel();
                    chaos.Join(5000);
                    long millis = clock.ElapsedMilliseconds;

                    // everything restarts into a quiet world: the node settles what is still in flight
                    Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Live, 30_000), "the node is live again " + tag);
                    Assert.IsTrue(NodeKit.WaitFor(() => agent.Rpc.InFlightCount == 0 && agent.Rpc.QueuedCount == 0, 30_000), "nothing stays in flight or queued " + tag + " in flight " + agent.Rpc.InFlightCount + " queued " + agent.Rpc.QueuedCount);

                    string failures = string.Join("\n", report.Failures.Take(10));
                    Assert.AreEqual(0, report.Failures.Count, tag + " the workers found:\n" + failures);

                    // ---- what a session does before its next write: read the header and adopt a write of its own that the hub ran late (a request the caller had given up on)
                    foreach (List<Owned> mine in owned)
                        foreach (Owned c in mine)
                        {
                            CharacterRecord h = rig.Db.GetCharacterHeader(c.Id);
                            if (h != null && h.Version == c.Version + 1 && h.LastNonce != null && c.Sent.TryGetValue(h.LastNonce, out string lateText))
                            {
                                c.Version = h.Version;
                                c.LastNonce = h.LastNonce;
                                c.LastText = lateText;
                                report.Landed[h.LastNonce] = 1;
                            }
                        }

                    // ---- the hub's own record
                    IReadOnlyList<HubExecution> executions = rig.ExecutionsCopy();
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (HubExecution e in executions)
                        Assert.IsTrue(seen.Add(e.Incarnation + "/" + e.RequestId), tag + " request " + e.RequestId + " executed twice at the hub");
                    // a write (operation + nonce) reaches the database ONCE, whatever its status: a node that resent it after an unanswered request, instead of proving by a read that it had not landed, would show up here
                    var runsByWrite = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (HubExecution e in executions)
                        if ((e.Op == RpcOp.Save || e.Op == RpcOp.Release || e.Op == RpcOp.SaveMany) && !string.IsNullOrEmpty(e.Nonce))
                        {
                            string key = e.Op + "|" + e.Nonce;
                            runsByWrite[key] = runsByWrite.TryGetValue(key, out int k) ? k + 1 : 1;
                        }
                    foreach (KeyValuePair<string, int> kv in runsByWrite)
                        if (kv.Value != 1)
                        {
                            string[] parts = kv.Key.Split(new[] { '|' }, 2);
                            string detail = string.Join("; ", executions.Where(x => x.Op.ToString() == parts[0] && x.Nonce == parts[1])
                                .Select(x => "request " + x.RequestId + " " + x.Status + " v" + x.Version + " hub instance " + x.HubInstance + " seq " + x.Seq));
                            string[] needles = executions.Where(x => x.Op.ToString() == parts[0] && x.Nonce == parts[1]).Select(x => "#" + x.RequestId + " ").Concat(new[] { parts[1] }).ToArray();
                            Assert.Fail(tag + " the write " + kv.Key + " reached the database " + kv.Value + " times (a blind resend of a non-idempotent request): " + detail + "\nTRAIL:\n" + string.Join("\n", rig.TrailSlice(needles)));
                        }
                    var okByNonce = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (HubExecution e in executions)
                    {
                        if (e.Status != DbStatus.Ok || (e.Op != RpcOp.Save && e.Op != RpcOp.Release && e.Op != RpcOp.SaveMany) || string.IsNullOrEmpty(e.Nonce))
                            continue;
                        foreach (string n in e.Nonce.Split(','))
                            okByNonce[n] = okByNonce.TryGetValue(n, out int c) ? c + 1 : 1;
                    }
                    foreach (KeyValuePair<string, int> kv in okByNonce)
                        Assert.AreEqual(1, kv.Value, tag + " the write " + kv.Key + " was applied " + kv.Value + " times");
                    foreach (string landed in report.Landed.Keys)
                        Assert.IsTrue(okByNonce.ContainsKey(landed), tag + " a write the caller adopted as landed is not in the hub's record: " + landed);
                    foreach (string n in okByNonce.Keys)
                        Assert.IsTrue(report.Landed.ContainsKey(n), tag + " a write landed that no caller knew about: " + n);

                    // ---- the database's own state: no acknowledged save is lost
                    foreach (List<Owned> mine in owned)
                        foreach (Owned c in mine)
                        {
                            CharacterRecord row = rig.Db.GetCharacter(c.Id);
                            Assert.AreEqual(c.Version, row.Version, tag + " version of " + c.Id);
                            Assert.AreEqual(c.LastText, row.Section("inventory") ?? "", tag + " text of " + c.Id);
                            Assert.AreEqual(c.LastNonce, row.LastNonce, tag + " last nonce of " + c.Id);
                            Assert.IsNotNull(row.Lease, tag + " lease of " + c.Id);
                            Assert.AreEqual(c.Token.Epoch, row.Lease.Epoch, tag + " epoch of " + c.Id);
                        }

                    Assert.LessOrEqual(agent.Database.TrackedCharacters, Workers * PerWorker, "the node's table is bounded by what it holds");
                    long requests = rig.RequestCount;
                    string summary = "SOAK " + tag + ": " + Interlocked.Read(ref report.Calls) + " calls (" + report.Saves + " saves, " + report.SaveManys + " save-manys, " + report.Releases + " release/acquire cycles, " + report.Renews + " renewals, " + report.Reads + " header reads, "
                        + report.Reports + " reports, " + report.Acquires + " acquires), " + requests + " requests reached the hub, " + executions.Count + " executions, " + report.Retries + " retries, " + report.Unknowns + " unknown outcomes, " + agent.Hub.LinksEstablished + " links, "
                        + "resolves " + agent.Rpc.Resolves + ", in " + millis + " ms (4-core shared container, .NET 8 JIT)";
                    TestContext.Out.WriteLine(summary);
                    Console.Error.WriteLine(summary);
                    Assert.GreaterOrEqual(Interlocked.Read(ref report.Calls), total, tag);
                    Assert.Greater(agent.Hub.LinksEstablished, 5, "the chaos really closed links");
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- one worker
        private static void WorkerLoop(RemoteCharacterDatabase db, HostRef host, List<Owned> mine, int wid, Random rng, Report report, ref long done, int total, CancellationToken stop)
        {
            long counter = 0;
            while (!stop.IsCancellationRequested && Interlocked.Read(ref done) < total && report.Failures.IsEmpty)
            {
                double x = rng.NextDouble();
                Owned c = mine[rng.Next(mine.Count)];
                string text = "w" + wid + "-" + (counter++);
                if (x < 0.55)
                {
                    Save(db, c, text, report, stop);
                    Interlocked.Increment(ref report.Saves);
                }
                else if (x < 0.70)
                {
                    Renew(db, c, report, stop);
                    Interlocked.Increment(ref report.Renews);
                }
                else if (x < 0.80)
                {
                    ReadAndCheck(db, c, report, stop);
                    Interlocked.Increment(ref report.Reads);
                }
                else if (x < 0.85)
                {
                    Owned d = mine[(mine.IndexOf(c) + 1) % mine.Count];
                    SaveMany(db, c, d, text, "m-" + text, report, stop);
                    Interlocked.Increment(ref report.SaveManys);
                }
                else if (x < 0.90)
                {
                    db.Audit("soak.info", c.Id, "acct", "srv", "soak " + text, 0);
                    Interlocked.Increment(ref report.Reports);
                }
                else if (x < 0.95)
                {
                    ReleaseAndReacquire(db, host, c, text, report, stop);
                    Interlocked.Increment(ref report.Releases);
                }
                else
                {
                    Reacquire(db, host, c, report, stop);
                    Interlocked.Increment(ref report.Acquires);
                }
                Interlocked.Increment(ref done);
                Interlocked.Increment(ref report.Calls);
            }
        }

        private static void Fail(Report report, string what)
        {
            report.Failures.Enqueue(what);
        }

        private static void Backoff(Report report, int attempt, CancellationToken stop)
        {
            Interlocked.Increment(ref report.Retries);
            Thread.Sleep(Math.Min(60, 3 + attempt * 4));
        }

        /// <summary>Reads the header until the hub shows it (what the session layer does to settle an unanswered write).</summary>
        private static CharacterRecord Header(RemoteCharacterDatabase db, Owned c, Report report, CancellationToken stop)
        {
            for (int attempt = 0; attempt < 400 && !stop.IsCancellationRequested; attempt++)
            {
                try
                {
                    CharacterRecord h = db.GetCharacterHeader(c.Id);
                    if (h != null)
                        return h;
                    Fail(report, "the hub does not show the header of a character this node holds: " + c.Id);
                    return null;
                }
                catch (DbUnavailableException)
                {
                    Backoff(report, attempt, stop);
                }
            }
            Fail(report, "the header of " + c.Id + " could not be read");
            return null;
        }

        private static void Adopt(Owned c, string text, string nonce, long version, Report report)
        {
            c.Version = version;
            c.LastText = text;
            c.LastNonce = nonce;
            report.Landed[nonce] = 1;
        }

        /// <summary>
        /// One save, the way the SESSION LAYER does it: every attempt is a NEW capture with a NEW nonce (all based on the same version, so at most one of them can land); an answer that is unknown is settled by reading the header, and a nonce of ours that is stored is
        /// adopted, whichever attempt it was. The one place where a nonce can reach the hub twice is therefore the node's OWN resend (NotExecuted, or a reconcile that proved nothing landed): exactly what the soak checks.
        /// </summary>
        private static void Save(RemoteCharacterDatabase db, Owned c, string text, Report report, CancellationToken stop)
        {
            for (int attempt = 0; attempt < 400 && !stop.IsCancellationRequested && report.Failures.IsEmpty; attempt++)
            {
                string nonce = Ids.New();
                c.Sent[nonce] = text;
                bool settle = false;
                try
                {
                    DbResult<long> r = db.Save(c.Token, c.Version, NodeKit.Set(nonce, "inventory", text), 0, 0);
                    if (r.IsOk)
                    {
                        if (r.Value != c.Version + 1)
                        {
                            Fail(report, "a save of " + c.Id + " at version " + c.Version + " answered version " + r.Value);
                            return;
                        }
                        Adopt(c, text, nonce, r.Value, report);
                        return;
                    }
                    if (r.Status == DbStatus.Conflict)
                        settle = true;
                    else if (r.Status == DbStatus.Throttled || r.Status == DbStatus.Unavailable || r.Status == DbStatus.Denied)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    else
                    {
                        Fail(report, "a save of " + c.Id + " ended " + r.Status + " while this node holds the lease");
                        return;
                    }
                }
                catch (DbThrottledException)
                {
                    Backoff(report, attempt, stop);
                    continue;
                }
                catch (DbUnavailableException e)
                {
                    if (!e.OutcomeUnknown)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    Interlocked.Increment(ref report.Unknowns);
                    settle = true;
                }
                if (settle)
                {
                    CharacterRecord h = Header(db, c, report, stop);
                    if (h == null)
                        return;
                    if (h.Version == c.Version + 1 && h.LastNonce != null && c.Sent.TryGetValue(h.LastNonce, out string landedText))
                    {
                        Adopt(c, landedText, h.LastNonce, h.Version, report);   // a write of ours landed: this attempt's or an earlier one's that the hub ran late
                        return;
                    }
                    if (h.Version != c.Version)
                    {
                        Fail(report, "after an unanswered write the stored version of " + c.Id + " is " + h.Version + " (nonce " + h.LastNonce + "), not " + c.Version + " and not one of our writes");
                        return;
                    }
                    Backoff(report, attempt, stop); // nothing landed (yet): a NEW capture
                }
            }
            if (report.Failures.IsEmpty && !stop.IsCancellationRequested)
                Fail(report, "a save of " + c.Id + " never ended");
        }

        private static void SaveMany(RemoteCharacterDatabase db, Owned a, Owned b, string textA, string textB, Report report, CancellationToken stop)
        {
            var triedA = new List<string>();
            var triedB = new List<string>();
            for (int attempt = 0; attempt < 400 && !stop.IsCancellationRequested && report.Failures.IsEmpty; attempt++)
            {
                string nonceA = Ids.New(), nonceB = Ids.New();
                triedA.Add(nonceA);
                triedB.Add(nonceB);
                a.Sent[nonceA] = textA;
                b.Sent[nonceB] = textB;
                var items = new List<SaveItem>
                {
                    new SaveItem { Token = a.Token, ExpectedVersion = a.Version, Set = NodeKit.Set(nonceA, "inventory", textA) },
                    new SaveItem { Token = b.Token, ExpectedVersion = b.Version, Set = NodeKit.Set(nonceB, "inventory", textB) },
                };
                bool settle = false;
                try
                {
                    DbResult<List<long>> r = db.SaveMany(items, 0, 0);
                    if (r.IsOk)
                    {
                        if (r.Value[0] != a.Version + 1 || r.Value[1] != b.Version + 1)
                        {
                            Fail(report, "a trade answered versions " + string.Join(",", r.Value) + " for " + a.Version + " and " + b.Version);
                            return;
                        }
                        Adopt(a, textA, nonceA, r.Value[0], report);
                        Adopt(b, textB, nonceB, r.Value[1], report);
                        return;
                    }
                    if (r.Status == DbStatus.Conflict)
                        settle = true;
                    else if (r.Status == DbStatus.Throttled || r.Status == DbStatus.Unavailable || r.Status == DbStatus.Denied)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    else
                    {
                        Fail(report, "a trade ended " + r.Status);
                        return;
                    }
                }
                catch (DbThrottledException)
                {
                    Backoff(report, attempt, stop);
                    continue;
                }
                catch (DbUnavailableException e)
                {
                    if (!e.OutcomeUnknown)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    Interlocked.Increment(ref report.Unknowns);
                    settle = true;
                }
                if (settle)
                {
                    CharacterRecord ha = Header(db, a, report, stop), hb = Header(db, b, report, stop);
                    if (ha == null || hb == null)
                        return;
                    int landedA = ha.Version == a.Version + 1 && ha.LastNonce != null ? triedA.IndexOf(ha.LastNonce) : -1;
                    int landedB = hb.Version == b.Version + 1 && hb.LastNonce != null ? triedB.IndexOf(hb.LastNonce) : -1;
                    if (landedA >= 0 && landedB >= 0)
                    {
                        if (landedA != landedB)
                        {
                            Fail(report, "a trade is stored with the capture of attempt " + landedA + " for one character and attempt " + landedB + " for the other: atomicity broken");
                            return;
                        }
                        Adopt(a, textA, ha.LastNonce, ha.Version, report);
                        Adopt(b, textB, hb.LastNonce, hb.Version, report);
                        return;
                    }
                    if ((landedA >= 0) != (landedB >= 0))
                    {
                        Fail(report, "a trade is stored for ONE of its characters only: atomicity broken");
                        return;
                    }
                    if (ha.Version != a.Version || hb.Version != b.Version)
                    {
                        Fail(report, "after an unknown trade the versions are " + ha.Version + "/" + hb.Version + ", not " + a.Version + "/" + b.Version);
                        return;
                    }
                    Backoff(report, attempt, stop);
                }
            }
            if (report.Failures.IsEmpty && !stop.IsCancellationRequested)
                Fail(report, "a trade never ended");
        }

        private static void Renew(RemoteCharacterDatabase db, Owned c, Report report, CancellationToken stop)
        {
            for (int attempt = 0; attempt < 400 && !stop.IsCancellationRequested && report.Failures.IsEmpty; attempt++)
            {
                try
                {
                    DbStatus st = db.RenewLease(c.Token, 0, 0);
                    if (st == DbStatus.Ok)
                        return;
                    if (st == DbStatus.Throttled || st == DbStatus.Unavailable || st == DbStatus.Denied)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    Fail(report, "a renewal of " + c.Id + " ended " + st + " while this node holds the lease");
                    return;
                }
                catch (DbUnavailableException)
                {
                    Backoff(report, attempt, stop);
                }
            }
        }

        private static void ReadAndCheck(RemoteCharacterDatabase db, Owned c, Report report, CancellationToken stop)
        {
            CharacterRecord h = Header(db, c, report, stop);
            if (h == null)
                return;
            if (h.Version != c.Version || h.LastNonce != c.LastNonce)
                Fail(report, "the header of " + c.Id + " shows version " + h.Version + " nonce " + h.LastNonce + ", the owner knows " + c.Version + " " + c.LastNonce);
            if (h.Lease == null || h.Lease.Epoch != c.Token.Epoch)
                Fail(report, "the header of " + c.Id + " shows another lease than the owner's");
        }

        private static void ReleaseAndReacquire(RemoteCharacterDatabase db, HostRef host, Owned c, string text, Report report, CancellationToken stop)
        {
            string nonce = null;
            bool released = false;
            for (int attempt = 0; attempt < 400 && !stop.IsCancellationRequested && report.Failures.IsEmpty && !released; attempt++)
            {
                nonce = Ids.New();   // a new capture for every attempt
                c.Sent[nonce] = text;
                try
                {
                    DbStatus st = db.Release(c.Token, c.Version, NodeKit.Set(nonce, "inventory", text), 0);
                    if (st == DbStatus.Ok)
                        released = true;
                    else if (st == DbStatus.Throttled || st == DbStatus.Unavailable || st == DbStatus.Denied)
                        Backoff(report, attempt, stop);
                    else if (st == DbStatus.Conflict)
                    {
                        // the version moved: a write of ours that an earlier call gave up on and the hub ran late. Adopt it and release at the version we know now.
                        CharacterRecord h = Header(db, c, report, stop);
                        if (h == null)
                            return;
                        if (h.Version == c.Version + 1 && h.LastNonce != null && c.Sent.TryGetValue(h.LastNonce, out string lateText))
                            Adopt(c, lateText, h.LastNonce, h.Version, report);
                        else
                        {
                            Fail(report, "a release of " + c.Id + " conflicted and nothing of ours explains the stored version " + h.Version + " (nonce " + h.LastNonce + "), expected " + c.Version);
                            return;
                        }
                    }
                    else
                    {
                        Fail(report, "a release of " + c.Id + " ended " + st);
                        return;
                    }
                }
                catch (DbThrottledException)
                {
                    Backoff(report, attempt, stop);
                }
                catch (DbUnavailableException e)
                {
                    if (!e.OutcomeUnknown)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    Interlocked.Increment(ref report.Unknowns);
                    CharacterRecord h = Header(db, c, report, stop);
                    if (h == null)
                        return;
                    if (h.Lease == null && h.Epoch == c.Token.Epoch && h.LastNonce != null && c.Sent.TryGetValue(h.LastNonce, out string landedText))
                    {
                        // it landed: this attempt's or an earlier one's (a request the caller had given up on, run late by the hub)
                        nonce = h.LastNonce;
                        text = landedText;
                        released = true;
                    }
                    else if (h.Lease != null && h.Lease.Epoch == c.Token.Epoch && h.Version == c.Version)
                        Backoff(report, attempt, stop); // not landed: a new capture
                    else
                    {
                        Fail(report, "after an unknown release the header of " + c.Id + " shows version " + h.Version + " nonce " + h.LastNonce + " lease " + (h.Lease == null ? "none" : h.Lease.Epoch.ToString()));
                        return;
                    }
                }
            }
            if (!released)
            {
                if (report.Failures.IsEmpty && !stop.IsCancellationRequested)
                    Fail(report, "a release of " + c.Id + " never ended");
                return;
            }
            report.Landed[nonce] = 1;
            c.LastText = text;
            c.LastNonce = nonce;
            c.Version += 1;
            // take it again: a new epoch, and the state the release stored must be what the grant shows
            for (int attempt = 0; attempt < 400 && !stop.IsCancellationRequested && report.Failures.IsEmpty; attempt++)
            {
                try
                {
                    DbResult<LeaseGrant> g = db.AcquireLease(c.Id, "acct", host, 0, 0);
                    if (g.IsOk)
                    {
                        if (g.Value.Record.Section("inventory") != text || g.Value.Record.Version != c.Version)
                        {
                            Fail(report, "after a release and a new lease the character " + c.Id + " shows version " + g.Value.Record.Version + " and text " + g.Value.Record.Section("inventory") + ", expected " + c.Version + " " + text);
                            return;
                        }
                        c.Token = g.Value.Token;
                        return;
                    }
                    if (g.Status == DbStatus.Throttled || g.Status == DbStatus.Unavailable || g.Status == DbStatus.Denied)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    Fail(report, "taking " + c.Id + " again ended " + g.Status);
                    return;
                }
                catch (DbUnavailableException)
                {
                    Backoff(report, attempt, stop);
                }
            }
        }

        private static void Reacquire(RemoteCharacterDatabase db, HostRef host, Owned c, Report report, CancellationToken stop)
        {
            // asking for a character this very process holds returns the same grant (the hub's repeat semantics), never a second lease
            for (int attempt = 0; attempt < 400 && !stop.IsCancellationRequested && report.Failures.IsEmpty; attempt++)
            {
                try
                {
                    DbResult<LeaseGrant> g = db.AcquireLease(c.Id, "acct", host, 0, 0);
                    if (g.IsOk)
                    {
                        if (g.Value.Token.Epoch != c.Token.Epoch)
                            Fail(report, "a repeated acquire of " + c.Id + " gave epoch " + g.Value.Token.Epoch + ", the lease is " + c.Token.Epoch);
                        return;
                    }
                    if (g.Status == DbStatus.Throttled || g.Status == DbStatus.Unavailable || g.Status == DbStatus.Denied)
                    {
                        Backoff(report, attempt, stop);
                        continue;
                    }
                    Fail(report, "a repeated acquire of " + c.Id + " ended " + g.Status);
                    return;
                }
                catch (DbUnavailableException)
                {
                    Backoff(report, attempt, stop);
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------------- the same through the session layer
        [Test]
        [Timeout(600_000)]
        public void TheSessionManager_OverTheFaultyHub_ConvergesToTheLastCapture_NothingLost_NoTwoWriterAlarm()
        {
            int seed = EnvInt("SM_NODE_SOAK_SEED", (int)(DateTime.UtcNow.Ticks & 0x3fffffff)) + 1;
            int rounds = EnvInt("SM_NODE_SOAK_SESSION_ROUNDS", 250);
            string tag = "[seed " + seed + "]";
            TestContext.Out.WriteLine("SESSION SOAK seed=" + seed);
            using (var rig = new NodeHubRig())
            {
                rig.TRpcMs = 40;
                NodeAgent agent = rig.StartAgent(rig.City1(), o =>
                {
                    o.ControlCallBudgetMs = 2500;
                    o.WriteCallBudgetMs = 6000;
                    o.OrphanTtlMs = 3000;
                });
                try
                {
                    SessionManager sm = SessionManager.Adopt(agent.Database, agent.Identity, null, agent.CreatePersistenceOptions());
                    var sessions = new List<LiveCharacter>();
                    var characters = new List<string>();
                    for (int i = 0; i < 6; i++)
                    {
                        CharacterRecord c = rig.NewCharacter();
                        OpenResult open = sm.Open("pseudonym-" + i, c.Id, "city");
                        Assert.IsTrue(open.IsOk, open.Status + " " + open.Message);
                        sessions.Add(open.Session);
                        characters.Add(c.Id);
                    }
                    rig.Script = r => FaultFor(seed, r.Ordinal);
                    var stop = new CancellationTokenSource();
                    var chaos = new Thread(() =>
                    {
                        var rng = new Random(seed ^ 0x77);
                        while (!stop.IsCancellationRequested)
                        {
                            Thread.Sleep(30 + rng.Next(150));
                            try
                            {
                                if (rng.NextDouble() < 0.03)
                                    rig.Restart(rng.Next(40));
                                else
                                    rig.KillLinks();
                            }
                            catch (Exception)
                            {
                            }
                        }
                    }) { IsBackground = true };
                    var last = new string[sessions.Count];
                    var workers = new List<Thread>();
                    var problems = new ConcurrentQueue<string>();
                    chaos.Start();
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        int idx = i;
                        var t = new Thread(() =>
                        {
                            try
                            {
                                for (int n = 0; n < rounds; n++)
                                {
                                    string text = "s" + idx + "-" + n;
                                    last[idx] = text;
                                    sm.Save(sessions[idx], new Dictionary<string, string> { { "inventory", text } }, true);
                                }
                            }
                            catch (Exception e)
                            {
                                problems.Enqueue("session worker " + idx + ": " + e);
                            }
                        }) { IsBackground = true };
                        workers.Add(t);
                        t.Start();
                    }
                    foreach (Thread t in workers)
                        Assert.IsTrue(t.Join(TimeSpan.FromMinutes(8)), "a session worker is stuck " + tag);
                    stop.Cancel();
                    chaos.Join(5000);
                    Assert.IsEmpty(problems, tag + string.Join("\n", problems));

                    // quiet world: the last capture of each player is closed, whatever happened before
                    Assert.IsTrue(NodeKit.WaitFor(() => agent.State == NodeState.Live, 30_000));
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        SaveOutcome close = null;
                        long end = MonotonicClock.NowMs() + 60_000;
                        while (MonotonicClock.NowMs() < end)
                        {
                            sm.Pump();
                            close = sm.Close(sessions[i], new Dictionary<string, string> { { "inventory", last[i] } });
                            if (close.IsOk || sessions[i].IsLost)
                                break;
                            Thread.Sleep(50);
                        }
                        Assert.IsFalse(sessions[i].IsLost, tag + " session " + i + " was lost: " + sessions[i].LostReason);
                        Assert.IsTrue(close != null && close.IsOk, tag + " session " + i + " could not be closed: " + (close == null ? "" : close.Status + " " + close.Message));
                    }
                    for (int i = 0; i < characters.Count; i++)
                    {
                        CharacterRecord row = rig.Db.GetCharacter(characters[i]);
                        Assert.IsNull(row.Lease, tag + " lease of " + i);
                        Assert.AreEqual(last[i], row.Section("inventory"), tag + " the last capture of player " + i + " is what the database holds");
                    }
                    Assert.AreEqual(0, sm.Stats.Alarms, tag + " a two-writer alarm was raised");
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (HubExecution e in rig.ExecutionsCopy())
                        Assert.IsTrue(seen.Add(e.Incarnation + "/" + e.RequestId), tag + " request executed twice");
                    TestContext.Out.WriteLine("SESSION SOAK " + tag + ": " + sm.Stats.Saves + " saves stored, " + sm.Stats.Reconciled + " reconciled, " + sm.Stats.Adopted + " adopted, " + sm.Stats.Unavailable + " unavailable, " + agent.Hub.LinksEstablished + " links, " + rig.RequestCount + " requests");
                }
                finally
                {
                    agent.Dispose();
                }
            }
        }
    }
}
#endif
