using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The land of the houses that House Model rents out. A house alone gets a rectangle: all that belongs to it (walls, steps, the edge
/// of the roof), a little ground around, and the garden. Beside a neighbour the land ends half way between the two houses; at a
/// property made by hand, a field, or a big thing that stands there, it ends in front of it. So the lands never overlap, as the
/// Housing system wants it, however close the houses stand.
/// </summary>
public static class HouseLand
{
    private const float Around = 0.5f, InFront = 0.25f; // metres of ground beside and behind the house, and towards the street
    private const float GardenEdge = 0.3f; // metres from a garden to the edge of the land
    private const float OneInAnother = 0.6f; // two houses that stand deeper in each other than this are worth a word
    private const float AsGood = 0.013f; // directions in which two houses reach into each other this much alike are as good as one another
    private const float Slanting = 0.25f; // homes of a row that reach this far over one another, left and right, stand slanting
    private const float Hair = 0.005f; // each land ends this much before the line to its neighbour: they touch, and never overlap by a rounding
    private const int SmallestGarden = 2;

    // ================================================================== outlines seen from above
    /// <summary>A straight line on the ground and the side of it that is kept: where Dot(away, point) is at most <see cref="at"/>.</summary>
    private readonly struct Line
    {
        public readonly Vector2 away;
        public readonly float at;

        public Line(Vector2 away, float at)
        {
            this.away = away;
            this.at = at;
        }

        public Line OtherSide => new Line(-away, -at);
        public Line Moved(float metres) => new Line(away, at + metres);
    }

    /// <summary>What lies on the line's side of an outline.</summary>
    private static List<Vector2> Cut(IList<Vector2> outline, Line line)
    {
        var kept = new List<Vector2>();
        for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
        {
            float a = Vector2.Dot(line.away, outline[j]) - line.at, b = Vector2.Dot(line.away, outline[i]) - line.at;
            if (a > 0f != b > 0f) kept.Add(Vector2.LerpUnclamped(outline[j], outline[i], a / (a - b)));
            if (b <= 0f) kept.Add(outline[i]);
        }
        return Tidy(kept);
    }

    /// <summary>What lies on the side of all lines; fewer than 3 points when nothing does.</summary>
    private static List<Vector2> Cut(List<Vector2> outline, IEnumerable<Line> lines) => lines.Aggregate(new List<Vector2>(outline), (rest, line) => rest.Count < 3 ? rest : Cut(rest, line));

    /// <summary>An outline without points that lie on one another or on a straight edge.</summary>
    private static List<Vector2> Tidy(List<Vector2> outline)
    {
        const float hair = 0.001f;
        for (bool again = true; again && outline.Count >= 3;)
        {
            again = false;
            for (int i = 0; i < outline.Count && outline.Count >= 3; i++)
            {
                Vector2 a = outline[(i + outline.Count - 1) % outline.Count], b = outline[i], c = outline[(i + 1) % outline.Count];
                Vector2 along = c - a;
                bool needless = (b - a).sqrMagnitude < hair * hair || (along.sqrMagnitude > hair * hair && Mathf.Abs(Cross(along.normalized, b - a)) < hair && Vector2.Dot(b - a, c - b) > 0f);
                if (!needless) continue;
                outline.RemoveAt(i--);
                again = true;
            }
        }
        return outline;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    private static float Farthest(IList<Vector2> outline, Vector2 direction)
    {
        float most = float.MinValue;
        foreach (Vector2 p in outline) most = Mathf.Max(most, Vector2.Dot(direction, p));
        return most;
    }

    /// <summary>
    /// Metres between two outlines without hollows - or, below 0, how far they reach into each other - and the line half way
    /// between them, <paramref name="a"/> on its side.
    /// </summary>
    private static float Gap(IList<Vector2> a, IList<Vector2> b, out Line between)
    {
        // The direction in which they reach into each other the least: that of an edge of one of them.
        float least = float.MaxValue;
        between = default;
        for (int k = 0; k < 2; k++)
        {
            IList<Vector2> edges = k == 0 ? a : b;
            float turn = Mathf.Sign(HousingGeometry.SignedArea(edges)) * (k == 0 ? 1f : -1f);
            for (int i = 0, j = edges.Count - 1; i < edges.Count; j = i++)
            {
                Vector2 edge = edges[i] - edges[j];
                if (edge.sqrMagnitude < 1e-8f) continue;
                Vector2 away = new Vector2(edge.y, -edge.x).normalized * turn; // from a towards b
                float mine = Farthest(a, away), theirs = -Farthest(b, -away);
                if (mine - theirs >= least - AsGood) continue; // walls that touch: the first one, not the one that rounding makes the best today
                least = mine - theirs;
                between = new Line(away, (mine + theirs) * 0.5f);
            }
        }
        if (least > -0.01f) return -least;

        // Apart: half way between the two points that are closest.
        Vector2 from = a[0], to = b[0];
        Closest(a, b, ref from, ref to);
        Closest(b, a, ref to, ref from);
        Vector2 way = to - from;
        if (way.sqrMagnitude < 1e-4f) return -least;
        between = new Line(way.normalized, Vector2.Dot(way.normalized, (from + to) * 0.5f));
        return way.magnitude;
    }

    /// <summary>Is one of <paramref name="points"/> closer to an edge of the other outline than the two points found so far?</summary>
    private static void Closest(IList<Vector2> points, IList<Vector2> outline, ref Vector2 point, ref Vector2 onOutline)
    {
        foreach (Vector2 p in points)
            for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
            {
                Vector2 edge = outline[i] - outline[j];
                Vector2 q = outline[j] + edge * Mathf.Clamp01(Vector2.Dot(p - outline[j], edge) / Mathf.Max(1e-8f, edge.sqrMagnitude));
                if ((q - p).sqrMagnitude >= (onOutline - point).sqrMagnitude) continue;
                point = p;
                onOutline = q;
            }
    }

    private static bool Meet(IList<Vector2> a, IList<Vector2> b) => Gap(a, b, out _) < -0.001f;

    /// <summary>Any outline as pieces without hollows.</summary>
    private static IEnumerable<IList<Vector2>> Pieces(List<Vector2> outline)
    {
        outline = Tidy(new List<Vector2>(outline));
        if (outline.Count < 3) return Enumerable.Empty<IList<Vector2>>();
        float turn = Mathf.Sign(HousingGeometry.SignedArea(outline));
        for (int i = 0; i < outline.Count; i++)
            if (Cross(outline[(i + 1) % outline.Count] - outline[i], outline[(i + 2) % outline.Count] - outline[(i + 1) % outline.Count]) * turn < 0f)
                return HousingGeometry.Triangulate(outline);
        return new[] { outline };
    }

    private static bool Same(IList<Vector2> a, IList<Vector2> b)
    {
        if (a == null || b == null || a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if ((a[i] - b[i]).sqrMagnitude > 1e-6f) return false;
        return true;
    }

    // ================================================================== the houses
    /// <summary>All outlines of a run are measured from here: near the houses, so they are exact far from the world's origin too.</summary>
    private static Vector3 origin;

    private static Vector2 Flat(Vector3 world) => new Vector2(world.x - origin.x, world.z - origin.z);
    private static List<Vector2> Flat(IEnumerable<Vector2> world) => world.Select(p => Flat(new Vector3(p.x, 0f, p.y))).ToList();
    private static List<Vector2> Local(Property p, IEnumerable<Vector2> flat) => flat.Select(v => p.Local(new Vector3(v.x + origin.x, 0f, v.y + origin.z))).ToList();

    /// <summary>A house of the pack in the open scenes, seen from above.</summary>
    private sealed class Site
    {
        public readonly HouseModel house;
        public readonly HousePlans.Plan plan;
        /// <summary>What House Model made to rent it out, or null.</summary>
        public readonly HouseRenting renting;
        /// <summary>Its walls at street level, these with its own fields and pens, and the box around all that belongs to it: outlines without hollows.</summary>
        public readonly List<Vector2> walls, yard, full;
        /// <summary>The land it would have if it stood alone.</summary>
        public readonly List<Vector2> wish;

        public Site(HouseModel house, HousePlans.Plan plan)
        {
            this.house = house;
            this.plan = plan;
            renting = house.GetComponentInChildren<HouseRenting>(true);
            List<Vector2> own = HousePlans.Points(plan.walls);
            walls = Seen(HousingGeometry.ConvexHull(own));
            Rect box = Both(Both(HousingGeometry.Bounds(own), plan.Ground), plan.Roof);
            foreach (SoilField field in HouseStations.Own<SoilField>(house)) own.AddRange(Corners(field.transform, field.layout.outline));
            foreach (AnimalPen pen in HouseStations.Own<AnimalPen>(house)) own.AddRange(Corners(pen.transform, pen.outline));
            yard = Seen(HousingGeometry.ConvexHull(own));
            box = Both(box, HousingGeometry.Bounds(own));
            full = Seen(Corners(box));
            Vector3 scale = house.transform.lossyScale;
            float x = Around / Mathf.Abs(scale.x), z = Around / Mathf.Abs(scale.z);
            box = Rect.MinMaxRect(box.xMin - x, box.yMin - InFront / Mathf.Abs(scale.z), box.xMax + x, box.yMax + z);
            if (renting != null)
                foreach (HouseRenting.Home home in renting.homes)
                    if (GardenGround(house, HomeOf(plan, home.number), renting.gardenSide, out Vector3 from, out Vector3 to, out Vector3 outwards))
                        foreach (Vector3 corner in new[] { from, to, from + outwards * (renting.gardenSize.y + Around), to + outwards * (renting.gardenSize.y + Around) })
                        {
                            Vector3 p = house.transform.InverseTransformPoint(corner);
                            box = Both(box, Rect.MinMaxRect(p.x, p.z, p.x, p.z));
                        }
            wish = Seen(Corners(box));
        }

        /// <summary>The corners of a field or a pen, on the house's own ground.</summary>
        private IEnumerable<Vector2> Corners(Transform at, IEnumerable<Vector2> outline) =>
            (outline ?? Enumerable.Empty<Vector2>()).Select(c => house.transform.InverseTransformPoint(at.TransformPoint(c.x, 0f, c.y))).Select(p => new Vector2(p.x, p.z));

        /// <summary>Points of the house's own ground, as they lie in the scene.</summary>
        public List<Vector2> Seen(IEnumerable<Vector2> own) => own.Select(p => Flat(house.transform.TransformPoint(p.x, 0f, p.y))).ToList();

        private static Rect Both(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
        private static Vector2[] Corners(Rect r) => new[] { new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax) };
    }

    private static HousePlans.Home HomeOf(HousePlans.Plan plan, int number) => number >= 0 && number < plan.homes.Length ? plan.homes[number] : plan.whole;

    private static List<Site> Sites()
    {
        var sites = new List<Site>();
        foreach (HouseModel house in UnityVersionCompat.FindObjectsByType<HouseModel>(FindObjectsInactive.Exclude))
        {
            HousePlans.Plan plan = HousePlans.Of(house);
            if (plan != null) sites.Add(new Site(house, plan));
        }
        return sites;
    }

    /// <summary>
    /// The line between two houses, <paramref name="a"/> on its side: half way between all that belongs to them; when their roofs
    /// reach over each other, half way between their walls. <paramref name="walls"/>: metres between those (below 0: the houses stand
    /// in each other). It is the same line whichever of the two is asked for.
    /// </summary>
    private static Line Between(Site a, Site b, out float walls)
    {
        Vector3 p = a.house.transform.position, q = b.house.transform.position;
        bool swapped = p.x != q.x ? p.x > q.x : p.z != q.z ? p.z > q.z : p.y > q.y;
        (Site first, Site second) = swapped ? (b, a) : (a, b);
        walls = 1f;
        if (Gap(first.full, second.full, out Line line) < 0.02f && Gap(first.yard, second.yard, out line) < 0.02f) walls = Gap(first.walls, second.walls, out line);
        return swapped ? line.OtherSide : line;
    }

    // ================================================================== fitting
    /// <summary>
    /// Fits the land of these houses to what stands around them, and that of the houses rented out before to them: only a land that
    /// was changed by hand stays as it is. <paramref name="gardens"/>: gardens that were changed by hand are made anew too.
    /// What needs a look afterwards comes back in <paramref name="notes"/>, what is just good to know in <paramref name="hints"/>.
    /// </summary>
    public static void Fit(ICollection<HouseRenting> asked, bool gardens, List<string> notes, List<string> hints)
    {
        if (asked.Count == 0) return;
        origin = asked.First().transform.position;
        List<Site> sites = Sites();
        List<Site> work = sites.Where(s => s.renting != null && asked.Contains(s.renting)).ToList();
        work.AddRange(sites.Where(s => s.renting != null && !asked.Contains(s.renting) && !ChangedByHand(s.renting) && work.Any(w => Meet(w.wish, s.wish))).ToList());
        HousingSceneObjects scene = HousingSceneObjects.Open();
        List<KeyValuePair<string, IList<Vector2>>> others = Others(scene, work);
        var changed = new List<KeyValuePair<Site, HouseRenting.Home>>();
        foreach (Site site in work)
        {
            var lines = new List<Line>();
            foreach (Site other in sites)
            {
                if (other == site || !Meet(site.wish, other.wish)) continue;
                lines.Add(Between(site, other, out float walls).Moved(-Hair));
                if (walls < -OneInAnother && asked.Contains(site.renting))
                    notes.Add($"'{site.house.name}' and '{other.house.name}' stand {-walls:0.0} m into each other: move one of them, then press Fit Land Again.");
            }
            if (site.renting.letting == HouseRenting.Letting.RoomsByTheNight) FitInn(site, lines);
            else FitHomes(site, lines, others, notes, changed);
        }
        Physics.SyncTransforms();
        foreach (KeyValuePair<Site, HouseRenting.Home> c in changed)
        {
            Property p = c.Value.property;
            bool isAsked = asked.Contains(c.Key.renting);
            StopAtThings(p, scene, isAsked ? hints : new List<string>());
            LetRoofsReachOver(c.Key, p, sites, scene);
            PlaceGarden(c.Key, c.Value, gardens && isAsked, isAsked, notes, hints);
            if (!isAsked && !Same(c.Value.land, p.land)) hints.Add($"The land of '{p.DisplayName}' was fitted again, to a house beside it.");
            c.Value.land = new List<Vector2>(p.land);
            c.Value.house = new List<Vector2>(p.house);
            Keep(p);
            Keep(c.Key.renting);
        }
    }

    /// <summary>Were the outlines of a house changed since they were last fitted? Then they are left alone.</summary>
    public static bool ChangedByHand(HouseRenting renting) => renting.homes.Any(h => h.property != null && (!Same(h.property.land, h.land) || !Same(h.property.house, h.house)));

    /// <summary>What else has ground of its own: properties and inns made by hand (and those changed by hand), and fields that belong to none.</summary>
    private static List<KeyValuePair<string, IList<Vector2>>> Others(HousingSceneObjects scene, List<Site> work)
    {
        var others = new List<KeyValuePair<string, IList<Vector2>>>();
        void Add(string name, List<Vector2> world)
        {
            if (world == null || world.Count < 3 || !HousingGeometry.IsSimple(world)) return;
            foreach (IList<Vector2> piece in Pieces(Flat(world))) others.Add(new KeyValuePair<string, IList<Vector2>>(name, piece));
        }

        var fitted = new HashSet<Property>(work.SelectMany(s => s.renting.homes).Select(h => h.property));
        var owned = new HashSet<SoilField>();
        foreach (Property p in scene.properties)
        {
            if (p == null) continue;
            owned.UnionWith(HousingEditors.GardensOf(p));
            if (!fitted.Contains(p)) Add(p.DisplayName, p.LandWorld());
        }
        foreach (Inn inn in scene.inns)
            if (inn != null && inn.GetComponentInParent<HouseRenting>(true) == null) // the inns made here are houses: the line between the houses
                Add(inn.DisplayName, inn.AreaWorld());
        foreach (SoilField field in scene.fields)
            if (field != null && field.layout != null && !owned.Contains(field))
                Add(field.DisplayName, HousingGeometry.ToWorld(field.layout.outline, field.transform.position, field.transform.rotation));
        return others;
    }

    private static void FitHomes(Site site, List<Line> lines, List<KeyValuePair<string, IList<Vector2>>> others, List<string> notes, List<KeyValuePair<Site, HouseRenting.Home>> changed)
    {
        List<Vector2> land = Cut(site.wish, lines);
        foreach (KeyValuePair<string, IList<Vector2>> other in others)
        {
            if (land.Count < 3 || !Meet(land, other.Value)) continue;
            float gap = Gap(site.walls, other.Value, out Line line);
            if (gap > 0.01f) land = Cut(land, line.Moved(gap * 0.5f - Hair)); // right in front of it
            else notes.Add($"The walls of '{site.house.name}' stand on ground that belongs to '{other.Key}': move the house, or change that outline.");
        }
        foreach (HouseRenting.Home home in site.renting.homes)
        {
            Property p = home.property;
            if (p == null) continue;
            HousePlans.Home plan = HomeOf(site.plan, home.number);
            List<Line> party = PartyWalls(site, home.number).ToList();
            List<Vector2> whole = site.Seen(HousePlans.Points(plan.outline)), walls = Cut(whole, lines.Concat(party)); // walls that touch the neighbour's end at the line too
            if (walls.Count < 3 || !HousingGeometry.IsSimple(walls) || HousingGeometry.Area(walls) < HousingValidation.MinHouseArea) walls = whole;
            List<Vector2> own = Cut(land, party);
            if (own.Count < 3 || !HousingGeometry.Holds(own, walls)) own = walls; // no ground left but its own
            Undo.RecordObject(p, "Fit Land");
            Undo.RecordObject(site.renting, "Fit Land");
            p.land = Local(p, own);
            p.house = Local(p, walls);
            changed.Add(new KeyValuePair<Site, HouseRenting.Home>(site, home));
        }
    }

    /// <summary>
    /// The homes of a row share walls: the lines along those of one home, half way between it and each of the others. They run straight
    /// from the street to the back, but in a bent row, where the homes stand slanting, along the wall between the two.
    /// </summary>
    private static IEnumerable<Line> PartyWalls(Site site, int number)
    {
        if (number < 0 || number >= site.plan.homes.Length) yield break;
        List<Vector2> own = HousePlans.Points(site.plan.homes[number].outline);
        Rect mine = HousingGeometry.Bounds(own);
        for (int i = 0; i < site.plan.homes.Length; i++)
        {
            if (i == number) continue;
            List<Vector2> other = HousePlans.Points(site.plan.homes[i].outline);
            Rect theirs = HousingGeometry.Bounds(other);
            bool right = theirs.center.x > mine.center.x;
            if ((right ? mine.xMax - theirs.xMin : theirs.xMax - mine.xMin) > Slanting)
            {
                List<Vector2> a = site.Seen(HousingGeometry.ConvexHull(i > number ? own : other)), b = site.Seen(HousingGeometry.ConvexHull(i > number ? other : own));
                Gap(a, b, out Line line); // the same line, whichever of the two is asked for
                yield return (i > number ? line : line.OtherSide).Moved(-Hair);
                continue;
            }
            float x = right ? (mine.xMax + theirs.xMin) * 0.5f : (mine.xMin + theirs.xMax) * 0.5f;
            List<Vector2> wall = site.Seen(new[] { new Vector2(x, 0f), new Vector2(x, 1f), new Vector2(x + (right ? 1f : -1f), 0f) });
            Vector2 along = (wall[1] - wall[0]).normalized, away = new Vector2(along.y, -along.x);
            if (Vector2.Dot(away, wall[2] - wall[0]) < 0f) away = -away;
            yield return new Line(away, Vector2.Dot(away, wall[0]) - Hair);
        }
    }

    /// <summary>An inn has no land, only its walls: where those (or its rooms upstairs) reach over to a neighbour's side, each keeps its half.</summary>
    private static void FitInn(Site site, List<Line> lines)
    {
        Inn inn = site.renting.inn;
        if (inn == null) return;
        List<Vector2> Fitted(IEnumerable<Vector2> own, System.Func<Vector3, Vector2> local, List<Vector2> now)
        {
            List<Vector2> outline = Cut(site.Seen(own), lines);
            return outline.Count < 3 || !HousingGeometry.IsSimple(outline) ? now : outline.Select(v => local(new Vector3(v.x + origin.x, 0f, v.y + origin.z))).ToList();
        }

        Undo.RecordObject(inn, "Fit Land");
        inn.area = Fitted(HousePlans.Points(site.plan.inn.Length > 0 ? site.plan.inn : site.plan.whole.outline), inn.Local, inn.area);
        Keep(inn);
        foreach (InnRoom room in inn.rooms)
        {
            HousePlans.Room plan = room == null ? null : System.Array.Find(site.plan.rooms, r => r.name == room.gameObject.name);
            if (plan == null) continue;
            Undo.RecordObject(room, "Fit Land");
            room.area = Fitted(HousePlans.Points(plan.outline), room.Local, room.area);
            Keep(room);
        }
    }

    // ================================================================== what stands around
    /// <summary>
    /// Where something big stands on the land - another building, a wall, a well -, the land ends in front of it. Not where that would
    /// take ground from under the house: then it is left for the Housing checks to tell.
    /// </summary>
    private static void StopAtThings(Property p, HousingSceneObjects scene, List<string> hints)
    {
        var hopeless = new HashSet<GameObject>();
        var stopped = new List<string>();
        for (int i = 0; i < 12; i++)
        {
            GameObject thing = HousingValidation.OverlapsOf(p, scene).errorObjects.OfType<GameObject>().FirstOrDefault(o => !hopeless.Contains(o) && o.GetComponentInParent<HouseModel>(true) == null);
            if (thing == null) break;
            if (!StopAt(p, thing)) hopeless.Add(thing);
            else if (!stopped.Contains(thing.name)) stopped.Add(thing.name);
        }
        if (stopped.Count > 0) hints.Add($"The land of '{p.DisplayName}' ends at {string.Join(", ", stopped.Select(s => $"'{s}'"))}, standing beside the house.");
    }

    private static bool StopAt(Property p, GameObject thing)
    {
        float bottom = p.transform.position.y + HousingValidation.FlatGround, top = p.transform.position.y + p.floors * p.floorHeight + HousingValidation.RoofClearance;
        Rect land = HousingGeometry.Bounds(p.land);
        var points = new List<Vector2>();
        foreach (Collider c in thing.GetComponentsInChildren<Collider>())
        {
            Bounds b = c.bounds;
            if (!c.enabled || c.isTrigger || b.max.y <= bottom || b.min.y >= top) continue;
            List<Vector3> corners = c is BoxCollider box
                ? HousingGeometry.BoxFootprint(c.transform.TransformPoint(box.center), Vector3.Scale(box.size, c.transform.lossyScale), c.transform.rotation).Select(v => new Vector3(v.x, 0f, v.y)).ToList()
                : new List<Vector3> { b.min, new Vector3(b.min.x, 0f, b.max.z), b.max, new Vector3(b.max.x, 0f, b.min.z) };
            List<Vector2> seen = corners.Select(p.Local).ToList();
            if (HousingGeometry.Bounds(seen).Overlaps(land)) points.AddRange(seen);
        }
        if (points.Count == 0) return false;
        List<Vector2> best = null;
        foreach (Vector2 away in new[] { Vector2.right, Vector2.left, Vector2.up, Vector2.down })
        {
            List<Vector2> rest = Cut(p.land, new Line(away, -Farthest(points, -away) - 0.02f));
            if (rest.Count >= 3 && HousingGeometry.Holds(rest, p.house) && (best == null || HousingGeometry.Area(rest) > HousingGeometry.Area(best))) best = rest;
        }
        if (best == null) return false;
        p.land = best;
        return true;
    }

    /// <summary>
    /// The roof or an upper storey of a house next door may reach over the line between the two (town houses side by side), and walls
    /// that touch stand a little in each other: that house is listed with the property's own models, so that the checks do not take it
    /// for something standing on the land.
    /// </summary>
    private static void LetRoofsReachOver(Site site, Property p, List<Site> sites, HousingSceneObjects scene)
    {
        p.parts.RemoveAll(part => part == null || (part != site.house.gameObject && part.GetComponent<HouseModel>() != null));
        if (!p.parts.Contains(site.house.gameObject)) p.parts.Add(site.house.gameObject);
        HousingOverlaps found = HousingValidation.OverlapsOf(p, scene);
        foreach (GameObject thing in found.errorObjects.Concat(found.warningObjects).OfType<GameObject>())
        {
            HouseModel other = thing.GetComponentInParent<HouseModel>(true);
            Site next = other == null || other == site.house ? null : sites.Find(s => s.house == other);
            if (next == null || p.parts.Contains(other.gameObject)) continue;
            Between(site, next, out float walls);
            if (walls > -OneInAnother) p.parts.Add(other.gameObject);
        }
    }

    // ================================================================== the garden
    /// <summary>
    /// The free ground on one side of a home: its edge towards the house, from and to (world), and one metre outwards. False when
    /// there is none.
    /// </summary>
    private static bool GardenGround(HouseModel house, HousePlans.Home home, HouseRenting.GardenSide side, out Vector3 from, out Vector3 to, out Vector3 outwards)
    {
        from = to = outwards = Vector3.zero;
        if (side == HouseRenting.GardenSide.None) return false;
        Transform t = house.transform;
        bool behind = side == HouseRenting.GardenSide.Behind, left = side == HouseRenting.GardenSide.Left;
        if (Vector3.Dot(Vector3.Cross(t.TransformVector(Vector3.up), t.TransformVector(Vector3.forward)), t.TransformVector(Vector3.right)) < 0f) left = !left; // a mirrored house
        float[] free = behind ? home.back : left ? home.left : home.right;
        if (free == null || free.Length < 3) return false;
        Vector3 At(float along, float away) => t.TransformPoint(behind ? new Vector3(along, 0f, away) : new Vector3(away, 0f, along));
        from = At(free[0], free[2]);
        to = At(free[1], free[2]);
        outwards = At(free[0], free[2] + (left && !behind ? -1f : 1f)) - from;
        outwards.y = 0f;
        outwards.Normalize();
        return true;
    }

    /// <summary>Is there ground for a garden on this side of the house, or of one of its homes?</summary>
    public static bool HasGardenGround(HouseModel house, HousePlans.Home home, HouseRenting.GardenSide side) => GardenGround(house, home, side, out _, out _, out _);

    /// <summary>
    /// Puts the garden on the land: whole metres wide and deep, as big as wished or as big as it fits, on ground where nothing stands.
    /// One that was changed by hand stays as it is unless <paramref name="anew"/>; only when <paramref name="asked"/> for is one taken
    /// away that has no room any more.
    /// </summary>
    private static void PlaceGarden(Site site, HouseRenting.Home home, bool anew, bool asked, List<string> notes, List<string> hints)
    {
        Property p = home.property;
        HouseRenting renting = site.renting;
        SoilField garden = home.garden;
        if (garden == null && !asked) return; // it never had one, or it was taken away by hand
        if (garden != null && !anew && !LiesAt(garden, home.gardenAt, home.gardenSize)) // changed by hand
        {
            if (garden.layout?.outline != null && HousingGeometry.OutsideShare(p.LandWorld(), HousingGeometry.ToWorld(garden.layout.outline, garden.transform.position, garden.transform.rotation)) > HousingValidation.OutsideSlack)
                notes.Add($"The garden of '{p.DisplayName}', which was changed by hand, does not lie on its land any more: look after it.");
            return;
        }
        bool wanted = GardenGround(site.house, HomeOf(site.plan, home.number), renting.gardenSide, out Vector3 from, out Vector3 to, out Vector3 outwards);
        Vector2 centre = default, size = default;
        if (!wanted || !GardenSpot(site.house, p, from, to, outwards, renting.gardenSize, out centre, out size))
        {
            if (wanted) notes.Add($"There is no free ground for a garden at '{p.DisplayName}'" + (asked ? "." : " any more: its garden stays where it is, look after it by hand."));
            if (garden == null || !asked) return;
            p.gardens.Remove(garden);
            renting.made.Remove(garden.gameObject);
            Undo.DestroyObjectImmediate(garden.gameObject);
            home.garden = null;
            return;
        }
        Vector2 along = p.Local(to) - p.Local(from);
        int area = Mathf.RoundToInt(size.x * size.y), wish = renting.gardenSize.x * renting.gardenSize.y;
        if (asked && area * 2 < wish) hints.Add($"The garden of '{p.DisplayName}' is only {size.x:0} × {size.y:0} m: there is no room for more.");
        if (Mathf.Abs(along.y) > Mathf.Abs(along.x)) size = new Vector2(size.y, size.x);
        var at = new Vector3(centre.x, site.house.transform.position.y - p.transform.position.y, centre.y);
        if (garden == null)
        {
            var go = new GameObject("Garden");
            go.transform.SetParent(p.transform, false);
            garden = go.AddComponent<SoilField>();
            garden.layout = new SoilLayout { seed = Random.Range(1, int.MaxValue) };
            _ = garden.FieldId; // its id, made on first use
            Undo.RegisterCreatedObjectUndo(go, "Fit Land");
            renting.made.Add(go);
            p.gardens.RemoveAll(g => g == null); // one that was deleted by hand
            p.gardens.Add(garden);
            home.garden = garden;
        }
        else if (LiesAt(garden, at, size))
        {
            home.gardenAt = at;
            home.gardenSize = size;
            return;
        }
        Undo.RecordObject(garden, "Fit Land");
        Undo.RecordObject(garden.transform, "Fit Land");
        garden.transform.localPosition = home.gardenAt = at;
        garden.transform.localRotation = Quaternion.identity;
        home.gardenSize = size;
        garden.layout.outline = HousingGeometry.Rectangle(Vector2.zero, size);
        Keep(garden);
        Keep(garden.transform);
    }

    /// <summary>Is that how the garden lies on its property?</summary>
    private static bool LiesAt(SoilField garden, Vector3 at, Vector2 size) =>
        garden.transform.localPosition == at && garden.transform.localRotation == Quaternion.identity && Same(garden.layout?.outline, HousingGeometry.Rectangle(Vector2.zero, size));

    /// <summary>
    /// The best place for a garden (its middle on the property's ground, and its size along the house and outwards): the biggest one
    /// that lies on the land with nothing standing on it, near the house and in the middle of it.
    /// </summary>
    private static bool GardenSpot(HouseModel house, Property p, Vector3 from, Vector3 to, Vector3 outwards, Vector2Int wish, out Vector2 centre, out Vector2 size)
    {
        centre = size = default;
        Vector2 start = p.Local(from), along = p.Local(to) - start, away = p.Local(from + outwards) - start;
        float length = along.magnitude;
        along /= length;
        float best = 0f;
        for (float further = 0f; further < 3.1f; further += 0.5f) // when something stands right beside the house
            for (int wide = Mathf.Min(wish.x, Mathf.FloorToInt(length + 0.01f)); wide >= SmallestGarden; wide--)
                for (int deep = wish.y; deep >= SmallestGarden; deep--)
                {
                    if (wide * deep - further <= best) break;
                    for (int k = 0; k * 0.25f <= length - wide + 0.01f; k++) // 0, 0.25 to the right, 0.25 to the left...
                    {
                        Vector2 c = start + along * (length * 0.5f + (k + 1) / 2 * 0.25f * (k % 2 == 0 ? -1f : 1f)) + away * (further + deep * 0.5f);
                        if (!OnLand(p, c, along * (wide * 0.5f + GardenEdge), away * (deep * 0.5f + GardenEdge)) || !Free(house, p, c, along, new Vector2(wide, deep))) continue;
                        best = wide * deep - further;
                        centre = c;
                        size = new Vector2(wide, deep);
                        break;
                    }
                }
        return best > 0f;
    }

    private static bool OnLand(Property p, Vector2 centre, Vector2 along, Vector2 away) =>
        HousingGeometry.Contains(p.land, centre + along + away) && HousingGeometry.Contains(p.land, centre + along - away) &&
        HousingGeometry.Contains(p.land, centre - along + away) && HousingGeometry.Contains(p.land, centre - along - away);

    private static Collider[] near = new Collider[64];

    /// <summary>
    /// Nothing stands on the ground of a garden or hangs over it? (The soil settles on what lies below it: a branch above would lift
    /// it.) The ground itself may rise a little.
    /// </summary>
    private static bool Free(HouseModel house, Property p, Vector2 centre, Vector2 along, Vector2 size)
    {
        Quaternion turn = p.transform.rotation * Quaternion.LookRotation(new Vector3(-along.y, 0f, along.x), Vector3.up);
        Vector3 ground = p.World(centre);
        ground.y = house.transform.position.y;
        return !Any(0.35f, c => !(c is MeshCollider mesh) || mesh.convex) && !Any(1f, c => true);

        bool Any(float above, System.Func<Collider, bool> counts)
        {
            const float top = 20f;
            PhysicsScene physics = p.gameObject.scene.IsValid() ? p.gameObject.scene.GetPhysicsScene() : Physics.defaultPhysicsScene;
            var half = new Vector3(size.x * 0.5f, (top - above) * 0.5f, size.y * 0.5f);
            int n;
            while ((n = physics.OverlapBox(ground + Vector3.up * (above + half.y), half, near, turn, ~HousingSettings.Instance.groundLayers.value, QueryTriggerInteraction.Ignore)) >= near.Length)
                near = new Collider[near.Length * 2];
            for (int i = 0; i < n; i++)
            {
                Collider c = near[i];
                if (c is TerrainCollider || c.transform.IsChildOf(house.transform) || !counts(c)) continue;
                Rigidbody body = c.GetComponentInParent<Rigidbody>();
                if ((body != null && !body.isKinematic) || c.GetComponentInParent<NPC>() != null || c.GetComponentInParent<CombatEntity>() != null) continue; // it walks away
                return true;
            }
            return false;
        }
    }

    // ================================================================== saving
    /// <summary>The scene remembers the change.</summary>
    private static void Keep(Object changed)
    {
        PrefabUtility.RecordPrefabInstancePropertyModifications(changed);
        EditorUtility.SetDirty(changed);
    }
}
