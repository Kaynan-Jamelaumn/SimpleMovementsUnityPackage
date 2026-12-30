using System.Collections.Generic;
using GameNet;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The open book on the screen of this machine's player. It is made by itself; books are opened with <see cref="Open"/> (or by
/// <see cref="ReadableBook"/>, <see cref="BookShelf"/> and <see cref="BookItemSO"/>, which do that).
/// <para>Next page: D, right arrow, mouse wheel down, a click on the right page. Back: A, left arrow, wheel up, a click on the left page. Take: E.
/// Close: Escape or Tab.</para>
/// </summary>
[AddComponentMenu("")]
public class BookReader : MonoBehaviour, IExclusivePanel
{
    private enum Phase { Closed, Arrive, Opening, Reading, Turning, Leaving }

    private const float ArriveSeconds = 0.24f, LeaveSeconds = 0.2f;

    private static BookReader instance;

    /// <summary>This machine's player opened / closed a book.</summary>
    public static event System.Action<BookSO> Opened, Closed;

    private Phase phase = Phase.Closed;
    private BookSO book;
    private IBookSource source;
    private BookStyle style;
    private List<BookPage> pages;
    private int left; // the page on the left (always even); for letters the sheet that is shown
    private int turning, queued;
    private float time;
    private float healthBefore;

    private Canvas canvas;
    private CanvasGroup all, bookGroup;
    private RectTransform stand;
    private Image backdrop;
    private BookGraphic still, moving;
    private BookPageView leftView, rightView, frontView, backView, coverView;
    private TextMeshProUGUI ruler;
    private RectTransform keys;
    private readonly List<KeyHint> hints = new List<KeyHint>();
    private readonly BookShape shape = new BookShape();
    private SocialPanelHandle panel;

    private GlobalInputBinding nextKey, previousKey, takeKey, closeKey;

    // ------------------------------------------------------------------ opening from anywhere
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        Opened = null;
        Closed = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Begin() => Ready();

    private static BookReader Ready()
    {
        if (instance != null || NetAuthority.IsHeadless || !Application.isPlaying) return instance;
        var go = new GameObject("Book Reader");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<BookReader>();
        return instance;
    }

    /// <summary>Is a book open?</summary>
    public static bool IsOpen => instance != null && instance.phase != Phase.Closed;

    /// <summary>The open book (null = none).</summary>
    public static BookSO Current => IsOpen ? instance.book : null;

    /// <summary>Opens a book on this machine's screen; <paramref name="from"/> is where it was read from, in the world or on a shelf (so it can be taken).</summary>
    public static bool Open(BookSO book, IBookSource from = null)
    {
        if (book == null) return false;
        BookReader r = Ready();
        return r != null && r.Show(book, from);
    }

    /// <summary>Puts the open book away.</summary>
    public static void Close()
    {
        if (IsOpen) instance.Leave();
    }

    // ------------------------------------------------------------------ IGameplayPanel
    public string PanelName => book != null ? "Book: " + book.Title : "Book";

    public void ClosePanel() => Leave();

    // ------------------------------------------------------------------ the local player's reading
    private CombatEntity me;
    private InventoryManager inventory;
    private PlayerInteractor interactor;
    private QuickSlotBar quickSlots;
    private float lookAgain;

    /// <summary>
    /// On a client the server uses the item or the book in the world; this machine hears the same key press here and opens the book at once.
    /// </summary>
    private void Watch()
    {
        CombatEntity now = PlayerLocator.Local;
        if (now != me || Time.unscaledTime >= lookAgain)
        {
            lookAgain = Time.unscaledTime + 1f;
            me = now;
            inventory = me != null ? InventoryManager.For(me) : null;
            PlayerInteractor i = me != null ? PlayerInteractor.For(me) : null;
            if (i != interactor)
            {
                if (interactor != null) interactor.Interacted -= OnInteracted;
                interactor = i;
                if (interactor != null) interactor.Interacted += OnInteracted;
            }
            QuickSlotBar q = inventory != null ? inventory.QuickSlots : null;
            if (q != quickSlots)
            {
                if (quickSlots != null) quickSlots.Used -= OnQuickSlot;
                quickSlots = q;
                if (quickSlots != null) quickSlots.Used += OnQuickSlot;
            }
        }
        if (phase != Phase.Closed || inventory == null || inventory.NetRole != InventoryNetRole.OwnerClient || inventory.IsAnyPanelOpen) return;
        InputAction use = inventory.UseItemAction;
        bool pressed = use != null ? use.WasPressedThisFrame() : Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        if (!pressed || me == null || !me.IsAlive) return;
        InventoryItem held = inventory.SelectedHotbarItem;
        if (held != null && held.itemScriptableObject is BookItemSO item) Open(item.Book);
    }

