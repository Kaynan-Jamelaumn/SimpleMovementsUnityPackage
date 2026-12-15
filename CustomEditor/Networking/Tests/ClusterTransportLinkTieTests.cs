#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER
using System;
using System.Linq;
using GameNet.Cluster;
using GameNet.Security;
using NUnit.Framework;

namespace GameNet.Tests
{
    /// <summary>
    /// The transport (handshake, framing, chunking, sockets) and the link message set (the Link folder) are built separately; these tests are the seams that keep them from drifting apart: one protocol version, one build id rule, one
    /// set of limits, the same role names.
    /// </summary>
    public class ClusterTransportLinkTieTests
    {
        [Test]
        public void TheTransportUsesTheLinksProtocolVersionAndBuildId_AsItsSingleSource()
        {
            var o = new SecureTcpOptions();
            Assert.AreEqual(ClusterProtocol.ProtocolVersion, o.ProtocolVersion);
            Assert.AreEqual(BuildId.Current, o.BuildId);
            Assert.DoesNotThrow(() => o.Validate());
            Assert.IsTrue(NodeIds.IsBuildId(o.BuildId));
        }

        [Test]
        public void EveryBuildIdTheLinkCanMake_PassesTheHandshakesValidation()
        {
            var rng = new Random(11);
            const string alphabet = "abcXYZ019.:_+-/ \té中!@#$%^&*()";
            for (int i = 0; i < 5000; i++)
            {
                int n = rng.Next(0, 90);
                var chars = new char[n];
                for (int k = 0; k < n; k++)
                    chars[k] = alphabet[rng.Next(alphabet.Length)];
                string s = BuildId.Sanitize(new string(chars));
                Assert.LessOrEqual(s.Length, NodeIds.MaxBuildId);
                if (s.Length > 0)
                    Assert.IsTrue(NodeIds.IsBuildId(s), "[" + s + "] is a build id the link makes, so the NodeHello must accept it");
            }
            foreach (string fallback in new[] { BuildId.Resolve(null, null), BuildId.Resolve("", "1.0.0"), BuildId.Resolve("rel-2026.11:3", null), BuildId.Resolve(null, "2.3.4+abcdef") })
                Assert.IsTrue(NodeIds.IsBuildId(fallback), fallback);
        }

        [Test]
        public void TheSharedLimitsAgree()
        {
            Assert.AreEqual(ClusterLimits.MaxMessageBytes, LinkLimits.DefaultMaxMessageBytes);
            Assert.AreEqual(ClusterLimits.MaxIdChars, NodeIds.MaxNodeId);
            Assert.AreEqual(ClusterLimits.MaxBuildIdChars, NodeIds.MaxBuildId);
            Assert.AreEqual(ClusterLimits.HexIdChars, NodeIds.IncarnationChars);
            Assert.AreEqual(SecureChannelProtocol.MaxPlaintext, LinkLimits.RecordMax);
            Assert.AreEqual(ClusterLimits.MaxToClientFrameBytes, SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead);
            Assert.LessOrEqual(ClusterLimits.MaxToClientFrameBytes + 64, ClusterLimits.MaxMessageBytes);
            Assert.GreaterOrEqual(ClusterLimits.MaxMessageBytes, LinkLimits.MinMaxMessageBytes);
            Assert.LessOrEqual(ClusterLimits.MaxMessageBytes, LinkLimits.CeilingMaxMessageBytes);
            // a message of the largest legal size is carried by the number of chunks the receiver accepts
            int chunks = LinkLimits.ChunksFor(ClusterLimits.MaxMessageBytes);
            Assert.LessOrEqual(chunks, ushort.MaxValue);
        }

        [Test]
        public void TheNodeRoleNamesAreTheLinkRoleNames_SoTheHubCanMapOneToTheOther()
        {
            foreach (NodeRole r in NodeRoles.All)
            {
                Assert.IsTrue(Enum.TryParse(NodeRoles.Name(r), true, out LinkRole link), NodeRoles.Name(r));
                Assert.IsTrue(LinkAcl.IsSingleRole(link));
            }
            Assert.AreEqual(3, NodeRoles.All.Length, "city, dungeon, zone");
            Assert.AreEqual(3, Enum.GetValues(typeof(LinkRole)).Cast<LinkRole>().Count(x => LinkAcl.IsSingleRole(x)));
        }

        [Test]
        public void ReservedHandshakeOpcodesAreNeverAcceptedOnAnEstablishedLink_ByAnyRole()
        {
            foreach (NodeRole r in NodeRoles.All)
            {
                Enum.TryParse(NodeRoles.Name(r), true, out LinkRole link);
                Assert.IsFalse(LinkAcl.Accepts(link, (byte)HandshakeOps.NodeHello), "NodeHello after Welcome is a protocol violation");
                Assert.IsFalse(LinkAcl.Accepts(link, (byte)HandshakeOps.Welcome));
                Assert.IsFalse(LinkAcl.Accepts(link, (byte)HandshakeOps.Reject));
                Assert.IsFalse(LinkAcl.Accepts(link, (byte)HandshakeOps.Shutdown), "Shutdown only travels from the hub");
            }
        }

        [Test]
        public void TheWelcomesAclVersion_IsTheLinkAclsVersion_AndFitsTheWire()
        {
            var w = new Welcome { NodeSessionId = 1, Generation = 1, AclVersion = (uint)LinkAcl.Version, HubInstanceId = "h", TLeaseMs = 45_000, TRenewMs = 15_000, THbMs = 2_000, TRpcMs = 5_000, MaxMessageBytes = (uint)ClusterLimits.MaxMessageBytes };
            Assert.AreEqual((uint)LinkAcl.Version, HandshakeCodec.DecodeWelcome(HandshakeCodec.Encode(w)).AclVersion);
            Assert.IsTrue(w.TryValidate(out string problem), problem);
        }
    }
}
#endif
