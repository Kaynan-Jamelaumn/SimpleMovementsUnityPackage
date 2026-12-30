using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// The books the game writes itself, so that every book of a shelf can be read and no two are the same. Such a book is only an id
/// ("tome:Annals:5F3A2211": its kind and a number); every machine makes the same book out of the same id, so it can be carried,
/// dropped, traded, saved and sent like any other item without anything being stored.
/// <para>The kinds are text files in Resources folders named <c>ReadableBooks/Written</c> (see <see cref="BookRecipe"/>).</para>
/// </summary>
public static class WrittenBooks
{
    public const string Prefix = "tome:";
    /// <summary>Your own books that are not in the Item Database are named "book:" and the id of their text.</summary>
    public const string OwnPrefix = "book:";
    /// <summary>Where the kinds are (inside any Resources folder).</summary>
    public const string Folder = "ReadableBooks/Written";
    private const string WordsFile = "_Words";

    private static readonly Dictionary<string, BookRecipe> kinds = new Dictionary<string, BookRecipe>(StringComparer.Ordinal);
    private static readonly List<BookRecipe> all = new List<BookRecipe>();
    private static readonly Dictionary<string, WrittenBookSO> made = new Dictionary<string, WrittenBookSO>(StringComparer.Ordinal);
    private static readonly Source source = new Source();
    private static BookRecipe words;
    private static bool read;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Reload();
        made.Clear();
    }

    // Registered when anything first uses written books (tools and Edit Mode too) and again before each play session.
    static WrittenBooks() => ItemDatabase.AddSource(source);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterSource() => ItemDatabase.AddSource(source);

    private sealed class Source : IRuntimeItemSource
    {
        public bool Owns(string id) => IsId(id) || IsOwn(id);
        public ItemSO Find(string id) => IsOwn(id) ? BookCollectionSO.Default.Find(id.Substring(OwnPrefix.Length)) : Resolve(id);
        // Every machine writes the book from the id alone.
        public string Export(string id) => null;
        public ItemSO Import(string id, string definition) => Find(id);
        private static bool IsOwn(string id) => id != null && id.StartsWith(OwnPrefix, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ the kinds
    /// <summary>Every kind of book that can be written, in the order of their names.</summary>
    public static IReadOnlyList<BookRecipe> Kinds
    {
        get
        {
            ReadKinds();
            return all;
        }
    }

    /// <summary>The lists every kind may use (the file <c>_Words</c>; null = there is none).</summary>
    public static BookRecipe Words
    {
        get
        {
            ReadKinds();
            return words;
        }
    }

    /// <summary>The kind with a name (null = there is none).</summary>
    public static BookRecipe Kind(string name)
    {
        ReadKinds();
        return name != null && kinds.TryGetValue(name, out BookRecipe r) ? r : null;
    }

    /// <summary>Reads the files again at the next use (a file was changed or added).</summary>
    public static void Reload()
    {
        read = false;
        kinds.Clear();
        all.Clear();
        words = null;
    }

    private static void ReadKinds()
    {
        if (read) return;
        read = true;
        var files = new List<KeyValuePair<string, string>>();
        foreach (TextAsset file in Resources.LoadAll<TextAsset>(Folder))
            if (file != null) files.Add(new KeyValuePair<string, string>(file.name, file.text));
        Use(files);
    }

    /// <summary>Uses these files (name and text) as the kinds of books (tests, a game's own loading).</summary>
    public static void Use(IEnumerable<KeyValuePair<string, string>> files)
    {
        Reload();
        read = true;
        foreach (KeyValuePair<string, string> file in files)
        {
            BookRecipe r = BookRecipe.Read(file.Key, file.Value);
            foreach (string problem in r.Problems) Debug.LogWarning($"[Books] {Folder}/{file.Key}: {problem}");
            if (file.Key == WordsFile) words = r;
            else if (!file.Key.StartsWith("_", StringComparison.Ordinal) && r.Titles.Count > 0 && r.Body.Count > 0 && !kinds.ContainsKey(file.Key))
            {
                kinds.Add(file.Key, r);
                all.Add(r);
            }
        }
        // The same order everywhere: shelves choose by it.
        all.Sort((a, b) => string.CompareOrdinal(a.Kind, b.Kind));
    }

    // ------------------------------------------------------------------ ids
    public static string IdOf(string kind, uint number) => Prefix + kind + ":" + number.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>Is this the id of a book the game writes itself?</summary>
    public static bool IsId(string id) => id != null && id.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool TryParse(string id, out string kind, out uint number)
    {
        kind = null;
        number = 0;
        if (!IsId(id)) return false;
        int colon = id.LastIndexOf(':');
        if (colon <= Prefix.Length) return false;
        kind = id.Substring(Prefix.Length, colon - Prefix.Length);
        return uint.TryParse(id.Substring(colon + 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out number);
    }

    // ------------------------------------------------------------------ books
    /// <summary>The writer of a book (null: not such an id, or its kind is gone).</summary>
    public static BookWriter WriterOf(string id)
    {
        if (!TryParse(id, out string kind, out uint number)) return null;
        BookRecipe r = Kind(kind);
        return r != null ? new BookWriter(r, words, number) : null;
    }

    /// <summary>The title of a book, without writing it.</summary>
    public static string TitleOf(string id) => WriterOf(id)?.Title ?? "An Old Book";

    /// <summary>The item of an id: the same one every time (null = not such an id).</summary>
    public static WrittenBookSO Resolve(string id)
    {
        if (!TryParse(id, out string kind, out _)) return null;
        if (made.TryGetValue(id, out WrittenBookSO known) && known != null) return known;
        BookWriter w = WriterOf(id);
        BookRecipe r = Kind(kind);
        var item = ScriptableObject.CreateInstance<WrittenBookSO>();
        item.hideFlags = HideFlags.DontSave;
        ((UnityEngine.Object)item).name = id.Replace(':', '_');
        item.Setup(id, w != null ? w.Title : "An Old Book", r != null ? r.Look : BookLook.Book, w != null ? w.Cover : new Color(0.42f, 0.13f, 0.11f),
            w != null ? w.Trim : new Color(0.86f, 0.68f, 0.32f));
        made[id] = item;
        return item;
    }

    /// <summary>Writes the text of an id (never null).</summary>
    public static BookSO Write(string id)
    {
        BookWriter w = WriterOf(id);
        BookRecipe r = TryParse(id, out string kind, out _) ? Kind(kind) : null;
        var book = ScriptableObject.CreateInstance<BookSO>();
        book.hideFlags = HideFlags.DontSave;
        ((UnityEngine.Object)book).name = id ?? "tome";
        if (w == null) book.Write("An Old Book", "", "The ink has faded. Nothing can be read any more.", BookSO.BookKind.Book, id, false);
        else
        {
            // A rolled sheet is one sheet.
            book.Write(w.Title, w.Author, w.Write(), r != null && r.Look == BookLook.Scroll ? BookSO.BookKind.Letter : BookSO.BookKind.Book, id, false);
            book.Paint(w.Cover, w.Trim, r != null ? r.Subjects : BookSubject.Anything);
        }
        return book;
    }
}

/// <summary>A book written by the game, as an item: made from its id (see <see cref="WrittenBooks"/>); its text is written when it is first opened.</summary>
public sealed class WrittenBookSO : BookItemSO
{
    [NonSerialized] private string id;

    public override string RuntimeId => id;

    public override BookSO Book
    {
        get
        {
            if (book == null && id != null) book = WrittenBooks.Write(id);
            return book;
        }
    }

    public void Setup(string newId, string title, BookLook look, Color cover, Color trim)
    {
        id = newId;
        name = title;
        description = look == BookLook.Scroll ? "A rolled sheet with writing on it." : "An old book. It can be read.";
        BookCollectionSO collection = BookCollectionSO.Default;
        weight = collection.WrittenWeight * (look == BookLook.BigBook ? 2f : look == BookLook.Book ? 1f : 0.5f);
        price = collection.WrittenPrice * (look == BookLook.BigBook ? 2f : look == BookLook.Book ? 1f : 0.5f);
        icon = BookModel.Icon(look, cover, trim, BookModel.Paper);
        prefab = BookModel.OnTheGround(look, cover, trim, BookModel.Paper);
    }
}
