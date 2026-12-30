#if UNITY_INCLUDE_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests (Window > General > Test Runner) for the books of a dungeon: whatever shows books holds real ones, every player
    /// finds the same, and what was taken stays gone.
    /// </summary>
    public class DungeonBookTests
    {
        private readonly List<GameObject> made = new List<GameObject>();
        private readonly List<DungeonPrimitives> makers = new List<DungeonPrimitives>();

        [TearDown]
        public void CleanUp()
        {
            foreach (GameObject o in made)
                if (o != null)
                    Object.DestroyImmediate(o);
            made.Clear();
            foreach (DungeonPrimitives p in makers)
                p.Dispose();
            makers.Clear();
        }

        /// <summary>The versions of all models that have boards with books on them.</summary>
        private static IEnumerable<(PropModels.Model model, int version)> WithBooks()
        {
            PropPalette colors = PropPalette.Of(DungeonType.Classic);
            foreach (PropModels.Model m in PropModels.All.Where(m => m.Books))
                for (int version = 0; version < m.Versions; version++)
                    if (m.Design(colors, version).Boards.Count > 0)
                        yield return (m, version);
        }

        private DungeonPrimitives Maker(DungeonType type)
        {
            var maker = new DungeonPrimitives(null, type);
            makers.Add(maker);
            return maker;
        }

        private GameObject Make(DungeonPrimitives maker, DungeonPrimitive kind, int version = 0)
        {
            GameObject o = maker.Create(kind, kind.ToString(), Color.white, 6f, version);
            made.Add(o);
            return o;
        }

        private static List<string> Titles(DungeonBooks books) => books.Shelves.SelectMany(s => Enumerable.Range(0, s.Count).Select(s.TitleAt)).ToList();

        [Test]
        public void WhateverShowsBooksHoldsRealOnes()
        {
            DungeonPrimitives maker = Maker(DungeonType.Cathedral);
            int things = 0;
            foreach ((PropModels.Model model, int version) in WithBooks())
            {
                things++;
                string label = $"{model.Name}, version {version}";
                GameObject o = Make(maker, model.Kind, version);
                DungeonBooks books = DungeonBooks.Fill(o, 42u, DungeonBooks.SubjectOf(DungeonType.Cathedral));
                Assert.IsNotNull(books, label + ": has no shelf");
                foreach (BookShelf shelf in books.Shelves)
                {
                    Assert.Greater(shelf.Count, 0, label + ": is empty");
                    // Every one of them is in something players can aim at.
                    BoxCollider[] boxes = shelf.GetComponentsInChildren<BoxCollider>(true);
                    foreach (ShelvedBook b in shelf.Books)
                    {
                        BookBoard board = shelf.Boards[b.board];
                        Vector3 middle = board.position + board.Turn * new Vector3(b.front.center.x, b.front.center.y, 0f);
                        Assert.IsTrue(boxes.Any(box => Inside(box, middle)), $"{label}, \"{b.book.Title}\": players cannot aim at it");
                    }
                    for (int i = 0; i < shelf.Count; i++)
                    {
                        BookItemSO item = shelf.ItemAt(i);
                        Assert.IsNotNull(item, $"{label}, book {i}: is no item");
                        Assert.IsFalse(string.IsNullOrWhiteSpace(item.Book.Source), $"{label}, \"{item.Book.Title}\": is empty");
                    }
                }
            }
            Assert.Greater(things, 12, "models with books on them");
        }

        private static bool Inside(BoxCollider box, Vector3 point)
        {
            Vector3 d = point - box.center, half = box.size * 0.5f;
            return Mathf.Abs(d.x) < half.x + 0.05f && Mathf.Abs(d.y) < half.y + 0.05f && Mathf.Abs(d.z) < half.z + 0.05f;
        }

        [Test]
        public void EveryPlayerFindsTheSameBooks()
        {
            DungeonPrimitives mine = Maker(DungeonType.Tower), theirs = Maker(DungeonType.Tower);
            BookSubject about = DungeonBooks.SubjectOf(DungeonType.Tower, AreaRole.Library, null);
            foreach ((PropModels.Model model, int version) in WithBooks())
            {
                string label = $"{model.Name}, version {version}";
                List<string> here = Titles(DungeonBooks.Fill(Make(mine, model.Kind, version), 1234u, about));
                CollectionAssert.AreEqual(here, Titles(DungeonBooks.Fill(Make(theirs, model.Kind, version), 1234u, about)), label);
                if (here.Count > 5)
                    CollectionAssert.AreNotEqual(here, Titles(DungeonBooks.Fill(Make(theirs, model.Kind, version), 1235u, about)), label + ": another seed, the same books");
            }
        }

        [Test]
        public void BooksThatWereTakenAreGoneForEverybody()
        {
            DungeonBooks books = DungeonBooks.Fill(Make(Maker(DungeonType.Classic), DungeonPrimitive.Bookshelf), 7u, BookSubject.Anything);
            BookShelf first = books.Shelves[0];
            Assert.Greater(first.Count, 8);
            // For each shelf: how many bytes, then a bit for each book.
            books.ApplyNetContents(new byte[] { 1, 1 << 0 | 1 << 5 });
            Assert.IsFalse(first.Has(0));
            Assert.IsTrue(first.Has(1));
            Assert.IsFalse(first.Has(5));
            Assert.AreEqual(first.Count - 2, first.Left);
            books.ApplyNetContents(null);
            Assert.AreEqual(first.Count, first.Left);
        }

        [Test]
        public void AShelfKeepsWhatWasSetOnIt()
        {
            GameObject o = Make(Maker(DungeonType.Classic), DungeonPrimitive.Bookshelf);
            BookShelf shelf = o.GetComponentInChildren<BookShelf>(true);
            shelf.Setup(99, BookSubject.Law, null, null, null, null, false);
            // The dungeon fills it twice: a pooled object is used again in another room.
            DungeonBooks.Fill(o, 5u, BookSubject.Magic);
            DungeonBooks.Fill(o, 6u, BookSubject.Faith);
            Assert.AreEqual(99, shelf.FixedSeed);
            Assert.AreEqual(BookSubject.Law, shelf.About);
            Assert.IsFalse(shelf.CanBeTaken);
        }

        [Test]
        public void EveryKindOfDungeonHasBooksThatGoWithIt()
        {
            foreach (DungeonType type in Enum.GetValues(typeof(DungeonType)))
            {
                BookSubject about = DungeonBooks.SubjectOf(type);
                Assert.AreNotEqual(BookSubject.None, about, type.ToString());
                Assert.GreaterOrEqual(WrittenBooks.Kinds.Count(k => (k.Subjects & about) != 0 && k.Look != BookLook.Scroll), 6, $"{type}: kinds of books about {about}");
            }
        }

        [Test]
        public void LibrariesHaveShelves()
        {
            var shelves = new HashSet<DungeonPrimitive>(PropModels.All.Where(m => m.Books).Select(m => m.Kind));
            int libraries = 0;
            for (int seed = 1; seed <= 12 && libraries < 3; seed++)
            {
                var profile = ScriptableObject.CreateInstance<DungeonProfile>();
                try
                {
                    DungeonTypes.Apply(profile, DungeonType.Tower);
                    CompiledProfile compiled = CompiledProfile.Compile(profile);
                    DungeonLayout layout = DungeonPipeline.CreateDefault(compiled.CustomStages).Generate(new DungeonRequest { seed = seed * 101, size = SizeClass.Large }, compiled);
                    for (int f = 0; f < layout.Floors.Count; f++)
                        foreach (Area a in layout.Floors[f].Areas.Where(a => a.Role == AreaRole.Library))
                        {
                            libraries++;
                            int count = layout.Placements.Count(p => p.Table == PlacementTable.Props && p.Floor == f && p.Area == a.Id && shelves.Contains(compiled.Props[p.Entry].Placeholder));
                            Assert.GreaterOrEqual(count, 2, $"seed {seed * 101}, floor {f}: shelves in a library of {a.Cells.Count} cells");
                        }
                }
                finally
                {
                    Object.DestroyImmediate(profile);
                }
            }
            Assert.Greater(libraries, 0, "no library in twelve towers");
        }
    }
}
#endif
