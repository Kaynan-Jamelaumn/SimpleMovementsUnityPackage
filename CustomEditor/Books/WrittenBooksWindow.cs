#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools ▸ SimpleMovements ▸ Books ▸ Written Books: the text files the game writes its books from. On the left every kind, with a mark
/// where something is wrong; on the right one of its books to read, what is wrong in the file line by line (a click opens it there), and
/// what can be written in such a file.
/// </summary>
public sealed class WrittenBooksWindow : EditorWindow
{
    private const string WindowTitle = "Written Books";

    [SerializeField] private string chosen = "";
    [SerializeField] private int number = 7;

    private readonly SMListView list = new SMListView(22f);
    private readonly BookTextView page = new BookTextView();
    private List<TextAsset> files;
    private (string, int, int) shown;
    private int read;
    private Vector2 scroll;

    private static readonly (string write, string get)[] help =
    {
        ("title:  by:  about:", "The title (more lines, one is chosen), who wrote it, what it is about."),
        ("cover:  trim:  look:", "Colours like 5A1F1C; Book, ThinBook, BigBook or Scroll."),
        ("often: 0.5   volumes: 4", "How common it is; a work in several volumes."),
        ("---", "Below it stands the text."),
        ("[a|b|c]", "One of these."),
        ("{town}", "One line of the list town: a list of this file, or of _Words."),
        ("{x=town}   {x}", "Chooses and remembers it; says it again."),
        ("let x = town", "The same without writing it."),
        ("{3-9}   {x+1-4}", "A number; counts a remembered one on."),
        ("{^town}", "Begins with a capital letter."),
        ("{day+2-9}   {thismonth}", "Lets days go by: the day, and its month."),
        ("{title}   {volume}", "Its own title; I, II, III..."),
        ("@event 3-5", "Three to five lines of a list, a paragraph each."),
        ("@event 3-5 lines", "The same, one below the other. \"in order\": as they stand in the list."),
        ("== event", "Here begins a list: one entry in each line, \\n in it is a new line."),
        ("# At Night", "A chapter."),
    };

    [MenuItem(SMMenu.Root + "Books/Written Books", false, SMMenu.Inventory + 4)]
    public static void Open() => Open(null);

    /// <summary>Opens it with one kind chosen.</summary>
    public static void Open(string kind)
    {
        var w = GetWindow<WrittenBooksWindow>(WindowTitle);
        w.minSize = new Vector2(560f, 360f);
        if (!string.IsNullOrEmpty(kind))
            w.chosen = kind;
        w.Show();
    }

    private void OnEnable()
    {
        titleContent = new GUIContent(WindowTitle);
        RecipeFiles.Changed += ReadAgain;
        ReadAgain();
    }

    private void OnDisable()
    {
        RecipeFiles.Changed -= ReadAgain;
        page.Dispose();
    }

    private void ReadAgain()
    {
        files = null;
        read++;
        Repaint();
    }

    private void OnGUI()
    {
        if (files == null)
            files = RecipeFiles.All;
        const float side = 178f;
        DrawList(new Rect(0f, 0f, side, position.height));
        SMEditorGUI.Paint(new Rect(side, 0f, 1f, position.height), SMEditorGUI.LineColor);
        var right = new Rect(side + 9f, 4f, position.width - side - 17f, position.height - 8f);
        GUILayout.BeginArea(right);
        using (new SMEditorGUI.Column(right.width))
        {
            TextAsset file = files.Find(f => f.name == chosen);
            if (file != null)
                DrawFile(file);
            else
                SMEditorGUI.Explain(files.Count == 0 ? $"There are no such files: they are in a folder {WrittenBooks.Folder} in a Resources folder." : "Choose a kind of book.");
        }
        GUILayout.EndArea();
    }

    // ------------------------------------------------------------------ the kinds

    private void DrawList(Rect r)
    {
        if (files.Count > 0 && !files.Exists(f => f.name == chosen))
            chosen = files[0].name;
        // (One in each pass: looking at all of them at once would be felt.)
        if (Event.current.type == EventType.Layout)
        {
            TextAsset next = files.Find(f => RecipeFiles.KnownOf(f) == null);
            if (next != null)
            {
                RecipeFiles.CheckOf(next);
                Repaint();
            }
        }
        Event e = Event.current;
        if (e.type == EventType.KeyDown && !EditorGUIUtility.editingTextField && (e.keyCode == KeyCode.UpArrow || e.keyCode == KeyCode.DownArrow) && files.Count > 0)
        {
            int at = Mathf.Clamp(files.FindIndex(f => f.name == chosen) + (e.keyCode == KeyCode.UpArrow ? -1 : 1), 0, files.Count - 1);
            chosen = files[at].name;
            list.Reveal(at, r.height - 30f);
            e.Use();
            Repaint();
        }
        list.Draw(new Rect(r.x, r.y, r.width, r.height - 30f), files.Count, DrawRow);
        var under = new Rect(r.x + 6f, r.yMax - 25f, r.width - 12f, 20f);
        if (GUI.Button(under, SMEditorGUI.Text("New Kind Of Book...", $"Makes a text file in {RecipeFiles.OwnFolder}, with a small book in it that shows how it is done.")))
            TextPopup.Open(under, "What kind of book is it? (Ghost Stories, Tax Lists...)", Make);
    }

    private void Make(string name)
    {
        TextAsset made = RecipeFiles.Make(name);
        if (made == null)
        {
            EditorUtility.DisplayDialog(WindowTitle, $"There is already a kind of book named \"{name}\", or the name has no letters.", "OK");
            return;
        }
        chosen = made.name;
        files = RecipeFiles.All;
        list.Reveal(files.FindIndex(f => f.name == chosen), position.height - 30f);
        Repaint();
        RecipeFiles.Open(made);
    }

