#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using ProceduralDungeon;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEngine;

/// <summary>
/// A bookcase filled from a collection, to see what its settings do: a picture to turn, the titles beside it (a click reads one) and
/// "Another Shelf" for other books chosen the same way.
/// </summary>
internal sealed class ExampleShelf : IDisposable
{
    private const float High = 196f;

    private readonly PropTurntable picture = new PropTurntable();
    private readonly SMListView titles = new SMListView(BookFields.TitleHeight);
    private List<ShelvedBook> books = new List<ShelvedBook>();
    private PropDesign model;
    private (BookCollectionSO, int, BookSubject, float, int, uint) shown;
    private uint number = 1;
    private int filled, yours;

    public void Dispose() => picture.Dispose();

    /// <param name="state">Changes whenever the collection does (its dirty count).</param>
    /// <param name="full">How full its boards are (0 to 1).</param>
    public void Draw(string title, BookCollectionSO from, int state, BookSubject about, float full, PropLook look)
    {
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
        if (GUI.Button(row.Right(100f), SMEditorGUI.Text("Another Shelf", "Other books, chosen the same way."), EditorStyles.miniButton))
            number++;
        GUI.Label(row.rest, title, EditorStyles.miniBoldLabel);
        var now = (from, state, about, full, look.Key, number);
        if (!now.Equals(shown) && (Event.current.type == EventType.Layout || model == null))
        {
            shown = now;
            Fill(from, about, full, look);
        }

        Rect area = EditorGUILayout.GetControlRect(false, High);
        var parts = new SMEditorGUI.Row(area);
        picture.Draw(parts.Left(Mathf.Clamp(area.width * 0.36f, 110f, 190f), 6f), "shelf" + filled, Filled);
        if (books.Count == 0)
            GUI.Label(parts.rest, "Nothing stands on it.", SMEditorGUI.Centred);
        titles.Draw(parts.rest, books.Count, (i, r) =>
        {
            BookCollectionSO.Choice c = books[i].book;
            if (i % 2 == 1)
                SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
            if (BookFields.Title(r, c.Title, BookFields.CoverOf(c), c.item != null ? "yours" : null))
                BookPopup.Open(r, c);
        });
        SMEditorGUI.Caption(books.Count == 0 ? "" : yours == books.Count ? $"{books.Count} books, all of them yours" :
            yours == 0 ? $"{books.Count} books, all written by the game" : $"{books.Count} books: {yours} of yours, {books.Count - yours} written by the game");
    }

    private void Fill(BookCollectionSO from, BookSubject about, float full, PropLook look)
    {
        filled++;
        titles.scroll = Vector2.zero;
        PropModels.TryGet(DungeonPrimitive.Bookshelf, out PropModels.Model kind);
        model = kind.Design(look.Colors, (int)(number % (uint)kind.Versions));
        books = from != null ? BookShelfLayout.Fill(model.Boards, from, about, full, model.Piles, model.Scrolls, number * 2654435761u) : new List<ShelvedBook>();
        yours = books.FindAll(b => b.book.item != null).Count;
    }

    /// <summary>The bookcase with these very books on it.</summary>
    private PropDesign Filled()
    {
        model.Shows = BookShelfShows.NothingBooksAreInTheModel; // (or the picture would put books of its own on its boards)
        var on = new PropPart { Name = "Books" };
        on.Mesh.Add(ShelfPictures.Books(model.Boards, books, false), Vector3.zero);
        model.Parts.Add(on);
        return model;
    }
}
#endif
