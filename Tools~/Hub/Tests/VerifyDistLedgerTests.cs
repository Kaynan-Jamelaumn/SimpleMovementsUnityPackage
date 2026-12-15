using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Cluster;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Hub.Tests
{
    // MODEL-BASED CHECK of the exactly-once memory (RequestLedger): random sequences of what the hub does with it (a request arrives, a worker starts and finishes it, a link closes and tombstones what was queued, the node acknowledges,
    // the node asks, time passes and old results are pruned) against the properties that make "a request executes at most once" true:
    //   P1  an id is admitted as New AT MOST ONCE per ledger (a duplicate, a replay or a late arrival of a forgotten id never runs)
    //   P2  an id the ledger has let go of (acknowledged, aged out, evicted) is never admitted as New again (the floor)
    //   P3  Resolve never claims "NotExecuted" for a request that ran (or is running), and never claims "InFlight" for a finished one
    //   P4  a Resolve that answers NotExecuted for an id that never arrived leaves it unable to run later
    //   P5  the tables stay inside their bounds, whatever the sequence
    [TestFixture]
    public class VerifyDistLedgerTests
    {
        private sealed class Clock
        {
            public long Now = 1_000_000;
        }

        private static LinkResponse Resp(ulong id, bool executed) =>
            executed ? LinkResponse.Executed(id, RpcOp.RenewLease, DbStatus.Ok, new RpcRenewResult(1000)) : LinkResponse.NotRun(id, RpcOp.RenewLease, RpcOutcome.Expired);

        [TestCase(1, 8, 6, true)]
        [TestCase(2, 8, 6, true)]
        [TestCase(3, 4, 3, true)]
        [TestCase(4, 64, 16, true)]
        [TestCase(5, 8, 6, false)] // a ledger made when the incarnation resumed on a hub that restarted: no complete history
        [TestCase(6, 3, 2, false)]
        public void Verify_RandomSequences_KeepTheExactlyOnceProperties(int seed, int maxEntries, int maxTombs, bool completeHistory)
        {
            string tag = "[ledger seed " + seed + " entries " + maxEntries + " tombs " + maxTombs + " complete " + completeHistory + "]";
            TestContext.Out.WriteLine("VERIFY LEDGER seed=" + seed);
            var rng = new Random(seed);
            var clock = new Clock();
            var ledger = new RequestLedger(maxEntries, 1_000_000, maxTombs, completeHistory, () => clock.Now);
            var ranNew = new HashSet<ulong>();          // admitted as New (queued, running or done)
            var queued = new List<ulong>();              // admitted, not started
            var running = new List<ulong>();             // started, not finished
            var finishedOk = new HashSet<ulong>();       // finished with an Executed answer
            var finishedNo = new HashSet<ulong>();       // finished without running (Expired)
            var tombstoned = new HashSet<ulong>();       // tombstoned by the hub (link closed) or by a resolve of an id never seen
            ulong lastFloor = 0;
            ulong nextId = 1;
            ulong maxId = 0;
            for (int step = 0; step < 60_000; step++)
            {
                double x = rng.NextDouble();
                ulong id;
                if (x < 0.30)
                {
                    // a request arrives: mostly the next id, sometimes a duplicate, sometimes an old one, sometimes a far one
                    double y = rng.NextDouble();
                    id = y < 0.6 ? nextId : y < 0.8 ? (ulong)rng.Next(1, (int)Math.Max(2, Math.Min(int.MaxValue, (long)maxId + 2))) : y < 0.95 ? nextId + (ulong)rng.Next(0, 6) : (ulong)rng.Next(1, 50);
                    if (id == 0)
                        id = 1;
                    if (id >= nextId)
                        nextId = id + 1;
                    maxId = Math.Max(maxId, id);
                    ulong floorBefore = ledger.Floor;
                    LedgerAdmit a = ledger.Admit(id);
                    switch (a.Kind)
                    {
                        case AdmitKind.New:
                            Assert.IsTrue(ranNew.Add(id), tag + " step " + step + ": id " + id + " was admitted as New twice (a request would run twice)");
                            Assert.Greater(id, floorBefore, tag + " step " + step + ": id " + id + " admitted as New at or below the floor " + floorBefore);
                            Assert.IsFalse(tombstoned.Contains(id), tag + " step " + step + ": a tombstoned id (" + id + ") was admitted as New: a request that was said to never run would run");
                            queued.Add(id);
                            break;
                        case AdmitKind.Done:
                            Assert.IsTrue(finishedOk.Contains(id) || finishedNo.Contains(id), tag + " step " + step + ": Done for an id that never finished: " + id);
                            break;
                        case AdmitKind.InFlight:
                            Assert.IsTrue(queued.Contains(id) || running.Contains(id), tag + " step " + step + ": InFlight for an id that is neither queued nor running: " + id);
                            break;
                    }
                }
                else if (x < 0.50 && queued.Count > 0)
                {
                    // a worker starts one
                    int i = rng.Next(queued.Count);
                    id = queued[i];
                    queued.RemoveAt(i);
                    running.Add(id);
                    ledger.MarkRunning(id);
                }
                else if (x < 0.68 && running.Count > 0)
                {
                    int i = rng.Next(running.Count);
                    id = running[i];
                    running.RemoveAt(i);
                    bool ok = rng.NextDouble() < 0.85;
                    ledger.Complete(id, Resp(id, ok), 100);
                    (ok ? finishedOk : finishedNo).Add(id);
                }
                else if (x < 0.73 && queued.Count > 0)
                {
                    // the link closed: what had not started is tombstoned
                    id = queued[rng.Next(queued.Count)];
                    queued.Remove(id);
                    ledger.Tombstone(id);
                    tombstoned.Add(id);
                }
                else if (x < 0.78)
                {
                    // the node acknowledges up to some id it has seen settled (never above what it sent)
                    ulong up = (ulong)rng.Next(0, (int)Math.Min(int.MaxValue, (long)maxId + 1));
                    ledger.Ack(up);
                }
                else if (x < 0.93)
                {
                    id = (ulong)rng.Next(1, (int)Math.Max(2, Math.Min(int.MaxValue, (long)maxId + 4)));
                    LedgerResolve r = ledger.Resolve(id);
                    bool ranHere = ranNew.Contains(id);
                    if (ranHere && (finishedOk.Contains(id)))
                        Assert.IsTrue(r.Kind == ResolveKind.Executed || r.Kind == ResolveKind.Unknown, tag + " step " + step + ": Resolve(" + id + ") of an EXECUTED request answered " + r.Kind);
                    else if (ranHere && finishedNo.Contains(id))
                        Assert.IsTrue(r.Kind == ResolveKind.NotExecuted || r.Kind == ResolveKind.Unknown, tag + " step " + step + ": Resolve(" + id + ") of a request that did not run answered " + r.Kind);
                    else if (ranHere && (queued.Contains(id) || running.Contains(id)))
                        Assert.AreEqual(ResolveKind.InFlight, r.Kind, tag + " step " + step + ": Resolve(" + id + ") of a request that is queued or running");
                    else if (!ranHere)
                    {
                        Assert.IsTrue(r.Kind == ResolveKind.NotExecuted || r.Kind == ResolveKind.Unknown, tag + " step " + step + ": Resolve(" + id + ") of an id that never arrived answered " + r.Kind);
                        if (r.Kind == ResolveKind.NotExecuted)
                            tombstoned.Add(id);
                    }
                }
                else if (x < 0.97)
                {
                    clock.Now += rng.Next(1, 40_000);
                    ledger.Prune(90_000);
                }
                else if (queued.Count > 0)
                {
                    // the per-link bound answered Busy after Admit: the id is forgotten again and may be sent later
                    id = queued[rng.Next(queued.Count)];
                    queued.Remove(id);
                    ledger.Forget(id);
                    ranNew.Remove(id); // it never ran and is allowed to come again
                }

                Assert.LessOrEqual(ledger.Count, maxEntries + 0, tag + " step " + step + ": the table holds more than its bound");
                Assert.LessOrEqual(ledger.Tombstones, maxTombs, tag + " step " + step + ": the tombstones exceed their bound");
                Assert.GreaterOrEqual(ledger.Floor, lastFloor, tag + " step " + step + ": the floor went down");
                lastFloor = ledger.Floor;
                Assert.LessOrEqual(ledger.AgeQueueLength, 2 * (2 * maxEntries + 64) + 2 * (2 * maxTombs + 64) + 8, tag + " step " + step + ": the age queues grew past their bound");
                Assert.GreaterOrEqual(ledger.Bytes, 0, tag + " step " + step + ": negative byte count");
            }
        }
    }
}
