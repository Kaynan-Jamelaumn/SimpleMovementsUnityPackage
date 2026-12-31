using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// The definitions of things made while the game runs, inside a character's record. A forged dagger remembers its parts and how each was worked: more than a hundred thousand characters, and the record has room
    /// for 256 KiB (<see cref="SectionPolicy.DefaultMaxSectionBytes"/>) - the second one did not fit, and the bag was not saved any more. Packed, a definition takes about a fifth.
    /// <para>What is not packed is read as it is: every record written before, and every bag that is small (see <see cref="PackAbove"/>).</para>
    /// </summary>
    public static class DefinitionText
    {
        /// <summary>A bag whose record is longer than this (characters) has its definitions packed; a shorter one is written as ever.</summary>
        public const int PackAbove = 64 * 1024;
        /// <summary>The most bytes one definition, and all of one record together, may unpack to: a damaged record must not make the server build a giant.</summary>
        public const int MostOfOne = 2 * 1024 * 1024, MostOfAll = 16 * 1024 * 1024;

        private const string Mark = "packed:";
        /// <summary>Shorter ones are not worth it.</summary>
        private const int Short = 1024;

        // A bag is captured at every sale, drop and pickup, and what lies in it hardly ever changes: what was packed is remembered by its own text (length and fingerprint).
        private const int Remembered = 256;
        private static readonly Dictionary<(int length, ulong print), string> known = new Dictionary<(int, ulong), string>();

        /// <summary>The definition, packed when that makes it shorter.</summary>
        public static string Pack(string definition)
        {
            if (definition == null || definition.Length < Short || definition.StartsWith(Mark, StringComparison.Ordinal))
                return definition;
            (int, ulong) print = (definition.Length, Fingerprint(definition));
            if (known.TryGetValue(print, out string packed))
                return packed;
            packed = Mark + Convert.ToBase64String(Deflate(definition));
            if (packed.Length >= definition.Length)
                packed = definition;
            if (known.Count >= Remembered)
                known.Clear();
            known[print] = packed;
            return packed;
        }

        /// <summary>The definition as it was before <see cref="Pack"/>. Null when it is damaged or larger than <paramref name="room"/> bytes (what the record may still unpack; it is counted down).</summary>
        public static string Unpack(string stored, ref int room)
        {
            if (stored == null || !stored.StartsWith(Mark, StringComparison.Ordinal))
                return stored;
            try
            {
                string definition = room > 0 ? Inflate(Convert.FromBase64String(stored.Substring(Mark.Length)), Math.Min(MostOfOne, room)) : null;
                if (definition != null)
                    room -= definition.Length;
                return definition;
            }
            catch (Exception e) when (e is FormatException || e is InvalidDataException || e is IOException)
            {
                return null;
            }
        }

        /// <summary>The first byte says how the rest is packed (there is one way so far).</summary>
        private const byte Deflated = 1;

        private static byte[] Deflate(string text)
        {
            byte[] raw = Encoding.UTF8.GetBytes(text);
            using (var packed = new MemoryStream(raw.Length / 4 + 16))
            {
                packed.WriteByte(Deflated);
                using (var z = new DeflateStream(packed, CompressionLevel.Optimal, true))
                    z.Write(raw, 0, raw.Length);
                return packed.ToArray();
            }
        }

        /// <summary>Null when it unpacks to more than <paramref name="most"/> bytes: it is given up there, not followed.</summary>
        private static string Inflate(byte[] packed, int most)
        {
            if (packed.Length < 2 || packed[0] != Deflated)
                return null;
            using (var from = new MemoryStream(packed, 1, packed.Length - 1, false))
            using (var z = new DeflateStream(from, CompressionMode.Decompress))
            using (var raw = new MemoryStream())
            {
                var buffer = new byte[16 * 1024];
                int n;
                while ((n = z.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (raw.Length + n > most)
                        return null;
                    raw.Write(buffer, 0, n);
                }
                return Encoding.UTF8.GetString(raw.GetBuffer(), 0, (int)raw.Length);
            }
        }

        private static ulong Fingerprint(string text)
        {
            ulong h = 14695981039346656037UL; // FNV-1a
            foreach (char c in text)
                h = (h ^ c) * 1099511628211UL;
            return h;
        }
    }
}
