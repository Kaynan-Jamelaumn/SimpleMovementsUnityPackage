#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The inspector of a <see cref="BookCollectionSO"/>: an example shelf filled from it, your own books with how often each is found, and
/// the kinds of books the game writes itself, each to be read or switched off.
/// </summary>
[CustomEditor(typeof(BookCollectionSO))]
public class BookCollectionSOEditor : Editor
{
    private const float MineHeight = 34f, KindHeight = 24f;

    /// <summary>One of your books in the list.</summary>
    private sealed class Mine
    {
        public BookItemSO item;
        public string title;
        /// <summary>Its place in the asset's list (-1 = it is only found by itself).</summary>
        public int at = -1;
        public float often = 1f;
        /// <summary>Why it never stands on a shelf (null = it does).</summary>
        public string wrong;
    }

    private readonly ExampleShelf example = new ExampleShelf();
    private readonly SMListView mineView = new SMListView(MineHeight), kindView = new SMListView(KindHeight);
    private readonly List<Mine> mine = new List<Mine>(), shownMine = new List<Mine>();
    private readonly List<BookItemSO> outside = new List<BookItemSO>();
    private readonly List<BookShelf> shelves = new List<BookShelf>();
    private BookSubject about = BookSubject.Anything;
    private (int, int) listed = (-1, -1);
    private int looked, gaps;
    private string search = "";
    private UsedBy usedBy;
    private Action later;

    private BookCollectionSO It => (BookCollectionSO)target;
    private bool IsStandard => It == BookCollectionSO.Default;
    private SerializedProperty P(string path) => serializedObject.FindProperty(path);

    private void OnEnable()
    {
        EditorApplication.projectChanged += LookAgain;
        Undo.undoRedoPerformed += LookAgain;
        RecipeFiles.Changed += LookAgain;
        LookAgain();
    }

    private void OnDisable()
    {
        EditorApplication.projectChanged -= LookAgain;
        Undo.undoRedoPerformed -= LookAgain;
        RecipeFiles.Changed -= LookAgain;
        example.Dispose();
    }

    private void LookAgain()
    {
        looked++;
        if (target != null)
            It.Reload();
        Repaint();
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        if (Event.current.type == EventType.Layout)
            Collect();
        using (new SMEditorGUI.Column(SMEditorGUI.Width))
        {
            SMEditorGUI.Explain("What stands on shelves: your own books, and between them books the game writes itself, so that no two shelves are the same. All of them can be read and taken along.");
            DrawProblems();
            DrawExample();
            DrawMineSection();
            DrawWritten();
            DrawUse();
        }
        if (serializedObject.ApplyModifiedProperties())
            LookAgain();
        Action now = later;
        later = null;
        now?.Invoke();
    }

    private void Change(string what, Action<SerializedObject> how)
    {
        serializedObject.Update();
        how(serializedObject);
        serializedObject.ApplyModifiedProperties();
        Undo.SetCurrentGroupName(what);
        LookAgain();
    }

    // ------------------------------------------------------------------ what there is

    /// <summary>All of your books this collection knows of (only while the layout is made: rows must not come and go within a pass).</summary>
    private void Collect()
    {
        var now = (EditorUtility.GetDirtyCount(target), looked);
        if (now == listed)
            return;
        listed = now;
        mine.Clear();
        outside.Clear();
        gaps = 0;
        bool letters = P("letters").boolValue;
        SerializedProperty list = P("books");
        var known = new HashSet<BookItemSO>();
        for (int i = 0; i < list.arraySize; i++)
        {
            var item = list.GetArrayElementAtIndex(i).FindPropertyRelative("book").objectReferenceValue as BookItemSO;
            if (item == null || !known.Add(item))
                gaps++;
            else
                mine.Add(new Mine { item = item, at = i, often = list.GetArrayElementAtIndex(i).FindPropertyRelative("often").floatValue, wrong = WrongWith(item, letters) });
        }
        foreach (BookCollectionSO.Entry e in It.Own)
            if (known.Add(e.book))
                mine.Add(new Mine { item = e.book });
        foreach (BookItemSO b in SMEditorGUI.All<BookItemSO>())
            if (!known.Contains(b) && WrongWith(b, letters) == null)
                outside.Add(b);
        foreach (Mine m in mine)
            m.title = TitleOf(m.item);
        mine.Sort((a, b) => string.Compare(a.title, b.title, StringComparison.OrdinalIgnoreCase));
        shelves.Clear();
        foreach (BookShelf s in UnityVersionCompat.FindObjectsByType<BookShelf>(FindObjectsInactive.Include))
            if (s.Collection == It || s.Collection == null && IsStandard)
                shelves.Add(s);
    }

