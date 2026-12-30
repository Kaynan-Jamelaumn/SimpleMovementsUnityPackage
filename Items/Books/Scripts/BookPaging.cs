using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>One page of a laid out book.</summary>
public sealed class BookPage
{
    public enum PageKind { Text, Title, Picture, Empty }

    public PageKind kind = PageKind.Text;
    /// <summary>What stands on it (TextMeshPro markup; the title on a title page).</summary>
    public string text = "";
    /// <summary>The number at its foot (0 = none).</summary>
    public int number;
    /// <summary>Which of the book's pictures (from 0).</summary>
    public int picture = -1;

    public static readonly BookPage Empty = new BookPage { kind = PageKind.Empty };
}

/// <summary>
/// Turns a book's text into pages. The text is first made ready (headings, paragraphs, new pages), then measured as one long column by
/// TextMeshPro, and here cut between its lines; tags that are open at a cut are opened again on the next page. Only text and numbers.
/// </summary>
public static class BookPaging
{
    /// <summary>A measured line: where its first character stands in the text, and its upper and lower edge (down is less).</summary>
    public struct Line
    {
        public int start;
        public float top, bottom;
    }

    /// <summary>A stretch of text without a forced new page in it, or a page with a picture.</summary>
    public sealed class Part
    {
        public string text = "";
        public int picture = -1;
        /// <summary>Where headings stand in <see cref="text"/> (start, end): a heading is not left alone at the foot of a page.</summary>
        public readonly List<(int start, int end)> headings = new List<(int, int)>();
    }

    /// <summary>Starts a new line without the space between paragraphs.</summary>
    private const char SoftBreak = '\v';

    // ------------------------------------------------------------------ paragraphs and chapters by themselves
    private const int LongParagraph = 950, GoodParagraph = 480; // letters

    /// <summary>
    /// A text as it was pasted, brought into order: lines that were only broken to fit another page are joined, a text without empty lines gets a
    /// paragraph for every line, a paragraph that never ends is divided between two sentences, and lines like "Chapter 3" or "Prologue" and short
    /// lines without a full stop above a paragraph become headings (not in a <paramref name="letter"/>). What was already in order stays as it is.
    /// </summary>
    public static string Tidy(string source, bool letter = false)
    {
        string[] lines = (source ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u2028', '\n').Replace("\u2029", "\n\n").Split('\n');
        var blocks = new List<List<string>>();
        var block = new List<string>();
        int texts = 0, gaps = 0;
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length > 0)
            {
                block.Add(line);
                texts++;
                continue;
            }
            if (block.Count == 0) continue;
            blocks.Add(block);
            block = new List<string>();
            gaps++;
        }
        if (block.Count > 0) blocks.Add(block);
        if (blocks.Count > 0 && block.Count == 0) gaps--;

