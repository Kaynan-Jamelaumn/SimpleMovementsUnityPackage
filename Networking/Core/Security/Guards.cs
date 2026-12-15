using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using GameNet.Diagnostics;

namespace GameNet.Security
{
    /// <summary>
    /// A bucket of tokens that refills over time: the basic rate limit. Thread-safe. The clock is injected (tests); without one it is the <see cref="MonotonicClock"/>, which never goes backwards
    /// (a wall clock that is set back would otherwise hand out free tokens or freeze the bucket).
    /// </summary>
    public sealed class TokenBucket
    {
        private readonly double capacity;
        private readonly double refillPerMs;
        private readonly Func<long> nowMs;
        private readonly object gate = new object();
        private double tokens;
        private long last;

        public TokenBucket(double capacity, double refillPerSecond, Func<long> nowMs = null)
        {
            if (capacity <= 0 || refillPerSecond < 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
            refillPerMs = refillPerSecond / 1000.0;
            this.nowMs = nowMs ?? MonotonicClock.Source;
            tokens = capacity;
            last = this.nowMs();
        }

        public double Capacity => capacity;

        private void Refill()
        {
            long now = nowMs();
            if (now < last)
                last = now; // the clock went back: no free tokens for that
            tokens = Math.Min(capacity, tokens + (now - last) * refillPerMs);
            last = now;
        }

        public bool TryTake(double cost = 1.0)
        {
            lock (gate)
            {
                Refill();
                if (tokens < cost)
                    return false;
                tokens -= cost;
                return true;
            }
        }

        public double Available
        {
            get
            {
                lock (gate)
                {
                    Refill();
                    return tokens;
                }
            }
        }
    }

    /// <summary>One token bucket per key (an address, an account, a connection), with a hard limit on how many keys are kept so an attacker cannot grow memory by inventing keys.</summary>
    public sealed class KeyedRateLimiter<TKey>
    {
        private sealed class Entry
        {
            public double Tokens;
            public long Refilled;
            public long Used;
        }

        private readonly double capacity;
        private readonly double refillPerMs;
        private readonly int maxKeys;
        private readonly Func<long> nowMs;
        private readonly Dictionary<TKey, Entry> entries = new Dictionary<TKey, Entry>();
        private readonly object gate = new object();

        public KeyedRateLimiter(double capacity, double refillPerSecond, int maxKeys, Func<long> nowMs = null)
        {
            if (capacity <= 0 || refillPerSecond < 0 || maxKeys < 1)
                throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
            refillPerMs = refillPerSecond / 1000.0;
            this.maxKeys = maxKeys;
            this.nowMs = nowMs ?? MonotonicClock.Source;
        }

        public int Count
        {
            get
            {
                lock (gate)
                    return entries.Count;
            }
        }

        public bool TryTake(TKey key, double cost = 1.0)
        {
            lock (gate)
            {
                long now = nowMs();
                if (!entries.TryGetValue(key, out Entry e))
                {
                    if (entries.Count >= maxKeys)
                        MakeRoom(now);
                    e = new Entry { Tokens = capacity, Refilled = now };
                    entries[key] = e;
                }
                if (now < e.Refilled)
                    e.Refilled = now;
                e.Tokens = Math.Min(capacity, e.Tokens + (now - e.Refilled) * refillPerMs);
                e.Refilled = now;
                e.Used = now;
                if (e.Tokens < cost)
                    return false;
                e.Tokens -= cost;
                return true;
            }
        }

        /// <summary>Would <see cref="TryTake"/> succeed right now? Nothing is taken, nothing is remembered, and the table does not grow (a key that is not known yet has a full bucket). For a caller that wants to know BEFORE it builds something expensive.</summary>
        public bool CanTake(TKey key, double cost = 1.0)
        {
            lock (gate)
            {
                if (!entries.TryGetValue(key, out Entry e))
                    return cost <= capacity;
                long now = nowMs();
                return Math.Min(capacity, e.Tokens + Math.Max(0, now - e.Refilled) * refillPerMs) >= cost;
            }
        }

        /// <summary>Gives tokens back (a charge that turned out not to be needed). Never above the capacity; a key that was forgotten in the meantime is left alone (its bucket is full again anyway).</summary>
        public void Refund(TKey key, double cost = 1.0)
        {
            if (!(cost > 0) || double.IsInfinity(cost))
                return;
            lock (gate)
            {
                if (entries.TryGetValue(key, out Entry e))
                    e.Tokens = Math.Min(capacity, e.Tokens + cost);
            }
        }

        /// <summary>How long until <see cref="TryTake"/> would succeed for <paramref name="cost"/> (0 = now; <see cref="long.MaxValue"/> = never: the cost is above the capacity or the bucket does not refill). Nothing is taken or remembered.</summary>
        public long RetryAfterMs(TKey key, double cost = 1.0)
        {
            lock (gate)
            {
                if (cost > capacity)
                    return long.MaxValue;
                if (!entries.TryGetValue(key, out Entry e))
                    return 0;
                long now = nowMs();
                double tokens = Math.Min(capacity, e.Tokens + Math.Max(0, now - e.Refilled) * refillPerMs);
                if (tokens >= cost)
                    return 0;
                if (refillPerMs <= 0)
                    return long.MaxValue;
                return (long)Math.Ceiling((cost - tokens) / refillPerMs);
            }
        }

        public void Remove(TKey key)
        {
            lock (gate)
                entries.Remove(key);
        }

        /// <summary>Drops entries that have refilled completely (they are indistinguishable from new ones), then the least recently used tenth.</summary>
        private void MakeRoom(long now)
        {
            var drop = new List<TKey>();
            foreach (KeyValuePair<TKey, Entry> kv in entries)
                if (kv.Value.Tokens + Math.Max(0, now - kv.Value.Refilled) * refillPerMs >= capacity)
                    drop.Add(kv.Key);
            foreach (TKey k in drop)
                entries.Remove(k);
            if (entries.Count < maxKeys)
                return;
            var all = new List<KeyValuePair<TKey, Entry>>(entries);
            all.Sort((a, b) => a.Value.Used.CompareTo(b.Value.Used));
            int remove = Math.Max(1, all.Count / 10);
            for (int i = 0; i < remove; i++)
                entries.Remove(all[i].Key);
        }
    }

    /// <summary>A score per key that grows with each offence and decays with time: many small offences, or one big one, cross a threshold; a good player who slipped once recovers.</summary>
    public sealed class StrikeLedger<TKey>
    {
        private sealed class Entry
        {
            public double Score;
            public long At;
        }

        private readonly double decayPerMs;
        private readonly int maxKeys;
        private readonly Func<long> nowMs;
        private readonly Dictionary<TKey, Entry> entries = new Dictionary<TKey, Entry>();
        private readonly object gate = new object();

        public StrikeLedger(double decayPerSecond, int maxKeys, Func<long> nowMs = null)
        {
            decayPerMs = Math.Max(0, decayPerSecond) / 1000.0;
            this.maxKeys = Math.Max(1, maxKeys);
            this.nowMs = nowMs ?? MonotonicClock.Source;
        }

        /// <summary>The largest weight one strike may carry (a relay or a cluster peer that computes a weight from data cannot make a score infinite).</summary>
        public const double MaxWeight = 1000.0;

        private double Decayed(Entry e, long now)
        {
            double d = e.Score - Math.Max(0, now - e.At) * decayPerMs;
            return d > 0.0 ? d : 0.0; // (a NaN score, which cannot be reached any more, would also read as 0 here)
        }

        /// <summary>A weight that is safe to add: NaN and negative numbers count as nothing, an infinite or enormous one as <see cref="MaxWeight"/>. (<c>Math.Max(0, NaN)</c> is NaN: one NaN would make a score NaN for ever and nothing would ever kick.)</summary>
        public static double CleanWeight(double weight)
        {
            if (double.IsNaN(weight) || weight <= 0.0)
                return 0.0;
            return weight > MaxWeight ? MaxWeight : weight;
        }

        public double Add(TKey key, double weight)
        {
            lock (gate)
            {
                long now = nowMs();
                if (!entries.TryGetValue(key, out Entry e))
                {
                    if (entries.Count >= maxKeys)
                        Trim(now);
                    e = new Entry { At = now };
                    entries[key] = e;
                }
                e.Score = Decayed(e, now) + CleanWeight(weight);
                e.At = now;
                return e.Score;
            }
        }

        public double Score(TKey key)
        {
            lock (gate)
                return entries.TryGetValue(key, out Entry e) ? Decayed(e, nowMs()) : 0.0;
        }

        public void Clear(TKey key)
        {
            lock (gate)
                entries.Remove(key);
        }

        private void Trim(long now)
        {
            var drop = new List<TKey>();
            foreach (KeyValuePair<TKey, Entry> kv in entries)
                if (Decayed(kv.Value, now) <= 0.0)
                    drop.Add(kv.Key);
            foreach (TKey k in drop)
                entries.Remove(k);
            if (entries.Count < maxKeys)
                return;
            var all = new List<KeyValuePair<TKey, Entry>>(entries);
            all.Sort((a, b) => a.Value.At.CompareTo(b.Value.At));
            for (int i = 0; i < Math.Max(1, all.Count / 10); i++)
                entries.Remove(all[i].Key);
        }
    }

    /// <summary>
    /// Addresses (as <see cref="AddressKey"/> keys) that are refused for a while. Bounded. Keys that stand for MANY clients or for none (<c>loopback</c>, <c>local</c>, <c>?</c>, empty text, and real
    /// loopback addresses) are never banned: a ban of them would lock out everybody behind them. The connection guard bans for a FIXED short time (<see cref="BanFixed"/>); the escalating
    /// <see cref="Ban"/> (each repeat doubles the wait, at most a day) is for an operator who wants it.
    /// </summary>
    public sealed class IpBanList
    {
        public const long MaxBanMs = 24L * 60 * 60 * 1000;

        private sealed class Entry
        {
            public long Until;
            public string Reason = "";
            public int Offences;
            public long LastOffence;
        }

        private readonly Func<long> nowMs;
        private readonly int maxEntries;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly object gate = new object();

        public IpBanList(Func<long> nowMs = null, int maxEntries = 10000)
        {
            this.nowMs = nowMs ?? MonotonicClock.Source;
            this.maxEntries = Math.Max(1, maxEntries);
        }

        /// <summary>
        /// A loopback ADDRESS text (<c>127.x.x.x</c>, <c>::1</c>, <c>localhost</c>, <c>local</c>). An EMPTY text is NOT loopback: it is "unknown", and treating it as loopback once made every
        /// connection whose address could not be read exempt from every limit (the guard no longer asks this question for its exemptions: only the host's own client is exempt).
        /// </summary>
        public static bool IsLoopback(string ip) =>
            !string.IsNullOrEmpty(ip) && (ip == "127.0.0.1" || ip == "::1" || ip == "localhost" || ip == "local" || ip.StartsWith("127.", StringComparison.Ordinal));

