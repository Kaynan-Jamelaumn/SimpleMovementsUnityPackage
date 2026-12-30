#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// Reads the text file of a kind of book (see <see cref="BookRecipe"/>) and says what is wrong in it, line by line: names in brackets
/// nobody knows, brackets that are never closed, lists that are never used. Then it writes a few hundred of its books to see how many
/// different titles there are and how long the books are.
/// </summary>
public sealed class RecipeCheck
{
    public readonly struct Finding
    {
        /// <summary>From 1 on; 0 = the whole file.</summary>
        public readonly int Line;
        public readonly string Says;
        /// <summary>It is seen in the books (otherwise only something to think about).</summary>
        public readonly bool Bad;

        public Finding(int line, string says, bool bad)
        {
            Line = line;
            Says = says;
            Bad = bad;
        }

        public override string ToString() => Line > 0 ? $"line {Line}: {Says}" : Says;
    }

    /// <summary>How many books are written to try a kind.</summary>
    public const int Tries = 200;

    public readonly List<Finding> Findings = new List<Finding>();
    public BookRecipe Recipe { get; private set; }
    /// <summary>How many different titles <see cref="Tries"/> books had.</summary>
    public int Titles { get; private set; }
    /// <summary>How many words the shortest and the longest of them had.</summary>
    public int Shortest { get; private set; }
    public int Longest { get; private set; }

    public bool IsFine => !Findings.Exists(f => f.Bad);

