#if SM_CLUSTER
using System;
using System.Reflection;
using System.Text;

namespace GameNet.Cluster
{
    /// <summary>
    /// The version of the node link protocol: the SINGLE source for the handshake (<c>NodeHello.protocolVersion</c>). A node and a hub must agree on it AND on <see cref="BuildId"/> (no N-1).
    /// <para><b>Changing the bytes of ANY message of the Link folder means bumping <see cref="ProtocolVersion"/></b>: the golden-bytes tests freeze the encodings and a second test ties the digest of those bytes
    /// to this number, so the two cannot move apart. (The opcode table and the ACL carry their own digests, see <see cref="LinkAcl.Version"/>.)</para>
    /// </summary>
    public static class ClusterProtocol
    {
        /// <summary>
        /// History: 1 = the first post-auth message set; 2 = spec section O (AllocateRun, RunReady, RunEnded, PrepareRun with maxPlayers, BeginTransfer destRole, BeginTransfer result runId, GatewayEvent runId);
        /// 3 = the verification round: EnterResult carries a closed reason code instead of node-written text, AllocateRun carries no capacity (the hub's), run ids are at most 56 characters, a lease grant may carry a lease that
        /// has run out, one canonical byte spelling per message, section text without U+0000, the class of a Response, Resolved and NodeReport depends on their size, a ResolveRequest travels in the class of its request.
        /// </summary>
        public const ushort ProtocolVersion = 3;

        public const int MaxBuildIdChars = ClusterLimits.MaxBuildIdChars;
    }

    /// <summary>
    /// The build id both ends of a link must share (a string of at most <see cref="ClusterProtocol.MaxBuildIdChars"/> characters). Where it comes from, in this order:
    /// <list type="number">
    /// <item>the environment variable <see cref="EnvironmentVariable"/> (what an operator or a build pipeline sets: the same value for the hub and every node of one release);</item>
    /// <item>the assembly's informational version, but only when the build stamped one deliberately (the SDK's default <c>1.0.0</c> says nothing and a Unity player has none);</item>
    /// <item>otherwise <c>p</c> + the protocol version, so that a quick local run (hub and nodes built from the same sources) agrees without any setup.</item>
    /// </list>
    /// Characters outside letters, digits and <c>. _ + : -</c> become <c>_</c>; the value is cut to the maximum. A production deployment must set the variable on the hub AND on every node.
    /// </summary>
    public static class BuildId
    {
        public const string EnvironmentVariable = "SM_BUILD_ID";

        /// <summary>The id used when nothing else is available: <c>p</c> + the protocol version. It says nothing about the code, so two different builds of one protocol version carry the SAME id: it is only good for a quick local run.</summary>
        public static string FallbackId => "p" + ClusterProtocol.ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Is <paramref name="buildId"/> the protocol-version fallback? A production deployment must refuse to start on it (the "same build" rule is only as strong as the id: set <see cref="EnvironmentVariable"/> on the hub and on every node).</summary>
        public static bool IsFallback(string buildId) => string.Equals(buildId, FallbackId, StringComparison.Ordinal);

        /// <summary>The id of this process is the fallback (see <see cref="IsFallback"/>).</summary>
        public static bool CurrentIsFallback => IsFallback(Current);

        private static readonly object Gate = new object();
        private static string cached;

        /// <summary>The build id of this process (never empty, never longer than the maximum).</summary>
        public static string Current
        {
            get
            {
                lock (Gate)
                {
                    if (cached == null)
                        cached = Resolve(ReadEnvironment(), ReadAssemblyVersion());
                    return cached;
                }
            }
        }

        /// <summary>Forgets the cached value (the next read looks again). For tests and tools that change the environment.</summary>
        public static void Reset()
        {
            lock (Gate)
                cached = null;
        }

        /// <summary>The pure rule: the first usable of <paramref name="environmentValue"/>, <paramref name="assemblyVersion"/> (not the SDK default), then the protocol-version fallback.</summary>
        public static string Resolve(string environmentValue, string assemblyVersion)
        {
            string s = Sanitize(environmentValue);
            if (s.Length > 0)
                return s;
            if (!IsSdkDefault(assemblyVersion))
            {
                s = Sanitize(assemblyVersion);
                if (s.Length > 0)
                    return s;
            }
            return FallbackId;
        }

        /// <summary>Letters, digits and <c>. _ + : -</c> are kept, anything else becomes <c>_</c>; surrounding white space is dropped and the result is cut to <see cref="ClusterProtocol.MaxBuildIdChars"/>. "" when nothing is left.</summary>
        public static string Sanitize(string raw)
        {
            if (string.IsNullOrEmpty(raw))
                return "";
            string t = raw.Trim();
            if (t.Length == 0)
                return "";
            int n = Math.Min(t.Length, ClusterProtocol.MaxBuildIdChars);
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++)
            {
                char c = t[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '+' || c == ':' || c == '-';
                sb.Append(ok ? c : '_');
            }
            return sb.ToString();
        }

        private static bool IsSdkDefault(string version)
        {
            string v = (version ?? "").Trim();
            return v.Length == 0 || v == "1.0.0" || v == "1.0.0.0" || v == "0.0.0" || v == "0.0.0.0";
        }

        private static string ReadEnvironment()
        {
            try
            {
                return Environment.GetEnvironmentVariable(EnvironmentVariable);
            }
            catch (Exception)
            {
                return null; // a sandbox that refuses to read the environment: fall through to the other sources
            }
        }

        private static string ReadAssemblyVersion()
        {
            try
            {
                Assembly a = typeof(BuildId).Assembly;
                object[] attributes = a.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (attributes != null && attributes.Length > 0)
                    return ((AssemblyInformationalVersionAttribute)attributes[0]).InformationalVersion;
            }
            catch (Exception)
            {
                // no attribute, no reflection: the fallback applies
            }
            return null;
        }
    }
}
#endif
