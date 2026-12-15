using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Dishes from the kitchen as items: runtime items named "dish:" and the hash of their definition (<see cref="CraftDish"/>),
/// made here as a <see cref="CookedFoodSO"/> that looks like its main ingredient. The same dish is the same item on every machine
/// (two steaks cooked alike stack), and nothing can change what a dish sates without changing its id:
/// <list type="bullet">
/// <item>The network: a client that meets a dish id it does not know asks the server for its definition and checks it against
/// the id.</item>
/// <item>Saves: a character's inventory carries the definitions of its dishes (<see cref="ItemDatabase.RuntimeClosure"/>); the
/// world's file keeps those of the dishes its other parts name (a chest, the ground, a bag packed in one), written in the last
/// phase of each commit (<see cref="WorldStore.Sealing"/>).</item>
/// </list>
/// </summary>
public static class CraftDishItems
{
    /// <summary>The world file's part that keeps the definitions of the dishes the other parts name.</summary>
    public const string WorldSection = "dishes";

    private const int RecentCount = 256;
    private const int MaxMadeKept = 4096;
    private const int MaxLooksWaiting = 256;

    private static readonly Dictionary<string, WeakReference<ItemSO>> cache = new Dictionary<string, WeakReference<ItemSO>>(StringComparer.Ordinal);
    private static readonly ItemSO[] recent = new ItemSO[RecentCount];
    private static int recentNext;
    private static readonly Dictionary<string, string> worldTexts = new Dictionary<string, string>(StringComparer.Ordinal);
    // the server's definitions of dishes made since the last world commit: kept until the commit has written the ones the world names
    private static readonly Dictionary<string, string> madeTexts = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly List<string> madeOrder = new List<string>();
    // dishes made before the item they look like was known here (a client): given its looks when it arrives
    private static readonly Dictionary<string, List<WeakReference<CookedFoodSO>>> looksWaiting = new Dictionary<string, List<WeakReference<CookedFoodSO>>>(StringComparer.Ordinal);
    private static string worldLoadedFor;
    private static readonly Dictionary<string, KeyValuePair<string, List<string>>> scanned = new Dictionary<string, KeyValuePair<string, List<string>>>(StringComparer.Ordinal);
    private static bool warnedBadDefinition;
    private static readonly Source source = new Source();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cache.Clear();
        Array.Clear(recent, 0, recent.Length);
        recentNext = 0;
        worldTexts.Clear();
        madeTexts.Clear();
        madeOrder.Clear();
        looksWaiting.Clear();
        worldLoadedFor = null;
        scanned.Clear();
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
        ItemDatabase.RuntimeItemDefined -= OnDefined;
        ItemDatabase.RuntimeItemDefined += OnDefined;
    }

    /// <summary>The source the Item Database asks about "dish:" ids (registered before the first scene loads; tests register it themselves).</summary>
    public static IRuntimeItemSource ItemSource => source;

    private static bool ClientOfSession => GameNet.NetAuthority.IsNetworked && !GameNet.NetAuthority.IsServer;

    /// <summary>Forgets every dish made so far (made again from its definition when asked). For tests and tools.</summary>
    public static void ClearCaches()
    {
        if (!Application.isPlaying)
            foreach (WeakReference<ItemSO> w in cache.Values)
                if (w.TryGetTarget(out ItemSO item) && item != null)
                    UnityEngine.Object.DestroyImmediate(item);
        ResetStatics();
    }

    // ------------------------------------------------------------------ dishes
    /// <summary>The item of <paramref name="dish"/> (made once, then found again); null when its text is not valid.</summary>
    public static ItemSO Make(CraftDish dish)
    {
        if (dish == null)
            return null;
        CraftDish d = dish.Clone();
        d.Normalise();
        string text = d.Encode();
        if (text.Length > CraftDish.MaxChars || !CraftDish.TryDecode(text, out d))
            return null;
        string id = d.Id;
        ItemSO known = Cached(id);
        return known != null ? known : Build(d, id, text);
    }

    /// <summary>The dish of <paramref name="id"/> when this machine knows it (else null: a client asks the server).</summary>
    public static ItemSO Find(string id)
    {
        if (!CraftDish.IsId(id))
            return null;
        ItemSO known = Cached(id);
        if (known != null)
            return known;
        if (madeTexts.TryGetValue(id, out string made))
            return FromDefinition(id, made);
        EnsureWorldTexts();
        return worldTexts.TryGetValue(id, out string text) ? FromDefinition(id, text) : null;
    }

    /// <summary>The definition of a dish this machine knows (the text whose hash its id is), or null.</summary>
    public static string DefinitionOf(string id)
    {
        if (!CraftDish.IsId(id))
            return null;
        ItemSO known = Cached(id);
        if (known is CookedFoodSO food && food.Dish != null)
            return food.Dish.Encode();
        if (madeTexts.TryGetValue(id, out string made))
            return made;
        EnsureWorldTexts();
        return worldTexts.TryGetValue(id, out string text) ? text : null;
    }

    /// <summary>The dish a definition describes - only when the text is exactly the one whose hash <paramref name="id"/> is.</summary>
    public static ItemSO FromDefinition(string id, string text)
    {
        if (!CraftDish.IsId(id) || string.IsNullOrEmpty(text) || text.Length > CraftDish.MaxChars)
            return null;
        // checked first, even for an item known here: a text that is not the one its id names is never taken
        if (!CraftDish.Matches(id, text))
        {
            WarnBad(id, "its text is not the one its id names");
            return null;
        }
        ItemSO known = Cached(id);
        if (known != null)
            return known;
        if (!CraftDish.TryDecode(text, out CraftDish d))
        {
            WarnBad(id, "it is not a dish's text");
            return null;
        }
        return Build(d, id, text);
    }

    /// <summary>The dish an item is (a copy), or null for any other item.</summary>
    public static CraftDish DishOf(ItemSO item) => item is CookedFoodSO f ? f.Dish : null;

    private static void WarnBad(string id, string why)
    {
        if (warnedBadDefinition)
            return;
        warnedBadDefinition = true;
        Debug.LogWarning($"[Crafting] The definition of the dish '{id}' was refused ({why}). Further refusals are not logged.");
    }

    private static ItemSO Cached(string id)
    {
        if (id != null && cache.TryGetValue(id, out WeakReference<ItemSO> w))
        {
            if (w.TryGetTarget(out ItemSO item) && item != null)
            {
                recent[recentNext] = item;
                recentNext = (recentNext + 1) % RecentCount;
                return item;
            }
            cache.Remove(id); // unloaded
        }
        return null;
    }

    private static ItemSO Build(CraftDish d, string id, string text)
    {
        // the look of its main ingredient (never another dish's id: an ingredient that was a dish passes on its own look)
        ItemSO looks = string.IsNullOrEmpty(d.icon) || CraftDish.IsId(d.icon) ? null : ItemDatabase.Item(d.icon);
        var item = ScriptableObject.CreateInstance<CookedFoodSO>();
        item.Become(id, d, looks);
        // never saved with a scene or an asset; unloaded when nothing holds it
        item.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
        if (looks == null && !string.IsNullOrEmpty(d.icon) && !CraftDish.IsId(d.icon))
            WaitForLooks(d.icon, item);
        cache[id] = new WeakReference<ItemSO>(item);
        if (!ClientOfSession)
            RememberMade(id, text);
        recent[recentNext] = item;
        recentNext = (recentNext + 1) % RecentCount;
        return item;
    }

    private static void WaitForLooks(string iconId, CookedFoodSO item)
    {
        if (!looksWaiting.TryGetValue(iconId, out List<WeakReference<CookedFoodSO>> list))
        {
            if (looksWaiting.Count >= MaxLooksWaiting)
                return; // shown without its look; nothing else is wrong with it
            looksWaiting[iconId] = list = new List<WeakReference<CookedFoodSO>>();
        }
        if (list.Count < 64)
            list.Add(new WeakReference<CookedFoodSO>(item));
    }

    /// <summary>A runtime item's definition arrived: dishes that look like it take its icon and model now.</summary>
    private static void OnDefined(string id)
    {
        if (string.IsNullOrEmpty(id) || !looksWaiting.TryGetValue(id, out List<WeakReference<CookedFoodSO>> list))
            return;
        looksWaiting.Remove(id);
        ItemSO looks = ItemDatabase.Item(id);
        if (looks == null)
            return;
        foreach (WeakReference<CookedFoodSO> w in list)
            if (w.TryGetTarget(out CookedFoodSO food) && food != null)
                food.TakeLooks(looks);
    }

    /// <summary>
    /// Keeps the definition of a dish the server made until a world commit has written it where the world names it (an item
    /// nothing holds may be unloaded before then). Characters keep their own in their saves.
    /// </summary>
    private static void RememberMade(string id, string text)
    {
        if (madeTexts.ContainsKey(id))
            return;
        if (madeOrder.Count >= MaxMadeKept)
        {
            madeTexts.Remove(madeOrder[0]);
            madeOrder.RemoveAt(0);
        }
        madeOrder.Add(id);
        madeTexts[id] = text;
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
            Debug.LogWarning($"[Crafting] The world's part '{WorldSection}' could not be read ({e.Message}): the dishes in chests are unknown until it is.");
            return;
        }
        if (part?.ids == null || part.texts == null)
            return;
        for (int i = 0; i < part.ids.Count && i < part.texts.Count; i++)
        {
            string id = part.ids[i], text = part.texts[i];
            if (CraftDish.IsId(id) && !string.IsNullOrEmpty(text) && text.Length <= CraftDish.MaxChars && CraftDish.Matches(id, text))
                worldTexts[id] = text;
        }
    }

    /// <summary>
    /// The last phase of a world commit: the definitions of the dishes the world's other parts name (a chest holding a stew, a
    /// sausage on the ground, a packed bag holding a pie), so they are known again after a restart.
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
                ContainerItems.ScanIds(json, CraftDish.Prefix, CraftDish.IsId, ids);
                ContainerItems.ScanIds(json, ids); // packed bags: what they hold is named in their own definitions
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
            if (!CraftDish.IsId(id))
                continue; // the others keep their own definitions (packed bags, crafted items)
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
        madeTexts.Clear();
        madeOrder.Clear();
        if (part.ids.Count > 0 || !string.IsNullOrEmpty(WorldStore.Get(WorldSection)))
            WorldStore.Put(WorldSection, JsonUtility.ToJson(part));
    }

    // ------------------------------------------------------------------ the source the Item Database asks
    private sealed class Source : IRuntimeItemSource
    {
        public bool Owns(string id) => id != null && id.StartsWith(CraftDish.Prefix, StringComparison.Ordinal);
        public ItemSO Find(string id) => CraftDishItems.Find(id);
        public string Export(string id) => DefinitionOf(id);
        public ItemSO Import(string id, string definition) => FromDefinition(id, definition);
    }
}
