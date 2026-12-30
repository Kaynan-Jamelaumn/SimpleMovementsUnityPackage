using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

/// <summary>
/// The butcher's bench (<see cref="CraftStation"/>'s kitchen, <see cref="CraftSausageWork"/>): sausages made by hand from meat and
/// fat - or blood, fat and grain - from the bag, stuffed into cleaned intestines.
/// <list type="bullet">
/// <item><b>Lay it out</b>: each food from the bag as lean, fat, blood or grain, and the intestines as casings; then make it a batch.</item>
/// <item><b>Keep it cold</b>: the mix warms as it is worked and as it sits out (warm fat smears and the sausage turns greasy and
/// crumbly); the cold box chills it back down.</item>
/// <item><b>The grinder</b>: drag round the crank to turn it - the speed you turn it at is the speed it grinds (a hard crank warms
/// and smears the fat). Coarse or fine plate.</item>
/// <item><b>Salt and knead</b>: weigh in the salt, then knead by dragging back and forth over the bowl: salt is what makes the meat
/// bind; too much kneading makes it rubbery.</item>
/// <item><b>Stuff</b>: hold on the stuffer's handle and let go at the pressure you want - loose leaves air, too tight splits the casing.
/// Then twist it into links of the size you choose, and <b>Done</b> takes them off the bench: raw sausages to cook at the hearth.</item>
/// </list>
/// What is laid out stays in the bag until Done; <b>Clear the bench</b> leaves it there.
/// </summary>
public sealed class CraftSausageMode : CraftMode
{
    // the bench: the grinder on the left, the bowl in the middle, the stuffer on the right, the readings top right
    private const float GrinderX = 130f, GrinderY = 250f, CrankR = 62f;
    private const float BowlX = 330f, BowlY = 150f, BowlR = 82f;
    private const float StufferX = 600f, StufferY0 = 44f, StufferY1 = 176f, HandleY = 200f;
    private const float PanelX = 470f, MeterW = 220f, MeterH = 12f;
    /// <summary>
    /// Turns a second of the crank that count as flat out (speed 1): a hand grinder is turned at about a turn a second, and two is
    /// as hard as a hand cranks it (a tuning value).
    /// </summary>
    private const float FullTurnsPerSecond = 2f;
    /// <summary>A pass through the grinder takes at least this many turns of the crank.</summary>
    private const float TurnsForAPass = 2f;
    /// <summary>The stuffer's pressure the hand builds in a second of pressing (0-1 is loose - as tight as it goes): a tuning value.</summary>
    private const float PressurePerSecond = 0.3f;
    /// <summary>A knead stroke is a push this many pixels one way and back.</summary>
    private const float StrokePixels = 26f;
    private static readonly int[] Counts = { 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20 };
    private static readonly int[] ChillMinutes = { 5, 10, 20, 30 };
    private static readonly string[] PartWords = { "Lean meat", "Fat", "Blood", "Grain", "Casings" };

    private readonly List<string> foodIds = new List<string>(), foodNames = new List<string>();
    private readonly List<InventoryItem> bag = new List<InventoryItem>();
    private TMP_Dropdown foodDrop, partDrop, countDrop, chillDrop, plateDrop;
    private UnityEngine.UI.Slider saltSlider, linkSlider;
    private TextMeshProUGUI info;
    private CraftStation watched;
    private CraftKitchenView view;
    private bool viewDirty = true;
    private float listsTimer;
    // the hands
    private bool cranking, kneading, pressing;
    private float crankAngle = Mathf.PI * 0.5f, lastAngle, turned, crankStart, shownSpeed = -1f, shownSpeedAt = -99f;
    private float turnX;
    private int kneadDir, strokes;
    private float pressure, lastPressure = -1f, lastPressureAt = -99f;

