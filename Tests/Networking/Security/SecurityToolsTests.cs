#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>The bounded message codec (with a fuzzer), server identity and trust, rate limits, bans, the connection guard, the hashing gate and the input validators. Plain C#.</summary>
    public class SecurityToolsTests
    {
        private sealed class Clock
        {
            public long Now = 1_000_000;
            public long Read() => Now;
        }

        // ================================================================== codec
        [Test]
        public void Codec_RoundTripsEveryType()
        {
            byte[] msg = new FrameWriter()
                .U8(7).Bool(true).Bool(false).U16(65535).U32(uint.MaxValue).U64(ulong.MaxValue).I32(-5).I64(long.MinValue).F32(-1.5f)
                .VarUInt(0).VarUInt(300).String("héllo € \U0001F600", 40).Bytes(new byte[] { 1, 2, 3 }, 10).Raw(new byte[] { 9, 9 }).ToArray();
            var r = new FrameReader(msg);
            Assert.AreEqual(7, r.U8());
            Assert.IsTrue(r.Bool());
            Assert.IsFalse(r.Bool());
            Assert.AreEqual(65535, r.U16());
            Assert.AreEqual(uint.MaxValue, r.U32());
            Assert.AreEqual(ulong.MaxValue, r.U64());
            Assert.AreEqual(-5, r.I32());
            Assert.AreEqual(long.MinValue, r.I64());
            Assert.AreEqual(-1.5f, r.F32());
            Assert.AreEqual(0UL, r.VarUInt());
            Assert.AreEqual(300UL, r.VarUInt());
            Assert.AreEqual("héllo € \U0001F600", r.String(40));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, r.Bytes(10));
            CollectionAssert.AreEqual(new byte[] { 9, 9 }, r.Rest());
            r.ExpectEnd();
        }

        [Test]
        public void Codec_VarUInt_Boundaries_AndOverlongEncodings()
        {
            foreach (ulong v in new ulong[] { 0, 1, 127, 128, 16383, 16384, uint.MaxValue, 1UL << 35, ulong.MaxValue })
                Assert.AreEqual(v, new FrameReader(new FrameWriter().VarUInt(v).ToArray()).VarUInt());
            // eleven continuation bytes never end
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x01 }).VarUInt());
            // ten bytes whose last one has bits above bit 63
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0xff, 0x7f }).VarUInt());
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 0x80 }).VarUInt(), "cut off");
        }

        [Test]
        public void Codec_VarUInt_HasExactlyOneSpellingPerNumber()
        {
            // 0x85 0x00 is an over-long 5: zero-extended spellings of every number are refused, so one message has one byte form
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 0x85, 0x00 }).VarUInt());
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 0x80, 0x00 }).VarUInt(), "an over-long zero");
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 0x80, 0x80, 0x00 }).VarUInt());
            Assert.AreEqual(0UL, new FrameReader(new byte[] { 0x00 }).VarUInt(), "the single byte zero is the canonical zero");
            var rng = new Random(20260401);
            for (int i = 0; i < 3000; i++)
            {
                ulong v = ((ulong)(uint)rng.Next() << 33) ^ ((ulong)(uint)rng.Next() << 11) ^ (uint)rng.Next();
                if ((i & 1) == 0)
                    v >>= rng.Next(0, 64);
                byte[] canonical = new FrameWriter().VarUInt(v).ToArray();
                Assert.AreEqual(v, new FrameReader(canonical).VarUInt());
                // every canonical form that has room for one more group gets a zero group appended: refused, never accepted as v
                if (canonical.Length < 10)
                {
                    var padded = new byte[canonical.Length + 1];
                    Array.Copy(canonical, padded, canonical.Length);
                    padded[canonical.Length - 1] |= 0x80;
                    padded[canonical.Length] = 0x00;
                    Assert.Throws<ProtocolException>(() => new FrameReader(padded).VarUInt(), "over-long spelling of " + v);
                }
            }
        }

        [Test]
        public void Codec_Text_IsBounded_AndStrictlyUtf8()
        {
            var w = new FrameWriter().String("abcde", 5).ToArray();
            Assert.AreEqual("abcde", new FrameReader(w).String(5));
            Assert.Throws<ProtocolException>(() => new FrameReader(w).String(4));
            Assert.Throws<ProtocolException>(() => new FrameWriter().String("abcdef", 5));
            // invalid UTF-8: overlong NUL, lone continuation, lone 0xFF, truncated sequence, UTF-16 surrogate encoded as UTF-8
            foreach (byte[] bad in new[] { new byte[] { 0xC0, 0x80 }, new byte[] { 0x80 }, new byte[] { 0xFF }, new byte[] { 0xE2, 0x82 }, new byte[] { 0xED, 0xA0, 0x80 } })
            {
                byte[] frame = new FrameWriter().VarUInt((ulong)bad.Length).Raw(bad).ToArray();
                Assert.Throws<ProtocolException>(() => new FrameReader(frame).String(10), BitConverter.ToString(bad));
            }
            // a length that promises more than the message holds
            Assert.Throws<ProtocolException>(() => new FrameReader(new FrameWriter().VarUInt(1000).Raw(new byte[3]).ToArray()).String(5000));
            // a length that would be a huge allocation
            Assert.Throws<ProtocolException>(() => new FrameReader(new FrameWriter().VarUInt(int.MaxValue).ToArray()).String(1_000_000_000));
        }

        [Test]
        public void Codec_Counts_NeverLetAMessageDemandMoreThanItHolds()
        {
            byte[] msg = new FrameWriter().VarUInt(1_000_000).Raw(new byte[10]).ToArray();
            Assert.Throws<ProtocolException>(() => new FrameReader(msg).Count(2_000_000), "a million items cannot fit in ten bytes");
            Assert.Throws<ProtocolException>(() => new FrameReader(msg).Count(100), "above the caller's limit");
            Assert.AreEqual(3, new FrameReader(new FrameWriter().VarUInt(3).Raw(new byte[3]).ToArray()).Count(10));
            Assert.Throws<ProtocolException>(() => new FrameReader(new FrameWriter().VarUInt(3).Raw(new byte[5]).ToArray()).Count(10, 2), "3 items of at least 2 bytes need 6");
            Assert.Throws<ProtocolException>(() => new FrameReader(new FrameWriter().Bytes(new byte[20], 20).ToArray()).Bytes(19));
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 2 }).Bool());
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 1 }).U16());
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[] { 1, 2 }).ExpectEnd());
            Assert.Throws<ProtocolException>(() => new FrameReader(null));
            Assert.Throws<ProtocolException>(() => new FrameReader(new byte[3], 2, 5));
        }

        [Test]
        public void Codec_Fuzz_OnlyEverThrowsProtocolException()
        {
            var rng = new DeterministicRandom("codec-fuzz");
            var one = new byte[1];
            for (int round = 0; round < 20000; round++)
            {
                var sizeByte = new byte[2];
                rng.GetBytes(sizeByte);
                var data = new byte[(sizeByte[0] | (sizeByte[1] << 8)) % 96];
                rng.GetBytes(data);
                var r = new FrameReader(data);
                try
                {
                    for (int step = 0; step < 12 && !r.AtEnd; step++)
                    {
                        rng.GetBytes(one);
                        switch (one[0] % 11)
                        {
                            case 0: r.U8(); break;
                            case 1: r.U16(); break;
                            case 2: r.U32(); break;
                            case 3: r.U64(); break;
                            case 4: r.VarUInt(); break;
                            case 5: r.String(32); break;
                            case 6: r.Bytes(32); break;
                            case 7: r.Count(50, 2); break;
                            case 8: r.Bool(); break;
                            case 9: r.F32(); break;
                            default: r.Fixed(one[0] % 9); break;
                        }
                    }
                    r.ExpectEnd();
                }
                catch (ProtocolException)
                {
                }
            }
        }

        // ================================================================== identity and trust
        [Test]
        public void Identity_RoundTrips_AndRotatesKeys()
        {
            var rng = new DeterministicRandom("identity");
            ServerIdentity a = ServerIdentity.Generate(rng);
            ServerIdentity b = ServerIdentity.Generate(rng);
            string[] lines = (a.ToPrivateText() + b.ToPrivateText()).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            ServerIdentity again = ServerIdentity.FromText(lines[0], new[] { lines[1] });
            Assert.AreEqual(a.PublicKeyText, again.PublicKeyText);
            Assert.AreEqual(2, again.Accepted.Count);
            Assert.AreEqual(KeyText.Public(b.Current.Public), KeyText.Public(again.Accepted[1].Public));
            Assert.AreNotEqual(a.Fingerprint, b.Fingerprint);
            Assert.Throws<FormatException>(() => ServerIdentity.FromText("not a key at all"));
            Assert.Throws<FormatException>(() => ServerIdentity.FromText(Convert.ToBase64String(new byte[32])), "raw base64 has no type: refused");
            Assert.Throws<FormatException>(() => ServerIdentity.FromText(KeyText.PrivatePrefix + Convert.ToBase64String(new byte[31])));
            Assert.Throws<FormatException>(() => ServerIdentity.FromText(a.PublicKeyText), "a PUBLIC key is not an identity");
        }

        [Test]
        public void Identity_Fingerprints_AreGroupedHex_AndStable()
        {
            byte[] key = new byte[32];
            for (int i = 0; i < 32; i++)
                key[i] = (byte)i;
            string f = Fingerprints.Of(key);
            StringAssert.IsMatch("^([0-9A-F]{4}-){7}[0-9A-F]{4}$", f);
            Assert.AreEqual(f, Fingerprints.Of((byte[])key.Clone()));
            key[0] ^= 1;
            Assert.AreNotEqual(f, Fingerprints.Of(key));
            Assert.AreEqual("", Fingerprints.Of(null));
        }

        [Test]
        public void Identity_Loads_FromEnvironment_File_OrCreatesAndKeepsItsFile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "sm-identity-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "server.key");
            try
            {
                var rng = new DeterministicRandom("identity-load");
                ServerIdentity made = ServerIdentity.Generate(rng);
                string env = KeyText.Private(made.Current.Private);
                Func<string, string> getEnv = name => name == "SM_SERVER_KEY" ? env : null;

                Assert.IsTrue(ServerIdentity.TryLoad(getEnv, null, file, false, out ServerIdentity fromEnv, out string problem, out bool created), problem);
                Assert.IsFalse(created);
                Assert.AreEqual(made.PublicKeyText, fromEnv.PublicKeyText);

                string retired = KeyText.Private(ServerIdentity.Generate(rng).Current.Private);
                env = KeyText.Private(made.Current.Private) + "," + retired;
                Assert.IsTrue(ServerIdentity.TryLoad(getEnv, null, null, false, out fromEnv, out problem, out created));
                Assert.AreEqual(2, fromEnv.Accepted.Count);

                Func<string, string> nothing = name => null;
                Assert.IsFalse(ServerIdentity.TryLoad(nothing, null, file, false, out ServerIdentity none, out problem, out created), "nothing configured: fail closed");
                Assert.IsNull(none);
                StringAssert.Contains("SM_SERVER_KEY", problem);

                Assert.IsTrue(ServerIdentity.TryLoad(nothing, null, file, true, out ServerIdentity fresh, out problem, out created), problem);
                Assert.IsTrue(created);
                Assert.IsTrue(File.Exists(file));
                Assert.IsTrue(ServerIdentity.TryLoad(nothing, null, file, true, out ServerIdentity reloaded, out problem, out created), problem);
                Assert.IsFalse(created, "the second start reads the file");
                Assert.AreEqual(fresh.PublicKeyText, reloaded.PublicKeyText);

                env = "garbage";
                Assert.IsFalse(ServerIdentity.TryLoad(getEnv, null, file, true, out _, out problem, out _), "a malformed key is an error, not a reason to make a new identity");
                StringAssert.Contains("smprv1", problem);

                File.WriteAllText(file, "# only a comment\n");
                Assert.IsFalse(ServerIdentity.TryLoad(nothing, null, file, true, out _, out problem, out _));
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Trust_PinnedKeysAreAuthoritative_AndAChangedKeyIsRefused()
        {
            var rng = new DeterministicRandom("trust");
            byte[] real = Curve25519.GenerateKeyPair(rng).Public;
            byte[] other = Curve25519.GenerateKeyPair(rng).Public;
            var pinned = new ServerTrust(new[] { KeyText.Public(real) }, true, new MemoryKeyStore());
            Assert.AreEqual(TrustOutcome.Known, pinned.Candidates("host:7770", out List<byte[]> keys));
            Assert.AreEqual(1, keys.Count);
            Assert.IsTrue(pinned.Learn("host:7770", real, out bool changed));
            Assert.IsFalse(changed);
            Assert.IsFalse(pinned.Learn("host:7770", other, out changed), "a pinned server must not be replaced by an offered key");
            Assert.IsTrue(changed);
            Assert.Throws<FormatException>(() => new ServerTrust(new[] { KeyText.PublicPrefix + Convert.ToBase64String(new byte[5]) }, false, null));
            Assert.Throws<FormatException>(() => new ServerTrust(new[] { Convert.ToBase64String(real) }, false, null), "an untyped key is refused");
            Assert.Throws<FormatException>(() => new ServerTrust(new[] { KeyText.Private(real) }, false, null), "a private key must never be accepted as a pin");
        }

        [Test]
        public void Trust_FirstUse_RemembersTheKey_AndRefusesAChange()
        {
            var rng = new DeterministicRandom("tofu");
            byte[] first = Curve25519.GenerateKeyPair(rng).Public;
            byte[] second = Curve25519.GenerateKeyPair(rng).Public;
            var store = new MemoryKeyStore();
            var trust = new ServerTrust(null, true, store);
            Assert.AreEqual(TrustOutcome.NeedsFirstUse, trust.Candidates("a:1", out _));
            Assert.IsTrue(trust.Learn("a:1", first, out bool changed));
            Assert.IsFalse(changed);
            Assert.AreEqual(TrustOutcome.Known, trust.Candidates("a:1", out List<byte[]> keys));
            Assert.AreEqual(1, keys.Count);
            Assert.IsTrue(trust.Learn("a:1", first, out changed));
            Assert.IsFalse(trust.Learn("a:1", second, out changed));
            Assert.IsTrue(changed, "a different key for the same endpoint: possible man in the middle");
            Assert.AreEqual(TrustOutcome.NeedsFirstUse, trust.Candidates("b:2", out _), "another endpoint is another first use");

            var strict = new ServerTrust(null, false, new MemoryKeyStore());
            Assert.AreEqual(TrustOutcome.Untrusted, strict.Candidates("a:1", out _));
            Assert.IsFalse(strict.Learn("a:1", first, out _), "first use is not allowed");
            Assert.IsFalse(trust.Learn("a:1", new byte[5], out _));
            Assert.IsFalse(trust.Learn("a:1", null, out _));
        }

        [Test]
        public void KeyText_IsTyped_SoAPrivateKeyCannotBeMistakenForAPublicOne()
        {
            var rng = new DeterministicRandom("keytext");
            KeyPair k = Curve25519.GenerateKeyPair(rng);
            string priv = KeyText.Private(k.Private), pub = KeyText.Public(k.Public);
            StringAssert.StartsWith("smprv1:", priv);
            StringAssert.StartsWith("smpub1:", pub);
            Assert.IsTrue(KeyText.TryParsePrivate(priv, out byte[] p1, out string error), error);
            CollectionAssert.AreEqual(k.Private, p1);
            Assert.IsTrue(KeyText.TryParsePublic("  " + pub + "\n", out byte[] p2, out error), error);
            CollectionAssert.AreEqual(k.Public, p2);
            Assert.IsFalse(KeyText.TryParsePrivate(pub, out _, out error));
            StringAssert.Contains("PUBLIC", error);
            Assert.IsFalse(KeyText.TryParsePublic(priv, out _, out error));
            StringAssert.Contains("PRIVATE", error);
            StringAssert.Contains("Never put it", error);
            Assert.IsFalse(KeyText.TryParsePublic(Convert.ToBase64String(k.Public), out _, out _), "no type, no key");
            Assert.IsFalse(KeyText.TryParsePublic("smpub1:" + Convert.ToBase64String(new byte[31]), out _, out _));
            Assert.IsFalse(KeyText.TryParsePublic("smpub1:!!!", out _, out _));
            Assert.IsFalse(KeyText.TryParsePrivate(null, out _, out _));
        }

        [Test]
        public void KeyText_ASecretScan_FindsAPrivateKeyWhereverItHides()
        {
            KeyPair k = Curve25519.GenerateKeyPair(new DeterministicRandom("scan"));
            string priv = KeyText.Private(k.Private);
            Assert.IsTrue(KeyText.ContainsPrivateKey(priv));
            Assert.IsTrue(KeyText.ContainsPrivateKey("pinnedKeys:\n  - " + priv + "\n  - other"));
            Assert.IsTrue(KeyText.ContainsPrivateKey("garbage smprv1:short smprv1:" + Convert.ToBase64String(k.Private)));
            Assert.IsFalse(KeyText.ContainsPrivateKey(KeyText.Public(k.Public)), "a public key is fine in an asset");
            Assert.IsFalse(KeyText.ContainsPrivateKey("smprv1:tooshort"));
            Assert.IsFalse(KeyText.ContainsPrivateKey(""));
            Assert.IsFalse(KeyText.ContainsPrivateKey(null));
        }

        [Test]
        public void Identity_AKeyFileIsCreatedPrivate_OnUnix()
        {
            if (System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows))
                Assert.Ignore("Unix permissions only");
            string dir = Path.Combine(Path.GetTempPath(), "sm-perm-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "sub", "server.key");
            try
            {
                Assert.IsTrue(ServerIdentity.TryLoad(n => null, null, file, true, out ServerIdentity id, out string problem, out bool created), problem);
                Assert.IsTrue(created);
                Assert.AreEqual("600", Convert.ToString(PermissionsOf(file), 8), "the key file is readable by its owner only");
                Assert.AreEqual("700", Convert.ToString(PermissionsOf(Path.GetDirectoryName(file)), 8), "and so is the folder made for it");
            }
            finally
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
        }

        private static int PermissionsOf(string path)
        {
            // `stat -c %a` through the shell would add a dependency; read the mode with a tiny P/Invoke-free trick: ask the OS via /proc is not portable, so use stat(1)
            var psi = new System.Diagnostics.ProcessStartInfo("stat", "-c %a \"" + path + "\"") { RedirectStandardOutput = true, UseShellExecute = false };
            using (System.Diagnostics.Process p = System.Diagnostics.Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit();
                return Convert.ToInt32(output, 8);
            }
        }

        // ================================================================== rate limits
        [Test]
        public void TokenBucket_Bursts_Refills_AndSurvivesAClockThatGoesBack()
        {
            var clock = new Clock();
            var b = new TokenBucket(3, 1.0, clock.Read);
            Assert.IsTrue(b.TryTake());
            Assert.IsTrue(b.TryTake());
            Assert.IsTrue(b.TryTake());
            Assert.IsFalse(b.TryTake(), "burst used up");
            clock.Now += 999;
            Assert.IsFalse(b.TryTake());
            clock.Now += 1;
            Assert.IsTrue(b.TryTake(), "one token per second");
            clock.Now += 100_000;
            Assert.AreEqual(3.0, b.Available, 1e-9, "never above the capacity");
            Assert.IsTrue(b.TryTake(3));
            Assert.IsFalse(b.TryTake(0.5) && b.TryTake(0.5) && b.TryTake(0.5));
            clock.Now -= 50_000;
            Assert.IsFalse(b.TryTake(2), "a clock that goes back gives no free tokens");
            Assert.Throws<ArgumentOutOfRangeException>(() => new TokenBucket(0, 1, clock.Read));
        }

        [Test]
        public void KeyedRateLimiter_KeepsKeysApart_AndIsBounded()
        {
            var clock = new Clock();
            var limiter = new KeyedRateLimiter<string>(2, 1.0, 100, clock.Read);
            Assert.IsTrue(limiter.TryTake("a"));
            Assert.IsTrue(limiter.TryTake("a"));
            Assert.IsFalse(limiter.TryTake("a"));
            Assert.IsTrue(limiter.TryTake("b"), "another key has its own bucket");
            for (int i = 0; i < 10_000; i++)
            {
                limiter.TryTake("attacker-" + i);
                clock.Now += 1;
            }
            Assert.LessOrEqual(limiter.Count, 100, "memory does not grow with invented keys");
            limiter.Remove("a");
            Assert.IsTrue(limiter.TryTake("a"));
        }

        [Test]
        public void KeyedRateLimiter_CanTake_LooksWithoutTakingOrRemembering()
        {
            var clock = new Clock();
            var limiter = new KeyedRateLimiter<string>(10, 1.0, 100, clock.Read);
            Assert.IsTrue(limiter.CanTake("a", 10), "an unknown key has a full bucket");
            Assert.IsFalse(limiter.CanTake("a", 10.5), "a cost above the whole bucket can never be taken");
            Assert.AreEqual(0, limiter.Count, "looking at a key does not make the table grow");
            for (int i = 0; i < 1000; i++)
                Assert.IsTrue(limiter.CanTake("a", 10), "looking takes nothing, however often");
            Assert.IsTrue(limiter.TryTake("a", 8));
            Assert.IsFalse(limiter.CanTake("a", 3), "2 left");
            Assert.IsTrue(limiter.CanTake("a", 2));
            clock.Now += 1000;
            Assert.IsTrue(limiter.CanTake("a", 3), "one came back after a second");
            Assert.IsTrue(limiter.TryTake("a", 3), "and what CanTake said, TryTake does");
        }

        [Test]
        public void StrikeLedger_Accumulates_AndDecays()
        {
            var clock = new Clock();
            var ledger = new StrikeLedger<long>(1.0, 50, clock.Read);
            Assert.AreEqual(3.0, ledger.Add(1, 3), 1e-9);
            clock.Now += 2000;
            Assert.AreEqual(1.0, ledger.Score(1), 1e-9);
            Assert.AreEqual(3.0, ledger.Add(1, 2), 1e-9);
            clock.Now += 100_000;
            Assert.AreEqual(0.0, ledger.Score(1), 1e-9);
            ledger.Add(2, 5);
            ledger.Clear(2);
            Assert.AreEqual(0.0, ledger.Score(2));
            for (int i = 0; i < 5000; i++)
                ledger.Add(1000 + i, 1);
            Assert.AreEqual(0.0, ledger.Score(99999));
        }

        [Test]
        public void IpBanList_Expires_Escalates_AndNeverBansLoopback()
        {
            var clock = new Clock();
            var bans = new IpBanList(clock.Read, 100);
            Assert.AreEqual(60_000, bans.Ban("1.2.3.4", 60_000, "flood"));
            Assert.IsTrue(bans.IsBanned("1.2.3.4", out string reason));
            Assert.AreEqual("flood", reason);
            Assert.IsFalse(bans.IsBanned("1.2.3.5", out _));
            clock.Now += 60_001;
            Assert.IsFalse(bans.IsBanned("1.2.3.4", out _), "expired");
            Assert.AreEqual(120_000, bans.Ban("1.2.3.4", 60_000, "again"), "the second offence doubles");
            Assert.AreEqual(240_000, bans.Ban("1.2.3.4", 60_000, "again"));
            for (int i = 0; i < 30; i++)
                bans.Ban("1.2.3.4", 60_000, "again");
            Assert.AreEqual(IpBanList.MaxBanMs, bans.Ban("1.2.3.4", 60_000, "again"), "at most a day");
            Assert.AreEqual(0, bans.Ban("127.0.0.1", 60_000, "x"));
            Assert.AreEqual(0, bans.Ban("::1", 60_000, "x"));
            Assert.AreEqual(0, bans.Ban("", 60_000, "x"));
            Assert.IsFalse(bans.IsBanned("127.0.0.1", out _));
            for (int i = 0; i < 1000; i++)
                bans.Ban("9.9." + (i / 256) + "." + (i % 256), 60_000, "spray");
            Assert.LessOrEqual(bans.Count, 100, "bounded");
            bans.Unban("1.2.3.4");
            Assert.IsFalse(bans.IsBanned("1.2.3.4", out _));
        }

        // ================================================================== connection guard
        private static ConnectionGuard NewGuard(Clock clock, Action<ConnectionGuardOptions> tweak = null)
        {
            var o = new ConnectionGuardOptions
            {
                // These tests are about the CAPS, the deadlines and the strikes: the connect-rate buckets (burst 4 per address) would answer first when one address connects seven times in
                // the same instant. They are relaxed here and tested on their own in SecurityGuardTests.
                ConnectBurstPerAddress = 1_000_000,
                ConnectPerSecondPerAddress = 1_000_000,
                ConnectBurstPerCoarse = 1_000_000,
                ConnectPerSecondPerCoarse = 1_000_000,
            };
            tweak?.Invoke(o);
            return new ConnectionGuard(o, clock.Read);
        }

        [Test]
        public void Guard_LimitsConnectionsPerAddress_AndPreAuthentication()
        {
            var clock = new Clock();
            ConnectionGuard g = NewGuard(clock, o => { o.MaxConnectionsPerIp = 4; o.MaxPreAuthPerIp = 2; o.MaxPreAuthTotal = 5; });
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "5.5.5.5"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(2, "5.5.5.5"));
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(3, "5.5.5.5"), "two unauthenticated per address");
            g.OnAuthenticated(1);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(3, "5.5.5.5"), "a login frees a pre-auth slot");
            g.OnAuthenticated(2);
            g.OnAuthenticated(3);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(4, "5.5.5.5"));
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(5, "5.5.5.5"), "four connections per address");
            g.OnDisconnect(1);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(5, "5.5.5.5"));
            // the global pre-auth ceiling: 5 in total (connection 4 and 5 of 5.5.5.5 are pre-auth already)
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(10, "6.6.6.6"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(11, "6.6.6.7"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(12, "6.6.6.8"));
            Assert.AreEqual(GuardVerdict.RejectTooManyPreAuth, g.OnConnect(13, "6.6.6.9"));
            Assert.AreEqual(5, g.PreAuthConnections);
            g.OnDisconnect(10);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(13, "6.6.6.9"));
        }

        [Test]
        public void Guard_OnlyTheHostsOwnClientIsExemptFromTheCaps_NotLoopbackAddresses_NotUnreadableOnes_ButBannedAddressesAreRefused()
        {
            // CHANGED ON PURPOSE. The old test asserted that 20 connections from "127.0.0.1" are all admitted with a cap of 1, and the guard also treated an EMPTY address as loopback:
            // if the network library stopped reporting addresses (a rename, IL2CPP stripping a reflection lookup) every per-address protection silently vanished. Only the connection flagged
            // as the host's own client is exempt now.
            var clock = new Clock();
            // (Verification finding V2 changed the second half: a claim of loopback is held to the POOLED limits, shared with the unreadable addresses, not to the per-address cap of an ordinary address.)
            ConnectionGuard g = NewGuard(clock, o => { o.MaxConnectionsPerIp = 1; o.MaxPreAuthPerIp = 1; o.MaxConnectionsUnknownAddress = 2; o.MaxPreAuthUnknownAddress = 2; });
            for (int i = 0; i < 20; i++)
                Assert.AreEqual(GuardVerdict.Allow, g.Admit(i, "127.0.0.1", true, out _), "the host's own client (and its local test clients) are exempt by the FLAG");
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(100, "127.0.0.1"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(101, "127.0.0.1"), "a connection that merely CLAIMS to be loopback is an ordinary client of the pooled limits (two here)");
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(102, "::ffff:127.0.0.1"), "an IPv4-mapped loopback is the same loopback, and the pool is full");
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(110, ""));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(111, null));
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(112, "garbage"), "an unreadable address is NOT exempt: everybody unreadable shares one small pool");
            Assert.AreEqual(GuardVerdict.RejectTooManyFromAddress, g.OnConnect(113, "1"), "'1' is not an IPv4 address");

            g.Bans.BanFixed("8.8.8.8", 60_000, "test");
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(200, "8.8.8.8"));
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(201, "::ffff:8.8.8.8"), "the mapped form is the same address");
            clock.Now += 60_001;
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(200, "8.8.8.8"));
        }

        [Test]
        public void Guard_HandshakeAttempts_AreCapped()
        {
            var clock = new Clock();
            ConnectionGuard g = NewGuard(clock, o => o.MaxHandshakeAttempts = 2);
            g.OnConnect(1, "1.1.1.1");
            Assert.AreEqual(GuardVerdict.Allow, g.OnHandshakeAttempt(1));
            Assert.AreEqual(GuardVerdict.Allow, g.OnHandshakeAttempt(1));
            Assert.AreEqual(GuardVerdict.Kick, g.OnHandshakeAttempt(1));
            Assert.AreEqual(GuardVerdict.UnknownConnection, g.OnHandshakeAttempt(99));
        }

        [Test]
        public void Guard_Deadlines_ListTheOverdue_PerStage()
        {
            // CHANGED ON PURPOSE: one hello deadline and one login deadline became a deadline per stage (see SecurityGuardTests for every stage).
            var clock = new Clock();
            ConnectionGuard g = NewGuard(clock, o => { o.FirstFrameDeadlineMs = 1000; o.ChannelUpDeadlineMs = 2000; o.LoginDeadlineMs = 5000; });
            g.OnConnect(1, "1.1.1.1"); // never says anything
            g.OnConnect(2, "1.1.1.2"); // channel up, never logs in
            g.OnConnect(3, "1.1.1.3"); // logs in
            g.OnFrame(2);
            g.OnFrame(3);
            g.OnStateChanged(2, ConnectionStage.Secure);
            g.OnStateChanged(3, ConnectionStage.Secure);
            g.OnAuthenticated(3);
            g.OnStateChanged(3, ConnectionStage.InWorld);
            CollectionAssert.IsEmpty(g.Overdue());
            clock.Now += 1001;
            CollectionAssert.AreEquivalent(new long[] { 1 }, g.Overdue(), "no first frame");
            clock.Now += 4000;
            CollectionAssert.AreEquivalent(new long[] { 2 }, g.Overdue(), "connection 1 was already reported; 2 did not log in; an authenticated connection in the world has no deadline");
            g.OnDisconnect(1);
            g.OnDisconnect(2);
            CollectionAssert.IsEmpty(g.Overdue());
        }

        [Test]
        public void Guard_FrameFlood_RateLimits_ThenKicks_ThenBansTheAddress()
        {
            // CHANGED ON PURPOSE. The old test expected every dropped frame to be a strike: a client that stalls and then sends all it queued in one instant would be kicked for it. Now a drop is a
            // (fractional) strike only when the drops have gone on without a pause for SustainedMs. The flooder here keeps going for seconds, and its address is PROVEN (its channel came up).
            var clock = new Clock();
            ConnectionGuard g = NewGuard(clock, o =>
            {
                o.PreLoginFrameBurst = 5; o.PreLoginFramesPerSecond = 1; o.SustainedMs = 2000; o.RateLimitedStrike = 1; o.KickScore = 4; o.BanScore = 8; o.StrikeDecayPerSecond = 0;
            });
            g.OnConnect(1, "7.7.7.7");
            g.OnProven(1);
            long start = clock.Now;
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(GuardVerdict.Allow, g.OnFrame(1));
            for (int i = 0; i < 20; i++)
                Assert.AreNotEqual(GuardVerdict.Kick, g.OnFrame(1), "an instant burst is dropped, never punished");
            long kickedAt = -1, bannedAt = -1;
            for (long t = 100; t <= 8000 && bannedAt < 0; t += 100)
            {
                clock.Now = start + t;
                GuardVerdict v = g.OnFrame(1); // a frame every 100 ms: ten times what the bucket refills
                if (t < 2000)
                    Assert.That(v == GuardVerdict.Allow || v == GuardVerdict.RateLimited, "no strike before two seconds of flooding (t=" + t + ")");
                if (v == GuardVerdict.Kick && kickedAt < 0)
                    kickedAt = t;
                if (v == GuardVerdict.Ban)
                    bannedAt = t;
            }
            Assert.Greater(kickedAt, 2000, "the kick comes after two seconds of continuous flooding");
            Assert.Greater(bannedAt, kickedAt, "a connection that goes on after its kick crosses the ban score");
            Assert.IsTrue(g.Bans.IsBanned("7.7.7.7", out _), "the connection is proven and not logged in: its address is banned");
            Assert.AreEqual(GuardVerdict.RejectBanned, g.OnConnect(2, "7.7.7.7"));
        }

        [Test]
        public void Guard_StrikesDecay_SoAnHonestSlipIsForgotten()
        {
            var clock = new Clock();
            ConnectionGuard g = NewGuard(clock, o => { o.KickScore = 3; o.StrikeDecayPerSecond = 1; });
            g.OnConnect(1, "2.2.2.2");
            Assert.AreEqual(GuardVerdict.Allow, g.Strike(1, "bad id", 2));
            clock.Now += 3000;
            Assert.AreEqual(GuardVerdict.Allow, g.Strike(1, "bad id", 2), "the first strike has decayed");
            Assert.AreEqual(GuardVerdict.Kick, g.Strike(1, "bad id", 2));
            Assert.AreEqual(GuardVerdict.UnknownConnection, g.Strike(404, "x"));
        }

        [Test]
        public void Guard_DisconnectingTwice_DoesNotCorruptTheCounts()
        {
            var clock = new Clock();
            ConnectionGuard g = NewGuard(clock);
            g.OnConnect(1, "3.3.3.3");
            g.OnDisconnect(1);
            g.OnDisconnect(1);
            g.OnDisconnect(2);
            Assert.AreEqual(0, g.Connections);
            Assert.AreEqual(0, g.PreAuthConnections);
            g.OnAuthenticated(1);
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "3.3.3.3"));
            Assert.AreEqual(GuardVerdict.Allow, g.OnConnect(1, "3.3.3.3"), "the same connection twice is still one");
            Assert.AreEqual(1, g.Connections);
        }

        // ================================================================== hashing gate
        [Test]
        public void HashingGate_NeverRunsMoreThanTheLimit_AndRefusesWhenTheQueueIsFull()
        {
            var gate = new HashingGate(2, 3);
            int running = 0, peak = 0, completed = 0, refused = 0;
            var release = new ManualResetEventSlim(false);
            var threads = new List<Thread>();
            for (int i = 0; i < 12; i++)
            {
                // dedicated threads: pool threads that block would keep the other callers from even starting
                var th = new Thread(() =>
                {
                    bool ok = gate.TryRun(() =>
                    {
                        int now = Interlocked.Increment(ref running);
                        int p;
                        while (now > (p = Volatile.Read(ref peak)) && Interlocked.CompareExchange(ref peak, now, p) != p) { }
                        release.Wait(3000);
                        Interlocked.Decrement(ref running);
                        return 1;
                    }, out int _);
                    if (ok)
                        Interlocked.Increment(ref completed);
                    else
                        Interlocked.Increment(ref refused);
                }) { IsBackground = true };
                threads.Add(th);
                th.Start();
            }
            Thread.Sleep(500);
            Assert.AreEqual(7, Volatile.Read(ref refused), "two run, three wait, the other seven are refused at once");
            release.Set();
            foreach (Thread th in threads)
                Assert.IsTrue(th.Join(10_000));
            Assert.LessOrEqual(peak, 2, "never more than two at once");
            Assert.AreEqual(12, completed + refused);
            Assert.GreaterOrEqual(refused, 12 - 2 - 3, "only two run and three wait: the rest are refused at once");
            Assert.AreEqual(refused, gate.Rejected);
            Assert.AreEqual(0, gate.Waiting);
            Assert.IsTrue(gate.TryRun(() => 5, out int result));
            Assert.AreEqual(5, result);
        }

        [Test]
        public void HashingGate_ASlotIsReleasedWhenTheWorkThrows()
        {
            var gate = new HashingGate(1, 0);
            Assert.Throws<InvalidOperationException>(() => gate.TryRun<int>(() => throw new InvalidOperationException("boom"), out _));
            Assert.IsTrue(gate.TryRun(() => 1, out int r));
            Assert.AreEqual(1, r);
        }

        // ================================================================== validators
        private enum Color { Red = 1, Green = 2 }

        [Test]
        public void Validate_Numbers()
        {
            Assert.IsTrue(Validate.Finite(1f));
            Assert.IsFalse(Validate.Finite(float.NaN));
            Assert.IsFalse(Validate.Finite(float.PositiveInfinity));
            Assert.IsFalse(Validate.Finite(1f, float.NegativeInfinity, 2f));
            Assert.IsFalse(Validate.Finite(double.NaN));
            Assert.IsTrue(Validate.InRange(5f, 0f, 5f));
            Assert.IsFalse(Validate.InRange(5.0001f, 0f, 5f));
            Assert.IsFalse(Validate.InRange(float.NaN, float.MinValue, float.MaxValue), "NaN is in no range");
            Assert.IsTrue(Validate.InRange(3, 1, 3));
            Assert.IsFalse(Validate.InRange(0, 1, 3));
            Assert.IsTrue(Validate.Within(-9f, 10f));
            Assert.IsFalse(Validate.Within(11f, 10f));
            Assert.IsTrue(Validate.Within(1f, 2f, 3f, 5000f));
            Assert.IsFalse(Validate.Within(1f, float.NaN, 3f, 5000f));
            Assert.IsFalse(Validate.Within(1f, 1e30f, 3f, 5000f));
            Assert.IsTrue(Validate.Count(0, 10));
            Assert.IsFalse(Validate.Count(-1, 10));
            Assert.IsFalse(Validate.Count(11, 10));
            Assert.IsTrue(Validate.Defined(Color.Green));
            Assert.IsFalse(Validate.Defined((Color)7));
        }

        [Test]
        public void Validate_IdsAndHex()
        {
            Assert.IsTrue(Validate.Id("dungeon:42"));
            Assert.IsTrue(Validate.Id("a-b_c.d"));
            Assert.IsFalse(Validate.Id(""));
            Assert.IsFalse(Validate.Id(null));
            Assert.IsFalse(Validate.Id("has space"));
            Assert.IsFalse(Validate.Id("semi;colon"));
            Assert.IsFalse(Validate.Id("../etc"[0] + "/"));
            Assert.IsFalse(Validate.Id(new string('a', 65)));
            Assert.IsTrue(Validate.Id(new string('a', 64)));
            Assert.IsFalse(Validate.Id("üñí"), "ASCII only");
            Assert.IsTrue(Validate.HexString("00ffAB", 6));
            Assert.IsFalse(Validate.HexString("00ffAB", 5));
            Assert.IsFalse(Validate.HexString("00ffAG", 6));
            Assert.IsFalse(Validate.HexString(null, 0));
        }

        [Test]
        public void Validate_Text_RefusesSpoofingAndInvisibleCharacters()
        {
            Assert.IsTrue(Validate.Text("Hello, wörld! € \U0001F600", 1, 40));
            Assert.IsFalse(Validate.Text("", 1, 40));
            Assert.IsFalse(Validate.Text("x", 2, 40));
            Assert.IsFalse(Validate.Text(new string('x', 41), 1, 40));
            Assert.IsFalse(Validate.Text("a\u0000b", 1, 40), "NUL");
            Assert.IsFalse(Validate.Text("a\u0007b", 1, 40), "bell");
            Assert.IsFalse(Validate.Text("line\nbreak", 1, 40));
            Assert.IsTrue(Validate.Text("line\nbreak\ttab", 1, 40, allowNewlines: true));
            Assert.IsFalse(Validate.Text("evil" + (char)0x202E + "gnp.exe", 1, 40), "right-to-left override");
            Assert.IsFalse(Validate.Text("zero" + (char)0x200B + "width", 1, 40));
            Assert.IsFalse(Validate.Text("" + (char)0xFEFF + "bom", 1, 40));
            Assert.IsFalse(Validate.Text("iso" + (char)0x2066 + "late", 1, 40));
            Assert.IsFalse(Validate.Text("para" + (char)0x2029 + "graph", 1, 40));
            Assert.IsFalse(Validate.Text("lone\uD800surrogate", 1, 40));
            Assert.IsFalse(Validate.Text("lone\uDC00low", 1, 40));
            Assert.IsFalse(Validate.Text("del\u007f", 1, 40));
            Assert.IsFalse(Validate.Text(null, 0, 40));
        }

        [Test]
        public void Validate_DisplayNames()
        {
            Assert.IsTrue(Validate.DisplayName("Zoë O'Neil-Smith", 2, 20));
            Assert.IsFalse(Validate.DisplayName(" Leading", 2, 20));
            Assert.IsFalse(Validate.DisplayName("Trailing ", 2, 20));
            Assert.IsFalse(Validate.DisplayName("Two  Spaces", 2, 20));
            Assert.IsFalse(Validate.DisplayName("<b>bold</b>", 2, 20));
            Assert.IsFalse(Validate.DisplayName("A", 2, 20));
            Assert.IsFalse(Validate.DisplayName("Name" + (char)0x202E, 2, 20));
        }
    }
}
#endif
