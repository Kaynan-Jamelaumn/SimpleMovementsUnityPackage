#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// Node authentication (CLUSTER_SPEC D2/D3): the two HMACs against vectors made by an INDEPENDENT implementation (python hmac), the binding of a proof to ONE channel, every field of the claim, key rotation, the
    /// "same work for every failure" rule, the handshake-phase codecs (truncation at every offset, trailing bytes, hostile fields, seeded fuzz) and the rule that no secret ever reaches a message. No sockets here.
    /// </summary>
    public class ClusterTransportAuthTests
    {
        // Made with python 3 hmac/hashlib (see the formula in the class comment of NodeAuth), NOT with the production code.
        private sealed class Vec
        {
            public readonly byte[] Cluster;
            public readonly string Node;
            public readonly string Role;
            public readonly uint Serial;
            public readonly byte[] Binding;
            public readonly string NodeSecretHex;
            public readonly string ProofHex;

            public Vec(string cluster, string node, string role, uint serial, string binding, string nodeSecret, string proof)
            {
                Cluster = Hex.Decode(cluster);
                Node = node;
                Role = role;
                Serial = serial;
                Binding = Hex.Decode(binding);
                NodeSecretHex = nodeSecret;
                ProofHex = proof;
            }
        }

        private static readonly Vec[] Vectors =
        {
            new Vec("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f", "city-1", "city", 7u, "a0a1a2a3a4a5a6a7a8a9aaabacadaeafb0b1b2b3b4b5b6b7b8b9babbbcbdbebf", "535561ad829e9648088175f757e6b57da91974242d96ad86a34e808585aaee1d", "3b07ffbad10401c563b1ac20549a6da813e921bedeacc589d2af0ebaed0bdcca"),
            new Vec("5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a5a", "dungeon-3", "dungeon", 0u, "1111111111111111111111111111111111111111111111111111111111111111", "cb615dae9c52c60c6b5935915eb911ef2225d2185ecab48db76080fa7c23ba86", "82c2abf5c2fcc7fe073921e7fa80176fd08b6b4b6323880fac649e744fe73d32"),
            new Vec("030a11181f262d343b424950575e656c737a81888f969da4abb2b9c0c7ced5dc", "zone.alpha_2", "zone", 4294967295u, "010e1b2835424f5c697683909daab7c4d1deebf805121f2c394653606d7a8794", "5cabca834bfab75c82249f48895582fdf1fb3290aa4e56d5c2f7956fcfc37fa1", "771c37a8ebe67469c809eba68f683e5adb52ed10ae2f4a72cc3042e160957154"),
            new Vec("ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff", "n", "city", 1u, "0000000000000000000000000000000000000000000000000000000000000000", "78b2237873a087f90b7670ae5938823e7c2c3b363f06187855753244ba3c1097", "45c6caa34caf93dfb83611f52c4c4775bad5ab55ddc540492f0d913c8cbf2568"),
            new Vec("000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f", "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", "dungeon", 305419896u, "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f", "db1dc068aba1495227a37ed13302599875b14e719f0e6fc772b4b391cf360213", "e8f03c873d42328d55b26ed21e70d0566918b8168d46d8a4f68376789b272fab"),
        };

        private static readonly byte[] K1 = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
        private static readonly byte[] K0 = Enumerable.Range(0, 32).Select(i => (byte)(200 - i)).ToArray();

        private const string Allow =
            "node city-1 role=city serial=3 cidr=10.0.0.0/8 advertise=10.0.0.1:7001 kid=k1\n" +
            "node dungeon-1 role=dungeon serial=1 cidr=10.0.0.0/8,fd00:1::/48 advertise=10.0.0.2:7101 kid=k1\n" +
            "node old-1 role=city serial=5 cidr=10.0.0.0/8 advertise=10.0.0.3:7002 kid=k0\n" +
            "node gone-1 role=city serial=1 cidr=10.0.0.0/8 advertise=10.0.0.4:7003 kid=k1 revoked\n";

        private static readonly IPAddress Ten = IPAddress.Parse("10.1.2.3");

        private static NodeAllowListSnapshot List() => NodeAllowListParser.Parse(Allow).Snapshot;

        private static ClusterSecrets Secrets() => ClusterSecrets.Create("k1", K1, "k0", K0);

        private static void Pair(ServerIdentity id, NodeRole role, out SecureSession client, out SecureSession server)
        {
            var init = new SecureInitiator(id.Current.Public, NodeRoles.Prologue(role));
            var responder = new SecureResponder(id.Accepted, NodeRoles.Prologue(role));
            Assert.IsTrue(responder.TryAccept(init.CreateHello(), out byte[] reply, out server));
            Assert.IsTrue(init.TryFinish(reply, out client));
        }

        private static NodeHello Hello(ClusterSecrets secrets, byte[] binding, string kid, string node, NodeRole role, uint serial)
        {
            byte[] ns = secrets.DeriveNodeSecret(kid, node, role, serial);
            return new NodeHello
            {
                ProtocolVersion = ClusterProtocol.ProtocolVersion,
                BuildId = "b1",
                NodeId = node,
                Role = NodeRoles.Name(role),
                Serial = serial,
                Kid = kid,
                IncarnationId = NodeIds.NewIncarnationId(),
                ClaimedGeneration = 0,
                Proof = NodeAuth.ComputeProof(ns, binding, node, NodeRoles.Name(role), serial),
            };
        }

        // ------------------------------------------------------------------ the two HMACs, known answers

        [Test]
        public void KnownAnswers_NodeSecretAndProof_MatchAnIndependentImplementation()
        {
            foreach (Vec v in Vectors)
            {
                byte[] ns = NodeAuth.DeriveNodeSecret(v.Cluster, v.Node, v.Role, v.Serial);
                Assert.AreEqual(v.NodeSecretHex, Hex.Encode(ns), "node secret of " + v.Node);
                byte[] proof = NodeAuth.ComputeProof(ns, v.Binding, v.Node, v.Role, v.Serial);
                Assert.AreEqual(v.ProofHex, Hex.Encode(proof), "proof of " + v.Node);
                Assert.IsTrue(NodeAuth.VerifyProof(ns, v.Binding, v.Node, v.Role, v.Serial, proof));
            }
        }

        [Test]
        public void KnownAnswers_ThroughTheClusterSecretsAndNodeCredentialsPath()
        {
            foreach (Vec v in Vectors)
            {
                string kid = "kat";
                var secrets = ClusterSecrets.Create(kid, v.Cluster);
                NodeRoles.TryParse(v.Role, out NodeRole role);
                byte[] ns = secrets.DeriveNodeSecret(kid, v.Node, role, v.Serial);
                Assert.AreEqual(v.NodeSecretHex, Hex.Encode(ns));
                var creds = NodeCredentials.Create(v.Node, role, v.Serial, kid, ns);
                Assert.AreEqual(v.ProofHex, Hex.Encode(creds.ComputeProof(v.Binding)));
            }
        }

        [Test]
        public void TheFormulaIsExactlyTheSpecs_LabelsAndLengthPrefixes()
        {
            // Recompute both steps with System.Security.Cryptography only, byte by byte from the spec text.
            Vec v = Vectors[0];
            byte[] lpNode = new byte[] { 0, (byte)v.Node.Length }.Concat(Encoding.ASCII.GetBytes(v.Node)).ToArray();
            byte[] lpRole = new byte[] { 0, (byte)v.Role.Length }.Concat(Encoding.ASCII.GetBytes(v.Role)).ToArray();
            byte[] serial = { 0, 0, 0, 7 };
            byte[] nodeInput = Encoding.ASCII.GetBytes("SMHUB1|node|").Concat(lpNode).Concat(lpRole).Concat(serial).ToArray();
            byte[] ns;
            using (var h = new System.Security.Cryptography.HMACSHA256(v.Cluster))
                ns = h.ComputeHash(nodeInput);
            Assert.AreEqual(v.NodeSecretHex, Hex.Encode(ns));
            byte[] authInput = Encoding.ASCII.GetBytes("SMHUB1|auth|").Concat(v.Binding).Concat(lpNode).Concat(lpRole).Concat(serial).ToArray();
            byte[] proof;
            using (var h = new System.Security.Cryptography.HMACSHA256(ns))
                proof = h.ComputeHash(authInput);
            Assert.AreEqual(v.ProofHex, Hex.Encode(proof));
        }

        [Test]
        public void EveryInputOfTheProofChangesIt()
        {
            Vec v = Vectors[0];
            byte[] ns = Hex.Decode(v.NodeSecretHex);
            byte[] basis = NodeAuth.ComputeProof(ns, v.Binding, v.Node, v.Role, v.Serial);
            var seen = new HashSet<string> { Hex.Encode(basis) };
            byte[] bindingFlip = (byte[])v.Binding.Clone();
            bindingFlip[31] ^= 1;
            byte[] secretFlip = (byte[])ns.Clone();
            secretFlip[0] ^= 1;
            seen.Add(Hex.Encode(NodeAuth.ComputeProof(ns, bindingFlip, v.Node, v.Role, v.Serial)));
            seen.Add(Hex.Encode(NodeAuth.ComputeProof(ns, v.Binding, "city-2", v.Role, v.Serial)));
            seen.Add(Hex.Encode(NodeAuth.ComputeProof(ns, v.Binding, v.Node, "dungeon", v.Serial)));
            seen.Add(Hex.Encode(NodeAuth.ComputeProof(ns, v.Binding, v.Node, v.Role, v.Serial + 1)));
            seen.Add(Hex.Encode(NodeAuth.ComputeProof(secretFlip, v.Binding, v.Node, v.Role, v.Serial)));
            Assert.AreEqual(6, seen.Count, "six different inputs, six different proofs");
        }

        [Test]
        public void TheLengthPrefixPreventsFieldsFromBleedingIntoEachOther()
        {
            // ("ab","c") and ("a","bc") would be the same concatenation without the prefixes.
            byte[] cs = Vectors[0].Cluster;
            Assert.AreNotEqual(Hex.Encode(NodeAuth.DeriveNodeSecret(cs, "ab", "city", 1)), Hex.Encode(NodeAuth.DeriveNodeSecret(cs, "a", "bcity", 1)));
            byte[] ns = Vectors[0].Cluster;
            byte[] b = new byte[32];
            Assert.AreNotEqual(Hex.Encode(NodeAuth.ComputeProof(ns, b, "node1", "city", 0)), Hex.Encode(NodeAuth.ComputeProof(ns, b, "node", "1city", 0)));
        }

        [Test]
        public void VerifyProof_RefusesWrongLengthsAndNull_WithoutThrowing()
        {
            Vec v = Vectors[0];
            byte[] ns = Hex.Decode(v.NodeSecretHex);
            Assert.IsFalse(NodeAuth.VerifyProof(ns, v.Binding, v.Node, v.Role, v.Serial, null));
            Assert.IsFalse(NodeAuth.VerifyProof(ns, v.Binding, v.Node, v.Role, v.Serial, new byte[0]));
            Assert.IsFalse(NodeAuth.VerifyProof(ns, v.Binding, v.Node, v.Role, v.Serial, new byte[31]));
            Assert.IsFalse(NodeAuth.VerifyProof(ns, v.Binding, v.Node, v.Role, v.Serial, new byte[33]));
            Assert.IsFalse(NodeAuth.VerifyProof(ns, v.Binding, v.Node, v.Role, v.Serial, new byte[32]));
        }

        [Test]
        public void IdentifiersAreValidated_NoSecretInAnyMessage()
        {
            byte[] cs = Vectors[0].Cluster;
            string secretHex = Hex.Encode(cs);
            var bad = new List<TestDelegate>
            {
                () => NodeAuth.DeriveNodeSecret(cs, new string('x', 65), "city", 1),
                () => NodeAuth.DeriveNodeSecret(cs, "caf" + (char)0xE9, "city", 1),
                () => NodeAuth.DeriveNodeSecret(cs, "a" + (char)0 + "b", "city", 1),
                () => NodeAuth.DeriveNodeSecret(cs, null, "city", 1),
                () => NodeAuth.DeriveNodeSecret(cs, "city-1", new string('r', 17), 1),
                () => NodeAuth.DeriveNodeSecret(new byte[31], "city-1", "city", 1),
                () => NodeAuth.DeriveNodeSecret(null, "city-1", "city", 1),
                () => NodeAuth.ComputeProof(cs, new byte[31], "city-1", "city", 1),
                () => NodeAuth.ComputeProof(cs, null, "city-1", "city", 1),
                () => NodeAuth.ComputeProof(new byte[5], new byte[32], "city-1", "city", 1),
            };
            foreach (TestDelegate d in bad)
            {
                ArgumentException e = Assert.Throws<ArgumentException>(d);
                StringAssert.DoesNotContain(secretHex, e.Message.ToLowerInvariant());
                StringAssert.DoesNotContain(Convert.ToBase64String(cs), e.Message);
            }
        }

        // ------------------------------------------------------------------ the proof lives on ONE channel

        [Test]
        public void ARealHandshake_BothEndsShareABinding_AndTwoHandshakesDoNot()
        {
            ServerIdentity id = ServerIdentity.Generate();
            Pair(id, NodeRole.City, out SecureSession c1, out SecureSession s1);
            Pair(id, NodeRole.City, out SecureSession c2, out SecureSession s2);
            CollectionAssert.AreEqual(c1.ChannelBinding, s1.ChannelBinding);
            CollectionAssert.AreEqual(c2.ChannelBinding, s2.ChannelBinding);
            CollectionAssert.AreNotEqual(c1.ChannelBinding, c2.ChannelBinding);
            Assert.AreEqual(NodeAuth.BindingSize, c1.ChannelBinding.Length);
        }

        [Test]
        public void AProofCapturedOnOneChannel_IsRefusedOnASecondChannel()
        {
            ServerIdentity id = ServerIdentity.Generate();
            ClusterSecrets secrets = Secrets();
            var auth = new NodeAuthenticator(secrets);
            Pair(id, NodeRole.City, out SecureSession nodeA, out SecureSession hubA);
            Pair(id, NodeRole.City, out SecureSession nodeB, out SecureSession hubB);
            NodeHello captured = Hello(secrets, nodeA.ChannelBinding, "k1", "city-1", NodeRole.City, 3);

            Assert.AreEqual(AuthFailure.None, auth.Verify(List(), captured, hubA.ChannelBinding, NodeRole.City, Ten, out _, out _), "on its own channel it verifies");
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(List(), captured, hubB.ChannelBinding, NodeRole.City, Ten, out NodeEntry entry, out _), "replayed on a second channel it is refused");
            Assert.IsNull(entry, "a refused claim hands out no entry");
            // and the legitimate node on the second channel is fine
            NodeHello own = Hello(secrets, nodeB.ChannelBinding, "k1", "city-1", NodeRole.City, 3);
            Assert.AreEqual(AuthFailure.None, auth.Verify(List(), own, hubB.ChannelBinding, NodeRole.City, Ten, out _, out _));
        }

        [Test]
        public void AProofForAnotherNodeIdRoleOrSerial_IsRefused_EvenWithTheRightSecretForThatOtherIdentity()
        {
            ServerIdentity id = ServerIdentity.Generate();
            ClusterSecrets secrets = Secrets();
            var auth = new NodeAuthenticator(secrets);
            Pair(id, NodeRole.City, out _, out SecureSession hub);
            byte[] binding = hub.ChannelBinding;

            // city-1 / serial 3 is the entry. Each claim below is a LEGITIMATE proof for ITS OWN identity but claims city-1.
            NodeHello good = Hello(secrets, binding, "k1", "city-1", NodeRole.City, 3);
            Assert.AreEqual(AuthFailure.None, auth.Verify(List(), good, binding, NodeRole.City, Ten, out _, out _));

            NodeHello otherSerialProof = Hello(secrets, binding, "k1", "city-1", NodeRole.City, 4);
            otherSerialProof.Serial = 3; // claims serial 3 with the proof of serial 4
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(List(), otherSerialProof, binding, NodeRole.City, Ten, out _, out _));

            NodeHello otherNodeProof = Hello(secrets, binding, "k1", "city-2", NodeRole.City, 3);
            otherNodeProof.NodeId = "city-1";
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(List(), otherNodeProof, binding, NodeRole.City, Ten, out _, out _));

            NodeHello otherRoleProof = Hello(secrets, binding, "k1", "city-1", NodeRole.Dungeon, 3);
            otherRoleProof.Role = "city";
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(List(), otherRoleProof, binding, NodeRole.City, Ten, out _, out _));

            // a node secret minted for dungeon-1 cannot be used to be city-1
            NodeHello cross = Hello(secrets, binding, "k1", "dungeon-1", NodeRole.Dungeon, 1);
            cross.NodeId = "city-1";
            cross.Role = "city";
            cross.Serial = 3;
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(List(), cross, binding, NodeRole.City, Ten, out _, out _));
        }

        [Test]
        public void EveryClaimIsChecked_EachFailureHasItsOwnReason_AndOneGenericWireReason()
        {
            ServerIdentity id = ServerIdentity.Generate();
            ClusterSecrets secrets = Secrets();
            var auth = new NodeAuthenticator(secrets);
            Pair(id, NodeRole.City, out _, out SecureSession hub);
            byte[] b = hub.ChannelBinding;
            NodeAllowListSnapshot list = List();

            AuthFailure Run(NodeHello h, NodeRole prologue = NodeRole.City, string ip = "10.1.2.3") => auth.Verify(list, h, b, prologue, IPAddress.Parse(ip), out _, out _);

            Assert.AreEqual(AuthFailure.None, Run(Hello(secrets, b, "k1", "city-1", NodeRole.City, 3)));
            Assert.AreEqual(AuthFailure.UnknownNode, Run(Hello(secrets, b, "k1", "city-9", NodeRole.City, 3)));
            Assert.AreEqual(AuthFailure.RoleMismatch, Run(Hello(secrets, b, "k1", "city-1", NodeRole.Dungeon, 3)), "the NodeHello claims another role than the entry's");
            Assert.AreEqual(AuthFailure.RoleMismatch, Run(Hello(secrets, b, "k1", "city-1", NodeRole.City, 3), NodeRole.Dungeon), "the handshake prologue was another role's");
            Assert.AreEqual(AuthFailure.RoleMismatch, Run(Hello(secrets, b, "k1", "dungeon-1", NodeRole.City, 1)), "a dungeon entry claimed as city");
            Assert.AreEqual(AuthFailure.SerialMismatch, Run(Hello(secrets, b, "k1", "city-1", NodeRole.City, 2)));
            Assert.AreEqual(AuthFailure.Revoked, Run(Hello(secrets, b, "k1", "gone-1", NodeRole.City, 1)));
            Assert.AreEqual(AuthFailure.SourceAddress, Run(Hello(secrets, b, "k1", "city-1", NodeRole.City, 3), NodeRole.City, "192.168.0.1"));
            Assert.AreEqual(AuthFailure.UnknownKid, Run(Hello(secrets, b, "k1", "city-1", NodeRole.City, 3).WithKid("zz")));
            NodeHello badProof = Hello(secrets, b, "k1", "city-1", NodeRole.City, 3);
            badProof.Proof[5] ^= 0x40;
            Assert.AreEqual(AuthFailure.BadProof, Run(badProof));

            foreach (AuthFailure f in Enum.GetValues(typeof(AuthFailure)))
                if (f != AuthFailure.None)
                    Assert.AreEqual(RejectReason.Auth, NodeAuthenticator.WireReason(f), "ONE reason on the wire for " + f);
        }

        [Test]
        public void KeyRotation_ThePreviousSecretIsAccepted_AnUnknownKidIsRefused_AndTheKidIsReported()
        {
            ServerIdentity id = ServerIdentity.Generate();
            ClusterSecrets secrets = Secrets();
            var auth = new NodeAuthenticator(secrets);
            Pair(id, NodeRole.City, out _, out SecureSession hub);
            byte[] b = hub.ChannelBinding;
            NodeAllowListSnapshot list = List();

            NodeHello current = Hello(secrets, b, "k1", "city-1", NodeRole.City, 3);
            Assert.AreEqual(AuthFailure.None, auth.Verify(list, current, b, NodeRole.City, Ten, out _, out bool isCurrent));
            Assert.IsTrue(isCurrent);

            NodeHello previous = Hello(secrets, b, "k0", "old-1", NodeRole.City, 5);
            Assert.AreEqual(AuthFailure.None, auth.Verify(list, previous, b, NodeRole.City, Ten, out NodeEntry e, out isCurrent));
            Assert.IsFalse(isCurrent, "the node still uses the previous secret: the hub can tell it to rotate");
            Assert.AreEqual("old-1", e.NodeId);

            // the previous secret is dropped (rotation finished): the same claim is refused
            ClusterSecrets rotated = ClusterSecrets.Create("k1", K1);
            var auth2 = new NodeAuthenticator(rotated);
            Assert.AreEqual(AuthFailure.UnknownKid, auth2.Verify(list, previous, b, NodeRole.City, Ten, out _, out _));

            // a kid that was never loaded, with a proof made from SOME secret
            NodeHello stranger = Hello(secrets, b, "k1", "city-1", NodeRole.City, 3).WithKid("k7");
            Assert.AreEqual(AuthFailure.UnknownKid, auth.Verify(list, stranger, b, NodeRole.City, Ten, out _, out _));

            // the right node id under the WRONG loaded kid: the secrets differ, the proof fails
            NodeHello crossKid = Hello(secrets, b, "k0", "city-1", NodeRole.City, 3).WithKid("k1");
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(list, crossKid, b, NodeRole.City, Ten, out _, out _));
        }

        [Test]
        public void ARevokedNode_IsRefusedEvenWithAPerfectProof_AndAnEntryWithoutTheNodeNeverVerifies()
        {
            ServerIdentity id = ServerIdentity.Generate();
            ClusterSecrets secrets = Secrets();
            var auth = new NodeAuthenticator(secrets);
            Pair(id, NodeRole.City, out _, out SecureSession hub);
            byte[] b = hub.ChannelBinding;
            NodeHello perfect = Hello(secrets, b, "k1", "gone-1", NodeRole.City, 1);
            Assert.AreEqual(AuthFailure.Revoked, auth.Verify(List(), perfect, b, NodeRole.City, Ten, out NodeEntry entry, out _));
            Assert.IsNull(entry);
            Assert.AreEqual(AuthFailure.UnknownNode, auth.Verify(NodeAllowListSnapshot.Empty, perfect, b, NodeRole.City, Ten, out _, out _));
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(null, perfect, b, NodeRole.City, Ten, out _, out _), "a null list never authenticates");
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(List(), null, b, NodeRole.City, Ten, out _, out _));
            Assert.AreEqual(AuthFailure.BadProof, auth.Verify(List(), perfect, null, NodeRole.City, Ten, out _, out _));
        }

        [Test]
        public void EveryFailureDoesTheSameCryptographicWork_SoTimingDoesNotNameTheWrongField()
        {
            ServerIdentity id = ServerIdentity.Generate();
            ClusterSecrets secrets = Secrets();
            var auth = new NodeAuthenticator(secrets);
            Pair(id, NodeRole.City, out _, out SecureSession hub);
            byte[] b = hub.ChannelBinding;
            NodeAllowListSnapshot list = List();

            var claims = new List<Tuple<string, NodeHello, string>>
            {
                Tuple.Create("good", Hello(secrets, b, "k1", "city-1", NodeRole.City, 3), "10.1.2.3"),
                Tuple.Create("unknown node", Hello(secrets, b, "k1", "nobody", NodeRole.City, 3), "10.1.2.3"),
                Tuple.Create("wrong role", Hello(secrets, b, "k1", "city-1", NodeRole.Dungeon, 3), "10.1.2.3"),
                Tuple.Create("wrong serial", Hello(secrets, b, "k1", "city-1", NodeRole.City, 9), "10.1.2.3"),
                Tuple.Create("revoked", Hello(secrets, b, "k1", "gone-1", NodeRole.City, 1), "10.1.2.3"),
                Tuple.Create("bad source", Hello(secrets, b, "k1", "city-1", NodeRole.City, 3), "8.8.8.8"),
                Tuple.Create("unknown kid", Hello(secrets, b, "k1", "city-1", NodeRole.City, 3).WithKid("zz"), "10.1.2.3"),
                Tuple.Create("bad proof", Hello(secrets, b, "k1", "city-1", NodeRole.City, 3).WithProof(new byte[32]), "10.1.2.3"),
            };
            long expected = -1;
            foreach (Tuple<string, NodeHello, string> c in claims)
            {
                long before = NodeAuth.Operations;
                auth.Verify(list, c.Item2, b, NodeRole.City, IPAddress.Parse(c.Item3), out _, out _);
                long used = NodeAuth.Operations - before;
                if (expected < 0)
                    expected = used;
                Assert.AreEqual(expected, used, c.Item1 + " costs the same HMACs as a success");
            }
            Assert.AreEqual(2, expected, "one derivation and one proof");
        }

        // ------------------------------------------------------------------ the handshake-phase codecs

        private static NodeHello SampleHello()
        {
            return new NodeHello
            {
                ProtocolVersion = 2,
                BuildId = "build-2026.11+abc/1",
                NodeId = "city-1",
                Role = "city",
                Serial = 77,
                Kid = "k1",
                IncarnationId = "0123456789abcdef0123456789abcdef",
                ClaimedGeneration = 12345678901234UL,
                Proof = Enumerable.Range(0, 32).Select(i => (byte)(i * 3)).ToArray(),
            };
        }

        private static Welcome SampleWelcome() => new Welcome
        {
            NodeSessionId = 99,
            Generation = 4,
            Resumed = true,
            TLeaseMs = 45_000,
            TRenewMs = 15_000,
            THbMs = 2_000,
            TRpcMs = 5_000,
            MaxMessageBytes = 4 * 1024 * 1024,
            AclVersion = 3,
            HubInstanceId = "hub.1_a-b",
            AckedUpTo = 1UL << 40,
        };

        [Test]
        public void NodeHello_RoundTrips_AndTheEncodingFitsTheAwaitNodeHelloCapWithRoomToSpare()
        {
            NodeHello h = SampleHello();
            byte[] plain = HandshakeCodec.Encode(h);
            NodeHello back = HandshakeCodec.DecodeNodeHello(plain);
            Assert.AreEqual(h.ProtocolVersion, back.ProtocolVersion);
            Assert.AreEqual(h.BuildId, back.BuildId);
            Assert.AreEqual(h.NodeId, back.NodeId);
            Assert.AreEqual(h.Role, back.Role);
            Assert.AreEqual(h.Serial, back.Serial);
            Assert.AreEqual(h.Kid, back.Kid);
            Assert.AreEqual(h.IncarnationId, back.IncarnationId);
            Assert.AreEqual(h.ClaimedGeneration, back.ClaimedGeneration);
            CollectionAssert.AreEqual(h.Proof, back.Proof);
            Assert.AreEqual(HandshakeOps.NodeHello, HandshakeCodec.PeekOp(plain));

            // the largest legal NodeHello still fits the 1 KiB frame cap of that state (plus the seal's overhead)
            h.BuildId = new string('b', NodeIds.MaxBuildId);
            h.NodeId = new string('n', NodeIds.MaxNodeId);
            h.Role = new string('r', NodeIds.MaxRole);
            h.Kid = new string('k', NodeIds.MaxKid);
            byte[] biggest = HandshakeCodec.Encode(h);
            Assert.Less(biggest.Length + SecureChannelProtocol.DataFrameOverhead, LinkLimits.AwaitNodeHelloFrameMax, "the cap of the awaiting-NodeHello state must fit the biggest NodeHello");
        }

        [Test]
        public void HandshakeMessages_Golden()
        {
            // Freezes the handshake wire format (made with python struct, NOT with the production code): changing these bytes means bumping ClusterProtocol.ProtocolVersion.
            Assert.AreEqual(
                "010002136275696c642d323032362e31312b6162632f3106636974792d3104636974790000004d026b3120303132333435363738396162636465663031323334353637383961626364656600000b3a73ce2ff220000306090c0f1215181b1e2124272a2d303336393c3f4245484b4e5154575a5d",
                Hex.Encode(HandshakeCodec.Encode(SampleHello())));
            Assert.AreEqual(
                "8100000000000000630000000000000004010000afc800003a98000007d0000013880040000000000003096875622e315f612d620000010000000000",
                Hex.Encode(HandshakeCodec.Encode(SampleWelcome())));
            Assert.AreEqual("8202", Hex.Encode(HandshakeCodec.Encode(new Reject(RejectReason.Auth))));
            Assert.AreEqual("8301", Hex.Encode(HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.Fenced })));
        }

        [Test]
        public void NodeHello_TruncationAtEveryOffset_ThrowsOnlyProtocolException()
        {
            byte[] plain = HandshakeCodec.Encode(SampleHello());
            for (int cut = 0; cut < plain.Length; cut++)
            {
                byte[] part = plain.Take(cut).ToArray();
                Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(part), "cut at " + cut);
            }
            Assert.DoesNotThrow(() => HandshakeCodec.DecodeNodeHello(plain));
        }

        [Test]
        public void NodeHello_TrailingBytes_AreRefused()
        {
            byte[] plain = HandshakeCodec.Encode(SampleHello());
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(plain.Concat(new byte[] { 0 }).ToArray()));
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(plain.Concat(new byte[1000]).ToArray()));
        }

        [Test]
        public void NodeHello_HostileFields_AreRefused()
        {
            Action<NodeHello>[] breakers =
            {
                h => h.NodeId = "",
                h => h.NodeId = "has space",
                h => h.NodeId = "caf" + (char)0xE9,
                h => h.NodeId = "new\nline",
                h => h.Role = "City",
                h => h.Role = "c1ty",
                h => h.Role = "",
                h => h.Kid = "",
                h => h.Kid = "k 1",
                h => h.BuildId = "",
                h => h.BuildId = "a b",
                h => h.IncarnationId = "0123456789ABCDEF0123456789abcdef", // upper case
                h => h.IncarnationId = "0123456789abcdef0123456789abcde", // 31
                h => h.IncarnationId = "0123456789abcdef0123456789abcdeg", // not hex
                h => h.IncarnationId = "",
            };
            foreach (Action<NodeHello> b in breakers)
            {
                NodeHello h = SampleHello();
                b(h);
                // the writer would refuse some (too long); a hostile peer writes whatever it wants, so build the bytes by hand
                byte[] plain = RawHello(h);
                Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(plain));
            }
        }

        private static byte[] RawHello(NodeHello h)
        {
            var w = new FrameWriter(256);
            w.U8(HandshakeOps.NodeHello).U16(h.ProtocolVersion).String(h.BuildId, 1000).String(h.NodeId, 1000).String(h.Role, 1000).U32(h.Serial).String(h.Kid, 1000).String(h.IncarnationId, 1000).U64(h.ClaimedGeneration).Bytes(h.Proof, 1000);
            return w.ToArray();
        }

        [Test]
        public void NodeHello_OversizedFieldsAndAWrongSizedProof_AreRefused()
        {
            NodeHello h = SampleHello();
            h.NodeId = new string('n', NodeIds.MaxNodeId + 1);
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(RawHello(h)));
            h = SampleHello();
            h.BuildId = new string('b', NodeIds.MaxBuildId + 1);
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(RawHello(h)));
            h = SampleHello();
            h.Proof = new byte[31];
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(RawHello(h)));
            h.Proof = new byte[33];
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(RawHello(h)));
            h.Proof = new byte[0];
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(RawHello(h)));
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(null));
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(new byte[0]));
            byte[] wrongOp = HandshakeCodec.Encode(SampleHello());
            wrongOp[0] = HandshakeOps.Welcome;
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeNodeHello(wrongOp));
        }

        [Test]
        public void NodeHello_ToString_NeverShowsTheProof()
        {
            NodeHello h = SampleHello();
            string text = h.ToString();
            StringAssert.DoesNotContain(Hex.Encode(h.Proof), text);
            StringAssert.Contains("city-1", text);
            h.NodeId = "bad id\n";
            StringAssert.DoesNotContain("\n", h.ToString());
        }

        [Test]
        public void Welcome_RoundTrips_AndTruncationAndTrailingBytesAreRefused()
        {
            Welcome w = SampleWelcome();
            byte[] plain = HandshakeCodec.Encode(w);
            Welcome b = HandshakeCodec.DecodeWelcome(plain);
            Assert.AreEqual(w.NodeSessionId, b.NodeSessionId);
            Assert.AreEqual(w.Generation, b.Generation);
            Assert.AreEqual(w.Resumed, b.Resumed);
            Assert.AreEqual(w.TLeaseMs, b.TLeaseMs);
            Assert.AreEqual(w.TRenewMs, b.TRenewMs);
            Assert.AreEqual(w.THbMs, b.THbMs);
            Assert.AreEqual(w.TRpcMs, b.TRpcMs);
            Assert.AreEqual(w.MaxMessageBytes, b.MaxMessageBytes);
            Assert.AreEqual(w.AclVersion, b.AclVersion);
            Assert.AreEqual(w.HubInstanceId, b.HubInstanceId);
            Assert.AreEqual(w.AckedUpTo, b.AckedUpTo);
            Assert.AreEqual(HandshakeOps.Welcome, HandshakeCodec.PeekOp(plain));
            for (int cut = 0; cut < plain.Length; cut++)
            {
                byte[] part = plain.Take(cut).ToArray();
                Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeWelcome(part), "cut at " + cut);
            }
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeWelcome(plain.Concat(new byte[] { 1 }).ToArray()));
            Assert.Less(plain.Length + SecureChannelProtocol.DataFrameOverhead, LinkLimits.AwaitWelcomeFrameMax);
        }

        [Test]
        public void Welcome_ABoolThatIsNotZeroOrOne_AndAHostileInstanceId_AreRefused()
        {
            byte[] plain = HandshakeCodec.Encode(SampleWelcome());
            byte[] copy = (byte[])plain.Clone();
            copy[1 + 8 + 8] = 2; // the bool
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeWelcome(copy));
            Welcome w = SampleWelcome();
            w.HubInstanceId = "bad id";
            byte[] hostile = new FrameWriter(96).U8(HandshakeOps.Welcome).U64(1).U64(1).Bool(false).U32(1).U32(1).U32(1).U32(1).U32(1).U32(1).String(w.HubInstanceId, 100).U64(0).ToArray();
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeWelcome(hostile));
        }

        [Test]
        public void Welcome_TryValidate_RefusesWhatANodeMustNotAccept()
        {
            Assert.IsTrue(SampleWelcome().TryValidate(out _));
            Action<Welcome>[] bad =
            {
                w => w.TLeaseMs = 0,
                w => w.TRenewMs = 0,
                w => w.THbMs = 0,
                w => w.TRpcMs = 0,
                w => w.TLeaseMs = 3_600_001,
                w => w.THbMs = uint.MaxValue,
                w => w.MaxMessageBytes = (uint)LinkLimits.MinMaxMessageBytes - 1,
                w => w.MaxMessageBytes = (uint)LinkLimits.CeilingMaxMessageBytes + 1,
                w => w.MaxMessageBytes = uint.MaxValue,
                w => w.HubInstanceId = "",
                w => w.HubInstanceId = "has space",
                w => w.HubInstanceId = new string('h', NodeIds.MaxHubInstanceId + 1),
            };
            foreach (Action<Welcome> b in bad)
            {
                Welcome w = SampleWelcome();
                b(w);
                Assert.IsFalse(w.TryValidate(out string problem));
                Assert.IsNotEmpty(problem);
            }
        }

        [Test]
        public void RejectAndShutdown_RoundTrip_AndUnknownReasonsAreRefused()
        {
            foreach (RejectReason r in Enum.GetValues(typeof(RejectReason)))
            {
                byte[] plain = HandshakeCodec.Encode(new Reject(r));
                Assert.AreEqual(2, plain.Length);
                Assert.AreEqual(r, HandshakeCodec.DecodeReject(plain).Reason);
            }
            Assert.AreEqual(5, Enum.GetValues(typeof(RejectReason)).Length, "Version, Auth, Busy, Fenced, Maintenance");
            foreach (byte bad in new byte[] { 0, 6, 7, 0x80, 255 })
                Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeReject(new byte[] { HandshakeOps.Reject, bad }), "reason " + bad);
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeReject(new byte[] { HandshakeOps.Reject }));
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeReject(new byte[] { HandshakeOps.Reject, 2, 0 }));

            foreach (HandshakeShutdownReason r in Enum.GetValues(typeof(HandshakeShutdownReason)))
                Assert.AreEqual(r, HandshakeCodec.DecodeShutdown(HandshakeCodec.Encode(new HandshakeShutdown { Reason = r })).Reason);
            foreach (byte bad in new byte[] { 0, 6, 255 })
                Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeShutdown(new byte[] { HandshakeOps.Shutdown, bad }));
            Assert.Throws<ProtocolException>(() => HandshakeCodec.DecodeShutdown(new byte[] { HandshakeOps.Shutdown, 1, 1 }));
        }

        [Test]
        public void TheHandshakeOpcodesDoNotCollideWithTheLinkOpcodesOfTheSameNames()
        {
            Assert.AreEqual((byte)LinkOpcode.NodeHello, HandshakeOps.NodeHello);
            Assert.AreEqual((byte)LinkOpcode.Welcome, HandshakeOps.Welcome);
            Assert.AreEqual((byte)LinkOpcode.Reject, HandshakeOps.Reject);
            Assert.AreEqual((byte)LinkOpcode.Shutdown, HandshakeOps.Shutdown);
        }

        [Test]
        public void Fuzz_RandomAndMutatedBytes_NeverThrowAnythingButProtocolException()
        {
            int seed = Environment.TickCount;
            var rng = new Random(seed);
            byte[][] seeds =
            {
                HandshakeCodec.Encode(SampleHello()), HandshakeCodec.Encode(SampleWelcome()), HandshakeCodec.Encode(new Reject(RejectReason.Auth)),
                HandshakeCodec.Encode(new HandshakeShutdown { Reason = HandshakeShutdownReason.Fenced }),
            };
            int decoded = 0;
            for (int i = 0; i < 30_000; i++)
            {
                byte[] data;
                if (rng.Next(3) == 0)
                {
                    data = new byte[rng.Next(0, 200)];
                    rng.NextBytes(data);
                    if (data.Length > 0 && rng.Next(2) == 0)
                        data[0] = new byte[] { HandshakeOps.NodeHello, HandshakeOps.Welcome, HandshakeOps.Reject, HandshakeOps.Shutdown }[rng.Next(4)];
                }
                else
                {
                    data = (byte[])seeds[rng.Next(seeds.Length)].Clone();
                    int flips = rng.Next(1, 4);
                    for (int f = 0; f < flips; f++)
                        data[rng.Next(data.Length)] = (byte)rng.Next(256);
                    if (rng.Next(4) == 0)
                        data = data.Take(rng.Next(data.Length)).ToArray();
                }
                try
                {
                    switch (data.Length > 0 ? data[0] : 0)
                    {
                        case HandshakeOps.NodeHello: HandshakeCodec.DecodeNodeHello(data); decoded++; break;
                        case HandshakeOps.Welcome: HandshakeCodec.DecodeWelcome(data); decoded++; break;
                        case HandshakeOps.Reject: HandshakeCodec.DecodeReject(data); decoded++; break;
                        case HandshakeOps.Shutdown: HandshakeCodec.DecodeShutdown(data); decoded++; break;
                        default: HandshakeCodec.PeekOp(data); break;
                    }
                }
                catch (ProtocolException)
                {
                }
                catch (Exception e)
                {
                    Assert.Fail("only ProtocolException may escape a decoder, got " + e.GetType().Name + ": " + e.Message + ClusterKit.Seeded(seed));
                }
            }
            Assert.Greater(decoded, 0, "the fuzz must also reach valid messages" + ClusterKit.Seeded(seed));
        }

        // ------------------------------------------------------------------ identifiers

        [Test]
        public void NodeIds_AcceptOnlyTheirAlphabetAndLengths()
        {
            Assert.IsTrue(NodeIds.IsNodeId("city-1"));
            Assert.IsTrue(NodeIds.IsNodeId("a.b_C-9"));
            Assert.IsTrue(NodeIds.IsNodeId(new string('x', 64)));
            Assert.IsFalse(NodeIds.IsNodeId(new string('x', 65)));
            foreach (string bad in new[] { "", null, " ", "a b", "a/b", "a:b", "a\tb", "a\u0000b", "café", "a|b", "a=b", "a,b" })
                Assert.IsFalse(NodeIds.IsNodeId(bad), "[" + bad + "]");
            Assert.IsTrue(NodeIds.IsBuildId("1.2.3+abc/def"));
            Assert.IsFalse(NodeIds.IsBuildId("a b"));
            Assert.IsFalse(NodeIds.IsBuildId(new string('b', 65)));
            Assert.IsTrue(NodeIds.IsRoleText("city"));
            Assert.IsFalse(NodeIds.IsRoleText("City"));
            Assert.IsFalse(NodeIds.IsRoleText("city1"));
            Assert.IsTrue(NodeIds.IsIncarnation(new string('a', 32)));
            Assert.IsFalse(NodeIds.IsIncarnation(new string('A', 32)));
            Assert.IsFalse(NodeIds.IsIncarnation(new string('a', 31)));
            Assert.IsFalse(NodeIds.IsIncarnation(null));
            string fresh = NodeIds.NewIncarnationId();
            Assert.IsTrue(NodeIds.IsIncarnation(fresh));
            Assert.AreNotEqual(fresh, NodeIds.NewIncarnationId(), "128 random bits");
            Assert.AreEqual(NodeIds.NewIncarnationId(new DeterministicRandom("s")), NodeIds.NewIncarnationId(new DeterministicRandom("s")));
        }

        [Test]
        public void NodeRoles_ParseExactNamesOnly_AndThePrologueNamesTheRole()
        {
            Assert.IsTrue(NodeRoles.TryParse("city", out NodeRole r));
            Assert.AreEqual(NodeRole.City, r);
            Assert.IsTrue(NodeRoles.TryParse("dungeon", out r));
            Assert.IsTrue(NodeRoles.TryParse("zone", out r));
            foreach (string bad in new[] { "", null, "City", "CITY", " city", "city ", "none", "hub" })
                Assert.IsFalse(NodeRoles.TryParse(bad, out _), "[" + bad + "]");
            Assert.AreEqual("SMHUB1|link|city", Encoding.ASCII.GetString(NodeRoles.Prologue(NodeRole.City)));
            Assert.AreEqual("SMHUB1|link|dungeon", Encoding.ASCII.GetString(NodeRoles.Prologue(NodeRole.Dungeon)));
        }

        [Test]
        public void AHandshakeMadeForOneRole_DoesNotVerifyForAnother()
        {
            ServerIdentity id = ServerIdentity.Generate();
            var init = new SecureInitiator(id.Current.Public, NodeRoles.Prologue(NodeRole.City));
            byte[] hello = init.CreateHello();
            Assert.IsFalse(new SecureResponder(id.Accepted, NodeRoles.Prologue(NodeRole.Dungeon)).TryAccept(hello, out _, out _));
            Assert.IsTrue(new SecureResponder(id.Accepted, NodeRoles.Prologue(NodeRole.City)).TryAccept(hello, out _, out _));
        }

        // ------------------------------------------------------------------ the secrets

        [Test]
        public void ClusterSecrets_Create_RefusesBadInput_AndNeverShowsASecret()
        {
            Assert.Throws<ArgumentException>(() => ClusterSecrets.Create("", K1));
            Assert.Throws<ArgumentException>(() => ClusterSecrets.Create("k 1", K1));
            Assert.Throws<ArgumentException>(() => ClusterSecrets.Create("k1", new byte[31]));
            Assert.Throws<ArgumentException>(() => ClusterSecrets.Create("k1", null));
            Assert.Throws<ArgumentException>(() => ClusterSecrets.Create("k1", K1, "k1", K0), "the same kid twice");
            Assert.Throws<ArgumentException>(() => ClusterSecrets.Create("k1", K1, "k0", new byte[3]));
            ClusterSecrets s = Secrets();
            string text = s.ToString();
            StringAssert.DoesNotContain(Hex.Encode(K1), text);
            StringAssert.DoesNotContain(Hex.Encode(K0), text);
            StringAssert.Contains("k1", text);
            Assert.AreEqual("k1", s.CurrentKid);
            Assert.AreEqual("k0", s.PreviousKid);
            Assert.IsTrue(s.IsCurrent("k1"));
            Assert.IsFalse(s.IsCurrent("k0"));
            Assert.IsTrue(s.HasKid("k0"));
            Assert.IsFalse(s.HasKid("k2"));
            Assert.IsFalse(s.HasKid(null));
            Assert.Throws<ArgumentException>(() => s.DeriveNodeSecret("k2", "city-1", NodeRole.City, 1));
            Assert.Throws<ArgumentException>(() => s.DeriveNodeSecret("k1", "bad id", NodeRole.City, 1));
            Assert.Throws<ArgumentException>(() => s.DeriveNodeSecret("k1", "city-1", NodeRole.None, 1));
        }

        [Test]
        public void ClusterSecrets_Create_CopiesTheKey_SoTheCallerCannotChangeItLater()
        {
            byte[] key = (byte[])K1.Clone();
            ClusterSecrets s = ClusterSecrets.Create("k1", key);
            byte[] before = s.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1);
            Array.Clear(key, 0, key.Length);
            CollectionAssert.AreEqual(before, s.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1));
            s.Dispose();
        }

        [Test]
        public void ClusterSecrets_Parse_AcceptsTheFormat_AndRefusesEverythingElseWithoutEchoingASecret()
        {
            string k1 = Hex.Encode(K1);
            string k0 = Hex.Encode(K0);
            Assert.IsTrue(ClusterSecrets.TryParse("# current\nk1 " + k1 + "\n\n  k0\t" + k0 + "  # previous\n", out ClusterSecrets s, out string problem), problem);
            Assert.AreEqual("k1", s.CurrentKid);
            Assert.AreEqual("k0", s.PreviousKid);
            Assert.IsTrue(ClusterSecrets.TryParse("k1 " + k1.ToUpperInvariant(), out s, out problem), "upper case hex is fine");
            Assert.IsNull(s.PreviousKid);

            string[] bad =
            {
                null, "", "# nothing\n", "k1", "k1 " + k1 + " extra", "k1 " + k1.Substring(1), "k1 " + k1 + "00", "k1 " + new string('g', 64),
                "bad id " + k1, "k1 " + k1 + "\nk1 " + k0, "k1 " + k1 + "\nk2 " + k0 + "\nk3 " + k0, "k" + new string('x', 40) + " " + k1,
            };
            foreach (string text in bad)
            {
                Assert.IsFalse(ClusterSecrets.TryParse(text, out ClusterSecrets none, out string why), "[" + text + "]");
                Assert.IsNull(none);
                Assert.IsNotEmpty(why);
                StringAssert.DoesNotContain(k1, why);
                StringAssert.DoesNotContain(k0, why);
            }
        }

        private static string TempFile(string content)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "smtest-" + Guid.NewGuid().ToString("N"));
            System.IO.File.WriteAllText(path, content);
            return path;
        }

        private sealed class FixedMode : IFileModeProbe
        {
            private readonly int mode;
            private readonly bool known;

            public FixedMode(int mode, bool known = true)
            {
                this.mode = mode;
                this.known = known;
            }

            public bool TryGetMode(string path, out int m)
            {
                m = mode;
                return known;
            }
        }

        [Test]
        public void ClusterSecrets_File_PermissionsAreChecked_NotLogged_AndNeverLoadedWhenTooOpen()
        {
            string k1 = Hex.Encode(K1);
            string path = TempFile("k1 " + k1 + "\n");
            try
            {
                Assert.IsFalse(ClusterSecrets.TryLoadFile(path, out ClusterSecrets none, out string problem, new FixedMode(Convert.ToInt32("644", 8))), "group/other readable: refused");
                Assert.IsNull(none);
                StringAssert.Contains("owner-only", problem);
                StringAssert.DoesNotContain(k1, problem);
                StringAssert.DoesNotContain(path, problem, "the problem names no path");
                Assert.IsFalse(ClusterSecrets.TryLoadFile(path, out none, out problem, new FixedMode(Convert.ToInt32("640", 8))));
                Assert.IsFalse(ClusterSecrets.TryLoadFile(path, out none, out problem, new FixedMode(Convert.ToInt32("604", 8))));
                Assert.IsTrue(ClusterSecrets.TryLoadFile(path, out ClusterSecrets ok, out problem, new FixedMode(Convert.ToInt32("600", 8))), problem);
                Assert.IsTrue(ok.PermissionsVerified);
                Assert.IsTrue(ClusterSecrets.TryLoadFile(path, out ok, out problem, new FixedMode(Convert.ToInt32("400", 8))), problem);
                Assert.IsTrue(ClusterSecrets.TryLoadFile(path, out ok, out problem, new FixedMode(Convert.ToInt32("644", 8)), allowInsecurePermissions: true), "a development convenience, explicit");
                Assert.IsTrue(ClusterSecrets.TryLoadFile(path, out ok, out problem, new FixedMode(0, known: false)), "where the mode cannot be read the file loads...");
                Assert.IsFalse(ok.PermissionsVerified, "...and says that it could not verify");
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Test]
        public void ClusterSecrets_File_TheRealProbeSeesTheRealMode_AndTheLoaderTightensIt()
        {
            if (!(Environment.OSVersion.Platform == PlatformID.Unix))
                Assert.Ignore("Unix permissions only");
            string path = TempFile("k1 " + Hex.Encode(K1) + "\n");
            try
            {
                // File.SetUnixFileMode is .NET 7+: reached by reflection so that this file also type-checks against the Unity profile
                Type modeType = typeof(System.IO.File).Assembly.GetType(string.Concat("System.IO.Unix", "FileMode"));
                System.Reflection.MethodInfo set = modeType == null ? null : typeof(System.IO.File).GetMethod("SetUnixFileMode", new[] { typeof(string), modeType });
                if (set == null)
                    Assert.Ignore("this runtime cannot set Unix file modes");
                set.Invoke(null, new object[] { path, Enum.ToObject(modeType, Convert.ToInt32("666", 8)) });
                Assert.IsTrue(ReflectionFileModeProbe.Instance.TryGetMode(path, out int mode));
                Assert.AreEqual(Convert.ToInt32("666", 8), mode);
                // TryRestrict tightens a file of ours to 0600 before the check, so a normal operator mistake is repaired, not refused
                Assert.IsTrue(ClusterSecrets.TryLoadFile(path, out ClusterSecrets s, out string problem), problem);
                Assert.IsTrue(s.PermissionsVerified);
                Assert.IsTrue(ReflectionFileModeProbe.Instance.TryGetMode(path, out mode));
                Assert.AreEqual(0, mode & 0x3F, "no group or other bits are left");
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Test]
        public void ClusterSecrets_File_MissingOversizedAndNonTextFilesAreRefused()
        {
            Assert.IsFalse(ClusterSecrets.TryLoadFile(null, out _, out string p1));
            Assert.IsNotEmpty(p1);
            Assert.IsFalse(ClusterSecrets.TryLoadFile("/nonexistent/" + Guid.NewGuid().ToString("N"), out _, out string p2));
            string big = TempFile(new string('#', 5000));
            string binary = TempFile("x");
            try
            {
                Assert.IsFalse(ClusterSecrets.TryLoadFile(big, out _, out string p3, new FixedMode(Convert.ToInt32("600", 8))));
                StringAssert.Contains("larger", p3);
                System.IO.File.WriteAllBytes(binary, new byte[] { 0xFF, 0xFE, 0xFD, 0x80 });
                Assert.IsFalse(ClusterSecrets.TryLoadFile(binary, out _, out string p4, new FixedMode(Convert.ToInt32("600", 8))));
                StringAssert.Contains("not text", p4);
            }
            finally
            {
                System.IO.File.Delete(big);
                System.IO.File.Delete(binary);
            }
        }

        [Test]
        public void NodeCredentials_TextRoundTrip_AndTheSecretIsInNoStringButToText()
        {
            byte[] ns = Hex.Decode(Vectors[0].NodeSecretHex);
            NodeCredentials c = NodeCredentials.Create("city-1", NodeRole.City, 7, "k1", ns);
            string text = c.ToText();
            Assert.AreEqual("smnode1:city-1:city:7:k1:" + Vectors[0].NodeSecretHex, text);
            Assert.IsTrue(NodeCredentials.TryParse("  " + text + "\n", out NodeCredentials back, out string problem), problem);
            Assert.AreEqual("city-1", back.NodeId);
            Assert.AreEqual(NodeRole.City, back.Role);
            Assert.AreEqual(7u, back.Serial);
            Assert.AreEqual("k1", back.Kid);
            CollectionAssert.AreEqual(c.ComputeProof(Vectors[0].Binding), back.ComputeProof(Vectors[0].Binding));
            StringAssert.DoesNotContain(Vectors[0].NodeSecretHex, c.ToString());
            StringAssert.DoesNotContain(Vectors[0].NodeSecretHex, back.ToString());
            Assert.Throws<ArgumentException>(() => NodeCredentials.Create("city-1", NodeRole.None, 7, "k1", ns));
            Assert.Throws<ArgumentException>(() => NodeCredentials.Create("city-1", NodeRole.City, 7, "k1", new byte[5]));
            Assert.Throws<ArgumentException>(() => NodeCredentials.Create("bad id", NodeRole.City, 7, "k1", ns));
        }

        [Test]
        public void NodeCredentials_Parse_RefusesMalformedText_WithoutEchoingTheSecret()
        {
            string sec = Vectors[0].NodeSecretHex;
            string[] bad =
            {
                null, "", "city-1:city:7:k1:" + sec, "smnode1:city-1:city:7:k1", "smnode1:city-1:city:7:k1:" + sec + ":x", "smnode1:bad id:city:7:k1:" + sec,
                "smnode1:city-1:City:7:k1:" + sec, "smnode1:city-1:hub:7:k1:" + sec, "smnode1:city-1:city:-1:k1:" + sec, "smnode1:city-1:city:4294967296:k1:" + sec,
                "smnode1:city-1:city::k1:" + sec, "smnode1:city-1:city:7:k 1:" + sec, "smnode1:city-1:city:7:k1:" + sec.Substring(2), "smnode1:city-1:city:7:k1:" + new string('z', 64),
                "smnode1:city-1:city:99999999999:k1:" + sec,
            };
            foreach (string t in bad)
            {
                Assert.IsFalse(NodeCredentials.TryParse(t, out NodeCredentials c, out string problem), "[" + t + "]");
                Assert.IsNull(c);
                Assert.IsNotEmpty(problem);
                StringAssert.DoesNotContain(sec, problem);
            }
        }

        [Test]
        public void NodeCredentials_TryLoad_FileWithOwnerOnlyPermissions_AndTheEnvironmentOnlyInADevelopmentLauncher()
        {
            string sec = Vectors[0].NodeSecretHex;
            string text = "smnode1:city-1:city:7:k1:" + sec;
            Assert.IsFalse(NodeCredentials.TryLoad(n => n == "SM_NODE" ? text : null, "SM_NODE", null, out NodeCredentials c, out string problem), "the environment is not a source of node secrets (DESIGN2 section 7)");
            StringAssert.DoesNotContain(sec, problem);
            Assert.IsTrue(NodeCredentials.TryLoad(n => n == "SM_NODE" ? text : null, "SM_NODE", null, out c, out problem, null, false, allowDevelopmentEnvironment: true), problem);
            Assert.AreEqual("city-1", c.NodeId);

            string path = TempFile("# a node\n\n" + text + "\n");
            try
            {
                Assert.IsTrue(NodeCredentials.TryLoad(n => null, "SM_NODE", path, out c, out problem, new FixedMode(Convert.ToInt32("600", 8))), problem);
                Assert.IsFalse(NodeCredentials.TryLoad(n => null, "SM_NODE", path, out c, out problem, new FixedMode(Convert.ToInt32("664", 8))));
                StringAssert.DoesNotContain(sec, problem);
                Assert.IsTrue(NodeCredentials.TryLoad(n => null, "SM_NODE", path, out c, out problem, new FixedMode(Convert.ToInt32("664", 8)), true));
                // in a development launcher the environment wins even when a file exists; otherwise it is ignored and the file is used
                Assert.IsTrue(NodeCredentials.TryLoad(n => text.Replace("city-1", "city-2"), "SM_NODE", path, out c, out problem, new FixedMode(Convert.ToInt32("600", 8)), false, allowDevelopmentEnvironment: true));
                Assert.AreEqual("city-2", c.NodeId);
                Assert.IsTrue(NodeCredentials.TryLoad(n => text.Replace("city-1", "city-2"), "SM_NODE", path, out c, out problem, new FixedMode(Convert.ToInt32("600", 8))));
                Assert.AreEqual("city-1", c.NodeId);
            }
            finally
            {
                System.IO.File.Delete(path);
            }
            Assert.IsFalse(NodeCredentials.TryLoad(n => null, "SM_NODE", "/nonexistent/" + Guid.NewGuid().ToString("N"), out c, out problem));
            StringAssert.Contains("SM_NODE", problem);
            string empty = TempFile("# only a comment\n");
            try
            {
                Assert.IsFalse(NodeCredentials.TryLoad(n => null, "SM_NODE", empty, out c, out problem, new FixedMode(Convert.ToInt32("600", 8))));
            }
            finally
            {
                System.IO.File.Delete(empty);
            }
        }

        [Test]
        public void Canary_NoSecretAppearsInAnyExceptionOrProblemTextOfTheAuthPaths()
        {
            string marker = "c4n4ry" + Guid.NewGuid().ToString("N");
            byte[] secret = Encoding.ASCII.GetBytes(marker.PadRight(32, 'x').Substring(0, 32));
            string secretHex = Hex.Encode(secret);
            var texts = new List<string>();
            texts.Add(secretHex + " " + secretHex);
            texts.Add("k1 " + secretHex + secretHex);
            texts.Add("k1 " + secretHex + "zz");
            foreach (string t in texts)
            {
                ClusterSecrets.TryParse(t, out _, out string problem);
                StringAssert.DoesNotContain(marker, problem);
                StringAssert.DoesNotContain(secretHex, problem);
            }
            ClusterSecrets s = ClusterSecrets.Create("k1", secret);
            StringAssert.DoesNotContain(secretHex, s.ToString());
            byte[] ns = s.DeriveNodeSecret("k1", "city-1", NodeRole.City, 1);
            NodeCredentials c = NodeCredentials.Create("city-1", NodeRole.City, 1, "k1", ns);
            StringAssert.DoesNotContain(Hex.Encode(ns), c.ToString());
            StringAssert.DoesNotContain(Hex.Encode(ns), SampleHello().ToString());
            try
            {
                NodeAuth.DeriveNodeSecret(secret, new string('x', 200), "city", 1);
            }
            catch (ArgumentException e)
            {
                StringAssert.DoesNotContain(marker, e.ToString());
            }
        }
    }

    internal static class NodeHelloTestExtensions
    {
        public static NodeHello WithKid(this NodeHello h, string kid)
        {
            h.Kid = kid;
            return h;
        }

        public static NodeHello WithProof(this NodeHello h, byte[] proof)
        {
            h.Proof = proof;
            return h;
        }
    }
}
#endif
