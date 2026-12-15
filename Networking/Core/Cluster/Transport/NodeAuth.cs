#if SM_CLUSTER
using System;
using System.Net;
using System.Text;
using System.Threading;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// Node authentication (CLUSTER_SPEC D2). Two HMAC-SHA256 steps:
    /// <code>
    /// nodeSecret = HMAC(clusterSecret[kid], "SMHUB1|node|" || LP(nodeId) || LP(role) || u32BE(serial))
    /// proof      = HMAC(nodeSecret,         "SMHUB1|auth|" || channelBinding || LP(nodeId) || LP(role) || u32BE(serial))
    /// </code>
    /// <c>LP(x)</c> is a 16 bit big-endian length and the ASCII bytes; the channel binding is the 32-byte final handshake hash of THIS secure channel (<see cref="SecureSession.ChannelBinding"/>), so a proof that was captured on one
    /// channel is useless on another. A node holds ONLY its node secret (the cluster secret stays on the hub), so a stolen node secret is good for that one node id, role and serial, nothing else; bumping the serial in the
    /// allow-list kills it. Comparisons are constant time.
    /// </summary>
    public static class NodeAuth
    {
        public const int SecretSize = 32;
        public const int ProofSize = 32;
        public const int BindingSize = 32;

        public const string NodeLabel = "SMHUB1|node|";
        public const string AuthLabel = "SMHUB1|auth|";

        private static long operations;

        /// <summary>How many HMACs this class computed in this process (a test reads it to prove that every failure path does the same work).</summary>
        public static long Operations => Interlocked.Read(ref operations);

        public static byte[] DeriveNodeSecret(byte[] clusterSecret, string nodeId, string role, uint serial)
        {
            if (clusterSecret == null || clusterSecret.Length != SecretSize)
                throw new ArgumentException("A cluster secret is 32 bytes.", nameof(clusterSecret));
            Interlocked.Increment(ref operations);
            return Hkdf.Hmac(clusterSecret, Encoding.ASCII.GetBytes(NodeLabel), Lp(nodeId, NodeIds.MaxNodeId), Lp(role, NodeIds.MaxRole), U32(serial));
        }

        public static byte[] ComputeProof(byte[] nodeSecret, byte[] channelBinding, string nodeId, string role, uint serial)
        {
            if (nodeSecret == null || nodeSecret.Length != SecretSize)
                throw new ArgumentException("A node secret is 32 bytes.", nameof(nodeSecret));
            if (channelBinding == null || channelBinding.Length != BindingSize)
                throw new ArgumentException("A channel binding is 32 bytes.", nameof(channelBinding));
            Interlocked.Increment(ref operations);
            return Hkdf.Hmac(nodeSecret, Encoding.ASCII.GetBytes(AuthLabel), channelBinding, Lp(nodeId, NodeIds.MaxNodeId), Lp(role, NodeIds.MaxRole), U32(serial));
        }

        /// <summary>True when <paramref name="proof"/> is the proof of exactly this identity on exactly this channel. Constant time in the proof's content.</summary>
        public static bool VerifyProof(byte[] nodeSecret, byte[] channelBinding, string nodeId, string role, uint serial, byte[] proof)
        {
            byte[] expected = ComputeProof(nodeSecret, channelBinding, nodeId, role, serial);
            bool ok = ConstantTime.AreEqual(expected, proof);
            Array.Clear(expected, 0, expected.Length);
            return ok;
        }

        private static byte[] Lp(string text, int maxChars)
        {
            if (text == null || text.Length > maxChars)
                throw new ArgumentException("An identifier is too long.");
            for (int i = 0; i < text.Length; i++)
                if (text[i] < 0x20 || text[i] > 0x7e)
                    throw new ArgumentException("An identifier must be printable ASCII.");
            var b = new byte[2 + text.Length];
            b[0] = (byte)(text.Length >> 8);
            b[1] = (byte)text.Length;
            for (int i = 0; i < text.Length; i++)
                b[2 + i] = (byte)text[i];
            return b;
        }

        private static byte[] U32(uint v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
    }

    /// <summary>Why the hub refused to authenticate a node. Only the log and the metric see it: the wire says <c>Reject{Auth}</c> for all of them.</summary>
    public enum AuthFailure
    {
        None = 0,
        UnknownNode,
        RoleMismatch,
        SerialMismatch,
        Revoked,
        SourceAddress,
        UnknownKid,
        BadProof,
    }

    /// <summary>
    /// The hub's check of a NodeHello. Every call does the SAME work whatever is wrong (the node secret is derived and the proof computed and compared even for an unknown node or an unknown key id, with a dummy secret), and all
    /// conditions are evaluated before any decision, so how long the answer takes does not tell an attacker which part of the claim was wrong.
    /// </summary>
    public sealed class NodeAuthenticator
    {
        private readonly ClusterSecrets secrets;
        private readonly byte[] dummySecret = SystemRandom.Bytes(NodeAuth.SecretSize);

        public NodeAuthenticator(ClusterSecrets secrets)
        {
            this.secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
        }

        /// <param name="list">The allow-list snapshot to check against (one atomic read of the holder).</param>
        /// <param name="hello">The decoded NodeHello (its fields have the right alphabet and length; nothing else is known).</param>
        /// <param name="channelBinding">THIS channel's binding.</param>
        /// <param name="prologueRole">The role whose prologue the handshake succeeded with: the NodeHello must claim the same role.</param>
        /// <param name="remote">The source address of the connection.</param>
        public AuthFailure Verify(NodeAllowListSnapshot list, NodeHello hello, byte[] channelBinding, NodeRole prologueRole, IPAddress remote, out NodeEntry entry, out bool kidIsCurrent)
        {
            entry = null;
            kidIsCurrent = false;
            if (list == null || hello == null || channelBinding == null)
                return AuthFailure.BadProof;
            bool known = list.TryGet(hello.NodeId, out NodeEntry e);
            bool roleParsed = NodeRoles.TryParse(hello.Role, out NodeRole claimedRole);
            bool roleOk = roleParsed && known && claimedRole == prologueRole && e.Role == claimedRole;
            bool serialOk = known && e.Serial == hello.Serial;
            bool revoked = !known || e.Revoked;
            bool sourceOk = known && e.AllowsAddress(remote);
            bool kidOk = secrets.TryGetSecret(hello.Kid, out byte[] clusterSecret);
            byte[] secret = kidOk ? clusterSecret : dummySecret;

            byte[] nodeSecret = NodeAuth.DeriveNodeSecret(secret, hello.NodeId, hello.Role, hello.Serial);
            bool proofOk = NodeAuth.VerifyProof(nodeSecret, channelBinding, hello.NodeId, hello.Role, hello.Serial, hello.Proof);
            Array.Clear(nodeSecret, 0, nodeSecret.Length);

            if (!known)
                return AuthFailure.UnknownNode;
            if (!roleOk)
                return AuthFailure.RoleMismatch;
            if (!serialOk)
                return AuthFailure.SerialMismatch;
            if (revoked)
                return AuthFailure.Revoked;
            if (!sourceOk)
                return AuthFailure.SourceAddress;
            if (!kidOk)
                return AuthFailure.UnknownKid;
            if (!proofOk)
                return AuthFailure.BadProof;
            entry = e;
            kidIsCurrent = secrets.IsCurrent(hello.Kid);
            return AuthFailure.None;
        }

        /// <summary>The wire reason for a refusal: always <see cref="RejectReason.Auth"/> (one generic reason for every cause).</summary>
        public static RejectReason WireReason(AuthFailure failure) => RejectReason.Auth;

        /// <summary>The metric label for a refusal.</summary>
        public static NodeRejectReason MetricReason(AuthFailure failure)
        {
            switch (failure)
            {
                case AuthFailure.UnknownNode: return NodeRejectReason.AuthUnknownNode;
                case AuthFailure.RoleMismatch: return NodeRejectReason.AuthRole;
                case AuthFailure.SerialMismatch: return NodeRejectReason.AuthSerial;
                case AuthFailure.Revoked: return NodeRejectReason.AuthRevoked;
                case AuthFailure.SourceAddress: return NodeRejectReason.AuthSource;
                case AuthFailure.UnknownKid: return NodeRejectReason.AuthKid;
                default: return NodeRejectReason.AuthProof;
            }
        }
    }
}
#endif
