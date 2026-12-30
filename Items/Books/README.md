# Readable Books

Books, letters and notes that players can open and read, with pages that turn. You drop the text in. The paragraphs, the
chapters and the pages are made for you.

## Install

Nothing to do: the books are in the package (`Assets/Scripts/Items/Books`), and there is nothing to place in the scene.

If you want to use the books in `Samples` as items, choose **Setup ▸ Create Settings and Databases ▸ Item Database**
once, so that they can be saved and sent over the network. Books you make yourself are added by the Book Maker.

## Make a book

1. Open **Items ▸ Books ▸ Book Maker**.
2. Paste your text, or drop a file into the window (`.txt`, `.md` or a Word file, `.docx`).
3. Write a title, choose a colour, press **Make The Book**.

You get three things in `Assets/Resources/SimpleMovements/Items/Books`:

| File | What it is |
| --- | --- |
| `My Book (Book)` | The text and how it looks. Change the text here at any time, the pages change with it. |
| `My Book` | The **item** for the bag, with its own icon. Using it opens the book. It is never used up. |
| `My Book` (prefab) | The **model** that lies in the world. Players can read it there and take it along. |

**Many books at once:** drop several files into the window, or select text files in the Project window and choose **Make A Book
From This Text** in the right-click menu. Every file becomes a book. Its name is the title.

## Give it to the players

A book is a normal item of the game, so everything that works with items works with books:

- **In the world:** drag the prefab into the scene, on a table or a shelf. Players press the interact key to read it, and then
  Take to keep it.
- **In a chest, a shop, a quest reward or the starting items:** use the item.
- **By a script:** `BookReading.Give(player, item);` It returns false when the bag is full.
- **To test it:** press Play, then **Give It To The Player** or **Read It Now** in the Book Maker or in the book's inspector.

Two prefabs in `Prefabs` stay where they are: **Open Book** (for a table or a stand) and **Wall Note** (for a wall). Put your own
Book into their **Readable Book** component. You can add that component to any object with a collider, a statue or a grave for example.

## Shelves

A **Book Shelf** is a shelf full of real books. Look at one: its title is shown and it slides out a little. A tap of the interact
key opens it, holding the key takes it along. A book that was taken leaves a gap. The dungeons use the same shelves
([Dungeons 08](../../Documentation/Dungeon/08-Population.md)).

### Make a shelf

1. Select a model of a shelf, in the scene or in the Project window.
2. Choose **Items ▸ Books ▸ Make Shelves Of The Selected Models**. It finds the boards in the model and gives it a collider when it has
   none. A model that already shows books keeps them, and each of them can be read; books that are parts of their own are switched off,
   the real ones stand there instead.
3. The books stand on it at once. Its inspector says what is wrong with it, if anything, with a button that puts it right.

With prefabs it asks first: make new ones, or change those.

| In its inspector | What it does |
| --- | --- |
| **It Holds** | Rows of books; nothing drawn, because the model shows its books already; or one open book, for a lectern or a table |
| **Which Books** ▸ *From* | The collection the books come from (see below). Empty: the one all shelves use |
| **Which Books** ▸ *About* | History, faith, magic, nature, war, craft, household, travel, law, stories, death, trade. Most of its books are about these. Nothing chosen: about anything, and in a dungeon what goes with the room |
| **Which Books** ▸ *Chosen* | *By its place*: a shelf that stands somewhere else has other books. **Others** chooses again, and from then on always these |
| **How They Stand** | How full it is, how many books lie in piles, how many are rolled sheets |
| **Its Boards** | Where the books stand. **Find Them In The Model** measures them for you, **+ Board** adds one; in the scene they can be moved |
| **Using It** | Can they be taken, how long the key is held, how near a player has to be, and what the prompt says |
| **When One Is Taken** | What it sets in motion: a hidden door that opens, a trap |

### Which books there are

`Resources/ReadableBooks/Book Collection` is the collection of every shelf that has none of its own. It holds two kinds of books:

- **Your books:** what the Book Maker made, the samples, and every other book item of the game. *Often* says how common each one is
  (1 = normal, 0.2 = rare, 0 = never).
- **Books the game writes itself:** annals, ledgers, herbals, hymns, riddles and many more, a different one every time. Every one of them can
  be read and taken. In the collection you choose their share, and switch off the kinds you do not want.

A shelf with a **collection of its own** has other books: a wizard's tower with nothing but magic, a shop with only your novels. Press *New*
beside **From** in its inspector.

The written books come from text files, one for each kind. **Items ▸ Books ▸ Written Books...** shows them, lets you read one after the
other, and says which line of a file is wrong. **New Kind Of Book...** makes a file of your own in
`Assets/Resources/ReadableBooks/Written`, with a small example in it.

### From a script

```csharp
shelf.Setup(newSeed: 1234, newAbout: BookSubject.Magic | BookSubject.Nature);   // these books, always the same
shelf.Restock();                                                               // everything that was taken is back
BookShelf.Changed += (s, book) => Debug.Log($"{s.Left} of {s.Count} are left");
```

## What happens to the text

- An empty line begins a new paragraph. A text without empty lines gets one for every line.
- Lines that were cut short (from an e-mail or an old text file) are joined again. Endless paragraphs are divided.
- Lines like `Chapter 3`, `Prologue`, `Capítulo II` and short lines without a full stop above a paragraph become headings.
- Every chapter begins on a new page. A heading is never left alone at the foot of a page.

If you want to decide something yourself:

| Write | Result |
| --- | --- |
| `# The Old Road` | A chapter |
| `## At The Bridge` | A smaller heading |
| `---` alone in a line | A new page |
| `* * *` alone in a line | Three stars, a break between two scenes |
| `**word**` and `*word*` | Strong and slanted |
| `[picture 1]` | The first picture of the book's list, on a page of its own |

If you do not want any of this to happen by itself, switch off **Tidy Text** in the book.

## Reading

| Key | What it does |
| --- | --- |
| D, right arrow, mouse wheel, click on the right page | Next page |
| A, left arrow, mouse wheel, click on the left page | Page before |
| E | Take the book (when it lies in the world and can be taken) |
| Tab or Escape | Close |

The player stands still while reading, and the book closes when the player is hurt. You can change the keys, the fonts, the text
size, the sounds and the speed in `Resources/ReadableBooks/Book Style`.

## Books that teach something (only if you want)

A book gives nothing by itself. If you want a skill book, set **Skill Points**, **Experience** or **Attribute Points** in the book.
Every character gets them once, at the first reading. The sample *The Quiet Blade* gives one skill point.

For quests: `BookReading.FirstRead` and `BookReading.Read` tell your scripts who read which book, and `BookReading.HasRead(player,
book)` answers whether somebody has read it.

## A book made while the game runs

```csharp
var book = ScriptableObject.CreateInstance<BookSO>();
book.Write("Field Notes", "Unknown", text);
BookReader.Open(book);
```

## Online

Each player reads alone: nobody else's screen changes. Taking a book asks the server, like every other item. A shelf has the same
books for everybody, and a gap is seen by everybody; a player who comes later is told which ones are gone.
Skill points are given by the server. What each character has read is kept there, in the folder `BooksRead` of the game's saved data.

## Fonts

`IM FELL English`, `Almendra` and `Uncial Antiqua`, all under the Open Font License (see the license files in `Fonts`). If a
language needs letters that they do not have, choose another font in `Book Style`.
