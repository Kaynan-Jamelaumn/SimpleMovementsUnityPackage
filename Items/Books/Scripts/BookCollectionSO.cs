using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Which books stand on shelves (<see cref="BookShelf"/>): your own - all of them by themselves, or only the ones listed here - and
/// between them books the game writes itself (<see cref="WrittenBooks"/>), so that a library is full and no two books are the same.
/// <para>The one used by shelves without a collection of their own is <c>Resources/ReadableBooks/Book Collection</c>.</para>
/// </summary>
[CreateAssetMenu(fileName = "Book Collection", menuName = "SimpleMovements/Book Collection", order = 42)]
public class BookCollectionSO : ScriptableObject
{
    public const string ResourcesPath = "ReadableBooks/Book Collection";

    [Serializable]
    public sealed class Entry
    {
        [Tooltip("The item of the book.")]
        public BookItemSO book;
        [Tooltip("How often it is found, compared with the others (1 = normal, 0.2 = rare, 0 = never).")]
        [Min(0f)] public float often = 1f;
    }

    [Header("Your books")]
    [Tooltip("Books that are found on the shelves. A book that is not listed is found too while Every Book is on.")]
    [SerializeField] private List<Entry> books = new List<Entry>();
    [Tooltip("Also use every other book item of the game: what the Book Maker made, and everything in the Item Database.")]
    [SerializeField] private bool everyBook = true;
    [Tooltip("Letters and notes stand on shelves too.")]
    [SerializeField] private bool letters;

    [Header("Books the game writes itself")]
    [Tooltip("Share of the books on a shelf that the game writes itself: annals, ledgers, herbals, songs... Every one can be read and taken. 0 = only your own " +
             "books (a shelf then holds each of them at most once and may stay half empty).")]
    [SerializeField, Range(0f, 1f)] private float writtenShare = 0.88f;
    [Tooltip("Kinds that are not used (the names of the text files in Resources/ReadableBooks/Written).")]
    [SerializeField] private List<string> leaveOut = new List<string>();
    [Tooltip("What such a book weighs (a thin one half, a heavy one twice as much).")]
    [SerializeField, Min(0f)] private float writtenWeight = 0.5f;
    [Tooltip("What such a book is worth (a thin one half, a heavy one twice as much). Keep it low: there are thousands of them.")]
    [SerializeField, Min(0f)] private float writtenPrice = 1f;

    public float WrittenWeight => writtenWeight;
    public float WrittenPrice => writtenPrice;
    public float WrittenShare
    {
        get => writtenShare;
        set => writtenShare = Mathf.Clamp01(value);
    }

    // ------------------------------------------------------------------ the one in use
    private static BookCollectionSO standard;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => standard = null;

    /// <summary>The collection of shelves without one of their own (never null).</summary>
    public static BookCollectionSO Default
    {
        get
        {
            if (standard == null) standard = Resources.Load<BookCollectionSO>(ResourcesPath);
            if (standard == null)
            {
                standard = CreateInstance<BookCollectionSO>();
                standard.name = "Book Collection (default)";
                standard.hideFlags = HideFlags.DontSave;
            }
            return standard;
        }
        set => standard = value;
    }

    // ------------------------------------------------------------------ choosing
    /// <summary>One book for a shelf: an item of the game, or the id of one the game writes.</summary>
    public struct Choice
    {
        public BookItemSO item;
        public string id;
        public BookModel.Volume look;

        public bool IsNone => item == null && id == null;
        public string Title => item != null ? (item.Book != null ? item.Book.Title : item.Name) : id != null ? WrittenBooks.TitleOf(id) : "";
        /// <summary>The item to read and to carry (a written book is made now).</summary>
        public BookItemSO Item => item != null ? item : id != null ? WrittenBooks.Resolve(id) : null;
    }

    [NonSerialized] private List<Entry> own;
    [NonSerialized] private float ownWeight;

    private void OnEnable() => own = null;
    private void OnValidate() => own = null;

    /// <summary>Looks for your books again at the next use (some were added since).</summary>
    public void Reload() => own = null;

    /// <summary>
    /// How likely a book written by the game is of this kind, on a shelf about <paramref name="about"/> (compared with the other kinds;
    /// 0 = never). Rolled sheets lie only where a shelf has room for them (<paramref name="scroll"/>).
    /// </summary>
    public float ChanceOf(BookRecipe kind, BookSubject about, bool scroll) => WeightOf(kind, about, scroll);

    /// <summary>Your books, each once, in an order that is the same on every machine.</summary>
    public IReadOnlyList<Entry> Own
    {
        get
        {
            if (own != null) return own;
            own = new List<Entry>();
            var known = new HashSet<BookItemSO>();
            foreach (Entry e in books)
                if (e != null && e.book != null && known.Add(e.book) && e.often > 0f && Fits(e.book)) own.Add(e);
            if (everyBook)
            {
                var more = new List<BookItemSO>();
                ItemDatabase database = ItemDatabase.Instance;
                if (database != null)
                    foreach (ItemDatabase.Entry e in database.items)
                        if (e.item is BookItemSO b && known.Add(b) && Fits(b)) more.Add(b);
                foreach (BookItemSO b in Resources.LoadAll<BookItemSO>(SMAssets.ResourcePath(SMAssets.Items, "Books")))
                    if (b != null && known.Add(b) && Fits(b)) more.Add(b);
                more.Sort((a, b) => string.CompareOrdinal(a.Book.Id, b.Book.Id));
                foreach (BookItemSO b in more) own.Add(new Entry { book = b });
            }
            ownWeight = 0f;
            foreach (Entry e in own) ownWeight += e.often;
            return own;
        }
    }

