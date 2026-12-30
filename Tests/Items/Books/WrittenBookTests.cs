#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// Edit Mode tests (Window > General > Test Runner) for the books the game writes itself: nothing is wrong in the files of their
/// kinds, every number is a whole book, and the same number is the same book for every player.
/// </summary>
public class WrittenBookTests
{
    private static readonly uint[] Numbers = { 0u, 1u, 7u, 16u, 1234567u, 0xFFFFFFFFu };

    private static BookWriter Writer(BookRecipe kind, uint number) => new BookWriter(kind, WrittenBooks.Words, number);

    [Test]
    public void NothingIsWrongInTheFiles()
    {
        TextAsset[] files = Resources.LoadAll<TextAsset>(WrittenBooks.Folder);
        Assert.Greater(files.Length, 1, "there are no kinds of books in " + WrittenBooks.Folder);
        foreach (TextAsset file in files)
        {
            RecipeCheck check = RecipeCheck.Of(file.name, file.text);
            Assert.IsTrue(check.IsFine, file.name + ": " + string.Join("; ", check.Findings.Where(f => f.Bad)));
        }
    }

    [Test]
    public void ThereAreBooksOfEverySubject()
    {
        foreach (BookSubject subject in Enum.GetValues(typeof(BookSubject)))
            if (subject != BookSubject.None && subject != BookSubject.Anything)
                Assert.GreaterOrEqual(WrittenBooks.Kinds.Count(k => k.Weight > 0f && (k.Subjects & subject) != 0), 2, "kinds of books about " + subject);
    }

    [Test]
    public void EveryNumberIsAWholeBook()
    {
        foreach (BookRecipe kind in WrittenBooks.Kinds)
            foreach (uint number in Numbers)
            {
                BookWriter book = Writer(kind, number);
                string text = book.Write(), label = $"{kind.Kind} {number:X8}, \"{book.Title}\"";
                Assert.IsNotEmpty(book.Title, label + ": has no title");
                Assert.IsEmpty(book.Missing, label + " asks for " + string.Join(", ", book.Missing));
                Assert.Less((book.Title + book.Author + text).IndexOfAny(new[] { '{', '}' }), 0, label + ": brackets are left over");
                Assert.Greater(text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Length, 20, label + ": hardly anything is written in it");
            }
    }

    [Test]
    public void TheSameNumberIsTheSameBookForEverybody()
    {
        foreach (BookRecipe kind in WrittenBooks.Kinds)
        {
            var texts = new HashSet<string>();
            foreach (uint number in Numbers)
            {
                BookWriter one = Writer(kind, number), other = Writer(kind, number);
                // (One machine only looks at the cover first, the other opens the book at once.)
                string title = one.Title, text = one.Write(), label = $"{kind.Kind} {number:X8}";
                Assert.AreEqual(text, other.Write(), label + ": another text");
                Assert.AreEqual(title, other.Title, label + ": another title");
                Assert.AreEqual(one.Author, other.Author, label + ": another author");
                Assert.AreEqual(one.Cover, other.Cover, label + ": another cover");
                texts.Add(text);
            }
            Assert.AreEqual(Numbers.Length, texts.Count, kind.Kind + ": two numbers are the same book");
        }
    }

    [Test]
    public void TheVolumesOfAWorkBelongTogether()
    {
        List<BookRecipe> series = WrittenBooks.Kinds.Where(k => k.IsSeries).ToList();
        Assert.IsNotEmpty(series, "no kind of book has volumes");
        foreach (BookRecipe kind in series)
            foreach (uint work in new[] { 0u, 32u, 4096u })
            {
                BookWriter first = Writer(kind, work);
                var titles = new HashSet<string>();
                for (uint i = 0; i < kind.Volumes; i++)
                {
                    BookWriter book = Writer(kind, work + i);
                    string label = $"{kind.Kind}, volume {i + 1} of \"{first.Title}\"";
                    Assert.AreEqual((int)i + 1, book.Volume, label);
                    Assert.IsTrue(titles.Add(book.Title), label + ": there is one of this title already");
                    Assert.AreEqual(WithoutNumbers(first.Title), WithoutNumbers(book.Title), label + ": has another title");
                    Assert.AreEqual(first.Author, book.Author, label + ": is by somebody else");
                    Assert.AreEqual(first.Cover, book.Cover, label + ": has another cover");
                }
            }
    }

    private static string WithoutNumbers(string title) => Regex.Replace(title, @"\b([IVX]+|\d+)\b", "#");

    [Test]
    public void AnIdSaysWhichBookItIs()
    {
        foreach (BookRecipe kind in WrittenBooks.Kinds)
            foreach (uint number in Numbers)
            {
                string id = WrittenBooks.IdOf(kind.Kind, number);
                Assert.IsTrue(WrittenBooks.IsId(id), id);
                Assert.IsTrue(WrittenBooks.TryParse(id, out string name, out uint said), id);
                Assert.AreEqual(kind.Kind, name, id);
                Assert.AreEqual(number, said, id);
                Assert.AreEqual(Writer(kind, number).Title, WrittenBooks.TitleOf(id), id);
            }
        foreach (string other in new[] { null, "", "sword", "tome:", "tome:Annals", "tome::12", "tome:Annals:xyz", "book:12" })
            Assert.IsFalse(WrittenBooks.TryParse(other, out _, out _), $"\"{other}\" is no written book");
    }

    [Test]
    public void AWrittenBookIsAnItemForTheBag()
    {
        foreach (BookRecipe kind in WrittenBooks.Kinds)
        {
            string id = WrittenBooks.IdOf(kind.Kind, 4711u);
            WrittenBookSO item = WrittenBooks.Resolve(id);
            Assert.IsNotNull(item, id);
            Assert.AreEqual(id, item.RuntimeId, id);
            Assert.AreEqual(WrittenBooks.TitleOf(id), item.Name, id);
            Assert.IsNotNull(item.Icon, id + ": no icon");
            Assert.IsNotNull(item.Prefab, id + ": nothing to drop on the ground");
            Assert.IsNotNull(item.Book, id + ": cannot be opened");
            Assert.AreEqual(item.Name, item.Book.Title, id);
            Assert.IsNotEmpty(item.Book.Source, id + ": is empty");
            // This is how a saved inventory and another player's computer find it again.
            Assert.AreSame(item, ItemDatabase.Item(id), id);
        }
    }

    [Test]
    public void ABookWhoseKindIsGoneCanStillBeOpened()
    {
        WrittenBookSO item = WrittenBooks.Resolve(WrittenBooks.IdOf("AKindNobodyHasWritten", 1u));
        Assert.IsNotNull(item);
        Assert.IsNotEmpty(item.Name);
        Assert.IsNotEmpty(item.Book.Source);
    }
}
#endif
