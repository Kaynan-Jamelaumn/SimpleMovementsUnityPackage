using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// The jeweller's bench, gear setting: a jewel from the bag fixed onto a weapon or a piece of armour from the bag
/// (<see cref="CraftStation"/>'s FixToGear work, <see cref="CraftGearFixWork"/>), by hand.
/// <list type="bullet">
/// <item><b>Lay it on</b>: choose the gear, the place on it (a sword's pommel or guard, a helmet's brow...), the jewel and how it
/// goes on - riveted, or soldered on metal - and lay them on the bench.</item>
/// <item><b>Rivets</b>: hold on a rivet to raise the hammer, let go to strike - a blow in the green sets it tight, a light one
/// leaves it loose (strike a new one), a hard one crushes leather, splits wood and can chip a brittle stone.</item>
/// <item><b>Solder</b>: brush flux round the foot (drag over the ring), then hold the torch on the plate and let go once the
/// solder flows (the heat in the green): short of it nothing joins, past it the metal pits, and the heat reaches a sensitive
/// stone in its setting.</item>
/// <item><b>Done</b> fixes it on - the gear and the jewel become the set gear in the bag; <b>Stop</b> takes them off the bench
/// as they were. Right-click puts the hammer or the torch down.</item>
/// </list>
/// </summary>
public sealed class CraftGearSettingMode : CraftMode
{
    // the work: the gear's place under the jewel's foot plate, the rivets either side of the setting
    private const float CentreX = 235f, CentreY = 205f, PlateHalf = 70f, SettingRadius = 34f, RivetOffset = 52f, RivetRadius = 10f;
    private const float RingInner = PlateHalf + 2f, RingOuter = PlateHalf + 16f;
    private const float PanelX = 460f, MeterW = 220f, MeterH = 12f;
    /// <summary>
    /// The heat (°C) the bench's own solder flows at, for the colour the plate glows: the jeweller's area takes the same when no
    /// solder is chosen (the default content's silver solder flows at 745 °C, its gold solder at 760 °C).
    /// </summary>
    private const float SolderFlowC = 760f;
    private const float TorchTop = 1.3f;

    private readonly CraftHammer hammer = new CraftHammer { fullCharge = 0.6f };
    private readonly List<string> gearIds = new List<string>(), gearNames = new List<string>();
    private readonly List<string> jewelIds = new List<string>(), jewelNames = new List<string>();
    private readonly List<string> siteNames = new List<string>();
    private readonly HashSet<int> fluxed = new HashSet<int>();
    private readonly List<InventoryItem> bag = new List<InventoryItem>();
    private TMP_Dropdown gearDrop, siteDrop, jewelDrop, methodDrop;
    private TextMeshProUGUI info;
    private CraftStation watched;
    private CraftGearFixView view;
    private bool viewDirty = true;
    private int aimed = -1;
    private bool torching, brushing;
    private float heat, lastPeak = -1f, lastPeakShown = -99f, listsTimer, liveFor;
    private float lastForce = -1f, lastBlowShown = -99f;
    private string fluxFor = "";

    public override string Title => "Gear setting";
    public override CraftDiscipline Discipline => CraftDiscipline.Jewellery;
    public override bool Available(CraftStation s) => s.Has(CraftTools.JewelersBench);
    public override string Hint => "Lay a jewel from your bag on a weapon or a piece of armour, then rivet it on (hold on a rivet to raise the hammer, let go in the green) or, on metal, solder it (brush flux round the foot, hold the torch until the solder flows). Done fixes it on. Right-click puts down.";
    public override string ArmWords(int level) => CraftHands.FeelingAt(level, true);
    public override string Busy => torching ? "heating the joint" : hammer.Raised ? "the blow" : null;

