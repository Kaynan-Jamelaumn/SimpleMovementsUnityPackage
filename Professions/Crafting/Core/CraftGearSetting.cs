using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>How a jewel is fixed onto a piece of gear. Serialized as numbers: add at the END.</summary>
public enum CraftGearMethod : byte
{
    /// <summary>Riveted through the gear: cold work, any material - the hammer's blow must suit what is under it.</summary>
    Rivet,
    /// <summary>Soldered on: metal gear only, and the heat reaches a stone already in its setting.</summary>
    Solder,
}

/// <summary>What a piece of gear is made of, as far as fixing a jewel onto it goes. Serialized as numbers: add at the END.</summary>
public enum CraftGearMaterial : byte { Metal, Leather, Wood }

/// <summary>What kind of gear a jewel goes on: it decides where on it there is room for one. Serialized as numbers: add at the END.</summary>
public enum CraftGearKind : byte { Weapon, Shield, Helmet, Chest, Legs, Boots, Gloves, Shoulders, Bracers, Belt, Cloak }

/// <summary>One step of fixing a jewel onto gear (a <c>FixToGear</c> request's <c>i0</c>). Serialized as numbers: add at the END.</summary>
public enum CraftGearWork : byte
{
    /// <summary>Lays the gear (<c>itemId</c>) and the jewel (<c>id</c>) on the bench: <c>i1</c> the place on the gear, <c>i2</c> the method.</summary>
    Begin,
    /// <summary>One blow of the hammer on rivet <c>i1</c>: <c>a</c> = 4 × the hammer's charge, as every hammer request.</summary>
    Strike,
    /// <summary>Flux brushed on the joint: <c>a</c> = how much of it is covered (0-1).</summary>
    Flux,
    /// <summary>The torch on the joint: <c>a</c> = the peak heat, as a share of the solder's flow point (1 = it just flows).</summary>
    Heat,
    /// <summary>Done: the jewel is fixed and the gear, with it, goes back into the bag.</summary>
    Done,
    /// <summary>Stops: the gear and the jewel stay as they are.</summary>
    Cancel,
}

/// <summary>
/// Where on each kind of gear a jewel can go. The places are the ones jewels were set on arms and armour - a sword's pommel and
/// guard, a shield's boss, a helmet's brow, a belt's buckle, a cloak's clasp - one or two a piece: a game rule, not a measurement.
/// </summary>
public static class CraftGearSites
{
    private static readonly string[][] Sites =
    {
        new[] { "pommel", "guard" }, // Weapon
        new[] { "boss", "face" },    // Shield
        new[] { "brow" },            // Helmet
        new[] { "breast" },          // Chest
        new[] { "knee" },            // Legs
        new[] { "instep" },          // Boots
        new[] { "cuff" },            // Gloves
        new[] { "pauldron" },        // Shoulders
        new[] { "cuff" },            // Bracers
        new[] { "buckle" },          // Belt
        new[] { "clasp" },           // Cloak
    };

    /// <summary>The places on <paramref name="kind"/> a jewel can go, in order (none for an unknown kind).</summary>
    public static IReadOnlyList<string> Of(CraftGearKind kind) => (int)kind >= 0 && (int)kind < Sites.Length ? Sites[(int)kind] : Array.Empty<string>();

    /// <summary>Is <paramref name="site"/> a place some kind of gear has (a definition names only these)?</summary>
    public static bool IsSite(string site)
    {
        if (string.IsNullOrEmpty(site))
            return false;
        foreach (string[] list in Sites)
            foreach (string s in list)
                if (s == site) return true;
        return false;
    }
}

/// <summary>One jewel fixed on a piece of gear: which jewel, where, how, how firmly, and what fixing it did to its stone.</summary>
public sealed class CraftFixedJewel
{
    /// <summary>The jewel's item id (a crafted jewel's "crafted:" id, or an Item Database id).</summary>
    public string jewelId = "";
    /// <summary>The place on the gear (<see cref="CraftGearSites"/>).</summary>
    public string site = "";
    public CraftGearMethod method;
    /// <summary>How firmly it is fixed (0-1): the rivets' hold, or the solder taken (less what overheating pitted).</summary>
    public double fix;
    /// <summary>What the fixing did to its stone (0-1): cracked by the torch's heat, chipped by a hard blow.</summary>
    public double harm;