        public int Count
        {
            get
            {
                lock (gate)
                    return entries.Count;
            }
        }

        private static bool CannotBan(string ip) => AddressKey.IsUnbannable(ip) || IsLoopback(ip);

        /// <summary>Bans <paramref name="ip"/> for <paramref name="baseMs"/>, doubled for every earlier offence in the last day. Returns the ban's length (0 for an address that cannot be banned).</summary>
        public long Ban(string ip, long baseMs, string reason)
        {
            if (CannotBan(ip))
                return 0;
            lock (gate)
            {
                long now = nowMs();
                Entry e = EntryFor(ip, now);
                if (now - e.LastOffence > MaxBanMs)
                    e.Offences = 0;
                long length = baseMs;
                for (int i = 0; i < e.Offences && length < MaxBanMs; i++)
                    length *= 2;
                length = Math.Min(length, MaxBanMs);
                e.Offences++;
                e.LastOffence = now;
                e.Until = Math.Max(e.Until, now + length);
                e.Reason = reason ?? "";
                return length;
            }
        }

        /// <summary>Bans for exactly <paramref name="lengthMs"/> (at most a day), never doubling: what the connection guard does. Returns the length (0 for an address that cannot be banned).</summary>
        public long BanFixed(string ip, long lengthMs, string reason)
        {
            if (CannotBan(ip) || lengthMs <= 0)
                return 0;
            lock (gate)
            {
                long now = nowMs();
                Entry e = EntryFor(ip, now);
                long length = Math.Min(lengthMs, MaxBanMs);
                e.Offences++;
                e.LastOffence = now;
                e.Until = Math.Max(e.Until, now + length);
                e.Reason = reason ?? "";
                return length;
            }
        }

        private Entry EntryFor(string ip, long now)
        {
            if (!entries.TryGetValue(ip, out Entry e))
            {
                if (entries.Count >= maxEntries)
                    Purge(now);
                e = new Entry();
                entries[ip] = e;
            }
            return e;
        }

        public bool IsBanned(string ip, out string reason)
        {
            reason = "";
            if (string.IsNullOrEmpty(ip))
                return false;
            lock (gate)
            {
                if (!entries.TryGetValue(ip, out Entry e))
                    return false;
                if (e.Until <= nowMs())
                    return false;
                reason = e.Reason;
                return true;
            }
        }

        public void Unban(string ip)
        {
            lock (gate)
                entries.Remove(ip ?? "");
        }

        private void Purge(long now)
        {
            var drop = new List<string>();
            foreach (KeyValuePair<string, Entry> kv in entries)
                if (kv.Value.Until <= now && now - kv.Value.LastOffence > MaxBanMs)
                    drop.Add(kv.Key);
            foreach (string k in drop)
                entries.Remove(k);
            if (entries.Count < maxEntries)
                return;
            var all = new List<KeyValuePair<string, Entry>>(entries);
            all.Sort((a, b) => a.Value.Until.CompareTo(b.Value.Until));
            for (int i = 0; i < Math.Max(1, all.Count / 10); i++)
                entries.Remove(all[i].Key);
        }
    }

    /// <summary>
    /// Where a connection is in its life, as far as the guard's deadlines and limits are concerned. The account gateway keeps it in step with its session handlers
    /// (<see cref="ConnectionGuard.OnStateChanged"/>).
    /// </summary>
    public enum ConnectionStage
    {
        /// <summary>Connected; the secure channel is not up yet (key query, hello, retry cookie).</summary>
        NeedHello = 0,
        /// <summary>The channel is up; the client has to log in (or register, or redeem a redirect).</summary>
        Secure,
        LoggedIn,
        /// <summary>A character was chosen; the game server is opening it.</summary>
        Entering,
        InWorld,
        /// <summary>The client was told to continue on another server.</summary>
        Redirecting,
    }

    public sealed class ConnectionGuardOptions
    {
        // ---------------------------------------------------------------- caps (keyed by the ADDRESS KEY: an IPv4 address, an IPv6 /64)
        /// <summary>Connections one address may hold at once (a home with many players shares one address: keep it above a household).</summary>
        public int MaxConnectionsPerIp = 8;
        /// <summary>
        /// Connections from one address that have not logged in yet. Six: a household of six that presses Play within a few seconds is not refused (a connection counts as unauthenticated until the LOGIN is done, which
        /// takes a person twenty seconds, and "shared address" detection needs three accounts to have logged in first, so it cannot help the first time). When this cap, or the address's connect rate, is reached
        /// and a newcomer arrives, the OLDEST UNPROVEN connection of the same address is replaced (see <see cref="ConnectionGuard.Admit"/>): a spoofed or idle source cannot lock its own address out.
        /// </summary>
        public int MaxPreAuthPerIp = 6;
        /// <summary>When a connection's address could not be read (the network library changed, a proxy hides it) all such connections share ONE bucket: this many may be open...</summary>
        public int MaxConnectionsUnknownAddress = 64;
        /// <summary>...and this many of them may be unauthenticated. Generous, because they are everybody: the global pre-authentication ceiling still applies.</summary>
        public int MaxPreAuthUnknownAddress = 24;
        /// <summary>
        /// Connections that have not logged in yet from one /24 (IPv4) or /48 (IPv6): an attacker who rotates the lower bits of the address is still one network. A /24 holds up to 256 addresses and a university,
        /// an internet cafe or a carrier's NAT can have many honest people typing a password at the same moment (a connection counts as unauthenticated until the LOGIN is done), so this is a quarter of that.
        /// A PLACEHOLDER to calibrate with a load test, like every other number here.
        /// </summary>
        public int MaxPreAuthPerCoarse = 64;
        /// <summary>Connections of everybody that have not logged in yet (the cheap-attack ceiling).</summary>
        public int MaxPreAuthTotal = 200;

        // ---------------------------------------------------------------- how fast new connections may arrive
        /// <summary>
        /// One address may open this many connections in a burst... A connect token is GIVEN BACK when the connection logs in, and when it is removed without ever having proven its address (a source that is
        /// spoofed, or one that never says a word, cannot use up the real owner's tokens): the bucket limits connections that came to nothing, not the ones that became players.
        /// </summary>
        public double ConnectBurstPerAddress = 6;
        /// <summary>...and then <c>this</c> per second (0.5 = one per two seconds).</summary>
        public double ConnectPerSecondPerAddress = 0.5;
        /// <summary>The same for a whole /24 (IPv4) or /48 (IPv6); everybody whose address cannot be read shares one such bucket.</summary>
        public double ConnectBurstPerCoarse = 40;
        public double ConnectPerSecondPerCoarse = 10;

        // ---------------------------------------------------------------- shared addresses (a household, a cafe, a carrier's NAT, a proxy)
        /// <summary>This many DISTINCT accounts logging in from one address within <see cref="SharedWindowMs"/> make the address "shared"...</summary>
        public int SharedAccountThreshold = 3;
        public long SharedWindowMs = 60L * 60 * 1000;
        /// <summary>...a shared address may hold this many times the usual connections...</summary>
        public int SharedConnectionFactor = 4;
        /// <summary>...this many times the usual unauthenticated ones...</summary>
        public int SharedPreAuthFactor = 2;
        /// <summary>
        /// An account counts toward "shared" only when it is at least this old (the account gateway tells the guard: <c>OnAuthenticated(key, account, established)</c>) and its connection is PROVEN: three throwaway
        /// accounts that an attacker makes in a minute must not buy it four times the connections and a quarter of the hello and byte cost. (A household's first day is therefore not "shared": the pre-authentication
        /// burst of <see cref="MaxPreAuthPerIp"/> and the give-back of connect tokens are what carry it.) A patient attacker can age accounts: that is why a shared address can still be BANNED, at
        /// <see cref="SharedBanFactor"/> times the usual scores.
        /// </summary>
        public long SharedAccountMinAgeMs = 24L * 60 * 60 * 1000;
        /// <summary>A shared address's ban scores (<see cref="BanScore"/> for one connection, <see cref="AddressBanScore"/> for the address) are multiplied by this: one rowdy member of a household does not get everybody banned, but a flood that keeps coming does.</summary>
        public double SharedBanFactor = 4;
        // ...and it is banned only by a flood several times larger than an ordinary address's (SharedBanFactor): the penalty for abuse goes to the connection (a kick), not to everybody who shares the address.