    private CraftGearMethod MethodChosen => methodDrop != null && methodDrop.value == 1 ? CraftGearMethod.Solder : CraftGearMethod.Rivet;
    private string GearChosen => gearIds.Count > 0 && gearDrop != null ? gearIds[Mathf.Clamp(gearDrop.value, 0, gearIds.Count - 1)] : null;
    private string JewelChosen => jewelIds.Count > 0 && jewelDrop != null ? jewelIds[Mathf.Clamp(jewelDrop.value, 0, jewelIds.Count - 1)] : null;

    // ------------------------------------------------------------------ the controls
    public override void Build(RectTransform controls)
    {
        Watch(Station);
        RectTransform r1 = Row(controls);
        Text(r1, "Gear", 13f, 40f);
        gearDrop = Drop(r1, new List<string> { "-" }, 0, 260f);
        gearDrop.onValueChanged.AddListener(_ => FillSites());
        Text(r1, "Place", 13f, 40f);
        siteDrop = Drop(r1, new List<string> { "-" }, 0, 130f);

        RectTransform r2 = Row(controls);
        Text(r2, "Jewel", 13f, 40f);
        jewelDrop = Drop(r2, new List<string> { "-" }, 0, 260f);
        methodDrop = Drop(r2, new List<string> { "Rivet it on", "Solder it on" }, 0, 130f);
        Btn(r2, "Lay on the bench", Begin, 150f);

        RectTransform r3 = Row(controls);
        Btn(r3, "Done", Done, 90f, UITheme.ButtonStyle.Primary);
        Btn(r3, "Stop", Stop, 80f);
        if (QuickBench)
        {
            // a test station's quick buttons: the work as a steady hand does it (no hands are checked there)
            Btn(r3, "Rivet (quick)", () => Quick(CraftGearMethod.Rivet), 120f);
            Btn(r3, "Solder (quick)", () => Quick(CraftGearMethod.Solder), 120f);
        }
        info = InfoRow(controls, 48f);
        FillLists();
        LoadView();
        Show();
    }

    public override void Refresh()
    {
        Watch(Station);
        FillLists();
        LoadView();
        Show();
    }

    public override void Leave()
    {
        hammer.Lower();
        torching = brushing = false;
        aimed = -1;
    }

    /// <summary>The station whose word on this player's work is followed (the window can show another station later).</summary>
    private void Watch(CraftStation s)
    {
        if (watched == s)
            return;
        if (watched != null)
            watched.GearFixChanged -= OnGearFix;
        watched = s;
        if (watched != null)
            watched.GearFixChanged += OnGearFix;
        viewDirty = true;
    }

    private void OnGearFix() => viewDirty = true;

    private void LoadView()
    {
        viewDirty = false;
        CraftGearFixView v = Station != null && ui.Player != null ? Station.GearFixView(ui.Player) : null;
        string key = v != null ? v.gearId + "|" + v.jewelId + "|" + v.site : "";
        if (key != fluxFor)
        {
            fluxFor = key; // another jewel on the bench: its flux is its own
            fluxed.Clear();
        }
        view = v;
        liveFor = 0.6f;
    }

    /// <summary>The gear and the jewels in the bag (not what is worn), kept chosen as they were.</summary>
    private void FillLists()
    {
        listsTimer = 1f;
        InventoryManager inv = ui.Player != null ? InventoryManager.For(ui.Player) : null;
        string keepGear = GearChosen, keepJewel = JewelChosen;
        gearIds.Clear(); gearNames.Clear(); jewelIds.Clear(); jewelNames.Clear();
        if (inv != null)
        {
            inv.GetBagItems(bag);
            foreach (InventoryItem it in bag)
            {
                ItemSO item = it.itemScriptableObject;
                if (item == null || it.isEquipped)
                    continue;
                string id = ItemDatabase.Id(item);
                if (string.IsNullOrEmpty(id))
                    continue;
                if (CraftSetGearItems.IsGear(item, out _) && !gearIds.Contains(id))
                {
                    gearIds.Add(id);
                    gearNames.Add(item.Name);
                }
                else if (CraftSetGearItems.IsJewel(item) && !jewelIds.Contains(id))
                {
                    jewelIds.Add(id);
                    jewelNames.Add(item.Name);
                }
            }
            bag.Clear();
        }
        Fill(gearDrop, gearIds, gearNames, keepGear, "No weapon or armour in your bag");
        Fill(jewelDrop, jewelIds, jewelNames, keepJewel, "No jewel in your bag");
        FillSites();
    }

