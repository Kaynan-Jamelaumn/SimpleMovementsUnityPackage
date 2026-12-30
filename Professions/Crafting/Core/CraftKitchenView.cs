using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

/// <summary>One step of the kitchen (a <c>Cook</c> request's <c>i0</c>). Serialized as numbers: add at the END.</summary>
public enum CraftCookStep : byte
{
    /// <summary>A vessel on the fire (<c>i1</c>: <see cref="CraftCookVessel"/>): the hearth is yours until you stop.</summary>
    Begin,
    /// <summary>Food from the bag in or on the vessel: <c>itemId</c>, <c>count</c> copies (cooked as one piece), <c>i1</c> the cut (<see cref="CraftCut"/>).</summary>
    Place,
    /// <summary>An armful of wood on the fire (<c>id</c>: the fuel, from the bag unless the station's wood is free).</summary>
    Wood,
    /// <summary>The vessel raised or lowered over the fire: <c>a</c> = metres above the embers.</summary>
    Hang,
    /// <summary>Piece <c>i1</c> turned over.</summary>
    Flip,
    /// <summary>Piece <c>i1</c> lifted onto the board to rest, or put back on the heat.</summary>
    Rest,
    /// <summary>The pot's lid on (<c>flag</c>) or off.</summary>
    Lid,
    /// <summary>Water poured into the pot: <c>a</c> litres.</summary>
    Water,
    /// <summary>The pot stirred.</summary>
    Stir,
    /// <summary>A drop of water flicked onto the vessel (how hot it is).</summary>
    Drop,
    /// <summary>Piece <c>i1</c> pressed (how done it is, as finely as the cook's practice feels).</summary>
    Poke,
    /// <summary>Piece <c>i1</c> cut open to look inside (its juice runs out).</summary>
    CutOpen,
    /// <summary>Piece <c>i1</c> served on its own: its copies are taken from the bag and the dish goes in.</summary>
    ServePiece,
    /// <summary>The whole pot served in bowls.</summary>
    ServePot,
    /// <summary>The fat run out into the vessel poured off, by the jar.</summary>
    ServeFat,
    /// <summary>Off the fire: what was not served stays raw in the bag, as it was.</summary>
    Cancel,
    /// <summary>The butcher's bench: what is laid out is made a batch (the work begins).</summary>
    BenchBegin,
    /// <summary>Food from the bag laid out on the bench: <c>itemId</c>, <c>count</c>, <c>i1</c> its part (<see cref="CraftSausagePart"/>; <see cref="CraftKitchenSteps.CasingPart"/> = casings).</summary>
    BenchAdd,
    /// <summary>The mix into the cold box: <c>a</c> kitchen minutes.</summary>
    Chill,
    /// <summary>Through the grinder: <c>i1</c> the plate (<see cref="CraftGrindPlate"/>), <c>a</c> the speed (0-1).</summary>
    Grind,
    /// <summary>Salt weighed out: <c>a</c> per cent of the mass.</summary>
    Salt,
    /// <summary>A round of kneading: <c>i1</c> strokes.</summary>
    Mix,
    /// <summary>Into the casings: <c>a</c> the pressure (0-1).</summary>
    Stuff,
    /// <summary>Twisted into links: <c>a</c> kg each.</summary>
    Link,
    /// <summary>Done: what was laid out is taken from the bag and the links go in.</summary>
    BenchFinish,
    /// <summary>Stops: what was laid out stays in the bag, as it was.</summary>
    BenchCancel,
    /// <summary>
    /// Seasoning on piece <c>i1</c>, or <see cref="CraftKitchenSteps.WholePot"/>: the pot (on a pan or a grill, everything on the heat).
    /// <c>itemId</c>: a seasoning from the bag (a copy is opened into the cook's spice box when it runs short); none: the kitchen's own
    /// (<c>id</c> salt, or dripping to grease the vessel). <c>a</c>: grams (millilitres of what is poured, such as milk).
    /// </summary>
    Season,
    /// <summary>Piece <c>i1</c> tasted, or <see cref="CraftKitchenSteps.WholePot"/>: a spoonful of the pot, as it would be served.</summary>
    Taste,
    /// <summary>An expert cook tastes piece <c>i1</c> (or the pot) and salts it as much as it wants, in one go.</summary>
    SeasonToTaste,
    /// <summary>The grey scum skimmed off the pot (and the skin off hot milk).</summary>
    Skim,
    /// <summary>The pot's liquid poured off, what is in it held back (the whey strained off the curds).</summary>
    Drain,
}

