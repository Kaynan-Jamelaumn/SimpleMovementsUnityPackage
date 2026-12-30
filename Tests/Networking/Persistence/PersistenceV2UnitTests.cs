#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using GameNet.Persistence;
using NUnit.Framework;

namespace GameNet.Tests
{
    // The pure rules of the schema 2 storage layer, tested without any database: name keys, the redirect secret, the history codec, device tokens, host incarnations, the section policy, the
    // integrity checker, and the shape of the interfaces. Plain C#.

    /// <summary>The uniqueness key of a character name, and the plan that recomputes keys for a whole table.</summary>
    public class StorageNameKeyTests
    {
        private static string K(string s) => NameKeys.InterimSkeleton(s);

        private static string Show(string s) => string.Concat(s.Select(c => c < 127 && c > 31 ? c.ToString() : "\\u" + ((int)c).ToString("x4")));

        [Test]
        public void LookAlikeNames_ShareOneKey()
        {
            Assert.AreEqual("maria", K("Maria"));
            foreach (string s in new[]
            {
                "MARIA", "maria", "Mаria" /* Cyrillic a */, "Mária", "Māria", "MÀRIA", "  Maria  ", "Marіa" /* Cyrillic i */, "Ｍａria" /* full-width */, "Mαria" /* Greek alpha */,
            })
                Assert.AreEqual("maria", K(s), Show(s));
            Assert.AreEqual("bill", K("Bill"));
            Assert.AreEqual("bill", K("Bi1l"), "a digit one looks like an l");
            Assert.AreEqual("bill", K("BI1L"));
            Assert.AreEqual("ross", K("R0ss"), "a zero looks like an o");
            Assert.AreEqual("ross", K("Rоss"));
            Assert.AreEqual("strasse", K("Straße"));
            Assert.AreEqual("aether", K("Æther"));
            Assert.AreEqual("zoe q", K(" Zoë   Q "), "accents go, runs of spaces collapse");
        }

        [Test]
        public void CaseIsFolded_BeforeAnyLookAlikeRule()
        {
            // a regression: mapping a capital I to l before folding case made "aRIA" a different name from "Aria"
            Assert.AreEqual(K("Aria"), K("aRIA"));
            Assert.AreEqual("aria", K("ARIA"));
        }

        [Test]
        public void DifferentNames_KeepDifferentKeys()
        {
            string[] names = { "Maria", "Marla", "Mario", "Mari", "Maria Two", "MariaTwo", "Lena", "Lenn", "Ross", "Rosa", "Ilya", "Llya" };
            string[] keys = names.Select(K).ToArray();
            Assert.AreEqual(names.Length, keys.Distinct().Count(), string.Join(",", keys));
        }

        [Test]
        public void TheSkeleton_IsDeterministic_AndIdempotent_OnRandomText()
        {
            const int seed = 20250101;
            var rng = new Random(seed);
            const string alphabet = "abcXYZ019 -_.аеоіαοéüßÆŁＡ́";
            for (int i = 0; i < 3000; i++)
            {
                int n = rng.Next(0, 14);
                var sb = new StringBuilder();
                for (int j = 0; j < n; j++)
                    sb.Append(alphabet[rng.Next(alphabet.Length)]);
                string s = sb.ToString();
                string k = K(s);
                Assert.AreEqual(k, K(s), "deterministic (seed " + seed + "): " + Show(s));
                Assert.AreEqual(k, K(k), "idempotent: the key of a key is itself (seed " + seed + "): " + Show(s) + " -> " + Show(k));
            }
        }

        [Test]
        public void TheDatabaseKey_IsTheSecurityV2Skeleton_AndTheInterimOneIsOnlyKeptToRecogniseOldKeys()
        {
            Assert.AreEqual(NameKeys.NameSkeletonAlgorithmId, NameKeys.AlgorithmId);
            foreach (string name in new[] { "Maria", "Bi1l", "\u041a\u0430\u0440\u0435", "K\u00e1pe", "Ross Two" })
                Assert.AreEqual(NameSkeleton.Of(name), NameKeys.ForCharacter(name), name);
            Assert.AreNotEqual(NameKeys.InterimAlgorithmId, NameKeys.AlgorithmId);
            Assert.AreNotEqual(NameKeys.ForCharacter("Ross Two"), NameKeys.InterimSkeleton("Ross Two"), "the two functions differ (the interim keeps a space): the re-key step has real work to do");
        }

        [Test]
        public void Use_SwitchesTheFunctionAndItsIdTogether_AndNullRestoresTheDefault()
        {
            string id = NameKeys.AlgorithmId;
            Func<string, string> f = NameKeys.Skeleton;
            try
            {
                NameKeys.Use("test-9", n => "k:" + n);
                Assert.AreEqual("test-9", NameKeys.AlgorithmId);
                Assert.AreEqual("k:abc", NameKeys.ForCharacter("abc"));
                NameKeys.Use(null, null);
                Assert.AreEqual(NameKeys.NameSkeletonAlgorithmId, NameKeys.AlgorithmId);
                Assert.AreEqual(NameSkeleton.Of("abc"), NameKeys.ForCharacter("abc"));
            }
            finally
            {
                NameKeys.AlgorithmId = id;
                NameKeys.Skeleton = f;
            }
        }

        [Test]
        public void ABlankName_HasNoKey()
        {
            foreach (string s in new[] { null, "", "   ", "\t\n" })
            {
                Assert.AreEqual("", NameKeys.ForCharacter(s));
                Assert.AreEqual("", K(s));
            }
        }

        [Test]
        public void TheSkeleton_NeverThrows_OnOddText()
        {
            string[] odd = { "\uD800", "\uDC00x", "a😀b", new string('x', 200_000), "\u0000\u0001", "￿", new string('́', 1000), "‮txet", "ﬁsh" /* a ligature */ };
            foreach (string s in odd)
            {
                Assert.DoesNotThrow(() => NameKeys.ForCharacter(s), Show(s.Length > 40 ? s.Substring(0, 40) : s));
                Assert.DoesNotThrow(() => K(s));
            }
        }

        [Test]
        public void AFailingKeyFunction_FallsBackToTheStage1Key_AndNeverThrows()
        {
            Func<string, string> original = NameKeys.Skeleton;
            try
            {
                NameKeys.Skeleton = n => throw new InvalidOperationException("a broken skeleton");
                Assert.AreEqual(NameRules.Key("Maria"), NameKeys.ForCharacter("Maria"));
                NameKeys.Skeleton = null;
                Assert.AreEqual(NameSkeleton.Of("MARIA"), NameKeys.ForCharacter("MARIA"), "no function set: the Security skeleton");
            }
            finally
            {
                NameKeys.Skeleton = original;
            }
        }

        private static NameKeyPlanner.Entry E(string id, string name, long created, string oldKey = null, bool deleted = false)
            => new NameKeyPlanner.Entry { Id = id, Name = name, CreatedMs = created, OldKey = oldKey ?? NameRules.Key(name), Deleted = deleted };

