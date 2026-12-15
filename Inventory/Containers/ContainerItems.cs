using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// The packed containers: a bag with something in it is a runtime item named "box:" and the hash of its contents
/// (<see cref="ContainerContents"/>), made here from the empty container's asset. The same contents are the same item on every
/// machine, and nothing can change what a bag holds without changing its id, so a packed bag goes wherever items go.
/// <list type="bullet">
/// <item>The network: a client that meets a container id it does not know asks the server for its definition (the text whose
/// hash the id is) and checks it against the id before using it.</item>
/// <item>Saves: a character's inventory carries the definitions of the containers in it and of everything they hold
/// (<see cref="ItemDatabase.RuntimeClosure"/>); the world's file keeps those of the containers its other parts name (the
/// housing chests), written in the last phase of each commit (<see cref="WorldStore.Sealing"/>).</item>
/// <item>Memory: a packed container is kept while something holds it (a slot, a chest, a bag it is packed in) and for a while
/// after it was last used; a server that has made many sweeps the ones nothing holds any more
/// (<see cref="SweepAfter"/>).</item>
/// </list>
/// </summary>
public static class ContainerItems
{
    /// <summary>The world file's part that keeps the definitions of the containers the other parts name.</summary>
    public const string WorldSection = "containers";

    /// <summary>
    /// A server sweeps the packed containers nothing holds any more after making this many (every change to a bag makes one;
    /// Unity's Resources.UnloadUnusedAssets, a short pause). 0 = never.
    /// </summary>
    public static int SweepAfter = 4096;
    /// <summary>Fewest real seconds between two sweeps.</summary>
    public static float SweepMinSeconds = 600f;

    private const int RecentCount = 1024;

    private static readonly Dictionary<string, WeakReference<ContainerSO>> cache = new Dictionary<string, WeakReference<ContainerSO>>(StringComparer.Ordinal);
    private static readonly ContainerSO[] recent = new ContainerSO[RecentCount];
    private static int recentNext;
    private static readonly Dictionary<string, string> worldTexts = new Dictionary<string, string>(StringComparer.Ordinal);
    private static string worldLoadedFor;
    private static readonly Dictionary<string, KeyValuePair<string, List<string>>> scanned = new Dictionary<string, KeyValuePair<string, List<string>>>(StringComparer.Ordinal);
    private static int madeSinceSweep;
    private static float lastSweep = -1f;
    private static int building;
    private static bool warnedBadDefinition;
    private static readonly PlayAger ager = new PlayAger();
    private static readonly Source source = new Source();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cache.Clear();
        Array.Clear(recent, 0, recent.Length);
        recentNext = 0;
        worldTexts.Clear();
        worldLoadedFor = null;
        scanned.Clear();
        madeSinceSweep = 0;
        lastSweep = -1f;
        building = 0;
        warnedBadDefinition = false;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register()
    {
        ItemDatabase.AddSource(source);
        WorldStore.Sealing -= Seal;
        WorldStore.Sealing += Seal;
        WorldStore.WorldChanged -= ForgetWorld;
        WorldStore.WorldChanged += ForgetWorld;
    }

    /// <summary>The source the Item Database asks about "box:" ids (registered before the first scene loads; tests register it themselves).</summary>
    public static IRuntimeItemSource ItemSource => source;

    /// <summary>The rules that age what spoils while it is packed (the items' own, see <see cref="IItemPlayAging"/>).</summary>
    public static IContainerAger Ager => ager;

    private static bool ClientOfSession => GameNet.NetAuthority.IsNetworked && !GameNet.NetAuthority.IsServer;

    /// <summary>Seconds since 1970 (UTC): the clock of packed things that spoil.</summary>
    public static long NowUnix() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>
    /// Forgets every packed container made so far (made again from their definitions when asked); outside Play Mode they are
    /// destroyed. For tests and tools.
    /// </summary>
    public static void ClearCaches()
    {
        if (!Application.isPlaying)
            foreach (WeakReference<ContainerSO> w in cache.Values)
                if (w.TryGetTarget(out ContainerSO c) && c != null)
                    UnityEngine.Object.DestroyImmediate(c);
        ResetStatics();
    }

    // ------------------------------------------------------------------ numbers
    /// <summary>A weight (or any amount in the items' units) in millionths, the whole numbers a definition keeps.</summary>
    public static long ToMicro(float amount)
    {
        if (!(amount > 0f) || float.IsInfinity(amount))
            return 0;
        double v = Math.Round(amount * 1_000_000.0);
        return v >= long.MaxValue / 4 ? long.MaxValue / 4 : (long)v;
    }

