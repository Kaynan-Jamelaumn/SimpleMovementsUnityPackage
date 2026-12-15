#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// Binary codecs for the persistence records that cross the node link, written against the REAL types of <c>GameNet.Persistence</c> (those files are not changed: mutable classes are copied field by field).
    /// Three rules shape them:
    /// <list type="bullet">
    /// <item><b>Identity comes from the link, never from the node.</b> What a node sends about a lease token is (character, realm, epoch); the server id and the generation are the AUTHENTICATED link's
    /// (<see cref="ReadSaveItem"/> takes them as arguments). What the hub sends a node about a character carries a PSEUDONYM where the record has an account id.</item>
    /// <item><b>No wall-clock time.</b> A moment becomes a DURATION relative to the sender's clock when it is written (<c>hubNowMs</c>) and is rebased onto the receiver's own clock when it is read (<c>baseMs</c>: for a node, the monotonic
    /// time captured BEFORE it sent the request). Fields a node never needs (creation and last-played times, the name key, the redirect secret hash and the redeeming channel) do not cross at all.</item>
    /// <item><b>Hostile bytes.</b> Every length is checked against its cap before anything is allocated, section names against the allow-list, sections and records against the <see cref="SectionPolicy"/>,
    /// and a decoded record satisfies the structural invariants of the integrity checker (lease and transfer agree, epochs agree, versions are in order).</item>
    /// </list>
    /// </summary>
    public static class ModelCodec
    {
        /// <summary>The policy the codecs use internally when none is given. NEVER handed out: its fields are public and mutable, and a change would alter every decoder and encoder of the process at once.</summary>
        private static readonly SectionPolicy SharedPolicy = SectionPolicy.ForGame();

        /// <summary>The policy decoders use when none is given: the game's own section allow-list and the default caps. A COPY on every read: changing it changes nothing.</summary>
        public static SectionPolicy DefaultPolicy => SharedPolicy.Clone();

        // ------------------------------------------------------------------ status
        public static void WriteStatus(FrameWriter w, DbStatus s) => w.U8(WireEnums.Encode(s));

        public static DbStatus ReadStatus(FrameReader r)
        {
            if (!WireEnums.TryDecode(r.U8(), out DbStatus s))
                throw Check.Bad("status");
            return s;
        }

        // ------------------------------------------------------------------ host and token
        /// <summary>Checks a host of the link: ids, generation at least 1. Returns a copy.</summary>
        internal static HostRef CheckHost(HostRef h, string what)
        {
            if (h == null)
                throw Check.Bad(what);
            Check.Id(h.ServerId, what);
            Check.Id(h.Realm, what);
            Check.Positive(h.Generation, what);
            return h.Clone();
        }

        public static void WriteHost(FrameWriter w, HostRef h)
        {
            HostRef c = CheckHost(h, "host");
            w.String(c.ServerId, ClusterLimits.MaxIdChars).I64(c.Generation).String(c.Realm, ClusterLimits.MaxIdChars);
        }

        public static HostRef ReadHost(FrameReader r)
        {
            string serverId = r.String(ClusterLimits.MaxIdChars);
            long generation = r.I64();
            string realm = r.String(ClusterLimits.MaxIdChars);
            return CheckHost(new HostRef(serverId, generation, realm), "host");
        }

        /// <summary>The whole token with its host (hub to node: a grant; the node checks the host is its own).</summary>
        public static void WriteToken(FrameWriter w, LeaseToken t)
        {
            if (t == null)
                throw Check.Bad("lease token");
            w.String(Check.Hex32(t.CharacterId, "characterId"), ClusterLimits.HexIdChars);
            WriteHost(w, t.Host);
            w.I64(Check.Positive(t.Epoch, "epoch"));
        }

        public static LeaseToken ReadToken(FrameReader r)
        {
            string id = Check.Hex32(r.String(ClusterLimits.HexIdChars), "characterId");
            HostRef host = ReadHost(r);
            long epoch = Check.Positive(r.I64(), "epoch");
            return new LeaseToken(id, host, epoch);
        }

        // ------------------------------------------------------------------ sections
        internal static SectionPolicy Policy(SectionPolicy p) => p ?? SharedPolicy;

        internal static string CheckSectionName(string name, SectionPolicy policy)
        {
            if (!CharacterRules.IsValidSectionName(name))
                throw Check.Bad("section name");
            if (policy.AllowedNames != null && !policy.AllowedNames.Contains(name))
                throw new ProtocolException("A section name this game does not write.");
            return name;
        }

        internal static void WriteSectionName(FrameWriter w, string name, SectionPolicy policy) =>
            w.String(CheckSectionName(name, policy), ClusterLimits.MaxSectionNameChars);

        internal static string ReadSectionName(FrameReader r, SectionPolicy policy) =>
            CheckSectionName(r.String(ClusterLimits.MaxSectionNameChars), policy);

        /// <summary>
        /// One section's text as UTF-8, within the policy (a section too large to write is a bug of the sender, which fails loudly). U+0000 is REFUSED: PostgreSQL's TEXT cannot hold it (the provider fails the statement, and the
        /// layer above would take that for a broken connection), and a game's JSON writes it as an escape sequence, so no honest node sends a raw one.
        /// </summary>
        internal static byte[] SectionBytes(string text, SectionPolicy policy)
        {
            byte[] b = Check.Utf8Bytes(text, "section text");
            if (b.Length > policy.MaxSectionBytes)
                throw new ProtocolException("A section larger than allowed.");
            RefuseNul(b);
            return b;
        }

        /// <summary>A NUL byte is U+0000 in strict UTF-8 (no other sequence contains a zero byte).</summary>
        internal static void RefuseNul(byte[] utf8)
        {
            if (Array.IndexOf(utf8, (byte)0) >= 0)
                throw new ProtocolException("Section text with a NUL character.");
        }

        /// <summary>
        /// Can this STORED section be shown to a node as it is? (A name the game still writes, text within the caps, valid and without U+0000.) What the database holds outlives builds: a section a later build no longer writes, a cap that was
        /// tightened, a text an older provider accepted. Such a section is DROPPED from what a node is shown (and the hub alarms on <see cref="LinkCharacter.DroppedSections"/>), never a reason to refuse the character for ever.
        /// </summary>
        internal static bool CanShowStored(string name, string text, SectionPolicy policy, out int bytes)
        {
            bytes = 0;
            if (!CharacterRules.IsValidSectionName(name) || (policy.AllowedNames != null && !policy.AllowedNames.Contains(name)))
                return false;
            try
            {
                byte[] b = Check.Utf8Bytes(text ?? "", "section text");
                if (b.Length > policy.MaxSectionBytes || Array.IndexOf(b, (byte)0) >= 0)
                    return false;
                bytes = b.Length;
                return true;
            }
            catch (ProtocolException)
            {
                return false;
            }
        }

        public static void WriteSectionData(FrameWriter w, SectionData s, SectionPolicy policy = null)
        {
            if (s == null)
                throw Check.Bad("section");
            SectionPolicy p = Policy(policy);
            WriteSectionName(w, s.Name, p);
            w.Bytes(SectionBytes(s.Data, p), p.MaxSectionBytes);
            w.I64(Check.NonNegative(s.Version, "section version"));
        }

        public static SectionData ReadSectionData(FrameReader r, SectionPolicy policy = null)
        {
            SectionPolicy p = Policy(policy);
            long budget = p.MaxCharacterBytes;
            return ReadSection(r, p, ref budget);
        }

        /// <summary>Reads one section against a running byte budget (the record's total): the allocation happens only after the length passed both caps.</summary>
        internal static SectionData ReadSection(FrameReader r, SectionPolicy p, ref long budget)
        {
            string name = ReadSectionName(r, p);
            byte[] raw = ReadSectionBytes(r, p, ref budget, p.MaxSectionBytes);
            long version = Check.NonNegative(r.I64(), "section version");
            return new SectionData { Name = name, Data = Check.Utf8(raw), Version = version };
        }

        /// <summary>Bytes of one section: at most the section cap and at most what is left of the budget, checked BEFORE the allocation.</summary>
        internal static byte[] ReadSectionBytes(FrameReader r, SectionPolicy p, ref long budget, int sectionCap)
        {
            long cap = Math.Min(sectionCap, budget);
            if (cap < 0)
                throw new ProtocolException("More section text than allowed.");
            byte[] raw = r.Bytes((int)cap);
            RefuseNul(raw);
            budget -= raw.Length;
            return raw;
        }

        // ------------------------------------------------------------------ save set and save item
        /// <summary>A checked COPY of <paramref name="set"/> (names, the allow-list, the caps; a nonce is required). Throws <see cref="ProtocolException"/>.</summary>
        internal static SaveSet CheckSet(SaveSet set, SectionPolicy policy, string what)
        {
            if (set == null)
                throw Check.Bad(what);
            Check.Id(set.Nonce, "nonce");
            if (set.Sections.Count > policy.MaxSectionsPerSave)
                throw new ProtocolException("More sections in one save than allowed.");
            var copy = new SaveSet { Nonce = set.Nonce };
            long total = 0;
            foreach (KeyValuePair<string, string> kv in set.Sections)
            {
                CheckSectionName(kv.Key, policy);
                if (kv.Value != null)
                {
                    long bytes = SectionBytes(kv.Value, policy).Length;
                    total += bytes;
                    if (total > policy.MaxSaveBytes)
                        throw new ProtocolException("A save larger than allowed.");
                }
                copy.Sections[kv.Key] = kv.Value;
            }
            return copy;
        }

        /// <summary>The bytes a set's sections take (for the running total of a SaveMany).</summary>
        internal static long SetBytes(SaveSet set)
        {
            long total = 0;
            foreach (KeyValuePair<string, string> kv in set.Sections)
                if (kv.Value != null)
                    total += SectionPolicy.ByteCount(kv.Value);
            return total;
        }

        internal static List<string> SortedNames(IDictionary<string, string> sections)
        {
            var names = new List<string>(sections.Keys);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        /// <summary>Writes a set: nonce, then each section by NAME ORDER (the same set always gives the same bytes): name, "is there a text" (false = delete the section), the text.</summary>
        public static void WriteSaveSet(FrameWriter w, SaveSet set, SectionPolicy policy = null)
        {
            SectionPolicy p = Policy(policy);
            SaveSet s = CheckSet(set, p, "save");
            w.String(s.Nonce, ClusterLimits.MaxIdChars);
            w.VarUInt((ulong)s.Sections.Count);
            foreach (string name in SortedNames(s.Sections))
            {
                WriteSectionName(w, name, p);
                string text = s.Sections[name];
                w.Bool(text != null);
                if (text != null)
                    w.Bytes(SectionBytes(text, p), p.MaxSectionBytes);
            }
        }

        public static SaveSet ReadSaveSet(FrameReader r, SectionPolicy policy = null)
        {
            long budget = long.MaxValue;
            return ReadSaveSet(r, Policy(policy), ref budget);
        }

        /// <summary>Reads a set; <paramref name="budget"/> is the bytes of section text still allowed in the whole message (a SaveMany shares one across its items).</summary>
        internal static SaveSet ReadSaveSet(FrameReader r, SectionPolicy p, ref long budget)
        {
            string nonce = Check.Id(r.String(ClusterLimits.MaxIdChars), "nonce");
            int n = r.Count(p.MaxSectionsPerSave, 3);
            var set = new SaveSet { Nonce = nonce };
            long total = 0;
            for (int i = 0; i < n; i++)
            {
                string name = ReadSectionName(r, p);
                if (set.Sections.ContainsKey(name))
                    throw new ProtocolException("A section named twice.");
                string text = null;
                if (r.Bool())
                {
                    long room = Math.Min(p.MaxSaveBytes - total, budget);
                    if (room < 0)
                        throw new ProtocolException("A save larger than allowed.");
                    byte[] raw = ReadSectionBytes(r, p, ref budget, (int)Math.Min(p.MaxSectionBytes, room));
                    total += raw.Length;
                    text = Check.Utf8(raw);
                }
                set.Sections[name] = text;
            }
            return set;
        }

        /// <summary>
        /// Writes a node's save item: the token WITHOUT the host's identity (character, realm, epoch), the version the write expects and the set. A node cannot name a server or a generation: the hub
        /// completes the token from the authenticated link (see <see cref="ReadSaveItem"/>).
        /// </summary>
        public static void WriteSaveItem(FrameWriter w, SaveItem item, SectionPolicy policy = null)
        {
            if (item == null || item.Token == null || item.Token.Host == null)
                throw Check.Bad("save item");
            new LinkSaveItem(LinkToken.FromLeaseToken(item.Token), item.ExpectedVersion, item.Set, policy).Write(w, policy);
        }

        /// <summary>
        /// Reads a save item at the HUB: the token's server id and generation are those of the authenticated link (<paramref name="authenticatedServerId"/>, <paramref name="authenticatedGeneration"/>), never the node's claim.
        /// </summary>
        public static SaveItem ReadSaveItem(FrameReader r, string authenticatedServerId, long authenticatedGeneration, SectionPolicy policy = null)
        {
            LinkSaveItem item = LinkSaveItem.Read(r, policy);
            return item.ToSaveItem(authenticatedServerId, authenticatedGeneration);
        }

        // ------------------------------------------------------------------ records that carry times
        /// <summary>
        /// Writes a character as the link carries it (see <see cref="LinkCharacter"/>): <paramref name="pseudonym"/> stands for the account id, times become durations relative to <paramref name="hubNowMs"/>.
        /// </summary>
        public static void WriteCharacter(FrameWriter w, CharacterRecord rec, string pseudonym, long hubNowMs, bool includeSections, SectionPolicy policy = null) =>
            LinkCharacter.FromRecord(rec, pseudonym, hubNowMs, includeSections, policy).Write(w, policy);

        /// <summary>Reads a character; every duration is rebased onto <paramref name="baseMs"/> (the reader's own clock) and the pseudonym becomes <c>AccountId</c>.</summary>
        public static CharacterRecord ReadCharacter(FrameReader r, long baseMs, SectionPolicy policy = null) =>
            LinkCharacter.Read(r, policy).ToRecord(baseMs);

        public static void WriteLeaseGrant(FrameWriter w, LeaseGrant g, string pseudonym, long hubNowMs, SectionPolicy policy = null) =>
            LinkGrant.FromLeaseGrant(g, pseudonym, hubNowMs, policy).Write(w, policy);

        public static LeaseGrant ReadLeaseGrant(FrameReader r, long baseMs, SectionPolicy policy = null) =>
            LinkGrant.Read(r, policy).ToLeaseGrant(baseMs);

        /// <summary>The header fields of a transfer ticket (no secret, no hash, no address): the character id, then see <see cref="LinkTransfer"/>.</summary>
        public static void WriteTicketHeader(FrameWriter w, TransferTicket t, long hubNowMs)
        {
            if (t == null)
                throw Check.Bad("ticket");
            w.String(Check.Hex32(t.CharacterId, "characterId"), ClusterLimits.HexIdChars);
            LinkTransfer.FromTicket(t, hubNowMs).Write(w);
        }

        public static TransferTicket ReadTicketHeader(FrameReader r, long baseMs)
        {
            string characterId = Check.Hex32(r.String(ClusterLimits.HexIdChars), "characterId");
            return LinkTransfer.Read(r).ToTicket(characterId, baseMs);
        }
    }
}
#endif
