using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using GameNet.Security;

namespace GameNet.Persistence
{
    // Schema v2 additions to the data model (see DatabaseMigrator for the schema itself). Plain C#, no UnityEngine.

    /// <summary>The keys of the database's own key/value table (<c>sm_meta</c>). Only these may be read or written through the meta accessors.</summary>
    public static class MetaKeys
    {
        public const string SchemaVersion = "schema_version";
        /// <summary>Random id made when the database is created and changed by an operator after a restore, so processes that pre-date the restore can be refused.</summary>
        public const string DbInstanceId = "db_instance_id";
        /// <summary><c>pepperId:hex</c>: HMAC(pepper, "SMPEPPER-CHECK"), so a lost or wrong pepper is noticed at start instead of looking like "everybody has a wrong password".</summary>
        public const string PepperCheck = "pepper_check";
        /// <summary>The weakest password scheme still accepted: a high-water mark that only goes up (no downgrade).</summary>
        public const string MinScheme = "min_scheme";
        /// <summary>The hub's clock high-water mark (Unix ms): a hub whose wall clock is behind it refuses to start.</summary>
        public const string LastSeenMs = "last_seen_ms";
        /// <summary>Counts the hubs that ever claimed the database: a hub holding an older number is fenced.</summary>
        public const string HubEpoch = "hub_epoch";
        /// <summary>When (Unix ms) the schema was last migrated, and from which version: a note for the operator.</summary>
        public const string MigratedFrom = "migrated_from";
        /// <summary>Which <see cref="NameKeys"/> algorithm made the character name keys the database holds.</summary>
        public const string NameKeyAlgo = "name_key_algo";

        public static bool IsKnown(string key) =>
            key == SchemaVersion || key == DbInstanceId || key == PepperCheck || key == MinScheme || key == LastSeenMs || key == HubEpoch || key == MigratedFrom || key == NameKeyAlgo;
    }

    /// <summary>The pepper check value kept in the database (see <see cref="MetaKeys.PepperCheck"/>).</summary>
    public sealed class PepperCheck
    {
        public string PepperId = "";
        /// <summary>Lower-case hex.</summary>
        public string Check = "";

        public PepperCheck() { }

        public PepperCheck(string pepperId, string check)
        {
            PepperId = pepperId ?? "";
            Check = check ?? "";
        }

        public string ToText() => PepperId + ":" + Check;

        public static bool TryParse(string text, out PepperCheck value)
        {
            value = null;
            if (string.IsNullOrEmpty(text) || text.Length > 160)
                return false;
            int i = text.IndexOf(':');
            if (i <= 0 || i >= text.Length - 1)
                return false;
            value = new PepperCheck(text.Substring(0, i), text.Substring(i + 1));
            return true;
        }

        public bool Matches(PepperCheck other) => other != null && PepperId == other.PepperId && ConstantTime.AreEqual(Check, other.Check);
    }

    // ------------------------------------------------------------------ hand-off secrets
    /// <summary>
    /// What the hub gives the database when a hand-off begins: the id it chose for the transfer and the HASH of the secret it will give the client. The secret itself
    /// is never given to the database, to a node, or written anywhere.
    /// </summary>
    public sealed class TransferProtection
    {
        /// <summary>32 lower-case hex digits (the shape of <see cref="Ids.New"/>). Chosen by the hub because the hash covers it.</summary>
        public string TransferId = "";
        /// <summary>Lower-case hex of <see cref="RedirectSecret.Hash"/>.</summary>
        public string SecretHash = "";

        public TransferProtection() { }

        public TransferProtection(string transferId, string secretHash)
        {
            TransferId = transferId ?? "";
            SecretHash = secretHash ?? "";
        }
    }

    /// <summary>The redirect secret's hash: one definition, used by the hub, the database rules and the tests.</summary>
    public static class RedirectSecret
    {
        public const int HashChars = 64;
        private static readonly byte[] Label = Encoding.ASCII.GetBytes("SMS1|redirect|");