    /// <summary>
    /// How much of what the jewel gives the gear gives, worn: a jewel works fully only held fast and whole - the same rule the
    /// jeweller's bench uses for a stone in its setting (half, plus half as firmly as it is held), less its stone's harm.
    /// </summary>
    public double Strength => (0.5 + 0.5 * CraftMath.Clamp01(fix)) * (1 - CraftMath.Clamp01(harm));

    public CraftFixedJewel Copy() => new CraftFixedJewel { jewelId = jewelId, site = site, method = method, fix = fix, harm = harm };

    /// <summary>"firmly" ... "barely".</summary>
    public static string FixWords(double fix) => fix >= 0.85 ? "firmly" : fix >= 0.6 ? "soundly" : fix >= 0.4 ? "a little loosely" : "barely";
}

/// <summary>
/// Gear with jewels fixed on it: the definition of a "set:" item - the gear as it was (its own id) and each jewel fixed on it -
/// whose id is the hash of its text, so the same work is the same item on every machine and nothing can change what a piece
/// of gear carries without changing its id.
/// </summary>
public sealed class CraftSetGear
{
    public const string IdPrefix = "set:";
    /// <summary>Hex digits of the hash in an id.</summary>
    public const int HashChars = 32;
    /// <summary>Most jewels one piece of gear carries (two places at most on any kind, with room to spare in a definition).</summary>
    public const int MaxJewels = 8;
    /// <summary>Longest item id a definition names.</summary>
    public const int MaxIdLength = 128;
    /// <summary>Longest definition text.</summary>
    public const int MaxChars = 4096;
    private const string Header = "set 1";

    /// <summary>The gear as it was before any jewel (never a "set:" id).</summary>
    public string baseId = "";
    public List<CraftFixedJewel> jewels = new List<CraftFixedJewel>();

    public CraftSetGear Copy()
    {
        var g = new CraftSetGear { baseId = baseId };
        foreach (CraftFixedJewel j in jewels)
            g.jewels.Add(j.Copy());
        return g;
    }

    /// <summary>Is the place <paramref name="site"/> on it taken?</summary>
    public bool Taken(string site)
    {
        foreach (CraftFixedJewel j in jewels)
            if (j.site == site) return true;
        return false;
    }

    /// <summary>Is <paramref name="id"/> a set gear id ("set:" and 32 lower-case hex digits)?</summary>
    public static bool IsSetId(string id)
    {
        if (id == null || id.Length != IdPrefix.Length + HashChars || !id.StartsWith(IdPrefix, StringComparison.Ordinal))
            return false;
        for (int i = IdPrefix.Length; i < id.Length; i++)
        {
            char c = id[i];
            if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
        }
        return true;
    }