/// <summary>The kitchen's numbers that are not the food's (a <c>BenchAdd</c> request's part for casings).</summary>
public static class CraftKitchenSteps
{
    /// <summary>A <c>BenchAdd</c>'s <c>i1</c> for casings (cleaned intestines), not a part of the mix.</summary>
    public const int CasingPart = 9;

    /// <summary>A Season, Taste or SeasonToTaste request's <c>i1</c> for the pot as a whole (on a pan or a grill, everything on the heat).</summary>
    public const int WholePot = -1;

    /// <summary>Is <paramref name="step"/> work at the butcher's bench? (The rest is the hearth's: steps added later come after the bench's.)</summary>
    public static bool AtBench(CraftCookStep step) => step >= CraftCookStep.BenchBegin && step <= CraftCookStep.BenchCancel;
}

/// <summary>One piece on the cook's screen: what can be seen of it (and its middle's heat, with a thermometer at the station).</summary>
[Serializable]
public sealed class CraftKitchenPieceView
{
    public string name = "";
    public int count = 1;
    public bool resting, flipped, cutOpen;
    /// <summary>The colour of the face down and the face up (<see cref="CraftBrowning"/>).</summary>
    public CraftBrowning down, up;
    /// <summary>The middle's heat, whole °C, or -1000 when the station has no thermometer.</summary>
    public int core = -1000;
    /// <summary>Kitchen seconds it has spent on the heat.</summary>
    public int seconds;
    /// <summary>What a cut showed inside (empty until it is cut open).</summary>
    public string inside = "";
    /// <summary>On the butcher's bench: what it is in the mix (<see cref="CraftSausagePart"/>).</summary>
    public int part;
    /// <summary>What kind of food it is (<see cref="CraftFoodKind"/>): its colour raw.</summary>
    public CraftFoodKind kind;
}

/// <summary>
/// What a cook's screen shows of their work at the hearth or the butcher's bench: the fire and the vessel as they look (and their
/// heat, read off a thermometer when the station has one), the pieces, the last things that happened. Only what the cook could see
/// or measure - the doneness inside a piece is told by pressing it, cutting it or a thermometer, never shown as a number. Sent to
/// the cook's own machine as text (<see cref="Encode"/>; refused when it is not one canonical view).
/// </summary>
[Serializable]
public sealed class CraftKitchenView
{
    public const int Version = 3;
    public const int MaxChars = 6000;
    public const int MaxPieces = CraftHearthWork.MostPieces;
    public const int MaxEvents = 4;

    /// <summary>0 the hearth, 1 the butcher's bench (sausages).</summary>
    public int bench;
    public CraftCookVessel vessel;
    /// <summary>How hard the fire burns, per cent; wood left, tenths of a kg; how high the vessel hangs, cm.</summary>
    public int fire, wood, height;
    /// <summary>The vessel's heat, whole °C (-1000 without a thermometer).</summary>
    public int vesselT = -1000;
    /// <summary>Water and fat in the pot or pan, tenths of a litre (fat: tenths of a kg).</summary>
    public int water, fat;
    /// <summary>Of that water, the milk in the pot, tenths of a litre (0: none); the milk has curdled (curds in whey).</summary>
    public int milk;
    public bool curdled;
    public bool lid, boiling, smoking;
    /// <summary>0 nothing caught, 1 a little, 2 burnt on.</summary>
    public int scorch;
    /// <summary>Kitchen seconds since the work began; how many kitchen seconds go by in a real one.</summary>
    public int clock, scale = 1;
    public string said = "";
    public readonly List<string> events = new List<string>();
    public readonly List<CraftKitchenPieceView> pieces = new List<CraftKitchenPieceView>();
    /// <summary>What the cook hears, smells and sees now, as finely as their practice notices (<see cref="CraftSenses"/>), the most pressing first.</summary>
    public readonly List<CraftSense> senses = new List<CraftSense>();
    /// <summary>The seasonings at hand: seasoning id and tenths of a gram, by id.</summary>
    public readonly List<KeyValuePair<string, int>> box = new List<KeyValuePair<string, int>>();

