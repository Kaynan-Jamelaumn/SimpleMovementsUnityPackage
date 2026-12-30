using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>A board books stand on (the shelf's own space).</summary>
[Serializable]
public sealed class BookBoard
{
    [Tooltip("The middle of the board's upper side.")]
    public Vector3 position;
    [Tooltip("Turned around the vertical axis (degrees). 0 = the backs of the books look along +z, the front of the shelf.")]
    public float yaw;
    [Tooltip("Leaning towards the reader (degrees): the top of a lectern.")]
    [Range(0f, 80f)] public float tilt;
    [Min(0.05f)] public float width = 1.2f;
    [Min(0.05f)] public float depth = 0.26f;
    [Tooltip("Free height above the board: higher books are not put here.")]
    [Min(0.05f)] public float height = 0.34f;

    public BookBoard() { }

    public BookBoard(Vector3 position, float width, float depth, float height, float yaw = 0f, float tilt = 0f)
    {
        this.tilt = tilt;
        this.position = position;
        this.width = width;
        this.depth = depth;
        this.height = height;
        this.yaw = yaw;
    }

    /// <summary>How the board is turned in the shelf.</summary>
    public Quaternion Turn => Quaternion.Euler(tilt, yaw, 0f);
}

/// <summary>Where one book of a shelf is, in the space of its board (x along it, +z its front, y = 0 the board).</summary>
public struct ShelvedBook
{
    public BookCollectionSO.Choice book;
    public int board;
    /// <summary>The middle of its foot and how it is turned (see <see cref="BookModel.Standing"/>).</summary>
    public Vector3 foot, euler;
    /// <summary>What is seen of it from the front (x, y).</summary>
    public Rect front;
    /// <summary>How far its back is in front of the board's middle.</summary>
    public float face;
}

/// <summary>
/// Puts books on boards as people leave them: rows with gaps, a book that leans on its neighbour, sets of volumes, piles, rolled
/// sheets. The same seed gives the same shelf on every machine. No Unity objects: it can run anywhere.
/// </summary>
public static class BookShelfLayout
{
    /// <summary>No shelf holds more (one number names a book in a message).</summary>
    public const int Most = 400;

    public static List<ShelvedBook> Fill(IReadOnlyList<BookBoard> boards, BookCollectionSO collection, BookSubject about, float fill, float piles, float scrolls, uint seed)
    {
        var all = new List<ShelvedBook>();
        if (boards == null || collection == null) return all;
        var used = new BookCollectionSO.Shelf();
        for (int b = 0; b < boards.Count; b++)
        {
            BookBoard board = boards[b];
            if (board == null || board.width < 0.06f || board.height < 0.08f) continue;
            new Filler(all, collection, about, used, new BookDice(seed, (uint)b + 11), board, b, Mathf.Clamp(fill, 0f, 1f)).Run(piles, scrolls);
        }
        return all;
    }

    /// <summary>One open book on the first board (a lectern, a book somebody left on a table).</summary>
    public static List<ShelvedBook> OneOpen(IReadOnlyList<BookBoard> boards, BookCollectionSO collection, BookSubject about, uint seed)
    {
        var one = new List<ShelvedBook>();
        if (boards == null || boards.Count == 0 || boards[0] == null || collection == null) return one;
        BookBoard b = boards[0];
        BookCollectionSO.Choice c = collection.Choose(new BookDice(seed, 7), about, new BookCollectionSO.Shelf());
        if (c.IsNone) return one;
        float k = Mathf.Min(1.25f, Mathf.Min(b.width / (c.look.depth * 2f), b.depth / c.look.height));
        c.look.depth *= k;
        c.look.height *= k;
        one.Add(new ShelvedBook { book = c, front = new Rect(-c.look.depth, 0f, c.look.depth * 2f, 0.06f), face = c.look.height * 0.5f });
        return one;
    }

    private sealed class Filler
    {
        private const float Side = 0.01f, Between = 0.0008f;
        private readonly List<ShelvedBook> into;
        private readonly BookCollectionSO collection;
        private readonly BookSubject about;
        private readonly BookCollectionSO.Shelf used;
        private readonly BookDice dice;
        private readonly BookBoard board;
        private readonly int index;
        private readonly float fill, end;
        private float x;

        public Filler(List<ShelvedBook> into, BookCollectionSO collection, BookSubject about, BookCollectionSO.Shelf used, BookDice dice, BookBoard board, int index, float fill)
        {
            this.into = into;
            this.collection = collection;
            this.about = about;
            this.used = used;
            this.dice = dice;
            this.board = board;
            this.index = index;
            this.fill = fill;
            end = board.width - Side;
            x = Side;
        }

        public void Run(float piles, float scrolls)
        {
            if (fill < 0.02f) return;
            // A shelf that is not full begins somewhere, not always at the same end.
            if (fill < 0.9f && dice.Chance(0.4f)) x += dice.Between(0f, (1f - fill) * board.width * 0.5f);
            int guard = 0;
            while (x < end - 0.02f && into.Count < Most && guard++ < 60)
            {
                float from = x, kind = dice.Value();
                int before = into.Count;
                bool room = end - x > 0.3f;
                if (kind < scrolls && end - x > 0.07f) Scrolls();
                else if (kind < scrolls + piles && room) Pile();
                else Row();
                if (into.Count == before)
                {
                    if (end - x < 0.1f) break;
                    x += 0.05f;
                    continue;
                }
                float empty = (x - from) * (1f - fill) / Mathf.Max(0.15f, fill);
                x += empty * dice.Between(0.3f, 1.7f) + (dice.Chance(0.3f) ? dice.Between(0.005f, 0.03f) : 0f);
            }
        }

        private bool Fit(ref BookCollectionSO.Choice c)
        {
            if (c.IsNone) return false;
            float high = board.height - 0.015f, deep = board.depth - 0.012f;
            if (c.look.look == BookLook.Scroll)
            {
                c.look.height = Mathf.Min(c.look.height, board.depth + 0.03f);
                return true;
            }
            float k = Mathf.Min(1f, Mathf.Min(high / c.look.height, deep / c.look.depth));
            if (k < 0.55f) return false;
            c.look.height *= k;
            c.look.depth *= k;
            return true;
        }

        private float Setback => dice.Between(0.008f, 0.024f);

        private void Add(in BookCollectionSO.Choice c, Vector3 foot, Vector3 euler, Rect front)
        {
            float deep = c.look.look == BookLook.Scroll ? c.look.height : c.look.depth;
            into.Add(new ShelvedBook { book = c, board = index, foot = foot, euler = euler, front = front, face = foot.z + deep * 0.5f });
        }

        // ---------------------------------------------------------------- books side by side
        private void Row()
        {
            int count = dice.Between(4, 13);
            float left = -board.width * 0.5f;
            var last = default(BookCollectionSO.Choice);
            float setback = Setback;
            for (int i = 0; i < count && into.Count < Most; i++)
            {
                BookCollectionSO.Choice c = collection.Choose(dice, about, used);
                if (!Fit(ref c)) continue;
                // Volumes of one work stand together.
                if (c.id != null && WrittenBooks.TryParse(c.id, out string kind, out uint number) && WrittenBooks.Kind(kind) is BookRecipe r && r.IsSeries && dice.Chance(0.4f))
                {
                    if (!Volumes(c, kind, number, r.Volumes)) return;
                    last = default;
                    continue;
                }
                if (x + c.look.thickness > end) return;
                Stand(c, left, setback + dice.Between(0f, 0.007f));
                last = c;
            }
            // The last one leans on the others.
            if (last.IsNone || !dice.Chance(0.45f) || into.Count == 0) return;
            BookModel.Volume v = last.look;
            float angle = dice.Between(5f, 15f), rad = angle * Mathf.Deg2Rad, start = x - v.thickness - Between;
            float foot = start + v.height * Mathf.Sin(rad), wide = v.thickness * Mathf.Cos(rad);
            if (foot + wide > end || into[into.Count - 1].euler != Vector3.zero) return;
            ShelvedBook b = into[into.Count - 1];
            b.foot = new Vector3(left + foot + wide * 0.5f, v.thickness * 0.5f * Mathf.Sin(rad), b.foot.z);
            b.euler = new Vector3(0f, 0f, angle);
            b.front = new Rect(left + start, 0f, foot + wide - start, v.height * Mathf.Cos(rad) + v.thickness * Mathf.Sin(rad));
            into[into.Count - 1] = b;
            x = foot + wide + 0.004f;
        }

        private void Stand(in BookCollectionSO.Choice c, float left, float setback)
        {
            float t = c.look.thickness, z = board.depth * 0.5f - setback - c.look.depth * 0.5f;
            Add(c, new Vector3(left + x + t * 0.5f, 0f, z), Vector3.zero, new Rect(left + x, 0f, t, c.look.height));
            x += t + Between;
        }

        /// <summary>A set: one after the other, in one colour and one size.</summary>
        private bool Volumes(in BookCollectionSO.Choice first, string kind, uint number, int most)
        {
            int count = dice.Between(2, Mathf.Clamp(most, 2, 6)), at = dice.Between(0, most - count);
            uint work = number - (number % (uint)BookRecipe.MostVolumes);
            float left = -board.width * 0.5f, setback = Setback;
            for (int i = 0; i < count; i++)
            {
                if (x + first.look.thickness > end) return false;
                BookCollectionSO.Choice c = first;
                c.id = WrittenBooks.IdOf(kind, work + (uint)(at + i));
                c.look.thickness *= dice.Between(0.9f, 1.1f);
                Stand(c, left, setback);
            }
            return true;
        }

        // ---------------------------------------------------------------- books on top of each other
        private void Pile()
        {
            int count = dice.Between(2, 6);
            var pile = new List<BookCollectionSO.Choice>();
            for (int i = 0; i < count; i++)
            {
                BookCollectionSO.Choice c = collection.Choose(dice, about, used);
                if (Fit(ref c) && c.look.height < end - x) pile.Add(c);
            }
            if (pile.Count == 0) return;
            pile.Sort((a, b) => (b.look.height * b.look.depth).CompareTo(a.look.height * a.look.depth));
            float left = -board.width * 0.5f, y = 0f, widest = pile[0].look.height;
            foreach (BookCollectionSO.Choice c in pile) widest = Mathf.Max(widest, c.look.height);
            foreach (BookCollectionSO.Choice c in pile)
            {
                float t = c.look.thickness, h = c.look.height;
                if (y + t > board.height - 0.02f || into.Count >= Most) break;
                float at = left + x + (widest - h) * dice.Between(0.2f, 0.8f), z = board.depth * 0.5f - Setback - c.look.depth * 0.5f;
                // Turned by 90 degrees its height runs along the board.
                Add(c, new Vector3(at + h, y + t * 0.5f, z), new Vector3(0f, 0f, 90f), new Rect(at, y, h, t));
                y += t + 0.0004f;
            }
            x += widest + 0.012f;
        }

        // ---------------------------------------------------------------- rolled sheets
        private void Scrolls()
        {
            const float r = 0.028f;
            int across = Mathf.Clamp(Mathf.FloorToInt((end - x) / (r * 2f)), 1, dice.Between(2, 5)), rows = dice.Between(1, 3);
            float left = -board.width * 0.5f, start = x + r;
            for (int row = 0; row < rows; row++)
                for (int i = 0; i < across - row && into.Count < Most; i++)
                {
                    BookCollectionSO.Choice c = collection.Choose(dice, about, used, true);
                    if (!Fit(ref c)) return;
                    c.look.thickness = r * 1.96f;
                    float cx = start + (i * 2 + row) * r, y = row * r * 1.74f;
                    if (cx + r > end || y + r * 2f > board.height) break;
                    float z = board.depth * 0.5f - Setback * 2f - c.look.height * 0.5f + dice.Between(-0.012f, 0.012f);
                    Add(c, new Vector3(left + cx, y, z), Vector3.zero, new Rect(left + cx - r, y, r * 2f, r * 2f));
                    if (row == 0) x = Mathf.Max(x, cx + r + 0.004f);
                }
        }
    }
}