    private static long ToMilli(float amount)
    {
        if (!(amount > 0f) || float.IsInfinity(amount))
            return 0;
        double v = Math.Round(amount * 1000.0);
        return v >= long.MaxValue / 4 ? long.MaxValue / 4 : (long)v;
    }

    // ------------------------------------------------------------------ what an item is to a container
    /// <summary>The kind of an item for the containers' <see cref="ContainerSO.Holds"/> (a weapon that is a tool is both).</summary>
    public static ContainerKinds KindOf(ItemSO item)
    {
        switch (item)
        {
            case null:
                return ContainerKinds.None;
            case ContainerSO _:
                return ContainerKinds.Other;
            case AmmoSO _:
                return ContainerKinds.Ammunition;
            case WeaponSO w:
                return w.ToolType != ToolType.None ? ContainerKinds.Weapons | ContainerKinds.Tools : ContainerKinds.Weapons;
            case EquippableSO _:
                return ContainerKinds.Armour;
            case MaterialSO _:
                return ContainerKinds.Materials;
            case HarvestToolSO _:
            case FarmToolSO _:
            case AnimalToolSO _:
            case SoilInstrumentSO _:
            case WaterContainerSO _:
                return ContainerKinds.Tools;
        }
        switch (item.ItemType)
        {
            case ItemType.Potion: return ContainerKinds.Potions;
            case ItemType.Food: return ContainerKinds.Food;
            case ItemType.Material: return ContainerKinds.Materials;
            case ItemType.Ammo: return ContainerKinds.Ammunition;
            case ItemType.Weapon: return ContainerKinds.Weapons;
            default: return ContainerKinds.Other;
        }
    }

    /// <summary>"ammunition, food" for the tooltip.</summary>
    public static string KindsText(ContainerKinds kinds)
    {
        if (kinds == ContainerKinds.Everything)
            return "anything";
        var sb = new StringBuilder();
        foreach (ContainerKinds k in new[] { ContainerKinds.Weapons, ContainerKinds.Armour, ContainerKinds.Ammunition, ContainerKinds.Food,
                                             ContainerKinds.Potions, ContainerKinds.Materials, ContainerKinds.Tools, ContainerKinds.Other })
        {
            if ((kinds & k) == 0)
                continue;
            if (sb.Length > 0) sb.Append(", ");
            sb.Append(k == ContainerKinds.Armour ? "armour and jewellery" : k.ToString().ToLowerInvariant());
        }
        return sb.Length > 0 ? sb.ToString() : "nothing";
    }

    /// <summary>The name of a packed item for lists ("(unknown item)" while a client waits for its definition).</summary>
    public static string NameOf(string itemId)
    {
        ItemSO item = ItemDatabase.Item(itemId);
        return item != null ? item.Name : "(unknown item)";
    }

    /// <summary>0 for an item that is no container, else its container levels (<see cref="ContainerSO.Levels"/>).</summary>
    public static int LevelsOf(ItemSO item) => item is ContainerSO c ? c.Levels : 0;

    /// <summary>What the packing rules need to know about <paramref name="count"/> units of <paramref name="item"/>.</summary>
    public static ContainerItemFacts Facts(ItemSO item, int count)
    {
        if (item == null)
            return new ContainerItemFacts();
        Vector2Int size = item.GridSize;
        return new ContainerItemFacts
        {
            ItemId = ItemDatabase.Id(item),
            Count = count,
            UnitMg = ToMicro(item.Weight),
            UnitPriceMilli = ToMilli(item.Price),
            GridWidth = size.x,
            GridHeight = size.y,
            Kind = KindOf(item),
            StackMax = Mathf.Max(1, item.StackMax),
            PerUnitValues = item.MaxDurability <= 1,
            Levels = LevelsOf(item),
        };
    }

    // ------------------------------------------------------------------ packed containers
    /// <summary>
    /// The container <paramref name="empty"/> holding <paramref name="contents"/>: the empty asset itself for no contents, else the
    /// packed container of that content (made once, then found again). Null when <paramref name="empty"/> has no id.
    /// </summary>
    public static ContainerSO Make(ContainerSO empty, ContainerContents contents)
    {
        if (empty == null)
            return null;
        empty = empty.EmptyItem;
        if (contents == null || contents.IsEmpty)
            return empty;
        string baseId = ItemDatabase.Id(empty);
        if (string.IsNullOrEmpty(baseId) || ContainerContents.IsContainerId(baseId))
            return null;
        ContainerContents c = contents.Copy();
        c.BaseId = baseId;
        string id = c.Id();
        ContainerSO known = Cached(id);
        return known != null ? known : Create(empty, c, id);
    }

