using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>What kinds of items a container takes (a quiver takes ammunition, a purse coins and gems...). Serialized as numbers: add at the END.</summary>
[Flags]
public enum ContainerKinds
{
    None = 0,
    Weapons = 1,
    Armour = 2,
    Ammunition = 4,
    Food = 8,
    Potions = 16,
    Materials = 32,
    Tools = 64,
    Other = 128,
    Everything = Weapons | Armour | Ammunition | Food | Potions | Materials | Tools | Other,
}

/// <summary>One stack inside a container: the item, how many, and what each unit had (its uses left, or the value a harvested piece or a brewed potion keeps).</summary>
public sealed class ContainerEntry
{
    /// <summary>The item's id (the Item Database's, or a runtime item's).</summary>
    public string ItemId = "";
    public int Count;
    /// <summary>The units' values in the order the inventory hands them out and takes them back (see TradeExchange.UnitDurabilities): may be shorter than <see cref="Count"/> (units with no value of their own).</summary>
    public List<int> Values = new List<int>();
    /// <summary>Weight of one unit in milligrams, as the server knew it when the stack went in (so every machine shows the same total without knowing every item).</summary>
    public long UnitMg;
    /// <summary>Value of one unit in thousandths, as the server knew it.</summary>
    public long UnitPriceMilli;

    public ContainerEntry Copy() => new ContainerEntry { ItemId = ItemId, Count = Count, Values = new List<int>(Values), UnitMg = UnitMg, UnitPriceMilli = UnitPriceMilli };
}

/// <summary>The rules of one kind of container (from its item): room, load, the size and kind of what fits, and whether it takes other containers.</summary>
public sealed class ContainerRules
{
    /// <summary>Stacks it holds (1 - <see cref="ContainerLimits.MaxEntries"/>).</summary>
    public int Slots = 8;
    /// <summary>Most weight of contents in milligrams (0 = no limit beyond its room).</summary>
    public long MaxLoadMg;
    /// <summary>Most items it holds in all, every unit counted (0 = only its room limits it): a quiver that takes a sheaf of 24 arrows.</summary>
    public int MaxUnits;
    /// <summary>Largest item it takes, in grid cells (0 = any size): a pouch takes 1x1 things, a quiver 1x3 arrows.</summary>
    public int MaxItemWidth, MaxItemHeight;
    /// <summary>The kinds of items it takes.</summary>
    public ContainerKinds Kinds = ContainerKinds.Everything;
    /// <summary>
    /// How many container levels it may be with what is packed in it: 1 = it takes no containers, 2 = it takes empty or flat ones
    /// (a pouch in a backpack), 3 = those may hold one more level. Never above <see cref="ContainerLimits.MaxLevels"/>.
    /// </summary>
    public int MaxLevels = 2;
}

/// <summary>What the rules need to know about an item offered to a container.</summary>
public struct ContainerItemFacts
{
    public string ItemId;
    public int Count;
    public long UnitMg;
    public long UnitPriceMilli;
    public int GridWidth, GridHeight;
    public ContainerKinds Kind;
    /// <summary>How many fit in one stack (1 = not stackable).</summary>
    public int StackMax;
    /// <summary>Each unit keeps a value of its own (MaxDurability 1 or less: a harvested piece, a brewed potion): stacks merge with their values side by side.</summary>
    public bool PerUnitValues;
    /// <summary>0 for an item that is not a container; 1 for an empty or flat container; 1 + the deepest container level inside it otherwise.</summary>
    public int Levels;
}

/// <summary>Bounds every container respects, on the server and when a definition is read.</summary>
public static class ContainerLimits
{
    public const int MaxEntries = 64;
    public const int MaxLevels = 3;
    public const int MaxCount = 1_000_000;
    public const int MaxValuesPerEntry = 4096;
    public const int MaxTotalValues = 8192;
    public const int MaxIdLength = 64;
    public const int MaxEncodedChars = 64 * 1024;
    /// <summary>A container's own runtime id: this prefix and 32 hex digits of the SHA-256 of its definition.</summary>
    public const string IdPrefix = "box:";
}

