using System;
using System.Collections.Generic;
using GameNet;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>What a player wants of loose things in a network session.</summary>
public enum LooseThingsRequest : byte
{
    /// <summary>What is still there?</summary>
    Look,
    Take,
}

/// <summary>Carries what a client's player takes to the server (dungeons and the network layer add one to <see cref="LooseThings.Relays"/>).</summary>
public interface ILooseThingsRelay
{
    /// <summary>Asks the server. False when this relay cannot name the object (the next one is tried).</summary>
    bool Ask(LooseThings things, PlayerInteractor by, int thing, LooseThingsRequest what);
}

/// <summary>
/// Things that lie loose on something - the mugs and the bread on a table, the bottles of a rack, the mushrooms on a stone - and can be
/// taken one by one: look at one and press Interact. It goes into the bag as a real item (coins go into the wallet), and it is gone from
/// where it was. What grows can come back in time.
/// <para>What they are is the same on every machine for the same seed. The built-in models know what lies on them; on a model of your
/// own, list its things here, each with the object that disappears.</para>
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Loose Things")]
public class LooseThings : MonoBehaviour, IInteractable, ISelfRelayedInteractable, IInteractionAnchor, IPooledTerrainObject
{
    /// <summary>One of the things.</summary>
    [Serializable]
    public sealed class Place
    {
        [Tooltip("What lies there: an everyday thing (bread, candle), something that may turn out to be this or that (jar, bottle, flask), or any item of the game by its id (ingredient:sage_leaves).")]
        public string thing = "";
        [Tooltip("Or an item of your own.")]
        public ItemSO item;
        [Tooltip("How many are taken at once.")]
        [Min(1)] public int count = 1;
        [Tooltip("The object that disappears when it is taken (this one or one below it). Empty = nothing does.")]
        public GameObject shows;
        [Tooltip("Where it is, for aiming at it (in this object's space). Size 0 = the size of what disappears.")]
        public Bounds where;
        [Tooltip("It grows there: it comes back after Grows Back Seconds.")]
        public bool grows;
        /// <summary>Of a built-in model: which part of its mesh it is.</summary>
        [HideInInspector] public PropPiece piece;
    }

    /// <summary>A light that comes from some of the things: it goes out with them.</summary>
    [Serializable]
    public sealed class Glow
    {
        public GameObject light;
        [Tooltip("How much of it comes from each of the things (in their order).")]
        public List<float> shares = new List<float>();
    }

    /// <summary>A collider that is in the way only as long as some of the things are there: a bucket on the floor.</summary>
    [Serializable]
    public sealed class Block
    {
        public Collider collider;
        [Tooltip("The numbers of the things (in their order).")]
        public List<int> things = new List<int>();
    }

    [Tooltip("What lies here.")]
    [SerializeField] private List<Place> places = new List<Place>();
    [Tooltip("Another number, other finds in the jars and bottles. 0 = made from where it stands.")]
    [SerializeField] private int seed;

    [Header("Using it")]
    [Tooltip("Players may take the things along.")]
    [SerializeField] private bool canBeTaken = true;
    [Tooltip("How close the player must be to a thing (metres).")]
    [SerializeField, Min(0.5f)] private float range = 2.4f;
    [Tooltip("When several things are near, the highest number is chosen first.")]
    [SerializeField] private int priority = -1;
    [Tooltip("The word in the prompt (for what grows: Gather).")]
    [SerializeField] private string verb = "Take";
    [Tooltip("What grows comes back after this many seconds (0 = never).")]
    [SerializeField, Min(0f)] private float growsBackSeconds;
    [Tooltip("A line is drawn round the thing that is looked at.")]
    [SerializeField] private bool outline = true;
    [SerializeField] private Color outlineColor = new Color(1f, 0.86f, 0.52f);

    [Space]
    [Tooltip("Somebody takes something (offline and on the server).")]
    [SerializeField] private UnityEvent onTaken = new UnityEvent();

    [SerializeField, HideInInspector] private MeshFilter model;
    [SerializeField, HideInInspector] private List<PaintFinish> finishes = new List<PaintFinish>();
    [SerializeField, HideInInspector] private List<Glow> glows = new List<Glow>();
    [SerializeField, HideInInspector] private List<Collider> aims = new List<Collider>();
    [SerializeField, HideInInspector] private List<Block> blocks = new List<Block>();

    /// <summary>Where a client's wishes go, in this order.</summary>
    public static readonly List<ILooseThingsRelay> Relays = new List<ILooseThingsRelay>();

    /// <summary>Something was taken, or has grown again (offline and on the server): the object and the thing's number (-1 = several).</summary>
    public static event Action<LooseThings, int> Changed;