    private void DrawRow(int i, Rect r)
    {
        TextAsset file = files[i];
        bool words = file.name.StartsWith("_", StringComparison.Ordinal);
        if (file.name == chosen)
            SMEditorGUI.Paint(r, SMEditorGUI.SelectedColor);
        else if (i % 2 == 1)
            SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
        Event e = Event.current;
        if (e.type == EventType.MouseDown && list.UnderMouse && r.Contains(e.mousePosition))
        {
            chosen = file.name;
            if (e.clickCount == 2)
                RecipeFiles.Open(file);
            GUI.FocusControl(null);
            e.Use();
            Repaint();
        }
        var row = new SMEditorGUI.Row(new Rect(r.x + 6f, r.y, r.width - 10f, r.height));
        RecipeCheck c = RecipeFiles.KnownOf(file);
        BookRecipe k = c?.Recipe;
        Rect icon = SMEditorGUI.Middle(row.Left(18f, 5f), 18f);
        if (!words && k != null)
            SMEditorGUI.Icon(icon, BookModel.Icon(k.Look, k.Covers.Count > 0 ? k.Covers[0] : new Color(0.42f, 0.13f, 0.11f), k.Trims.Count > 0 ? k.Trims[0] : new Color(0.86f, 0.68f, 0.32f), BookModel.Paper));
        if (c != null && c.Findings.Count > 0)
        {
            Rect dot = SMEditorGUI.Middle(row.Right(8f), 8f);
            SMEditorGUI.Paint(dot, c.IsFine ? SMEditorGUI.Warn : SMEditorGUI.Bad);
            SMEditorGUI.Tip(dot, c.Findings[0].ToString());
        }
        string name = words ? "Words For All Kinds" : ObjectNames.NicifyVariableName(file.name);
        GUI.Label(row.rest, SMEditorGUI.Text(name, name), SMEditorGUI.RowName);
    }

    // ------------------------------------------------------------------ one of them

    private void DrawFile(TextAsset file)
    {
        bool words = file.name.StartsWith("_", StringComparison.Ordinal);
        RecipeCheck c = RecipeFiles.CheckOf(file);
        BookRecipe k = c.Recipe;
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
        if (GUI.Button(row.Right(100f), SMEditorGUI.Text("Open The File", "Opens it in your text editor. It is read again when you save it and come back.")))
            RecipeFiles.Open(file);
        if (GUI.Button(row.Right(50f), SMEditorGUI.Text("Show", AssetDatabase.GetAssetPath(file))))
            EditorGUIUtility.PingObject(file);
        GUI.Label(row.rest, words ? "Words For All Kinds" : ObjectNames.NicifyVariableName(file.name), SMEditorGUI.Title);
        SMEditorGUI.Explain(words ? $"{k.Lists.Count} lists every kind may use: {string.Join(", ", k.Lists.Keys)}."
            : $"About {BookFields.Of(k.Subjects)}. {c.Titles}{(c.Titles == RecipeCheck.Tries ? " or more" : "")} different titles, {c.Shortest} to {c.Longest} words" +
              (k.IsSeries ? $", up to {k.Volumes} volumes" : "") + (Mathf.Approximately(k.Weight, 1f) ? "." : $", {k.Weight:0.##} times as common as others."));
        DrawFindings(file, c);
        if (SMEditorGUI.Section("Written.Help", "What Can Be Written", null, false))
            DrawHelp();
        if (words)
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (KeyValuePair<string, List<string>> l in k.Lists)
            {
                GUILayout.Label($"{{{l.Key}}}  <color=#888888>{l.Value.Count}</color>", SMEditorGUI.Wrapped);
                SMEditorGUI.Explain(string.Join("  ·  ", l.Value.Take(14)) + (l.Value.Count > 14 ? "  ..." : ""));
            }
            EditorGUILayout.EndScrollView();
            return;
        }
        if (k.Titles.Count == 0 || k.Body.Count == 0)
            return;
        row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
        if (GUI.Button(row.Right(100f), SMEditorGUI.Text("Another One", "The same file with another number.")))
            number = unchecked((int)BookDice.Mix((uint)number, 77u));
        GUI.Label(row.rest, "One Of Its Books", EditorStyles.boldLabel);
        if (WrittenBooks.Kind(file.name) == null)
            return;
        if (shown != (file.name, number, read) && Event.current.type == EventType.Layout)
        {
            shown = (file.name, number, read);
            page.Show(file.name, unchecked((uint)number));
        }
        if (shown == (file.name, number, read))
            page.Draw();
    }

    private static void DrawFindings(TextAsset file, RecipeCheck c)
    {
        if (c.Findings.Count == 0)
            return;
        const int most = 8;
        foreach (RecipeCheck.Finding f in c.Findings.Take(most))
        {
            string text = f.Line > 0 ? $"Line {f.Line}: {f.Says}" : f.Says;
            if (SMEditorGUI.Note(text, f.Bad ? MessageType.Error : MessageType.Info, "Open", "Opens the file here."))
                RecipeFiles.Open(file, f.Line);
        }
        if (c.Findings.Count > most)
            SMEditorGUI.Explain($"... and {c.Findings.Count - most} more.");
        GUILayout.Space(4f);
    }

    private static void DrawHelp()
    {
        foreach ((string write, string get) in help)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 16f));
            GUI.Label(row.Left(Mathf.Min(168f, row.rest.width * 0.4f), 6f), SMEditorGUI.Text(write, write), EditorStyles.miniBoldLabel);
            GUI.Label(row.rest, SMEditorGUI.Text(get, get), SMEditorGUI.MutedLine);
        }
        GUILayout.Space(4f);
    }
}
#endif
