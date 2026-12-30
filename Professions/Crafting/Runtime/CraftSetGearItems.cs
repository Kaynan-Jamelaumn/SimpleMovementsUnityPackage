using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Gear with jewels fixed on it at the jeweller's bench: runtime items named "set:" and the hash of their definition
/// (<see cref="CraftSetGear"/>: the gear as it was and each jewel fixed on it), made here as a copy of the gear
/// (<see cref="SetWeaponSO"/>, <see cref="SetArmorSO"/>) that adds the jewels' effects. The same work is the same item on every
/// machine, and nothing can change what a piece of gear carries without changing its id:
/// <list type="bullet">
/// <item>The network: a client that meets a set gear id it does not know asks the server for its definition and checks it
/// against the id. If the gear or a jewel in it is a crafted item it has not been sent yet, the set gear waits
/// (<see cref="IRuntimeItemWaiting"/>) and is made as soon as that arrives.</item>
/// <item>Saves: a character's inventory carries the definitions of its set gear and of the gear and jewels in them
/// (<see cref="ItemDatabase.RuntimeClosure"/>); the world's file keeps those of the set gear its other parts name (a chest, a
/// bag packed in one), written in the last phase of each commit (<see cref="WorldStore.Sealing"/>).</item>
/// </list>
/// </summary>
public static class CraftSetGearItems
{
    /// <summary>The world file's part that keeps the definitions of the set gear the other parts name.</summary>
    public const string WorldSection = "setgear";

    private const int RecentCount = 256;
    private const int MaxWaiting = 256;
    private const int MaxMadeKept = 4096;

    private static readonly Dictionary<string, WeakReference<ItemSO>> cache = new Dictionary<string, WeakReference<ItemSO>>(StringComparer.Ordinal);
    private static readonly ItemSO[] recent = new ItemSO[RecentCount];
    private static int recentNext;
    private static readonly Dictionary<string, string> waiting = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly List<string> waitingOrder = new List<string>();
    private static readonly Dictionary<string, string> worldTexts = new Dictionary<string, string>(StringComparer.Ordinal);
    // the server's definitions of set gear made since the last world commit: kept until the commit has written the ones the world names
    private static readonly Dictionary<string, string> madeTexts = new Dictionary<string, string>(StringComparer.Ordinal);
    private static readonly List<string> madeOrder = new List<string>();
    private static string worldLoadedFor;
    private static readonly Dictionary<string, KeyValuePair<string, List<string>>> scanned = new Dictionary<string, KeyValuePair<string, List<string>>>(StringComparer.Ordinal);
    private static bool retrying;
    private static bool warnedBadDefinition;
    private static readonly Source source = new Source();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        cache.Clear();
        Array.Clear(recent, 0, recent.Length);
        recentNext = 0;
        waiting.Clear();
        waitingOrder.Clear();
        worldTexts.Clear();
        madeTexts.Clear();
        madeOrder.Clear();
        worldLoadedFor = null;
        scanned.Clear();
        retrying = false;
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

    /// <summary>The source the Item Database asks about "set:" ids (registered before the first scene loads; tests register it themselves).</summary>
    public static IRuntimeItemSource ItemSource => source;

    private static bool ClientOfSession => GameNet.NetAuthority.IsNetworked && !GameNet.NetAuthority.IsServer;

    /// <summary>Forgets every piece of set gear made so far (made again from its definition when asked). For tests and tools.</summary>
    public static void ClearCaches()
    {
        if (!Application.isPlaying)
            foreach (WeakReference<ItemSO> w in cache.Values)
                if (w.TryGetTarget(out ItemSO item) && item != null)
                    UnityEngine.Object.DestroyImmediate(item);
        ResetStatics();
    }