        // ---------------------------------------------------------------- deadlines (the account gateway applies them through Overdue())
        /// <summary>A new connection must send SOMETHING within this long.</summary>
        public long FirstFrameDeadlineMs = 3_000;
        /// <summary>...and have the secure channel up within this long of connecting.</summary>
        public long ChannelUpDeadlineMs = 5_000;
        /// <summary>Once the channel is up the client has this long to log in (a person types a password).</summary>
        public long LoginDeadlineMs = 60_000;
        /// <summary>
        /// While the pre-authentication pool is at least this fraction full (of its ceiling at the current defence level) the login deadline is the shorter <see cref="LoginDeadlineUnderPressureMs"/>: a connection
        /// that sits in the Secure state without logging in is holding a place that somebody else needs.
        /// </summary>
        public double PoolPressureFraction = 0.5;
        public long LoginDeadlineUnderPressureMs = 20_000;
        /// <summary>
        /// When a pre-authentication pool is full and a newcomer whose address has no connection here arrives, a PROVEN connection that has been in the Secure state at least this long without logging in may be evicted
        /// for it (unproven ones go first, and among the proven the OLDEST connection of the address that holds the MOST of them: an attacker's three idle sockets before an honest player's one). Proof of address is not
        /// proof of honesty: a cookie costs a real host nothing, and an attacker with a few dozen real addresses could otherwise fill the pool for good. 0 (the default) = no grace: somebody has to give way when the pool is full,
        /// and a person who is typing a password is rarely the best candidate (a newcomer that is itself unproven is always evicted before one that is not).
        /// </summary>
        public long ProvenIdleEvictMs = 0;
        /// <summary>
        /// A PROVEN connection that is still waiting for the secure channel (it echoed its retry cookie and then never finished the hello: a "half-open" socket, which costs a real attacker nothing) becomes the next victim,
        /// right after the unproven ones, once it is this old. When nothing older qualifies, a newcomer from an address that holds nothing still evicts the oldest such connection of the most represented address
        /// (no age needed), so a pool full of them can never refuse an honest newcomer.
        /// </summary>
        public long HalfOpenEvictMs = 1_000;
        /// <summary>One address may hold at most this fraction of the (scaled) pre-authentication ceiling (never fewer than <see cref="MinPreAuthShare"/>): a few real addresses cannot fill the whole pool.</summary>
        public double MaxPreAuthShareOfPool = 0.25;
        /// <summary>...and never fewer than this many (a household), whatever the ceiling. (The share only applies to pools of 16 or more.)</summary>
        public int MinPreAuthShare = 3;
        /// <summary>
        /// While the defence level is above Normal, this fraction of the pre-authentication ceiling is kept for addresses where an account authenticated lately (<see cref="ConnectionGuard.HasRecentAuthentication"/>):
        /// everybody else sees a ceiling that much lower (they evict instead of filling the last places), and a returning address evicts even when it already holds a connection.
        /// </summary>
        public double TrustedReserveFraction = 0.125;
        /// <summary>A proven connection that is disconnected at the login deadline adds this to its ADDRESS's score (a repeat holder is eventually refused for a while; an honest idle login screen is forgiven by the decay).</summary>
        public double AddressIdleWeight = 0.5;
        /// <summary>When the server answers "busy" to a hello it asks the client to retry in 2.5 to 3 seconds: the channel-up deadline is moved to at least this long after the answer (never beyond <see cref="ChannelUpMaxMs"/> after connecting).</summary>
        public long BusyRetryWindowMs = 5_000;
        public long ChannelUpMaxMs = 15_000;
        /// <summary>A hard limit on how long a connection may sit at the character list (LoggedIn, never entering a world) WHATEVER it sends: a ping every minute does not keep the place. (A character that is entering or in the world is not affected.)</summary>
        public long LoggedInMaxMs = 600_000;
        /// <summary>The same limit once the connection table is at least <see cref="ConnectionPressureFraction"/> full (<see cref="MaxTotalConnections"/>).</summary>
        public long LoggedInMaxUnderPressureMs = 180_000;
        public double ConnectionPressureFraction = 0.8;
        /// <summary>
        /// All connections of every kind the guard may hold (0 = no limit: the guard does not know the network library's room). Set it to <see cref="TotalConnectionLimit"/> and tell the library about
        /// <see cref="TransportClientLimit"/> (a multiple of it): the library then never refuses a newcomer before the guard saw it, and when this many connections exist a newcomer evicts the oldest idle LoggedIn connection
        /// (one that is not entering and not in a world) of the address that holds the most. Characters in a world are never evicted.
        /// </summary>
        public int MaxTotalConnections = 0;
        /// <summary>A logged-in connection that is looking at its character list sends nothing for this long (no frame of ANY kind, a ping counts): it is gone.</summary>
        public long LoggedInIdleMs = 300_000;
        /// <summary>The game server has this long to open a chosen character.</summary>
        public long EnteringDeadlineMs = 45_000;
        /// <summary>A client that was told to go to another server has this long to leave.</summary>
        public long RedirectingDeadlineMs = 30_000;
        /// <summary>The host's own client (in the editor a scene load can freeze the main thread for seconds) gets this many times every deadline.</summary>
        public int LocalDeadlineFactor = 10;

        // ---------------------------------------------------------------- handshakes
        /// <summary>Hellos (each costs elliptic-curve work) one connection may send once its retry cookie was accepted.</summary>
        public int MaxHandshakeAttempts = 3;
        /// <summary>First hellos (each is answered with a retry cookie, which costs one HMAC) one connection may send.</summary>
        public int MaxCookieRequests = 4;

        // ---------------------------------------------------------------- frames and bytes per connection
        /// <summary>Before logging in (hello, login, register): frames per second and burst...</summary>
        public double PreLoginFrameBurst = 8;
        public double PreLoginFramesPerSecond = 4;
        /// <summary>...and bytes.</summary>
        public double PreLoginBytesBurst = 8 * 1024;
        public double PreLoginBytesPerSecond = 4 * 1024;
        /// <summary>Once logged in: frames per second and burst...</summary>
        public double FrameBurst = 30;
        public double FramesPerSecond = 10;
        /// <summary>...and bytes.</summary>
        public double BytesBurst = 64 * 1024;
        public double BytesPerSecond = 32 * 1024;
        /// <summary>All the unauthenticated connections of ONE address together may send this many bytes per second (burst: twice that).</summary>
        public double PreAuthBytesPerSecondPerAddress = 16 * 1024;
        public double PreAuthBytesBurstPerAddress = 32 * 1024;

        // ---------------------------------------------------------------- strikes, kicks and bans
        /// <summary>A frame dropped by a rate limit only counts as a strike once the limit has been hit CONTINUOUSLY for this long (an honest client that stalled sends its queued frames in one instant: that is over at once; a flood keeps going).</summary>
        public long SustainedMs = 2_000;
        /// <summary>The drops of a flood form one "run" as long as no pause between two drops lasts longer than this. (A frame that gets through between two drops does not end the run: a flooder is let through at the refill rate and keeps flooding.)</summary>
        public long DropRunGapMs = 1_000;
        /// <summary>Strike weight of one frame dropped by the rate limit after <see cref="SustainedMs"/>. Strikes are fractions: nothing rounds them up.</summary>
        public double RateLimitedStrike = 0.25;
        /// <summary>A connection with this many strike points is kicked.</summary>
        public double KickScore = 8;
        /// <summary>A connection with this many strike points (one connection, an extreme) gets its address banned at once, IF the address is proven, not shared and the connection has not logged in.</summary>
        public double BanScore = 25;
        /// <summary>Each kick adds this to the ADDRESS's score (it survives reconnecting: that is how a kicked flooder that comes back is caught). Only kicks of PROVEN, unauthenticated connections count.</summary>
        public double AddressKickWeight = 3;
        /// <summary>An address whose kicks add up to this is banned.</summary>
        public double AddressBanScore = 9;
        public double AddressDecayPerSecond = 0.01;
        public double StrikeDecayPerSecond = 0.05;
        /// <summary>How long an address is banned (a short, fixed time: a ban is a speed bump for a bot, never a sentence for whoever shares the address).</summary>
        public long BanMs = 10 * 60_000;
        /// <summary>Repeat offenders wait twice as long each time (at most a day). Off: the same <see cref="BanMs"/> every time.</summary>
        public bool BanDoubling = false;
        /// <summary>No ban is longer than this.</summary>
        public long MaxBanMs = 10 * 60_000;

        /// <summary>Rows kept per table (addresses, connections, accounts): the memory an attacker can make the guard use is bounded.</summary>
        public int MaxTrackedKeys = 100_000;

        // ---------------------------------------------------------------- what the network library must be told (the guard only hears about a connection the library has ACCEPTED)
        /// <summary>
        /// Connections that have not logged in yet which a server with <paramref name="inWorldCap"/> players should expect: a quarter of the player cap, between 8 and 64: the SMALLEST pool a deployment should run with (a server sizes its real pool with <see cref="PreAuthPoolSize"/>, which is larger). The guard's own pre-authentication ceiling
        /// (<see cref="MaxPreAuthTotal"/>) should not exceed it, or the library refuses connections before any cap, deadline or eviction of the guard can act.
        /// </summary>
        public static int PreAuthAllowance(int inWorldCap) => Math.Max(8, Math.Min(64, Math.Max(0, inWorldCap) / 4));

        /// <summary>
        /// The pre-authentication pool a SERVER runs with (<see cref="MaxPreAuthTotal"/> is cut to it): half the player cap, between 32 and 128. A floor of 8 was far too low (a handful of real addresses fill it); the pool is protected by
        /// eviction (a newcomer is never refused), a per-address share and a reserve for returning players, so a roomier pool only costs a few idle sockets.
        /// </summary>
        public static int PreAuthPoolSize(int inWorldCap) => Math.Max(32, Math.Min(128, Math.Max(0, inWorldCap) / 2));

        /// <summary>The number of connections of every kind (players in a world, players choosing a character, players still logging in) the guard should hold at most: <see cref="MaxTotalConnections"/>.</summary>
        public static int TotalConnectionLimit(int inWorldCap) => Math.Max(1, inWorldCap) + PreAuthPoolSize(inWorldCap);

        /// <summary>
        /// How many clients the NETWORK LIBRARY (the transport) may accept on a server with <paramref name="inWorldCap"/> players: TWICE the number of connections the guard intends to hold (<see cref="TotalConnectionLimit"/>), plus ONE,
        /// so that a newcomer is always SEEN by the guard (which then evicts an idle connection for it, or refuses it) instead of being refused by the library before any limit of this module can act: a few addresses that
        /// log in and idle must not be able to fill the library's room and lock every real player out. The guard enforces the totals itself (<see cref="MaxTotalConnections"/>) and a character may enter the world only below the player cap.
        /// </summary>
        public static int TransportClientLimit(int inWorldCap) => 2 * TotalConnectionLimit(inWorldCap) + 1;
    }

    public enum GuardVerdict
    {
        Allow = 0,
        RejectBanned,
        RejectTooManyFromAddress,
        RejectTooManyPreAuth,
        UnknownConnection,
        RateLimited,
        Kick,
        Ban,
        /// <summary>New connections arrive faster than this address (or its network) may open them.</summary>
        RejectConnectRate,
    }

    /// <summary>
    /// What stands between the raw connections and any expensive work. Pure logic, keyed by an integer the caller chooses (a connection id) and the address TEXT the caller learned; it never touches the network.
    /// <list type="bullet">
    /// <item><b>Identity.</b> Every per-address table is keyed by <see cref="AddressKey"/> (IPv4 address, IPv6 /64, mapped addresses unmapped). An address that cannot be read is NOT exempt: all of them share one pool
    /// with its own limits, and so do the connections that merely CLAIM to be loopback without being the host's own client (every client behind a local reverse proxy, TLS terminator or tunnel looks like that: counted in
    /// <c>sm_guard_loopback_claim_total</c> and warned about once a minute when several are open). Only a connection flagged <c>isLocalClient</c> (the host's own client) is exempt from the per-address caps.</item>
    /// <item><b>Admission.</b> Banned, then connect-rate buckets (per address and per /24 or /48; the per-address token is given back when the connection logs in or is removed without ever having proven its address),
    /// then caps (connections per address, unauthenticated per address, per network, in total). When an address is full, or its connect tokens are gone, and it holds a connection that has not proven itself, a newcomer
    /// from the SAME address replaces the oldest such connection (a blind source claiming a victim's address cannot lock its real owner out). When an unauthenticated pool is full a newcomer from an address with NO live
    /// connection is not refused: the oldest UNPROVEN connection of the most represented address is evicted instead (the caller disconnects it), and when everything in the pool is proven, the oldest PROVEN connection that never finished its hello (a half-open socket: it echoed
    /// its cookie and went silent), then one that sits in the Secure state without logging in (<see cref="ConnectionGuardOptions.ProvenIdleEvictMs"/>), of the most represented address: proof of address is not proof of honesty,
    /// a cookie costs a real host nothing, so a pool full of such sockets never refuses an address that holds nothing. One address never holds more than a quarter of the pool, and while the defence level is above Normal
    /// a slice of it is kept for addresses where an account authenticated lately. When the TABLE of all connections is full (<see cref="ConnectionGuardOptions.MaxTotalConnections"/>) the oldest idle character-list (LoggedIn)
    /// connection of the address that holds the most gives way; a connection at the character list is also ended after <see cref="ConnectionGuardOptions.LoggedInMaxMs"/> whatever it sends.
    /// A newcomer whose own address is over its cap and holds nothing to replace is still refused; a character that is entering or in a world and the host's own connection are never evicted.</item>
    /// <item><b>Attribution.</b> A connection that never completed a round trip may be a spoofed source claiming a victim's address: its strikes only ever kick THAT connection, they are not added to the address's score and never
    /// ban the address. Bans are for proven, unauthenticated connections at addresses that are not shared, last a short fixed time, and in-world abuse never bans an address.</item>
    /// <item><b>Shared addresses.</b> When several distinct ESTABLISHED accounts (a day old: <see cref="ConnectionGuardOptions.SharedAccountMinAgeMs"/>) log in from one address within an hour, on proven connections
    /// (a household, a cafe, a carrier's NAT), its caps and its connect rate are raised. It can still be banned, by a flood <see cref="ConnectionGuardOptions.SharedBanFactor"/> times larger than an ordinary address needs: three
    /// accounts that an attacker makes must not make its own address unbannable.</item>
    /// <item><b>Rate limits.</b> Frames and bytes per connection (tighter before login) and bytes per address before login. A dropped frame is a strike only when the limit has been hit continuously for a while.</item>
    /// <item><b>Deadlines.</b> Per stage (first frame, channel up, login, idle, entering): <see cref="Overdue"/>. The channel-up deadline moves when the server answered "busy" (<see cref="OnBusyAnswered"/>), and the login
    /// deadline is shorter while the pre-authentication pool is half full. A proven connection that idles until the login deadline adds a little to its address's score.</item>
    /// <item><b>Defence level.</b> <see cref="Defense"/> halves every cap (Elevated and UnderAttack) and quarters the unknown-address pool (UnderAttack).</item>
    /// </list>
    /// All members are thread-safe. Every rejection is counted with a FIXED set of metric labels and logged through a <see cref="LogLimiter"/>.
    /// </summary>
    public sealed class ConnectionGuard
    {
        /// <summary>The value of <c>evictKey</c> when nobody was evicted.</summary>
        public const long NoEviction = long.MinValue;

