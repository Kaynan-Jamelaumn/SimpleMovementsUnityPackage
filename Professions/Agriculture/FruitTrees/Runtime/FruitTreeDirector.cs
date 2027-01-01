using System;
using System.Collections.Generic;
using System.Diagnostics;
using GameNet;
using UnityEngine;

/// <summary>
/// Looks after every fruit tree in the game (it makes itself when the first one appears): the trees near the player are looked
/// at every few seconds and drawn again when their fruit have changed, those further away less often and simpler, and those
/// too far away for anybody to see an apple cost nothing at all. It also gives the trees within the local player's reach their
/// hands (<see cref="FruitTreeHands"/>). It spends at most a few milliseconds a frame, however many trees there are.
/// </summary>
[DefaultExecutionOrder(-40)]
[AddComponentMenu("")]
public class FruitTreeDirector : MonoBehaviour
{
    // The most time a frame gives to the trees; more while new ones wait right in front of the player.
    private const double FrameMs = 1.5, NewMs = 4.0;
    // Every tree's distance is looked at this often (seconds).
    private const float Round = 0.4f;

    private static FruitTreeDirector instance;
    private static readonly List<FruitTree> trees = new List<FruitTree>();
    private static readonly List<FruitTree> newcomers = new List<FruitTree>();
    private static readonly Dictionary<FruitPlace, FruitTree> byPlace = new Dictionary<FruitPlace, FruitTree>();

    private readonly Stopwatch watch = new Stopwatch();
    private readonly List<FruitTreeHands> hands = new List<FruitTreeHands>();
    private int cursor;
    private float nextHands;