    // ------------------------------------------------------------------ what gear and jewels are
    /// <summary>
    /// Is <paramref name="item"/> gear a jewel can be fixed on - a weapon, or armour in any slot but the jeweller's own
    /// (rings, amulets and trinkets are worn as they are) - and what kind (it decides the places on it)?
    /// </summary>
    public static bool IsGear(ItemSO item, out CraftGearKind kind)
    {
        kind = CraftGearKind.Weapon;
        if (item is WeaponSO)
            return true;
        if (!(item is ArmorSO a))
            return false;
        switch (a.ArmorSlotType)
        {
            case ArmorSlotType.Helmet: kind = CraftGearKind.Helmet; return true;
            case ArmorSlotType.Chestplate: kind = CraftGearKind.Chest; return true;
            case ArmorSlotType.Leggings: kind = CraftGearKind.Legs; return true;
            case ArmorSlotType.Boots: kind = CraftGearKind.Boots; return true;
            case ArmorSlotType.Gloves: kind = CraftGearKind.Gloves; return true;
            case ArmorSlotType.Shield: kind = CraftGearKind.Shield; return true;
            case ArmorSlotType.Cloak: kind = CraftGearKind.Cloak; return true;
            case ArmorSlotType.Belt: kind = CraftGearKind.Belt; return true;
            case ArmorSlotType.Shoulders: kind = CraftGearKind.Shoulders; return true;
            case ArmorSlotType.Bracers: kind = CraftGearKind.Bracers; return true;
            default: return false;
        }
    }

    /// <summary>
    /// Is <paramref name="item"/> a jewel that can be fixed on gear: a trinket - a stone in a collet or a claw mount, a brooch,
    /// a charm from the jeweller's bench, or a trinket of the project's own - that is not itself set gear?
    /// </summary>
    public static bool IsJewel(ItemSO item) => item is ArmorSO a && a.ArmorSlotType == ArmorSlotType.Trinket && !(item is ISetGear);

    /// <summary>The gear as it was before any jewel (set gear's own gear; anything else itself).</summary>
    public static ItemSO GearOf(ItemSO item) => item is ISetGear s && s.Parts?.Base != null ? s.Parts.Base : item;

    /// <summary>
    /// What <paramref name="gear"/> is made of, for fixing a jewel on it: a crafted piece by its design's main part (a hide or
    /// cloth leather, wood wood, the rest metal); a weapon of the project's own by its kind (bows, crossbows, staves and wands
    /// wood, the rest metal); armour of the project's own by its slot (a cloak or a belt leather) and its name (leather, hide,
    /// cloth, padded and the like leather; wooden wood) - metal when nothing says otherwise.
    /// </summary>
    public static CraftGearMaterial MaterialOf(ItemSO gear)
    {
        ItemSO g = GearOf(gear);
        if (g is ICraftedItem crafted && crafted.Record != null)
        {
            CraftDatabase db = CraftDatabase.Instance;
            CraftDesign d = db != null && db.Rules != null ? db.Rules.Design(crafted.Record.designId) : null;
            CraftComponentSpec main = d?.MainComponent;
            if (main != null)
                return main.kind == CraftPieceKind.Hide || main.kind == CraftPieceKind.Fibre || main.kind == CraftPieceKind.Yarn ? CraftGearMaterial.Leather
                    : main.kind == CraftPieceKind.Wood ? CraftGearMaterial.Wood : CraftGearMaterial.Metal;
        }
        if (g is WeaponSO w)
        {
            WeaponCategory c = w.Category;
            return c == WeaponCategory.Bow || c == WeaponCategory.Crossbow || c == WeaponCategory.Staff || c == WeaponCategory.Wand ? CraftGearMaterial.Wood : CraftGearMaterial.Metal;
        }
        string n = g != null && g.Name != null ? g.Name.ToLowerInvariant() : "";
        if (Names(n, "wood", "oak", "yew", "bark", "plank"))
            return CraftGearMaterial.Wood;
        if (Names(n, "leather", "hide", "cloth", "robe", "padded", "quilt", "gambeson", "wool", "linen", "silk", "fur", "fabric", "cape", "hood"))
            return CraftGearMaterial.Leather;
        if (g is ArmorSO a && (a.ArmorSlotType == ArmorSlotType.Cloak || a.ArmorSlotType == ArmorSlotType.Belt)
            && !Names(n, "iron", "steel", "bronze", "brass", "copper", "silver", "gold", "chain", "plate", "mail", "metal"))
            return CraftGearMaterial.Leather;
        return CraftGearMaterial.Metal;
    }

