using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// Writes a book of a <see cref="BookRecipe"/>'s kind: the same seed always gives the same title, author and text.
/// <para>In a recipe, <c>[a|b|c]</c> is one of these, <c>{list}</c> one line of a list, <c>{3-9}</c> a number, <c>{x=list}</c> chooses and
/// remembers, <c>{x}</c> says it again, <c>{x+1-4}</c> counts a remembered number on, <c>{^...}</c> begins with a capital letter.
/// A line <c>@list 4-7</c> is that many different lines of a list, a paragraph each; with <c>lines</c> behind it they stand below each
/// other, with <c>in order</c> they come in the order of the list. <c>let x = ...</c> remembers something without writing it.
/// Always known: <c>{title}</c>, <c>{volume}</c> (I, II, III...) and <c>{volumenumber}</c>; <c>{day+2-9}</c> lets days go by and says the
/// day of the month, <c>{thismonth}</c> says which month it is then.</para>
/// </summary>
public sealed class BookWriter
{
    private const int Deepest = 12;

    private readonly BookRecipe recipe;
    private readonly BookRecipe words;
    /// <summary>What the text is made from; what the title and the cover are made from (the same for all volumes of a work).</summary>
    private readonly uint seed, work;
    private readonly Dictionary<string, string> known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<List<string>, List<int>> left = new Dictionary<List<string>, List<int>>();
    private BookDice dice;
    private string title, author;
    /// <summary>The day of the book's own year (-1 = none was said yet).</summary>
    private int today = -1;

