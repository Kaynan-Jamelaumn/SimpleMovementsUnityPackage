using System;
using System.Collections.Generic;
using GameNet;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Fills the shelves of one dungeon object - a bookcase, a lectern, a table, or a prefab with several <see cref="BookShelf"/>s in
    /// it - with real books: what they are about goes with the room and the kind of dungeon, and which ones they are comes from the
    /// dungeon's seed, so every player finds the same. In a network session it also tells the players which books were taken and
    /// carries a client's wish to read or take one to the server. The dungeon's builder adds it.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public sealed class DungeonBooks : MonoBehaviour, IDungeonNetContents, IDungeonNetChoice
    {
        /// <summary>A shelf and what was set on it before the dungeon filled it: the object may be used again in another room.</summary>
        private struct Kept
        {
            public BookShelf Shelf;
            public int Seed;
            public BookSubject About;
            public float Fill;
            public bool MayBeTaken;
        }

        private Kept[] kept = Array.Empty<Kept>();
        private BookShelf[] shelves = Array.Empty<BookShelf>();

        /// <summary>The object's shelves; a choice sent over the network names one by its number here.</summary>
        public IReadOnlyList<BookShelf> Shelves => shelves;

        /// <summary>
        /// Puts books on every shelf of <paramref name="go"/>. <paramref name="seed"/> decides which. A shelf keeps what was set on it
        /// in the prefab: its seed, what it is about, its collection. Null when it has no shelf.
        /// </summary>
        public static DungeonBooks Fill(GameObject go, uint seed, BookSubject about, DungeonBookSettings how = null)
        {
            if (go == null)
                return null;
            var books = go.GetComponent<DungeonBooks>();
            if (books == null)
            {
                BookShelf[] found = go.GetComponentsInChildren<BookShelf>(true);
                if (found.Length == 0)
                    return null;
                books = go.AddComponent<DungeonBooks>();
                books.shelves = found;
                books.kept = new Kept[found.Length];
                for (int i = 0; i < found.Length; i++)
                    books.kept[i] = new Kept { Shelf = found[i], Seed = found[i].FixedSeed, About = found[i].About, Fill = found[i].Fullness, MayBeTaken = found[i].CanBeTaken };
            }
            for (int i = 0; i < books.kept.Length; i++)
            {
                Kept k = books.kept[i];
                if (k.Shelf == null)
                    continue;
                uint own = BookDice.Mix(seed, (uint)i);
                // Some shelves are emptier than others: people took books along long before the players came.
                float full = k.Fill * (how != null ? how.fullness : 1f) * new BookDice(own, 0x46756C6Cu).Between(0.72f, 1f);
                k.Shelf.Setup(k.Seed != 0 ? k.Seed : unchecked((int)(own | 1u)), k.About != BookSubject.Anything ? k.About : about,
                    k.Shelf.Collection == null && how != null ? how.collection : null, full, null, null, k.MayBeTaken && (how == null || how.mayBeTaken));
            }
            return books;
        }

        // ------------------------------------------------------------------ what they are about

        /// <summary>What the books of a room are about: what the room is for, or else what its kind of dungeon is about.</summary>
        public static BookSubject SubjectOf(DungeonType type, AreaRole role, string tag)
        {
            switch (tag)
            {
                case "Chapel": return BookSubject.Faith | BookSubject.Death | BookSubject.Stories;
                case "Burial": return BookSubject.Death | BookSubject.Faith | BookSubject.History;
                case "Guardroom": return BookSubject.War | BookSubject.Law | BookSubject.Stories;
                case "Quarters": return BookSubject.Stories | BookSubject.Household | BookSubject.Faith;
                case "Dining": return BookSubject.Household | BookSubject.Stories;
                case "Storeroom": return BookSubject.Trade | BookSubject.Household | BookSubject.Craft;
                case "Workshop": return BookSubject.Craft | BookSubject.Trade;
                case "Study": return SubjectOf(type) | BookSubject.History | BookSubject.Stories;
            }
            switch (role)
            {
                case AreaRole.Library: return SubjectOf(type) | BookSubject.History | BookSubject.Stories | BookSubject.Nature;
                case AreaRole.Laboratory: return BookSubject.Magic | BookSubject.Nature | BookSubject.Craft;
                case AreaRole.Kitchen: return BookSubject.Household | BookSubject.Nature;
                case AreaRole.WineCellar: return BookSubject.Household | BookSubject.Trade;
                case AreaRole.MapRoom: return BookSubject.Travel | BookSubject.Trade | BookSubject.War;
                case AreaRole.Shrine: return BookSubject.Faith | BookSubject.Magic;
                case AreaRole.Crypt: return BookSubject.Death | BookSubject.Faith | BookSubject.History;
                case AreaRole.Armory:
                case AreaRole.Barracks: return BookSubject.War | BookSubject.Law | BookSubject.Stories;
                case AreaRole.Garden:
                case AreaRole.Greenhouse: return BookSubject.Nature | BookSubject.Household;
                case AreaRole.Throne: return BookSubject.Law | BookSubject.History | BookSubject.War;
                case AreaRole.Prison: return BookSubject.Law | BookSubject.Stories;
                case AreaRole.Gallery: return BookSubject.History | BookSubject.Stories;
                case AreaRole.Gambling: return BookSubject.Magic | BookSubject.Death;
                case AreaRole.Secret:
                case AreaRole.Vault: return SubjectOf(type) | BookSubject.Magic | BookSubject.Trade;
            }
            return SubjectOf(type);
        }

        /// <summary>What the books of a kind of dungeon are about.</summary>
        public static BookSubject SubjectOf(DungeonType type)
        {
            switch (type)
            {
                case DungeonType.Crypt: return BookSubject.Death | BookSubject.Faith | BookSubject.History;
                case DungeonType.DeepCaves: return BookSubject.Nature | BookSubject.Craft | BookSubject.Travel | BookSubject.Trade;
                case DungeonType.Fortress: return BookSubject.War | BookSubject.Law | BookSubject.History | BookSubject.Craft;
                case DungeonType.Labyrinth: return BookSubject.Stories | BookSubject.Magic | BookSubject.History | BookSubject.Travel;
                case DungeonType.SunkenTemple: return BookSubject.Faith | BookSubject.Magic | BookSubject.Travel | BookSubject.History;
                case DungeonType.VolcanicForge: return BookSubject.Craft | BookSubject.Magic | BookSubject.War | BookSubject.Trade;
                case DungeonType.Cathedral: return BookSubject.Faith | BookSubject.History | BookSubject.Law | BookSubject.Death;
                case DungeonType.Prison: return BookSubject.Law | BookSubject.Stories | BookSubject.Faith;
                case DungeonType.FrozenDepths: return BookSubject.Travel | BookSubject.Nature | BookSubject.Stories | BookSubject.Death;
                case DungeonType.OvergrownRuins: return BookSubject.Nature | BookSubject.History | BookSubject.Stories;
                case DungeonType.Tower: return BookSubject.Magic | BookSubject.Nature | BookSubject.Travel | BookSubject.History;
                case DungeonType.Undercity: return BookSubject.Trade | BookSubject.Law | BookSubject.Household | BookSubject.Stories;
                case DungeonType.FungalHive: return BookSubject.Nature | BookSubject.Magic | BookSubject.Death;
                case DungeonType.ChasmIslands: return BookSubject.Travel | BookSubject.Faith | BookSubject.Magic;
                case DungeonType.DragonsDen: return BookSubject.Stories | BookSubject.War | BookSubject.Nature | BookSubject.Trade;
                case DungeonType.AstralVoid: return BookSubject.Magic | BookSubject.Travel | BookSubject.Nature;
                default: return BookSubject.Anything;
            }
        }

        // ------------------------------------------------------------------ network sessions

        // Which shelf (8 bits), what to do (2 bits), which book (16 bits).
        private static int Pack(int shelf, int book, BookShelfRequest what) => (shelf & 0xFF) << 18 | ((int)what & 3) << 16 | (book & 0xFFFF);

        /// <summary>The farthest a player can be from the object and still reach one of its shelves.</summary>
        public float NetChoiceRange
        {
            get
            {
                float far = 0f;
                foreach (BookShelf s in shelves)
                    if (s != null)
                        far = Mathf.Max(far, Flat(s.transform.position - transform.position) + ReachOf(s));
                return far;
            }
        }

        private static float ReachOf(BookShelf s)
        {
            float widest = 0f;
            foreach (BookBoard b in s.Boards)
                widest = Mathf.Max(widest, Flat(b.position) + b.width * 0.5f);
            return s.InteractionRange + widest;
        }

        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        /// <summary>Server: a client's player reads or takes a book (they are in the run, alive and near this object).</summary>
        public bool NetChoose(CombatEntity player, int choice)
        {
            int shelf = choice >> 18 & 0xFF, book = choice & 0xFFFF, what = choice >> 16 & 3;
            // (More bits: it is meant for something else on this object, see DungeonThings.)
            if (player == null || choice >> 26 != 0 || shelf >= shelves.Length || what > (int)BookShelfRequest.Take)
                return false;
            BookShelf s = shelves[shelf];
            PlayerInteractor by = PlayerInteractor.For(player);
            if (s == null || by == null || !s.isActiveAndEnabled || !s.Has(book))
                return false;
            // (The slack a client's position on the server needs, as for every other object of a dungeon.)
            if (!s.IsNear(player.transform.position, 0.75f))
                return false;
            s.Answer(by, book, (BookShelfRequest)what);
            return true;
        }

        /// <summary>A client's copy: which books are gone (for each shelf, how many bytes and then a bit for each book).</summary>
        public void ApplyNetContents(byte[] contents)
        {
            int at = 0;
            foreach (BookShelf s in shelves)
            {
                byte[] gone = null;
                if (contents != null && at < contents.Length)
                {
                    int length = Mathf.Min(contents[at], contents.Length - at - 1);
                    gone = new byte[length];
                    Array.Copy(contents, at + 1, gone, 0, length);
                    at += 1 + length;
                }
                if (s != null)
                    s.Apply(gone);
            }
        }

        private byte[] Contents()
        {
            var all = new List<byte>();
            foreach (BookShelf s in shelves)
            {
                byte[] gone = s != null ? s.State() : Array.Empty<byte>();
                all.Add((byte)Mathf.Min(255, gone.Length));
                for (int i = 0; i < gone.Length && i < 255; i++)
                    all.Add(gone[i]);
            }
            return all.ToArray();
        }

        private static readonly Relay relay = new Relay();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            BookShelf.Changed -= OnChanged;
            BookShelf.Changed += OnChanged;
            if (!BookShelf.Relays.Contains(relay))
                BookShelf.Relays.Insert(0, relay);
        }

        /// <summary>Server: a book of a dungeon's shelf was taken or put back - the players of the run are told.</summary>
        private static void OnChanged(BookShelf shelf, int book)
        {
            var books = shelf != null ? shelf.GetComponentInParent<DungeonBooks>(true) : null;
            if (books != null)
                DungeonNet.Publish(books, 0, books.Contents(), DungeonNet.Channel.Contents);
        }

        /// <summary>A client's copy of a dungeon: its player's wishes go to the run's server.</summary>
        private sealed class Relay : IBookShelfRelay
        {
            public bool Ask(BookShelf shelf, PlayerInteractor by, int book, BookShelfRequest what)
            {
                if (!DungeonNet.IsReplica(shelf))
                    return false;
                if (what == BookShelfRequest.Look)
                    return true;   // the run's server tells every change by itself
                var books = shelf.GetComponentInParent<DungeonBooks>(true);
                int number = books != null ? Array.IndexOf(books.shelves, shelf) : -1;
                return number >= 0 && number < 256 && DungeonNet.TryRelayChoice(books, by != null ? by.PlayerObject : null, Pack(number, book, what));
            }
        }
    }
}
