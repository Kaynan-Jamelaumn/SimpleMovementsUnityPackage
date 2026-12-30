using System.Collections.Generic;
using GameNet;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

/// <summary>
/// Working fields in the world, on this machine (Soil Field > Controls: World or Both, see <see cref="AgriSettings.controls"/>):
/// the player aims at the soil or at a plant and works it with what is in hand, or with the hands - no window.
/// <list type="bullet">
/// <item><b>Use</b> (the inventory's use / attack input: the left mouse button, the right trigger) works the spot with the
/// item in hand: a hoe tills (held: a row, as the aim moves on), a shovel digs (held: deeper) or lifts a plant, seeds are
/// sown (held: a row), a can pours (held: more), a material is spread (held: more portions) or treats a plant, shears
/// prune, a brush pollinates, tweezers pick off pests, stakes stake, an instrument measures. While the item can work the
/// spot the click is taken (<see cref="PointerCapture"/>): it does not also swing or use the item.</item>
/// <item><b>Interact</b> (the Player Interactor's key, on the field's <see cref="SoilFieldHands"/>) works it with the
/// hands: pick the fruit aimed at, cover a seed, pull up a dead plant, harvest a ready one, pick off pests, look, write a
/// reading down. With Both, holding it opens the field window instead.</item>
/// <item><b>Next</b> (R, the d-pad's right: the FarmNext action of the Farm map, rebindable) goes through the other ways
/// the item works (the hoe: till, clear stones; shears: the six cuts) - or the hands' ways when the item has one.</item>
/// <item>What is aimed at is marked on the ground, what is seen there is shown on a card (looked at by itself, as the
/// window does), the answer to every request is said, and the work shows: soil thrown up, water, seeds, a swing of the
/// tool.</item>
/// </list>
/// Every request is the field's own (<see cref="SoilField.Perform"/>): a network client asks the server, which checks it
/// as it checks the window's.
/// </summary>
[DefaultExecutionOrder(-50)]
[AddComponentMenu("")]
public class FieldHands : MonoBehaviour
{
    private static FieldHands instance;

    /// <summary>The hands of this machine's player (made by the first field worked in the world).</summary>
    public static FieldHands Instance => instance;