        private const long NoRun = long.MinValue;

        /// <summary>A pre-authentication pool smaller than this is a development setup: one address may need all of it, so the per-address share (<see cref="ConnectionGuardOptions.MaxPreAuthShareOfPool"/>) does not apply.</summary>
        private const int MinPoolForShare = 16;

        private enum RejectReason
        {
            Banned = 0,
            PerAddress,
            PreAuthPerAddress,
            PreAuthPerNetwork,
            PreAuthTotal,
            TotalConnections,
            ConnectRateAddress,
            ConnectRateNetwork,
        }

        private static readonly string[] RejectLabels = { "banned", "per_address", "preauth_per_address", "preauth_per_network", "preauth_total", "total_connections", "connect_rate_address", "connect_rate_network" };

        private enum DeadlineReason
        {
            FirstFrame = 0,
            ChannelUp,
            Login,
            Idle,
            Entering,
            Redirecting,
        }

        private static readonly string[] DeadlineLabels = { "first_frame", "channel_up", "login", "idle", "entering", "redirecting" };

        private sealed class Conn
        {
            public long Key;
            public long Seq;
            public string Address = "";
            public string Coarse = "";
            public AddressKind Kind;
            public bool IsLocal;
            public long ConnectedMs;
            public long LastFrameMs;
            public bool HasFrame;
            public ConnectionStage Stage;
            public long StageSinceMs;
            public bool Authenticated;
            public bool Proven;
            public int Handshakes;
            public int CookieRequests;
            public bool KickCounted;
            public bool OverdueReported;
            public bool LoggedInBuckets;
            /// <summary>Unreadable or loopback-claiming address (not the host's own client): one pool for all of them.</summary>
            public bool Pooled;
            /// <summary>The per-address connect token this connection took has not been given back yet.</summary>
            public bool ConnectCharged;
            public double ConnectCost;
            public long ExtendUntilMs;
            public bool BusyExtended;
            public long DropRunStart = NoRun;
            public long LastDropMs = NoRun;
            public TokenBucket Frames;
            public TokenBucket Bytes;

            public bool IsNetworkAddress => Kind == AddressKind.V4 || Kind == AddressKind.V6;
        }

        /// <summary>Which distinct accounts authenticated from an address recently (stored as hashes: the guard keeps no account names).</summary>
        private sealed class AddressAccounts
        {
            private sealed class Entry
            {
                public readonly ulong[] Accounts = new ulong[8];
                public readonly long[] Seen = new long[8];
                public int Count;
                public long Touched;
            }

            private readonly Dictionary<string, Entry> byAddress = new Dictionary<string, Entry>(StringComparer.Ordinal);
            private readonly int maxKeys;
            private readonly ulong seed;

            public AddressAccounts(int maxKeys)
            {
                this.maxKeys = Math.Max(16, maxKeys);
                seed = (ulong)Stopwatch.GetTimestamp() * 0x9E3779B97F4A7C15UL ^ (ulong)Environment.TickCount;
            }

            private ulong Hash(string account)
            {
                ulong h = 14695981039346656037UL ^ seed;
                for (int i = 0; i < account.Length; i++)
                {
                    h ^= account[i];
                    h *= 1099511628211UL;
                }
                return h;
            }

            private static void Prune(Entry e, long now, long windowMs)
            {
                int w = 0;
                for (int i = 0; i < e.Count; i++)
                    if (now - e.Seen[i] <= windowMs && now >= e.Seen[i])
                    {
                        e.Accounts[w] = e.Accounts[i];
                        e.Seen[w] = e.Seen[i];
                        w++;
                    }
                e.Count = w;
            }

            public void Note(string address, string account, long now, long windowMs)
            {
                if (!byAddress.TryGetValue(address, out Entry e))
                {
                    if (byAddress.Count >= maxKeys)
                        MakeRoom(now, windowMs);
                    e = new Entry();
                    byAddress[address] = e;
                }
                Prune(e, now, windowMs);
                e.Touched = now;
                ulong h = Hash(account);
                for (int i = 0; i < e.Count; i++)
                    if (e.Accounts[i] == h)
                    {
                        e.Seen[i] = now;
                        return;
                    }
                if (e.Count < e.Accounts.Length)
                {
                    e.Accounts[e.Count] = h;
                    e.Seen[e.Count] = now;
                    e.Count++;
                    return;
                }
                int oldest = 0; // full: the least recent distinct account makes room (there are far more than the threshold anyway)
                for (int i = 1; i < e.Count; i++)
                    if (e.Seen[i] < e.Seen[oldest])
                        oldest = i;
                e.Accounts[oldest] = h;
                e.Seen[oldest] = now;
            }

            public int Distinct(string address, long now, long windowMs)
            {
                if (!byAddress.TryGetValue(address, out Entry e))
                    return 0;
                Prune(e, now, windowMs);
                return e.Count;
            }

            private void MakeRoom(long now, long windowMs)
            {
                var drop = new List<string>();
                foreach (KeyValuePair<string, Entry> kv in byAddress)
                {
                    Prune(kv.Value, now, windowMs);
                    if (kv.Value.Count == 0)
                        drop.Add(kv.Key);
                }
                foreach (string k in drop)
                    byAddress.Remove(k);
                if (byAddress.Count < maxKeys)
                    return;
                var all = new List<KeyValuePair<string, Entry>>(byAddress);
                all.Sort((a, b) => a.Value.Touched.CompareTo(b.Value.Touched));
                for (int i = 0; i < Math.Max(1, all.Count / 10); i++)
                    byAddress.Remove(all[i].Key);
            }
        }

        private readonly ConnectionGuardOptions o;
        private readonly Func<long> nowMs;
        private readonly IpBanList bans;
        private readonly StrikeLedger<long> strikes;
        private readonly StrikeLedger<string> addressStrikes;
        private readonly KeyedRateLimiter<string> connectPerAddress;
        private readonly KeyedRateLimiter<string> connectPerNetwork;
        private readonly KeyedRateLimiter<string> preAuthBytes;
        private readonly AddressAccounts accounts;
        private readonly AddressAccounts sharedVotes;
        private readonly DefenseControl defense;
        private readonly LogLimiter limiter;
        private readonly SMLog log;
        private readonly IMetrics metrics;
        private readonly ICounter[] rejectedCounters;
        private readonly ICounter[] deadlineCounters;
        private readonly ICounter droppedRate;
        private readonly ICounter droppedBytes;
        private readonly ICounter droppedAggregate;
        private readonly ICounter kicksCounter;
        private readonly ICounter bansCounter;
        private readonly ICounter evictedCounter;
        private readonly ICounter unknownCounter;
        private readonly ICounter loopbackClaimCounter;
        private readonly IGauge connectionsGauge;
        private readonly IGauge preAuthGauge;
        private readonly Dictionary<long, Conn> conns = new Dictionary<long, Conn>();
        private readonly Dictionary<string, int> perAddress = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> preAuthPerAddress = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> preAuthPerNetwork = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> scratchCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, Conn> scratchOldest = new Dictionary<string, Conn>(StringComparer.Ordinal);
        private readonly object gate = new object();
        private int preAuthTotal;
        private long sequence;
        private long lastUnknownLogMs = NoRun;
        private long lastLoopbackLogMs = NoRun;

        public IpBanList Bans => bans;

        /// <summary>The level the caps are scaled by. Shared with the hello budget and the session handlers through the gateway.</summary>
        public DefenseControl Defense => defense;

        public LogLimiter Limiter => limiter;

        public ConnectionGuardOptions Options => o;