    // the butcher's bench
    /// <summary>The mix, whole °C (-1000 without a thermometer); its feel in words.</summary>
    public int mixT = -1000;
    public string feel = "";
    /// <summary>Ground (0, 1 coarse, 2 fine), passes, salt in tenths of a per cent, kneads, stuffed (tenths of a kg), links.</summary>
    public int ground, passes, salt, kneads, stuffed, links;
    public bool blood;
    /// <summary>The batch, tenths of a kg; the casings, how many.</summary>
    public int batch, casings;
    /// <summary>The batch is under way (nothing more goes into it); what the casings are.</summary>
    public bool begun;
    public string casing = "";

    /// <summary>The view of a hearth's work, with what a cook of <paramref name="skill"/> (0 - 1) notices.</summary>
    public static CraftKitchenView Of(CraftHearthWork w, bool thermometer, string said, int scale, double skill = 0)
    {
        var v = new CraftKitchenView { bench = 0, said = said ?? "", scale = Math.Max(1, scale) };
        if (w == null)
            return v;
        v.vessel = w.vessel;
        v.fire = (int)Math.Round(CraftCooking.Clamp01(w.fire.level) * 100);
        v.wood = (int)Math.Round(w.fire.fuel * 10);
        v.height = (int)Math.Round(w.height * 100);
        if (thermometer) v.vesselT = (int)Math.Round(w.VesselT);
        v.water = (int)Math.Round(w.water * 10);
        v.milk = (int)Math.Round(Math.Min(w.water, w.milk * CraftMilk.Water) * 10);
        v.curdled = w.milk > 0.01 && w.curdled >= CraftMilk.Split;
        v.fat = (int)Math.Round((w.vessel == CraftCookVessel.Pan ? w.panFat : w.fatPool) * 10);
        v.lid = w.lid;
        v.boiling = w.Boiling;
        v.smoking = w.vessel == CraftCookVessel.Pan ? w.panT > CraftCooking.SmokePoint && w.panFat > 0.005 : w.vessel == CraftCookVessel.Pot && w.potT > CraftCooking.SmokePoint && w.fatPool > 0.005;
        v.scorch = w.scorch >= 1 ? 2 : w.scorch >= 0.3 ? 1 : 0;
        v.clock = (int)Math.Min(int.MaxValue, Math.Round(w.clock));
        for (int i = Math.Max(0, w.events.Count - MaxEvents); i < w.events.Count; i++)
            v.events.Add(w.events[i]);
        foreach (CraftCookPiece p in w.pieces)
        {
            if (v.pieces.Count >= MaxPieces) break;
            v.pieces.Add(new CraftKitchenPieceView
            {
                name = p.name, count = p.count, resting = p.resting, flipped = p.flipped, cutOpen = p.cutOpen,
                down = CraftCooking.BrowningOf(p.BrownDown, p.flipped ? p.charB : p.charA),
                up = CraftCooking.BrowningOf(p.BrownUp, p.flipped ? p.charA : p.charB),
                core = thermometer ? (int)Math.Round(p.CoreNow) : -1000,
                seconds = (int)Math.Min(int.MaxValue, Math.Round(p.seconds)),
                inside = p.cutOpen ? CraftHearthWork.Inside(p) : "",
                kind = p.food.kind,
            });
        }
        v.senses.AddRange(CraftSenses.Read(w, skill));
        var ids = new List<string>(w.box.Keys);
        ids.Sort(StringComparer.Ordinal);
        foreach (string id in ids)
        {
            if (v.box.Count >= CraftHearthWork.MostSpices) break;
            int tenths = (int)Math.Round(Math.Min(CraftHearthWork.MostOfASpice, w.box[id]) * 10);
            if (tenths > 0 && CraftSeasonings.Get(id) != null) v.box.Add(new KeyValuePair<string, int>(id, tenths));
        }
        return v;
    }

