using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// What a save may contain, enforced INSIDE the providers (so a node that is compromised or confused cannot fill the database with garbage or with sections nobody
    /// reads): an optional allow-list of section names, a size cap per section, per save and per character, and a cap on how many characters one atomic commit may carry.
    /// A violation is refused as a whole (<see cref="DbStatus.TooLarge"/> or <see cref="DbStatus.PolicyViolation"/>) and nothing is written.
    /// <para>Sizes are UTF-8 BYTES (that is what is stored and what crosses a wire), not characters. The numbers are the design's PLACEHOLDERS (a whole character a few
    /// tens of KiB in practice): 256 KiB a section, 512 KiB a save, 2 MiB and 64 distinct sections a character, 16 sections a save, 8 characters per atomic commit.</para>
    /// </summary>
    public sealed class SectionPolicy
    {
        public const int DefaultMaxSectionBytes = 256 * 1024;
        public const int DefaultMaxSaveBytes = 512 * 1024;
        public const int DefaultMaxCharacterBytes = 2 * 1024 * 1024;
        public const int DefaultMaxSectionsPerSave = 16;
        /// <summary>Distinct sections one character may hold (the game has eleven; a node that invents section names cannot grow one character's rows without limit, and a history row stays decodable).</summary>
        public const int DefaultMaxSectionsPerCharacter = 64;
        public const int DefaultMaxSaveManyCharacters = 8;

        /// <summary>
        /// The sections the game writes. Duplicated here (the Data folder is plain C#, free of UnityEngine, and the game's own list lives with its capture code):
        /// <c>card profile progression vitals inventory wallet location knowledge</c>, the two the next slice added, <c>injuries</c> and <c>runes</c>, and <c>effects</c> (timed effects, cooldowns, temporary traits).
        /// </summary>
        public static readonly string[] GameSections =
        {
            SectionNames.Card, SectionNames.Profile, SectionNames.Progression, SectionNames.Vitals, SectionNames.Inventory, SectionNames.Wallet,
            SectionNames.Location, SectionNames.Knowledge, "injuries", "runes", "effects",
        };

        public int MaxSectionBytes = DefaultMaxSectionBytes;
        public int MaxSaveBytes = DefaultMaxSaveBytes;
        public int MaxCharacterBytes = DefaultMaxCharacterBytes;
        public int MaxSectionsPerSave = DefaultMaxSectionsPerSave;
        public int MaxSectionsPerCharacter = DefaultMaxSectionsPerCharacter;
        public int MaxSaveManyCharacters = DefaultMaxSaveManyCharacters;

        /// <summary>Only these section names may be written; null = every well-formed name (Stage 1 behaviour).</summary>
        public HashSet<string> AllowedNames;

        /// <summary>The caps with no allow-list: what a database that does not opt in to anything else gets.</summary>
        public static SectionPolicy CreateDefault() => new SectionPolicy();

        /// <summary>The caps plus the game's own allow-list (what a hub gives its database).</summary>
        public static SectionPolicy ForGame()
        {
            var p = new SectionPolicy { AllowedNames = new HashSet<string>(GameSections, StringComparer.Ordinal) };
            return p;
        }

        public SectionPolicy Clone() => new SectionPolicy
        {
            MaxSectionBytes = MaxSectionBytes, MaxSaveBytes = MaxSaveBytes, MaxCharacterBytes = MaxCharacterBytes,
            MaxSectionsPerSave = MaxSectionsPerSave, MaxSectionsPerCharacter = MaxSectionsPerCharacter, MaxSaveManyCharacters = MaxSaveManyCharacters,
            AllowedNames = AllowedNames != null ? new HashSet<string>(AllowedNames, StringComparer.Ordinal) : null,
        };

        /// <summary>
        /// Can this text be stored as given by EVERY provider? A NUL is refused by PostgreSQL text columns and an unpaired surrogate has no UTF-8 form (SQLite and the log
        /// silently turn it into U+FFFD, PostgreSQL throws), so both are refused up front: the same answer everywhere, nothing rewritten, nothing that looks like an outage.
        /// </summary>
        public static bool IsCleanText(string text, out int badIndex)
        {
            badIndex = -1;
            if (string.IsNullOrEmpty(text))
                return true;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\0')
                {
                    badIndex = i;
                    return false;
                }
                if (ch >= '\uD800' && ch <= '\uDFFF')
                {
                    if (ch <= '\uDBFF' && i + 1 < text.Length && text[i + 1] >= '\uDC00' && text[i + 1] <= '\uDFFF')
                    {
                        i++;
                        continue;
                    }
                    badIndex = i;
                    return false;
                }
            }
            return true;
        }

        /// <summary>UTF-8 bytes of a section text (null counts as 0).</summary>
        public static int ByteCount(string text) => string.IsNullOrEmpty(text) ? 0 : Encoding.UTF8.GetByteCount(text);

        /// <summary>
        /// Checks the shape of a save against the policy: well-formed names (<see cref="DbStatus.Invalid"/>), the allow-list (<see cref="DbStatus.PolicyViolation"/>),
        /// the number of sections, each section's size and the save's total (<see cref="DbStatus.TooLarge"/>). Null is an empty save.
        /// </summary>
        public DbStatus CheckSet(SaveSet set, out string message)
        {
            DbStatus s = CheckSet(set, out message, out bool oversize);
            if (s == DbStatus.Ok && oversize)
                return DbStatus.TooLarge;   // message was set by the soft check
            return s;
        }

        /// <summary>
        /// The same check, but a section over <see cref="MaxSectionBytes"/> and a save over <see cref="MaxSaveBytes"/> are not refused here: <paramref name="oversize"/> says so and <paramref name="message"/>
        /// holds the reason. They may be a section of a character that was written under the older, wider Stage 1 rules and is being made no bigger (see <see cref="CheckOversize"/>): that can only be
        /// judged once the writer is known to be the holder, against what is stored. Everything else (names, the allow-list, text, the number of sections) is refused at once.
        /// </summary>
        public DbStatus CheckSet(SaveSet set, out string message, out bool oversize)
        {
            message = "";
            oversize = false;
            if (set == null)
                return DbStatus.Ok;
            foreach (KeyValuePair<string, string> kv in set.Sections)
                if (!CharacterRules.IsValidSectionName(kv.Key))
                {
                    message = "bad section name '" + Clip(kv.Key) + "'";
                    return DbStatus.Invalid;
                }
            if (AllowedNames != null)
                foreach (KeyValuePair<string, string> kv in set.Sections)
                    if (!AllowedNames.Contains(kv.Key))
                    {
                        message = "section '" + Clip(kv.Key) + "' is not one this game writes";
                        return DbStatus.PolicyViolation;
                    }
            if (set.Sections.Count > MaxSectionsPerSave)
            {
                message = "too many sections in one save (" + set.Sections.Count + ", at most " + MaxSectionsPerSave + ")";
                return DbStatus.TooLarge;
            }
            long total = 0;
            foreach (KeyValuePair<string, string> kv in set.Sections)
            {
                if (kv.Value == null)
                    continue;
                // a string of N characters has at least N bytes and at most 3N: reject on the cheap bound first, count exactly only when it could matter
                int bytes = kv.Value.Length > MaxSectionBytes ? kv.Value.Length : ByteCount(kv.Value);
                if (!IsCleanText(kv.Value, out int badAt))
                {
                    message = "section '" + kv.Key + "' holds a character no provider stores faithfully (NUL or an unpaired surrogate) at index " + badAt;
                    return DbStatus.PolicyViolation;
                }
                if (bytes > MaxSectionBytes)
                {
                    if (!oversize)
                        message = "section '" + kv.Key + "' is too large (more than " + MaxSectionBytes + " bytes)";
                    oversize = true;
                }
                total += bytes;
            }
            if (total > MaxSaveBytes)
            {
                if (!oversize)
                    message = "the save is too large (" + total + " bytes, at most " + MaxSaveBytes + ")";
                oversize = true;
            }
            return DbStatus.Ok;
        }

        /// <summary>
        /// A save that <see cref="CheckSet(SaveSet,out string,out bool)"/> found over a size cap, judged against what is stored (section name -> bytes): it is allowed when it does not make anything
        /// that is already over the cap any bigger. A character written under the Stage 1 rules (sections of up to 2,000,000 characters, no cap on the whole) can still be saved, shrunk and logged out
        /// after the migration instead of becoming unsaveable; it just cannot grow past the caps. Anything else over a cap is <see cref="DbStatus.TooLarge"/>.
        /// </summary>
        public DbStatus CheckOversize(SaveSet set, IDictionary<string, long> existingBytes, out string message)
        {
            message = "";
            long total = 0, previous = 0;
            foreach (KeyValuePair<string, string> kv in set.Sections)
            {
                if (kv.Value == null)
                    continue;
                int bytes = ByteCount(kv.Value);
                long old = 0;
                if (existingBytes != null)
                    existingBytes.TryGetValue(kv.Key, out old);
                total += bytes;
                previous += old;
                if (bytes > MaxSectionBytes && bytes > old)
                {
                    message = "section '" + kv.Key + "' is too large (more than " + MaxSectionBytes + " bytes, and not smaller than what is stored)";
                    return DbStatus.TooLarge;
                }
                if (!IsCleanText(kv.Value, out int badAt))
                {
                    message = "section '" + kv.Key + "' holds a character no provider stores faithfully (NUL or an unpaired surrogate) at index " + badAt;
                    return DbStatus.PolicyViolation;
                }
            }
            if (total > MaxSaveBytes && total > previous)
            {
                message = "the save is too large (" + total + " bytes, at most " + MaxSaveBytes + ", and bigger than what it replaces)";
                return DbStatus.TooLarge;
            }
            return DbStatus.Ok;
        }

        /// <summary>
        /// Would the character's sections stay within the per-character caps (bytes, and how many distinct sections) if <paramref name="set"/> were applied to what it holds now
        /// (<paramref name="existingBytes"/>: section name -> bytes stored)? A null value deletes a section.
        /// </summary>
        public DbStatus CheckCharacterTotal(SaveSet set, IDictionary<string, long> existingBytes, out string message)
        {
            message = "";
            long total = 0;
            int count = 0;
            if (existingBytes != null)
                foreach (KeyValuePair<string, long> kv in existingBytes)
                {
                    total += kv.Value;
                    count++;
                }
            if (set != null)
                foreach (KeyValuePair<string, string> kv in set.Sections)
                {
                    long old = 0;
                    if (existingBytes != null && existingBytes.TryGetValue(kv.Key, out old))
                    {
                        total -= old;
                        count--;
                    }
                    if (kv.Value != null)
                    {
                        total += ByteCount(kv.Value);
                        count++;
                    }
                }
            // a character that is ALREADY over a cap (Stage 1 had none for the whole character) may be saved, shrunk and logged out; it just may not grow
            long storedBytes = 0;
            int storedCount = 0;
            if (existingBytes != null)
                foreach (KeyValuePair<string, long> kv in existingBytes)
                {
                    storedBytes += kv.Value;
                    storedCount++;
                }
            if (total > MaxCharacterBytes && total > storedBytes)
            {
                message = "the character would hold " + total + " bytes of sections (at most " + MaxCharacterBytes + ")";
                return DbStatus.TooLarge;
            }
            if (count > MaxSectionsPerCharacter && count > storedCount)
            {
                message = "the character would hold " + count + " sections (at most " + MaxSectionsPerCharacter + ")";
                return DbStatus.TooLarge;
            }
            return DbStatus.Ok;
        }

        /// <summary>An atomic commit of several characters (a trade) may carry only so many.</summary>
        public DbStatus CheckBatch(int characters, out string message)
        {
            message = "";
            if (characters > MaxSaveManyCharacters)
            {
                message = "an atomic save may carry at most " + MaxSaveManyCharacters + " characters (" + characters + " given)";
                return DbStatus.TooLarge;
            }
            return DbStatus.Ok;
        }

        private static string Clip(string s) => s == null ? "" : (s.Length > 40 ? s.Substring(0, 40) + "..." : s);
    }

    /// <summary>Describes what of a character's stored sections is over the caps of a <see cref="SectionPolicy"/> (null when nothing is).</summary>
    internal static class OversizeScan
    {
        public static string Describe(SectionPolicy policy, IEnumerable<KeyValuePair<string, long>> sections)
        {
            long total = 0;
            int count = 0;
            var parts = new List<string>();
            foreach (KeyValuePair<string, long> kv in sections)
            {
                total += kv.Value;
                count++;
                if (kv.Value > policy.MaxSectionBytes && parts.Count < 8)
                    parts.Add("section '" + kv.Key + "' " + kv.Value + " bytes, cap " + policy.MaxSectionBytes);
            }
            if (total > policy.MaxCharacterBytes)
                parts.Add("sections total " + total + " bytes, cap " + policy.MaxCharacterBytes);
            if (count > policy.MaxSectionsPerCharacter)
                parts.Add(count + " sections, cap " + policy.MaxSectionsPerCharacter);
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }
    }

    /// <summary>
    /// Everything a provider is told about what it may store and how much history to keep. Every number here is a PLACEHOLDER chosen for safety, not a measurement:
    /// tune them with the real size of a character and the real play pattern.
    /// </summary>
    public sealed class StoragePolicy
    {
        public SectionPolicy Sections = SectionPolicy.CreateDefault();

        /// <summary>
        /// A hand-off must carry the hub's secret hash, and accepting one needs the matching hash (and a redemption). Off (Stage 1 behaviour): a hand-off between the realms
        /// of one process needs no secret. A hub turns it on.
        /// </summary>
        public bool RequireTransferSecret;

        /// <summary>A history row is written at every Kth committed version of a character (an approximation of "every Kth autosave"); 0 = never on autosave.</summary>
        public int HistoryEveryKthSave = 20;
        /// <summary>History older than this is dropped by <see cref="IHubDatabase.PruneHistory"/> (the newest rows of a character are kept regardless).</summary>
        public long HistoryRetentionMs = 14L * 24 * 60 * 60 * 1000;
        /// <summary>Most history rows kept per character: older ones go as new ones come (bounded storage whatever the prune schedule).</summary>
        public int MaxHistoryPerCharacter = 64;

        /// <summary>Most device tokens per account (the least recently used one goes when another is issued).</summary>
        public int MaxDevicesPerAccount = 5;

        /// <summary>The longest <c>detail</c> an externally written audit line keeps.</summary>
        public int MaxAuditDetailChars = 512;
        public int MaxAuditKindChars = 64;
        /// <summary>
        /// Audit lines written because something was REFUSED (a stale write, a replayed secret) and lines written through <see cref="INodeDatabase.Audit"/> are bounded per
        /// second of the caller's clock: a flood cannot grow the table without limit. State changes (a lease granted, a ban) are never dropped.
        /// </summary>
        public int AuditLinesPerSecond = 20;

        public StoragePolicy Clone() => new StoragePolicy
        {
            Sections = Sections != null ? Sections.Clone() : SectionPolicy.CreateDefault(), RequireTransferSecret = RequireTransferSecret,
            HistoryEveryKthSave = HistoryEveryKthSave, HistoryRetentionMs = HistoryRetentionMs, MaxHistoryPerCharacter = MaxHistoryPerCharacter,
            MaxDevicesPerAccount = MaxDevicesPerAccount, MaxAuditDetailChars = MaxAuditDetailChars, MaxAuditKindChars = MaxAuditKindChars, AuditLinesPerSecond = AuditLinesPerSecond,
        };
    }

    /// <summary>
    /// Bounds the audit lines a flood of refusals or external audit calls can create: at most N per window; the rest are counted, not stored. A window ends when the CALLER's clock reaches a later second
    /// than any it has shown so far: a caller that alternates two timestamps, or goes backwards, never opens a new one (it used to: the budget was keyed by whatever second the caller named). A caller that
    /// once named a time far in the future would then freeze the budget for everybody, so a window whose budget is spent also ends after <c>healMs</c> of this process's own monotonic clock (10 s by
    /// default): whatever clock a caller supplies, the trail grows by at most N lines per window of that length. Not thread-safe by itself (a provider uses it under its own lock).
    /// </summary>
    /// <summary>
    /// The audit door for what NODES and the HUB write (not the database's own refusal lines). One <see cref="AuditBudget"/> per SERVER ID, so a node that floods spends only its own rows and never another node's evidence; a bounded table (more ids than the
    /// bound share one overflow budget: the hub forces the server id of every node row to the authenticated link's, so a node cannot invent ids); and a SEPARATE budget for the rows the hub writes about a node (frozen, unfrozen, a parked final set), so that
    /// a flood of the node's own reports can never hide the hub's verdict on it. Callers hold their own lock.
    /// </summary>
    internal sealed class NodeAuditDoor
    {
        private readonly int perSecond;
        private readonly int maxKeys;
        private readonly System.Collections.Generic.Dictionary<string, AuditBudget> byServer = new System.Collections.Generic.Dictionary<string, AuditBudget>(StringComparer.Ordinal);
        private readonly AuditBudget overflow;
        private readonly AuditBudget hubRows;

        public NodeAuditDoor(int perSecond, int maxKeys = 1024)
        {
            this.perSecond = perSecond;
            this.maxKeys = Math.Max(16, maxKeys);
            overflow = new AuditBudget(perSecond);
            hubRows = new AuditBudget(perSecond);
        }

        /// <summary>The kinds the HUB writes about a node (not kinds a node can name: a node's own reports are the <c>node.evidence</c>, <c>node.conservation</c>, <c>node.client_abuse</c>, <c>node.anomaly</c> and <c>node.info</c> kinds).</summary>
        public static bool IsHubAuthored(string kind) => kind == "node.frozen" || kind == "node.unfrozen" || kind == "node.final_set_parked";

        public bool TryTake(string kind, string serverId, long nowMs)
        {
            if (IsHubAuthored(kind))
                return hubRows.TryTake(nowMs);
            string key = serverId ?? "";
            if (!byServer.TryGetValue(key, out AuditBudget b))
            {
                if (byServer.Count >= maxKeys)
                    return overflow.TryTake(nowMs);
                b = new AuditBudget(perSecond);
                byServer[key] = b;
            }
            return b.TryTake(nowMs);
        }

        public long Dropped
        {
            get
            {
                long n = overflow.Dropped + hubRows.Dropped;
                foreach (AuditBudget b in byServer.Values)
                    n += b.Dropped;
                return n;
            }
        }
    }

    internal sealed class AuditBudget
    {
        private readonly int perSecond;
        private readonly long healMs;
        private long second = long.MinValue;
        private long windowStartReal;
        private int used;
        public long Dropped;

        public AuditBudget(int perSecond, long healMs = 10_000)
        {
            this.perSecond = Math.Max(0, perSecond);
            this.healMs = Math.Max(1, healMs);
        }

        public bool TryTake(long nowMs)
        {
            long s = nowMs / 1000;
            long real = GameNet.Security.MonotonicClock.NowMs();
            if (s > second || (used >= perSecond && real - windowStartReal >= healMs))
            {
                if (s > second)
                    second = s;
                windowStartReal = real;
                used = 0;
            }
            if (used >= perSecond)
            {
                Dropped++;
                return false;
            }
            used++;
            return true;
        }
    }
}
