using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

/// <summary>Lays a book out: measures its text with TextMeshPro and makes its pages (<see cref="BookPaging"/> does the cutting).</summary>
public static class BookLayout
{
    private const int MeasureAtOnce = 6000; // letters: a text mesh has its limits
    private static readonly Dictionary<string, TMP_FontAsset> asked = new Dictionary<string, TMP_FontAsset>();
    private static bool listening;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        asked.Clear();
        if (listening) TMP_Text.OnFontAssetRequest -= FindFont;
        listening = false;
    }

    /// <summary>The size a book's text is written in.</summary>
    public static float SizeOf(BookSO book, BookStyle style) => book.TextSize > 0f ? book.TextSize : book.IsLetter ? style.LetterTextSize : style.BookTextSize;

    /// <summary>All pages of a book. <paramref name="ruler"/> is a text nobody sees (on an active canvas).</summary>
    public static List<BookPage> Pages(BookSO book, BookStyle style, TextMeshProUGUI ruler)
    {
        TMP_FontAsset font = style.TextFont(book), titleFont = style.TitleFont(book);
        float size = SizeOf(book, style);
        ruler.font = font;
        ruler.fontSize = size;
        ruler.lineSpacing = style.LineSpacing;
        ruler.paragraphSpacing = style.ParagraphSpacing;
        ruler.alignment = TextAlignmentOptions.TopLeft;
        ruler.textWrappingMode = TextWrappingModes.Normal;
        ruler.overflowMode = TextOverflowModes.Overflow;
        ruler.rectTransform.sizeDelta = new Vector2(BookPageView.TextArea.width, 100f);

        string fontOpen = FontTag(ruler, font, titleFont, out string fontClose);
        Color red = Color.Lerp(book.InkColor, book.CoverColor, 0.62f);
        string colored = $"<color=#{ColorUtility.ToHtmlStringRGB(red)}>";
        bool big = book.BigFirstLetter && !book.IsLetter;
        List<BookPaging.Part> parts = BookPaging.Prepare(book.Text, book.Pictures.Count,
            $"<align=center>{fontOpen}<size=126%>", $"</size>{fontClose}</align>",
            big ? $"{fontOpen}<size=185%>{colored}" : "", big ? $"</color></size>{fontClose}" : "", book.ChaptersOnNewPages);

        var pages = new List<BookPage>();
        if (book.HasTitlePage)
            pages.Add(new BookPage { kind = BookPage.PageKind.Title, text = TitleText(book, size, fontOpen, fontClose) });
        int number = 1;
        foreach (BookPaging.Part part in parts)
        {
            if (part.picture >= 0)
            {
                pages.Add(new BookPage { kind = BookPage.PageKind.Picture, picture = part.picture, number = number++ });
                continue;
            }
            foreach (string t in BookPaging.Cut(part, Measure(part.text, ruler, size * style.ParagraphSpacing * 0.01f), BookPageView.TextArea.height))
                pages.Add(new BookPage { text = t, number = number++ });
        }
        if (book.IsLetter && number <= 2)
            foreach (BookPage p in pages) p.number = 0; // one sheet needs no number
        if (pages.Count == 0) pages.Add(BookPage.Empty);
        ruler.text = "";
        return pages;
    }

    /// <summary>The title as it stands on the cover.</summary>
    public static string CoverText(BookSO book) => book.Title;

    /// <summary>How large a title is written: its longest word has to fit.</summary>
    public static float TitleSize(string title, float most)
    {
        int longest = 1;
        foreach (string w in title.Split(' ')) longest = Mathf.Max(longest, w.Length);
        return Mathf.Clamp(398f / (longest * 0.74f), 22f, title.Length > 60 ? most * 0.7f : title.Length > 32 ? most * 0.85f : most);
    }

    private static string TitleText(BookSO book, float size, string fontOpen, string fontClose)
    {
        var sb = new StringBuilder();
        int percent = Mathf.RoundToInt(TitleSize(book.Title, 50f) / size * 100f);
        sb.Append(fontOpen).Append("<size=").Append(percent).Append("%>").Append(book.Title).Append("</size>").Append(fontClose);
        if (book.Author.Length > 0) sb.Append("\n<i>").Append(book.Author).Append("</i>");
        return sb.ToString();
    }

    /// <summary>The lines of a text, one below the other.</summary>
    private static List<BookPaging.Line> Measure(string text, TextMeshProUGUI ruler, float gap)
    {
        var lines = new List<BookPaging.Line>();
        float y = 0f;
        for (int from = 0; from < text.Length;)
        {
            int to = text.Length;
            if (to - from > MeasureAtOnce)
            {
                int cut = text.LastIndexOf('\n', from + MeasureAtOnce, MeasureAtOnce);
                if (cut <= from) cut = text.IndexOf('\n', from + MeasureAtOnce);
                if (cut > from) to = cut + 1;
            }
            string piece = text.Substring(from, to - from), open = BookPaging.Reopen(text, from);
            ruler.text = open + piece.TrimEnd('\n');
            ruler.ForceMeshUpdate(true, true);
            TMP_TextInfo info = ruler.textInfo;
            float top = 0f, bottom = 0f;
            for (int i = 0; i < info.lineCount; i++)
            {
                TMP_LineInfo l = info.lineInfo[i];
                if (l.characterCount <= 0 || l.firstCharacterIndex >= info.characterCount) continue;
                if (i == 0) top = l.ascender;
                bottom = l.descender;
                int start = i == 0 ? 0 : TagStart(ruler.text, info.characterInfo[l.firstCharacterIndex].index) - open.Length;
                lines.Add(new BookPaging.Line { start = from + Mathf.Clamp(start, 0, piece.Length), top = y + l.ascender - top, bottom = y + l.descender - top });
            }
            y += bottom - top - gap;
            from = to;
        }
        return lines;
    }

    /// <summary>A line begins with the tags that stand before its first letter.</summary>
    private static int TagStart(string text, int at)
    {
        while (at > 0 && at <= text.Length && text[at - 1] == '>')
        {
            int open = text.LastIndexOf('<', at - 1);
            if (open < 0 || (open + 1 < text.Length && text[open + 1] == '/')) break;
            at = open;
        }
        return at;
    }

    // ------------------------------------------------------------------ a second font inside a text
    /// <summary>The tags that write in <paramref name="titleFont"/>; empty when it is the text's own font or the tag does not work.</summary>
    private static string FontTag(TextMeshProUGUI ruler, TMP_FontAsset font, TMP_FontAsset titleFont, out string close)
    {
        close = "";
        if (titleFont == null || titleFont == font) return "";
        if (!listening)
        {
            TMP_Text.OnFontAssetRequest += FindFont;
            listening = true;
        }
        asked[titleFont.name] = titleFont;
        string open = $"<font=\"{titleFont.name}\">";
        ruler.text = open + "A</font>";
        ruler.ForceMeshUpdate(true, true);
        if (ruler.textInfo.characterCount != 1) return ""; // it was written out instead of used
        close = "</font>";
        return open;
    }

    private static TMP_FontAsset FindFont(int hash, string name) => name != null && asked.TryGetValue(name, out TMP_FontAsset f) ? f : null;
}
