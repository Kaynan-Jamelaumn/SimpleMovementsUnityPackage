using System;
using System.Collections.Generic;
using GameNet;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>What a <see cref="BookShelf"/> draws.</summary>
public enum BookShelfShows
{
    [Tooltip("The books are drawn, standing and lying on the boards.")]
    Books,
    [Tooltip("The model already shows its books: nothing is drawn, the boards only say where they are.")]
    NothingBooksAreInTheModel,
    [Tooltip("A lectern, a table: one open book lies on the first board.")]
    OneOpenBook,
    [Tooltip("A lectern whose model already shows its open book: nothing is drawn, the first board says where the book is.")]
    NothingOpenBookIsInTheModel,
}

/// <summary>What a player wants of a shelf in a network session.</summary>
public enum BookShelfRequest : byte
{
    /// <summary>Which books are still there?</summary>
    Look,
    Read,
    Take,
}

/// <summary>Carries what a client's player does at a shelf to the server (dungeons and the network layer add one to <see cref="BookShelf.Relays"/>).</summary>
public interface IBookShelfRelay
{
    /// <summary>Asks the server. False when this relay cannot name the shelf (the next one is tried).</summary>
    bool Ask(BookShelf shelf, PlayerInteractor by, int book, BookShelfRequest what);
}

/// <summary>
/// A shelf full of real books. Look at a book: its title is shown and it slides out a little. A tap of the Interact key (or a click)
/// opens it, holding the key takes it into the inventory; it can also be taken from the open book. A book that was taken leaves a gap.
/// <para>The books are chosen by the <see cref="BookCollectionSO"/> and arranged by themselves on the boards, the same on every machine
/// for the same seed. All of them are one mesh: a full shelf costs a draw call or two, and one component instead of a hundred.</para>
/// Needs a collider on this object or below it. A model that already shows books keeps them (<see cref="BookShelfShows"/>): the
/// boards then say where they stand, and each of them can be read. It can also be a lectern with one open book.
/// </summary>
[DisallowMultipleComponent]
[ExecuteAlways]
[AddComponentMenu("SimpleMovements/Book Shelf")]
public class BookShelf : MonoBehaviour, IInteractable, ISelfRelayedInteractable, IInteractionAnchor
{
    [Header("Which books")]
    [Tooltip("The books to choose from (empty = the collection in Resources/ReadableBooks: every book of the game, and many the game writes itself).")]
    [SerializeField] private BookCollectionSO collection;
    [Tooltip("What the shelf is about: books that fit are chosen, others are rare.")]
    [SerializeField] private BookSubject about = BookSubject.Anything;
    [Tooltip("Another number, other books. 0 = made from where the shelf stands.")]
    [SerializeField] private int seed;

    [Header("How they stand")]
    [Tooltip("How full the boards are.")]
    [SerializeField, Range(0f, 1f)] private float fill = 0.85f;
    [Tooltip("How many of the groups are piles of lying books.")]
    [SerializeField, Range(0f, 1f)] private float piles = 0.16f;
    [Tooltip("How many of the groups are rolled sheets (maps, charts).")]
    [SerializeField, Range(0f, 1f)] private float scrolls = 0.05f;
    [Tooltip("The boards the books stand on. In a model of your own: one entry for every board.")]
    [SerializeField] private List<BookBoard> boards = new List<BookBoard> { new BookBoard(new Vector3(0f, 0f, 0f), 1.2f, 0.26f, 0.34f) };
    [Tooltip("What is drawn: the books on the boards, nothing (the model already shows books), or one open book (a lectern, a table).")]
    [SerializeField] private BookShelfShows shows = BookShelfShows.Books;