    private void OnInteracted(IInteractable target)
    {
        if (target is ReadableBook b && b != null && b.Book != null && NetAuthority.IsLocallyControlled(interactor.PlayerObject)) Open(b.Book, b);
    }

    private void OnQuickSlot(int index, ItemSO item)
    {
        if (item is BookItemSO b && inventory != null && inventory.NetRole == InventoryNetRole.OwnerClient) Open(b.Book);
    }

    // ------------------------------------------------------------------ opening and closing
    private bool Show(BookSO what, IBookSource from)
    {
        if (phase != Phase.Closed)
        {
            if (what == book && phase != Phase.Leaving)
            {
                if (from != null) source = from;
                return true; // the same key press, heard twice
            }
            Finish();
        }
        book = what;
        source = from;
        style = BookStyle.Current;
        BuildWindow();
        canvas.gameObject.SetActive(true);
        Fit();
        try { pages = BookLayout.Pages(book, style, ruler); }
        catch (System.Exception e)
        {
            Debug.LogException(e, book);
            pages = new List<BookPage> { new BookPage { text = book.Text, number = 0 } };
        }
        left = 0;
        turning = queued = 0;
        time = 0f;
        phase = Phase.Arrive;
        backdrop.color = style.Background;
        coverView.Shown = false;
        if (!book.IsLetter)
            coverView.WriteCover(BookLayout.CoverText(book), book, style.TitleFont(book), BookLayout.TitleSize(book.Title, 54f));
        WritePages();
        healthBefore = me != null ? me.HealthRatio : 1f;
        if (panel == null) panel = new SocialPanelHandle(this);
        panel.Open();
        if (style.HoldStill) InputBindingStore.BlockGameplayInput(this);
        MakeKeys();
        Play(book.IsLetter ? style.LetterSound : style.OpenSound);
        Draw();
        Opened?.Invoke(book);
        return true;
    }

    private void OnEnable() => BookSO.Changed += OnBookChanged;

    private void OnDisable()
    {
        BookSO.Changed -= OnBookChanged;
        if (phase != Phase.Closed) Finish();
    }

    private void OnDestroy()
    {
        if (interactor != null) interactor.Interacted -= OnInteracted;
        if (quickSlots != null) quickSlots.Used -= OnQuickSlot;
        DropKeys();
        if (instance == this) instance = null;
    }

    private void OnBookChanged(BookSO changed)
    {
        if (changed != book || phase == Phase.Closed || phase == Phase.Leaving) return;
        pages = BookLayout.Pages(book, style, ruler);
        left = Mathf.Clamp(left, 0, LastLeft);
        if (phase == Phase.Turning) phase = Phase.Reading;
        turning = 0;
        WritePages();
        Draw();
    }

    private void Leave()
    {
        if (phase == Phase.Closed || phase == Phase.Leaving) return;
        phase = Phase.Leaving;
        time = 0f;
        Play(book.IsLetter ? style.LetterSound : style.CloseSound);
    }

    private void Finish()
    {
        BookSO was = book;
        phase = Phase.Closed;
        panel?.Close();
        InputBindingStore.UnblockGameplayInput(this);
        DropKeys();
        if (canvas != null) canvas.gameObject.SetActive(false);
        book = null;
        source = null;
        pages = null;
        Closed?.Invoke(was);
    }

    // ------------------------------------------------------------------ every frame
    private void Update()
    {
        Watch();
        if (phase == Phase.Closed) return;
        if (book == null)
        {
            Finish();
            return;
        }
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        time += dt;
        Fit();
        if (phase != Phase.Leaving) ReadInput();
        switch (phase)
        {
            case Phase.Arrive:
                if (time >= ArriveSeconds) Next(book.IsLetter ? Phase.Reading : Phase.Opening);
                Draw();
                break;
            case Phase.Opening:
                if (time >= style.OpenSeconds)
                {
                    Next(Phase.Reading);
                    WritePages();
                }
                Draw();
                break;
            case Phase.Turning:
                if (time >= TurnTime) EndTurn();
                Draw();
                break;
            case Phase.Reading:
                if (queued != 0)
                {
                    int way = queued;
                    queued = 0;
                    Turn(way);
                }
                break;
            case Phase.Leaving:
                if (time >= LeaveSeconds)
                {
                    Finish();
                    return;
                }
                Draw();
                break;
        }
        UpdateKeys();
        if (phase == Phase.Leaving || me == null) return;
        float health = me.HealthRatio;
        if (!me.IsAlive || (style.CloseWhenHurt && health < healthBefore - 0.001f)) Leave();
        healthBefore = health;
    }

