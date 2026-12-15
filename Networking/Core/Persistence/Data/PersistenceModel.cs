using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    // The data model of the character database. Plain C# (no UnityEngine, no Fish-Net): it is always compiled, runs in the
    // editor, in a build and on a headless server, and is tested outside Unity.
    //
    // Time is always "Unix milliseconds" (long) and is always PASSED IN by the caller, never read by the database: the rules
    // are deterministic and a test can move the clock at will.

    /// <summary>The outcome of a database operation. Providers throw only for infrastructure failures (<see cref="DbUnavailableException"/>).</summary>
    public enum DbStatus
    {
        /// <summary>Done.</summary>
        Ok = 0,
        /// <summary>No such account, character or pending transfer.</summary>
        NotFound,
        /// <summary>The name is taken.</summary>
        Exists,
        /// <summary>The arguments are not acceptable (empty id, name out of rules...).</summary>
        Invalid,
        /// <summary>Another live session holds the character.</summary>
        Held,
        /// <summary>The character is being handed to another host (a live transfer ticket).</summary>
        InTransit,
        /// <summary>The lease token is no longer valid: someone else has been given authority since. Stop acting on the character.</summary>
        Fenced,
        /// <summary>The version the write expected is not the stored one (a stale or repeated write).</summary>
        Conflict,
        /// <summary>The character was handed off (transfer pending): the old host may not write any more.</summary>
        Frozen,
        /// <summary>The transfer ticket ran out.</summary>
        Expired,
        /// <summary>The account has the most characters it may have.</summary>
        LimitReached,
        /// <summary>The account is banned.</summary>
        Banned,
        /// <summary>The database could not be reached (services only: providers throw).</summary>
        Unavailable,
        /// <summary>
        /// NON-TERMINAL. A service is shedding load (a queue is full, a budget is spent): nothing was done and nothing about the lease or the
        /// character changed. Back off and try again; never conclude that the session is lost.
        /// </summary>
        Throttled,
        /// <summary>
        /// NON-TERMINAL for the character (a statement about the CALLER, not about the lease): the caller may not do this (a wrong or missing
        /// redirect secret, no grant, another hub holds the database). Never conclude that the session is lost; <see cref="Fenced"/> and
        /// <see cref="NotFound"/> are the only statuses that say "the database says the lease is gone".
        /// </summary>
        Denied,
        /// <summary>A size or count cap of the <see cref="SectionPolicy"/> was exceeded (a section, a save, a character, a batch). Nothing was written.</summary>
        TooLarge,
        /// <summary>A rule of the <see cref="SectionPolicy"/> other than a size cap was broken (a section name that is not on the allow-list). Nothing was written.</summary>
        PolicyViolation,
    }

    /// <summary>
    /// The database cannot be used as it is because its SCHEMA does not match this build: it is older (run the migration first) or newer (this build is
    /// too old). A subclass of <see cref="DbUnavailableException"/>, so callers that only know "the database cannot be used" keep working.
    /// </summary>
    public sealed class DbSchemaException : DbUnavailableException
    {
        /// <summary>The version the database has (0 = unknown / not a database of this game).</summary>
        public int FoundVersion { get; }
        /// <summary>The version this build works with.</summary>
        public int ExpectedVersion { get; }
        /// <summary>True when the data is older and the explicit migration (not this build's start) is what is needed.</summary>
        public bool NeedsMigration => FoundVersion > 0 && FoundVersion < ExpectedVersion;

        public DbSchemaException(string message, int foundVersion, int expectedVersion) : base(message)
        {
            FoundVersion = foundVersion;
            ExpectedVersion = expectedVersion;
        }
    }

    /// <summary>The schema versions of the character database.</summary>
    public static class SchemaVersions
    {
        /// <summary>Stage 1: the first shipped schema (no history, no devices, no transfer secrets).</summary>
        public const int Stage1 = 1;
        /// <summary>Stage 2: transfer secrets and states, history, devices, bans, nodes, runs, hub epoch (see <see cref="DatabaseMigrator"/>).</summary>
        public const int Current = 2;
    }

    /// <summary>A status with a value (valid when <see cref="IsOk"/>) and a human-readable reason.</summary>
    public struct DbResult<T>
    {
        public DbStatus Status;
        public T Value;
        public string Message;
        /// <summary>For batches: the item that failed (-1 = not about one item).</summary>
        public int Index;

        public bool IsOk => Status == DbStatus.Ok;

        public static DbResult<T> Ok(T value) => new DbResult<T> { Status = DbStatus.Ok, Value = value, Message = "", Index = -1 };

        public static DbResult<T> Fail(DbStatus status, string message = "", int index = -1) =>
            new DbResult<T> { Status = status, Value = default(T), Message = message ?? "", Index = index };

        public override string ToString() => IsOk ? "Ok" : Status + (string.IsNullOrEmpty(Message) ? "" : ": " + Message);
    }

    /// <summary>The database could not do what was asked because of the infrastructure (connection lost, disk full, locked folder...).</summary>
    public class DbUnavailableException : Exception
    {
        /// <summary>
        /// The failure came while the commit was being made: the change may or may not be stored. The caller must look
        /// (the save nonce says whether its write is there) before it repeats anything.
        /// </summary>
        public bool OutcomeUnknown { get; }

        public DbUnavailableException(string message, Exception inner = null, bool outcomeUnknown = false) : base(message, inner)
        {
            OutcomeUnknown = outcomeUnknown;
        }
    }

    /// <summary>
    /// The database refused the DATA of one statement (a text it cannot store: an unpaired surrogate, a NUL; a data exception of class 22). It is no outage: the connection is healthy, the same call
    /// would fail again, and a pool must not count it against the health of the connection (one poisoned character must not stop a lane for everyone else). Nothing was stored.
    /// </summary>
    public sealed class DbRejectedException : DbUnavailableException
    {
        public DbRejectedException(string message, Exception inner = null) : base(message, inner, false) { }
    }

    /// <summary>
    /// A service shed this call because a queue or a budget was full: the call was NEVER executed (so <see cref="DbUnavailableException.OutcomeUnknown"/> is false) and nothing changed.
    /// Back off and try again; it says nothing about the lease.
    /// </summary>
    public sealed class DbThrottledException : DbUnavailableException
    {
        public DbThrottledException(string message) : base(message, null, false) { }
    }

    /// <summary>The stored data is damaged beyond what the log's rules can repair (the database refuses to open rather than guess).</summary>
    public sealed class DbCorruptException : Exception
    {
        public DbCorruptException(string message) : base(message) { }
    }

    /// <summary>
    /// A server process and what it hosts: <see cref="ServerId"/> names the process ("city-1", "dungeon-host-7"),
    /// <see cref="Generation"/> counts its starts (a restarted server voids every lease its earlier self held, at once),
    /// <see cref="Realm"/> says what it hosts for one character ("city", "world", "dungeon:12").
    /// </summary>
    public sealed class HostRef
    {
        public string ServerId = "";
        public long Generation;
        public string Realm = "";

        public HostRef() { }

        public HostRef(string serverId, long generation, string realm)
        {
            ServerId = serverId ?? "";
            Generation = generation;
            Realm = realm ?? "";
        }

        public HostRef WithRealm(string realm) => new HostRef(ServerId, Generation, realm);

        public HostRef Clone() => new HostRef(ServerId, Generation, Realm);

        /// <summary>The same process incarnation (the realm is not compared).</summary>
        public bool SameProcess(HostRef other) => other != null && ServerId == other.ServerId && Generation == other.Generation;

        public bool Same(HostRef other) => SameProcess(other) && Realm == other.Realm;

        public override string ToString() => ServerId + "#" + Generation + "/" + Realm;
    }

    public enum LeaseState : byte
    {
        None = 0,
        /// <summary>The host plays the character.</summary>
        Active = 1,
        /// <summary>The character was handed off; only the destination (or the source's abort) may act.</summary>
        InTransit = 2,
    }

    /// <summary>
    /// Who has authority over a character, and since when: <see cref="Epoch"/> is the fencing token - it grows every time authority
    /// is granted to anyone, so a holder that lost the character (and does not know it yet) can never write again.
    /// </summary>
    public sealed class LeaseInfo
    {
        public HostRef Host;
        public long Epoch;
        public LeaseState State;
        /// <summary>Unix ms. After it anyone may take the character over (unless the holder is the only one: a holder that was merely slow keeps writing until someone does).</summary>
        public long ExpiresMs;

        public LeaseInfo Clone() => new LeaseInfo { Host = Host != null ? Host.Clone() : null, Epoch = Epoch, State = State, ExpiresMs = ExpiresMs };

        public override string ToString() => $"{Host} epoch {Epoch} {State}";
    }

    /// <summary>
    /// Where a hand-off stands. The redirect saga is a state machine kept IN the transfer row, so it survives a restart of the hub:
    /// <c>Begun</c> (the source committed and froze the character) -> <c>Delivered</c> (the hub gave the ticket to the client) -> <c>Redeemed</c>
    /// (the client presented the secret on ONE secure channel) -> <c>Accepted</c> (the destination took the character). <c>Aborted</c> is the other way out.
    /// A transfer that has not ended is <see cref="CharacterRecord.Transfer"/>; one that has is <see cref="CharacterRecord.LastTransfer"/>.
    /// </summary>
    public enum TransferState : byte
    {
        None = 0,
        Begun = 1,
        Delivered = 2,
        Redeemed = 3,
        Accepted = 4,
        Aborted = 5,
    }

    /// <summary>The hand-off of a character from one host to another, as the database keeps it until the destination takes it.</summary>
    public sealed class TransferInfo
    {
        public string Id = "";
        public HostRef From;
        public string ToServer = "";
        public string ToRealm = "";
        public long CreatedMs;
        public long ExpiresMs;
        /// <summary>The character's version at the hand-off: exactly what the destination will load.</summary>
        public long Version;
        /// <summary>
        /// The destination's generation the ticket is for (0 = any, Stage 1 behaviour): the NEXT incarnation of a destination that restarted can never use a ticket
        /// that was made for the previous one.
        /// </summary>
        public long ToGeneration;
        /// <summary>
        /// Lower-case hex of SHA-256("SMS1|redirect|" + transferId + secret), given by the hub (see <see cref="RedirectSecret"/>); "" = an unprotected hand-off (one
        /// process hands over between its own realms, Stage 1). The database never sees a secret, only this hash.
        /// </summary>
        public string SecretHash = "";
        public TransferState State = TransferState.Begun;
        /// <summary>The secure channel that redeemed the ticket (its channel binding, text), "" until then.</summary>
        public string RedeemedBinding = "";
        /// <summary>The incarnation of the node that held that channel.</summary>
        public string RedeemedNode = "";
        /// <summary>The connection sequence number on that node.</summary>
        public long RedeemedConn;
        public long RedeemedMs;

        public bool IsProtected => !string.IsNullOrEmpty(SecretHash);

        public TransferInfo Clone() => new TransferInfo
        {
            Id = Id, From = From != null ? From.Clone() : null, ToServer = ToServer, ToRealm = ToRealm,
            CreatedMs = CreatedMs, ExpiresMs = ExpiresMs, Version = Version, ToGeneration = ToGeneration, SecretHash = SecretHash ?? "", State = State,
            RedeemedBinding = RedeemedBinding ?? "", RedeemedNode = RedeemedNode ?? "", RedeemedConn = RedeemedConn, RedeemedMs = RedeemedMs,
        };

        public override string ToString() => $"{Id} -> {ToServer}#{ToGeneration}/{ToRealm} {State}";
    }

    /// <summary>One named part of a character (profile, progression, inventory, wallet...): opaque text to the database.</summary>
    public sealed class SectionData
    {
        public string Name = "";
        public string Data = "";
        /// <summary>The character version that last changed it.</summary>
        public long Version;
    }

    /// <summary>A character as the database holds it: identity, authority (lease, epoch, transfer) and its sections.</summary>
    public sealed class CharacterRecord
    {
        public string Id = "";
        public string AccountId = "";
        public string Name = "";
        /// <summary>The name made comparable (trimmed, lower case): unique among characters that are not deleted.</summary>
        public string NameKey = "";
        public long CreatedMs;
        public long LastPlayedMs;
        /// <summary>0 = alive; else when it was deleted (a soft delete: nobody can open it, the row stays for the audit).</summary>
        public long DeletedMs;
        /// <summary>Grows by one with every committed change of content.</summary>
        public long Version;
        /// <summary>The fencing token: grows whenever authority is granted.</summary>
        public long Epoch;
        /// <summary>The nonce of the last committed save (lets a writer find out whether an unanswered write was stored).</summary>
        public string LastNonce = "";
        /// <summary>The transfer the last authority change completed ("" = none): makes accepting a transfer repeatable.</summary>
        public string LastTransferId = "";
        public LeaseInfo Lease;
        /// <summary>The hand-off in progress (state Begun, Delivered or Redeemed), or null.</summary>
        public TransferInfo Transfer;
        /// <summary>The hand-off that ended last (state Accepted or Aborted), or null: what makes a repeated accept or redeem recognisable, and what a replay is checked against.</summary>
        public TransferInfo LastTransfer;
        public Dictionary<string, SectionData> Sections = new Dictionary<string, SectionData>(StringComparer.Ordinal);

        public bool IsDeleted => DeletedMs != 0;

        /// <summary>The text of a section (null when it does not exist).</summary>
        public string Section(string name) => name != null && Sections.TryGetValue(name, out SectionData s) ? s.Data : null;

        /// <summary>A copy without the sections (what the rules look at).</summary>
        public CharacterRecord CloneHeader()
        {
            return new CharacterRecord
            {
                Id = Id, AccountId = AccountId, Name = Name, NameKey = NameKey, CreatedMs = CreatedMs, LastPlayedMs = LastPlayedMs,
                DeletedMs = DeletedMs, Version = Version, Epoch = Epoch, LastNonce = LastNonce, LastTransferId = LastTransferId,
                Lease = Lease != null ? Lease.Clone() : null,
                Transfer = Transfer != null ? Transfer.Clone() : null,
                LastTransfer = LastTransfer != null ? LastTransfer.Clone() : null,
            };
        }

        /// <summary>A copy that shares nothing mutable with this one (section texts are immutable strings).</summary>
        public CharacterRecord Clone()
        {
            CharacterRecord c = CloneHeader();
            foreach (KeyValuePair<string, SectionData> kv in Sections)
                c.Sections[kv.Key] = new SectionData { Name = kv.Value.Name, Data = kv.Value.Data, Version = kv.Value.Version };
            return c;
        }
    }

    /// <summary>What a character list shows.</summary>
    public sealed class CharacterSummary
    {
        public string Id = "";
        public string AccountId = "";
        public string Name = "";
        public long CreatedMs;
        public long LastPlayedMs;
        public long Version;
        /// <summary>Somebody plays it now (a live lease).</summary>
        public bool Online;
        /// <summary>The character's "card" section (a short text the game writes on every save: race, class, level...).</summary>
        public string Card = "";
    }

    public sealed class AccountRecord
    {
        public string Id = "";
        public string Name = "";
        /// <summary>The name made comparable (trimmed, lower case): unique.</summary>
        public string NameKey = "";
        public string PasswordHash = "";
        public long CreatedMs;
        public long LastLoginMs;
        /// <summary>The account is banned (see <see cref="BannedUntilMs"/>: a ban may end by itself). Use <see cref="IsBannedAt"/> to ask.</summary>
        public bool Banned;
        public string BanReason = "";
        /// <summary>When the ban ends (Unix ms); 0 = it does not end (permanent). Only meaningful while <see cref="Banned"/>.</summary>
        public long BannedUntilMs;
        /// <summary>A short reference of the ban (what the player is told; the evidence stays internal): "" when not banned.</summary>
        public string BanId = "";
        /// <summary>
        /// Grows whenever every live session and resume token of the account must die (a ban, a password change, "log out everywhere"). A token or a session
        /// made under an earlier value is void. Starts at 1.
        /// </summary>
        public long SessionGen = 1;
        /// <summary>
        /// When the account first took a character into the world (the first lease it was granted), 0 = never. Kept on the ACCOUNT, not derived from its characters: a player who played, deleted
        /// the only character and waited for the character purge has still entered, and the "never entered" account purge must not erase them. Migrated accounts are backfilled from their
        /// characters and their last login.
        /// </summary>
        public long FirstEnteredMs;

        /// <summary>Is the account banned at <paramref name="nowMs"/>? A temporary ban that has run out is not a ban any more, with no job needed to clear it.</summary>
        public bool IsBannedAt(long nowMs) => Banned && (BannedUntilMs == 0 || BannedUntilMs > nowMs);

        public AccountRecord Clone() => (AccountRecord)MemberwiseClone();
    }

    /// <summary>What the holder of a lease shows with every write: this character, this host, this epoch.</summary>
    public sealed class LeaseToken
    {
        public string CharacterId = "";
        public HostRef Host;
        public long Epoch;

        public LeaseToken() { }

        public LeaseToken(string characterId, HostRef host, long epoch)
        {
            CharacterId = characterId ?? "";
            Host = host;
            Epoch = epoch;
        }

        public LeaseToken Clone() => new LeaseToken(CharacterId, Host != null ? Host.Clone() : null, Epoch);

        public override string ToString() => $"{CharacterId} {Host} epoch {Epoch}";
    }

    /// <summary>Authority over a character was granted: the token to write with and the character as it was committed.</summary>
    public sealed class LeaseGrant
    {
        public LeaseToken Token;
        public CharacterRecord Record;
        /// <summary>A lease this one voided (its holder crashed, was too slow or was an earlier incarnation of its server); null when there was none.</summary>
        public string VoidedLease;
    }

    /// <summary>
    /// What to write: sections to set (a null value deletes the section) and a nonce. Only the sections named are touched.
    /// </summary>
    public sealed class SaveSet
    {
        /// <summary>Unique per save: stored with the commit so an unanswered write can be looked up.</summary>
        public string Nonce = "";
        public Dictionary<string, string> Sections = new Dictionary<string, string>(StringComparer.Ordinal);

        public static SaveSet Of(string nonce, IDictionary<string, string> sections)
        {
            var s = new SaveSet { Nonce = nonce ?? "" };
            if (sections != null)
                foreach (KeyValuePair<string, string> kv in sections)
                    s.Sections[kv.Key] = kv.Value;
            return s;
        }

        public bool IsEmpty => Sections.Count == 0;
    }

    /// <summary>One character's write inside an atomic multi-character commit (a trade).</summary>
    public sealed class SaveItem
    {
        public LeaseToken Token;
        public long ExpectedVersion;
        public SaveSet Set;
    }

    /// <summary>What the source of a transfer hands to the destination.</summary>
    public sealed class TransferTicket
    {
        public string TransferId = "";
        public string CharacterId = "";
        public HostRef From;
        public string ToServer = "";
        public string ToRealm = "";
        public long ExpiresMs;
        /// <summary>The character version committed at the hand-off.</summary>
        public long Version;
        /// <summary>The destination generation the ticket is for (0 = any).</summary>
        public long ToGeneration;
        public TransferState State = TransferState.Begun;
    }

    /// <summary>One line of the append-only audit trail (every change of authority, every refused stale write).</summary>
    public sealed class AuditEntry
    {
        public long Id;
        public long AtMs;
        public string Kind = "";
        public string CharacterId = "";
        public string AccountId = "";
        public string ServerId = "";
        public string Detail = "";

        public AuditEntry Clone() => (AuditEntry)MemberwiseClone();

        public override string ToString() => $"#{Id} {Kind} char={CharacterId} acct={AccountId} srv={ServerId} {Detail}";
    }

    /// <summary>Audit kinds the database writes itself.</summary>
    public static class AuditKinds
    {
        public const string AccountCreated = "account.created";
        public const string CharacterCreated = "character.created";
        public const string CharacterDeleted = "character.deleted";
        public const string LeaseGranted = "lease.granted";
        public const string LeaseVoided = "lease.voided";
        public const string LeaseReleased = "lease.released";
        public const string TransferBegun = "transfer.begun";
        public const string TransferAccepted = "transfer.accepted";
        public const string TransferAborted = "transfer.aborted";
        public const string AtomicSave = "save.atomic";
        public const string FencedWrite = "write.fenced";
        public const string HostRegistered = "host.registered";
        // ---- schema v2: rare state changes only (the audit trail is NOT a per-attempt log)
        public const string HostFenced = "host.fenced";
        public const string TransferRedeemed = "redirect.redeemed";
        /// <summary>A valid secret was presented on another channel than the one that redeemed the ticket (or a hand-off secret was presented wrongly): refused, the first redemption undisturbed.</summary>
        public const string RedirectReplay = "redirect.replay";
        public const string CharacterRestored = "character.restored";
        public const string CharactersPurged = "characters.purged";
        public const string AccountsPurged = "accounts.purged";
        public const string AccountBanned = "account.banned";
        public const string AccountUnbanned = "account.unbanned";
        public const string SessionsRevoked = "account.sessions.revoked";
        public const string DbMigrated = "db.migrated";
        public const string DbInstanceChanged = "db.instance.changed";
        public const string HubEpochClaimed = "hub.epoch";
        public const string NameCollision = "name.collision";
        public const string TooLargeRefused = "write.refused";
        /// <summary>A device token that was already rotated away was presented again beyond its grace: a copy of it exists somewhere.</summary>
        public const string DeviceReplayed = "device.replayed";
        public const string PepperCheckSet = "pepper.check.set";
        public const string HostIncarnation = "host.incarnation";
        public const string NodeRevoked = "node.revoked";
        /// <summary>A migrated character holds a section (or a total) over the size caps of schema 2: it can be saved and shrunk, not grown.</summary>
        public const string MigrationOversize = "migration.oversize";
        /// <summary>A node's free-form audit call was refused because its kind belongs to the database (see <see cref="IsReserved"/>).</summary>
        public const string AuditRefused = "audit.refused";

        private static readonly string[] ReservedPrefixes =
        {
            "account.", "accounts.", "audit.", "character.", "characters.", "db.", "device.", "hub.", "host.", "lease.", "migration.", "name.", "node.revoked", "pepper.", "redirect.",
            "save.", "transfer.", "write.",
        };

        /// <summary>
        /// Kinds only the database writes (authority, accounts, migrations, refusals): <see cref="INodeDatabase.Audit"/> refuses them, so a node cannot forge the trail an operator reads
        /// after an incident. A node's own lines use any other kind (by convention <c>node.*</c>).
        /// </summary>
        public static bool IsReserved(string kind)
        {
            if (string.IsNullOrEmpty(kind))
                return false;
            foreach (string prefix in ReservedPrefixes)
                if (kind.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }
    }

    /// <summary>Names of the sections the game writes (a game may add its own; the database does not care).</summary>
    public static class SectionNames
    {
        public const string Card = "card";
        public const string Profile = "profile";
        public const string Progression = "progression";
        public const string Vitals = "vitals";
        public const string Inventory = "inventory";
        public const string Wallet = "wallet";
        public const string Location = "location";
        public const string Knowledge = "knowledge";
    }

    /// <summary>Unix-millisecond helpers.</summary>
    public static class UnixTime
    {
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static long NowMs() => (long)(DateTime.UtcNow - Epoch).TotalMilliseconds;

        public static DateTime ToDateTime(long ms) => Epoch.AddMilliseconds(ms);

        public static long FromDateTime(DateTime utc) => (long)(utc.ToUniversalTime() - Epoch).TotalMilliseconds;
    }

    /// <summary>The clock the services read (tests replace it).</summary>
    public interface IClock
    {
        long NowMs { get; }
    }

    public sealed class SystemClock : IClock
    {
        public static readonly SystemClock Instance = new SystemClock();
        public long NowMs => UnixTime.NowMs();
    }

    /// <summary>A clock that moves only when told to (tests, simulations).</summary>
    public sealed class ManualClock : IClock
    {
        public long NowMs { get; set; }

        public ManualClock(long startMs = 1_700_000_000_000L)
        {
            NowMs = startMs;
        }

        public void Advance(long ms) => NowMs += ms;
    }
}