    private static string TitleOf(BookItemSO item) => item.Book != null && !string.IsNullOrEmpty(item.Book.Title) ? item.Book.Title : item.name;

    private static string WrongWith(BookItemSO item, bool letters) =>
        item.Book == null ? "It has no text: its item's Book is empty." :
        item.Prefab == null ? "It has no model: its item's Prefab is empty." :
        !letters && item.Book.IsLetter ? "A letter: only found with \"Letters Too\" on." : null;

    // ------------------------------------------------------------------ what is wrong

    private void DrawProblems()
    {
        SerializedProperty leaveOut = P("leaveOut");
        bool written = P("writtenShare").floatValue > 0f;
        if (gaps > 0 && SMEditorGUI.Note(gaps == 1 ? "One line of its list is empty or twice there." : $"{gaps} lines of its list are empty or twice there.", MessageType.Warning, "Take Them Out"))
            later += () => Change("Take Out Empty Lines", so =>
            {
                SerializedProperty list = so.FindProperty("books");
                var known = new HashSet<Object>();
                for (int i = 0; i < list.arraySize; i++)
                {
                    Object book = list.GetArrayElementAtIndex(i).FindPropertyRelative("book").objectReferenceValue;
                    if (book == null || !known.Add(book))
                        list.DeleteArrayElementAtIndex(i--);
                }
            });
        IReadOnlyList<BookRecipe> kinds = WrittenBooks.Kinds;
        for (int i = 0; i < leaveOut.arraySize; i++)
        {
            string name = leaveOut.GetArrayElementAtIndex(i).stringValue;
            if (WrittenBooks.Kind(name) != null)
                continue;
            if (SMEditorGUI.Note($"\"{name}\" is switched off, but there is no such kind of book.", MessageType.Info, "Forget It"))
                later += () => SwitchKinds("Forget " + name, new[] { name }, true);
            break;
        }
        if (written && kinds.Count == 0)
            SMEditorGUI.Note($"The text files of the written books are missing (a folder {WrittenBooks.Folder} in a Resources folder).", MessageType.Warning);
        else if (written && kinds.All(k => IsOff(leaveOut, k.Kind)))
            SMEditorGUI.Note("Every kind of written book is switched off.", MessageType.Warning);
        else if (!written && !mine.Exists(m => m.wrong == null && m.often > 0f))
            SMEditorGUI.Note("Nothing can stand on a shelf: there is no book of yours, and the game may not write any.", MessageType.Warning);
    }

    // ------------------------------------------------------------------ an example

    private void DrawExample()
    {
        if (!SMEditorGUI.Section("Collection.Example", "A Shelf About", BookFields.Of(about, 4)))
            return;
        about = BookFields.About(about);
        GUILayout.Space(3f);
        example.Draw("What Could Stand On It", It, unchecked(EditorUtility.GetDirtyCount(target) * 397 + looked), about, 0.85f, PropLook.Of(ProceduralDungeon.DungeonType.Classic));
    }

    // ------------------------------------------------------------------ your books

    private void DrawMineSection()
    {
        int found = mine.Count(m => m.wrong == null && m.often > 0f);
        if (!SMEditorGUI.Section("Collection.Mine", "Your Books", found == 0 ? "none" : found.ToString()))
            return;
        DungeonFields.Toggle(P("everyBook"), "Every Book", "Every book item of the game is found on shelves by itself: what the Book Maker makes, and all in the Item Database. Off: only the ones you put here.");
        DungeonFields.Toggle(P("letters"), "Letters Too");
        if (mine.Count == 0)
            SMEditorGUI.Explain("There is no book of yours yet. The Book Maker makes one out of any text.");
        else
        {
            if (mine.Count > 12)
                search = EditorGUILayout.TextField(SMEditorGUI.Text("Search", "By title or by what they are about."), search);
            float all = 0f;
            if (Event.current.type == EventType.Layout || shownMine.Count == 0)
            {
                shownMine.Clear();
                shownMine.AddRange(mine.Where(m => mine.Count <= 12 || search.Length == 0 || m.title.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    m.item.Book != null && BookFields.Of(m.item.Book.Subjects).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0));
            }
            foreach (Mine m in mine)
                all += ShareOf(m);
            Rect area = EditorGUILayout.GetControlRect(false, Mathf.Min(shownMine.Count, 7) * MineHeight);
            mineView.Draw(area, shownMine.Count, (i, r) => DrawMine(shownMine[i], i, r, all));
        }
        GUILayout.Space(2f);
        List<BookItemSO> dropped = SMEditorGUI.DropZone<BookItemSO>("Drop books here", 26f);
        if (dropped != null && dropped.Count > 0)
            later += () => List(dropped);
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
        if (GUI.Button(row.Left(Mathf.Min(110f, row.rest.width * 0.45f)), SMEditorGUI.Text("Make A Book...", "Opens the Book Maker: put a text in, press one button.")))
            EditorApplication.ExecuteMenuItem(SMMenu.Root + "Books/Book Maker");
        if (outside.Count > 0 && GUI.Button(row.Left(Mathf.Min(170f, row.rest.width)), SMEditorGUI.Text($"Add {outside.Count} More Of The Project",
            "Books of the project that are not found by themselves:\n" + string.Join("\n", outside.Take(12).Select(TitleOf)) + (outside.Count > 12 ? "\n..." : ""))))
            later += () => List(outside.ToList());
    }

