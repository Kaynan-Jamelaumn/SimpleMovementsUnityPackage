#if FISHNET
using System;
using System.Reflection;
using FishNet.Connection;
using GameNet.Security;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// Reads where a connection comes from, for the connection guard's per-address limits and bans. The network library's API for this has moved between versions, so it is looked
    /// up once by name (<c>Networking/link.xml</c> keeps it from being stripped); when it cannot be found every connection reports an empty address ("unknown"). The guard files all of those under
    /// ONE shared, limited pool (never an exemption: an unreadable address used to be treated like loopback) and counts them in a loud metric, and <see cref="UnknownCount"/> feeds the server's health
    /// checks, so a library change cannot silently switch the per-address protections off. Nothing here can stop a game from running.
    /// <para>This class only READS the text. Turning it into a key (port, brackets, zone id, IPv4-mapped form, an IPv6 /64) is done in one place, <see cref="AddressKey"/>, the same on every platform.</para>
    /// </summary>
    public static class ConnectionAddress
    {
        private static MethodInfo getAddress;
        private static bool searched;
        private static bool warned;
        private static bool confirmed;
        private static long unknownCount;
        private static long loopbackClaims;
        private static bool warnedLoopback;

        /// <summary>How many connections had an address that could not be read (a metric and a health signal: per-address limits and bans do not work for them).</summary>
        public static long UnknownCount => unknownCount;

        /// <summary>How many connections that are NOT the host's own client reported a loopback address (every client behind a local reverse proxy, a TLS terminator or a tunnel looks like this: they share one pooled limit and per-address bans cannot work for them).</summary>
        public static long LoopbackClaimCount => loopbackClaims;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            getAddress = null;
            searched = false;
            warned = false;
            confirmed = false;
            unknownCount = 0;
            loopbackClaims = 0;
            warnedLoopback = false;
        }

        /// <summary>
        /// The remote address of <paramref name="conn"/> as text, in whatever form the library uses ("203.0.113.7", an IPv6 address, with or without a port), "127.0.0.1" for the host's own client, "" when it cannot be read.
        /// Being the host's own client is a FLAG of the connection (<c>conn.IsLocalClient</c>), which the caller passes to the gateway separately: no address text, however it is spelled, makes a connection exempt.
        /// </summary>
        public static string Of(NetworkConnection conn)
        {
            if (conn == null)
                return "";
            if (conn.IsLocalClient)
                return "127.0.0.1";
            try
            {
                if (!searched)
                {
                    searched = true;
                    getAddress = typeof(NetworkConnection).GetMethod("GetAddress", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
                }
                if (getAddress == null)
                    return Unknown();
                string text = getAddress.Invoke(conn, null) as string;
                string clean = Clean(text);
                if (AddressKey.Parse(clean).Kind == AddressKind.Unknown)
                    return Unknown(); // empty, too long or not an address at all
                if (AddressKey.Parse(clean).Kind == AddressKind.Loopback)
                    NoteLoopbackClaim(clean);
                if (!confirmed)
                {
                    confirmed = true;
                    Debug.Log("[Security] The address of connected clients can be read (first one: " + clean + "): per-address limits and bans are active.");
                }
                return clean;
            }
            catch (Exception)
            {
                return Unknown();
            }
        }

        /// <summary>A client that is not the host's own reports 127.x or ::1: behind a local proxy every client does. Counted, and said once, loudly, when several have.</summary>
        private static void NoteLoopbackClaim(string text)
        {
            loopbackClaims++;
            if (!warnedLoopback && loopbackClaims >= 4)
            {
                warnedLoopback = true;
                Debug.LogWarning("[Security] Several clients that are not the host's own report the loopback address (" + text + "). Behind a local reverse proxy, a TLS terminator or a tunnel every client looks like this: they all share ONE pooled limit " +
                                 "and per-address limits and bans cannot work for them. Forward the real client address to the game server, or accept the pooled limits.");
            }
        }

        private static string Unknown()
        {
            unknownCount++;
            if (!warned)
            {
                warned = true;
                Debug.LogWarning("[Security] The address of a connection could not be read from the network library, so every such client shares ONE 'unknown' address with its own, limited pool. Per-address limits and bans cannot work for them until this is fixed.");
            }
            return "";
        }

        /// <summary>The address text, trimmed and bounded (an empty or over-long text becomes ""). It is NOT parsed or normalised here: <see cref="AddressKey"/> does that, for every table, the same way everywhere.</summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            text = text.Trim();
            return text.Length > AddressKey.MaxLength ? "" : text;
        }
    }
}
#endif
