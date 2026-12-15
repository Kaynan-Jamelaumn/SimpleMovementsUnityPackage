#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Threading;

namespace GameNet.Cluster
{
    /// <summary>
    /// The set of characters that are INERT: handed off (or about to be) and no longer allowed to act. It is read from the network thread (the RPC guard asks <see cref="IsInertConn"/> for every call a client makes), so it is thread safe;
    /// the common case (nobody is inert) is answered without taking the lock.
    /// <para>Threading: every member may be called from any thread. Reads are cheap; writes take one lock.</para>
    /// </summary>
    public sealed class InertRegistry
    {
        private readonly object gate = new object();
        private readonly Dictionary<string, long> connById = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<long, int> inertOnConn = new Dictionary<long, int>();   // how many inert characters ride one connection (not 1:1: exiting one must keep the others gated)
        private int count;

        public int Count => Volatile.Read(ref count);

        private void Hold(long connKey)
        {
            inertOnConn.TryGetValue(connKey, out int n);
            inertOnConn[connKey] = n + 1;
        }

        private void Release(long connKey)
        {
            if (!inertOnConn.TryGetValue(connKey, out int n))
                return;
            if (n <= 1)
                inertOnConn.Remove(connKey);
            else
                inertOnConn[connKey] = n - 1;
        }

        /// <summary>Makes the character (and its connection) inert. True when it was not inert before. A null or empty id changes nothing.</summary>
        public bool Enter(string characterId, long connKey)
        {
            if (string.IsNullOrEmpty(characterId))
                return false;
            lock (gate)
            {
                if (connById.TryGetValue(characterId, out long old))
                {
                    if (old != connKey)
                    {
                        Release(old);
                        connById[characterId] = connKey;
                        Hold(connKey);
                    }
                    return false;
                }
                connById[characterId] = connKey;
                Hold(connKey);
                Volatile.Write(ref count, connById.Count);
                return true;
            }
        }

        /// <summary>Ends the inert state. True when the character was inert.</summary>
        public bool Exit(string characterId)
        {
            if (string.IsNullOrEmpty(characterId) || Volatile.Read(ref count) == 0)
                return false;
            lock (gate)
            {
                if (!connById.TryGetValue(characterId, out long key))
                    return false;
                connById.Remove(characterId);
                Release(key);
                Volatile.Write(ref count, connById.Count);
                return true;
            }
        }

        public bool IsInert(string characterId)
        {
            if (string.IsNullOrEmpty(characterId) || Volatile.Read(ref count) == 0)
                return false;
            lock (gate)
                return connById.ContainsKey(characterId);
        }

        /// <summary>Is the connection of an inert character? (what the RPC guard asks)</summary>
        public bool IsInertConn(long connKey)
        {
            if (Volatile.Read(ref count) == 0)
                return false;
            lock (gate)
                return inertOnConn.ContainsKey(connKey);
        }

        public void Clear()
        {
            lock (gate)
            {
                connById.Clear();
                inertOnConn.Clear();
                Volatile.Write(ref count, 0);
            }
        }
    }
}
#endif