    /// <summary>The view of a sausage being made.</summary>
    public static CraftKitchenView Of(CraftSausageWork s, bool thermometer, int scale)
    {
        var v = new CraftKitchenView { bench = 1, said = s?.said ?? "", scale = Math.Max(1, scale) };
        if (s == null)
            return v;
        if (thermometer) v.mixT = (int)Math.Round(s.temperature);
        v.feel = CraftSausageWork.Feel(s.temperature);
        v.ground = s.ground;
        v.passes = s.passes;
        v.salt = (int)Math.Round(s.salt * 1000);
        v.kneads = s.kneads;
        v.stuffed = (int)Math.Round(s.stuffed * 10);
        v.links = s.links;
        v.blood = s.blood;
        v.batch = (int)Math.Round(s.Mass * 10);
        v.casings = s.casings;
        v.begun = s.begun;
        v.casing = s.casings > 0 && s.casing != null ? s.casing.name ?? "" : "";
        v.clock = (int)Math.Min(int.MaxValue, Math.Round(s.clock));
        foreach (CraftSausageInput p in s.parts)
        {
            if (v.pieces.Count >= MaxPieces) break;
            v.pieces.Add(new CraftKitchenPieceView { name = p.source.name, count = p.count, part = (int)p.part });
        }
        if (s.casings > 0 && v.pieces.Count < MaxPieces)
        {
            // the casings show as a line of their own (part: the casing number), so the screen lists all that is laid out
            v.pieces.Add(new CraftKitchenPieceView { name = v.casing, count = s.casings, part = CraftKitchenSteps.CasingPart });
        }
        return v;
    }

    // ------------------------------------------------------------------ the text
    public string Encode()
    {
        var b = new StringBuilder(512);
        b.Append('k').Append(Version);
        F(b, bench); F(b, (int)vessel); F(b, fire); F(b, wood); F(b, height); F(b, vesselT); F(b, water); F(b, fat); F(b, milk); F(b, curdled ? 1 : 0);
        F(b, lid ? 1 : 0); F(b, boiling ? 1 : 0); F(b, smoking ? 1 : 0); F(b, scorch); F(b, clock); F(b, scale);
        F(b, said);
        F(b, mixT); F(b, feel); F(b, ground); F(b, passes); F(b, salt); F(b, kneads); F(b, stuffed); F(b, links); F(b, blood ? 1 : 0);
        F(b, batch); F(b, casings); F(b, begun ? 1 : 0); F(b, casing);
        F(b, events.Count);
        foreach (string e in events) F(b, e);
        F(b, pieces.Count);
        foreach (CraftKitchenPieceView p in pieces)
        {
            F(b, p.name); F(b, p.count); F(b, (p.resting ? 1 : 0) | (p.flipped ? 2 : 0) | (p.cutOpen ? 4 : 0));
            F(b, (int)p.down); F(b, (int)p.up); F(b, p.core); F(b, p.seconds); F(b, p.inside); F(b, p.part); F(b, (int)p.kind);
        }
        F(b, senses.Count);
        foreach (CraftSense c in senses)
        {
            F(b, (int)c.kind); F(b, c.urgency); F(b, c.text);
        }
        F(b, box.Count);
        foreach (KeyValuePair<string, int> e in box)
        {
            F(b, e.Key); F(b, e.Value);
        }
        return b.ToString();
    }

