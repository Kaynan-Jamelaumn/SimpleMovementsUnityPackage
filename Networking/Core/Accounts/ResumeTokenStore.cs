using System;
using System.Collections.Generic;

namespace GameNet.Accounts
{
    /// <summary>
    /// Where a client keeps the resume token the server gave it, per SERVER KEY FINGERPRINT (<see cref="AccountClient.ServerFingerprint"/>): a token is only ever offered to the server whose verified key it was issued under.
    /// The pure client only talks to this interface; the Unity side supplies storage (the platform's protected store where there is one; otherwise a file the player can read and nobody else, see the documentation).
    /// A resume token is a SECRET (whoever holds it, on the network it was bound to, is logged in as the player until it is rotated): implementations must keep it out of logs and cloud backups where they can.
    /// <para>Every method must COPY: the client zeroes the arrays it passes and the arrays it gets back after use. Methods are called on the thread that drives the client; they must not throw (the client swallows an exception: a
    /// store that fails only means the player types the password next time).</para>
    /// </summary>
    public interface IResumeTokenStore
    {
        /// <summary>The token stored for this server, or null when there is none.</summary>
        byte[] Load(string serverKeyFingerprint);

        /// <summary>Stores (replacing) the token for this server.</summary>
        void Save(string serverKeyFingerprint, byte[] token);

        /// <summary>Forgets the token for this server.</summary>
        void Clear(string serverKeyFingerprint);
    }

    /// <summary>A store that lives as long as the process (tests, a host's own client, a game that does not want to remember anyone between runs). Bounded: at most <see cref="MaxServers"/> servers.</summary>
    public sealed class MemoryResumeTokenStore : IResumeTokenStore
    {
        public const int MaxServers = 16;
        private readonly Dictionary<string, byte[]> tokens = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly object gate = new object();

        public int Count
        {
            get
            {
                lock (gate)
                    return tokens.Count;
            }
        }

        public byte[] Load(string serverKeyFingerprint)
        {
            lock (gate)
                return serverKeyFingerprint != null && tokens.TryGetValue(serverKeyFingerprint, out byte[] t) ? (byte[])t.Clone() : null;
        }

        public void Save(string serverKeyFingerprint, byte[] token)
        {
            if (string.IsNullOrEmpty(serverKeyFingerprint) || token == null || token.Length != AccountLimits.ResumeTokenBytes)
                return;
            lock (gate)
            {
                if (!tokens.ContainsKey(serverKeyFingerprint) && tokens.Count >= MaxServers)
                    return; // a bounded table: a hostile list of servers cannot grow it
                if (tokens.TryGetValue(serverKeyFingerprint, out byte[] old))
                    Array.Clear(old, 0, old.Length);
                tokens[serverKeyFingerprint] = (byte[])token.Clone();
            }
        }

        public void Clear(string serverKeyFingerprint)
        {
            lock (gate)
            {
                if (serverKeyFingerprint != null && tokens.TryGetValue(serverKeyFingerprint, out byte[] old))
                {
                    Array.Clear(old, 0, old.Length);
                    tokens.Remove(serverKeyFingerprint);
                }
            }
        }
    }
}
