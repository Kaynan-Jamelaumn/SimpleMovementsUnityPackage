using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>The inspector of a book: what it holds in numbers, a place to drop a text file, and buttons to read it and to give it to the player.</summary>
[CustomEditor(typeof(BookSO))]
[CanEditMultipleObjects]
public class BookSOEditor : Editor
{
    private string counted;
    private int pages, words;
    private List<string> chapters = new List<string>();
    private BookItemSO item;
    private bool looked;

    public override void OnInspectorGUI()
    {
        if (!serializedObject.isEditingMultipleObjects) DrawTop((BookSO)target);
        serializedObject.Update();
        SerializedProperty file = serializedObject.FindProperty("textFile");
        bool linked = !file.hasMultipleDifferentValues && file.objectReferenceValue != null;
        // with a text file the field below it is not used
        DrawPropertiesExcluding(serializedObject, linked ? new[] { "m_Script", "subjects", "text" } : new[] { "m_Script", "subjects" });
        DrawAbout(serializedObject.FindProperty("subjects"));
        serializedObject.ApplyModifiedProperties();
    }

    /// <summary>What it is about, as chips: that decides on which shelves it stands.</summary>
    private static void DrawAbout(SerializedProperty about)
    {
        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField(new GUIContent("What It Is About", about.tooltip), EditorStyles.boldLabel);
        BookFields.About(about);
        var now = (BookSubject)about.intValue;
        EditorGUILayout.LabelField(about.hasMultipleDifferentValues ? "These books are about different things." :
            BookFields.IsAnything(now) ? "Nothing chosen: it is found on any shelf." : $"It is found on shelves about {BookFields.Of(now)}, and rarely on others.", EditorStyles.wordWrappedMiniLabel);
    }

    private void DrawTop(BookSO book)
    {
        if (!looked)
        {
            looked = true;
            item = BookTools.ItemOf(book);
        }
        Count(book);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField(words == 0 ? "No text yet. Paste it below, or drop a text file here." :
            $"{words} words · about {pages} page{(pages == 1 ? "" : "s")}" + (chapters.Count > 0 ? $" · {chapters.Count} chapter{(chapters.Count == 1 ? "" : "s")}" : ""), EditorStyles.boldLabel);
        if (chapters.Count > 0) EditorGUILayout.LabelField(string.Join(" · ", chapters.Take(12)) + (chapters.Count > 12 ? " ..." : ""), EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.BeginHorizontal();
        using (new EditorGUI.DisabledScope(!Application.isPlaying))
        {
            if (GUILayout.Button(new GUIContent("Read It", "In Play Mode: opens it on the screen."))) BookReader.Open(book);
            if (item != null && GUILayout.Button(new GUIContent("Give To The Player", "In Play Mode: puts it into the bag."))) BookTools.GiveNow(item);
        }
        if (item == null)
        {
            if (GUILayout.Button(new GUIContent("Make Item And Model", "An item for the bag, a model that lies in the world and an icon.")))
            {
                item = BookTools.MakeItem(book, BookTools.Look.Automatic, book.IsLetter ? 1f : 5f).item;
                EditorGUIUtility.PingObject(item);
            }
        }
        else if (GUILayout.Button("Show The Item"))
        {
            Selection.activeObject = item;
            EditorGUIUtility.PingObject(item);
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.EndVertical();
        TakeDrop(GUILayoutUtility.GetLastRect(), book);
    }

    private void Count(BookSO book)
    {
        string s = book.Source;
        if (counted == s) return;
        counted = s;
        words = s.Split((char[])null, System.StringSplitOptions.RemoveEmptyEntries).Length;
        pages = words > 0 ? BookTools.Pages(book) : 0;
        chapters = BookTools.Chapters(book.Text);
    }

    private void TakeDrop(Rect at, BookSO book)
    {
        Event e = Event.current;
        if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !at.Contains(e.mousePosition)) return;
        string path = DragAndDrop.paths.FirstOrDefault(BookText.CanRead);
        if (path == null) return;
        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (e.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            try
            {
                BookTools.Order o = BookTools.OrderFor(path);
                serializedObject.Update();
                serializedObject.FindProperty("textFile").objectReferenceValue = o.file;
                serializedObject.FindProperty("text").stringValue = o.file != null ? "" : o.text.Replace("\r\n", "\n");
                serializedObject.ApplyModifiedProperties();
            }
            catch (System.Exception x) { BookTools.Say(x.Message); }
            GUIUtility.ExitGUI();
        }
        e.Use();
    }
}
