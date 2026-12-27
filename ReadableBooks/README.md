# Readable Books

Books, letters and notes that players can open and read, with pages that turn. You drop the text in. The paragraphs, the
chapters and the pages are made for you.

## Install

Copy the folder `ReadableBooks` into your project, beside the other SimpleMovements scripts (for example
`Assets/Scripts/ReadableBooks`). That is all. There is nothing to place in the scene.

If you want to use the books in `Samples` as items, choose **Tools ▸ SimpleMovements ▸ Project Setup ▸ Build Item Database**
once, so that they can be saved and sent over the network. Books you make yourself are added by the Book Maker.

## Make a book

1. Open **Tools ▸ SimpleMovements ▸ Books ▸ Book Maker**.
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

Each player reads alone: nobody else's screen changes. Taking a book asks the server, like every other item.
Skill points are given by the server. What each character has read is kept there, in the folder `BooksRead` of the game's saved data.

## Fonts

`IM FELL English`, `Almendra` and `Uncial Antiqua`, all under the Open Font License (see the license files in `Fonts`). If a
language needs letters that they do not have, choose another font in `Book Style`.