        public ConnectionGuard(ConnectionGuardOptions options, Func<long> nowMs = null, IpBanList bans = null, ILogSink sink = null, IMetrics metrics = null, DefenseControl defense = null, LogLimiter limiter = null)
        {
            o = options ?? new ConnectionGuardOptions();
            this.nowMs = nowMs ?? MonotonicClock.Source;
            this.bans = bans ?? new IpBanList(this.nowMs);
            int keys = Math.Max(1000, o.MaxTrackedKeys);
            strikes = new StrikeLedger<long>(o.StrikeDecayPerSecond, keys, this.nowMs);
            addressStrikes = new StrikeLedger<string>(o.AddressDecayPerSecond, keys, this.nowMs);
            connectPerAddress = new KeyedRateLimiter<string>(Math.Max(1, o.ConnectBurstPerAddress), Math.Max(0, o.ConnectPerSecondPerAddress), keys, this.nowMs);
            connectPerNetwork = new KeyedRateLimiter<string>(Math.Max(1, o.ConnectBurstPerCoarse), Math.Max(0, o.ConnectPerSecondPerCoarse), keys, this.nowMs);
            preAuthBytes = new KeyedRateLimiter<string>(Math.Max(1, o.PreAuthBytesBurstPerAddress), Math.Max(0, o.PreAuthBytesPerSecondPerAddress), keys, this.nowMs);
            accounts = new AddressAccounts(keys);
            sharedVotes = new AddressAccounts(keys);
            this.defense = defense ?? new DefenseControl();
            this.metrics = metrics ?? NullMetrics.Instance;
            log = new SMLog(sink, "guard");
            this.limiter = limiter ?? new LogLimiter(this.nowMs);
            rejectedCounters = new ICounter[RejectLabels.Length];
            for (int i = 0; i < rejectedCounters.Length; i++)
                rejectedCounters[i] = this.metrics.Counter("sm_guard_rejected_total{reason=\"" + RejectLabels[i] + "\"}", "Connections refused by the connection guard");
            deadlineCounters = new ICounter[DeadlineLabels.Length];
            for (int i = 0; i < deadlineCounters.Length; i++)
                deadlineCounters[i] = this.metrics.Counter("sm_guard_deadline_total{reason=\"" + DeadlineLabels[i] + "\"}", "Connections that missed a deadline");
            droppedRate = this.metrics.Counter("sm_guard_frames_dropped_total{reason=\"rate\"}", "Frames dropped by a limit");
            droppedBytes = this.metrics.Counter("sm_guard_frames_dropped_total{reason=\"bytes\"}", "Frames dropped by a limit");
            droppedAggregate = this.metrics.Counter("sm_guard_frames_dropped_total{reason=\"address_bytes\"}", "Frames dropped by a limit");
            kicksCounter = this.metrics.Counter("sm_guard_kicks_total", "Connections kicked for abuse");
            bansCounter = this.metrics.Counter("sm_guard_bans_total", "Addresses banned for abuse");
            evictedCounter = this.metrics.Counter("sm_guard_evicted_total", "Unproven connections evicted to make room for a newcomer");
            unknownCounter = this.metrics.Counter("sm_guard_unknown_address_total", "Connections whose address could not be read (they share one limited pool: a bug or a hiding proxy)");
            loopbackClaimCounter = this.metrics.Counter("sm_guard_loopback_claim_total", "Non-local connections whose address reads as loopback (every client behind a local reverse proxy looks like this: they share one pooled limit)");
            connectionsGauge = this.metrics.Gauge("sm_guard_connections", "Connections the guard tracks");
            preAuthGauge = this.metrics.Gauge("sm_guard_preauth_connections", "Connections that have not logged in yet");
        }

        public int Connections
        {
            get
            {
                lock (gate)
                    return conns.Count;
            }
        }

        public int PreAuthConnections
        {
            get
            {
                lock (gate)
                    return preAuthTotal;
            }
        }

        /// <summary>Unauthenticated connections of one address key right now.</summary>
        public int PreAuthOf(string addressKey)
        {
            lock (gate)
                return preAuthPerAddress.TryGetValue(addressKey ?? "", out int n) ? n : 0;
        }

        /// <summary>Connections (any state) of one address key right now.</summary>
        public int ConnectionsOf(string addressKey)
        {
            lock (gate)
                return perAddress.TryGetValue(addressKey ?? "", out int n) ? n : 0;
        }

        // ================================================================== admission
        /// <summary>
        /// A connection arrived. Allow (and perhaps <paramref name="evictKey"/>: another, unproven connection that was removed to make room: the caller disconnects it), or a Reject verdict (the caller closes the
        /// newcomer without doing any work for it). <paramref name="isLocalClient"/> is the ONE exemption from the per-address caps: the host's own client, as the network library says (a remote client cannot claim it).
        /// </summary>
        public GuardVerdict Admit(long connKey, string rawAddress, bool isLocalClient, out long evictKey) => AdmitCore(connKey, rawAddress, isLocalClient, true, out evictKey);

        /// <summary>Compatibility: <c>Admit(key, ip, false)</c> that never evicts (a full pool refuses the newcomer).</summary>
        public GuardVerdict OnConnect(long key, string ip) => AdmitCore(key, ip, false, false, out _);

        private GuardVerdict AdmitCore(long connKey, string rawAddress, bool isLocal, bool allowEvict, out long evictKey)
        {
            evictKey = NoEviction;
            AddressInfo info = AddressKey.ForConnection(rawAddress, isLocal);
            lock (gate)
            {
                if (conns.ContainsKey(connKey))
                    return GuardVerdict.Allow;
                long now = nowMs();
                DefenseLevel level = defense.Level;
                bool unknown = info.Kind == AddressKind.Unknown;
                // A connection that CLAIMS to be loopback but is not the host's own client is every client behind a local reverse proxy, a TLS terminator or a tunnel: as little an address as an unreadable one,
                // so it is filed in the same shared pool (a per-address cap of three would make such a deployment unusable beyond three simultaneous logins).
                bool loopbackClaim = !isLocal && info.Kind == AddressKind.Loopback;
                bool pooled = unknown || loopbackClaim;
                if (unknown)
                    NoteUnknown(now);
                if (!isLocal && bans.IsBanned(info.Key, out _))
                    return Reject(RejectReason.Banned, GuardVerdict.RejectBanned, info);

                int capDivisor = DefenseControl.CapDivisor(level);
                bool shared = !isLocal && !pooled && IsSharedLocked(info.Key, now);
                int maxTotal, maxPre;
                if (pooled)
                {
                    int d = DefenseControl.UnknownPoolDivisor(level);
                    maxTotal = DefenseControl.Scale(o.MaxConnectionsUnknownAddress, d);
                    maxPre = DefenseControl.Scale(o.MaxPreAuthUnknownAddress, d);
                }
                else
                {
                    maxTotal = DefenseControl.Scale(Times(o.MaxConnectionsPerIp, shared ? o.SharedConnectionFactor : 1), capDivisor);
                    maxPre = DefenseControl.Scale(Times(o.MaxPreAuthPerIp, shared ? o.SharedPreAuthFactor : 1), capDivisor);
                }
                int maxPreNetwork = DefenseControl.Scale(o.MaxPreAuthPerCoarse, capDivisor);
                int maxPreCeiling = DefenseControl.Scale(o.MaxPreAuthTotal, capDivisor);
                // an address where an account authenticated lately is "trusted" while the server defends itself: a slice of the pool is kept for it, and it evicts even when it already holds a connection
                bool trusted = !isLocal && !pooled && level != DefenseLevel.Normal && accounts.Distinct(info.Key, now, o.SharedWindowMs) > 0;
                int maxPreTotal = maxPreCeiling;
                if (!isLocal && !trusted && level != DefenseLevel.Normal && maxPreCeiling >= 4)
                    maxPreTotal = maxPreCeiling - Math.Max(1, (int)(maxPreCeiling * Math.Max(0, Math.Min(0.5, o.TrustedReserveFraction))));
                // one (ordinary) address never holds more than its share of the pool: a few real addresses cannot fill it
                if (!pooled && !shared && o.MaxPreAuthShareOfPool > 0 && maxPreCeiling >= MinPoolForShare)
                    maxPre = Math.Min(maxPre, Math.Max(Math.Max(1, o.MinPreAuthShare), (int)(maxPreCeiling * o.MaxPreAuthShareOfPool)));
                double connectCost = shared ? 1.0 / Math.Max(1, o.SharedConnectionFactor) : 1.0;

                perAddress.TryGetValue(info.Key, out int total);
                preAuthPerAddress.TryGetValue(info.Key, out int pre);

                // 0. the address's own room: when its connect tokens or its caps are used up and it holds a connection that has not proven itself (a blind source claiming this address, an idle socket of its own), the
                // newcomer replaces the OLDEST such connection (whose connect token comes back): a source that cannot receive replies can never lock the real owner of an address out of it
                if (!isLocal && allowEvict && (total >= maxTotal || pre >= maxPre || (!pooled && !connectPerAddress.CanTake(info.Key, connectCost))))
                {
                    long own = PickOwnVictim(info.Key, now);
                    if (own != NoEviction)
                    {
                        RemoveLocked(own);
                        evictKey = own;
                        evictedCounter.Inc();
                        limiter.Security(log, "evicted", "unproven connection evicted to make room for a newcomer from its own address", "pool", "address");
                        perAddress.TryGetValue(info.Key, out total);
                        preAuthPerAddress.TryGetValue(info.Key, out pre);
                    }
                }
                preAuthPerNetwork.TryGetValue(info.Coarse, out int preNet);

                bool charged = false;
                if (!isLocal)
                {
                    // 1. connect rate: how fast one address, and one network, may open connections
                    if (!pooled)
                    {
                        if (!connectPerAddress.TryTake(info.Key, connectCost))
                            return Reject(RejectReason.ConnectRateAddress, GuardVerdict.RejectConnectRate, info);
                        charged = true;
                    }
                    if (!connectPerNetwork.TryTake(info.Coarse))
                    {
                        if (charged)
                            connectPerAddress.Refund(info.Key, connectCost);
                        return Reject(RejectReason.ConnectRateNetwork, GuardVerdict.RejectConnectRate, info);
                    }
                    // 2. what ONE address may hold
                    if (total >= maxTotal || pre >= maxPre)
                    {
                        if (charged)
                            connectPerAddress.Refund(info.Key, connectCost);
                        return Reject(total >= maxTotal ? RejectReason.PerAddress : RejectReason.PreAuthPerAddress, GuardVerdict.RejectTooManyFromAddress, info);
                    }
                }

                // 3. the shared pools: when one is full an address with nothing here yet is let in at the cost of one connection of the most represented address: an unproven one if there is one, else a proven
                // one that never finished its hello (a half-open socket), else one that sat in the Secure state without logging in (proof of address is not proof of honesty). The same when the connection table as a whole is full:
                // the oldest idle LoggedIn connection of the address that holds the most gives way (a character in a world never does).
                bool networkFull = !isLocal && !pooled && preNet >= maxPreNetwork;
                bool totalFull = preAuthTotal >= maxPreTotal;
                bool tableFull = !isLocal && o.MaxTotalConnections > 0 && conns.Count >= o.MaxTotalConnections;
                if (!isLocal && (networkFull || totalFull || tableFull) && evictKey == NoEviction)
                {
                    RejectReason why = networkFull ? RejectReason.PreAuthPerNetwork : totalFull ? RejectReason.PreAuthTotal : RejectReason.TotalConnections;
                    long victim = NoEviction;
                    bool mayEvictPreAuth = allowEvict && (total == 0 || trusted);
                    string excludeAddress = total > 0 ? info.Key : null;
                    if (networkFull || totalFull)
                        victim = mayEvictPreAuth ? PickVictim(networkFull ? info.Coarse : null, now, excludeAddress) : NoEviction;
                    else if (allowEvict)
                    {
                        victim = PickIdleLoggedInVictim(info.Key, total, now);
                        if (victim == NoEviction && mayEvictPreAuth && preAuthTotal > 0)
                            victim = PickVictim(null, now, excludeAddress);
                    }
                    if (victim == NoEviction)
                    {
                        if (charged)
                            connectPerAddress.Refund(info.Key, connectCost);
                        return Reject(why, GuardVerdict.RejectTooManyPreAuth, info);
                    }
                    RemoveLocked(victim);
                    evictKey = victim;
                    evictedCounter.Inc();
                    limiter.Security(log, "evicted", "connection evicted to make room for a newcomer", "pool", networkFull ? "network" : totalFull ? "total" : "table");
                }

                if (loopbackClaim)
                    NoteLoopbackClaim(now, total);

                var c = new Conn
                {
                    Key = connKey,
                    Seq = ++sequence,
                    Address = info.Key,
                    Coarse = info.Coarse,
                    Kind = info.Kind,
                    IsLocal = isLocal,
                    Pooled = pooled,
                    ConnectCharged = charged,
                    ConnectCost = connectCost,
                    ConnectedMs = now,
                    LastFrameMs = now,
                    Stage = ConnectionStage.NeedHello,
                    StageSinceMs = now,
                    Frames = new TokenBucket(Math.Max(1, o.PreLoginFrameBurst), Math.Max(0, o.PreLoginFramesPerSecond), nowMs),
                    Bytes = new TokenBucket(Math.Max(1, o.PreLoginBytesBurst), Math.Max(0, o.PreLoginBytesPerSecond), nowMs),
                };
                conns[connKey] = c;
                Increment(perAddress, c.Address);
                Increment(preAuthPerAddress, c.Address);
                Increment(preAuthPerNetwork, c.Coarse);
                preAuthTotal++;
                UpdateGauges();
                return GuardVerdict.Allow;
            }
        }

