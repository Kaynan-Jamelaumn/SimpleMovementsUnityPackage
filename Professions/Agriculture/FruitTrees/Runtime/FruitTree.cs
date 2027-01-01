using System;
using System.Collections.Generic;
using GameNet;
using UnityEngine;
using UnityEngine.Events;

/// <summary>What a player wants of a fruit tree in a network session.</summary>
public enum FruitTreeRequest : byte
{
    Pick,
    Shake,
}

/// <summary>Carries what a client's player does at a fruit tree to the server (the network layer adds one to <see cref="FruitTree.Relays"/>).</summary>
public interface IFruitTreeRelay
{
    /// <summary>Asks the server. False when this relay cannot (the next one is tried).</summary>
    bool Ask(FruitTree tree, PlayerInteractor by, int spot, FruitTreeRequest what);
}

/// <summary>
/// A tree or bush whose fruit grow: every spot flowers, sets a small green fruit that swells and takes on its colour, hangs
/// ripe for some days, and - if nobody comes - falls and rots in the grass. Look at a ripe fruit and press Interact: it goes
/// into the bag as a real item (see <see cref="FruitItems"/>), of a quality that depends on how ripe it was, and the spot
/// starts afresh. Fruit out of reach are shaken down.
/// <para>It sits next to the <see cref="LowPolyTreeFruit"/>, which only draws. How each fruit is at any time is worked out
/// from the tree's place and the farm clock (<see cref="FruitGrowth"/>); only what somebody did is written down
/// (<see cref="FruitBook"/>). So trees need no setting up: plant them with the terrain or put them into a scene, and they are
/// the same for every player and after loading a save. The rules are in the <see cref="FruitTreeSettings"/>.</para>
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(LowPolyTreeFruit))]
[AddComponentMenu("SimpleMovements/Agriculture/Fruit Tree")]
public class FruitTree : MonoBehaviour, IPooledTerrainObject
{
    [Tooltip("Players may pick its fruit.")]
    [SerializeField] private bool canBePicked = true;
    [Tooltip("How fast the fruit of this tree grow (2 = twice as fast), besides the Growth Speed of the Fruit Tree Settings.")]
    [SerializeField, Min(0.01f)] private float growthSpeed = 1f;
    [Tooltip("Another number, other fruit ripe at the start. 0 = made from where it stands.")]
    [SerializeField] private int number;
    [Tooltip("This tree's fruit have a life of their own (below) instead of the one in the Fruit Tree Settings.")]
    [SerializeField] private bool ownCrop;
    [SerializeField] private FruitCrop crop = new FruitCrop();

    [Space]
    [Tooltip("Somebody picks a fruit (offline and on the server).")]
    [SerializeField] private UnityEvent onPicked = new UnityEvent();

    /// <summary>Where a client's wishes go, in this order.</summary>
    public static readonly List<IFruitTreeRelay> Relays = new List<IFruitTreeRelay>();

    /// <summary>
    /// A player picked fruit (offline and on the server): the tree, the spot, the item, how many, and the player. For quests,
    /// statistics, achievements.
    /// </summary>
    public static event Action<FruitTree, int, ItemSO, int, GameObject> AnyPicked;

    /// <summary>A player shook a tree (offline and on the server): the tree, how many fruit fell, and the player.</summary>
    public static event Action<FruitTree, int, GameObject> AnyShaken;