        [Test]
        public void ThePlanner_TheFirstCreatedKeepsTheSkeleton_TheLaterOneIsReported_NothingIsLost()
        {
            string cyrillic = "Mаria";
            NameKeyPlanner.Plan plan = NameKeyPlanner.Make(new[] { E("b", cyrillic, 200), E("a", "Maria", 100), E("c", "Lena", 300) }, NameKeys.InterimSkeleton);
            Assert.AreEqual(3, plan.NewKeys.Count, "every character gets a key");
            Assert.AreEqual("maria", plan.NewKeys["a"]);
            Assert.AreEqual("lena", plan.NewKeys["c"]);
            Assert.AreEqual(NameRules.Key(cyrillic), plan.NewKeys["b"], "the later one keeps the key it had: it is still playable, and reported");
            Assert.AreEqual(1, plan.Collisions.Count);
            NameCollision col = plan.Collisions[0];
            Assert.AreEqual("b", col.CharacterId);
            Assert.AreEqual("a", col.WinnerId);
            Assert.AreEqual("Maria", col.WinnerName);
            Assert.AreEqual("maria", col.SkeletonKey);
            Assert.AreEqual(NameRules.Key(cyrillic), col.KeptKey);
        }

        [Test]
        public void ThePlanner_ALoserWhoseOldKeyIsTaken_GetsAQuarantineKey()
        {
            // the loser's old key is exactly the winner's new key: it cannot keep it
            NameKeyPlanner.Plan plan = NameKeyPlanner.Make(new[] { E("a", "Maria", 100), E("b", "MARIA", 200, "maria") }, NameKeys.InterimSkeleton);
            Assert.AreEqual("maria", plan.NewKeys["a"]);
            Assert.AreEqual("~b", plan.NewKeys["b"]);
            Assert.AreEqual("~b", plan.Collisions.Single().KeptKey);
        }

        [Test]
        public void ThePlanner_ADeletedCharactersNameIsFree()
        {
            NameKeyPlanner.Plan plan = NameKeyPlanner.Make(new[] { E("d", "Maria", 50, deleted: true), E("a", "MARIA", 100) }, NameKeys.InterimSkeleton);
            Assert.AreEqual(0, plan.Collisions.Count);
            Assert.AreEqual("maria", plan.NewKeys["d"], "a deleted character is not unique-checked");
            Assert.AreEqual("maria", plan.NewKeys["a"]);
        }

        [Test]
        public void ThePlanner_TiesInCreationTime_GoToTheSmallerId()
        {
            NameKeyPlanner.Plan plan = NameKeyPlanner.Make(new[] { E("z", "Maria", 100), E("m", "MARIA", 100), E("q", "maria", 100) }, NameKeys.InterimSkeleton);
            Assert.AreEqual("maria", plan.NewKeys["m"]);
            Assert.AreEqual(2, plan.Collisions.Count);
            CollectionAssert.AreEqual(new[] { "q", "z" }, plan.Collisions.Select(c => c.CharacterId).ToArray());
            Assert.IsTrue(plan.Collisions.All(c => c.WinnerId == "m"));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void ThePlan_DoesNotDependOnTheOrderTheRowsComeIn_AndNoTwoLiveCharactersShareAKey(int seed)
        {
            var rng = new Random(seed);
            string[] bases = { "Maria", "MARIA", "Mаria", "Mariа", "Bill", "Bi1l", "Lena", "Léna", "Zoë", "Zoe", "Ross", "R0ss", "Rоss" };
            var entries = new List<NameKeyPlanner.Entry>();
            for (int i = 0; i < 60; i++)
                entries.Add(E("id" + i.ToString("D3"), bases[rng.Next(bases.Length)], rng.Next(0, 10), null, rng.Next(5) == 0));
            NameKeyPlanner.Plan first = NameKeyPlanner.Make(entries, NameKeys.InterimSkeleton);
            for (int round = 0; round < 25; round++)
            {
                List<NameKeyPlanner.Entry> shuffled = entries.OrderBy(_ => rng.Next()).ToList();
                NameKeyPlanner.Plan again = NameKeyPlanner.Make(shuffled, NameKeys.InterimSkeleton);
                CollectionAssert.AreEquivalent(first.NewKeys, again.NewKeys, "seed " + seed + " round " + round);
                CollectionAssert.AreEqual(first.Collisions.Select(c => c.CharacterId + ">" + c.WinnerId + ":" + c.KeptKey).ToArray(),
                                          again.Collisions.Select(c => c.CharacterId + ">" + c.WinnerId + ":" + c.KeptKey).ToArray(), "seed " + seed + " round " + round);
            }
            Assert.AreEqual(entries.Count, first.NewKeys.Count);
            var live = entries.Where(e => !e.Deleted).Select(e => first.NewKeys[e.Id]).ToList();
            Assert.AreEqual(live.Count, live.Distinct().Count(), "uniqueness among living characters holds whatever collided (seed " + seed + ")");
        }
    }

    /// <summary>What a hand-off's secret hash is, and how it is compared.</summary>
    public class StorageRedirectSecretTests
    {
        private static byte[] Secret(int length = 32, int start = 0) => Enumerable.Range(start, length).Select(i => (byte)i).ToArray();

        [Test]
        public void TheHash_IsSha256OfLabelIdAndSecret_AKnownAnswer()
        {
            const string id = "00112233445566778899aabbccddeeff";
            string hash = RedirectSecret.Hash(id, Secret());
            Assert.AreEqual("e4257a415ec50aa52c28e2c3f6aee54d6e49bb6cdcffc2c4b8f4941b1744df39", hash, "hub, nodes and tests must always agree: this is the wire's definition");
            byte[] data = Encoding.ASCII.GetBytes("SMS1|redirect|").Concat(Encoding.UTF8.GetBytes(id)).Concat(Secret()).ToArray();
            using (SHA256 sha = SHA256.Create())
                Assert.AreEqual(string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2"))), hash);
            Assert.IsTrue(RedirectSecret.IsWellFormed(hash));
        }

        [Test]
        public void TheHash_IsBoundToTheTransferId_AndToEveryByteOfTheSecret()
        {
            string id1 = "00112233445566778899aabbccddeeff", id2 = "ffeeddccbbaa99887766554433221100";
            Assert.AreEqual("959cf64b97d8a5298a953366cda0ad1859120ede624ccfae975e8de37a96400a", RedirectSecret.Hash(id2, Secret()));
            Assert.AreNotEqual(RedirectSecret.Hash(id1, Secret()), RedirectSecret.Hash(id2, Secret()), "the same secret under another transfer id is another hash");
            Assert.AreEqual("83d6174654615fa80af4308a0532c91da0a85c1119a3d51c5a067473c786c03b", RedirectSecret.Hash(id1, new byte[32]));
            for (int i = 0; i < 32; i++)
            {
                byte[] flipped = Secret();
                flipped[i] ^= 1;
                Assert.AreNotEqual(RedirectSecret.Hash(id1, Secret()), RedirectSecret.Hash(id1, flipped), "byte " + i);
            }
        }

        [Test]
        public void IsWellFormed_AcceptsOnly64LowerCaseHexDigits()
        {
            string ok = new string('a', 64);
            Assert.IsTrue(RedirectSecret.IsWellFormed(ok));
            Assert.IsTrue(RedirectSecret.IsWellFormed("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"));
            foreach (string bad in new[] { null, "", new string('a', 63), new string('a', 65), new string('A', 64), new string('g', 64), ok.Substring(1) + " ", " " + ok.Substring(1), ok.Substring(0, 63) + "é" })
                Assert.IsFalse(RedirectSecret.IsWellFormed(bad), bad == null ? "null" : "'" + bad + "'");
        }

        [Test]
        public void Verify_NeverMatchesAnEmptyOrMalformedHash_EvenAgainstItself()
        {
            string good = RedirectSecret.Hash("00112233445566778899aabbccddeeff", Secret());
            Assert.IsTrue(RedirectSecret.Verify(good, good));
            Assert.IsFalse(RedirectSecret.Verify("", ""), "no secret must not pass for the right secret");
            Assert.IsFalse(RedirectSecret.Verify(null, null));
            Assert.IsFalse(RedirectSecret.Verify(good, ""));
            Assert.IsFalse(RedirectSecret.Verify("", good));
            Assert.IsFalse(RedirectSecret.Verify(good, null));
            Assert.IsFalse(RedirectSecret.Verify(good, good.ToUpperInvariant()), "upper case is malformed, not 'the same'");
            Assert.IsFalse(RedirectSecret.Verify(good.ToUpperInvariant(), good.ToUpperInvariant()));
            Assert.IsFalse(RedirectSecret.Verify(good, good.Substring(0, 63)));
            for (int i = 0; i < 64; i++)
            {
                char[] c = good.ToCharArray();
                c[i] = c[i] == '0' ? '1' : '0';
                Assert.IsFalse(RedirectSecret.Verify(good, new string(c)), "digit " + i);
            }
        }

        [Test]
        public void RandomSecrets_VerifyOnlyAgainstThemselves()
        {
            const int seed = 4242;
            var rng = new Random(seed);
            for (int i = 0; i < 200; i++)
            {
                var a = new byte[32];
                var b = new byte[32];
                rng.NextBytes(a);
                rng.NextBytes(b);
                string id = Guid.NewGuid().ToString("N");
                Assert.IsTrue(RedirectSecret.Verify(RedirectSecret.Hash(id, a), RedirectSecret.Hash(id, a)), "seed " + seed);
                Assert.IsFalse(RedirectSecret.Verify(RedirectSecret.Hash(id, a), RedirectSecret.Hash(id, b)), "seed " + seed);
            }
        }

        [Test]
        public void Hash_RefusesMissingArguments_AndTheProtectionCarriesNoNulls()
        {
            Assert.Throws<ArgumentNullException>(() => RedirectSecret.Hash(null, new byte[1]));
            Assert.Throws<ArgumentNullException>(() => RedirectSecret.Hash("id", null));
            var p = new TransferProtection(null, null);
            Assert.AreEqual("", p.TransferId);
            Assert.AreEqual("", p.SecretHash);
        }
    }

