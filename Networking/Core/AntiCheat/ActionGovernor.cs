using System;
using System.Collections.Generic;

namespace GameNet.AntiCheat
{
    /// <summary>Why the policy turned an action into a lesser one (a metric label: fixed values).</summary>
    internal enum DowngradeReason : byte
    {
        None = 0,
        /// <summary>The process-wide circuit breaker is open (or just tripped): automatic kicks and bans become flags.</summary>
        Breaker = 1,
        /// <summary>This node exceeded its cap of automatic bans (hub only): everything it reports becomes a flag.</summary>
        NodeCap = 2,
        /// <summary>A ban needs an earlier automatic kick of the subject.</summary>
        NeedsKick = 3,
        /// <summary>A connection subject has no account to ban.</summary>
        Connection = 4,
        /// <summary>A kick needs a connection key and the reports carried none.</summary>
        NoConnection = 5,
        /// <summary>Automatic bans (or kicks) are switched off by their cap being zero.</summary>
        Disabled = 6,
        /// <summary>The hub has no way to verify that the reporting node hosts the subject: its accusations are flags at most.</summary>
        UnverifiedOrigin = 7,
    }

    internal static class DowngradeNames
    {
        public const int Count = 8;
        private static readonly string[] names = { "none", "breaker", "node_cap", "needs_kick", "connection", "no_connection", "disabled", "unverified_origin" };

        public static string Of(DowngradeReason r) => (int)r >= 0 && (int)r < names.Length ? names[(int)r] : "unknown";
    }

    /// <summary>
    /// The last line of defence against a rule that is wrong: a cap on how many automatic kicks and bans per hour the process (and, at the hub, each node) may issue. When a cap would be exceeded the circuit breaker
    /// TRIPS: that action and every later automatic action of its class becomes a flag until the cooldown passes or an operator resets it. A wrong rule can therefore hurt at most a handful of accounts before it
    /// goes loud (an alarm: counter, gauge, security log line) instead of silently banning a server's worth of honest players. A node that trips its own cap (a hostile or buggy node reporting accusation after
    /// accusation) is downgraded to flags on its own, without stopping the others.
    /// <para>The breaker is also a LEVER an attacker can pull: registration is free and a modified client can provoke a kick at will, so a flat cap of 30 kicks per hour would let 31 throw-away connections or accounts switch off every automatic
    /// kick and ban for an hour. So the hourly kick budget (one total, <see cref="AntiCheatSettings.MaxAutoKicksPerHour"/>, never exceeded) has three CLASSES with a cap each, and a class that runs out trips only itself, so a third of the budget stays for strong evidence: kicks of connections that have no account yet (anybody can open them for free, at most a third), kicks of
    /// accounts on ordinary evidence, and kicks on STRONG evidence (a score at least <see cref="AntiCheatSettings.StrongKickFactor"/> times the kick threshold: a mis-calibrated rule lands just over the line, not far above it). Bans have a cap of
    /// their own and are held back only by a tripped ban cap or a tripped strong class; a tripped ban cap also holds back the kicks that are not on strong evidence. At the hub the hub-wide ban cap is at least one more than a node's cap
    /// (<see cref="AntiCheatSettings.NodeMaxAutoBansPerHour"/> + 1), so one node, however hostile, can never use up the budget the honest nodes need.</para>
    /// Thread-safe.
    /// </summary>
    internal sealed class ActionGovernor
    {
        private const long Never = long.MinValue;
        private const long HourMs = 3_600_000;
        private const int ClassConnection = 0, ClassAccount = 1, ClassStrong = 2, ClassBan = 3;

        private sealed class TimeRing
        {
            private readonly long[] times;
            private int next;
            private int count;

            public TimeRing(int capacity)
            {
                times = new long[Math.Max(1, capacity)];
            }