    public override string Title => "Butcher's bench";
    public override CraftDiscipline Discipline => CraftDiscipline.Cookery;
    public override bool Available(CraftStation s) => s.HasButchersBench;
    public override string Hint => "Lay out meat and fat (or blood, fat and grain) and cleaned intestines as casings, and make it a batch. Keep it cold; drag round the grinder's crank to grind it; weigh in the salt and knead it (drag back and forth over the bowl); hold the stuffer's handle and let go at the pressure you want; twist it into links. Done takes them off the bench.";
    public override string Busy => cranking ? "turning the crank" : pressing ? "stuffing" : kneading ? "kneading" : null;

    private string FoodChosen => foodIds.Count > 0 && foodDrop != null ? foodIds[Mathf.Clamp(foodDrop.value, 0, foodIds.Count - 1)] : null;
    private bool Begun => view != null && view.begun;

    // ------------------------------------------------------------------ the controls
    public override void Build(RectTransform controls)
    {
        Watch(Station);
        RectTransform r1 = Row(controls);
        Text(r1, "Food", 13f, 40f);
        foodDrop = Drop(r1, new List<string> { "-" }, 0, 240f);
        foodDrop.onValueChanged.AddListener(_ => GuessPart());
        partDrop = Drop(r1, new List<string>(PartWords), 0, 110f);
        var counts = new List<string>();
        foreach (int n in Counts) counts.Add($"{n}");
        countDrop = Drop(r1, counts, 0, 60f);
        Btn(r1, "Lay it out", LayOut, 100f);

        RectTransform r2 = Row(controls);
        Btn(r2, "Make it a batch", () => Step(CraftCookStep.BenchBegin), 140f, UITheme.ButtonStyle.Primary);
        var minutes = new List<string>();
        foreach (int m in ChillMinutes) minutes.Add($"{m} min");
        chillDrop = Drop(r2, minutes, 1, 80f);
        Btn(r2, "Into the cold box", Chill, 140f);
        Btn(r2, "Clear the bench", Clear, 130f);

        RectTransform r3 = Row(controls);
        plateDrop = Drop(r3, new List<string> { "Coarse plate", "Fine plate" }, 0, 120f);
        saltSlider = Slide(r3, "Salt %", 0f, 5f, 1.5f, false, 60f, v => $"{v:0.0} %");
        Btn(r3, "Weigh in the salt", Salt, 140f);

        RectTransform r4 = Row(controls);
        linkSlider = Slide(r4, "Links", (float)CraftSausageWork.MinLink, (float)CraftSausageWork.MaxLink, 0.12f, false, 60f, v => $"{v * 1000f:0} g");
        Btn(r4, "Twist into links", Link, 140f);
        Btn(r4, "Done", () => Step(CraftCookStep.BenchFinish, true), 90f, UITheme.ButtonStyle.Primary);
        if (QuickBench)
        {
            // a test station's quick buttons: the work as a steady hand does it (no hands are checked there)
            RectTransform r5 = Row(controls);
            Btn(r5, "Grind (quick)", () => Grind(0.35f), 120f);
            Btn(r5, "Knead (quick)", () => Knead(20), 120f);
            Btn(r5, "Stuff (quick)", () => Stuff(0.65f), 120f);
        }
        info = InfoRow(controls, 56f);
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
        cranking = kneading = pressing = false;
        strokes = 0;
    }

    private void Watch(CraftStation s)
    {
        if (watched == s)
            return;
        if (watched != null)
            watched.KitchenChanged -= OnKitchen;
        watched = s;
        if (watched != null)
            watched.KitchenChanged += OnKitchen;
        viewDirty = true;
    }

    private void OnKitchen() => viewDirty = true;

    private void LoadView()
    {
        viewDirty = false;
        view = Station != null && ui.Player != null ? Station.KitchenView(ui.Player, 1) : null;
    }