        /// <summary><paramref name="cap"/> times <paramref name="factor"/> without overflowing (an "unlimited" cap spelled <c>int.MaxValue</c> stays unlimited).</summary>
        private static int Times(int cap, int factor)
        {
            long v = (long)cap * Math.Max(1, factor);
            return v > int.MaxValue ? int.MaxValue : (int)v;
        }

        private GuardVerdict Reject(RejectReason reason, GuardVerdict verdict, AddressInfo info)
        {
            rejectedCounters[(int)reason].Inc();
            limiter.Security(log, RejectLabels[(int)reason], "connection refused", "reason", RejectLabels[(int)reason], "address", info.Key);
            return verdict;
        }

        /// <summary>One line per minute at most: every connection whose address cannot be read lands in one shared pool, which is a bug (a library change, a proxy that hides the clients) that an operator must see.</summary>
        private void NoteUnknown(long now)
        {
            unknownCounter.Inc();
            if (lastUnknownLogMs == NoRun || now - lastUnknownLogMs >= 60_000 || now < lastUnknownLogMs)
            {
                lastUnknownLogMs = now;
                log.Warn("a connection's address could not be read: it shares one limited pool with every other such connection (the network library changed, or a proxy hides the clients: per-address limits and bans cannot work)");
            }
        }

        /// <summary>
        /// Every connection that reads as loopback but is not the host's own client lands in one shared pool (see <see cref="ConnectionGuardOptions.MaxPreAuthUnknownAddress"/>). That is right for a local reverse proxy, which hides
        /// every real client, but it also hides who is abusing: a line per minute at most, once more than a few of them are open, tells an operator that per-address limits and bans cannot work for this deployment.
        /// </summary>
        private void NoteLoopbackClaim(long now, int openFromLoopback)
        {
            loopbackClaimCounter.Inc();
            if (openFromLoopback < 4)
                return; // a developer's second and third editor window is not a deployment problem
            if (lastLoopbackLogMs == NoRun || now - lastLoopbackLogMs >= 60_000 || now < lastLoopbackLogMs)
            {
                lastLoopbackLogMs = now;
                log.Warn("several connections that are not the host's own client report a loopback address: behind a local proxy every client looks like this, so they share one limited pool and per-address limits and bans cannot work (forward the real client address, or accept the pooled limits)");
            }
        }

        /// <summary>
        /// The oldest connection of this very address key that a newcomer from the same address may replace: an UNPROVEN one, else a PROVEN one that never finished its hello and is at least
        /// <see cref="ConnectionGuardOptions.HalfOpenEvictMs"/> old (a half-open socket). Never an authenticated or local one. NoEviction when there is none.
        /// </summary>
        private long PickOwnVictim(string addressKey, long now)
        {
            Conn oldest = null;
            int oldestTier = 0;
            foreach (Conn c in conns.Values)
            {
                if (c.Authenticated || c.IsLocal || c.Address != addressKey)
                    continue;
                int tier = c.Proven ? (c.Stage == ConnectionStage.NeedHello && now - c.StageSinceMs >= o.HalfOpenEvictMs ? 1 : 9) : 0;
                if (tier == 9)
                    continue;
                if (oldest == null || tier < oldestTier || (tier == oldestTier && c.Seq < oldest.Seq))
                {
                    oldest = c;
                    oldestTier = tier;
                }
            }
            return oldest == null ? NoEviction : oldest.Key;
        }

        /// <summary>
        /// The connection to evict for a newcomer whose address holds nothing here, in this order, each time the oldest of the address that has the most of that kind (in the network <paramref name="coarseScope"/>, or anywhere
        /// when null; never in <paramref name="excludeAddress"/>): (0) an UNPROVEN one, (1) a PROVEN one that never finished its hello and is at least <see cref="ConnectionGuardOptions.HalfOpenEvictMs"/> old,
        /// (2) a PROVEN one that has been in the Secure state without logging in for <see cref="ConnectionGuardOptions.ProvenIdleEvictMs"/>, (3) any other PROVEN one that never finished its hello. Never an authenticated or a local one.
        /// NoEviction when there is none.
        /// </summary>
        private long PickVictim(string coarseScope, long now, string excludeAddress)
        {
            for (int tier = 0; tier <= 3; tier++)
            {
                long v = PickVictim(coarseScope, now, tier, excludeAddress);
                if (v != NoEviction)
                    return v;
            }
            return NoEviction;
        }

        private bool InTier(Conn c, long now, int tier)
        {
            switch (tier)
            {
                case 0: return !c.Proven;
                case 1: return c.Proven && c.Stage == ConnectionStage.NeedHello && now - c.StageSinceMs >= o.HalfOpenEvictMs;
                case 2: return c.Proven && c.Stage == ConnectionStage.Secure && now - c.StageSinceMs >= o.ProvenIdleEvictMs;
                default: return c.Proven && c.Stage == ConnectionStage.NeedHello;
            }
        }

        private long PickVictim(string coarseScope, long now, int tier, string excludeAddress)
        {
            scratchCounts.Clear();
            scratchOldest.Clear();
            foreach (Conn c in conns.Values)
            {
                if (c.Authenticated || c.IsLocal || (coarseScope != null && c.Coarse != coarseScope) || (excludeAddress != null && c.Address == excludeAddress))
                    continue;
                if (!InTier(c, now, tier))
                    continue;
                scratchCounts.TryGetValue(c.Address, out int n);
                scratchCounts[c.Address] = n + 1;
                if (!scratchOldest.TryGetValue(c.Address, out Conn oldest) || c.Seq < oldest.Seq)
                    scratchOldest[c.Address] = c;
            }
            Conn best = null;
            int bestCount = 0;
            foreach (KeyValuePair<string, Conn> kv in scratchOldest)
            {
                int count = scratchCounts[kv.Key];
                if (best == null || count > bestCount || (count == bestCount && kv.Value.Seq < best.Seq))
                {
                    best = kv.Value;
                    bestCount = count;
                }
            }
            scratchCounts.Clear();
            scratchOldest.Clear();
            return best == null ? NoEviction : best.Key;
        }

        /// <summary>
        /// For a newcomer when the connection table is full: the connection that has sat at the character list (LoggedIn: not entering, not in a world, not being redirected) the longest, of the address that holds the most
        /// of them. The newcomer's own address must hold fewer connections than that address holds idle ones (<paramref name="newcomerHolds"/>): a fair share, never a swap between equals. NoEviction when there is none.
        /// </summary>
        private long PickIdleLoggedInVictim(string newcomerAddress, int newcomerHolds, long now)
        {
            scratchCounts.Clear();
            scratchOldest.Clear();
            foreach (Conn c in conns.Values)
            {
                if (!c.Authenticated || c.IsLocal || c.Stage != ConnectionStage.LoggedIn || c.Address == newcomerAddress)
                    continue;
                scratchCounts.TryGetValue(c.Address, out int n);
                scratchCounts[c.Address] = n + 1;
                if (!scratchOldest.TryGetValue(c.Address, out Conn oldest) || c.StageSinceMs < oldest.StageSinceMs || (c.StageSinceMs == oldest.StageSinceMs && c.Seq < oldest.Seq))
                    scratchOldest[c.Address] = c;
            }
            Conn best = null;
            int bestCount = 0;
            foreach (KeyValuePair<string, Conn> kv in scratchOldest)
            {
                int count = scratchCounts[kv.Key];
                if (best == null || count > bestCount || (count == bestCount && kv.Value.StageSinceMs < best.StageSinceMs))
                {
                    best = kv.Value;
                    bestCount = count;
                }
            }
            long result = best != null && bestCount > newcomerHolds ? best.Key : NoEviction;
            scratchCounts.Clear();
            scratchOldest.Clear();
            return result;
        }

        public void OnDisconnect(long key)
        {
            lock (gate)
            {
                RemoveLocked(key);
                UpdateGauges();
            }
        }

        private bool RemoveLocked(long key)
        {
            if (!conns.TryGetValue(key, out Conn c))
                return false;
            conns.Remove(key);
            Decrement(perAddress, c.Address);
            if (c.ConnectCharged && !c.Proven)
            {
                c.ConnectCharged = false;
                connectPerAddress.Refund(c.Address, c.ConnectCost); // it never proved it could receive at this address: it must not have used up the real owner's connect tokens
            }
            if (!c.Authenticated)
            {
                Decrement(preAuthPerAddress, c.Address);
                Decrement(preAuthPerNetwork, c.Coarse);
                preAuthTotal = Math.Max(0, preAuthTotal - 1);
            }
            strikes.Clear(key);
            return true;
        }

        private void UpdateGauges()
        {
            connectionsGauge.Set(conns.Count);
            preAuthGauge.Set(preAuthTotal);
        }

        private static void Increment(Dictionary<string, int> d, string key)
        {
            d.TryGetValue(key, out int n);
            d[key] = n + 1;
        }

        private static void Decrement(Dictionary<string, int> d, string key)
        {
            if (!d.TryGetValue(key, out int n))
                return;
            if (n <= 1)
                d.Remove(key);
            else
                d[key] = n - 1;
        }

        // ================================================================== life of a connection
        /// <summary>The login succeeded: the connection no longer counts as pre-authentication and loses its login deadline.</summary>
        public void OnAuthenticated(long key) => OnAuthenticated(key, null);

