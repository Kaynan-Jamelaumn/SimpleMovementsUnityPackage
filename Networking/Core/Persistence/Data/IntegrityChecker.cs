using System;
using System.Collections.Generic;

namespace GameNet.Persistence
{
    /// <summary>Everything the integrity check looks at, gathered by a provider (so every provider is judged by the same rules).</summary>
    public sealed class IntegrityData
    {
        public int SchemaVersion;
        public string DbInstanceId = "";
        public string NameKeyAlgorithm = "";
        public readonly List<AccountRecord> Accounts = new List<AccountRecord>();
        /// <summary>Character headers (no sections).</summary>
        public readonly List<CharacterRecord> Characters = new List<CharacterRecord>();
        /// <summary>The ids of characters that have at least one section row, and how many rows there are in all.</summary>
        public readonly HashSet<string> CharacterIdsWithSections = new HashSet<string>(StringComparer.Ordinal);
        public long SectionRows;
        /// <summary>Character id -> the highest history version stored; and how many history rows there are in all.</summary>
        public readonly Dictionary<string, long> HistoryMaxVersion = new Dictionary<string, long>(StringComparer.Ordinal);
        public long HistoryRows;
        public readonly List<string> DeviceAccountIds = new List<string>();
        public readonly Dictionary<string, long> HostGenerations = new Dictionary<string, long>(StringComparer.Ordinal);
        public long AuditRows;
        public long Nodes;
        public long Runs;
        /// <summary>Characters whose sections are over the size caps (written under Stage 1's wider rules): character id and what is over.</summary>
        public readonly List<KeyValuePair<string, string>> Oversize = new List<KeyValuePair<string, string>>();
    }