    /// <summary>How a character's sections are packed into one history row, and that a hostile row is never followed.</summary>
    public class StorageHistoryCodecTests
    {
        private static byte[] Gz(Action<BinaryWriter> write)
        {
            var raw = new MemoryStream();
            using (var w = new BinaryWriter(raw, new UTF8Encoding(false), true))
                write(w);
            var packed = new MemoryStream();
            using (var gz = new GZipStream(packed, CompressionLevel.Fastest, true))
            {
                byte[] bytes = raw.ToArray();
                gz.Write(bytes, 0, bytes.Length);
            }
            return packed.ToArray();
        }

        private static void Header(BinaryWriter w, int count, byte magic = 0x48, byte version = 1)
        {
            w.Write(magic);
            w.Write(version);
            w.Write(count);
        }

        private static Dictionary<string, string> Decode(byte[] packed)
        {
            Assert.IsTrue(HistoryCodec.TryDecode(packed, out Dictionary<string, string> sections, out string error), error);
            return sections;
        }

        private static string Refused(byte[] packed)
        {
            Assert.IsFalse(HistoryCodec.TryDecode(packed, out Dictionary<string, string> sections, out string error));
            Assert.IsNull(sections);
            Assert.IsNotEmpty(error);
            return error;
        }

        [Test]
        public void ASetOfSections_RoundTrips_IncludingUnicodeAndEmptyText()
        {
            var sections = new Dictionary<string, string>
            {
                ["inventory"] = "{\"items\":[1,2,3],\"name\":\"Zøe €\"}", ["card"] = "", ["wallet"] = new string('x', 100_000), ["knowledge.map"] = "你好",
            };
            Dictionary<string, string> back = Decode(HistoryCodec.Encode(sections));
            CollectionAssert.AreEquivalent(sections, back);
        }

        [Test]
        public void TheSameState_AlwaysPacksToTheSameBytes_WhateverTheOrder()
        {
            var a = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("b", "2"), new KeyValuePair<string, string>("a", "1"), new KeyValuePair<string, string>("c", "3") };
            var b = a.AsEnumerable().Reverse().ToList();
            CollectionAssert.AreEqual(HistoryCodec.Encode(a), HistoryCodec.Encode(b));
        }

        [Test]
        public void ADeletedSection_IsNotStored()
        {
            Dictionary<string, string> back = Decode(HistoryCodec.Encode(new[] { new KeyValuePair<string, string>("gone", null), new KeyValuePair<string, string>("kept", "x") }));
            CollectionAssert.AreEquivalent(new Dictionary<string, string> { ["kept"] = "x" }, back);
            Assert.AreEqual(0, Decode(HistoryCodec.Encode(null)).Count);
            Assert.AreEqual(0, Decode(HistoryCodec.Encode(new Dictionary<string, string>())).Count);
        }

        [Test]
        public void RepetitiveSections_AreStoredCompressed()
        {
            byte[] packed = HistoryCodec.Encode(new Dictionary<string, string> { ["inventory"] = string.Concat(Enumerable.Repeat("{\"id\":\"iron_sword\",\"n\":1},", 5000)) });
            Assert.Less(packed.Length, 5000 * 27 / 20, "a 135 KB inventory of repeating items is a few KB in the history");
        }

        [Test]
        public void Garbage_IsRefused_NotThrown()
        {
            Refused(null);
            Refused(new byte[0]);
            Refused(new byte[] { 1, 2, 3 });
            var rng = new Random(77);
            for (int i = 0; i < 300; i++)
            {
                var junk = new byte[rng.Next(4, 200)];
                rng.NextBytes(junk);
                Assert.DoesNotThrow(() => HistoryCodec.TryDecode(junk, out _, out _), "random bytes " + i);
            }
            Refused(Encoding.UTF8.GetBytes("this is not gzip at all"));
        }

        [Test]
        public void AWrongMagicOrVersion_IsRefused()
        {
            StringAssert.Contains("unknown format", Refused(Gz(w => Header(w, 0, magic: 0x47))));
            StringAssert.Contains("unknown format", Refused(Gz(w => Header(w, 0, version: 2))));
        }

        [Test]
        public void ARowThatExpandsWithoutLimit_IsRefused_NotFollowed()
        {
            // a ZIP-bomb shape: a few KB on disk, tens of MB when expanded
            byte[] bomb = Gz(w =>
            {
                Header(w, 1);
                w.Write("a");
                w.Write(new string('x', 12 * 1024 * 1024));
            });
            Assert.Less(bomb.Length, 100 * 1024);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            StringAssert.Contains("expands beyond", Refused(bomb));
            Assert.Less(sw.ElapsedMilliseconds, 5_000);
        }

        [Test]
        public void ABadSectionCount_IsRefused()
        {
            StringAssert.Contains("claims 5000", Refused(Gz(w => Header(w, 5000))));
            StringAssert.Contains("claims -1", Refused(Gz(w => Header(w, -1))));
            // a count that promises more than the row holds
            Refused(Gz(w => { Header(w, 3); w.Write("a"); w.Write("x"); }));
        }

        [Test]
        public void BadOrRepeatedSectionNames_AreRefused()
        {
            StringAssert.Contains("bad or repeated", Refused(Gz(w => { Header(w, 2); w.Write("a"); w.Write("1"); w.Write("a"); w.Write("2"); })));
            StringAssert.Contains("bad or repeated", Refused(Gz(w => { Header(w, 1); w.Write("Bad Name"); w.Write("1"); })));
            StringAssert.Contains("bad or repeated", Refused(Gz(w => { Header(w, 1); w.Write(""); w.Write("1"); })));
        }

