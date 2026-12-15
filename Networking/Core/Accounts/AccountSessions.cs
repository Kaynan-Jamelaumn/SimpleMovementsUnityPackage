using System;
using System.Collections.Generic;
using GameNet.Diagnostics;
using GameNet.Persistence;

namespace GameNet.Accounts
{
    /// <summary>
    /// Limits per ACCOUNT (not per connection): what one player may cost the server however many connections they open or how often they reconnect. Every number is a PLACEHOLDER to calibrate with the
    /// load test and with the metrics (<c>sm_account_budget_refused_total</c>) before enforcement; 0 turns a limit off. The registry reads the object LIVE, so an operator may change a number while the server runs
    /// (or assign a new object to <see cref="AccountSessions.Options"/>, which <see cref="AccountHandlerContext.Abuse"/> does for it).
    /// </summary>
    public sealed class AccountAbuseOptions
    {
        /// <summary>Authenticated connections one account may hold at once. A login beyond it ends the OLDEST one ("Logged in from another place").</summary>
        public int MaxSessionsPerAccount = 2;
        /// <summary>EnterWorld and LeaveWorld together: this many in a window per account (a leave is never refused, but it counts).</summary>
        public int EnterLeaveEvents = 6;
        public long EnterLeaveWindowMs = 60_000;
        /// <summary>After a LeaveWorld the account may not EnterWorld again for this long.</summary>
        public long LeaveCooldownMs = 10_000;
        /// <summary>Characters one account may CREATE per day (sliding window): the characters table must not grow without bound by create/delete loops.</summary>
        public int CharacterCreatesPerDay = 10;
        /// <summary>Characters one account may DELETE per day.</summary>
        public int CharacterDeletesPerDay = 3;
        public long DayMs = 24L * 60 * 60 * 1000;
        /// <summary>Accounts the registry keeps budgets for (an attacker with a million accounts cannot grow memory: the least recently used idle ones are forgotten first).</summary>
        public int MaxTrackedAccounts = 100_000;
    }

    /// <summary>
    /// The gateway's registry of authenticated sessions and the per-account budgets that must outlive a single connection:
    /// <list type="bullet">
    /// <item>at most <see cref="AccountAbuseOptions.MaxSessionsPerAccount"/> sessions per account; a newer login ends the oldest (<see cref="Kicker"/> sends it "Logged in from another place" and the relay is told to disconnect);</item>
    /// <item>EnterWorld + LeaveWorld at most <see cref="AccountAbuseOptions.EnterLeaveEvents"/> per window per account and a cooldown after a leave;</item>
    /// <item>character creates and deletes per day;</item>
    /// <item>a password change ends the account's OTHER sessions, and a login that started before it cannot finish after it.</item>
    /// </list>
    /// An entry is removed EXACTLY ONCE when its connection closes (<see cref="Remove"/> says whether it did anything), whichever way the connection ended: the client left, the relay dropped it, the gateway kicked it,
    /// a newer login replaced it. Budgets live in memory (a restart forgets them: they limit abuse, they are not an account of what a player did). Thread-safe; the kicker is always called OUTSIDE the registry's lock.
    /// </summary>
    public sealed class AccountSessions
    {
        public const string AnotherLoginText = "Logged in from another place.";
        public const string PasswordChangedText = "Your password was changed: please log in again.";
        public const string LoggedOutEverywhereText = "This account was logged out everywhere: please log in again.";
        public const string SessionEndedText = "Your session ended: please log in again.";

        private sealed class State
        {
            public readonly List<long> Conns = new List<long>(2);
            public readonly List<long> EnterLeave = new List<long>(8);
            public readonly List<long> Creates = new List<long>(4);
            public readonly List<long> Deletes = new List<long>(4);
            public long CooldownUntil;
            public long PasswordEpoch;
            public long Touched;
        }

        private volatile AccountAbuseOptions options;
        private readonly Func<long> nowMs;
        private readonly object gate = new object();
        private readonly Dictionary<string, State> accounts = new Dictionary<string, State>();
        private readonly Dictionary<long, string> byConn = new Dictionary<long, string>();
        private readonly ICounter refusedEnter;
        private readonly ICounter refusedCreate;
        private readonly ICounter refusedDelete;
        private readonly ICounter keptOther;
        private readonly ICounter keptPassword;
        private readonly ICounter keptEverywhere;
        private readonly ICounter keptRevoked;
        private readonly IGauge sessionsGauge;
        private long epoch;

        /// <summary>How to end a connection with a notice: <c>(connKey, evidence for the log and the relay, text for the client)</c>. Set by the gateway. Called outside the registry's lock.</summary>
        public Action<long, string, string> Kicker;