    private void Next(Phase p)
    {
        phase = p;
        time = 0f;
    }

    private void ReadInput()
    {
        if (time < 0.15f && phase == Phase.Arrive) return; // the key that opened it
        if (nextKey != null && nextKey.Pressed) Ask(1);
        else if (previousKey != null && previousKey.Pressed) Ask(-1);
        if (takeKey != null && takeKey.Pressed) Take();
        else if (closeKey != null && closeKey.Pressed) Leave();
        else if (inventory == null && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) Leave();
    }

    /// <summary>The book lies in the world (or stands on a shelf), is still there, and may be kept.</summary>
    private bool MayTake => source != null && !(source is Object o && o == null) && source.CanBeTaken;

    /// <summary>Turns a page: 1 forward, -1 back. While one is being turned the next is kept.</summary>
    internal void Ask(int way)
    {
        if (phase == Phase.Reading) Turn(way);
        else if (phase == Phase.Turning || phase == Phase.Opening || phase == Phase.Arrive) queued = way;
    }

    internal void Take()
    {
        if (inventory == null || phase == Phase.Leaving || !MayTake) return;
        if (!source.Take(inventory)) return; // no room: the inventory says so
        source = null;
        Leave();
    }

    // ------------------------------------------------------------------ pages
    private int Step => book.IsLetter ? 1 : 2;
    private int LastLeft => book.IsLetter ? Mathf.Max(0, pages.Count - 1) : Mathf.Max(0, (pages.Count - 1) / 2 * 2);
    private float TurnTime => (queued != 0 ? 0.55f : 1f) * (book.IsLetter ? 0.4f : style.TurnSeconds);

    private BookPage PageAt(int i) => i >= 0 && i < pages.Count ? pages[i] : BookPage.Empty;

    private void Write(BookPageView view, int page) => view.Write(PageAt(page), book, style.TextFont(book), BookLayout.SizeOf(book, style), style);

    private void Turn(int way)
    {
        int to = left + way * Step;
        if (to < 0 || to > LastLeft) return;
        turning = way;
        Next(Phase.Turning);
        WritePages();
        Play(book.IsLetter ? style.LetterSound : style.PageSound);
        Draw();
    }

    private void EndTurn()
    {
        left += turning * Step;
        turning = 0;
        Next(Phase.Reading);
        WritePages();
    }

    /// <summary>Puts the writing on the pages that are seen now.</summary>
    private void WritePages()
    {
        if (book.IsLetter)
        {
            leftView.Shown = frontView.Shown = backView.Shown = coverView.Shown = false;
            bool later = phase == Phase.Turning && time >= TurnTime * 0.5f;
            Write(rightView, later ? left + turning : left);
            return;
        }
        bool closed = phase == Phase.Arrive || phase == Phase.Opening;
        coverView.Shown = closed;
        if (closed)
        {
            leftView.Shown = frontView.Shown = false;
            Write(rightView, 1);
            Write(backView, 0);
        }
        else if (turning > 0)
        {
            Write(leftView, left);
            Write(frontView, left + 1);
            Write(backView, left + 2);
            Write(rightView, left + 3);
        }
        else if (turning < 0)
        {
            Write(leftView, left - 2);
            Write(frontView, left - 1);
            Write(backView, left);
            Write(rightView, left + 1);
        }
        else
        {
            Write(leftView, left);
            Write(rightView, left + 1);
            frontView.Shown = backView.Shown = false;
        }
    }

    private bool Framed(int page) => PageAt(page).kind == BookPage.PageKind.Title;