        [Test]
        public void TrailingBytes_AreRefused()
        {
            StringAssert.Contains("trailing", Refused(Gz(w => { Header(w, 1); w.Write("a"); w.Write("1"); w.Write((byte)7); })));
        }

        [Test]
        public void ATruncatedOrCorruptedRow_IsRefused_OrDecodesToExactlyWhatWasStored_NeverToSomethingElse()
        {
            var original = new Dictionary<string, string> { ["inventory"] = string.Concat(Enumerable.Repeat("abc123", 400)), ["card"] = "x" };
            byte[] good = HistoryCodec.Encode(original);
            int refused = 0, total = 0;
            for (int cut = 0; cut < good.Length; cut++)
            {
                var part = new byte[cut];
                Buffer.BlockCopy(good, 0, part, 0, cut);
                total++;
                Dictionary<string, string> sections = null;
                Assert.DoesNotThrow(() =>
                {
                    if (!HistoryCodec.TryDecode(part, out sections, out _))
                        sections = null;
                }, "cut at " + cut);
                if (sections == null)
                    refused++;
                else
                    CollectionAssert.AreEquivalent(original, sections, "a row cut at " + cut + " of " + good.Length + " decoded as something else (only the gzip footer may be missing)");
            }
            for (int i = 0; i < good.Length; i++)
            {
                byte[] bad = (byte[])good.Clone();
                bad[i] ^= 0xFF;
                total++;
                Dictionary<string, string> sections = null;
                Assert.DoesNotThrow(() =>
                {
                    if (!HistoryCodec.TryDecode(bad, out sections, out _))
                        sections = null;
                }, "flip at " + i);
                if (sections == null)
                    refused++;
                else
                    CollectionAssert.AreEquivalent(original, sections, "a row with byte " + i + " flipped decoded as something else (only bytes the format ignores may change)");
            }
            Assert.Greater(refused, total * 9 / 10, "nearly every damage is refused (" + refused + " of " + total + "); the rest are changes the format ignores");
        }
    }

    /// <summary>Device (resume) tokens: what is accepted, who is evicted, what a presentation does.</summary>
    public class StorageDeviceRulesTests
    {
        private static readonly string H1 = new string('1', 64), H2 = new string('2', 64), H3 = new string('3', 64), H4 = new string('4', 64);
        private const long Ttl = 1_000_000;

        private static AccountRecord Account(long gen = 1) => new AccountRecord { Id = "acct", SessionGen = gen };

        private static DeviceRow Row(string hash, long expires, long lastUsed, long gen = 1, string prev = "", long rotated = 0)
            => new DeviceRow { TokenHash = hash, PrevHash = prev, AccountId = "acct", CreatedMs = 0, ExpiresMs = expires, LastUsedMs = lastUsed, RotatedMs = rotated, SessionGen = gen };

        [Test]
        public void OnlyTheHashOfATokenIsAccepted()
        {
            Assert.IsTrue(DeviceRules.IsValidHash(H1));
            Assert.IsFalse(DeviceRules.IsValidHash("a-token-itself"));
            Assert.IsFalse(DeviceRules.IsValidHash(new string('a', 64).ToUpperInvariant()), "upper-case hex is not the canonical form");
            Assert.IsTrue(DeviceRules.IsValidHash(new string('a', 64)));
            Assert.AreEqual(DbStatus.Ok, DeviceRules.CheckIssue("acct", H1, 1, out _));
            Assert.AreEqual(DbStatus.NotFound, DeviceRules.CheckIssue("", H1, 1, out _));
            Assert.AreEqual(DbStatus.Invalid, DeviceRules.CheckIssue("acct", "raw-token", 1, out string why));
            StringAssert.Contains("SHA-256", why);
            Assert.AreEqual(DbStatus.Invalid, DeviceRules.CheckIssue("acct", H1, 0, out _));
            Assert.AreEqual(DbStatus.Invalid, DeviceRules.CheckIssue("acct", H1, -5, out _));
        }

        [Test]
        public void TheHandle_IsATwelveDigitPrefix_NeverTheWholeHash()
        {
            Assert.AreEqual(12, DeviceRules.Handle(H1).Length);
            Assert.AreEqual("", DeviceRules.Handle(null));
            Assert.AreEqual("abc", DeviceRules.Handle("abc"));
            DeviceTokenInfo info = DeviceRules.ToInfo(Row(H1, 10, 5));
            Assert.AreEqual(DeviceRules.Handle(H1), info.Id);
            Assert.AreNotEqual(H1, info.Id);
        }

        [Test]
        public void Eviction_TheExpiredGoFirst_ThenTheLeastRecentlyUsed_AndTheNewTokenTakesAPlace()
        {
            var rows = new List<DeviceRow> { Row("a", 5000, 100), Row("b", 5000, 300), Row("c", 5000, 200), Row("d", 5000, 400), Row("e", 5000, 500) };
            CollectionAssert.AreEqual(new[] { "a" }, DeviceRules.PickEvictions(rows, 5, 1000), "five held, five allowed: the oldest goes to make room for the new one");
            CollectionAssert.AreEqual(new[] { "a", "c" }, DeviceRules.PickEvictions(rows, 4, 1000));
            Assert.AreEqual(0, DeviceRules.PickEvictions(rows.GetRange(0, 4), 5, 1000).Count, "room: nobody goes");
            // a token that ran out goes before a better-used one that is still valid
            var mixed = new List<DeviceRow> { Row("live-old", 5000, 100), Row("dead-new", 500, 900), Row("live-new", 5000, 800) };
            CollectionAssert.AreEqual(new[] { "dead-new" }, DeviceRules.PickEvictions(mixed, 3, 1000));
            Assert.AreEqual(0, DeviceRules.PickEvictions(rows, 0, 1000).Count, "a limit of zero evicts nothing (the issue itself is refused elsewhere)");
        }

        [Test]
        public void Use_AnUnknownToken_IsNotFound()
        {
            DeviceTokenUse u = DeviceRules.Use(null, false, Account(), 10, Ttl, H2, 0, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.NotFound, u.Status);
            Assert.IsNull(updated);
            Assert.IsFalse(revoke);
        }

        [Test]
        public void Use_ASlidingExpiry_WithoutRotation()
        {
            DeviceTokenUse u = DeviceRules.Use(Row(H1, 5000, 100), false, Account(), 2000, Ttl, null, 0, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.Ok, u.Status);
            Assert.IsFalse(revoke);
            Assert.AreEqual(2000 + Ttl, updated.ExpiresMs);
            Assert.AreEqual(2000, updated.LastUsedMs);
            Assert.AreEqual(H1, updated.TokenHash, "no new hash given: the token stays");
            Assert.AreEqual("", updated.PrevHash);
        }

        [Test]
        public void Use_RotateOnUse_KeepsThePreviousHashAndStampsTheRotation()
        {
            DeviceTokenUse u = DeviceRules.Use(Row(H1, 5000, 100), false, Account(), 2000, Ttl, H2, 0, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.Ok, u.Status);
            Assert.AreEqual(H2, updated.TokenHash);
            Assert.AreEqual(H1, updated.PrevHash);
            Assert.AreEqual(2000, updated.RotatedMs);
            Assert.AreEqual(DeviceRules.Handle(H2), u.Token.Id);
            Assert.IsFalse(revoke);
        }

