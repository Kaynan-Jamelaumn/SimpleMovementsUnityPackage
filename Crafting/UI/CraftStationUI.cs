using System;
using System.Collections.Generic;
using System.Text;
using RuneMagic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The window of the crafting station the local player is working (built from code, one per machine).
/// <list type="bullet">
/// <item>Left: the materials in the inventory the station takes (and its free supplies) with Put; the pieces on the
/// station - pick one to work it, take it back. An assembly's fitted parts are listed under it, and can be picked by
/// the areas that finish a part in place (<see cref="CraftMode.AcceptsFitted"/>).</item>
/// <item>Middle: the work areas the station has (forge, anvil, quench and temper, grinding and finishing, sharpening,
/// ore bench, furnace, crucible, tannery, cutting table, assembly bench), each a work surface drawn from the real
/// state and worked with the hands - hold and release to strike, drag to grind, stroke the stone, scrape the hide,
/// tilt the crucible, keep the rhythm of the awl. Under the surface, two lines of what the station answered (also kept
/// in "What happened"), then how the area is worked, with the arm's tiredness at its end.</item>
/// <item>Right: what the selected piece looks, sounds and feels like (and what the station's instruments say), the
/// state of the fires, vats and tank, what just happened. A test station adds the numbers behind everything.</item>
/// </list>
/// Everything goes through the player's <see cref="CraftKnowledge"/>: metals are named only once known, heat is a
/// colour until a thermometer has taught what it means. It is an open panel of the player's inventory while shown.
/// <para>The forge's bellows, the anvil, the quench tank, the wheel, the whetstone, the crucible, the ore bench and the
/// carving bench can also be worked with the hands in 3D (<see cref="CraftHandsOn"/>, the area's "by hand" button or the
/// By Hand key, H by default): the window steps aside and comes back when the tool is put down.</para>
/// <para>Each visit (another station, or another player) starts with fresh work areas; closing and reopening the window
/// at the same station keeps them. The player's arm is theirs for the session: it is as tired as it was when the window
/// closed, and rested since. The window scales down to fit a smaller or wider screen; at 1920 x 1080 the work surface
/// is shown pixel for pixel.</para>
/// <para>It wears the warm workshop look the Runebound windows share (<see cref="CraftStyle"/>, <see cref="RuneUI"/>):
/// three wood-brown cards under a title bar that holds the practice in the open area's craft, the Journal and the close
/// button (or Escape); the work surface sits in a brass-rimmed frame, what the station answers fades in under it, and the
/// journal opens as a book of parchment over the window.</para>
/// </summary>
public class CraftStationUI : MonoBehaviour, IExclusivePanel
{
    private static CraftStationUI instance;

    /// <summary>A player's arm, kept for the session: as tired as it was when the window closed, and rested since.</summary>
    private sealed class Arm
    {
        public CraftHands hands;
        public float putDownAt = -1f;
    }
    private static readonly Dictionary<CombatEntity, Arm> arms = new Dictionary<CombatEntity, Arm>();

    /// <summary>A row of the piece list, updated in place (a row is never pulled away under a click).</summary>
    private sealed class PieceRow
    {
        public string id, text;
        public int depth;
        public Button button;
        public TMP_Text label;
        public bool on, can = true;
    }

    /// <summary>A row of the material list, updated in place.</summary>
    private sealed class MaterialRow
    {
        public ItemSO item;
        public TextMeshProUGUI label;
        public Button all;
        public TMP_Text allLabel;
    }

    private CraftStation station, lastStation;
    private CombatEntity player, lastPlayer;
    private InventoryManager registeredWith;
    private bool managesCursor, hudFocus, journalOpen;
    private CursorLockMode previousLock;
    private bool previousVisible;
    private float refreshTimer, drawTimer;
    private string selected, tabSignature;
    private int journalTab;
    private bool changingSelection;
    private int quiet;

    private Canvas canvas;
    private RuneWindow window;
    private RectTransform windowRect;
    private Vector2 fittedTo;
    private TextMeshProUGUI title, subtitle, hint, lookText, statusText, logText, journalText, assayText, guideText, practiceText;
    /// <summary>What the station answered, under the work surface (it fades in as it changes, an icon for its tone).</summary>
    private RuneMessage messageLine;
    private RectTransform materialList, pieceList, tabRow, craftRow, controls, journalPanel, journalPages, testRow, guideRow, assayRow, armBar, practice;
    private ScrollRect controlsScroll;
    private RuneMeter armMeter;
    private RuneFadeIn journalFade;
    private int journalShown = -1;
    private Button takeButton, scrapButton, assayButton, turnButton, guideButton, clearButton, journalButton;
    private CraftGuide.Step? guide;
    private int craftShown = -1;
    private CraftCanvasView view;
    private readonly List<CraftMode> modes = new List<CraftMode>();
    private readonly List<Button> tabButtons = new List<Button>();
    private readonly List<Button> journalTabs = new List<Button>();
    private readonly List<(CraftPiece piece, int depth)> listed = new List<(CraftPiece, int)>();
    private readonly List<PieceRow> pieceRows = new List<PieceRow>();
    private readonly List<ItemSO> materialItems = new List<ItemSO>();
    private readonly List<MaterialRow> materialRows = new List<MaterialRow>();
    private bool listsBuilt;
    private CraftMode mode, reopen;
    private CraftHandsOn handsOn;
    private CraftKnowledge knowledge;
    private readonly List<string> log = new List<string>();
    private readonly CraftConfirm confirm = new CraftConfirm();
    /// <summary>A network client's requests still waiting for the station's answer, each with its callback.</summary>
    private readonly CraftAnswerWaits waits = new CraftAnswerWaits();
    /// <summary>Where the rules run: the settings the hand turned, only the latest of each, on their way (ten times a second).</summary>
    private readonly CraftSettingQueue settings = new CraftSettingQueue();
    private readonly List<CraftRequest> settingsDue = new List<CraftRequest>();
    /// <summary>The events the request being run here raised (offline and on the host), for its answer.</summary>
    private List<CraftEvent> capture;
    private IReadOnlyList<CraftEvent> answerEvents = NoEvents;
    private static readonly CraftEvent[] NoEvents = new CraftEvent[0];
    private float messageUntil;
    private int armLevel;

    private const int Order = 58;
    public const int SurfaceWidth = 720, SurfaceHeight = 400;
    /// <summary>
    /// The window at the reference resolution (1920 x 1080); it scales down to fit a smaller canvas. Inside its frame (34
    /// units each side) the three cards and the two gaps between them take 1604: <see cref="LeftWidth"/>, the work card
    /// (the surface's frame and <see cref="WorkPadding"/> on each side: 752) and <see cref="RightWidth"/>.
    /// </summary>
    private static readonly Vector2 WindowSize = new Vector2(1672f, 1010f);
    private const float LeftWidth = 380f, RightWidth = 440f, CardGap = 16f;
    private const int WorkPadding = 12;
    /// <summary>The dark frame round the work surface: the panel is the surface plus this on every side, so the drawing is shown pixel for pixel.</summary>
    private const float SurfaceInset = 4f;
    /// <summary>The most pieces "All" puts at once (each still a piece of its own); with more it says "+20".</summary>
    private const int PutAtOnce = 20;
    /// <summary>The arm's bar by its level (<see cref="CraftHands.Level"/>): fresh, tiring, heavy, spent - the steps its words change at.</summary>
    private static readonly Color[] ArmColours = { RuneUI.Good, RuneUI.Accent, RuneUI.Warn, RuneUI.Bad };
    private static readonly string[] JournalTabs = { "Mastery", "Metals", "Ores", "Heat", "Quenching", "Made", "Insights", "Experiments" };
    private static readonly RuneIcon[] JournalIcons =
        { RuneIcon.Hammer, RuneIcon.Anvil, RuneIcon.Diamond, RuneIcon.Flame, RuneIcon.Drop, RuneIcon.Check, RuneIcon.Sparkle, RuneIcon.Quill };

    /// <summary>The window's ink: cream, muted, faint, honey, good, warn, bad (<see cref="CraftStyle.Ink"/>).</summary>
    private static RuneInk Ink => CraftStyle.Ink;

    public string PanelName => station != null ? "Crafting: " + station.DisplayName : "Crafting";
    public CraftStation Station => station;
    public CombatEntity Player => player;
    /// <summary>The player's hands (their tremble; practice steadies them). One arm per player for the session.</summary>
    public CraftHands Hands { get; private set; } = new CraftHands(1);
    public string SelectedId => selected;
    public CraftPiece SelectedPiece => station?.Workshop?.Piece(selected);
    public CraftJournalData Known => player != null ? CraftKnowledge.For(player)?.Data : null;
    /// <summary>Is it dark here (heat colours show earlier)?</summary>
    public bool Dark => station != null && station.Workshop != null && station.Workshop.Variable("night") > 0.5;

    // ------------------------------------------------------------------ opening
    public static void Show(CraftStation s, CombatEntity p)
    {
        if (s == null || p == null)
            return;
        if (instance == null)
        {
            InventoryEventSystems.EnsureSingle();
            var go = new GameObject("Craft Station UI");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<CraftStationUI>();
            instance.Build();
        }
        instance.Open(s, p);
    }

    private void Open(CraftStation s, CombatEntity p)
    {
        if (station != s || player != p)
        {
            if (station != null)
            {
                // Another station or player while the window is open: the work in hand is finished at the old one, still attached.
                PutDown();
                if (player != null && arms.TryGetValue(player, out Arm left))
                    left.putDownAt = Time.unscaledTime;
                Detach();
            }
            // Detach forgets the station and player; the visit is new when they differ from the last ones.
            bool newVisit = s != lastStation || p != lastPlayer;
            if (newVisit)
            {
                CreateModes(); // fresh areas: nothing the window holds moves to another station or player
                log.Clear();
                craftShown = -1;
            }
            station = lastStation = s;
            player = lastPlayer = p;
            s.BeginTending(p);
            s.WorkshopEvent += OnEvent;
            s.LocalMessage += Message;
            s.Logged += OnLogged; // what the hands were told at a 3D work place
            s.Answered += OnAnswered;
            s.Learnt += OnLearnt; // a network client: what the server's journal learnt
            knowledge = CraftKnowledge.For(p);
            if (knowledge != null) knowledge.Learnt += OnLearnt;
            Hands = ArmOf(p, s);
            armLevel = 0;
            tabSignature = null;
            listsBuilt = false;
            selected = null;
            // Back at the same station: the area left open is open again, as it was.
            if (!newVisit && reopen != null && reopen.Available(s)) SetMode(reopen);
            reopen = null;
        }
        bool shown = canvas.gameObject.activeSelf;
        canvas.gameObject.SetActive(true);
        if (!shown) window.Play(); // the window settles into place as it opens
        FitWindow();
        Register();
        Refresh(true);
    }

