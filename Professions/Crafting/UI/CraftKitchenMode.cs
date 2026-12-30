using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

/// <summary>
/// The hearth (<see cref="CraftStation"/>'s kitchen, <see cref="CraftHearthWork"/>): a pan, a grill or a pot hung over a wood
/// fire, and food from the bag cooked on it by hand.
/// <list type="bullet">
/// <item><b>The fire</b>: lay wood on it an armful at a time, and raise or lower the vessel on its hook (the wheel over the vessel,
/// or the buttons) - low over the embers it sears, high it barely warms.</item>
/// <item><b>The food</b>: choose it from the bag, how many and how it is cut, and lay it on. Click a piece to pick it: drag it up
/// to turn it over, onto the board to rest it (and back onto the vessel). Press it to feel how done it is (as finely as your
/// Cookery practice tells), cut it open to look inside, serve it when you judge it ready. Flick a drop of water on the vessel to
/// tell its heat by how it spits.</item>
/// <item><b>The pot</b>: water, the lid, stirring (or it catches on the bottom), skimming and draining; served whole as stew, soup,
/// broth or porridge - or, with milk and a splash of something sour, strained into fresh cheese.</item>
/// <item><b>Seasoning and tasting</b>: salt or dripping from the kitchen's own jars, or a seasoning from the bag (herbs, spices, honey,
/// vinegar, milk), on the piece picked or - with none picked - the whole pot (on a pan or a grill, everything on it). Taste it to be
/// told what it wants; an expert salts it to taste in one go. What the cook hears, smells and sees is told under the controls, as
/// finely as their practice notices; the cookbook keeps the dishes served and the feats done.</item>
/// <item><b>Eggs</b>: boiled whole in the pot, cracked into the pan or the pot, or beaten - stirred as they set they scramble, left
/// they make an omelette. A cover on the pan sets the top of an egg.</item>
/// <item>The fat run out can be poured off by the jar. <b>Take all off</b> stops: what was not served is still raw in the bag.</item>
/// </list>
/// Nothing is shown that a cook could not see or measure: temperatures only with a thermometer at the station.
/// </summary>
public sealed class CraftKitchenMode : CraftMode
{
    // the hearth: the bed of embers along the bottom, the vessel on its hook above it, the readings and the board on the right
    private const float FireX0 = 70f, FireX1 = 410f, FireY0 = 34f, FireY1 = 58f;
    private const float VesselX0 = 110f, VesselX1 = 370f, PotInset = 26f, PotDepth = 104f;
    private const float HookX = 240f, TopY = 388f, NotchX = 52f;
    private const float PanelX = 472f, MeterW = 220f, MeterH = 12f;
    private const float BoardX0 = 466f, BoardX1 = 704f, BoardY0 = 30f, BoardY1 = 84f;
    /// <summary>One notch of the pot hook (a trammel's notches are a few centimetres apart): 5 cm.</summary>
    private const float Notch = 0.05f;
    /// <summary>The hook is moved at most this often, seconds: notches turned meanwhile add up.</summary>
    private const float HangEvery = 0.4f;
    /// <summary>Pixels a centimetre of hook is drawn as.</summary>
    private const float PixelsPerMetre = 440f;
    private static readonly int[] Counts = { 1, 2, 3, 4, 5, 6, 8, 10, 12, 16, 20 };
    private static readonly float[] Litres = { 0.5f, 1f, 2f, 4f };
    /// <summary>How food is cut, as the cut list shows it (the order of <see cref="CraftCut"/> is not the list's: links are a sausage's).</summary>
    private static readonly CraftCut[] Cuts = { CraftCut.Whole, CraftCut.Thick, CraftCut.Slices, CraftCut.Thin, CraftCut.Diced, CraftCut.Cracked, CraftCut.Beaten };
    private static readonly string[] CutNames = { "Whole", "Thick", "Slices", "Thin", "Diced", "Cracked (egg)", "Beaten (egg)" };
    /// <summary>Seasoning amounts, grams (millilitres of what pours): a pinch to a litre of milk.</summary>
    private static readonly float[] Grams = { 0.5f, 1f, 2f, 5f, 10f, 25f, 50f, 100f, 250f, 500f, 1000f };
    /// <summary>A seasoning list entry that is not an item from the bag: the kitchen's own, or what is open in the spice box.</summary>
    private const string NotAnItem = "|";
    private static readonly List<Vector2> tri = new List<Vector2>(3);

    private readonly List<string> foodIds = new List<string>(), foodNames = new List<string>(), fuelIds = new List<string>();
    private readonly List<string> seasonIds = new List<string>(), seasonNames = new List<string>();
    private readonly List<InventoryItem> bag = new List<InventoryItem>();
    private readonly List<Rect> rects = new List<Rect>();
    private TMP_Dropdown vesselDrop, foodDrop, countDrop, cutDrop, fuelDrop, waterDrop, seasonDrop, amountDrop;
    private bool showBook;
    private TextMeshProUGUI info;
    private CraftStation watched;
    private CraftKitchenView view;
    private bool viewDirty = true;
    private int picked = -1, dragging = -1;
    private Vector2 dragFrom;
    private float listsTimer, hangTimer, pendingHeight = -1f;

