#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>What the editors of books, shelves and collections share: what books are about, as chips, and lists of titles.</summary>
public static class BookFields
{
    /// <summary>Everything a book can be about, one flag each.</summary>
    public static readonly BookSubject[] Subjects =
    {
        BookSubject.History, BookSubject.Faith, BookSubject.Magic, BookSubject.Nature, BookSubject.War, BookSubject.Craft, BookSubject.Household,
        BookSubject.Travel, BookSubject.Law, BookSubject.Stories, BookSubject.Death, BookSubject.Trade,
    };

    private static readonly string[] names = Subjects.Select(s => s.ToString()).ToArray();
    private static readonly string[] means =
    {
        "Kings, wars that are over, families, places.", "Saints, hymns, sermons, parish registers.", "Spells, stars, experiments.", "Herbs, animals, medicine.",
        "Weapons, drill, watch logs, sieges.", "Smiths, builders, miners.", "Kitchens, cellars, inns, good manners.", "Journeys, maps, the sea.",
        "Laws, trials, prisoners.", "Tales, fables, songs.", "Graves, epitaphs, the rites for the dead.", "Money, goods, ledgers.",
    };

    /// <summary>Is it about everything (or about nothing in particular, which is the same)?</summary>
    public static bool IsAnything(BookSubject about) => (about & BookSubject.Anything) == BookSubject.None || (about & BookSubject.Anything) == BookSubject.Anything;

    /// <summary>"faith, death and stories"; "anything".</summary>
    public static string Of(BookSubject about, int most = 12)
    {
        if (IsAnything(about))
            return "anything";
        List<string> all = Subjects.Where(s => (about & s) != 0).Select(s => s.ToString().ToLowerInvariant()).ToList();
        if (all.Count > most)
            return string.Join(", ", all.Take(most)) + "...";
        return all.Count == 1 ? all[0] : string.Join(", ", all.Take(all.Count - 1)) + " and " + all[all.Count - 1];
    }

    /// <summary>
    /// What something is about, as chips to click. None of them on stands for <paramref name="anything"/>. Returns whether it was
    /// changed.
    /// </summary>
    public static bool About(SerializedProperty about, BookSubject anything = BookSubject.Anything)
    {
        var now = (BookSubject)about.intValue;
        int hit = Chips(now);
        if (hit < 0)
            return false;
        BookSubject next = (IsAnything(now) ? BookSubject.None : now) ^ Subjects[hit];
        about.intValue = (int)(IsAnything(next) ? anything : next);
        return true;
    }

    /// <summary>The same for a value of one's own.</summary>
    public static BookSubject About(BookSubject now)
    {
        int hit = Chips(now);
        BookSubject next = hit < 0 ? now : (IsAnything(now) ? BookSubject.None : now) ^ Subjects[hit];
        return IsAnything(next) ? BookSubject.Anything : next;
    }

    private static int Chips(BookSubject now)
    {
        bool anything = IsAnything(now);
        return SMEditorGUI.Chips(names, i => !anything && (now & Subjects[i]) != 0, i => means[i]);
    }

    // ------------------------------------------------------------------ titles

    /// <summary>The height of a line of <see cref="Title"/>.</summary>
    public const float TitleHeight = 22f;

    /// <summary>A line with a book's cover and title. Returns whether it was clicked (to read it).</summary>
    public static bool Title(Rect r, string title, Sprite cover, string note = null, bool gone = false, string tooltip = null)
    {
        var row = new SMEditorGUI.Row(new Rect(r.x + 2f, r.y, r.width - 6f, r.height));
        using (new EditorGUI.DisabledScope(gone))
        {
            SMEditorGUI.Icon(SMEditorGUI.Middle(row.Left(20f, 6f), 20f), cover);
            if (note != null)
                GUI.Label(row.Right(Mathf.Min(row.rest.width * 0.4f, SMEditorGUI.MutedRight.CalcSize(SMEditorGUI.Text(note)).x + 2f)), note, SMEditorGUI.MutedRight);
            return GUI.Button(row.rest, SMEditorGUI.Text(title, tooltip ?? title + "\nClick it to read it."), SMEditorGUI.RowName);
        }
    }

    /// <summary>The cover of a book as it is chosen for a shelf.</summary>
    public static Sprite CoverOf(in BookCollectionSO.Choice c) =>
        c.item != null && c.item.Icon != null ? c.item.Icon : BookModel.Icon(c.look.look, c.look.cover, c.look.trim, c.look.paper);
}

/// <summary>A book as something to read in an editor window: its title, who wrote it, its text paragraph by paragraph.</summary>
internal sealed class BookTextView : IDisposable
{
    // (Unity's labels hold only so many letters: a long text is drawn in pieces, and an endless one only to here.)
    private const int Most = 20000;

