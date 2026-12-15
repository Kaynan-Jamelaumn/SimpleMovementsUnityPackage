using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.AntiCheat
{
    /// <summary>
    /// Writes JSON without a JSON library (none is allowed in the Unity build): every string is quoted and escaped (quotes, backslashes, control characters, the characters that forge log lines or reverse text,
    /// lone surrogates) and bounded, every number uses the invariant culture (a Turkish or Brazilian machine must not write "4,5"), and nothing can break the structure.
    /// The backslash sequences are built from character codes on purpose, so no tool that edits this file can turn one of them into a raw character.
    /// </summary>
    internal static class EvidenceJson
    {
        private const string Hex = "0123456789abcdef";

        /// <summary>True for a character that must be written as an escape: control characters, DEL, C1 controls, line and paragraph separators, the BOM, zero-width and direction-changing characters.</summary>
        public static bool NeedsEscape(char c)
        {
            if (c < 0x20 || c == 0x7f || (c >= 0x80 && c < 0xa0))
                return true;
            if (c == 0x2028 || c == 0x2029 || c == 0xfeff || c == 0x00ad)
                return true;
            if ((c >= 0x200b && c <= 0x200f) || (c >= 0x202a && c <= 0x202e) || (c >= 0x2060 && c <= 0x2064) || (c >= 0x2066 && c <= 0x2069))
                return true;
            return false;
        }

        private static void AppendUnicodeEscape(StringBuilder sb, int c)
        {
            sb.Append((char)92).Append('u');
            sb.Append(Hex[(c >> 12) & 15]).Append(Hex[(c >> 8) & 15]).Append(Hex[(c >> 4) & 15]).Append(Hex[c & 15]);
        }

        // how many output characters value[i] needs, and how many input characters it consumes (2 for a valid surrogate pair)
        private static int Need(string value, int i, out int consumed)
        {
            char c = value[i];
            consumed = 1;
            if (c == '"' || c == (char)92)
                return 2;
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                consumed = 2;
                return 2;
            }
            if (char.IsSurrogate(c) || NeedsEscape(c))
                return 6;
            return 1;
        }

        /// <summary>
        /// Appends <paramref name="value"/> as a JSON string (with the quotes). At most <paramref name="maxOutputChars"/> characters of ESCAPED content are written: a cut ends with three dots and never splits an
        /// escape or a surrogate pair. Null becomes an empty string.
        /// </summary>
        public static void AppendString(StringBuilder sb, string value, int maxOutputChars)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(value))
            {
                int budget = Math.Max(8, maxOutputChars);
                int total = 0;
                for (int i = 0; i < value.Length;)
                {
                    total += Need(value, i, out int used);
                    i += used;
                    if (total > budget)
                        break;
                }
                bool cut = total > budget;
                int limit = cut ? budget - 3 : budget; // a cut text keeps room for the three dots
                int written = 0;
                for (int i = 0; i < value.Length;)
                {
                    int need = Need(value, i, out int used);
                    if (written + need > limit)
                        break;
                    char c = value[i];
                    if (c == '"' || c == (char)92)
                        sb.Append((char)92).Append(c);
                    else if (used == 2)
                        sb.Append(c).Append(value[i + 1]);
                    else if (char.IsSurrogate(c))
                        AppendUnicodeEscape(sb, 0xfffd); // a lone surrogate would make the line invalid UTF-8
                    else if (NeedsEscape(c))
                        AppendUnicodeEscape(sb, c);
                    else
                        sb.Append(c);
                    written += need;
                    i += used;
                }
                if (cut)
                    sb.Append("...");
            }
            sb.Append('"');
        }

        public static void AppendLong(StringBuilder sb, long v) => sb.Append(v.ToString(CultureInfo.InvariantCulture));

        /// <summary>A JSON number with at most three decimals; NaN and infinity (not representable) become null.</summary>
        public static void AppendNumber(StringBuilder sb, double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
            {
                sb.Append("null");
                return;
            }
            double r = Math.Round(v, 3);
            if (r == 0.0)
                r = 0.0; // never "-0"
            sb.Append(r.ToString("R", CultureInfo.InvariantCulture));
        }

        public static void AppendBool(StringBuilder sb, bool v) => sb.Append(v ? "true" : "false");
    }

    /// <summary>One merged piece of evidence in a subject's ring. Mutable and private to the engine (an operator gets copies).</summary>
    internal sealed class EvidenceEntry
    {
        public long Id;
        public long FirstMs;
        public long LastMs;
        public long FirstUnixMs;
        public long LastUnixMs;
        public ScoreComponent Component;
        public string Reason;
        public string Key;
        public string Detail;
        public string Origin;
        public int Count;
        public double Weight;
        public double Score;
        public AntiCheatAction Action;
        public bool Applied;
        public int Bytes;

        public static int EstimateBytes(string reason, string key, string detail, string origin) =>
            96 + 2 * ((reason == null ? 0 : reason.Length) + (key == null ? 0 : key.Length) + (detail == null ? 0 : detail.Length) + (origin == null ? 0 : origin.Length));
    }

    /// <summary>A bounded ring of evidence per subject: at most N entries and B bytes, the oldest dropped first. The newest entries are merged when the same thing repeats, so a flood cannot push the one useful record out.</summary>
    internal sealed class EvidenceRing
    {
        private readonly EvidenceEntry[] items;
        private readonly int maxBytes;
        private int head; // index of the next slot to write
        private int count;
        private int bytes;

        public EvidenceRing(int maxEntries, int maxBytes)
        {
            items = new EvidenceEntry[Math.Max(1, maxEntries)];
            this.maxBytes = Math.Max(256, maxBytes);
        }

        public int Count => count;

        public int Bytes => bytes;

        /// <summary>The i-th newest entry (0 = newest), or null.</summary>
        public EvidenceEntry Newest(int i)
        {
            if (i < 0 || i >= count)
                return null;
            int idx = head - 1 - i;
            while (idx < 0)
                idx += items.Length;
            return items[idx % items.Length];
        }

        /// <summary>A recent entry (one of the newest four) about the same thing, still inside the merge window.</summary>
        public EvidenceEntry FindMergeable(ScoreComponent component, string reason, string key, long nowMs, long windowMs)
        {
            int look = Math.Min(4, count);
            for (int i = 0; i < look; i++)
            {
                EvidenceEntry e = Newest(i);
                if (e == null)
                    continue;
                if (e.Component == component && string.Equals(e.Reason, reason, StringComparison.Ordinal) && string.Equals(e.Key, key, StringComparison.Ordinal) && nowMs - e.LastMs <= windowMs && nowMs >= e.LastMs)
                    return e;
            }
            return null;
        }

        public void Add(EvidenceEntry e)
        {
            if (e.Bytes <= 0)
                e.Bytes = EvidenceEntry.EstimateBytes(e.Reason, e.Key, e.Detail, e.Origin);
            if (e.Bytes > maxBytes)
            {
                // one entry bigger than the whole budget: keep its shape, drop its text
                e.Detail = "";
                e.Key = null;
                e.Bytes = EvidenceEntry.EstimateBytes(e.Reason, null, "", e.Origin);
                if (e.Bytes > maxBytes)
                    e.Bytes = maxBytes;
            }
            while (count > 0 && (count >= items.Length || bytes + e.Bytes > maxBytes))
                DropOldest();
            items[head] = e;
            head = (head + 1) % items.Length;
            count++;
            bytes += e.Bytes;
        }

        public void Clear()
        {
            for (int i = 0; i < items.Length; i++)
                items[i] = null;
            head = 0;
            count = 0;
            bytes = 0;
        }

        private void DropOldest()
        {
            int idx = head - count;
            while (idx < 0)
                idx += items.Length;
            idx %= items.Length;
            EvidenceEntry old = items[idx];
            items[idx] = null;
            if (old != null)
                bytes -= old.Bytes;
            count--;
        }

        /// <summary>Oldest to newest.</summary>
        public void CopyTo(List<EvidenceEntry> into)
        {
            for (int i = count - 1; i >= 0; i--)
                into.Add(Newest(i));
        }
    }

    /// <summary>Builds the evidence JSON line. One line, no raw control characters, never longer than the limit, always valid JSON whatever the input.</summary>
    internal static class EvidenceLine
    {
        [ThreadStatic]
        private static StringBuilder cached;

        private static StringBuilder Rent(int capacity)
        {
            StringBuilder sb = cached;
            cached = null;
            if (sb == null)
                sb = new StringBuilder(Math.Min(capacity + 64, 16_384));
            else
                sb.Length = 0;
            return sb;
        }

        private static string Return(StringBuilder sb)
        {
            string s = sb.ToString();
            if (sb.Capacity <= 32_768)
                cached = sb;
            return s;
        }

        public static string Build(
            int maxChars, long id, long unixMs, AntiCheatMode mode, string subject, DetectorId detector, ScoreComponent component, AntiCheatAction action, bool applied,
            string reason, double score, double componentScore, string origin, string banId, long connKey, string detail, int count, int detailMaxChars, List<EvidenceEntry> recent)
        {
            StringBuilder sb = Rent(maxChars);
            sb.Append("{\"v\":1,\"id\":");
            EvidenceJson.AppendLong(sb, id);
            sb.Append(",\"ts\":");
            EvidenceJson.AppendLong(sb, unixMs);
            sb.Append(",\"mode\":");
            EvidenceJson.AppendString(sb, AntiCheatNames.Mode(mode), 16);
            sb.Append(",\"subject\":");
            EvidenceJson.AppendString(sb, subject, 96);
            sb.Append(",\"detector\":");
            EvidenceJson.AppendString(sb, AntiCheatNames.Detector(detector), 24);
            sb.Append(",\"component\":");
            EvidenceJson.AppendString(sb, detector == DetectorId.Operator ? "operator" : AntiCheatNames.Component(component), 24);
            sb.Append(",\"action\":");
            EvidenceJson.AppendString(sb, AntiCheatNames.Action(action), 16);
            sb.Append(",\"applied\":");
            EvidenceJson.AppendBool(sb, applied);
            sb.Append(",\"reason\":");
            EvidenceJson.AppendString(sb, reason, 48);
            sb.Append(",\"score\":");
            EvidenceJson.AppendNumber(sb, score);
            sb.Append(",\"component_score\":");
            EvidenceJson.AppendNumber(sb, componentScore);
            sb.Append(",\"count\":");
            EvidenceJson.AppendLong(sb, count);
            if (connKey != 0)
            {
                sb.Append(",\"conn\":");
                EvidenceJson.AppendLong(sb, connKey);
            }
            if (!string.IsNullOrEmpty(origin))
            {
                sb.Append(",\"origin\":");
                EvidenceJson.AppendString(sb, origin, 48);
            }
            if (!string.IsNullOrEmpty(banId))
            {
                sb.Append(",\"ban_id\":");
                EvidenceJson.AppendString(sb, banId, 24);
            }
            // the free text gets what is left, keeping room for the closing and a few recent entries
            int room = maxChars - sb.Length - 24;
            int detailBudget = Math.Max(8, Math.Min(detailMaxChars, room / 2));
            sb.Append(",\"detail\":");
            EvidenceJson.AppendString(sb, detail, detailBudget);

            if (recent != null && recent.Count > 0)
            {
                sb.Append(",\"recent\":[");
                bool first = true;
                for (int i = recent.Count - 1; i >= 0; i--) // newest first
                {
                    EvidenceEntry e = recent[i];
                    if (e == null)
                        continue;
                    int before = sb.Length;
                    if (!first)
                        sb.Append(',');
                    sb.Append("{\"id\":");
                    EvidenceJson.AppendLong(sb, e.Id);
                    sb.Append(",\"component\":");
                    EvidenceJson.AppendString(sb, AntiCheatNames.Component(e.Component), 24);
                    sb.Append(",\"reason\":");
                    EvidenceJson.AppendString(sb, e.Reason, 48);
                    sb.Append(",\"count\":");
                    EvidenceJson.AppendLong(sb, e.Count);
                    sb.Append(",\"weight\":");
                    EvidenceJson.AppendNumber(sb, e.Weight);
                    sb.Append(",\"ts\":");
                    EvidenceJson.AppendLong(sb, e.LastUnixMs);
                    sb.Append(",\"detail\":");
                    EvidenceJson.AppendString(sb, e.Detail, 80);
                    sb.Append('}');
                    if (sb.Length + 2 > maxChars)
                    {
                        sb.Length = before; // this entry does not fit: stop here, the line stays valid
                        break;
                    }
                    first = false;
                }
                sb.Append(']');
            }
            sb.Append('}');
            if (sb.Length > maxChars)
            {
                // cannot happen with the field bounds above and a limit of at least 640, but never emit a line over the limit: fall back to the core
                sb.Length = 0;
                sb.Append("{\"v\":1,\"id\":");
                EvidenceJson.AppendLong(sb, id);
                sb.Append(",\"truncated\":true}");
            }
            return Return(sb);
        }
    }
}