    [Header("Using it")]
    [Tooltip("Players may take the books along.")]
    [SerializeField] private bool canBeTaken = true;
    [Tooltip("How close the player must be (metres).")]
    [SerializeField, Min(0.5f)] private float range = 2.2f;
    [Tooltip("Seconds the Interact key is held to take a book. A shorter press reads it.")]
    [SerializeField, Range(0.15f, 1.5f)] private float holdSeconds = 0.35f;
    [Tooltip("When several things are near, the highest number is chosen first.")]
    [SerializeField] private int priority;
    [Tooltip("The words in the prompt.")]
    [SerializeField] private string verb = "Read";
    [SerializeField] private string holdVerb = "hold: take";

    [Space]
    [Tooltip("Somebody reads or takes a book (offline and on the server).")]
    [SerializeField] private UnityEvent onRead = new UnityEvent();
    [SerializeField] private UnityEvent onTaken = new UnityEvent();

    /// <summary>Where a client's wishes go, in this order.</summary>
    public static readonly List<IBookShelfRelay> Relays = new List<IBookShelfRelay>();

    /// <summary>A book was taken or put back (offline and on the server): the shelf and the book's number (-1 = several).</summary>
    public static event Action<BookShelf, int> Changed;

    private static readonly List<BookShelf> shelves = new List<BookShelf>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Relays.Clear();
        Changed = null;
        shelves.Clear();
    }

    /// <summary>Every shelf that is switched on.</summary>
    public static IReadOnlyList<BookShelf> All => shelves;

    // ------------------------------------------------------------------ what stands on it
    private List<ShelvedBook> books;
    private bool[] taken = Array.Empty<bool>();
    private int left;
    private MeshFilter drawn, pulled;
    private readonly PropMesh model = new PropMesh();

    public UnityEvent OnRead => onRead;
    public UnityEvent OnTaken => onTaken;

    /// <summary>How many books it holds when none is taken.</summary>
    public int Count
    {
        get
        {
            Arrange();
            return books.Count;
        }
    }

    /// <summary>How many are still there.</summary>
    public int Left
    {
        get
        {
            Arrange();
            return left;
        }
    }

    public IReadOnlyList<ShelvedBook> Books
    {
        get
        {
            Arrange();
            return books;
        }
    }

    public IReadOnlyList<BookBoard> Boards => boards;
    public BookSubject About => about;

    /// <summary>Is this number a book of the shelf that is still there?</summary>
    public bool Has(int book) => book >= 0 && book < Count && !taken[book];

    /// <summary>The item of a book (null = there is no such book).</summary>
    public BookItemSO ItemAt(int book) => book >= 0 && book < Count ? books[book].book.Item : null;

    public string TitleAt(int book) => book >= 0 && book < Count ? books[book].book.Title : "";

    /// <summary>
    /// Fills the shelf (a dungeon, your own code): <paramref name="newSeed"/> decides which books, 0 = from its place. What is left out
    /// stays as it is. Everything is back on the shelf afterwards.
    /// </summary>
    public void Setup(int newSeed, BookSubject? newAbout = null, BookCollectionSO from = null, float? newFill = null, float? newPiles = null, float? newScrolls = null, bool? mayBeTaken = null)
    {
        seed = newSeed;
        if (newAbout.HasValue) about = newAbout.Value == BookSubject.None ? BookSubject.Anything : newAbout.Value;
        if (from != null) collection = from;
        if (newFill.HasValue) fill = Mathf.Clamp01(newFill.Value);
        if (newPiles.HasValue) piles = Mathf.Clamp01(newPiles.Value);
        if (newScrolls.HasValue) scrolls = Mathf.Clamp01(newScrolls.Value);
        if (mayBeTaken.HasValue) canBeTaken = mayBeTaken.Value;
        Restock();
    }

    /// <summary>Other boards (a shelf made by code). What is left out stays as it is.</summary>
    public void SetBoards(IEnumerable<BookBoard> newBoards, BookShelfShows drawn = BookShelfShows.Books, float? newFill = null, float? newPiles = null, float? newScrolls = null)
    {
        boards = new List<BookBoard>();
        foreach (BookBoard b in newBoards)
            if (b != null) boards.Add(new BookBoard(b.position, b.width, b.depth, b.height, b.yaw, b.tilt));
        shows = drawn;
        if (newFill.HasValue) fill = Mathf.Clamp01(newFill.Value);
        if (newPiles.HasValue) piles = Mathf.Clamp01(newPiles.Value);
        if (newScrolls.HasValue) scrolls = Mathf.Clamp01(newScrolls.Value);
        Restock();
    }

    /// <summary>Puts every book back.</summary>
    public void Restock()
    {
        books = null;
        aimFrame = -1;
        aimed = -1;
        pressing = false;
        DrawSoon();
    }

    private bool One => shows == BookShelfShows.OneOpenBook || shows == BookShelfShows.NothingOpenBookIsInTheModel;

    /// <summary>The number that decides which books (0 = it is made from where the shelf stands).</summary>
    public int FixedSeed => seed;
    /// <summary>The number in use: the fixed one, or the one its place gives it.</summary>
    public int SeedInUse => Seed;
    /// <summary>Does one open book lie on it, rather than rows of them standing there?</summary>
    public bool HoldsOne => One;
    public BookShelfShows Shows => shows;
    public BookCollectionSO Collection => collection;
    public float Fullness => fill;
    public bool CanBeTaken => canBeTaken;

    private int Seed
    {
        get
        {
            if (seed != 0) return seed;
            Vector3 p = transform.position;
            return unchecked((int)BookDice.Mix(BookDice.Mix((uint)Mathf.RoundToInt(p.x * 10f), (uint)Mathf.RoundToInt(p.y * 10f)), (uint)Mathf.RoundToInt(p.z * 10f))) | 1;
        }
    }

    private void Arrange()
    {
        if (books != null) return;
        BookCollectionSO from = collection != null ? collection : BookCollectionSO.Default;
        books = One
            ? BookShelfLayout.OneOpen(boards, from, about, unchecked((uint)Seed))
            : BookShelfLayout.Fill(boards, from, about, fill, piles, scrolls, unchecked((uint)Seed));
        taken = new bool[books.Count];
        left = books.Count;
    }

    // ------------------------------------------------------------------ which are gone
    /// <summary>Which books are gone, a bit each (a network session sends it).</summary>
    public byte[] State()
    {
        Arrange();
        if (left == books.Count) return Array.Empty<byte>();
        var bits = new byte[(taken.Length + 7) / 8];
        for (int i = 0; i < taken.Length; i++)
            if (taken[i]) bits[i >> 3] |= (byte)(1 << (i & 7));
        return bits;
    }

    /// <summary>Shows what the server says is gone.</summary>
    public void Apply(byte[] state)
    {
        Arrange();
        bool any = false;
        left = 0;
        for (int i = 0; i < taken.Length; i++)
        {
            bool gone = state != null && i >> 3 < state.Length && (state[i >> 3] & (1 << (i & 7))) != 0;
            any |= gone != taken[i];
            taken[i] = gone;
            if (!gone) left++;
        }
        if (any) Redraw();
    }

    private void Gone(int book, bool now)
    {
        if (taken[book] == now) return;
        taken[book] = now;
        left += now ? -1 : 1;
        Redraw();
        Changed?.Invoke(this, book);
    }

    private void Redraw()
    {
        aimFrame = -1;
        if (aimed >= 0 && !Has(aimed)) aimed = -1;
        if (waiting) return;
        if (isActiveAndEnabled) Draw();
        else waiting = true;
    }

    // ------------------------------------------------------------------ reading and taking (where the rules run, or a request)
    /// <summary>A player reads a book here.</summary>
    public void Read(PlayerInteractor by, int book)
    {
        if (by == null || !Has(book)) return;
        if (!NetAuthority.RunsRules(by.PlayerObject)) Ask(by, book, BookShelfRequest.Read);
        Begin(by.PlayerObject, book);
    }

    /// <summary>A player takes a book. On a client the server is asked.</summary>
    public bool Take(PlayerInteractor by, int book)
    {
        if (by == null) return false;
        return Take(by, by.Inventory, book);
    }

    private bool Take(PlayerInteractor by, InventoryManager into, int book)
    {
        if (into == null || !canBeTaken || !Has(book)) return false;
        if (into.NetRole == InventoryNetRole.OwnerClient) return Ask(by, book, BookShelfRequest.Take);
        BookItemSO item = ItemAt(book);
        if (item == null || !into.IsAuthoritative) return false;
        if (into.AddItem(item) > 0)
        {
            into.ShowMessage($"No room for \"{TitleAt(book)}\".");
            return false;
        }
        Gone(book, true);
        onTaken.Invoke();
        PlayPaper(book);
        return true;
    }

    private void Begin(GameObject player, int book)
    {
        BookItemSO item = ItemAt(book);
        if (item == null || item.Book == null) return;
        if (NetAuthority.RunsRules(player)) onRead.Invoke();
        BookReading.Begin(player, item.Book, new Source(this, book));
    }

    private bool Ask(PlayerInteractor by, int book, BookShelfRequest what)
    {
        for (int i = 0; i < Relays.Count; i++)
            if (Relays[i] != null && Relays[i].Ask(this, by, book, what)) return true;
        return false;
    }

    /// <summary>The server does what a client's player asked for (who it is, where they stand and how often were checked by the caller).</summary>
    public void Answer(PlayerInteractor by, int book, BookShelfRequest what)
    {
        if (what == BookShelfRequest.Read) Read(by, book);
        else if (what == BookShelfRequest.Take) Take(by, book);
    }

    /// <summary>The open book remembers where it was taken from.</summary>
    private sealed class Source : IBookSource
    {
        private readonly BookShelf shelf;
        private readonly int book;

        public Source(BookShelf shelf, int book)
        {
            this.shelf = shelf;
            this.book = book;
        }

        public bool CanBeTaken => shelf != null && shelf.isActiveAndEnabled && shelf.canBeTaken && shelf.Has(book);
        public bool Take(InventoryManager into) => shelf != null && shelf.Take(PlayerInteractor.For(into), into, book);
    }

    private void PlayPaper(int book)
    {
        AudioClip clip = BookStyle.Current.LetterSound;
        if (clip != null && Application.isPlaying) GameAudio.Play(clip, WorldOf(book), 0.5f, UnityEngine.Random.Range(0.85f, 1f), AudioCategory.SFX, 1f, 14f);
    }

    // ------------------------------------------------------------------ which book is looked at
    private int aimed = -1, aimFrame = -1;
    private Transform point;
    private Vector3 prompt, sight;
    private PlayerInteractor reader;

    /// <summary>The book this machine's player looks at (-1 = none).</summary>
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
            if (all[i] != null && all[i].isActiveAndEnabled && NetAuthority.IsLocallyControlled(all[i].PlayerObject)) return all[i];
        return null;
    }

    private void Aim()
    {
        if (aimFrame == Time.frameCount) return;
        aimFrame = Time.frameCount;
        Arrange();
        PlayerInteractor by = reader != null ? reader : Local();
        int best = -1;
        if (One) best = left > 0 ? 0 : -1;
        else if (by != null && left > 0)
        {
            Camera cam = by.Camera;
            if (cam != null)
            {
                if (Mouse.current != null) best = Nearest(cam.ScreenPointToRay(Mouse.current.position.ReadValue()), 0.12f);
                if (best < 0) best = Nearest(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), 0.6f);
            }
            if (best < 0) best = NearestTo(by.PlayerRoot.position + Vector3.up * 1.4f);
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
            prompt = transform.position + Vector3.up * 1.5f;
            sight = prompt;
            return;
        }
        ShelvedBook b = books[aimed];
        Vector2 middle = b.front.center;
        point.position = OnBoard(b.board, new Vector3(middle.x, middle.y, b.face));
        prompt = OnBoard(b.board, new Vector3(middle.x, b.front.yMax + 0.03f, b.face + 0.03f));
        sight = OnBoard(b.board, new Vector3(middle.x, middle.y, b.face + 0.08f));
    }

    /// <summary>The book a ray points at, or the nearest within <paramref name="reach"/> metres of where it meets the shelf's front.</summary>
    private int Nearest(Ray ray, float reach)
    {
        Vector3 o = transform.InverseTransformPoint(ray.origin), d = transform.InverseTransformDirection(ray.direction);
        int best = -1;
        float closest = reach;
        for (int b = 0; b < boards.Count; b++)
        {
            Quaternion turn = Quaternion.Inverse(boards[b].Turn);
            Vector3 from = turn * (o - boards[b].position), way = turn * d;
            if (way.z > -0.02f) continue; // from behind or along the front
            float t = (boards[b].depth * 0.5f - from.z) / way.z;
            if (t < 0f) continue;
            float x = from.x + way.x * t, y = from.y + way.y * t;
            for (int i = 0; i < books.Count; i++)
            {
                if (books[i].board != b || taken[i]) continue;
                Rect f = books[i].front;
                float dx = Mathf.Max(0f, Mathf.Max(f.xMin - x, x - f.xMax)), dy = Mathf.Max(0f, Mathf.Max(f.yMin - y, y - f.yMax));
                float away = Mathf.Sqrt(dx * dx + dy * dy);
                if (away >= closest) continue;
                closest = away;
                best = i;
                if (away <= 0f) return i;
            }
        }
        return best;
    }

    private int NearestTo(Vector3 world)
    {
        int best = -1;
        float closest = float.MaxValue;
        for (int i = 0; i < books.Count; i++)
        {
            if (taken[i]) continue;
            float away = (WorldOf(i) - world).sqrMagnitude;
            if (away >= closest) continue;
            closest = away;
            best = i;
        }
        return best;
    }

    private Vector3 OnBoard(int board, Vector3 p) =>
        transform.TransformPoint(boards[board].position + boards[board].Turn * p);

    private Vector3 WorldOf(int book) => OnBoard(books[book].board, new Vector3(books[book].front.center.x, books[book].front.center.y, books[book].face));

    // ------------------------------------------------------------------ IInteractable
    public string InteractionName
    {
        get
        {
            Aim();
            return aimed >= 0 ? TitleAt(aimed) : "Shelf";
        }
    }

    public string InteractionVerb => canBeTaken && !string.IsNullOrWhiteSpace(holdVerb) ? $"{verb} ({holdVerb})" : verb;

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
    // (With a crosshair, a click is a blow: nobody wants to open a book in the middle of a fight.)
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
        if (!isActiveAndEnabled) return false;
        if (Left > 0) return Aimed >= 0;
        reason = books.Count > 0 ? "Every book is gone" : "";
        return false;
    }

    private bool pressing;
    private int pressed = -1;
    private float pressedAt;

    /// <summary>The key went down: what happens is decided when it is let go, or has been held long enough.</summary>
    public void Interact(PlayerInteractor interactor)
    {
        if (interactor == null || !NetAuthority.IsLocallyControlled(interactor.PlayerObject)) return;
        Aim();
        if (aimed < 0) return;
        reader = interactor;
        pressing = true;
        pressed = aimed;
        pressedAt = Time.unscaledTime;
    }

    public void OnFocusChanged(PlayerInteractor interactor, bool focused)
    {
        if (interactor == null || !NetAuthority.IsLocallyControlled(interactor.PlayerObject)) return;
        if (focused && reader != interactor && !NetAuthority.RunsRules(interactor.PlayerObject)) Ask(interactor, 0, BookShelfRequest.Look);
        reader = focused ? interactor : null;
        if (!focused && !pressing) Pull(-1, 0f);
    }

    /// <summary>Is a player at <paramref name="position"/> near enough to use the shelf (the server's check of a client's wish)?</summary>
    public bool IsNear(Vector3 position, float slack)
    {
        Vector3 p = transform.InverseTransformPoint(position);
        float nearest = float.MaxValue;
        foreach (BookBoard b in boards)
        {
            // The board's middle line, on the floor plan.
            Vector3 along = b.Turn * new Vector3(b.width * 0.5f, 0f, 0f), away = p - b.position;
            float t = along.sqrMagnitude > 0f ? Mathf.Clamp(Vector3.Dot(new Vector3(away.x, 0f, away.z), along) / along.sqrMagnitude, -1f, 1f) : 0f;
            Vector3 d = transform.TransformVector(away - along * t);
            nearest = Mathf.Min(nearest, new Vector2(d.x, d.z).magnitude);
        }
        return nearest <= range + slack && Mathf.Abs(position.y - transform.position.y) < 4f;
    }

    // A client's shelf asks once which books are gone, when its player comes near.
    private const float LookFrom = 14f;
    private bool looked;
    private float nextLook;

    private void LookOnce()
    {
        if (looked || !NetAuthority.IsClientOnly || Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + UnityEngine.Random.Range(0.6f, 1.4f); // (a library full of shelves does not ask all at once)
        PlayerInteractor by = Local();
        if (by != null && (by.PlayerRoot.position - transform.position).sqrMagnitude < LookFrom * LookFrom) looked = Ask(by, 0, BookShelfRequest.Look);
    }

    private void Update()
    {
        if (!Application.isPlaying)
        {
#if UNITY_EDITOR
            if (stale) Restock();
            stale = false;
#endif
            return;
        }
        if (waiting) DrawInTime();
        LookOnce();
        if (reader == null && !pressing)
        {
            if (shown >= 0) Pull(-1, 0f);
            return;
        }
        if (pressing) Press();
        if (reader == null) return;
        int book = pressing ? pressed : Aimed;
        float held = pressing && canBeTaken ? Mathf.Clamp01((Time.unscaledTime - pressedAt) / holdSeconds) : 0f;
        Pull(Has(book) ? book : -1, 0.035f + held * 0.09f);
    }

    private void Press()
    {
        bool down = reader != null && reader.InteractHeld;
        if (!Has(pressed) || reader == null)
        {
            pressing = false;
            return;
        }
        bool enough = Time.unscaledTime - pressedAt >= holdSeconds;
        if (down && canBeTaken && !enough) return;
        pressing = false;
        if (down && canBeTaken) Take(reader, pressed);
        else Read(reader, pressed);
    }

    // ------------------------------------------------------------------ drawing
    private void OnEnable()
    {
        shelves.Add(this);
        if (!Application.isPlaying) DrawSoon();
    }

    private void OnDisable()
    {
        shelves.Remove(this);
        reader = null;
        pressing = false;
        shown = -1;
        if (pulled != null) pulled.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        Drop(drawn);
        Drop(pulled);
    }

    private static void Drop(MeshFilter f)
    {
        if (f == null || f.sharedMesh == null) return;
        if (Application.isPlaying) Destroy(f.sharedMesh);
        else DestroyImmediate(f.sharedMesh);
    }

    // A dungeon's libraries appear all at once: a few milliseconds of books are drawn a frame, the rest in the next ones. A shelf
    // that is switched off is drawn when it is needed, and one that was only hidden for a while keeps its books.
    private const float MillisecondsAFrame = 3f;
    private static int drawingFrame = -1;
    private static float drawingTime;
    private bool waiting = true;

    private void DrawSoon()
    {
        waiting = true;
        if (!Application.isPlaying && isActiveAndEnabled) Draw();
    }

    private void DrawInTime()
    {
        if (drawingFrame != Time.frameCount)
        {
            drawingFrame = Time.frameCount;
            drawingTime = 0f;
        }
        if (drawingTime > MillisecondsAFrame) return;
        float from = Time.realtimeSinceStartup;
        Draw();
        drawingTime += (Time.realtimeSinceStartup - from) * 1000f;
    }

    /// <summary>All books that are there, as one mesh.</summary>
    private void Draw()
    {
        waiting = false;
        if (shows == BookShelfShows.NothingBooksAreInTheModel || shows == BookShelfShows.NothingOpenBookIsInTheModel || NetAuthority.IsHeadless)
        {
            if (drawn != null) drawn.gameObject.SetActive(false);
            return;
        }
        Arrange();
        model.Clear();
        for (int i = 0; i < books.Count; i++)
            if (!taken[i]) Add(model, i, false);
        Show(ref drawn, "Books", model);
        shown = -1;
        if (pulled != null) pulled.gameObject.SetActive(false);
    }

    private void Add(PropMesh m, int book, bool whole)
    {
        ShelvedBook b = books[book];
        BookBoard board = boards[b.board];
        m.Push(board.position, new Vector3(board.tilt, board.yaw, 0f)).Push(b.foot, b.euler);
        if (One) BookModel.Open(m, b.book.look);
        else BookModel.Standing(m, b.book.look, whole);
        m.Pop().Pop();
    }

    private void Show(ref MeshFilter f, string called, PropMesh m)
    {
        if (f == null)
        {
            // Left by a copy of this object (a template that was already filled).
            Transform old = transform.Find(called);
            f = old != null ? old.GetComponent<MeshFilter>() : null;
            if (f != null) f.sharedMesh = null;
        }
        if (f == null)
        {
            var go = new GameObject(called) { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
            go.transform.SetParent(transform, false);
            f = go.AddComponent<MeshFilter>();
            var r = go.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        if (f.sharedMesh == null) f.sharedMesh = new Mesh { name = called, hideFlags = HideFlags.DontSave };
        m.Fill(f.sharedMesh);
        f.GetComponent<MeshRenderer>().sharedMaterials = PropPaint.For(m);
        f.gameObject.SetActive(!m.IsEmpty);
    }

    private int shown = -1;
    private float outBy;

    /// <summary>Lets the book that is looked at stand out a little.</summary>
    private void Pull(int book, float by)
    {
        if (shows != BookShelfShows.Books) return;
        if (book != shown)
        {
            shown = book;
            outBy = 0f;
            if (book < 0)
            {
                if (pulled != null) pulled.gameObject.SetActive(false);
                return;
            }
            model.Clear();
            Add(model, book, true);
            Show(ref pulled, "Book Looked At", model);
        }
        if (book < 0 || pulled == null) return;
        outBy = Mathf.MoveTowards(outBy, by, Time.unscaledDeltaTime * 0.45f);
        pulled.transform.localPosition = boards[books[book].board].Turn * new Vector3(0f, 0f, outBy);
    }

#if UNITY_EDITOR
    private bool stale;

    private void OnValidate() => stale = true; // drawn again at the next update of the scene

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.8f, 0.3f, 0.9f);
        foreach (BookBoard b in boards)
        {
            if (b == null) continue;
            Gizmos.matrix = transform.localToWorldMatrix * Matrix4x4.TRS(b.position, b.Turn, Vector3.one);
            Gizmos.DrawWireCube(new Vector3(0f, b.height * 0.5f, 0f), new Vector3(b.width, b.height, b.depth));
            Gizmos.DrawLine(new Vector3(0f, 0.01f, b.depth * 0.5f), new Vector3(0f, 0.01f, b.depth * 0.5f + 0.12f));
        }
        Gizmos.matrix = Matrix4x4.identity;
    }
#endif
}