        /// <summary>
        /// The login succeeded for the account <paramref name="accountKey"/> (any stable text: the account id). Besides the above, the guard learns which accounts use this address: when
        /// <see cref="ConnectionGuardOptions.SharedAccountThreshold"/> distinct ESTABLISHED accounts (see <see cref="ConnectionGuardOptions.SharedAccountMinAgeMs"/>) log in from one address within an hour, on PROVEN connections,
        /// it becomes a SHARED address (higher caps, and a ban only after a flood <see cref="ConnectionGuardOptions.SharedBanFactor"/> times larger). Merely logging in is not enough: an attacker makes three throwaway accounts in a minute.
        /// </summary>
        public void OnAuthenticated(long key, string accountKey) => OnAuthenticated(key, accountKey, true);

        /// <param name="established">The account is old enough to vouch for an address (see <see cref="ConnectionGuardOptions.SharedAccountMinAgeMs"/>): only such accounts, on a PROVEN connection, count toward "shared".</param>
        public void OnAuthenticated(long key, string accountKey, bool established)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return;
                long now = nowMs();
                if (!c.Authenticated)
                {
                    c.Authenticated = true;
                    Decrement(preAuthPerAddress, c.Address);
                    Decrement(preAuthPerNetwork, c.Coarse);
                    preAuthTotal = Math.Max(0, preAuthTotal - 1);
                    if (c.ConnectCharged)
                    {
                        c.ConnectCharged = false;
                        connectPerAddress.Refund(c.Address, c.ConnectCost); // it became a player: it did not come to nothing
                    }
                    UpdateGauges();
                }
                if (!string.IsNullOrEmpty(accountKey) && !c.IsLocal && !c.Pooled)
                {
                    accounts.Note(c.Address, accountKey, now, o.SharedWindowMs); // "an account authenticated from here lately" (the trusted lane under attack)
                    if (established && c.Proven)
                        sharedVotes.Note(c.Address, accountKey, now, o.SharedWindowMs); // a vote for "this address is shared"
                }
            }
        }

        /// <summary>
        /// The connection completed a round trip: it echoed a retry cookie, or sent a frame that opens under keys derived from a server key that was only ever sent to its claimed address (the account session
        /// handler tells the guard); only the real holder of the source address can do either. From now on its abuse may be counted against the address; before it, strikes only ever kick this one
        /// connection (a spoofed source could otherwise frame a victim) and it is the first to be evicted when a pool is full.
        /// </summary>
        public void OnProven(long key)
        {
            lock (gate)
            {
                if (conns.TryGetValue(key, out Conn c))
                    c.Proven = true;
            }
        }