    /// <summary>What the recipe asked for and nobody knows: words in brackets that are no list and were not chosen before, lists that do not exist.</summary>
    public HashSet<string> Missing { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>A writer for one book; <paramref name="words"/> are lists every kind may use.</summary>
    public BookWriter(BookRecipe recipe, BookRecipe words, uint seed)
    {
        this.recipe = recipe;
        this.words = words;
        this.seed = seed;
        work = recipe.IsSeries ? seed - seed % BookRecipe.MostVolumes : seed;
    }

    /// <summary>Which volume it is, from 1 on.</summary>
    public int Volume => (int)(seed % BookRecipe.MostVolumes) % recipe.Volumes + 1;

    /// <summary>The colour of the cover.</summary>
    public Color Cover => recipe.Covers.Count > 0 ? Shade(recipe.Covers[(int)(Dice(3).Next() % (uint)recipe.Covers.Count)]) : new Color(0.42f, 0.13f, 0.11f);

    /// <summary>The colour of the lines and the title on the cover.</summary>
    public Color Trim => recipe.Trims.Count > 0 ? recipe.Trims[(int)(Dice(4).Next() % (uint)recipe.Trims.Count)] : new Color(0.86f, 0.68f, 0.32f);

    public string Title
    {
        get
        {
            Begin();
            return title;
        }
    }

    public string Author
    {
        get
        {
            Begin();
            return author;
        }
    }

    /// <summary>The text (use 2) belongs to this book alone, the title and the cover to all volumes of the work.</summary>
    private BookDice Dice(uint use) => new BookDice(BookDice.Mix(use == 2 ? seed : work, BookDice.SeedOf(recipe.Kind)), use);

    /// <summary>No two books of a colour are quite the same.</summary>
    private Color Shade(Color c)
    {
        float k = Dice(5).Between(1f, 1.55f);
        return new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), 1f);
    }

    /// <summary>The title comes first: what it chooses (a place, a name) is what the text is about.</summary>
    private void Begin()
    {
        if (title != null) return;
        dice = Dice(1);
        known["volume"] = Roman(Volume);
        known["volumenumber"] = Volume.ToString(CultureInfo.InvariantCulture);
        foreach (KeyValuePair<string, string> l in recipe.Before) Remember(l.Key, l.Value, 0);
        title = recipe.Titles.Count > 0 ? Capitals(Say(dice.Pick(recipe.Titles), 0).Trim()) : "";
        if (title.Length == 0) title = recipe.Kind;
        known["title"] = title;
        author = recipe.Authors.Count > 0 ? Capitals(Say(dice.Pick(recipe.Authors), 0).Trim()) : "";
    }

    /// <summary>Every word begins with a capital, as titles do: what comes from a list may be written small.</summary>
    private static string Capitals(string s)
    {
        var sb = new StringBuilder(s);
        for (int i = 0; i < sb.Length; i++)
            if (i == 0 || sb[i - 1] == ' ' || sb[i - 1] == '(' || sb[i - 1] == '"' || sb[i - 1] == '-') sb[i] = char.ToUpperInvariant(sb[i]);
        return sb.ToString();
    }

    /// <summary>The whole text (headings, paragraphs and pages as a <see cref="BookSO"/> reads them).</summary>
    public string Write()
    {
        Begin();
        dice = Dice(2);
        today = -1;
        var sb = new StringBuilder();
        foreach (string line in recipe.Body)
        {
            string bare = line.Trim();
            if (BookRecipe.IsLet(bare, out string name, out string what))
            {
                Remember(name, what, 0);
                continue;
            }
            if (bare.StartsWith("@", StringComparison.Ordinal))
            {
                Lines(bare.Substring(1), sb);
                continue;
            }
            sb.Append(Say(line, 0)).Append('\n');
        }
        return sb.ToString().Trim('\n');
    }

    private static string Roman(int n)
    {
        string[] ones = { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX" };
        return new string('X', Mathf.Clamp(n / 10, 0, 3)) + ones[Mathf.Clamp(n % 10, 0, 9)];
    }

    // ------------------------------------------------------------------ a line of many
    private void Lines(string order, StringBuilder sb)
    {
        string[] part = order.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (part.Length == 0) return;
        List<string> list = ListOf(part[0]);
        if (list == null || list.Count == 0)
        {
            Missing.Add(part[0]);
            return;
        }
        int min = 1, max = 1;
        if (part.Length > 1 && !Range(part[1], out min, out max)) min = max = list.Count;
        int count = dice.Between(min, max);
        bool together = Array.IndexOf(part, "lines") > 1, ordered = Array.IndexOf(part, "order") > 1;
        var picks = new List<int>();
        for (int i = 0; i < count; i++) picks.Add(Next(list));
        if (ordered) picks.Sort();
        for (int i = 0; i < count; i++)
        {
            if (i > 0 && !together) sb.Append('\n');
            sb.Append(Say(list[picks[i]], 0)).Append('\n');
        }
    }

    private string FromList(List<string> list) => list[Next(list)];

    /// <summary>One line of a list; none comes again before all others were used.</summary>
    private int Next(List<string> list)
    {
        if (!left.TryGetValue(list, out List<int> rest)) left.Add(list, rest = new List<int>());
        if (rest.Count == 0)
            for (int i = 0; i < list.Count; i++) rest.Add(i);
        int at = dice.Between(0, rest.Count - 1), pick = rest[at];
        rest.RemoveAt(at);
        return pick;
    }

    private List<string> ListOf(string name)
    {
        if (recipe.Lists.TryGetValue(name, out List<string> l)) return l;
        return words != null && words.Lists.TryGetValue(name, out l) ? l : null;
    }

    // ------------------------------------------------------------------ what stands in brackets
    private string Say(string s, int deep)
    {
        if (string.IsNullOrEmpty(s) || (s.IndexOf('[') < 0 && s.IndexOf('{') < 0) || deep > Deepest) return s ?? "";
        var sb = new StringBuilder(s.Length * 2);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '[' && Close(s, i, '[', ']', out int end) && !s.Substring(i).StartsWith("[picture", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(Say(dice.Pick(Choices(s.Substring(i + 1, end - i - 1))), deep + 1));
                i = end;
            }
            else if (c == '{' && Close(s, i, '{', '}', out end))
            {
                sb.Append(Word(s.Substring(i + 1, end - i - 1).Trim(), deep + 1));
                i = end;
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }

    private string Word(string w, int deep)
    {
        if (w.StartsWith("^", StringComparison.Ordinal))
        {
            string said = Word(w.Substring(1), deep);
            return said.Length > 0 ? char.ToUpperInvariant(said[0]) + said.Substring(1) : said;
        }
        if (Range(w, out int min, out int max)) return dice.Between(min, max).ToString(CultureInfo.InvariantCulture);
        int set = w.IndexOf('=');
        if (set > 0) return Remember(w.Substring(0, set).Trim(), w.Substring(set + 1).Trim(), deep);
        int plus = w.IndexOf('+');
        if (plus > 0 && w.Substring(0, plus).Trim().Equals("day", StringComparison.OrdinalIgnoreCase) && Range(w.Substring(plus + 1).Trim(), out min, out max))
        {
            today = (today < 0 ? dice.Between(0, 359) : today + dice.Between(min, max)) % 360;
            return (today % 30 + 1).ToString(CultureInfo.InvariantCulture);
        }
        if (w.Equals("thismonth", StringComparison.OrdinalIgnoreCase))
        {
            List<string> months = ListOf("month");
            return months != null && months.Count > 0 ? months[Mathf.Max(0, today) / 30 % months.Count] : "";
        }
        if (plus > 0 && known.TryGetValue(w.Substring(0, plus).Trim(), out string was) && int.TryParse(was, out int number))
        {
            string by = w.Substring(plus + 1).Trim();
            if (!Range(by, out min, out max) && int.TryParse(by, out min)) max = min;
            string now = (number + dice.Between(min, max)).ToString(CultureInfo.InvariantCulture);
            known[w.Substring(0, plus).Trim()] = now;
            return now;
        }
        if (known.TryGetValue(w, out string again)) return again;
        List<string> list = ListOf(w);
        if (list != null && list.Count > 0) return Say(FromList(list), deep);
        Missing.Add(w);
        return w;
    }

    /// <summary>Chooses and keeps: a number (3-9), one of a list, or anything with brackets.</summary>
    private string Remember(string name, string what, int deep)
    {
        string said;
        if (Range(what, out int min, out int max)) said = dice.Between(min, max).ToString(CultureInfo.InvariantCulture);
        else
        {
            List<string> list = ListOf(what);
            said = list != null && list.Count > 0 ? Say(FromList(list), deep + 1) : Say(what, deep + 1);
        }
        known[name] = said;
        return said;
    }

    private static bool Range(string s, out int min, out int max)
    {
        min = max = 0;
        int dash = s.IndexOf('-');
        return dash > 0 && int.TryParse(s.Substring(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out min) &&
               int.TryParse(s.Substring(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out max);
    }

    private static bool Close(string s, int from, char open, char close, out int end)
    {
        int depth = 0;
        for (end = from; end < s.Length; end++)
        {
            if (s[end] == open) depth++;
            else if (s[end] == close && --depth == 0) return true;
        }
        return false;
    }

    private static List<string> Choices(string s)
    {
        var all = new List<string>();
        int depth = 0, from = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '[' || c == '{') depth++;
            else if (c == ']' || c == '}') depth--;
            else if (c == '|' && depth == 0)
            {
                all.Add(s.Substring(from, i - from));
                from = i + 1;
            }
        }
        all.Add(s.Substring(from));
        return all;
    }
}