    private readonly HashSet<string> known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "title", "volume", "volumenumber" };
    private readonly HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> chosen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> lists = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> said = new HashSet<string>();
    private BookRecipe words;

    private RecipeCheck() { }

    /// <param name="kind">The name of the file. One that begins with _ has only lists, for all kinds.</param>
    /// <param name="words">The lists every kind may use (null = those of the project).</param>
    public static RecipeCheck Of(string kind, string file, BookRecipe words = null)
    {
        var c = new RecipeCheck { words = words ?? WrittenBooks.Words, Recipe = BookRecipe.Read(kind, file) };
        bool onlyWords = c.Recipe.Kind.StartsWith("_", StringComparison.Ordinal);
        string[] lines = (file ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (string problem in c.Recipe.Problems)
            c.Say(c.LineOf(lines, problem), problem, true);
        c.Names(lines);
        c.Read(lines);
        if (!onlyWords)
            c.Unused();
        if (!onlyWords && c.Recipe.Titles.Count > 0 && c.Recipe.Body.Count > 0)
            c.Try(lines);
        c.Findings.Sort((a, b) => a.Bad != b.Bad ? b.Bad.CompareTo(a.Bad) : a.Line.CompareTo(b.Line));
        return c;
    }

    private void Say(int line, string what, bool bad)
    {
        if (said.Add(line + what))
            Findings.Add(new Finding(line, what, bad));
    }

    /// <summary>The line a problem of <see cref="BookRecipe.Read"/> speaks of: the first with what it quotes.</summary>
    private int LineOf(string[] lines, string problem)
    {
        int from = problem.IndexOf('"'), to = from >= 0 ? problem.IndexOf('"', from + 1) : -1;
        if (problem.StartsWith("The line ", StringComparison.Ordinal))
            to = problem.LastIndexOf('"');
        string quoted = to > from ? problem.Substring(from + 1, to - from - 1) : "";
        return quoted.Length == 0 || problem.StartsWith("There is no", StringComparison.Ordinal) ? 0 : Array.FindIndex(lines, l => l.Contains(quoted)) + 1;
    }

    // ------------------------------------------------------------------ what there is

    /// <summary>Everything that is chosen and remembered somewhere, and the lists.</summary>
    private void Names(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.StartsWith("//", StringComparison.Ordinal))
                continue;
            if (line.StartsWith("== ", StringComparison.Ordinal))
            {
                string name = line.Substring(3).Trim();
                if (!lists.ContainsKey(name))
                    lists.Add(name, i + 1);
                continue;
            }
            if (BookRecipe.IsLet(line, out string let, out _))
                Choose(let, i + 1);
            for (int at = line.IndexOf('{'); at >= 0; at = line.IndexOf('{', at + 1))
            {
                int end = line.IndexOfAny(new[] { '}', '=', '{', '[' }, at + 1);
                if (end > 0 && line[end] == '=')
                    Choose(line.Substring(at + 1, end - at - 1).Trim().TrimStart('^'), i + 1);
            }
        }
    }

    private void Choose(string name, int line)
    {
        known.Add(name);
        if (!chosen.ContainsKey(name))
            chosen.Add(name, line);
    }

    private List<string> ListOf(string name) =>
        Recipe.Lists.TryGetValue(name, out List<string> l) || words != null && words.Lists.TryGetValue(name, out l) ? l : null;

    // ------------------------------------------------------------------ line by line

    private void Read(string[] lines)
    {
        bool body = false, inList = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                continue;
            if (line.StartsWith("==", StringComparison.Ordinal))
            {
                if (!line.StartsWith("== ", StringComparison.Ordinal) && line.TrimStart('=').Length > 0)
                    Say(i + 1, "A list begins with \"== \" and its name: the blank is missing.", true);
                inList = true;
                continue;
            }
            if (!inList && !body)
            {
                if (line == "---")
                    body = true;
                else if (BookRecipe.IsLet(line, out _, out string before))
                    Chosen(before, i + 1);
                else if (line.StartsWith("title:", StringComparison.OrdinalIgnoreCase) || line.StartsWith("by:", StringComparison.OrdinalIgnoreCase))
                    Scan(line, i + 1);
                continue;
            }
            if (!inList && BookRecipe.IsLet(line, out _, out string what))
                Chosen(what, i + 1);
            else if (!inList && line.StartsWith("@", StringComparison.Ordinal))
                Lines(line.Substring(1), i + 1);
            else
                Scan(line, i + 1);
        }
    }

    /// <summary>A line "@list 4-7 lines in order".</summary>
    private void Lines(string order, int line)
    {
        string[] part = order.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (part.Length == 0)
        {
            Say(line, "Behind @ comes the name of a list.", true);
            return;
        }
        used.Add(part[0]);
        List<string> list = ListOf(part[0]);
        if (list == null || list.Count == 0)
        {
            Say(line, $"There is no list \"{part[0]}\": nothing is written here.{Nearest(part[0], false)}", true);
            return;
        }
        int next = 1;
        if (part.Length > 1 && Range(part[1], out int min, out int max))
        {
            next = 2;
            if (max < min)
                Say(line, $"From {min} to {max} goes backwards.", true);
            else if (max > list.Count && list.Exists(l => l.IndexOf('{') < 0 && l.IndexOf('[') < 0))
                Say(line, $"The list \"{part[0]}\" has only {list.Count} lines: some come twice.", false);
        }
        else if (part.Length > 1 && int.TryParse(part[1], out _))
        {
            Say(line, $"\"{part[1]}\" is not understood: write {part[1]}-{part[1]}.", true);
            next = 2;
        }
        string rest = string.Join(" ", part.Skip(next));
        if (rest.Length > 0 && rest != "lines" && rest != "in order" && rest != "lines in order" && rest != "in order lines" && rest != "all" && rest != "all lines")
            Say(line, $"\"{rest}\" is not understood: behind the number can stand \"lines\" and \"in order\".", true);
    }

    /// <summary>What stands behind "x =": a number, a list, or a text.</summary>
    private void Chosen(string what, int line)
    {
        if (Range(what, out int min, out int max))
        {
            if (max < min)
                Say(line, $"From {min} to {max} goes backwards.", true);
        }
        else if (ListOf(what) != null)
            used.Add(what);
        else if (what.IndexOf('{') >= 0 || what.IndexOf('[') >= 0)
            Scan(what, line);
        else if (what.IndexOf(' ') < 0)
            Say(line, $"There is no list \"{what}\": it is always the word \"{what}\".{Nearest(what, false)}", true);
    }

    private void Scan(string s, int line)
    {
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == ']' || c == '}')
            {
                Say(line, $"A \"{c}\" without its \"{(c == ']' ? '[' : '{')}\".", true);
                return;
            }
            if (c != '[' && c != '{')
                continue;
            char close = c == '[' ? ']' : '}';
            int end = Close(s, i, c, close);
            if (end < 0)
            {
                Say(line, $"A \"{c}\" that is never closed.", true);
                return;
            }
            string inside = s.Substring(i + 1, end - i - 1);
            if (c == '{')
                Word(inside.Trim(), line);
            else if (!inside.StartsWith("picture", StringComparison.OrdinalIgnoreCase))
                Scan(inside, line);
            i = end;
        }
    }

    private void Word(string w, int line)
    {
        w = w.TrimStart('^').Trim();
        if (w.Length == 0)
        {
            Say(line, "Nothing stands between { and }.", true);
            return;
        }
        if (Range(w, out int min, out int max))
        {
            if (max < min)
                Say(line, $"From {min} to {max} goes backwards.", true);
            return;
        }
        int set = w.IndexOf('=');
        if (set > 0)
        {
            Chosen(w.Substring(set + 1).Trim(), line);
            return;
        }
        int plus = w.IndexOf('+');
        string name = plus > 0 ? w.Substring(0, plus).Trim() : w;
        if (name.Equals("day", StringComparison.OrdinalIgnoreCase) && plus > 0 || name.Equals("thismonth", StringComparison.OrdinalIgnoreCase))
            return;
        if (chosen.ContainsKey(name) || known.Contains(name))
        {
            used.Add(name);
            return;
        }
        if (plus < 0 && ListOf(name) != null)
        {
            used.Add(name);
            return;
        }
        Say(line, plus > 0 && ListOf(name) != null ? $"Only what was chosen before (\"let {name} = ...\") can be counted on, not a list."
            : $"Nobody knows \"{name}\": the word itself is written.{Nearest(name, true)}", true);
    }

    private void Unused()
    {
        foreach (KeyValuePair<string, int> l in lists)
        {
            if (Recipe.Lists.TryGetValue(l.Key, out List<string> all) && all.Count == 0)
                Say(l.Value, $"The list \"{l.Key}\" is empty.", used.Contains(l.Key));
            else if (!used.Contains(l.Key))
                Say(l.Value, $"The list \"{l.Key}\" is never used.{Nearest(l.Key, false)}", false);
        }
        foreach (KeyValuePair<string, int> c in chosen)
            if (!used.Contains(c.Key) && Recipe.Before.Exists(b => b.Key == c.Key))
                Say(c.Value, $"\"{c.Key}\" is chosen but never said.", false);
    }

    // ------------------------------------------------------------------ by writing

    private void Try(string[] lines)
    {
        var titles = new HashSet<string>();
        var missing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Shortest = int.MaxValue;
        for (uint i = 0; i < Tries; i++)
        {
            var w = new BookWriter(Recipe, words, i * 7919u + 16u);
            titles.Add(w.Title);
            int length = w.Write().Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
            Shortest = Math.Min(Shortest, length);
            Longest = Math.Max(Longest, length);
            missing.UnionWith(w.Missing);
        }
        Titles = titles.Count;
        // (Only what is chosen somewhere, but later than it is said: everything else was found line by line.)
        foreach (string name in missing.Where(m => chosen.ContainsKey(m)))
            Say(Array.FindIndex(lines, l => l.IndexOf("{" + name + "}", StringComparison.OrdinalIgnoreCase) >= 0 || l.IndexOf("{^" + name + "}", StringComparison.OrdinalIgnoreCase) >= 0) + 1,
                $"\"{name}\" is said before it is chosen, at least in some books. Choose it in the first lines: \"let {name} = ...\".", true);
        if (Shortest == 0)
            Say(0, "Some of its books are empty.", true);
        if (Titles < 12 && !Recipe.IsSeries)
            Say(0, $"It has only {Titles} different title{(Titles == 1 ? "" : "s")}: the same one will be seen again and again.", false);
    }

    // ------------------------------------------------------------------ helpers

    private static bool Range(string s, out int min, out int max)
    {
        min = max = 0;
        int dash = s.IndexOf('-');
        return dash > 0 && int.TryParse(s.Substring(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out min) &&
               int.TryParse(s.Substring(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out max);
    }

    private static int Close(string s, int from, char open, char close)
    {
        int depth = 0;
        for (int i = from; i < s.Length; i++)
        {
            if (s[i] == open)
                depth++;
            else if (s[i] == close && --depth == 0)
                return i;
        }
        return -1;
    }

    /// <summary>" Did you mean "town"?", or nothing.</summary>
    private string Nearest(string name, bool alsoChosen)
    {
        IEnumerable<string> all = Recipe.Lists.Keys;
        if (words != null)
            all = all.Concat(words.Lists.Keys);
        if (alsoChosen)
            all = all.Concat(chosen.Keys);
        string best = null;
        int least = name.Length <= 4 ? 2 : 3;
        foreach (string o in all)
        {
            if (o.Equals(name, StringComparison.OrdinalIgnoreCase))
                continue;
            int d = Distance(name.ToLowerInvariant(), o.ToLowerInvariant());
            if (d < least)
            {
                least = d;
                best = o;
            }
        }
        return best != null ? $" Did you mean \"{best}\"?" : "";
    }

    /// <summary>How many letters have to be changed, swapped, put in or left out to make one word of the other.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++)
            for (int j = 0; j <= b.Length; j++)
            {
                if (i == 0 || j == 0)
                {
                    d[i, j] = i + j;
                    continue;
                }
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
#endif