    private void FillSites()
    {
        if (siteDrop == null)
            return;
        string keep = siteNames.Count > 0 ? siteNames[Mathf.Clamp(siteDrop.value, 0, siteNames.Count - 1)] : null;
        siteNames.Clear();
        var shown = new List<string>();
        ItemSO gear = GearChosen != null ? ItemDatabase.Item(GearChosen) : null;
        if (gear != null && CraftSetGearItems.IsGear(gear, out CraftGearKind kind))
        {
            CraftSetGear def = (gear as ISetGear)?.Parts?.Definition;
            foreach (string s in CraftGearSites.Of(kind))
            {
                siteNames.Add(s);
                shown.Add(def != null && def.Taken(s) ? $"{s} (set)" : s);
            }
        }
        siteDrop.ClearOptions();
        siteDrop.AddOptions(shown.Count > 0 ? shown : new List<string> { "-" });
        int i = keep != null ? siteNames.IndexOf(keep) : -1;
        siteDrop.SetValueWithoutNotify(Mathf.Max(0, i));
        siteDrop.RefreshShownValue();
    }

    private static void Fill(TMP_Dropdown d, List<string> ids, List<string> names, string keep, string none)
    {
        if (d == null)
            return;
        d.ClearOptions();
        d.AddOptions(names.Count > 0 ? new List<string>(names) : new List<string> { none });
        int i = keep != null ? ids.IndexOf(keep) : -1;
        d.SetValueWithoutNotify(Mathf.Max(0, i));
        d.RefreshShownValue();
    }

    /// <summary>The words under the controls: what the last step did, and what is still wanting.</summary>
    private void Show()
    {
        if (info == null)
            return;
        if (view == null)
        {
            info.text = gearIds.Count == 0 ? "Bring a weapon or a piece of armour in your bag (not worn) to set a jewel on it."
                : jewelIds.Count == 0 ? "Bring a jewel in your bag: a stone in a collet or a claw mount, a brooch, a charm (the Jeweller makes them)."
                : "Choose the gear, the place, the jewel and how it goes on, then lay them on the bench.";
            return;
        }
        string next = view.holds ? "It holds: Done fixes it on." : view.why;
        info.text = string.IsNullOrEmpty(view.said) ? next : $"{view.said} {next}";
    }

    // ------------------------------------------------------------------ the work
    private void Begin()
    {
        string gear = GearChosen, jewel = JewelChosen;
        if (gear == null || jewel == null || siteNames.Count == 0)
        {
            ui.Message(gear == null ? "Bring a weapon or a piece of armour in your bag." : jewel == null ? "Bring a jewel in your bag." : "There is no place to set it on.", true);
            return;
        }
        Send(new CraftRequest(CraftRequestKind.FixToGear)
        {
            i0 = (int)CraftGearWork.Begin, itemId = gear, id = jewel, i1 = Mathf.Clamp(siteDrop.value, 0, siteNames.Count - 1), i2 = (int)MethodChosen,
        }, (ok, _) => { if (ok) LoadView(); Show(); });
    }