    /// <summary>The packed container of <paramref name="id"/> when this machine knows it (else null: a client asks the server).</summary>
    public static ContainerSO Find(string id)
    {
        if (!ContainerContents.IsContainerId(id))
            return null;
        ContainerSO known = Cached(id);
        if (known != null)
            return known;
        EnsureWorldTexts();
        return worldTexts.TryGetValue(id, out string text) ? FromDefinition(id, text) : null;
    }

    /// <summary>The definition of a packed container this machine knows (the text whose hash its id is), or null.</summary>
    public static string DefinitionOf(string id)
    {
        if (!ContainerContents.IsContainerId(id))
            return null;
        ContainerSO known = Cached(id);
        if (known != null && known.IsPacked)
            return known.Contents.Encode();
        EnsureWorldTexts();
        return worldTexts.TryGetValue(id, out string text) ? text : null;
    }

    /// <summary>
    /// The packed container a definition describes - only when the text is exactly the one whose hash <paramref name="id"/> is (a
    /// definition proves itself) and its empty container is known here. Null otherwise.
    /// </summary>
    public static ContainerSO FromDefinition(string id, string text)
    {
        if (!ContainerContents.IsContainerId(id) || string.IsNullOrEmpty(text) || text.Length > ContainerLimits.MaxEncodedChars)
            return null;
        ContainerSO known = Cached(id);
        if (known != null)
            return known;
        if (ContainerContents.IdOf(text) != id)
        {
            WarnBad(id, "its text is not the one its id names");
            return null;
        }
        if (!ContainerContents.TryDecode(text, out ContainerContents c, out string problem))
        {
            WarnBad(id, problem);
            return null;
        }
        if (!(ItemDatabase.Item(c.BaseId) is ContainerSO empty) || empty.IsPacked)
            return null; // its container is not known here (yet)
        return Create(empty, c, id);
    }

    private static void WarnBad(string id, string why)
    {
        if (warnedBadDefinition)
            return;
        warnedBadDefinition = true;
        Debug.LogWarning($"[Containers] The definition of '{id}' was refused ({why}). Further refusals are not logged.");
    }

    private static ContainerSO Cached(string id)
    {
        if (id != null && cache.TryGetValue(id, out WeakReference<ContainerSO> w))
        {
            if (w.TryGetTarget(out ContainerSO c) && c != null)
            {
                Touch(c);
                return c;
            }
            cache.Remove(id); // swept
        }
        return null;
    }

    private static void Touch(ContainerSO c)
    {
        recent[recentNext] = c;
        recentNext = (recentNext + 1) % RecentCount;
    }

    private static ContainerSO Create(ContainerSO empty, ContainerContents c, string id)
    {
        building++;
        try
        {
            List<ContainerSO> inside = null;
            int deepest = 0;
            foreach (ContainerEntry e in c.Entries)
            {
                int level;
                if (ContainerContents.IsContainerId(e.ItemId))
                {
                    // a packed container inside: its own level (known here), else counted as one that holds something
                    ContainerSO sub = building <= ContainerLimits.MaxLevels + 1 ? Find(e.ItemId) : null;
                    if (sub != null)
                    {
                        (inside ??= new List<ContainerSO>()).Add(sub);
                        level = sub.Levels;
                    }
                    else
                    {
                        level = 2;
                    }
                }
                else
                {
                    ItemDatabase db = ItemDatabase.Instance;
                    level = db != null && db.Find(e.ItemId) is ContainerSO ? 1 : 0;
                }
                deepest = Math.Max(deepest, level);
            }
            ContainerSO item = UnityEngine.Object.Instantiate(empty);
            // Never saved with a scene or an asset; unloaded when nothing holds it (see SweepAfter).
            item.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
            item.BecomePacked(empty, id, c, 1 + deepest, inside);
            cache[id] = new WeakReference<ContainerSO>(item);
            Touch(item);
            MaybeSweep();
            return item;
        }
        finally
        {
            building--;
        }
    }