        public AccountSessions(AccountAbuseOptions options = null, Func<long> nowMs = null, IMetrics metrics = null)
        {
            this.options = options ?? new AccountAbuseOptions();
            this.nowMs = nowMs ?? GameNet.Security.MonotonicClock.Source;
            IMetrics m = metrics ?? NullMetrics.Instance;
            refusedEnter = m.Counter("sm_account_budget_refused_total{op=\"enter\"}", "Requests refused by a per-account budget");
            refusedCreate = m.Counter("sm_account_budget_refused_total{op=\"create\"}", "Requests refused by a per-account budget");
            refusedDelete = m.Counter("sm_account_budget_refused_total{op=\"delete\"}", "Requests refused by a per-account budget");
            keptOther = m.Counter("sm_account_sessions_ended_total{reason=\"another_login\"}", "Sessions the server ended on purpose");
            keptPassword = m.Counter("sm_account_sessions_ended_total{reason=\"password_changed\"}", "Sessions the server ended on purpose");
            keptEverywhere = m.Counter("sm_account_sessions_ended_total{reason=\"logout_everywhere\"}", "Sessions the server ended on purpose");
            keptRevoked = m.Counter("sm_account_sessions_ended_total{reason=\"revoked\"}", "Sessions the server ended on purpose");
            sessionsGauge = m.Gauge("sm_account_sessions", "Authenticated account sessions");
        }

