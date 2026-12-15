using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameNet.Persistence
{
    /// <summary>
    /// The "skeleton" of a name: what is left when everything that only changes how the name LOOKS is removed, so that names a human cannot tell apart have the same skeleton
    /// (<c>Admin</c>, <c>admin</c>, <c>ADMIN</c>, <c>Adm1n</c>, <c>\u0410dmin</c> with a Cyrillic A, <c>\uFF21\uFF44\uFF4D\uFF49\uFF4E</c> in full-width letters, <c>\u00C4dmin</c>, <c>a d m i n</c>, <c>ad_min</c>, <c>admin</c> with a zero-width
    /// space inside all become <c>admln</c>).
    /// <para>The steps, in this order, one character at a time: full-width letters become ordinary ones; the capital Greek and Cyrillic letters that are drawn like a Latin capital are mapped by shape
    /// (<c>\u0397</c> is an H, whatever its lower case is); the text is lower-cased (invariant); Latin letters with a diacritic lose it (a hand-written table: <c>string.Normalize</c> is not reliable on every
    /// player platform), <c>\u00DF \u00E6 \u0153 \u00F8 \u0111 \u00F0 \u00FE \u0142</c> become their usual spelling; lower-case Cyrillic and Greek letters and Latin small capitals that are drawn like a Latin letter become that letter;
    /// mathematical alphanumerics (<c>\u1D400 \u1D538 \u1D4D0 ...</c>) become their plain letter or digit; the digits and symbols people use as letters become those letters (<c>0 o</c>, <c>1 l</c>, <c>3 e</c>, <c>4 a</c>, <c>5 s</c>,
    /// <c>7 t</c>, <c>@ a</c>, <c>$ s</c>, <c>! l</c>, <c>| l</c>, <c>+ t</c>); every character that is neither a letter nor a digit afterwards (spaces, hyphens, apostrophes, dots, underscores, combining marks, zero-width and
    /// direction characters, emoji) is dropped; finally <c>i</c> becomes <c>l</c> (an <c>I</c>, an <c>l</c> and a <c>1</c> are the same shape in many fonts).</para>
    /// <para>It is a BEST EFFORT, not a proof: it covers the lookalikes of the three alphabets a Latin-script game is attacked with (Latin, Cyrillic, Greek) and the usual tricks, and
    /// <see cref="ReservedNames"/> relies on it only for a short, fixed list. Letters of other scripts stay as they are (lower-cased), so names in Chinese, Hangul or Arabic keep their own identity.</para>
    /// <para>Pure and total: it never throws, never allocates more than a few times the input, and looks at no more than <see cref="MaxInput"/> characters (a name is far shorter; the caller checks the length).
    /// The persistence layer uses it as the uniqueness key of a character name.</para>
    /// </summary>
    public static class NameSkeleton
    {
        /// <summary>The most characters looked at (a name is at most a few dozen; anything longer is somebody else's problem and is cut here so that this stays cheap).</summary>
        public const int MaxInput = 256;

        // Latin-1 Supplement and Latin Extended-A/B (U+00C0..U+024F), then Latin Extended Additional (U+1E00..U+1EFF): the base letter of a letter with a diacritic ('.' = nothing to do).
        private const int LatinLow = 0xC0;
        private const string LatinTable =
            "aaaaaa.ceeeeiiii.nooooo..uuuuy..aaaaaa.ceeeeiiii.nooooo..uuuuy.yaaaaaaccccccccdd..eeeeeeeeeegggggggg" +
            "hh..iiiiiiiii...jjkk.llllll....nnnnnn...oooooo..rrrrrrsssssssstttt..uuuuuuuuuuuuwwyyyzzzzzz........." +
            "........................oo.............uu............................aaiioouuuuuuuuuu.aaaa....ggkkoo" +
            "oo..j...gg..nnaa....aaaaeeeeiiiioooorrrruuuusstt..hh......aaeeooooooooyy............................";
        private const int AdditionalLow = 0x1E00;
        private const string AdditionalTable =
            "aabbbbbbccddddddddddeeeeeeeeeeffgghhhhhhhhhhiiiikkkkkkllllllllmmmmmmnnnnnnnnoooooooopppprrrrrrrrssss" +
            "ssssssttttttttuuuuuuuuuuvvvvwwwwwwwwwwxxxxyyzzzzzzhtwy......aaaaaaaaaaaaaaaaaaaaaaaaeeeeeeeeeeeeeeee" +
            "iiiioooooooooooooooooooooooouuuuuuuuuuuuuuyyyyyyyy......";

        /// <summary>The skeleton of <paramref name="name"/> (empty for null or empty). Lower-case ASCII letters and digits, plus the lower-case letters of other scripts.</summary>
        public static string Of(string name)
        {
            if (string.IsNullOrEmpty(name))
                return "";
            int n = Math.Min(name.Length, MaxInput);
            var sb = new StringBuilder(n);
            for (int i = 0; i < n; i++)
            {
                char c = name[i];
                if (char.IsHighSurrogate(c) && i + 1 < n && char.IsLowSurrogate(name[i + 1]))
                {
                    AppendAstral(sb, char.ConvertToUtf32(c, name[i + 1]));
                    i++;
                    continue;
                }
                AppendBmp(sb, c);
            }
            return sb.ToString();
        }

        private static void AppendAstral(StringBuilder sb, int cp)
        {
            if (cp >= 0x1D400 && cp <= 0x1D6A3)
                AppendAscii(sb, (char)('a' + (cp - 0x1D400) % 52 % 26)); // mathematical bold, italic, script, fraktur, double-struck, sans-serif, monospace: 52 letters each
            else if (cp >= 0x1D7CE && cp <= 0x1D7FF)
                AppendAscii(sb, (char)('0' + (cp - 0x1D7CE) % 10)); // mathematical digits
            // anything else outside the BMP (emoji, symbols) is dropped
        }

        private static void AppendBmp(StringBuilder sb, char c)
        {
            if (c >= 0xFF01 && c <= 0xFF5E)
                c = (char)(c - 0xFEE0); // full-width forms are the ASCII characters
            if (c < 0x80)
            {
                AppendAscii(sb, char.ToLowerInvariant(c));
                return;
            }
            char shape = CapitalByShape(c);
            if (shape != '\0')
            {
                AppendAscii(sb, shape);
                return;
            }
            char lower = char.ToLowerInvariant(c);
            if (lower < 0x80)
            {
                AppendAscii(sb, lower); // e.g. the Kelvin sign
                return;
            }
            string mapped = Fold(lower);
            if (mapped != null)
            {
                for (int i = 0; i < mapped.Length; i++)
                    AppendAscii(sb, mapped[i]);
                return;
            }
            if (char.IsLetter(lower))
                sb.Append(lower); // another script keeps its own identity
            // everything else (combining marks, zero-width and direction characters, punctuation, symbols) is dropped
        }

        private static void AppendAscii(StringBuilder sb, char c)
        {
            switch (c)
            {
                case '0': sb.Append('o'); return;
                case '1': sb.Append('l'); return;
                case '3': sb.Append('e'); return;
                case '4': sb.Append('a'); return;
                case '5': sb.Append('s'); return;
                case '7': sb.Append('t'); return;
                case '@': sb.Append('a'); return;
                case '$': sb.Append('s'); return;
                case '!': sb.Append('l'); return;
                case '|': sb.Append('l'); return;
                case '+': sb.Append('t'); return;
                case 'i': sb.Append('l'); return;
            }
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                sb.Append(c);
            // other ASCII (space, '-', '\'', '_', '.', ...) is a separator: dropped
        }

        /// <summary>A Greek capital that is drawn like a Latin capital, by SHAPE (its lower case is another shape, so this must come before lower-casing). '\0' = not one.</summary>
        private static char CapitalByShape(char c)
        {
            switch (c)
            {
                case (char)0x0391: return 'a'; // \u0391
                case (char)0x0392: return 'b'; // \u0392
                case (char)0x0395: return 'e'; // \u0395
                case (char)0x0396: return 'z'; // \u0396
                case (char)0x0397: return 'h'; // \u0397
                case (char)0x0399: return 'i'; // \u0399
                case (char)0x039A: return 'k'; // \u039A
                case (char)0x039C: return 'm'; // \u039C
                case (char)0x039D: return 'n'; // \u039D
                case (char)0x039F: return 'o'; // \u039F
                case (char)0x03A1: return 'p'; // \u03A1
                case (char)0x03A4: return 't'; // \u03A4
                case (char)0x03A5: return 'y'; // \u03A5
                case (char)0x03A7: return 'x'; // \u03A7
                case (char)0x03F9: return 'c'; // \u03F9 (lunate capital sigma)
                default: return '\0';
            }
        }

        /// <summary>The Latin spelling of an already lower-cased non-ASCII letter that looks like one (or has a diacritic), or null.</summary>
        private static string Fold(char c)
        {
            if (c >= LatinLow && c < LatinLow + 400)
            {
                char t = LatinTable[c - LatinLow];
                if (t != '.')
                    return t.ToString();
            }
            else if (c >= AdditionalLow && c < AdditionalLow + 256)
            {
                char t = AdditionalTable[c - AdditionalLow];
                if (t != '.')
                    return t.ToString();
            }
            switch ((int)c)
            {
                // letters that are not "a letter with a mark" but have a usual Latin spelling
                case 0x00DF: return "ss"; // \u00DF
                case 0x00E6: return "ae"; // \u00E6
                case 0x0153: return "oe"; // \u0153
                case 0x00F8: return "o";  // \u00F8
                case 0x0111: return "d";  // \u0111
                case 0x00F0: return "d";  // \u00F0
                case 0x00FE: return "th"; // \u00FE
                case 0x0142: return "l";  // \u0142
                case 0x0127: return "h";  // \u0127
                case 0x0131: return "i";  // dotless i
                case 0x0138: return "k";  // \u0138
                case 0x014B: return "n";  // \u014B
                case 0x0167: return "t";  // \u0167
                case 0x0180: return "b";  // \u0180
                case 0x0192: return "f";  // \u0192
                case 0x01E5: return "g";  // \u01E5
                case 0x0133: return "ij"; // \u0133
                case 0x2113: return "l";  // \u2113
                // Cyrillic (lower case; the capitals are lower-cased first, and Cyrillic capitals look like their lower-case shape's Latin letter)
                case 0x0430: case 0x04D1: case 0x04D3: return "a"; // \u0430 \u04D1 \u04D3
                case 0x0432: return "b";  // \u0432
                case 0x0435: case 0x0451: return "e"; // \u0435 \u0451
                case 0x043A: return "k";  // \u043A
                case 0x043C: return "m";  // \u043C
                case 0x043D: return "h";  // \u043D
                case 0x043E: case 0x04E7: return "o"; // \u043E \u04E7
                case 0x043F: return "n";  // \u043F
                case 0x0440: return "p";  // \u0440
                case 0x0441: return "c";  // \u0441
                case 0x0442: return "t";  // \u0442
                case 0x0443: case 0x04AF: case 0x04F1: return "y"; // \u0443 \u04AF \u04F1
                case 0x0445: return "x";  // \u0445
                case 0x0455: return "s";  // \u0455
                case 0x0456: case 0x0457: return "i"; // \u0456 \u0457
                case 0x0458: return "j";  // \u0458
                case 0x04BB: return "h";  // \u04BB
                case 0x04CF: return "l";  // \u04CF
                case 0x0501: return "d";  // \u0501
                case 0x051B: return "q";  // \u051B
                case 0x051D: return "w";  // \u051D
                // Greek (lower case)
                case 0x03B1: case 0x03AC: return "a"; // \u03B1 \u03AC
                case 0x03B2: return "b";  // \u03B2
                case 0x03B5: case 0x03AD: return "e"; // \u03B5 \u03AD
                case 0x03B7: case 0x03AE: return "n"; // \u03B7 \u03AE
                case 0x03B9: case 0x03AF: case 0x03CA: case 0x0390: return "i"; // \u03B9 \u03AF \u03CA \u0390
                case 0x03BA: return "k";  // \u03BA
                case 0x03BD: return "v";  // \u03BD
                case 0x03BF: case 0x03CC: return "o"; // \u03BF \u03CC
                case 0x03C1: return "p";  // \u03C1
                case 0x03C4: return "t";  // \u03C4
                case 0x03C5: case 0x03CD: case 0x03CB: case 0x03B0: return "u"; // \u03C5 \u03CD \u03CB \u03B0
                case 0x03C7: return "x";  // \u03C7
                case 0x03C9: case 0x03CE: return "w"; // \u03C9 \u03CE
                case 0x03F2: return "c";  // \u03F2
                // Armenian
                case 0x0585: return "o";  // \u0585
                case 0x057D: return "u";  // \u057D
                // Latin small capitals and a few IPA letters that are drawn like a capital or a plain letter
                case 0x1D00: case 0x0251: return "a"; // \u1D00 \u0251
                case 0x0299: return "b";  // \u0299
                case 0x1D04: return "c";  // \u1D04
                case 0x1D05: return "d";  // \u1D05
                case 0x1D07: return "e";  // \u1D07
                case 0x0262: case 0x0261: return "g"; // \u0262 \u0261
                case 0x029C: return "h";  // \u029C
                case 0x026A: return "i";  // \u026A
                case 0x1D0A: return "j";  // \u1D0A
                case 0x1D0B: return "k";  // \u1D0B
                case 0x029F: return "l";  // \u029F
                case 0x1D0D: return "m";  // \u1D0D
                case 0x0274: return "n";  // \u0274
                case 0x1D0F: return "o";  // \u1D0F
                case 0x1D18: return "p";  // \u1D18
                case 0x0280: return "r";  // \u0280
                case 0x1D1B: return "t";  // \u1D1B
                case 0x1D1C: return "u";  // \u1D1C
                case 0x1D20: return "v";  // \u1D20
                case 0x1D21: return "w";  // \u1D21
                case 0x028F: return "y";  // \u028F
                case 0x1D22: return "z";  // \u1D22
                case 0xA730: return "f";  // \uA730
                case 0xA731: return "s";  // \uA731 (the S of every "small caps" font)
                case 0x01C0: return "l";  // \u01C0 (dental click: a vertical bar)
                case 0x0269: return "i";  // \u0269
                case 0x0275: return "o";  // \u0275
                case 0x01DD: return "e";  // \u01DD (turned e)
                case 0x0237: return "j";  // \u0237
                case 0x0271: return "m";  // \u0271
                case 0x0253: return "b";  // \u0253
                case 0x0257: return "d";  // \u0257
                case 0x0260: return "g";  // \u0260
                case 0x0266: return "h";  // \u0266
                case 0x0268: return "i";  // \u0268
                case 0x026B: case 0x026C: case 0x026D: return "l"; // \u026B \u026C \u026D
                // Letters that Unicode itself folds (compatibility decomposition) to ONE plain ASCII letter. string.Normalize is not used (it is not reliable on every player platform): the list is written out, and a
                // test (Verify_EveryLetterThatUnicodeFoldsToAnAsciiLetter_...) checks it against the platform's own tables for every letter that a name may contain.
                case 0x00AA: return "a";  // feminine ordinal indicator
                case 0x00BA: return "o";  // masculine ordinal indicator
                case 0x017F: return "s";  // long s
                case 0x2102: case 0x212D: return "c"; // double-struck and black-letter C
                case 0x210A: return "g";
                case 0x210B: case 0x210C: case 0x210D: case 0x210E: return "h";
                case 0x2110: case 0x2111: case 0x2139: case 0x2148: return "i";
                case 0x2112: return "l";
                case 0x2115: return "n";
                case 0x2119: return "p";
                case 0x211A: return "q";
                case 0x211B: case 0x211C: case 0x211D: return "r";
                case 0x2124: case 0x2128: return "z";
                case 0x212C: return "b";
                case 0x212F: case 0x2130: case 0x2147: return "e";
                case 0x2131: return "f";
                case 0x2133: return "m";
                case 0x2134: return "o";
                case 0x2145: case 0x2146: return "d";
                case 0x2149: return "j";
                default: return null;
            }
        }
    }

    /// <summary>Which writing system a letter belongs to, for ONE purpose: a name that mixes two of them is a lookalike attack (<c>\u0410dmin</c> with a Cyrillic \u0410), not a name.</summary>
    public static class NameScripts
    {
        public const int None = 0;      // not a letter (a digit, a space, a hyphen): goes with every script
        public const int Latin = 1;
        public const int Cyrillic = 2;
        public const int Greek = 3;
        public const int Armenian = 4;
        public const int Hebrew = 5;
        public const int Arabic = 6;
        /// <summary>Han, Hiragana, Katakana and Bopomofo are written together in Chinese and Japanese: one group.</summary>
        public const int Cjk = 7;
        public const int Hangul = 8;
        public const int Thai = 9;
        public const int Devanagari = 10;
        /// <summary>Every other letter. Two letters of this class are not told apart (only the mixing of another class with Latin, Cyrillic or Greek is the attack that matters).</summary>
        public const int Other = 99;

        /// <summary>May this character be part of a character name at all: a letter (upper, lower, title case or "other letter": NOT a modifier letter, a mark, a number or a symbol).</summary>
        public static bool IsNameLetter(char c)
        {
            UnicodeCategory cat = char.GetUnicodeCategory(c);
            return cat == UnicodeCategory.UppercaseLetter || cat == UnicodeCategory.LowercaseLetter || cat == UnicodeCategory.TitlecaseLetter || cat == UnicodeCategory.OtherLetter;
        }

        /// <summary>The script of a letter (<see cref="None"/> for anything else).</summary>
        public static int Of(char c)
        {
            if (!char.IsLetter(c))
                return None;
            int v = c;
            if (v < 0x250 || (v >= 0x1E00 && v <= 0x1EFF) || (v >= 0x250 && v <= 0x2AF) || (v >= 0x1D00 && v <= 0x1DBF) || (v >= 0x2C60 && v <= 0x2C7F) || (v >= 0xA720 && v <= 0xA7FF) || (v >= 0xFF21 && v <= 0xFF5A))
                return Latin;
            if ((v >= 0x0400 && v <= 0x052F) || (v >= 0x1C80 && v <= 0x1C8F) || (v >= 0x2DE0 && v <= 0x2DFF) || (v >= 0xA640 && v <= 0xA69F))
                return Cyrillic;
            if ((v >= 0x0370 && v <= 0x03FF) || (v >= 0x1F00 && v <= 0x1FFF))
                return Greek;
            if (v >= 0x0530 && v <= 0x058F)
                return Armenian;
            if (v >= 0x0590 && v <= 0x05FF)
                return Hebrew;
            if ((v >= 0x0600 && v <= 0x06FF) || (v >= 0x0750 && v <= 0x077F) || (v >= 0x08A0 && v <= 0x08FF) || (v >= 0xFB50 && v <= 0xFDFF) || (v >= 0xFE70 && v <= 0xFEFF))
                return Arabic;
            if ((v >= 0x2E80 && v <= 0x2FDF) || (v >= 0x3040 && v <= 0x30FF) || (v >= 0x3100 && v <= 0x312F) || (v >= 0x31A0 && v <= 0x31BF) || (v >= 0x3400 && v <= 0x4DBF) || (v >= 0x4E00 && v <= 0x9FFF) || (v >= 0xF900 && v <= 0xFAFF) || (v >= 0xFF66 && v <= 0xFF9F))
                return Cjk;
            if ((v >= 0x1100 && v <= 0x11FF) || (v >= 0x3130 && v <= 0x318F) || (v >= 0xAC00 && v <= 0xD7AF))
                return Hangul;
            if (v >= 0x0E00 && v <= 0x0E7F)
                return Thai;
            if (v >= 0x0900 && v <= 0x097F)
                return Devanagari;
            return Other;
        }

        /// <summary>Does <paramref name="text"/> use letters of two or more different scripts (digits, spaces, hyphens and apostrophes belong to every script)?</summary>
        public static bool IsMixed(string text)
        {
            if (string.IsNullOrEmpty(text))
                return false;
            int first = None;
            foreach (char c in text)
            {
                int s = Of(c);
                if (s == None)
                    continue;
                if (first == None)
                    first = s;
                else if (s != first)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// Names a player may not take, because they would pass for staff or for the system: <c>admin, administrator, gm, gamemaster, mod, moderator, system, support, staff, server, root, owner, dev, developer,
    /// npc, guard, null, undefined</c>. A name is refused when
    /// <list type="bullet">
    /// <item>its <see cref="NameSkeleton"/> IS the skeleton of a reserved word (<c>Admin</c>, <c>ADM1N</c>, <c>\u0410dmin</c> with a Cyrillic \u0410, <c>G M</c>);</item>
    /// <item>any WORD of it is a reserved word (words are what is between spaces, hyphens, apostrophes, underscores and dots: <c>Admin_Bob</c>, <c>gm-Anna</c>, <c>The Admin</c>), optionally followed by digits (<c>gm2</c>, <c>admin1</c>);</item>
    /// <item>it STARTS with <c>admin</c>, <c>gamemaster</c> or <c>moderator</c> (the long staff titles, even run together: <c>AdminBob</c>, <c>Moderator77</c>). Short words are not refused as prefixes (<c>Modena</c>, <c>Guardian</c>,
    /// <c>Rootbeer</c>, <c>Devon</c> are fine): that would turn away honest players.</item>
    /// </list>
    /// An operator's own staff characters are made by the operator's tools, which do not go through the player-facing rule.
    /// </summary>
    public static class ReservedNames
    {
        public static readonly string[] Words =
        {
            "admin", "administrator", "gm", "gamemaster", "mod", "moderator", "system", "support", "staff", "server", "root", "owner", "dev", "developer", "npc", "guard", "null", "undefined",
        };

        /// <summary>Reserved words whose mere PREFIX is refused.</summary>
        private static readonly string[] StrongPrefixes = { "admin", "gamemaster", "moderator" };

        private static readonly HashSet<string> Skeletons = BuildSkeletons(Words);
        private static readonly string[] StrongSkeletons = BuildList(StrongPrefixes);

        private static HashSet<string> BuildSkeletons(string[] words)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (string w in words)
                set.Add(NameSkeleton.Of(w));
            return set;
        }

        private static string[] BuildList(string[] words)
        {
            var list = new string[words.Length];
            for (int i = 0; i < words.Length; i++)
                list[i] = NameSkeleton.Of(words[i]);
            return list;
        }

        /// <summary>Is <paramref name="name"/> reserved (see the class remarks)? False for null or empty.</summary>
        public static bool IsReserved(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            string whole = NameSkeleton.Of(name);
            if (whole.Length == 0)
                return false;
            if (Skeletons.Contains(whole))
                return true;
            foreach (string strong in StrongSkeletons)
                if (whole.StartsWith(strong, StringComparison.Ordinal))
                    return true;
            int n = Math.Min(name.Length, NameSkeleton.MaxInput);
            int start = 0;
            for (int i = 0; i <= n; i++)
            {
                if (i < n && !IsSeparator(name[i]))
                    continue;
                if (i > start && WordIsReserved(name.Substring(start, i - start)))
                    return true;
                start = i + 1;
            }
            return false;
        }

        private static bool WordIsReserved(string word)
        {
            string s = NameSkeleton.Of(word);
            if (s.Length > 0 && Skeletons.Contains(s))
                return true;
            int end = word.Length;
            while (end > 1 && word[end - 1] >= '0' && word[end - 1] <= '9')
                end--;
            if (end < word.Length)
            {
                string without = NameSkeleton.Of(word.Substring(0, end));
                if (without.Length > 0 && Skeletons.Contains(without))
                    return true; // gm2, admin1
            }
            return false;
        }

        /// <summary>What splits a name into words: anything that is not a letter, a digit or one of the symbols people use as letters.</summary>
        private static bool IsSeparator(char c)
        {
            if (c == '@' || c == '$' || c == '!' || c == '|' || c == '+')
                return false;
            return !char.IsLetterOrDigit(c);
        }
    }

    /// <summary>The rules a CHARACTER name must pass when it is made (not on every read: nothing here changes what is stored).</summary>
    internal static class NameIntegrity
    {
        /// <summary>
        /// Checks an already trimmed name of the right length: only letters, ASCII digits, single spaces, hyphens and apostrophes; at least one letter; no run of separators; one writing system; not reserved.
        /// Characters outside the Basic Multilingual Plane are refused (mathematical letters and emoji are lookalike and noise material, and a name is counted in UTF-16 units).
        /// </summary>
        public static bool Check(string trimmed, out string reason)
        {
            reason = "";
            int letters = 0;
            bool lastSeparator = false;
            char previous = '\0';
            foreach (char ch in trimmed)
            {
                bool separator = ch == ' ' || ch == '-' || ch == '\'';
                bool digit = ch >= '0' && ch <= '9';
                if (!(separator || digit || NameScripts.IsNameLetter(ch)))
                {
                    reason = "A character name may only use letters, digits, spaces, '-' and '''.";
                    return false;
                }
                if (separator && lastSeparator)
                {
                    reason = ch == ' ' && previous == ' ' ? "A character name cannot have two spaces in a row." : "A character name cannot have two separators in a row.";
                    return false;
                }
                previous = ch;
                lastSeparator = separator;
                if (!separator && !digit)
                    letters++;
            }
            if (letters == 0)
            {
                reason = "A character name needs at least one letter.";
                return false;
            }
            if (NameScripts.IsMixed(trimmed))
            {
                reason = "A character name cannot mix writing systems (for instance Latin and Cyrillic letters).";
                return false;
            }
            if (ReservedNames.IsReserved(trimmed))
            {
                reason = "That name is reserved.";
                return false;
            }
            return true;
        }
    }
}