    /// <summary>How steady the hands are from practice (items made, insights had).</summary>
    private static double Skill(CraftJournalData d) => CraftJournal.HandSkill(d);

    /// <summary>
    /// The player's arm, the same at every station for the session: still as tired as it was when the window closed, and
    /// rested since (as an arm rests: properly after a couple of seconds still) - closing the window does not rest it at once.
    /// </summary>
    private static CraftHands ArmOf(CombatEntity p, CraftStation s)
    {
        List<CombatEntity> gone = null;
        foreach (CombatEntity k in arms.Keys)
            if (k == null) (gone ??= new List<CombatEntity>()).Add(k); // players that are gone
        if (gone != null)
            foreach (CombatEntity k in gone) arms.Remove(k);
        if (!arms.TryGetValue(p, out Arm arm))
            arms[p] = arm = new Arm { hands = new CraftHands(p.GetHashCode()) };
        else if (arm.putDownAt >= 0f)
            arm.hands.Rest(Mathf.Max(0f, Time.unscaledTime - arm.putDownAt));
        arm.putDownAt = -1f;
        arm.hands.skill = CraftMath.Clamp01(Skill(CraftKnowledge.For(p)?.Data));
        arm.hands.fatigueRelief = s.Rules?.Settings?.mastery?.fatigueRelief ?? 0.4f;
        return arm.hands;
    }

    /// <summary>The work areas, new: made for each visit, so that nothing the window holds moves to another station or player.</summary>
    private void CreateModes()
    {
        mode = reopen = null;
        modes.Clear();
        modes.Add(new CraftForgeMode());
        modes.Add(new CraftAnvilMode());
        modes.Add(new CraftQuenchMode());
        modes.Add(new CraftGrindMode());
        modes.Add(new CraftSharpenMode());
        modes.Add(new CraftCarveMode());
        modes.Add(new CraftWoodshopMode());
        modes.Add(new CraftOreMode());
        modes.Add(new CraftFurnaceMode());
        modes.Add(new CraftCrucibleMode());
        modes.Add(new CraftTanneryMode());
        modes.Add(new CraftCuttingMode());
        modes.Add(new CraftFibreMode());
        modes.Add(new CraftTailorMode());
        modes.Add(new CraftLapidaryMode());
        modes.Add(new CraftJewellerMode());
        modes.Add(new CraftGearSettingMode());
        modes.Add(new CraftKitchenMode());
        modes.Add(new CraftSausageMode());
        modes.Add(new CraftAssemblyMode());
        foreach (CraftMode m in modes) m.Attach(this);
        tabSignature = null;
        if (!guideKeysChecked)
        {
            guideKeysChecked = true; // the guide names each area by its type's name: say once if one was renamed alone
            CraftGuide.KeysMatch(modes.ConvertAll(m => m.GetType()).ToArray());
        }
    }

    private static bool guideKeysChecked;

    /// <summary>The work area of type <typeparamref name="T"/> of this visit (one area reading another's choice: the anvil the forge's depth; the wheel the fibre bench's bath).</summary>
    public T Area<T>() where T : CraftMode
    {
        foreach (CraftMode m in modes)
            if (m is T t) return t;
        return null;
    }

    /// <summary>Closes the window if it shows <paramref name="s"/> (the server ended the visit).</summary>
    public static void Close(CraftStation s)
    {
        if (instance != null && instance.station == s && s != null)
            instance.Hide();
    }