    /// <summary>What in the bag can go on the bench (not what is worn), kept chosen as it was.</summary>
    private void FillLists()
    {
        listsTimer = 1f;
        InventoryManager inv = ui.Player != null ? InventoryManager.For(ui.Player) : null;
        string keep = FoodChosen;
        foodIds.Clear();
        foodNames.Clear();
        if (inv != null)
        {
            inv.GetBagItems(bag);
            foreach (InventoryItem it in bag)
            {
                ItemSO item = it.itemScriptableObject;
                if (item == null || it.isEquipped)
                    continue;
                string id = ItemDatabase.Id(item);
                if (string.IsNullOrEmpty(id) || foodIds.Contains(id) || !CraftStation.KitchenIngredient(item, out _, out CraftFoodProfile f, out _, true))
                    continue;
                bool fits = CraftStation.IsCasing(item) || f.kind == CraftFoodKind.Meat || f.kind == CraftFoodKind.Organ || f.kind == CraftFoodKind.Fat
                            || f.kind == CraftFoodKind.Blood || f.kind == CraftFoodKind.Grain;
                if (!fits)
                    continue;
                foodIds.Add(id);
                foodNames.Add($"{item.Name} ({inv.GetItemCount(item)})");
            }
            bag.Clear();
        }
        bool changed = keep != FoodChosen;
        if (foodDrop != null)
        {
            foodDrop.ClearOptions();
            foodDrop.AddOptions(foodNames.Count > 0 ? new List<string>(foodNames) : new List<string> { "No meat, fat, blood or grain in your bag" });
            int i = keep != null ? foodIds.IndexOf(keep) : -1;
            foodDrop.SetValueWithoutNotify(Mathf.Max(0, i));
            foodDrop.RefreshShownValue();
            if (i < 0) changed = true;
        }
        if (changed) GuessPart();
    }

    /// <summary>The part a food goes in as, guessed from what it is (the cook can choose another).</summary>
    private void GuessPart()
    {
        string id = FoodChosen;
        ItemSO item = id != null ? ItemDatabase.Item(id) : null;
        if (item == null || partDrop == null || !CraftStation.KitchenIngredient(item, out _, out CraftFoodProfile f, out _, true))
            return;
        int part = CraftStation.IsCasing(item) ? 4
            : f.kind == CraftFoodKind.Fat ? (int)CraftSausagePart.Fat
            : f.kind == CraftFoodKind.Blood ? (int)CraftSausagePart.Blood
            : f.kind == CraftFoodKind.Grain ? (int)CraftSausagePart.Grain
            : (int)CraftSausagePart.Lean;
        partDrop.SetValueWithoutNotify(part);
        partDrop.RefreshShownValue();
    }

    private void Show()
    {
        if (info == null)
            return;
        if (view == null)
        {
            info.text = foodIds.Count == 0
                ? "Bring meat and fat (or blood, fat and grain) and cleaned intestines for casings in your bag."
                : "Lay out the meat and fat (or blood, fat and grain) and the casings, then make it a batch.";
            return;
        }
        string next = !view.begun ? "When everything is laid out, make it a batch."
            : view.links > 0 ? "Done takes the links off the bench."
            : view.stuffed > 0 ? "Twist it into links."
            : !view.blood && view.ground == 0 ? "Grind it (drag round the crank)."
            : view.salt == 0 ? "Weigh in the salt and knead it."
            : "Knead it until it binds, then stuff it (hold the stuffer's handle).";
        info.text = string.IsNullOrEmpty(view.said) ? next : $"{view.said} {next}";
    }

    // ------------------------------------------------------------------ the work
    private static CraftRequest Cook(CraftCookStep step) => new CraftRequest(CraftRequestKind.Cook) { i0 = (int)step };

    private void Answered(bool ok, string why)
    {
        LoadView();
        Show();
    }

    private bool BatchUnderWay()
    {
        if (Begun)
            return true;
        ui.Message(view == null ? "Lay out the meat and the casings first." : "Make it a batch first.", true);
        return false;
    }

    private void Step(CraftCookStep step, bool refill = false)
    {
        if (view == null)
        {
            ui.Message("Lay out the meat and the casings first.", true);
            return;
        }
        Send(Cook(step), (ok, _) =>
        {
            LoadView();
            if (refill) FillLists();
            Show();
        });
    }