        /// <summary>SHA-256("SMS1|redirect|" || transferId || secret) as lower-case hex.</summary>
        public static string Hash(string transferId, byte[] secret)
        {
            if (transferId == null) throw new ArgumentNullException(nameof(transferId));
            if (secret == null) throw new ArgumentNullException(nameof(secret));
            byte[] id = Encoding.UTF8.GetBytes(transferId);
            var data = new byte[Label.Length + id.Length + secret.Length];
            Buffer.BlockCopy(Label, 0, data, 0, Label.Length);
            Buffer.BlockCopy(id, 0, data, Label.Length, id.Length);
            Buffer.BlockCopy(secret, 0, data, Label.Length + id.Length, secret.Length);
            using (SHA256 sha = SHA256.Create())
                return Hex.Encode(sha.ComputeHash(data));
        }

        /// <summary>Is <paramref name="text"/> a well-formed hash (64 lower-case hex digits)?</summary>
        public static bool IsWellFormed(string text)
        {
            if (text == null || text.Length != HashChars)
                return false;
            foreach (char c in text)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return false;
            return true;
        }

        /// <summary>
        /// Do two hashes match? Compared as RAW BYTES in constant time. An empty, malformed or missing hash NEVER matches, not even another empty one: "no secret" must not
        /// pass for "the right secret".
        /// </summary>
        public static bool Verify(string stored, string presented)
        {
            if (!IsWellFormed(stored) || !IsWellFormed(presented))
                return false;
            return Hex.TryDecode(stored, out byte[] a) && Hex.TryDecode(presented, out byte[] b) && ConstantTime.AreEqual(a, b);
        }
    }

    /// <summary>The answer to a redemption: which character the ticket is for, and where the state machine is.</summary>
    public sealed class RedeemGrant
    {
        public string TransferId = "";
        public string CharacterId = "";
        public string AccountId = "";
        public string ToServer = "";
        public long ToGeneration;
        public string ToRealm = "";
        public long ExpiresMs;
        public long Version;
        public TransferState State;
        /// <summary>The same channel redeemed this ticket before (an unanswered call, a retry): nothing changed.</summary>
        public bool Replay;
    }

    // ------------------------------------------------------------------ hosts
    /// <summary>What the database knows about a server process.</summary>
    public sealed class HostInfo
    {
        public string ServerId = "";
        public long Generation;
        /// <summary>The random per-process id of the incarnation that holds <see cref="Generation"/> ("" for a host that registered the Stage 1 way).</summary>
        public string Incarnation = "";
        public long StartedMs;
    }

    /// <summary>The outcome of <see cref="IHubDatabase.RegisterIncarnation"/>.</summary>
    public sealed class HostRegistration
    {
        public long Generation;
        /// <summary>The same incarnation came back (a link flap, a hub restart): nothing changed and no lease was voided.</summary>
        public bool Resumed;
    }

    // ------------------------------------------------------------------ history
    /// <summary>One row of the append-only history of a character (what it looked like at a version), without its sections.</summary>
    public sealed class HistoryEntry
    {
        public string CharacterId = "";
        public long Version;
        public long AtMs;
        /// <summary>The server that committed it.</summary>
        public string ServerId = "";
        /// <summary>The lease epoch it was committed under.</summary>
        public long Epoch;
        /// <summary>See <see cref="HistoryReasons"/>.</summary>
        public string Reason = "";
        public int SectionCount;
        /// <summary>Bytes of the compressed sections as stored.</summary>
        public int StoredBytes;
    }

    /// <summary>A history row with its sections decoded.</summary>
    public sealed class HistorySnapshot
    {
        public HistoryEntry Entry;
        public Dictionary<string, string> Sections = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>Why a history row was written.</summary>
    public static class HistoryReasons
    {
        /// <summary>The character was created (its first state).</summary>
        public const string Create = "create";
        /// <summary>The hand-off began (the state the destination will load).</summary>
        public const string Begin = "begin";
        public const string Release = "release";
        /// <summary>An atomic multi-character commit (a trade).</summary>
        public const string Trade = "trade";
        /// <summary>Every Kth save.</summary>
        public const string Autosave = "autosave";
        public const string Daily = "daily";
        /// <summary>An operator restored an earlier state (the row is the restored state, at its NEW version).</summary>
        public const string Restore = "restore";
    }