        /// <summary>The connection moved to another stage (its deadline restarts; once it is logged in it gets the roomier frame limits).</summary>
        public void OnStateChanged(long key, ConnectionStage stage)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return;
                long now = nowMs();
                c.Stage = stage;
                c.StageSinceMs = now;
                c.OverdueReported = false;
                if (stage >= ConnectionStage.LoggedIn && !c.LoggedInBuckets)
                {
                    c.LoggedInBuckets = true;
                    c.Frames = new TokenBucket(Math.Max(1, o.FrameBurst), Math.Max(0, o.FramesPerSecond), nowMs);
                    c.Bytes = new TokenBucket(Math.Max(1, o.BytesBurst), Math.Max(0, o.BytesPerSecond), nowMs);
                    c.DropRunStart = NoRun;
                    c.LastDropMs = NoRun;
                }
            }
        }

        /// <summary>The address key the guard filed a connection under (null for a connection it does not know).</summary>
        public string AddressOf(long key)
        {
            lock (gate)
                return conns.TryGetValue(key, out Conn c) ? c.Address : null;
        }

        public bool IsProven(long key)
        {
            lock (gate)
                return conns.TryGetValue(key, out Conn c) && c.Proven;
        }

        /// <summary>This address key is a shared address (several distinct accounts have stayed logged in from it recently: see <see cref="ConnectionGuardOptions.SharedTrustMs"/>).</summary>
        public bool IsShared(string addressKey)
        {
            lock (gate)
                return IsSharedLocked(addressKey, nowMs());
        }

        private bool IsSharedLocked(string addressKey, long now) =>
            !string.IsNullOrEmpty(addressKey) && sharedVotes.Distinct(addressKey, now, o.SharedWindowMs) >= Math.Max(1, o.SharedAccountThreshold);

        /// <summary>An account authenticated from this address key within the last hour: the people a server under attack keeps serving.</summary>
        public bool HasRecentAuthentication(string addressKey)
        {
            lock (gate)
                return !string.IsNullOrEmpty(addressKey) && accounts.Distinct(addressKey, nowMs(), o.SharedWindowMs) > 0;
        }

        // ================================================================== handshakes
        /// <summary>A first hello arrived (answered with a retry cookie: one HMAC): Allow, or Kick after too many on one connection.</summary>
        public GuardVerdict OnCookieRequest(long key)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return GuardVerdict.UnknownConnection;
                c.CookieRequests++;
                if (c.CookieRequests > o.MaxCookieRequests)
                {
                    limiter.Security(log, "cookie_requests", "too many first hellos on one connection", "address", c.Address);
                    return GuardVerdict.Kick;
                }
                return GuardVerdict.Allow;
            }
        }

        /// <summary>A hello that may ask for elliptic-curve work arrived (its retry cookie was accepted, or cookies are switched off; each costs a few elliptic-curve operations): Allow, or Kick after too many attempts on one connection.</summary>
        public GuardVerdict OnHandshakeAttempt(long key)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return GuardVerdict.UnknownConnection;
                c.Handshakes++;
                if (c.Handshakes > o.MaxHandshakeAttempts)
                {
                    limiter.Security(log, "handshake_attempts", "too many hellos on one connection", "address", c.Address);
                    return GuardVerdict.Kick;
                }
                return GuardVerdict.Allow;
            }
        }

        /// <summary>
        /// The server answered this connection's hello with "busy" and told the client to retry in a few seconds: the channel-up deadline is moved so that the retry the server itself asked for can still succeed
        /// on a slow link (never beyond <see cref="ConnectionGuardOptions.ChannelUpMaxMs"/> after connecting, so a connection cannot hold a place for ever by being told "busy").
        /// </summary>
        public void OnBusyAnswered(long key)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return;
                // ONE extension per connection, and none once it did a handshake's elliptic-curve work: the retry the server asked for is covered, a "busy" cannot be farmed to hold a place for 15 s
                if (c.BusyExtended || c.Handshakes > 0)
                    return;
                c.BusyExtended = true;
                long now = nowMs();
                long until = Math.Min(c.ConnectedMs + Math.Max(o.ChannelUpDeadlineMs, o.ChannelUpMaxMs), now + Math.Max(0, o.BusyRetryWindowMs));
                if (until > c.ExtendUntilMs)
                    c.ExtendUntilMs = until;
            }
        }

        // ================================================================== frames
        /// <summary>A frame arrived (its size is not known: only the frame limit applies).</summary>
        public GuardVerdict OnFrame(long key) => OnFrame(key, 0);

        /// <summary>
        /// A frame of <paramref name="bytes"/> bytes arrived: Allow, RateLimited (drop it), or Kick/Ban once a flood has gone on long enough. Dropping a frame is NOT a strike by itself: it becomes one only when the drops
        /// have gone on without a pause for <see cref="ConnectionGuardOptions.SustainedMs"/>, and then a fractional one. (An honest client that stalls and sends everything it queued in one instant is not punished: that is over in a moment.)
        /// </summary>
        public GuardVerdict OnFrame(long key, int bytes)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return GuardVerdict.UnknownConnection;
                long now = nowMs();
                c.LastFrameMs = now;
                c.HasFrame = true;
                ICounter dropped = null;
                if (!c.Frames.TryTake())
                    dropped = droppedRate;
                else if (bytes > 0 && !c.Bytes.TryTake(bytes))
                    dropped = droppedBytes;
                else if (bytes > 0 && !c.Authenticated && !c.IsLocal && !c.Pooled
                         && !preAuthBytes.TryTake(c.Address, IsSharedLocked(c.Address, now) ? Math.Max(1.0, bytes / (double)Math.Max(1, o.SharedConnectionFactor)) : bytes))
                    dropped = droppedAggregate;
                if (dropped == null)
                    return GuardVerdict.Allow;
                dropped.Inc();
                // the drops of one flood are one "run": it starts after a pause (no drop for DropRunGapMs) and only a run that lasts SustainedMs is abuse
                if (c.LastDropMs == NoRun || now < c.LastDropMs || now - c.LastDropMs > o.DropRunGapMs)
                    c.DropRunStart = now;
                c.LastDropMs = now;
                if (now - c.DropRunStart < o.SustainedMs)
                    return GuardVerdict.RateLimited;
                GuardVerdict v = Strike(key, "frame_rate", o.RateLimitedStrike);
                return v == GuardVerdict.Allow ? GuardVerdict.RateLimited : v;
            }
        }

        // ================================================================== strikes
        /// <summary>
        /// Adds a strike (fractions are fine and are never rounded up). Allow while the score is low; Kick past <see cref="ConnectionGuardOptions.KickScore"/>; Ban (the address too) past
        /// <see cref="ConnectionGuardOptions.BanScore"/> or when the address has been kicked often enough (<see cref="ConnectionGuardOptions.AddressBanScore"/>), however many connections that took.
        /// The address is only ever touched when it is PROVEN (the connection's secure channel came up), NOT shared, and the connection has not logged in: any other connection's strikes can only kick that connection.
        /// </summary>
        public GuardVerdict Strike(long key, string reason, double weight = 1.0)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return GuardVerdict.UnknownConnection;
                double score = strikes.Add(key, weight);
                bool kick = score >= o.KickScore;
                bool ban = false;
                if (CanAttributeToAddress(c))
                {
                    double factor = BanFactor(c);
                    if (score >= o.BanScore * factor)
                        ban = true;
                    if (kick && !c.KickCounted)
                    {
                        c.KickCounted = true;
                        if (addressStrikes.Add(c.Address, o.AddressKickWeight) >= o.AddressBanScore * factor)
                            ban = true;
                    }
                }
                if (ban)
                    return BanLocked(c, reason);
                if (kick)
                {
                    kicksCounter.Inc();
                    limiter.Security(log, "kick", "connection kicked", "address", c.Address, "reason", reason ?? "", "score", score.ToString("0.0"));
                    return GuardVerdict.Kick;
                }
                return GuardVerdict.Allow;
            }
        }

        /// <summary>
        /// The session handler closed this connection for abuse (too many invalid requests, a tampered channel): count it against the address like a kick, when it can be (proven, not shared, not logged in).
        /// Returns Ban when that made the address's score cross the ban line, else Allow (the connection is closed by the caller anyway).
        /// </summary>
        public GuardVerdict OnKicked(long key, string reason)
        {
            lock (gate)
            {
                if (!conns.TryGetValue(key, out Conn c))
                    return GuardVerdict.UnknownConnection;
                kicksCounter.Inc();
                if (CanAttributeToAddress(c) && !c.KickCounted)
                {
                    c.KickCounted = true;
                    if (addressStrikes.Add(c.Address, o.AddressKickWeight) >= o.AddressBanScore * BanFactor(c))
                        return BanLocked(c, reason);
                }
                return GuardVerdict.Allow;
            }
        }

        private bool CanAttributeToAddress(Conn c) => c.Proven && !c.Authenticated && !c.IsLocal && c.IsNetworkAddress;

        /// <summary>Ban scores are multiplied by this for a shared address (one rowdy member of a household must not get everybody banned; a flood that keeps coming still does).</summary>
        private double BanFactor(Conn c) => IsSharedLocked(c.Address, nowMs()) ? Math.Max(1.0, o.SharedBanFactor) : 1.0;

        private GuardVerdict BanLocked(Conn c, string reason)
        {
            long length = o.BanDoubling ? bans.Ban(c.Address, Math.Min(o.BanMs, o.MaxBanMs), reason) : bans.BanFixed(c.Address, Math.Min(o.BanMs, o.MaxBanMs), reason);
            if (length <= 0)
            {
                kicksCounter.Inc();
                return GuardVerdict.Kick; // an address that cannot be banned is only kicked
            }
            bansCounter.Inc();
            limiter.Security(log, "ban", "address banned", "address", c.Address, "reason", reason ?? "", "ms", length.ToString());
            return GuardVerdict.Ban;
        }

        /// <summary>An operator bans an address (any text form; an IPv6 address bans its whole /64). 0 when the address cannot be banned (loopback, unreadable).</summary>
        public long BanAddress(string rawAddress, long lengthMs, string reason)
        {
            AddressInfo info = AddressKey.Parse(rawAddress);
            return info.IsNetwork ? bans.BanFixed(info.Key, lengthMs, reason) : 0;
        }

        // ================================================================== deadlines
        /// <summary>
        /// The connections that missed their deadline (call every second or so; the caller disconnects them): no first frame within <see cref="ConnectionGuardOptions.FirstFrameDeadlineMs"/>, no secure channel
        /// within <see cref="ConnectionGuardOptions.ChannelUpDeadlineMs"/>, no login within <see cref="ConnectionGuardOptions.LoginDeadlineMs"/> of the channel coming up, no frame of any kind for
        /// <see cref="ConnectionGuardOptions.LoggedInIdleMs"/> while logged in and idle, a character that stays "entering" for <see cref="ConnectionGuardOptions.EnteringDeadlineMs"/>. A connection is listed
        /// (and counted in the metrics) once per stage.
        /// </summary>
        public List<long> Overdue()
        {
            var result = new List<long>();
            lock (gate)
            {
                long now = nowMs();
                // under pressure (the pre-authentication pool is filling up) a connection that sits in the Secure state without logging in has a shorter deadline
                int ceiling = DefenseControl.Scale(o.MaxPreAuthTotal, DefenseControl.CapDivisor(defense.Level));
                bool pressure = preAuthTotal >= Math.Max(1.0, Math.Min(1.0, o.PoolPressureFraction) * ceiling);
                bool tablePressure = o.MaxTotalConnections > 0 && conns.Count >= Math.Max(1.0, Math.Min(1.0, o.ConnectionPressureFraction) * o.MaxTotalConnections);
                foreach (KeyValuePair<long, Conn> kv in conns)
                {
                    Conn c = kv.Value;
                    if (c.OverdueReported)
                        continue;
                    int factor = c.IsLocal ? Math.Max(1, o.LocalDeadlineFactor) : 1;
                    long age = now - c.ConnectedMs;
                    long inStage = now - c.StageSinceMs;
                    DeadlineReason? why = null;
                    switch (c.Stage)
                    {
                        case ConnectionStage.NeedHello:
                        {
                            long channelUp = o.ChannelUpDeadlineMs * factor;
                            if (c.ExtendUntilMs > 0)
                                channelUp = Math.Max(channelUp, c.ExtendUntilMs - c.ConnectedMs);
                            if (!c.HasFrame && age > o.FirstFrameDeadlineMs * factor)
                                why = DeadlineReason.FirstFrame;
                            else if (age > channelUp)
                                why = DeadlineReason.ChannelUp;
                            break;
                        }
                        case ConnectionStage.Secure:
                        {
                            long login = o.LoginDeadlineMs * factor;
                            if (pressure && !c.IsLocal)
                                login = Math.Min(login, Math.Max(1, o.LoginDeadlineUnderPressureMs));
                            if (inStage > login)
                                why = DeadlineReason.Login;
                            break;
                        }
                        case ConnectionStage.LoggedIn:
                        {
                            // idle (no frame at all) OR simply too long at the character list, pings or not: a socket that only keeps the library's room occupied must go
                            long hard = Math.Max(o.LoggedInIdleMs, tablePressure ? o.LoggedInMaxUnderPressureMs : o.LoggedInMaxMs);
                            if (now - c.LastFrameMs > o.LoggedInIdleMs * factor || (hard > 0 && inStage > hard * factor))
                                why = DeadlineReason.Idle;
                            break;
                        }
                        case ConnectionStage.Entering:
                            if (inStage > o.EnteringDeadlineMs * factor)
                                why = DeadlineReason.Entering;
                            break;
                        case ConnectionStage.Redirecting:
                            if (inStage > o.RedirectingDeadlineMs * factor)
                                why = DeadlineReason.Redirecting;
                            break;
                    }
                    if (why.HasValue)
                    {
                        c.OverdueReported = true;
                        deadlineCounters[(int)why.Value].Inc();
                        limiter.Security(log, "deadline_" + DeadlineLabels[(int)why.Value], "connection missed a deadline", "stage", c.Stage.ToString(), "reason", DeadlineLabels[(int)why.Value]);
                        // a PROVEN connection that sat in the Secure state until the login deadline counts a little against its address: a holder that reconnects and idles again and again is eventually refused for a while
                        if (why.Value == DeadlineReason.Login && o.AddressIdleWeight > 0 && CanAttributeToAddress(c) && addressStrikes.Add(c.Address, o.AddressIdleWeight) >= o.AddressBanScore * BanFactor(c))
                            BanLocked(c, "idle until the login deadline, again and again");
                        result.Add(kv.Key);
                    }
                }
            }
            return result;
        }
    }

    /// <summary>
    /// Bounds the CPU that password hashing and handshakes can take: at most <c>maxConcurrent</c> pieces of work run at once.
    /// <para><b>On the server path there is NO waiting queue</b> (<c>maxWaiting</c> 0, the default): when every slot is busy <see cref="TryRun"/> answers false at once and the caller says "busy, try again in a
    /// moment". A thread that parks while it waits for a slot is a thread an attacker can hold (a flood of logins parked every pool thread that heartbeats and saves also need), and a deep queue only adds
    /// latency for the people who are queued behind the flood. A flood of logins then costs the attacker's own logins, not the server's frame time.</para>
    /// <para>A waiting queue (<c>maxWaiting</c> above 0) and <see cref="RunBlocking"/> exist for OPERATOR TOOLS only (the editor's account window, a command line that makes an account): a person is waiting for them and
    /// nobody can flood them. Never use either from code a client can trigger.</para>
    /// </summary>
    public sealed class HashingGate
    {
        private readonly SemaphoreSlim running;
        private readonly int capacity;
        private readonly int maxWaiting;
        private readonly object statsGate = new object();
        private int waiting;
        private long rejected;
        private long completed;
        private double averageWorkMs;
        private bool hasAverage;

        /// <param name="maxConcurrent">Slots (at least 1).</param>
        /// <param name="maxWaiting">0 (the default) = never wait: refuse at once. Above 0: a bounded queue of waiting threads (operator tools only).</param>
        public HashingGate(int maxConcurrent, int maxWaiting = 0)
        {
            capacity = Math.Max(1, maxConcurrent);
            running = new SemaphoreSlim(capacity, capacity);
            this.maxWaiting = Math.Max(0, maxWaiting);
        }

        /// <summary>Slots for client-triggered work: half the cores (at least one), and no waiting queue.</summary>
        public static int DefaultSlots => Math.Max(1, Environment.ProcessorCount / 2);

        /// <summary>The gate a server uses: <see cref="DefaultSlots"/> slots and NO queue.</summary>
        public static HashingGate CreateDefault() => new HashingGate(DefaultSlots, 0);

        /// <summary>How many pieces of work may run at once.</summary>
        public int Capacity => capacity;

        /// <summary>Slots in use right now.</summary>
        public int Running => capacity - running.CurrentCount;

        public long Rejected => Interlocked.Read(ref rejected);

        /// <summary>Pieces of work that ran to the end (or threw) in a slot.</summary>
        public long Completed => Interlocked.Read(ref completed);

        public int Waiting => Volatile.Read(ref waiting);

        /// <summary>A moving average of how long a piece of work took (milliseconds; 0 until something ran). What a global budget is derived from: the real cost on THIS machine and runtime.</summary>
        public double AverageWorkMs
        {
            get
            {
                lock (statsGate)
                    return hasAverage ? averageWorkMs : 0.0;
            }
        }

        /// <summary>Records how long a piece of work took (the gate does it itself; tests and calibration may add readings).</summary>
        public void ObserveWorkMs(double ms)
        {
            if (ms < 0 || double.IsNaN(ms) || double.IsInfinity(ms))
                return;
            Interlocked.Increment(ref completed);
            lock (statsGate)
            {
                averageWorkMs = hasAverage ? averageWorkMs * 0.8 + ms * 0.2 : ms;
                hasAverage = true;
            }
        }

        /// <summary>Runs <paramref name="work"/> when a slot is free; false at once when none is (and, with a waiting queue, when the queue is full too).</summary>
        public bool TryRun<T>(Func<T> work, out T result)
        {
            result = default(T);
            if (!running.Wait(0))
            {
                if (maxWaiting <= 0 || Interlocked.Increment(ref waiting) > maxWaiting)
                {
                    if (maxWaiting > 0)
                        Interlocked.Decrement(ref waiting);
                    Interlocked.Increment(ref rejected);
                    return false;
                }
                running.Wait();
                Interlocked.Decrement(ref waiting);
            }
            long started = Stopwatch.GetTimestamp();
            try
            {
                result = work();
                return true;
            }
            finally
            {
                ObserveWorkMs((Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
                running.Release();
            }
        }

        /// <summary>Waits for a slot and runs <paramref name="work"/>. FOR OPERATOR TOOLS ONLY (it parks the calling thread): never from code a client can trigger.</summary>
        public T RunBlocking<T>(Func<T> work)
        {
            running.Wait();
            long started = Stopwatch.GetTimestamp();
            try
            {
                return work();
            }
            finally
            {
                ObserveWorkMs((Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
                running.Release();
            }
        }
    }
}
