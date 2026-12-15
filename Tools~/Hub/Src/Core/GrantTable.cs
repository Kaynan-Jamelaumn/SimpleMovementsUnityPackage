using System;
using System.Collections.Generic;

namespace GameNet.Hub
{
    /// <summary>
    /// Permission for ONE client connection of ONE node incarnation to take ONE character (spec G1, DESIGN2 4.6). Made by the hub when the account service decided that the client may play the character; the node never makes or changes one, and the account
    /// used for the lease comes from here, never from the node. Single-use: consumed atomically with the lease it pays for.
    /// </summary>
    public sealed class HubGrant
    {
        /// <summary>The hub's id of the grant (what a <c>GatewayEvent{EnterWorld}</c> carries as <c>grantId</c>). Never 0, never reused in a hub process.</summary>
        public ulong Id { get; internal set; }
        /// <summary>The authenticated link the client's connection lives on: a grant dies with its link.</summary>
        public ulong NodeSessionId { get; internal set; }
        public string NodeId { get; internal set; } = "";
        /// <summary>The node incarnation (a grant made for one process is useless to another).</summary>
        public string Incarnation { get; internal set; } = "";
        /// <summary>The node's key for the client connection: a grant dies with its connection.</summary>
        public long ConnKey { get; internal set; }
        /// <summary>The account that owns the character (the hub's own id; never shown to a node).</summary>
        public string AccountId { get; internal set; } = "";
        public string CharacterId { get; internal set; } = "";
        public long IssuedMs { get; internal set; }
        /// <summary>When the grant stops being usable (the hub's clock).</summary>
        public long ExpiresMs { get; internal set; }

        internal int State; // 0 outstanding, 1 reserved (a lease call is running), 2 consumed, 3 revoked or expired

        public override string ToString() => "grant " + Id + " (conn " + ConnKey + ")"; // no account, no character: a log line must not link them
    }

    public enum GrantRefusal
    {
        None = 0,
        /// <summary>The account already has the most outstanding grants it may have (2).</summary>
        AccountLimit,
        /// <summary>The table is full (a bug or an attack upstream: it is bounded).</summary>
        TableFull,
        /// <summary>An argument is not acceptable (an empty id, an unknown link).</summary>
        Invalid,
    }

    /// <summary>The answer to <see cref="GrantTable.Issue"/>.</summary>
    public sealed class GrantIssue
    {
        public GrantRefusal Refusal { get; internal set; }
        public bool Issued => Refusal == GrantRefusal.None;
        public HubGrant Grant { get; internal set; }
        /// <summary>An older outstanding grant for the SAME character that this one replaced (the caller may tell its connection), or null.</summary>
        public HubGrant Replaced { get; internal set; }
    }

    /// <summary>
    /// The table of outstanding grants. <b>Single use</b> (reserve, run the lease call, then <see cref="Consume"/> on a definitive answer or <see cref="Unreserve"/> on a retryable failure: the lane serialisation of the database service makes the pair race free),
    /// <b>hub-monotonic expiry</b> in [<see cref="MinTtlMs"/>, <see cref="MaxTtlMs"/>], at most <see cref="MaxPerAccount"/> outstanding per account, ONE per character (a newer grant for the same character replaces the older), <b>dies with its connection</b>
    /// (<see cref="RevokeConnection"/>, <see cref="RevokeSession"/>) and with the account's session (<see cref="RevokeAccount"/>). Bounded by <see cref="MaxTotal"/>. Thread-safe.
    /// </summary>
    public sealed class GrantTable
    {
        public const int DefaultMaxPerAccount = 2;
        public const long DefaultMinTtlMs = 5_000;
        public const int DefaultMaxTotal = 50_000;

        private readonly object gate = new object();
        private readonly Func<long> nowMs;
        private readonly Dictionary<string, HubGrant> byCharacter = new Dictionary<string, HubGrant>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<HubGrant>> byAccount = new Dictionary<string, List<HubGrant>>(StringComparer.Ordinal);
        private readonly Dictionary<ulong, List<HubGrant>> bySession = new Dictionary<ulong, List<HubGrant>>();
        private readonly Action<int> changed;
        private ulong nextId;
        private long lastFullSweepMs = long.MinValue / 2; // far in the past (not MinValue itself: now - MinValue would overflow)

        public int MaxPerAccount { get; }
        public long MinTtlMs { get; }
        /// <summary>The longest a grant may live: just under the ticket TTL (spec G1: [5 s, ticket TTL)).</summary>
        public long MaxTtlMs { get; }
        public int MaxTotal { get; }

        public GrantTable(Func<long> nowMs, long maxTtlMs, int maxPerAccount = DefaultMaxPerAccount, long minTtlMs = DefaultMinTtlMs, int maxTotal = DefaultMaxTotal, Action<int> outstandingChanged = null)
        {
            this.nowMs = nowMs ?? throw new ArgumentNullException(nameof(nowMs));
            MinTtlMs = Math.Max(1, minTtlMs);
            MaxTtlMs = Math.Max(MinTtlMs, maxTtlMs);
            MaxPerAccount = Math.Max(1, maxPerAccount);
            MaxTotal = Math.Max(1, maxTotal);
            changed = outstandingChanged;
        }