    /// <summary>Something was just picked or shaken here, on every machine that has the tree (for sounds): the tree, where, what.</summary>
    public static event Action<FruitTree, Vector3, FruitDeed> Rustled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Relays.Clear();
        AnyPicked = null;
        AnyShaken = null;
        Rustled = null;
    }

    private LowPolyTreeFruit fruit;
    private FruitPlace place;
    private bool placed, known;
    private int treeNumber;
    private SpotState[] states = Array.Empty<SpotState>();
    private FruitLook[] looks = Array.Empty<FruitLook>();
    private FruitMark?[] marks = Array.Empty<FruitMark?>();
    // A client that asked for a fruit: until when its spot counts as empty here (the server's word comes in a moment).
    private float[] asked = Array.Empty<float>();
    // Where each fruit would come to lie (worked out when one first does).
    private Vector3?[] ground = Array.Empty<Vector3?>();
    private float shakenAt = float.NegativeInfinity;
    private static readonly List<FruitMark> Marks = new List<FruitMark>();

    // ------------------------------------------------------------------ what it is

    /// <summary>What draws its fruit.</summary>
    public LowPolyTreeFruit Fruit => fruit != null ? fruit : fruit = GetComponent<LowPolyTreeFruit>();
    public TreeFruit Kind => Fruit != null ? Fruit.Kind : TreeFruit.None;
    public int Variety => Fruit != null ? Fruit.Variety : 0;
    /// <summary>How many spots can bear fruit.</summary>
    public int Count => Fruit != null ? Fruit.Count : 0;
    public bool CanBePicked
    {
        get => canBePicked;
        set => canBePicked = value;
    }
    public UnityEvent OnPicked => onPicked;

    /// <summary>How its fruit grow (null: it bears no fruit that grows on trees or bushes).</summary>
    public FruitCrop Crop => ownCrop ? crop : FruitTreeSettings.Instance.CropOf(Kind);

    /// <summary>The rules it grows by: everybody's, with its own speed.</summary>
    public FruitRules Rules
    {
        get
        {
            FruitRules rules = FruitTreeSettings.Instance.Rules;
            rules.Speed *= Mathf.Max(0.01f, growthSpeed);
            return rules;
        }
    }

    /// <summary>Its place, which names it on every machine and in the save.</summary>
    public FruitPlace Place
    {
        get
        {
            TakePlace();
            return place;
        }
    }

    /// <summary>The number its fruit grow by.</summary>
    public int Number
    {
        get
        {
            TakePlace();
            return treeNumber;
        }
    }

    /// <summary>The item its fruit are (null: none).</summary>
    public ItemSO Item => FruitItems.Item(Kind, Variety);

    /// <summary>"Apple Tree", "Blueberry Bush".</summary>
    public string TreeName
    {
        get
        {
            if (TryGetComponent(out LowPolyTree tree))
                return LowPolyTreeCatalog.DisplayName(tree.Species);
            return name;
        }
    }

    /// <summary>Lets its fruit grow by a life of their own (null: the one in the settings again).</summary>
    public void SetCrop(FruitCrop own)
    {
        ownCrop = own != null;
        if (own != null)
            crop = own;
        known = false;
        Refresh(false);
    }

    /// <summary>Sets it up by code: its own number (0 = from where it stands) and speed.</summary>
    public void Setup(int newNumber, float speed = 1f)
    {
        number = newNumber;
        growthSpeed = Mathf.Max(0.01f, speed);
        LeavePlace();
        Refresh(false);
    }

    // ------------------------------------------------------------------ how its fruit are

    /// <summary>How the fruit of a spot is now.</summary>
    public SpotState StateOf(int spot) => StateAt(spot, FarmClock.Now);

    /// <summary>How the fruit of a spot is at a farm time (game hours), if nobody touches it until then.</summary>
    public SpotState StateAt(int spot, double hours)
    {
        FruitCrop c = Crop;
        if (c == null || spot < 0 || spot >= Count)
            return default;
        TakePlace();
        if (asked[spot] > Time.time)
            return default;
        return FruitGrowth.At(c, Rules, treeNumber, spot, hours, marks[spot]);
    }

    /// <summary>How the fruit of a spot was when it was last looked at: costs nothing, and is a few seconds old at most.</summary>
    public SpotState Seen(int spot) => known && spot >= 0 && spot < states.Length && asked[spot] <= Time.time ? states[spot] : StateOf(spot);

    /// <summary>How many spots have fruit to pick now.</summary>
    public int RipeCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Count; i++)
                if (Seen(i).CanBePicked)
                    n++;
            return n;
        }
    }

    /// <summary>In how many game hours the next fruit is ripe (0: there is one now; infinity: none for a long time).</summary>
    public double RipeIn()
    {
        FruitCrop c = Crop;
        if (c == null)
            return double.PositiveInfinity;
        TakePlace();
        FruitRules rules = Rules;
        double now = FarmClock.Now, first = double.PositiveInfinity;
        for (int i = 0; i < Count && first > 0.0; i++)
            first = Math.Min(first, FruitGrowth.RipeIn(c, rules, treeNumber, i, now, marks[i]));
        return first;
    }

    /// <summary>Where the fruit of a spot is in the world: on its twig, or in the grass.</summary>
    public Vector3 WorldOf(int spot)
    {
        SpotState s = Seen(spot);
        if (s.Stage != FruitStage.Fallen)
            return Fruit.WorldFruitCentre(spot, Mathf.Max(0.3f, s.Growth));
        LowPolyFruitBuilder.Body(Kind, out _, out float radius);
        return transform.TransformPoint(GroundOf(spot)) + Vector3.up * (radius * Fruit.Points[spot].Size * Mathf.Abs(transform.lossyScale.y));
    }

    private Vector3 GroundOf(int spot) => ground[spot] ??= Fruit.GroundUnder(spot);

    /// <summary>Is a player whose feet are at <paramref name="feet"/> near enough to take the fruit of a spot?</summary>
    public bool IsNear(int spot, Vector3 feet, float slack = 0f)
    {
        if (spot < 0 || spot >= Count)
            return false;
        FruitTreeSettings s = FruitTreeSettings.Instance;
        Vector3 to = WorldOf(spot) - feet;
        return new Vector2(to.x, to.z).magnitude <= s.reach + slack && to.y > -1.4f - slack && to.y <= s.reachHeight + slack;
    }

    /// <summary>Is a player at <paramref name="feet"/> near enough to its stem to shake it?</summary>
    public bool IsAtStem(Vector3 feet, float slack = 0f)
    {
        Vector3 to = transform.position - feet;
        return new Vector2(to.x, to.z).magnitude <= FruitTreeSettings.Instance.reach + slack && Mathf.Abs(to.y) <= 2.5f + slack;
    }

    // ------------------------------------------------------------------ picking (where the rules run, or a request)

    /// <summary>
    /// A player picks the fruit of a spot, from the twig or off the ground. On a client the server is asked. True when it was
    /// picked (or asked for).
    /// </summary>
    public bool Pick(PlayerInteractor by, int spot)
    {
        if (by == null || !canBePicked || !isActiveAndEnabled)
            return false;
        SpotState fruitNow = StateOf(spot);
        if (!fruitNow.CanBePicked)
            return false;
        InventoryManager bag = by.Inventory;
        if (IsAsking(by, bag))
        {
            if (!Ask(by, spot, FruitTreeRequest.Pick))
                return false;
            // It is gone at once here; if the server says no, it hangs there again.
            asked[spot] = Time.time + 1.5f;
            Refresh(true);
            NextLook = Mathf.Min(NextLook, asked[spot] + 0.05f);
            return true;
        }
        ItemSO item = Item;
        if (bag == null || !bag.IsAuthoritative || item == null)
            return false;
        double now = FarmClock.Now;
        int count = FruitGrowth.Pieces(Crop, treeNumber, spot, now);
        string called = NameOf(item, count);
        List<int> codes = null;
        if (item is IAgriProduce)
        {
            codes = new List<int>(count);
            ProduceStage stage = FruitGrowth.ProduceStageOf(fruitNow);
            float quality = FruitGrowth.Quality(fruitNow, treeNumber, spot, now);
            for (int i = 0; i < count; i++)
            {
                // (The berries of one bunch are not quite alike.)
                float q = Mathf.Clamp01(quality + 0.08f * (FruitGrowth.Chance(treeNumber, spot, 720 + i) - 0.5f));
                codes.Add(AgriItemCode.Produce(q, Mathf.Lerp(0.3f, 0.95f, q), stage, false));
            }
        }
        Vector3 at = WorldOf(spot);
        int over = bag.AddItem(item, count, codes);
        if (over >= count)
        {
            bag.ShowMessage($"No room for: {called}.");
            return false;
        }
        // (What fits takes its codes from the end of the list: the first ones are left.)
        if (over > 0)
            ItemHandler.SpawnWorldItem(item, over, codes?.GetRange(0, Mathf.Min(over, codes.Count)), at, gameObject);
        FruitBook.Write(place, new FruitMark(spot, FruitDeed.Picked, now));
        bag.ShowMessage(called, InventoryFeedback.Kind.Info);
        float experience = FruitTreeSettings.Instance.experience;
        if (experience > 0f)
            AgriKnowledge.For(by)?.Gain(AgriSkill.Botany, experience * count);
        onPicked.Invoke();
        AnyPicked?.Invoke(this, spot, item, count, by.PlayerObject);
        return true;
    }

    private static string NameOf(ItemSO item, int count)
    {
        string called = string.IsNullOrWhiteSpace(item.Name) ? ((UnityEngine.Object)item).name : item.Name;
        return count > 1 ? $"{called} ×{count}" : called;
    }

    /// <summary>Is there a point in shaking it: do ripe fruit hang on it that would fall?</summary>
    public bool CanBeShaken
    {
        get
        {
            FruitCrop c = Crop;
            if (!canBePicked || c == null || !c.falls || !FruitTreeSettings.Instance.canBeShaken || Time.time < shakenAt + FruitTreeSettings.Instance.shakeAgain)
                return false;
            for (int i = 0; i < Count; i++)
                if (Loose(Seen(i)))
                    return true;
            return false;
        }
    }

    // Only a fruit that is ripe comes off when the tree is shaken.
    private static bool Loose(in SpotState s) => s.Hangs && s.CanBePicked && s.Stage >= FruitStage.Ripe;

    /// <summary>
    /// A player shakes the tree: some of its ripe fruit fall, those out of reach and the ripest first. On a client the server is
    /// asked. True when some fell (or it was asked).
    /// </summary>
    public bool Shake(PlayerInteractor by)
    {
        if (by == null || !isActiveAndEnabled || !CanBeShaken)
            return false;
        if (IsAsking(by, by.Inventory))
        {
            if (!Ask(by, -1, FruitTreeRequest.Shake))
                return false;
            shakenAt = Time.time;
            return true;
        }
        TakePlace();
        FruitTreeSettings settings = FruitTreeSettings.Instance;
        double now = FarmClock.Now;
        float high = by.PlayerRoot.position.y + settings.reachHeight;
        var loose = new List<(int spot, float first, float ripeness)>();
        for (int i = 0; i < Count; i++)
        {
            SpotState s = StateAt(i, now);
            if (Loose(s))
                loose.Add((i, s.Ripeness + (WorldOf(i).y > high ? 1f : 0f) + 0.1f * FruitGrowth.Chance(treeNumber, i, (int)(now * 10.0) % 100000), s.Ripeness));
        }
        if (loose.Count == 0)
            return false;
        loose.Sort((a, b) => b.first.CompareTo(a.first));
        var fallen = new List<FruitMark>();
        for (int i = 0; i < loose.Count && i < settings.shakeFruit; i++)
            fallen.Add(new FruitMark(loose[i].spot, FruitDeed.Shaken, now, loose[i].ripeness));
        shakenAt = Time.time;
        FruitBook.Write(place, fallen);
        AnyShaken?.Invoke(this, fallen.Count, by.PlayerObject);
        return true;
    }

    // Does this machine only ask (a client), rather than decide?
    private static bool IsAsking(PlayerInteractor by, InventoryManager bag) =>
        bag != null ? bag.NetRole == InventoryNetRole.OwnerClient : !NetAuthority.RunsRules(by.PlayerObject);

    internal bool Ask(PlayerInteractor by, int spot, FruitTreeRequest what)
    {
        for (int r = 0; r < Relays.Count; r++)
            if (Relays[r] != null && Relays[r].Ask(this, by, spot, what))
                return true;
        return false;
    }

    // ------------------------------------------------------------------ where it stands

    private void OnEnable()
    {
        if (Application.isPlaying)
            FruitTreeDirector.Add(this);
    }

    private void OnDisable()
    {
        FruitTreeDirector.Remove(this);
        // Switched off because its chunk is far away (not because it goes): nobody sees fruit from there.
        if (Application.isPlaying && gameObject.activeInHierarchy && Fruit != null)
            Fruit.Rest();
        LeavePlace();
    }

    /// <summary>The terrain put it somewhere else (its chunk was built with a used tree).</summary>
    public void OnTakenFromPool()
    {
        LeavePlace();
        if (Fruit != null)
            Fruit.Rest();
        if (isActiveAndEnabled)
            FruitTreeDirector.Add(this);
    }

    public void OnReturnedToPool()
    {
        FruitTreeDirector.Remove(this);
        LeavePlace();
    }

    private void LeavePlace()
    {
        placed = false;
        known = false;
        shakenAt = float.NegativeInfinity;
        NextLook = 0f;
        Sight = FruitSight.Unknown;
    }

    private void TakePlace()
    {
        int count = Count;
        if (placed && states.Length == count)
            return;
        placed = true;
        known = false;
        place = FruitPlace.Of(gameObject.scene.name, transform.position, Kind);
        treeNumber = number != 0 ? number : place.Number;
        states = new SpotState[count];
        looks = new FruitLook[count];
        marks = new FruitMark?[count];
        asked = new float[count];
        ground = new Vector3?[count];
        ReadMarks();
    }

    private void ReadMarks()
    {
        Array.Clear(marks, 0, marks.Length);
        Marks.Clear();
        FruitBook.Read(place, Marks);
        foreach (FruitMark m in Marks)
            if (m.Spot >= 0 && m.Spot < marks.Length)
                marks[m.Spot] = m;
    }

    // ------------------------------------------------------------------ what is seen (the director says when)

    internal FruitSight Sight;
    internal float NextLook;
    // The director's list keeps these (see FruitTreeDirector).
    internal int Index = -1;
    internal bool IsNew;
    internal FruitPlace? ListedAs;

    /// <summary>Something was done to it (or everything may be different): it is looked at again.</summary>
    internal void Reread()
    {
        if (!placed)
            return;
        double now = FarmClock.Now;
        FruitMark?[] before = known ? (FruitMark?[])marks.Clone() : null;
        ReadMarks();
        if (before != null)
        {
            Vector3 where = Vector3.zero;
            FruitDeed deed = default;
            int fresh = 0;
            for (int i = 0; i < marks.Length; i++)
            {
                if (!marks[i].HasValue)
                    continue;
                asked[i] = 0f;
                FruitMark m = marks[i].Value;
                if (Math.Abs(now - m.At) > 0.5 || before[i].HasValue && before[i].Value.At >= m.At)
                    continue;
                where += WorldOf(i);
                deed = m.Deed;
                fresh++;
            }
            if (fresh > 0)
                Rustled?.Invoke(this, where / fresh, deed);
        }
        if (Sight == FruitSight.Near || Sight == FruitSight.Middle)
            Refresh(true);
    }

    /// <summary>
    /// Works out how every fruit is now and shows it. <paramref name="seen"/>: somebody was watching it since the last time, so a
    /// fruit that has come off in the meantime is seen falling.
    /// </summary>
    internal void Refresh(bool seen)
    {
        FruitCrop c = Crop;
        LowPolyTreeFruit drawing = Fruit;
        if (c == null || drawing == null)
            return;
        TakePlace();
        FruitRules rules = Rules;
        double now = FarmClock.Now;
        bool draw = Application.isPlaying && !NetAuthority.IsHeadless && Sight != FruitSight.Far;
        for (int i = 0; i < states.Length; i++)
        {
            FruitStage before = states[i].Stage;
            SpotState s = asked[i] > Time.time ? default : FruitGrowth.At(c, rules, treeNumber, i, now, marks[i]);
            states[i] = s;
            if (!draw)
                continue;
            looks[i] = s.Look(s.Stage == FruitStage.Fallen ? GroundOf(i) : Vector3.zero);
            if (seen && known && s.Stage == FruitStage.Fallen && before >= FruitStage.Green && before <= FruitStage.Overripe)
                drawing.Fall(i, looks[i]);
        }
        known = true;
        if (!draw)
            return;
        drawing.Show(looks);
        TreeFoliage wears = FruitGrowth.Wears(c, rules, treeNumber, now, drawing.HasFoliage, FruitTreeSettings.Instance.snowInWinter);
        if (wears != drawing.Foliage)
            drawing.ShowFoliage(wears);
    }

    /// <summary>What a hand could do here from <paramref name="feet"/>: is any fruit near enough, or the stem?</summary>
    internal bool IsWithin(Vector3 feet, float distance)
    {
        Vector3 stem = transform.position - feet;
        if (new Vector2(stem.x, stem.z).sqrMagnitude <= distance * distance)
            return true;
        for (int i = 0; i < Count; i++)
        {
            Vector3 to = Fruit.WorldPoint(i) - feet;
            if (new Vector2(to.x, to.z).sqrMagnitude <= distance * distance)
                return true;
        }
        return false;
    }
}

/// <summary>How well the players of this machine see a fruit tree.</summary>
internal enum FruitSight : byte
{
    Unknown,
    /// <summary>Close by: its fruit as finely as the tree is made.</summary>
    Near,
    /// <summary>In sight: simple fruit.</summary>
    Middle,
    /// <summary>Too far to see any.</summary>
    Far,
}
