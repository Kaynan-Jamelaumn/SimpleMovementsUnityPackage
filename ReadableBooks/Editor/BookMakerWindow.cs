using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools ▸ SimpleMovements ▸ Books ▸ Book Maker: put a text in (paste it, or drop a file), press one button, and it is a book with an item for the bag,
/// a model that lies in the world and an icon. Paragraphs, chapters and pages are made by themselves.
/// </summary>
public class BookMakerWindow : EditorWindow
{
    private const int Shown = 9000; // letters a text field shows without trouble

    [SerializeField] private string bookTitle = "";
    [SerializeField] private string author = "";
    [SerializeField] private string text = "";
    [SerializeField] private TextAsset file;
    [SerializeField] private BookSO.BookKind kind;
    [SerializeField] private Color cover = new Color(0.42f, 0.13f, 0.11f);
    [SerializeField] private Color trim = new Color(0.86f, 0.68f, 0.32f);
    [SerializeField] private BookTools.Look look;
    [SerializeField] private BookSubject about = BookSubject.Anything;
    [SerializeField] private float price = 5f;
    [SerializeField] private int experience, skillPoints, attributePoints;
    [SerializeField] private bool gives;
    [SerializeField] private BookItemSO last;

    private Vector2 scroll, textScroll;
    private string counted;
    private BookSO.BookKind countedAs;
    private int pages, words;
    private List<string> chapters = new List<string>();

    private static readonly (string name, Color cover, Color trim)[] Colors =
    {
        ("Red", new Color(0.42f, 0.13f, 0.11f), new Color(0.86f, 0.68f, 0.32f)), ("Blue", new Color(0.13f, 0.21f, 0.4f), new Color(0.8f, 0.8f, 0.84f)),
        ("Green", new Color(0.13f, 0.29f, 0.18f), new Color(0.86f, 0.68f, 0.32f)), ("Brown", new Color(0.33f, 0.2f, 0.11f), new Color(0.78f, 0.6f, 0.34f)),
        ("Black", new Color(0.11f, 0.1f, 0.11f), new Color(0.74f, 0.74f, 0.78f)), ("Purple", new Color(0.28f, 0.13f, 0.34f), new Color(0.88f, 0.72f, 0.36f)),
        ("Teal", new Color(0.09f, 0.3f, 0.32f), new Color(0.86f, 0.68f, 0.32f)), ("Ochre", new Color(0.62f, 0.42f, 0.14f), new Color(0.3f, 0.16f, 0.08f)),
    };

    [MenuItem(BookTools.Menu + "Book Maker", false, BookTools.MenuAt)]
    public static void Open()
    {
        var w = GetWindow<BookMakerWindow>("Book Maker");
        w.minSize = new Vector2(430f, 520f);
    }

    private string Source => file != null ? file.text : text;