    private void LayOut()
    {
        string food = FoodChosen;
        if (food == null)
        {
            ui.Message("Bring meat, fat, blood or grain - or intestines for casings - in your bag.", true);
            return;
        }
        CraftRequest r = Cook(CraftCookStep.BenchAdd);
        r.itemId = food;
        r.count = Counts[Mathf.Clamp(countDrop != null ? countDrop.value : 0, 0, Counts.Length - 1)];
        int part = partDrop != null ? partDrop.value : 0;
        r.i1 = part >= 4 ? CraftKitchenSteps.CasingPart : part;
        Send(r, Answered);
    }

    private void Chill()
    {
        if (!BatchUnderWay())
            return;
        if (!Station.HasColdBox)
        {
            ui.Message("There is no cold box here: work quickly.", true);
            return;
        }
        CraftRequest r = Cook(CraftCookStep.Chill);
        r.a = ChillMinutes[Mathf.Clamp(chillDrop != null ? chillDrop.value : 1, 0, ChillMinutes.Length - 1)];
        Send(r, Answered);
    }

    private void Clear()
    {
        if (view == null)
            return;
        if (!Confirm("bench-clear", "Click again to clear the bench (what you laid out stays in your bag; the work on it is lost)."))
            return;
        Leave();
        Send(Cook(CraftCookStep.BenchCancel), Answered);
    }

    private void Salt()
    {
        if (!BatchUnderWay())
            return;
        CraftRequest r = Cook(CraftCookStep.Salt);
        r.a = saltSlider != null ? saltSlider.value : 1.5f;
        Send(r, Answered);
    }

    private void Link()
    {
        if (!BatchUnderWay())
            return;
        CraftRequest r = Cook(CraftCookStep.Link);
        r.a = linkSlider != null ? linkSlider.value : 0.12f;
        Send(r, Answered);
    }

    private void Grind(float speed)
    {
        if (!BatchUnderWay())
            return;
        CraftRequest r = Cook(CraftCookStep.Grind);
        r.i1 = plateDrop != null && plateDrop.value == 1 ? (int)CraftGrindPlate.Fine : (int)CraftGrindPlate.Coarse;
        r.a = Mathf.Clamp01(speed);
        shownSpeed = r.a;
        shownSpeedAt = Time.unscaledTime;
        Send(r, Answered);
    }

    private void Knead(int n)
    {
        if (!BatchUnderWay() || n <= 0)
            return;
        CraftRequest r = Cook(CraftCookStep.Mix);
        r.i1 = Mathf.Clamp(n, 1, 60);
        Send(r, Answered);
    }

    private void Stuff(float p)
    {
        if (!BatchUnderWay())
            return;
        CraftRequest r = Cook(CraftCookStep.Stuff);
        r.a = Mathf.Clamp01(p);
        lastPressure = r.a;
        lastPressureAt = Time.unscaledTime;
        Send(r, Answered);
    }

    public override void Tick(float dt)
    {
        if (pressing && ui.PointerHeld)
            pressure = Mathf.Min(1.1f, pressure + dt * PressurePerSecond);
        if (viewDirty)
        {
            LoadView();
            Show();
        }
        listsTimer -= dt;
        if (listsTimer <= 0f && !cranking && !kneading && !pressing)
            FillLists();
        LiveDraw = cranking || kneading || pressing || Time.unscaledTime - lastPressureAt < 1.5f || Time.unscaledTime - shownSpeedAt < 1.5f;
    }