    /// <summary>The id of a definition text: "set:" and the first 32 hex digits of its SHA-256.</summary>
    public static string IdOf(string text)
    {
        using (SHA256 sha = SHA256.Create())
        {
            byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
            var sb = new StringBuilder(IdPrefix, IdPrefix.Length + HashChars);
            for (int i = 0; i < HashChars / 2; i++)
                sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
    }

    /// <summary>This definition's id (the hash of <see cref="Encode"/>).</summary>
    public string Id() => IdOf(Encode());

    /// <summary>
    /// The definition as text, one fact a line: "set 1", "base &lt;id&gt;", then "jewel &lt;id&gt; &lt;place&gt; &lt;r|s&gt;
    /// &lt;fix‰&gt; &lt;harm‰&gt;" for each jewel in the order it was fixed. Ids are escaped (%XX) outside letters, digits and
    /// "_:.-", so one definition has exactly one text.
    /// </summary>
    public string Encode()
    {
        var sb = new StringBuilder();
        sb.Append(Header).Append('\n');
        sb.Append("base ").Append(Escape(baseId)).Append('\n');
        foreach (CraftFixedJewel j in jewels)
        {
            sb.Append("jewel ").Append(Escape(j.jewelId)).Append(' ').Append(j.site).Append(' ').Append(j.method == CraftGearMethod.Solder ? 's' : 'r').Append(' ')
              .Append(Milli(j.fix).ToString(CultureInfo.InvariantCulture)).Append(' ').Append(Milli(j.harm).ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>A share (0-1) in thousandths, the whole numbers a definition keeps.</summary>
    public static int Milli(double share) => (int)Math.Round(CraftMath.Clamp01(share) * 1000, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Reads a definition: only a text <see cref="Encode"/> could have written (the same text again, once read), naming a gear
    /// that is not itself set gear, at most <see cref="MaxJewels"/> jewels, each on a place of its own.
    /// </summary>
    public static bool TryDecode(string text, out CraftSetGear gear, out string problem)
    {
        gear = null;
        problem = "";
        if (string.IsNullOrEmpty(text) || text.Length > MaxChars)
        {
            problem = "empty or too long";
            return false;
        }
        string[] lines = text.Split('\n');
        if (lines.Length < 3 || lines[0] != Header || lines[lines.Length - 1].Length != 0)
        {
            problem = "not a set gear definition";
            return false;
        }
        var g = new CraftSetGear();
        string[] b = lines[1].Split(' ');
        if (b.Length != 2 || b[0] != "base" || !TryUnescape(b[1], out g.baseId) || g.baseId.Length == 0 || g.baseId.StartsWith(IdPrefix, StringComparison.Ordinal))
        {
            problem = "its gear is not named";
            return false;
        }
        for (int i = 2; i < lines.Length - 1; i++)
        {
            string[] f = lines[i].Split(' ');
            if (f.Length != 6 || f[0] != "jewel" || !TryUnescape(f[1], out string jewel) || jewel.Length == 0 || !CraftGearSites.IsSite(f[2])
                || f[3] != "r" && f[3] != "s" || !TryMilli(f[4], out int fix) || !TryMilli(f[5], out int harm))
            {
                problem = $"line {i + 1} is not a jewel";
                return false;
            }
            if (g.Taken(f[2]) || g.jewels.Count >= MaxJewels)
            {
                problem = "two jewels on one place, or too many";
                return false;
            }
            g.jewels.Add(new CraftFixedJewel { jewelId = jewel, site = f[2], method = f[3] == "s" ? CraftGearMethod.Solder : CraftGearMethod.Rivet, fix = fix / 1000.0, harm = harm / 1000.0 });
        }
        if (g.jewels.Count == 0)
        {
            problem = "no jewel";
            return false;
        }
        if (g.Encode() != text)
        {
            problem = "not written as a definition is written";
            return false;
        }
        gear = g;
        return true;
    }

    private static bool TryMilli(string s, out int v)
    {
        v = 0;
        if (string.IsNullOrEmpty(s) || s.Length > 4 || s.Length > 1 && s[0] == '0')
            return false;
        foreach (char c in s)
            if (c < '0' || c > '9') return false;
        v = int.Parse(s, CultureInfo.InvariantCulture);
        return v <= 1000;
    }

    private static bool Plain(char c) => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_' || c == ':' || c == '.' || c == '-';

    /// <summary>An item id with every byte outside letters, digits and "_:.-" written %XX (its UTF-8 bytes, upper-case hex).</summary>
    public static string Escape(string id)
    {
        id ??= "";
        var sb = new StringBuilder(id.Length);
        foreach (char c in id)
        {
            if (Plain(c))
            {
                sb.Append(c);
                continue;
            }
            foreach (byte x in Encoding.UTF8.GetBytes(c.ToString()))
                sb.Append('%').Append(x.ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>An id written by <see cref="Escape"/> (only as Escape writes it: one way to write each id).</summary>
    public static bool TryUnescape(string s, out string id)
    {
        id = "";
        if (string.IsNullOrEmpty(s) || s.Length > MaxIdLength * 9)
            return false;
        var bytes = new List<byte>(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '%')
            {
                if (i + 2 >= s.Length || !Hex(s[i + 1], out int hi) || !Hex(s[i + 2], out int lo))
                    return false;
                bytes.Add((byte)(hi * 16 + lo));
                i += 2;
            }
            else if (Plain(c))
                bytes.Add((byte)c);
            else
                return false;
        }
        try { id = new UTF8Encoding(false, true).GetString(bytes.ToArray()); }
        catch (ArgumentException) { return false; }
        return id.Length <= MaxIdLength && Escape(id) == s;
    }

    private static bool Hex(char c, out int v)
    {
        v = c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
        return v >= 0;
    }
}

/// <summary>
/// Fixing a jewel onto a piece of gear at the jeweller's bench - the work in hand, for one player, from laying the two on the
/// bench to the last blow or the solder's flow. The rules are the bench's own:
/// <list type="bullet">
/// <item><b>Rivets</b> (<see cref="Rivets"/> of them through the jewel's foot): each set by one blow of the hammer, judged
/// against the blow the material under it wants (<see cref="CraftAssembly.IdealCharge"/>: leather a light one, wood firmer,
/// metal the firmest) by <see cref="CraftAssembly.BlowQuality"/>; harder than <see cref="CraftAssembly.TooHard"/> it crushes
/// leather or splits wood round the rivet, as on an assembly. A loose rivet is drilled out and set again by striking it
/// again.</item>
/// <item><b>Solder</b> (metal gear only): flux, then heat - the solder flows from its flow point
/// (<see cref="CraftJewelry.SolderFlow"/>, over a fitted foot's gap of <see cref="SolderGap"/> mm); past
/// <see cref="Overheat"/> × the flow point the metal pits.</item>
/// <item><b>The stone</b> is already in its setting: the torch's heat cracks a heat-sensitive or tender stone as it does on
/// the bench (<see cref="CraftJewelry.Solder"/>), and a blow harder than <see cref="CraftJewelry.ChipPress"/> of the
/// hammer's full charge chips a brittle one (toughness under <see cref="CraftJewelry.ChipToughness"/>) - the bench's rule
/// for a setting pushed too hard.</item>
/// </list>
/// </summary>
public sealed class CraftGearFixWork
{
    /// <summary>Rivets through a jewel's foot.</summary>
    public const int Rivets = 2;
    /// <summary>
    /// The gap (mm) between a jewel's foot filed to its place and the gear under it. Silver brazing is usually given joint
    /// clearances of about 0.025-0.125 mm; a foot fitted by hand sits within that. (The bench counts any gap against the
    /// solder's reach, as it does a seam's: soldered on, a jewel holds a little less than a perfect seam.)
    /// </summary>
    public const double SolderGap = 0.05;
    /// <summary>A rivet set worse than this does not hold (the bench marks such a rivet a loose joint).</summary>
    public const double LooseRivet = 0.4;
    /// <summary>The solder taken that holds (the bench's own: a soldered joint is done from half its solder).</summary>
    public const double SolderHolds = 0.5;
    /// <summary>The share of the flow point past which the metal pits and firescales (the bench's).</summary>
    public const double Overheat = 1.12;
    /// <summary>The share of the flow point from which a sensitive stone in its setting feels the heat (the bench's).</summary>
    public const double HeatReachesStone = 0.6;
    /// <summary>A stone tougher than this is not hurt by the heat unless it is heat-sensitive (the bench's).</summary>
    public const double HeatTender = 0.45;

    public string gearId = "", jewelId = "", site = "";
    public CraftGearKind kind;
    public CraftGearMaterial material;
    public CraftGearMethod method;
    /// <summary>Is there a stone in the jewel (a jewel of the bench's making; a trinket of another kind has none known)?</summary>
    public bool hasStone;
    public double toughness = 1;
    public bool heatSensitive;

    private readonly double[] rivet = new double[Rivets];
    private readonly bool[] struck = new bool[Rivets];
    /// <summary>Leather crushed or wood split round the rivets (0-1): it takes from their hold, as on an assembly.</summary>
    public double gearHarm;
    public double flux, solder, overheated;
    /// <summary>What the work did to the jewel's stone (0-1).</summary>
    public double harm;
    public int blows, heats;
    /// <summary>What the last step did, in words (what the player's screen shows).</summary>
    public string said = "";

    /// <summary>The blow that sets a rivet best through this material, as the hammer's charge (the bench's own, see <see cref="CraftAssembly.IdealCharge"/>).</summary>
    public static double IdealCharge(CraftGearMaterial m) => m == CraftGearMaterial.Leather ? 0.6 : m == CraftGearMaterial.Wood ? 0.7 : 0.8;

    /// <summary>Can <paramref name="m"/> take this method? (Solder needs metal.)</summary>
    public static bool Takes(CraftGearMaterial m, CraftGearMethod how) => how == CraftGearMethod.Rivet || m == CraftGearMaterial.Metal;

    /// <summary>How rivet <paramref name="i"/> holds (0-1; 0 when not set yet).</summary>
    public double RivetHold(int i) => i >= 0 && i < Rivets ? rivet[i] : 0;

    /// <summary>Has rivet <paramref name="i"/> been set?</summary>
    public bool RivetSet(int i) => i >= 0 && i < Rivets && struck[i];

    /// <summary>
    /// One blow on rivet <paramref name="index"/>: <paramref name="force"/> = 4 × the hammer's charge (a hammer request's
    /// <c>a</c>). A new rivet each time - a loose one is drilled out first. Returns what it did, in words.
    /// </summary>
    public string Strike(int index, double force)
    {
        index = Math.Max(0, Math.Min(Rivets - 1, index));
        double charge = Math.Max(0, force) / 4;
        double r = charge / IdealCharge(material);
        double q = CraftAssembly.BlowQuality(r);
        string harmWords = "";
        if (r > CraftAssembly.TooHard)
        {
            double k = material == CraftGearMaterial.Leather ? 0.12 : material == CraftGearMaterial.Wood ? 0.1 : 0;
            if (k > 0)
            {
                gearHarm = Math.Min(1, gearHarm + k * (r - CraftAssembly.TooHard) / 0.25 / Rivets * 4);
                harmWords = material == CraftGearMaterial.Leather ? ": it crushed the leather round it" : ": it split the wood round it";
            }
        }
        if (hasStone && charge > CraftJewelry.ChipPress && toughness < CraftJewelry.ChipToughness)
        {
            double sev = (charge - CraftJewelry.ChipPress) * 2 * (1 - toughness);
            harm = CraftMath.Clamp01(harm + sev);
            harmWords += harmWords.Length > 0 ? ", and the blow chipped the stone" : ": the blow jarred the stone and chipped it";
        }
        rivet[index] = q;
        struck[index] = true;
        blows++;
        return $"{CraftAssembly.BlowWords(r)}: the rivet is {(q >= 0.85 ? "set tight" : q >= 0.6 ? "set" : q >= LooseRivet ? "set, but not tight" : "loose")}{harmWords}.";
    }

    /// <summary>Flux brushed over <paramref name="cover"/> of the joint (0-1): the most brushed counts.</summary>
    public string ApplyFlux(double cover)
    {
        flux = Math.Max(flux, CraftMath.Clamp01(cover));
        return flux >= 0.9 ? "The joint is fluxed all over." : flux >= 0.5 ? "The joint is partly fluxed." : "A little flux on the joint.";
    }

    /// <summary>The torch brought to <paramref name="heat"/> × the solder's flow point (0-1.6). Returns what it did, in words.</summary>
    public string Heat(double heat)
    {
        heat = Math.Max(0, heat);
        double flow = CraftMath.Clamp01(CraftJewelry.SolderFlow(heat, flux, SolderGap));
        solder = Math.Max(solder, flow);
        heats++;
        var said = new StringBuilder(flow >= SolderHolds ? "The solder flows into the joint" : heat < 0.85 ? "Not hot enough: the solder has not flowed" : flux < 0.5 ? "The solder balls up: there is too little flux" : "The solder only partly flows");
        if (heat > Overheat)
        {
            overheated = CraftMath.Clamp01(overheated + (heat - Overheat) * 2);
            said.Append("; too hot: the metal pits and firescales");
        }
        if (hasStone && heat > HeatReachesStone && (heatSensitive || toughness < HeatTender))
        {
            double sev = (heat - HeatReachesStone) * (heatSensitive ? 1.5 : 0.6);
            harm = CraftMath.Clamp01(harm + sev);
            said.Append("; the heat reached the stone in its setting");
        }
        return said.Append('.').ToString();
    }

    /// <summary>How firmly the jewel is held so far (0-1).</summary>
    public double Fix
    {
        get
        {
            if (method == CraftGearMethod.Solder)
                return CraftMath.Clamp01(solder * (1 - 0.6 * Math.Min(1, overheated)));
            double sum = 0;
            for (int i = 0; i < Rivets; i++)
                sum += struck[i] ? rivet[i] : 0;
            return CraftMath.Clamp01(sum / Rivets * (1 - gearHarm));
        }
    }

    /// <summary>Does the jewel hold - can the work be finished? <paramref name="why"/> says what is still wanting.</summary>
    public bool Holds(out string why)
    {
        why = "";
        if (method == CraftGearMethod.Solder)
        {
            if (solder < SolderHolds)
            {
                why = flux < 0.5 ? "The solder has not taken: flux the joint, then heat it until the solder flows." : "The solder has not taken: heat it until the solder flows.";
                return false;
            }
            return true;
        }
        for (int i = 0; i < Rivets; i++)
        {
            if (!struck[i])
            {
                why = $"Rivet {i + 1} is not set yet.";
                return false;
            }
            if (rivet[i] < LooseRivet)
            {
                why = $"Rivet {i + 1} is loose: drill it out and strike a new one.";
                return false;
            }
        }
        if (Fix < LooseRivet)
        {
            why = material == CraftGearMaterial.Leather ? "The leather round the rivets is crushed: they will not hold." : "The wood round the rivets is split: they will not hold.";
            return false;
        }
        return true;
    }

    /// <summary>The jewel as it is fixed now.</summary>
    public CraftFixedJewel Result() => new CraftFixedJewel
    {
        jewelId = jewelId, site = site, method = method,
        fix = CraftSetGear.Milli(Fix) / 1000.0, harm = CraftSetGear.Milli(harm) / 1000.0,
    };

    /// <summary>What the player's screen shows of this work (the server sends it to a player on another machine).</summary>
    public CraftGearFixView View()
    {
        var v = new CraftGearFixView
        {
            gearId = gearId, jewelId = jewelId, site = site, method = method, material = material, hasStone = hasStone,
            flux = flux, solder = solder, overheated = overheated, gearHarm = gearHarm, harm = harm, fix = Fix,
            said = said ?? "",
        };
        v.holds = Holds(out v.why);
        for (int i = 0; i < Rivets; i++)
            v.rivets[i] = struck[i] ? rivet[i] : -1;
        return v;
    }
}

/// <summary>
/// What a player's screen shows of the jewel they are fixing onto gear (<see cref="CraftGearFixWork.View"/>): written as a short
/// text (<see cref="Encode"/>) the server sends that player, and read back only when it is exactly such a text.
/// </summary>
public sealed class CraftGearFixView
{
    /// <summary>The longest text a view is written as (two ids at their longest, escaped, and a few lines of words).</summary>
    public const int MaxChars = 2048;
    /// <summary>The longest words a view carries on a line.</summary>
    public const int MaxWords = 300;

    public string gearId = "", jewelId = "", site = "";
    public CraftGearMethod method;
    public CraftGearMaterial material;
    public bool hasStone;
    /// <summary>How each rivet holds (0-1), or -1 when it is not set yet.</summary>
    public readonly double[] rivets = { -1, -1 };
    public double flux, solder, overheated, gearHarm, harm, fix;
    public bool holds;
    /// <summary>What is still wanting while it does not hold.</summary>
    public string why = "";
    /// <summary>What the last step did.</summary>
    public string said = "";

    private static string Words(string s)
    {
        if (string.IsNullOrEmpty(s))
            return "";
        s = s.Replace('\n', ' ').Replace('\r', ' ');
        return s.Length > MaxWords ? s.Substring(0, MaxWords) : s;
    }

    private static string Milli(double v) => v < 0 ? "-" : CraftSetGear.Milli(v).ToString(CultureInfo.InvariantCulture);

    /// <summary>"gearfix 1", the ids, place and method; the numbers in thousandths; what is wanting; what the last step did.</summary>
    public string Encode()
    {
        var sb = new StringBuilder("gearfix 1\n");
        sb.Append(CraftSetGear.Escape(gearId)).Append(' ').Append(CraftSetGear.Escape(jewelId)).Append(' ').Append(site.Length > 0 ? site : "-")
            .Append(' ').Append(method == CraftGearMethod.Solder ? 's' : 'r')
            .Append(' ').Append(material == CraftGearMaterial.Leather ? 'l' : material == CraftGearMaterial.Wood ? 'w' : 'm')
            .Append(' ').Append(hasStone ? '1' : '0').Append('\n');
        sb.Append(Milli(rivets[0])).Append(' ').Append(Milli(rivets[1])).Append(' ').Append(Milli(flux)).Append(' ').Append(Milli(solder))
            .Append(' ').Append(Milli(overheated)).Append(' ').Append(Milli(gearHarm)).Append(' ').Append(Milli(harm)).Append(' ').Append(Milli(fix))
            .Append(' ').Append(holds ? '1' : '0').Append('\n');
        sb.Append(Words(why)).Append('\n').Append(Words(said));
        return sb.ToString();
    }

    private static bool Number(string s, bool mayBeUnset, out double v)
    {
        v = -1;
        if (mayBeUnset && s == "-")
            return true;
        if (s.Length == 0 || s.Length > 4 || s.Length > 1 && s[0] == '0')
            return false;
        foreach (char c in s)
            if (c < '0' || c > '9') return false;
        int n = int.Parse(s, NumberStyles.None, CultureInfo.InvariantCulture);
        if (n > 1000)
            return false;
        v = n / 1000.0;
        return true;
    }

    /// <summary>Reads a view written by <see cref="Encode"/>; false for anything else (nothing is taken from a text that is not exactly one).</summary>
    public static bool TryDecode(string text, out CraftGearFixView view)
    {
        view = null;
        if (string.IsNullOrEmpty(text) || text.Length > MaxChars)
            return false;
        string[] lines = text.Split('\n');
        if (lines.Length != 5 || lines[0] != "gearfix 1")
            return false;
        string[] a = lines[1].Split(' ');
        string[] n = lines[2].Split(' ');
        if (a.Length != 6 || n.Length != 9)
            return false;
        var v = new CraftGearFixView();
        if (!CraftSetGear.TryUnescape(a[0], out v.gearId) || v.gearId.Length == 0 || v.gearId.Length > CraftSetGear.MaxIdLength
            || !CraftSetGear.TryUnescape(a[1], out v.jewelId) || v.jewelId.Length == 0 || v.jewelId.Length > CraftSetGear.MaxIdLength)
            return false;
        if (a[2] != "-" && !CraftGearSites.IsSite(a[2]))
            return false;
        v.site = a[2] == "-" ? "" : a[2];
        if (a[3] != "r" && a[3] != "s" || a[4] != "m" && a[4] != "l" && a[4] != "w" || a[5] != "0" && a[5] != "1")
            return false;
        v.method = a[3] == "s" ? CraftGearMethod.Solder : CraftGearMethod.Rivet;
        v.material = a[4] == "l" ? CraftGearMaterial.Leather : a[4] == "w" ? CraftGearMaterial.Wood : CraftGearMaterial.Metal;
        v.hasStone = a[5] == "1";
        if (!Number(n[0], true, out v.rivets[0]) || !Number(n[1], true, out v.rivets[1]) || !Number(n[2], false, out v.flux) || !Number(n[3], false, out v.solder)
            || !Number(n[4], false, out v.overheated) || !Number(n[5], false, out v.gearHarm) || !Number(n[6], false, out v.harm) || !Number(n[7], false, out v.fix)
            || n[8] != "0" && n[8] != "1")
            return false;
        v.holds = n[8] == "1";
        if (lines[3].Length > MaxWords || lines[4].Length > MaxWords || lines[3].IndexOf('\r') >= 0 || lines[4].IndexOf('\r') >= 0)
            return false;
        v.why = lines[3];
        v.said = lines[4];
        view = v;
        return true;
    }
}
