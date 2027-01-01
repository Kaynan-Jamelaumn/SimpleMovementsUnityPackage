using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// Which tree: its scene, where it stands, and its fruit. The trees of the terrain have no name; but they stand in the same
/// place on every machine and in every session of a world, so their place names them.
/// </summary>
public readonly struct FruitPlace : IEquatable<FruitPlace>
{
    public readonly string Scene;
    /// <summary>Where it stands, in tenths of a metre.</summary>
    public readonly int X, Z;
    public readonly TreeFruit Fruit;

    public FruitPlace(string scene, int x, int z, TreeFruit fruit)
    {
        Scene = scene ?? "";
        X = x;
        Z = z;
        Fruit = fruit;
    }

    public static FruitPlace Of(string scene, Vector3 position, TreeFruit fruit) =>
        new FruitPlace(scene, Mathf.RoundToInt(position.x * 10f), Mathf.RoundToInt(position.z * 10f), fruit);

    /// <summary>The number its fruit grow by: the same wherever the world is played.</summary>
    public int Number => TreeRandom.Hash(X, Z, 5501 + (int)Fruit);

    public bool Equals(FruitPlace other) => X == other.X && Z == other.Z && Fruit == other.Fruit && string.Equals(Scene, other.Scene, StringComparison.Ordinal);
    public override bool Equals(object obj) => obj is FruitPlace other && Equals(other);
    public override int GetHashCode() => unchecked((X * 397 ^ Z) * 397 ^ (int)Fruit ^ (Scene ?? "").GetHashCode());
    public override string ToString() => $"{Fruit} at {X / 10f:0.#}, {Z / 10f:0.#}";
}

/// <summary>
/// What was done to the fruit of the world: which spots were picked or shaken, and when. Everything else about them is worked
/// out (<see cref="FruitGrowth"/>), so a tree nobody touched is not in here, and one that was picked is only until it has borne
/// again. Where the rules run (offline, the server) it is saved with the world; a client keeps what the server told it.
/// </summary>
public static class FruitBook
{
    /// <summary>Its part of the world's save.</summary>
    public const string Section = "fruit_trees";
    /// <summary>The most trees that are remembered: beyond it, those touched longest ago are forgotten.</summary>
    public const int MostTrees = 6000;

    private sealed class Page
    {
        public readonly Dictionary<int, FruitMark> Marks = new Dictionary<int, FruitMark>();
        public double Newest;
    }

    [Serializable]
    private sealed class Part
    {
        public int version = 1;
        public List<TreePart> trees = new List<TreePart>();
    }

    [Serializable]
    private sealed class TreePart
    {
        public string scene = "";
        public int x, z;
        /// <summary>The fruit by its name: a number would mean another one if the list ever changed.</summary>
        public string fruit = "";
        /// <summary>"12P483.25 13S484.5r78": spot 12 picked at hour 483.25, spot 13 shaken at 484.5 when it was 78 % ripe.</summary>
        public string marks = "";
    }

    private static Dictionary<FruitPlace, Page> pages;
    private static bool fromWorld, subscribed;