    /// <summary>How much of a shelf about the chosen subjects it gets, compared with your other books.</summary>
    private float ShareOf(Mine m) => m.wrong != null ? 0f : m.often * ((m.item.Book.Subjects & about) != 0 ? 1f : 0.12f);

    private void DrawMine(Mine m, int i, Rect r, float all)
    {
        if (i % 2 == 1)
            SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
        var row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y, r.width - 8f, r.height));
        bool on = m.often > 0f;
        Rect box = SMEditorGUI.Middle(row.Left(16f));
        if (EditorGUI.Toggle(box, on) != on)
            later += () => SetOften(m, on ? 0f : 1f);
        SMEditorGUI.Tip(box, on ? "It is found on shelves." : "It never stands on a shelf.");
        using (new EditorGUI.DisabledScope(!on || m.wrong != null))
            SMEditorGUI.Icon(SMEditorGUI.Middle(row.Left(26f, 6f), 26f), m.item.Icon);

        Rect cross = row.Right(16f);
        if (m.at >= 0 && GUI.Button(cross, SMEditorGUI.Text("×", P("everyBook").boolValue ? "Out of the list: from then on it is as common as any other book." : "Out of the collection."), SMEditorGUI.Cross))
            later += () => TakeOut(m);
        Rect often = SMEditorGUI.Middle(row.Right(34f));
        EditorGUI.BeginChangeCheck();
        float v = EditorGUI.DelayedFloatField(often, m.often);
        if (EditorGUI.EndChangeCheck())
            later += () => SetOften(m, v);
        SMEditorGUI.Tip(often, "How often it is found, compared with your other books: 1 = normal, 0.2 = rare, 3 = three times as often, 0 = never.");
        SMEditorGUI.Before(often, "×");
        row.Right(8f, 0f);
        float share = all > 0f ? ShareOf(m) / all : 0f;
        if (row.rest.width > 190f)
            SMEditorGUI.Bar(SMEditorGUI.Middle(row.Right(50f, 6f), 13f), share, SMEditorGUI.Percent(share), null, $"Of your books on a shelf about {BookFields.Of(about, 4)}.");

        Rect name = new Rect(row.rest.x, r.y + 1f, row.rest.width, 17f), line = new Rect(row.rest.x, r.y + 17f, row.rest.width, 15f);
        Event e = Event.current;
        if (e.type == EventType.ContextClick && mineView.UnderMouse && r.Contains(e.mousePosition))
        {
            e.Use();
            Menu(m, name);
        }
        if (GUI.Button(name, SMEditorGUI.Text(m.title, m.title + "\nClick it to read it."), SMEditorGUI.RowName) && m.item.Book != null)
            BookPopup.Open(name, m.item.Book);
        string says = m.wrong ?? (on ? "" : "never  ·  ") + BookFields.Of(m.item.Book.Subjects, 4) + (m.at < 0 ? "  ·  found by itself" : "");
        Color was = GUI.contentColor;
        if (m.wrong != null)
            GUI.contentColor = SMEditorGUI.Warn;
        GUI.Label(line, SMEditorGUI.Text(says, says), SMEditorGUI.MutedLine);
        GUI.contentColor = was;
    }

    private void Menu(Mine m, Rect at)
    {
        var menu = new GenericMenu();
        if (m.item.Book != null)
        {
            menu.AddItem(new GUIContent("Read It"), false, () => BookPopup.Open(at, m.item.Book));
            menu.AddItem(new GUIContent("Show Its Text (what it is about is chosen there)"), false, () => SMEditorGUI.Show(m.item.Book));
        }
        menu.AddItem(new GUIContent("Show Its Item"), false, () => SMEditorGUI.Show(m.item));
        menu.ShowAsContext();
    }

    private void SetOften(Mine m, float often) => Change(often > 0f ? "How Often " + m.title : "Leave Out " + m.title, so =>
    {
        SerializedProperty e = EntryOf(so.FindProperty("books"), m.item);
        e.FindPropertyRelative("often").floatValue = Mathf.Max(0f, often);
    });

    private static SerializedProperty EntryOf(SerializedProperty list, BookItemSO item)
    {
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).FindPropertyRelative("book").objectReferenceValue == item)
                return list.GetArrayElementAtIndex(i);
        list.InsertArrayElementAtIndex(list.arraySize);
        SerializedProperty e = list.GetArrayElementAtIndex(list.arraySize - 1);
        e.FindPropertyRelative("book").objectReferenceValue = item;
        e.FindPropertyRelative("often").floatValue = 1f;
        return e;
    }

    private void TakeOut(Mine m) => Change("Take Out " + m.title, so =>
    {
        SerializedProperty list = so.FindProperty("books");
        for (int i = list.arraySize - 1; i >= 0; i--)
            if (list.GetArrayElementAtIndex(i).FindPropertyRelative("book").objectReferenceValue == m.item)
                list.DeleteArrayElementAtIndex(i);
    });

    private void List(List<BookItemSO> books) => Change(books.Count == 1 ? "Add " + TitleOf(books[0]) : $"Add {books.Count} Books", so =>
    {
        foreach (BookItemSO b in books)
        {
            SerializedProperty e = EntryOf(so.FindProperty("books"), b);
            if (e.FindPropertyRelative("often").floatValue <= 0f)
                e.FindPropertyRelative("often").floatValue = 1f;
        }
    });

    // ------------------------------------------------------------------ the game's books

    private static bool IsOff(SerializedProperty leaveOut, string kind)
    {
        for (int i = 0; i < leaveOut.arraySize; i++)
            if (leaveOut.GetArrayElementAtIndex(i).stringValue == kind)
                return true;
        return false;
    }

    private void SwitchKinds(string what, IEnumerable<string> kinds, bool on) => Change(what, so =>
    {
        SerializedProperty list = so.FindProperty("leaveOut");
        foreach (string kind in kinds)
        {
            for (int i = list.arraySize - 1; i >= 0; i--)
                if (list.GetArrayElementAtIndex(i).stringValue == kind)
                    list.DeleteArrayElementAtIndex(i);
            if (on)
                continue;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).stringValue = kind;
        }
    });

    private void DrawWritten()
    {
        IReadOnlyList<BookRecipe> kinds = WrittenBooks.Kinds;
        SerializedProperty leaveOut = P("leaveOut");
        int off = kinds.Count(k => IsOff(leaveOut, k.Kind));
        if (!SMEditorGUI.Section("Collection.Written", "Books The Game Writes", off > 0 ? $"{kinds.Count - off} of {kinds.Count} kinds" : $"{kinds.Count} kinds", true,
            "Annals, ledgers, herbals, songs... Every one has a text of its own, put together from a text file."))
            return;
        DungeonFields.Chance(P("writtenShare"), "Share Of A Shelf");
        if (P("writtenShare").floatValue <= 0f)
            SMEditorGUI.Explain("Only your own books: a shelf holds each of them once at most and may stay half empty.");
        DungeonFields.Number(P("writtenPrice"), "Worth", "thin ones half, heavy double");
        DungeonFields.Number(P("writtenWeight"), "Weight", "thin ones half, heavy double");
        GUILayout.Space(3f);
        float books = 0f, rolls = 0f;
        foreach (BookRecipe k in kinds)
        {
            books += It.ChanceOf(k, about, false);
            rolls += It.ChanceOf(k, about, true);
        }
        Rect area = EditorGUILayout.GetControlRect(false, Mathf.Min(kinds.Count, 10) * KindHeight);
        kindView.Draw(area, kinds.Count, (i, r) => DrawKind(kinds[i], i, r, IsOff(leaveOut, kinds[i].Kind), books, rolls));
        if (rolls > 0f)
            SMEditorGUI.Caption("Green: rolled sheets. They lie in racks and between the books.");
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
        if (GUI.Button(row.Left(Mathf.Min(150f, row.rest.width * 0.55f)), SMEditorGUI.Text("Look At Their Texts...", "Reads and checks them, and makes new kinds: each is a text file.")))
            WrittenBooksWindow.Open();
        if (off > 0 && GUI.Button(row.Left(Mathf.Min(80f, row.rest.width)), SMEditorGUI.Text("All On")))
            later += () => SwitchKinds("Every Kind Of Book", kinds.Select(k => k.Kind).ToList(), true);
    }

    private void DrawKind(BookRecipe k, int i, Rect r, bool off, float books, float rolls)
    {
        if (i % 2 == 1)
            SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
        var row = new SMEditorGUI.Row(new Rect(r.x + 4f, r.y, r.width - 8f, r.height));
        Rect box = SMEditorGUI.Middle(row.Left(16f));
        if (EditorGUI.Toggle(box, !off) == off)
            later += () => SwitchKinds((off ? "Use " : "Leave Out ") + k.Kind, new[] { k.Kind }, off);
        SMEditorGUI.Tip(box, off ? "Shelves have none of these." : "Shelves have books like this.");
        bool rolled = k.Look == BookLook.Scroll;
        float all = rolled ? rolls : books, share = all > 0f ? It.ChanceOf(k, about, rolled) / all : 0f;
        SMEditorGUI.Bar(SMEditorGUI.Middle(row.Right(50f, 6f), 13f), share, off ? "never" : SMEditorGUI.Percent(share), rolled ? SMEditorGUI.Good : (Color?)null,
            rolled ? $"A rolled sheet. Of the sheets in a rack about {BookFields.Of(about, 4)}." : $"Of the written books on a shelf about {BookFields.Of(about, 4)}.");
        string name = ObjectNames.NicifyVariableName(k.Kind), says = BookFields.Of(k.Subjects, 4);
        using (new EditorGUI.DisabledScope(off))
        {
            Color cover = k.Covers.Count > 0 ? k.Covers[0] : new Color(0.42f, 0.13f, 0.11f), trim = k.Trims.Count > 0 ? k.Trims[0] : new Color(0.86f, 0.68f, 0.32f);
            SMEditorGUI.Icon(SMEditorGUI.Middle(row.Left(20f, 6f), 20f), BookModel.Icon(k.Look, cover, trim, BookModel.Paper));
        }
        Rect read = row.Left(Mathf.Min(row.rest.width, 104f));
        if (GUI.Button(read, SMEditorGUI.Text(name, name + "\nClick it to read one."), SMEditorGUI.RowName))
            BookPopup.Open(read, WrittenBooks.IdOf(k.Kind, 7u));
        GUI.Label(row.rest, SMEditorGUI.Text(says, says), SMEditorGUI.MutedLine);
        Event e = Event.current;
        if (e.type != EventType.ContextClick || !kindView.UnderMouse || !r.Contains(e.mousePosition))
            return;
        e.Use();
        var menu = new GenericMenu();
        menu.AddItem(new GUIContent("Read One"), false, () => BookPopup.Open(read, WrittenBooks.IdOf(k.Kind, 7u)));
        menu.AddItem(new GUIContent("Look At Its Text"), false, () => WrittenBooksWindow.Open(k.Kind));
        menu.AddItem(new GUIContent("Only This Kind"), false, () => Change("Only " + k.Kind, so =>
        {
            SerializedProperty list = so.FindProperty("leaveOut");
            list.ClearArray();
            foreach (BookRecipe o in WrittenBooks.Kinds)
                if (o != k)
                {
                    list.InsertArrayElementAtIndex(list.arraySize);
                    list.GetArrayElementAtIndex(list.arraySize - 1).stringValue = o.Kind;
                }
        }));
        menu.ShowAsContext();
    }

    // ------------------------------------------------------------------ who uses it

    private void DrawUse()
    {
        if (!SMEditorGUI.Section("Collection.Use", "Where It Is Used", IsStandard ? "everywhere" : null, false))
            return;
        SMEditorGUI.Explain(IsStandard ? "This is the project's collection: every shelf and every dungeon without one of its own uses it."
            : "Only the shelves and the dungeons it is given to. All others use the project's collection.");
        if (!IsStandard && GUI.Button(EditorGUI.IndentedRect(EditorGUILayout.GetControlRect(false, 18f, GUILayout.MaxWidth(200f))), "Show The Project's Collection"))
            SMEditorGUI.Show(BookCollectionSO.Default);
        if (shelves.Count > 0)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (GUI.Button(row.Right(80f), SMEditorGUI.Text("Select", "Selects them in the scene."), EditorStyles.miniButton))
                Selection.objects = shelves.Where(s => s != null).Select(s => (Object)s.gameObject).ToArray();
            GUI.Label(row.rest, shelves.Count == 1 ? "1 shelf in the open scenes" : $"{shelves.Count} shelves in the open scenes", SMEditorGUI.MutedLine);
        }
        (usedBy ??= new UsedBy(target, p => p.books.collection, (p, o) => p.books.collection = (BookCollectionSO)o)).Draw();
    }
}
#endif
