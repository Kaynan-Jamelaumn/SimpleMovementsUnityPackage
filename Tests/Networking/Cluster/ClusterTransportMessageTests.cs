#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The message layer of a link (CLUSTER_SPEC C1): a message up to <c>MaxMessageBytes</c> goes as one record or as chunks, each sealed on its own; the sender interleaves chunks of different messages by priority class and is bounded;
    /// the receiver reassembles under hard limits and treats every violation as fatal. Pure: no sockets.
    /// </summary>
    public class ClusterTransportMessageTests
    {
        private const int Max = LinkLimits.DefaultMaxMessageBytes;
        private const int Small = LinkLimits.MinMaxMessageBytes; // 64 KiB: lets the limit tests run with a few chunks

        private struct Hdr
        {
            public byte Kind;
            public uint Id;
            public int Index;
            public int Total;
            public int Payload;
        }

        private static Hdr Peek(byte[] rec)
        {
            if (rec[0] == LinkRecordFormat.Single)
                return new Hdr { Kind = rec[0], Payload = rec.Length - 1 };
            return new Hdr { Kind = rec[0], Id = ((uint)rec[1] << 24) | ((uint)rec[2] << 16) | ((uint)rec[3] << 8) | rec[4], Index = (rec[5] << 8) | rec[6], Total = (rec[7] << 8) | rec[8], Payload = rec.Length - 9 };
        }

        private static LinkMessageSender NewSender(int max = Max, long queue = 256L * 1024 * 1024, int messages = 1_000_000, long reserve = 0, int reserveMessages = 0) =>
            new LinkMessageSender(max, queue, messages, reserve, reserveMessages);

        private static List<byte[]> Drain(LinkMessageSender s)
        {
            var list = new List<byte[]>();
            byte[] r;
            while ((r = s.TryDequeue()) != null)
                list.Add(r);
            return list;
        }

        private static void Pair(out SecureSession client, out SecureSession server)
        {
            ServerIdentity id = ServerIdentity.Generate(new DeterministicRandom("message-pair"));
            var responder = new SecureResponder(id.Accepted, NodeRoles.Prologue(NodeRole.City));
            var initiator = new SecureInitiator(id.Current.Public, NodeRoles.Prologue(NodeRole.City), new DeterministicRandom("message-pair-client"));
            Assert.IsTrue(responder.TryAccept(initiator.CreateHello(), out byte[] reply, out server));
            Assert.IsTrue(initiator.TryFinish(reply, out client));
        }

        private static byte[] Rec(byte kind, uint id, int index, int total, int payload) => LinkRecordFormat.ChunkRecord(kind, id, (ushort)index, (ushort)total, new byte[payload], 0, payload);

        private static byte[] FirstRec(uint id, int total) => Rec(LinkRecordFormat.First, id, 0, total, LinkLimits.ChunkPayload);

        private static byte[] MiddleRec(uint id, int index, int total, int payload = LinkLimits.ChunkPayload) => Rec(LinkRecordFormat.Middle, id, index, total, payload);

        private static byte[] LastRec(uint id, int index, int total, int payload) => Rec(LinkRecordFormat.Last, id, index, total, payload);

        private static byte[] ReceiveAll(LinkMessageReceiver rx, IEnumerable<byte[]> records)
        {
            byte[] got = null;
            foreach (byte[] r in records)
            {
                byte[] m = rx.Accept(r);
                if (m != null)
                {
                    Assert.IsNull(got, "one message expected");
                    got = m;
                }
            }
            return got;
        }

        // ================================================================== sizes and constants
        [Test]
        public void TheRecordMathIsTheSpecs()
        {
            Assert.AreEqual(8192, LinkLimits.RecordMax);
            Assert.AreEqual(8191, LinkLimits.SingleCapacity, "kind byte only");
            Assert.AreEqual(8183, LinkLimits.ChunkPayload, "kind u8 | msgId u32 | index u16 | total u16 = 9 bytes");
            Assert.AreEqual(4, LinkLimits.MaxConcurrentReassemblies);
            Assert.AreEqual(4 * 1024 * 1024, LinkLimits.DefaultMaxMessageBytes);
            Assert.AreEqual(1, LinkLimits.ChunksFor(1));
            Assert.AreEqual(1, LinkLimits.ChunksFor(8191));
            Assert.AreEqual(2, LinkLimits.ChunksFor(8192), "8 KiB does NOT fit one record: the header takes a byte");
            Assert.AreEqual(2, LinkLimits.ChunksFor(8193));
            Assert.AreEqual(2, LinkLimits.ChunksFor(2 * 8183));
            Assert.AreEqual(3, LinkLimits.ChunksFor(2 * 8183 + 1));
            Assert.AreEqual(513, LinkLimits.ChunksFor(Max));
        }

        [Test]
        public void RoundTrip_AtTheBoundarySizes_EveryRecordFitsOneSecureFrame()
        {
            Pair(out SecureSession sender, out SecureSession receiverSession);
            int[] sizes = { 1, 2, 100, 8190, 8191, 8192, 8193, 2 * 8183, 2 * 8183 + 1, 100_000, 512 * 1024, Max - 1, Max };
            int seed = 0;
            foreach (int size in sizes)
            {
                byte[] message = ClusterKit.Message(size, ++seed);
                LinkMessageSender s = NewSender();
                Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(message, LinkPriority.Save));
                List<byte[]> records = Drain(s);
                Assert.AreEqual(LinkLimits.ChunksFor(size), records.Count, "records for " + size);
                Assert.AreEqual(0, s.QueuedBytes);
                Assert.AreEqual(0, s.QueuedMessages);
                if (records.Count == 1)
                    Assert.AreEqual(LinkRecordFormat.Single, records[0][0]);
                else
                {
                    Assert.AreEqual(LinkRecordFormat.First, records[0][0]);
                    Assert.AreEqual(LinkRecordFormat.Last, records[records.Count - 1][0]);
                    for (int i = 1; i < records.Count - 1; i++)
                        Assert.AreEqual(LinkRecordFormat.Middle, records[i][0]);
                    Hdr h = Peek(records[0]);
                    Assert.AreEqual(records.Count, h.Total);
                    for (int i = 0; i < records.Count; i++)
                    {
                        Assert.AreEqual(i, Peek(records[i]).Index);
                        Assert.AreEqual(h.Id, Peek(records[i]).Id);
                        Assert.AreEqual(i < records.Count - 1 ? LinkLimits.ChunkPayload : size - (records.Count - 1) * LinkLimits.ChunkPayload, Peek(records[i]).Payload);
                    }
                }
                var rx = new LinkMessageReceiver(Max);
                // each record is sealed on its own and must fit the secure channel's frame
                var opened = new List<byte[]>();
                foreach (byte[] r in records)
                {
                    Assert.LessOrEqual(r.Length, LinkLimits.RecordMax);
                    byte[] frame = sender.Seal(r);
                    Assert.LessOrEqual(frame.Length, LinkLimits.AuthenticatedFrameMax, "size " + size);
                    Assert.IsTrue(receiverSession.TryOpen(frame, null, out byte[] plain));
                    opened.Add(plain);
                }
                byte[] got = ReceiveAll(rx, opened);
                CollectionAssert.AreEqual(message, got, "size " + size);
                Assert.AreEqual(0, rx.InFlight);
                Assert.AreEqual(0, rx.BufferedBytes);
            }
        }

        [Test]
        public void AMessageOfExactlyMaxMessageBytesPasses_OneByteMoreIsTooLarge_NothingEmptyIsAccepted()
        {
            LinkMessageSender s = NewSender();
            Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[Max], LinkPriority.Admin));
            Assert.AreEqual(EnqueueResult.TooLarge, s.Enqueue(new byte[Max + 1], LinkPriority.Admin));
            Assert.AreEqual(EnqueueResult.Invalid, s.Enqueue(new byte[0], LinkPriority.Admin));
            Assert.AreEqual(EnqueueResult.Invalid, s.Enqueue(null, LinkPriority.Admin));
            Assert.AreEqual(EnqueueResult.Invalid, s.Enqueue(new byte[1], (LinkPriority)5));
            Assert.AreEqual(EnqueueResult.Invalid, s.Enqueue(new byte[1], (LinkPriority)255));
            Assert.AreEqual(1, s.QueuedMessages);
            var rx = new LinkMessageReceiver(Max);
            byte[] got = ReceiveAll(rx, Drain(s));
            Assert.AreEqual(Max, got.Length);
        }

        [Test]
        public void AControlMessageMustFitOneRecord_SoItIsNeverChunked()
        {
            LinkMessageSender s = NewSender();
            Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[LinkLimits.SingleCapacity], LinkPriority.Control));
            Assert.AreEqual(EnqueueResult.TooLarge, s.Enqueue(new byte[LinkLimits.SingleCapacity + 1], LinkPriority.Control));
            Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[LinkLimits.SingleCapacity + 1], LinkPriority.Accept));
            List<byte[]> records = Drain(s);
            Assert.AreEqual(1 + 2, records.Count);
            Assert.AreEqual(LinkRecordFormat.Single, records[0][0], "the control message goes first and whole");
        }

        // ================================================================== interleaving by priority
        [Test]
        public void StrictPriorityBetweenClasses_FifoInsideAClass()
        {
            LinkMessageSender s = NewSender();
            LinkPriority[] order = { LinkPriority.Admin, LinkPriority.Login, LinkPriority.Save, LinkPriority.Accept, LinkPriority.Control };
            for (int i = 0; i < order.Length; i++)
            {
                s.Enqueue(new byte[] { (byte)(0x10 + (int)order[i]), 1 }, order[i]);
                s.Enqueue(new byte[] { (byte)(0x10 + (int)order[i]), 2 }, order[i]);
            }
            List<byte[]> records = Drain(s);
            var tags = records.Select(r => r[1] * 16 + r[2]).ToList(); // class tag, then 1 or 2
            CollectionAssert.AreEqual(new[] { 0x101, 0x102, 0x111, 0x112, 0x121, 0x122, 0x131, 0x132, 0x141, 0x142 }, tags, "Control > Accept > Save > Login > Admin, and 1 before 2 inside each class");
        }

        [Test]
        public void ABulkMessageNeverDelaysAControlMessageByMoreThanOneChunk()
        {
            LinkMessageSender s = NewSender();
            s.Enqueue(ClusterKit.Message(512 * 1024, 1, 0x51), LinkPriority.Save);
            // three chunks of the save are "on the wire" already
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(LinkRecordFormat.First + (i > 0 ? 1 : 0), s.TryDequeue()[0]);
            s.Enqueue(new byte[] { 0x77, 1, 2, 3 }, LinkPriority.Control);
            byte[] next = s.TryDequeue();
            Assert.AreEqual(LinkRecordFormat.Single, next[0], "the very next record is the control message");
            Assert.AreEqual(0x77, next[1]);
            Hdr resumed = Peek(s.TryDequeue());
            Assert.AreEqual(3, resumed.Index, "the save carries on where it stopped");
        }

        [Test]
        public void ChunksOfDifferentMessagesInterleaveByClass_AndEveryMessageArrivesIntact()
        {
            LinkMessageSender s = NewSender();
            byte[] save = ClusterKit.Message(100_000, 11, 0x61);
            byte[] accept = ClusterKit.Message(30_000, 12, 0x62);
            byte[] control = ClusterKit.Message(50, 13, 0x63);
            s.Enqueue(save, LinkPriority.Save);
            var records = new List<byte[]> { s.TryDequeue(), s.TryDequeue() };
            s.Enqueue(accept, LinkPriority.Accept);
            s.Enqueue(control, LinkPriority.Control);
            records.AddRange(Drain(s));
            // after the two save chunks: control, then ALL accept chunks, then the rest of the save
            Assert.AreEqual(LinkRecordFormat.Single, records[2][0]);
            int acceptChunks = LinkLimits.ChunksFor(accept.Length);
            for (int i = 0; i < acceptChunks; i++)
                Assert.AreNotEqual(Peek(records[0]).Id, Peek(records[3 + i]).Id, "accept chunk " + i + " comes before the save resumes");
            Assert.AreEqual(Peek(records[0]).Id, Peek(records[3 + acceptChunks]).Id);
            var rx = new LinkMessageReceiver(Max);
            var got = new List<byte[]>();
            foreach (byte[] r in records)
            {
                byte[] m = rx.Accept(r);
                if (m != null)
                    got.Add(m);
            }
            Assert.AreEqual(3, got.Count);
            CollectionAssert.AreEqual(control, got[0]);
            CollectionAssert.AreEqual(accept, got[1]);
            CollectionAssert.AreEqual(save, got[2]);
        }

        [Test]
        public void ChunkedMessagesStartInOrderOfTheirIds_AndAtMostFourAreEverInFlight()
        {
            LinkMessageSender s = NewSender();
            var rx = new LinkMessageReceiver(Max);
            var sent = new Dictionary<byte, byte[]>();
            LinkPriority[] classes = { LinkPriority.Admin, LinkPriority.Login, LinkPriority.Save, LinkPriority.Accept };
            int peak = 0;
            var got = new Dictionary<byte, byte[]>();
            for (int i = 0; i < classes.Length; i++)
            {
                byte tag = (byte)(0x40 + i);
                sent[tag] = ClusterKit.Message(60_000 + i, 20 + i, tag);
                s.Enqueue(sent[tag], classes[i]);
                // one record goes out before the next (higher) class arrives, so all four are in flight at once
                byte[] r = s.TryDequeue();
                byte[] m = rx.Accept(r);
                Assert.IsNull(m);
                peak = Math.Max(peak, s.InFlightMessages);
            }
            Assert.AreEqual(4, s.InFlightMessages);
            Assert.AreEqual(4, rx.InFlight, "the receiver accepts exactly four concurrent reassemblies");
            byte[] rec;
            while ((rec = s.TryDequeue()) != null)
            {
                Assert.LessOrEqual(s.InFlightMessages, 4);
                byte[] m = rx.Accept(rec);
                if (m != null)
                    got[m[0]] = m;
            }
            Assert.AreEqual(4, got.Count);
            foreach (byte tag in sent.Keys)
                CollectionAssert.AreEqual(sent[tag], got[tag]);
        }

        [Test]
        public void TheBytesInFlightNeverExceedTwiceMaxMessageBytes_ASenderStaysInsideTheReceiversBound()
        {
            // with the smallest limit (64 KiB) two full messages may be in flight; a third waits until one finishes
            LinkMessageSender s = NewSender(Small);
            var rx = new LinkMessageReceiver(Small);
            byte[][] messages = { ClusterKit.Message(Small, 31, 0x31), ClusterKit.Message(Small, 32, 0x32), ClusterKit.Message(Small, 33, 0x33) };
            LinkPriority[] classes = { LinkPriority.Admin, LinkPriority.Login, LinkPriority.Accept };
            var got = new Dictionary<byte, byte[]>();
            for (int i = 0; i < 3; i++)
            {
                s.Enqueue(messages[i], classes[i]);
                byte[] r = s.TryDequeue();
                if (r != null)
                {
                    byte[] m = rx.Accept(r);
                    if (m != null)
                        got[m[0]] = m;
                }
            }
            Assert.AreEqual(2, s.InFlightMessages, "the third (Accept) could not start: 3 x 64 KiB would exceed 2 x MaxMessageBytes");
            byte[] rec;
            while ((rec = s.TryDequeue()) != null)
            {
                Assert.LessOrEqual(rx.BufferedBytes, 2L * Small, "the receiver never holds more than it allows");
                byte[] m = rx.Accept(rec);
                if (m != null)
                    got[m[0]] = m;
            }
            Assert.AreEqual(3, got.Count, "the waiting message started as soon as a slot freed");
            foreach (byte[] msg in messages)
                CollectionAssert.AreEqual(msg, got[msg[0]]);
            Assert.AreEqual(0, s.QueuedBytes);
        }

        [Test]
        public void Fuzz_RandomMessagesAndPriorities_ArriveIntact_InOrderPerClass_WithinEveryBound()
        {
            for (int seed = 1; seed <= 24; seed++) // 24 seeds: about 20 s of a shared 4-core container; raise to 60 for a long soak
            {
                var rnd = new Random(seed);
                int max = rnd.Next(2) == 0 ? Small : 256 * 1024;
                LinkMessageSender s = NewSender(max);
                var rx = new LinkMessageReceiver(max);
                var expected = new Dictionary<int, List<byte[]>>();
                var received = new Dictionary<int, List<byte[]>>();
                for (int c = 0; c < 5; c++)
                {
                    expected[c] = new List<byte[]>();
                    received[c] = new List<byte[]>();
                }
                int sentCount = 0, gotCount = 0, tag = 0;
                for (int step = 0; step < 400; step++)
                {
                    if (rnd.Next(3) != 0 && sentCount < 80)
                    {
                        var cls = (LinkPriority)rnd.Next(5);
                        int size = cls == LinkPriority.Control ? 1 + rnd.Next(300) : rnd.Next(4) == 0 ? 1 + rnd.Next(max) : 1 + rnd.Next(20_000);
                        byte[] msg = ClusterKit.Bytes(size, seed * 1000 + step);
                        msg[0] = (byte)(tag++ & 0xFF);
                        Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(msg, cls), ClusterKit.Seeded(seed));
                        expected[(int)cls].Add(msg);
                        sentCount++;
                    }
                    else
                    {
                        byte[] rec = s.TryDequeue();
                        if (rec == null)
                            continue;
                        Assert.LessOrEqual(rec.Length, LinkLimits.RecordMax);
                        Assert.IsTrue(s.InFlightMessages <= 4, ClusterKit.Seeded(seed));
                        byte[] m = rx.Accept(rec);
                        Assert.LessOrEqual(rx.BufferedBytes, 2L * max, ClusterKit.Seeded(seed));
                        if (m != null)
                        {
                            gotCount++;
                            int cls = expected.First(kv => kv.Value.Any(e => e[0] == m[0] && e.Length == m.Length)).Key;
                            received[cls].Add(m);
                        }
                    }
                }
                byte[] last;
                while ((last = s.TryDequeue()) != null)
                {
                    byte[] m = rx.Accept(last);
                    if (m != null)
                    {
                        gotCount++;
                        int cls = expected.First(kv => kv.Value.Any(e => e[0] == m[0] && e.Length == m.Length)).Key;
                        received[cls].Add(m);
                    }
                }
                Assert.AreEqual(sentCount, gotCount, ClusterKit.Seeded(seed));
                for (int c = 0; c < 5; c++)
                {
                    Assert.AreEqual(expected[c].Count, received[c].Count, "class " + c + ClusterKit.Seeded(seed));
                    for (int i = 0; i < expected[c].Count; i++)
                        CollectionAssert.AreEqual(expected[c][i], received[c][i], "class " + c + " message " + i + " (FIFO inside a class)" + ClusterKit.Seeded(seed));
                }
                Assert.AreEqual(0, rx.InFlight);
                Assert.AreEqual(0, rx.BufferedBytes);
            }
        }

        [Test]
        public void Fuzz_ControlMessagesAreNeverBehindMoreThanOneBulkRecord()
        {
            for (int seed = 1; seed <= 40; seed++)
            {
                var rnd = new Random(seed);
                LinkMessageSender s = NewSender();
                for (int i = 0; i < 3; i++)
                    s.Enqueue(ClusterKit.Bytes(200_000 + rnd.Next(300_000), seed * 10 + i), (LinkPriority)(1 + rnd.Next(4)));
                for (int round = 0; round < 50; round++)
                {
                    int bulk = rnd.Next(12);
                    for (int i = 0; i < bulk; i++)
                        s.TryDequeue();
                    byte[] control = ClusterKit.Bytes(1 + rnd.Next(200), seed * 100 + round);
                    s.Enqueue(control, LinkPriority.Control);
                    byte[] next = s.TryDequeue();
                    Assert.AreEqual(LinkRecordFormat.Single, next[0], "the first record after a control message is the control message" + ClusterKit.Seeded(seed));
                    CollectionAssert.AreEqual(control, next.Skip(1).ToArray());
                    if (s.QueuedMessages == 0)
                        s.Enqueue(ClusterKit.Bytes(300_000, seed + round), LinkPriority.Save);
                }
            }
        }

        [Test]
        public void ConcurrentProducers_OneConsumer_EverythingArrivesOnce_EachProducersOrderIsKeptInsideAClass()
        {
            LinkMessageSender s = NewSender(Small, 512L * 1024 * 1024);
            const int producers = 4;
            const int perProducer = 300;
            var rx = new LinkMessageReceiver(Small);
            var got = new List<byte[]>();
            var done = new ManualResetEventSlim(false);
            int finished = 0;
            var threads = new List<Thread>();
            for (int p = 0; p < producers; p++)
            {
                int producer = p;
                var t = new Thread(() =>
                {
                    for (int i = 0; i < perProducer; i++)
                    {
                        byte[] msg = ClusterKit.Bytes(3 + (i * 37 + producer * 11) % 20_000, producer * 100_000 + i); // at least 3 bytes: the first three carry the producer and the sequence
                        msg[0] = (byte)producer;
                        msg[1] = (byte)(i >> 8);
                        msg[2] = (byte)i;
                        while (s.Enqueue(msg, LinkPriority.Save) != EnqueueResult.Queued)
                            Thread.Sleep(0);
                    }
                    if (Interlocked.Increment(ref finished) == producers)
                        done.Set();
                });
                threads.Add(t);
                t.Start();
            }
            long end = MonotonicClock.NowMs() + 30_000;
            while (got.Count < producers * perProducer && MonotonicClock.NowMs() < end)
            {
                if (!s.TryDequeue(20, out byte[] rec))
                    continue;
                byte[] m = rx.Accept(rec);
                if (m != null)
                    got.Add(m);
            }
            foreach (Thread t in threads)
                t.Join();
            Assert.AreEqual(producers * perProducer, got.Count);
            for (int p = 0; p < producers; p++)
            {
                int[] order = got.Where(m => m[0] == p).Select(m => (m[1] << 8) | m[2]).ToArray();
                CollectionAssert.AreEqual(Enumerable.Range(0, perProducer).ToArray(), order, "producer " + p + ": messages of one class keep the order they were queued in");
            }
        }

        // ================================================================== the bounded queue
        [Test]
        public void TheQueueIsBoundedInBytesAndInMessages_AControlReserveKeepsHeartbeatsPossible()
        {
            LinkMessageSender s = NewSender(Small, 3L * Small, 5, reserve: 10_000, reserveMessages: 3);
            Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[Small], LinkPriority.Save));
            Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[Small], LinkPriority.Save));
            Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[Small], LinkPriority.Save));
            Assert.AreEqual(3L * Small, s.QueuedBytes);
            Assert.AreEqual(EnqueueResult.QueueFull, s.Enqueue(new byte[1], LinkPriority.Save), "bytes: full to the byte");
            Assert.AreEqual(EnqueueResult.QueueFull, s.Enqueue(new byte[1], LinkPriority.Admin));
            // 3 bulk messages are queued; the limit is 5 messages + 3 for control = 8, so five control messages fit and the sixth does not
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[100], LinkPriority.Control), "the control reserve still has room (" + i + ")");
            Assert.AreEqual(EnqueueResult.QueueFull, s.Enqueue(new byte[100], LinkPriority.Control), "the reserve is bounded too (messages)");
            Assert.AreEqual(8, s.QueuedMessages);
            // sending frees room
            Drain(s);
            Assert.AreEqual(0, s.QueuedBytes);
            Assert.AreEqual(0, s.QueuedMessages);
            Assert.AreEqual(EnqueueResult.Queued, s.Enqueue(new byte[1], LinkPriority.Save));
            // the message count limit on its own
            LinkMessageSender few = NewSender(Small, 10_000_000, 4);
            for (int i = 0; i < 4; i++)
                Assert.AreEqual(EnqueueResult.Queued, few.Enqueue(new byte[10], LinkPriority.Login));
            Assert.AreEqual(EnqueueResult.QueueFull, few.Enqueue(new byte[10], LinkPriority.Login));
        }

        [Test]
        public void ConstructionRefusesLimitsThatCannotWork()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new LinkMessageSender(1000, 1 << 20, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LinkMessageSender(LinkLimits.CeilingMaxMessageBytes + 1, long.MaxValue, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LinkMessageSender(Small, Small - 1, 10), "the queue must hold one largest message");
            Assert.Throws<ArgumentOutOfRangeException>(() => new LinkMessageSender(Small, Small, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new LinkMessageReceiver(100));
        }

        [Test]
        public void CloseReleasesEverything_DrainFinishesWhatIsQueued_AndWaitingWakesOnWork()
        {
            LinkMessageSender s = NewSender();
            s.Enqueue(new byte[500_000], LinkPriority.Save);
            s.Enqueue(new byte[10], LinkPriority.Control);
            s.BeginDrain();
            Assert.AreEqual(EnqueueResult.Closed, s.Enqueue(new byte[1], LinkPriority.Control), "a draining queue takes nothing new");
            Assert.IsFalse(s.Drained);
            List<byte[]> rest = Drain(s);
            Assert.AreEqual(1 + LinkLimits.ChunksFor(500_000), rest.Count, "everything that was queued still goes out");
            Assert.IsTrue(s.Drained);

            LinkMessageSender c = NewSender();
            c.Enqueue(new byte[400_000], LinkPriority.Save);
            Assert.IsNotNull(c.TryDequeue());
            c.Close();
            Assert.IsTrue(c.IsClosed);
            Assert.AreEqual(0, c.QueuedBytes, "the memory is released");
            Assert.AreEqual(0, c.InFlightMessages);
            Assert.IsNull(c.TryDequeue());
            Assert.AreEqual(EnqueueResult.Closed, c.Enqueue(new byte[1], LinkPriority.Control));
            Assert.IsFalse(c.TryDequeue(50, out _));

            // a waiting consumer wakes when work arrives, and gives up on time when it does not
            LinkMessageSender w = NewSender();
            long t0 = MonotonicClock.NowMs();
            Assert.IsFalse(w.TryDequeue(80, out _));
            Assert.GreaterOrEqual(MonotonicClock.NowMs() - t0, 60);
            var woke = new ManualResetEventSlim(false);
            byte[] got = null;
            var th = new Thread(() =>
            {
                if (w.TryDequeue(5000, out byte[] r))
                    got = r;
                woke.Set();
            });
            th.Start();
            Thread.Sleep(50);
            long t1 = MonotonicClock.NowMs();
            w.Enqueue(new byte[] { 9 }, LinkPriority.Control);
            Assert.IsTrue(woke.Wait(2000));
            Assert.Less(MonotonicClock.NowMs() - t1, 1000, "woken by the enqueue, not by the timeout");
            Assert.AreEqual(9, got[1]);
            th.Join();
            // Close wakes a waiter too
            var closedWake = new ManualResetEventSlim(false);
            var th2 = new Thread(() =>
            {
                w.TryDequeue(10_000, out _);
                closedWake.Set();
            });
            th2.Start();
            Thread.Sleep(30);
            w.Close();
            Assert.IsTrue(closedWake.Wait(2000));
            th2.Join();
        }

        // ================================================================== every violation
        private static void ExpectViolation(ChunkViolation expected, int max, params byte[][] records)
        {
            var rx = new LinkMessageReceiver(max);
            ChunkViolation seen = ChunkViolation.None;
            for (int i = 0; i < records.Length; i++)
            {
                ReceiveStatus st = rx.Accept(records[i], out byte[] message, out ChunkViolation v);
                if (i < records.Length - 1)
                {
                    Assert.AreNotEqual(ReceiveStatus.Violation, st, "record " + i + " of " + records.Length + " should still be fine, got " + v);
                    continue;
                }
                Assert.AreEqual(ReceiveStatus.Violation, st, "the last record must be refused (" + expected + ")");
                Assert.IsNull(message);
                seen = v;
            }
            Assert.AreEqual(expected, seen);
            Assert.IsTrue(rx.IsFaulted);
            Assert.AreEqual(expected, rx.Fault);
            Assert.AreEqual(0, rx.BufferedBytes, "a faulted receiver releases what it held");
            Assert.AreEqual(0, rx.InFlight);
            // and it refuses everything afterwards, even a perfectly good record
            Assert.AreEqual(ReceiveStatus.Violation, rx.Accept(new byte[] { LinkRecordFormat.Single, 1 }, out _, out ChunkViolation after));
            Assert.AreEqual(ChunkViolation.Faulted, after);
            Assert.Throws<ProtocolException>(() => rx.Accept(new byte[] { LinkRecordFormat.Single, 1 }));
        }

        [Test]
        public void EveryViolationIsRefused_AndOnlyAsAViolation()
        {
            int total = (int)(((long)Max - 1) / LinkLimits.ChunkPayload + 1); // 513
            ExpectViolation(ChunkViolation.EmptyRecord, Max, (byte[])null);
            ExpectViolation(ChunkViolation.EmptyRecord, Max, new byte[0]);
            ExpectViolation(ChunkViolation.UnknownKind, Max, new byte[] { 0, 1, 2, 3 });
            ExpectViolation(ChunkViolation.UnknownKind, Max, new byte[] { 5, 1, 2, 3 });
            ExpectViolation(ChunkViolation.UnknownKind, Max, new byte[] { 0xFF, 1, 2, 3 });
            ExpectViolation(ChunkViolation.EmptyMessage, Max, new byte[] { LinkRecordFormat.Single });
            ExpectViolation(ChunkViolation.SingleTooLarge, Max, SingleRecordOfPayload(LinkLimits.SingleCapacity + 1));
            ExpectViolation(ChunkViolation.ShortChunk, Max, new byte[] { LinkRecordFormat.First, 0, 0, 0, 1, 0, 0, 0, 2 });
            ExpectViolation(ChunkViolation.ShortChunk, Max, new byte[] { LinkRecordFormat.Last, 0, 0 });
            ExpectViolation(ChunkViolation.ChunkTooLarge, Max, Rec(LinkRecordFormat.First, 1, 0, 3, LinkLimits.ChunkPayload + 1));
            ExpectViolation(ChunkViolation.FirstIndexNotZero, Max, Rec(LinkRecordFormat.First, 1, 1, 3, LinkLimits.ChunkPayload));
            ExpectViolation(ChunkViolation.BadTotal, Max, FirstRec(1, 1));
            ExpectViolation(ChunkViolation.BadTotal, Max, FirstRec(1, 0));
            ExpectViolation(ChunkViolation.TotalTooLarge, Max, FirstRec(1, total + 1));
            ExpectViolation(ChunkViolation.TotalTooLarge, Max, FirstRec(1, 65535));
            ExpectViolation(ChunkViolation.ShortNonFinalChunk, Max, Rec(LinkRecordFormat.First, 1, 0, 3, 100));
            ExpectViolation(ChunkViolation.DuplicateMessageId, Max, FirstRec(1, 3), FirstRec(1, 3));
            ExpectViolation(ChunkViolation.MessageIdNotIncreasing, Max, FirstRec(5, 2), LastRec(5, 1, 2, 10), FirstRec(5, 2));
            ExpectViolation(ChunkViolation.MessageIdNotIncreasing, Max, FirstRec(5, 2), LastRec(5, 1, 2, 10), FirstRec(3, 2));
            ExpectViolation(ChunkViolation.MessageIdNotIncreasing, Max, FirstRec(0, 2));
            ExpectViolation(ChunkViolation.TooManyReassemblies, Max, FirstRec(1, 3), FirstRec(2, 3), FirstRec(3, 3), FirstRec(4, 3), FirstRec(5, 3));
            ExpectViolation(ChunkViolation.UnknownMessageId, Max, MiddleRec(9, 1, 3));
            ExpectViolation(ChunkViolation.UnknownMessageId, Max, LastRec(9, 1, 2, 10));
            ExpectViolation(ChunkViolation.UnknownMessageId, Max, FirstRec(1, 2), LastRec(1, 1, 2, 10), LastRec(1, 1, 2, 10)); // a replay of a finished message
            ExpectViolation(ChunkViolation.TotalChanged, Max, FirstRec(1, 3), MiddleRec(1, 1, 4));
            ExpectViolation(ChunkViolation.TotalChanged, Max, FirstRec(1, 3), LastRec(1, 2, 2, 10));
            ExpectViolation(ChunkViolation.ChunkGap, Max, FirstRec(1, 4), MiddleRec(1, 2, 4));
            ExpectViolation(ChunkViolation.ChunkGap, Max, FirstRec(1, 3), LastRec(1, 2, 3, 10)); // index 2 before index 1
            ExpectViolation(ChunkViolation.ChunkDuplicate, Max, FirstRec(1, 4), MiddleRec(1, 1, 4), MiddleRec(1, 1, 4));
            ExpectViolation(ChunkViolation.ChunkDuplicate, Max, FirstRec(1, 4), MiddleRec(1, 0, 4));
            ExpectViolation(ChunkViolation.BadChunkKind, Max, FirstRec(1, 3), LastRec(1, 1, 3, 10)); // a Last that is not at the last index
            ExpectViolation(ChunkViolation.BadChunkKind, Max, FirstRec(1, 2), MiddleRec(1, 1, 2)); // a Middle at the last index
            ExpectViolation(ChunkViolation.ShortNonFinalChunk, Max, FirstRec(1, 4), MiddleRec(1, 1, 4, 100));
            ExpectViolation(ChunkViolation.MessageTooLarge, Small, MessageTooLargeRecords());
            ExpectViolation(ChunkViolation.ReassemblyBytes, Small, ReassemblyBytesRecords());
        }

        private static byte[] SingleRecordOfPayload(int payload)
        {
            var r = new byte[1 + payload];
            r[0] = LinkRecordFormat.Single;
            return r;
        }

        private static byte[][] MessageTooLargeRecords()
        {
            // total 9 is the most a 64 KiB limit allows ((9 - 1) x 8183 + 1 <= 65536) but the last chunk makes the message 65537 bytes
            var list = new List<byte[]> { FirstRec(1, 9) };
            for (int i = 1; i <= 7; i++)
                list.Add(MiddleRec(1, i, 9));
            list.Add(LastRec(1, 8, 9, 73));
            Assert.AreEqual(8 * LinkLimits.ChunkPayload + 73, Small + 1);
            return list.ToArray();
        }

        private static byte[][] ReassemblyBytesRecords()
        {
            var list = new List<byte[]> { FirstRec(1, 9), FirstRec(2, 9), FirstRec(3, 9) };
            int[] next = { 1, 1, 1 };
            // grow three messages in turn until the 17th chunk (16 x 8183 = 130,928 <= 131,072; one more is over)
            int chunks = 3;
            int turn = 0;
            while (chunks < 17)
            {
                list.Add(MiddleRec((uint)(turn % 3 + 1), next[turn % 3]++, 9));
                chunks++;
                turn++;
            }
            return list.ToArray();
        }

        [Test]
        public void ALyingTotalIsRefused_WhetherItPromisesTooMuch_OrTooLittle()
        {
            // promises far more than the limit allows: refused at the first chunk, before anything is held
            var rx = new LinkMessageReceiver(Max);
            Assert.AreEqual(ReceiveStatus.Violation, rx.Accept(FirstRec(1, 40_000), out _, out ChunkViolation v1));
            Assert.AreEqual(ChunkViolation.TotalTooLarge, v1);
            Assert.AreEqual(0, rx.BufferedBytes);
            // promises 2, delivers a Middle where the Last must be
            ExpectViolation(ChunkViolation.BadChunkKind, Max, FirstRec(1, 2), MiddleRec(1, 1, 2));
            // promises 5 but a Last arrives at index 1
            ExpectViolation(ChunkViolation.BadChunkKind, Max, FirstRec(1, 5), LastRec(1, 1, 5, 10));
            // promises 3 and the last chunk changes the promise
            ExpectViolation(ChunkViolation.TotalChanged, Max, FirstRec(1, 3), MiddleRec(1, 1, 3), LastRec(1, 2, 4, 10));
        }

        [Test]
        public void AnAttackerWhoOnlySendsFirstChunks_HoldsAtMostFourReassemblies_AndOnlyTheBytesItSent()
        {
            var rx = new LinkMessageReceiver(Max);
            for (uint id = 1; id <= 4; id++)
            {
                Assert.AreEqual(ReceiveStatus.Partial, rx.Accept(FirstRec(id, 513), out _, out _));
                Assert.AreEqual(id * (long)LinkLimits.ChunkPayload, rx.BufferedBytes, "memory follows the bytes that ARRIVED, not the promise of 513 chunks");
            }
            Assert.AreEqual(4, rx.InFlight);
            Assert.AreEqual(ReceiveStatus.Violation, rx.Accept(FirstRec(5, 513), out _, out ChunkViolation v));
            Assert.AreEqual(ChunkViolation.TooManyReassemblies, v);
        }

        [Test]
        public void AFaultedReceiverNeverThrows_AndAcceptThrowsOnlyProtocolException()
        {
            var rx = new LinkMessageReceiver(Max);
            Assert.Throws<ProtocolException>(() => rx.Accept(new byte[] { 0x99 }));
            for (int i = 0; i < 5; i++)
                Assert.Throws<ProtocolException>(() => rx.Accept((byte[])null));
        }

        [Test]
        public void TheOldestUnfinishedMessageHasAnAge_SoASlowDripCanBeCut()
        {
            long now = 1000;
            var rx = new LinkMessageReceiver(Max, () => now);
            Assert.AreEqual(0, rx.OldestAgeMs());
            rx.Accept(FirstRec(1, 3));
            now = 4000;
            rx.Accept(FirstRec(2, 3));
            now = 9000;
            Assert.AreEqual(8000, rx.OldestAgeMs());
            rx.Accept(MiddleRec(1, 1, 3));
            rx.Accept(LastRec(1, 2, 3, 5));
            Assert.AreEqual(5000, rx.OldestAgeMs(), "message 1 finished; message 2 is the oldest now");
        }

        [Test]
        public void Fuzz_MutatedRecordStreams_NeverThrow_NeverExceedTheBounds()
        {
            for (int seed = 1; seed <= 200; seed++)
            {
                var rnd = new Random(seed);
                int max = Small;
                LinkMessageSender s = NewSender(max);
                int count = 1 + rnd.Next(6);
                for (int i = 0; i < count; i++)
                    s.Enqueue(ClusterKit.Bytes(1 + rnd.Next(rnd.Next(2) == 0 ? 3000 : max), seed * 10 + i), (LinkPriority)(1 + rnd.Next(4)));
                List<byte[]> records = Drain(s);
                // mutate a few records: flip, truncate, extend, duplicate, drop, swap, forge
                int mutations = rnd.Next(4);
                for (int m = 0; m < mutations && records.Count > 1; m++)
                {
                    int at = rnd.Next(records.Count);
                    switch (rnd.Next(7))
                    {
                        case 0: { byte[] r = (byte[])records[at].Clone(); r[rnd.Next(r.Length)] ^= (byte)(1 << rnd.Next(8)); records[at] = r; break; }
                        case 1: records[at] = records[at].Take(rnd.Next(records[at].Length)).ToArray(); break;
                        case 2: records[at] = records[at].Concat(ClusterKit.Bytes(1 + rnd.Next(20), seed)).ToArray(); break;
                        case 3: records.Insert(at, records[at]); break;
                        case 4: records.RemoveAt(at); break;
                        case 5: { int other = rnd.Next(records.Count); byte[] t = records[at]; records[at] = records[other]; records[other] = t; break; }
                        default: records.Insert(at, ClusterKit.Bytes(1 + rnd.Next(40), seed * 7 + m)); break;
                    }
                }
                var rx = new LinkMessageReceiver(max);
                foreach (byte[] r in records)
                {
                    try
                    {
                        ReceiveStatus st = rx.Accept(r, out byte[] message, out ChunkViolation v);
                        Assert.LessOrEqual(rx.BufferedBytes, 2L * max, ClusterKit.Seeded(seed));
                        Assert.LessOrEqual(rx.InFlight, 4, ClusterKit.Seeded(seed));
                        if (message != null)
                            Assert.LessOrEqual(message.Length, max, ClusterKit.Seeded(seed));
                        if (st == ReceiveStatus.Violation)
                            break;
                    }
                    catch (Exception e)
                    {
                        Assert.Fail("the receiver threw " + e.GetType().Name + ClusterKit.Seeded(seed));
                    }
                }
            }
        }

        [Test]
        public void ARecordOutsideTheSizeRulesIsNeverTurnedIntoAMessageBiggerThanTheLimit()
        {
            // 513 chunks of a 4 MiB limit: exactly at the bound; one chunk more (as a Last) is over it
            var rx = new LinkMessageReceiver(Max);
            Assert.AreEqual(ReceiveStatus.Partial, rx.Accept(FirstRec(1, 513), out _, out _));
            for (int i = 1; i < 512; i++)
                Assert.AreEqual(ReceiveStatus.Partial, rx.Accept(MiddleRec(1, i, 513), out _, out _));
            Assert.AreEqual(ReceiveStatus.Violation, rx.Accept(LastRec(1, 512, 513, LinkLimits.ChunkPayload), out _, out ChunkViolation v), "512 x 8183 + 8183 = 4,197,879 > 4 MiB");
            Assert.AreEqual(ChunkViolation.MessageTooLarge, v);
            var ok = new LinkMessageReceiver(Max);
            ok.Accept(FirstRec(1, 513));
            for (int i = 1; i < 512; i++)
                ok.Accept(MiddleRec(1, i, 513));
            byte[] whole = ok.Accept(LastRec(1, 512, 513, Max - 512 * LinkLimits.ChunkPayload));
            Assert.AreEqual(Max, whole.Length, "a last chunk that makes the message exactly the limit is fine");
        }
    }
}
#endif
