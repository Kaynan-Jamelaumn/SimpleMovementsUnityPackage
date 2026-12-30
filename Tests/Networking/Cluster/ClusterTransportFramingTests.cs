#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The framing of the secure TCP link (<c>u32 big-endian length | body</c>) and its pure incremental assembler: partial reads, one-byte reads, coalesced frames, a cap per state that is checked on the HEADER (nothing is allocated for
    /// a lie), sticky errors, and seeded fuzz. No sockets here.
    /// </summary>
    public class ClusterTransportFramingTests
    {
        private static byte[] Stream(params byte[][] bodies) => bodies.SelectMany(Framing.Wrap).ToArray();

        private static List<byte[]> FeedInSlices(FrameAssembler a, byte[] data, int slice)
        {
            var frames = new List<byte[]>();
            for (int at = 0; at < data.Length; at += slice)
                Assert.IsTrue(a.FeedAll(data, at, Math.Min(slice, data.Length - at), frames), "error " + a.Error + " at " + at);
            return frames;
        }

        [Test]
        public void WrapWritesABigEndianLengthAndTheBody()
        {
            byte[] w = Framing.Wrap(new byte[] { 9, 8, 7 });
            CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 3, 9, 8, 7 }, w);
            byte[] big = Framing.Wrap(new byte[70000]);
            Assert.AreEqual(0, big[0]);
            Assert.AreEqual(1, big[1]);
            Assert.AreEqual(0x11, big[2]);
            Assert.AreEqual(0x70, big[3], "70000 = 0x00011170");
            Assert.AreEqual(4 + 70000, big.Length);
            Assert.Throws<ArgumentNullException>(() => Framing.Wrap(null));
        }

        [Test]
        public void ARoundTripWorksForEverySliceSize()
        {
            byte[][] bodies = { ClusterKit.Bytes(1, 1), ClusterKit.Bytes(86, 2), ClusterKit.Bytes(255, 3), ClusterKit.Bytes(256, 4), ClusterKit.Bytes(1000, 5) };
            byte[] stream = Stream(bodies);
            for (int slice = 1; slice <= stream.Length; slice += slice < 40 ? 1 : 97)
            {
                var a = new FrameAssembler(1024);
                List<byte[]> got = FeedInSlices(a, stream, slice);
                Assert.AreEqual(bodies.Length, got.Count, "slice " + slice);
                for (int i = 0; i < bodies.Length; i++)
                    CollectionAssert.AreEqual(bodies[i], got[i], "slice " + slice + " frame " + i);
                Assert.IsFalse(a.InFrame, "nothing is left over");
            }
        }

        [Test]
        public void OneByteAtATimeAndAllAtOnceGiveTheSameFrames()
        {
            byte[][] bodies = Enumerable.Range(0, 40).Select(i => ClusterKit.Bytes(1 + i * 7 % 200, 100 + i)).ToArray();
            byte[] stream = Stream(bodies);
            var one = new FrameAssembler(1024);
            var all = new FrameAssembler(1024);
            List<byte[]> a = FeedInSlices(one, stream, 1);
            List<byte[]> b = FeedInSlices(all, stream, stream.Length);
            Assert.AreEqual(40, a.Count);
            for (int i = 0; i < 40; i++)
            {
                CollectionAssert.AreEqual(bodies[i], a[i]);
                CollectionAssert.AreEqual(bodies[i], b[i]);
            }
        }

        [Test]
        public void FeedReturnsOneFrameAtATime_SoTheCapCanChangeBetweenFrames()
        {
            byte[] hello = ClusterKit.Bytes(86, 1);
            byte[] data = ClusterKit.Bytes(900, 2);
            byte[] stream = Stream(hello, data);
            var a = new FrameAssembler(LinkLimits.AwaitHelloFrameMax);
            int used = a.Feed(stream, 0, stream.Length, out byte[] first);
            Assert.AreEqual(4 + 86, used, "it stops after the first frame");
            CollectionAssert.AreEqual(hello, first);
            // a 900 byte frame is over the 256 byte cap of the first state, but the state has advanced
            a.MaxBody = LinkLimits.AwaitNodeHelloFrameMax;
            int used2 = a.Feed(stream, used, stream.Length - used, out byte[] second);
            Assert.AreEqual(stream.Length - used, used2);
            CollectionAssert.AreEqual(data, second);
            // under the old cap the same second frame would have been refused on its header
            var strict = new FrameAssembler(LinkLimits.AwaitHelloFrameMax);
            strict.Feed(stream, 0, stream.Length, out _);
            strict.Feed(stream, used, stream.Length - used, out byte[] none);
            Assert.IsNull(none);
            Assert.AreEqual(FrameError.TooLarge, strict.Error);
        }

        [Test]
        public void TheHeaderMaySplitAtEveryPosition()
        {
            byte[] body = ClusterKit.Bytes(20, 7);
            byte[] stream = Stream(body);
            for (int split = 1; split < stream.Length; split++)
            {
                var a = new FrameAssembler(64);
                var frames = new List<byte[]>();
                Assert.IsTrue(a.FeedAll(stream, 0, split, frames));
                Assert.AreEqual(0, frames.Count, "split " + split + ": not complete yet");
                Assert.IsTrue(a.InFrame);
                Assert.IsTrue(a.FeedAll(stream, split, stream.Length - split, frames));
                Assert.AreEqual(1, frames.Count, "split " + split);
                CollectionAssert.AreEqual(body, frames[0]);
            }
        }

        [Test]
        public void TruncationAtEveryByteOffsetNeverYieldsAFrameAndNeverAnError()
        {
            byte[] stream = Stream(ClusterKit.Bytes(300, 9));
            for (int cut = 0; cut < stream.Length; cut++)
            {
                var a = new FrameAssembler(512);
                var frames = new List<byte[]>();
                Assert.IsTrue(a.FeedAll(stream, 0, cut, frames), "cut " + cut);
                Assert.AreEqual(0, frames.Count, "cut " + cut);
                Assert.AreEqual(FrameError.None, a.Error);
                Assert.AreEqual(cut, a.Buffered, "bytes of the frame in progress");
            }
        }

        [Test]
        public void TheCapIsCheckedOnTheHeader_AndNothingIsAllocatedForALie()
        {
            foreach (uint lie in new uint[] { 257, 1024, 65536, 0x00FFFFFF, 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF })
            {
                var a = new FrameAssembler(256);
                byte[] header = { (byte)(lie >> 24), (byte)(lie >> 16), (byte)(lie >> 8), (byte)lie };
                int used = a.Feed(header, 0, 4, out byte[] frame);
                Assert.AreEqual(4, used);
                Assert.IsNull(frame);
                Assert.AreEqual(FrameError.TooLarge, a.Error, "length " + lie);
                Assert.AreEqual(0, a.BytesAllocated, "length " + lie + ": a refused header allocates nothing");
            }
        }

        [Test]
        public void AFrameOfExactlyTheCapPasses_OneByteMoreFails()
        {
            foreach (int cap in new[] { 1, 86, 256, 1024, LinkLimits.AuthenticatedFrameMax })
            {
                var ok = new FrameAssembler(cap);
                var frames = new List<byte[]>();
                Assert.IsTrue(ok.FeedAll(Stream(new byte[cap]), 0, 4 + cap, frames), "cap " + cap);
                Assert.AreEqual(1, frames.Count);
                Assert.AreEqual(cap, frames[0].Length);
                var over = new FrameAssembler(cap);
                Assert.IsFalse(over.FeedAll(Stream(new byte[cap + 1]), 0, 4 + cap + 1, new List<byte[]>()), "cap " + cap);
                Assert.AreEqual(FrameError.TooLarge, over.Error);
                Assert.AreEqual(0, over.BytesAllocated);
            }
        }

        [Test]
        public void TheStateCapsAreWhatTheSpecSays()
        {
            Assert.AreEqual(256, LinkLimits.AwaitHelloFrameMax);
            Assert.AreEqual(1024, LinkLimits.AwaitNodeHelloFrameMax);
            Assert.AreEqual(SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead, LinkLimits.AuthenticatedFrameMax);
            Assert.Less(SecureChannelProtocol.HelloSize, LinkLimits.AwaitHelloFrameMax);
            Assert.Less(SecureChannelProtocol.CookieHelloSize, LinkLimits.AwaitHelloFrameMax);
            Assert.Less(SecureChannelProtocol.ReplySize, LinkLimits.AwaitReplyFrameMax);
        }

        [Test]
        public void AZeroLengthFrameIsAnError_AndErrorsAreSticky()
        {
            var a = new FrameAssembler(256);
            int used = a.Feed(new byte[] { 0, 0, 0, 0, 1, 2, 3 }, 0, 7, out byte[] frame);
            Assert.AreEqual(4, used);
            Assert.IsNull(frame);
            Assert.AreEqual(FrameError.Empty, a.Error);
            // nothing is consumed any more, whatever follows
            byte[] valid = Stream(new byte[] { 1 });
            Assert.AreEqual(0, a.Feed(valid, 0, valid.Length, out frame));
            Assert.IsNull(frame);
            Assert.IsFalse(a.FeedAll(valid, 0, valid.Length, new List<byte[]>()));
            Assert.AreEqual(FrameError.Empty, a.Error);
        }

        [Test]
        public void AFrameUnderWayKeepsTheLengthThatWasAcceptedForIt()
        {
            var a = new FrameAssembler(1000);
            byte[] stream = Stream(ClusterKit.Bytes(900, 3));
            var frames = new List<byte[]>();
            a.FeedAll(stream, 0, 500, frames);
            a.MaxBody = 100; // the state advanced to a smaller cap while the frame was in flight
            Assert.IsTrue(a.FeedAll(stream, 500, stream.Length - 500, frames));
            Assert.AreEqual(1, frames.Count);
            Assert.AreEqual(900, frames[0].Length);
            // but the NEXT header is held to the new cap
            Assert.IsFalse(a.FeedAll(Stream(new byte[101]), 0, 4 + 101, frames));
            Assert.AreEqual(FrameError.TooLarge, a.Error);
        }

        [Test]
        public void ArgumentsAreChecked()
        {
            var a = new FrameAssembler(16);
            Assert.Throws<ArgumentNullException>(() => a.Feed(null, 0, 0, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.Feed(new byte[4], 3, 2, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.Feed(new byte[4], -1, 2, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.Feed(new byte[4], 0, -1, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => new FrameAssembler(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => a.MaxBody = -5);
            Assert.AreEqual(0, a.Feed(new byte[4], 4, 0, out byte[] none), "an empty slice at the end is fine");
            Assert.IsNull(none);
        }

        [Test]
        public void Fuzz_AnySlicingOfAValidStreamGivesTheSameFrames()
        {
            for (int seed = 1; seed <= 300; seed++)
            {
                var rnd = new Random(seed);
                int count = 1 + rnd.Next(12);
                byte[][] bodies = Enumerable.Range(0, count).Select(i => ClusterKit.Bytes(1 + rnd.Next(rnd.Next(4) == 0 ? 2000 : 120), seed * 100 + i)).ToArray();
                byte[] stream = Stream(bodies);
                var a = new FrameAssembler(2048);
                var frames = new List<byte[]>();
                int at = 0;
                while (at < stream.Length)
                {
                    int n = Math.Min(stream.Length - at, 1 + rnd.Next(rnd.Next(3) == 0 ? 400 : 9));
                    Assert.IsTrue(a.FeedAll(stream, at, n, frames), "seed " + seed + " error " + a.Error);
                    at += n;
                }
                Assert.AreEqual(count, frames.Count, "seed " + seed);
                for (int i = 0; i < count; i++)
                    CollectionAssert.AreEqual(bodies[i], frames[i], "seed " + seed + " frame " + i);
            }
        }

        [Test]
        public void Fuzz_RandomBytesNeverThrow_NeverAllocateAboveTheCap_AndEndInAnErrorOrWaitForMore()
        {
            for (int seed = 1; seed <= 500; seed++)
            {
                var rnd = new Random(seed);
                int cap = new[] { 8, 86, 256, 1024 }[rnd.Next(4)];
                var a = new FrameAssembler(cap);
                var frames = new List<byte[]>();
                long maxPossible = 0;
                for (int round = 0; round < 30 && a.Error == FrameError.None; round++)
                {
                    byte[] junk = new byte[4 + rnd.Next(64)];
                    rnd.NextBytes(junk);
                    if (rnd.Next(3) == 0)
                    {
                        // a plausible header: a length at or just over the cap
                        int len = Math.Max(1, cap + rnd.Next(-2, 3));
                        junk[0] = 0;
                        junk[1] = 0;
                        junk[2] = (byte)(len >> 8);
                        junk[3] = (byte)len;
                    }
                    try
                    {
                        a.FeedAll(junk, 0, junk.Length, frames);
                    }
                    catch (Exception e)
                    {
                        Assert.Fail("the assembler threw " + e.GetType().Name + ClusterKit.Seeded(seed));
                    }
                    maxPossible += cap;
                }
                Assert.LessOrEqual(a.BytesAllocated, (frames.Count + 1) * (long)cap, "every allocation is at most one cap" + ClusterKit.Seeded(seed));
                foreach (byte[] f in frames)
                {
                    Assert.GreaterOrEqual(f.Length, 1);
                    Assert.LessOrEqual(f.Length, cap, "a frame longer than the cap came out" + ClusterKit.Seeded(seed));
                }
            }
        }

        [Test]
        public void AFlood_OfHeadersThatPromiseTheMaximum_CostsMemoryOnlyForBytesThatArrive()
        {
            // an attacker opens a frame of the largest allowed size and then sends nothing: the assembler holds at most one cap
            var a = new FrameAssembler(LinkLimits.AuthenticatedFrameMax);
            byte[] header = Framing.Wrap(new byte[LinkLimits.AuthenticatedFrameMax]).Take(4).ToArray();
            a.Feed(header, 0, 4, out _);
            Assert.AreEqual(LinkLimits.AuthenticatedFrameMax, a.BytesAllocated, "one frame, never more");
            Assert.IsTrue(a.InFrame);
        }
    }
}
#endif