        var sb = new StringBuilder();
        bool wrapped = Wrapped(blocks), apart = gaps <= 0 && !wrapped; // apart: no empty line anywhere, every line is a paragraph
        bool lower = !letter && ChaptersBelowTitle(blocks); // "# The Book" and then "## Chapter 1": the chapters are the chapters
        int chapters = 0, small = 0;
        bool afterChapter = false;
        for (int n = 0; n < blocks.Count; n++)
        {
            List<string> b = blocks[n];
            var paragraph = new StringBuilder();
            void End()
            {
                if (paragraph.Length == 0) return;
                foreach (string piece in Divide(paragraph.ToString())) sb.Append(piece).Append("\n\n");
                paragraph.Clear();
            }
            for (int i = 0; i < b.Count; i++)
            {
                string line = b[i];
                bool wasChapter = afterChapter;
                afterChapter = false;
                if (IsMark(line))
                {
                    End();
                    if (line[0] == '#')
                    {
                        if (lower && line.StartsWith("##", StringComparison.Ordinal)) line = line.Substring(1);
                        if (!line.StartsWith("##", StringComparison.Ordinal)) chapters++;
                    }
                    sb.Append(line).Append("\n\n");
                    continue;
                }
                string bare = Unmarked(line);
                bool first = apart || i == 0;
                if (IsChapter(bare, apart || b.Count == 1 || (first && IsChapterWord(bare))))
                {
                    End();
                    sb.Append("# ").Append(bare).Append("\n\n");
                    chapters++;
                    afterChapter = true;
                }
                else if (!letter && (first ? b.Count == 1 || !wrapped : wasChapter) && IsHeading(bare, i + 1 < b.Count ? b[i + 1] : n + 1 < blocks.Count ? blocks[n + 1][0] : ""))
                {
                    End();
                    sb.Append(wasChapter ? "## " : Unsure).Append(bare).Append("\n\n");
                    if (!wasChapter) small++;
                }
                else if (apart)
                {
                    End();
                    paragraph.Append(line);
                }
                else if (wrapped && paragraph.Length > 0)
                {
                    if (paragraph[paragraph.Length - 1] == '-' && paragraph.Length > 1 && char.IsLetter(paragraph[paragraph.Length - 2]) && char.IsLower(line[0]))
                        paragraph.Length--; // a word that was divided at the end of a line
                    else paragraph.Append(' ');
                    paragraph.Append(line);
                }
                else
                {
                    if (paragraph.Length > 0) paragraph.Append('\n');
                    paragraph.Append(line);
                }
            }
            End();
        }
        // headings without the word "chapter": with a page or more between them they are chapters, else smaller ones
        if (small > 0) sb.Replace(Unsure, chapters == 0 && small > 1 && sb.Length / small >= 900 ? "# " : "## ");
        return sb.ToString().TrimEnd();
    }

    /// <summary>The text without the title in its first line (it already stands on the title page).</summary>
    public static string WithoutTitle(string text, string title)
    {
        int end = text.IndexOf('\n');
        string first = (end < 0 ? text : text.Substring(0, end)).Trim('#', '*', ' ', '\r');
        return end > 0 && string.Equals(first, title, StringComparison.OrdinalIgnoreCase) ? text.Substring(end).TrimStart('\n', '\r') : text;
    }

    /// <summary>The heading a text begins with, when it can be the book's title ("" = none).</summary>
    public static string TitleIn(string tidy)
    {
        int end = tidy.IndexOf('\n');
        if (end <= 0 || tidy[0] != '#') return "";
        string first = tidy.Substring(0, end).Trim('#', ' ', '\r');
        return IsChapterWord(first) ? "" : first;
    }

    private const string Unsure = "\u0001 ";

    /// <summary>A line that is strong as a whole (**Chapter 1**), without its stars.</summary>
    private static string Unmarked(string line)
    {
        if (line.Length > 4 && line.StartsWith("**", StringComparison.Ordinal) && line.EndsWith("**", StringComparison.Ordinal) && line.IndexOf("**", 2, StringComparison.Ordinal) == line.Length - 2)
            return line.Substring(2, line.Length - 4).Trim();
        return line;
    }

    /// <summary>A short line without a full stop, and below it a paragraph.</summary>
    private static bool IsHeading(string line, string next)
    {
        if (line.Length < 2 || line.Length > 56 || next.Length < 75 || line[0] == '<' || line[0] == '[' || IsMark(next)) return false;
        char a = line[0], z = line[line.Length - 1];
        if (!char.IsUpper(a) && !char.IsDigit(a)) return false;
        return !EndsSentence(line) && z != ',' && z != ';' && z != '-' && z != '\u2013' && z != '\u2014' && line.Split(' ').Length <= 9;
    }

    /// <summary>One great heading first (the title) and the chapters one step smaller, as many programs write it.</summary>
    private static bool ChaptersBelowTitle(List<List<string>> blocks)
    {
        int great = 0, below = 0;
        foreach (List<string> b in blocks)
            foreach (string l in b)
            {
                if (l[0] != '#') continue;
                if (!l.StartsWith("##", StringComparison.Ordinal)) great++;
                else if (great == 1 && !l.StartsWith("###", StringComparison.Ordinal) && IsChapterWord(l.TrimStart('#').Trim())) below++;
            }
        return great == 1 && below > 0;
    }

    /// <summary>Were the lines only broken because a page or a mail was that wide?</summary>
    private static bool Wrapped(List<List<string>> blocks)
    {
        int inner = 0, open = 0, longest = 0, total = 0;
        foreach (List<string> b in blocks)
            for (int i = 0; i + 1 < b.Count; i++) // every line but the last of its paragraph
            {
                if (IsMark(b[i]) || IsMark(b[i + 1]) || IsChapter(b[i], true)) continue;
                inner++;
                total += b[i].Length;
                longest = Math.Max(longest, b[i].Length);
                if (!EndsSentence(b[i])) open++;
            }
        return inner >= 3 && longest <= 130 && total / (float)inner > 45f && total / (float)inner > longest * 0.62f && open > inner * 0.55f;
    }

    private static bool EndsSentence(string s)
    {
        int i = s.Length - 1;
        while (i > 0 && (s[i] == '"' || s[i] == '\'' || s[i] == ')' || s[i] == '\u201d' || s[i] == '\u2019' || s[i] == '\u00bb')) i--;
        return i >= 0 && (s[i] == '.' || s[i] == '!' || s[i] == '?' || s[i] == ':' || s[i] == '\u2026');
    }

    /// <summary>A line that already means something: a heading, a new page, a picture, a break.</summary>
    private static bool IsMark(string line) =>
        line[0] == '#' || (line.Length >= 3 && (line.Trim('-').Length == 0 || line.Replace(" ", "").Trim('*').Length == 0)) || TryPicture(line, out _);

    private static readonly string[] ChapterWords =
    {
        "chapter", "part", "book", "volume", "prologue", "epilogue", "preface", "foreword", "introduction", "afterword", "appendix", "act", "scene",
        "cap\u00edtulo", "capitulo", "parte", "livro", "volume", "pr\u00f3logo", "prologo", "ep\u00edlogo", "epilogo", "pref\u00e1cio", "prefacio",
        "introdu\u00e7\u00e3o", "introducao", "ap\u00eandice", "apendice", "ato", "cena", "libro", "introducci\u00f3n"
    };

    private static bool IsChapterWord(string line)
    {
        string l = line.ToLowerInvariant();
        foreach (string w in ChapterWords)
        {
            if (!l.StartsWith(w, StringComparison.Ordinal)) continue;
            string rest = line.Substring(w.Length).TrimStart();
            if (rest.Length == 0) return true;
            char c = line[w.Length];
            if (c == ':' || c == '.' || c == '-' || c == '\u2013' || c == '\u2014') return true;
            if (c != ' ') continue;
            string first = rest.Split(' ', ':', '.', '-', ',', '\u2013', '\u2014')[0];
            if (first.Length > 0 && (char.IsDigit(first[0]) || Roman(first) || NumberWord(first))) return true;
        }
        return false;
    }

    private static bool Roman(string s)
    {
        foreach (char c in s)
            if ("IVXLC".IndexOf(c) < 0) return false;
        return s.Length > 0 && s.Length <= 7;
    }

    private static readonly HashSet<string> Numbers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "first", "second", "third", "fourth", "fifth", "last",
        "um", "dois", "tr\u00eas", "quatro", "cinco", "seis", "sete", "oito", "nove", "dez", "onze", "doze", "primeiro", "segundo", "terceiro", "primeira", "segunda", "terceira", "final"
    };

    private static bool NumberWord(string s) => Numbers.Contains(s);

    /// <summary>"Chapter 3", "Cap\u00edtulo II - A torre", "IV.", or a short line all in capitals that stands alone.</summary>
    private static bool IsChapter(string line, bool alone)
    {
        if (!alone || line.Length > 70 || line[0] == '<') return false;
        if (EndsSentence(line) && line.Split(' ').Length > 3) return false;
        if (IsChapterWord(line)) return true;
        string bare = line.TrimEnd('.', ')');
        if (bare.Length > 1 && Roman(bare)) return true;
        int letters = 0;
        foreach (char c in line)
        {
            if (char.IsLower(c)) return false;
            if (char.IsUpper(c)) letters++;
        }
        return letters >= 4 && line.Length <= 48 && !EndsSentence(line);
    }

    /// <summary>A paragraph that goes on and on, divided between two of its sentences.</summary>
    private static List<string> Divide(string s)
    {
        var pieces = new List<string>();
        if (s.Length <= LongParagraph || s.IndexOf('\n') >= 0)
        {
            pieces.Add(s);
            return pieces;
        }
        int from = 0;
        while (s.Length - from > LongParagraph)
        {
            int cut = -1;
            for (int i = from + GoodParagraph; i < s.Length - 120; i++) // the last piece is not a crumb
            {
                if (s[i] != ' ' || !EndsSentence(s.Substring(from, i - from)) || s[i - 1] == ':') continue;
                if (i + 1 < s.Length && char.IsLower(s[i + 1])) continue;
                if (Reopen(s.Substring(from), i - from).Length > 0) continue; // not inside <b>...</b>
                cut = i;
                break;
            }
            if (cut < 0) break;
            pieces.Add(s.Substring(from, cut - from).Trim());
            from = cut + 1;
        }
        pieces.Add(s.Substring(from).Trim());
        return pieces;
    }

    // ------------------------------------------------------------------ making the text ready
    /// <summary>
    /// The parts of <paramref name="source"/>. <paramref name="headingOpen"/> and <paramref name="headingClose"/> are the tags put round a heading,
    /// <paramref name="letterOpen"/> and <paramref name="letterClose"/> those round a big first letter (empty = none). With
    /// <paramref name="chapterPages"/> a chapter (# Heading) begins on a new page; a smaller heading (## Heading) never does.
    /// </summary>
    public static List<Part> Prepare(string source, int pictures, string headingOpen, string headingClose, string letterOpen, string letterClose, bool chapterPages = false)
    {
        var parts = new List<Part>();
        var sb = new StringBuilder();
        var part = new Part();
        bool letterDue = true, blank = true, any = false;

        void EndPart()
        {
            string t = sb.ToString().TrimEnd();
            if (t.Length > 0)
            {
                part.text = t;
                parts.Add(part);
            }
            sb.Clear();
            part = new Part();
            blank = true;
            any = false;
        }

        string[] lines = (source ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (string raw in lines)
        {
            string line = raw.TrimEnd();
            string bare = line.Trim();
            if (bare.Length == 0)
            {
                blank = true;
                continue;
            }
            if (bare.Length >= 3 && bare.Trim('-').Length == 0)
            {
                EndPart();
                continue;
            }
            if (TryPicture(bare, out int n))
            {
                EndPart();
                if (n >= 1 && n <= pictures) parts.Add(new Part { picture = n - 1 });
                continue;
            }
            if (bare[0] == '#')
            {
                string head = bare.TrimStart('#').Trim();
                if (head.Length == 0) continue;
                bool chapter = !bare.StartsWith("##", StringComparison.Ordinal);
                if (chapter && chapterPages && !OnlyHeadings(sb, part)) EndPart();
                if (any) sb.Append('\n');
                int start = sb.Length;
                sb.Append(headingOpen).Append(chapter || headingOpen.Length == 0 ? head : $"<size=106%>{head}</size>").Append(headingClose);
                part.headings.Add((start, sb.Length));
                any = true;
                blank = true;
                letterDue |= chapter;
                continue;
            }
            if (bare.Length >= 3 && bare.Replace(" ", "").Trim('*').Length == 0)
            {
                if (any) sb.Append('\n');
                sb.Append("<align=center>*   *   *</align>");
                any = true;
                blank = true;
                continue;
            }
            if (any) sb.Append(blank ? '\n' : SoftBreak);
            sb.Append(letterDue && letterOpen.Length > 0 ? BigLetter(bare, letterOpen, letterClose) : blank ? bare : line.TrimStart('\t'));
            letterDue = false;
            any = true;
            blank = false;
        }
        EndPart();
        return parts;
    }

    /// <summary>Is there nothing on the page yet but a heading ("Part One", then "Chapter 1")?</summary>
    private static bool OnlyHeadings(StringBuilder sb, Part part)
    {
        int letters = sb.Length;
        foreach ((int start, int end) in part.headings) letters -= end - start + 1;
        return letters <= 0;
    }

    private static bool TryPicture(string line, out int number)
    {
        number = 0;
        if (line.Length < 10 || line[0] != '[' || line[line.Length - 1] != ']') return false;
        string inner = line.Substring(1, line.Length - 2).Trim();
        if (!inner.StartsWith("picture", StringComparison.OrdinalIgnoreCase)) return false;
        return int.TryParse(inner.Substring(7).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>The paragraph with its first letter between the tags (tags and quotes in front of it are passed over).</summary>
    private static string BigLetter(string s, string open, string close)
    {
        int i = 0;
        while (i < s.Length)
        {
            if (s[i] == '<')
            {
                int end = s.IndexOf('>', i);
                if (end < 0) return s;
                i = end + 1;
            }
            else if (char.IsLetter(s[i]))
                return s.Substring(0, i) + open + s[i] + close + s.Substring(i + 1);
            else if (char.IsDigit(s[i]))
                return s;
            else i++;
        }
        return s;
    }

    // ------------------------------------------------------------------ cutting it into pages
    /// <summary>
    /// The pages' texts of a measured part: as many lines on each as fit into <paramref name="height"/>.
    /// </summary>
    public static List<string> Cut(Part part, IReadOnlyList<Line> lines, float height)
    {
        var pages = new List<string>();
        string text = part.text;
        int i = 0;
        while (i < lines.Count)
        {
            while (i < lines.Count && Blank(text, lines, i)) i++; // no empty line at the head of a page
            if (i >= lines.Count) break;
            int j = i + 1; // at least one line, however high
            while (j < lines.Count && lines[i].top - lines[j].bottom <= height) j++;
            if (j < lines.Count)
            {
                int k = j;
                while (k > i + 1 && (IsHeading(part, lines[k - 1].start) || Blank(text, lines, k - 1))) k--; // a heading goes with its text
                if (k > i) j = k;
            }
            int from = lines[i].start, to = j < lines.Count ? lines[j].start : text.Length;
            pages.Add(Reopen(text, from) + text.Substring(from, to - from).TrimEnd());
            i = j;
        }
        return pages;
    }

    private static bool Blank(string text, IReadOnlyList<Line> lines, int i)
    {
        int to = i + 1 < lines.Count ? lines[i + 1].start : text.Length;
        bool tag = false;
        for (int k = lines[i].start; k < to; k++)
        {
            if (text[k] == '<') tag = true;
            else if (text[k] == '>') tag = false;
            else if (!tag && !char.IsWhiteSpace(text[k])) return false;
        }
        return true;
    }

    private static bool IsHeading(Part part, int at)
    {
        foreach ((int start, int end) in part.headings)
            if (at >= start && at < end) return true;
        return false;
    }

    /// <summary>The tags that are open at a place in the text, to be opened again there.</summary>
    public static string Reopen(string text, int at)
    {
        List<(string name, string tag)> open = null;
        for (int i = 0; i < at; i++)
        {
            if (text[i] != '<') continue;
            int end = text.IndexOf('>', i);
            if (end < 0 || end - i > 128) continue;
            string inner = text.Substring(i + 1, end - i - 1).Trim();
            if (inner.Length == 0) continue;
            bool closing = inner[0] == '/';
            string name = Name(closing ? inner.Substring(1) : inner);
            if (name.Length == 0 || Single(name)) { i = end; continue; }
            if (open == null) open = new List<(string, string)>();
            if (closing)
            {
                for (int k = open.Count - 1; k >= 0; k--)
                    if (open[k].name == name)
                    {
                        open.RemoveAt(k);
                        break;
                    }
            }
            else if (end < at) open.Add((name, text.Substring(i, end - i + 1)));
            i = end;
        }
        if (open == null || open.Count == 0) return "";
        var sb = new StringBuilder();
        foreach ((string _, string tag) in open) sb.Append(tag);
        return sb.ToString();
    }

    private static string Name(string inner)
    {
        if (inner.Length > 0 && inner[0] == '#') return "color"; // <#ff8800>
        int n = 0;
        while (n < inner.Length && (char.IsLetterOrDigit(inner[n]) || inner[n] == '-')) n++;
        return inner.Substring(0, n).ToLowerInvariant();
    }

    /// <summary>Tags that have no closing one.</summary>
    private static bool Single(string name) =>
        name == "br" || name == "sprite" || name == "space" || name == "pos" || name == "page" || name == "nbsp" || name == "zwsp" || name == "zwj" || name == "cr" || name == "shy";
}
