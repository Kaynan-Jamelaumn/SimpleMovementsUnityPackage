using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// A book that can be read: its text, how it looks and what reading it for the first time gives. Put it on a <see cref="ReadableBook"/> (a book
/// lying in the world) or on a <see cref="BookItemSO"/> (a book in the bag); one text can be both.
/// <para>Create one with Assets ▸ Create ▸ SimpleMovements ▸ Book, or from a text file with Tools ▸ SimpleMovements ▸ Books.</para>
/// </summary>
[CreateAssetMenu(fileName = "New Book", menuName = "SimpleMovements/Book", order = 40)]
public class BookSO : ScriptableObject
{
    public enum BookKind
    {
        [Tooltip("A bound book: it opens, its pages are turned.")]
        Book,
        [Tooltip("One sheet of paper: a letter, a note, a notice.")]
        Letter
    }

    [Header("Text")]
    [Tooltip("Shown on the cover, on the first page and in the prompt (\"Read  The Lamp in the Tower\").")]
    [SerializeField] private string title = "New Book";
    [Tooltip("Shown under the title (empty = nothing).")]
    [SerializeField] private string author = "";
    [SerializeField] private BookKind kind = BookKind.Book;
    [Tooltip("What it is about: a shelf prefers books that fit the room it stands in (a chapel's shelf holds books of faith).")]
    [SerializeField] private BookSubject subjects = BookSubject.Anything;
    [Tooltip("Drop the text here. Paragraphs, chapters and pages are made by themselves. If you want more: a line that starts with # is a chapter's heading (## a smaller one); a line with only --- begins a new page; " +
             "a line with only *** is a small break; [picture 1] on a line of its own is a page with the first picture below. An empty line begins a new " +
             "paragraph. <b>, <i> and the other TextMeshPro tags work.")]
    [SerializeField, TextArea(12, 40)] private string text = "";
    [Tooltip("A text file used instead of the text above (easier for long books).")]
    [SerializeField] private TextAsset textFile;
    [Tooltip("Paste any text: paragraphs and chapter headings (\"Chapter 3\", \"Prologue\"...) are found by themselves, lines that were broken for another " +
             "page are joined. Off = exactly the lines as they are written.")]
    [SerializeField] private bool tidyText = true;
    [Tooltip("Pictures for [picture 1], [picture 2]...")]
    [SerializeField] private Texture2D[] pictures = new Texture2D[0];
    [Tooltip("Begin with a page that shows the title and the author (books only).")]
    [SerializeField] private bool titlePage = true;
    [Tooltip("Every chapter begins on a new page (books only).")]
    [SerializeField] private bool chaptersOnNewPages = true;
    [Tooltip("Make the first letter of the text and of every chapter bigger.")]
    [SerializeField] private bool bigFirstLetter = true;

    [Header("Look")]
    [SerializeField] private Color coverColor = new Color(0.42f, 0.13f, 0.11f);
    [Tooltip("The lines and the title on the cover.")]
    [SerializeField] private Color coverTrimColor = new Color(0.86f, 0.68f, 0.32f);
    [SerializeField] private Color paperColor = new Color(0.95f, 0.89f, 0.76f);
    [SerializeField] private Color inkColor = new Color(0.2f, 0.13f, 0.09f);
    [Tooltip("The size of the writing (0 = as in the Book Style).")]
    [SerializeField, Min(0f)] private float textSize;
    [Tooltip("Its own font (empty = the Book Style's: one for books, a handwriting for letters).")]
    [SerializeField] private TMP_FontAsset font;
    [Tooltip("Its own font for the title and the headings (empty = the Book Style's).")]
    [SerializeField] private TMP_FontAsset titleFont;

    [Header("The first time a character reads it")]
    [Tooltip("Experience given once per character (0 = none).")]
    [SerializeField, Min(0)] private int experience;
    [Tooltip("Skill points given once per character, like a skill book (0 = none).")]
    [SerializeField, Min(0)] private int skillPoints;
    [Tooltip("Attribute points given once per character (0 = none).")]
    [SerializeField, Min(0)] private int attributePoints;
    [Tooltip("A line shown then (empty = one is made from what it gives).")]
    [SerializeField] private string firstReadMessage = "";

    [SerializeField, HideInInspector] private string id = "";