    /// <summary>The fruit trees that are there now.</summary>
    public static IReadOnlyList<FruitTree> Trees => trees;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        trees.Clear();
        newcomers.Clear();
        byPlace.Clear();
    }

    internal static void Add(FruitTree tree)
    {
        if (tree == null)
            return;
        if (!Listed(tree))
        {
            tree.Index = trees.Count;
            trees.Add(tree);
        }
        if (!tree.IsNew)
        {
            tree.IsNew = true;
            newcomers.Add(tree);
        }
        Ensure();
    }

    internal static void Remove(FruitTree tree)
    {
        Unlist(tree);
        if (tree.IsNew)
        {
            tree.IsNew = false;
            newcomers.Remove(tree);
        }
        if (Listed(tree))
            RemoveAt(tree.Index);
        tree.Index = -1;
    }

    private static bool Listed(FruitTree tree) => tree.Index >= 0 && tree.Index < trees.Count && ReferenceEquals(trees[tree.Index], tree);

    private static void RemoveAt(int i)
    {
        FruitTree last = trees[trees.Count - 1];
        trees[i] = last;
        if (!ReferenceEquals(last, null))
            last.Index = i;
        trees.RemoveAt(trees.Count - 1);
    }

    private static void Unlist(FruitTree tree)
    {
        if (tree.ListedAs.HasValue && byPlace.TryGetValue(tree.ListedAs.Value, out FruitTree there) && ReferenceEquals(there, tree))
            byPlace.Remove(tree.ListedAs.Value);
        tree.ListedAs = null;
    }

    /// <summary>The tree at a place (null: it is not there now).</summary>
    public static FruitTree Find(in FruitPlace place)
    {
        Settle();
        return byPlace.TryGetValue(place, out FruitTree tree) && tree != null ? tree : null;
    }

    /// <summary>The trees whose stem is within <paramref name="distance"/> of a point of a scene, added to <paramref name="into"/>.</summary>
    public static void FindNear(string scene, Vector3 point, float distance, List<FruitTree> into)
    {
        foreach (FruitTree tree in trees)
        {
            if (tree == null || tree.gameObject.scene.name != scene)
                continue;
            Vector3 to = tree.transform.position - point;
            to.y = 0f;
            if (to.sqrMagnitude <= distance * distance)
                into.Add(tree);
        }
    }

    // Newcomers take their place: not in the moment they appear, when they may not stand there yet.
    private static void Settle()
    {
        if (newcomers.Count == 0)
            return;
        // (Taking its place, the first tree opens the saved book, and the book asks for the trees that are here.)
        FruitTree[] settling = newcomers.ToArray();
        newcomers.Clear();
        foreach (FruitTree tree in settling)
        {
            if (tree == null)
                continue;
            tree.IsNew = false;
            Unlist(tree);
            tree.ListedAs = tree.Place;
            byPlace[tree.Place] = tree;
        }
    }

    private static void Ensure()
    {
        if (instance != null || !Application.isPlaying)
            return;
        var go = new GameObject("[Fruit Trees]") { hideFlags = HideFlags.DontSave };
        DontDestroyOnLoad(go);
        instance = go.AddComponent<FruitTreeDirector>();
        // The clock the fruit grow by.
        FarmDirector.Ensure();
    }

    private void Awake()
    {
        FruitBook.Changed += OnTouched;
        FruitBook.Reloaded += OnReloaded;
        FruitBook.IsWatched = IsWatched;
        FarmClock.Skipped += OnSkipped;
        // A fruit does not come to lie on somebody's head.
        LowPolyTreeFruit.MayLieOn = on => CombatEntity.Resolve(on.gameObject) == null;
    }

    private void OnDestroy()
    {
        FruitBook.Changed -= OnTouched;
        FruitBook.Reloaded -= OnReloaded;
        FarmClock.Skipped -= OnSkipped;
        if (instance == this)
            instance = null;
    }

    private static void OnTouched(FruitPlace place)
    {
        FruitTree tree = Find(place);
        if (tree != null)
            tree.Reread();
    }

    private static void OnReloaded()
    {
        foreach (FruitTree tree in trees)
            if (tree != null)
                tree.Reread();
    }

    // The night was slept through: every tree is looked at again.
    private static void OnSkipped(double hours)
    {
        foreach (FruitTree tree in trees)
            if (tree != null)
                tree.NextLook = 0f;
    }

    // (On a server without a screen it is the players' machines that watch: whatever is there counts.)
    private static bool IsWatched(FruitPlace place) => Find(place) != null;

    private void Update()
    {
        bool fresh = newcomers.Count > 0;
        Settle();
        if (NetAuthority.IsHeadless || trees.Count == 0)
            return;
        PlayerInteractor by = Local();
        Camera eye = by != null ? by.Camera : Camera.main;
        if (eye == null && by == null)
            return;
        Vector3 from = eye != null ? eye.transform.position : by.PlayerRoot.position;
        FruitTreeSettings settings = FruitTreeSettings.Instance;
        // The time in which a fruit changes visibly (the clock may run fast): between two looks.
        float hour = 1f / Mathf.Max(0.0001f, FarmClock.HoursPerSecond * settings.growthSpeed);
        float near = Mathf.Clamp(hour * 0.2f, 0.5f, 8f), middle = Mathf.Clamp(hour, 2f, 30f);

        int slice = Mathf.Min(trees.Count, Mathf.Max(8, Mathf.CeilToInt(trees.Count * Time.unscaledDeltaTime / Round)));
        if (fresh)
            slice = trees.Count;
        watch.Restart();
        for (int n = 0; n < slice && trees.Count > 0; n++)
        {
            cursor = (cursor + 1) % trees.Count;
            FruitTree tree = trees[cursor];
            if (tree == null)
            {
                RemoveAt(cursor);
                continue;
            }
            Vector3 to = tree.transform.position - from;
            float distance = to.magnitude;
            bool first = tree.Sight == FruitSight.Unknown;
            Look(tree, distance, settings, near, middle);
            if (watch.Elapsed.TotalMilliseconds > (first && distance < 30f ? NewMs : FrameMs))
                break;
        }
        if (Time.unscaledTime >= nextHands)
        {
            nextHands = Time.unscaledTime + 0.15f;
            Reach(by, settings);
        }
    }

    private static void Look(FruitTree tree, float distance, FruitTreeSettings settings, float near, float middle)
    {
        // (A little further out than in, so a player walking along the edge does not make it change to and fro.)
        float slack = tree.Sight == FruitSight.Near ? 1.12f : 1f, wide = tree.Sight == FruitSight.Far || tree.Sight == FruitSight.Unknown ? 1f : 1.08f;
        FruitSight sight = distance <= settings.fullDetailDistance * slack ? FruitSight.Near : distance <= settings.drawDistance * wide ? FruitSight.Middle : FruitSight.Far;
        if (sight == tree.Sight && (sight == FruitSight.Far || Time.time < tree.NextLook))
            return;
        LowPolyTreeFruit drawing = tree.Fruit;
        if (drawing == null)
            return;
        bool watched = tree.Sight == FruitSight.Near || tree.Sight == FruitSight.Middle;
        tree.Sight = sight;
        if (sight == FruitSight.Far)
        {
            drawing.Rest();
            return;
        }
        drawing.DrawnDetail = sight == FruitSight.Near ? drawing.Detail : TreeDetail.Low;
        tree.Refresh(watched);
        // (Not all of them in the same frame next time.)
        tree.NextLook = Time.time + (sight == FruitSight.Near ? near : middle) * UnityEngine.Random.Range(0.85f, 1.15f);
    }

    // ------------------------------------------------------------------ the local player's hands

    /// <summary>This machine's player.</summary>
    internal static PlayerInteractor Local()
    {
        IReadOnlyList<PlayerInteractor> all = PlayerInteractor.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null && all[i].isActiveAndEnabled && NetAuthority.IsLocallyControlled(all[i].PlayerObject))
                return all[i];
        return null;
    }

    private void Reach(PlayerInteractor by, FruitTreeSettings settings)
    {
        Vector3 feet = by != null ? by.PlayerRoot.position : Vector3.zero;
        for (int i = hands.Count - 1; i >= 0; i--)
        {
            FruitTreeHands h = hands[i];
            if (h != null && by != null && h.Tree != null && h.Tree.isActiveAndEnabled && h.Tree.CanBePicked && h.Tree.IsWithin(feet, settings.reach + 0.8f))
                continue;
            if (h != null)
                h.enabled = false;
            hands.RemoveAt(i);
        }
        if (by == null)
            return;
        foreach (FruitTree tree in trees)
        {
            if (tree == null || tree.Sight != FruitSight.Near || !tree.CanBePicked || tree.Crop == null)
                continue;
            Vector3 to = tree.transform.position - feet;
            // (No crown is wider than this.)
            if (to.x * to.x + to.z * to.z > 81f || !tree.IsWithin(feet, settings.reach + 0.5f))
                continue;
            if (!tree.TryGetComponent(out FruitTreeHands h))
                h = tree.gameObject.AddComponent<FruitTreeHands>();
            if (!hands.Contains(h))
                hands.Add(h);
            h.enabled = true;
        }
    }
}
