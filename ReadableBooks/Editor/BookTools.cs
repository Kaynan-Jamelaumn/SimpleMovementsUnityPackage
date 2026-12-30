using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Makes books: the text (<see cref="BookSO"/>), the item for the bag (<see cref="BookItemSO"/>), the model that lies in the world and the icon, all
/// in one step. Used by the Book Maker window and by the menus.
/// </summary>
public static class BookTools
{
    public const string Menu = SMMenu.Root + "Books/";
    public const int MenuAt = SMMenu.Inventory;
    private const string FromText = "Assets/Make A Book From This Text";

    /// <summary>What the book looks like when it lies in the world.</summary>
    public enum Look { Automatic, Book, ThinBook, BigBook, Letter, Scroll }

    public sealed class Order
    {
        public string title = "", author = "", text = "";
        public TextAsset file; // used instead of the text
        public BookSO.BookKind kind = BookSO.BookKind.Book;
        public Color cover = new Color(0.42f, 0.13f, 0.11f), trim = new Color(0.86f, 0.68f, 0.32f);
        public Look look = Look.Automatic;
        /// <summary>What it is about: shelves in fitting rooms have it more often.</summary>
        public BookSubject about = BookSubject.Anything;
        public float price = 5f;
        public int experience, skillPoints, attributePoints;
    }

    public sealed class Made
    {
        public BookSO book;
        public BookItemSO item;
        public GameObject prefab;
    }

    // ------------------------------------------------------------------ menus
    [MenuItem(FromText, true)]
    private static bool CanMakeFromSelection() => SelectedTexts().Count > 0;

    [MenuItem(FromText, false, 60)]
    [MenuItem(Menu + "Make Books From The Selected Text Files", false, MenuAt + 1)]
    private static void MakeFromSelection()
    {
        List<string> files = SelectedTexts();
        if (files.Count == 0)
        {
            Say("Select one or more text files (.txt, .md or .docx) in the Project window first. Every file becomes a book.");
            return;
        }
        MakeFromFiles(files);
    }

    [MenuItem(Menu + "Make The Item And The Model For The Selected Book", false, MenuAt + 2)]
    private static void MakeForSelection()
    {
        List<BookSO> books = Selection.GetFiltered<BookSO>(SelectionMode.Assets).ToList();
        if (books.Count == 0)
        {
            Say("Select a Book in the Project window first (made with Create ▸ SimpleMovements ▸ Book).");
            return;
        }
        foreach (BookSO b in books) MakeItem(b, Look.Automatic, b.IsLetter ? 1f : 5f);
        AssetDatabase.SaveAssets();
    }