/// <summary>Ages the values of what is packed (the harvesting rules for meat, organs, blood...). Supplied by the game; the core only keeps the clock.</summary>
public interface IContainerAger
{
    /// <summary>Do the units of this item spoil with time?</summary>
    bool Spoils(string itemId);

    /// <summary>Ages <paramref name="count"/> units' <paramref name="values"/> (in place; padded when shorter) by <paramref name="seconds"/> real seconds. True when a value changed.</summary>
    bool Age(string itemId, List<int> values, int count, double seconds);
}

/// <summary>
/// What a container holds: the empty container's item, the stacks in it and, when something in it spoils, the time it was last aged.
/// A container with contents is its own runtime item whose id is the hash of this definition (<see cref="Id"/>): the same contents
/// are the same item on every machine, and nothing can change what a container holds without changing its id - so contents travel
/// with the container through bags, chests, trades, the ground and saves exactly as any item does. Pure C#: no Unity.
/// </summary>
public sealed class ContainerContents
{
    public const string Header = "SMBOX 1";

    /// <summary>The empty container's item id.</summary>
    public string BaseId = "";
    /// <summary>Unix seconds the spoiling contents were last aged (0 = nothing in it spoils).</summary>
    public long AgedAt;
    public readonly List<ContainerEntry> Entries = new List<ContainerEntry>();

    public bool IsEmpty => Entries.Count == 0;

    public long ContentsMg
    {
        get
        {
            long mg = 0;
            foreach (ContainerEntry e in Entries) mg = SatAdd(mg, SatMul(e.UnitMg, e.Count));
            return mg;
        }
    }

    public long ContentsPriceMilli
    {
        get
        {
            long p = 0;
            foreach (ContainerEntry e in Entries) p = SatAdd(p, SatMul(e.UnitPriceMilli, e.Count));
            return p;
        }
    }

    public int UnitCount
    {
        get
        {
            long n = 0;
            foreach (ContainerEntry e in Entries) n += e.Count;
            return (int)Math.Min(int.MaxValue, n);
        }
    }

    public ContainerContents Copy()
    {
        var c = new ContainerContents { BaseId = BaseId, AgedAt = AgedAt };
        foreach (ContainerEntry e in Entries) c.Entries.Add(e.Copy());
        return c;
    }

