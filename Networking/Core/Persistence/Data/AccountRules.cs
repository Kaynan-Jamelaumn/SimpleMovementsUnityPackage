using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    // The rules of the account-side storage (bans, device tokens) and of host incarnations, written ONCE like CharacterRules so that every provider decides
    // the same way. They change only the objects they are given.

    /// <summary>Bans and operator names.</summary>
    public static class AccountRules
    {
        public const int MaxBanReasonChars = 256;
        public const int MaxOperatorChars = 64;

        /// <summary>A short reference the player may be told ("ref 7F3A21"): six upper-case hex digits.</summary>
        public static string NewBanId() => Ids.New().Substring(0, 6).ToUpperInvariant();

        public static bool IsValidBanId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 3 || id.Length > 16)
                return false;
            foreach (char c in id)
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z')))
                    return false;
            return true;
        }

        /// <summary>An operator is named in the audit: printable, 1 to 64 characters.</summary>
        public static bool IsValidOperator(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > MaxOperatorChars)
                return false;
            foreach (char c in name)
                if (char.IsControl(c))
                    return false;
            return true;
        }

        public static string Clip(string text, int max)
        {
            if (text == null)
                return "";
            return text.Length <= max ? text : text.Substring(0, max);
        }

        /// <summary>Is this a ban the database can apply? (A ban that ends must end in the future; the operator must be named; a given ban id must be well formed.)</summary>
        public static DbStatus CheckBan(long untilMs, long nowMs, string operatorId, string banId, out string message)
        {
            message = "";
            if (untilMs < 0 || (untilMs != 0 && untilMs <= nowMs))
            {
                message = "a ban that ends must end in the future (0 = for good)";
                return DbStatus.Invalid;
            }
            if (!IsValidOperator(operatorId))
            {
                message = "a ban needs the operator's name";
                return DbStatus.Invalid;
            }
            if (banId != null && !IsValidBanId(banId))
            {
                message = "a ban id is 3 to 16 upper-case letters and digits";
                return DbStatus.Invalid;
            }
            return DbStatus.Ok;
        }

        /// <summary>Applies a ban to the record: banned, until, reason, id, and the session generation up (every session and token made before is void).</summary>
        public static void ApplyBan(AccountRecord a, long untilMs, string reason, string banId)
        {
            a.Banned = true;
            a.BannedUntilMs = untilMs;
            a.BanReason = Clip(reason, MaxBanReasonChars);
            a.BanId = string.IsNullOrEmpty(banId) ? NewBanId() : banId;
            a.SessionGen++;
        }

        /// <summary>Lifts a ban. The reason text stays (it is the record of what happened).</summary>
        public static void LiftBan(AccountRecord a)
        {
            a.Banned = false;
            a.BannedUntilMs = 0;
            a.BanId = "";
        }
    }

    /// <summary>
    /// The grace a BANNED account's character keeps its lease for (CH39): a ban ends the live session (the account service raises it, and every session re-reads its account within a minute), and the game server then removes the player
    /// and writes the last save and releases the lease. Renewing the lease and saving keep working for this long after a provider first SEES the account banned, so that final save is not lost, and are refused after it: a banned player whose
    /// session somehow outlived the ban (a game server that never heard) is not renewed and saved for ever. The grace is measured from the first renewal or save the provider answers for the banned account (memory only: a restart gives a
    /// fresh grace, never a longer ban). Bounded: at most <see cref="MaxTracked"/> accounts are remembered.
    /// </summary>
    internal sealed class BanGrace
    {
        public const long GraceMs = 60_000;
        public const int MaxTracked = 10_000;

        private readonly object gate = new object();
        private readonly Dictionary<string, long> noticedAt = new Dictionary<string, long>(StringComparer.Ordinal);

        /// <summary>
        /// Forgets every sighting: what a restart of the process does to this memory (a fresh grace, never a longer ban). INTERNAL: the tests of the providers use it to restart the in-memory provider, which has no
        /// process to restart, at the same moment as the others, so that the differential tests compare providers that have the same history.
        /// </summary>
        internal void Clear()
        {
            lock (gate)
                noticedAt.Clear();
        }

        /// <summary>Has this account been seen banned for at least <see cref="GraceMs"/>? A first sighting starts the grace; an account that is not banned (any more) is forgotten.</summary>
        public bool IsPast(AccountRecord account, long nowMs)
        {
            if (account == null)
                return false;
            lock (gate)
            {
                if (!account.IsBannedAt(nowMs))
                {
                    if (noticedAt.Count > 0)
                        noticedAt.Remove(account.Id);
                    return false;
                }
                if (!noticedAt.TryGetValue(account.Id, out long at))
                {
                    if (noticedAt.Count >= MaxTracked)
                        noticedAt.Clear();
                    noticedAt[account.Id] = nowMs;
                    return false;
                }
                if (nowMs < at)
                {
                    noticedAt[account.Id] = nowMs; // the wall clock stepped back
                    return false;
                }
                return nowMs - at >= GraceMs;
            }
        }
    }

    /// <summary>
    /// What a provider keeps only in its PROCESS and that shows in its answers: the ban grace (<see cref="BanGrace"/>) and the schedule of the hourly sweep of expired device tokens (which decides whether an expired token
    /// is still a row, and so what <c>RevokeDeviceToken</c> and the count of <c>RevokeAllDeviceTokens</c> say). A restart forgets it (the data stays). The lanes of a <see cref="PooledCharacterDatabase"/> share ONE, because
    /// the pool is one provider: its answers must not depend on which lane served the call. INTERNAL.
    /// </summary>
    internal sealed class ProcessMemory
    {
        public readonly BanGrace Grace = new BanGrace();
        private readonly object gate = new object();
        private long sweepAt;

        /// <summary>Is the hourly sweep of expired device tokens due at <paramref name="nowMs"/>? If so the schedule moves on (the caller sweeps now).</summary>
        public bool SweepDue(long nowMs)
        {
            lock (gate)
            {
                if (nowMs >= sweepAt && nowMs - sweepAt < DeviceRules.DeviceSweepEveryMs)
                    return false;
                sweepAt = nowMs;
                return true;
            }
        }

        /// <summary>What a restart of the process does: everything is forgotten (a fresh ban grace, a sweep at the next token that is issued).</summary>
        public void Forget()
        {
            Grace.Clear();
            lock (gate)
                sweepAt = 0;
        }
    }

    /// <summary>One device (resume) token as stored: the SHA-256 of the token, never the token.</summary>
    public sealed class DeviceRow
    {
        public string TokenHash = "";
        /// <summary>The hash this token had before its last rotation ("" = never rotated, or the new token was confirmed): presenting it inside the replay grace is a lost answer, beyond it a replay.</summary>
        public string PrevHash = "";
        /// <summary>
        /// A TOMBSTONE: the hash of a token that was replaced and must never be presented again ("" = none): the token a grace re-issue replaced (its owner may still hold it), or the previous token once its successor was confirmed
        /// received. Presenting it is a replay at once (theft evidence). One slot per device: it never grows.
        /// </summary>
        public string RetiredHash = "";
        public string AccountId = "";
        public long CreatedMs;
        public long ExpiresMs;
        public long LastUsedMs;
        /// <summary>When the last rotation happened (the grace period for a lost answer is counted from it).</summary>
        public long RotatedMs;
        public long SessionGen;
        public string Source = "";

        public DeviceRow Clone() => (DeviceRow)MemberwiseClone();
    }

    /// <summary>Device tokens: what is accepted, what is evicted, what a presentation does.</summary>
    public static class DeviceRules
    {
        public const int HandleChars = 12;
        /// <summary>How often a provider removes the device tokens that have expired (when one is issued), and how many at a time.</summary>
        public const long DeviceSweepEveryMs = 60 * 60_000;
        public const int DeviceSweepBatch = 1000;
        public const int MaxSourceChars = 64;

        public static bool IsValidHash(string hash) => RedirectSecret.IsWellFormed(hash);

        public static string Handle(string hash) => string.IsNullOrEmpty(hash) ? "" : (hash.Length <= HandleChars ? hash : hash.Substring(0, HandleChars));

        public static DeviceTokenInfo ToInfo(DeviceRow r) => new DeviceTokenInfo
        {
            Id = Handle(r.TokenHash), AccountId = r.AccountId, CreatedMs = r.CreatedMs, ExpiresMs = r.ExpiresMs, LastUsedMs = r.LastUsedMs,
            SessionGen = r.SessionGen, Source = r.Source ?? "",
        };

        public static DbStatus CheckIssue(string accountId, string tokenHash, long ttlMs, out string message)
        {
            message = "";
            if (string.IsNullOrEmpty(accountId))
            {
                message = "no account";
                return DbStatus.NotFound;
            }
            if (!IsValidHash(tokenHash))
            {
                message = "a token is stored as the SHA-256 of it: 64 lower-case hex digits";
                return DbStatus.Invalid;
            }
            if (ttlMs <= 0)
            {
                message = "a token needs a time to live";
                return DbStatus.Invalid;
            }
            return DbStatus.Ok;
        }

        public static DeviceRow NewRow(string accountId, string tokenHash, long nowMs, long ttlMs, long sessionGen, string source) => new DeviceRow
        {
            TokenHash = tokenHash, AccountId = accountId, CreatedMs = nowMs, ExpiresMs = nowMs + ttlMs, LastUsedMs = nowMs, SessionGen = sessionGen,
            Source = AccountRules.Clip(source, MaxSourceChars),
        };

        /// <summary>
        /// Which token goes when an account already has <paramref name="max"/> and another comes: those that ran out first, then the least recently used. Null when there is room.
        /// </summary>
        public static List<string> PickEvictions(IEnumerable<DeviceRow> rows, int max, long nowMs)
        {
            var all = new List<DeviceRow>(rows);
            var gone = new List<string>();
            if (max <= 0)
                return gone;
            // the new token takes one place: keep at most max - 1 of the old ones
            all.Sort((a, b) =>
            {
                bool ea = a.ExpiresMs <= nowMs, eb = b.ExpiresMs <= nowMs;
                if (ea != eb)
                    return ea ? -1 : 1;
                int c = a.LastUsedMs.CompareTo(b.LastUsedMs);
                return c != 0 ? c : string.CompareOrdinal(a.TokenHash, b.TokenHash);
            });
            int excess = all.Count - (max - 1);
            for (int i = 0; i < excess; i++)
                gone.Add(all[i].TokenHash);
            return gone;
        }

        /// <summary>The same decision for a token that matched the current hash (<paramref name="viaPrevious"/> false) or the previous one (true): the form that came before tombstones.</summary>
        public static DeviceTokenUse Use(DeviceRow row, bool viaPrevious, AccountRecord account, long nowMs, long ttlMs, string newHash, long graceMs,
                                         out DeviceRow updated, out bool revoke) =>
            Use(row, viaPrevious ? Match.Previous : Match.Current, account, nowMs, ttlMs, newHash, graceMs, out updated, out revoke);

        /// <summary>Which of a device's three hashes a presented token matched.</summary>
        public enum Match
        {
            /// <summary>The device's current token.</summary>
            Current = 0,
            /// <summary>The token before the last rotation (its successor may not have arrived yet).</summary>
            Previous,
            /// <summary>A tombstone: a token that was replaced for good.</summary>
            Retired,
        }

        /// <summary>
        /// A token is presented. <paramref name="match"/>: which of the device's hashes it matched. Decides, and says what to store: <paramref name="updated"/> (null = leave the row as it is)
        /// and <paramref name="revoke"/> (delete the row).
        /// <list type="bullet">
        /// <item>The CURRENT token with a new hash ROTATES: the old one becomes the previous token (a lost answer may still present it for the grace period), the previous one before it a tombstone.</item>
        /// <item>The CURRENT token with no new hash is a CONFIRMATION (the client has shown it holds the current token: it used the session): the previous token loses its grace and becomes a tombstone at once.</item>
        /// <item>The PREVIOUS token inside the grace is honoured (the answer may have been lost): a fresh token replaces the current one, and the replaced one becomes a tombstone (if the owner still holds it, its later use is a replay: somebody else used the old copy first).</item>
        /// <item>The PREVIOUS token beyond the grace, or a TOMBSTONE, is a replay: somebody holds a copy. The DEVICE is revoked (not the account's other devices) and the caller alarms.</item>
        /// </list>
        /// </summary>
        public static DeviceTokenUse Use(DeviceRow row, Match match, AccountRecord account, long nowMs, long ttlMs, string newHash, long graceMs,
                                         out DeviceRow updated, out bool revoke)
        {
            updated = null;
            revoke = false;
            var result = new DeviceTokenUse { Status = DbStatus.NotFound, Message = "unknown token", AccountId = row != null ? row.AccountId : "" };
            if (row == null)
                return result;
            if (newHash != null && !IsValidHash(newHash))
            {
                result.Status = DbStatus.Invalid;
                result.Message = "the new token's hash is not 64 lower-case hex digits";
                return result;
            }
            if (account == null || row.SessionGen != account.SessionGen)
            {
                revoke = true;
                result.Message = "the token was revoked";
                return result;
            }
            if (account.IsBannedAt(nowMs))
            {
                result.Status = DbStatus.Banned;
                result.Message = "the account is banned";
                return result;
            }
            if (row.ExpiresMs <= nowMs)
            {
                revoke = true;
                result.Message = "the token ran out";
                return result;
            }
            if (match == Match.Retired || (match == Match.Previous && !(graceMs > 0 && nowMs - row.RotatedMs <= graceMs)))
            {
                revoke = true;
                result.Status = DbStatus.Conflict;
                result.Replayed = true;
                result.Message = "a token that was already replaced was presented again";
                return result;
            }
            updated = row.Clone();
            updated.LastUsedMs = nowMs;
            updated.ExpiresMs = nowMs + ttlMs;
            if (match == Match.Previous)
            {
                // the answer that carried the new token may have been lost: honour the old one once more, still inside the grace counted from the rotation. The token whose delivery
                // may have failed goes (as a tombstone: if its owner presents it later somebody else used the copy of the old one); the previous hash and the grace clock stay
                if (newHash != null)
                {
                    updated.RetiredHash = row.TokenHash;
                    updated.TokenHash = newHash;
                }
            }
            else if (newHash != null)
            {
                updated.RetiredHash = !string.IsNullOrEmpty(row.PrevHash) ? row.PrevHash : row.RetiredHash;
                updated.PrevHash = row.TokenHash;
                updated.TokenHash = newHash;
                updated.RotatedMs = nowMs;
            }
            else if (!string.IsNullOrEmpty(row.PrevHash))
            {
                // confirmation: the previous token is a copy now, whoever presents it
                updated.RetiredHash = row.PrevHash;
                updated.PrevHash = "";
            }
            result.Status = DbStatus.Ok;
            result.Message = "";
            result.Token = ToInfo(updated);
            return result;
        }
    }

    /// <summary>Host incarnations: who may hold a generation.</summary>
    public static class HostRules
    {
        public const int MaxIdChars = 64;

        public static bool IsValidServerId(string id) => !string.IsNullOrWhiteSpace(id) && id.Length <= MaxIdChars;

        /// <summary>
        /// A node authenticates with its incarnation and the generation it claims (0 = a new process). Returns <see cref="DbStatus.Ok"/> with the host's new state (<paramref name="resumed"/> when the
        /// same incarnation came back and nothing changes) or <see cref="DbStatus.Fenced"/> when the claim is stale (an older generation, another incarnation, or a generation nobody was given).
        /// </summary>
        public static DbStatus Register(HostInfo current, string serverId, string incarnationId, long claimedGeneration, long nowMs, out HostInfo next, out bool resumed, out string message)
        {
            next = null;
            resumed = false;
            message = "";
            if (!IsValidServerId(serverId) || string.IsNullOrWhiteSpace(incarnationId) || incarnationId.Length > MaxIdChars || claimedGeneration < 0)
            {
                message = "a node needs a server id and an incarnation id, and claims generation 0 or the one it was given";
                return DbStatus.Invalid;
            }
            long stored = current != null ? current.Generation : 0;
            if (claimedGeneration == 0)
            {
                next = new HostInfo { ServerId = serverId, Generation = stored + 1, Incarnation = incarnationId, StartedMs = nowMs };
                return DbStatus.Ok;
            }
            if (current != null && claimedGeneration == current.Generation && current.Incarnation.Length > 0 && current.Incarnation == incarnationId)
            {
                next = current;
                resumed = true;
                return DbStatus.Ok;
            }
            message = current == null
                ? "no such generation was ever given to " + serverId
                : $"generation {claimedGeneration} of {serverId} is not the live incarnation (the live one is generation {current.Generation})";
            return DbStatus.Fenced;
        }
    }
}