    private static void MaybeSweep()
    {
        madeSinceSweep++;
        if (SweepAfter <= 0 || madeSinceSweep < SweepAfter || !Application.isPlaying || ClientOfSession)
            return;
        float now = Time.realtimeSinceStartup;
        if (lastSweep >= 0f && now - lastSweep < SweepMinSeconds)
            return;
        madeSinceSweep = 0;
        lastSweep = now;
        var dead = new List<string>();
        foreach (KeyValuePair<string, WeakReference<ContainerSO>> kv in cache)
            if (!kv.Value.TryGetTarget(out ContainerSO c) || c == null)
                dead.Add(kv.Key);
        foreach (string id in dead)
            cache.Remove(id);
        Resources.UnloadUnusedAssets();
    }

    // ------------------------------------------------------------------ aging
    /// <summary>What <paramref name="container"/> holds, aged up to now (a copy; null when it is empty).</summary>
    public static ContainerContents AgedNow(ContainerSO container) =>
        container != null && container.IsPacked ? ContainerPacking.AgeTo(container.Contents, NowUnix(), ager) : null;

    private sealed class PlayAger : IContainerAger
    {
        public bool Spoils(string itemId) => ItemDatabase.Item(itemId) is IItemPlayAging a && a.AgesInPlay;

        public bool Age(string itemId, List<int> values, int count, double seconds) =>
            ItemDatabase.Item(itemId) is IItemPlayAging a && a.AgeInPlay(values, count, seconds);
    }

    /// <summary>
    /// A saved character came back after <paramref name="awaySeconds"/>: what its container holds is aged as it would have been in
    /// play up to the moment it was saved, then as the rules age a character's things while away (<see cref="IItemTimeAging"/>),
    /// containers inside first. The id of the container brought up to now (the same when nothing in it spoils).
    /// </summary>
    public static string AfterAway(string id, double awaySeconds) => AfterAway(id, awaySeconds, 0);

    private static string AfterAway(string id, double awaySeconds, int depth)
    {
        ContainerSO c = Find(id);
        if (c == null || !c.IsPacked || awaySeconds <= 0.0 || depth > ContainerLimits.MaxLevels)
            return id;
        long now = NowUnix();
        long savedAt = now - (long)Math.Min(awaySeconds, now - 1);
        ContainerContents aged = ContainerPacking.AgeTo(c.Contents, savedAt, ager);
        bool changed = false;
        foreach (ContainerEntry e in aged.Entries)
        {
            if (ContainerContents.IsContainerId(e.ItemId))
            {
                string inner = AfterAway(e.ItemId, awaySeconds, depth + 1);
                if (inner != e.ItemId)
                {
                    e.ItemId = inner;
                    ContainerSO innerItem = Find(inner);
                    if (innerItem != null)
                        e.UnitMg = ToMicro(innerItem.Weight);
                    changed = true;
                }
                continue;
            }
            if (ItemDatabase.Item(e.ItemId) is IItemTimeAging t && ager.Spoils(e.ItemId) && t.AgeAway(e.Values, e.Count, awaySeconds))
            {
                if (e.Values.Count > ContainerLimits.MaxValuesPerEntry)
                    e.Values.RemoveRange(ContainerLimits.MaxValuesPerEntry, e.Values.Count - ContainerLimits.MaxValuesPerEntry);
                changed = true;
            }
        }
        if (aged.AgedAt > 0)
        {
            aged.AgedAt = now;
            changed = true;
        }
        if (!changed)
            return id;
        ContainerSO made = Make(c.EmptyItem, aged);
        return made != null && made.RuntimeId != null ? made.RuntimeId : id;
    }

    // ------------------------------------------------------------------ the world's file
    [Serializable]
    private class WorldPart
    {
        public int version = 1;
        public List<string> ids = new List<string>();
        public List<string> texts = new List<string>();
    }

    private static void ForgetWorld()
    {
        worldTexts.Clear();
        worldLoadedFor = null;
        scanned.Clear();
    }