    // ------------------------------------------------------------------ drawing
    private void Draw()
    {
        float shown = 1f, lift = 0f, side = 0f;
        if (phase == Phase.Arrive)
        {
            shown = Smooth(time / ArriveSeconds);
            lift = -90f * (1f - shown);
        }
        else if (phase == Phase.Leaving)
        {
            shown = 1f - Smooth(time / LeaveSeconds);
            lift = -110f * (1f - shown);
        }
        all.alpha = shown;
        float paper = 1f;
        var pose = new BookShape.Pose
        {
            cover = book.CoverColor,
            trim = book.CoverTrimColor,
            paper = book.PaperColor,
            ink = book.InkColor,
            pages = pages.Count
        };
        if (book.IsLetter)
        {
            pose.sheet = true;
            if (phase == Phase.Turning) // one sheet goes, the other comes
            {
                float t = Mathf.Clamp01(time / TurnTime);
                bool later = t >= 0.5f;
                paper = later ? Smooth(t * 2f - 1f) : 1f - Smooth(t * 2f);
                side = (later ? 1f : -1f) * turning * 70f * (1f - paper);
                WritePages();
            }
        }
        else
        {
            bool closed = phase == Phase.Arrive || phase == Phase.Opening;
            pose.open = phase == Phase.Arrive ? 0f : phase == Phase.Opening ? Mathf.Clamp01(time / style.OpenSeconds) : 1f;
            pose.turning = phase == Phase.Turning ? turning : 0;
            pose.turned = phase == Phase.Turning ? Mathf.Clamp01(time / TurnTime) : 0f;
            float at = left + (phase == Phase.Turning ? turning * Step * pose.turned : 0f);
            pose.read = pages.Count > 2 ? Mathf.Clamp01(at / (LastLeft + 1f)) : 0f;
            pose.frameLeft = Framed(turning < 0 ? left - 2 : left);
            pose.frameRight = Framed(closed ? 1 : left + (turning > 0 ? 3 : 1));
            pose.frameFront = Framed(turning < 0 ? left - 1 : left + 1);
            pose.frameBack = Framed(turning < 0 ? left : left + 2);
        }
        bookGroup.alpha = paper;
        stand.anchoredPosition = new Vector2(side, -6f + lift);

        shape.Build(pose);
        still.Show(shape.Still);
        moving.enabled = shape.Moves;
        if (shape.Moves) moving.Show(shape.Moving);
        leftView.Bend(shape, BookShape.Face.Left);
        rightView.Bend(shape, BookShape.Face.Right);
        frontView.Bend(shape, BookShape.Face.Front);
        backView.Bend(shape, BookShape.Face.Back);
        coverView.Bend(shape, BookShape.Face.Cover);
    }

    private static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    private void Play(AudioClip clip)
    {
        if (clip != null) GameAudio.Play2D(clip, style.Volume, Random.Range(0.94f, 1.06f), AudioCategory.UI);
    }