    // ------------------------------------------------------------------ the definition text
    /// <summary>
    /// The canonical text of the contents: one spelling for one content (integers only - milligrams and thousandths - so no machine
    /// formats it differently), hashed for the id.
    /// </summary>
    public string Encode()
    {
        var sb = new StringBuilder(64 + Entries.Count * 48);
        sb.Append(Header).Append('\n');
        sb.Append("base ").Append(Escape(BaseId)).Append('\n');
        sb.Append("aged ").Append(AgedAt.ToString(CultureInfo.InvariantCulture));
        foreach (ContainerEntry e in Entries)
        {
            sb.Append('\n').Append("e ").Append(Escape(e.ItemId)).Append(' ').Append(e.Count.ToString(CultureInfo.InvariantCulture))
              .Append(' ').Append(e.UnitMg.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(e.UnitPriceMilli.ToString(CultureInfo.InvariantCulture)).Append(' ');
            if (e.Values.Count == 0)
                sb.Append('-');
            else
                for (int i = 0; i < e.Values.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(e.Values[i].ToString(CultureInfo.InvariantCulture));
                }
        }
        return sb.ToString();
    }

    /// <summary>The runtime id of a container holding these contents ("box:" and 32 hex digits). Empty contents have none: the empty container is its own item.</summary>
    public string Id() => IdOf(Encode());

    /// <summary>The id of the definition text <paramref name="text"/>.</summary>
    public static string IdOf(string text)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
            var sb = new StringBuilder(ContainerLimits.IdPrefix.Length + 32);
            sb.Append(ContainerLimits.IdPrefix);
            for (int i = 0; i < 16; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    /// <summary>Is <paramref name="id"/> spelled as a container's runtime id?</summary>
    public static bool IsContainerId(string id)
    {
        if (id == null || id.Length != ContainerLimits.IdPrefix.Length + 32 || !id.StartsWith(ContainerLimits.IdPrefix, StringComparison.Ordinal))
            return false;
        for (int i = ContainerLimits.IdPrefix.Length; i < id.Length; i++)
        {
            char c = id[i];
            if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f'))
                return false;
        }
        return true;
    }

    /// <summary>
    /// Reads a definition: strict (every bound of <see cref="ContainerLimits"/>, no empty or unknown parts) and canonical (the text must be exactly what
    /// <see cref="Encode"/> writes for what it says), so one content has one id. False with the reason otherwise.
    /// </summary>
    public static bool TryDecode(string text, out ContainerContents contents, out string problem)
    {
        contents = null;
        problem = null;
        if (string.IsNullOrEmpty(text) || text.Length > ContainerLimits.MaxEncodedChars)
            return Fail("missing or too long", out problem);
        string[] lines = text.Split('\n');
        if (lines.Length < 3 || lines[0] != Header)
            return Fail("not a container definition", out problem);
        if (lines.Length - 3 > ContainerLimits.MaxEntries)
            return Fail("too many stacks", out problem);
        var c = new ContainerContents();
        if (!lines[1].StartsWith("base ", StringComparison.Ordinal) || !TryUnescape(lines[1].Substring(5), out c.BaseId) || !IsGoodId(c.BaseId))
            return Fail("bad base item", out problem);
        if (IsContainerId(c.BaseId))
            return Fail("a container's base must be an empty container", out problem);
        if (!lines[2].StartsWith("aged ", StringComparison.Ordinal) || !long.TryParse(lines[2].Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out c.AgedAt))
            return Fail("bad aging time", out problem);
        long totalValues = 0;
        for (int i = 3; i < lines.Length; i++)
        {
            string[] f = lines[i].Split(' ');
            if (f.Length != 6 || f[0] != "e")
                return Fail("bad stack line", out problem);
            var e = new ContainerEntry();
            if (!TryUnescape(f[1], out e.ItemId) || !IsGoodId(e.ItemId))
                return Fail("bad item id", out problem);
            if (!int.TryParse(f[2], NumberStyles.None, CultureInfo.InvariantCulture, out e.Count) || e.Count < 1 || e.Count > ContainerLimits.MaxCount)
                return Fail("bad count", out problem);
            if (!long.TryParse(f[3], NumberStyles.None, CultureInfo.InvariantCulture, out e.UnitMg) || !long.TryParse(f[4], NumberStyles.None, CultureInfo.InvariantCulture, out e.UnitPriceMilli))
                return Fail("bad weight or value", out problem);
            if (f[5] != "-")
            {
                string[] v = f[5].Split(',');
                if (v.Length > ContainerLimits.MaxValuesPerEntry)
                    return Fail("too many values", out problem);
                foreach (string s in v)
                {
                    if (!int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
                        return Fail("bad value", out problem);
                    e.Values.Add(value);
                }
                totalValues += v.Length;
                if (totalValues > ContainerLimits.MaxTotalValues)
                    return Fail("too many values", out problem);
            }
            c.Entries.Add(e);
        }
        if (c.Entries.Count == 0)
            return Fail("an empty container has no definition", out problem);
        if (c.Encode() != text)
            return Fail("not in its canonical form", out problem);
        contents = c;
        return true;
    }

    private static bool Fail(string why, out string problem)
    {
        problem = why;
        return false;
    }

    private static bool IsGoodId(string id) => !string.IsNullOrEmpty(id) && id.Length <= ContainerLimits.MaxIdLength;

    private static bool Plain(char c) => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == ':' || c == '/' || c == '~' || c == '.' || c == '_' || c == '-';

    /// <summary>An id in the text: letters, digits and :/~._- as they are, every other byte of its UTF-8 as %XX (upper case).</summary>
    public static string Escape(string id)
    {
        id ??= "";
        bool plain = true;
        foreach (char c in id)
            if (!Plain(c)) { plain = false; break; }
        if (plain)
            return id;
        var sb = new StringBuilder(id.Length * 2);
        foreach (byte b in Encoding.UTF8.GetBytes(id))
        {
            char c = (char)b;
            if (b < 0x80 && Plain(c)) sb.Append(c);
            else sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static bool TryUnescape(string s, out string id)
    {
        id = null;
        if (string.IsNullOrEmpty(s))
            return false;
        var bytes = new List<byte>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '%')
            {
                if (i + 2 >= s.Length || !IsUpperHex(s[i + 1]) || !IsUpperHex(s[i + 2]))
                    return false;
                bytes.Add(byte.Parse(s.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 2;
            }
            else if (Plain(c))
                bytes.Add((byte)c);
            else
                return false;
        }
        try
        {
            id = new UTF8Encoding(false, true).GetString(bytes.ToArray());
        }
        catch (ArgumentException)
        {
            return false;
        }
        return Escape(id) == s; // one spelling only
    }

    private static bool IsUpperHex(char c) => c >= '0' && c <= '9' || c >= 'A' && c <= 'F';

    internal static long SatAdd(long a, long b) => b > 0 && a > long.MaxValue - b ? long.MaxValue : a + b;
    internal static long SatMul(long a, int n) => n <= 0 || a <= 0 ? 0 : a > long.MaxValue / n ? long.MaxValue : a * n;
}

/// <summary>The result of packing or unpacking: the new contents, or why not.</summary>
public sealed class ContainerChange
{
    public bool Ok;
    public string Reason = "";
    public ContainerContents Contents;
    /// <summary>Take: the stack taken out.</summary>
    public ContainerEntry Taken;
    /// <summary>Put: how many units went in.</summary>
    public int Placed;

    public static ContainerChange Refused(string reason) => new ContainerChange { Ok = false, Reason = reason ?? "" };
}

/// <summary>Packing and unpacking by the rules (pure: the inventory and the network apply the result).</summary>
public static class ContainerPacking
{
    /// <summary>Why <paramref name="item"/> cannot go in a container with <paramref name="rules"/> at all (its kind, size or packing depth), or null.</summary>
    public static string WhyNotAccepted(ContainerRules rules, ContainerItemFacts item, string containerName = "it")
    {
        if (rules == null)
            return "This is not a container.";
        if (item.Count < 1 || string.IsNullOrEmpty(item.ItemId) || item.ItemId.Length > ContainerLimits.MaxIdLength)
            return "Nothing to put in.";
        ContainerKinds kinds = rules.Kinds;
        if (kinds != ContainerKinds.Everything && (kinds & item.Kind) == 0)
            return $"That does not go in {containerName}.";
        if (rules.MaxItemWidth > 0 && rules.MaxItemHeight > 0)
        {
            int w = Math.Max(1, item.GridWidth), h = Math.Max(1, item.GridHeight);
            bool fits = w <= rules.MaxItemWidth && h <= rules.MaxItemHeight || h <= rules.MaxItemWidth && w <= rules.MaxItemHeight;
            if (!fits)
                return $"That is too big for {containerName}.";
        }
        if (item.Levels > 0)
        {
            int most = Math.Min(Math.Max(1, rules.MaxLevels), ContainerLimits.MaxLevels);
            if (most <= 1)
                return $"{Capital(containerName)} does not take other containers.";
            if (item.Levels + 1 > most)
                return "Too many containers inside one another: take something out of it first.";
        }
        return null;
    }

    /// <summary>
    /// Packs <paramref name="item"/> (with its units' <paramref name="values"/>) into <paramref name="contents"/> (aged first, see <see cref="AgeTo"/>):
    /// into stacks of the same item while they have room (only stacks whose units' values can sit side by side), the rest as new stacks.
    /// All of it or nothing.
    /// </summary>
    public static ContainerChange Put(ContainerContents contents, ContainerRules rules, ContainerItemFacts item, IReadOnlyList<int> values, string containerName = "it")
    {
        if (contents == null)
            return ContainerChange.Refused("Nothing to put it in.");
        string why = WhyNotAccepted(rules, item, containerName);
        if (why != null)
            return ContainerChange.Refused(why);
        values ??= Array.Empty<int>();
        if (values.Count > ContainerLimits.MaxValuesPerEntry)
            return ContainerChange.Refused("That stack is too large to pack.");
        if (rules.MaxLoadMg > 0 && ContainerContents.SatAdd(contents.ContentsMg, ContainerContents.SatMul(item.UnitMg, item.Count)) > rules.MaxLoadMg)
            return ContainerChange.Refused($"That is too heavy for {containerName}.");
        if (rules.MaxUnits > 0 && (long)contents.UnitCount + item.Count > rules.MaxUnits)
            return ContainerChange.Refused($"There is no room left in {containerName}.");

        ContainerContents next = contents.Copy();
        int left = item.Count;
        var incoming = new List<int>(values);
        bool fullValues = incoming.Count == item.Count;
        int stackMax = Math.Max(1, item.StackMax);
        if (stackMax > 1)
        {
            foreach (ContainerEntry e in next.Entries)
            {
                if (left <= 0) break;
                if (e.ItemId != item.ItemId || e.Count >= stackMax)
                    continue;
                bool bothPlain = e.Values.Count == 0 && incoming.Count == 0;
                bool sideBySide = item.PerUnitValues && fullValues && e.Values.Count == e.Count;
                if (!bothPlain && !sideBySide)
                    continue;
                int n = Math.Min(left, stackMax - e.Count);
                if (sideBySide)
                {
                    e.Values.AddRange(incoming.GetRange(0, n));
                    incoming.RemoveRange(0, n);
                }
                e.Count += n;
                e.UnitMg = item.UnitMg;
                e.UnitPriceMilli = item.UnitPriceMilli;
                left -= n;
            }
        }
        while (left > 0)
        {
            int n = Math.Min(left, stackMax);
            var e = new ContainerEntry { ItemId = item.ItemId, Count = n, UnitMg = item.UnitMg, UnitPriceMilli = item.UnitPriceMilli };
            if (left == item.Count && n == item.Count)
            {
                // the whole stack in one: its values as they are (a tool's uses, sparse values)
                e.Values.AddRange(incoming);
                incoming.Clear();
            }
            else if (incoming.Count > 0)
            {
                int k = fullValues ? Math.Min(n, incoming.Count) : incoming.Count;
                e.Values.AddRange(incoming.GetRange(0, k));
                incoming.RemoveRange(0, k);
            }
            next.Entries.Add(e);
            left -= n;
        }
        int slots = Math.Max(1, Math.Min(rules.Slots, ContainerLimits.MaxEntries));
        if (next.Entries.Count > slots)
            return ContainerChange.Refused($"There is no room left in {containerName}.");
        long total = 0;
        foreach (ContainerEntry e in next.Entries) total += e.Values.Count;
        if (total > ContainerLimits.MaxTotalValues)
            return ContainerChange.Refused($"There is no room left in {containerName}.");
        return new ContainerChange { Ok = true, Contents = next, Placed = item.Count };
    }

    /// <summary>
    /// Packs as many units of <paramref name="item"/> as fit - the whole count when they all do; the room and the weight a container has left can
    /// take part of a stack, and the rest stays where it was. <paramref name="valuesFor"/> gives the values of the units that would go, for a count
    /// (read from the stack before any unit leaves it). <see cref="ContainerChange.Placed"/> says how many went.
    /// </summary>
    public static ContainerChange PutMost(ContainerContents contents, ContainerRules rules, ContainerItemFacts item, Func<int, IReadOnlyList<int>> valuesFor,
                                          string containerName = "it")
    {
        if (contents == null)
            return ContainerChange.Refused("Nothing to put it in.");
        string why = WhyNotAccepted(rules, item, containerName);
        if (why != null)
            return ContainerChange.Refused(why);
        ContainerChange PutCount(int n)
        {
            ContainerItemFacts part = item;
            part.Count = n;
            return Put(contents, rules, part, valuesFor?.Invoke(n), containerName);
        }
        ContainerChange all = PutCount(item.Count);
        if (all.Ok || item.Count <= 1)
            return all;
        // Fewer units never need more room, weight, count or values: the largest count that fits, by halving.
        int lo = 0, hi = item.Count - 1;
        ContainerChange best = null;
        while (lo < hi)
        {
            int mid = lo + (hi - lo + 1) / 2;
            ContainerChange c = PutCount(mid);
            if (c.Ok)
            {
                lo = mid;
                best = c;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return best ?? PutCount(1); // not even one: why one does not fit
    }

    /// <summary>Takes the whole stack at <paramref name="index"/> out (see <see cref="PutBack"/> for what found no room).</summary>
    public static ContainerChange Take(ContainerContents contents, int index)
    {
        if (contents == null || index < 0 || index >= contents.Entries.Count)
            return ContainerChange.Refused("That is no longer in it.");
        ContainerContents next = contents.Copy();
        ContainerEntry taken = next.Entries[index];
        next.Entries.RemoveAt(index);
        return new ContainerChange { Ok = true, Contents = next, Taken = taken };
    }

    /// <summary>
    /// After <see cref="Take"/>, <paramref name="left"/> units of the stack found no room outside: they go back where they were. The inventory hands
    /// values out from the END of a list, one to each unit it places while any are left (InventoryManager.AddItem), so the units that found no room
    /// keep the values at the start of the list.
    /// </summary>
    public static ContainerContents PutBack(ContainerContents afterTake, int index, ContainerEntry taken, int left)
    {
        if (afterTake == null || taken == null || left <= 0)
            return afterTake;
        ContainerContents next = afterTake.Copy();
        var back = new ContainerEntry { ItemId = taken.ItemId, Count = Math.Min(left, taken.Count), UnitMg = taken.UnitMg, UnitPriceMilli = taken.UnitPriceMilli };
        int placed = taken.Count - back.Count;
        int used = Math.Min(placed, taken.Values.Count);
        int keep = taken.Values.Count - used;
        if (keep > 0)
            back.Values.AddRange(taken.Values.GetRange(0, keep));
        next.Entries.Insert(Math.Max(0, Math.Min(index, next.Entries.Count)), back);
        return next;
    }

    /// <summary>
    /// Brings the spoiling contents up to <paramref name="nowUnix"/>: ages each spoiling stack by the time since it was last aged and moves the clock on.
    /// The clock starts when the first spoiling thing goes in and stops (0) when none is left, so nothing ever stops spoiling by being packed, and nothing
    /// ages twice. Returns the aged copy (the same contents when nothing in it spoils).
    /// </summary>
    public static ContainerContents AgeTo(ContainerContents contents, long nowUnix, IContainerAger ager)
    {
        if (contents == null)
            return null;
        ContainerContents next = contents.Copy();
        bool anySpoils = false;
        if (ager != null)
            foreach (ContainerEntry e in next.Entries)
                if (ager.Spoils(e.ItemId)) { anySpoils = true; break; }
        if (!anySpoils)
        {
            next.AgedAt = 0;
            return next;
        }
        if (next.AgedAt > 0 && nowUnix > next.AgedAt)
        {
            double seconds = nowUnix - next.AgedAt;
            foreach (ContainerEntry e in next.Entries)
                if (ager.Spoils(e.ItemId))
                {
                    ager.Age(e.ItemId, e.Values, e.Count, seconds);
                    if (e.Values.Count > ContainerLimits.MaxValuesPerEntry)
                        e.Values.RemoveRange(ContainerLimits.MaxValuesPerEntry, e.Values.Count - ContainerLimits.MaxValuesPerEntry);
                }
        }
        if (next.AgedAt <= 0 || nowUnix > next.AgedAt)
            next.AgedAt = Math.Max(1, nowUnix);
        return next;
    }

    /// <summary>The deepest container level of <paramref name="contents"/> (1 = it holds no container), given each packed item's own level.</summary>
    public static int Levels(ContainerContents contents, Func<string, int> levelOf)
    {
        if (contents == null)
            return 1;
        int deepest = 0;
        foreach (ContainerEntry e in contents.Entries)
            deepest = Math.Max(deepest, Math.Max(0, levelOf != null ? levelOf(e.ItemId) : 0));
        return 1 + deepest;
    }

    private static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
}