    public static bool TryDecode(string text, out CraftKitchenView view)
    {
        view = null;
        if (string.IsNullOrEmpty(text) || text.Length > MaxChars)
            return false;
        string[] f = text.Split('|');
        int i = 0;
        if (f[i++] != "k" + Version)
            return false;
        var v = new CraftKitchenView();
        try
        {
            v.bench = Int(f, ref i, 0, 1);
            v.vessel = (CraftCookVessel)Int(f, ref i, 0, 2);
            v.fire = Int(f, ref i, 0, 100);
            v.wood = Int(f, ref i, 0, 1000);
            v.height = Int(f, ref i, 0, 100);
            v.vesselT = Int(f, ref i, -1000, 5000);
            v.water = Int(f, ref i, 0, 1000);
            v.fat = Int(f, ref i, 0, 1000);
            v.milk = Int(f, ref i, 0, v.water);
            v.curdled = Int(f, ref i, 0, 1) == 1;
            v.lid = Int(f, ref i, 0, 1) == 1;
            v.boiling = Int(f, ref i, 0, 1) == 1;
            v.smoking = Int(f, ref i, 0, 1) == 1;
            v.scorch = Int(f, ref i, 0, 2);
            v.clock = Int(f, ref i, 0, int.MaxValue);
            v.scale = Int(f, ref i, 1, 1000);
            v.said = Str(f, ref i);
            v.mixT = Int(f, ref i, -1000, 1000);
            v.feel = Str(f, ref i);
            v.ground = Int(f, ref i, 0, 2);
            v.passes = Int(f, ref i, 0, 10);
            v.salt = Int(f, ref i, 0, 100);
            v.kneads = Int(f, ref i, 0, 100000);
            v.stuffed = Int(f, ref i, 0, 100000);
            v.links = Int(f, ref i, 0, 100000);
            v.blood = Int(f, ref i, 0, 1) == 1;
            v.batch = Int(f, ref i, 0, 100000);
            v.casings = Int(f, ref i, 0, 1000);
            v.begun = Int(f, ref i, 0, 1) == 1;
            v.casing = Str(f, ref i);
            int events = Int(f, ref i, 0, MaxEvents);
            for (int e = 0; e < events; e++) v.events.Add(Str(f, ref i));
            int pieces = Int(f, ref i, 0, MaxPieces);
            for (int p = 0; p < pieces; p++)
            {
                var pv = new CraftKitchenPieceView { name = Str(f, ref i), count = Int(f, ref i, 1, 100000) };
                int flags = Int(f, ref i, 0, 7);
                pv.resting = (flags & 1) != 0;
                pv.flipped = (flags & 2) != 0;
                pv.cutOpen = (flags & 4) != 0;
                pv.down = (CraftBrowning)Int(f, ref i, 0, 4);
                pv.up = (CraftBrowning)Int(f, ref i, 0, 4);
                pv.core = Int(f, ref i, -1000, 5000);
                pv.seconds = Int(f, ref i, 0, int.MaxValue);
                pv.inside = Str(f, ref i);
                pv.part = Int(f, ref i, 0, CraftKitchenSteps.CasingPart);
                pv.kind = (CraftFoodKind)Int(f, ref i, 0, (int)CraftFoodKind.Egg);
                v.pieces.Add(pv);
            }
            int senses = Int(f, ref i, 0, CraftSenses.MostCues);
            for (int c = 0; c < senses; c++)
            {
                var cue = new CraftSense { kind = (CraftSenseKind)Int(f, ref i, 0, (int)CraftSenseKind.Sight), urgency = Int(f, ref i, 0, 2), text = Str(f, ref i) };
                if (cue.text.Length == 0 || cue.text.Length > 240) return false;
                v.senses.Add(cue);
            }
            int spices = Int(f, ref i, 0, CraftHearthWork.MostSpices);
            string last = null;
            for (int c = 0; c < spices; c++)
            {
                string id = Str(f, ref i);
                int tenths = Int(f, ref i, 1, (int)(CraftHearthWork.MostOfASpice * 10));
                // known seasonings only, each once, in order
                if (CraftSeasonings.Get(id) == null || (last != null && string.CompareOrdinal(last, id) >= 0)) return false;
                last = id;
                v.box.Add(new KeyValuePair<string, int>(id, tenths));
            }
        }
        catch (FormatException)
        {
            return false;
        }
        if (i != f.Length || v.Encode() != text)
            return false;
        view = v;
        return true;
    }

    private static void F(StringBuilder b, int v) => b.Append('|').Append(v.ToString(CultureInfo.InvariantCulture));

    private static void F(StringBuilder b, string s)
    {
        b.Append('|');
        foreach (char c in s ?? "")
        {
            if (c == '%' || c == '|' || c < ' ')
                b.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            else
                b.Append(c);
        }
    }

    private static int Int(string[] f, ref int i, int lo, int hi)
    {
        if (i >= f.Length) throw new FormatException();
        string s = f[i++];
        if (s.Length == 0 || s.Length > 11 || !int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) || v < lo || v > hi)
            throw new FormatException();
        return v;
    }

    private static string Str(string[] f, ref int i)
    {
        if (i >= f.Length) throw new FormatException();
        string s = f[i++];
        var b = new StringBuilder(s.Length);
        for (int k = 0; k < s.Length; k++)
        {
            char c = s[k];
            if (c < ' ') throw new FormatException();
            if (c != '%') { b.Append(c); continue; }
            if (k + 2 >= s.Length) throw new FormatException();
            int code = Hex(s[k + 1]) * 16 + Hex(s[k + 2]);
            if (!(code == '%' || code == '|' || code < ' ')) throw new FormatException();
            b.Append((char)code);
            k += 2;
        }
        return b.ToString();
    }

    private static int Hex(char c) => c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : throw new FormatException();
}
