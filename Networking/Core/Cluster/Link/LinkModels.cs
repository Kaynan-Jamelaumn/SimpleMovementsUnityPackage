#if SM_CLUSTER
using System;
using System.Collections.Generic;
using System.Text;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>Makes free text acceptable to the link's constructors (which refuse anything else): the text a NODE writes (an exception's words, a player-visible message) is cut and cleaned here, never trusted to be valid.</summary>
    public static class LinkText
    {
        /// <summary>At most <paramref name="maxChars"/> characters; every character that <see cref="Validate.Text"/> refuses (control, bidirectional, zero-width, a surrogate) becomes '?'.</summary>
        public static string Sanitize(string s, int maxChars)
        {
            if (string.IsNullOrEmpty(s) || maxChars <= 0)
                return "";
            int n = Math.Min(s.Length, maxChars);
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++)
                sb.Append(IsPlain(s[i]) ? s[i] : '?');
            return sb.ToString();
        }

        /// <summary>The characters <see cref="Validate.Text"/> accepts one by one (a test pins it to that function).</summary>
        public static bool IsPlain(char c) => Validate.IsPlainChar(c);
    }

    // ====================================================================== small records of the heartbeat and the report
    /// <summary>What a node says about its load in every heartbeat (a hint for placement; never a decision).</summary>
    public sealed class LinkLoad : ILinkWire
    {
        public uint Players { get; }
        public uint RunsActive { get; }
        /// <summary>The 99th percentile of the tick, in milliseconds (a duration).</summary>
        public uint TickMsP99 { get; }
        public uint QueueDepth { get; }

        public LinkLoad(uint players, uint runsActive, uint tickMsP99, uint queueDepth)
        {
            Players = Check.AtMost(players, ClusterLimits.MaxLoadPlayers, "players");
            RunsActive = Check.AtMost(runsActive, ClusterLimits.MaxLoadRuns, "runsActive");
            TickMsP99 = Check.AtMost(tickMsP99, ClusterLimits.MaxTickMsP99, "tickMsP99");
            QueueDepth = Check.AtMost(queueDepth, ClusterLimits.MaxQueueDepth, "queueDepth");
        }

        public void Write(FrameWriter w) => w.U32(Players).U32(RunsActive).U32(TickMsP99).U32(QueueDepth);

        public static LinkLoad Read(FrameReader r) => new LinkLoad(r.U32(), r.U32(), r.U32(), r.U32());
    }

    /// <summary>What a node can hold (its configured capacity; the hub clamps it).</summary>
    public sealed class LinkCapacity : ILinkWire
    {
        public uint MaxPlayers { get; }
        public uint MaxRuns { get; }

        public LinkCapacity(uint maxPlayers, uint maxRuns)
        {
            MaxPlayers = Check.AtMost(maxPlayers, ClusterLimits.MaxCapacity, "maxPlayers");
            MaxRuns = Check.AtMost(maxRuns, ClusterLimits.MaxCapacity, "maxRuns");
        }

        public void Write(FrameWriter w) => w.U32(MaxPlayers).U32(MaxRuns);

        public static LinkCapacity Read(FrameReader r) => new LinkCapacity(r.U32(), r.U32());
    }

    /// <summary>One player session a node reports.</summary>
    public sealed class LinkSessionInfo : ILinkWire
    {
        public long ConnKey { get; }
        public string CharacterId { get; }
        public LinkSessionState State { get; }
        public long Version { get; }

        /// <summary>The smallest encoding: connKey 8, id 1 + 32, state 1, version 8.</summary>
        public const int MinBytes = 8 + 33 + 1 + 8;

        public LinkSessionInfo(long connKey, string characterId, LinkSessionState state, long version)
        {
            ConnKey = Check.Positive(connKey, "connKey");
            CharacterId = Check.Hex32(characterId, "characterId");
            State = Check.Defined(state, "session state");
            Version = Check.Positive(version, "version");
        }

        public void Write(FrameWriter w) => w.U64((ulong)ConnKey).String(CharacterId, ClusterLimits.HexIdChars).U8((byte)State).I64(Version);

        public static LinkSessionInfo Read(FrameReader r) =>
            new LinkSessionInfo(ReadKey(r), r.String(ClusterLimits.HexIdChars), Check.ReadEnum<LinkSessionState>(r, "session state"), r.I64());

        /// <summary>A connection key as the wire carries it (u64); one that does not fit a positive long is refused.</summary>
        internal static long ReadKey(FrameReader r)
        {
            ulong v = r.U64();
            if (v == 0 || v > long.MaxValue)
                throw Check.Bad("connKey");
            return (long)v;
        }
    }

    /// <summary>One run a node reports.</summary>
    public sealed class LinkRunInfo : ILinkWire
    {
        public string RunId { get; }
        public RunState State { get; }
        /// <summary>The members' pseudonyms.</summary>
        public IReadOnlyList<string> Members { get; }

        /// <summary>The smallest encoding: id 1 + 1, state 1, no members 1.</summary>
        public const int MinBytes = 2 + 1 + 1;

        public LinkRunInfo(string runId, RunState state, IReadOnlyList<string> members)
        {
            RunId = Check.RunId(runId, "runId");
            WireEnums.Encode(state); // a state without a wire number cannot be reported
            State = state;
            Members = CheckMembers(members);
        }

        internal static IReadOnlyList<string> CheckMembers(IReadOnlyList<string> members)
        {
            var list = new List<string>();
            if (members != null)
            {
                if (members.Count > ClusterLimits.MaxRunMembers)
                    throw Check.Bad("members");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (string m in members)
                {
                    Check.Id(m, "member");
                    if (!seen.Add(m))
                        throw Check.Bad("member");
                    list.Add(m);
                }
            }
            return list;
        }

        internal static void WriteMembers(FrameWriter w, IReadOnlyList<string> members)
        {
            w.VarUInt((ulong)members.Count);
            foreach (string m in members)
                w.String(m, ClusterLimits.MaxIdChars);
        }

        internal static IReadOnlyList<string> ReadMembers(FrameReader r)
        {
            int n = r.Count(ClusterLimits.MaxRunMembers, 2);
            var list = new List<string>(n);
            for (int i = 0; i < n; i++)
                list.Add(r.String(ClusterLimits.MaxIdChars));
            return CheckMembers(list);
        }

        public void Write(FrameWriter w)
        {
            w.String(RunId, ClusterLimits.MaxRunIdChars).U8(WireEnums.Encode(State));
            WriteMembers(w, Members);
        }

        public static LinkRunInfo Read(FrameReader r)
        {
            string id = r.String(ClusterLimits.MaxRunIdChars);
            if (!WireEnums.TryDecode(r.U8(), out RunState state))
                throw Check.Bad("run state");
            return new LinkRunInfo(id, state, ReadMembers(r));
        }
    }

    // ====================================================================== lease tokens, save items
    /// <summary>
    /// A lease token as a NODE sends it: the character, the realm it holds it in and the epoch it was granted. NOT the server id and NOT the generation: those are the authenticated link's, and
    /// <see cref="ToLeaseToken"/> takes them from there, so a node cannot present a token in another server's name.
    /// </summary>
    public sealed class LinkToken : ILinkWire
    {
        public string CharacterId { get; }
        public string Realm { get; }
        public long Epoch { get; }

        public LinkToken(string characterId, string realm, long epoch)
        {
            CharacterId = Check.Hex32(characterId, "characterId");
            Realm = Check.Id(realm, "realm");
            Epoch = Check.Positive(epoch, "epoch");
        }

        /// <summary>What a node sends for its own token (the host's server id and generation are dropped).</summary>
        public static LinkToken FromLeaseToken(LeaseToken t)
        {
            if (t == null || t.Host == null)
                throw Check.Bad("lease token");
            return new LinkToken(t.CharacterId, t.Host.Realm, t.Epoch);
        }

        /// <summary>The real token, with the host identity of the AUTHENTICATED link.</summary>
        public LeaseToken ToLeaseToken(string authenticatedServerId, long authenticatedGeneration)
        {
            Check.Id(authenticatedServerId, "serverId");
            Check.Positive(authenticatedGeneration, "generation");
            return new LeaseToken(CharacterId, new HostRef(authenticatedServerId, authenticatedGeneration, Realm), Epoch);
        }

        public void Write(FrameWriter w) => w.String(CharacterId, ClusterLimits.HexIdChars).String(Realm, ClusterLimits.MaxIdChars).I64(Epoch);

        public static LinkToken Read(FrameReader r) => new LinkToken(r.String(ClusterLimits.HexIdChars), r.String(ClusterLimits.MaxIdChars), r.I64());
    }

    /// <summary>One character's write inside a node's request: its token, the version it expects and the sections to set.</summary>
    public sealed class LinkSaveItem : ILinkWire
    {
        public LinkToken Token { get; }
        public long ExpectedVersion { get; }
        /// <summary>A private copy (do not modify it).</summary>
        public SaveSet Set { get; }

        /// <summary>The smallest encoding: token 33 + 2 + 8, version 8, set (nonce 2, no sections 1).</summary>
        public const int MinBytes = 43 + 8 + 3;

        public LinkSaveItem(LinkToken token, long expectedVersion, SaveSet set, SectionPolicy policy = null)
        {
            Token = token ?? throw Check.Bad("token");
            ExpectedVersion = Check.NonNegative(expectedVersion, "expectedVersion");
            Set = ModelCodec.CheckSet(set, ModelCodec.Policy(policy), "save");
        }

        public void Write(FrameWriter w, SectionPolicy policy = null)
        {
            Token.Write(w);
            w.I64(ExpectedVersion);
            ModelCodec.WriteSaveSet(w, Set, policy);
        }

        public static LinkSaveItem Read(FrameReader r, SectionPolicy policy = null)
        {
            long budget = long.MaxValue;
            return Read(r, ModelCodec.Policy(policy), ref budget);
        }

        internal static LinkSaveItem Read(FrameReader r, SectionPolicy p, ref long budget)
        {
            LinkToken token = LinkToken.Read(r);
            long expected = r.I64();
            SaveSet set = ModelCodec.ReadSaveSet(r, p, ref budget);
            return new LinkSaveItem(token, expected, set, p);
        }

        /// <summary>The real item for the database: the token's host is the authenticated link's.</summary>
        public SaveItem ToSaveItem(string authenticatedServerId, long authenticatedGeneration)
        {
            var copy = new SaveSet { Nonce = Set.Nonce };
            foreach (KeyValuePair<string, string> kv in Set.Sections)
                copy.Sections[kv.Key] = kv.Value;
            return new SaveItem { Token = Token.ToLeaseToken(authenticatedServerId, authenticatedGeneration), ExpectedVersion = ExpectedVersion, Set = copy };
        }
    }

    // ====================================================================== records the hub sends a node (times as durations)
    /// <summary>A lease as the hub shows it to a node: who, under which epoch, in which state, and how much of it is left (a DURATION: the hub's clock never crosses the link).</summary>
    public sealed class LinkLease : ILinkWire
    {
        private readonly HostRef host;

        /// <summary>A copy.</summary>
        public HostRef Host => host.Clone();
        public long Epoch { get; }
        /// <summary>Active or InTransit.</summary>
        public LeaseState State { get; }
        /// <summary>What is left of the lease when the hub answered (may be negative: it ran out and nobody has taken the character yet).</summary>
        public long RemainingMs { get; }

        public LinkLease(HostRef host, long epoch, LeaseState state, long remainingMs)
        {
            this.host = ModelCodec.CheckHost(host, "lease host");
            Epoch = Check.Positive(epoch, "epoch");
            if (state != LeaseState.Active && state != LeaseState.InTransit)
                throw Check.Bad("lease state");
            State = state;
            RemainingMs = Check.InRange(remainingMs, -ClusterLimits.MaxDurationMs, ClusterLimits.MaxDurationMs, "lease remaining");
        }

        public void Write(FrameWriter w)
        {
            ModelCodec.WriteHost(w, host);
            w.I64(Epoch).U8(WireEnums.Encode(State)).I64(RemainingMs);
        }

        public static LinkLease Read(FrameReader r)
        {
            HostRef host = ModelCodec.ReadHost(r);
            long epoch = r.I64();
            if (!WireEnums.TryDecode(r.U8(), out LeaseState state))
                throw Check.Bad("lease state");
            return new LinkLease(host, epoch, state, r.I64());
        }
    }

    /// <summary>
    /// A hand-off as a node sees it: the id, where it came from and where it goes, its version and how long the ticket lives (a duration), and the state. NOT the secret's hash, NOT the channel that redeemed it,
    /// NOT an address: a node never learns the secret and never chooses where a client is sent.
    /// </summary>
    public sealed class LinkTransfer : ILinkWire
    {
        private readonly HostRef from;

        public string Id { get; }
        /// <summary>A copy.</summary>
        public HostRef From => from.Clone();
        public string ToServer { get; }
        public string ToRealm { get; }
        /// <summary>How long the ticket lives (negative: it has run out).</summary>
        public long ExpiresInMs { get; }
        public long Version { get; }
        /// <summary>The destination generation the ticket is for (0 = any).</summary>
        public long ToGeneration { get; }
        public TransferState State { get; }

        public LinkTransfer(string id, HostRef from, string toServer, string toRealm, long expiresInMs, long version, long toGeneration, TransferState state)
        {
            Id = Check.Hex32(id, "transferId");
            this.from = ModelCodec.CheckHost(from, "transfer source");
            ToServer = Check.Id(toServer, "toServer");
            ToRealm = Check.Id(toRealm, "toRealm");
            ExpiresInMs = Check.InRange(expiresInMs, -ClusterLimits.MaxDurationMs, ClusterLimits.MaxDurationMs, "transfer expiry");
            Version = Check.Positive(version, "version");
            ToGeneration = Check.NonNegative(toGeneration, "toGeneration");
            WireEnums.Encode(state);
            State = state;
        }

        /// <summary>The duration from <paramref name="nowMs"/> to <paramref name="absoluteMs"/>, saturated to what the wire allows (a hub whose data is odd must still be able to answer).</summary>
        public static long Relative(long absoluteMs, long nowMs)
        {
            long d;
            try
            {
                d = checked(absoluteMs - nowMs);
            }
            catch (OverflowException)
            {
                d = absoluteMs > nowMs ? long.MaxValue : long.MinValue;
            }
            return Math.Max(-ClusterLimits.MaxDurationMs, Math.Min(ClusterLimits.MaxDurationMs, d));
        }

        public static LinkTransfer FromInfo(TransferInfo t, long hubNowMs)
        {
            if (t == null)
                throw Check.Bad("transfer");
            return new LinkTransfer(t.Id, t.From, t.ToServer, t.ToRealm, Relative(t.ExpiresMs, hubNowMs), t.Version, t.ToGeneration, t.State);
        }

        public static LinkTransfer FromTicket(TransferTicket t, long hubNowMs)
        {
            if (t == null)
                throw Check.Bad("transfer");
            return new LinkTransfer(t.TransferId, t.From, t.ToServer, t.ToRealm, Relative(t.ExpiresMs, hubNowMs), t.Version, t.ToGeneration, t.State);
        }

        /// <summary>A record of the transfer with its expiry rebased onto <paramref name="baseMs"/>; the fields that do not cross are left empty.</summary>
        public TransferInfo ToInfo(long baseMs) => new TransferInfo
        {
            Id = Id, From = from.Clone(), ToServer = ToServer, ToRealm = ToRealm, CreatedMs = 0, ExpiresMs = baseMs + ExpiresInMs, Version = Version, ToGeneration = ToGeneration,
            SecretHash = "", State = State, RedeemedBinding = "", RedeemedNode = "", RedeemedConn = 0, RedeemedMs = 0,
        };

        public TransferTicket ToTicket(string characterId, long baseMs) => new TransferTicket
        {
            TransferId = Id, CharacterId = Check.Hex32(characterId, "characterId"), From = from.Clone(), ToServer = ToServer, ToRealm = ToRealm,
            ExpiresMs = baseMs + ExpiresInMs, Version = Version, ToGeneration = ToGeneration, State = State,
        };

        public void Write(FrameWriter w)
        {
            w.String(Id, ClusterLimits.HexIdChars);
            ModelCodec.WriteHost(w, from);
            w.String(ToServer, ClusterLimits.MaxIdChars).String(ToRealm, ClusterLimits.MaxIdChars).I64(ExpiresInMs).I64(Version).I64(ToGeneration).U8(WireEnums.Encode(State));
        }

        public static LinkTransfer Read(FrameReader r)
        {
            string id = r.String(ClusterLimits.HexIdChars);
            HostRef from = ModelCodec.ReadHost(r);
            string toServer = r.String(ClusterLimits.MaxIdChars);
            string toRealm = r.String(ClusterLimits.MaxIdChars);
            long expires = r.I64();
            long version = r.I64();
            long toGeneration = r.I64();
            if (!WireEnums.TryDecode(r.U8(), out TransferState state))
                throw Check.Bad("transfer state");
            return new LinkTransfer(id, from, toServer, toRealm, expires, version, toGeneration, state);
        }
    }

    /// <summary>
    /// A character as the hub shows it to a node (<c>GetCharacterHeader</c> without sections, a grant with them). The account is a PSEUDONYM; the times are durations; the name key, the creation and last-played times and
    /// the redirect secret's hash do not cross. It satisfies the invariants the integrity checker looks for: the lease's epoch is the character's, a transfer exists exactly when the lease is InTransit, a pending transfer
    /// is at the character's version, a finished one is Accepted or Aborted, and no section is newer than the character.
    /// </summary>
    public sealed class LinkCharacter : ILinkWire
    {
        private readonly List<SectionData> sections;

        public string Id { get; }
        /// <summary>The opaque per-node stand-in for the account id.</summary>
        public string Pseudonym { get; }
        public string Name { get; }
        public long Version { get; }
        public long Epoch { get; }
        public string LastNonce { get; }
        public string LastTransferId { get; }
        public LinkLease Lease { get; }
        public LinkTransfer Transfer { get; }
        public LinkTransfer LastTransfer { get; }
        /// <summary>Copies, by name.</summary>
        public IReadOnlyList<SectionData> Sections
        {
            get
            {
                var l = new List<SectionData>(sections.Count);
                foreach (SectionData s in sections)
                    l.Add(new SectionData { Name = s.Name, Data = s.Data, Version = s.Version });
                return l;
            }
        }

        public int SectionCount => sections.Count;

        private static readonly string[] NoNames = new string[0];
        private IReadOnlyList<string> dropped = NoNames;

        /// <summary>
        /// Names of STORED sections that <see cref="FromRecord"/> left out because they cannot be shown to a node (a name the game no longer writes, a text above a tightened cap, text with U+0000, too many or too many bytes for one record).
        /// Not part of the wire: the hub raises an alarm on it. The section stays in the database untouched (a save only changes the sections it names).
        /// </summary>
        public IReadOnlyList<string> DroppedSections => dropped;

        public LinkCharacter(string id, string pseudonym, string name, long version, long epoch, string lastNonce, string lastTransferId,
                             LinkLease lease, LinkTransfer transfer, LinkTransfer lastTransfer, IReadOnlyList<SectionData> sections, SectionPolicy policy = null)
        {
            SectionPolicy p = ModelCodec.Policy(policy);
            Id = Check.Hex32(id, "characterId");
            Pseudonym = Check.Id(pseudonym, "pseudonym");
            Name = Check.Text(name, "name", ClusterLimits.MaxCharacterNameChars, allowEmpty: false);
            Version = Check.Positive(version, "version");
            Epoch = Check.NonNegative(epoch, "epoch");
            LastNonce = Check.Id(lastNonce, "lastNonce", allowEmpty: true);
            LastTransferId = Check.Hex32(lastTransferId, "lastTransferId", allowEmpty: true);

            if (lease != null && lease.Epoch != Epoch)
                throw Check.Bad("lease epoch");
            if (lease == null && transfer != null)
                throw Check.Bad("transfer without lease");
            if (lease != null && (lease.State == LeaseState.InTransit) != (transfer != null))
                throw Check.Bad("transfer and lease state");
            if (transfer != null && (transfer.State != TransferState.Begun && transfer.State != TransferState.Delivered && transfer.State != TransferState.Redeemed))
                throw Check.Bad("pending transfer state");
            if (transfer != null && transfer.Version != Version)
                throw Check.Bad("transfer version");
            if (lastTransfer != null && lastTransfer.State != TransferState.Accepted && lastTransfer.State != TransferState.Aborted)
                throw Check.Bad("last transfer state");
            Lease = lease;
            Transfer = transfer;
            LastTransfer = lastTransfer;

            this.sections = new List<SectionData>();
            if (sections != null)
            {
                if (sections.Count > Math.Min(ClusterLimits.MaxSectionsPerRecord, p.MaxSectionsPerCharacter))
                    throw Check.Bad("section count");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                long total = 0;
                foreach (SectionData s in sections)
                {
                    if (s == null)
                        throw Check.Bad("section");
                    ModelCodec.CheckSectionName(s.Name, p);
                    if (!seen.Add(s.Name))
                        throw new ProtocolException("A section named twice.");
                    long bytes = ModelCodec.SectionBytes(s.Data, p).Length;
                    total += bytes;
                    if (total > p.MaxCharacterBytes)
                        throw new ProtocolException("More section text than allowed.");
                    if (s.Version < 0 || s.Version > Version)
                        throw Check.Bad("section version");
                    this.sections.Add(new SectionData { Name = s.Name, Data = s.Data ?? "", Version = s.Version });
                }
                this.sections.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            }
        }

        /// <summary>
        /// The link's view of a record: <paramref name="pseudonym"/> replaces the account id, <paramref name="hubNowMs"/> (the hub's clock) turns expiries into durations, sections only when asked.
        /// A record that is deleted or does not satisfy the invariants cannot be shown (<see cref="ProtocolException"/>). STORED sections are shown as far as they can be: those the node could not be sent (see <see cref="DroppedSections"/>) are
        /// left out instead of making the whole character impossible to grant for ever (the database outlives builds; the allow-list and the caps protect WRITES).
        /// </summary>
        public static LinkCharacter FromRecord(CharacterRecord r, string pseudonym, long hubNowMs, bool includeSections, SectionPolicy policy = null)
        {
            if (r == null || r.IsDeleted)
                throw Check.Bad("character");
            LinkLease lease = null;
            if (r.Lease != null && r.Lease.State != LeaseState.None)
                lease = new LinkLease(r.Lease.Host, r.Lease.Epoch, r.Lease.State, LinkTransfer.Relative(r.Lease.ExpiresMs, hubNowMs));
            LinkTransfer transfer = r.Transfer != null ? LinkTransfer.FromInfo(r.Transfer, hubNowMs) : null;
            LinkTransfer last = r.LastTransfer != null ? LinkTransfer.FromInfo(r.LastTransfer, hubNowMs) : null;
            var list = new List<SectionData>();
            var dropped = new List<string>();
            if (includeSections && r.Sections != null)
                SelectShowable(r.Sections, ModelCodec.Policy(policy), r.Version, list, dropped);
            var c = new LinkCharacter(r.Id, pseudonym, r.Name, r.Version, r.Epoch, r.LastNonce, r.LastTransferId, lease, transfer, last, list, policy);
            if (dropped.Count > 0)
            {
                dropped.Sort(StringComparer.Ordinal);
                c.dropped = dropped;
            }
            return c;
        }

        /// <summary>
        /// The stored sections the link can carry, within the record's caps: the unshowable ones are dropped first, then (count and bytes of the record) the LARGEST are dropped until it fits, ties by name. A dropped
        /// section is only ever LEFT OUT of the picture a node gets; nothing is changed in the database.
        /// </summary>
        private static void SelectShowable(IDictionary<string, SectionData> stored, SectionPolicy p, long recordVersion, List<SectionData> keep, List<string> dropped)
        {
            var sizes = new List<KeyValuePair<SectionData, int>>();
            foreach (KeyValuePair<string, SectionData> kv in stored)
            {
                string text = kv.Value != null ? kv.Value.Data : "";
                long version = kv.Value != null ? kv.Value.Version : 0;
                if (version < 0 || version > recordVersion || !ModelCodec.CanShowStored(kv.Key, text, p, out int bytes))
                {
                    dropped.Add(kv.Key ?? "");
                    continue;
                }
                sizes.Add(new KeyValuePair<SectionData, int>(new SectionData { Name = kv.Key, Data = text ?? "", Version = version }, bytes));
            }
            long total = 0;
            foreach (KeyValuePair<SectionData, int> s in sizes)
                total += s.Value;
            int maxCount = Math.Min(ClusterLimits.MaxSectionsPerRecord, p.MaxSectionsPerCharacter);
            if (sizes.Count > maxCount || total > p.MaxCharacterBytes)
            {
                // largest first, then by name (deterministic): drop from the front until the record fits
                sizes.Sort((a, b) =>
                {
                    int c = b.Value.CompareTo(a.Value);
                    return c != 0 ? c : string.CompareOrdinal(a.Key.Name, b.Key.Name);
                });
                int at = 0;
                while (at < sizes.Count && (sizes.Count - at > maxCount || total > p.MaxCharacterBytes))
                {
                    total -= sizes[at].Value;
                    dropped.Add(sizes[at].Key.Name);
                    at++;
                }
                sizes.RemoveRange(0, at);
            }
            foreach (KeyValuePair<SectionData, int> s in sizes)
                keep.Add(s.Key);
        }

        /// <summary>A real record: durations rebased onto <paramref name="baseMs"/>, <c>AccountId</c> holding the pseudonym; the fields that do not cross are empty (zero times, no name key).</summary>
        public CharacterRecord ToRecord(long baseMs)
        {
            var c = new CharacterRecord
            {
                Id = Id, AccountId = Pseudonym, Name = Name, NameKey = "", CreatedMs = 0, LastPlayedMs = 0, DeletedMs = 0, Version = Version, Epoch = Epoch,
                LastNonce = LastNonce, LastTransferId = LastTransferId,
            };
            if (Lease != null)
                c.Lease = new LeaseInfo { Host = Lease.Host, Epoch = Lease.Epoch, State = Lease.State, ExpiresMs = baseMs + Lease.RemainingMs };
            if (Transfer != null)
                c.Transfer = Transfer.ToInfo(baseMs);
            if (LastTransfer != null)
                c.LastTransfer = LastTransfer.ToInfo(baseMs);
            foreach (SectionData s in sections)
                c.Sections[s.Name] = new SectionData { Name = s.Name, Data = s.Data, Version = s.Version };
            return c;
        }

        public void Write(FrameWriter w, SectionPolicy policy = null)
        {
            SectionPolicy p = ModelCodec.Policy(policy);
            w.String(Id, ClusterLimits.HexIdChars).String(Pseudonym, ClusterLimits.MaxIdChars).String(Name, ClusterLimits.MaxCharacterNameChars);
            w.I64(Version).I64(Epoch).String(LastNonce, ClusterLimits.MaxIdChars).String(LastTransferId, ClusterLimits.HexIdChars);
            w.Bool(Lease != null);
            if (Lease != null)
                Lease.Write(w);
            w.Bool(Transfer != null);
            if (Transfer != null)
                Transfer.Write(w);
            w.Bool(LastTransfer != null);
            if (LastTransfer != null)
                LastTransfer.Write(w);
            w.VarUInt((ulong)sections.Count);
            foreach (SectionData s in sections)
            {
                ModelCodec.WriteSectionName(w, s.Name, p);
                w.Bytes(ModelCodec.SectionBytes(s.Data, p), p.MaxSectionBytes);
                w.I64(s.Version);
            }
        }

        /// <summary>The smallest section: name 2, text 1, version 8.</summary>
        internal const int MinSectionBytes = 2 + 1 + 8;

        public static LinkCharacter Read(FrameReader r, SectionPolicy policy = null)
        {
            SectionPolicy p = ModelCodec.Policy(policy);
            string id = r.String(ClusterLimits.HexIdChars);
            string pseudonym = r.String(ClusterLimits.MaxIdChars);
            string name = r.String(ClusterLimits.MaxCharacterNameChars);
            long version = r.I64();
            long epoch = r.I64();
            string lastNonce = r.String(ClusterLimits.MaxIdChars);
            string lastTransferId = r.String(ClusterLimits.HexIdChars);
            LinkLease lease = r.Bool() ? LinkLease.Read(r) : null;
            LinkTransfer transfer = r.Bool() ? LinkTransfer.Read(r) : null;
            LinkTransfer last = r.Bool() ? LinkTransfer.Read(r) : null;
            int n = r.Count(Math.Min(ClusterLimits.MaxSectionsPerRecord, p.MaxSectionsPerCharacter), MinSectionBytes);
            long budget = p.MaxCharacterBytes;
            var list = new List<SectionData>(n);
            for (int i = 0; i < n; i++)
                list.Add(ModelCodec.ReadSection(r, p, ref budget));
            return new LinkCharacter(id, pseudonym, name, version, epoch, lastNonce, lastTransferId, lease, transfer, last, list, p);
        }
    }

    /// <summary>
    /// Authority over a character was granted: the character as committed, with its sections, whose lease IS the token (so the two cannot disagree), and the lease this one voided, if any.
    /// The lease is Active and no transfer is pending. The lease's remaining time is NOT required to be positive: the database answers a REPEATED AcceptTransfer or AbortTransfer with the same grant without extending it
    /// ("a replay"), and when the repeat arrives after the lease ran out the honest answer is "yours, but expired": the node renews at once (the session layer proves every possibly-replayed grant with a RenewLease anyway).
    /// </summary>
    public sealed class LinkGrant : ILinkWire
    {
        public LinkCharacter Character { get; }
        /// <summary>The text of the lease that was void and replaced ("" = none).</summary>
        public string VoidedLease { get; }

        public LinkGrant(LinkCharacter character, string voidedLease)
        {
            if (character == null)
                throw Check.Bad("grant");
            LinkLease l = character.Lease;
            if (l == null || l.State != LeaseState.Active || character.Transfer != null)
                throw Check.Bad("grant");
            Character = character;
            VoidedLease = Check.Text(voidedLease, "voided lease", ClusterLimits.MaxVoidedLeaseChars);
        }

        /// <summary>The token to write with: the character, the lease's host and its epoch.</summary>
        public LeaseToken Token => new LeaseToken(Character.Id, Character.Lease.Host, Character.Lease.Epoch);

        public static LinkGrant FromLeaseGrant(LeaseGrant g, string pseudonym, long hubNowMs, SectionPolicy policy = null)
        {
            if (g == null || g.Token == null || g.Record == null)
                throw Check.Bad("grant");
            LinkCharacter c = LinkCharacter.FromRecord(g.Record, pseudonym, hubNowMs, true, policy);
            if (c.Lease == null || c.Lease.Epoch != g.Token.Epoch || c.Id != g.Token.CharacterId || g.Token.Host == null || !c.Lease.Host.Same(g.Token.Host))
                throw Check.Bad("grant token");
            return new LinkGrant(c, LinkText.Sanitize(g.VoidedLease, ClusterLimits.MaxVoidedLeaseChars));
        }

        public LeaseGrant ToLeaseGrant(long baseMs) => new LeaseGrant { Token = Token, Record = Character.ToRecord(baseMs), VoidedLease = VoidedLease.Length == 0 ? null : VoidedLease };

        public void Write(FrameWriter w, SectionPolicy policy = null)
        {
            w.String(VoidedLease, ClusterLimits.MaxVoidedLeaseChars);
            Character.Write(w, policy);
        }

        public static LinkGrant Read(FrameReader r, SectionPolicy policy = null)
        {
            string voided = r.String(ClusterLimits.MaxVoidedLeaseChars);
            return new LinkGrant(LinkCharacter.Read(r, policy), voided);
        }
    }
}
#endif