    private static void EnsureWorldTexts()
    {
        if (!Application.isPlaying || ClientOfSession)
            return;
        string world = WorldStore.WorldId;
        if (worldLoadedFor == world || !WorldStore.IsOpen)
            return;
        worldLoadedFor = world;
        worldTexts.Clear();
        string json = WorldStore.Get(WorldSection);
        if (string.IsNullOrEmpty(json))
            return;
        WorldPart part;
        try
        {
            part = JsonUtility.FromJson<WorldPart>(json);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Containers] The world's part '{WorldSection}' could not be read ({e.Message}): the packed containers in chests are unknown until it is.");
            return;
        }
        if (part?.ids == null || part.texts == null)
            return;
        for (int i = 0; i < part.ids.Count && i < part.texts.Count; i++)
        {
            string id = part.ids[i], text = part.texts[i];
            if (ContainerContents.IsContainerId(id) && !string.IsNullOrEmpty(text) && text.Length <= ContainerLimits.MaxEncodedChars && ContainerContents.IdOf(text) == id)
                worldTexts[id] = text;
        }
    }

    /// <summary>
    /// The last phase of a world commit: the definitions of the packed containers the world's other parts name (a chest holding a
    /// packed bag) and of everything those hold, so they are known again after a restart.
    /// </summary>
    private static void Seal()
    {
        if (ClientOfSession)
            return;
        EnsureWorldTexts();
        var named = new HashSet<string>(StringComparer.Ordinal);
        foreach (string section in WorldStore.SectionNames())
        {
            if (section == WorldSection)
                continue;
            string json = WorldStore.Get(section);
            if (string.IsNullOrEmpty(json))
                continue;
            // a part that did not change since the last commit is not read again
            if (!scanned.TryGetValue(section, out KeyValuePair<string, List<string>> was) || !ReferenceEquals(was.Key, json))
            {
                var ids = new List<string>();
                ScanIds(json, ids);
                was = new KeyValuePair<string, List<string>>(json, ids);
                scanned[section] = was;
            }
            foreach (string id in was.Value)
                named.Add(id);
        }
        var part = new WorldPart();
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string id in ItemDatabase.RuntimeClosure(named))
        {
            if (!ContainerContents.IsContainerId(id))
                continue; // other runtime items keep their own definitions (crafted items, harvested pieces)
            string text = DefinitionOf(id);
            if (string.IsNullOrEmpty(text))
                continue;
            part.ids.Add(id);
            part.texts.Add(text);
            kept[id] = text;
        }
        // what the file now keeps is what a restart will know
        worldTexts.Clear();
        foreach (KeyValuePair<string, string> kv in kept)
            worldTexts[kv.Key] = kv.Value;
        WorldStore.Put(WorldSection, JsonUtility.ToJson(part));
    }

    /// <summary>Adds every container id ("box:" and 32 hex digits) written in <paramref name="text"/>.</summary>
    public static void ScanIds(string text, ICollection<string> into) => ScanIds(text, ContainerLimits.IdPrefix, ContainerContents.IsContainerId, into);

    /// <summary>
    /// Adds every id written in <paramref name="text"/> that is <paramref name="prefix"/> and 32 lower-case hex digits, standing
    /// as a word of its own, and that <paramref name="isId"/> accepts (the ids of runtime items named by their hash).
    /// </summary>
    public static void ScanIds(string text, string prefix, Predicate<string> isId, ICollection<string> into)
    {
        if (string.IsNullOrEmpty(text) || into == null || string.IsNullOrEmpty(prefix) || isId == null)
            return;
        int length = prefix.Length + 32;
        int at = 0;
        while ((at = text.IndexOf(prefix, at, StringComparison.Ordinal)) >= 0)
        {
            bool startsWord = at == 0 || !IsIdChar(text[at - 1]);
            bool fits = at + length <= text.Length && (at + length == text.Length || !IsHexLower(text[at + length]));
            if (startsWord && fits)
            {
                string id = text.Substring(at, length);
                if (isId(id))
                {
                    into.Add(id);
                    at += length;
                    continue;
                }
            }
            at += prefix.Length;
        }
    }

    private static bool IsHexLower(char c) => c >= '0' && c <= '9' || c >= 'a' && c <= 'f';
    private static bool IsIdChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == ':';

    // ------------------------------------------------------------------ the source the Item Database asks
    private sealed class Source : IRuntimeItemSource, IRuntimeItemReferences, IRuntimeItemAway
    {
        public bool Owns(string id) => ContainerContents.IsContainerId(id);
        public ItemSO Find(string id) => ContainerItems.Find(id);
        public string Export(string id) => DefinitionOf(id);
        public ItemSO Import(string id, string definition) => FromDefinition(id, definition);

        public void References(string id, ICollection<string> into)
        {
            ContainerSO c = ContainerItems.Find(id);
            if (c == null || !c.IsPacked)
                return;
            foreach (ContainerEntry e in c.Contents.Entries)
                if (ItemDatabase.IsRuntimeId(e.ItemId))
                    into.Add(e.ItemId);
        }

        public string AfterAway(string id, double awaySeconds) => ContainerItems.AfterAway(id, awaySeconds);
    }
}