    /// <summary>
    /// A player took something (offline and on the server): the object, the thing's number (see <see cref="ItemAt"/>: null = coins, and
    /// <see cref="Places"/>) and the player. For quests, sounds, statistics.
    /// </summary>
    public static event Action<LooseThings, int, GameObject> AnyTaken;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Relays.Clear();
        Changed = null;
        AnyTaken = null;
        kept.Clear();
    }

    // ------------------------------------------------------------------ what there is

    // What a place turned out to be.
    private struct Chosen
    {
        /// <summary>Can it be taken at all?</summary>
        public bool Real;
        public string Id;
        public ItemSO Item;
        public string Name;
    }

    private Chosen[] chosen;
    private bool[] gone;
    private float[] goneAt;
    private int left;
    private float share = 1f;
    private float money = 1f;
    private bool things = true, plants = true;
    // Was anything ever hidden here (else everything is still as it was made)?
    private bool touched;

    public UnityEvent OnTaken => onTaken;
    public IReadOnlyList<Place> Places => places;
    public bool CanBeTaken => canBeTaken;
    /// <summary>The number that decides what is in the jars (0 = it is made from where it stands).</summary>
    public int FixedSeed => seed;
    public float GrowsBackSeconds => growsBackSeconds;

    /// <summary>How many things lie here when none is taken (those nobody can take count too: their numbers are their places).</summary>
    public int Count => places.Count;

    /// <summary>How many can still be taken.</summary>
    public int Left
    {
        get
        {
            Arrange();
            return canBeTaken ? left : 0;
        }
    }

    /// <summary>Is this number a thing that can still be taken?</summary>
    public bool Has(int i)
    {
        Arrange();
        return canBeTaken && i >= 0 && i < places.Count && chosen[i].Real && !gone[i];
    }

    /// <summary>The item a thing is (null = coins, or there is no such thing).</summary>
    public ItemSO ItemAt(int i)
    {
        Arrange();
        if (i < 0 || i >= places.Count || !chosen[i].Real)
            return null;
        if (chosen[i].Item == null && !Goods.IsMoney(chosen[i].Id))
        {
            chosen[i].Item = Goods.Item(chosen[i].Id);
            if (chosen[i].Item == null)
            {   // (No such item in this project: it stays where it is.)
                Debug.LogWarning($"[Loose Things] '{name}': there is no item '{chosen[i].Id}' for '{places[i].thing}'. See Tools > SimpleMovements > Inventory > Everyday Things.", this);
                chosen[i].Real = false;
                if (!gone[i])
                    left--;
            }
        }
        return chosen[i].Item;
    }

    /// <summary>The name of a thing, as the prompt says it.</summary>
    public string NameAt(int i)
    {
        Arrange();
        if (i < 0 || i >= places.Count || !chosen[i].Real)
            return "";
        if (chosen[i].Name != null)
            return chosen[i].Name;
        int count = Mathf.Max(1, places[i].count);
        if (Goods.IsMoney(chosen[i].Id))
        {
            int coins = Coins(i);
            return chosen[i].Name = $"{coins} {Goods.MoneyName(chosen[i].Id, coins)}";
        }
        // (By its id if possible: its item, with its picture and model, is only made when somebody takes it.)
        string called = chosen[i].Item == null ? Goods.NameOf(chosen[i].Id) : string.IsNullOrWhiteSpace(chosen[i].Item.Name) ? ((UnityEngine.Object)chosen[i].Item).name : chosen[i].Item.Name;
        if (string.IsNullOrEmpty(called))
        {
            ItemAt(i);   // (says that there is no such item)
            return "";
        }
        return chosen[i].Name = count > 1 ? $"{called} ×{count}" : called;
    }

    private int Coins(int i) => Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(1, places[i].count) * money));

    private uint Seed
    {
        get
        {
            if (seed != 0)
                return unchecked((uint)seed);
            Vector3 p = transform.position;
            return BookDice.Mix(BookDice.Mix((uint)Mathf.RoundToInt(p.x * 10f), (uint)Mathf.RoundToInt(p.y * 10f)), (uint)Mathf.RoundToInt(p.z * 10f)) | 1u;
        }
    }

    private void Arrange()
    {
        if (chosen != null && chosen.Length == places.Count)
            return;
        chosen = new Chosen[places.Count];
        gone = new bool[places.Count];
        goneAt = new float[places.Count];
        left = 0;
        uint own = Seed;
        for (int i = 0; i < places.Count; i++)
        {
            Place p = places[i];
            uint number = BookDice.Mix(own, (uint)i + 0x5468u);
            if (!(p.grows ? plants : things))
                continue;
            if (p.item != null)
                chosen[i] = new Chosen { Real = true, Id = "", Item = p.item };
            else if (!string.IsNullOrWhiteSpace(p.thing) && Goods.Choose(Goods.Thing(p.thing), p.thing, number, out string id, out ItemSO item))
                chosen[i] = new Chosen { Real = true, Id = id, Item = item };
            if (!chosen[i].Real)
                continue;
            // (Others were here before.)
            if (share < 1f && new BookDice(number, 0x4C656674u).Value() >= share)
                gone[i] = true;
            else
                left++;
        }
    }

    // ------------------------------------------------------------------ set up by code

    /// <summary>
    /// Fills a new component (a model made by code): what lies there, the mesh it is a part of with the finishes of its sub-meshes, the lights that
    /// go out with it, the colliders that only exist for aiming at it, and those that go with the things in them.
    /// </summary>
    public void Build(List<Place> what, MeshFilter mesh, IEnumerable<PaintFinish> itsFinishes, List<Glow> lights = null, IEnumerable<Collider> onlyForAiming = null, List<Block> inTheWay = null)
    {
        places = what ?? new List<Place>();
        model = mesh;
        finishes = itsFinishes != null ? new List<PaintFinish>(itsFinishes) : new List<PaintFinish>();
        glows = lights ?? new List<Glow>();
        aims = onlyForAiming != null ? new List<Collider>(onlyForAiming) : new List<Collider>();
        blocks = inTheWay ?? new List<Block>();
        chosen = null;
    }

    /// <summary>
    /// Says how it is used here (a dungeon, your own code): <paramref name="newSeed"/> decides what is in the jars (0 = from its place),
    /// <paramref name="takeThings"/> and <paramref name="takePlants"/> whether players may take what lies here and gather what grows here,
    /// <paramref name="there"/> how many of the things are there (1 = all), <paramref name="coins"/> how much money there is (1 = as built in),
    /// <paramref name="growsBack"/> after how many seconds what grows comes back. Everything is there again afterwards.
    /// </summary>
    public void Setup(int newSeed, bool takeThings = true, bool takePlants = true, float there = 1f, float coins = 1f, float? growsBack = null)
    {
        seed = newSeed;
        things = takeThings;
        plants = takePlants;
        share = Mathf.Clamp01(there);
        money = Mathf.Max(0f, coins);
        if (growsBack.HasValue)
            growsBackSeconds = Mathf.Max(0f, growsBack.Value);
        WasSetUp = true;
        Restock();
    }

    /// <summary>Was it set up by code (rather than being as it is in its prefab)?</summary>
    public bool WasSetUp { get; private set; }

    /// <summary>Another word in the prompt.</summary>
    public void SetVerb(string word)
    {
        if (!string.IsNullOrWhiteSpace(word))
            verb = word;
    }

    /// <summary>Puts everything back.</summary>
    public void Restock()
    {
        CancelInvoke();
        chosen = null;
        aimFrame = -1;
        aimed = -1;
        Show();
    }

    // ------------------------------------------------------------------ what is gone

    /// <summary>What is gone, a bit each (a network session sends it).</summary>
    public byte[] State()
    {
        Arrange();
        var bits = new byte[(gone.Length + 7) / 8];
        bool any = false;
        for (int i = 0; i < gone.Length; i++)
            if (gone[i])
            {
                bits[i >> 3] |= (byte)(1 << (i & 7));
                any = true;
            }
        return any ? bits : Array.Empty<byte>();
    }

    /// <summary>Shows what the server says is gone.</summary>
    public void Apply(byte[] state)
    {
        Arrange();
        bool any = false;
        left = 0;
        for (int i = 0; i < gone.Length; i++)
        {
            bool now = state != null && i >> 3 < state.Length && (state[i >> 3] & (1 << (i & 7))) != 0;
            any |= now != gone[i];
            gone[i] = now;
            if (!now && chosen[i].Real)
                left++;
        }
        if (any)
            Show();
    }

    /// <summary>For each thing that players took: its number and for how many seconds it has been gone (a place that is remembered: a cave).</summary>
    public List<KeyValuePair<int, float>> Remember()
    {
        Arrange();
        var list = new List<KeyValuePair<int, float>>();
        for (int i = 0; i < gone.Length; i++)
            if (gone[i] && goneAt[i] != 0f)
                list.Add(new KeyValuePair<int, float>(i, Mathf.Max(0f, Time.time - goneAt[i])));
        return list;
    }

    /// <summary>Takes away what was gone at an earlier visit; what grows has gone on growing.</summary>
    public void Recall(IEnumerable<KeyValuePair<int, float>> remembered)
    {
        Arrange();
        bool any = false;
        foreach (KeyValuePair<int, float> r in remembered)
        {
            if (r.Key < 0 || r.Key >= gone.Length || gone[r.Key] || (places[r.Key].grows && growsBackSeconds > 0f && r.Value >= growsBackSeconds))
                continue;
            // (It may have gone before this session began: then its time is less than 0.)
            float at = Time.time - r.Value;
            gone[r.Key] = true;
            goneAt[r.Key] = at != 0f ? at : -0.001f;
            if (chosen[r.Key].Real)
                left--;
            any = true;
        }
        if (!any)
            return;
        Show();
        GrowLater();
        Keep();
        Changed?.Invoke(this, -1);
    }

    private void Gone(int i, bool now)
    {
        if (gone[i] == now)
            return;
        gone[i] = now;
        goneAt[i] = now ? (Time.time != 0f ? Time.time : 0.001f) : 0f;
        left += now ? -1 : 1;
        Show();
        Keep();
        Changed?.Invoke(this, i);
    }

    // ------------------------------------------------------------------ places that come and go

    // The chunks of an endless world are taken down behind the players and built again before them, scenes are left and entered: what was
    // taken there is kept by its place, as long as the game runs. (Dungeons and caves set their things up and keep it themselves.)
    private struct Kept
    {
        public List<KeyValuePair<int, float>> Gone;
        public float At;
    }

    private const int MostKept = 4096;
    private static readonly Dictionary<(string scene, Vector3Int at), Kept> kept = new Dictionary<(string, Vector3Int), Kept>();
    private (string scene, Vector3Int at)? place;

    private void Start() => ComeBack();

    /// <summary>Takes away what was taken from this place before.</summary>
    private void ComeBack()
    {
        place = null;
        if (WasSetUp || !NetAuthority.IsServer)
            return;
        place = (gameObject.scene.name ?? "", Vector3Int.RoundToInt(transform.position * 10f));
        if (!kept.TryGetValue(place.Value, out Kept before))
            return;
        float since = Mathf.Max(0f, Time.time - before.At);
        var gone = new List<KeyValuePair<int, float>>(before.Gone.Count);
        foreach (KeyValuePair<int, float> g in before.Gone)
            gone.Add(new KeyValuePair<int, float>(g.Key, g.Value + since));
        Recall(gone);
    }

    /// <summary>Remembers what is gone from this place now.</summary>
    private void Keep()
    {
        if (place == null || WasSetUp)
            return;
        List<KeyValuePair<int, float>> gone = Remember();
        if (gone.Count == 0)
        {
            kept.Remove(place.Value);
            return;
        }
        if (kept.Count >= MostKept && !kept.ContainsKey(place.Value))
        {
            // (What was taken longest ago is forgotten.)
            (string, Vector3Int) oldest = default;
            float first = float.MaxValue;
            foreach (KeyValuePair<(string, Vector3Int), Kept> k in kept)
                if (k.Value.At < first)
                {
                    first = k.Value.At;
                    oldest = k.Key;
                }
            kept.Remove(oldest);
        }
        kept[place.Value] = new Kept { Gone = gone, At = Time.time };
    }

    /// <summary>The object stands somewhere else now (a chunk of the endless world used it again).</summary>
    public void OnTakenFromPool()
    {
        Restock();
        ComeBack();
    }

    public void OnReturnedToPool()
    {
        place = null;
        CancelInvoke();
    }

    // ------------------------------------------------------------------ what grows comes back

    private void GrowLater()
    {
        CancelInvoke(nameof(Grow));
        if (growsBackSeconds <= 0f || !Application.isPlaying)
            return;
        float next = float.MaxValue;
        for (int i = 0; i < gone.Length; i++)
            if (gone[i] && goneAt[i] != 0f && places[i].grows)
                next = Mathf.Min(next, goneAt[i] + growsBackSeconds - Time.time);
        if (next < float.MaxValue)
            Invoke(nameof(Grow), Mathf.Max(0.1f, next));
    }

    private void Grow()
    {
        for (int i = 0; i < gone.Length; i++)
            if (gone[i] && goneAt[i] != 0f && places[i].grows && Time.time - goneAt[i] >= growsBackSeconds - 0.05f)
                Gone(i, false);
        GrowLater();
    }

    // ------------------------------------------------------------------ taking (where the rules run, or a request)

    /// <summary>A player takes a thing. On a client the server is asked. True when it was taken (or asked for).</summary>
    public bool Take(PlayerInteractor by, int i)
    {
        if (by == null || !Has(i))
            return false;
        InventoryManager bag = by.Inventory;
        if (bag != null ? bag.NetRole == InventoryNetRole.OwnerClient : !NetAuthority.RunsRules(by.PlayerObject))
            return Ask(by, i, LooseThingsRequest.Take);
        if (bag == null || !bag.IsAuthoritative)
            return false;
        if (Goods.IsMoney(chosen[i].Id))
        {
            int coins = Coins(i);
            if (!Goods.Pay(bag, chosen[i].Id, coins, out int worth))
            {
                bag.ShowMessage("Your purse is full.");
                return false;
            }
            CurrencyWallet wallet = CurrencyWallet.For(bag);
            bag.ShowMessage($"{coins} {Goods.MoneyName(chosen[i].Id, coins)}: +{worth} {(wallet != null && wallet.DefaultCurrency != null ? wallet.DefaultCurrency.Symbol : "")}".TrimEnd(), InventoryFeedback.Kind.Info);
        }
        else
        {
            ItemSO item = ItemAt(i);
            if (item == null)
                return false;
            int count = Mathf.Max(1, places[i].count), over = bag.AddItem(item, count);
            if (over >= count)
            {
                bag.ShowMessage($"No room for: {NameAt(i)}.");
                return false;
            }
            if (over > 0)
                ItemHandler.SpawnWorldItem(item, over, null, WorldOf(i) + Vector3.up * 0.1f, gameObject);
            bag.ShowMessage(NameAt(i), InventoryFeedback.Kind.Info);
        }
        Gone(i, true);
        if (places[i].grows)
            GrowLater();
        onTaken.Invoke();
        AnyTaken?.Invoke(this, i, by.PlayerObject);
        return true;
    }

    private bool Ask(PlayerInteractor by, int i, LooseThingsRequest what)
    {
        for (int r = 0; r < Relays.Count; r++)
            if (Relays[r] != null && Relays[r].Ask(this, by, i, what))
                return true;
        return false;
    }

    /// <summary>Is a player at <paramref name="position"/> near enough to take a thing (the server's check of a client's wish)?</summary>
    public bool IsNear(int i, Vector3 position, float slack)
    {
        if (i < 0 || i >= places.Count)
            return false;
        Vector3 to = WorldOf(i) - position;
        // (From under one's feet to as high as an arm can reach.)
        return new Vector2(to.x, to.z).magnitude <= range + slack && to.y > -1.6f - slack && to.y < 2.5f + slack;
    }

    // ------------------------------------------------------------------ where they are

    /// <summary>Where a thing is, in this object's space.</summary>
    public Bounds BoundsOf(int i)
    {
        Place p = places[i];
        if (p.where.size != Vector3.zero)
            return p.where;
        if (p.piece != null && !p.piece.IsEmpty)
            return p.piece.bounds;
        if (p.shows != null)
        {
            Bounds all = default;
            bool any = false;
            foreach (Renderer r in p.shows.GetComponentsInChildren<Renderer>(true))
            {
                Bounds b = r.localBounds;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 at = transform.InverseTransformPoint(r.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((c & 1) * 2 - 1, (c & 2) - 1, (c >> 1 & 2) - 1))));
                    if (any)
                        all.Encapsulate(at);
                    else
                        all = new Bounds(at, Vector3.zero);
                    any = true;
                }
            }
            if (any)
                return p.where = all;
        }
        return new Bounds(p.where.center, Vector3.one * 0.15f);
    }

    /// <summary>Where a thing is in the world.</summary>
    public Vector3 WorldOf(int i) => transform.TransformPoint(BoundsOf(i).center);

    // ------------------------------------------------------------------ which one is looked at

    private int aimed = -1, aimFrame = -1;
    private Transform point;
    private Vector3 prompt, sight;
    private PlayerInteractor reader;

    /// <summary>The thing this machine's player looks at (-1 = none).</summary>
    public int Aimed
    {
        get
        {
            Aim();
            return aimed;
        }
    }

    private static PlayerInteractor Local()
    {
        IReadOnlyList<PlayerInteractor> all = PlayerInteractor.All;
        for (int i = 0; i < all.Count; i++)
            if (all[i] != null && all[i].isActiveAndEnabled && NetAuthority.IsLocallyControlled(all[i].PlayerObject))
                return all[i];
        return null;
    }

    private void Aim()
    {
        if (aimFrame == Time.frameCount)
            return;
        aimFrame = Time.frameCount;
        Arrange();
        PlayerInteractor by = reader != null ? reader : Local();
        int best = -1;
        if (by != null && Left > 0)
        {
            Camera cam = by.Camera;
            if (cam != null)
            {
                if (Mouse.current != null)
                    best = Nearest(cam.ScreenPointToRay(Mouse.current.position.ReadValue()), 0.16f);
                if (best < 0)
                    best = Nearest(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), 0.6f);
            }
            // (Only what can be reached: a long table has two ends.)
            if (best < 0 || !IsNear(best, by.PlayerRoot.position, 0f))
                best = NearestTo(by.PlayerRoot.position);
            best = Uppermost(best);
        }
        aimed = best;
        if (point == null)
        {
            var go = new GameObject("Point") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            point = go.transform;
        }
        if (aimed < 0)
        {
            point.localPosition = Vector3.zero;
            prompt = sight = transform.position + Vector3.up * 0.5f;
        }
        else
        {
            Bounds b = BoundsOf(aimed);
            point.localPosition = b.center;
            prompt = transform.TransformPoint(new Vector3(b.center.x, b.max.y, b.center.z));
            // The side of it that faces the player's eyes: it may stand in something solid.
            Vector3 eyes = by.PlayerRoot.position + Vector3.up * 1.6f;
            b.Expand(0.06f);
            sight = transform.TransformPoint(b.ClosestPoint(transform.InverseTransformPoint(eyes)));
        }
        if (reader != null)
            Outline(aimed);
    }

    /// <summary>The thing a ray points at, else the one it passes nearest to, within <paramref name="reach"/> metres.</summary>
    private int Nearest(Ray ray, float reach)
    {
        var from = new Ray(transform.InverseTransformPoint(ray.origin), transform.InverseTransformDirection(ray.direction));
        int hit = -1, near = -1;
        float first = float.MaxValue, closest = reach;
        for (int i = 0; i < places.Count; i++)
        {
            if (!Has(i))
                continue;
            Bounds b = BoundsOf(i);
            float along = Vector3.Dot(b.center - from.origin, from.direction);
            if (along < 0f)
                continue;
            b.Expand(0.02f);
            if (b.IntersectRay(from, out float at) && at < first)
            {
                first = at;
                hit = i;
            }
            float away = (from.origin + from.direction * along - b.ClosestPoint(from.origin + from.direction * along)).magnitude;
            if (away < closest)
            {
                closest = away;
                near = i;
            }
        }
        return hit >= 0 ? hit : near;
    }

    /// <summary>What lies on top of a thing is taken first: the apple before the basket, the upper log before the lower.</summary>
    private int Uppermost(int i)
    {
        for (int step = 0; step < 12 && i >= 0; step++)
        {
            Bounds under = BoundsOf(i);
            int on = -1;
            float highest = under.center.y;
            for (int k = 0; k < places.Count; k++)
            {
                if (k == i || !Has(k))
                    continue;
                Bounds b = BoundsOf(k);
                if (b.center.y <= highest || b.min.y > under.max.y + 0.03f || b.min.y < under.min.y + under.size.y * 0.3f - 0.01f)
                    continue;
                float x = Mathf.Min(b.max.x, under.max.x) - Mathf.Max(b.min.x, under.min.x), z = Mathf.Min(b.max.z, under.max.z) - Mathf.Max(b.min.z, under.min.z);
                if (x <= 0f || z <= 0f || x * z < 0.25f * Mathf.Min(b.size.x * b.size.z, under.size.x * under.size.z))
                    continue;
                highest = b.center.y;
                on = k;
            }
            if (on < 0)
                return i;
            i = on;
        }
        return i;
    }

    private int NearestTo(Vector3 world)
    {
        int best = -1;
        float closest = float.MaxValue;
        for (int i = 0; i < places.Count; i++)
        {
            if (!Has(i))
                continue;
            Vector3 to = WorldOf(i) - world;
            to.y *= 0.3f;
            if (to.sqrMagnitude >= closest)
                continue;
            closest = to.sqrMagnitude;
            best = i;
        }
        return best;
    }

    // ------------------------------------------------------------------ IInteractable

    public string InteractionName
    {
        get
        {
            Aim();
            return aimed >= 0 ? NameAt(aimed) : "";
        }
    }

    public string InteractionVerb
    {
        get
        {
            Aim();
            return aimed >= 0 && places[aimed].grows && verb == "Take" ? "Gather" : verb;
        }
    }

    public Transform InteractionPoint
    {
        get
        {
            Aim();
            return point != null ? point : transform;
        }
    }

    public float InteractionRange => range;
    public int InteractionPriority => priority;
    public float HoldDuration => 0f;
    // (With a crosshair, a click is a blow: nobody wants to pick up a spoon in the middle of a fight.)
    public bool AllowsClick => Cursor.lockState != CursorLockMode.Locked;

    public Vector3 PromptPoint
    {
        get
        {
            Aim();
            return prompt;
        }
    }

    public Vector3 SightPoint
    {
        get
        {
            Aim();
            return sight;
        }
    }

    public bool CanInteract(PlayerInteractor interactor, out string reason)
    {
        reason = "";
        if (!isActiveAndEnabled || Aimed < 0)
            return false;
        // (Its item is looked up now: a thing without one is nothing to take.)
        if (NameAt(aimed).Length == 0)
        {
            aimFrame = -1;
            return false;
        }
        if (interactor != null && interactor.Inventory == null)
        {
            reason = "No inventory";
            return false;
        }
        return true;
    }

    public void Interact(PlayerInteractor interactor)
    {
        if (interactor == null || !NetAuthority.IsLocallyControlled(interactor.PlayerObject))
            return;
        Aim();
        if (aimed >= 0)
            Take(interactor, aimed);
        aimFrame = -1;
    }

    public void OnFocusChanged(PlayerInteractor interactor, bool focused)
    {
        if (interactor == null || !NetAuthority.IsLocallyControlled(interactor.PlayerObject))
            return;
        if (focused && reader != interactor && !NetAuthority.RunsRules(interactor.PlayerObject))
            Ask(interactor, 0, LooseThingsRequest.Look);
        reader = focused ? interactor : null;
        aimFrame = -1;
        if (!focused)
            Outline(-1);
    }

    // ------------------------------------------------------------------ what is seen

    private Mesh whole, own;
    private static readonly List<int> Corners = new List<int>();
    private static readonly List<Vector2Int> Holes = new List<Vector2Int>();

    /// <summary>Shows what is there and nothing else.</summary>
    private void Show()
    {
        if (this == null)
            return;
        Outline(-1);
        aimFrame = -1;
        bool started = chosen != null;
        // (Nothing left to take: whatever is behind it can be aimed at again.)
        bool any = canBeTaken && (!started || left > 0);
        foreach (Collider c in aims)
            if (c != null)
                c.enabled = any;
        if (enabled != any)
            enabled = any;
        if (!started && share >= 1f && !touched)
            return;
        Arrange();
        foreach (bool g in gone)
            touched |= g;
        for (int i = 0; i < places.Count; i++)
            if (places[i].shows != null)
                Shown(places[i].shows, !gone[i]);
        foreach (Glow g in glows)
        {
            if (g == null || g.light == null)
                continue;
            float rest = 1f;
            for (int i = 0; i < g.shares.Count && i < gone.Length; i++)
                if (gone[i])
                    rest -= g.shares[i];
            g.light.SetActive(rest > 0.3f);
        }
        foreach (Block b in blocks)
            if (b != null && b.collider != null)
                b.collider.enabled = b.things.Count == 0 || b.things.Exists(i => i < 0 || i >= gone.Length || !gone[i]);
        if (!NetAuthority.IsHeadless)
            Cut();
    }

    private void Shown(GameObject what, bool on)
    {
        if (what != gameObject)
        {
            if (what.activeSelf != on)
                what.SetActive(on);
            return;
        }
        // This very object: it stays (others may still ask about it), but nobody sees it or runs into it.
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            r.enabled = on;
        foreach (Collider c in GetComponentsInChildren<Collider>(true))
            if (!aims.Contains(c))
                c.enabled = on;
        foreach (Light l in GetComponentsInChildren<Light>(true))
            l.enabled = on;
    }

    /// <summary>The model without the parts that are gone: the same mesh without their triangles.</summary>
    private void Cut()
    {
        if (model == null)
            return;
        if (whole == null)
            whole = model.sharedMesh;
        if (whole == null)
            return;
        bool any = false;
        for (int i = 0; i < places.Count; i++)
            any |= gone[i] && places[i].piece != null && !places[i].piece.IsEmpty;
        if (!any)
        {
            model.sharedMesh = whole;
            return;
        }
        if (!whole.isReadable)
        {
            Debug.LogWarning($"[Loose Things] The mesh of '{name}' cannot be read (Read/Write is off): what is taken stays to be seen.", this);
            return;
        }
        if (own == null)
        {
            own = Instantiate(whole);
            own.name = whole.name;
            own.hideFlags = HideFlags.DontSave;
        }
        for (int s = 0; s < whole.subMeshCount && s < finishes.Count; s++)
        {
            int finish = (int)finishes[s];
            Holes.Clear();
            for (int i = 0; i < places.Count; i++)
                if (gone[i] && places[i].piece != null && !places[i].piece.IsEmpty && places[i].piece.end[finish] > places[i].piece.first[finish])
                    Holes.Add(new Vector2Int(places[i].piece.first[finish], places[i].piece.end[finish]));
            Holes.Sort((a, b) => a.x.CompareTo(b.x));
            whole.GetTriangles(Corners, s);
            for (int h = Holes.Count - 1; h >= 0; h--)
                Corners.RemoveRange(Holes[h].x, Mathf.Min(Holes[h].y, Corners.Count) - Holes[h].x);
            own.SetTriangles(Corners, s, false);
        }
        own.bounds = whole.bounds;
        model.sharedMesh = own;
    }

    // ------------------------------------------------------------------ a line round what is looked at

    private MeshFilter line;
    private int lined = -1;
    private static readonly List<Vector3> Points = new List<Vector3>(), Normals = new List<Vector3>(), Shell = new List<Vector3>(), ShellNormals = new List<Vector3>();
    private static readonly List<Vector2> ShellUVs = new List<Vector2>();
    private static readonly List<int> ShellCorners = new List<int>();

    private void Outline(int i)
    {
        if (i == lined)
            return;
        lined = i;
        if (i < 0 || !outline || NetAuthority.IsHeadless)
        {
            if (line != null)
                line.gameObject.SetActive(false);
            return;
        }
        Shell.Clear();
        ShellNormals.Clear();
        ShellCorners.Clear();
        ShellUVs.Clear();
        Place p = places[i];
        Mesh from = whole != null ? whole : model != null ? model.sharedMesh : null;
        if (p.piece != null && !p.piece.IsEmpty && from != null && from.isReadable)
        {
            from.GetVertices(Points);
            from.GetNormals(Normals);
            Transform at = model.transform;
            int shift = AddShell(at, p.piece.from, Mathf.Min(p.piece.to, Points.Count));
            for (int s = 0; s < from.subMeshCount && s < finishes.Count; s++)
            {
                from.GetTriangles(Corners, s);
                AddCorners(p.piece.first[(int)finishes[s]], Mathf.Min(Corners.Count, p.piece.end[(int)finishes[s]]), shift);
            }
        }
        else if (p.shows != null)
            foreach (MeshFilter f in p.shows.GetComponentsInChildren<MeshFilter>())
            {
                Mesh m = f.sharedMesh;
                if (f == line || m == null || !m.isReadable || m.vertexCount > 20000)
                    continue;
                m.GetVertices(Points);
                m.GetNormals(Normals);
                if (Normals.Count != Points.Count)
                    continue;
                int shift = AddShell(f.transform, 0, Points.Count);
                for (int s = 0; s < m.subMeshCount; s++)
                {
                    m.GetTriangles(Corners, s);
                    AddCorners(0, Corners.Count, shift);
                }
            }
        if (line == null)
        {
            var go = new GameObject("Outline") { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
            go.transform.SetParent(transform, false);
            line = go.AddComponent<MeshFilter>();
            line.sharedMesh = new Mesh { name = "Outline", hideFlags = HideFlags.DontSave };
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = PropPaint.Of(PaintFinish.Glow);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        line.gameObject.SetActive(ShellCorners.Count > 0);
        if (ShellCorners.Count == 0)
            return;
        Mesh drawn = line.sharedMesh;
        drawn.Clear();
        if (Shell.Count > 65000)
            drawn.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        drawn.SetVertices(Shell);
        drawn.SetNormals(ShellNormals);
        drawn.SetUVs(0, ShellUVs);
        drawn.SetTriangles(ShellCorners, 0, true);
    }

    /// <summary>Adds the points of a thin shell round some of the points of a mesh, in this object's space. Returns what to add to the numbers of its points.</summary>
    private int AddShell(Transform of, int from, int to)
    {
        const float thick = 0.005f;
        int shift = Shell.Count - from;
        Vector2 paint = PropPaint.GlowUV(outlineColor, 2.2f);
        Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity;
        for (int i = from; i < to; i++)
        {
            Vector3 p = of == transform ? Points[i] : transform.InverseTransformPoint(of.TransformPoint(Points[i]));
            Shell.Add(p);
            low = Vector3.Min(low, p);
            high = Vector3.Max(high, p);
        }
        // Larger by the same all round, whatever its shape; and a little out along its faces, for what is hollow.
        Vector3 middle = (low + high) * 0.5f, size = high - low;
        var grown = new Vector3(1f + 2f * thick / Mathf.Max(size.x, thick), 1f + 2f * thick / Mathf.Max(size.y, thick), 1f + 2f * thick / Mathf.Max(size.z, thick));
        for (int i = from; i < to; i++)
        {
            Vector3 n = of == transform ? Normals[i] : transform.InverseTransformDirection(of.TransformDirection(Normals[i]));
            Shell[i + shift] = middle + Vector3.Scale(Shell[i + shift] - middle, grown) + n * (thick * 0.4f);
            ShellNormals.Add(-n);
            ShellUVs.Add(paint);
        }
        return shift;
    }

    // (Turned round: only the far side of the shell is seen, behind the thing.)
    private static void AddCorners(int from, int to, int shift)
    {
        for (int i = from; i + 2 < to; i += 3)
        {
            ShellCorners.Add(Corners[i] + shift);
            ShellCorners.Add(Corners[i + 2] + shift);
            ShellCorners.Add(Corners[i + 1] + shift);
        }
    }

    // ------------------------------------------------------------------ in a scene

    private void OnEnable()
    {
        // A client's copy in a scene asks what is gone (a dungeon's copies are told).
        if (NetAuthority.IsClientOnly)
            InvokeRepeating(nameof(LookOnce), UnityEngine.Random.Range(0.2f, 1.2f), 1.1f);
    }

    private void LookOnce()
    {
        PlayerInteractor by = Local();
        if (by == null || (by.PlayerRoot.position - transform.position).sqrMagnitude > 14f * 14f)
            return;
        if (Ask(by, 0, LooseThingsRequest.Look))
            CancelInvoke(nameof(LookOnce));
    }

    private void OnDisable()
    {
        reader = null;
        Outline(-1);
        CancelInvoke(nameof(LookOnce));
    }

    private void OnDestroy()
    {
        Drop(own);
        if (line != null)
            Drop(line.sharedMesh);
    }

    private static void Drop(Mesh mesh)
    {
        if (mesh == null)
            return;
        if (Application.isPlaying)
            Destroy(mesh);
        else
            DestroyImmediate(mesh);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.3f, 0.9f);
        Gizmos.matrix = transform.localToWorldMatrix;
        for (int i = 0; i < places.Count; i++)
        {
            Bounds b = BoundsOf(i);
            Gizmos.DrawWireCube(b.center, b.size + Vector3.one * 0.01f);
        }
        Gizmos.matrix = Matrix4x4.identity;
    }
#endif
}
