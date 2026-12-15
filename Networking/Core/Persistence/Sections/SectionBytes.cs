using System;

namespace GameNet.Persistence
{
    /// <summary>
    /// A binary state (the injury save is a few KiB of <c>BinaryWriter</c> output) kept as the TEXT a character record holds: strict base64, bounded BEFORE it is decoded. Decoding never throws and never allocates more than
    /// <c>maxBytes</c>; whitespace, a missing pad or a character outside the alphabet is refused (<see cref="Convert.FromBase64String"/> would quietly skip some of it).
    /// </summary>
    public static class SectionBytes
    {
        /// <summary>The text for <paramref name="data"/>; null when it is null or longer than <paramref name="maxBytes"/> (a state that big is a bug, and is not written).</summary>
        public static string Encode(byte[] data, int maxBytes)
        {
            if (data == null || data.Length > maxBytes)
                return null;
            return Convert.ToBase64String(data);
        }

        /// <summary>The characters of the base64 text of <paramref name="maxBytes"/> bytes.</summary>
        public static int MaxChars(int maxBytes) => maxBytes <= 0 ? 0 : (int)Math.Min(int.MaxValue, 4L * ((maxBytes + 2L) / 3L));

        public static bool TryDecode(string text, int maxBytes, out byte[] data, out string problem)
        {
            data = null;
            problem = "";
            if (string.IsNullOrEmpty(text))
            {
                problem = "empty";
                return false;
            }
            if (text.Length > MaxChars(maxBytes))
            {
                problem = "longer than " + maxBytes + " bytes";
                return false;
            }
            if (text.Length % 4 != 0)
            {
                problem = "not whole base64 groups";
                return false;
            }
            int pad = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool alphabet = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/';
                if (alphabet)
                {
                    if (pad > 0)
                    {
                        problem = "data after the padding";
                        return false;
                    }
                    continue;
                }
                if (c == '=' && i >= text.Length - 2)
                {
                    pad++;
                    continue;
                }
                problem = "a character outside the base64 alphabet";
                return false;
            }
            try
            {
                byte[] bytes = Convert.FromBase64String(text);
                if (bytes.Length > maxBytes)
                {
                    problem = "longer than " + maxBytes + " bytes";
                    return false;
                }
                data = bytes;
                return true;
            }
            catch (FormatException)
            {
                problem = "not base64";
                return false;
            }
        }
    }
}