    private readonly List<(string text, int look)> lines = new List<(string, int)>();
    private BookSO book;
    private bool ours;
    private Vector2 scroll;
    private string facts = "", more = "";

    /// <summary>Shows a book of yours.</summary>
    public void Show(BookSO it) => Show(it, null);

    /// <summary>Writes the book of a kind with this number and shows it.</summary>
    public void Show(string kind, uint number)
    {
        Dispose();
        Show(WrittenBooks.Write(WrittenBooks.IdOf(kind, number)), kind);
        ours = true;
    }

    private void Show(BookSO it, string kind)
    {
        Dispose();
        book = it;
        scroll = Vector2.zero;
        lines.Clear();
        string text = it.Text ?? "";
        more = text.Length > Most ? $"... and {(text.Length - Most) / 1000} 000 more letters" : "";
        foreach (string raw in (text.Length > Most ? text.Substring(0, Most) : text).Split('\n'))
        {
            string line = raw.Trim();
            if (line == "---")
                lines.Add(("", 2));
            else if (line.StartsWith("#", StringComparison.Ordinal))
                lines.Add((line.TrimStart('#', ' '), 1));
            else
                lines.Add((line == "***" ? "*   *   *" : line, 0));
        }
        int words = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
        facts = $"{words} words, about {BookFields.Of(it.Subjects, 4)}" + (kind != null ? $"  ·  written by the game ({ObjectNames.NicifyVariableName(kind)})" : "");
    }

    public void Dispose()
    {
        if (ours && book != null)
            UnityEngine.Object.DestroyImmediate(book);
        book = null;
        ours = false;
    }

    /// <summary>Title, facts and text; it takes all the height there is.</summary>
    public void Draw()
    {
        GUILayout.Label(book != null ? book.Title : "Nothing", SMEditorGUI.Title);
        if (book != null && book.Author.Length > 0)
            GUILayout.Label(book.Byline, SMEditorGUI.Wrapped);
        SMEditorGUI.Explain(facts);
        SMEditorGUI.Line(3f);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        foreach ((string text, int look) in lines)
        {
            if (look == 2)
                SMEditorGUI.Line(8f);
            else if (text.Length == 0)
                GUILayout.Space(5f);
            else
                GUILayout.Label(text, look == 1 ? EditorStyles.boldLabel : SMEditorGUI.Wrapped);
        }
        if (more.Length > 0)
            SMEditorGUI.Explain(more);
        EditorGUILayout.EndScrollView();
    }
}

/// <summary>
/// A page to read a book on without starting the game: from a shelf's list, a collection, a recipe. A book the game writes itself
/// comes with a button for another one of its kind.
/// </summary>
public sealed class BookPopup : PopupWindowContent
{
    private readonly string kind;
    private uint number;
    private readonly BookTextView view = new BookTextView();

    private BookPopup(BookSO book, string id)
    {
        if (id != null && WrittenBooks.TryParse(id, out kind, out number))
            view.Show(kind, number);
        else
            view.Show(book);
    }

    /// <summary>Opens the text of a book of yours.</summary>
    public static void Open(Rect under, BookSO book)
    {
        if (book != null)
            PopupWindow.Show(under, new BookPopup(book, null));
    }

    /// <summary>Opens a book the game writes itself (see <see cref="WrittenBooks"/>).</summary>
    public static void Open(Rect under, string id) => PopupWindow.Show(under, new BookPopup(null, id));

    /// <summary>Opens what a shelf holds.</summary>
    public static void Open(Rect under, in BookCollectionSO.Choice c)
    {
        if (c.item != null)
            Open(under, c.item.Book);
        else if (c.id != null)
            Open(under, c.id);
    }

    public override Vector2 GetWindowSize() => new Vector2(440f, 540f);

    public override void OnClose() => view.Dispose();

    public override void OnGUI(Rect r)
    {
        const float edge = 8f;
        GUILayout.BeginArea(new Rect(edge, edge * 0.5f, r.width - 2f * edge, r.height - edge));
        using (new SMEditorGUI.Column(r.width - 2f * edge))
        {
            view.Draw();
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
            if (kind != null && GUI.Button(row.Left(150f), SMEditorGUI.Text("Another Of Its Kind", "The same recipe with another number: every book of a kind is another one.")))
            {
                number = BookDice.Mix(number, 77u);
                view.Show(kind, number);
            }
            if (GUI.Button(row.Right(70f), "Close"))
                editorWindow.Close();
        }
        GUILayout.EndArea();
    }
}
#endif
