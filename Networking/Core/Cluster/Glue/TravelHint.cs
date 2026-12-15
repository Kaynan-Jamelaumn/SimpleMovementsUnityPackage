#if SM_CLUSTER
using System;
using System.Globalization;
using System.Text;

namespace GameNet.Cluster
{
    /// <summary>
    /// What the destination needs to place a character that arrives from another process: the pose to appear at (a return point for a character that leaves a dungeon), the world cycle and how the run ended. It travels as short TEXT inside the
    /// character record's Location section (committed atomically with the hand-off), so it is versioned (<c>h1</c>), capped, and parsed with the invariant culture whatever the machine's language is. Text that comes out of a database or a hostile node is
    /// data: <see cref="TryParse"/> never throws and refuses everything it does not understand.
    /// <para>Format: <c>h1|x|y|z|yaw|cycle|how</c>, floats written round-trip with the invariant culture, <c>how</c> one of <c>left</c>, <c>completed</c>, <c>failed</c>, <c>empty</c>.</para>
    /// <para>Threading: a plain mutable value; the parse and format functions are pure and thread-safe.</para>
    /// </summary>
    public sealed class TravelHint
    {
        public const string Version = "h1";
        /// <summary>The longest text accepted (a well-formed hint is under 100 characters).</summary>
        public const int MaxChars = 128;
        /// <summary>The biggest coordinate magnitude accepted (a world coordinate far beyond any scene of the game).</summary>
        public const float MaxCoordinate = 1_000_000f;
        public const int MinCycle = -1;
        public const int MaxCycle = 1_000_000_000;

        public float X, Y, Z, Yaw;
        /// <summary>The world cycle the character left the open world in (-1: none).</summary>
        public int Cycle = -1;
        public RunEndKind How = RunEndKind.Left;

        public TravelHint()
        {
        }

        public TravelHint(float x, float y, float z, float yaw, int cycle, RunEndKind how)
        {
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
            Cycle = cycle;
            How = how;
        }

        /// <summary>Is every number in range (finite, within <see cref="MaxCoordinate"/>, a legal cycle, a named end)?</summary>
        public bool IsValid() => Finite(X) && Finite(Y) && Finite(Z) && Finite(Yaw) && Cycle >= MinCycle && Cycle <= MaxCycle && HowName(How) != null;

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && v >= -MaxCoordinate && v <= MaxCoordinate;

        private static string HowName(RunEndKind how)
        {
            switch (how)
            {
                case RunEndKind.Left: return "left";
                case RunEndKind.Completed: return "completed";
                case RunEndKind.Failed: return "failed";
                case RunEndKind.Empty: return "empty";
                default: return null;
            }
        }

        private static bool TryHow(string text, out RunEndKind how)
        {
            switch (text)
            {
                case "left": how = RunEndKind.Left; return true;
                case "completed": how = RunEndKind.Completed; return true;
                case "failed": how = RunEndKind.Failed; return true;
                case "empty": how = RunEndKind.Empty; return true;
                default: how = RunEndKind.Left; return false;
            }
        }

        /// <summary>The text form. An invalid hint (NaN, out of range) is written as the neutral hint at the origin rather than as text that would not parse back.</summary>
        public string ToText()
        {
            TravelHint h = IsValid() ? this : new TravelHint();
            var sb = new StringBuilder(64);
            sb.Append(Version).Append('|');
            sb.Append(h.X.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            sb.Append(h.Y.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            sb.Append(h.Z.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            sb.Append(h.Yaw.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            sb.Append(h.Cycle.ToString(CultureInfo.InvariantCulture)).Append('|');
            sb.Append(HowName(h.How));
            return sb.ToString();
        }

        public override string ToString() => ToText();

        /// <summary>Reads a hint. False (and a neutral hint) for null, empty, too long, another version, the wrong number of fields, a number that is not plain ASCII, not finite or out of range. Never throws.</summary>
        public static bool TryParse(string text, out TravelHint hint)
        {
            hint = new TravelHint();
            try
            {
                if (string.IsNullOrEmpty(text) || text.Length > MaxChars)
                    return false;
                string[] parts = text.Split('|');
                if (parts.Length != 7 || !string.Equals(parts[0], Version, StringComparison.Ordinal))
                    return false;
                if (!TryFloat(parts[1], out float x) || !TryFloat(parts[2], out float y) || !TryFloat(parts[3], out float z) || !TryFloat(parts[4], out float yaw))
                    return false;
                if (!TryInt(parts[5], out int cycle) || cycle < MinCycle || cycle > MaxCycle)
                    return false;
                if (!TryHow(parts[6], out RunEndKind how))
                    return false;
                var h = new TravelHint(x, y, z, yaw, cycle, how);
                if (!h.IsValid())
                    return false;
                hint = h;
                return true;
            }
            catch (Exception)
            {
                hint = new TravelHint();
                return false;
            }
        }

        private static bool PlainNumberChars(string s, bool allowFraction)
        {
            if (s.Length == 0 || s.Length > 16)
                return false;
            foreach (char c in s)
            {
                bool ok = (c >= '0' && c <= '9') || c == '-' || c == '+' || (allowFraction && (c == '.' || c == 'e' || c == 'E'));
                if (!ok)
                    return false;
            }
            return true;
        }

        private static bool TryFloat(string s, out float v)
        {
            v = 0f;
            if (!PlainNumberChars(s, true))
                return false;
            if (!float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return false;
            return Finite(v);
        }

        private static bool TryInt(string s, out int v)
        {
            v = 0;
            return PlainNumberChars(s, false) && int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v);
        }
    }
}
#endif
