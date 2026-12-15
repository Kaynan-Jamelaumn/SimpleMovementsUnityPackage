using System;

namespace GameNet.Persistence
{
    /// <summary>
    /// Checks the BYTES of a kept injury state (<c>InjuryController.CaptureSave</c>, format version 1) before the game's own reader is given them. The injury reader already refuses a truncated stream and a count over 4096, but it takes whatever
    /// the stream says otherwise: a part count of 4096 with 4096 ids, strings of any length, a condition of NaN or 1e30, trailing garbage. This walks the same layout with hard limits, never throws, allocates nothing, and reports the first problem.
    /// <para>The layout (all little-endian, strings are a 7-bit-encoded byte length and UTF-8 bytes, as <c>BinaryWriter</c> writes them):</para>
    /// <code>
    /// byte version = 1
    /// int32 parts          { string id; float32 condition; byte lost (0|1); string lostWith }
    /// int32 injuries       { string part; string type; byte stage; byte side; float32 age, untreated, bleedTime, heal; byte flags;
    ///                        float32 bandage, healMultiplier, impairmentReduction; string label; byte form }
    /// int32 immunities     { string id; float32 secondsLeft }
    /// </code>
    /// KEEP IN STEP with <c>Essentials/Combat/Injuries/InjuryController.Snapshot.cs</c> (<c>CaptureSave</c>/<c>RestoreSave</c>): a change of that layout needs a new version byte there and here (the tests carry a writer of the layout; a state the game wrote must always pass).
    /// </summary>
    public static class InjurySaveShape
    {
        public const byte Version = 1;
        public const int MaxBytes = 96 * 1024;
        public const int MaxParts = 256;
        public const int MaxInjuries = 1024;
        public const int MaxImmunities = 256;
        public const int MaxIdBytes = 96;
        public const int MaxLabelBytes = 512;
        /// <summary>Times and amounts in the state are game seconds and condition points: far inside this; anything beyond is garbage.</summary>
        public const float MaxMagnitude = 1e9f;

        private struct Cursor
        {
            public byte[] Data;
            public int At;
            public string Problem;

            public bool Fail(string what)
            {
                Problem = what + " (at byte " + At + ")";
                return false;
            }

            public bool Byte(out byte b)
            {
                b = 0;
                if (At >= Data.Length)
                    return Fail("the state ends early");
                b = Data[At++];
                return true;
            }

            public bool Count(int max, string what, out int n)
            {
                n = 0;
                if (At + 4 > Data.Length)
                    return Fail("the state ends early");
                n = Data[At] | (Data[At + 1] << 8) | (Data[At + 2] << 16) | (Data[At + 3] << 24);
                At += 4;
                if (n < 0 || n > max)
                    return Fail("too many " + what + " (" + n + ")");
                return true;
            }

            public bool Float(string what)
            {
                if (At + 4 > Data.Length)
                    return Fail("the state ends early");
                float f = BitConverter.ToSingle(Data, At);
                At += 4;
                if (float.IsNaN(f) || float.IsInfinity(f) || f > MaxMagnitude || f < -MaxMagnitude)
                    return Fail(what + " is not a sane number");
                return true;
            }

            public bool Bool(string what)
            {
                if (!Byte(out byte b))
                    return false;
                if (b > 1)
                    return Fail(what + " is not a flag");
                return true;
            }

            public bool Text(int maxBytes, string what)
            {
                // the 7-bit length: at most 5 bytes, and a value we bound before reading anything
                long length = 0;
                int shift = 0;
                for (int k = 0; k < 5; k++)
                {
                    if (!Byte(out byte b))
                        return false;
                    length |= (long)(b & 0x7f) << shift;
                    shift += 7;
                    if ((b & 0x80) == 0)
                        break;
                    if (k == 4)
                        return Fail(what + " has a malformed length");
                }
                if (length > maxBytes)
                    return Fail(what + " is too long (" + length + " bytes)");
                if (At + length > Data.Length)
                    return Fail("the state ends early");
                At += (int)length;
                return true;
            }
        }

        public static bool Validate(byte[] data, out string problem)
        {
            problem = "";
            if (data == null || data.Length < 13)
            {
                problem = "too short";
                return false;
            }
            if (data.Length > MaxBytes)
            {
                problem = "longer than " + MaxBytes + " bytes";
                return false;
            }
            var c = new Cursor { Data = data, At = 0, Problem = "" };
            bool ok = Walk(ref c);
            if (!ok)
                problem = c.Problem;
            return ok;
        }

        private static bool Walk(ref Cursor c)
        {
            if (!c.Byte(out byte version))
                return false;
            if (version != Version)
                return c.Fail("format version " + version + " is not " + Version);
            if (!c.Count(MaxParts, "body parts", out int parts))
                return false;
            for (int k = 0; k < parts; k++)
            {
                if (!c.Text(MaxIdBytes, "a part id") || !c.Float("a condition") || !c.Bool("a lost flag") || !c.Text(MaxIdBytes, "a lost-with id"))
                    return false;
            }
            if (!c.Count(MaxInjuries, "injuries", out int injuries))
                return false;
            for (int k = 0; k < injuries; k++)
            {
                if (!c.Text(MaxIdBytes, "an injury's part") || !c.Text(MaxIdBytes, "an injury type"))
                    return false;
                if (!c.Byte(out _) || !c.Byte(out _))
                    return false; // stage, side (the game clamps and maps them; an unknown side is just "none")
                if (!c.Float("an age") || !c.Float("untreated time") || !c.Float("bleed time") || !c.Float("heal progress"))
                    return false;
                if (!c.Byte(out _))
                    return false; // flags
                if (!c.Float("a bandage value") || !c.Float("a heal multiplier") || !c.Float("an impairment reduction"))
                    return false;
                if (!c.Text(MaxLabelBytes, "a treatment label") || !c.Byte(out _))
                    return false; // form
            }
            if (!c.Count(MaxImmunities, "immunities", out int immune))
                return false;
            for (int k = 0; k < immune; k++)
                if (!c.Text(MaxIdBytes, "an immunity id") || !c.Float("an immunity time"))
                    return false;
            if (c.At != c.Data.Length)
                return c.Fail("trailing bytes after the state");
            return true;
        }
    }
}