        /// <summary>Grants not yet consumed, revoked or expired.</summary>
        public int Outstanding
        {
            get
            {
                lock (gate)
                    return byCharacter.Count;
            }
        }

        public int OutstandingForAccount(string accountId)
        {
            lock (gate)
                return accountId != null && byAccount.TryGetValue(accountId, out List<HubGrant> l) ? l.Count : 0;
        }

        /// <summary>Makes a grant for <paramref name="connKey"/> of <paramref name="node"/> to take <paramref name="characterId"/>. <paramref name="ttlMs"/> is clamped into [<see cref="MinTtlMs"/>, <see cref="MaxTtlMs"/>].</summary>
        public GrantIssue Issue(NodeSession node, long connKey, string accountId, string characterId, long ttlMs)
        {
            if (node == null || connKey < 1 || string.IsNullOrEmpty(accountId) || string.IsNullOrEmpty(characterId))
                return new GrantIssue { Refusal = GrantRefusal.Invalid };
            int count;
            var result = new GrantIssue();
            lock (gate)
            {
                long now = nowMs();
                ExpireAccountLocked(accountId, now); // an expired grant of THIS account must not count against its two (the periodic Sweep removes the rest: scanning the whole table on every issue would cost the table's size per login)
                HubGrant replaced = null;
                int replacedState = 0;
                if (byCharacter.TryGetValue(characterId, out HubGrant existing))
                {
                    replaced = existing;
                    replacedState = existing.State;
                    RemoveLocked(existing, 3);
                }
                int mine = byAccount.TryGetValue(accountId, out List<HubGrant> l) ? l.Count : 0;
                if (mine >= MaxPerAccount)
                {
                    if (replaced != null)
                        ReinstateLocked(replaced, replacedState); // the refusal must not cost the account the grant it had
                    return new GrantIssue { Refusal = GrantRefusal.AccountLimit };
                }
                if (byCharacter.Count >= MaxTotal && now - lastFullSweepMs >= 1000)
                {
                    lastFullSweepMs = now; // a full table looks for expired grants, at most once a second: a flood of refused issues must not scan it every time
                    SweepLocked(now);
                }
                if (byCharacter.Count >= MaxTotal)
                {
                    if (replaced != null)
                        ReinstateLocked(replaced, replacedState);
                    return new GrantIssue { Refusal = GrantRefusal.TableFull };
                }
                long ttl = Math.Max(MinTtlMs, Math.Min(MaxTtlMs, ttlMs));
                var g = new HubGrant
                {
                    Id = ++nextId, NodeSessionId = node.Id, NodeId = node.NodeId, Incarnation = node.Incarnation, ConnKey = connKey,
                    AccountId = accountId, CharacterId = characterId, IssuedMs = now, ExpiresMs = now + ttl,
                };
                byCharacter[characterId] = g;
                if (!byAccount.TryGetValue(accountId, out l))
                    byAccount[accountId] = l = new List<HubGrant>(2);
                l.Add(g);
                if (!bySession.TryGetValue(g.NodeSessionId, out List<HubGrant> s))
                    bySession[g.NodeSessionId] = s = new List<HubGrant>();
                s.Add(g);
                result.Grant = g;
                result.Replaced = replaced;
                count = byCharacter.Count;
            }
            changed?.Invoke(count);
            return result;
        }

        /// <summary>
        /// The grant <paramref name="node"/> may use for <paramref name="characterId"/> right now (it must be for this very link, this incarnation, not expired and not already in use), marked as reserved; null when there is none.
        /// </summary>
        public HubGrant TryReserve(NodeSession node, string characterId)
        {
            if (node == null || characterId == null)
                return null;
            lock (gate)
            {
                if (!byCharacter.TryGetValue(characterId, out HubGrant g) || g.State != 0)
                    return null;
                if (g.NodeSessionId != node.Id || !string.Equals(g.Incarnation, node.Incarnation, StringComparison.Ordinal) || g.ExpiresMs <= nowMs())
                    return null;
                g.State = 1;
                return g;
            }
        }

        /// <summary>The lease call it paid for ended with a definitive answer: the grant is spent. False when it was revoked meanwhile.</summary>
        public bool Consume(HubGrant grant)
        {
            if (grant == null)
                return false;
            int count;
            lock (gate)
            {
                if (grant.State != 1)
                    return false;
                RemoveLocked(grant, 2);
                count = byCharacter.Count;
            }
            changed?.Invoke(count);
            return true;
        }

        /// <summary>The lease call could not be completed (the database was down, a queue was full): the grant may be used again until it expires.</summary>
        public void Unreserve(HubGrant grant)
        {
            if (grant == null)
                return;
            lock (gate)
            {
                if (grant.State == 1)
                    grant.State = 0;
            }
        }