            public int CountWithin(long now, long windowMs)
            {
                int n = 0;
                for (int i = 0; i < count; i++)
                {
                    long t = times[i];
                    if (now >= t && now - t < windowMs)
                        n++;
                    else if (now < t)
                        n++; // the clock went back: count it, the cap stays safe
                }
                return n;
            }

            public void Record(long now)
            {
                times[next] = now;
                next = (next + 1) % times.Length;
                if (count < times.Length)
                    count++;
            }

            public void Clear()
            {
                next = 0;
                count = 0;
            }
        }

        private sealed class Origin
        {
            public TimeRing Bans;
            public TimeRing Kicks;
            public long TrippedUntil = Never;
            public long Trips;
            public long Downgraded;
        }

        private readonly object gate = new object();
        private readonly AntiCheatSettings cfg;
        private readonly TimeRing bans;
        private readonly TimeRing[] kicks = new TimeRing[3];
        private readonly long[] tripUntil = { Never, Never, Never, Never };
        private readonly Dictionary<string, Origin> origins = new Dictionary<string, Origin>(StringComparer.Ordinal);
        private long breakerTrips;
        private long nodeTrips;

        public ActionGovernor(AntiCheatSettings settings)
        {
            cfg = settings;
            bans = new TimeRing(Math.Max(cfg.MaxAutoBansPerHour, cfg.NodeMaxAutoBansPerHour + 1));
            // The hourly kick budget is one TOTAL that no class can exceed, and a third of it is RESERVED for strong evidence: connections may use at most a third (they cost nothing to open) and ordinary account evidence at most a third,
            // so a third stays for the kicks that matter however many throw-away connections or accounts are provoked.
            int total = Math.Max(0, cfg.MaxAutoKicksPerHour);
            int third = total / 3;
            kickCaps[ClassConnection] = Math.Max(1, third);
            kickCaps[ClassAccount] = Math.Max(1, third);
            kickCaps[ClassStrong] = Math.Max(1, total);
            kickTotal = new TimeRing(Math.Max(1, total));
            for (int i = 0; i < kicks.Length; i++)
                kicks[i] = new TimeRing(Math.Max(1, kickCaps[i]));
        }

        private readonly int[] kickCaps = new int[3];
        private readonly TimeRing kickTotal;

        // the first trip that is still in force, per class
        private bool Tripped(int cls, long now) => tripUntil[cls] != Never && now < tripUntil[cls];

        public long BreakerTrips
        {
            get
            {
                lock (gate)
                    return breakerTrips;
            }
        }

        public long NodeTrips
        {
            get
            {
                lock (gate)
                    return nodeTrips;
            }
        }

        public int NodesTripped(long now)
        {
            lock (gate)
            {
                int n = 0;
                foreach (KeyValuePair<string, Origin> kv in origins)
                    if (kv.Value.TrippedUntil != Never && now < kv.Value.TrippedUntil)
                        n++;
                return n;
            }
        }

        /// <summary>True while any class of automatic action is held back by a trip.</summary>
        public bool BreakerOpen(long now)
        {
            lock (gate)
            {
                for (int i = 0; i < tripUntil.Length; i++)
                    if (Tripped(i, now))
                        return true;
                return false;
            }
        }

        public void ResetBreaker()
        {
            lock (gate)
            {
                for (int i = 0; i < tripUntil.Length; i++)
                    tripUntil[i] = Never;
                bans.Clear();
                for (int i = 0; i < kicks.Length; i++)
                    kicks[i].Clear();
                kickTotal.Clear();
            }
        }

        /// <summary>A fresh budget for everything: the breaker, the hour of kicks and bans, and every node (the mode was switched to Enforce: what a Shadow engine simulated must not stop the first real cheater).</summary>
        public void ResetAll()
        {
            lock (gate)
            {
                ResetBreaker();
                foreach (KeyValuePair<string, Origin> kv in origins)
                {
                    kv.Value.TrippedUntil = Never;
                    kv.Value.Bans?.Clear();
                    kv.Value.Kicks?.Clear();
                }
            }
        }