    private void Done()
    {
        if (view == null)
        {
            ui.Message("Nothing of yours is on the bench.", true);
            return;
        }
        Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Done }, (ok, _) =>
        {
            LoadView();
            FillLists();
            Show();
        });
    }

    private void Stop()
    {
        if (view == null)
            return;
        Leave();
        Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Cancel }, (ok, _) => { LoadView(); Show(); });
    }

    /// <summary>A test station: laid on, fixed on as a steady hand does it, and done - each step waiting for the one before.</summary>
    private void Quick(CraftGearMethod how)
    {
        string gear = GearChosen, jewel = JewelChosen;
        if (gear == null || jewel == null || siteNames.Count == 0)
            return;
        int site = Mathf.Clamp(siteDrop.value, 0, siteNames.Count - 1);
        Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Begin, itemId = gear, id = jewel, i1 = site, i2 = (int)how }, (ok, _) =>
        {
            if (!ok) return;
            ItemSO g = ItemDatabase.Item(gear);
            float ideal = (float)CraftGearFixWork.IdealCharge(g != null ? CraftSetGearItems.MaterialOf(g) : CraftGearMaterial.Metal);
            if (how == CraftGearMethod.Rivet)
                Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Strike, i1 = 0, a = 4f * ideal }, (ok1, _) =>
                {
                    if (ok1) Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Strike, i1 = 1, a = 4f * ideal }, (ok2, _) => { if (ok2) Done(); });
                });
            else
                Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Flux, a = 1f }, (ok1, _) =>
                {
                    if (ok1) Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Heat, a = 1f }, (ok2, _) => { if (ok2) Done(); });
                });
        });
    }

    public override void Tick(float dt)
    {
        hammer.Tick(dt);
        if (torching && ui.PointerHeld) heat += dt * 0.28f / Mathf.Max(0.6f, Station != null && Station.ToolQuality < 1f ? 1.2f : 1f);
        else heat = Mathf.Max(0f, heat - dt * 0.35f);
        if (viewDirty)
        {
            LoadView();
            Show();
        }
        listsTimer -= dt;
        if (listsTimer <= 0f && !hammer.Raised && !torching)
            FillLists(); // what the bag holds changes from elsewhere too
        liveFor = Mathf.Max(0f, liveFor - dt);
        LiveDraw = hammer.Raised || torching || brushing || heat > 0f || liveFor > 0f || Time.unscaledTime - lastBlowShown < 1.5f;
    }

    public override void Pointer(CraftPointer phase, Vector2 p, bool right, float scroll)
    {
        if (phase == CraftPointer.Cancel || right && phase == CraftPointer.Down)
        {
            if (torching) ui.Message("The torch is lifted: the joint is not tried.");
            Leave();
            return;
        }
        if (view == null)
        {
            if (phase == CraftPointer.Down) ui.Message("Lay a jewel and a piece of gear on the bench first.");
            return;
        }
        if (view.method == CraftGearMethod.Rivet) RivetPointer(phase, p);
        else SolderPointer(phase, p);
    }

    private static float RivetX(int i) => CentreX + (i == 0 ? -RivetOffset : RivetOffset);

    private void RivetPointer(CraftPointer phase, Vector2 p)
    {
        if (phase == CraftPointer.Down)
        {
            for (int i = 0; i < CraftGearFixWork.Rivets; i++)
                if (Vector2.Distance(p, new Vector2(RivetX(i), CentreY)) <= RivetRadius + 10f)
                {
                    aimed = i;
                    hammer.Raise();
                    return;
                }
            ui.Message("Hold on a rivet to raise the hammer over it.");
            return;
        }
        if (phase != CraftPointer.Up || !hammer.Raised || aimed < 0)
            return;
        int index = aimed;
        aimed = -1;
        CraftBlow b = hammer.Release(0.5, 0, Hands);
        lastForce = (float)b.force;
        lastBlowShown = Time.unscaledTime;
        string slip = b.slipped ? "The hammer glanced off. " : "";
        Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Strike, i1 = index, a = (float)(b.force * 4) }, (ok, _) =>
        {
            LoadView();
            if (ok && slip.Length > 0) ui.Message(slip.Trim());
            Show();
        });
    }

    private void SolderPointer(CraftPointer phase, Vector2 p)
    {
        float d = Vector2.Distance(p, new Vector2(CentreX, CentreY));
        bool onRing = Mathf.Abs(p.x - CentreX) <= RingOuter && Mathf.Abs(p.y - CentreY) <= RingOuter
                      && (Mathf.Abs(p.x - CentreX) >= RingInner || Mathf.Abs(p.y - CentreY) >= RingInner);
        if ((phase == CraftPointer.Down || phase == CraftPointer.Drag) && !torching && (brushing || phase == CraftPointer.Down) && onRing)
        {
            // a stroke of the flux brush round the foot: ten stretches of its edge
            brushing = true;
            float angle = Mathf.Atan2(p.y - CentreY, p.x - CentreX) * Mathf.Rad2Deg;
            fluxed.Add(Mathf.Clamp(Mathf.FloorToInt((angle + 180f) / 36f), 0, 9));
            return;
        }
        if (phase == CraftPointer.Up && brushing)
        {
            brushing = false;
            float cover = fluxed.Count / 10f;
            if (cover > view.flux + 1e-3)
                Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Flux, a = cover }, (ok, _) => { LoadView(); Show(); });
            return;
        }
        if (phase == CraftPointer.Down && d <= PlateHalf)
        {
            torching = true;
            if (view.hasStone && (view.harm < 1e-6)) ui.Message("The stone is in its setting: the torch's heat reaches it.");
            return;
        }
        if (phase != CraftPointer.Up || !torching)
            return;
        torching = false;
        float peak = heat;
        lastPeak = peak;
        lastPeakShown = Time.unscaledTime;
        Send(new CraftRequest(CraftRequestKind.FixToGear) { i0 = (int)CraftGearWork.Heat, a = peak }, (ok, _) => { LoadView(); Show(); });
    }

    // ------------------------------------------------------------------ drawing
    private static Color MaterialColour(CraftGearMaterial m) =>
        m == CraftGearMaterial.Leather ? new Color(0.42f, 0.27f, 0.16f) : m == CraftGearMaterial.Wood ? new Color(0.5f, 0.35f, 0.2f) : new Color(0.52f, 0.53f, 0.57f);

    private static string MaterialWord(CraftGearMaterial m) => m == CraftGearMaterial.Leather ? "LEATHER" : m == CraftGearMaterial.Wood ? "WOOD" : "METAL";

    public override void Draw(CraftPixels c)
    {
        c.Rect(20, 20, 700, 380, new Color(0.17f, 0.15f, 0.13f));
        if (view == null)
        {
            CraftArt.Label(c, 60, 210, "LAY A JEWEL AND THE GEAR ON THE BENCH", CraftArt.LabelDim);
            return;
        }
        // the gear's place, and the jewel's foot plate on it
        ItemSO gear = ItemDatabase.Item(view.gearId);
        ItemSO jewel = ItemDatabase.Item(view.jewelId);
        c.Rect(40, 50, 430, 360, MaterialColour(view.material));
        string where = $"THE {view.site.ToUpperInvariant()} OF {(gear != null ? gear.Name.ToUpperInvariant() : "THE GEAR")} ({MaterialWord(view.material)})";
        CraftArt.Label(c, 50, 340, where.Length > 46 ? where.Substring(0, 46) : where, CraftArt.LabelInk);
        if (view.gearHarm > 0.01)
            for (int k = 0; k < 8; k++)
                c.Line(CentreX - 110 + k * 30, CentreY - 90, CentreX - 95 + k * 30, CentreY - 60 - 20 * (float)view.gearHarm, new Color(0.15f, 0.1f, 0.08f), 2f);
        bool solder = view.method == CraftGearMethod.Solder;
        Color plate = new Color(0.8f, 0.72f, 0.45f);
        if (solder)
        {
            Color hot = CraftArt.Heat(heat * SolderFlowC, ui.Dark, out float hk);
            plate = Color.Lerp(plate, hot, hk);
            // the ring round the foot, fluxed where it was brushed
            for (int k = 0; k < 10; k++)
            {
                float a0 = (k * 36f - 180f) * Mathf.Deg2Rad, a1 = ((k + 1) * 36f - 180f) * Mathf.Deg2Rad;
                Color fc = fluxed.Contains(k) || view.flux * 10f > k + 0.5f ? new Color(0.9f, 0.9f, 0.85f, 0.85f) : new Color(0.1f, 0.1f, 0.1f, 0.55f);
                var pts = new List<Vector2>
                {
                    new Vector2(CentreX + Mathf.Cos(a0) * RingInner, CentreY + Mathf.Sin(a0) * RingInner),
                    new Vector2(CentreX + Mathf.Cos(a0) * RingOuter, CentreY + Mathf.Sin(a0) * RingOuter),
                    new Vector2(CentreX + Mathf.Cos(a1) * RingOuter, CentreY + Mathf.Sin(a1) * RingOuter),
                    new Vector2(CentreX + Mathf.Cos(a1) * RingInner, CentreY + Mathf.Sin(a1) * RingInner),
                };
                c.Polygon(pts, fc);
            }
        }
        c.Rect(CentreX - PlateHalf, CentreY - PlateHalf, CentreX + PlateHalf, CentreY + PlateHalf, plate);
        if (solder)
        {
            float run = (float)CraftMath.Smooth(0.85, 1.0, heat);
            if (run > 0f && heat < TorchTop) c.Frame(CentreX - PlateHalf, CentreY - PlateHalf, CentreX + PlateHalf, CentreY + PlateHalf, new Color(1f, 1f, 0.85f, run), 3f);
            if (view.solder >= CraftGearFixWork.SolderHolds) c.Frame(CentreX - PlateHalf, CentreY - PlateHalf, CentreX + PlateHalf, CentreY + PlateHalf, new Color(0.95f, 0.9f, 0.7f, 1f), 2f);
            if (view.overheated > 0.01 || heat > CraftGearFixWork.Overheat)
                for (int k = 0; k < 6; k++) c.Disc(CentreX - 50 + k * 20, CentreY - PlateHalf + 12, 3f, new Color(0.2f, 0.15f, 0.12f));
        }
        // the setting and its stone
        CraftGemDefinition stone = CraftSetGearItems.StoneIn(jewel);
        Color sc = stone != null ? stone.color : new Color(0.7f, 0.8f, 0.95f);
        sc.a = 1f;
        if (view.harm > 0.01)
            sc = Color.Lerp(sc, new Color(0.6f, 0.58f, 0.55f), Mathf.Clamp01((float)view.harm));
        if (solder && view.hasStone && heat > CraftGearFixWork.HeatReachesStone)
            sc = Color.Lerp(sc, new Color(1f, 0.3f, 0.2f), Mathf.Clamp01((heat - (float)CraftGearFixWork.HeatReachesStone) * 2f));
        c.Disc(CentreX, CentreY, SettingRadius, new Color(0.85f, 0.78f, 0.5f));
        c.Disc(CentreX, CentreY, SettingRadius - 7f, sc);
        if (view.harm > 0.05)
            c.Line(CentreX - 12, CentreY + 14, CentreX + 10, CentreY - 12, new Color(0.15f, 0.15f, 0.15f), 2f); // a chip, a crack
        CraftArt.Label(c, 50, 70, jewel != null ? jewel.Name.ToUpperInvariant() : "THE JEWEL", CraftArt.LabelDim);
        if (!solder)
            for (int i = 0; i < CraftGearFixWork.Rivets; i++)
            {
                double hold = view.rivets[i];
                float x = RivetX(i);
                if (hold < 0) c.Disc(x, CentreY, RivetRadius, new Color(0.08f, 0.08f, 0.08f)); // the hole, waiting for its rivet
                else c.Disc(x, CentreY, RivetRadius, hold >= 0.85 ? Good : hold >= CraftGearFixWork.LooseRivet ? Fair : Harm);
                c.Ring(x, CentreY, RivetRadius + 2f, 2f, aimed == i && hammer.Raised ? Mark : new Color(0.3f, 0.28f, 0.25f));
                CraftArt.Label(c, x - CraftArt.LabelWidth($"{i + 1}") / 2f, CentreY - RivetRadius - 18, $"{i + 1}", CraftArt.LabelDim);
            }
        if (torching && ui.Hover.x >= 0)
            c.Halo(ui.Hover.x, ui.Hover.y, 40f, new Color(0.5f, 0.6f, 1f), 0.6f);
        DrawPanel(c, solder);
    }

    private void DrawPanel(CraftPixels c, bool solder)
    {
        c.Rect(450, 40, 690, 370, new Color(0.2f, 0.19f, 0.18f));
        float y = 350f;
        if (!solder)
        {
            // the blow as it would land, against the bands of this material's ideal blow
            float ideal = (float)CraftGearFixWork.IdealCharge(view.material);
            float tl = ideal * (float)CraftAssembly.TooLight, gl = ideal * (float)CraftAssembly.GoodLow, gh = ideal * (float)CraftAssembly.GoodHigh, th = ideal * (float)CraftAssembly.TooHard;
            CraftArt.Label(c, PanelX, y, hammer.Raised ? "BLOW: LET GO TO STRIKE" : "BLOW (HOLD ON A RIVET)", hammer.Raised ? Mark : CraftArt.LabelInk);
            Meter(c, PanelX, y - 20, MeterW, MeterH, (float)hammer.Expected(Hands), new Color(0.95f, 0.95f, 1f, 1f),
                (0f, tl, HarmBand), (tl, gl, FairBand), (gl, gh, GoodBand), (gh, th, FairBand), (th, 1f, view.material == CraftGearMaterial.Metal ? FairBand : HarmBand));
            if (lastForce >= 0f && Time.unscaledTime - lastBlowShown < 1.5f)
            {
                float bx = PanelX + 1 + (MeterW - 2) * Mathf.Clamp01(lastForce);
                double r = lastForce / Mathf.Max(1e-3f, ideal);
                c.Rect(bx - 2, y - 24, bx + 2, y - 4, r >= CraftAssembly.GoodLow && r <= CraftAssembly.GoodHigh ? Good : r < CraftAssembly.TooLight || r > CraftAssembly.TooHard ? Harm : Fair);
            }
            y -= 50f;
            for (int i = 0; i < CraftGearFixWork.Rivets; i++)
            {
                double hold = view.rivets[i];
                CraftArt.Label(c, PanelX, y, hold < 0 ? $"RIVET {i + 1}: NOT SET" : $"RIVET {i + 1}: {(hold >= 0.85 ? "TIGHT" : hold >= CraftGearFixWork.LooseRivet ? "SET" : "LOOSE")}", CraftArt.LabelInk);
                Meter(c, PanelX, y - 20, MeterW, MeterH, (float)Math.Max(0, hold), new Color(0.9f, 0.8f, 0.4f), ((float)CraftGearFixWork.LooseRivet, 1f, GoodBand));
                y -= 46f;
            }
            if (view.material != CraftGearMaterial.Metal)
            {
                CraftArt.Label(c, PanelX, y, view.material == CraftGearMaterial.Leather ? "LEATHER CRUSHED" : "WOOD SPLIT", view.gearHarm > 0.01 ? Harm : CraftArt.LabelDim);
                Meter(c, PanelX, y - 20, MeterW, MeterH, (float)view.gearHarm, Harm);
                y -= 46f;
            }
        }
        else
        {
            // the heat against the solder's flow; the flux against what the joint needs to take (the bench's own gap)
            float flux = Mathf.Max(fluxed.Count / 10f, (float)view.flux);
            float takes = TakingHeat(flux);
            CraftArt.Label(c, PanelX, y, torching ? "HEAT: LET GO WHEN IT FLOWS" : "HEAT (TORCH: HOLD ON THE PLATE)", torching ? Mark : CraftArt.LabelInk);
            if (takes > 0f)
                Meter(c, PanelX, y - 20, MeterW, MeterH, heat / TorchTop, new Color(1f, 0.6f, 0.3f), (0.85f / TorchTop, takes / TorchTop, FairBand), (takes / TorchTop, (float)CraftGearFixWork.Overheat / TorchTop, GoodBand), ((float)CraftGearFixWork.Overheat / TorchTop, 1f, HarmBand));
            else
                Meter(c, PanelX, y - 20, MeterW, MeterH, heat / TorchTop, new Color(1f, 0.6f, 0.3f), (0.85f / TorchTop, (float)CraftGearFixWork.Overheat / TorchTop, FairBand), ((float)CraftGearFixWork.Overheat / TorchTop, 1f, HarmBand));
            if (lastPeak >= 0f && Time.unscaledTime - lastPeakShown < 1.5f)
            {
                float px = PanelX + 1 + (MeterW - 2) * Mathf.Clamp01(lastPeak / TorchTop);
                c.Rect(px - 2, y - 24, px + 2, y - 4, Color.white);
            }
            CraftArt.Label(c, PanelX, y - 38, takes > 0f ? "GREEN: IT FLOWS  RED: IT PITS" : "MORE FLUX: IT CANNOT TAKE YET", takes > 0f ? CraftArt.LabelDim : Fair);
            y -= 70f;
            CraftArt.Label(c, PanelX, y, "FLUX (BRUSH ROUND THE FOOT)", CraftArt.LabelInk);
            Meter(c, PanelX, y - 20, MeterW, MeterH, flux, new Color(0.9f, 0.9f, 0.85f), (LeastFlux(), 1f, GoodBand));
            y -= 50f;
            CraftArt.Label(c, PanelX, y, view.solder >= CraftGearFixWork.SolderHolds ? "JOINT: IT HAS TAKEN" : "JOINT: NOT JOINED YET", view.solder >= CraftGearFixWork.SolderHolds ? Good : CraftArt.LabelInk);
            Meter(c, PanelX, y - 20, MeterW, MeterH, (float)view.solder, new Color(0.9f, 0.8f, 0.4f), ((float)CraftGearFixWork.SolderHolds, 1f, GoodBand));
            y -= 50f;
        }
        CraftArt.Label(c, PanelX, y, view.holds ? "IT HOLDS: DONE FIXES IT ON" : "HOLD", view.holds ? Good : CraftArt.LabelInk);
        Meter(c, PanelX, y - 20, MeterW, MeterH, (float)view.fix, new Color(0.7f, 0.85f, 1f), (0.85f, 1f, GoodBand));
        y -= 46f;
        if (view.hasStone)
            CraftArt.Label(c, PanelX, Mathf.Max(48f, y), view.harm > 0.05 ? (view.harm >= 0.5 ? "THE STONE IS BADLY HURT" : "THE STONE IS HURT") : "THE STONE IS WHOLE", view.harm > 0.05 ? Harm : CraftArt.LabelDim);
    }

    /// <summary>The least heat at which the joint, this fluxed, takes (its flow reaching half); 0 when it never can.</summary>
    private static float TakingHeat(float flux)
    {
        if (CraftJewelry.SolderFlow(1.0, flux, CraftGearFixWork.SolderGap) < CraftGearFixWork.SolderHolds) return 0f;
        double lo = 0.85, hi = 1.0;
        for (int i = 0; i < 20; i++)
        {
            double mid = (lo + hi) * 0.5;
            if (CraftJewelry.SolderFlow(mid, flux, CraftGearFixWork.SolderGap) >= CraftGearFixWork.SolderHolds) hi = mid; else lo = mid;
        }
        return (float)hi;
    }

    /// <summary>The least flux with which the joint can take at all (the solder's reach at the flow point reaching half).</summary>
    private static float LeastFlux()
    {
        for (int k = 0; k <= 20; k++)
            if (CraftJewelry.SolderFlow(1.0, k / 20.0, CraftGearFixWork.SolderGap) >= CraftGearFixWork.SolderHolds)
                return k / 20f;
        return 1f;
    }
}