    public override string Title => "Hearth";
    public override CraftDiscipline Discipline => CraftDiscipline.Cookery;
    public override bool Available(CraftStation s) => s.IsKitchen;
    public override string Hint => "Hang a pan, a grill or a pot over the fire, lay wood, and lay food from your bag on it. Click a piece to pick it; drag it up to turn it, onto the board to rest it. The wheel over the vessel raises or lowers it. Press a piece to feel how done it is, or cut it open - and serve it when you judge it ready. Season and taste the piece picked, or (click beside the pieces to pick none) the whole pot.";
    public override string Kept => view != null ? "Your food is still on the fire: it keeps cooking (and can burn) until you come back and take it off." : null;

    private string FoodChosen => foodIds.Count > 0 && foodDrop != null ? foodIds[Mathf.Clamp(foodDrop.value, 0, foodIds.Count - 1)] : null;
    private string SeasonChosen => seasonIds.Count > 0 && seasonDrop != null ? seasonIds[Mathf.Clamp(seasonDrop.value, 0, seasonIds.Count - 1)] : null;
    /// <summary>What a seasoning or tasting goes to: the piece picked, or the whole pot.</summary>
    private int Target => view != null && picked >= 0 && picked < view.pieces.Count ? picked : CraftKitchenSteps.WholePot;
    private float HeightNow => pendingHeight >= 0f ? pendingHeight : view != null ? view.height / 100f : 0.2f;
    private float VesselY => 80f + (HeightNow - (float)CraftHearthWork.LowestHang) * PixelsPerMetre;
    private static float NotchY(float metres) => 80f + (metres - (float)CraftHearthWork.LowestHang) * PixelsPerMetre;

    // ------------------------------------------------------------------ the controls
    public override void Build(RectTransform controls)
    {
        Watch(Station);
        RectTransform r1 = Row(controls);
        vesselDrop = Drop(r1, new List<string> { "Pan", "Grill", "Pot" }, 0, 90f);
        Btn(r1, "Hang it over the fire", Begin, 170f);
        Btn(r1, "Raise", () => Hang(Notch), 70f);
        Btn(r1, "Lower", () => Hang(-Notch), 70f);
        Btn(r1, "Take all off", Stop, 110f);

        RectTransform r2 = Row(controls);
        Text(r2, "Food", 13f, 40f);
        foodDrop = Drop(r2, new List<string> { "-" }, 0, 250f);
        var counts = new List<string>();
        foreach (int n in Counts) counts.Add(n == 1 ? "1" : $"{n}");
        countDrop = Drop(r2, counts, 0, 60f);
        cutDrop = Drop(r2, new List<string>(CutNames), 0, 110f);
        Btn(r2, "Lay it on", Place, 100f, UITheme.ButtonStyle.Primary);

        RectTransform r3 = Row(controls);
        fuelDrop = FuelDrop(r3, fuelIds, 200f);
        Btn(r3, "Add wood", AddWood, 100f);
        Btn(r3, "Flick water", () => Step(CraftCookStep.Drop), 110f);
        Btn(r3, "Pour off the fat", () => Serve(CraftCookStep.ServeFat), 140f);

        RectTransform r4 = Row(controls);
        Btn(r4, "Lid on / off", Lid, 110f);
        waterDrop = Drop(r4, new List<string> { "0.5 litre", "1 litre", "2 litres", "4 litres" }, 1, 100f);
        Btn(r4, "Pour water", PourWater, 100f);
        Btn(r4, "Stir", () => Step(CraftCookStep.Stir), 70f);
        Btn(r4, "Serve the pot", () => Serve(CraftCookStep.ServePot), 130f, UITheme.ButtonStyle.Primary);

        RectTransform r5 = Row(controls);
        Btn(r5, "Turn", () => PieceStep(CraftCookStep.Flip), 70f);
        Btn(r5, "Press", () => PieceStep(CraftCookStep.Poke), 70f);
        Btn(r5, "Cut open", () => PieceStep(CraftCookStep.CutOpen), 90f);
        Btn(r5, "Rest / back on", () => PieceStep(CraftCookStep.Rest), 120f);
        Btn(r5, "Serve it", () => Serve(CraftCookStep.ServePiece), 100f, UITheme.ButtonStyle.Primary);

        RectTransform r6 = Row(controls);
        Text(r6, "Season", 13f, 52f);
        seasonDrop = Drop(r6, new List<string> { "-" }, 0, 210f);
        var grams = new List<string>();
        foreach (float g in Grams) grams.Add(g < 1f ? "½ g/ml" : g >= 1000f ? "1 litre" : $"{g:0} g/ml");
        amountDrop = Drop(r6, grams, 1, 90f);
        Btn(r6, "Season it", Season, 90f);
        Btn(r6, "Taste", () => PieceOrPot(CraftCookStep.Taste), 70f);
        Btn(r6, "Salt to taste", () => PieceOrPot(CraftCookStep.SeasonToTaste), 110f);

        RectTransform r7 = Row(controls);
        Btn(r7, "Skim", () => Step(CraftCookStep.Skim), 70f);
        Btn(r7, "Drain", () => Step(CraftCookStep.Drain), 70f);
        Btn(r7, "Cookbook", ToggleBook, 100f);
        info = InfoRow(controls, 96f);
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
        dragging = -1;
    }