    private static List<string> SelectedTexts() =>
        Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath).Where(p => BookText.CanRead(p) && !AssetDatabase.IsValidFolder(p)).ToList();

    /// <summary>Every file becomes a book of its own (its name is the title).</summary>
    public static List<Made> MakeFromFiles(IEnumerable<string> files)
    {
        var all = new List<Made>();
        foreach (string f in files)
        {
            try
            {
                all.Add(Make(OrderFor(f)));
            }
            catch (Exception e) { Debug.LogError($"[Books] {Path.GetFileName(f)}: {e.Message}"); }
        }
        if (all.Count > 0)
        {
            Selection.objects = all.Select(m => (Object)m.item).ToArray();
            EditorGUIUtility.PingObject(all[0].item);
            Debug.Log($"[Books] Made {all.Count} book{(all.Count == 1 ? "" : "s")}: {string.Join(", ", all.Select(m => m.book.Title))}.", all[0].item);
        }
        return all;
    }

    /// <summary>A file as an order: its name is the title; a text file of the project stays linked, so that it can be changed later.</summary>
    public static Order OrderFor(string path)
    {
        var o = new Order { title = TitleOf(path), text = BookText.Read(path) };
        string inProject = path.Replace('\\', '/');
        if (inProject.StartsWith("Assets/", StringComparison.Ordinal) && !path.EndsWith(".docx", StringComparison.OrdinalIgnoreCase) && BookText.IsUtf8(path))
            o.file = AssetDatabase.LoadAssetAtPath<TextAsset>(inProject);
        return o;
    }

    public static string TitleOf(string path) => ObjectNames.NicifyVariableName(Path.GetFileNameWithoutExtension(path).Replace('_', ' ').Trim());

    // ------------------------------------------------------------------ making
    /// <summary>Makes a book with everything that belongs to it, in Resources/SimpleMovements/Items/Books.</summary>
    public static Made Make(Order o)
    {
        if (o == null) throw new ArgumentNullException(nameof(o));
        if (o.file == null && string.IsNullOrWhiteSpace(o.text)) throw new InvalidOperationException("The book has no text yet.");
        string title = string.IsNullOrWhiteSpace(o.title) ? "New Book" : o.title.Trim();
        var book = ScriptableObject.CreateInstance<BookSO>();
        TextAsset file = o.file;
        if (file == null && o.text.Length > 9000) // long texts are easier to change in a file (and the inspector stays quick)
        {
            string txt = SMAssetsEditor.UniquePath(Folder, FileName(title) + " (Text).txt");
            File.WriteAllText(txt, o.text.Replace("\r\n", "\n"));
            AssetDatabase.ImportAsset(txt, ImportAssetOptions.ForceSynchronousImport);
            file = AssetDatabase.LoadAssetAtPath<TextAsset>(txt);
        }
        book.Write(title, o.author, file != null ? "" : o.text.Replace("\r\n", "\n"), o.kind);
        string path = SMAssetsEditor.UniquePath(Folder, FileName(title) + " (Book).asset");
        AssetDatabase.CreateAsset(book, path);
        var so = new SerializedObject(book);
        so.FindProperty("id").stringValue = AssetDatabase.AssetPathToGUID(path);
        so.FindProperty("textFile").objectReferenceValue = file;
        so.FindProperty("coverColor").colorValue = o.cover;
        so.FindProperty("coverTrimColor").colorValue = o.trim;
        so.FindProperty("subjects").intValue = (int)o.about;
        so.FindProperty("experience").intValue = Mathf.Max(0, o.experience);
        so.FindProperty("skillPoints").intValue = Mathf.Max(0, o.skillPoints);
        so.FindProperty("attributePoints").intValue = Mathf.Max(0, o.attributePoints);
        so.ApplyModifiedPropertiesWithoutUndo();
        Made made = MakeItem(book, o.look, o.price);
        AssetDatabase.SaveAssets();
        return made;
    }

    private const string Folder = SMAssets.Items + "/Books";

    /// <summary>The item, the model in the world and the icon of a book that has none yet.</summary>
    public static Made MakeItem(BookSO book, Look look, float price)
    {
        string name = FileName(book.Title);
        var item = ScriptableObject.CreateInstance<BookItemSO>();
        AssetDatabase.CreateAsset(item, SMAssetsEditor.UniquePath(Folder, name + ".asset"));
        GameObject prefab = MakeModel(book, item, look, name, out string model);
        Sprite icon = BookIcon.Make(model, book.CoverColor, book.CoverTrimColor, book.PaperColor, SMAssetsEditor.UniquePath(Folder, name + "_Icon.png"));
        item.Setup(book, prefab, icon);
        var so = new SerializedObject(item);
        so.FindProperty("price").floatValue = Mathf.Max(0f, price);
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(item);
        AssetDatabase.SaveAssets();
        InjuryEditorTools.RegisterInItemDatabase(new ItemSO[] { item });
        return new Made { book = book, item = item, prefab = prefab };
    }

    /// <summary>The pack's model in the book's colours: it can be read where it lies and taken along.</summary>
    private static GameObject MakeModel(BookSO book, BookItemSO item, Look look, string name, out string model)
    {
        if (look == Look.Automatic)
        {
            int pages = Pages(book);
            look = book.IsLetter ? Look.Letter : pages <= 12 ? Look.ThinBook : pages <= 70 ? Look.Book : Look.BigBook;
        }
        model = look.ToString();
        GameObject plain = PackPrefab(model);
        if (plain == null)
        {
            Debug.LogWarning($"[Books] The model '{model}' is missing (ReadableBooks/Models). The book works, but it has no model to lie in the world.", book);
            return null;
        }
        GameObject copy = Object.Instantiate(plain);
        try
        {
            copy.name = name;
            foreach (Renderer r in copy.GetComponentsInChildren<Renderer>(true))
                r.sharedMaterials = r.sharedMaterials.Select(m => Colored(m, book)).ToArray();
            var pick = copy.AddComponent<ItemPickable>();
            pick.itemScriptableObject = item;
            pick.quantity = 1;
            pick.spinInWorld = false;
            copy.AddComponent<ReadableBook>().Book = book;
            return PrefabUtility.SaveAsPrefabAsset(copy, SMAssetsEditor.UniquePath(Folder, name + ".prefab"));
        }
        finally { Object.DestroyImmediate(copy); }
    }

    /// <summary>The cover's materials in the book's own colours (books of the same colour share them).</summary>
    private static Material Colored(Material m, BookSO book)
    {
        if (m == null) return null;
        Color c;
        if (m.name.StartsWith("Book_Cover", StringComparison.Ordinal)) c = book.CoverColor;
        else if (m.name.StartsWith("Book_Trim", StringComparison.Ordinal)) c = book.CoverTrimColor;
        else return m;
        string path = SMAssetsEditor.Folder(Folder + "/Materials") + $"/{m.name}_{ColorUtility.ToHtmlStringRGB(c)}.mat";
        var own = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (own != null) return own;
        own = new Material(m);
        if (own.HasProperty("_BaseColor")) own.SetColor("_BaseColor", c);
        if (own.HasProperty("_Color")) own.SetColor("_Color", c);
        AssetDatabase.CreateAsset(own, path);
        return own;
    }

    // ------------------------------------------------------------------ helpers
    /// <summary>The folder ReadableBooks, wherever it lies in the project.</summary>
    public static string PackFolder
    {
        get
        {
            foreach (string guid in AssetDatabase.FindAssets(nameof(BookTools) + " t:MonoScript"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(p) == nameof(BookTools)) return Path.GetDirectoryName(Path.GetDirectoryName(p)).Replace('\\', '/');
            }
            return "Assets/Scripts/ReadableBooks";
        }
    }

    private static GameObject PackPrefab(string name) => AssetDatabase.LoadAssetAtPath<GameObject>($"{PackFolder}/Models/{name}.prefab");

    private static string FileName(string title)
    {
        string s = SMAssetsEditor.CleanFileName(title).Replace('/', '_').Trim(' ', '.');
        if (s.Length > 60) s = s.Substring(0, 60).Trim(' ', '.');
        return s.Length > 0 ? s : "Book";
    }

    /// <summary>About how many pages a text fills (what is really shown is measured in the game).</summary>
    public static int Pages(BookSO book)
    {
        if (book == null) return 0;
        return Pages(book.Text, book.Pictures.Count, book.TextSize > 0f ? book.TextSize : 29f, book.ChaptersOnNewPages) + (book.HasTitlePage ? 1 : 0);
    }

    public static int Pages(string text, int pictures = 0, float size = 29f, bool chapterPages = true)
    {
        float across = BookPageView.TextArea.width / (size * 0.41f), down = BookPageView.TextArea.height / (size * 1.27f);
        int pages = 0;
        foreach (BookPaging.Part part in BookPaging.Prepare(text ?? "", pictures, "", "", "", "", chapterPages))
        {
            if (part.picture >= 0)
            {
                pages++;
                continue;
            }
            float lines = 0f;
            foreach (string p in part.text.Split('\n')) lines += Mathf.Max(1f, Mathf.Ceil(p.Length / across)) + 0.26f;
            pages += Mathf.Max(1, Mathf.CeilToInt(lines / down));
        }
        return pages;
    }

    /// <summary>The headings found in a text.</summary>
    public static List<string> Chapters(string text)
    {
        var list = new List<string>();
        foreach (BookPaging.Part part in BookPaging.Prepare(text ?? "", 0, "", "", "", "", true))
            foreach ((int start, int end) h in part.headings) list.Add(part.text.Substring(h.start, h.end - h.start).Trim());
        return list;
    }

    /// <summary>The item that carries a book (null = none yet).</summary>
    public static BookItemSO ItemOf(BookSO book) =>
        AssetDatabase.FindAssets("t:" + nameof(BookItemSO)).Select(g => AssetDatabase.LoadAssetAtPath<BookItemSO>(AssetDatabase.GUIDToAssetPath(g)))
            .FirstOrDefault(i => i != null && i.Book == book);

    /// <summary>In Play Mode: puts a book into the bag of this machine's player.</summary>
    public static void GiveNow(BookItemSO item)
    {
        CombatEntity me = Application.isPlaying ? PlayerLocator.Local : null;
        if (me == null) Say("There is no player yet: press Play first and wait until the player is in the world.");
        else if (!BookReading.Give(me.gameObject, item)) Say("The book could not be given: the bag is full, or this is a client of a network game (only the server gives items).");
    }

    public static void Say(string what) => EditorUtility.DisplayDialog("Books", what, "OK");
}
