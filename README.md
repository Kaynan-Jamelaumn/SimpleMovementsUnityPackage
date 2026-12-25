# Dungeon update

Two folders, to be copied into your Unity project:

| Folder | What | Where it goes |
| --- | --- | --- |
| `Scripts` | The better dungeon generator: only the files that are new or changed | Copy what is **inside** it into `Assets/Scripts` and let it replace the files with the same name |
| `MedievalDungeon` | 598 models for dungeons, ready to be used by the generator | Copy the whole folder into `Assets` |

1. Close Unity, or do not click on it until both folders are copied. Keep all `.meta` files.
2. Copy both folders. On a **Mac**, hold the Option key while you drag the folders inside `Scripts` and choose **Merge**, never
   *Replace*: Replace throws away everything else in those folders. (Windows merges folders by itself.)
3. Open Unity and wait until everything is imported.
4. Click your **Dungeon Profile** and choose **Tools ▸ Medieval Dungeon ▸ Give A Dungeon This Look ▸ Stone**, or another look.
5. Press Play and enter the dungeon, or look at one with **Tools ▸ SimpleMovements ▸ Dungeon ▸ Open Preview**.

The scripts fit your project as it is on GitHub in the branch `main` (22 December 2026). Did you change dungeon scripts of
your own after that? Then keep a copy of them first: the files in `Scripts` replace them.

Try it in a copy of your project first. The full guide is `MedievalDungeon/README.md`.