    /// <summary>The station whose word on this player's cooking is followed (the window can show another station later).</summary>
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
        view = Station != null && ui.Player != null ? Station.KitchenView(ui.Player, 0) : null;
        if (view == null || picked >= view.pieces.Count)
            picked = -1;
        if (view == null)
            pendingHeight = -1f;
    }

    /// <summary>What in the bag can be cooked (not what is worn), each with how many there are, kept chosen as it was.</summary>
    private void FillLists()
    {
        listsTimer = 1f;
        InventoryManager inv = ui.Player != null ? InventoryManager.For(ui.Player) : null;
        string keep = FoodChosen, keepSeason = SeasonChosen;
        foodIds.Clear();
        foodNames.Clear();
        seasonIds.Clear();
        seasonNames.Clear();
        if (Station != null && Station.HasLarder)
        {
            seasonIds.Add(NotAnItem + CraftSeasonings.Salt);
            seasonNames.Add("Salt (the kitchen's)");
            seasonIds.Add(NotAnItem + CraftSeasonings.Dripping);
            seasonNames.Add("Dripping (the kitchen's)");
        }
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
                CraftSeasoning seasoning = seasonIds.Contains(id) ? null : CraftStation.SeasoningOf(item);
                if (seasoning != null && !seasoning.poison) // a poison is not offered: the kitchen refuses it anyway
                {
                    seasonIds.Add(id);
                    seasonNames.Add($"{item.Name} ({inv.GetItemCount(item)})");
                }
                if (foodIds.Contains(id) || !CraftStation.KitchenIngredient(item, out _, out _, out _))
                    continue;
                foodIds.Add(id);
                foodNames.Add($"{item.Name} ({inv.GetItemCount(item)})");
            }
            bag.Clear();
        }
        // what is open in the spice box is at hand even when the bag has no more of it
        if (view != null)
            foreach (KeyValuePair<string, int> jar in view.box)
            {
                string key = NotAnItem + jar.Key;
                if (seasonIds.Contains(key)) continue;
                CraftSeasoning sea = CraftSeasonings.Get(jar.Key);
                if (sea == null) continue;
                seasonIds.Add(key);
                seasonNames.Add($"{Capital(sea.name)} (open, {CraftFlavour.Amount(jar.Value / 10.0, sea)})");
            }
        Fill(foodDrop, foodIds, foodNames, keep, "No food in your bag to cook");
        Fill(seasonDrop, seasonIds, seasonNames, keepSeason, "No seasoning at hand");
        RefreshCounts(fuelDrop, fuelIds);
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

    /// <summary>The words under the controls: what the last step showed, and what happened on the fire since.</summary>
    private void Show()
    {
        if (info == null)
            return;
        if (showBook)
        {
            CraftKnowledge k = CraftKnowledge.Local;
            info.text = "<b>Your cookbook</b>\n" + string.Join("\n", CraftCookbook.Describe(k != null ? k.Data.kitchen : null, 4));
            return;
        }
        if (view == null)
        {
            info.text = foodIds.Count == 0
                ? "Bring food in your bag: meat, fat, offal, blood or bones from a carcass, or crops from the field."
                : "Choose a pan, a grill or a pot and hang it over the fire; then lay wood on and light it.";
            return;
        }
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(view.said)) sb.Append(view.said);
        foreach (string e in view.events)
        {
            if (string.IsNullOrEmpty(e) || e == view.said) continue;
            if (sb.Length > 0) sb.Append("  ");
            sb.Append(e);
        }
        if (sb.Length == 0)
            sb.Append(view.pieces.Count == 0 ? "Lay food from your bag on it." : view.fire == 0 && view.wood == 0 ? "The fire is out: lay wood on it." : "");
        // what the cook notices, the most pressing first, as finely as their practice tells
        int told = 0;
        foreach (CraftSense cue in view.senses)
        {
            if (cue == null || string.IsNullOrEmpty(cue.text) || told >= 3) continue;
            told++;
            sb.Append('\n').Append(cue.urgency >= 2 ? $"<b>{cue.text}</b>" : cue.text);
        }
        if (view.box.Count > 0)
        {
            sb.Append("\nIn your spice box: ");
            for (int i = 0; i < view.box.Count; i++)
            {
                CraftSeasoning sea = CraftSeasonings.Get(view.box[i].Key);
                if (i > 0) sb.Append(", ");
                sb.Append(sea != null ? $"{sea.name} {CraftFlavour.Amount(view.box[i].Value / 10.0, sea)}" : view.box[i].Key);
            }
            sb.Append('.');
        }
        info.text = sb.ToString();
    }

    // ------------------------------------------------------------------ the work
    private static CraftRequest Cook(CraftCookStep step) => new CraftRequest(CraftRequestKind.Cook) { i0 = (int)step };

    private void Answered(bool ok, string why)
    {
        LoadView();
        Show();
    }

    private bool HaveVessel()
    {
        if (view != null)
            return true;
        ui.Message("Hang a pan, a grill or a pot over the hearth first.", true);
        return false;
    }

    private void Step(CraftCookStep step)
    {
        if (HaveVessel())
            Send(Cook(step), Answered);
    }

    private void Begin()
    {
        if (view != null)
        {
            ui.Message("Your vessel is on the fire already: take it all off first to change it.", true);
            return;
        }
        CraftRequest r = Cook(CraftCookStep.Begin);
        r.i1 = vesselDrop != null ? Mathf.Clamp(vesselDrop.value, 0, 2) : 0;
        Send(r, Answered);
    }

    /// <summary>The hook a notch up or down: it goes to the station a moment later, with any more notches turned meanwhile.</summary>
    private void Hang(float delta)
    {
        if (!HaveVessel())
            return;
        pendingHeight = Mathf.Clamp(HeightNow + delta, (float)CraftHearthWork.LowestHang, (float)CraftHearthWork.HighestHang);
    }

    private void Place()
    {
        if (!HaveVessel())
            return;
        string food = FoodChosen;
        if (food == null)
        {
            ui.Message("Bring food in your bag.", true);
            return;
        }
        CraftRequest r = Cook(CraftCookStep.Place);
        r.itemId = food;
        r.count = Counts[Mathf.Clamp(countDrop != null ? countDrop.value : 0, 0, Counts.Length - 1)];
        r.i1 = (int)Cuts[cutDrop != null ? Mathf.Clamp(cutDrop.value, 0, Cuts.Length - 1) : 0];
        Send(r, (ok, _) =>
        {
            LoadView();
            FillLists();
            Show();
        });
    }

    private void AddWood()
    {
        if (!HaveVessel())
            return;
        CraftRequest r = Cook(CraftCookStep.Wood);
        r.id = fuelIds.Count > 0 && fuelDrop != null ? fuelIds[Mathf.Clamp(fuelDrop.value, 0, fuelIds.Count - 1)] : "";
        Send(r, (ok, _) =>
        {
            LoadView();
            RefreshCounts(fuelDrop, fuelIds);
            Show();
        });
    }

    private void Lid()
    {
        if (!HaveVessel())
            return;
        CraftRequest r = Cook(CraftCookStep.Lid);
        r.flag = !view.lid;
        Send(r, Answered);
    }

    /// <summary>The seasoning chosen, as much as is chosen, on the piece picked (or the whole pot).</summary>
    private void Season()
    {
        if (!HaveVessel())
            return;
        string chosen = SeasonChosen;
        if (chosen == null)
        {
            ui.Message("Bring salt, herbs, spices, honey, vinegar or milk in your bag to season with.", true);
            return;
        }
        CraftRequest r = Cook(CraftCookStep.Season);
        if (chosen.StartsWith(NotAnItem, StringComparison.Ordinal)) r.id = chosen.Substring(NotAnItem.Length);
        else r.itemId = chosen;
        r.a = Grams[Mathf.Clamp(amountDrop != null ? amountDrop.value : 1, 0, Grams.Length - 1)];
        r.i1 = Target;
        Send(r, (ok, _) =>
        {
            LoadView();
            FillLists();
            Show();
        });
    }

    /// <summary>A step on the piece picked, or on the whole pot when none is (tasting, salting to taste).</summary>
    private void PieceOrPot(CraftCookStep step)
    {
        if (!HaveVessel())
            return;
        CraftRequest r = Cook(step);
        r.i1 = Target;
        Send(r, Answered);
    }

    private void ToggleBook()
    {
        showBook = !showBook;
        Show();
    }

    private static string Capital(string s) => string.IsNullOrEmpty(s) ? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);

    private void PourWater()
    {
        if (!HaveVessel())
            return;
        CraftRequest r = Cook(CraftCookStep.Water);
        r.a = Litres[Mathf.Clamp(waterDrop != null ? waterDrop.value : 1, 0, Litres.Length - 1)];
        Send(r, Answered);
    }

    /// <summary>A step on one piece: the one picked (<paramref name="index"/> -1), or the one given.</summary>
    private void PieceStep(CraftCookStep step, int index = -1)
    {
        if (!HaveVessel())
            return;
        if (index < 0) index = picked;
        if (index < 0 || index >= view.pieces.Count)
        {
            ui.Message("Click a piece on the fire to pick it first.", true);
            return;
        }
        CraftRequest r = Cook(step);
        r.i1 = index;
        Send(r, (ok, _) =>
        {
            if (ok && step == CraftCookStep.ServePiece) picked = -1; // the pieces after it move up
            LoadView();
            if (step == CraftCookStep.ServePiece) FillLists();
            Show();
        });
    }

    private void Serve(CraftCookStep step)
    {
        if (!HaveVessel())
            return;
        if (step == CraftCookStep.ServePiece)
        {
            PieceStep(step);
            return;
        }
        Send(Cook(step), (ok, _) =>
        {
            if (ok && step == CraftCookStep.ServePot) picked = -1;
            LoadView();
            FillLists();
            Show();
        });
    }

    private void Stop()
    {
        if (view == null)
            return;
        if (!Confirm("kitchen-stop", "Click again to take everything off the fire (what was not served stays raw in your bag)."))
            return;
        Send(Cook(CraftCookStep.Cancel), (ok, _) =>
        {
            picked = -1;
            LoadView();
            FillLists();
            Show();
        });
    }

    public override void Tick(float dt)
    {
        hangTimer -= dt;
        if (pendingHeight >= 0f && hangTimer <= 0f && view != null)
        {
            CraftRequest r = Cook(CraftCookStep.Hang);
            r.a = pendingHeight;
            hangTimer = HangEvery;
            float sent = pendingHeight;
            Send(r, (ok, _) =>
            {
                if (Mathf.Abs(pendingHeight - sent) < 1e-4f) pendingHeight = -1f; // nothing turned since: the station's word stands
                LoadView();
                Show();
            });
        }
        if (viewDirty)
        {
            LoadView();
            Show();
        }
        listsTimer -= dt;
        if (listsTimer <= 0f && dragging < 0)
            FillLists(); // what the bag holds changes from elsewhere too
        LiveDraw = view != null && (view.fire > 0 || dragging >= 0 || view.boiling || view.smoking);
    }

    public override void Pointer(CraftPointer phase, Vector2 p, bool right, float scroll)
    {
        if (phase == CraftPointer.Cancel || right && phase == CraftPointer.Down)
        {
            dragging = -1;
            return;
        }
        if (view == null)
        {
            if (phase == CraftPointer.Down) ui.Message("Hang a pan, a grill or a pot over the hearth first.");
            return;
        }
        Layout();
        if (phase == CraftPointer.Scroll)
        {
            if (OverVessel(p) || p.x <= NotchX + 20f) Hang(scroll > 0 ? Notch : -Notch);
            return;
        }
        if (phase == CraftPointer.Down)
        {
            int i = PieceAt(p);
            if (i >= 0)
            {
                picked = i;
                dragging = i;
                dragFrom = p;
            }
            else if (picked >= 0)
            {
                picked = -1; // none picked: seasoning and tasting go to the whole pot
                Show();
            }
            return;
        }
        if (phase != CraftPointer.Up || dragging < 0)
            return;
        int index = dragging;
        dragging = -1;
        if (index >= view.pieces.Count)
            return;
        Vector2 d = p - dragFrom;
        bool resting = view.pieces[index].resting, onBoard = InBoard(p);
        if (!resting && onBoard || resting && OverVessel(p))
            PieceStep(CraftCookStep.Rest, index); // onto the board, or back on the heat
        else if (!resting && d.y > 26f && Mathf.Abs(d.x) < 70f)
            PieceStep(CraftCookStep.Flip, index); // lifted and turned over
    }

    // ------------------------------------------------------------------ where things are
    /// <summary>Where each piece is drawn: on the vessel (in the pot), or on the board when it rests.</summary>
    private void Layout()
    {
        rects.Clear();
        if (view == null)
            return;
        int onHeat = 0, resting = 0;
        foreach (CraftKitchenPieceView p in view.pieces)
        {
            if (p.resting) resting++;
            else onHeat++;
        }
        bool pot = view.vessel == CraftCookVessel.Pot;
        float x0 = pot ? VesselX0 + PotInset + 6f : VesselX0 + 8f, x1 = pot ? VesselX1 - PotInset - 6f : VesselX1 - 8f;
        int perRow = pot ? 4 : 6;
        float w = Mathf.Min(56f, (x1 - x0) / Mathf.Max(1, Mathf.Min(perRow, onHeat)) - 6f);
        float h = pot ? 18f : 20f;
        float y = VesselY;
        float baseY = pot ? y + 8f : view.vessel == CraftCookVessel.Grill ? y + 6f : y + 12f;
        float bw = Mathf.Min(40f, (BoardX1 - BoardX0 - 16f) / Mathf.Max(1, resting) - 4f);
        int iHeat = 0, iRest = 0;
        foreach (CraftKitchenPieceView p in view.pieces)
        {
            if (p.resting)
            {
                rects.Add(new Rect(BoardX0 + 8f + iRest * (bw + 4f), BoardY0 + 12f, bw, 22f));
                iRest++;
            }
            else
            {
                int row = iHeat / perRow, col = iHeat % perRow;
                rects.Add(new Rect(x0 + col * (w + 6f), baseY + row * (h + 4f), w, h));
                iHeat++;
            }
        }
    }

    private int PieceAt(Vector2 p)
    {
        for (int i = rects.Count - 1; i >= 0; i--)
        {
            Rect r = rects[i];
            if (p.x >= r.xMin - 3f && p.x <= r.xMax + 3f && p.y >= r.yMin - 3f && p.y <= r.yMax + 3f)
                return i;
        }
        return -1;
    }

    private bool OverVessel(Vector2 p)
    {
        float y = VesselY;
        float top = view != null && view.vessel == CraftCookVessel.Pot ? y + PotDepth + 12f : y + 50f;
        return p.x >= VesselX0 - 12f && p.x <= VesselX1 + 80f && p.y >= y - 12f && p.y <= top;
    }

    private static bool InBoard(Vector2 p) => p.x >= BoardX0 && p.x <= BoardX1 && p.y >= BoardY0 && p.y <= BoardY1 + 8f;

    // ------------------------------------------------------------------ drawing
    public override void Draw(CraftPixels c)
    {
        bool dark = ui.Dark;
        c.Rect(20, 20, 708, 392, new Color(0.13f, 0.12f, 0.11f)); // the hearth's stones
        DrawFire(c, dark);
        c.Rect(BoardX0, BoardY0, BoardX1, BoardY1, Wood);
        CraftArt.Label(c, BoardX0 + 8f, BoardY1 - 14f, "BOARD (RESTING)", CraftArt.LabelDim);
        if (view == null)
        {
            CraftArt.Label(c, 70, 300, "HANG A PAN, A GRILL OR A POT OVER THE FIRE", CraftArt.LabelDim);
            return;
        }
        Layout();
        DrawHook(c);
        DrawVessel(c);
        DrawPieces(c);
        DrawPanel(c);
    }

    private void DrawFire(CraftPixels c, bool dark)
    {
        float level = view != null ? view.fire / 100f : 0f;
        c.Rect(FireX0 - 24f, 22f, FireX1 + 24f, FireY0, new Color(0.21f, 0.19f, 0.17f)); // the hearth's floor
        // the bed of embers, as hot as the fire burns (the same curve the hearth's heat follows)
        double embers = 20 + (CraftKitchenFire.HottestEmbers - 20) * Math.Pow(level, 0.8);
        Color glow = CraftArt.Heat(embers, dark, out float k);
        c.Rect(FireX0, FireY0, FireX1, FireY1, Color.Lerp(new Color(0.11f, 0.09f, 0.08f), glow, Mathf.Clamp01(k)));
        // the wood laid on: a log for each half armful
        float kg = view != null ? view.wood / 10f : 0f;
        int logs = Mathf.Min(10, Mathf.CeilToInt(kg / (float)CraftKitchenFire.Armful * 2f));
        for (int i = 0; i < logs; i++)
        {
            float x = FireX0 + 18f + (i % 5) * 62f + (i / 5) * 28f, y = FireY1 - 4f + (i / 5) * 9f;
            c.Rect(x, y, x + 52f, y + 9f, new Color(0.3f, 0.2f, 0.12f));
            c.Disc(x + 52f, y + 4.5f, 4.5f, new Color(0.56f, 0.43f, 0.28f)); // the cut end
        }
        if (level <= 0.02f)
            return;
        // flames, as tall as the fire burns
        float t = Time.unscaledTime;
        for (int i = 0; i < 7; i++)
        {
            float x = FireX0 + 26f + i * 48f;
            float hgt = (12f + 54f * level) * (0.75f + 0.25f * Mathf.Sin(t * 6f + i * 1.7f));
            tri.Clear();
            tri.Add(new Vector2(x - 12f, FireY1));
            tri.Add(new Vector2(x + 12f, FireY1));
            tri.Add(new Vector2(x + 3f * Mathf.Sin(t * 4f + i), FireY1 + hgt));
            c.Polygon(tri, new Color(1f, 0.5f + 0.35f * level, 0.15f, 0.5f + 0.4f * level));
        }
    }

    private void DrawHook(CraftPixels c)
    {
        // the trammel beside the fire: its notches 5 cm apart, the hook's notch marked
        c.Rect(NotchX - 3f, NotchY((float)CraftHearthWork.LowestHang) - 6f, NotchX + 3f, NotchY((float)CraftHearthWork.HighestHang) + 6f, Iron);
        int now = Mathf.RoundToInt(HeightNow / Notch);
        for (int n = Mathf.RoundToInt((float)CraftHearthWork.LowestHang / Notch); n <= Mathf.RoundToInt((float)CraftHearthWork.HighestHang / Notch); n++)
        {
            float ny = NotchY(n * Notch);
            c.Rect(NotchX + 3f, ny - 1f, NotchX + 12f, ny + 1f, n == now ? Mark : new Color(0.4f, 0.4f, 0.42f));
        }
        CraftArt.Label(c, NotchX - 22f, NotchY((float)CraftHearthWork.HighestHang) + 14f, "HOOK", CraftArt.LabelDim);
        // the chain from the crane to the bail of the vessel
        float y = VesselY;
        float rim = view.vessel == CraftCookVessel.Pot ? y + PotDepth : y + 18f;
        float bail = rim + 34f;
        c.Line(HookX, TopY, HookX, bail, Iron, 3f);
        float l = view.vessel == CraftCookVessel.Pot ? VesselX0 + PotInset - 4f : VesselX0 + 4f;
        float r = view.vessel == CraftCookVessel.Pot ? VesselX1 - PotInset + 4f : VesselX1 - 4f;
        c.Line(HookX, bail, l, rim, Iron, 2f);
        c.Line(HookX, bail, r, rim, Iron, 2f);
    }

    private static readonly Color FatColour = new Color(0.95f, 0.85f, 0.45f, 0.75f);

    private void DrawVessel(CraftPixels c)
    {
        float y = VesselY, t = Time.unscaledTime;
        switch (view.vessel)
        {
            case CraftCookVessel.Pan:
                c.Rect(VesselX0, y, VesselX1, y + 12f, Iron);
                c.Rect(VesselX0 - 6f, y + 6f, VesselX0, y + 20f, Iron);
                c.Rect(VesselX1, y + 6f, VesselX1 + 6f, y + 20f, Iron);
                c.Rect(VesselX1 + 6f, y + 13f, VesselX1 + 84f, y + 19f, Iron); // the handle
                if (view.fat > 0) c.Rect(VesselX0, y + 12f, VesselX1, y + 12f + Mathf.Min(6f, 1f + view.fat * 0.6f), FatColour);
                break;
            case CraftCookVessel.Grill:
                for (float x = VesselX0; x <= VesselX1; x += 16f) c.Rect(x, y - 2f, x + 3f, y + 5f, Iron);
                c.Rect(VesselX0, y + 2f, VesselX1, y + 5f, Iron);
                break;
            default:
            {
                float x0 = VesselX0 + PotInset, x1 = VesselX1 - PotInset;
                c.Rect(x0 - 6f, y, x1 + 6f, y + PotDepth, Iron);
                c.Rect(x0, y + 6f, x1, y + PotDepth, new Color(0.07f, 0.07f, 0.08f));
                float waterTop = y + 6f + (PotDepth - 12f) * Mathf.Clamp01(view.water / 10f / (float)CraftHearthWork.PotLitres);
                if (view.water > 0) c.Rect(x0, y + 6f, x1, waterTop, Liquid());
                if (view.fat > 0) c.Rect(x0, waterTop, x1, waterTop + Mathf.Min(8f, 1f + view.fat * 0.5f), FatColour);
                if (view.scorch > 0) c.Rect(x0, y + 6f, x1, y + 10f, view.scorch >= 2 ? new Color(0.05f, 0.04f, 0.03f) : new Color(0.3f, 0.18f, 0.08f));
                if (view.boiling)
                    for (int i = 0; i < 9; i++)
                    {
                        float bx = x0 + 10f + (i * 37f + t * 23f * (1 + i % 3)) % Mathf.Max(1f, x1 - x0 - 20f);
                        float by = y + 10f + ((t * 40f + i * 13f) % Mathf.Max(1f, waterTop - y - 14f));
                        c.Ring(bx, by, 3f, 1f, new Color(0.85f, 0.92f, 1f, 0.8f));
                    }
                if (view.lid)
                {
                    c.Rect(x0 - 10f, y + PotDepth, x1 + 10f, y + PotDepth + 6f, Iron);
                    c.Disc((x0 + x1) * 0.5f, y + PotDepth + 9f, 5f, Iron);
                }
                break;
            }
        }
        if (view.smoking)
            for (int i = 0; i < 5; i++)
            {
                float sy = y + 40f + ((t * 30f + i * 22f) % 90f);
                c.Disc(VesselX0 + 40f + i * 45f + 8f * Mathf.Sin(t + i), sy, 10f + (sy - y) * 0.08f, new Color(0.45f, 0.45f, 0.48f, 0.35f));
            }
    }

    private static Color RawColour(CraftFoodKind k)
    {
        switch (k)
        {
            case CraftFoodKind.Organ: return new Color(0.45f, 0.12f, 0.14f);
            case CraftFoodKind.Fat: return new Color(0.94f, 0.91f, 0.8f);
            case CraftFoodKind.Blood: return new Color(0.38f, 0.04f, 0.07f);
            case CraftFoodKind.Bone: return new Color(0.9f, 0.87f, 0.78f);
            case CraftFoodKind.Root: return new Color(0.84f, 0.68f, 0.42f);
            case CraftFoodKind.Leaf: return new Color(0.33f, 0.58f, 0.25f);
            case CraftFoodKind.Fruit: return new Color(0.8f, 0.3f, 0.25f);
            case CraftFoodKind.Grain: return new Color(0.86f, 0.78f, 0.55f);
            case CraftFoodKind.Sausage: return new Color(0.8f, 0.46f, 0.42f);
            case CraftFoodKind.Egg: return new Color(0.96f, 0.9f, 0.74f);
            default: return new Color(0.72f, 0.26f, 0.25f);
        }
    }

    /// <summary>The colour of a face: the food's own raw, gold, brown, dark, black - as the browning reached it.</summary>
    private static Color FaceColour(CraftFoodKind k, CraftBrowning b)
    {
        switch (b)
        {
            case CraftBrowning.Golden: return Color.Lerp(RawColour(k), new Color(0.86f, 0.62f, 0.3f), 0.7f);
            case CraftBrowning.Browned: return new Color(0.58f, 0.36f, 0.17f);
            case CraftBrowning.Dark: return new Color(0.33f, 0.19f, 0.09f);
            case CraftBrowning.Charred: return new Color(0.09f, 0.07f, 0.06f);
            default: return RawColour(k);
        }
    }

    private void DrawPieces(CraftPixels c)
    {
        for (int i = 0; i < view.pieces.Count && i < rects.Count; i++)
        {
            CraftKitchenPieceView p = view.pieces[i];
            Rect r = rects[i];
            float mid = r.yMin + r.height * 0.45f;
            c.Rect(r.xMin, r.yMin, r.xMax, mid, FaceColour(p.kind, p.down));
            c.Rect(r.xMin, mid, r.xMax, r.yMax, FaceColour(p.kind, p.up));
            if (p.cutOpen) c.Rect(r.center.x - 1f, r.yMin, r.center.x + 1f, r.yMax, new Color(0.15f, 0.05f, 0.05f));
            c.Frame(r.xMin, r.yMin, r.xMax, r.yMax, i == picked ? Mark : CraftArt.Outline, i == picked ? 2f : 1f);
            if (p.count > 1) CraftArt.Label(c, r.xMin + 2f, r.yMax + 3f, $"×{p.count}", CraftArt.LabelDim);
        }
    }

    private static string FireWord(int percent) =>
        percent <= 0 ? "OUT" : percent < 15 ? "EMBERS ONLY" : percent < 40 ? "LOW" : percent < 75 ? "STEADY" : "ROARING";

    private static string BrowningWord(CraftBrowning b) => CraftCooking.BrowningWord(b).ToUpperInvariant();

    private static string Clock(int seconds) => seconds >= 3600 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : $"{seconds / 60}:{seconds % 60:00}";

    private static string Upper(string s, int chars)
    {
        s = (s ?? "").ToUpperInvariant();
        return s.Length > chars ? s.Substring(0, chars - 1) + "." : s;
    }

    private void DrawPanel(CraftPixels c)
    {
        c.Rect(PanelX - 8f, BoardY1 + 8f, 708f, 392f, new Color(0.18f, 0.17f, 0.16f));
        float y = 374f;
        CraftArt.Label(c, PanelX, y, $"FIRE: {FireWord(view.fire)}", CraftArt.LabelInk);
        Meter(c, PanelX, y - 18f, MeterW, MeterH, view.fire / 100f, new Color(1f, 0.6f, 0.25f));
        y -= 38f;
        float kg = view.wood / 10f;
        CraftArt.Label(c, PanelX, y, $"WOOD: {kg:0.0} KG", CraftArt.LabelInk);
        Meter(c, PanelX, y - 18f, MeterW, MeterH, kg / (float)CraftKitchenFire.MostWood, new Color(0.6f, 0.42f, 0.25f));
        y -= 38f;
        CraftArt.Label(c, PanelX, y, $"HOOK: {Mathf.RoundToInt(HeightNow * 100f)} CM OVER THE EMBERS", CraftArt.LabelDim);
        y -= 20f;
        string vessel = view.vessel == CraftCookVessel.Pot ? "POT" : view.vessel == CraftCookVessel.Grill ? "GRILL" : "PAN";
        if (view.vesselT > -1000)
        {
            CraftArt.Label(c, PanelX, y, $"{vessel}: {view.vesselT} °C", CraftArt.LabelInk);
            y -= 20f;
        }
        if (view.vessel == CraftCookVessel.Pot)
        {
            CraftArt.Label(c, PanelX, y, $"WATER {view.water / 10f:0.0} L   FAT {view.fat / 10f:0.0} KG{(view.lid ? "   LID ON" : "")}", CraftArt.LabelDim);
            y -= 20f;
            if (view.milk > 0)
            {
                CraftArt.Label(c, PanelX, y, view.curdled ? $"OF IT MILK {view.milk / 10f:0.0} L: CURDS IN WHEY" : $"OF IT MILK {view.milk / 10f:0.0} L", view.curdled ? Mark : CraftArt.LabelDim);
                y -= 20f;
            }
            if (view.boiling)
            {
                CraftArt.Label(c, PanelX, y, "IT BOILS", Good);
                y -= 20f;
            }
        }
        else if (view.fat > 0)
        {
            CraftArt.Label(c, PanelX, y, $"FAT IN THE {vessel}: {view.fat / 10f:0.0} KG", CraftArt.LabelDim);
            y -= 20f;
        }
        if (view.vessel == CraftCookVessel.Pan && view.lid)
        {
            CraftArt.Label(c, PanelX, y, "THE PAN IS COVERED", CraftArt.LabelDim);
            y -= 20f;
        }
        if (view.smoking)
        {
            CraftArt.Label(c, PanelX, y, "THE FAT IS SMOKING", Harm);
            y -= 20f;
        }
        if (view.scorch > 0)
        {
            CraftArt.Label(c, PanelX, y, view.scorch >= 2 ? "IT HAS BURNT ON" : "IT HAS CAUGHT ON THE BOTTOM", Harm);
            y -= 20f;
        }
        y -= 6f;
        if (picked >= 0 && picked < view.pieces.Count)
        {
            CraftKitchenPieceView p = view.pieces[picked];
            CraftArt.Label(c, PanelX, y, Upper((p.count > 1 ? $"{p.count} × " : "") + p.name, 27), Mark);
            y -= 18f;
            CraftArt.Label(c, PanelX, y, $"{(p.resting ? "RESTING, " : "")}{Clock(p.seconds)} ON THE HEAT", CraftArt.LabelDim);
            y -= 18f;
            CraftArt.Label(c, PanelX, y, Upper($"DOWN {BrowningWord(p.down)}, UP {BrowningWord(p.up)}", 27), CraftArt.LabelDim);
            y -= 18f;
            if (p.core > -1000)
            {
                CraftArt.Label(c, PanelX, y, $"MIDDLE {p.core} °C", CraftArt.LabelInk);
                y -= 18f;
            }
            if (!string.IsNullOrEmpty(p.inside))
                foreach (string line in Wrap(p.inside, 27))
                {
                    if (y < BoardY1 + 34f) break;
                    CraftArt.Label(c, PanelX, y, line, CraftArt.LabelInk);
                    y -= 16f;
                }
        }
        else if (view.pieces.Count > 0)
            CraftArt.Label(c, PanelX, y, "CLICK A PIECE TO PICK IT", CraftArt.LabelDim);
        CraftArt.Label(c, PanelX, BoardY1 + 14f, $"KITCHEN TIME {Clock(view.clock)} (×{view.scale})", CraftArt.LabelDim);
    }

    /// <summary>The pot's liquid as it looks: water; white as milk goes into it; the yellowish whey round curds.</summary>
    private Color Liquid()
    {
        if (view == null || view.milk <= 0 || view.water <= 0)
            return Water;
        if (view.curdled)
            return new Color(0.86f, 0.84f, 0.62f, 0.9f);
        return Color.Lerp(Water, new Color(0.97f, 0.96f, 0.92f, 0.95f), Mathf.Clamp01(1.5f * view.milk / view.water));
    }

    private static IEnumerable<string> Wrap(string text, int chars)
    {
        var line = new StringBuilder();
        foreach (string word in (text ?? "").ToUpperInvariant().Split(' '))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > chars)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word.Length > chars ? word.Substring(0, chars) : word);
        }
        if (line.Length > 0) yield return line.ToString();
    }
}