    // ------------------------------------------------------------------ the window
    private void BuildWindow()
    {
        if (canvas != null) return;
        var go = new GameObject("Book", typeof(RectTransform));
        go.transform.SetParent(transform, false);
        canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 76;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;
        go.AddComponent<GraphicRaycaster>();
        InventoryEventSystems.EnsureSingle();
        all = go.AddComponent<CanvasGroup>();

        backdrop = InventoryUIFactory.Panel("Background", go.transform, style.Background);
        InventoryUIFactory.Stretch(backdrop.rectTransform);
        backdrop.raycastTarget = true;
        backdrop.gameObject.AddComponent<BookPointer>().reader = this;

        stand = InventoryUIFactory.Rect("Stand", go.transform);
        SocialUI.Place(stand, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        bookGroup = stand.gameObject.AddComponent<CanvasGroup>();
        bookGroup.blocksRaycasts = false;
        still = Graphic("Book");
        leftView = new BookPageView(stand, "Left Page");
        rightView = new BookPageView(stand, "Right Page");
        moving = Graphic("Turning");
        frontView = new BookPageView(stand, "Turning Front");
        backView = new BookPageView(stand, "Turning Back");
        coverView = new BookPageView(stand, "Cover");

        ruler = InventoryUIFactory.Text("Ruler", go.transform, "", 29f, Color.clear);
        SocialUI.Place(ruler.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 4000f), new Vector2(100f, 100f));

        keys = InventoryUIFactory.Rect("Keys", go.transform);
        SocialUI.Place(keys, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 22f), new Vector2(1100f, 44f));
    }

    private BookGraphic Graphic(string name)
    {
        RectTransform rt = InventoryUIFactory.Rect(name, stand);
        SocialUI.Place(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1200f, 900f));
        var g = rt.gameObject.AddComponent<BookGraphic>();
        g.raycastTarget = false;
        return g;
    }

    /// <summary>On narrow screens the book gets smaller instead of standing out.</summary>
    private void Fit()
    {
        Vector2 size = ((RectTransform)canvas.transform).rect.size;
        if (size.x < 10f || size.y < 10f) return;
        float k = Mathf.Min(1f, size.x / (BookShape.HalfWidth * 2f + 110f));
        stand.localScale = new Vector3(k, k, 1f);
    }

    /// <summary>A click or the wheel on the book.</summary>
    internal void Pointed(PointerEventData e, float wheel)
    {
        if (wheel != 0f)
        {
            Ask(wheel < 0f ? 1 : -1);
            return;
        }
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(stand, e.position, null, out Vector2 at)) return;
        float half = book != null && book.IsLetter ? BookShape.PageWidth * 0.5f : BookShape.HalfWidth;
        if (Mathf.Abs(at.x) <= half + 20f && Mathf.Abs(at.y) <= BookShape.PageHeight * 0.5f + 20f) Ask(at.x >= 0f ? 1 : -1);
    }

    // ------------------------------------------------------------------ keys
    private sealed class KeyHint
    {
        public GameObject go;
        public TextMeshProUGUI text;
        public System.Func<bool> useful;
        public System.Func<string> label;
    }

    private void MakeKeys()
    {
        DropKeys();
        nextKey = GlobalInputBinding.CreateIn("Books", new[] { "BookNextPage" }, style.NextPageKeys, "Book: next page", context: this);
        previousKey = GlobalInputBinding.CreateIn("Books", new[] { "BookPreviousPage" }, style.PreviousPageKeys, "Book: previous page", context: this);
        takeKey = GlobalInputBinding.CreateIn("Books", new[] { "BookTake" }, style.TakeKeys, "Book: take", context: this);
        closeKey = GlobalInputBinding.CreateIn("Books", new[] { "BookClose" }, style.CloseKeys, "Book: close", context: this);
        if (hints.Count == 0)
        {
            Hint(() => $"[{previousKey?.KeyLabel}]  Back", () => left > 0, () => Ask(-1), -360f);
            Hint(() => $"[{nextKey?.KeyLabel}]  Next page", () => left < LastLeft, () => Ask(1), 360f);
            Hint(() => $"[{takeKey?.KeyLabel}]  Take", () => MayTake, Take, -120f);
            Hint(() => $"[{closeKey?.KeyLabel}]  Close", () => true, Leave, 120f);
        }
        foreach (KeyHint h in hints)
        {
            h.text.font = style.TextFont(null);
            h.text.text = h.label();
        }
        keys.gameObject.SetActive(style.ShowKeys);
        UpdateKeys();
    }

    private void Hint(System.Func<string> label, System.Func<bool> useful, UnityEngine.Events.UnityAction action, float x)
    {
        Image back = InventoryUIFactory.Panel("Key", keys, new Color(0f, 0f, 0f, 0.45f));
        SocialUI.Place(back.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(x, 0f), new Vector2(220f, 42f));
        back.raycastTarget = true;
        var button = back.gameObject.AddComponent<Button>();
        button.targetGraphic = back;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(action);
        TextMeshProUGUI t = InventoryUIFactory.Text("Label", back.transform, "", 23f, new Color(0.95f, 0.9f, 0.78f), TextAlignmentOptions.Center);
        InventoryUIFactory.Stretch(t.rectTransform);
        hints.Add(new KeyHint { go = back.gameObject, text = t, useful = useful, label = label });
    }

    private void UpdateKeys()
    {
        if (pages == null || phase == Phase.Closed) return;
        bool now = phase == Phase.Reading || phase == Phase.Turning;
        foreach (KeyHint h in hints)
        {
            bool on = now && h.useful();
            if (h.go.activeSelf != on) h.go.SetActive(on);
        }
    }

    private void DropKeys()
    {
        nextKey?.Dispose();
        previousKey?.Dispose();
        takeKey?.Dispose();
        closeKey?.Dispose();
        nextKey = previousKey = takeKey = closeKey = null;
    }
}

/// <summary>Clicks and the mouse wheel on the open book.</summary>
[AddComponentMenu("")]
public class BookPointer : MonoBehaviour, IPointerClickHandler, IScrollHandler
{
    internal BookReader reader;

    public void OnPointerClick(PointerEventData e)
    {
        if (reader != null && e.button == PointerEventData.InputButton.Left) reader.Pointed(e, 0f);
    }

    public void OnScroll(PointerEventData e)
    {
        if (reader != null && Mathf.Abs(e.scrollDelta.y) > 0.01f) reader.Pointed(e, e.scrollDelta.y);
    }
}