    private bool Fits(BookItemSO item) => !(item is WrittenBookSO) && item.Book != null && item.Prefab != null && (letters || !item.Book.IsLetter);

    /// <summary>The item of a listed book by the id of its text (<see cref="BookSO.Id"/>), or null.</summary>
    public BookItemSO Find(string bookId)
    {
        foreach (Entry e in books)
            if (e != null && e.book != null && e.book.Book != null && e.book.Book.Id == bookId) return e.book;
        foreach (Entry e in Own)
            if (e.book.Book.Id == bookId) return e.book;
        return null;
    }

    /// <summary>What already stands on a shelf: nothing comes twice if it can be helped.</summary>
    public sealed class Shelf
    {
        internal readonly HashSet<BookItemSO> items = new HashSet<BookItemSO>();
        internal readonly HashSet<string> titles = new HashSet<string>();
    }

    /// <summary>Chooses the next book for a shelf about <paramref name="about"/>.</summary>
    public Choice Choose(BookDice dice, BookSubject about, Shelf on, bool scroll = false)
    {
        IReadOnlyList<Entry> mine = Own;
        if (!scroll && mine.Count > 0 && !dice.Chance(writtenShare))
        {
            for (int tries = 0; tries < 6; tries++)
            {
                BookItemSO item = Weighted(dice, mine, ownWeight);
                if (item == null || on.items.Contains(item)) continue;
                // A book about something else is a rare find here.
                if ((item.Book.Subjects & about) == 0 && !dice.Chance(0.12f)) continue;
                on.items.Add(item);
                return new Choice { item = item, look = LookOf(item.Book, dice) };
            }
        }
        if (writtenShare <= 0f && !scroll) return default;
        Choice c = default;
        for (int tries = 0; tries < 5; tries++)
        {
            c = Written(dice, about, scroll);
            if (c.IsNone || on.titles.Add(c.Title)) break;
        }
        return c;
    }

    private static BookItemSO Weighted(BookDice dice, IReadOnlyList<Entry> from, float all)
    {
        float at = dice.Value() * all;
        foreach (Entry e in from)
        {
            at -= e.often;
            if (at < 0f) return e.book;
        }
        return null;
    }

    /// <summary>A book the game writes, of a kind that fits.</summary>
    public Choice Written(BookDice dice, BookSubject about, bool scroll = false)
    {
        IReadOnlyList<BookRecipe> kinds = WrittenBooks.Kinds;
        float all = 0f;
        for (int i = 0; i < kinds.Count; i++) all += WeightOf(kinds[i], about, scroll);
        if (all <= 0f) return default;
        float at = dice.Value() * all;
        for (int i = 0; i < kinds.Count; i++)
        {
            at -= WeightOf(kinds[i], about, scroll);
            if (at < 0f) return OfKind(kinds[i], dice.Next(), dice);
        }
        return default;
    }

    private float WeightOf(BookRecipe kind, BookSubject about, bool scroll)
    {
        if ((kind.Look == BookLook.Scroll) != scroll || leaveOut.Contains(kind.Kind)) return 0f;
        if (about == BookSubject.Anything || about == BookSubject.None) return kind.Weight;
        return (kind.Subjects & about) != 0 ? kind.Weight : kind.Weight * 0.06f;
    }

    /// <summary>The book of a kind with a number, and what it looks like.</summary>
    public static Choice OfKind(BookRecipe kind, uint number, BookDice dice)
    {
        var writer = new BookWriter(kind, null, number);
        BookModel.Volume v = Sized(kind.Look, dice);
        v.cover = writer.Cover;
        v.trim = writer.Trim;
        v.paper = BookModel.Paper * dice.Between(0.88f, 1.05f);
        return new Choice { id = WrittenBooks.IdOf(kind.Kind, number), look = v };
    }

    private static BookModel.Volume LookOf(BookSO book, BookDice dice)
    {
        int letters = book.Source.Length;
        BookModel.Volume v = Sized(book.IsLetter || letters < 1200 ? BookLook.ThinBook : letters < 24000 ? BookLook.Book : BookLook.BigBook, dice);
        v.cover = book.CoverColor;
        v.trim = book.CoverTrimColor;
        v.paper = book.PaperColor;
        return v;
    }

    private static BookModel.Volume Sized(BookLook look, BookDice dice)
    {
        var v = new BookModel.Volume { look = look, pattern = dice.Between(0, 4) };
        switch (look)
        {
            case BookLook.ThinBook:
                v.thickness = dice.Between(0.016f, 0.026f);
                v.height = dice.Between(0.19f, 0.245f);
                v.depth = dice.Between(0.135f, 0.165f);
                break;
            case BookLook.BigBook:
                v.thickness = dice.Between(0.055f, 0.088f);
                v.height = dice.Between(0.28f, 0.335f);
                v.depth = dice.Between(0.2f, 0.24f);
                break;
            case BookLook.Scroll:
                v.thickness = dice.Between(0.042f, 0.06f);
                v.height = dice.Between(0.25f, 0.34f);
                v.depth = v.thickness;
                break;
            default:
                v.thickness = dice.Between(0.03f, 0.056f);
                v.height = dice.Between(0.215f, 0.28f);
                v.depth = dice.Between(0.15f, 0.195f);
                break;
        }
        return v;
    }
}
