#if SM_CLUSTER
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// Every size and count of the node link, in ONE place: the codecs, the hub's tables and the tests all read these constants, so a limit cannot drift between the two ends.
    /// The numbers are the design's PLACEHOLDERS (chosen for safety, not measured) except where a line says it is derived from another constant of the code base.
    /// </summary>
    public static class ClusterLimits
    {
        // ------------------------------------------------------------------ messages
        /// <summary>The largest link message (opcode byte included). A character is up to 2 MiB, a save up to 512 KiB (see <see cref="SectionPolicy"/>).</summary>
        public const int MaxMessageBytes = 4 * 1024 * 1024;

        /// <summary>The largest frame a client may send through a node: the secure channel's plaintext maximum, which is also what the account handler accepts from a logged-in connection (<see cref="AccountSessionHandler.LoggedInFrameCap"/>). A node that is handed more drops it and reports a violation: it never forwards it.</summary>
        public const int MaxClientFrameBytes = SecureChannelProtocol.MaxPlaintext;

        /// <summary>The largest frame the hub hands a node for a client: a sealed secure frame (plaintext maximum plus the frame's own bytes), which is longer than a client may send.</summary>
        public const int MaxToClientFrameBytes = SecureChannelProtocol.MaxPlaintext + SecureChannelProtocol.DataFrameOverhead;

        /// <summary>The most bytes a <c>SaveMany</c> may carry in all (the whole message must fit <see cref="MaxMessageBytes"/>).</summary>
        public const int MaxSaveManyBytes = MaxMessageBytes - 64 * 1024;

        // ------------------------------------------------------------------ hub tables (bounded: a node must not grow memory by inventing keys)
        /// <summary>Results the hub keeps per node for exactly-once answers (until acked or 2 x T_lease); a node over its bound gets <c>Busy</c>.</summary>
        public const int MaxDedupeEntriesPerNode = 4096;
        /// <summary>The bytes of those results per node.</summary>
        public const int MaxDedupeBytesPerNode = 16 * 1024 * 1024;
        /// <summary>Requests of one link that have been accepted and not answered yet.</summary>
        public const int MaxOutstandingRequestsPerLink = 256;
        /// <summary>The longest relative deadline a request may carry (how long the hub may still START it).</summary>
        public const int MaxRequestDeadlineMs = 60_000;

        // ------------------------------------------------------------------ text and ids
        /// <summary>Node ids, realms, run ids, modes, pseudonyms, nonces, lane keys: <see cref="Validate.Id(string,int)"/> text.</summary>
        public const int MaxIdChars = 64;
        /// <summary>A run id. A run's dungeon realm is <c>"dungeon:" + runId</c> (<see cref="RealmIds.Dungeon"/>) and a realm is an id too, so a run id may be at most <see cref="MaxIdChars"/> minus the prefix: every run id the wire accepts yields a realm the wire accepts.</summary>
        public const int MaxRunIdChars = MaxIdChars - 8;
        /// <summary>Character ids, transfer ids, incarnation ids: exactly this many lower-case hexadecimal digits (<see cref="Ids.IsWellFormed"/>).</summary>
        public const int HexIdChars = 32;
        public const int MaxCharacterNameChars = 64;
        /// <summary>Text a player may be shown (the account protocol's own limit, <see cref="AccountLimits.Message"/>).</summary>
        public const int MaxMessageChars = AccountLimits.Message;
        public const int MaxReasonChars = 64;
        /// <summary>The address TEXT of a client as the node saw it (an unauthenticated hint).</summary>
        public const int MaxClaimedIpChars = 64;
        public const int MaxReportDetailChars = 256;
        public const int MaxVoidedLeaseChars = 256;
        public const int MaxBuildIdChars = 64;

        // ------------------------------------------------------------------ records and saves (derived from the persistence policy)
        public const int MaxSectionNameChars = CharacterRules.MaxSectionNameChars;
        /// <summary>UTF-8 bytes of one section.</summary>
        public const int MaxSectionBytes = SectionPolicy.DefaultMaxSectionBytes;
        /// <summary>UTF-8 bytes of one save.</summary>
        public const int MaxSaveBytes = SectionPolicy.DefaultMaxSaveBytes;
        /// <summary>UTF-8 bytes of the sections of one character.</summary>
        public const int MaxRecordBytes = SectionPolicy.DefaultMaxCharacterBytes;
        public const int MaxSectionsPerSave = SectionPolicy.DefaultMaxSectionsPerSave;
        /// <summary>Distinct sections one character may hold (the persistence policy's own cap: a record the providers accept must be one the link can carry).</summary>
        public const int MaxSectionsPerRecord = SectionPolicy.DefaultMaxSectionsPerCharacter;
        public const int MaxSaveManyItems = SectionPolicy.DefaultMaxSaveManyCharacters;

        // ------------------------------------------------------------------ report, policy, runs
        public const int MaxReportSessions = 4096;
        public const int MaxReportRuns = 256;
        public const int MaxRunMembers = 16;
        public const int MaxBannedPseudonyms = 1024;
        /// <summary>The most players a run may be allocated for (a PLACEHOLDER cap on the wire; the hub clamps by its capacity governor).</summary>
        public const int MaxRunPlayers = 64;
        /// <summary>A share key or a preset key: <see cref="Validate.Id(string,int)"/> text (letters, digits and <c>- _ : .</c>).</summary>
        public const int MaxRunKeyChars = 64;
        /// <summary>A node's strike weight for one client, in thousandths (10,000 = 10 strikes): a node cannot make one message worth more.</summary>
        public const int MaxViolationWeightMilli = 10_000;

        // ------------------------------------------------------------------ numbers
        /// <summary>Any duration on the wire (a lease's remaining life, a ticket's, a drain grace): 24 hours.</summary>
        public const long MaxDurationMs = 24L * 60 * 60 * 1000;
        public const int MaxLoadPlayers = 1_000_000;
        public const int MaxLoadRuns = 100_000;
        public const int MaxTickMsP99 = 600_000;
        public const int MaxQueueDepth = 100_000_000;
        public const int MaxCapacity = 1_000_000;
    }
}
#endif