    public static bool IsOpen => instance != null && instance.station != null && (instance.canvas.gameObject.activeSelf || instance.HandsOnActive);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        instance = null;
        arms.Clear();
    }

    private void Update()
    {
        if (station == null || player == null || !station.isActiveAndEnabled || !player.isActiveAndEnabled || station.Workshop == null)
        {
            Hide(); // the station is gone, or (a network client) the server's workshop is no longer followed
            return;
        }
        Vector3 a = station.InteractionPoint.position, b = player.transform.position;
        a.y = b.y = 0f;
        if (Vector3.Distance(a, b) > station.InteractionRange * 1.6f + 0.5f)
        {
            Hide();
            return;
        }
        FitWindow();
        SendSettings(false); // what the hand turned, ten times a second
        if (HandsOnActive)
            return; // the hammer, the bellows, the wheel...: the 3D work place has the mouse and the view
        if (Cursor.lockState != CursorLockMode.None)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
        bool inventoryOpen = InventoryManager.IsInventoryOpenFor(player);
        SetHudFocus(!inventoryOpen);
        if (!inventoryOpen && !journalOpen && mode != null && mode.HandsOnMode != CraftHandsOnMode.None && StationControls.Pressed(StationControl.ByHand))
        {
            mode.TakeUpByHand(); // not while the hands are at work on the drawing: it says so
            return;
        }
        float dt = Time.unscaledDeltaTime;
        Hands.Rest(dt);
        mode?.Tick(dt);
        // The surface: 20 times a second, or every frame (up to 60 a second) while the area shows something moving.
        drawTimer += dt;
        float every = mode != null && mode.LiveDraw ? 1f / 60f : 1f / 20f;
        if (drawTimer >= every)
        {
            drawTimer = Mathf.Min(drawTimer - every, every);
            Draw();
        }
        ShowArm();
        refreshTimer += dt;
        if (refreshTimer >= 0.25f)
        {
            refreshTimer = 0f;
            SendSettings(true); // in the workshop before the areas read it back into their controls
            Refresh(false);
            if (hint != null) hint.text = mode != null ? mode.Hint : "";
        }
        if (messageLine != null && messageLine.Current.Length > 0 && Time.unscaledTime > messageUntil)
            messageLine.Show("");
        if (waits.Count > 0 && waits.Expire(Time.unscaledTimeAsDouble) > 0)
            Message(CraftAnswerWaits.NoAnswer, true);
    }

    /// <summary>
    /// The window scales down to fit a canvas smaller than it (a wide or a small screen; never up), again whenever the
    /// canvas changes size. The work surface maps the pointer through its rectangle, so the hands stay exact.
    /// </summary>
    private void FitWindow()
    {
        if (windowRect == null || canvas == null)
            return;
        Vector2 size = ((RectTransform)canvas.transform).rect.size;
        if (size == fittedTo || size.x <= 0f || size.y <= 0f)
            return;
        fittedTo = size;
        float k = Mathf.Clamp(Mathf.Min((size.x - 20f) / WindowSize.x, (size.y - 20f) / WindowSize.y), 0.25f, 1f);
        windowRect.localScale = new Vector3(k, k, 1f);
    }

    /// <summary>
    /// The arm at the end of the hint row: a bar that empties as it tires, coloured by how tired it is - green fresh, gold
    /// tiring, orange heavy, red and trembling spent (steady with reduced motion; <see cref="CraftHands.Level"/>, the steps its words change at); the
    /// words, in the open area's terms (<see cref="CraftMode.ArmWords"/>: blows or the hand's other work), go into the
    /// message row when it crosses into a worse state (it has to rest a little before they come again).
    /// </summary>
    private void ShowArm()
    {
        if (armMeter == null)
            return;
        float f = (float)Hands.fatigue;
        armMeter.Value = 1f - f;
        int now = CraftHands.Level(f);
        Color col = ArmColours[now];
        if (armMeter.Color != col) armMeter.Color = col;
        var shake = new Vector2(now >= 3 && !GameSettings.ReduceMotion ? Mathf.Sin(Time.unscaledTime * 40f) * 1.5f : 0f, 0f);
        if (armBar.anchoredPosition != shake) armBar.anchoredPosition = shake;
        int level = now;
        if (level < armLevel && f > CraftHands.LevelFrom(armLevel) - 0.1f) level = armLevel;
        if (level > armLevel) Say(Ink.Warn(mode?.ArmWords(level) ?? CraftHands.FeelingAt(level, false)), false, false, 0f, RuneMessage.Tone.Warn);
        armLevel = level;
    }

    private void SetHudFocus(bool on)
    {
        if (on == hudFocus)
            return;
        hudFocus = on;
        if (on) HudFocus.Take();
        else HudFocus.Release();
    }

    private void Hide()
    {
        if (HandsOnActive)
        {
            CraftHandsOn h = handsOn;
            handsOn = null;
            h.End(false, false);
        }
        handsOn = null;
        if (station != null)
        {
            CraftMode open = mode;
            PutDown(true);
            reopen = open; // reopened at the same station, the window opens on it again
        }
        else
            SetMode(null);
        if (player != null && arms.TryGetValue(player, out Arm arm))
            arm.putDownAt = Time.unscaledTime; // the arm rests from now
        Detach();
        confirm.Clear();
        SetHudFocus(false);
        Unregister();
        if (canvas != null && canvas.gameObject.activeSelf)
            canvas.gameObject.SetActive(false);
    }

    /// <summary>
    /// The hands leave the work (the window closes, or turns to another station or player) while the station is still
    /// attached: the selected piece is let go and the area closed, so what is pending is sent to the piece it was done
    /// on. As the window closes (<paramref name="closing"/>), hand work the area keeps for when it is opened here again is
    /// said to wait (<see cref="CraftMode.Kept"/>); otherwise - or turning to another station or player, where the areas
    /// start afresh - hand work that cannot be kept (<see cref="CraftMode.Busy"/>) is said to be left unfinished.
    /// </summary>
    private void PutDown(bool closing = false)
    {
        string busy = mode?.Busy, kept = closing ? mode?.Kept : null;
        ChangeSelection(null);
        SetMode(null);
        if (!string.IsNullOrEmpty(kept))
            Tell(kept);
        else if (!string.IsNullOrEmpty(busy))
            Tell($"You stopped {busy} before it was done.");
    }

    private void Detach()
    {
        // The callbacks of requests never answered run now, as unanswered - also when the station itself is gone (they
        // must not run in a later visit).
        waits.DropAll();
        if (station != null)
        {
            SendSettings(true); // the last value the hand turned reaches the station before the hands leave it
            station.WorkshopEvent -= OnEvent;
            station.LocalMessage -= Message;
            station.Logged -= OnLogged;
            station.Answered -= OnAnswered;
            station.Learnt -= OnLearnt;
            if (player != null) station.EndTending(player);
        }
        if (knowledge != null) knowledge.Learnt -= OnLearnt; // the player's journal: also when the station is gone
        knowledge = null;
        waits.DropAll(); // one a callback above sent meanwhile
        settings.Clear(); // turned for a station that is gone
        station = null;
        player = null;
        journalOpen = false;
    }

    private void OnDestroy()
    {
        Hide();
        if (instance == this)
            instance = null;
    }

    private void Register()
    {
        InputBindingStore.BlockGameplayInput(this); // the station's keys only: no jumping, dashing or casting from the bench
        if (registeredWith != null || managesCursor)
            return;
        InventoryManager inv = player != null ? InventoryManager.For(player) : null;
        if (inv != null)
        {
            registeredWith = inv;
            inv.RegisterPanel(this);
        }
        else
        {
            managesCursor = true;
            previousLock = Cursor.lockState;
            previousVisible = Cursor.visible;
        }
    }

    private void Unregister()
    {
        InputBindingStore.UnblockGameplayInput(this);
        if (registeredWith != null)
        {
            InventoryManager inv = registeredWith;
            registeredWith = null;
            inv.UnregisterPanel(this);
        }
        if (managesCursor)
        {
            managesCursor = false;
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisible;
        }
    }

    public void ClosePanel()
    {
        if (HandsOnActive)
        {
            handsOn.End(false); // Escape at the anvil: back to the game (the work stays as it is)
            return;
        }
        if (journalOpen)
        {
            journalOpen = false;
            Refresh(true);
            return;
        }
        Hide();
    }

    // ------------------------------------------------------------------ building
    private void Build()
    {
        CreateModes();

        canvas = UITheme.Canvas("Craft Station", Order, transform);
        Transform c = canvas.transform;
        // The world behind dims a little and keeps the clicks that miss the window (none reaches the game).
        Image backdrop = InventoryUIFactory.Panel("Backdrop", c, new Color(0.02f, 0.012f, 0.008f, 0.24f));
        InventoryUIFactory.Stretch(backdrop.rectTransform);
        window = RuneUI.Window(c, "Window", WindowSize, "", Hide, null, RuneIcon.Anvil);
        windowRect = window.Root;
        title = window.Title;
        subtitle = window.Subtitle;
        subtitle.enableAutoSizing = true; // a lapidary's whole kit still fits its line
        subtitle.fontSizeMin = 11f;
        subtitle.fontSizeMax = 15f;
        window.Footer.gameObject.SetActive(false); // the station's buttons are in its cards
        BuildTitleBar();

        // Three cards side by side: what goes on the station, the work, what is seen.
        InventoryUIFactory.Horizontal(window.Content.gameObject, CardGap);

        // Left: materials and pieces.
        RectTransform left = Card("Materials", LeftWidth, 0f, 14);
        CraftStyle.Header(left, "Your materials", RuneIcon.Bag);
        materialList = RuneUI.Scroll(left, "Material List", out _, 6f);
        FixHeight(materialList, 300f);
        CraftStyle.Header(left, "On the station", RuneIcon.Anvil);
        pieceList = RuneUI.Scroll(left, "Piece List", out _, 4f);
        RectTransform pieceButtons = UITheme.Row("Piece Buttons", left, 38f, 8f);
        pieceButtons.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
        takeButton = RuneUI.CompactButton(pieceButtons, "Take", Take, RuneButtonKind.Primary, 0f, 38f, 16f);
        turnButton = RuneUI.CompactButton(pieceButtons, "Turn over", () => Send(new CraftRequest(CraftRequestKind.Turn, selected)), RuneButtonKind.Secondary, 0f, 38f, 16f);
        scrapButton = RuneUI.CompactButton(pieceButtons, "Scrap", Scrap, RuneButtonKind.Danger, 0f, 38f, 16f);

        // Middle: the work areas. The card's inside is exactly as wide as the surface's frame (the 720 x 400 drawing and a
        // dark rim round it), so at 1920 x 1080 the drawing is shown pixel for pixel.
        RectTransform mid = Card("Work", SurfaceWidth + 2f * SurfaceInset + 2f * WorkPadding, 0f, WorkPadding);
        // A workshop with many work areas groups them by craft: the crafts above, the areas of the one chosen below.
        craftRow = UITheme.Row("Crafts", mid, 28f, 6f);
        craftRow.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
        tabRow = UITheme.Row("Tabs", mid, 32f, 6f);
        tabRow.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
        Image frame = RuneUI.Rounded("Surface", mid, RuneUI.Sunken, 8);
        InventoryUIFactory.Size(frame, -1f, SurfaceHeight + 2f * SurfaceInset);
        var raw = new GameObject("Work Surface", typeof(RectTransform), typeof(RawImage));
        raw.transform.SetParent(frame.transform, false);
        InventoryUIFactory.Stretch((RectTransform)raw.transform, SurfaceInset, SurfaceInset);
        view = raw.AddComponent<CraftCanvasView>();
        view.Build(SurfaceWidth, SurfaceHeight);
        view.Pointer += OnPointer;
        RuneUI.OutlineOver(frame.transform, RuneUI.A(RuneUI.Amber, 0.5f), 8, 1.5f); // a thin brass rim, clear of the drawing
        // What the station answered (up to two lines, under the surface where the eyes are), then how the area is worked
        // and the arm.
        messageLine = RuneUI.Message(mid, false, 34f);
        messageLine.text.fontSizeMin = 11f;
        messageLine.text.fontSizeMax = 15f;
        messageLine.text.maxVisibleLines = 2;
        CraftStyle.WarmTags(messageLine.text);
        RectTransform hintRow = UITheme.Row("Hint", mid, 32f, 10f);
        hintRow.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
        hint = CraftStyle.Label(hintRow, "", 13f);
        InventoryUIFactory.Size(hint, -1f, 32f, 1f);
        TwoLines(hint, 13f);
        BuildArm(hintRow);
        // The work area's own controls take the rest of the card and scroll when an area has more than fits under the
        // surface (a plain stack ran out of the bottom of the panel, over the window's edge).
        controls = RuneUI.Scroll(mid, "Controls", out controlsScroll, 6f);

        // Right: what is seen.
        RectTransform right = Card("Look", RightWidth, 1f, 14);
        CraftStyle.Header(right, "What you see", RuneIcon.Eye);
        RectTransform lookArea = RuneUI.Scroll(right, "Look", out _, 6f);
        FixHeight(lookArea, 300f);
        lookText = Paragraph(lookArea, 15f, RuneUI.Text);
        // What comes next for the piece picked, and a button to go to that work.
        guideRow = UITheme.Row("Next", right, 36f, 8f);
        guideRow.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
        guideText = CraftStyle.Label(guideRow, "", 13f, RuneUI.Accent);
        InventoryUIFactory.Size(guideText, -1f, 34f, 1f);
        TwoLines(guideText, 13f);
        guideButton = RuneUI.CompactButton(guideRow, "Go", GoToGuide, RuneButtonKind.Primary, 64f, 30f, 14f);
        // The assay kit (where the station has one): the readout goes under what the piece looks like, a line an element.
        assayRow = UITheme.Row("Assay", right, 36f, 8f);
        assayRow.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = false;
        assayButton = RuneUI.CompactButton(assayRow, "Assay", () => Send(new CraftRequest(CraftRequestKind.Assay, selected)), RuneButtonKind.Secondary, 110f, 30f, 14f);
        assayText = CraftStyle.Label(assayRow, "", 12f);
        InventoryUIFactory.Size(assayText, -1f, 34f, 1f);
        TwoLines(assayText, 12f);
        CraftStyle.Header(right, "The workshop", RuneIcon.Flame);
        RectTransform statusArea = RuneUI.Scroll(right, "Status", out _, 6f);
        FixHeight(statusArea, 170f);
        statusText = Paragraph(statusArea, 13f, RuneUI.Muted);
        testRow = UITheme.Row("Test", right, 32f, 6f);
        testRow.GetComponent<HorizontalLayoutGroup>().childForceExpandWidth = true;
        foreach ((string label, float seconds) in new[] { ("+10 s", 10f), ("+1 min", 60f), ("+5 min", 300f), ("+30 min", 1800f) })
        {
            float s = seconds;
            RuneUI.CompactButton(testRow, label, () => Send(new CraftRequest(CraftRequestKind.Wait) { a = s }), RuneButtonKind.Soft, 0f, 30f, 13f);
        }
        clearButton = RuneUI.CompactButton(testRow, "Clear all", ClearAll, RuneButtonKind.Danger, 0f, 30f, 13f);
        CraftStyle.Header(right, "What happened", RuneIcon.Clock);
        RectTransform logArea = RuneUI.Scroll(right, "Log", out _, 6f);
        logText = Paragraph(logArea, 13f, RuneUI.Muted);

        BuildJournal();
        journalPanel.gameObject.SetActive(false);
        canvas.gameObject.SetActive(false);
    }

    /// <summary>
    /// The title bar's own pieces, before the close button: the practice in the open area's craft on a small plaque, and the
    /// Journal. A few embers drift up behind the title.
    /// </summary>
    private void BuildTitleBar()
    {
        Transform bar = window.CloseButton.transform.parent;
        int at = window.CloseButton.transform.GetSiblingIndex();

        Image plaque = RuneUI.Rounded("Practice", bar, RuneUI.A(RuneUI.Sunken, 0.55f), RuneUI.RadiusChip);
        RuneUI.OutlineOver(plaque.transform, RuneUI.A(RuneUI.Line, 0.14f), RuneUI.RadiusChip, 1f);
        HorizontalLayoutGroup h = InventoryUIFactory.Horizontal(plaque.gameObject, 8f);
        h.padding = new RectOffset(10, 12, 4, 4);
        h.childForceExpandHeight = false;
        InventoryUIFactory.Size(plaque, 380f, 34f, 0f);
        RuneUI.Icon(plaque.transform, RuneIcon.Hammer, RuneUI.A(RuneUI.Accent, 0.85f), 16f);
        practiceText = RuneUI.Label(plaque.transform, "", 14f, RuneUI.Text);
        practiceText.textWrappingMode = TextWrappingModes.NoWrap;
        practiceText.overflowMode = TextOverflowModes.Ellipsis;
        practiceText.enableAutoSizing = true;
        practiceText.fontSizeMin = 11f;
        practiceText.fontSizeMax = 14f;
        InventoryUIFactory.Size(practiceText, -1f, 26f, 1f);
        practice = plaque.rectTransform;
        practice.SetSiblingIndex(at);
        practice.gameObject.SetActive(false); // shown while a work area is open

        journalButton = RuneUI.Button(bar, "Journal", ToggleJournal, RuneButtonKind.Secondary, false, 140f, 38f, RuneIcon.Book);
        journalButton.transform.SetSiblingIndex(at + 1);

        // Embers over the title, as over a forge (none with reduced motion).
        RectTransform embers = UITheme.Area("Embers", window.Sheet, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(24f, -118f), new Vector2(-24f, -10f));
        embers.SetSiblingIndex(window.Content.parent.GetSiblingIndex()); // over the window's body, under its text
        RuneMotes motes = embers.gameObject.AddComponent<RuneMotes>();
        motes.count = 8;
        motes.color = RuneUI.Ember;
        motes.maxAlpha = 0.14f;
    }

    /// <summary>
    /// A card of the window's content, <paramref name="width"/> wide (growing into any width left with
    /// <paramref name="grow"/>) and as tall as the content; returns it (its children go top to bottom).
    /// </summary>
    private RectTransform Card(string name, float width, float grow, int padding)
    {
        RectTransform card = RuneUI.Card(window.Content, name, padding, 8f);
        LayoutElement le = InventoryUIFactory.Size(card, width, -1f, grow);
        if (grow > 0f) le.minWidth = 200f;
        return card;
    }

    /// <summary>Gives a list made by <see cref="RuneUI.Scroll"/> a fixed height (by default it takes the free height).</summary>
    private static void FixHeight(RectTransform list, float height)
    {
        LayoutElement le = list.parent.parent.GetComponent<LayoutElement>();
        le.flexibleHeight = 0f;
        le.minHeight = le.preferredHeight = height;
    }

    /// <summary>A block of rich text in a scrolling list: it wraps and takes the height of its text.</summary>
    private static TextMeshProUGUI Paragraph(RectTransform list, float size, Color color, bool onPaper = false)
    {
        TextMeshProUGUI t = RuneUI.Paragraph(list, "", size, color);
        t.lineSpacing = 2f;
        CraftStyle.WarmTags(t, onPaper); // what the rest of the game colours in its own text, in the window's ink
        return t;
    }

    /// <summary>A text of up to two lines that shrinks (down to 10 pt) to stay in its box, and ends in "..." if even that is not enough.</summary>
    private static void TwoLines(TextMeshProUGUI t, float size)
    {
        t.textWrappingMode = TextWrappingModes.Normal;
        t.enableAutoSizing = true;
        t.fontSizeMin = 10f;
        t.fontSizeMax = size;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.maxVisibleLines = 2;
    }

    /// <summary>The arm at the end of the hint row: a small label and a bar that empties as it tires (see <see cref="ShowArm"/>).</summary>
    private void BuildArm(RectTransform row)
    {
        TextMeshProUGUI label = RuneUI.Label(row, "Arm", 12f, RuneUI.Faint, FontStyles.SmallCaps | FontStyles.Bold, TextAlignmentOptions.MidlineRight);
        label.characterSpacing = 2f;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(label, 40f, 30f, 0f);
        RectTransform slot = InventoryUIFactory.Rect("Arm", row);
        InventoryUIFactory.Size(slot, 96f, 30f, 0f);
        armMeter = RuneUI.Meter(slot, ArmColours[0], 8f);
        armBar = (RectTransform)armMeter.transform;
        UITheme.Place(armBar, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, -4f), new Vector2(0f, 4f));
        armMeter.Snap(1f);
    }

    /// <summary>
    /// The journal: an open book over the window's content - its sections on the left page, with the way back to the work,
    /// and the chosen one written on the right page.
    /// </summary>
    private void BuildJournal()
    {
        journalPanel = InventoryUIFactory.Rect("Journal", window.Content);
        journalPanel.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        InventoryUIFactory.Stretch(journalPanel);
        CanvasGroup group = journalPanel.gameObject.AddComponent<CanvasGroup>();
        journalFade = journalPanel.gameObject.AddComponent<RuneFadeIn>();
        journalFade.group = group;
        Image shade = RuneUI.Rounded("Shade", journalPanel, RuneUI.A(RuneUI.Base, 0.94f), RuneUI.RadiusCard);
        shade.raycastTarget = true; // nothing under the book is clicked through it
        InventoryUIFactory.Stretch(shade.rectTransform);
        RectTransform book = InventoryUIFactory.Rect("Book", journalPanel);
        InventoryUIFactory.Stretch(book, 40f, 10f);
        RuneUI.Book(book, out RectTransform leftPage, out RectTransform rightPage, 0.62f, 1.38f);

        TextMeshProUGUI heading = RuneUI.Label(leftPage, "Your journal", 24f, RuneUI.Heading, FontStyles.SmallCaps | FontStyles.Bold);
        heading.characterSpacing = 3f;
        heading.textWrappingMode = TextWrappingModes.NoWrap;
        InventoryUIFactory.Size(heading, -1f, 34f, 1f);
        RuneUI.Divider(leftPage, true);
        for (int i = 0; i < JournalTabs.Length; i++)
        {
            int index = i;
            RuneButton b = RuneUI.Row(leftPage, 40f, () => { journalTab = index; Refresh(true); }, true, 10f);
            b.name = "Section " + JournalTabs[i];
            b.icon = RuneUI.Icon(b.face, JournalIcons[i], Color.white, 18f);
            b.label = RuneUI.Label(b.face, JournalTabs[i], 16f, Color.white);
            InventoryUIFactory.Size(b.label, -1f, 28f, 1f);
            b.Refresh();
            journalTabs.Add(b);
        }
        RectTransform space = InventoryUIFactory.Rect("Space", leftPage);
        InventoryUIFactory.Size(space, -1f, 0f, 1f).flexibleHeight = 1f;
        RuneUI.Button(leftPage, "Back to the work", () => { journalOpen = false; Refresh(true); }, RuneButtonKind.Secondary, true, 0f, 40f, RuneIcon.ChevronLeft);

        RuneUI.Bookmark(rightPage, 56f, 70f, RuneUI.A(RuneUI.Heading, 0.85f));
        journalPages = RuneUI.Scroll(rightPage, "Pages", out _, 8f, true);
        journalText = Paragraph(journalPages, 16f, RuneUI.Ink, true);
        journalText.lineSpacing = 4f;
    }

    private void ToggleJournal()
    {
        journalOpen = !journalOpen;
        Refresh(true);
    }

    /// <summary>Builds the window without opening it (Edit Mode tests); returns its canvas, inactive.</summary>
    internal Canvas BuildForTests()
    {
        if (canvas == null)
            Build();
        return canvas;
    }

    // ------------------------------------------------------------------ modes
    private void SetMode(CraftMode m)
    {
        if (mode == m)
            return;
        // A fitted part stays picked only in an area that works fitted parts; another opens on its assembly.
        CraftPiece sel = SelectedPiece;
        if (m != null && sel != null && sel.location == CraftLocation.Assembled && !m.AcceptsFitted(sel))
            ChangeSelection(station?.Workshop?.Piece(sel.parent) != null ? sel.parent : null);
        if (controls != null)
            foreach (CraftSliderGrip g in controls.GetComponentsInChildren<CraftSliderGrip>(true))
                g.LetGo(); // a setting the hand moved is sent before its slider goes
        mode?.Leave();
        mode = m;
        if (controls != null)
            for (int i = controls.childCount - 1; i >= 0; i--)
                Destroy(controls.GetChild(i).gameObject);
        if (mode != null && controls != null)
        {
            mode.Build(controls);
            CraftStyle.WarmAll(controls); // what an area built with the general theme's own helpers takes the workshop's ink
        }
        if (controls != null)
        {
            if (controlsScroll != null) controlsScroll.StopMovement();
            controls.anchoredPosition = Vector2.zero; // an area opens at the top of its controls
        }
        Practise();
        if (hint != null) hint.text = mode != null ? mode.Hint : "";
        tabSignature = null;
        drawTimer = 1f; // the new area is drawn at once
    }

    private void OnPointer(CraftPointer phase, Vector2 p, bool rightButton, float scroll) => mode?.Pointer(phase, p, rightButton, scroll);

    private void Draw()
    {
        if (view == null || view.Pixels == null)
            return;
        CraftPixels c = view.Pixels;
        c.Clear(new Color(0.05f, 0.05f, 0.07f, 1f));
        if (mode != null && station?.Workshop != null)
            mode.Draw(c); // the area owns the whole surface (the arm is shown in the hint row)
        view.Present();
    }

    /// <summary>Where the pointer is on the work surface (pixels; (-1, -1) when it is not on it).</summary>
    public Vector2 Hover => view != null ? view.Hover : new Vector2(-1, -1);
    /// <summary>Is a gesture under way on the work surface (the left button held since it pressed there)?</summary>
    public bool PointerHeld => view != null && view.Held;
    /// <summary>
    /// The time of the pointer sample being handled (read it in <see cref="CraftMode.Pointer"/>): a fast stroke's
    /// filled-in samples each have their own, between the frames - speeds are measured with it, not with the frame's time.
    /// </summary>
    public float PointerTime => view != null ? view.SampleTime : Time.unscaledTime;

    // ------------------------------------------------------------------ actions
    /// <summary>
    /// Sends a request. Returns false when it was refused at once (offline or host refusal, or a check on this machine such
    /// as an item missing from the Item Database); true when it was done (offline, host) or sent (network client).
    /// <paramref name="answered"/> (ok, reason) is called exactly once with the real outcome: before Send returns offline
    /// and on the host; on a network client when the station's answer has come AND the copy of the workshop shows every
    /// operation the request made, so reading the workshop inside the callback shows the result (no answer within
    /// <see cref="CraftAnswerWaits.Timeout"/> seconds, or the window closing first: (false, "No answer from the
    /// station.") - the outcome is then unknown, not refused: the station may have done it, so work kept for a retry is
    /// kept only on a real refusal and dropped on this). Inside the callback <see cref="AnswerEvents"/> holds the events
    /// the request's own operations raised. A refusal's reason - or the note on work granted only in part - is shown in
    /// the message row (and dimmed in "What happened") by Send itself. A setting the hand turns
    /// (<see cref="CraftRequest.IsSetting"/>) is answered (true) at once: only its latest value goes, with the other
    /// settings turned, at most ten times a second (<see cref="CraftSettingQueue"/>) - also where the rules run, so a
    /// slider dragged never uses up the pace of requests the guard keeps for the work - and a refusal of it shows then.
    /// </summary>
    public bool Send(CraftRequest r, Action<bool, string> answered = null)
    {
        if (station == null || player == null)
        {
            answered?.Invoke(false, "");
            return false;
        }
        if (!station.RulesHere && station.Net != null)
            return SendToServer(r, answered);
        if (station.RulesHere && CraftRequest.IsSetting(r.kind))
        {
            settings.Put(r); // goes with the next settings (Update), no full refresh for it
            Answer(answered, true, "", null);
            return true;
        }
        // Offline and on the host: done here and now, the events it raised caught for its answer.
        List<CraftEvent> outer = capture, mine = new List<CraftEvent>();
        capture = mine;
        bool ok;
        string reason;
        try { ok = station.Request(player, r, out reason); }
        finally { capture = outer; }
        if (!string.IsNullOrEmpty(reason))
            Message(reason, true);
        Answer(answered, ok, reason ?? "", mine);
        if (quiet == 0)
            Refresh(true);
        return ok;
    }

    /// <summary>A network client: the request goes to the server with a number, and its answer is waited for.</summary>
    private bool SendToServer(CraftRequest r, Action<bool, string> answered)
    {
        bool setting = CraftRequest.IsSetting(r.kind);
        // every other request is numbered, so that its refusal's reason comes back even when nobody waits for the outcome
        r.seq = setting ? 0 : waits.Expect(answered == null ? null : (ok, why) => Answer(answered, ok, why, answerEvents), Time.unscaledTimeAsDouble);
        if (!station.Request(player, r, out string reason))
        {
            waits.Forget(r.seq);
            if (!string.IsNullOrEmpty(reason)) Message(reason, true);
            Answer(answered, false, reason ?? "", null);
            return false;
        }
        if (!string.IsNullOrEmpty(reason)) Message(reason, true); // cut short before it went (a stroke too long to carry)
        if (setting) Answer(answered, true, "", null); // only its latest value matters: nothing comes back for it
        if (quiet == 0)
            Refresh(true);
        return true;
    }

    /// <summary>
    /// Where the rules run: the settings the hand turned since they last went (only the latest value of each) go to the
    /// station - at most ten times a second, or at once with <paramref name="all"/> (the hands leave the work, the areas
    /// are about to read them back). A refusal says why.
    /// </summary>
    private void SendSettings(bool all)
    {
        if (station == null || player == null || settings.Count == 0 || !settings.Take(Time.unscaledTimeAsDouble, settingsDue, all))
            return;
        foreach (CraftRequest r in settingsDue)
            if (!station.Request(player, r, out string reason) && !string.IsNullOrEmpty(reason))
                Message(reason, true);
        settingsDue.Clear();
    }

    /// <summary>A network client: the station answered one of the requests sent from here (its copy shows what it did).</summary>
    private void OnAnswered(int seq, bool ok, string reason)
    {
        if (station == null || !waits.Waiting(seq))
            return; // not ours, or given up on
        if (!string.IsNullOrEmpty(reason))
            Message(reason, true);
        IReadOnlyList<CraftEvent> outer = answerEvents;
        answerEvents = station.AnswerEvents;
        try { waits.Answer(seq, ok, reason); }
        finally { answerEvents = outer; }
        refreshTimer = 1f; // the window shows it next frame (a burst of answers refreshes it once)
    }

    /// <summary>Runs an answer's callback with the events its request raised (an area's mistake there does not break the window).</summary>
    private void Answer(Action<bool, string> answered, bool ok, string reason, IReadOnlyList<CraftEvent> events)
    {
        if (answered == null)
            return;
        IReadOnlyList<CraftEvent> outer = answerEvents;
        answerEvents = events ?? NoEvents;
        try { answered(ok, reason); }
        catch (Exception e) { Debug.LogException(e); }
        finally { answerEvents = outer; }
    }

    /// <summary>
    /// Inside the <c>answered</c> callback of <see cref="Send"/>: the events the request's own operations raised (a blow's
    /// ring, a solder's flash) - on a network client the ones its copy of the workshop raised as it followed them.
    /// Empty anywhere else.
    /// </summary>
    public IReadOnlyList<CraftEvent> AnswerEvents => answerEvents;

    /// <summary>Runs <paramref name="send"/> without the full window refresh that follows each <see cref="Send"/> (a setting being dragged).</summary>
    public void WithoutRefresh(Action send)
    {
        quiet++;
        try { send?.Invoke(); }
        finally { quiet--; }
    }

    /// <summary>
    /// Irreversible actions ask first: true on the second click on the same <paramref name="key"/> within 2.5 s
    /// (<see cref="CraftConfirm"/>); the first click shows <paramref name="question"/> in the message row.
    /// </summary>
    public bool Confirm(string key, string question)
    {
        if (confirm.Ask(key, Time.unscaledTime))
        {
            if (messageLine != null && messageLine.Current == question) messageLine.Show(""); // answered
            return true;
        }
        Say(question, false, false, CraftConfirm.Window, RuneMessage.Tone.Warn); // it stands as long as the question does
        return false;
    }

    /// <summary>
    /// Take: the area first finishes its work on the piece (what is pending lands on it before it goes into the bag); the
    /// piece is let go only once the station has given it. A piece the station would not give (too hot to carry, inside
    /// a working place - read from the workshop here, a client's copy too) or work of several presses still under way
    /// (<see cref="CraftMode.Busy"/>) leaves the area undisturbed: it says why and nothing is sent.
    /// </summary>
    private void Take()
    {
        string id = selected;
        if (id == null)
            return;
        if (!CraftWorkshop.CanTake(SelectedPiece, out string why))
        {
            Message(why, true);
            return;
        }
        string busy = mode?.Busy;
        if (!string.IsNullOrEmpty(busy))
        {
            Message($"Finish {busy} first.", true);
            return;
        }
        mode?.SelectionChanging(id, null);
        Send(new CraftRequest(CraftRequestKind.TakePiece, id), (ok, reason) =>
        {
            if (selected != id)
                return;
            if (ok) ChangeSelection(null, true);
            else mode?.SelectionChanged(id); // still in hand: the area takes it up again
        });
    }

    /// <summary>
    /// Scrap: throws the piece away at a test station; at any station gives up an item nothing has gone into yet (a design
    /// started by mistake). Asked twice.
    /// </summary>
    private void Scrap()
    {
        string id = selected;
        bool empty = CraftAssembly.IsEmpty(SelectedPiece);
        if (id == null || !Confirm("scrap:" + id, empty ? "Click Scrap again to give up this item: nothing has gone into it yet." : "Click Scrap again to throw this piece away."))
            return;
        Send(new CraftRequest(CraftRequestKind.ScrapPiece, id));
    }

    /// <summary>Clear all (a test station, where the rules run): empties the whole workshop, asked twice.</summary>
    private void ClearAll()
    {
        if (station == null || !station.RulesHere || !Confirm("clear", "Click Clear all again to empty the whole workshop."))
            return;
        ChangeSelection(null);
        station.ClearWorkshop();
        Refresh(true);
    }

    // ------------------------------------------------------------------ by hand, in 3D
    private bool HandsOnActive => handsOn != null && handsOn.Active;

    /// <summary>The window steps aside and the player works <paramref name="what"/> in 3D; it comes back when they put the tool down.</summary>
    public bool EnterHandsOn(CraftHandsOnMode what, CraftHandsOnSetup setup)
    {
        if (station == null || player == null || what == CraftHandsOnMode.None)
            return false;
        SendSettings(true); // the work place is built from the workshop as the hand left it
        handsOn = CraftHandsOn.For(station);
        canvas.gameObject.SetActive(false);
        SetHudFocus(true); // the hotbar, quick slots and ability bar stay hidden while the hands work
        if (handsOn.Begin(what, player, Hands, setup, OnHandsOnEnded, out string reason))
            return true;
        canvas.gameObject.SetActive(true);
        if (!string.IsNullOrEmpty(reason)) Message(reason, true);
        Refresh(true);
        return false;
    }

    private void OnHandsOnEnded(bool backToWindow)
    {
        if (station == null)
            return;
        if (backToWindow)
        {
            canvas.gameObject.SetActive(true);
            window.Play(); // back from the work place, the window settles into place again
            if (handsOn != null) mode?.TakeBackHandsOn(handsOn.Setup); // what the hands chose there comes back to the window's controls
            Refresh(true);
        }
        else
        {
            if (handsOn != null) mode?.TakeBackHandsOn(handsOn.Setup); // kept for when the window is opened here again
            Hide();
        }
    }

    /// <summary>The hands as practised as the player is in the craft of the area in front of them.</summary>
    private void Practise()
    {
        if (mode == null || station == null)
            return;
        Hands.skill = CraftMastery.Of(Known, mode.Discipline, station.Rules?.Settings?.mastery);
    }

    /// <summary>
    /// What the player learnt (a new rank, an insight): under the work surface and in the log - from their journal, or on a
    /// network client from the server's (through the station).
    /// </summary>
    private void OnLearnt(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;
        Say(text, false, true, 0f, RuneMessage.Tone.Good); // a step forward: a check mark
    }

    /// <summary>"Tailoring: Journeyman tailor, 46% to expert": the craft and its title in honey, the way to the next rank muted.</summary>
    private string PracticeText()
    {
        if (mode == null || station == null)
            return "";
        CraftMasterySettings s = station.Rules?.Settings?.mastery;
        CraftDiscipline d = mode.Discipline;
        double m = CraftMastery.Of(Known, d, s);
        CraftRank r = CraftMastery.RankOf(m, s);
        string next = r < CraftRank.Master ? $", {CraftMastery.RankProgress(m, s) * 100:0}% to {CraftMastery.RankName(r + 1).ToLowerInvariant()}" : "";
        return Ink.Accent($"{CraftMastery.Name(d)}: {CraftMastery.Title(d, m, s)}") + (next.Length > 0 ? Ink.Muted(next) : "");
    }

    /// <summary>
    /// A message for the player: at once in the two lines under the work surface, kept long enough to read it
    /// (<see cref="CraftWindowRules.MessageSeconds"/>) unless a newer one replaces it, and in "What happened".
    /// </summary>
    public void Message(string text) => Say(text, false, true);

    /// <summary>A message; a refusal (<paramref name="refused"/>) is dimmed in "What happened".</summary>
    public void Message(string text, bool refused) => Say(text, refused, true);

    /// <summary>
    /// Shows <paramref name="text"/> under the work surface for <paramref name="seconds"/> (0: long enough to read it), with
    /// the icon of its <paramref name="tone"/> (a refusal's is a warning's); <paramref name="keep"/> also puts it in "What
    /// happened".
    /// </summary>
    private void Say(string text, bool refused, bool keep, float seconds = 0f, RuneMessage.Tone tone = RuneMessage.Tone.Info)
    {
        if (messageLine == null)
            return;
        messageLine.Show(text ?? "", refused ? RuneMessage.Tone.Warn : tone);
        messageUntil = Time.unscaledTime + (seconds > 0f ? seconds : CraftWindowRules.MessageSeconds(text));
        if (keep && !string.IsNullOrEmpty(text))
            Log(refused ? Ink.Faint(text) : text);
    }

    /// <summary>What the hands were told at a 3D work place: into "What happened" (a refusal dimmed), as the window's own messages go.</summary>
    private void OnLogged(string text, bool refused)
    {
        if (!string.IsNullOrEmpty(text))
            Log(refused ? Ink.Faint(text) : text);
    }

    /// <summary>A line in "What happened" (the same line twice in a row is kept once).</summary>
    private void Log(string text)
    {
        if (log.Count > 0 && log[log.Count - 1] == text)
            return;
        log.Add(text);
        if (log.Count > 40) log.RemoveAt(0);
    }

    /// <summary>A message that must reach the player even as the window closes: also in the inventory's message line.</summary>
    private void Tell(string text)
    {
        Message(text);
        if (player != null) InventoryManager.For(player)?.ShowMessage(text, InventoryFeedback.Kind.Info);
    }

    /// <summary>Picks a piece to work (the piece list).</summary>
    public void Select(string id)
    {
        ChangeSelection(id);
        Refresh(true);
    }

    /// <summary>
    /// Every change of the selected piece comes through here (picked, taken, the bench cleared, the window closed or
    /// turned to another station): the open area is told before, while the old piece is still selected - it finishes the
    /// hand work done on it and drops its gestures - and after, to take up the new one. <paramref name="told"/>: the area
    /// was already told it is changing (a Take).
    /// </summary>
    private void ChangeSelection(string id, bool told = false)
    {
        if (id == selected || changingSelection)
            return;
        changingSelection = true;
        try
        {
            if (!told) mode?.SelectionChanging(selected, id);
            selected = id;
            mode?.SelectionChanged(id);
        }
        finally
        {
            changingSelection = false;
        }
    }

    /// <summary>
    /// The selected piece is no longer on the station (melted, cut up, the workshop replaced): nothing is selected any
    /// more FIRST, then the area drops what belonged to it - a flush with nothing selected sends nothing.
    /// </summary>
    private void SelectionVanished()
    {
        if (changingSelection)
            return;
        changingSelection = true;
        try
        {
            string old = selected;
            selected = null;
            mode?.SelectionChanging(old, null);
            mode?.SelectionChanged(null);
        }
        finally
        {
            changingSelection = false;
        }
    }

    private void OnEvent(CraftEvent e)
    {
        capture?.Add(e); // raised by the request being run here: its answer's
        string text = e.Text;
        if (e.Kind == CraftEventKind.Struck)
            text = CraftLook.StrikeSound(e.Id);
        if (string.IsNullOrEmpty(text) || e.Kind == CraftEventKind.Refused)
            return; // a refusal comes as the request's answer (a message)
        // The workshop's bookkeeping is no news: a piece made carries where it came from (its description, not a
        // sentence), and the fuel shovelled shows on the fire - the areas word both in their answers.
        if (e.Kind == CraftEventKind.PieceCreated || e.Kind == CraftEventKind.PieceAdded || e.Kind == CraftEventKind.PieceRemoved
            || e.Kind == CraftEventKind.PieceMoved || e.Kind == CraftEventKind.FuelAdded)
            return;
        Log(text);
    }

    // ------------------------------------------------------------------ refreshing
    private void Refresh(bool force)
    {
        if (station == null || player == null)
            return;
        CraftWorkshop ws = station.Workshop;
        CraftRules rules = station.Rules;
        CraftJournalData known = Known ?? new CraftJournalData();
        title.text = station.DisplayName;
        subtitle.text = station.IsTestStation ? Ink.Accent("Test station") + " · every tool and instrument, free materials, the numbers shown"
            : InstrumentsText(station.Instruments);
        // The practice in the open area's craft, on its plaque in the title bar.
        bool practising = mode != null;
        if (practice.gameObject.activeSelf != practising) practice.gameObject.SetActive(practising);
        if (practising) practiceText.text = PracticeText();
        Practise();
        if (ws == null)
            return;
        if (selected != null && ws.Piece(selected) == null)
            SelectionVanished();

        RefreshTabs();
        RefreshMaterials();
        RefreshPieces();

        // The selected piece, and what the assay kit has told of it (one element a line, under what it looks like).
        CraftPiece p = SelectedPiece;
        bool kit = station.HasInstrument(CraftInstruments.Assay);
        bool canAssay = p != null && kit && (p.kind == CraftPieceKind.Metal || p.kind == CraftPieceKind.Ore || p.kind == CraftPieceKind.Fasteners);
        bool assayed = canAssay && (station.IsTestStation || Assayed(rules, p, known));
        var sb = new StringBuilder();
        if (p != null)
        {
            sb.Append($"<b>{CraftLook.Name(rules, p, known)}</b>  {Ink.Muted("(" + LocationText(p) + ")")}\n");
            foreach (string line in CraftLook.Describe(rules, p, known, station.Instruments, Dark, station.Reveals, ws))
                sb.Append(line).Append('\n');
            if (assayed)
            {
                sb.Append(Ink.Muted("The assay:")).Append('\n');
                foreach (string line in station.AssayLines(selected, known))
                    sb.Append(line).Append('\n');
            }
            if (p.kind == CraftPieceKind.Assembly)
                sb.Append(AssemblyText(ws, p, known));
        }
        else
            sb.Append(Ink.Muted("Pick a piece on the station to look at it and work it. Put materials from your inventory on the station first."));
        lookText.text = sb.ToString();
        // What comes next: the row stays in its place (the column never jumps); with no step it says so, dimmed, and has no Go.
        guide = CraftGuide.Next(station, p, known);
        if (guide.HasValue)
        {
            CraftGuide.Step g = guide.Value;
            CraftMode target = ModeKeyed(g.area);
            bool here = GuideHere(g);
            string where = target == null ? "" : $" <color={Ink.mutedHex}>({target.Title}{(g.place.Length > 0 ? " → " + target.PlaceTitle(g.place) : "")}{(here ? "" : ": not at this station")})</color>";
            guideText.text = $"Next: {g.text}{where}";
            guideButton.gameObject.SetActive(here);
        }
        else
        {
            guideText.text = Ink.Muted(p != null ? "Next: nothing in particular." : "Next: pick a piece to see what comes next for it.");
            guideButton.gameObject.SetActive(false);
        }
        // The assay kit's row, only where there is one (for the whole visit): its button for a metal, an ore or fasteners.
        if (assayRow.gameObject.activeSelf != kit) assayRow.gameObject.SetActive(kit);
        assayButton.gameObject.SetActive(canAssay);
        assayText.text = !kit ? "" : !canAssay ? "Pick a metal, an ore or fasteners to assay it."
            : assayed ? "Assayed: what it is made of is under what it looks like." : "What it is made of, element by element.";
        // Take stays clickable for a piece inside a working place: the station says why it must come out first.
        takeButton.interactable = p != null && p.location != CraftLocation.Assembled && p.location != CraftLocation.Melt;
        turnButton.interactable = p != null && p.kind == CraftPieceKind.Metal && p.location != CraftLocation.Assembled;
        // A test station throws anything away; elsewhere only an item nothing has gone into yet is given up.
        scrapButton.gameObject.SetActive(station.IsTestStation || CraftAssembly.IsEmpty(p));
        scrapButton.interactable = p != null && p.location != CraftLocation.Assembled;
        testRow.gameObject.SetActive(station.IsTestStation);
        clearButton.gameObject.SetActive(station.RulesHere); // a network client's copy cannot be cleared

        // The workshop.
        statusText.text = StatusText(ws, rules, known);
        var lb = new StringBuilder();
        for (int i = log.Count - 1; i >= 0 && i >= log.Count - 14; i--)
            lb.Append(log[i]).Append('\n');
        logText.text = lb.ToString();
        mode?.Refresh();
        mode?.RefreshPractice();

        bool wasOpen = journalPanel.gameObject.activeSelf;
        if (wasOpen != journalOpen) journalPanel.gameObject.SetActive(journalOpen);
        UITheme.SetSelected(journalButton, journalOpen);
        if (journalOpen)
        {
            journalPanel.SetAsLastSibling();
            if (!wasOpen) journalFade.Play(); // the book fades in over the work
            for (int i = 0; i < journalTabs.Count; i++) UITheme.SetSelected(journalTabs[i], i == journalTab);
            journalText.text = JournalText(rules, known, journalTab, CraftStyle.PageInk);
            if (!wasOpen || journalShown != journalTab)
            {
                journalShown = journalTab;
                journalPages.anchoredPosition = Vector2.zero; // a section opens at its top
            }
        }
    }

    private static bool Assayed(CraftRules rules, CraftPiece p, CraftJournalData known)
    {
        if (p.kind == CraftPieceKind.Ore) return CraftJournal.KnowsOre(known, p.ore.ore);
        CraftClassNote n = CraftJournal.ClassNote(known, p.Profile(rules).Class?.id);
        return n != null && n.assayed;
    }

    /// <summary>The work area with this stable key - the type name of its <see cref="CraftMode"/> (the guide names them so) - or null.</summary>
    private CraftMode ModeKeyed(string key)
    {
        if (string.IsNullOrEmpty(key))
            return null;
        foreach (CraftMode m in modes)
            if (m.GetType().Name == key) return m;
        return null;
    }

    /// <summary>Can the guide's step be gone to here: its area is at this station, and so is its place (when it names one)?</summary>
    private bool GuideHere(CraftGuide.Step g)
    {
        CraftMode m = ModeKeyed(g.area);
        return m != null && station != null && m.Available(station) && (g.place.Length == 0 || m.HasPlace(g.place));
    }

    /// <summary>Go: to the work area and place the guide names (and the part it names, a blade in its hilt).</summary>
    private void GoToGuide()
    {
        if (!guide.HasValue || !GuideHere(guide.Value))
            return;
        CraftGuide.Step g = guide.Value;
        CraftMode m = ModeKeyed(g.area);
        SetMode(m);
        craftShown = -1;
        if (g.place.Length > 0) m.GoTo(g.place);
        CraftPiece part = !string.IsNullOrEmpty(g.piece) ? station.Workshop?.Piece(g.piece) : null;
        if (part != null && (part.location != CraftLocation.Assembled || m.AcceptsFitted(part)))
            ChangeSelection(part.id);
        Refresh(true);
    }

    /// <summary>The craft a work area is grouped under on the tabs (the assembly bench is its own).</summary>
    private static int CraftOf(CraftMode m) => m is CraftAssemblyMode ? 99 : m is CraftGrindMode ? (int)CraftDiscipline.Smithing : (int)m.Discipline;

    private void RefreshTabs()
    {
        var sb = new StringBuilder();
        foreach (CraftMode m in modes) sb.Append(m.Available(station) ? '1' : '0');
        sb.Append(mode != null ? modes.IndexOf(mode) : -1).Append(':').Append(craftShown);
        string sig = sb.ToString();
        if (sig == tabSignature)
            return;
        tabSignature = sig;
        for (int i = tabRow.childCount - 1; i >= 0; i--) Destroy(tabRow.GetChild(i).gameObject);
        for (int i = craftRow.childCount - 1; i >= 0; i--) Destroy(craftRow.GetChild(i).gameObject);
        tabButtons.Clear();
        // Many work areas (a complete workshop): a row of crafts, then the areas of the craft in hand.
        var crafts = new List<int>();
        int available = 0;
        foreach (CraftMode m in modes)
            if (m.Available(station))
            {
                available++;
                if (!crafts.Contains(CraftOf(m))) crafts.Add(CraftOf(m));
            }
        bool grouped = available > 8 && crafts.Count > 1;
        craftRow.gameObject.SetActive(grouped);
        if (grouped)
        {
            if (mode != null && craftShown < 0) craftShown = CraftOf(mode);
            if (!crafts.Contains(craftShown)) craftShown = crafts[0];
            foreach (int c in crafts)
            {
                int captured = c;
                string name = c == 99 ? "Assemble" : CraftMastery.Name((CraftDiscipline)c);
                RuneButton b = CraftStyle.Button(craftRow, name, () =>
                {
                    craftShown = captured;
                    // the first area of that craft
                    foreach (CraftMode m in modes)
                        if (m.Available(station) && CraftOf(m) == captured) { SetMode(m); break; }
                    tabSignature = null;
                    Refresh(true);
                }, UITheme.ButtonStyle.Tab, 0f, 28f, 13f, null, 14); // the crafts are pills, the areas under them tabs
                b.label.fontSizeMin = 9f;
                UITheme.SetSelected(b, c == craftShown);
            }
        }
        CraftMode first = null;
        foreach (CraftMode m in modes)
        {
            if (!m.Available(station)) continue;
            if (grouped && CraftOf(m) != craftShown) continue;
            first ??= m;
            CraftMode captured = m;
            RuneButton b = CraftStyle.Button(tabRow, m.Title, () => { SetMode(captured); Refresh(true); }, UITheme.ButtonStyle.Tab, 0f, 32f, 14f);
            b.label.fontSizeMin = 9f;
            UITheme.SetSelected(b, m == mode);
            tabButtons.Add(b);
        }
        if ((mode == null || !mode.Available(station)) && first != null)
        {
            SetMode(first);
            RefreshTabs();
        }
    }

    /// <summary>
    /// The materials the station takes, each a row kept and updated in place (its count, Put, and All - up to twenty at
    /// once, "+20" when there are more); the rows are rebuilt only when the items listed change.
    /// </summary>
    private void RefreshMaterials()
    {
        InventoryManager inv = InventoryManager.For(player);
        var items = new List<ItemSO>();
        foreach (ItemSO s in station.FreeSupplies())
            if (station.Accepts(s)) items.Add(s);
        var counts = new Dictionary<ItemSO, int>();
        if (inv != null)
            foreach (InventoryItem it in inv.GetBagItems())
            {
                ItemSO so = it.itemScriptableObject;
                if (so == null || !station.Accepts(so)) continue;
                if (!items.Contains(so)) items.Add(so);
                counts[so] = inv.GetItemCount(so);
            }
        bool same = listsBuilt && items.Count == materialItems.Count;
        for (int i = 0; same && i < items.Count; i++) same = items[i] == materialItems[i];
        if (!same)
            BuildMaterialRows(items);
        foreach (MaterialRow row in materialRows)
        {
            bool free = station.IsFreeSupply(row.item);
            int have = counts.TryGetValue(row.item, out int c) ? c : 0;
            string count = free ? "free" : have > 0 ? $"×{have}" : "";
            string text = $"{row.item.Name} {Ink.Muted(count)}";
            if (row.label.text != text) row.label.text = text;
            bool many = !free && have > 1;
            if (row.all.gameObject.activeSelf != many) row.all.gameObject.SetActive(many);
            string all = have > PutAtOnce ? $"+{PutAtOnce}" : "All";
            if (row.allLabel != null && row.allLabel.text != all) row.allLabel.text = all;
        }
    }

    private void BuildMaterialRows(List<ItemSO> items)
    {
        materialItems.Clear();
        materialItems.AddRange(items);
        materialRows.Clear();
        for (int i = materialList.childCount - 1; i >= 0; i--) Destroy(materialList.GetChild(i).gameObject);
        if (items.Count == 0)
        {
            RuneUI.Empty(materialList, RuneIcon.Bag, "Nothing in your inventory is worked here.");
            return;
        }
        foreach (ItemSO item in items)
        {
            // A small tile: the item's picture in a sunken well, its name and count, Put and All.
            RectTransform row = RuneUI.Tile(materialList, 46f, false, 6f);
            row.name = item.Name;
            row.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(6, 8, 5, 5);
            Image well = RuneUI.Rounded("Icon", row, RuneUI.Sunken, 8);
            InventoryUIFactory.Size(well, 36f, 36f, 0f);
            if (item.Icon != null)
            {
                Image picture = RuneUI.Img("Picture", well.transform, item.Icon, Color.white);
                picture.preserveAspect = true;
                InventoryUIFactory.Stretch(picture.rectTransform, 3f, 3f);
            }
            TextMeshProUGUI label = RuneUI.Label(row, item.Name, 14f, RuneUI.Text);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.enableAutoSizing = true;
            label.fontSizeMin = 11f;
            label.fontSizeMax = 14f;
            InventoryUIFactory.Size(label, -1f, 34f, 1f);
            ItemSO captured = item;
            RuneUI.CompactButton(row, "Put", () => Send(new CraftRequest(CraftRequestKind.PutItem) { item = captured, count = 1 }), RuneButtonKind.Secondary, 54f, 30f, 14f);
            // all of them at once, up to twenty (each still a piece of its own): the count is read when it is clicked
            RuneButton putAll = RuneUI.CompactButton(row, "All", () => PutAll(captured), RuneButtonKind.Soft, 48f, 30f, 13f);
            putAll.gameObject.SetActive(false);
            materialRows.Add(new MaterialRow { item = item, label = label, all = putAll, allLabel = putAll.label });
        }
    }

    /// <summary>Puts all of an item on the station - up to twenty at once.</summary>
    private void PutAll(ItemSO item)
    {
        InventoryManager inv = player != null ? InventoryManager.For(player) : null;
        int have = inv != null ? inv.GetItemCount(item) : 0;
        if (have > 0)
            Send(new CraftRequest(CraftRequestKind.PutItem) { item = item, count = Mathf.Min(have, PutAtOnce) });
    }

    /// <summary>
    /// The pieces on the station, each a row kept and updated in place (its name, heat, place, whether it is picked), an
    /// assembly's fitted parts indented under it - pickable while the open area works fitted parts. The rows are rebuilt
    /// only when the pieces listed (or their order) change, so a row is never pulled away under a click.
    /// </summary>
    private void RefreshPieces()
    {
        station.Workshop.ListPieces(listed);
        CraftJournalData known = Known;
        bool same = listsBuilt && listed.Count == pieceRows.Count;
        for (int i = 0; same && i < listed.Count; i++) same = pieceRows[i].id == listed[i].piece.id && pieceRows[i].depth == listed[i].depth;
        if (!same)
            BuildPieceRows();
        listsBuilt = true;
        for (int i = 0; i < listed.Count; i++)
        {
            (CraftPiece p, int depth) = listed[i];
            PieceRow row = pieceRows[i];
            Color glow = CraftMetallurgy.HeatColor(p.MaxTemperature, Dark);
            string swatch = glow.a > 0.05f ? $"<color=#{ColorUtility.ToHtmlStringRGB(glow)}>●</color> " : "";
            string text = $"{swatch}{CraftLook.Name(station.Rules, p, known)}  {Ink.Muted(LocationText(p))}";
            if (row.text != text)
            {
                row.text = text;
                if (row.label != null) row.label.text = text;
            }
            bool can = depth == 0 || mode != null && mode.AcceptsFitted(p);
            if (row.can != can)
            {
                row.can = can;
                row.button.interactable = can;
            }
            bool on = p.id == selected;
            if (row.on != on)
            {
                row.on = on;
                UITheme.SetSelected(row.button, on);
            }
        }
    }

    private void BuildPieceRows()
    {
        pieceRows.Clear();
        for (int i = pieceList.childCount - 1; i >= 0; i--) Destroy(pieceList.GetChild(i).gameObject);
        if (listed.Count == 0)
        {
            RuneUI.Empty(pieceList, RuneIcon.Anvil, "Nothing on the station yet.", false, "Put materials from your inventory on it to start.");
            return;
        }
        foreach ((CraftPiece p, int depth) in listed)
        {
            string id = p.id;
            // A row that lights up under the pointer and stays lit while its piece is picked; a fitted part sits under its
            // assembly, indented, smaller and marked with a dot.
            RuneButton b = RuneUI.Row(pieceList, depth > 0 ? 32f : 40f, () => Select(id), false, 6f);
            b.name = id;
            b.face.GetComponent<HorizontalLayoutGroup>().padding = new RectOffset(12 + 20 * depth, 10, 3, 3);
            if (depth > 0) RuneUI.Icon(b.face, RuneIcon.Dot, RuneUI.A(RuneUI.Line, 0.45f), 8f);
            float size = depth > 0 ? 13f : 14.5f;
            TextMeshProUGUI t = RuneUI.Label(b.face, "", size, RuneUI.Text);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            t.enableAutoSizing = true;
            t.fontSizeMin = 10f;
            t.fontSizeMax = size;
            InventoryUIFactory.Size(t, -1f, depth > 0 ? 24f : 30f, 1f);
            CraftStyle.WarmTags(t);
            b.label = t; // coloured with the row: cream, faint while it cannot be picked
            b.Refresh();
            pieceRows.Add(new PieceRow { id = id, depth = depth, button = b, label = t });
        }
    }

    public static string LocationText(CraftPiece p)
    {
        switch (p.location)
        {
            case CraftLocation.Fire: return "in the fire";
            case CraftLocation.Furnace: return "in the furnace";
            case CraftLocation.Melt: return "in the crucible";
            case CraftLocation.Quench: return "in the tank";
            case CraftLocation.Oven: return "in the oven";
            case CraftLocation.Ashes: return "in the ashes";
            case CraftLocation.Vat: return $"in vat {p.vat + 1}";
            case CraftLocation.Frame: return "in the frame";
            case CraftLocation.Rack: return "drying";
            case CraftLocation.Assembled: return "fitted";
            case CraftLocation.Steam: return "in the steam box";
            case CraftLocation.Stack: return "seasoning in the stack";
            default: return p.kind == CraftPieceKind.Assembly ? (p.assembly.finished ? "finished" : "on the bench") : "on the bench";
        }
    }

    /// <summary>Every instrument the station has, each named as the station names it (<see cref="CraftStation.InstrumentName"/>).</summary>
    private static string InstrumentsText(CraftInstruments i)
    {
        var parts = new List<string>();
        foreach (CraftInstruments one in System.Enum.GetValues(typeof(CraftInstruments)))
        {
            int bits = (int)one;
            if (bits == 0 || (bits & (bits - 1)) != 0) continue; // none, and the kits of several (All, GemKit)
            if ((i & one) != 0) parts.Add(CraftStation.InstrumentName(one));
        }
        return parts.Count > 0 ? "Instruments: " + string.Join(", ", parts) : "No instruments: only your eyes, ears and hands.";
    }

    private string StatusText(CraftWorkshop ws, CraftRules rules, CraftJournalData known)
    {
        bool thermo = station.HasInstrument(CraftInstruments.Thermometer);
        var sb = new StringBuilder();
        if (station.Has(CraftTools.Forge)) sb.Append(CraftLook.Fire(ws.Forge, thermo, false)).Append('\n');
        if (station.Has(CraftTools.Furnace)) sb.Append(CraftLook.Furnace(rules, ws.Furnace, thermo, CraftSmelting.FinesInCharge(ws))).Append('\n');
        if (station.Has(CraftTools.Crucible)) sb.Append(CraftLook.Crucible(rules, ws.Crucible, known, thermo, ws)).Append('\n');
        if (station.Has(CraftTools.QuenchTank)) sb.Append(CraftLook.Quench(rules, ws.Quench, thermo)).Append('\n');
        if (station.Has(CraftTools.Oven)) sb.Append(ws.Oven.setpoint > ws.Ambient ? $"The oven is lit{(thermo ? $" ({CraftText.Celsius(ws.Oven.temperature)})" : "")}.\n" : "The oven is cold.\n");
        if (station.Has(CraftTools.Vats))
            for (int i = 0; i < ws.Vats.Count; i++)
                sb.Append($"Vat {i + 1}: {CraftLook.Vat(rules, ws.Vats[i], thermo, station.Reveals)}\n");
        if (station.Reveals)
            sb.Append($"<color={Ink.mutedHex}>Forge {ws.Forge.temperature:0} °C (fuel {ws.Forge.fuel:0.0}, air {ws.Forge.air:0.00}, level {ws.Forge.level:0.00}); " +
                      $"furnace {ws.Furnace.fire.temperature:0} °C, slag {ws.Furnace.slag:0} g, bloom {ws.Furnace.BloomMass:0} g, pool {ws.Furnace.PoolMass:0} g; " +
                      $"crucible {ws.Crucible.temperature:0} °C, {ws.Crucible.Mass:0} g; tank {ws.Quench.temperature:0} °C; time {CraftText.Clock(ws.Elapsed)}</color>");
        return sb.ToString();
    }

    private string AssemblyText(CraftWorkshop ws, CraftPiece asm, CraftJournalData known)
    {
        CraftRules rules = station.Rules;
        CraftDesign d = rules.Design(asm.assembly.design);
        if (d == null)
            return "";
        var sb = new StringBuilder();
        if (!asm.assembly.finished)
        {
            List<string> missing = CraftAssembly.Missing(ws, asm);
            sb.Append(missing.Count > 0 ? Ink.Warn("Still to do:") + " " + string.Join(" ", missing) + "\n" : Ink.Good("Ready to finish.") + "\n");
            return sb.ToString();
        }
        if (!station.IsInspected(asm.id))
        {
            sb.Append(Ink.Muted("Finished. Try it to see what it is worth - or take it, and try it later from your bag at a bench where such things are made.")).Append('\n');
            return sb.ToString();
        }
        CraftItemReport r = CraftEvaluator.Item(rules, ws, asm);
        // named as the player knows its metals and stones; every note on it, worded
        sb.Append($"<color={Ink.accentHex}>{CraftEvaluator.KnownName(rules, r, known)}: {r.Tier} work</color>\n");
        List<string> parts = CraftEvaluator.KnownParts(rules, r, known);
        if (parts.Count > 0) sb.Append($"<color={Ink.mutedHex}>{string.Join("; ", parts)}</color>\n");
        foreach (string line in CraftEvaluator.InspectionLines(r)) sb.Append(line).Append('\n');
        if (d.IsWeaponLike)
            sb.Append($"Damage {r.DamageMin:0.#}-{r.DamageMax:0.#}, crit {r.CritChance * 100:0}% ×{r.CritMultiplier:0.##}, speed ×{r.AttackSpeed:0.00}" +
                      (r.ToolDamage > 0 ? $", tool {r.ToolDamage:0.#}" : "") + $", durability {r.Durability}, {r.Weight:0.##} kg\n");
        else
            sb.Append($"Defence {r.Defense:0.#}, magic defence {r.MagicDefense:0.#}, durability {r.Durability}, {r.Weight:0.##} kg\n");
        if (station.Reveals)
            sb.Append($"<color={Ink.mutedHex}>quality {r.Quality:0.000}: material {r.Material:0.00}, workmanship {r.Workmanship:0.00}, integrity {r.Integrity:0.00}, edge {r.Edge:0.00}, " +
                      $"heat {r.HeatTreatment:0.00}, assembly {r.Assembly:0.00}, protection {r.Protection:0.00}, balance {r.Balance:0} mm</color>\n");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ the journal
    /// <summary>The journal's section <paramref name="tab"/> (<see cref="JournalTabs"/>), in <paramref name="ink"/> (the parchment's).</summary>
    private static string JournalText(CraftRules rules, CraftJournalData d, int tab, RuneInk ink)
    {
        var sb = new StringBuilder();
        switch (tab - 1)
        {
            case -1:
            {
                CraftMasterySettings ms = rules.Settings?.mastery;
                sb.Append(ink.Heading("Your practice, craft by craft")).Append(' ')
                  .Append(ink.Muted("(every finished piece teaches its craft - better work more - and so, slowly, does the work itself)")).Append('\n');
                foreach (CraftDiscipline c in CraftMastery.All)
                {
                    if (c == CraftDiscipline.Alchemy) continue; // the alchemy station keeps its own journal
                    CraftMasteryNote n = CraftMastery.Note(d.mastery, c);
                    double m = CraftMastery.Level(n?.xp ?? 0, ms);
                    CraftRank r = CraftMastery.RankOf(m, ms);
                    sb.Append('\n').Append(ink.Accent(CraftMastery.Name(c))).Append($": {CraftMastery.Title(c, m, ms)} · {m * 100:0}%");
                    if (r < CraftRank.Master) sb.Append(' ').Append(ink.Muted($"({CraftMastery.RankProgress(m, ms) * 100:0}% of the way to {CraftMastery.RankName(r + 1).ToLowerInvariant()})"));
                    if (n != null && n.finished > 0) sb.Append($" · {n.finished} finished");
                    sb.Append('\n');
                    foreach (string line in CraftMastery.Benefits(c, m, ms, rules.Settings?.timing)) sb.Append($"   {line}\n");
                }
                break;
            }
            case 0:
                sb.Append(ink.Heading("Metals you know")).Append('\n');
                foreach (CraftClassNote n in d.classes)
                {
                    CraftMaterialClass c = rules.Class(n.classId);
                    if (c == null) continue;
                    sb.Append(n.identified ? ink.Accent(c.Name) : ink.Muted(c.observation));
                    sb.Append($" · worked {n.timesWorked}×{(n.assayed ? " · assayed" : "")}\n");
                    if (n.identified && !string.IsNullOrEmpty(c.description)) sb.Append($"   {c.description}\n");
                }
                if (d.elements.Count > 0)
                {
                    sb.Append('\n').Append(ink.Heading("Elements found by assay")).Append('\n');
                    foreach (string e in d.elements) sb.Append($"{rules.ElementName(e)}: {rules.Element(e)?.description}\n");
                }
                break;
            case 1:
                sb.Append(ink.Heading("Ores")).Append('\n');
                foreach (CraftOreNote n in d.ores)
                {
                    CraftOreDefinition o = rules.Ore(n.oreId);
                    if (o == null) continue;
                    sb.Append(n.identified ? $"{ink.Accent(o.Name)} - {o.description}\n" : ink.Muted(o.observation) + "\n");
                    sb.Append($"   handled {n.timesHandled}×, smelted {n.timesSmelted}×\n");
                    foreach (string dep in n.deposits) sb.Append($"   {dep}\n");
                }
                break;
            case 2:
                sb.Append(ink.Heading("Heat colours")).Append(' ').Append(ink.Muted("(learnt by reading a pyrometer while they show)")).Append('\n');
                foreach (CraftHeatNote n in d.heats)
                    sb.Append(n.readings >= rules.Settings.readingsToLearnHeat ? $"{n.color}: about {n.min:0}-{n.max:0} °C\n" : $"{n.color}: read {n.readings}×\n");
                break;
            case 3:
                sb.Append(ink.Heading("Quenches")).Append('\n');
                foreach (CraftQuenchNote n in d.quenches)
                {
                    CraftMaterialClass c = rules.Class(n.classId);
                    string metal = c != null && CraftJournal.KnowsClass(d, rules, c) ? c.Name : c?.observation ?? n.classId;
                    sb.Append($"{CraftText.Capital(metal)} in {rules.Quenchant(n.medium)?.Name.ToLowerInvariant() ?? n.medium}: {n.times}× - hardened {n.hardened}, stayed soft {n.soft}, cracked {n.cracked}\n");
                }
                break;
            case 4:
                sb.Append(ink.Heading("What you have made")).Append('\n');
                foreach (CraftDesignNote n in d.designs)
                {
                    sb.Append($"{ink.Accent(n.name)} ×{n.timesMade} · best: {n.bestName} ({n.bestTier})\n");
                    foreach (string step in n.bestProcedure) sb.Append($"   {step}\n");
                }
                break;
            case 5:
                sb.Append(ink.Heading("What you have understood")).Append('\n');
                foreach (string id in d.insights)
                    if (CraftJournal.Insights.TryGetValue(id, out string text)) sb.Append($"• {text}\n");
                if (d.insights.Count == 0) sb.Append(ink.Muted("Nothing yet: mistakes teach the most.")).Append('\n');
                break;
            default:
                sb.Append(ink.Heading("Recent work")).Append('\n');
                for (int i = d.experiments.Count - 1; i >= 0; i--)
                {
                    CraftExperiment e = d.experiments[i];
                    sb.Append($"{ink.Accent(e.name)} ({e.tier}, {e.quality * 100:0}%)\n");
                    foreach (string n in e.notes) sb.Append($"   {n}\n");
                }
                break;
        }
        return sb.ToString();
    }
}
