#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Edit Mode tests (Window > General > Test Runner) for shelves: every book on them can be read and carried, the same seed is the same
/// shelf, books stand where there is room for them, one that was taken leaves a gap, and the boards of a model are found.
/// </summary>
public class BookShelfTests
{
    private const float Width = 1.2f, Depth = 0.3f, Height = 0.36f;
    private readonly List<GameObject> made = new List<GameObject>();

    [TearDown]
    public void CleanUp()
    {
        foreach (GameObject o in made)
            if (o != null)
                Object.DestroyImmediate(o);
        made.Clear();
    }

    private static IEnumerable<BookBoard> Boards(int count = 5) =>
        Enumerable.Range(0, count).Select(i => new BookBoard(new Vector3(0f, 0.1f + i * 0.4f, 0f), Width, Depth, Height));

    private BookShelf Shelf(int seed, BookSubject about = BookSubject.Anything, float fill = 0.85f)
    {
        var o = new GameObject("Shelf");
        made.Add(o);
        var shelf = o.AddComponent<BookShelf>();
        shelf.SetBoards(Boards());
        shelf.Setup(seed, about, null, fill);
        return shelf;
    }

    private static List<string> Titles(BookShelf shelf) => Enumerable.Range(0, shelf.Count).Select(shelf.TitleAt).ToList();

    [Test]
    public void EveryBookOfAShelfCanBeReadAndCarried()
    {
        BookShelf shelf = Shelf(5);
        Assert.Greater(shelf.Count, 40, "books on five boards");
        Assert.AreEqual(shelf.Count, shelf.Left);
        for (int i = 0; i < shelf.Count; i++)
        {
            BookItemSO item = shelf.ItemAt(i);
            string label = $"book {i}, \"{shelf.TitleAt(i)}\"";
            Assert.IsTrue(shelf.Has(i), label);
            Assert.IsNotNull(item, label + ": is no item");
            Assert.IsNotNull(item.Prefab, label + ": cannot lie on the ground");
            Assert.IsNotNull(item.Book, label + ": has no text");
            Assert.IsFalse(string.IsNullOrWhiteSpace(item.Book.Source), label + ": is empty");
            Assert.AreEqual(shelf.TitleAt(i), item.Book.Title, label);
        }
        Assert.IsFalse(shelf.Has(-1));
        Assert.IsFalse(shelf.Has(shelf.Count));
        Assert.IsNull(shelf.ItemAt(shelf.Count));
    }

    [Test]
    public void TheSameSeedIsTheSameShelf()
    {
        BookShelf one = Shelf(77, BookSubject.Faith), same = Shelf(77, BookSubject.Faith), other = Shelf(78, BookSubject.Faith);
        CollectionAssert.AreEqual(Titles(one), Titles(same));
        CollectionAssert.AreEqual(one.Books.Select(b => b.foot), same.Books.Select(b => b.foot), "the same books, but they stand elsewhere");
        CollectionAssert.AreNotEqual(Titles(one), Titles(other));
    }

    [Test]
    public void ShelvesInOtherPlacesHaveOtherBooks()
    {
        // 0 = the place decides.
        BookShelf here = Shelf(0), there = Shelf(0);
        there.transform.position = new Vector3(4f, 0f, 1.5f);
        there.Restock();
        Assert.AreNotEqual(0, here.SeedInUse);
        CollectionAssert.AreNotEqual(Titles(here), Titles(there));
    }