        /// <summary>Is there a grant for this character that belongs to this node incarnation (reserved or not)? Used to decide whether a node may read a character's header.</summary>
        public bool HasOutstanding(string incarnation, string characterId)
        {
            lock (gate)
                return characterId != null && byCharacter.TryGetValue(characterId, out HubGrant g) && g.State <= 1 && g.ExpiresMs > nowMs()
                    && string.Equals(g.Incarnation, incarnation, StringComparison.Ordinal);
        }

        public HubGrant Find(string characterId)
        {
            lock (gate)
                return characterId != null && byCharacter.TryGetValue(characterId, out HubGrant g) ? g : null;
        }

        /// <summary>The client connection ended: its grants die with it. Returns how many.</summary>
        public int RevokeConnection(ulong nodeSessionId, long connKey)
        {
            int n = 0, count;
            lock (gate)
            {
                if (bySession.TryGetValue(nodeSessionId, out List<HubGrant> l))
                    foreach (HubGrant g in l.ToArray())
                        if (g.ConnKey == connKey)
                        {
                            RemoveLocked(g, 3);
                            n++;
                        }
                count = byCharacter.Count;
            }
            if (n > 0)
                changed?.Invoke(count);
            return n;
        }

        /// <summary>The link ended: every grant of every connection on it dies. Returns how many.</summary>
        public int RevokeSession(ulong nodeSessionId)
        {
            int n = 0, count;
            lock (gate)
            {
                if (bySession.TryGetValue(nodeSessionId, out List<HubGrant> l))
                    foreach (HubGrant g in l.ToArray())
                    {
                        RemoveLocked(g, 3);
                        n++;
                    }
                count = byCharacter.Count;
            }
            if (n > 0)
                changed?.Invoke(count);
            return n;
        }

        /// <summary>The account's session ended (a logout, a kick, a ban): its grants die. Returns how many.</summary>
        public int RevokeAccount(string accountId)
        {
            int n = 0, count;
            lock (gate)
            {
                if (accountId != null && byAccount.TryGetValue(accountId, out List<HubGrant> l))
                    foreach (HubGrant g in l.ToArray())
                    {
                        RemoveLocked(g, 3);
                        n++;
                    }
                count = byCharacter.Count;
            }
            if (n > 0)
                changed?.Invoke(count);
            return n;
        }

        /// <summary>Revokes the grant for one character (an enter that failed elsewhere). True when there was one.</summary>
        public bool RevokeCharacter(string characterId)
        {
            int count;
            lock (gate)
            {
                if (characterId == null || !byCharacter.TryGetValue(characterId, out HubGrant g))
                    return false;
                RemoveLocked(g, 3);
                count = byCharacter.Count;
            }
            changed?.Invoke(count);
            return true;
        }

        /// <summary>Drops the expired grants (a periodic call). A grant that is reserved stays until its lease call ends. Returns how many.</summary>
        public int Sweep()
        {
            int n, count;
            lock (gate)
            {
                n = SweepLocked(nowMs());
                count = byCharacter.Count;
            }
            if (n > 0)
                changed?.Invoke(count);
            return n;
        }

        private void ExpireAccountLocked(string accountId, long now)
        {
            if (!byAccount.TryGetValue(accountId, out List<HubGrant> list))
                return;
            foreach (HubGrant g in list.ToArray())
                if (g.State == 0 && g.ExpiresMs <= now)
                    RemoveLocked(g, 3);
        }

        private int SweepLocked(long now)
        {
            List<HubGrant> expired = null;
            foreach (KeyValuePair<string, HubGrant> kv in byCharacter)
                if (kv.Value.State == 0 && kv.Value.ExpiresMs <= now)
                {
                    if (expired == null)
                        expired = new List<HubGrant>();
                    expired.Add(kv.Value);
                }
            if (expired == null)
                return 0;
            foreach (HubGrant g in expired)
                RemoveLocked(g, 3);
            return expired.Count;
        }

        private void RemoveLocked(HubGrant g, int finalState)
        {
            g.State = finalState;
            if (byCharacter.TryGetValue(g.CharacterId, out HubGrant cur) && ReferenceEquals(cur, g))
                byCharacter.Remove(g.CharacterId);
            if (byAccount.TryGetValue(g.AccountId, out List<HubGrant> a))
            {
                a.Remove(g);
                if (a.Count == 0)
                    byAccount.Remove(g.AccountId);
            }
            if (bySession.TryGetValue(g.NodeSessionId, out List<HubGrant> s))
            {
                s.Remove(g);
                if (s.Count == 0)
                    bySession.Remove(g.NodeSessionId);
            }
        }

        private void ReinstateLocked(HubGrant g, int state)
        {
            g.State = state;
            byCharacter[g.CharacterId] = g;
            if (!byAccount.TryGetValue(g.AccountId, out List<HubGrant> a))
                byAccount[g.AccountId] = a = new List<HubGrant>(2);
            a.Add(g);
            if (!bySession.TryGetValue(g.NodeSessionId, out List<HubGrant> s))
                bySession[g.NodeSessionId] = s = new List<HubGrant>();
            s.Add(g);
        }
    }
}
