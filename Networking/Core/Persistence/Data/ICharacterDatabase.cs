using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    /// <summary>
    /// What a GAME SERVER (a node), and the hub acting for one, may ask of the character database: take a character (a lease), keep it alive, save it, hand it over,
    /// give it back. No accounts, no host registration, no operator verbs: a node that holds only this interface cannot reach any of them, and misuse is a compile error
    /// rather than an exception inside the game.
    /// <para>The guarantees (every provider and the hub's service keep them):</para>
    /// <list type="number">
    /// <item><b>One authority.</b> A character has at most one lease. Taking it (<see cref="AcquireLease"/>, <see cref="AcceptTransfer"/>) raises its epoch; every write must show
    /// the epoch it was granted, so a host that lost the character without knowing it (it was slow, partitioned, restarted) is refused with <see cref="DbStatus.Fenced"/>.</item>
    /// <item><b>No lost or repeated writes.</b> Writes are compare-and-swap on the character's version: a stale or repeated write is <see cref="DbStatus.Conflict"/>, never applied
    /// twice. Each write carries a nonce that is stored with it, so a writer that got no answer can read the row and learn whether its write is there.</item>
    /// <item><b>Atomic commits.</b> One operation is one transaction: a save, a release, a hand-off, and a trade that changes several characters at once (<see cref="SaveMany"/>) are
    /// all-or-nothing, even across a crash. A commit that changes a character's state may also leave a row in its HISTORY, in the same transaction.</item>
    /// <item><b>Hand-offs are exactly-once.</b> <see cref="BeginTransfer"/> commits the final state and freezes the source in one step; <see cref="AcceptTransfer"/> gives authority to
    /// the destination in one step and consumes the ticket. A hand-off made with a secret can only be accepted by the one holding it, on the destination generation it names.</item>
    /// <item><b>Bounded.</b> What a save may carry is capped (<see cref="SectionPolicy"/>): a refusal is <see cref="DbStatus.TooLarge"/> or <see cref="DbStatus.PolicyViolation"/>.</item>
    /// </list>
    /// All methods are synchronous and thread-safe. Times are Unix milliseconds passed in by the caller (in a cluster only the hub's clock counts). Returned objects are copies.
    /// </summary>
    public interface INodeDatabase : IDisposable
    {
        /// <summary>"local-file", "postgresql", "sqlite" (for logs).</summary>
        string ProviderName { get; }

        // ------------------------------------------------------------------ authority
        /// <summary>
        /// Gives <paramref name="host"/> authority over the character, if its account is <paramref name="accountId"/> and nobody else holds it: <see cref="DbStatus.Held"/> (a live lease),
        /// <see cref="DbStatus.InTransit"/> (a live transfer ticket), <see cref="DbStatus.Banned"/>. A lease that ran out, or belongs to an earlier generation of its server, is void and replaced.
        /// A host that names a generation of its server that the registry has not reached (a server that is registered, at generation 3, naming 7) is <see cref="DbStatus.Fenced"/>: nobody gave it that
        /// generation, and a lease for it could never be voided by a restart or by fencing the host. A server that never registered (a Stage 1 caller) is not checked. Hand-offs (<see cref="BeginTransfer"/>,
        /// <see cref="AcceptTransfer"/>) follow the same rule for the destination.
        /// </summary>
        DbResult<LeaseGrant> AcquireLease(string characterId, string accountId, HostRef host, long nowMs, long ttlMs);

        /// <summary>Extends the lease (every save does too). <see cref="DbStatus.Fenced"/> once someone else has the character.</summary>
        DbStatus RenewLease(LeaseToken token, long nowMs, long ttlMs);

        /// <summary>
        /// Commits <paramref name="set"/> if the token is the current lease and the stored version is <paramref name="expectedVersion"/>; returns the new version.
        /// <see cref="DbStatus.Fenced"/>, <see cref="DbStatus.Conflict"/>, <see cref="DbStatus.Frozen"/>, <see cref="DbStatus.TooLarge"/>, <see cref="DbStatus.PolicyViolation"/> otherwise (nothing is written).
        /// </summary>
        DbResult<long> Save(LeaseToken token, long expectedVersion, SaveSet set, long nowMs, long ttlMs);

        /// <summary>The last save and the end of the lease in one step (<paramref name="finalSet"/> may be null). Leaves a history row.</summary>
        DbStatus Release(LeaseToken token, long expectedVersion, SaveSet finalSet, long nowMs);

        /// <summary>
        /// Several characters in ONE transaction (a trade): every item is checked first and none is written unless all can be (at most <see cref="SectionPolicy.MaxSaveManyCharacters"/>).
        /// Returns the new version of each, in order; on failure <see cref="DbResult{T}.Index"/> names the item that failed. Leaves a history row for each.
        /// </summary>
        DbResult<List<long>> SaveMany(IReadOnlyList<SaveItem> items, long nowMs, long ttlMs);

        // ------------------------------------------------------------------ transfers
        /// <summary>
        /// The source commits the character's final state and hands it off: in one step the state is saved, the character is frozen (the source may no longer write) and a ticket for
        /// <paramref name="dest"/> is made. <c>dest.Generation</c> is the generation of the destination the ticket is for (0 = any, the Stage 1 behaviour: a restarted destination could
        /// then redeem it, so a hub always names it). <paramref name="protection"/> carries the hub's transfer id and the HASH of its secret (null: an unprotected hand-off between
        /// the realms of one process, with an id of the database's choosing; refused when the provider requires secrets). Leaves a history row.
        /// </summary>
        DbResult<TransferTicket> BeginTransfer(LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs, TransferProtection protection);

        /// <summary>
        /// The destination takes the character: authority passes to <paramref name="destHost"/> with a new epoch and the ticket is consumed, in one step. A protected ticket needs the
        /// matching <paramref name="presentedHash"/> (compared in constant time; an empty hash never matches), a prior redemption, and <c>destHost.Generation</c> equal to the generation the
        /// ticket names. Repeating it (an unanswered call) returns the same grant while the destination still holds the character.
        /// <see cref="DbStatus.NotFound"/>: no such ticket; <see cref="DbStatus.Expired"/>; <see cref="DbStatus.Fenced"/>: the ticket is for another destination or generation, or the character was
        /// taken from the destination since; <see cref="DbStatus.Denied"/>: the secret does not match (or the ticket was not redeemed).
        /// </summary>
        DbResult<LeaseGrant> AcceptTransfer(string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs, string presentedHash);

        /// <summary>The source takes the character back (the destination never answered): a new epoch, the ticket void.</summary>
        DbResult<LeaseGrant> AbortTransfer(LeaseToken token, string transferId, long nowMs, long ttlMs);

        // ------------------------------------------------------------------ reads
        /// <summary>A copy of the character as committed (null when there is none or it was deleted). Takes no authority.</summary>
        CharacterRecord GetCharacter(string characterId);

        /// <summary>The same without the sections (lease, version, nonce, transfers): what a reconcile or a redeem needs, at a fraction of the cost.</summary>
        CharacterRecord GetCharacterHeader(string characterId);

        // ------------------------------------------------------------------ audit
        /// <summary>
        /// Adds a line to the audit trail. The trail is for RARE state changes, not a per-attempt log: kind and detail are clipped, and lines beyond a per-second budget are dropped
        /// (counted, not stored). The authority-bearing kinds (lease.*, transfer.*, host.*, write.*, account.*, db.*... see <see cref="AuditKinds.IsReserved"/>) are written by the database itself: a call
        /// with such a kind stores nothing of its own but one <see cref="AuditKinds.AuditRefused"/> line (no server id of the caller's choosing), so a node cannot forge the trail. A node's own lines
        /// have a budget of their own, apart from the database's record of a refused write: a flood of the one cannot hide the other.
        /// </summary>
        void Audit(string kind, string characterId, string accountId, string serverId, string detail, long nowMs);
    }

    /// <summary>
    /// Accounts, characters, device tokens, bans and the housekeeping of what they leave behind. Used by the account service (login, registration, the character list) and by
    /// operators; never by a game server.
    /// </summary>
    public interface IAccountDatabase
    {
        // ------------------------------------------------------------------ accounts
        /// <summary><see cref="DbStatus.Exists"/> when the name is taken (names are compared without case).</summary>
        DbResult<AccountRecord> CreateAccount(string name, string passwordHash, long nowMs);

        AccountRecord FindAccountByName(string name);

        AccountRecord GetAccount(string accountId);

        /// <summary>
        /// Changes what is given (null / unset parts stay as they are). <c>banned: true</c> is a PERMANENT ban (see <see cref="BanAccount"/> for one that ends) and, like every ban, ends all
        /// live sessions and device tokens of the account; <c>banned: false</c> lifts it.
        /// </summary>
        DbStatus UpdateAccount(string accountId, string passwordHash, long? lastLoginMs, bool? banned, string banReason);

        /// <summary>
        /// Replaces the stored password hash ONLY while it is still <paramref name="expectedHash"/> (compare and set), so a re-hash made from the password of an earlier moment (an upgrade of the hash at a login, the operator's wrapping of
        /// every v1 hash with the pepper) can never overwrite a password that was changed in the meantime. <see cref="DbStatus.Conflict"/> when the stored hash is another one, <see cref="DbStatus.NotFound"/> for no such account.
        /// Does not touch the session generation.
        /// </summary>
        DbStatus ReplacePasswordHash(string accountId, string expectedHash, string newHash);

        /// <summary>
        /// A page of accounts in ascending id order, starting after <paramref name="afterAccountId"/> ("" or null = from the start), at most <paramref name="max"/> (1 to 1,000). An operator's step (wrapping every v1 hash with the
        /// pepper) pages through all of them; an empty page is the end. Copies, hashes included: never reachable from a client or a node.
        /// </summary>
        List<AccountRecord> ListAccounts(string afterAccountId, int max);

        // ------------------------------------------------------------------ bans and sessions
        /// <summary>
        /// Bans the account until <paramref name="untilMs"/> (0 = for good) with an id the player may be told (the evidence stays in <paramref name="reason"/>), bumps the account's
        /// <see cref="AccountRecord.SessionGen"/> and revokes its device tokens: every session and resume token made before is void. Audited.
        /// </summary>
        DbResult<BanInfo> BanAccount(string accountId, long untilMs, string reason, long nowMs, string operatorId, string banId = null);

        /// <summary>Lifts a ban (a temporary ban lifts itself when it runs out). Audited.</summary>
        DbStatus UnbanAccount(string accountId, long nowMs, string operatorId);

        /// <summary>Voids every live session and device token of the account (a password change, "log out everywhere"): returns the new <see cref="AccountRecord.SessionGen"/>.</summary>
        DbResult<long> BumpSessionGen(string accountId, long nowMs, string reason);

        // ------------------------------------------------------------------ device (resume) tokens
        /// <summary>
        /// Remembers a device token by the SHA-256 of the token (64 lower-case hex digits; the token itself is never stored). At most <see cref="StoragePolicy.MaxDevicesPerAccount"/> per
        /// account: the least recently used one goes when another comes. <see cref="DbStatus.Banned"/> while the account is banned.
        /// </summary>
        DbResult<DeviceTokenInfo> IssueDeviceToken(string accountId, string tokenHash, long nowMs, long ttlMs, string source);

        /// <summary>
        /// Presents a token: if it is known, not expired, made under the account's current session generation and the account is not banned, its expiry slides to now + ttl and, when
        /// <paramref name="newTokenHash"/> is given, the token is ROTATED (the old one stops working at once; presenting it again beyond <paramref name="replayGraceMs"/> revokes the device and
        /// reports <see cref="DeviceTokenUse.Replayed"/>). Status <see cref="DbStatus.NotFound"/> for an unknown, expired or revoked token.
        /// </summary>
        DeviceTokenUse UseDeviceToken(string tokenHash, long nowMs, long ttlMs, string newTokenHash, long replayGraceMs);

        DbStatus RevokeDeviceToken(string tokenHash);

        /// <summary>
        /// Revokes every device token of the account; returns how many rows were removed. A token that has expired but that the provider's hourly sweep has not removed yet is still a row and counts (the sweep runs when a token
        /// is issued, once an hour per provider process): the count is informational, <see cref="ListDeviceTokens"/> is the list of tokens that are live.
        /// </summary>
        int RevokeAllDeviceTokens(string accountId);

        List<DeviceTokenInfo> ListDeviceTokens(string accountId, long nowMs);

        // ------------------------------------------------------------------ characters
        /// <summary>
        /// A new character for an account, with its first sections. <see cref="DbStatus.Exists"/>: the name (or one that looks the same, see <see cref="NameKeys"/>) is taken;
        /// <see cref="DbStatus.LimitReached"/>: the account has <paramref name="maxPerAccount"/> already (0 = no limit).
        /// </summary>
        DbResult<CharacterRecord> CreateCharacter(string accountId, string name, IDictionary<string, string> sections, int maxPerAccount, long nowMs);

        /// <summary>The account's characters that are not deleted, the most recently played first.</summary>
        List<CharacterSummary> ListCharacters(string accountId, long nowMs);

        /// <summary>Deletes a character (soft). <see cref="DbStatus.Held"/> while somebody plays it.</summary>
        DbStatus DeleteCharacter(string accountId, string characterId, long nowMs);

        CharacterRecord FindCharacterByName(string name);

        // ------------------------------------------------------------------ housekeeping (batched: call again while <see cref="BatchResult.More"/>)
        /// <summary>Removes characters deleted more than <paramref name="olderThanMs"/> ago for good (their sections and history too). At most <paramref name="maxBatch"/> per call.</summary>
        BatchResult PurgeDeletedCharacters(long olderThanMs, long nowMs, int maxBatch);

        /// <summary>Removes accounts created more than <paramref name="olderThanMs"/> ago that never took a character into the world (and the characters they made but never played).</summary>
        BatchResult PurgeNeverEnteredAccounts(long olderThanMs, long nowMs, int maxBatch);

        /// <summary>Removes audit lines older than <paramref name="olderThanMs"/>.</summary>
        BatchResult PruneAudit(long olderThanMs, long nowMs, int maxBatch);

        // ------------------------------------------------------------------ the database's own facts
        /// <summary>The random id made when the database was created (changed by an operator after a restore).</summary>
        string GetDbInstanceId();

        /// <summary>The pepper check (null until one is set).</summary>
        PepperCheck GetPepperCheck();

        /// <summary>Sets the pepper check. A different value already there is <see cref="DbStatus.Exists"/> unless <paramref name="allowReplace"/>.</summary>
        DbResult<PepperCheck> SetPepperCheck(PepperCheck value, bool allowReplace, long nowMs);

        /// <summary>The weakest password scheme still accepted (0 when none was ever set).</summary>
        int GetMinScheme();

        /// <summary>Raises the minimum scheme (never lowers it); returns the value now stored.</summary>
        int RaiseMinScheme(int scheme, long nowMs);
    }

    /// <summary>
    /// Everything a single process needs: the node's calls, the account calls, registering itself as a host, and reading the audit trail. The providers and the test doubles
    /// implement this; <c>SessionManager</c> (single-process mode) registers itself through <see cref="RegisterHost"/>.
    /// </summary>
    public interface ICharacterDatabase : INodeDatabase, IAccountDatabase
    {
        // ------------------------------------------------------------------ hosts
        /// <summary>
        /// A server process starts: returns its new generation (1 for a new server id, then one more per start). Leases held by earlier generations of <paramref name="serverId"/> are void
        /// from now on. (In a cluster the hub assigns generations inside node authentication: <see cref="IHubDatabase.RegisterIncarnation"/>.)
        /// </summary>
        long RegisterHost(string serverId, long nowMs);

        /// <summary>The newest entries first (<paramref name="characterId"/> null = any character).</summary>
        List<AuditEntry> ReadAudit(int max, string characterId);
    }

    /// <summary>
    /// What only the HUB and the operator tools may do: assign generations to node incarnations, redeem hand-off tickets, restore a character from its history, claim the database,
    /// keep the cluster's tables. Implemented by the providers and the pooled database; never handed to a node.
    /// </summary>
    public interface IHubDatabase : ICharacterDatabase
    {
        /// <summary>The schema version of the database (<see cref="SchemaVersions.Current"/> for a database this build opened).</summary>
        int GetSchemaVersion();

        // ------------------------------------------------------------------ the database's own facts
        /// <summary>
        /// Gives the database a new random instance id (after a restore from a backup): processes that remember the old one are refused. It is also the step that keeps a restore from reviving what was revoked after the backup:
        /// every resume token is deleted and every account's session generation goes up (a password change or a ban that the backup predates is not undone by it: the operator re-applies those). Audited; returns the new id.
        /// </summary>
        string ChangeDbInstanceId(string operatorId, long nowMs);

        /// <summary>The hub's clock high-water mark (0 when none).</summary>
        long GetLastSeenMs();

        /// <summary>Raises the high-water mark to <paramref name="nowMs"/> (never lowers it); returns the value stored before.</summary>
        long TouchLastSeen(long nowMs);

        long GetHubEpoch();

        /// <summary>
        /// A hub claims the database: the epoch goes up by one and THIS instance is bound to it. From then on every call of this instance that GRANTS authority (a lease, a hand-off's accept
        /// or abort, a redemption, a host's generation) is refused with <see cref="DbStatus.Denied"/> once another hub has claimed a later epoch: two hubs on one database cannot both grant.
        /// </summary>
        long ClaimHubEpoch(long nowMs);

        /// <summary>Binds THIS instance to an epoch another instance of the same hub claimed (the connections of a pool): it is refused like the claimer once a later epoch exists.</summary>
        void BindHubEpoch(long epoch);

        // ------------------------------------------------------------------ hosts
        /// <summary>
        /// A node authenticates: <paramref name="claimedGeneration"/> 0 (a new process) = generation + 1, the incarnation is stored and the previous incarnation's leases are void;
        /// the SAME incarnation claiming the stored generation = resumed (a link flap or a hub restart: nothing changes); anything else (an older generation, another incarnation) is
        /// <see cref="DbStatus.Fenced"/>: the caller must refuse the node and tell it to exit.
        /// </summary>
        DbResult<HostRegistration> RegisterIncarnation(string serverId, string incarnationId, long claimedGeneration, long nowMs);

        /// <summary>An operator fences a host: its generation goes up and its incarnation is forgotten, so everything it holds is void and it can no longer resume. Returns the new generation.</summary>
        long FenceHost(string serverId, long nowMs, string operatorId);

        /// <summary>What the database knows about a server (null when it never registered).</summary>
        HostInfo GetHost(string serverId);

        // ------------------------------------------------------------------ the redirect saga
        /// <summary>
        /// The client presents the hand-off secret (as <paramref name="presentedHash"/>, computed by the hub) on a secure channel: ONE transaction checks the ticket exists, has not run out, is for
        /// this node (<paramref name="node"/>: server id and generation), that the hash matches (constant time, an empty hash never matches) and moves Begun/Delivered to Redeemed, recording the
        /// channel. Presented again on the SAME channel it is idempotent (<see cref="RedeemGrant.Replay"/>); on ANOTHER channel it is <see cref="DbStatus.Denied"/> and audited as
        /// <c>redirect.replay</c>, the first redemption undisturbed.
        /// </summary>
        DbResult<RedeemGrant> RedeemTransfer(string transferId, string presentedHash, HostRef node, string channelBinding, long nowMs, string nodeIncarnation = "", long connSeq = 0);

        /// <summary>The hub gave the ticket to the client (Begun -> Delivered). Idempotent; a later state is left alone.</summary>
        DbStatus MarkTransferDelivered(string transferId, long nowMs);

        /// <summary>The transfer with this id: the pending one, or the last one of its character that ended (null when none, and once a newer transfer of that character began, for the older id).</summary>
        TransferInfo GetTransfer(string transferId);

        // ------------------------------------------------------------------ history
        /// <summary>The character's history rows, newest first (without sections).</summary>
        List<HistoryEntry> ListHistory(string characterId, int max);

        /// <summary>One history row with its sections (null when there is none or it cannot be read).</summary>
        HistorySnapshot GetHistory(string characterId, long version);

        /// <summary>
        /// An operator puts the character back to how it was at <paramref name="version"/>: only when nobody holds it (no live lease), as a NEW version (history is never rewritten), with the
        /// old lease void so a zombie holder cannot write over it. Audited with the operator's name.
        /// </summary>
        DbResult<long> RestoreFromHistory(string characterId, long version, string operatorId, long nowMs);

        /// <summary>Drops history older than <paramref name="olderThanMs"/>, keeping the newest <paramref name="keepNewestPerCharacter"/> rows of every character.</summary>
        BatchResult PruneHistory(long olderThanMs, long nowMs, int maxBatch, int keepNewestPerCharacter);

        /// <summary>The daily snapshot hook: writes a history row for characters that changed since their last row and have none newer than <paramref name="minAgeMs"/>.</summary>
        BatchResult SnapshotHistory(long nowMs, long minAgeMs, int maxBatch);

        // ------------------------------------------------------------------ cluster tables
        DbStatus PutNode(NodeRecord node, long nowMs);
        NodeRecord GetNode(string nodeId);
        List<NodeRecord> ListNodes();
        /// <summary>Marks a node revoked (or not).</summary>
        DbStatus SetNodeRevoked(string nodeId, bool revoked, long nowMs);

        DbStatus PutRun(RunRecord run, long nowMs);
        RunRecord GetRun(string runId);
        /// <summary>Runs in <paramref name="state"/> (null = any), oldest first.</summary>
        List<RunRecord> ListRuns(RunState? state);
        DbStatus DeleteRun(string runId);
        /// <summary>Removes closed runs whose expiry is older than <paramref name="olderThanMs"/>.</summary>
        BatchResult PruneRuns(long olderThanMs, long nowMs, int maxBatch);

        // ------------------------------------------------------------------ integrity
        /// <summary>
        /// Checks the invariants of the data (one authority per character, no orphan sections, lease and transfer consistency, unique name keys, history versions) and counts what is there.
        /// Read-only.
        /// </summary>
        IntegrityReport CheckIntegrity();
    }

    /// <summary>The calls that kept their Stage 1 shape (a hand-off without a secret): so existing callers and tests compile unchanged.</summary>
    public static class NodeDatabaseExtensions
    {
        /// <summary>An unprotected hand-off (one process between its own realms): the database chooses the transfer id.</summary>
        public static DbResult<TransferTicket> BeginTransfer(this INodeDatabase db, LeaseToken token, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs, long ticketTtlMs)
            => db.BeginTransfer(token, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, null);

        /// <summary>Accepting an unprotected hand-off.</summary>
        public static DbResult<LeaseGrant> AcceptTransfer(this INodeDatabase db, string characterId, string transferId, HostRef destHost, long nowMs, long ttlMs)
            => db.AcceptTransfer(characterId, transferId, destHost, nowMs, ttlMs, "");
    }
}