    [Test]
    public void BooksStandWhereThereIsRoomForThem()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            BookShelf shelf = Shelf(seed, BookSubject.Anything, seed % 3 == 0 ? 1f : 0.6f);
            foreach (IGrouping<int, ShelvedBook> board in shelf.Books.GroupBy(b => b.board))
            {
                List<ShelvedBook> books = board.ToList();
                foreach (ShelvedBook b in books)
                {
                    string label = $"seed {seed}, board {board.Key}, \"{b.book.Title}\"";
                    Assert.GreaterOrEqual(b.front.xMin, -Width * 0.5f - 0.001f, label + ": over the left end");
                    Assert.LessOrEqual(b.front.xMax, Width * 0.5f + 0.001f, label + ": over the right end");
                    Assert.GreaterOrEqual(b.front.yMin, -0.001f, label + ": in the board");
                    Assert.LessOrEqual(b.front.yMax, Height + 0.001f, label + ": in the next board");
                    Assert.LessOrEqual(b.face, Depth * 0.5f + 0.02f, label + ": over the edge");
                }
                // Rolled sheets lie in the gaps between the ones below them.
                List<ShelvedBook> bound = books.Where(b => b.book.look.look != BookLook.Scroll).ToList();
                for (int i = 0; i < bound.Count; i++)
                    for (int k = i + 1; k < bound.Count; k++)
                    {
                        Rect a = bound[i].front, c = bound[k].front;
                        float across = Mathf.Min(a.xMax, c.xMax) - Mathf.Max(a.xMin, c.xMin), up = Mathf.Min(a.yMax, c.yMax) - Mathf.Max(a.yMin, c.yMin);
                        Assert.IsFalse(across > 0.002f && up > 0.002f, $"seed {seed}, board {board.Key}: \"{bound[i].book.Title}\" is in \"{bound[k].book.Title}\"");
                    }
            }
        }
    }

    [Test]
    public void FullShelvesHoldMoreThanHalfEmptyOnes()
    {
        Assert.AreEqual(0, Shelf(3, BookSubject.Anything, 0f).Count);
        int some = 0, many = 0;
        for (int seed = 1; seed <= 6; seed++)
        {
            some += Shelf(seed, BookSubject.Anything, 0.35f).Count;
            many += Shelf(seed, BookSubject.Anything, 1f).Count;
        }
        Assert.Greater(some, 0);
        Assert.Greater(many, some * 1.5f);
    }

    [Test]
    public void WhatAShelfIsAboutDecidesItsBooks()
    {
        foreach (BookSubject about in Enum.GetValues(typeof(BookSubject)))
        {
            if (about == BookSubject.None || about == BookSubject.Anything)
                continue;
            float Share(BookSubject of)
            {
                List<BookSubject> found = new[] { 1, 2, 3 }.SelectMany(seed => Shelf(seed, of).Books)
                    .Select(b => b.book.id != null && WrittenBooks.TryParse(b.book.id, out string kind, out _) ? WrittenBooks.Kind(kind).Subjects : b.book.item.Book.Subjects).ToList();
                return found.Count(s => (s & about) != 0) / (float)found.Count;
            }
            float share = Share(about);
            Assert.Greater(share, 0.4f, "books about " + about + " on a shelf for them");
            Assert.Greater(share, Share(BookSubject.Anything) * 1.5f, "books about " + about + ", compared with any shelf");
        }
    }

    [Test]
    public void ABookThatWasTakenLeavesAGap()
    {
        BookShelf shelf = Shelf(9), other = Shelf(9);
        List<string> titles = Titles(shelf);
        Assert.IsEmpty(shelf.State(), "nothing is gone: nothing to send");
        var gone = new byte[2];
        gone[0] |= 1 << 3;
        gone[1] |= 1 << 1; // the fourth and the tenth
        shelf.Apply(gone);
        Assert.IsFalse(shelf.Has(3));
        Assert.IsFalse(shelf.Has(9));
        Assert.AreEqual(shelf.Count - 2, shelf.Left);
        CollectionAssert.AreEqual(titles, Titles(shelf), "the others keep their numbers");

        // Another player's shelf, told what is gone.
        other.Apply(shelf.State());
        Assert.AreEqual(shelf.Left, other.Left);
        for (int i = 0; i < shelf.Count; i++)
            Assert.AreEqual(shelf.Has(i), other.Has(i), "book " + i);

        shelf.Restock();
        Assert.AreEqual(shelf.Count, shelf.Left, "everything is back");
        other.Apply(null);
        Assert.AreEqual(other.Count, other.Left, "nothing is gone any more");
    }

    [Test]
    public void ALecternHoldsOneOpenBook()
    {
        BookShelf shelf = Shelf(4);
        shelf.SetBoards(Boards(1), BookShelfShows.OneOpenBook);
        Assert.IsTrue(shelf.HoldsOne);
        Assert.AreEqual(1, shelf.Count);
        Assert.IsNotEmpty(shelf.ItemAt(0).Book.Source);
    }

    // ------------------------------------------------------------------ the boards of a model

    private static List<Vector3> CornersOf(PropMesh model, float turned = 0f)
    {
        Quaternion turn = Quaternion.Euler(0f, turned, 0f);
        var all = new List<Vector3>();
        for (int f = 0; f < PropMesh.Finishes; f++)
            all.AddRange(model.Triangles((PaintFinish)f).Select(i => turn * model.Points[i]));
        return all;
    }

    /// <summary>A bookcase as anybody would model it: two sides, a back, boards with 35 cm between them.</summary>
    private static PropMesh Bookcase(int spaces, float width = 1.1f, float depth = 0.32f, float space = 0.35f)
    {
        const float board = 0.03f;
        float high = spaces * (space + board) + board;
        var m = new PropMesh();
        m.Paint(Color.white);
        for (int s = -1; s <= 1; s += 2)
            m.Box(new Vector3(s * (width + board) * 0.5f, high * 0.5f, 0f), new Vector3(board, high, depth));
        m.Box(new Vector3(0f, high * 0.5f, -depth * 0.5f + 0.01f), new Vector3(width, high, 0.02f));
        for (int i = 0; i <= spaces; i++)
            m.Box(new Vector3(0f, i * (space + board) + board * 0.5f, 0f), new Vector3(width, board, depth));
        return m;
    }

    [TestCase(0f)]
    [TestCase(90f)]
    [TestCase(180f)]
    [TestCase(270f)]
    public void TheBoardsOfAModelAreFound(float turned)
    {
        ShelfBoards.Found found = ShelfBoards.In(CornersOf(Bookcase(5), turned));
        Assert.AreEqual(5, found.Boards.Count, "boards");
        Assert.IsFalse(found.HasBooks, "it is empty");
        for (int i = 0; i < 5; i++)
        {
            BookBoard b = found.Boards[i];
            string label = "board " + i;
            Assert.AreEqual(i * 0.38f + 0.03f, b.position.y, 0.012f, label + ": height");
            Assert.AreEqual(1.1f, b.width, 0.06f, label + ": width");
            Assert.AreEqual(0.3f, b.depth, 0.05f, label + ": depth");
            Assert.AreEqual(0.35f, b.height, 0.03f, label + ": free height");
            Assert.AreEqual(0f, Mathf.DeltaAngle(turned, b.yaw), 0.5f, label + ": the side where the shelf is open");
        }
    }

    [Test]
    public void AModelThatAlreadyShowsBooksIsRecognized()
    {
        PropMesh full = Bookcase(4);
        for (int board = 0; board < 4; board++)
            for (int i = 0; i < 20; i++)
                full.Box(new Vector3(-0.5f + i * 0.052f, board * 0.38f + 0.03f + 0.13f, 0.02f), new Vector3(0.045f, 0.26f, 0.2f));
        ShelfBoards.Found found = ShelfBoards.In(CornersOf(full));
        Assert.IsTrue(found.HasBooks);
        Assert.AreEqual(4, found.Boards.Count, "boards behind the books");
    }

    [TestCase("Books_03", true)]
    [TestCase("Old Book (2)", true)]
    [TestCase("Bookshelf_A", false)]
    [TestCase("Bookcase", false)]
    [TestCase("Cabinet", false)]
    public void PartsAreBooksByTheirName(string name, bool books) => Assert.AreEqual(books, ShelfBoards.IsBooks(name));
}
#endif