    /// <summary>Does a word of <paramref name="name"/> start with one of <paramref name="words"/> ("wooden" does "wood"; "cloak" does not "oak")?</summary>
    private static bool Names(string name, params string[] words)
    {
        int i = 0;
        while (i < name.Length)
        {
            while (i < name.Length && !char.IsLetter(name[i])) i++;
            int start = i;
            while (i < name.Length && char.IsLetter(name[i])) i++;
            if (i == start)
                continue;
            foreach (string w in words)
                if (i - start >= w.Length && string.CompareOrdinal(name, start, w, 0, w.Length) == 0)
                    return true;
        }
        return false;
    }

    /// <summary>
    /// The stone in a jewel of the bench's making (from the parts it remembers): its toughness and whether heat hurts it. False
    /// for a jewel with no stone known (a trinket of the project's own).
    /// </summary>
    public static bool StoneOf(ItemSO jewel, out double toughness, out bool heatSensitive)
    {
        CraftGemDefinition gd = StoneIn(jewel);
        toughness = gd != null ? gd.toughness : 1;
        heatSensitive = gd != null && gd.heatSensitive;
        return gd != null;
    }

    /// <summary>The kind of stone in a jewel of the bench's making (from the parts it remembers), or null.</summary>
    public static CraftGemDefinition StoneIn(ItemSO jewel)
    {
        if (!(jewel is ICraftedItem crafted) || crafted.Record == null || crafted.Record.componentJson == null)
            return null;
        CraftDatabase db = CraftDatabase.Instance;
        CraftRules rules = db != null ? db.Rules : null;
        if (rules == null)
            return null;
        foreach (string json in crafted.Record.componentJson)
        {
            if (string.IsNullOrEmpty(json) || json.Length > 1 << 20)
                continue;
            CraftPiece p;
            try { p = JsonUtility.FromJson<CraftPiece>(json); }
            catch (Exception) { continue; }
            if (p == null || p.kind != CraftPieceKind.Gem || p.gem == null)
                continue;
            CraftGemDefinition gd = rules.Gem(p.gem.gem);
            if (gd != null)
                return gd;
        }
        return null;
    }

    /// <summary>
    /// The definition a new jewel on <paramref name="gear"/> starts from (a copy): set gear's own, or one naming the gear. Null
    /// when the gear has no item id (the Item Database is not built).
    /// </summary>
    public static CraftSetGear DefinitionFor(ItemSO gear)
    {
        if (gear is ISetGear s && s.Parts?.Definition != null)
            return s.Parts.Definition.Copy();
        string id = ItemDatabase.Id(gear);
        if (string.IsNullOrEmpty(id) || id.Length > CraftSetGear.MaxIdLength || CraftSetGear.IsSetId(id))
            return null;
        return new CraftSetGear { baseId = id };
    }

    // ------------------------------------------------------------------ set gear
    /// <summary>The set gear <paramref name="definition"/> describes (made once, then found again); null when its gear or a jewel is unknown here.</summary>
    public static ItemSO Make(CraftSetGear definition)
    {
        if (definition == null || definition.jewels.Count == 0)
            return null;
        string text = definition.Encode();
        if (text.Length > CraftSetGear.MaxChars)
            return null;
        string id = CraftSetGear.IdOf(text);
        ItemSO known = Cached(id);
        return known != null ? known : Build(definition, id, out _);
    }