        /// <summary>The limits in force. Assigning a new object replaces them for everything that happens afterwards (the registry reads the object live; mutating the same object in place works as well).</summary>
        public AccountAbuseOptions Options
        {
            get => options;
            set => options = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>Authenticated sessions of this account now.</summary>
        public int SessionCount(string accountId)
        {
            lock (gate)
                return accountId != null && accounts.TryGetValue(accountId, out State s) ? s.Conns.Count : 0;
        }

        /// <summary>Authenticated sessions in all.</summary>
        public int TotalSessions
        {
            get
            {
                lock (gate)
                    return byConn.Count;
            }
        }

        public bool IsRegistered(long connKey)
        {
            lock (gate)
                return byConn.ContainsKey(connKey);
        }

        /// <summary>Accounts the registry holds a state for (sessions or budgets).</summary>
        public int TrackedAccounts
        {
            get
            {
                lock (gate)
                    return accounts.Count;
            }
        }

        // ================================================================== sessions
        /// <summary>
        /// A connection authenticated as <paramref name="accountId"/>. When that makes more than <see cref="AccountAbuseOptions.MaxSessionsPerAccount"/>, the OLDEST are ended (never the new one) through <see cref="Kicker"/>.
        /// Registering the same connection twice is a no-op. Returns how many sessions were ended.
        /// </summary>
        public int Register(string accountId, long connKey)
        {
            if (string.IsNullOrEmpty(accountId))
                return 0;
            List<long> victims = null;
            lock (gate)
            {
                if (byConn.ContainsKey(connKey))
                    return 0;
                State s = Get(accountId, true);
                s.Conns.Add(connKey);
                byConn[connKey] = accountId;
                int max = options.MaxSessionsPerAccount;
                while (max > 0 && s.Conns.Count > max)
                {
                    long oldest = s.Conns[0];
                    s.Conns.RemoveAt(0);
                    byConn.Remove(oldest);
                    (victims ?? (victims = new List<long>(1))).Add(oldest);
                }
                sessionsGauge.Set(byConn.Count);
            }
            if (victims == null)
                return 0;
            foreach (long v in victims)
            {
                keptOther.Inc();
                Kicker?.Invoke(v, "another login", AnotherLoginText);
            }
            return victims.Count;
        }

        /// <summary>The connection is gone. True when it was registered and has now been removed (so a second call for the same connection, or a connection that never authenticated, is false).</summary>
        public bool Remove(long connKey)
        {
            lock (gate)
            {
                if (!byConn.TryGetValue(connKey, out string accountId))
                    return false;
                byConn.Remove(connKey);
                if (accounts.TryGetValue(accountId, out State s))
                {
                    s.Conns.Remove(connKey);
                    s.Touched = nowMs();
                }
                sessionsGauge.Set(byConn.Count);
                return true;
            }
        }

        /// <summary>The connections of this account, oldest first (for tests and operators).</summary>
        public long[] SessionsOf(string accountId)
        {
            lock (gate)
                return accountId != null && accounts.TryGetValue(accountId, out State s) ? s.Conns.ToArray() : new long[0];
        }

        // ================================================================== a password change
        /// <summary>
        /// The account's password was changed on <paramref name="exceptConnKey"/>: every OTHER session of the account is ended (somebody who had the old password must not stay logged in) and a login that started
        /// before this moment can no longer finish (<see cref="ChangedSince"/>). Returns how many sessions were ended.
        /// </summary>
        public int PasswordChanged(string accountId, long exceptConnKey) => EndOthers(accountId, exceptConnKey, "password changed", PasswordChangedText, keptPassword);

        /// <summary>
        /// "Log out everywhere": the account's session generation went up, so every OTHER session of the account is ended and a login or resume that started before this moment can no longer finish (<see cref="ChangedSince"/>).
        /// The session that asked stays. Returns how many sessions were ended.
        /// </summary>
        public int LoggedOutEverywhere(string accountId, long exceptConnKey) => EndOthers(accountId, exceptConnKey, "logged out everywhere", LoggedOutEverywhereText, keptEverywhere);

        /// <summary>
        /// EVERY session of the account ends now (an operator's password reset, a ban, "end all sessions", a stolen token that was detected): none stays, and a login or resume that started before this moment can no longer finish
        /// (<see cref="ChangedSince"/>). <paramref name="reason"/> is one of the fixed words the account service raises (<c>banned</c>, <c>operator_reset</c>, <c>sessions_revoked</c>, <c>token_theft</c>); the player is told a fixed sentence
        /// (a ban says the short reference only). Returns how many sessions were ended.
        /// </summary>
        public int Revoked(string accountId, string reason)
        {
            string text = reason == "banned" ? "This account is banned (ref " + AccountService.BanReference(accountId) + ")."
                : reason == "operator_reset" ? "Your password was reset by the server's operator: please log in again." : SessionEndedText;
            return EndOthers(accountId, -1, "sessions revoked: " + (reason ?? ""), text, keptRevoked);
        }

        private int EndOthers(string accountId, long exceptConnKey, string evidence, string clientText, ICounter counter)
        {
            if (string.IsNullOrEmpty(accountId))
                return 0;
            List<long> victims = new List<long>();
            lock (gate)
            {
                State s = Get(accountId, true);
                s.PasswordEpoch = ++epoch;
                foreach (long c in s.Conns)
                    if (c != exceptConnKey)
                        victims.Add(c);
                foreach (long v in victims)
                {
                    s.Conns.Remove(v);
                    byConn.Remove(v);
                }
                sessionsGauge.Set(byConn.Count);
            }
            foreach (long v in victims)
            {
                counter.Inc();
                Kicker?.Invoke(v, evidence, clientText);
            }
            return victims.Count;
        }

        /// <summary>A number that grows with every password change anywhere on this server: read it BEFORE starting a login and hand it to <see cref="ChangedSince"/> when the login finishes.</summary>
        public long Epoch
        {
            get
            {
                lock (gate)
                    return epoch;
            }
        }

        /// <summary>Was this account's password changed after <paramref name="epochAtStart"/> was read? (A login that was verified against the OLD password must then not be accepted.)</summary>
        public bool ChangedSince(string accountId, long epochAtStart)
        {
            lock (gate)
                return accountId != null && accounts.TryGetValue(accountId, out State s) && s.PasswordEpoch > epochAtStart;
        }

        // ================================================================== budgets
        /// <summary>
        /// May this account enter the world now? False while the cooldown after a leave runs or when the window already holds <see cref="AccountAbuseOptions.EnterLeaveEvents"/> events; <paramref name="retryAfterMs"/>
        /// then says how long to wait. A true answer COUNTS the enter.
        /// </summary>
        public bool TryEnter(string accountId, out long retryAfterMs)
        {
            retryAfterMs = 0;
            if (string.IsNullOrEmpty(accountId))
                return true;
            lock (gate)
            {
                State s = Get(accountId, true);
                long now = nowMs();
                Prune(s.EnterLeave, now, options.EnterLeaveWindowMs);
                if (now < s.CooldownUntil)
                {
                    retryAfterMs = s.CooldownUntil - now;
                    refusedEnter.Inc();
                    return false;
                }
                int max = options.EnterLeaveEvents;
                if (max > 0 && s.EnterLeave.Count >= max)
                {
                    retryAfterMs = Math.Max(1, s.EnterLeave[0] + options.EnterLeaveWindowMs - now);
                    refusedEnter.Inc();
                    return false;
                }
                if (max > 0)
                    s.EnterLeave.Add(now); // (with the window switched off nothing is kept)
                return true;
            }
        }

        /// <summary>The account asked to leave the world: it counts toward the window (a leave itself is never refused: a player must be able to get out) and starts the cooldown before the next enter.</summary>
        public void NoteLeave(string accountId)
        {
            if (string.IsNullOrEmpty(accountId))
                return;
            lock (gate)
            {
                State s = Get(accountId, true);
                long now = nowMs();
                Prune(s.EnterLeave, now, options.EnterLeaveWindowMs);
                s.EnterLeave.Add(now);
                int keep = Math.Max(8, options.EnterLeaveEvents * 2);
                while (s.EnterLeave.Count > keep)
                    s.EnterLeave.RemoveAt(0);
                s.CooldownUntil = now + Math.Max(0, options.LeaveCooldownMs);
            }
        }

        /// <summary>
        /// Gives back the enter that <see cref="TryEnter"/> just counted, because the work was never started (the server was busy and said so): a refusal for BUSY must not use up an honest player's budget.
        /// </summary>
        public void RefundEnter(string accountId)
        {
            if (string.IsNullOrEmpty(accountId))
                return;
            lock (gate)
            {
                if (accounts.TryGetValue(accountId, out State s) && s.EnterLeave.Count > 0)
                    s.EnterLeave.RemoveAt(s.EnterLeave.Count - 1);
            }
        }

        /// <summary>Gives back the character create that <see cref="TryCreateCharacter"/> just counted (the work was never started).</summary>
        public void RefundCreateCharacter(string accountId) => RefundDay(accountId, true);

        /// <summary>Gives back the character delete that <see cref="TryDeleteCharacter"/> just counted (the work was never started).</summary>
        public void RefundDeleteCharacter(string accountId) => RefundDay(accountId, false);

        private void RefundDay(string accountId, bool create)
        {
            if (string.IsNullOrEmpty(accountId))
                return;
            lock (gate)
            {
                if (!accounts.TryGetValue(accountId, out State s))
                    return;
                List<long> list = create ? s.Creates : s.Deletes;
                if (list.Count > 0)
                    list.RemoveAt(list.Count - 1);
            }
        }

        /// <summary>May this account make a character now (<see cref="AccountAbuseOptions.CharacterCreatesPerDay"/> in a sliding day)? A true answer COUNTS it.</summary>
        public bool TryCreateCharacter(string accountId, out long retryAfterMs) => TryDay(accountId, true, options.CharacterCreatesPerDay, refusedCreate, out retryAfterMs);

        /// <summary>May this account delete a character now (<see cref="AccountAbuseOptions.CharacterDeletesPerDay"/> in a sliding day)? A true answer COUNTS it.</summary>
        public bool TryDeleteCharacter(string accountId, out long retryAfterMs) => TryDay(accountId, false, options.CharacterDeletesPerDay, refusedDelete, out retryAfterMs);

        private bool TryDay(string accountId, bool create, int max, ICounter refused, out long retryAfterMs)
        {
            retryAfterMs = 0;
            if (string.IsNullOrEmpty(accountId) || max <= 0)
                return true;
            lock (gate)
            {
                State s = Get(accountId, true);
                long now = nowMs();
                List<long> list = create ? s.Creates : s.Deletes;
                Prune(list, now, options.DayMs);
                if (list.Count >= max)
                {
                    retryAfterMs = Math.Max(1, list[0] + options.DayMs - now);
                    refused.Inc();
                    return false;
                }
                list.Add(now);
                return true;
            }
        }

        // ================================================================== bookkeeping
        private static void Prune(List<long> times, long now, long windowMs)
        {
            int drop = 0;
            while (drop < times.Count && (now - times[drop] >= windowMs || times[drop] > now))
                drop++; // (a stamp from the future cannot happen with a monotonic clock; it is dropped rather than kept for ever)
            if (drop > 0)
                times.RemoveRange(0, drop);
        }

        private State Get(string accountId, bool create)
        {
            if (accounts.TryGetValue(accountId, out State s))
            {
                s.Touched = nowMs();
                return s;
            }
            if (!create)
                return null;
            if (accounts.Count >= Math.Max(16, options.MaxTrackedAccounts))
                MakeRoom();
            s = new State { Touched = nowMs() };
            accounts[accountId] = s;
            return s;
        }

        /// <summary>Forgets the idle accounts (no session) that were touched longest ago: a tenth of the table, at least one. An account with a live session is never forgotten.</summary>
        private void MakeRoom()
        {
            var idle = new List<KeyValuePair<string, State>>();
            foreach (KeyValuePair<string, State> kv in accounts)
                if (kv.Value.Conns.Count == 0)
                    idle.Add(kv);
            idle.Sort((a, b) => a.Value.Touched.CompareTo(b.Value.Touched));
            int remove = Math.Max(1, accounts.Count / 10);
            for (int i = 0; i < remove && i < idle.Count; i++)
                accounts.Remove(idle[i].Key);
        }
    }
}