    /// <summary>
    /// The invariants of the data, as a pure function over what a provider read: one authority per character (a lease and a hand-off agree), no orphan rows, name keys unique, history never ahead of the
    /// character, bans well formed. It does not repair anything; <c>sm-hub verify-db</c> and the migrator's verify step report what it finds.
    /// </summary>
    public static class IntegrityChecker
    {
        public static IntegrityReport Check(IntegrityData d)
        {
            var report = new IntegrityReport();
            if (d.SchemaVersion != SchemaVersions.Current)
                report.Issue($"the schema version is {d.SchemaVersion}, this build works with {SchemaVersions.Current}");
            if (string.IsNullOrEmpty(d.DbInstanceId))
                report.Issue("the database has no instance id");
            if (!string.IsNullOrEmpty(d.NameKeyAlgorithm) && d.NameKeyAlgorithm != NameKeys.AlgorithmId)
                report.Issue($"the character name keys were made by '{d.NameKeyAlgorithm}', this build computes '{NameKeys.AlgorithmId}': re-key the names (the migrator does it) or uniqueness is only partly enforced");

            var accountIds = new HashSet<string>(StringComparer.Ordinal);
            var accountKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (AccountRecord a in d.Accounts)
            {
                if (!accountIds.Add(a.Id))
                    report.Issue($"account id {a.Id} appears twice");
                if (!accountKeys.Add(a.NameKey))
                    report.Issue($"account name key '{a.NameKey}' is not unique");
                if (a.Banned && string.IsNullOrEmpty(a.BanId))
                    report.Issue($"account {a.Id} is banned but has no ban id");
                if (a.SessionGen < 1)
                    report.Issue($"account {a.Id} has session generation {a.SessionGen} (it starts at 1)");
            }

            var characterKeys = new Dictionary<string, string>(StringComparer.Ordinal);
            var characterIds = new Dictionary<string, long>(StringComparer.Ordinal);
            long live = 0, deleted = 0;
            foreach (CharacterRecord c in d.Characters)
            {
                characterIds[c.Id] = c.Version;
                if (c.IsDeleted) deleted++; else live++;
                if (!accountIds.Contains(c.AccountId))
                    report.Issue($"character {c.Id} belongs to account {c.AccountId}, which does not exist");
                if (c.Version < 1)
                    report.Issue($"character {c.Id} has version {c.Version}");
                if (!c.IsDeleted)
                {
                    if (characterKeys.TryGetValue(c.NameKey, out string other))
                        report.Issue($"characters {other} and {c.Id} share the name key '{c.NameKey}'");
                    else
                        characterKeys[c.NameKey] = c.Id;
                }
                else if (c.Lease != null || c.Transfer != null)
                    report.Issue($"deleted character {c.Id} still has a lease or a hand-off");
                LeaseInfo l = c.Lease;
                if (l != null)
                {
                    if (l.Host == null || string.IsNullOrEmpty(l.Host.ServerId))
                        report.Issue($"character {c.Id} has a lease without a host");
                    else if (d.HostGenerations.TryGetValue(l.Host.ServerId, out long generation) && l.Host.Generation > generation)
                        report.Issue($"character {c.Id} is leased to generation {l.Host.Generation} of {l.Host.ServerId}, which only ever reached {generation}");
                    if (l.Epoch != c.Epoch)
                        report.Issue($"character {c.Id}: lease epoch {l.Epoch} differs from its epoch {c.Epoch}");
                    if (l.State == LeaseState.InTransit && c.Transfer == null)
                        report.Issue($"character {c.Id} is in transit but has no transfer");
                    if (l.State == LeaseState.Active && c.Transfer != null)
                        report.Issue($"character {c.Id} is active but has a transfer pending");
                }
                else if (c.Transfer != null)
                    report.Issue($"character {c.Id} has a transfer pending but no lease");
                if (c.Transfer != null)
                {
                    if (c.Transfer.State == TransferState.None || c.Transfer.State == TransferState.Accepted || c.Transfer.State == TransferState.Aborted)
                        report.Issue($"character {c.Id}: the pending transfer {c.Transfer.Id} is in state {c.Transfer.State}");
                    if (c.Transfer.Version != c.Version)
                        report.Issue($"character {c.Id}: the transfer was made at version {c.Transfer.Version} but the character is at {c.Version}");
                }
                if (c.LastTransfer != null && c.LastTransfer.State != TransferState.Accepted && c.LastTransfer.State != TransferState.Aborted)
                    report.Issue($"character {c.Id}: the last transfer {c.LastTransfer.Id} is in state {c.LastTransfer.State}");
            }

            foreach (string id in d.CharacterIdsWithSections)
                if (!characterIds.ContainsKey(id))
                    report.Issue($"sections of character {id} remain, but the character does not exist");
            foreach (KeyValuePair<string, long> kv in d.HistoryMaxVersion)
            {
                if (!characterIds.TryGetValue(kv.Key, out long version))
                    report.Issue($"history of character {kv.Key} remains, but the character does not exist");
                else if (kv.Value > version)
                    report.Issue($"history of character {kv.Key} reaches version {kv.Value}, the character is at {version}");
            }
            foreach (string accountId in d.DeviceAccountIds)
                if (!accountIds.Contains(accountId))
                    report.Issue($"a device token belongs to account {accountId}, which does not exist");

            foreach (KeyValuePair<string, string> o in d.Oversize)
                report.Warn($"character {o.Key} is over the size caps ({o.Value}): it can be saved and made smaller, not bigger");
            report.Counts["accounts"] = d.Accounts.Count;
            report.Counts["characters"] = live;
            report.Counts["characters.deleted"] = deleted;
            report.Counts["sections"] = d.SectionRows;
            report.Counts["history"] = d.HistoryRows;
            report.Counts["devices"] = d.DeviceAccountIds.Count;
            report.Counts["audit"] = d.AuditRows;
            report.Counts["hosts"] = d.HostGenerations.Count;
            report.Counts["nodes"] = d.Nodes;
            report.Counts["runs"] = d.Runs;
            return report;
        }
    }
}
