using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace GameNet.Security
{
    /// <summary>
    /// Stateless retry cookies: the proof that whoever sent a hello can RECEIVE at the address it came from. A first hello costs the server ONE HMAC and is answered with a short cookie
    /// (<see cref="SecureChannelProtocol.TypeCookie"/>); only a hello that comes back with that cookie reaches the elliptic-curve work. A source that was spoofed, or a client that never reads
    /// its replies, never obtains one, so it cannot make the server do a Diffie-Hellman, and the (smaller) cookie reply cannot be used to amplify traffic towards a victim.
    /// <para>cookie = first 16 bytes of <c>HMAC-SHA256(secret, "SMCK1" | connection key (8 bytes, big endian) | address key)</c>. The secret is random (from <see cref="SystemRandom"/>) and ROTATES every
    /// <see cref="RotateMs"/>; the previous secret is still accepted, so a cookie lives between one and two periods. Each secret is stamped with the time it was made and is NEVER accepted when it is
    /// two periods old or more, however late the (lazy) rotation happened: an idle server rotates when it is next used, and a secret that was current when the server fell quiet is refused as soon as it is that old. Nothing is stored per connection: the server remembers nothing about a cookie it issued. The comparison is constant time.</para>
    /// Thread-safe.
    /// </summary>
    public sealed class RetryCookies
    {
        /// <summary>Bytes of a cookie.</summary>
        public const int CookieSize = SecureChannelProtocol.CookieSize;
        /// <summary>How long a secret is used before the next one takes over.</summary>
        public const long RotateMs = 60_000;

        private static readonly byte[] Label = Encoding.ASCII.GetBytes("SMCK1");

        private readonly Func<long> nowMs;
        private readonly IRandomSource rng;
        private readonly object gate = new object();
        private HMACSHA256 current;
        private HMACSHA256 previous;
        private long currentSince;
        private long previousSince;

        public RetryCookies(Func<long> nowMs = null, IRandomSource rng = null)
        {
            this.nowMs = nowMs ?? MonotonicClock.Source;
            this.rng = rng ?? SystemRandom.Instance;
        }

        /// <summary>The cookie for this connection at this address.</summary>
        public byte[] Issue(long connKey, string addressKey)
        {
            lock (gate)
            {
                Rotate(nowMs());
                return Compute(current, connKey, addressKey);
            }
        }

        /// <summary>Is the <see cref="CookieSize"/> bytes at <paramref name="offset"/> of <paramref name="data"/> a cookie this server issued (this period or the one before) for this connection and address?</summary>
        public bool Verify(byte[] data, int offset, long connKey, string addressKey)
        {
            if (data == null || offset < 0 || data.Length - offset < CookieSize)
                return false;
            var given = new byte[CookieSize];
            Buffer.BlockCopy(data, offset, given, 0, CookieSize);
            lock (gate)
            {
                Rotate(nowMs());
                byte[] a = Compute(current, connKey, addressKey);
                long now = nowMs();
                byte[] b = previous != null ? Compute(previous, connKey, addressKey) : new byte[CookieSize];
                bool okA = ConstantTime.AreEqual(a, given);
                // the retired secret counts only while it is less than two periods old (the rotation is lazy: it may have been retired late)
                bool okB = previous != null & ConstantTime.AreEqual(b, given) & now >= previousSince & now - previousSince < 2 * RotateMs; // both are always computed and compared: no timing difference tells which secret matched
                return okA | okB;
            }
        }

        /// <summary>Retires the secrets now (tests, or an operator who suspects one leaked): every outstanding cookie stops working.</summary>
        public void Reset()
        {
            lock (gate)
            {
                current?.Dispose();
                previous?.Dispose();
                current = null;
                previous = null;
            }
        }

        private void Rotate(long now)
        {
            if (current == null)
            {
                current = NewMac();
                previous = null;
                currentSince = now;
                previousSince = now;
                return;
            }
            if (now < currentSince)
            {
                currentSince = now; // a clock that went back (only a test's clock can): do not keep a secret "from the future"
                return;
            }
            long age = now - currentSince;
            if (age < RotateMs)
                return;
            previous?.Dispose();
            if (age >= 2 * RotateMs)
            {
                // idle for two periods or more: even the current secret is too old to be remembered
                current.Dispose();
                previous = null;
            }
            else
            {
                previous = current;
                previousSince = currentSince;
            }
            current = NewMac();
            currentSince = now;
        }

        private HMACSHA256 NewMac()
        {
            var secret = new byte[32];
            rng.GetBytes(secret);
            var mac = new HMACSHA256(secret);
            Array.Clear(secret, 0, secret.Length);
            return mac;
        }

        private static byte[] Compute(HMACSHA256 mac, long connKey, string addressKey)
        {
            byte[] address = Encoding.UTF8.GetBytes(addressKey ?? "");
            var data = new byte[Label.Length + 8 + address.Length];
            Buffer.BlockCopy(Label, 0, data, 0, Label.Length);
            for (int i = 0; i < 8; i++)
                data[Label.Length + i] = (byte)(connKey >> (8 * (7 - i)));
            Buffer.BlockCopy(address, 0, data, Label.Length + 8, address.Length);
            byte[] full = mac.ComputeHash(data);
            var cookie = new byte[CookieSize];
            Buffer.BlockCopy(full, 0, cookie, 0, CookieSize);
            return cookie;
        }
    }

    /// <summary>
    /// How a server admits the handshakes (hellos) of strangers: plain data that the account handler reads at every hello (so an operator may change it while the server runs).
    /// </summary>
    public sealed class HandshakeAdmissionOptions
    {
        /// <summary>
        /// DEFAULT ON. A first hello is answered with a stateless retry cookie (<see cref="RetryCookies"/>: one HMAC, a reply shorter than the hello) and only a hello that comes back with it reaches the
        /// elliptic-curve work. That proves the sender can RECEIVE at the address it came from, which is what makes the later bookkeeping about an address (strikes, bans) trustworthy and keeps a spoofed source from
        /// making the server do Diffie-Hellman for it or reflect more bytes than it was sent.
        /// <para>Switch it OFF only when the transport already proves the sender's address (a connection-oriented, verified-source transport such as DTLS or a relay service), so the cookie round trip buys nothing and
        /// costs a round trip of latency. Everything else stays as it is: the version byte, the hello budgets (global and per address), the handshake slot, the work queue. A hello is then answered by the
        /// handshake reply directly (the reply and the server info are a few dozen bytes each, and how many of them an address can ask for is bounded by the per-address hello budget: one per two seconds, burst
        /// two); and a connection counts as PROVEN (its address may be held to account) only after it has sent a frame that opened under the new keys, which a spoofed source cannot do.</para>
        /// </summary>
        public bool RequireRetryCookie = true;

        /// <summary>The share of ONE core that strangers' hellos may use together (0.25 = a quarter): the global hello budget is sized from it and from the measured cost of a hello.</summary>
        public double MaxCoreFraction = 0.25;

        /// <summary>Seconds' worth of the global hello budget that may be spent in one burst.</summary>
        public double BurstSeconds = 2.0;

        /// <summary>Hellos one address may send in a burst...</summary>
        public double PerAddressBurst = 2;

        /// <summary>...and then this many per second (0.5 = one per two seconds).</summary>
        public double PerAddressPerSecond = 0.5;

        /// <summary>The global and per-address hello budget these options describe, for a measured <paramref name="cost"/> (see <see cref="HelloCostProbe"/>).</summary>
        public HelloBudget CreateBudget(HelloCost cost, Func<long> nowMs = null) =>
            HelloBudget.FromCost(cost, MaxCoreFraction, BurstSeconds, nowMs, PerAddressBurst, PerAddressPerSecond);
    }

    /// <summary>What one hello costs the server, measured on THIS machine and THIS runtime.</summary>
    public readonly struct HelloCost
    {
        /// <summary>A hello is three X25519 scalar multiplications (the client's ephemeral key against the server's static key, the server's ephemeral against the client's ephemeral, and the key agreement check).</summary>
        public const int ScalarMultsPerHello = 3;

        /// <summary>Microseconds for one X25519 scalar multiplication.</summary>
        public readonly double ScalarMultMicros;
        /// <summary>Microseconds of CPU one hello takes (<see cref="ScalarMultsPerHello"/> multiplications).</summary>
        public readonly double HelloMicros;
        /// <summary>How many timings the figure comes from (0 = it was supplied, not measured).</summary>
        public readonly int Samples;

        public HelloCost(double scalarMultMicros, int samples)
        {
            ScalarMultMicros = Math.Max(0.001, scalarMultMicros);
            HelloMicros = ScalarMultMicros * ScalarMultsPerHello;
            Samples = samples;
        }

        /// <summary>A cost that was supplied rather than measured (tests, an operator override).</summary>
        public static HelloCost FromScalarMultMicros(double micros) => new HelloCost(micros, 0);

        /// <summary>The figures as text (a log line).</summary>
        public override string ToString() => ScalarMultMicros.ToString("0.0") + " us per scalar multiplication, " + HelloMicros.ToString("0.0") + " us per hello";
    }

    /// <summary>Times a few REAL X25519 scalar multiplications (nothing is assumed about the machine: Mono and IL2CPP may be several times slower than a JIT) so that the hello budget can be sized from the truth.</summary>
    public static class HelloCostProbe
    {
        private static readonly object Gate = new object();
        private static HelloCost cached;
        private static bool measured;

        /// <summary>Measured once per process, on first use (about a sixth of a second: see <see cref="Measure"/>).</summary>
        public static HelloCost Cached
        {
            get
            {
                lock (Gate)
                {
                    if (!measured)
                    {
                        cached = Measure();
                        measured = true;
                    }
                    return cached;
                }
            }
        }

        /// <summary>
        /// The LOWER QUARTILE of <paramref name="rounds"/> timed multiplications, taken after the code has been run for at least <paramref name="warmupMs"/> milliseconds.
        /// <para>The warm-up is a duration, not a count: a .NET runtime starts every method in an unoptimised tier and promotes it only after about thirty calls and a short delay, so the first handful of multiplications are
        /// several times slower than the steady state (in one run on a 4-core container with .NET 8: 5.5 and 7.9 ms for the first two probes against 0.7 ms for the ones after them) and a budget sized from them would be several times too small for the whole life of the process.</para>
        /// <para>A round that a garbage collection, another process or the scheduler interrupted is too slow, and on a busy machine most rounds are (the budget is a share of CPU TIME, and a time slice taken by somebody
        /// else is not a cost of the hello): a low quantile is the closest wall-clock figure to the CPU time, and the one anomalously fast round that a plain minimum would trust is ignored.</para>
        /// </summary>
        public static HelloCost Measure(int rounds = 15, int warmupMs = 150, IRandomSource rng = null)
        {
            rounds = Math.Max(1, rounds);
            IRandomSource source = rng ?? SystemRandom.Instance;
            var scalar = new byte[Curve25519.KeySize];
            var seed = new byte[Curve25519.KeySize];
            source.GetBytes(scalar);
            source.GetBytes(seed);
            byte[] point = Curve25519.ScalarMultBase(seed);
            long warmUntil = Stopwatch.GetTimestamp() + Math.Max(0, warmupMs) * Stopwatch.Frequency / 1000;
            for (int calls = 0; calls < 3 || Stopwatch.GetTimestamp() < warmUntil; calls++)
                point = Curve25519.ScalarMult(scalar, point);
            var micros = new double[rounds];
            for (int i = 0; i < rounds; i++)
            {
                long start = Stopwatch.GetTimestamp();
                point = Curve25519.ScalarMult(scalar, point);
                micros[i] = (Stopwatch.GetTimestamp() - start) * 1_000_000.0 / Stopwatch.Frequency;
            }
            Array.Sort(micros);
            return new HelloCost(micros[rounds / 4], rounds);
        }
    }

    /// <summary>What the <see cref="HelloBudget"/> decided about one hello.</summary>
    public enum HelloVerdict
    {
        /// <summary>Go ahead and do the handshake.</summary>
        Allow = 0,
        /// <summary>This ADDRESS has used its hello budget (one per two seconds, burst two).</summary>
        BusyAddress,
        /// <summary>The server as a whole has no handshake budget left (the share of one core it may spend on strangers' hellos).</summary>
        BusyGlobal,
    }

    /// <summary>
    /// How many handshakes (three X25519 multiplications each: the dearest thing a stranger can ask of the server before logging in, because it is cheap to send and costly to answer) the server will start.
    /// <list type="bullet">
    /// <item>A GLOBAL bucket sized from a measured cost (<see cref="HelloCost"/>): at most <c>maxCoreFraction</c> of ONE core (a quarter by default) goes on hellos, on any machine where one hello costs less than
    /// <c>maxCoreFraction / <see cref="MinPerSecond"/></c> seconds. (Below that rate the floor wins: a runtime so slow that a hello takes half a second or more would otherwise admit nobody at all. The cost is measured once at
    /// start-up and not re-measured while the server runs.)</item>
    /// <item>A bucket PER ADDRESS: one hello per two seconds, burst two (a shared address, where several accounts log in, gets four times that).</item>
    /// <item>The <see cref="DefenseLevel"/> scales the global bucket (a hello costs 2 tokens when Elevated, 4 when UnderAttack: the budget is halved and quartered; a bucket smaller than that cost is emptied by a hello
    /// instead of never admitting anybody), and UnderAttack keeps a small RESERVE lane for addresses that authenticated recently, so the people who were already here keep logging in while a flood of strangers is starved.
    /// The lane is a MITIGATION, not a guarantee: "authenticated recently" costs an attacker one throwaway account per address, so every trusted address gets its OWN slice of the lane (a share that shrinks as more
    /// trusted addresses are active at once, never more than the per-address rate) and no number of them can use more than the lane holds; with enough addresses they can still crowd the lane out.</item>
    /// </list>
    /// A refused hello costs the server nothing else: the answer is one byte (<see cref="SecureChannelProtocol.TypeBusy"/>). Thread-safe.
    /// </summary>
    public sealed class HelloBudget
    {
        /// <summary>The share of the global budget that all unreadable (and loopback-claiming) addresses may use together.</summary>
        public const double PooledShare = 0.5;

        private readonly TokenBucket global;
        private readonly TokenBucket reserve;
        private readonly TokenBucket pooled;
        private readonly KeyedRateLimiter<string> perAddress;
        private readonly int sharedFactor;
        private readonly ReserveLane lane;
        private readonly double reserveRate;
        private readonly double sliceCap;

        /// <summary>The lowest rate <see cref="FromCost"/> ever gives (hellos per second): a measurement must not be able to lock everybody out.</summary>
        public const double MinPerSecond = 0.5;

        /// <summary>Hellos per second the server as a whole may start.</summary>
        public double PerSecond { get; }

        /// <summary>The burst: hellos that may arrive at once after a quiet period.</summary>
        public double Burst { get; }

        public HelloBudget(double perSecond, double burst, double perAddressBurst = 2, double perAddressPerSecond = 0.5, Func<long> nowMs = null, int maxAddresses = 100_000, int sharedFactor = 4, double reserveShare = 0.25)
        {
            if (perSecond <= 0 || burst < 1)
                throw new ArgumentOutOfRangeException(nameof(perSecond));
            Func<long> clock = nowMs ?? MonotonicClock.Source;
            PerSecond = perSecond;
            Burst = burst;
            global = new TokenBucket(burst, perSecond, clock);
            double share = Math.Max(0.01, Math.Min(1.0, reserveShare));
            reserve = new TokenBucket(Math.Max(1.0, burst * share), perSecond * share, clock);
            reserveRate = perSecond * share;
            double perAddressRate = Math.Max(0.0, perAddressPerSecond);
            sliceCap = Math.Max(1.0, perAddressBurst);
            lane = new ReserveLane(Math.Max(16, maxAddresses), perAddressRate, sliceCap, clock);
            perAddress = new KeyedRateLimiter<string>(Math.Max(1, perAddressBurst), Math.Max(0.0, perAddressPerSecond), Math.Max(16, maxAddresses), clock);
            // everybody whose address cannot be read, and everybody who claims to be loopback, is ONE address as far as the per-address bucket goes: giving them 0.5 hellos a second TOGETHER
            // would lock out a server whose network library stopped reporting addresses, so they share a bucket worth half of the global budget instead
            pooled = new TokenBucket(Math.Max(2.0, burst * PooledShare), Math.Max(0.1, perSecond * PooledShare), clock);
            this.sharedFactor = Math.Max(1, sharedFactor);
        }

        /// <summary>
        /// A budget for a measured cost: <c>maxCoreFraction</c> of one core (0.25 = a quarter) spent at <see cref="HelloCost.HelloMicros"/> per hello, with a burst of <paramref name="burstSeconds"/> seconds' worth.
        /// The rate is kept between <see cref="MinPerSecond"/> and 10,000 hellos a second so that a freak measurement cannot lock everybody out or switch the limit off.
        /// </summary>
        public static HelloBudget FromCost(HelloCost cost, double maxCoreFraction = 0.25, double burstSeconds = 2.0, Func<long> nowMs = null, double perAddressBurst = 2, double perAddressPerSecond = 0.5)
        {
            double fraction = Math.Max(0.01, Math.Min(1.0, maxCoreFraction));
            double rate = fraction * 1_000_000.0 / Math.Max(1.0, cost.HelloMicros);
            rate = Math.Max(MinPerSecond, Math.Min(10_000.0, rate));
            double burst = Math.Max(4.0, rate * Math.Max(0.5, burstSeconds));
            return new HelloBudget(rate, burst, perAddressBurst, perAddressPerSecond, nowMs);
        }

        /// <summary>
        /// May this address start a handshake now? <paramref name="exempt"/>: the host's own client (never limited). <paramref name="trusted"/>: an account authenticated from this address within the last hour (or it is
        /// loopback): it may use the reserve lane when <paramref name="level"/> is UnderAttack. <paramref name="shared"/>: a shared address (more hellos per address).
        /// </summary>
        public HelloVerdict TryAcquire(string addressKey, bool trusted, bool shared, DefenseLevel level, bool exempt = false)
        {
            if (exempt)
                return HelloVerdict.Allow;
            bool pool = addressKey == AddressKey.UnknownKey || addressKey == AddressKey.LoopbackKey || string.IsNullOrEmpty(addressKey);
            if (pool ? !pooled.TryTake(1.0) : !perAddress.TryTake(addressKey, shared ? 1.0 / sharedFactor : 1.0))
                return HelloVerdict.BusyAddress;
            // (a bucket smaller than the cost of a hello at this level is emptied by one: it must not be a bucket that can never admit anybody)
            if (global.TryTake(Math.Min(DefenseControl.HelloDivisor(level), global.Capacity)))
                return HelloVerdict.Allow;
            if (level == DefenseLevel.UnderAttack && trusted)
            {
                // the reserve lane: this address's own slice first (nobody can take more than its share), then the lane's pool; pooled addresses (unreadable, loopback) have no slice of their own
                bool slice = pool || lane.TryTake(addressKey, reserveRate);
                if (slice && reserve.TryTake(1.0))
                    return HelloVerdict.Allow;
            }
            return HelloVerdict.BusyGlobal;
        }

        /// <summary>
        /// The reserve lane's per-address slices. An address's slice refills at <c>min(perAddressRate, reserveRate / (2 x active))</c> where <c>active</c> is how many trusted addresses asked in the last twenty to forty
        /// seconds: with one trusted address it gets the whole per-address rate, with two hundred each gets a small share and together they use at most half of the lane. The slice is spent whether or not the pool
        /// had a token (an address that keeps asking while the lane is empty does not get to ask again sooner). Bounded: at most <c>maxKeys</c> addresses are tracked.
        /// </summary>
        private sealed class ReserveLane
        {
            private sealed class Slice
            {
                public double Tokens;
                public long At;
            }

            private const long WindowMs = 20_000;

            private readonly Dictionary<string, Slice> slices = new Dictionary<string, Slice>(StringComparer.Ordinal);
            private HashSet<string> current = new HashSet<string>(StringComparer.Ordinal);
            private HashSet<string> previous = new HashSet<string>(StringComparer.Ordinal);
            private readonly int maxKeys;
            private readonly double perAddressRate;
            private readonly double capacity;
            private readonly Func<long> nowMs;
            private readonly object gate = new object();
            private long windowStart;
            private bool started;

            public ReserveLane(int maxKeys, double perAddressRate, double capacity, Func<long> nowMs)
            {
                this.maxKeys = maxKeys;
                this.perAddressRate = perAddressRate;
                this.capacity = capacity;
                this.nowMs = nowMs;
            }

            public bool TryTake(string address, double reserveRate)
            {
                lock (gate)
                {
                    long now = nowMs();
                    if (!started || now < windowStart)
                    {
                        started = true;
                        windowStart = now;
                    }
                    if (now - windowStart >= WindowMs)
                    {
                        if (now - windowStart >= 2 * WindowMs)
                            previous.Clear();
                        else
                        {
                            HashSet<string> old = previous;
                            previous = current;
                            current = old;
                        }
                        current.Clear();
                        windowStart = now;
                    }
                    if (current.Count < maxKeys)
                        current.Add(address);
                    int active = Math.Max(1, Math.Max(current.Count, previous.Count)); // (the larger of the last two windows: cheap, and about right)
                    double rate = Math.Min(perAddressRate, 0.5 * reserveRate / active);
                    if (!slices.TryGetValue(address, out Slice s))
                    {
                        if (slices.Count >= maxKeys)
                        {
                            Trim(now);
                            if (slices.Count >= maxKeys)
                                return false; // the table is full of recently active addresses: nothing new gets a slice
                        }
                        s = new Slice { Tokens = capacity, At = now };
                        slices[address] = s;
                    }
                    if (now > s.At)
                        s.Tokens = Math.Min(capacity, s.Tokens + (now - s.At) * rate / 1000.0);
                    s.At = now;
                    if (s.Tokens < 1.0 - 1e-9)
                        return false;
                    s.Tokens = Math.Max(0.0, s.Tokens - 1.0);
                    return true;
                }
            }

            private void Trim(long now)
            {
                var drop = new List<string>();
                foreach (KeyValuePair<string, Slice> kv in slices)
                    if (now - kv.Value.At > 2 * WindowMs)
                        drop.Add(kv.Key);
                foreach (string k in drop)
                    slices.Remove(k);
            }
        }
    }
}