        [Test]
        public void Use_ARotatedAwayTokenWithinTheGrace_IsHonouredOnce_BeyondItIsAReplay()
        {
            DeviceRow rotated = Row(H2, 9_000_000, 2000, prev: H1, rotated: 2000);
            DeviceTokenUse lost = DeviceRules.Use(rotated, true, Account(), 2000 + 5_000, Ttl, H3, 10_000, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.Ok, lost.Status, "the answer that carried the new token may have been lost");
            Assert.AreEqual(H3, updated.TokenHash, "the token whose delivery failed is replaced by the new one");
            Assert.AreEqual(H1, updated.PrevHash, "the previous hash and the grace clock stay");
            Assert.AreEqual(2000, updated.RotatedMs);
            Assert.IsFalse(revoke);

            DeviceTokenUse replay = DeviceRules.Use(rotated, true, Account(), 2000 + 10_001, Ttl, H3, 10_000, out updated, out revoke);
            Assert.AreEqual(DbStatus.Conflict, replay.Status);
            Assert.IsTrue(replay.Replayed, "somebody holds a copy of a token that was already replaced");
            Assert.IsTrue(revoke, "the device's token is revoked");
            Assert.AreEqual("acct", replay.AccountId, "so the caller can alarm and ask for the password");
            Assert.IsNull(updated);

            DeviceTokenUse noGrace = DeviceRules.Use(rotated, true, Account(), 2001, Ttl, H3, 0, out _, out revoke);
            Assert.AreEqual(DbStatus.Conflict, noGrace.Status, "a grace of zero forgives nothing");
            Assert.IsTrue(revoke);
        }

        [Test]
        public void Use_ATokenOfAnEarlierSessionGeneration_IsRevoked()
        {
            DeviceTokenUse u = DeviceRules.Use(Row(H1, 9_000_000, 100, gen: 1), false, Account(gen: 2), 2000, Ttl, H2, 0, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.NotFound, u.Status);
            Assert.IsTrue(revoke);
            Assert.IsNull(updated);
            StringAssert.Contains("revoked", u.Message);
            DeviceTokenUse noAccount = DeviceRules.Use(Row(H1, 9_000_000, 100), false, null, 2000, Ttl, H2, 0, out _, out revoke);
            Assert.AreEqual(DbStatus.NotFound, noAccount.Status);
            Assert.IsTrue(revoke);
        }

        [Test]
        public void Use_ABannedAccount_IsTurnedAway_WithoutRevoking_UntilTheBanEnds()
        {
            AccountRecord banned = Account();
            banned.Banned = true;
            banned.BannedUntilMs = 5_000;
            DeviceTokenUse u = DeviceRules.Use(Row(H1, 9_000_000, 100), false, banned, 2000, Ttl, H2, 0, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.Banned, u.Status);
            Assert.IsFalse(revoke);
            Assert.IsNull(updated);
            Assert.AreEqual(DbStatus.Ok, DeviceRules.Use(Row(H1, 9_000_000, 100), false, banned, 5_000, Ttl, H2, 0, out _, out _).Status, "a temporary ban that has run out is not a ban");
        }

        [Test]
        public void Use_ATokenThatRanOut_IsRevoked()
        {
            DeviceTokenUse u = DeviceRules.Use(Row(H1, 1000, 100), false, Account(), 1000, Ttl, null, 0, out _, out bool revoke);
            Assert.AreEqual(DbStatus.NotFound, u.Status);
            Assert.IsTrue(revoke);
            Assert.AreEqual(DbStatus.Ok, DeviceRules.Use(Row(H1, 1001, 100), false, Account(), 1000, Ttl, null, 0, out _, out _).Status, "one millisecond left is a valid token");
        }

        [Test]
        public void Use_AMalformedNewHash_IsInvalid_AndChangesNothing()
        {
            DeviceTokenUse u = DeviceRules.Use(Row(H1, 9_000_000, 100), false, Account(), 2000, Ttl, "not-a-hash", 0, out DeviceRow updated, out bool revoke);
            Assert.AreEqual(DbStatus.Invalid, u.Status);
            Assert.IsNull(updated);
            Assert.IsFalse(revoke);
        }
    }

    /// <summary>Host incarnations: who may hold a generation.</summary>
    public class StorageHostRulesTests
    {
        private static HostInfo Host(string id, long generation, string incarnation) => new HostInfo { ServerId = id, Generation = generation, Incarnation = incarnation, StartedMs = 1 };

        [Test]
        public void ANewProcess_ClaimsZero_AndTakesTheNextGeneration()
        {
            Assert.AreEqual(DbStatus.Ok, HostRules.Register(null, "city-1", "inc-a", 0, 100, out HostInfo next, out bool resumed, out _));
            Assert.AreEqual(1, next.Generation);
            Assert.AreEqual("inc-a", next.Incarnation);
            Assert.AreEqual(100, next.StartedMs);
            Assert.IsFalse(resumed);
            Assert.AreEqual(DbStatus.Ok, HostRules.Register(Host("city-1", 3, "inc-a"), "city-1", "inc-b", 0, 200, out next, out resumed, out _));
            Assert.AreEqual(4, next.Generation, "a restart: every older lease is void");
            Assert.AreEqual("inc-b", next.Incarnation);
            Assert.IsFalse(resumed);
        }

        [Test]
        public void TheSameIncarnationComingBack_ResumesAndChangesNothing()
        {
            HostInfo current = Host("city-1", 3, "inc-a");
            Assert.AreEqual(DbStatus.Ok, HostRules.Register(current, "city-1", "inc-a", 3, 999, out HostInfo next, out bool resumed, out _));
            Assert.IsTrue(resumed);
            Assert.AreSame(current, next);
            Assert.AreEqual(3, next.Generation);
        }

        [Test]
        public void AStaleClaim_IsFenced()
        {
            HostInfo current = Host("city-1", 3, "inc-a");
            Assert.AreEqual(DbStatus.Fenced, HostRules.Register(current, "city-1", "inc-a", 2, 1, out HostInfo next, out _, out string why), "an older generation");
            Assert.IsNull(next);
            StringAssert.Contains("not the live incarnation", why);
            Assert.AreEqual(DbStatus.Fenced, HostRules.Register(current, "city-1", "inc-b", 3, 1, out _, out _, out _), "the right generation but another incarnation");
            Assert.AreEqual(DbStatus.Fenced, HostRules.Register(current, "city-1", "inc-a", 4, 1, out _, out _, out _), "a generation nobody was given");
            Assert.AreEqual(DbStatus.Fenced, HostRules.Register(null, "city-1", "inc-a", 5, 1, out _, out _, out why), "no such host");
            StringAssert.Contains("ever given", why);
        }

        [Test]
        public void AHostThatRegisteredTheStage1Way_CannotBeResumed()
        {
            // no incarnation was recorded: nothing to compare, so a claim cannot be proven
            Assert.AreEqual(DbStatus.Fenced, HostRules.Register(Host("city-1", 3, ""), "city-1", "inc-a", 3, 1, out _, out _, out _));
        }

        [Test]
        public void BadArguments_AreInvalid()
        {
            var cases = new List<(string server, string incarnation, long claimed)>
            {
                ("", "inc", 0), (null, "inc", 0), ("  ", "inc", 0), ("city", "", 0), ("city", null, 0), ("city", new string('i', 65), 0), (new string('c', 65), "inc", 0), ("city", "inc", -1),
            };
            foreach ((string server, string incarnation, long claimed) in cases)
                Assert.AreEqual(DbStatus.Invalid, HostRules.Register(null, server, incarnation, claimed, 1, out _, out _, out _), "'" + server + "' '" + incarnation + "' " + claimed);
        }
    }

