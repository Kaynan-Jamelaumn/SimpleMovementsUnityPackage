using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// A kind of book the game writes itself (annals, a ledger, a herbal...), read from a text file in a Resources folder named
/// <c>ReadableBooks/Written</c>. Every number (seed) gives another book of that kind, and always the same one. How such a file is
/// written is explained in <c>ReadableBooks/README.md</c>; nothing has to be programmed.
/// </summary>
public sealed class BookRecipe
{
    /// <summary>The file's name: part of the id of every book of this kind.</summary>
    public string Kind = "";
    public BookSubject Subjects = BookSubject.Anything;
    /// <summary>How often this kind is found, compared with the others.</summary>
    public float Weight = 1f;
    public BookLook Look = BookLook.Book;
    public readonly List<string> Titles = new List<string>();
    public readonly List<string> Authors = new List<string>();
    public readonly List<Color> Covers = new List<Color>();
    public readonly List<Color> Trims = new List<Color>();
    /// <summary>What is chosen before the title ("let x = ..." in the first lines): the same in all volumes of a work.</summary>
    public readonly List<KeyValuePair<string, string>> Before = new List<KeyValuePair<string, string>>();
    /// <summary>The lines of the text, as they are written in the file.</summary>
    public readonly List<string> Body = new List<string>();
    /// <summary>The lists the text chooses from.</summary>
    public readonly Dictionary<string, List<string>> Lists = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
    /// <summary>The most volumes one work can have.</summary>
    public const int MostVolumes = 16;
    /// <summary>A title says {volume}: a work in several volumes, which stand side by side.</summary>
    public bool IsSeries { get; private set; }
    /// <summary>How many volumes a work of this kind has ("volumes: 6").</summary>
    public int Volumes = 6;
    /// <summary>What is wrong with the file (empty = nothing).</summary>
    public readonly List<string> Problems = new List<string>();

    /// <summary>Reads a file. A file of words only (its name begins with _) has lists and no text.</summary>
    public static BookRecipe Read(string kind, string file)
    {
        var r = new BookRecipe { Kind = kind ?? "" };
        bool words = r.Kind.StartsWith("_", StringComparison.Ordinal);
        string list = null;
        bool body = false;
        foreach (string raw in (file ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.StartsWith("== ", StringComparison.Ordinal))
            {
                list = line.Substring(3).Trim();
                if (!r.Lists.ContainsKey(list)) r.Lists.Add(list, new List<string>());
                continue;
            }
            if (list != null)
            {
                // \n in a list is a new line (a verse, a heading with its paragraph).
                if (line.Trim().Length > 0) r.Lists[list].Add(line.Trim().Replace("\\n", "\n"));
            }
            else if (body) r.Body.Add(line);
            else if (line.Trim() == "---") body = true;
            else if (line.Trim().Length > 0) r.Head(line);
        }
        while (r.Body.Count > 0 && r.Body[r.Body.Count - 1].Length == 0) r.Body.RemoveAt(r.Body.Count - 1);
        if (!words && r.Titles.Count == 0) r.Problems.Add("There is no line \"title: ...\".");
        if (!words && r.Body.Count == 0) r.Problems.Add("There is no text: write a line with only --- after the first lines, and the text below it.");
        return r;
    }

    /// <summary>A line "let name = what".</summary>
    internal static bool IsLet(string line, out string name, out string what)
    {
        name = what = "";
        string bare = line.Trim();
        int at = bare.IndexOf('=');
        if (at < 5 || !bare.StartsWith("let ", StringComparison.Ordinal)) return false;
        name = bare.Substring(4, at - 4).Trim();
        what = bare.Substring(at + 1).Trim();
        return name.Length > 0;
    }

    private void Head(string line)
    {
        if (IsLet(line, out string name, out string what))
        {
            Before.Add(new KeyValuePair<string, string>(name, what));
            return;
        }
        int colon = line.IndexOf(':');
        string key = colon > 0 ? line.Substring(0, colon).Trim().ToLowerInvariant() : "", value = colon > 0 ? line.Substring(colon + 1).Trim() : "";
        switch (key)
        {
            case "title":
                Titles.Add(value);
                IsSeries |= value.IndexOf("{volume}", StringComparison.OrdinalIgnoreCase) >= 0;
                break;
            case "by": Authors.Add(value); break;
            case "about":
                Subjects = BookSubject.None;
                foreach (string s in value.Split(','))
                    if (Enum.TryParse(s.Trim(), true, out BookSubject subject)) Subjects |= subject;
                    else Problems.Add($"\"{s.Trim()}\" is not a subject ({string.Join(", ", Enum.GetNames(typeof(BookSubject)))}).");
                if (Subjects == BookSubject.None) Subjects = BookSubject.Anything;
                break;
            case "cover": Colors(value, Covers); break;
            case "trim": Colors(value, Trims); break;
            case "look":
                if (Enum.TryParse(value, true, out BookLook look)) Look = look;
                else Problems.Add($"\"{value}\" is not a look ({string.Join(", ", Enum.GetNames(typeof(BookLook)))}).");
                break;
            case "volumes":
                if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int volumes)) Volumes = Mathf.Clamp(volumes, 2, MostVolumes);
                else Problems.Add($"\"{value}\" is not a number.");
                break;
            case "often":
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float w)) Weight = Mathf.Max(0f, w);
                else Problems.Add($"\"{value}\" is not a number.");
                break;
            default: Problems.Add($"The line \"{line}\" is not understood."); break;
        }
    }

    private void Colors(string value, List<Color> into)
    {
        foreach (string s in value.Split(','))
            if (TryColor(s.Trim().TrimStart('#'), out Color c)) into.Add(c);
            else Problems.Add($"\"{s.Trim()}\" is not a colour (six digits, like 6B1F1C).");
    }

    // Not ColorUtility: recipes are also read by tests and tools outside the player.
    private static bool TryColor(string hex, out Color color)
    {
        color = Color.white;
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
        color = new Color((v >> 16 & 255) / 255f, (v >> 8 & 255) / 255f, (v & 255) / 255f, 1f);
        return true;
    }
}

/// <summary>What a book looks like on a shelf and on the ground.</summary>
public enum BookLook
{
    Book,
    /// <summary>A booklet.</summary>
    ThinBook,
    /// <summary>A heavy tome.</summary>
    BigBook,
    /// <summary>A rolled sheet: it lies on the shelf, its end to the front.</summary>
    Scroll,
}