    /// <summary>Makes the hands (once, in play).</summary>
    public static void Ensure()
    {
        if (instance != null || !Application.isPlaying) return;
        var go = new GameObject("Field Hands");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<FieldHands>();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    private const float RayLength = 16f;
    private const int SeqBase = 0x40000000;
    private const float AnswerTimeout = 5f;
    private const float LookDelay = 0.35f, LookAgain = 4f;
    private const float RepeatGap = 0.3f;

    // ------------------------------------------------------------------ who
    private PlayerInteractor interactor;
    private CombatEntity player;
    private InventoryManager inventory;

    // ------------------------------------------------------------------ what is aimed at
    private SoilField aimField;
    private FieldAim useAim = FieldAim.None, handAim = FieldAim.None;
    private Vector3 useWorld, handWorld, handTop;
    private float plantHeight;
    private HeldThing held = HeldThing.Nothing;
    private float heldFlow = 1f;
    private readonly List<FieldChoice> uses = new List<FieldChoice>();
    private readonly List<FieldChoice> hands = new List<FieldChoice>();
    private int useIndex, handIndex;
    private readonly Dictionary<string, FieldChoice> usePreferred = new Dictionary<string, FieldChoice>();
    private FieldChoice? handPreferred;
    private string handKey = "";
    private bool claimed;

    // ------------------------------------------------------------------ input
    private GlobalInputBinding nextInput;
    private InputAction useAction;
    private bool useFallback;
    private InventoryManager useOf;
    private bool useDown;
    private float useHeld;
    private FieldChoice holdChoice;
    private bool holding;
    // A held piece of work stays on the spot it was started on.
    private FieldAim holdAim;
    private Vector3 holdWorld;
    private SoilField holdField;
    private string holdKey;
    private int repeatCell = -1;
    private Vector2 repeatSpot;
    private float lastSent = -10f;
    private bool pressing;
    private float pressAt;
    private SoilField pressField;
    private FieldChoice pressChoice;
    private bool pressHasChoice;
    private FieldAim pressAim;

    // ------------------------------------------------------------------ requests
    private int seq;
    private bool waiting;
    private int waitingSeq;
    private float waitingSince;
    private SoilField waitingField;
    private FieldChoice waitingChoice;
    private FieldAim waitingAim;
    private Vector3 waitingWorld;
    private bool waitingLoud;
    private readonly HashSet<SoilField> listening = new HashSet<SoilField>();

    // ------------------------------------------------------------------ what was seen
    private string lookKey = "";
    private float lookAt = -1f;
    private string cardTitle = "";
    private readonly List<string> cardLines = new List<string>();
    private string reading = "", lastNote = "";
    private SoilField noteField;
    private float readingAt = -100f;

    // ------------------------------------------------------------------ drawing
    private FieldHandsHud hud;
    private FieldMarkers markers;
    private FieldEffects effects;
    private readonly RaycastHit[] hits = new RaycastHit[16];
    private readonly List<PlantState> near = new List<PlantState>();

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }
        instance = this;
        markers = gameObject.AddComponent<FieldMarkers>();
        effects = gameObject.AddComponent<FieldEffects>();
    }

    private void OnDestroy()
    {
        Release();
        foreach (SoilField f in listening)
            if (f != null) f.Answered -= OnAnswer;
        listening.Clear();
        nextInput?.Dispose();
        nextInput = null;
        if (hud != null) Destroy(hud.gameObject);
        if (instance == this) instance = null;
    }

    private void OnDisable() => Release();

    // ------------------------------------------------------------------ frame
    private void Update()
    {
        if (!FindPlayer() || !CanWork())
        {
            Idle();
            return;
        }
        float now = Time.unscaledTime;
        held = HeldThing.Of(inventory != null ? inventory.SelectedHotbarItem : null);
        heldFlow = FlowOf(inventory != null ? inventory.SelectedHotbarItem : null);
        if (!Aim())
        {
            Idle(true);
            HandlePress(now); // Both: held on the field, Interact still opens the window
            return;
        }
        BuildChoices();
        PlaceHands();
        Claim(uses.Count > 0 && useAim.onField);
        BindInput();
        HandleNext();
        HandleUse(now);
        HandlePress(now);
        Look(now);
        Timeout(now);
        DrawMarkers();
        DrawHud(now);
    }

    /// <summary>This machine's player: the one whose Player Interactor reads the keys here.</summary>
    private bool FindPlayer()
    {
        if (interactor != null && interactor.isActiveAndEnabled && interactor.PlayerObject != null && NetAuthority.IsLocallyControlled(interactor.PlayerObject) && player != null)
            return true;
        interactor = null;
        player = null;
        inventory = null;
        IReadOnlyList<PlayerInteractor> all = PlayerInteractor.All;
        for (int i = 0; i < all.Count; i++)
        {
            PlayerInteractor pi = all[i];
            if (pi == null || !pi.isActiveAndEnabled || pi.PlayerObject == null || !NetAuthority.IsLocallyControlled(pi.PlayerObject)) continue;
            CombatEntity e = CombatEntity.Resolve(pi.PlayerObject);
            if (e == null) continue;
            interactor = pi;
            player = e;
            inventory = pi.Inventory;
            return true;
        }
        return false;
    }

    /// <summary>Alive, the game running, no window open, nothing else holding the player.</summary>
    private bool CanWork()
    {
        if (player == null || !player.IsAlive) return false;
        if (InputBindingStore.GameplayInputPaused || InputBindingStore.GameplayInputBlocked) return false;
        if (inventory != null && (inventory.IsInventoryOpened || inventory.IsExternalPanelOpen)) return false;
        if (interactor.IsBusy) return false;
        return hud == null || !hud.LabelOpen;
    }

    /// <summary>Nothing to work: the click is given back, the marks and hints go (the card stays a moment).</summary>
    private void Idle(bool keepAnswers = false)
    {
        Release();
        aimField = null;
        useAim = handAim = FieldAim.None;
        uses.Clear();
        hands.Clear();
        if (holding && player != null) FieldSwing.End(player);
        useDown = holding = false;
        if (!keepAnswers) pressing = false;
        markers.Hide();
        if (hud != null)
        {
            hud.HideRows();
            if (!keepAnswers || Time.unscaledTime - readingAt > 30f) hud.HideCard();
        }
        if (player != null) Timeout(Time.unscaledTime);
    }

    private void Release()
    {
        if (!claimed) return;
        claimed = false;
        PointerCapture.Release(this);
    }

    private void Claim(bool on)
    {
        if (on == claimed) return;
        if (on && player != null)
        {
            PointerCapture.Claim(this, player);
            claimed = true;
        }
        else Release();
    }

    // ------------------------------------------------------------------ aiming
    /// <summary>
    /// Finds what is aimed at: along the camera ray (the pointer, or the screen centre while the cursor is locked or a
    /// gamepad is used) to the soil of the nearest field worked in the world - past plants for a hoe, a trowel, a dibber
    /// or seeds, else the plant (and its piece) the ray meets first. A gamepad that aims past the soil works the spot in
    /// front of the player.
    /// </summary>
    private bool Aim()
    {
        Vector3 feet = player.transform.position;
        Camera cam = interactor.Camera;
        bool pad = InputDeviceTracker.Current == InputDeviceTracker.Kind.Gamepad;
        bool locked = Cursor.lockState == CursorLockMode.Locked;
        Ray ray = default;
        bool haveRay = false;
        if (cam != null)
        {
            if (!locked && !pad && Mouse.current != null)
            {
                if (!PointerOverUI())
                {
                    ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
                    haveRay = true;
                }
            }
            else
            {
                ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                haveRay = true;
            }
        }
        SoilField best = null;
        float bestT = float.MaxValue;
        Vector2 bestGround = default;
        IReadOnlyList<SoilField> fields = FarmDirector.Fields;
        AgriSettings s = AgricultureDatabase.Instance.Settings;
        for (int i = 0; i < fields.Count; i++)
        {
            SoilField f = fields[i];
            if (!Workable(f, feet, s)) continue;
            f.SyncControls();
            if (!haveRay) continue;
            if (GroundHit(f, ray, Mathf.Min(RayLength, bestT), out float t, out Vector2 local) && t < bestT && f.State.Grid.TryIndex(local, out _))
            {
                best = f;
                bestT = t;
                bestGround = local;
            }
        }
        if (best != null && Occluded(ray, bestT)) best = null;
        if (best == null && (pad || locked))
        {
            // Looking past the soil (a camera over the shoulder): the spot just in front of the player.
            Vector3 fwd = cam != null ? cam.transform.forward : player.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = player.transform.forward;
            Vector3 front = feet + fwd.normalized * 0.9f;
            for (int i = 0; i < fields.Count; i++)
            {
                SoilField f = fields[i];
                if (!Workable(f, feet, s) || f.DistanceFromOutline(feet) > 1f) continue;
                Vector2 local = f.Local(front);
                if (!f.State.Grid.TryIndex(local, out _)) continue;
                best = f;
                bestGround = local;
                haveRay = false;
                break;
            }
        }
        if (best == null) return false;
        aimField = best;
        Listen(best);
        AgriKnowledge k = AgriKnowledge.For(player);
        pollenNow = k != null && k.Pollen.has && FarmClock.Now - k.Pollen.time <= 24.0;
        PlantState plant = null;
        FruitState piece = null;
        if (haveRay) plant = PlantHit(best, ray, bestT, out piece);
        if (plant == null) piece = null;
        handAim = Make(best, bestGround, plant, piece, false);
        handWorld = handAim.plant != null ? best.World(handAim.plant.position) : best.World(bestGround);
        handTop = TopOf(best, handAim);
        // The thing in hand: past plants to the soil for ground work, else as the hands.
        if (FieldWork.AimsAtGround(held)) useAim = Make(best, bestGround, null, null, true);
        else useAim = Make(best, bestGround, plant, null, false);
        useWorld = useAim.plant != null && !useAim.ground ? best.World(useAim.plant.position) : best.World(bestGround);
        return true;
    }

    private static bool Workable(SoilField f, Vector3 feet, AgriSettings s) =>
        f != null && f.isActiveAndEnabled && f.interactable && f.WorkedInWorld && f.Loaded && f.State != null &&
        f.DistanceFromOutline(feet) <= s.workRange + f.extraReach + 4f;

    private bool pollenNow;

    /// <summary>What is aimed at, as the rules of thumb see it.</summary>
    private FieldAim Make(SoilField f, Vector2 ground, PlantState plant, FruitState piece, bool atGround)
    {
        FieldState st = f.State;
        SoilGrid g = st.Grid;
        var a = new FieldAim { onField = true, ground = atGround, spot = ground, cell = -1 };
        if (plant == null)
        {
            // Nothing tall aimed at: the seed or plant standing right at the spot.
            PlantState at = st.Nearest(ground, 0.08f);
            if (at != null && at.data != null && (at.Alive || at.deadHours <= 1e5f)) plant = at;
        }
        a.plant = plant;
        a.piece = piece;
        if (plant != null && !atGround) a.spot = plant.position;
        if (g.TryIndex(a.spot, out int cell) || g.TryIndex(ground, out cell))
        {
            a.cell = cell;
            a.stones = g.Get(cell, SoilChannel.Stones);
            a.hole = g.Holes[cell];
        }
        AgriSettings s = f.Settings;
        float reach = s.workRange + 0.75f;
        if (plant != null && !atGround && plant.data != null) reach += plant.data.Look.width * 0.5f * Mathf.Max(0.2f, plant.size);
        a.inReach = (f.Local(player.transform.position) - a.spot).magnitude <= reach;
        a.pollen = pollenNow;
        a.reading = !string.IsNullOrEmpty(lastNote) && Time.unscaledTime - readingAt < 120f;
        return a;
    }

    /// <summary>Where the prompt goes: above the piece or the plant aimed at, else a little above the soil.</summary>
    private Vector3 TopOf(SoilField f, FieldAim a)
    {
        plantHeight = 0f;
        if (a.plant != null && a.plant.data != null && !a.plant.IsSeed)
        {
            SoilFieldView.Measure(a.plant, a.plant.data, out float h, out float w, out float droop);
            Vector3 basePos = new Vector3(a.plant.position.x, f.GroundHeight(a.plant.position) + f.groundOffset, a.plant.position.y);
            if (a.piece != null && SoilFieldView.PiecePlace(a.plant, a.plant.data, a.piece, basePos, h, w, droop, out _, out float size, out Vector3 center))
                return f.transform.TransformPoint(center + Vector3.up * (size * 0.6f + 0.05f));
            plantHeight = h * droop;
            return f.transform.TransformPoint(basePos + Vector3.up * (plantHeight + 0.08f));
        }
        return f.World(a.spot, 0.2f);
    }

    /// <summary>Where the ray meets the field's soil (field-local point), within <paramref name="maxT"/> metres.</summary>
    private static bool GroundHit(SoilField f, Ray ray, float maxT, out float t, out Vector2 local)
    {
        t = 0f;
        local = default;
        Quaternion inv = Quaternion.Inverse(f.transform.rotation);
        Vector3 o = inv * (ray.origin - f.transform.position);
        Vector3 d = inv * ray.direction;
        Rect b = f.layout.Bounds();
        float t0 = 0f, t1 = maxT;
        if (!Slab(o.x, d.x, b.xMin - 0.05f, b.xMax + 0.05f, ref t0, ref t1)) return false;
        if (!Slab(o.z, d.z, b.yMin - 0.05f, b.yMax + 0.05f, ref t0, ref t1)) return false;
        if (Height(f, o, d, t0) < 0f) return false; // the ray starts under the soil
        const float step = 0.1f;
        float prev = t0;
        for (float tt = t0 + step; ; tt += step)
        {
            bool last = tt >= t1;
            if (last) tt = t1;
            if (Height(f, o, d, tt) <= 0f)
            {
                float lo = prev, hi = tt;
                for (int k = 0; k < 8; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Height(f, o, d, mid) > 0f) lo = mid;
                    else hi = mid;
                }
                t = hi;
                Vector3 p = o + d * t;
                local = new Vector2(p.x, p.z);
                return true;
            }
            prev = tt;
            if (last) return false;
        }
    }

    private static float Height(SoilField f, Vector3 o, Vector3 d, float t)
    {
        Vector3 p = o + d * t;
        return p.y - (f.GroundHeight(new Vector2(p.x, p.z)) + f.groundOffset);
    }

    private static bool Slab(float o, float d, float min, float max, ref float t0, ref float t1)
    {
        if (Mathf.Abs(d) < 1e-6f) return o >= min && o <= max;
        float a = (min - o) / d, b = (max - o) / d;
        if (a > b)
        {
            float x = a;
            a = b;
            b = x;
        }
        t0 = Mathf.Max(t0, a);
        t1 = Mathf.Min(t1, b);
        return t0 <= t1;
    }

    /// <summary>Something solid (a wall, a roof, a rock) between the eye and the soil hides it.</summary>
    private bool Occluded(Ray ray, float t)
    {
        float length = t - 0.3f;
        if (length <= 0f) return false;
        int n = ScenePhysics.RaycastNonAlloc(ray, hits, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        Transform me = interactor.PlayerRoot;
        for (int i = 0; i < n; i++)
        {
            Collider c = hits[i].collider;
            if (c == null || (me != null && c.transform.IsChildOf(me))) continue;
            return true;
        }
        return false;
    }

    /// <summary>The first plant the ray meets before the soil (each a column as tall and wide as it is drawn), and the piece of it aimed at.</summary>
    private PlantState PlantHit(SoilField f, Ray ray, float soilT, out FruitState piece)
    {
        piece = null;
        Quaternion inv = Quaternion.Inverse(f.transform.rotation);
        Vector3 o = inv * (ray.origin - f.transform.position);
        Vector3 d = inv * ray.direction;
        PlantState best = null;
        float bestT = soilT + 0.05f;
        List<PlantState> plants = f.State.Plants;
        for (int i = 0; i < plants.Count; i++)
        {
            PlantState p = plants[i];
            if (p == null || p.data == null || p.IsSeed) continue;
            if (!p.Alive && p.deadHours > 1e5f) continue;
            SoilFieldView.Measure(p, p.data, out float h, out float w, out float droop);
            float r = Mathf.Max(0.06f, w * 0.5f);
            float top = Mathf.Max(0.08f, h * droop);
            Vector3 foot = new Vector3(p.position.x, f.GroundHeight(p.position) + f.groundOffset, p.position.y);
            if (Column(o, d, foot, r, top, out float t) && t < bestT)
            {
                best = p;
                bestT = t;
            }
        }
        // A small plant under the spot aimed at (a seedling, a flower) when the ray met no column.
        if (best == null)
        {
            Vector3 g = o + d * soilT;
            PlantState at = f.State.Nearest(new Vector2(g.x, g.z), 0.12f, false);
            if (at != null && at.data != null && (at.Alive || at.deadHours <= 1e5f)) best = at;
        }
        if (best != null) piece = PieceHit(f, best, o, d);
        return best;
    }

    /// <summary>Where a ray (local, unit direction) first meets an upright column standing on <paramref name="foot"/>.</summary>
    private static bool Column(Vector3 o, Vector3 d, Vector3 foot, float r, float top, out float t)
    {
        t = 0f;
        float ox = o.x - foot.x, oz = o.z - foot.z;
        float a = d.x * d.x + d.z * d.z;
        float yTop = foot.y + top;
        if (a < 1e-8f)
        {
            if (ox * ox + oz * oz > r * r || d.y >= 0f) return false;
            t = (yTop - o.y) / d.y;
            return t >= 0f;
        }
        float b = ox * d.x + oz * d.z;
        float c = ox * ox + oz * oz - r * r;
        float disc = b * b - a * c;
        if (disc < 0f) return false;
        float sq = Mathf.Sqrt(disc);
        float t1 = (-b - sq) / a, t2 = (-b + sq) / a;
        if (t2 < 0f) return false;
        float enter = Mathf.Max(0f, t1);
        float y = o.y + d.y * enter;
        if (y >= foot.y && y <= yTop)
        {
            t = enter;
            return true;
        }
        if (y > yTop && d.y < 0f)
        {
            float tt = (yTop - o.y) / d.y;
            if (tt >= enter && tt <= t2)
            {
                t = tt;
                return true;
            }
        }
        return false;
    }

    /// <summary>The piece of <paramref name="p"/> nearest the ray (within its size), the frontmost first.</summary>
    private static FruitState PieceHit(SoilField f, PlantState p, Vector3 o, Vector3 d)
    {
        if (p.fruits == null || p.fruits.Count == 0) return null;
        SoilFieldView.Measure(p, p.data, out float h, out float w, out float droop);
        Vector3 foot = new Vector3(p.position.x, f.GroundHeight(p.position) + f.groundOffset, p.position.y);
        FruitState best = null;
        float bestT = float.MaxValue;
        foreach (FruitState fr in p.fruits)
        {
            if (!SoilFieldView.PiecePlace(p, p.data, fr, foot, h, w, droop, out _, out float size, out Vector3 center)) continue;
            float along = Vector3.Dot(center - o, d);
            if (along < 0f) continue;
            float miss = (o + d * along - center).magnitude;
            if (miss > size * 0.65f + 0.03f) continue;
            if (along < bestT)
            {
                bestT = along;
                best = fr;
            }
        }
        // One piece that is the whole plant (a cabbage head, a root at its foot) is aimed at with the plant.
        if (best == null && FieldWork.OnePiece(p) && p.fruits.Count > 0) best = p.fruits[0];
        return best;
    }

    private static bool PointerOverUI()
    {
        EventSystem es = EventSystem.current;
        return es != null && es.IsPointerOverGameObject();
    }

    // ------------------------------------------------------------------ choices
    private void BuildChoices()
    {
        FieldWork.UseChoices(held, useAim, uses);
        FieldWork.HandChoices(handAim, hands);
        useIndex = FieldWork.IndexOf(uses, usePreferred.TryGetValue(HeldKey, out FieldChoice u) ? u : (FieldChoice?)null);
        string key = aimField != null ? UnityVersionCompat.IdKey(aimField) + "/" + (handAim.plant?.id ?? 0) + "/" + (handAim.piece?.id ?? 0) + "/" + handAim.cell : "";
        if (key != handKey)
        {
            handKey = key;
            handPreferred = null;
        }
        handIndex = FieldWork.IndexOf(hands, handPreferred);
    }

    /// <summary>What the remembered choice of the thing in hand is kept under: the kind of thing (all hoes till alike).</summary>
    private string HeldKey => held.kind == HeldKind.Tool ? "tool:" + held.tool : held.kind.ToString();

    private void PlaceHands()
    {
        SoilFieldHands h = aimField != null ? aimField.Hands : null;
        if (h != null) h.Place(handWorld, handTop);
    }

    private FieldChoice? UseChoice => useIndex >= 0 && useIndex < uses.Count ? uses[useIndex] : (FieldChoice?)null;
    private FieldChoice? HandChoice => handIndex >= 0 && handIndex < hands.Count ? hands[handIndex] : (FieldChoice?)null;

    // ------------------------------------------------------------------ input
    private void BindInput()
    {
        if (nextInput == null)
            nextInput = GlobalInputBinding.CreateIn("Farm", new[] { "FarmNext" }, new[] { "<Keyboard>/r", "<Gamepad>/dpad/right" }, "Farm: next way to work");
        // The inventory may find its use action after the hands first looked (it binds it when it starts).
        if (useOf != inventory || (useAction == null && inventory != null && inventory.UseItemAction != null))
        {
            useOf = inventory;
            useAction = inventory != null ? inventory.UseItemAction : null;
            useFallback = inventory == null || inventory.UsesMouseFallback;
        }
    }

    private bool UsePressed => useAction != null ? useAction.WasPressedThisFrame() : useFallback && FallbackPressed();
    private bool UseHeldNow => useAction != null ? useAction.IsPressed() : useFallback && FallbackHeld();

    private static bool FallbackPressed() =>
        Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame || Gamepad.current != null && Gamepad.current.rightTrigger.wasPressedThisFrame;

    private static bool FallbackHeld() =>
        Mouse.current != null && Mouse.current.leftButton.isPressed || Gamepad.current != null && Gamepad.current.rightTrigger.isPressed;

    private void HandleNext()
    {
        if (nextInput == null || !nextInput.Pressed || holding) return;
        if (uses.Count >= 2 && useAim.onField)
        {
            FieldChoice next = uses[(useIndex + 1) % uses.Count];
            usePreferred[HeldKey] = next;
            useIndex = (useIndex + 1) % uses.Count;
        }
        else if (hands.Count >= 2)
        {
            handIndex = (handIndex + 1) % hands.Count;
            handPreferred = hands[handIndex];
        }
    }

    private void HandleUse(float now)
    {
        bool down = claimed && UseHeldNow;
        bool pressed = claimed && UsePressed;
        FieldChoice? c = UseChoice;
        if (pressed && c.HasValue)
        {
            useDown = true;
            string blocked = FieldWork.Blocked(c.Value, useAim, held);
            if (blocked != null) Say(blocked, true);
            else if (c.Value.hold != FieldHold.None)
            {
                holding = true;
                holdChoice = c.Value;
                holdAim = useAim;
                holdWorld = useWorld;
                holdField = aimField;
                holdKey = HeldKey;
                useHeld = 0f;
                FieldSwing.Begin(player, held, c.Value, true);
            }
            else
            {
                FieldSwing.Play(player, held, c.Value);
                Send(aimField, c.Value, useAim, useWorld, 0f, true);
                repeatCell = useAim.cell;
                repeatSpot = useAim.spot;
            }
        }
        if (!down)
        {
            if (holding) FinishHold();
            useDown = false;
            return;
        }
        if (holding)
        {
            useHeld += Time.unscaledDeltaTime;
            if (holdField == null || HeldKey != holdKey)
            {
                // The item in hand changed (or the field went): nothing is done.
                holding = false;
                FieldSwing.End(player);
            }
            else if (holdChoice.hold == FieldHold.Seconds && useHeld >= holdField.Settings.maxHoldSeconds) FinishHold();
            else effects.While(holdChoice, holdWorld, HandPoint(), Time.deltaTime);
            return;
        }
        // Held down: again at each new spot the aim moves to (a row tilled, a row sown).
        if (useDown && c.HasValue && c.Value.repeat && !waiting && now - lastSent >= RepeatGap)
        {
            bool moved = c.Value.kind == FarmActionKind.Sow ? (useAim.spot - repeatSpot).sqrMagnitude >= 0.12f * 0.12f : useAim.cell != repeatCell;
            if (moved && FieldWork.Blocked(c.Value, useAim, held) == null)
            {
                FieldSwing.Play(player, held, c.Value);
                Send(aimField, c.Value, useAim, useWorld, 0f, false);
                repeatCell = useAim.cell;
                repeatSpot = useAim.spot;
            }
        }
    }

    private void FinishHold()
    {
        holding = false;
        FieldSwing.End(player);
        if (holdField == null || HeldKey != holdKey) return;
        string blocked = FieldWork.Blocked(holdChoice, holdAim, held);
        if (blocked != null)
        {
            Say(blocked, true);
            return;
        }
        float amount = holdChoice.hold == FieldHold.Portions ? FieldWork.Portions(useHeld, held.count) : useHeld;
        if (holdChoice.hold == FieldHold.Seconds && amount < 0.15f) amount = 0.15f;
        Send(holdField, holdChoice, holdAim, holdWorld, amount, true);
    }

    /// <summary>Both: Interact was pressed on the hands - a tap uses them (when let go), held it opens the window.</summary>
    private void HandlePress(float now)
    {
        if (!pressing) return;
        float hold = Mathf.Max(0.2f, AgricultureDatabase.Instance.Settings.windowHoldSeconds);
        bool down = interactor != null && interactor.InteractHeld;
        if (!down)
        {
            pressing = false;
            if (now - pressAt < hold && pressHasChoice) Hands(pressField, pressChoice, pressAim);
            return;
        }
        if (now - pressAt >= hold)
        {
            pressing = false;
            if (pressField != null && pressField.HasWindow) interactor.DoInteract(pressField);
        }
    }

    // ------------------------------------------------------------------ the hands' target
    internal static string NameFor(SoilFieldHands h)
    {
        FieldHands me = instance;
        SoilField f = h != null ? h.Field : null;
        if (f == null) return "Soil";
        if (me == null || me.aimField != f || !me.handAim.onField) return f.DisplayName;
        PlantState p = me.handAim.plant;
        if (p == null) return f.DisplayName;
        if (p.IsSeed) return "Seed";
        string n = PlantObservation.NameOf(p);
        return string.IsNullOrEmpty(p.label) ? n : $"{n} \"{p.label}\"";
    }

    internal static string VerbFor(SoilFieldHands h)
    {
        FieldHands me = instance;
        bool window = h != null && h.Field != null && h.Field.HasWindow;
        if (me == null || h == null || me.aimField != h.Field) return window ? "Hold: field window" : "Look";
        FieldChoice? c = me.HandChoice;
        return c.HasValue ? c.Value.verb : window ? "Hold: field window" : "Look";
    }

    internal static bool CanUse(SoilFieldHands h, PlayerInteractor by, out string reason)
    {
        reason = "";
        FieldHands me = instance;
        // Only this machine's player, aiming at this field: another player's interactor (the server's copy) never works it from here.
        if (me == null || by == null || by != me.interactor || h.Field == null) return false;
        // Both: Interact held always opens the window (the field itself says when it may not).
        bool window = h.Field.HasWindow;
        if (me.aimField != h.Field || !me.handAim.onField)
        {
            reason = window ? "" : "Aim at the soil";
            return window;
        }
        FieldChoice? c = me.HandChoice;
        if (!c.HasValue) return window;
        string denied = h.Field.Denied(me.player, c.Value.kind);
        if (denied != null)
        {
            reason = denied;
            return false;
        }
        string blocked = FieldWork.Blocked(c.Value, me.handAim, me.held);
        if (blocked != null && !window)
        {
            reason = blocked;
            return false;
        }
        return true;
    }

    internal static void Pressed(SoilFieldHands h, PlayerInteractor by)
    {
        FieldHands me = instance;
        if (me == null || h == null || h.Field == null || by != me.interactor) return;
        bool aimed = me.aimField == h.Field && me.handAim.onField;
        FieldChoice? c = aimed ? me.HandChoice : null;
        if (h.Field.HasWindow)
        {
            // Both: told apart when Interact is let go (a tap: the hands) or held long enough (the window).
            me.pressing = true;
            me.pressAt = Time.unscaledTime;
            me.pressField = h.Field;
            me.pressHasChoice = c.HasValue;
            if (c.HasValue) me.pressChoice = c.Value;
            me.pressAim = me.handAim;
            return;
        }
        if (c.HasValue) me.Hands(h.Field, c.Value, me.handAim);
    }

    internal static void Focused(SoilFieldHands h, PlayerInteractor by, bool focused)
    {
        FieldHands me = instance;
        if (me != null && !focused && me.pressField == h?.Field) me.pressing = false;
    }

    /// <summary>The hands do <paramref name="c"/> at <paramref name="aim"/>.</summary>
    private void Hands(SoilField f, FieldChoice c, FieldAim aim)
    {
        if (f == null || player == null) return;
        switch (c.local)
        {
            case FieldLocal.WriteDown:
                if (string.IsNullOrEmpty(lastNote))
                {
                    Say("There is no reading to write down.", true);
                    return;
                }
                AgriKnowledge.For(player).Note(noteField != null ? noteField.DisplayName : f.DisplayName, lastNote);
                lastNote = "";
                Say("You write it in your notebook.", false);
                return;
            case FieldLocal.Notebook:
                FarmWindow.ShowNotebook(f, player);
                return;
            case FieldLocal.Mark:
            {
                PlantState p = aim.plant;
                if (p == null) return;
                EnsureHud();
                if (hud == null) return;
                FieldAim at = aim;
                FieldChoice choice = c;
                hud.OpenLabel(player, p.label ?? "", text =>
                {
                    if (f == null || text == null) return;
                    choice.local = FieldLocal.None;
                    Send(f, choice, at, f.World(at.spot), 0f, true, text);
                });
                return;
            }
        }
        string blocked = FieldWork.Blocked(c, aim, held);
        if (blocked != null)
        {
            Say(blocked, true);
            return;
        }
        Send(f, c, aim, aim.plant != null ? f.World(aim.plant.position) : f.World(aim.spot), 0f, true);
    }

    // ------------------------------------------------------------------ requests
    private void Listen(SoilField f)
    {
        if (f == null || listening.Contains(f)) return;
        listening.RemoveWhere(x => x == null);
        listening.Add(f);
        f.Answered += OnAnswer;
    }

    /// <summary>Asks the field's rules (here, or the server) to do <paramref name="c"/>; one request at a time.</summary>
    private void Send(SoilField f, FieldChoice c, FieldAim aim, Vector3 world, float amount, bool loud, string text = null)
    {
        if (f == null || player == null) return;
        if (waiting)
        {
            // Work goes before a look still on its way (its answer is then not taken for the work's).
            if (c.kind != FarmActionKind.Inspect && waitingChoice.kind == FarmActionKind.Inspect && !waitingLoud) waiting = false;
            else
            {
                if (loud) Say("...", true);
                return;
            }
        }
        FarmRequest r = FieldWork.Request(c, aim, amount);
        if (text != null) r.text = text;
        seq = (seq + 1) & 0x0FFFFFFF;
        r.seq = SeqBase + seq;
        lastSent = Time.unscaledTime;
        Listen(f);
        FarmResult result = f.Perform(r, player);
        if (result == null)
        {
            waiting = true;
            waitingSeq = r.seq;
            waitingSince = Time.unscaledTime;
            waitingField = f;
            waitingChoice = c;
            waitingAim = aim;
            waitingWorld = world;
            waitingLoud = loud;
            return;
        }
        Show(f, c, aim, world, result, loud);
    }

    private void OnAnswer(CombatEntity who, FarmResult result)
    {
        // Only the answer to the request waited for (or a refusal of one the server could not read: it has no number).
        if (who != player || result == null || !waiting) return;
        if (result.seq != waitingSeq && !(result.seq == 0 && !result.ok)) return;
        waiting = false;
        Show(waitingField, waitingChoice, waitingAim, waitingWorld, result, waitingLoud);
    }

    private void Timeout(float now)
    {
        if (!waiting || now - waitingSince <= AnswerTimeout) return;
        waiting = false;
        if (waitingLoud) Say("No answer came (it may still have been done).", true);
    }

    private void Show(SoilField f, FieldChoice c, FieldAim aim, Vector3 world, FarmResult r, bool loud)
    {
        EnsureHud();
        if (c.kind == FarmActionKind.Inspect)
        {
            cardTitle = aim.plant != null && !aim.plant.IsSeed ? PlantObservation.NameOf(aim.plant) : aim.plant != null ? "A seed" : f != null ? f.DisplayName : "Soil";
            cardLines.Clear();
            if (r.ok) cardLines.AddRange(r.lines);
            if (loud && !string.IsNullOrEmpty(r.message)) Say(r.message, !r.ok);
            return;
        }
        if (c.kind == FarmActionKind.Measure && r.ok)
        {
            reading = $"<b>{r.message}</b>" + (r.lines.Count > 0 ? "\n" + string.Join("\n", r.lines) : "");
            lastNote = r.note ?? "";
            noteField = f;
            readingAt = Time.unscaledTime;
            Say(r.message, false);
            return;
        }
        Say(r.lines.Count > 0 ? r.message + " " + r.lines[0] : r.message, !r.ok);
        if (!r.ok) return;
        effects.Play(f, c, aim, world, Hand());
        lookAt = Time.unscaledTime + 0.2f; // look again: it has changed
    }

    private void Say(string text, bool quiet)
    {
        if (string.IsNullOrEmpty(text)) return;
        EnsureHud();
        if (hud != null) hud.Toast(text, quiet);
        else inventory?.ShowMessage(text, InventoryFeedback.Kind.Info);
    }

    // ------------------------------------------------------------------ looking by itself
    /// <summary>What the hands aim at is looked at by itself a moment after the aim settles on it, and again now and then.</summary>
    private void Look(float now)
    {
        string key = handKey;
        if (key != lookKey)
        {
            lookKey = key;
            lookAt = now + LookDelay;
            cardLines.Clear();
            cardTitle = "";
        }
        if (now < lookAt || waiting || useDown || holding || !handAim.onField || !handAim.inReach || aimField == null) return;
        lookAt = now + LookAgain;
        if (aimField.Denied(player, FarmActionKind.Inspect) != null) return;
        Send(aimField, new FieldChoice { kind = FarmActionKind.Inspect, verb = "Look" }, handAim, handWorld, 0f, false);
    }

    // ------------------------------------------------------------------ drawing
    private void DrawMarkers()
    {
        markers.Begin();
        FieldChoice? u = holding ? holdChoice : UseChoice;
        FieldAim ua = holding ? holdAim : useAim;
        SoilField uf = holding ? holdField : aimField;
        if (u.HasValue && ua.onField && uf != null)
        {
            bool ok = FieldWork.Blocked(u.Value, ua, held) == null;
            Color c = ok ? FieldMarkers.Ready : FieldMarkers.Refused;
            if (ua.plant != null && !ua.ground && !ua.plant.IsSeed) markers.PlantRing(uf, ua.plant, c);
            else markers.GroundRing(uf, ua.spot, u.Value.radius > 0f ? u.Value.radius : uf.State.Grid.CellSize * 0.5f, c, u.Value.radius <= 0f);
        }
        FieldChoice? h = HandChoice;
        if (h.HasValue && handAim.onField)
        {
            bool ok = FieldWork.Blocked(h.Value, handAim, held) == null;
            Color c = ok ? FieldMarkers.Hands : FieldMarkers.Refused;
            if (handAim.piece != null && handAim.plant != null) markers.PieceRing(aimField, handAim.plant, handAim.piece, c);
            else if (!u.HasValue || useAim.ground)
            {
                if (handAim.plant != null && !handAim.plant.IsSeed) markers.PlantRing(aimField, handAim.plant, c);
                else if (!u.HasValue) markers.GroundRing(aimField, handAim.spot, aimField.State.Grid.CellSize * 0.5f, c, true);
            }
        }
        markers.End();
    }

    private void EnsureHud()
    {
        if (hud != null || interactor == null) return;
        hud = FieldHandsHud.Create(interactor);
    }

    private void DrawHud(float now)
    {
        EnsureHud();
        if (hud == null) return;
        Camera cam = interactor.Camera;
        Vector2? screen = null;
        if (cam != null)
        {
            Vector3 sp = cam.WorldToScreenPoint(holding ? holdWorld : useAim.onField && uses.Count > 0 ? useWorld : handWorld);
            if (sp.z > 0f) screen = new Vector2(sp.x, sp.y);
        }
        var use = new FieldHandsHud.Row();
        FieldChoice? u = holding ? holdChoice : UseChoice;
        if (u.HasValue)
        {
            string blocked = FieldWork.Blocked(u.Value, holding ? holdAim : useAim, held);
            use.on = true;
            use.key = UseKey();
            use.text = UseText(u.Value);
            use.reason = blocked;
            if (holding)
            {
                use.fill = holdChoice.hold == FieldHold.Seconds ? Mathf.Clamp01(useHeld / Mathf.Max(0.5f, AgricultureDatabase.Instance.Settings.maxHoldSeconds)) : Mathf.Clamp01(FieldWork.Portions(useHeld, held.count) / (float)Mathf.Max(1, Mathf.Min(20, held.count)));
                use.text = HoldText();
            }
        }
        var next = new FieldHandsHud.Row();
        if (nextInput != null)
        {
            if (uses.Count >= 2)
            {
                next.on = true;
                next.key = nextInput.KeyLabel;
                next.text = $"next: {uses[(useIndex + 1) % uses.Count].verb}  ({useIndex + 1}/{uses.Count})";
            }
            else if (hands.Count >= 2)
            {
                next.on = true;
                next.key = nextInput.KeyLabel;
                next.text = $"hands: {hands[(handIndex + 1) % hands.Count].verb}  ({handIndex + 1}/{hands.Count})";
            }
        }
        var window = new FieldHandsHud.Row();
        if (aimField != null && aimField.HasWindow)
        {
            window.on = true;
            window.key = interactor.InteractKey;
            window.text = "hold: field window";
            if (pressing) window.fill = Mathf.Clamp01((now - pressAt) / Mathf.Max(0.2f, AgricultureDatabase.Instance.Settings.windowHoldSeconds));
        }
        hud.SetRows(screen, use, next, window);
        bool readingFresh = now - readingAt < 120f && !string.IsNullOrEmpty(reading);
        string hint = !string.IsNullOrEmpty(lastNote) && readingFresh ? $"{interactor.InteractKey}: write it down" : "";
        if (cardLines.Count > 0 || readingFresh) hud.SetCard(cardTitle, cardLines, readingFresh ? reading : "", hint);
        else hud.HideCard();
    }

    private string UseKey()
    {
        if (useAction != null)
        {
            string s = InputDeviceTracker.DisplayString(useAction);
            if (!string.IsNullOrEmpty(s)) return s;
        }
        return InputDeviceTracker.Current == InputDeviceTracker.Kind.Gamepad ? "RT" : "LMB";
    }

    private string UseText(FieldChoice c)
    {
        string s = c.verb;
        if (c.hold == FieldHold.Seconds) s += " (hold)";
        else if (c.hold == FieldHold.Portions) s += " (hold: more)";
        else if (c.repeat) s += " (hold: a row)";
        if (held.kind == HeldKind.Seeds || held.kind == HeldKind.Material) s += $"  ×{held.count}";
        if (held.kind == HeldKind.Water) s += $"  {held.litres:0.#} L";
        return s;
    }

    private string HoldText()
    {
        switch (holdChoice.kind)
        {
            case FarmActionKind.Dig: return $"Digging...  {useHeld:0.0} s";
            case FarmActionKind.Water: return $"Pouring...  {Mathf.Min(held.litres, useHeld * heldFlow):0.0} L";
            default:
            {
                int n = FieldWork.Portions(useHeld, held.count);
                return $"{holdChoice.verb}: {n} portion{(n == 1 ? "" : "s")}";
            }
        }
    }

    /// <summary>The hand (what is picked flies to it).</summary>
    private Transform Hand()
    {
        Transform hand = inventory != null ? inventory.HandParent : null;
        return hand != null ? hand : player != null ? player.transform : null;
    }

    /// <summary>Where poured water and shaken material leave the hand: the end of the item held.</summary>
    private Vector3 HandPoint()
    {
        Transform hand = Hand();
        Vector3 spot = holding ? holdWorld : useWorld;
        if (hand == null) return spot + Vector3.up;
        Vector3 p = hand.position;
        Vector3 toSpot = spot - p;
        toSpot.y = 0f;
        return p + (toSpot.sqrMagnitude > 1e-4f ? toSpot.normalized * 0.22f : Vector3.zero) + Vector3.up * 0.05f;
    }

    private static float FlowOf(InventoryItem stack)
    {
        if (stack != null && stack.itemScriptableObject is WaterContainerSO c) return Mathf.Max(0.05f, c.Profile(stack).flow);
        return 1f;
    }
}