    /// <summary>The set gear of <paramref name="id"/> when this machine knows it (else null: a client asks the server).</summary>
    public static ItemSO Find(string id)
    {
        if (!CraftSetGear.IsSetId(id))
            return null;
        ItemSO known = Cached(id);
        if (known != null)
            return known;
        if (madeTexts.TryGetValue(id, out string made))
            return FromDefinition(id, made, false);
        EnsureWorldTexts();
        return worldTexts.TryGetValue(id, out string text) ? FromDefinition(id, text, false) : null;
    }

    /// <summary>The definition of set gear this machine knows (the text whose hash its id is), or null.</summary>
    public static string DefinitionOf(string id)
    {
        if (!CraftSetGear.IsSetId(id))
            return null;
        ItemSO known = Cached(id);
        if (known is ISetGear s && s.Parts?.Definition != null)
            return s.Parts.Definition.Encode();
        if (madeTexts.TryGetValue(id, out string made))
            return made;
        EnsureWorldTexts();
        return worldTexts.TryGetValue(id, out string text) ? text : null;
    }

    /// <summary>
    /// The set gear a definition describes - only when the text is exactly the one whose hash <paramref name="id"/> is and its
    /// gear and jewels are known here. A client keeps one whose parts have not arrived yet waiting (<paramref name="mayWait"/>).
    /// </summary>
    public static ItemSO FromDefinition(string id, string text, bool mayWait)
    {
        if (!CraftSetGear.IsSetId(id) || string.IsNullOrEmpty(text) || text.Length > CraftSetGear.MaxChars)
            return null;
        // checked first, even for an item known here: a text that is not the one its id names is never taken
        if (CraftSetGear.IdOf(text) != id)
        {
            WarnBad(id, "its text is not the one its id names");
            return null;
        }
        ItemSO known = Cached(id);
        if (known != null)
            return known;
        if (!CraftSetGear.TryDecode(text, out CraftSetGear g, out string problem))
        {
            WarnBad(id, problem);
            return null;
        }
        ItemSO made = Build(g, id, out bool partsMissing);
        if (made == null && partsMissing && mayWait)
            Wait(id, text);
        return made;
    }