    // ------------------------------------------------------------------ devices, bans
    /// <summary>A resume/device token as the database knows it (never the token, never its full hash).</summary>
    public sealed class DeviceTokenInfo
    {
        /// <summary>A handle: the first 12 hex digits of the token's hash.</summary>
        public string Id = "";
        public string AccountId = "";
        public long CreatedMs;
        public long ExpiresMs;
        public long LastUsedMs;
        /// <summary>The account's <see cref="AccountRecord.SessionGen"/> the token was made under.</summary>
        public long SessionGen;
        /// <summary>Opaque to the database (the caller binds a token to a source prefix with it).</summary>
        public string Source = "";
    }

    /// <summary>The outcome of presenting a device token.</summary>
    public sealed class DeviceTokenUse
    {
        public DbStatus Status;
        public string Message = "";
        public DeviceTokenInfo Token;
        /// <summary>
        /// A token that was ROTATED AWAY was presented again beyond the grace period: somebody holds a copy. The device's token is revoked; <see cref="AccountId"/>
        /// names the account so the caller can alarm and ask for the password.
        /// </summary>
        public bool Replayed;
        public string AccountId = "";
        public bool IsOk => Status == DbStatus.Ok;
    }

    /// <summary>A ban as applied.</summary>
    public sealed class BanInfo
    {
        public string AccountId = "";
        public string BanId = "";
        /// <summary>0 = permanent.</summary>
        public long UntilMs;
        public string Reason = "";
        /// <summary>The account's session generation after the ban (every earlier session and token is void).</summary>
        public long SessionGen;
    }

    // ------------------------------------------------------------------ maintenance
    /// <summary>The outcome of a batched maintenance call (a purge, a prune, a snapshot job): how many rows it touched, and whether the batch was full (call again).</summary>
    public sealed class BatchResult
    {
        public int Count;
        public bool More;

        public BatchResult() { }

        public BatchResult(int count, bool more)
        {
            Count = count;
            More = more;
        }

        public override string ToString() => Count + (More ? " (more)" : "");
    }

    /// <summary>A character whose name's skeleton key collided with another's when keys were recomputed (see <see cref="NameKeys"/>).</summary>
    public sealed class NameCollision
    {
        public string CharacterId = "";
        public string Name = "";
        /// <summary>The skeleton key both names reduce to.</summary>
        public string SkeletonKey = "";
        /// <summary>The key the character keeps (its Stage 1 key, or a quarantine key): it is still playable, but the operator should have it renamed.</summary>
        public string KeptKey = "";
        /// <summary>The character that owns the skeleton key (the one created first).</summary>
        public string WinnerId = "";
        public string WinnerName = "";
    }

    /// <summary>What an integrity check found.</summary>
    public sealed class IntegrityReport
    {
        public readonly List<string> Issues = new List<string>();
        /// <summary>Things worth an operator's eye that are not broken data (a character over the size caps since Stage 1): they do not make the report not <see cref="Ok"/>.</summary>
        public readonly List<string> Warnings = new List<string>();
        public readonly SortedDictionary<string, long> Counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
        public bool Ok => Issues.Count == 0;

        public void Issue(string text) => Issues.Add(text);

        public void Warn(string text) => Warnings.Add(text);

        public override string ToString() => (Ok ? "OK" : Issues.Count + " problem(s): " + string.Join("; ", Issues)) +
                                             (Warnings.Count > 0 ? " (" + Warnings.Count + " warning(s): " + string.Join("; ", Warnings) + ")" : "");
    }

    // ------------------------------------------------------------------ cluster tables
    /// <summary>An allow-listed node of the cluster (what the hub knows about it between restarts).</summary>
    public sealed class NodeRecord
    {
        public string NodeId = "";
        public string Role = "";
        public long Serial;
        public string AdvertiseHost = "";
        public int AdvertisePort;
        public long SecretVersion;
        public bool Revoked;

        public NodeRecord Clone() => (NodeRecord)MemberwiseClone();
    }

    public enum RunState : byte
    {
        Preparing = 0,
        Open = 1,
        Active = 2,
        Closed = 3,
    }

    /// <summary>A dungeon run the hub allocated (durable, so a hub restart does not forget it).</summary>
    public sealed class RunRecord
    {
        public string RunId = "";
        public string HostId = "";
        public long HostGeneration;
        public RunState State;
        /// <summary>Character ids, comma separated.</summary>
        public string Members = "";
        public long CreatedMs;
        public long ExpiresMs;
        public int Attempts;

        public RunRecord Clone() => (RunRecord)MemberwiseClone();
    }
}