    private void OnGUI()
    {
        TakeDrops();
        scroll = EditorGUILayout.BeginScrollView(scroll);
        EditorGUILayout.HelpBox("Paste your text or drop a file (.txt, .md, .docx) anywhere into this window. Paragraphs, chapters and pages are made by themselves.", MessageType.Info);
        bookTitle = EditorGUILayout.TextField("Title", bookTitle);
        author = EditorGUILayout.TextField(new GUIContent("Author", "Empty = not shown."), author);
        kind = (BookSO.BookKind)EditorGUILayout.EnumPopup(new GUIContent("Kind", "Book: pages are turned. Letter: one sheet of paper."), kind);

        EditorGUILayout.Space(6);
        DrawText();

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("Look", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        foreach ((string name, Color c, Color t) in Colors)
        {
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = Color.Lerp(c, Color.white, 0.25f) * 1.6f;
            if (GUILayout.Button(new GUIContent("", name), GUILayout.Height(20f)))
            {
                cover = c;
                trim = t;
            }
            GUI.backgroundColor = old;
        }
        EditorGUILayout.EndHorizontal();
        cover = EditorGUILayout.ColorField(new GUIContent("Cover", "The cover (a letter: its seal)."), cover);
        trim = EditorGUILayout.ColorField(new GUIContent("Lines and metal", "The title, the lines and the metal corners."), trim);
        look = (BookTools.Look)EditorGUILayout.EnumPopup(new GUIContent("Model", "How it lies in the world. Automatic: a letter, or a thinner or thicker book for its number of pages."), look);
        price = EditorGUILayout.FloatField("Price", price);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(new GUIContent("About", "Shelves are filled with books that fit the room: a chapel has other ones than an armory."), EditorStyles.boldLabel);
        about = BookFields.About(about);
        EditorGUILayout.LabelField(BookFields.IsAnything(about) ? "Nothing chosen: it is found on any shelf." : $"It is found on shelves about {BookFields.Of(about)}, and rarely on others.", EditorStyles.wordWrappedMiniLabel);

        gives = EditorGUILayout.Foldout(gives, "Reading it teaches something (not needed)", true);
        if (gives)
        {
            EditorGUI.indentLevel++;
            experience = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("Experience", "Given once per character."), experience));
            skillPoints = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("Skill points", "Given once per character."), skillPoints));
            attributePoints = Mathf.Max(0, EditorGUILayout.IntField(new GUIContent("Attribute points", "Given once per character."), attributePoints));
            EditorGUI.indentLevel--;
        }

        EditorGUILayout.Space(10);
        using (new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(Source)))
            if (GUILayout.Button(kind == BookSO.BookKind.Letter ? "Make The Letter" : "Make The Book", GUILayout.Height(34f)))
                Make();
        if (last != null) DrawLast();
        EditorGUILayout.EndScrollView();
    }

    private void DrawText()
    {
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField("Text", EditorStyles.boldLabel);
        if (GUILayout.Button(new GUIContent("Paste", "Puts in what you copied, instead of what is here now."), GUILayout.Width(60f))) Put(EditorGUIUtility.systemCopyBuffer, null, null);
        if (GUILayout.Button("Open File...", GUILayout.Width(90f)))
        {
            string path = EditorUtility.OpenFilePanelWithFilters("The book's text", "", new[] { "Text", "txt,md,docx" });
            if (!string.IsNullOrEmpty(path)) Load(path);
        }
        using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(Source)))
            if (GUILayout.Button("Clear", GUILayout.Width(50f))) Put("", null, null);
        EditorGUILayout.EndHorizontal();

        if (file != null)
        {
            EditorGUILayout.ObjectField(new GUIContent("Text file", "The book keeps using this file: change the file and the book changes."), file, typeof(TextAsset), false);
            GUILayout.Label(Beginning(file.text, 600), EditorStyles.wordWrappedMiniLabel);
        }
        else if (text.Length > Shown)
        {
            EditorGUILayout.HelpBox("A long text: only its beginning is shown. It is saved as a text file beside the book, so you can change it there.", MessageType.None);
            GUILayout.Label(Beginning(text, 1200), EditorStyles.wordWrappedMiniLabel);
        }
        else
        {
            textScroll = EditorGUILayout.BeginScrollView(textScroll, GUILayout.Height(190f));
            var style = new GUIStyle(EditorStyles.textArea) { wordWrap = true };
            text = EditorGUILayout.TextArea(text, style, GUILayout.ExpandHeight(true));
            EditorGUILayout.EndScrollView();
        }
        if (string.IsNullOrWhiteSpace(Source)) return;
        Count();
        string line = kind == BookSO.BookKind.Letter ? $"{words} words · about {Mathf.Max(1, pages)} sheet{(pages > 1 ? "s" : "")}"
            : $"{words} words · about {pages + 1} pages · {(chapters.Count == 0 ? "no chapters" : chapters.Count == 1 ? "1 chapter" : chapters.Count + " chapters")}";
        EditorGUILayout.LabelField(line, EditorStyles.miniBoldLabel);
        if (chapters.Count > 0)
            EditorGUILayout.LabelField("Chapters: " + string.Join(" · ", chapters.Take(12)) + (chapters.Count > 12 ? " ..." : ""), EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.LabelField("A line that starts with # is always a chapter, a line with only --- begins a new page.", EditorStyles.wordWrappedMiniLabel);
    }

    private void DrawLast()
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField($"\"{last.Name}\" is ready.", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Drag its prefab into the scene to let it lie somewhere. Use its item as a reward, in a chest, in a shop or as a starting item.", EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button("Show The Item")) Select(last);
        using (new EditorGUI.DisabledScope(last.Prefab == null))
            if (GUILayout.Button("Show The Prefab")) Select(last.Prefab);
        if (GUILayout.Button("Show The Text")) Select(last.Book);
        EditorGUILayout.EndHorizontal();
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(new GUIContent("Read It Now", "In Play Mode"))) BookReader.Open(last.Book);
            if (GUILayout.Button(new GUIContent("Give It To The Player", "In Play Mode"))) BookTools.GiveNow(last);
            EditorGUILayout.EndHorizontal();
        }
        EditorGUILayout.EndVertical();
    }

    private static void Select(UnityEngine.Object o)
    {
        Selection.activeObject = o;
        EditorGUIUtility.PingObject(o);
    }

    private static string Beginning(string s, int n) => s.Length <= n ? s : s.Substring(0, n) + " ...";

    private void Count()
    {
        string s = Source;
        if (counted == s && countedAs == kind) return;
        counted = s;
        countedAs = kind;
        string tidy = BookPaging.Tidy(s, kind == BookSO.BookKind.Letter);
        pages = BookTools.Pages(tidy);
        words = s.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length;
        chapters = BookTools.Chapters(tidy);
    }

    // ------------------------------------------------------------------ putting text in
    private void Put(string what, TextAsset asset, string name)
    {
        GUI.FocusControl(null); // or the old text stays in the field
        text = asset != null ? "" : (what ?? "").Replace("\r\n", "\n");
        file = asset;
        if (string.IsNullOrEmpty(name) && string.IsNullOrWhiteSpace(bookTitle)) name = BookPaging.TitleIn(BookPaging.Tidy(Source));
        if (!string.IsNullOrEmpty(name)) bookTitle = name;
        Repaint();
    }

    private void Load(string path)
    {
        try
        {
            BookTools.Order o = BookTools.OrderFor(path);
            Put(o.text, o.file, o.title);
        }
        catch (Exception e) { BookTools.Say(e.Message); }
    }

    private void TakeDrops()
    {
        Event e = Event.current;
        if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return;
        List<string> files = DragAndDrop.paths.Where(BookText.CanRead).ToList();
        if (files.Count == 0) return;
        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (e.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            if (files.Count == 1) EditorApplication.delayCall += () => Load(files[0]);
            else
                EditorApplication.delayCall += () =>
                {
                    if (EditorUtility.DisplayDialog("Books", $"Make {files.Count} books, one from every file? Their titles are the files' names.", "Make Them", "Cancel"))
                        BookTools.MakeFromFiles(files);
                };
        }
        e.Use();
    }

    private void Make()
    {
        try
        {
            BookTools.Made made = BookTools.Make(new BookTools.Order
            {
                title = bookTitle, author = author, text = text, file = file, kind = kind, cover = cover, trim = trim, look = look, about = about, price = price,
                experience = gives ? experience : 0, skillPoints = gives ? skillPoints : 0, attributePoints = gives ? attributePoints : 0
            });
            last = made.item;
            Select(made.item);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            BookTools.Say("The book could not be made: " + e.Message);
        }
        GUIUtility.ExitGUI();
    }
}