        public bool NodeTripped(string origin, long now)
        {
            if (origin == null)
                return false;
            lock (gate)
                return origins.TryGetValue(origin, out Origin o) && o.TrippedUntil != Never && now < o.TrippedUntil;
        }

        public void ResetNode(string origin)
        {
            if (origin == null)
                return;
            lock (gate)
            {
                if (origins.TryGetValue(origin, out Origin o))
                {
                    o.TrippedUntil = Never;
                    o.Bans?.Clear();
                    o.Kicks?.Clear();
                }
            }
        }

        /// <summary>Automatic bans attributed to <paramref name="origin"/> in the last hour.</summary>
        public int NodeBansLastHour(string origin, long now)
        {
            lock (gate)
                return origins.TryGetValue(origin ?? "", out Origin o) && o.Bans != null ? o.Bans.CountWithin(now, HourMs) : 0;
        }

        /// <summary>Automatic kicks attributed to <paramref name="origin"/> in the last hour.</summary>
        public int NodeKicksLastHour(string origin, long now)
        {
            lock (gate)
                return origins.TryGetValue(origin ?? "", out Origin o) && o.Kicks != null ? o.Kicks.CountWithin(now, HourMs) : 0;
        }

        public int BansLastHour(long now)
        {
            lock (gate)
                return bans.CountWithin(now, HourMs);
        }

        public int KicksLastHour(long now)
        {
            lock (gate)
                return kickTotal.CountWithin(now, HourMs);
        }

        private Origin OriginFor(string origin)
        {
            if (!origins.TryGetValue(origin, out Origin o))
            {
                if (origins.Count >= cfg.MaxNodes)
                {
                    const string overflow = "(other)";
                    if (!origins.TryGetValue(overflow, out o))
                    {
                        o = new Origin();
                        origins[overflow] = o;
                    }
                    return o;
                }
                o = new Origin();
                origins[origin] = o;
            }
            return o;
        }