    public override void Pointer(CraftPointer phase, Vector2 p, bool right, float scroll)
    {
        if (phase == CraftPointer.Cancel || right && phase == CraftPointer.Down)
        {
            if (pressing) ui.Message("You let the stuffer's handle go: nothing was stuffed.");
            Leave();
            return;
        }
        if (phase == CraftPointer.Down)
        {
            if (!Begun)
            {
                ui.Message(view == null ? "Lay out the meat and the casings first." : "Make it a batch first.");
                return;
            }
            float dg = Vector2.Distance(p, new Vector2(GrinderX, GrinderY));
            if (dg >= 22f && dg <= CrankR + 30f)
            {
                cranking = true;
                lastAngle = Mathf.Atan2(p.y - GrinderY, p.x - GrinderX);
                crankAngle = lastAngle;
                turned = 0f;
                crankStart = ui.PointerTime;
                return;
            }
            if (Vector2.Distance(p, new Vector2(BowlX, BowlY)) <= BowlR)
            {
                kneading = true;
                turnX = p.x;
                kneadDir = 0;
                strokes = 0;
                return;
            }
            if (Mathf.Abs(p.x - StufferX) <= 46f && p.y >= HandleY - 18f && p.y <= HandleY + 34f)
            {
                pressing = true;
                pressure = 0f;
            }
            return;
        }
        if (phase == CraftPointer.Drag)
        {
            if (cranking)
            {
                float a = Mathf.Atan2(p.y - GrinderY, p.x - GrinderX);
                float d = Mathf.DeltaAngle(lastAngle * Mathf.Rad2Deg, a * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                turned += d;
                lastAngle = a;
                crankAngle = a;
            }
            else if (kneading)
                KneadSample(p.x);
            return;
        }
        if (phase != CraftPointer.Up)
            return;
        if (cranking)
        {
            cranking = false;
            float turns = Mathf.Abs(turned) / (2f * Mathf.PI);
            float seconds = Mathf.Max(0.2f, ui.PointerTime - crankStart);
            if (turns < TurnsForAPass)
            {
                ui.Message("Turn the crank round and round (drag round it): it takes a couple of turns to feed it through.");
                return;
            }
            Grind(turns / seconds / FullTurnsPerSecond);
        }
        else if (kneading)
        {
            kneading = false;
            int n = strokes;
            strokes = 0;
            if (n > 0) Knead(n);
            else ui.Message("Knead it: drag back and forth over the bowl.");
        }
        else if (pressing)
        {
            pressing = false;
            Stuff(Mathf.Min(1f, pressure));
        }
    }

    /// <summary>A knead stroke is counted each time the hand turns back after a push of <see cref="StrokePixels"/>.</summary>
    private void KneadSample(float x)
    {
        if (kneadDir == 0)
        {
            if (Mathf.Abs(x - turnX) > StrokePixels)
            {
                kneadDir = x > turnX ? 1 : -1;
                turnX = x;
            }
        }
        else if (kneadDir > 0)
        {
            if (x > turnX) turnX = x;
            else if (turnX - x > StrokePixels) { strokes++; kneadDir = -1; turnX = x; }
        }
        else
        {
            if (x < turnX) turnX = x;
            else if (x - turnX > StrokePixels) { strokes++; kneadDir = 1; turnX = x; }
        }
    }

    // ------------------------------------------------------------------ drawing
    private static readonly Color Lean = new Color(0.72f, 0.3f, 0.3f);
    private static readonly Color BloodMix = new Color(0.32f, 0.05f, 0.07f);

    public override void Draw(CraftPixels c)
    {
        c.Rect(20, 20, 708, 392, new Color(0.3f, 0.21f, 0.13f)); // the bench's top
        DrawGrinder(c);
        DrawBowl(c);
        DrawStuffer(c);
        if (Station != null && Station.HasColdBox)
        {
            c.Rect(34, 34, 124, 104, new Color(0.55f, 0.65f, 0.75f));
            c.Frame(34, 34, 124, 104, CraftArt.Outline, 2f);
            CraftArt.Label(c, 42, 64, "COLD BOX", CraftArt.LabelInk);
        }
        DrawPanel(c);
    }

    private void DrawGrinder(CraftPixels c)
    {
        // the hopper, the body, the spout and the crank
        c.Rect(GrinderX - 30f, GrinderY + 26f, GrinderX + 30f, GrinderY + 70f, Iron);
        c.Disc(GrinderX, GrinderY, 30f, Iron);
        c.Rect(GrinderX + 20f, GrinderY - 12f, GrinderX + 74f, GrinderY + 12f, Iron);
        c.Disc(GrinderX + 78f, GrinderY, 13f, plateDrop != null && plateDrop.value == 1 ? new Color(0.5f, 0.5f, 0.55f) : new Color(0.4f, 0.4f, 0.44f));
        float hx = GrinderX + Mathf.Cos(crankAngle) * CrankR, hy = GrinderY + Mathf.Sin(crankAngle) * CrankR;
        c.Line(GrinderX, GrinderY, hx, hy, new Color(0.45f, 0.45f, 0.48f), 5f);
        c.Disc(hx, hy, 9f, Wood);
        c.Ring(GrinderX, GrinderY, CrankR, 1f, new Color(1f, 1f, 1f, cranking ? 0.35f : 0.12f));
        if (view != null && view.ground > 0)
            c.Disc(GrinderX + 92f, GrinderY - 40f, 16f + 4f * view.passes, view.blood ? BloodMix : Lean); // what came through
        CraftArt.Label(c, GrinderX - 44f, GrinderY + 82f, cranking ? "TURNING" : "GRINDER (DRAG ROUND)", cranking ? Mark : CraftArt.LabelDim);
    }

    private void DrawBowl(CraftPixels c)
    {
        c.Disc(BowlX, BowlY, BowlR, new Color(0.62f, 0.6f, 0.56f));
        c.Disc(BowlX, BowlY, BowlR - 8f, new Color(0.36f, 0.34f, 0.32f));
        if (view != null && view.batch > 0)
        {
            float full = Mathf.Clamp01(view.batch / 10f / 6f);
            Color mix = view.blood ? BloodMix : view.ground > 0 ? Color.Lerp(Lean, new Color(0.85f, 0.6f, 0.58f), 0.25f) : Lean;
            c.Disc(BowlX, BowlY, (BowlR - 14f) * (0.45f + 0.55f * full), mix);
            if (view.kneads > 0)
                for (int i = 0; i < Mathf.Min(6, 1 + view.kneads / 10); i++)
                    c.Line(BowlX - 40f + i * 14f, BowlY - 30f, BowlX - 20f + i * 14f, BowlY + 30f, new Color(1f, 1f, 1f, 0.15f), 2f);
        }
        CraftArt.Label(c, BowlX - 70f, BowlY - BowlR - 14f, kneading ? $"KNEADING: {strokes}" : "BOWL (DRAG BACK AND FORTH)", kneading ? Mark : CraftArt.LabelDim);
    }

    private void DrawStuffer(CraftPixels c)
    {
        c.Rect(StufferX - 26f, StufferY0, StufferX + 26f, StufferY1, Iron);
        float push = pressing ? Mathf.Clamp01(pressure) * 40f : 0f;
        c.Rect(StufferX - 4f, StufferY1, StufferX + 4f, HandleY - push, new Color(0.5f, 0.5f, 0.52f));
        c.Rect(StufferX - 40f, HandleY - push, StufferX + 40f, HandleY + 10f - push, Wood); // the handle
        c.Rect(StufferX - 60f, StufferY0 + 14f, StufferX - 26f, StufferY0 + 22f, Iron); // the nozzle
        if (view != null && view.stuffed > 0)
        {
            // the filled casing coiled on the bench, twisted where it is linked
            float len = Mathf.Min(300f, 40f + view.stuffed * 6f);
            float x0 = StufferX - 60f - len;
            c.Rect(x0, StufferY0 + 10f, StufferX - 60f, StufferY0 + 26f, view.blood ? BloodMix : new Color(0.84f, 0.55f, 0.5f));
            int links = Mathf.Min(40, view.links);
            for (int i = 1; i < links; i++)
            {
                float lx = x0 + len * i / links;
                c.Rect(lx - 1f, StufferY0 + 8f, lx + 1f, StufferY0 + 28f, new Color(0.3f, 0.15f, 0.12f));
            }
        }
        CraftArt.Label(c, StufferX - 60f, HandleY + 22f, pressing ? "PRESSING: LET GO" : "STUFFER (HOLD)", pressing ? Mark : CraftArt.LabelDim);
    }

    private void DrawPanel(CraftPixels c)
    {
        c.Rect(PanelX - 8f, 214f, 708f, 392f, new Color(0.18f, 0.16f, 0.14f));
        float y = 374f;
        if (view == null)
        {
            CraftArt.Label(c, PanelX, y, "LAY OUT THE MEAT AND CASINGS", CraftArt.LabelDim);
            return;
        }
        string mix = view.mixT > -1000 ? $"MIX: {view.mixT} °C, {view.feel}" : $"MIX: {view.feel}";
        CraftArt.Label(c, PanelX, y, Upper(mix, 27), view.mixT > 10 || view.feel.Contains("warm") ? Harm : CraftArt.LabelInk);
        y -= 20f;
        CraftArt.Label(c, PanelX, y, $"BATCH {view.batch / 10f:0.0} KG   CASINGS {view.casings} ({view.casings * CraftSausageWork.CasingKg:0} KG)", CraftArt.LabelDim);
        y -= 20f;
        if (view.begun)
        {
            string ground = view.blood ? "STIRRED, NOT GROUND" : view.ground == 0 ? "NOT GROUND" : $"GROUND {(view.ground == 2 ? "FINE" : "COARSE")} ×{view.passes}";
            CraftArt.Label(c, PanelX, y, ground, CraftArt.LabelDim);
            y -= 20f;
            CraftArt.Label(c, PanelX, y, $"SALT {view.salt / 10f:0.0} %   KNEADED {view.kneads}", CraftArt.LabelDim);
            y -= 20f;
            if (view.stuffed > 0)
            {
                CraftArt.Label(c, PanelX, y, $"STUFFED {view.stuffed / 10f:0.0} KG   LINKS {view.links}", CraftArt.LabelInk);
                y -= 20f;
            }
        }
        // the stuffer's pressure as the hand builds it: loose, firm and even, tight, split (the bench's own bounds)
        CraftArt.Label(c, PanelX, y, pressing ? "PRESSURE: LET GO TO STUFF" : "PRESSURE (HOLD THE STUFFER)", pressing ? Mark : CraftArt.LabelInk);
        Meter(c, PanelX, y - 18f, MeterW, MeterH, Mathf.Clamp01(pressing ? pressure : Math.Max(0f, lastPressure)), new Color(0.9f, 0.8f, 0.7f),
            (0f, 0.45f, FairBand), (0.45f, 0.8f, GoodBand), (0.8f, 0.9f, FairBand), (0.9f, 1f, HarmBand));
        y -= 38f;
        if (cranking || Time.unscaledTime - shownSpeedAt < 1.5f)
        {
            float turns = Mathf.Abs(turned) / (2f * Mathf.PI);
            float speed = cranking ? turns / Mathf.Max(0.2f, ui.PointerTime - crankStart) / FullTurnsPerSecond : shownSpeed;
            CraftArt.Label(c, PanelX, y, cranking ? $"CRANK: {turns:0.0} TURNS" : "CRANK", CraftArt.LabelInk);
            Meter(c, PanelX, y - 18f, MeterW, MeterH, Mathf.Clamp01(speed), new Color(0.75f, 0.75f, 0.8f), (0f, 0.5f, GoodBand), (0.5f, 1f, FairBand));
            y -= 38f;
        }
        // what is laid out
        foreach (CraftKitchenPieceView p in view.pieces)
        {
            if (y < 226f) break;
            string part = p.part == CraftKitchenSteps.CasingPart ? "CASING" : PartWords[Mathf.Clamp(p.part, 0, 3)].ToUpperInvariant();
            CraftArt.Label(c, PanelX, y, Upper($"{part}: {p.name} ×{p.count}", 27), CraftArt.LabelDim);
            y -= 16f;
        }
    }

    private static string Upper(string s, int chars)
    {
        s = (s ?? "").ToUpperInvariant();
        return s.Length > chars ? s.Substring(0, chars - 1) + "." : s;
    }
}