    /// <summary>Something was done to a tree (or the server told what was).</summary>
    public static event Action<FruitPlace> Changed;
    /// <summary>Everything may be different: another world is open.</summary>
    public static event Action Reloaded;
    /// <summary>Whether a tree is there right now: its marks are kept, however old, so nobody sees a fruit change all at once.</summary>
    public static Func<FruitPlace, bool> IsWatched;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        pages = null;
        fromWorld = false;
        subscribed = false;
        Changed = null;
        Reloaded = null;
        IsWatched = null;
    }

    /// <summary>How many trees are remembered.</summary>
    public static int Count => Pages().Count;

    /// <summary>What was last done to a spot of a tree.</summary>
    public static bool TryGet(in FruitPlace place, int spot, out FruitMark mark)
    {
        mark = default;
        return Pages().TryGetValue(place, out Page page) && page.Marks.TryGetValue(spot, out mark);
    }

    /// <summary>Everything that was done to a tree, added to <paramref name="into"/>.</summary>
    public static void Read(in FruitPlace place, List<FruitMark> into)
    {
        if (Pages().TryGetValue(place, out Page page))
            foreach (KeyValuePair<int, FruitMark> m in page.Marks)
                into.Add(m.Value);
    }

    /// <summary>Writes down what was done to a spot (it takes the place of what was done to it before).</summary>
    public static void Write(in FruitPlace place, in FruitMark mark)
    {
        Put(place, mark);
        Done(place);
    }

    /// <summary>Writes down several things at once.</summary>
    public static void Write(in FruitPlace place, IReadOnlyList<FruitMark> marks)
    {
        if (marks == null || marks.Count == 0)
            return;
        for (int i = 0; i < marks.Count; i++)
            Put(place, marks[i]);
        Done(place);
    }

    /// <summary>A client: this is all the server knows about a tree.</summary>
    public static void Replace(in FruitPlace place, IReadOnlyList<FruitMark> marks)
    {
        Pages().Remove(place);
        if (marks != null)
            for (int i = 0; i < marks.Count; i++)
                Put(place, marks[i]);
        Changed?.Invoke(place);
    }

    /// <summary>Forgets what was done to a tree: it is as if nobody had touched it.</summary>
    public static void Forget(in FruitPlace place)
    {
        if (Pages().Remove(place))
            Done(place);
    }

    /// <summary>The trees of a part of a scene to which something was done, added to <paramref name="into"/>.</summary>
    public static void ReadArea(string scene, in FruitMessage.Area area, List<FruitMessage.Tree> into)
    {
        foreach (KeyValuePair<FruitPlace, Page> p in Pages())
            if (p.Value.Marks.Count > 0 && p.Key.Scene == scene && area.Holds(p.Key))
                into.Add(new FruitMessage.Tree { Place = p.Key, Marks = new List<FruitMark>(p.Value.Marks.Values) });
    }

    /// <summary>A client: nobody touched the trees of this part of a scene, except the ones that are named.</summary>
    public static void ForgetArea(string scene, in FruitMessage.Area area, IReadOnlyList<FruitMessage.Tree> but)
    {
        var named = new HashSet<FruitPlace>();
        for (int i = 0; but != null && i < but.Count; i++)
            named.Add(but[i].Place);
        var gone = new List<FruitPlace>();
        foreach (KeyValuePair<FruitPlace, Page> p in Pages())
            if (p.Key.Scene == scene && area.Holds(p.Key) && !named.Contains(p.Key))
                gone.Add(p.Key);
        foreach (FruitPlace p in gone)
        {
            Pages().Remove(p);
            Changed?.Invoke(p);
        }
    }

    private static void Put(in FruitPlace place, in FruitMark mark)
    {
        Dictionary<FruitPlace, Page> all = Pages();
        if (!all.TryGetValue(place, out Page page))
            all[place] = page = new Page();
        page.Marks[mark.Spot] = mark;
        page.Newest = Math.Max(page.Newest, mark.At);
    }

    private static void Done(in FruitPlace place)
    {
        if (fromWorld)
            WorldStore.MarkDirty();
        Changed?.Invoke(place);
    }

    // ------------------------------------------------------------------ the world's part

    private static Dictionary<FruitPlace, Page> Pages()
    {
        if (pages != null)
            return pages;
        Subscribe();
        // (The world is asked first, even where nothing is saved: from then on it says when another one is open.)
        fromWorld = Application.isPlaying && WorldStore.IsOpen && GameNet.NetAuthority.IsServer && FruitTreeSettings.Instance.saveTrees;
        pages = new Dictionary<FruitPlace, Page>();
        if (fromWorld)
        {
            FromJson(WorldStore.Get(Section));
            // (Nobody is near any tree yet.)
            Trim(FarmClock.Now);
        }
        return pages;
    }

    private static void Subscribe()
    {
        if (subscribed || !Application.isPlaying)
            return;
        subscribed = true;
        WorldStore.Committing += Save;
        WorldStore.WorldChanged += OnWorldChanged;
    }

    private static void Save()
    {
        if (pages == null || !fromWorld)
            return;
        Trim(FarmClock.Now);
        WorldStore.Put(Section, ToJson());
    }

    // Another world (a session began or ended): what was read belongs to the old one, which has been written by now.
    private static void OnWorldChanged()
    {
        pages = null;
        fromWorld = false;
        Reloaded?.Invoke();
    }

    /// <summary>Forgets what does not matter any more: spots that have borne again since, and the oldest trees beyond the limit.</summary>
    public static void Trim(double now)
    {
        Dictionary<FruitPlace, Page> all = Pages();
        FruitTreeSettings settings = FruitTreeSettings.Instance;
        FruitRules rules = settings.Rules;
        List<FruitPlace> gone = null;
        var old = new List<int>();
        foreach (KeyValuePair<FruitPlace, Page> p in all)
        {
            if (IsWatched != null && IsWatched(p.Key))
                continue;
            FruitCrop crop = settings.CropOf(p.Key.Fruit);
            double matters = crop != null ? FruitGrowth.MattersFor(crop, rules) : 0.0;
            old.Clear();
            foreach (KeyValuePair<int, FruitMark> m in p.Value.Marks)
                // (One from the future belongs to another clock.)
                if (now - m.Value.At > matters || m.Value.At > now + 1.0)
                    old.Add(m.Key);
            foreach (int spot in old)
                p.Value.Marks.Remove(spot);
            if (p.Value.Marks.Count == 0)
                (gone ??= new List<FruitPlace>()).Add(p.Key);
        }
        if (gone != null)
            foreach (FruitPlace p in gone)
                all.Remove(p);
        if (all.Count <= MostTrees)
            return;
        var byAge = new List<KeyValuePair<FruitPlace, Page>>(all);
        byAge.Sort((a, b) => a.Value.Newest.CompareTo(b.Value.Newest));
        for (int i = 0; i < byAge.Count - MostTrees; i++)
            all.Remove(byAge[i].Key);
    }

    // ------------------------------------------------------------------ written down

    /// <summary>The whole book as it is saved.</summary>
    public static string ToJson()
    {
        var part = new Part();
        foreach (KeyValuePair<FruitPlace, Page> p in Pages())
            if (p.Value.Marks.Count > 0)
                part.trees.Add(new TreePart { scene = p.Key.Scene, x = p.Key.X, z = p.Key.Z, fruit = p.Key.Fruit.ToString(), marks = Line(p.Value.Marks.Values) });
        return JsonUtility.ToJson(part);
    }

    /// <summary>Reads a saved book (what it had before is gone). What cannot be read is left out: those fruit hang there again.</summary>
    public static void FromJson(string json)
    {
        if (pages == null)
            pages = new Dictionary<FruitPlace, Page>();
        pages.Clear();
        if (string.IsNullOrEmpty(json))
            return;
        Part part = null;
        try
        {
            part = JsonUtility.FromJson<Part>(json);
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Fruit Trees] What was picked could not be read ({e.Message}): every tree starts afresh.");
        }
        if (part?.trees == null)
            return;
        var marks = new List<FruitMark>();
        foreach (TreePart t in part.trees)
        {
            if (t == null || !Enum.TryParse(t.fruit, out TreeFruit fruit))
                continue;
            marks.Clear();
            Parse(t.marks, marks);
            var place = new FruitPlace(t.scene, t.x, t.z, fruit);
            foreach (FruitMark m in marks)
                Put(place, m);
        }
    }

    /// <summary>"12P483.25 13S484.5r78" (see <see cref="Parse"/>).</summary>
    public static string Line(IEnumerable<FruitMark> marks)
    {
        var line = new StringBuilder();
        foreach (FruitMark m in marks)
        {
            if (line.Length > 0)
                line.Append(' ');
            line.Append(m.Spot.ToString(CultureInfo.InvariantCulture)).Append(m.Deed == FruitDeed.Shaken ? 'S' : 'P').Append(m.At.ToString("0.###", CultureInfo.InvariantCulture));
            if (m.Deed == FruitDeed.Shaken)
                line.Append('r').Append(Mathf.RoundToInt(Mathf.Clamp01(m.Ripeness) * 100f).ToString(CultureInfo.InvariantCulture));
        }
        return line.ToString();
    }

    /// <summary>Reads the marks of a line; what is not one is skipped.</summary>
    public static void Parse(string line, List<FruitMark> into)
    {
        if (string.IsNullOrEmpty(line))
            return;
        foreach (string word in line.Split(' '))
        {
            int deed = word.IndexOfAny(Deeds);
            if (deed <= 0 || !int.TryParse(word.Substring(0, deed), NumberStyles.None, CultureInfo.InvariantCulture, out int spot))
                continue;
            int ripe = word.IndexOf('r', deed);
            string at = ripe < 0 ? word.Substring(deed + 1) : word.Substring(deed + 1, ripe - deed - 1);
            if (!double.TryParse(at, NumberStyles.Float, CultureInfo.InvariantCulture, out double hours) || double.IsNaN(hours) || double.IsInfinity(hours))
                continue;
            float ripeness = 0f;
            if (ripe >= 0 && int.TryParse(word.Substring(ripe + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int percent))
                ripeness = Mathf.Clamp01(percent / 100f);
            into.Add(new FruitMark(spot, word[deed] == 'S' ? FruitDeed.Shaken : FruitDeed.Picked, hours, ripeness));
        }
    }

    private static readonly char[] Deeds = { 'P', 'S' };
}