    /// <summary>The caps of a save, in bytes.</summary>
    public class StorageSectionPolicyTests
    {
        private static SaveSet Set(params string[] pairs)
        {
            var s = new SaveSet { Nonce = "n" };
            for (int i = 0; i + 1 < pairs.Length; i += 2)
                s.Sections[pairs[i]] = pairs[i + 1];
            return s;
        }

        [Test]
        public void ANullOrEmptySave_IsAlwaysFine()
        {
            var p = SectionPolicy.CreateDefault();
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(null, out _));
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(new SaveSet(), out _));
        }

        [Test]
        public void TheCapOfASection_IsInUtf8Bytes_AtTheExactBoundary()
        {
            var p = SectionPolicy.CreateDefault();
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(Set("a", new string('x', p.MaxSectionBytes)), out _));
            Assert.AreEqual(DbStatus.TooLarge, p.CheckSet(Set("a", new string('x', p.MaxSectionBytes + 1)), out string why));
            StringAssert.Contains("too large", why);
            string twoBytes = new string('é', p.MaxSectionBytes / 2);
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(Set("a", twoBytes), out _), "exactly the cap in bytes");
            Assert.AreEqual(DbStatus.TooLarge, p.CheckSet(Set("a", twoBytes + "x"), out _), "one byte more");
            Assert.AreEqual(DbStatus.TooLarge, p.CheckSet(Set("a", new string('€', p.MaxSectionBytes / 3 + 1)), out _), "fewer characters than the cap, more bytes");
        }

        [Test]
        public void TheCapOfASave_CountsEverySectionButNotADeletion()
        {
            var p = SectionPolicy.CreateDefault();
            string chunk = new string('x', 200 * 1024);
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(Set("a", chunk, "b", chunk), out _));
            Assert.AreEqual(DbStatus.TooLarge, p.CheckSet(Set("a", chunk, "b", chunk, "c", chunk), out _));
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(Set("a", chunk, "b", chunk, "c", null), out _), "a deletion (a null value) has no size");
        }

        [Test]
        public void TheNumberOfSectionsInASave_IsCapped()
        {
            var p = SectionPolicy.CreateDefault();
            var ok = new SaveSet();
            for (int i = 0; i < p.MaxSectionsPerSave; i++)
                ok.Sections["s" + i] = "{}";
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(ok, out _));
            ok.Sections["one-more"] = "{}";
            Assert.AreEqual(DbStatus.TooLarge, p.CheckSet(ok, out string why));
            StringAssert.Contains("too many sections", why);
        }

        [Test]
        public void TheChecksRunInOrder_BadNameFirst_ThenTheAllowList_ThenSizes()
        {
            SectionPolicy p = SectionPolicy.ForGame();
            string big = new string('x', p.MaxSectionBytes + 1);
            Assert.AreEqual(DbStatus.Invalid, p.CheckSet(Set("Bad Name", big), out _), "a malformed name is Invalid, whatever else is wrong");
            Assert.AreEqual(DbStatus.PolicyViolation, p.CheckSet(Set("hax", big), out _), "a name off the list is a policy matter before it is a size matter");
            Assert.AreEqual(DbStatus.TooLarge, p.CheckSet(Set("inventory", big), out _));
            Assert.AreEqual(DbStatus.Ok, p.CheckSet(Set("inventory", "{}", "injuries", "{}", "runes", "{}"), out _));
        }

        [Test]
        public void TheGameAllowList_HasTheElevenSectionsTheGameWrites_AndCloneIsDeep()
        {
            SectionPolicy p = SectionPolicy.ForGame();
            CollectionAssert.AreEquivalent(new[] { "card", "profile", "progression", "vitals", "inventory", "wallet", "location", "knowledge", "injuries", "runes", "effects" }, p.AllowedNames);
            SectionPolicy copy = p.Clone();
            copy.AllowedNames.Add("extra");
            copy.MaxSaveBytes = 1;
            Assert.IsFalse(p.AllowedNames.Contains("extra"));
            Assert.AreNotEqual(1, p.MaxSaveBytes);
            Assert.IsNull(SectionPolicy.CreateDefault().AllowedNames, "no allow-list unless a hub asks for one");
            Assert.IsNull(SectionPolicy.CreateDefault().Clone().AllowedNames);
        }

        [Test]
        public void TheCharacterTotal_CountsBytesAndSections_ReplacingAndDeletingFreeRoom()
        {
            var p = new SectionPolicy { MaxCharacterBytes = 1000, MaxSectionsPerCharacter = 3 };
            var existing = new Dictionary<string, long> { ["a"] = 400, ["b"] = 400 };
            Assert.AreEqual(DbStatus.Ok, p.CheckCharacterTotal(Set("c", new string('x', 200)), existing, out _), "1000 bytes, three sections: exactly the caps");
            Assert.AreEqual(DbStatus.TooLarge, p.CheckCharacterTotal(Set("c", new string('x', 201)), existing, out string why), "one byte over");
            StringAssert.Contains("bytes", why);
            Assert.AreEqual(DbStatus.Ok, p.CheckCharacterTotal(Set("a", new string('x', 600)), existing, out _), "replacing a section frees what it held");
            Assert.AreEqual(DbStatus.TooLarge, p.CheckCharacterTotal(Set("a", new string('x', 601)), existing, out _));
            var three = new Dictionary<string, long> { ["a"] = 1, ["b"] = 1, ["c"] = 1 };
            Assert.AreEqual(DbStatus.TooLarge, p.CheckCharacterTotal(Set("d", "x"), three, out why), "a fourth section");
            StringAssert.Contains("sections", why);
            Assert.AreEqual(DbStatus.Ok, p.CheckCharacterTotal(Set("a", "yy"), three, out _), "replacing adds none");
            Assert.AreEqual(DbStatus.Ok, p.CheckCharacterTotal(Set("a", null, "d", "x"), three, out _), "delete one, add one");
            Assert.AreEqual(DbStatus.Ok, p.CheckCharacterTotal(Set("zzz", null), three, out _), "deleting what is not there changes nothing");
            Assert.AreEqual(DbStatus.Ok, p.CheckCharacterTotal(null, three, out _));
        }

        [Test]
        public void AnAtomicSave_MayCarryOnlySoManyCharacters()
        {
            var p = SectionPolicy.CreateDefault();
            Assert.AreEqual(DbStatus.Ok, p.CheckBatch(8, out _));
            Assert.AreEqual(DbStatus.TooLarge, p.CheckBatch(9, out string why));
            StringAssert.Contains("at most 8", why);
            Assert.AreEqual(DbStatus.Ok, p.CheckBatch(0, out _));
        }

        [Test]
        public void TheDefaults_AreTheDesignedNumbers()
        {
            Assert.AreEqual(256 * 1024, SectionPolicy.DefaultMaxSectionBytes);
            Assert.AreEqual(512 * 1024, SectionPolicy.DefaultMaxSaveBytes);
            Assert.AreEqual(2 * 1024 * 1024, SectionPolicy.DefaultMaxCharacterBytes);
            Assert.AreEqual(16, SectionPolicy.DefaultMaxSectionsPerSave);
            Assert.AreEqual(8, SectionPolicy.DefaultMaxSaveManyCharacters);
            Assert.AreEqual(SectionPolicy.DefaultMaxSectionsPerSave, CharacterRules.MaxSectionsPerSave, "the legacy constants follow the policy");
            Assert.AreEqual(SectionPolicy.DefaultMaxSectionBytes, CharacterRules.MaxSectionChars);
        }
    }

    /// <summary>The invariants of the data, as a pure function: every defect is found, a healthy database is clean.</summary>
    public class StorageIntegrityCheckerTests
    {
        private static IntegrityData Clean()
        {
            var d = new IntegrityData { SchemaVersion = SchemaVersions.Current, DbInstanceId = "inst", NameKeyAlgorithm = NameKeys.AlgorithmId };
            d.Accounts.Add(new AccountRecord { Id = "a1", Name = "alice", NameKey = "alice" });
            d.Accounts.Add(new AccountRecord { Id = "a2", Name = "bob", NameKey = "bob", Banned = true, BanId = "7F3A21", SessionGen = 2 });
            d.Characters.Add(new CharacterRecord
            {
                Id = "c1", AccountId = "a1", Name = "Aria", NameKey = "aria", Version = 3, Epoch = 2,
                Lease = new LeaseInfo { Host = new HostRef("s1", 1, "city"), Epoch = 2, State = LeaseState.Active, ExpiresMs = 100 },
            });
            d.Characters.Add(new CharacterRecord { Id = "c2", AccountId = "a1", Name = "Bryn", NameKey = "bryn", Version = 1 });
            d.Characters.Add(new CharacterRecord { Id = "c3", AccountId = "a2", Name = "Old", NameKey = "old", Version = 2, DeletedMs = 5 });
            d.CharacterIdsWithSections.Add("c1");
            d.CharacterIdsWithSections.Add("c2");
            d.SectionRows = 4;
            d.HistoryMaxVersion["c1"] = 3;
            d.HistoryRows = 2;
            d.DeviceAccountIds.Add("a1");
            d.HostGenerations["s1"] = 1;
            d.AuditRows = 7;
            d.Nodes = 1;
            return d;
        }

        private static CharacterRecord C(IntegrityData d, string id) => d.Characters.Single(c => c.Id == id);

        private static TransferInfo Transfer(TransferState state, long version) => new TransferInfo { Id = "t1", From = new HostRef("s1", 1, "city"), ToServer = "s2", State = state, Version = version };

        [Test]
        public void AHealthyDatabase_IsClean_AndTheCountsAreRight()
        {
            IntegrityReport r = IntegrityChecker.Check(Clean());
            Assert.IsTrue(r.Ok, r.ToString());
            Assert.AreEqual(2, r.Counts["accounts"]);
            Assert.AreEqual(2, r.Counts["characters"]);
            Assert.AreEqual(1, r.Counts["characters.deleted"]);
            Assert.AreEqual(4, r.Counts["sections"]);
            Assert.AreEqual(2, r.Counts["history"]);
            Assert.AreEqual(1, r.Counts["devices"]);
            Assert.AreEqual(7, r.Counts["audit"]);
            Assert.AreEqual(1, r.Counts["hosts"]);
            Assert.AreEqual(1, r.Counts["nodes"]);
            Assert.AreEqual(0, r.Counts["runs"]);
        }

        [Test]
        public void ATransferInProgress_IsHealthyWhenItsPartsAgree()
        {
            IntegrityData d = Clean();
            CharacterRecord c = C(d, "c1");
            c.Lease.State = LeaseState.InTransit;
            c.Transfer = Transfer(TransferState.Redeemed, c.Version);
            c.LastTransfer = Transfer(TransferState.Accepted, 1);
            Assert.IsTrue(IntegrityChecker.Check(d).Ok);
        }

        private static void Finds(Action<IntegrityData> damage, string what)
        {
            IntegrityData d = Clean();
            damage(d);
            IntegrityReport r = IntegrityChecker.Check(d);
            Assert.IsFalse(r.Ok, "damage '" + what + "' was not found");
            Assert.IsTrue(r.Issues.Any(i => i.IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0), "wanted a finding about '" + what + "': " + r);
        }

        [Test]
        public void EveryKindOfDamage_IsFound()
        {
            Finds(d => d.SchemaVersion = 1, "schema version");
            Finds(d => d.DbInstanceId = "", "instance id");
            Finds(d => d.NameKeyAlgorithm = "some-other-algorithm", "name keys were made by");
            Finds(d => d.Accounts.Add(new AccountRecord { Id = "a1", Name = "dup", NameKey = "dup" }), "appears twice");
            Finds(d => d.Accounts.Add(new AccountRecord { Id = "a9", Name = "ALICE", NameKey = "alice" }), "not unique");
            Finds(d => d.Accounts[0].Banned = true, "no ban id");
            Finds(d => d.Accounts[0].SessionGen = 0, "session generation");
            Finds(d => C(d, "c2").AccountId = "nobody", "does not exist");
            Finds(d => C(d, "c2").Version = 0, "has version 0");
            Finds(d => C(d, "c2").NameKey = "aria", "share the name key");
            Finds(d => C(d, "c3").Lease = new LeaseInfo { Host = new HostRef("s1", 1, "city"), Epoch = 0, State = LeaseState.Active }, "deleted character");
            Finds(d => C(d, "c1").Lease.Host = null, "without a host");
            Finds(d => C(d, "c1").Lease.Host = new HostRef("s1", 5, "city"), "only ever reached");
            Finds(d => C(d, "c1").Lease.Epoch = 9, "differs from its epoch");
            Finds(d => C(d, "c1").Lease.State = LeaseState.InTransit, "has no transfer");
            Finds(d => C(d, "c1").Transfer = Transfer(TransferState.Begun, 3), "transfer pending");
            Finds(d => C(d, "c2").Transfer = Transfer(TransferState.Begun, 1), "no lease");
            Finds(d =>
            {
                C(d, "c1").Lease.State = LeaseState.InTransit;
                C(d, "c1").Transfer = Transfer(TransferState.Accepted, 3);
            }, "in state Accepted");
            Finds(d =>
            {
                C(d, "c1").Lease.State = LeaseState.InTransit;
                C(d, "c1").Transfer = Transfer(TransferState.Begun, 2);
            }, "made at version");
            Finds(d => C(d, "c1").LastTransfer = Transfer(TransferState.Begun, 3), "the last transfer");
            Finds(d => d.CharacterIdsWithSections.Add("ghost"), "sections of character ghost");
            Finds(d => d.HistoryMaxVersion["c1"] = 4, "reaches version 4");
            Finds(d => d.HistoryMaxVersion["ghost"] = 1, "history of character ghost");
            Finds(d => d.DeviceAccountIds.Add("nobody"), "device token");
        }

        [Test]
        public void SeveralDefects_AreAllReported_NotJustTheFirst()
        {
            IntegrityData d = Clean();
            d.SchemaVersion = 1;
            d.DbInstanceId = "";
            C(d, "c2").Version = 0;
            IntegrityReport r = IntegrityChecker.Check(d);
            Assert.AreEqual(3, r.Issues.Count, r.ToString());
        }
    }

    /// <summary>The shape of the three database interfaces: what a node may be given, and what it may not.</summary>
    public class StorageInterfaceSplitTests
    {
        private static HashSet<string> Members(Type t)
            => new HashSet<string>(t.GetMethods().Where(m => !m.IsSpecialName).Select(m => m.Name).Concat(t.GetProperties().Select(p => p.Name)));

        private static readonly string[] NodeCalls =
        {
            "AcquireLease", "RenewLease", "Save", "Release", "SaveMany", "BeginTransfer", "AcceptTransfer", "AbortTransfer", "GetCharacter", "GetCharacterHeader", "Audit", "ProviderName",
        };

        [Test]
        public void TheNodeInterface_HasExactlyWhatASessionManagerUses_AndNothingOfAccountsOrOperations()
        {
            HashSet<string> node = Members(typeof(INodeDatabase));
            CollectionAssert.AreEquivalent(NodeCalls, node, "the node interface is the list of calls a game server makes, nothing more: " + string.Join(",", node));
            foreach (string forbidden in new[]
            {
                "RegisterHost", "CreateAccount", "FindAccountByName", "GetAccount", "UpdateAccount", "BanAccount", "UnbanAccount", "BumpSessionGen", "IssueDeviceToken", "UseDeviceToken",
                "RevokeDeviceToken", "RevokeAllDeviceTokens", "ListDeviceTokens", "CreateCharacter", "ListCharacters", "DeleteCharacter", "FindCharacterByName", "PurgeDeletedCharacters",
                "PurgeNeverEnteredAccounts", "PruneAudit", "GetDbInstanceId", "GetPepperCheck", "SetPepperCheck", "GetMinScheme", "RaiseMinScheme", "ReadAudit", "RestoreFromHistory",
                "ChangeDbInstanceId", "ClaimHubEpoch", "FenceHost", "RedeemTransfer", "PutNode",
            })
                Assert.IsFalse(node.Contains(forbidden), forbidden + " must not be reachable through a node's database: a compromised node would get it");
        }

        [Test]
        public void TheAccountInterface_HasNoLeaseOrSaveCalls()
        {
            HashSet<string> account = Members(typeof(IAccountDatabase));
            foreach (string must in new[] { "CreateAccount", "FindAccountByName", "GetAccount", "UpdateAccount", "BanAccount", "UnbanAccount", "BumpSessionGen", "IssueDeviceToken", "UseDeviceToken", "RevokeDeviceToken",
                                            "RevokeAllDeviceTokens", "ListDeviceTokens", "CreateCharacter", "ListCharacters", "DeleteCharacter", "FindCharacterByName", "PurgeDeletedCharacters",
                                            "PurgeNeverEnteredAccounts", "PruneAudit", "GetDbInstanceId", "GetPepperCheck", "SetPepperCheck", "GetMinScheme", "RaiseMinScheme" })
                Assert.IsTrue(account.Contains(must), must);
            foreach (string call in NodeCalls.Where(c => c != "ProviderName"))
                Assert.IsFalse(account.Contains(call), call + " belongs to the node side");
        }

        [Test]
        public void TheCompositeAndTheHubInterface_Compose()
        {
            Assert.IsTrue(typeof(INodeDatabase).IsAssignableFrom(typeof(ICharacterDatabase)));
            Assert.IsTrue(typeof(IAccountDatabase).IsAssignableFrom(typeof(ICharacterDatabase)));
            Assert.IsTrue(typeof(ICharacterDatabase).IsAssignableFrom(typeof(IHubDatabase)));
            Assert.IsTrue(typeof(IDisposable).IsAssignableFrom(typeof(INodeDatabase)));
            HashSet<string> composite = Members(typeof(ICharacterDatabase));
            CollectionAssert.AreEquivalent(new[] { "RegisterHost", "ReadAudit" }, composite, "the composite adds only what is neither a node's nor an account's: registering a host, reading the audit");
            HashSet<string> hub = Members(typeof(IHubDatabase));
            foreach (string must in new[] { "GetSchemaVersion", "ChangeDbInstanceId", "GetLastSeenMs", "TouchLastSeen", "GetHubEpoch", "ClaimHubEpoch", "BindHubEpoch", "RegisterIncarnation", "FenceHost", "GetHost", "RedeemTransfer",
                                            "MarkTransferDelivered", "GetTransfer", "ListHistory", "GetHistory", "RestoreFromHistory", "PruneHistory", "SnapshotHistory", "PutNode", "GetNode", "ListNodes",
                                            "SetNodeRevoked", "PutRun", "GetRun", "ListRuns", "DeleteRun", "PruneRuns", "CheckIntegrity" })
                Assert.IsTrue(hub.Contains(must), must);
        }

        [Test]
        public void EveryProvider_ImplementsTheWholeHubInterface()
        {
            foreach (Type t in new[] { typeof(LocalFileDatabase), typeof(SqlCharacterDatabase), typeof(PooledCharacterDatabase) })
            {
                Assert.IsTrue(typeof(IHubDatabase).IsAssignableFrom(t), t.Name);
                Assert.IsTrue(typeof(INodeDatabase).IsAssignableFrom(t), t.Name);
                Assert.IsTrue(typeof(IAccountDatabase).IsAssignableFrom(t), t.Name);
                Assert.IsTrue(typeof(ICharacterDatabase).IsAssignableFrom(t), t.Name);
            }
        }

        [Test]
        public void TheStage1CallShapes_StillWork_ThroughTheNodeInterface()
        {
            using (LocalFileDatabase real = LocalFileDatabase.OpenInMemory())
            {
                INodeDatabase node = real;
                var clock = new ManualClock();
                long cityGen = real.RegisterHost("city-1", clock.NowMs), dungeonGen = real.RegisterHost("dungeon-1", clock.NowMs);
                AccountRecord a = real.CreateAccount("alice", "hash", clock.NowMs).Value;
                CharacterRecord c = real.CreateCharacter(a.Id, "Aria", null, 0, clock.NowMs).Value;
                LeaseGrant g = node.AcquireLease(c.Id, a.Id, new HostRef("city-1", cityGen, "city"), clock.NowMs, 30_000).Value;
                // the 6-argument hand-off and the 5-argument accept: no secret, any destination generation
                DbResult<TransferTicket> ticket = node.BeginTransfer(g.Token, g.Record.Version, SaveSet.Of("hand-off", null), new HostRef("dungeon-1", 0, "dungeon:1"), clock.NowMs, 30_000);
                Assert.AreEqual(DbStatus.Ok, ticket.Status, ticket.ToString());
                DbResult<LeaseGrant> taken = node.AcceptTransfer(c.Id, ticket.Value.TransferId, new HostRef("dungeon-1", dungeonGen, "dungeon:1"), clock.NowMs, 30_000);
                Assert.AreEqual(DbStatus.Ok, taken.Status, taken.ToString());
                Assert.AreEqual(g.Token.Epoch + 1, taken.Value.Token.Epoch);
            }
        }

        [Test]
        public void TheNewStatuses_AreAppendedAfterTheOldOnes_SoStoredAndWireValuesKeepTheirMeaning()
        {
            string[] names = Enum.GetNames(typeof(DbStatus));
            Assert.AreEqual("Ok", names[0]);
            Assert.AreEqual(0, (int)DbStatus.Ok);
            Assert.AreEqual(12, (int)DbStatus.Unavailable, "Stage 1's last status keeps its number");
            Assert.AreEqual(13, (int)DbStatus.Throttled);
            Assert.AreEqual(14, (int)DbStatus.Denied);
            Assert.AreEqual(15, (int)DbStatus.TooLarge);
            Assert.AreEqual(16, (int)DbStatus.PolicyViolation);
        }

        [Test]
        public void TheShedAndSchemaExceptions_AreUnavailableExceptions_SoOldCallersKeepWorking()
        {
            // the exception a node sees for a shed call is a DbUnavailableException that was never executed
            var shed = new DbThrottledException("queue full");
            Assert.IsInstanceOf<DbUnavailableException>(shed);
            Assert.IsFalse(shed.OutcomeUnknown);
            var schema = new DbSchemaException("old", 1, SchemaVersions.Current);
            Assert.IsInstanceOf<DbUnavailableException>(schema);
            Assert.IsTrue(schema.NeedsMigration);
            Assert.IsFalse(new DbSchemaException("new", SchemaVersions.Current + 1, SchemaVersions.Current).NeedsMigration);
        }
    }
}
#endif