        /// <summary>
        /// Decides whether <paramref name="proposed"/> (a kick or a ban the rules want) may really happen, and records it when it may (check and record are one atomic step, so concurrent reports can never exceed a cap).
        /// Returns the action to take: the same one, or a flag; the caller must have applied its cooldowns BEFORE asking, because an approved action is counted at once.
        /// <paramref name="connection"/> says the subject is a pre-login connection, <paramref name="strong"/> that the evidence is far above the kick threshold (see the class remarks).
        /// <paramref name="tripped"/> is true when THIS call tripped a cap (the alarm moment); <paramref name="nodeTripped"/> when it tripped the origin's cap.
        /// </summary>
        public AntiCheatAction Authorize(AntiCheatAction proposed, string origin, long now, bool connection, bool strong, out DowngradeReason reason, out bool tripped, out bool nodeTripped)
        {
            reason = DowngradeReason.None;
            tripped = false;
            nodeTripped = false;
            if (proposed != AntiCheatAction.Kick && proposed != AntiCheatAction.TempBan)
                return proposed;
            lock (gate)
            {
                int cls = proposed == AntiCheatAction.TempBan ? ClassBan : connection ? ClassConnection : strong ? ClassStrong : ClassAccount;
                for (int i = 0; i < tripUntil.Length; i++)
                    if (tripUntil[i] != Never && now >= tripUntil[i])
                        tripUntil[i] = Never; // the cooldown passed: closed again
                // a ban is held back by a tripped ban cap or a tripped STRONG class (a rule that is wrong at the top); a kick by its own class, and, while the ban cap is tripped, every kick that is not on strong evidence
                if (Tripped(cls, now) || (cls == ClassBan && Tripped(ClassStrong, now)) || (cls != ClassBan && cls != ClassStrong && Tripped(ClassBan, now)))
                {
                    reason = DowngradeReason.Breaker;
                    return AntiCheatAction.Flag;
                }

                Origin o = null;
                if (origin != null)
                {
                    o = OriginFor(origin);
                    if (o.TrippedUntil != Never)
                    {
                        if (now < o.TrippedUntil)
                        {
                            o.Downgraded++;
                            reason = DowngradeReason.NodeCap;
                            return AntiCheatAction.Flag;
                        }
                        o.TrippedUntil = Never;
                    }
                }

                // The node's OWN cap is checked before the process-wide one: a node that keeps asking is the one to blame (it is downgraded and the alarm names it), and it can never trip the
                // breaker that stops every other node just by asking too often.
                if (proposed == AntiCheatAction.TempBan)
                {
                    // (a cap of zero switches automatic bans off: the engine turns such a ban into a kick before it gets here)
                    if (o != null)
                    {
                        if (o.Bans == null)
                            o.Bans = new TimeRing(cfg.NodeMaxAutoBansPerHour);
                        if (o.Bans.CountWithin(now, HourMs) >= cfg.NodeMaxAutoBansPerHour)
                            return TripNode(o, now, out reason, out nodeTripped);
                    }
                    // at the hub the hub-wide cap is always LARGER than one node's cap: one node, however hostile, can spend its own cap and never the whole budget the honest nodes need
                    int banCap = o != null ? Math.Max(cfg.MaxAutoBansPerHour, cfg.NodeMaxAutoBansPerHour + 1) : cfg.MaxAutoBansPerHour;
                    if (bans.CountWithin(now, HourMs) >= banCap)
                        return TripClass(ClassBan, now, out reason, out tripped);
                    o?.Bans.Record(now);
                    bans.Record(now);
                    return AntiCheatAction.TempBan;
                }

                // a kick
                if (cfg.MaxAutoKicksPerHour <= 0)
                {
                    reason = DowngradeReason.Disabled;
                    return AntiCheatAction.Flag;
                }
                if (o != null)
                {
                    // a node can only kick the connections it hosts itself, so a mass of kicks from one node costs no player anything the node could not do alone: what it must not be able to do is use up the
                    // process-wide kick budget and trip the breaker for everybody
                    if (cfg.NodeMaxAutoKicksPerHour <= 0)
                    {
                        reason = DowngradeReason.Disabled; // a cap of zero switches automatic kicks from nodes off
                        return AntiCheatAction.Flag;
                    }
                    if (o.Kicks == null)
                        o.Kicks = new TimeRing(cfg.NodeMaxAutoKicksPerHour);
                    if (o.Kicks.CountWithin(now, HourMs) >= cfg.NodeMaxAutoKicksPerHour)
                        return TripNode(o, now, out reason, out nodeTripped);
                }
                if (kickTotal.CountWithin(now, HourMs) >= cfg.MaxAutoKicksPerHour || (cls != ClassStrong && kicks[cls].CountWithin(now, HourMs) >= kickCaps[cls]))
                    return TripClass(cls, now, out reason, out tripped);
                o?.Kicks.Record(now);
                kickTotal.Record(now);
                kicks[cls].Record(now);
                return AntiCheatAction.Kick;
            }
        }

        private AntiCheatAction TripClass(int cls, long now, out DowngradeReason reason, out bool tripped)
        {
            tripUntil[cls] = now + cfg.BreakerCooldownMs;
            breakerTrips++;
            tripped = true;
            reason = DowngradeReason.Breaker;
            return AntiCheatAction.Flag;
        }

        // the caller holds the gate: a node that asked for more automatic kicks or bans than its cap is downgraded to flags for the cooldown (an alarm: the engine counts and logs it)
        private AntiCheatAction TripNode(Origin o, long now, out DowngradeReason reason, out bool nodeTripped)
        {
            o.TrippedUntil = now + cfg.NodeTripCooldownMs;
            o.Trips++;
            o.Downgraded++;
            nodeTrips++;
            nodeTripped = true;
            reason = DowngradeReason.NodeCap;
            return AntiCheatAction.Flag;
        }
    }
}