    public string Title => string.IsNullOrWhiteSpace(title) ? name : title.Trim();
    public string Author => author != null ? author.Trim() : "";
    /// <summary>
    /// Who wrote it, in words: "By Ivo Barrow", "From Ivo Barrow" (a letter); as it is where it says so itself ("Told By Ivo Barrow").
    /// </summary>
    public string Byline
    {
        get
        {
            string who = Author;
            if (who.Length == 0) return "";
            bool says = who[0] == '(' || who.StartsWith("By ", System.StringComparison.OrdinalIgnoreCase) || who.IndexOf(" by ", System.StringComparison.OrdinalIgnoreCase) > 0;
            return says ? who : (IsLetter ? "From " : "By ") + who;
        }
    }
    public BookKind Kind => kind;
    public bool IsLetter => kind == BookKind.Letter;
    public BookSubject Subjects => subjects == BookSubject.None ? BookSubject.Anything : subjects;
    /// <summary>The text as it was written.</summary>
    public string Source => textFile != null ? textFile.text : text ?? "";
    /// <summary>The text as it is laid out (<see cref="BookPaging.Tidy"/>).</summary>
    public string Text
    {
        get
        {
            string t = tidyText ? BookPaging.Tidy(Source, IsLetter) : Source;
            return HasTitlePage ? BookPaging.WithoutTitle(t, Title) : t;
        }
    }
    public IReadOnlyList<Texture2D> Pictures => pictures;
    public bool HasTitlePage => titlePage && kind == BookKind.Book;
    public bool ChaptersOnNewPages => chaptersOnNewPages && kind == BookKind.Book;
    public bool BigFirstLetter => bigFirstLetter;
    public Color CoverColor => coverColor;
    public Color CoverTrimColor => coverTrimColor;
    public Color PaperColor => paperColor;
    public Color InkColor => inkColor;
    public float TextSize => textSize;
    public TMP_FontAsset Font => font;
    public TMP_FontAsset TitleFont => titleFont;
    public int Experience => experience;
    public int SkillPoints => skillPoints;
    public int AttributePoints => attributePoints;
    public bool GivesSomething => experience > 0 || skillPoints > 0 || attributePoints > 0;

    /// <summary>What it is remembered by when a character has read it: the same in every session (the asset's own id).</summary>
    public string Id => string.IsNullOrEmpty(id) ? name : id;

    /// <summary>The line shown after the first reading ("" = none).</summary>
    public string FirstReadMessage
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(firstReadMessage)) return firstReadMessage.Trim();
            var parts = new List<string>();
            if (experience > 0) parts.Add($"{experience} experience");
            if (skillPoints > 0) parts.Add(skillPoints == 1 ? "1 skill point" : $"{skillPoints} skill points");
            if (attributePoints > 0) parts.Add(attributePoints == 1 ? "1 attribute point" : $"{attributePoints} attribute points");
            return parts.Count > 0 ? $"You learned something from \"{Title}\": {string.Join(", ", parts)}." : "";
        }
    }

    /// <summary>
    /// Fills a book made by code (a letter a quest writes, a player's own book). With <paramref name="tidy"/> off the text is laid out
    /// exactly as it is written.
    /// </summary>
    public void Write(string newTitle, string newAuthor, string newText, BookKind newKind = BookKind.Book, string newId = null, bool tidy = true)
    {
        title = newTitle ?? "";
        author = newAuthor ?? "";
        text = newText ?? "";
        textFile = null;
        kind = newKind;
        tidyText = tidy;
        if (newId != null) id = newId;
        Changed?.Invoke(this);
    }

    /// <summary>The colours of a book made by code, and what it is about.</summary>
    public void Paint(Color cover, Color trim, BookSubject about = BookSubject.Anything)
    {
        coverColor = cover;
        coverTrimColor = trim;
        subjects = about;
    }

    /// <summary>A book's text changed (an open one is laid out again).</summary>
    public static event Action<BookSO> Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Changed = null;

#if UNITY_EDITOR
    private void OnValidate()
    {
        string path = UnityEditor.AssetDatabase.GetAssetPath(this);
        string own = string.IsNullOrEmpty(path) ? "" : UnityEditor.AssetDatabase.AssetPathToGUID(path);
        if (!string.IsNullOrEmpty(own) && id != own)
        {
            id = own; // a copied asset gets an id of its own too
            UnityEditor.EditorUtility.SetDirty(this);
        }
        if (Application.isPlaying) Changed?.Invoke(this);
    }
#endif
}