    private static void WarnBad(string id, string why)
    {
        if (warnedBadDefinition)
            return;
        warnedBadDefinition = true;
        Debug.LogWarning($"[Crafting] The definition of the set gear '{id}' was refused ({why}). Further refusals are not logged.");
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

    /// <summary>Makes the item: a copy of its gear with the jewels' parts. Null (<paramref name="partsMissing"/>) when the gear or a jewel is unknown here.</summary>
    private static ItemSO Build(CraftSetGear g, string id, out bool partsMissing)
    {
        partsMissing = false;
        ItemSO gear = ItemDatabase.Item(g.baseId);
        if (gear == null)
        {
            partsMissing = true;
            return null;
        }
        if (gear is ISetGear || !IsGear(gear, out CraftGearKind kind))
            return null;
        IReadOnlyList<string> sites = CraftGearSites.Of(kind);
        var jewels = new List<ItemSO>(g.jewels.Count);
        foreach (CraftFixedJewel j in g.jewels)
        {
            bool onIt = false;
            foreach (string s in sites)
                onIt |= s == j.site;
            if (!onIt)
                return null; // a place this gear does not have
            ItemSO jewel = ItemDatabase.Item(j.jewelId);
            if (jewel == null)
            {
                partsMissing = true;
                return null;
            }
            if (!IsJewel(jewel))
                return null;
            jewels.Add(jewel);
        }
        var parts = new SetGearParts(id, g.Copy(), gear, jewels);
        ItemSO item;
        if (gear is WeaponSO weapon)
        {
            var w = ScriptableObject.CreateInstance<SetWeaponSO>();
            CraftItems.CopySerialized(weapon, w, typeof(WeaponSO));
            w.Become(parts);
            item = w;
        }
        else
        {
            var a = ScriptableObject.CreateInstance<SetArmorSO>();
            CraftItems.CopySerialized((ArmorSO)gear, a, typeof(ArmorSO));
            a.Become(parts);
            item = a;
        }
        // never saved with a scene or an asset; unloaded when nothing holds it
        item.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
        cache[id] = new WeakReference<ItemSO>(item);
        if (!ClientOfSession)
            RememberMade(id, g.Encode());
        recent[recentNext] = item;
        recentNext = (recentNext + 1) % RecentCount;
        return item;
    }

    /// <summary>
    /// Keeps the definition of set gear the server made until a world commit has written it where the world names it (an item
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

    // ------------------------------------------------------------------ waiting for parts (a client)
    private static void Wait(string id, string text)
    {
        if (!waiting.ContainsKey(id))
        {
            if (waitingOrder.Count >= MaxWaiting)
            {
                waiting.Remove(waitingOrder[0]);
                waitingOrder.RemoveAt(0);
            }
            waitingOrder.Add(id);
        }
        waiting[id] = text;
    }

    /// <summary>A runtime item's definition arrived: set gear waiting for it is made now (and shows where it is held).</summary>
    private static void OnDefined(string id)
    {
        if (retrying || waiting.Count == 0 || CraftSetGear.IsSetId(id))
            return;
        retrying = true;
        try
        {
            foreach (string setId in new List<string>(waitingOrder))
            {
                if (!waiting.TryGetValue(setId, out string text) || !CraftSetGear.TryDecode(text, out CraftSetGear g, out _) || !Names(g, id))
                    continue;
                waiting.Remove(setId);
                waitingOrder.Remove(setId);
                ItemDatabase.ImportRuntime(setId, text); // made now, or waiting again for its next part
            }
        }
        finally
        {
            retrying = false;
        }
    }

    private static bool Names(CraftSetGear g, string id)
    {
        if (g.baseId == id)
            return true;
        foreach (CraftFixedJewel j in g.jewels)
            if (j.jewelId == id) return true;
        return false;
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
            Debug.LogWarning($"[Crafting] The world's part '{WorldSection}' could not be read ({e.Message}): the set gear in chests is unknown until it is.");
            return;
        }
        if (part?.ids == null || part.texts == null)
            return;
        for (int i = 0; i < part.ids.Count && i < part.texts.Count; i++)
        {
            string id = part.ids[i], text = part.texts[i];
            if (CraftSetGear.IsSetId(id) && !string.IsNullOrEmpty(text) && text.Length <= CraftSetGear.MaxChars && CraftSetGear.IdOf(text) == id)
                worldTexts[id] = text;
        }
    }

    /// <summary>
    /// The last phase of a world commit: the definitions of the set gear the world's other parts name (a chest holding a set
    /// sword, a packed bag in one holding a set helmet), so they are known again after a restart.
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
                ContainerItems.ScanIds(json, CraftSetGear.IdPrefix, CraftSetGear.IsSetId, ids);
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
            if (!CraftSetGear.IsSetId(id))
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
    private sealed class Source : IRuntimeItemSource, IRuntimeItemReferences, IRuntimeItemWaiting
    {
        public bool Owns(string id) => id != null && id.StartsWith(CraftSetGear.IdPrefix, StringComparison.Ordinal);
        public ItemSO Find(string id) => CraftSetGearItems.Find(id);
        public string Export(string id) => DefinitionOf(id);
        public ItemSO Import(string id, string definition) => FromDefinition(id, definition, ClientOfSession);

        public void References(string id, ICollection<string> into)
        {
            string text = DefinitionOf(id);
            if (text == null || !CraftSetGear.TryDecode(text, out CraftSetGear g, out _))
                return;
            into.Add(g.baseId);
            foreach (CraftFixedJewel j in g.jewels)
                into.Add(j.jewelId);
        }

        public bool Waiting(string id) => id != null && waiting.ContainsKey(id);
    }
}
