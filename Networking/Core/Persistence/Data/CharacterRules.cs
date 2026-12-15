using System;
using System.Collections.Generic;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>The current generation of a server id (0 when it never registered).</summary>
    public delegate long GenerationLookup(string serverId);

    /// <summary>What the rules need to know besides the record itself: the generations of the servers, the policy on what a save may carry, and (lazily) how big the sections already stored are.</summary>
    public sealed class WriteContext
    {
        public GenerationLookup Generations;
        public SectionPolicy Policy;
        /// <summary>
        /// Section name -> bytes stored now, asked for AT MOST ONCE and only after the authority checks passed (it costs a read in a real database). Null = do not check the per-character cap.
        /// </summary>
        public Func<IDictionary<string, long>> ExistingBytes;
        /// <summary>A hand-off needs the hub's secret hash (see <see cref="StoragePolicy.RequireTransferSecret"/>).</summary>
        public bool RequireTransferSecret;

        private IDictionary<string, long> existingCache;
        private bool existingRead;

        /// <summary>The stored section sizes (null when the context has no way to ask), read at most once per context.</summary>
        public IDictionary<string, long> Existing()
        {
            if (!existingRead)
            {
                existingRead = true;
                existingCache = ExistingBytes != null ? ExistingBytes() : null;
            }
            return existingCache;
        }

        public WriteContext() { }

        public WriteContext(GenerationLookup generations, SectionPolicy policy = null, Func<IDictionary<string, long>> existingBytes = null, bool requireTransferSecret = false)
        {
            Generations = generations;
            Policy = policy;
            ExistingBytes = existingBytes;
            RequireTransferSecret = requireTransferSecret;
        }
    }

    /// <summary>
    /// The authority rules of the character database, written ONCE and used by every provider: who may take a character, who may
    /// write it, how a hand-off passes it on. They look only at a character's header (lease, epoch, version, transfer) and change
    /// the record they are given only when they return <see cref="DbStatus.Ok"/> (a failed call leaves it as it was), so a provider
    /// can run them on a working copy inside its transaction and then store the copy.
    /// </summary>
    public static class CharacterRules
    {
        /// <summary>Most sections one save may carry (see <see cref="SectionPolicy.DefaultMaxSectionsPerSave"/>; Stage 1 allowed 64).</summary>
        public const int MaxSectionsPerSave = SectionPolicy.DefaultMaxSectionsPerSave;
        /// <summary>Longest section text, counted in characters as a cheap first check; the real cap is <see cref="SectionPolicy.MaxSectionBytes"/> in UTF-8 bytes (Stage 1 allowed 2,000,000 characters).</summary>
        public const int MaxSectionChars = SectionPolicy.DefaultMaxSectionBytes;
        /// <summary>Longest section name.</summary>
        public const int MaxSectionNameChars = 64;

        private static readonly SectionPolicy DefaultPolicy = SectionPolicy.CreateDefault();

        private static WriteContext Plain(GenerationLookup generationOf) => new WriteContext(generationOf, DefaultPolicy);

        private static SectionPolicy PolicyOf(WriteContext ctx) => ctx != null && ctx.Policy != null ? ctx.Policy : DefaultPolicy;

        private static GenerationLookup GensOf(WriteContext ctx) => ctx != null ? ctx.Generations : null;

        // ------------------------------------------------------------------ leases
        /// <summary>The lease belongs to an earlier incarnation of its server (the server restarted since): it is void.</summary>
        public static bool IsGenerationVoid(HostRef host, GenerationLookup generationOf)
        {
            return host == null || host.Generation < (generationOf != null ? generationOf(host.ServerId) : 0L);
        }

        /// <summary>
        /// The host names a generation of its server that the registry has not reached: nobody gave the server that generation. Believing it would make a holder the registry's void rule
        /// (<c>host.Generation &lt; registered</c>) never applies to, so a fenced or restarted server could keep writing. A server that never registered (registry 0: a Stage 1 caller) is not checked.
        /// </summary>
        public static bool IsGenerationAhead(HostRef host, GenerationLookup generationOf)
        {
            if (host == null || generationOf == null)
                return false;
            long registered = generationOf(host.ServerId);
            return registered > 0 && host.Generation > registered;
        }

        private static string AheadMessage(HostRef host, GenerationLookup generationOf)
            => "generation " + host.Generation + " of " + host.ServerId + " was never given (the registry is at " + generationOf(host.ServerId) + ")";

        /// <summary>Somebody holds the character now: a lease that has not run out and whose server has not restarted.</summary>
        public static bool IsLeaseLive(CharacterRecord c, long nowMs, GenerationLookup generationOf)
        {
            LeaseInfo l = c != null ? c.Lease : null;
            if (l == null || l.State == LeaseState.None)
                return false;
            return l.ExpiresMs > nowMs && !IsGenerationVoid(l.Host, generationOf);
        }

        /// <summary>The pending hand-off ended without the destination taking it: remember how (so a late redeem is recognised and refused), forget it as pending.</summary>
        private static void EndTransfer(CharacterRecord c, TransferState how)
        {
            if (c.Transfer != null)
            {
                TransferInfo done = c.Transfer.Clone();
                done.State = how;
                c.LastTransfer = done;
            }
            c.Transfer = null;
        }

        /// <summary>Gives <paramref name="host"/> the character (see <see cref="INodeDatabase.AcquireLease"/>).</summary>
        public static DbStatus Acquire(CharacterRecord c, string accountId, HostRef host, long nowMs, long ttlMs, GenerationLookup generationOf,
                                       bool accountBanned, out string voided, out string message)
        {
            voided = null;
            message = "";
            if (c == null || c.IsDeleted || string.IsNullOrEmpty(accountId) || c.AccountId != accountId)
                return DbStatus.NotFound;
            if (host == null || string.IsNullOrEmpty(host.ServerId) || string.IsNullOrEmpty(host.Realm) || ttlMs <= 0)
            {
                message = "a host needs a server id and a realm, and a lease needs a time to live";
                return DbStatus.Invalid;
            }
            if (IsGenerationAhead(host, generationOf))
            {
                message = AheadMessage(host, generationOf);
                return DbStatus.Fenced;
            }
            if (accountBanned)
                return DbStatus.Banned;
            if (c.Lease != null && c.Lease.State != LeaseState.None)
            {
                if (IsLeaseLive(c, nowMs, generationOf))
                {
                    message = "held by " + c.Lease.Host;
                    return c.Lease.State == LeaseState.InTransit ? DbStatus.InTransit : DbStatus.Held;
                }
                voided = c.Lease + (c.Transfer != null ? " (transfer " + c.Transfer.Id + " void)" : "");
            }
            c.Epoch++;
            c.Lease = new LeaseInfo { Host = host.Clone(), Epoch = c.Epoch, State = LeaseState.Active, ExpiresMs = nowMs + ttlMs };
            EndTransfer(c, TransferState.Aborted);
            c.LastPlayedMs = nowMs;
            return DbStatus.Ok;
        }

        /// <summary>May the holder of <paramref name="t"/> write the character, expecting <paramref name="expectedVersion"/>?</summary>
        public static DbStatus CheckWrite(CharacterRecord c, LeaseToken t, long expectedVersion, GenerationLookup generationOf, out string message)
        {
            message = "";
            if (c == null || c.IsDeleted)
                return DbStatus.NotFound;
            if (t == null || t.Host == null)
            {
                message = "no lease token";
                return DbStatus.Invalid;
            }
            LeaseInfo l = c.Lease;
            if (l == null || l.State == LeaseState.None)
            {
                message = "nobody holds the character";
                return DbStatus.Fenced;
            }
            if (l.Epoch != t.Epoch || !l.Host.Same(t.Host))
            {
                message = $"the character is held as {l}, the token is {t}";
                return DbStatus.Fenced;
            }
            if (IsGenerationVoid(t.Host, generationOf))
            {
                message = "the server restarted since the lease was granted";
                return DbStatus.Fenced;
            }
            if (l.State == LeaseState.InTransit)
            {
                message = "the character was handed off";
                return DbStatus.Frozen;
            }
            if (c.Version != expectedVersion)
            {
                message = $"stored version {c.Version}, write expected {expectedVersion}";
                return DbStatus.Conflict;
            }
            return DbStatus.Ok;
        }

        /// <summary>Extends the holder's lease.</summary>
        public static DbStatus Renew(CharacterRecord c, LeaseToken t, long nowMs, long ttlMs, GenerationLookup generationOf, out string message)
        {
            DbStatus s = CheckHolder(c, t, generationOf, out message);
            if (s != DbStatus.Ok)
                return s;
            if (c.Lease.State == LeaseState.InTransit)
            {
                message = "the character was handed off";
                return DbStatus.Frozen;
            }
            c.Lease.ExpiresMs = Math.Max(c.Lease.ExpiresMs, nowMs + Math.Max(0, ttlMs));
            return DbStatus.Ok;
        }

        private static DbStatus CheckHolder(CharacterRecord c, LeaseToken t, GenerationLookup generationOf, out string message)
        {
            message = "";
            if (c == null || c.IsDeleted)
                return DbStatus.NotFound;
            if (t == null || t.Host == null)
            {
                message = "no lease token";
                return DbStatus.Invalid;
            }
            LeaseInfo l = c.Lease;
            if (l == null || l.State == LeaseState.None)
            {
                message = "nobody holds the character";
                return DbStatus.Fenced;
            }
            if (l.Epoch != t.Epoch || !l.Host.Same(t.Host) || IsGenerationVoid(t.Host, generationOf))
            {
                message = $"the character is held as {l}, the token is {t}";
                return DbStatus.Fenced;
            }
            return DbStatus.Ok;
        }

        // ------------------------------------------------------------------ saving
        /// <summary>Checks a save against the DEFAULT <see cref="SectionPolicy"/>: the sections' names and sizes.</summary>
        public static DbStatus ValidateSet(SaveSet set, out string message) => ValidateSet(set, DefaultPolicy, out message);

        /// <summary>Checks a save against <paramref name="policy"/>: names (<see cref="DbStatus.Invalid"/>), the allow-list (<see cref="DbStatus.PolicyViolation"/>), sizes and counts (<see cref="DbStatus.TooLarge"/>).</summary>
        public static DbStatus ValidateSet(SaveSet set, SectionPolicy policy, out string message)
        {
            return (policy ?? DefaultPolicy).CheckSet(set, out message);
        }

        public static bool IsValidSectionName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length > MaxSectionNameChars)
                return false;
            foreach (char ch in name)
                if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '.' || ch == '-'))
                    return false;
            return true;
        }

        /// <summary>The change of content: the version, the nonce, the time. (The sections themselves are the provider's.)</summary>
        public static void Commit(CharacterRecord c, SaveSet set, long nowMs, long ttlMs)
        {
            c.Version++;
            c.LastNonce = set != null && set.Nonce != null ? set.Nonce : "";
            c.LastPlayedMs = nowMs;
            if (c.Lease != null && c.Lease.State == LeaseState.Active && ttlMs > 0)
                c.Lease.ExpiresMs = Math.Max(c.Lease.ExpiresMs, nowMs + ttlMs);
        }

        /// <summary>Writes the sections of <paramref name="set"/> into <paramref name="c"/> (at <c>c.Version</c>, so call after <see cref="Commit"/>).</summary>
        public static void ApplySections(CharacterRecord c, SaveSet set)
        {
            if (set == null)
                return;
            foreach (KeyValuePair<string, string> kv in set.Sections)
            {
                if (kv.Value == null)
                    c.Sections.Remove(kv.Key);
                else
                    c.Sections[kv.Key] = new SectionData { Name = kv.Key, Data = kv.Value, Version = c.Version };
            }
        }

        /// <summary>Saves (checks, then commits the header). <paramref name="c"/> must have its sections applied by the caller afterwards.</summary>
        public static DbStatus Save(CharacterRecord c, LeaseToken t, long expectedVersion, SaveSet set, long nowMs, long ttlMs,
                                    GenerationLookup generationOf, out string message)
            => Save(c, t, expectedVersion, set, nowMs, ttlMs, Plain(generationOf), out message);

        public static DbStatus Save(CharacterRecord c, LeaseToken t, long expectedVersion, SaveSet set, long nowMs, long ttlMs,
                                    WriteContext ctx, out string message)
        {
            DbStatus s = CheckShape(set, ctx, out message, out bool oversize);
            if (s != DbStatus.Ok)
                return s;
            string shape = message;
            s = CheckWrite(c, t, expectedVersion, GensOf(ctx), out message);
            if (s != DbStatus.Ok)
                return s;
            s = CheckOversizeAgainstStored(set, ctx, oversize, shape, out message);
            if (s != DbStatus.Ok)
                return s;
            s = CheckCharacterTotal(set, ctx, out message);
            if (s != DbStatus.Ok)
                return s;
            Commit(c, set, nowMs, ttlMs);
            return DbStatus.Ok;
        }

        /// <summary>The per-character cap, checked once the caller is known to be the holder (it may cost a read).</summary>
        private static DbStatus CheckCharacterTotal(SaveSet set, WriteContext ctx, out string message)
        {
            message = "";
            if (ctx == null || ctx.ExistingBytes == null || set == null || set.Sections.Count == 0)
                return DbStatus.Ok;
            return PolicyOf(ctx).CheckCharacterTotal(set, ctx.Existing(), out message);
        }

        /// <summary>
        /// The shape of a save, before anybody's authority is looked at: names, the allow-list, text, counts. A section or a save over its size cap is NOT refused yet (<paramref name="oversize"/>):
        /// it may be a Stage 1 character being made no bigger, which only the holder may be judged on, against what is stored (<see cref="CheckOversizeAgainstStored"/>).
        /// </summary>
        private static DbStatus CheckShape(SaveSet set, WriteContext ctx, out string message, out bool oversize)
            => PolicyOf(ctx).CheckSet(set, out message, out oversize);

        /// <summary>The second half of the size check, once the caller is known to be the holder: only for a save that was over a cap.</summary>
        private static DbStatus CheckOversizeAgainstStored(SaveSet set, WriteContext ctx, bool oversize, string shapeMessage, out string message)
        {
            message = shapeMessage;
            if (!oversize)
                return DbStatus.Ok;
            if (ctx == null || ctx.ExistingBytes == null)
                return DbStatus.TooLarge;
            DbStatus s = PolicyOf(ctx).CheckOversize(set, ctx.Existing(), out string m);
            if (s != DbStatus.Ok)
                message = m;
            return s;
        }

        /// <summary>A last save (when <paramref name="finalSet"/> is not null) and the end of the lease.</summary>
        public static DbStatus Release(CharacterRecord c, LeaseToken t, long expectedVersion, SaveSet finalSet, long nowMs,
                                       GenerationLookup generationOf, out string message)
            => Release(c, t, expectedVersion, finalSet, nowMs, Plain(generationOf), out message);

        public static DbStatus Release(CharacterRecord c, LeaseToken t, long expectedVersion, SaveSet finalSet, long nowMs,
                                       WriteContext ctx, out string message)
        {
            DbStatus s = CheckShape(finalSet, ctx, out message, out bool oversize);
            if (s != DbStatus.Ok)
                return s;
            string shape = message;
            s = CheckWrite(c, t, expectedVersion, GensOf(ctx), out message);
            if (s != DbStatus.Ok)
                return s;
            s = CheckOversizeAgainstStored(finalSet, ctx, oversize, shape, out message);
            if (s != DbStatus.Ok)
                return s;
            s = CheckCharacterTotal(finalSet, ctx, out message);
            if (s != DbStatus.Ok)
                return s;
            if (finalSet != null)
                Commit(c, finalSet, nowMs, 0);
            c.LastPlayedMs = nowMs;
            c.Lease = null;
            EndTransfer(c, TransferState.Aborted);
            return DbStatus.Ok;
        }

        // ------------------------------------------------------------------ transfers
        /// <summary>The source's hand-off: the final state is committed and the character frozen, with a ticket for the destination (no secret: one process between its own realms).</summary>
        public static DbStatus BeginTransfer(CharacterRecord c, LeaseToken t, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs,
                                             long ticketTtlMs, GenerationLookup generationOf, string transferId, out string message)
            => BeginTransfer(c, t, expectedVersion, finalSet, dest, nowMs, ticketTtlMs, Plain(generationOf), transferId, "", out message);

        /// <summary>
        /// The source's hand-off with the hub's secret: <paramref name="secretHash"/> ("" = none) is stored with the ticket, <c>dest.Generation</c> becomes the generation the ticket is for.
        /// </summary>
        public static DbStatus BeginTransfer(CharacterRecord c, LeaseToken t, long expectedVersion, SaveSet finalSet, HostRef dest, long nowMs,
                                             long ticketTtlMs, WriteContext ctx, string transferId, string secretHash, out string message)
        {
            DbStatus s = CheckShape(finalSet, ctx, out message, out bool oversize);
            if (s != DbStatus.Ok)
                return s;
            string shape = message;
            if (dest == null || string.IsNullOrEmpty(dest.ServerId) || string.IsNullOrEmpty(dest.Realm) || ticketTtlMs <= 0 || string.IsNullOrEmpty(transferId) || dest.Generation < 0)
            {
                message = "a transfer needs a destination server and realm, a time to live and an id";
                return DbStatus.Invalid;
            }
            secretHash = secretHash ?? "";
            if (secretHash.Length > 0 && !RedirectSecret.IsWellFormed(secretHash))
            {
                message = "the secret hash is not 64 lower-case hex digits";
                return DbStatus.Invalid;
            }
            if (secretHash.Length == 0 && ctx != null && ctx.RequireTransferSecret)
            {
                message = "this database only hands off with the hub's secret";
                return DbStatus.Invalid;
            }
            if (IsGenerationAhead(dest, GensOf(ctx)))
            {
                message = AheadMessage(dest, GensOf(ctx));
                return DbStatus.Fenced;
            }
            s = CheckWrite(c, t, expectedVersion, GensOf(ctx), out message);
            if (s != DbStatus.Ok)
                return s;
            s = CheckOversizeAgainstStored(finalSet, ctx, oversize, shape, out message);
            if (s != DbStatus.Ok)
                return s;
            s = CheckCharacterTotal(finalSet, ctx, out message);
            if (s != DbStatus.Ok)
                return s;
            Commit(c, finalSet, nowMs, 0);
            c.Lease.State = LeaseState.InTransit;
            c.Lease.ExpiresMs = nowMs + ticketTtlMs;
            c.LastTransfer = null;   // one hand-off at a time is remembered, in every provider: the pending one, or the last that ended while no newer one began
            c.Transfer = new TransferInfo
            {
                Id = transferId, From = c.Lease.Host.Clone(), ToServer = dest.ServerId, ToRealm = dest.Realm,
                CreatedMs = nowMs, ExpiresMs = nowMs + ticketTtlMs, Version = c.Version, ToGeneration = dest.Generation,
                SecretHash = secretHash, State = TransferState.Begun,
            };
            return DbStatus.Ok;
        }

        /// <summary>
        /// The destination takes the character. <paramref name="replay"/>: the same destination had taken it through this very transfer
        /// already (an answer got lost) - nothing changed, the current lease is the grant.
        /// </summary>
        public static DbStatus AcceptTransfer(CharacterRecord c, string transferId, HostRef dest, long nowMs, long ttlMs, out bool replay, out string message)
            => AcceptTransfer(c, transferId, dest, nowMs, ttlMs, "", false, out replay, out message);

        /// <summary>
        /// The destination takes the character, showing <paramref name="presentedHash"/>. A protected ticket (one made with a secret hash) needs the same hash (constant time; an empty hash never
        /// matches), a redemption (<see cref="Redeem"/>) and the generation it names; with <paramref name="requireSecret"/> an unprotected ticket is refused too.
        /// </summary>
        public static DbStatus AcceptTransfer(CharacterRecord c, string transferId, HostRef dest, long nowMs, long ttlMs, string presentedHash, bool requireSecret,
                                              out bool replay, out string message)
            => AcceptTransfer(c, transferId, dest, nowMs, ttlMs, presentedHash, requireSecret, null, out replay, out message);

        /// <summary>As above; with <paramref name="generationOf"/> a destination that names a generation its server never reached is refused (<see cref="DbStatus.Fenced"/>).</summary>
        public static DbStatus AcceptTransfer(CharacterRecord c, string transferId, HostRef dest, long nowMs, long ttlMs, string presentedHash, bool requireSecret,
                                              GenerationLookup generationOf, out bool replay, out string message)
        {
            replay = false;
            message = "";
            if (c == null || c.IsDeleted)
                return DbStatus.NotFound;
            if (dest == null || string.IsNullOrEmpty(dest.ServerId) || string.IsNullOrEmpty(dest.Realm) || string.IsNullOrEmpty(transferId) || ttlMs <= 0)
            {
                message = "a destination needs a server id and a realm, and the transfer's id";
                return DbStatus.Invalid;
            }
            if (IsGenerationAhead(dest, generationOf))
            {
                message = AheadMessage(dest, generationOf);
                return DbStatus.Fenced;
            }
            TransferInfo last = c.LastTransfer != null && c.LastTransfer.Id == transferId && c.LastTransfer.State == TransferState.Accepted ? c.LastTransfer : null;
            if (c.Transfer == null && (last != null || (c.LastTransfer == null && c.LastTransferId == transferId)))
            {
                if (last != null && last.IsProtected && !RedirectSecret.Verify(last.SecretHash, presentedHash))
                {
                    message = "the secret does not match";
                    return DbStatus.Denied;
                }
                if (c.Lease != null && c.Lease.State == LeaseState.Active && c.Lease.Host.Same(dest))
                {
                    replay = true;
                    return DbStatus.Ok;
                }
                message = "the transfer was completed and the character has been taken since";
                return DbStatus.Fenced;
            }
            if (c.Transfer == null || c.Transfer.Id != transferId || c.Lease == null || c.Lease.State != LeaseState.InTransit)
            {
                message = "no such transfer is pending";
                return DbStatus.NotFound;
            }
            TransferInfo t = c.Transfer;
            if (t.ToServer != dest.ServerId || t.ToRealm != dest.Realm)
            {
                message = $"the ticket is for {t.ToServer}/{t.ToRealm}";
                return DbStatus.Fenced;
            }
            if (t.ToGeneration != 0 && dest.Generation != t.ToGeneration)
            {
                message = $"the ticket is for generation {t.ToGeneration} of {t.ToServer}, not {dest.Generation}";
                return DbStatus.Fenced;
            }
            if (!t.IsProtected && requireSecret)
            {
                message = "this database only accepts hand-offs made with the hub's secret";
                return DbStatus.Denied;
            }
            if (t.IsProtected)
            {
                if (!RedirectSecret.Verify(t.SecretHash, presentedHash))
                {
                    message = "the secret does not match";
                    return DbStatus.Denied;
                }
                if (t.State != TransferState.Redeemed)
                {
                    message = "the ticket was not redeemed";
                    return DbStatus.Denied;
                }
            }
            if (nowMs > t.ExpiresMs)
            {
                message = "the ticket ran out";
                return DbStatus.Expired;
            }
            c.Epoch++;
            c.Lease = new LeaseInfo { Host = dest.Clone(), Epoch = c.Epoch, State = LeaseState.Active, ExpiresMs = nowMs + ttlMs };
            c.LastTransferId = transferId;
            EndTransfer(c, TransferState.Accepted);
            c.LastPlayedMs = nowMs;
            return DbStatus.Ok;
        }

        /// <summary>
        /// The client presents the hand-off secret on a secure channel. See <see cref="IHubDatabase.RedeemTransfer"/>. <paramref name="replay"/>: the same channel redeemed it before (nothing
        /// changed); <paramref name="refusedReplay"/>: a secret that is right was presented on ANOTHER channel (the caller audits it).
        /// </summary>
        public static DbStatus Redeem(CharacterRecord c, string transferId, string presentedHash, HostRef node, string channelBinding, string nodeIncarnation, long connSeq,
                                      long nowMs, out bool replay, out bool refusedReplay, out TransferInfo info, out string message)
        {
            replay = false;
            refusedReplay = false;
            info = null;
            message = "";
            if (c == null || c.IsDeleted)
                return DbStatus.NotFound;
            if (string.IsNullOrEmpty(transferId) || node == null || string.IsNullOrEmpty(node.ServerId) || string.IsNullOrEmpty(channelBinding))
            {
                message = "a redemption needs the transfer's id, the node and the channel";
                return DbStatus.Invalid;
            }
            TransferInfo t = c.Transfer != null && c.Transfer.Id == transferId ? c.Transfer : (c.LastTransfer != null && c.LastTransfer.Id == transferId ? c.LastTransfer : null);
            if (t == null)
            {
                message = "no such transfer";
                return DbStatus.NotFound;
            }
            if (!t.IsProtected || !RedirectSecret.Verify(t.SecretHash, presentedHash))
            {
                message = "refused";
                return DbStatus.Denied;
            }
            if (t.State == TransferState.Aborted)
            {
                message = "the hand-off was cancelled";
                return DbStatus.NotFound;
            }
            if (node.ServerId != t.ToServer || (t.ToGeneration != 0 && node.Generation != t.ToGeneration) || (!string.IsNullOrEmpty(node.Realm) && node.Realm != t.ToRealm))
            {
                message = $"the ticket is for {t.ToServer}#{t.ToGeneration}/{t.ToRealm}";
                return DbStatus.Fenced;
            }
            if (t.State == TransferState.Redeemed || t.State == TransferState.Accepted)
            {
                if (!ConstantTimeEquals(t.RedeemedBinding, channelBinding))
                {
                    refusedReplay = true;
                    message = "refused";
                    return DbStatus.Denied;
                }
                if (t.State == TransferState.Redeemed && nowMs > t.ExpiresMs)
                {
                    message = "the ticket ran out";
                    return DbStatus.Expired;
                }
                replay = true;
                info = t;
                return DbStatus.Ok;
            }
            if (nowMs > t.ExpiresMs)
            {
                message = "the ticket ran out";
                return DbStatus.Expired;
            }
            t.State = TransferState.Redeemed;
            t.RedeemedBinding = channelBinding;
            t.RedeemedNode = nodeIncarnation ?? "";
            t.RedeemedConn = connSeq;
            t.RedeemedMs = nowMs;
            info = t;
            return DbStatus.Ok;
        }

        /// <summary>The hub gave the ticket to the client: Begun -> Delivered (anything later is left alone).</summary>
        public static DbStatus MarkDelivered(CharacterRecord c, string transferId, out bool changed, out string message)
        {
            changed = false;
            message = "";
            if (c == null || c.IsDeleted || string.IsNullOrEmpty(transferId))
                return DbStatus.NotFound;
            if (c.Transfer == null || c.Transfer.Id != transferId)
            {
                message = "no such transfer is pending";
                return DbStatus.NotFound;
            }
            if (c.Transfer.State == TransferState.Begun)
            {
                c.Transfer.State = TransferState.Delivered;
                changed = true;
            }
            return DbStatus.Ok;
        }

        private static bool ConstantTimeEquals(string a, string b)
        {
            if (a == null || b == null)
                return false;
            int diff = a.Length ^ b.Length;
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
                diff |= a[i] ^ b[i];
            return diff == 0;
        }

        /// <summary>The source takes the character back: a new epoch (the old token is dead), the ticket void.</summary>
        public static DbStatus AbortTransfer(CharacterRecord c, LeaseToken t, string transferId, long nowMs, long ttlMs,
                                             GenerationLookup generationOf, out string message)
        {
            DbStatus s = CheckHolder(c, t, generationOf, out message);
            if (s != DbStatus.Ok)
                return s;
            if (c.Lease.State != LeaseState.InTransit || c.Transfer == null || c.Transfer.Id != transferId)
            {
                message = "no such transfer is pending";
                return DbStatus.NotFound;
            }
            c.Epoch++;
            c.Lease = new LeaseInfo { Host = t.Host.Clone(), Epoch = c.Epoch, State = LeaseState.Active, ExpiresMs = nowMs + Math.Max(1, ttlMs) };
            EndTransfer(c, TransferState.Aborted);
            return DbStatus.Ok;
        }

        // ------------------------------------------------------------------ deleting
        /// <summary>Soft delete: not while a live lease holds the character.</summary>
        public static DbStatus Delete(CharacterRecord c, string accountId, long nowMs, GenerationLookup generationOf, out string message)
        {
            message = "";
            if (c == null || c.IsDeleted || string.IsNullOrEmpty(accountId) || c.AccountId != accountId)
                return DbStatus.NotFound;
            if (IsLeaseLive(c, nowMs, generationOf))
            {
                message = "somebody is playing the character";
                return DbStatus.Held;
            }
            c.DeletedMs = Math.Max(1, nowMs);
            c.Lease = null;
            EndTransfer(c, TransferState.Aborted);
            return DbStatus.Ok;
        }

        // ------------------------------------------------------------------ restoring from history
        /// <summary>
        /// May an operator put the character back to an earlier state? Only when nobody holds it (no live lease and no live hand-off ticket): <see cref="DbStatus.Held"/> / <see cref="DbStatus.InTransit"/> otherwise.
        /// </summary>
        public static DbStatus CheckRestore(CharacterRecord c, long nowMs, GenerationLookup generationOf, out string message)
        {
            message = "";
            if (c == null || c.IsDeleted)
                return DbStatus.NotFound;
            if (IsLeaseLive(c, nowMs, generationOf))
            {
                message = "held by " + c.Lease.Host;
                return c.Lease.State == LeaseState.InTransit ? DbStatus.InTransit : DbStatus.Held;
            }
            return DbStatus.Ok;
        }

        /// <summary>
        /// Commits a restore (after <see cref="CheckRestore"/>): a NEW version, the lease gone and the epoch up, so a zombie holder whose lease merely ran out can no longer write over the restored
        /// state. The sections are the provider's.
        /// </summary>
        public static void CommitRestore(CharacterRecord c, string nonce)
        {
            c.Epoch++;
            c.Lease = null;
            EndTransfer(c, TransferState.Aborted);
            c.Version++;
            c.LastNonce = nonce ?? "";
        }
    }

    /// <summary>Names: what is allowed, and how two names are compared.</summary>
    public static class NameRules
    {
        public const int MinAccountChars = 3;
        public const int MaxAccountChars = 32;
        public const int MinCharacterChars = 2;
        public const int MaxCharacterChars = 20;

        /// <summary>The comparable form of a name: trimmed, inner spaces collapsed, lower case (invariant). Account names are compared with this; characters use <see cref="NameKeys.ForCharacter"/>.</summary>
        public static string Key(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";
            var sb = new StringBuilder(name.Length);
            bool space = false;
            foreach (char ch in name.Trim())
            {
                if (char.IsWhiteSpace(ch))
                {
                    space = true;
                    continue;
                }
                if (space && sb.Length > 0)
                    sb.Append(' ');
                space = false;
                sb.Append(char.ToLowerInvariant(ch));
            }
            return sb.ToString();
        }

        /// <summary>Letters, digits, '_', '-' and '.': 3 to 32 characters.</summary>
        public static bool IsValidAccountName(string name, out string reason)
        {
            reason = "";
            if (string.IsNullOrEmpty(name) || name.Length < MinAccountChars || name.Length > MaxAccountChars)
            {
                reason = $"An account name has {MinAccountChars} to {MaxAccountChars} characters.";
                return false;
            }
            foreach (char ch in name)
                if (!(ch < 128 && (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.')))
                {
                    reason = "An account name may only use letters, digits, '_', '-' and '.'.";
                    return false;
                }
            return true;
        }

        /// <summary>Letters (any language, but ONE writing system per name), ASCII digits, single spaces, '-' and '\'': 2 to 20 characters, no markup, and not a reserved name (<see cref="ReservedNames"/>).</summary>
        public static bool IsValidCharacterName(string name, out string reason)
        {
            reason = "";
            if (name == null)
            {
                reason = "A character needs a name.";
                return false;
            }
            string trimmed = name.Trim();
            if (trimmed.Length < MinCharacterChars || trimmed.Length > MaxCharacterChars)
            {
                reason = $"A character name has {MinCharacterChars} to {MaxCharacterChars} characters.";
                return false;
            }
            // letters, ASCII digits, single spaces, '-' and '\'' only; one writing system; not a reserved (staff or system) name, also written with lookalikes (see NameIntegrity)
            return NameIntegrity.Check(trimmed, out reason);
        }
    }

    /// <summary>Identifiers.</summary>
    public static class Ids
    {
        /// <summary>32 lower-case hexadecimal digits (the shape <c>CharacterSave.IsStrongId</c> accepts).</summary>
        public static string New() => Guid.NewGuid().ToString("N");

        /// <summary>Is <paramref name="id"/> 32 lower-case hexadecimal digits?</summary>
        public static bool IsWellFormed(string id)
        {
            if (id == null || id.Length != 32)
                return false;
            foreach (char c in id)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return false;
            return true;
        }
    }
}
