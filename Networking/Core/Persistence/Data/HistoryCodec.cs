using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// How a character's sections are packed into one history row (<c>sections_gz</c>): a tiny binary list of (name, text) pairs, gzip-compressed. Decoding is bounded (a
    /// tampered row that expands without limit is refused, not followed) and never throws.
    /// </summary>
    public static class HistoryCodec
    {
        /// <summary>The most a row may expand to (the per-character cap plus framing, with room to spare).</summary>
        public const int MaxDecodedBytes = 8 * 1024 * 1024;
        private const byte Magic = 0x48;
        private const byte Version = 1;

        /// <summary>
        /// Packs the sections when the row can be stored AND read back: neither the unpacked text nor the packed row may exceed <see cref="MaxDecodedBytes"/> (the readers refuse a bigger row, and a log that
        /// holds one could never be opened again). A character that a Stage 1 database made much bigger than schema 2 allows has no history row; its save itself is stored.
        /// </summary>
        public static bool TryEncode(IEnumerable<KeyValuePair<string, string>> sections, out byte[] packed)
        {
            packed = null;
            long raw = 16;
            if (sections != null)
                foreach (KeyValuePair<string, string> kv in sections)
                    if (kv.Value != null)
                    {
                        raw += SectionPolicy.ByteCount(kv.Key) + SectionPolicy.ByteCount(kv.Value) + 10;
                        if (raw > MaxDecodedBytes)
                            return false;
                    }
            byte[] bytes = Encode(sections);
            if (bytes.Length > MaxDecodedBytes)
                return false;
            packed = bytes;
            return true;
        }

        public static byte[] Encode(IEnumerable<KeyValuePair<string, string>> sections)
        {
            var raw = new MemoryStream();
            using (var w = new BinaryWriter(raw, new UTF8Encoding(false), true))
            {
                var list = new List<KeyValuePair<string, string>>();
                if (sections != null)
                    foreach (KeyValuePair<string, string> kv in sections)
                        if (kv.Value != null)
                            list.Add(kv);
                list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key)); // the same state always packs to the same bytes
                w.Write(Magic);
                w.Write(Version);
                w.Write(list.Count);
                foreach (KeyValuePair<string, string> kv in list)
                {
                    w.Write(kv.Key);
                    w.Write(kv.Value);
                }
            }
            var packed = new MemoryStream();
            using (var gz = new GZipStream(packed, CompressionLevel.Fastest, true))
            {
                byte[] bytes = raw.ToArray();
                gz.Write(bytes, 0, bytes.Length);
            }
            return packed.ToArray();
        }

        public static bool TryDecode(byte[] packed, out Dictionary<string, string> sections, out string error)
        {
            sections = null;
            error = "";
            if (packed == null || packed.Length < 4)
            {
                error = "the history row is empty";
                return false;
            }
            try
            {
                var raw = new MemoryStream();
                using (var input = new MemoryStream(packed))
                using (var gz = new GZipStream(input, CompressionMode.Decompress))
                {
                    var buffer = new byte[16 * 1024];
                    int n;
                    while ((n = gz.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (raw.Length + n > MaxDecodedBytes)
                        {
                            error = "the history row expands beyond " + MaxDecodedBytes + " bytes";
                            return false;
                        }
                        raw.Write(buffer, 0, n);
                    }
                }
                raw.Position = 0;
                using (var r = new BinaryReader(raw, new UTF8Encoding(false, true)))
                {
                    if (r.ReadByte() != Magic || r.ReadByte() != Version)
                    {
                        error = "the history row has an unknown format";
                        return false;
                    }
                    int count = r.ReadInt32();
                    if (count < 0 || count > 1024)
                    {
                        error = "the history row claims " + count + " sections";
                        return false;
                    }
                    var result = new Dictionary<string, string>(count, StringComparer.Ordinal);
                    for (int i = 0; i < count; i++)
                    {
                        string name = r.ReadString();
                        string data = r.ReadString();
                        if (!CharacterRules.IsValidSectionName(name) || result.ContainsKey(name))
                        {
                            error = "the history row holds a bad or repeated section name";
                            return false;
                        }
                        result[name] = data;
                    }
                    if (raw.Position != raw.Length)
                    {
                        error = "the history row has trailing data";
                        return false;
                    }
                    sections = result;
                    return true;
                }
            }
            catch (Exception e)
            {
                error = "the history row cannot be read: " + e.Message;
                return false;
            }
        }
    }
}
