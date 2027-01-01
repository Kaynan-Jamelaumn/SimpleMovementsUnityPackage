using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// Builds low poly trees in code: <see cref="Build"/> turns a species, a foliage and a seed into a flat-shaded mesh
/// (<see cref="LowPolyTreeMeshData"/>) made of closed shells - tapering trunks with root flares, forked branches, lumpy
/// leaf clusters, jagged conifer tiers, serrated palm fronds, hanging willow strands, ribbed cacti... - coloured from
/// <see cref="LowPolyTreePalette"/>. The shading is baked into the colours: lighter high in the canopy and on faces
/// turned up, darker where the rest of the tree or the ground hides the sky (<see cref="TreeOcclusion"/>), every face a
/// little different; snow only settles on faces turned up that see the sky.
/// <para>Deterministic: the same arguments give the same mesh everywhere. The foliage only changes colours and the
/// detail only the facets, never the tree: an oak is the same oak green or snowy, at Low or High detail. Plain C# (no
/// scene objects), so it runs anywhere, on any thread; <see cref="LowPolyTreeFactory"/> turns the result into a mesh and
/// a tree object with an exact collider. The species live in the other LowPolyTreeBuilder files.</para>
/// </summary>
public static partial class LowPolyTreeBuilder
{
    /// <summary>
    /// Builds one tree. The pivot is the foot of the trunk (a log's middle); y = 0 is the ground; units are metres.
    /// A foliage the species does not come in (<see cref="LowPolyTreeCatalog.Supports"/>) is coloured as near as it can.
    /// <paramref name="detail"/> picks between the classic low poly facets and more, smaller ones (the same tree).
    /// </summary>
    public static LowPolyTreeMeshData Build(TreeSpecies species, TreeFoliage foliage, int seed, TreeDetail detail = TreeDetail.High)
    {
        var tree = new Assembly(species, foliage, seed, detail);
        switch (species)
        {
            case TreeSpecies.Pine: BuildPine(tree); break;
            case TreeSpecies.Birch: BuildBirch(tree); break;
            case TreeSpecies.Palm: BuildPalm(tree, false); break;
            case TreeSpecies.AncientOak: BuildOak(tree, true); break;
            case TreeSpecies.Maple: BuildMaple(tree); break;
            case TreeSpecies.Fir: BuildFir(tree); break;
            case TreeSpecies.Cypress: BuildCypress(tree); break;
            case TreeSpecies.Willow: BuildWillow(tree); break;
            case TreeSpecies.Acacia: BuildAcacia(tree); break;
            case TreeSpecies.JungleTree: BuildJungleTree(tree); break;
            case TreeSpecies.DeadTree: BuildDeadTree(tree); break;
            case TreeSpecies.Cactus: BuildCactus(tree); break;
            case TreeSpecies.Bush: BuildBush(tree); break;
            case TreeSpecies.Stump: BuildStump(tree); break;
            case TreeSpecies.FallenLog: BuildFallenLog(tree); break;
            case TreeSpecies.Bamboo: BuildBamboo(tree); break;
            case TreeSpecies.MushroomCluster: BuildMushroomCluster(tree); break;
            case TreeSpecies.GiantMushroom: BuildGiantMushroom(tree); break;
            case TreeSpecies.MushroomTree: BuildMushroomTree(tree); break;
            case TreeSpecies.Redwood: BuildRedwood(tree); break;
            case TreeSpecies.WorldTree: BuildWorldTree(tree); break;
            case TreeSpecies.GoldenWillow: BuildGoldenWillow(tree); break;
            case TreeSpecies.GiantMorel: BuildGiantMorel(tree); break;
            case TreeSpecies.InkCap: BuildInkCap(tree); break;
            case TreeSpecies.FunnelMushroom: BuildFunnelMushroom(tree); break;
            case TreeSpecies.CoralFungus: BuildCoralFungus(tree); break;
            case TreeSpecies.TieredMushroom: BuildTieredMushroom(tree); break;
            case TreeSpecies.CubeTree: BuildCubeTree(tree); break;
            case TreeSpecies.PyramidTree: BuildPyramidTree(tree); break;
            case TreeSpecies.ColumnTree: BuildColumnTree(tree); break;
            case TreeSpecies.CloudTree: BuildCloudTree(tree); break;
            case TreeSpecies.CrystalTree: BuildCrystalTree(tree); break;
            case TreeSpecies.AppleTree: BuildAppleTree(tree); break;
            case TreeSpecies.PearTree: BuildPearTree(tree); break;
            case TreeSpecies.CherryTree: BuildCherryTree(tree); break;
            case TreeSpecies.PlumTree: BuildPlumTree(tree); break;
            case TreeSpecies.PeachTree: BuildPeachTree(tree); break;
            case TreeSpecies.OrangeTree: BuildCitrus(tree, false); break;
            case TreeSpecies.LemonTree: BuildCitrus(tree, true); break;
            case TreeSpecies.CoconutPalm: BuildPalm(tree, true); break;
            case TreeSpecies.BlueberryBush: BuildBlueberryBush(tree); break;
            case TreeSpecies.RaspberryBush: BuildRaspberryBush(tree); break;
            case TreeSpecies.BlackberryBush: BuildBlackberryBush(tree); break;
            case TreeSpecies.RedcurrantBush: BuildRedcurrantBush(tree); break;
            case TreeSpecies.Chamomile: BuildChamomile(tree); break;
            case TreeSpecies.Lavender: BuildLavender(tree); break;
            case TreeSpecies.Mint: BuildMint(tree); break;
            case TreeSpecies.Sage: BuildSage(tree); break;
            case TreeSpecies.Rosemary: BuildRosemary(tree); break;
            case TreeSpecies.Basil: BuildBasil(tree); break;
            case TreeSpecies.Mandrake: BuildMandrake(tree); break;
            case TreeSpecies.Nightshade: BuildNightshade(tree); break;
            case TreeSpecies.Moonpetal: BuildMoonpetal(tree); break;
            case TreeSpecies.Emberroot: BuildEmberroot(tree); break;
            case TreeSpecies.Frostbloom: BuildFrostbloom(tree); break;
            case TreeSpecies.TwilightBloom: BuildTwilightBloom(tree); break;
            case TreeSpecies.Daisy: BuildDaisy(tree); break;
            case TreeSpecies.Poppy: BuildPoppy(tree); break;
            case TreeSpecies.Sunflower: BuildSunflower(tree); break;
            case TreeSpecies.Tulip: BuildTulip(tree); break;
            case TreeSpecies.Bluebell: BuildBluebell(tree); break;
            case TreeSpecies.Rose: BuildRose(tree); break;
            case TreeSpecies.Lily: BuildLily(tree); break;
            case TreeSpecies.Foxglove: BuildFoxglove(tree); break;
            case TreeSpecies.Dandelion: BuildDandelion(tree); break;
            case TreeSpecies.Fern: BuildFern(tree); break;
            case TreeSpecies.GrassTuft: BuildGrassTuft(tree); break;
            case TreeSpecies.Reeds: BuildReeds(tree); break;
            case TreeSpecies.WaterLily: BuildWaterLily(tree); break;
            case TreeSpecies.FlyAgaric: BuildFlyAgaric(tree); break;
            case TreeSpecies.Porcini: BuildPorcini(tree); break;
            case TreeSpecies.Chanterelle: BuildChanterelle(tree); break;
            case TreeSpecies.Morel: BuildMorel(tree); break;
            case TreeSpecies.Puffball: BuildPuffball(tree); break;
            case TreeSpecies.ShaggyInkCap: BuildShaggyInkCap(tree); break;
            case TreeSpecies.Parasol: BuildParasol(tree); break;
            case TreeSpecies.Glowcap: BuildGlowcap(tree); break;
            case TreeSpecies.Carrot: BuildRootRow(tree, TreeFruit.Carrot); break;
            case TreeSpecies.Potato: BuildPotato(tree); break;
            case TreeSpecies.Tomato: BuildTomato(tree); break;
            case TreeSpecies.Cabbage: BuildCabbage(tree); break;
            case TreeSpecies.Lettuce: BuildLettuce(tree); break;
            case TreeSpecies.Pumpkin: BuildPumpkin(tree); break;
            case TreeSpecies.Corn: BuildCorn(tree); break;
            case TreeSpecies.Wheat: BuildWheat(tree); break;
            case TreeSpecies.Bean: BuildBean(tree); break;
            case TreeSpecies.Onion: BuildRootRow(tree, TreeFruit.Onion); break;
            case TreeSpecies.Beetroot: BuildRootRow(tree, TreeFruit.Beetroot); break;
            case TreeSpecies.Pepper: BuildPepper(tree); break;
            case TreeSpecies.Strawberry: BuildStrawberry(tree); break;
            case TreeSpecies.MoonfruitTree: BuildMoonfruitTree(tree); break;
            case TreeSpecies.EmberfruitTree: BuildEmberfruitTree(tree); break;
            case TreeSpecies.StarfruitTree: BuildStarfruitTree(tree); break;
            case TreeSpecies.GemfruitTree: BuildGemfruitTree(tree); break;
            case TreeSpecies.FrostberryBush: BuildFrostberryBush(tree); break;
            case TreeSpecies.GlowberryBush: BuildGlowberryBush(tree); break;
            case TreeSpecies.FlyAgaricSingle:
            case TreeSpecies.PorciniSingle:
            case TreeSpecies.ChanterelleSingle:
            case TreeSpecies.MorelSingle:
            case TreeSpecies.PuffballSingle:
            case TreeSpecies.ShaggyInkCapSingle:
            case TreeSpecies.ParasolSingle:
            case TreeSpecies.GlowcapSingle:
                BuildSingleMushroom(tree);
                break;
            default: BuildOak(tree, false); break;
        }
        LowPolyTreeMeshData data = tree.Bake();
        if (species == TreeSpecies.FallenLog)
            LieAlongForward(data);
        return data;
    }

    /// <summary>
    /// Turns a log built lengthwise along x a quarter turn about the vertical, so it lies along z: placement rules that
    /// turn an object's forward axis (along a river's flow, across a slope) then lay it the right way.
    /// </summary>
    private static void LieAlongForward(LowPolyTreeMeshData data)
    {
        // (x, y, z) -> (z, y, -x): a rotation, so faces keep their winding and stay outward.
        for (int i = 0; i < data.Vertices.Length; i++)
        {
            Vector3 v = data.Vertices[i], n = data.Normals[i];
            data.Vertices[i] = new Vector3(v.z, v.y, -v.x);
            data.Normals[i] = new Vector3(n.z, n.y, -n.x);
        }
        Vector3 min = data.Min, max = data.Max;
        data.Min = new Vector3(min.z, min.y, -max.x);
        data.Max = new Vector3(max.z, max.y, -min.x);
    }

    // ------------------------------------------------------------------ shared parts

    /// <summary>Short pointed roots spreading from a trunk's foot over the ground.</summary>
    private static void RootFlares(Assembly tree, Vector3 foot, float trunkRadius, int count, float reach, TreeSwatch swatch, Assembly.Paint paint = Assembly.Paint.Bark)
    {
        TreeRandom rng = tree.Shape;
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            float yaw = yaw0 + i * Mathf.PI * 2f / count + rng.Range(-0.3f, 0.3f);
            var outward = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
            float length = reach * rng.Range(0.7f, 1.15f);
            var path = new[]
            {
                foot + outward * (trunkRadius * 0.35f) + Vector3.up * (trunkRadius * 1.1f),
                foot + outward * (trunkRadius + length * 0.35f) + Vector3.up * (trunkRadius * 0.3f),
                foot + outward * (trunkRadius + length),
            };
            tree.AddWood(Tube(tree, path, new[] { trunkRadius * 0.4f, trunkRadius * 0.24f }, 4, 0.08f, true), swatch, paint);
        }
    }

    private static Vector3 Horizontal(float yaw) => new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));

    // ------------------------------------------------------------------ detail
    //
    // The tree's shape (sizes, positions, directions, how many branches and clusters) comes from tree.Shape, drawn the
    // same way at every detail; everything that depends on the detail (jitter on every corner, the lumps of a cluster,
    // the small extra parts of High detail) comes from tree.Fine. So Low and High give the same tree.

    /// <summary>
    /// A tapering tube of wood (or a vine) at the tree's detail (see <see cref="TreeShapes.Tube"/>). At High detail it
    /// has more sides, and unless <paramref name="smooth"/> is off its path runs through more rings along a smooth
    /// curve, so bends and tapers are round. (A cross-section <paramref name="profile"/> keeps its sides: its caller
    /// picks them.)
    /// </summary>
    private static TreeShell Tube(Assembly tree, IList<Vector3> path, IList<float> radii, int sides, float jitter, bool pointed = false, float[] profile = null, bool smooth = true)
    {
        if (tree.High)
        {
            if (profile == null)
                sides = MoreSides(sides, tree.Ultra);
            if (smooth)
                SmoothPath(path, radii, pointed, tree.Ultra, out path, out radii);
        }
        return TreeShapes.Tube(path, radii, sides, jitter, tree.Fine, pointed, profile);
    }

    /// <summary>
    /// The sides of a ring at High detail: about 1.75 times as many, at least 6; at Ultra detail 2.5 times as many, at
    /// least 10.
    /// </summary>
    private static int MoreSides(int sides, bool ultra) => ultra ? Mathf.Max(10, (sides * 5 + 1) / 2) : Mathf.Max(6, (sides * 7 + 2) / 4);

    /// <summary>
    /// A path through more points: a Catmull-Rom curve through the given ones (it still passes through every one), one
    /// to three points added to each span by its length (two to five at Ultra detail), with the radii in between. A
    /// pointed tube's last span (the cone to its tip) stays as it is.
    /// </summary>
    private static void SmoothPath(IList<Vector3> path, IList<float> radii, bool pointed, bool ultra, out IList<Vector3> smoothPath, out IList<float> smoothRadii)
    {
        int rings = pointed ? path.Count - 1 : path.Count;
        var points = new List<Vector3>(path.Count * 3);
        var sizes = new List<float>(path.Count * 3);
        for (int i = 0; i < rings - 1; i++)
        {
            Vector3 before = i > 0 ? path[i - 1] : path[i] * 2f - path[i + 1];
            Vector3 after = i + 2 < path.Count ? path[i + 2] : path[i + 1] * 2f - path[i];
            points.Add(path[i]);
            sizes.Add(radii[i]);
            float span = Vector3.Distance(path[i], path[i + 1]);
            int added = ultra ? Mathf.Clamp(Mathf.RoundToInt(span / 0.45f), 2, 5) : Mathf.Clamp(Mathf.RoundToInt(span / 0.8f), 1, 3);
            for (int s = 1; s <= added; s++)
            {
                float t = s / (float)(added + 1);
                points.Add(CatmullRom(before, path[i], path[i + 1], after, t));
                sizes.Add(Mathf.Lerp(radii[i], radii[i + 1], t));
            }
        }
        points.Add(path[rings - 1]);
        sizes.Add(radii[rings - 1]);
        if (pointed)
            points.Add(path[path.Count - 1]);
        smoothPath = points;
        smoothRadii = sizes;
    }

    /// <summary>The point at <paramref name="t"/> between <paramref name="b"/> and <paramref name="c"/> on a Catmull-Rom curve.</summary>
    private static Vector3 CatmullRom(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return (b * 2f + (c - a) * t + (a * 2f - b * 5f + c * 4f - d) * t2 + (b * 3f - a - c * 3f + d) * t3) * 0.5f;
    }

    /// <summary>
    /// A lumpy leaf cluster of radius <paramref name="r"/> (its height <paramref name="squash"/> times that), whose summer
    /// colour is <paramref name="green"/>: one lumpy icosphere at Low detail, a bunch of smaller lumps filling the same
    /// space at High and Ultra detail (<see cref="Bunch"/>).
    /// </summary>
    private static void AddClump(Assembly tree, Vector3 centre, float r, TreeSwatch green, float squash = 0.88f, int lumps = 3, float lumpHeight = 0.22f, float jitter = 0.12f, float shadeOffset = 0f) =>
        AddClump(tree, centre, new Vector3(r, r * squash, r), green, lumps, lumpHeight, jitter, shadeOffset);

    /// <summary>A leaf cluster with radii <paramref name="radii"/> (see the other overload).</summary>
    private static void AddClump(Assembly tree, Vector3 centre, Vector3 radii, TreeSwatch green, int lumps, float lumpHeight, float jitter, float shadeOffset = 0f, int maxBunch = 10)
    {
        TreeRandom fine = tree.Fine;
        if (tree.High)
            tree.AddLeafBunch(Bunch(fine, centre, radii, jitter, tree.Ultra, maxBunch), green, shadeOffset);
        else
            tree.AddLeaves(TreeShapes.Blob(centre, radii, 1, jitter, fine.Range(0f, Mathf.PI * 2f), fine, lumps, lumpHeight), green, shadeOffset);
    }

    /// <summary>
    /// High detail's leaf cluster: a core and smaller lumps round its top and sides, together filling about the space of
    /// the ellipsoid with radii <paramref name="radii"/> round <paramref name="centre"/> (the lumps bulge a little out of
    /// it). Bigger clusters get more lumps (4 to 10, or <paramref name="max"/>), so the lumps are about the same size on
    /// every tree. At Ultra detail (<paramref name="ultra"/>) the core is rounder and the lumps smaller and more (7 to 16,
    /// or 1.6 times <paramref name="max"/>).
    /// </summary>
    private static List<TreeShell> Bunch(TreeRandom rng, Vector3 centre, Vector3 radii, float jitter, bool ultra = false, int max = 10)
    {
        float mean = (radii.x + radii.y + radii.z) / 3f;
        int count = ultra ? Mathf.Clamp(Mathf.RoundToInt(4f + 5f * mean), 7, Mathf.Max(7, max * 8 / 5)) : Mathf.Clamp(Mathf.RoundToInt(2f + 3.2f * mean), 4, Mathf.Max(4, max));
        var shells = new List<TreeShell>(count + 1);
        // The core holds most of the cluster's volume, sitting a little low: the lumps cover its top and sides.
        shells.Add(TreeShapes.Blob(centre - Vector3.up * (radii.y * 0.08f), radii * 0.86f, ultra ? 2 : 1, ultra ? jitter * 0.7f : jitter, rng.Range(0f, Mathf.PI * 2f), rng, 2, 0.16f));
        float yaw = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            // From the top down to a little below the middle, turning by the golden angle.
            float v = Mathf.Lerp(0.9f, -0.32f, (i + rng.Range(0.25f, 0.75f)) / count);
            float ring = Mathf.Sqrt(1f - v * v);
            float angle = yaw + i * GoldenAngle + rng.Range(-0.3f, 0.3f);
            var direction = new Vector3(Mathf.Cos(angle) * ring, v, Mathf.Sin(angle) * ring);
            Vector3 at = centre + Vector3.Scale(direction, radii) * rng.Range(0.58f, 0.68f);
            Vector3 size = ultra ? radii * rng.Range(0.4f, 0.5f) : radii * rng.Range(0.48f, 0.58f);
            shells.Add(TreeShapes.Blob(at, size, 1, ultra ? jitter * 0.8f : jitter, rng.Range(0f, Mathf.PI * 2f), rng, 1, 0.14f));
        }
        return shells;
    }

    // ------------------------------------------------------------------ assembly and colouring

    /// <summary>A cut face of a stump or a log: its faces get tree rings instead of bark.</summary>
    private struct Cut
    {
        public Vector3 Centre;
        public Vector3 Normal;
        public float Radius;

        public Cut(Vector3 centre, Vector3 normal, float radius)
        {
            Centre = centre;
            Normal = normal.normalized;
            Radius = radius;
        }
    }

    private sealed class Piece
    {
        public TreeShell Shell;
        public Assembly.Paint Paint;
        public TreeSwatch Swatch;
        public float ShadeOffset;
        public Cut[] Cuts;
        /// <summary>A cap's underside colour (its gills) outside glowing foliage.</summary>
        public TreeSwatch Underside = TreeSwatch.Gills;
        /// <summary>
        /// An ink cap's ink: the faces of the cap behind the plane through <see cref="InkOrigin"/> facing along
        /// <see cref="InkAxis"/> are black (none when the axis is zero).
        /// </summary>
        public Vector3 InkOrigin, InkAxis;
        /// <summary>Whether faces that lean away from the smooth surface (into pits and creases) are darker.</summary>
        public bool Creased;
    }

    /// <summary>The shells of one tree, coloured and flattened into a mesh by <see cref="Bake"/>.</summary>
    private sealed class Assembly
    {
        public enum Paint
        {
            Bark,
            BirchBark,
            PalmBark,
            Cactus,
            Leaves,
            Fruit,
            Bud,
            Moss,
            Vine,
            Stem,
            Cap,
            Spot,
            Golden,
            Flesh,
            Crystal,
            /// <summary>A small plant's green stalk: straw in autumn (now and then), dead and brown when bare.</summary>
            Stalk,
            /// <summary>A small plant's own little flowers (not its produce): gone when bare.</summary>
            Petal,
            /// <summary>A part of a fantasy plant that always glows (coals, cracks, buds): a glowing colour, light shades.</summary>
            Glow,
        }

        /// <summary>The tree's shape: drawn the same way at every detail and in every foliage.</summary>
        public readonly TreeRandom Shape;
        /// <summary>What depends on the detail: jitter on every corner, lumps, the small extra parts of High detail.</summary>
        public readonly TreeRandom Fine;
        public readonly TreeSpecies Species;
        public readonly TreeFoliage Foliage;
        public readonly TreeDetail Detail;
        public readonly int Seed;
        private readonly TreeRandom paint;
        // A herb, flower, mushroom or vegetable (set as the tree is baked): it is shaded more lightly than a tree.
        private bool small;
        private readonly List<Piece> wood = new List<Piece>();
        private readonly List<Piece> leaves = new List<Piece>();

        public Assembly(TreeSpecies species, TreeFoliage foliage, int seed, TreeDetail detail)
        {
            Species = species;
            Foliage = foliage;
            Detail = detail;
            Seed = seed;
            // Three streams: the shape never depends on the colours or the detail, the facets never on the colours, so
            // every foliage and every detail gets the same tree.
            Shape = new TreeRandom(seed);
            Fine = new TreeRandom(TreeRandom.Hash(seed, 104729, 3));
            paint = new TreeRandom(TreeRandom.Hash(seed, 7919, (int)foliage + 1));
        }

        /// <summary>True at High and Ultra detail: everything High adds, Ultra has too.</summary>
        public bool High => Detail >= TreeDetail.High;

        /// <summary>True at Ultra detail.</summary>
        public bool Ultra => Detail >= TreeDetail.Ultra;

        /// <summary>
        /// True in the foliages without leaves (bare, winter): leaves are still made - the same random draws, so the wood
        /// is the same as the green tree's - but not kept.
        /// </summary>
        public bool Leafless => Foliage == TreeFoliage.Bare || Foliage == TreeFoliage.Winter;

        /// <summary>True in the foliages with snow on them (snowy, winter).</summary>
        public bool Snowfall => Foliage == TreeFoliage.Snowy || Foliage == TreeFoliage.Winter;

        public void AddWood(TreeShell shell, TreeSwatch swatch, Paint kind = Paint.Bark, float shadeOffset = 0f)
        {
            // A mushroom's stem glows faintly in glowing foliage.
            if (kind == Paint.Stem && Foliage == TreeFoliage.Glowing)
                swatch = TreeSwatch.GlowStem;
            wood.Add(new Piece { Shell = shell, Paint = kind, Swatch = swatch, ShadeOffset = shadeOffset });
        }

        /// <summary>A mushroom's stem (wood): pale, glowing faintly in glowing foliage.</summary>
        public void AddStem(TreeShell shell, float shadeOffset = 0f) => AddWood(shell, TreeSwatch.MushroomStem, Paint.Stem, shadeOffset);

        /// <summary>
        /// A mushroom's cap or a shelf fungus: <paramref name="colour"/> on top and gills underneath; in glowing foliage
        /// <paramref name="glow"/> all over, the gills brightest.
        /// </summary>
        public void AddCap(TreeShell shell, TreeSwatch colour, TreeSwatch glow, float shadeOffset = 0f) =>
            AddCap(shell, colour, glow, shadeOffset, TreeSwatch.Gills, Vector3.zero, Vector3.zero);

        /// <summary>
        /// A cap with gills of another colour (<paramref name="underside"/>; ink black stays black in glowing foliage too)
        /// and, when <paramref name="inkAxis"/> is not zero, black ink on the faces behind the plane through
        /// <paramref name="inkOrigin"/> facing along it (an ink cap's dripping rim).
        /// </summary>
        public void AddCap(TreeShell shell, TreeSwatch colour, TreeSwatch glow, float shadeOffset, TreeSwatch underside, Vector3 inkOrigin, Vector3 inkAxis)
        {
            TreeSwatch swatch = Foliage == TreeFoliage.Glowing ? glow : colour;
            leaves.Add(new Piece
            {
                Shell = shell, Paint = Paint.Cap, Swatch = swatch, ShadeOffset = shadeOffset + paint.Range(-0.05f, 0.05f),
                Underside = underside, InkOrigin = inkOrigin, InkAxis = inkAxis,
            });
        }

        /// <summary>
        /// A solid fungus without gills (a morel's cap, a coral's fingers): <paramref name="colour"/>, or
        /// <paramref name="glow"/> in glowing foliage; with <paramref name="creased"/> the faces down in its pits are
        /// darker.
        /// </summary>
        public void AddFlesh(TreeShell shell, TreeSwatch colour, TreeSwatch glow, float shadeOffset = 0f, bool creased = false) =>
            leaves.Add(new Piece
            {
                Shell = shell, Paint = Paint.Flesh, Swatch = Foliage == TreeFoliage.Glowing ? glow : colour,
                ShadeOffset = shadeOffset + paint.Range(-0.04f, 0.04f), Creased = creased,
            });

        /// <summary>A crystal: facets of <paramref name="colour"/> (<paramref name="glow"/> in glowing foliage), each catching the light its own way.</summary>
        public void AddCrystal(TreeShell shell, TreeSwatch colour, TreeSwatch glow, float shadeOffset = 0f) =>
            leaves.Add(new Piece { Shell = shell, Paint = Paint.Crystal, Swatch = Foliage == TreeFoliage.Glowing ? glow : colour, ShadeOffset = shadeOffset });

        /// <summary>A spot or a scale on a mushroom's cap: <paramref name="colour"/>, glowing bright in glowing foliage.</summary>
        public void AddSpot(TreeShell shell, TreeSwatch colour = TreeSwatch.MushroomSpot, float shadeOffset = 0f) =>
            leaves.Add(new Piece { Shell = shell, Paint = Paint.Spot, Swatch = Foliage == TreeFoliage.Glowing ? TreeSwatch.GlowSpot : colour, ShadeOffset = Foliage == TreeFoliage.Glowing ? 0f : shadeOffset });

        /// <summary>A world tree's golden fruit: a glowing lantern in glowing foliage.</summary>
        public void AddGoldenFruit(TreeShell shell) =>
            leaves.Add(new Piece { Shell = shell, Paint = Paint.Golden, Swatch = Foliage == TreeFoliage.Glowing ? TreeSwatch.GlowAmber : TreeSwatch.GoldenFruit });

        private TreeSwatch mainGlow = TreeSwatch.GlowCyan;
        private bool glowChosen;

        /// <summary>
        /// The glowing colour of one mushroom (only seen in glowing foliage): the tree's own colour - cyan, violet or green
        /// - and now and then (one in four) another one.
        /// </summary>
        public TreeSwatch GlowHue()
        {
            if (!glowChosen)
            {
                mainGlow = PickGlow();
                glowChosen = true;
            }
            return paint.Chance(0.25f) ? PickGlow() : mainGlow;
        }

        private TreeSwatch PickGlow()
        {
            float v = paint.Value;
            return v < 0.45f ? TreeSwatch.GlowCyan : v < 0.75f ? TreeSwatch.GlowViolet : TreeSwatch.GlowGreen;
        }

        /// <summary>Wood with cut faces (a stump, a log): the faces on a cut show tree rings.</summary>
        public void AddCutWood(TreeShell shell, TreeSwatch swatch, float shadeOffset, params Cut[] cuts)
        {
            wood.Add(new Piece { Shell = shell, Paint = Paint.Bark, Swatch = swatch, ShadeOffset = shadeOffset, Cuts = cuts });
        }

        /// <summary>Leaves whose summer colour is <paramref name="green"/> (the foliage picks the actual colour).</summary>
        public void AddLeaves(TreeShell shell, TreeSwatch green, float shadeOffset = 0f)
        {
            canopy.Add(shell);
            if (Leafless)
                return;
            leaves.Add(new Piece { Shell = shell, Paint = Paint.Leaves, Swatch = LeafSwatch(green), ShadeOffset = shadeOffset + paint.Range(-0.06f, 0.06f) });
        }

        /// <summary>
        /// The lumps of one leaf cluster (High detail): they share a colour - most of them; in autumn and blossom one lump
        /// in five picks its own - and differ a little in shade.
        /// </summary>
        public void AddLeafBunch(List<TreeShell> shells, TreeSwatch green, float shadeOffset = 0f)
        {
            canopy.AddRange(shells);
            if (Leafless)
                return;
            TreeSwatch swatch = LeafSwatch(green);
            float shade = shadeOffset + paint.Range(-0.06f, 0.06f);
            foreach (TreeShell shell in shells)
            {
                TreeSwatch own = paint.Chance(0.2f) ? LeafSwatch(green) : swatch;
                leaves.Add(new Piece { Shell = shell, Paint = Paint.Leaves, Swatch = own, ShadeOffset = shade + paint.Range(-0.035f, 0.035f) });
            }
        }

        public void AddFruit(TreeShell shell) => leaves.Add(new Piece { Shell = shell, Paint = Paint.Fruit, Swatch = TreeSwatch.Coconut });

        /// <summary>A cactus bud: green, pink in blossom.</summary>
        public void AddBud(TreeShell shell) => leaves.Add(new Piece { Shell = shell, Paint = Paint.Bud, Swatch = TreeSwatch.Flower });

        /// <summary>A patch of moss (snow in winter).</summary>
        public void AddMoss(TreeShell shell) => leaves.Add(new Piece { Shell = shell, Paint = Paint.Moss, Swatch = TreeSwatch.Moss });

        /// <summary>A hanging vine: dark green, glowing in glowing foliage.</summary>
        public void AddVine(TreeShell shell) =>
            leaves.Add(new Piece { Shell = shell, Paint = Paint.Vine, Swatch = Foliage == TreeFoliage.Glowing ? TreeSwatch.GlowLeaf : TreeSwatch.JungleLeaf });

        /// <summary>
        /// A small plant's stalk (part of its wood): <paramref name="swatch"/>; a green one (PlantStem) turns to straw now
        /// and then in autumn, and every stalk is dead and brown in the bare foliages (when the leaves are gone).
        /// </summary>
        public void AddStalk(TreeShell shell, TreeSwatch swatch = TreeSwatch.PlantStem, float shadeOffset = 0f)
        {
            if (Leafless)
                swatch = TreeSwatch.DeadStalk;
            else if (Foliage == TreeFoliage.Autumn && swatch == TreeSwatch.PlantStem && paint.Chance(0.5f))
                swatch = TreeSwatch.Straw;
            wood.Add(new Piece { Shell = shell, Paint = Paint.Stalk, Swatch = swatch, ShadeOffset = shadeOffset + paint.Range(-0.04f, 0.04f) });
        }

        /// <summary>A small plant's own little flowers, in <paramref name="swatch"/> (none in the bare foliages).</summary>
        public void AddPetals(TreeShell shell, TreeSwatch swatch, float shadeOffset = 0f)
        {
            if (Leafless)
                return;
            leaves.Add(new Piece { Shell = shell, Paint = Paint.Petal, Swatch = swatch, ShadeOffset = shadeOffset + paint.Range(-0.04f, 0.04f) });
        }

        /// <summary>A part of a fantasy plant that always glows, in a glowing colour (GlowEmber, GlowMoon, GlowFrost...).</summary>
        public void AddGlow(TreeShell shell, TreeSwatch swatch) =>
            leaves.Add(new Piece { Shell = shell, Paint = Paint.Glow, Swatch = swatch });

        // ------------------------------------------------------------------ fruit

        /// <summary>A leaf cluster of the crown, as the ellipsoid it fills (fruit is never placed inside one).</summary>
        private struct Crown
        {
            public Vector3 Centre, Radii;
        }

        /// <summary>A cluster fruit hangs from: fruit goes on its surface between two heights (as shares of its radius).</summary>
        private struct Bearer
        {
            public int Crown;
            public Vector3 TwigBase;
            public float Weight, Low, High;
        }

        private readonly List<Crown> crowns = new List<Crown>();
        private readonly List<Bearer> bearers = new List<Bearer>();
        private readonly List<TreeFruitPoint> fruitSpots = new List<TreeFruitPoint>();
        // Every lump of leaves, a bare tree's too (they are made for it, and not drawn): what the fruit sits on.
        private readonly List<TreeShell> canopy = new List<TreeShell>();
        private int fruitTarget, fruitMore;
        private float fruitSpacing, spurRadius;
        private TreeSwatch spurBark;

        /// <summary>
        /// Records a leaf cluster of the crown (the ellipsoid round <paramref name="centre"/> with radii
        /// <paramref name="radii"/>): fruit is never placed inside it. With a <paramref name="weight"/> above 0 fruit hangs
        /// from it too - on its surface between the heights <paramref name="low"/> and <paramref name="high"/> (-1 its
        /// bottom, 1 its top), more often the bigger the weight - on a thin twig from <paramref name="twigBase"/>.
        /// </summary>
        public void Cluster(Vector3 centre, Vector3 radii, float weight, Vector3 twigBase, float low = -0.75f, float high = 0.3f)
        {
            crowns.Add(new Crown { Centre = centre, Radii = radii });
            if (weight > 0f)
                bearers.Add(new Bearer { Crown = crowns.Count - 1, TwigBase = twigBase, Weight = weight, Low = low, High = high });
        }

        /// <summary>
        /// Asks for <paramref name="count"/> fruit points on the clusters that bear fruit (<see cref="Cluster"/>), at
        /// least <paramref name="spacing"/> apart, each on a twig of <paramref name="twigRadius"/> in the colour
        /// <paramref name="bark"/> (none when 0) - and for <paramref name="more"/> without a twig of their own, their stalks
        /// coming out of the leaves, most of them where a hand reaches.
        /// </summary>
        public void Fruit(int count, float spacing, float twigRadius, TreeSwatch bark, int more)
        {
            fruitTarget = count;
            fruitMore = more;
            fruitSpacing = spacing;
            spurRadius = twigRadius;
            spurBark = bark;
        }

        /// <summary>A fruit point placed by hand (a coconut in its bunch, a berry on a cane): it comes before the clusters' ones.</summary>
        public void FruitAt(Vector3 position, Vector3 hang, float size) => fruitSpots.Add(new TreeFruitPoint(position, hang.normalized, size));

        /// <summary>Where a fruit was put on a cluster, before it is settled on the leaves.</summary>
        private struct Placed
        {
            public Vector3 At, Direction;
            public int Bearer;
            public float Size;
        }

        /// <summary>
        /// The fruit points: the ones placed by hand, then the asked number spread over the clusters that bear fruit by
        /// their own random stream (the shape's draws decide the clusters, so there are as many at every detail, in the
        /// same order and the same places in every foliage), and a thin twig from each cluster's twig base to each of its
        /// points but the last ones asked for. Then each is settled on the leaves as they really are at this detail
        /// (<see cref="OnTheLeaves"/>).
        /// </summary>
        private TreeFruitPoint[] PlaceFruit()
        {
            var points = new List<TreeFruitPoint>(fruitSpots);
            if (fruitTarget <= 0 || bearers.Count == 0)
                return points.ToArray();
            var placed = new List<Placed>();
            Spread(placed, new TreeRandom(TreeRandom.Hash(Seed, 9901, 5)), fruitTarget, fruitSpacing, false);
            if (spurRadius > 0f)
                foreach (Placed p in placed)
                {
                    Vector3 from = bearers[p.Bearer].TwigBase, to = p.At;
                    Vector3 mid = Vector3.Lerp(from, to, 0.55f) + Vector3.up * (Vector3.Distance(from, to) * 0.08f);
                    AddWood(Tube(this, new[] { from, mid, to + Vector3.up * 0.02f }, new[] { spurRadius, spurRadius * 0.7f }, 3, 0.04f, true, smooth: false), spurBark);
                }
            Spread(placed, new TreeRandom(TreeRandom.Hash(Seed, 9907, 5)), fruitMore, fruitSpacing * 0.8f, true);

            var surface = new LeafSurface(canopy);
            LowPolyFruitBuilder.Body(LowPolyTreeCatalog.Fruit(Species), out float drop, out float radius);
            foreach (Placed p in placed)
                points.Add(OnTheLeaves(p, surface, drop * p.Size, radius * p.Size));
            KeepApart(points, fruitSpots.Count, surface, Mathf.Max(0.1f, fruitSpacing * 0.45f), drop);
            return points.ToArray();
        }

        /// <summary>
        /// Puts up to <paramref name="count"/> more fruit on the clusters, at least <paramref name="spacing"/> from the others
        /// and never inside another cluster. <paramref name="reachable"/>: also higher up the clusters' sides, and the higher
        /// above a player's hand the fewer.
        /// </summary>
        private void Spread(List<Placed> placed, TreeRandom rng, int count, float spacing, bool reachable)
        {
            float total = 0f;
            foreach (Bearer b in bearers)
                total += b.Weight * Area(crowns[b.Crown].Radii);
            int wanted = placed.Count + count;
            float spacing2 = spacing * spacing;
            for (int attempt = 0; attempt < count * 40 && placed.Count < wanted; attempt++)
            {
                float pick = rng.Value * total;
                int which = bearers.Count - 1;
                for (int i = 0; i < bearers.Count; i++)
                {
                    pick -= bearers[i].Weight * Area(crowns[bearers[i].Crown].Radii);
                    if (pick <= 0f)
                    {
                        which = i;
                        break;
                    }
                }
                Bearer bearer = bearers[which];
                Crown crown = crowns[bearer.Crown];
                float v = rng.Range(bearer.Low, reachable ? Mathf.Max(bearer.High, 0.45f) : bearer.High);
                float ring = Mathf.Sqrt(Mathf.Max(0f, 1f - v * v));
                float yaw = rng.Range(0f, Mathf.PI * 2f);
                var direction = new Vector3(Mathf.Cos(yaw) * ring, v, Mathf.Sin(yaw) * ring);
                // On the cluster's surface, so the fruit hangs in sight rather than inside the leaves.
                Vector3 at = crown.Centre + Vector3.Scale(direction, crown.Radii) * rng.Range(0.97f, 1.05f);
                float size = rng.Range(0.85f, 1.15f);
                if (at.y < 0.3f || reachable && rng.Value > Mathf.Lerp(1f, 0.3f, Mathf.InverseLerp(2.2f, 4f, at.y)))
                    continue;
                bool free = true;
                foreach (Placed other in placed)
                    if ((other.At - at).sqrMagnitude < spacing2)
                    {
                        free = false;
                        break;
                    }
                for (int c = 0; free && c < crowns.Count; c++)
                    if (c != bearer.Crown && Inside(at, crowns[c], 0.95f))
                        free = false;
                if (free)
                    placed.Add(new Placed { At = at, Direction = direction, Bearer = which, Size = size });
            }
        }

        /// <summary>
        /// A fruit where it really grows. The clusters are planned as ellipsoids, but their leaves are lumps, which fill them
        /// more at one detail than at another: a fruit left on the ellipsoid hangs in the air beside the leaves. Under them it
        /// hangs free, its stalk coming out of them; at their side its body lies against them, half sunk in.
        /// </summary>
        private TreeFruitPoint OnTheLeaves(Placed fruit, LeafSurface surface, float drop, float radius)
        {
            Crown crown = crowns[bearers[fruit.Bearer].Crown];
            Vector3 hang = (Vector3.down + new Vector3(fruit.Direction.x, 0f, fruit.Direction.z) * 0.35f).normalized;
            Vector3 out_ = fruit.At - crown.Centre;
            float reach = out_.magnitude;
            out_ /= Mathf.Max(1e-4f, reach);
            // From outside, towards the middle of the cluster: the first leaves in the way (of another cluster perhaps).
            Vector3 from = fruit.At + out_ * (reach * 0.6f);
            if (!surface.Hit(from, -out_, reach * 1.6f, out float distance, out Vector3 normal))
                return new TreeFruitPoint(fruit.At, hang, fruit.Size);
            Vector3 on = from - out_ * distance;
            normal = (normal + out_).normalized;
            float under = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.6f, -0.1f, normal.y));
            Vector3 beside = on + normal * (radius * 0.62f) - hang * drop, below = on - normal * 0.012f;
            Vector3 spot = Vector3.Lerp(beside, below, under);
            // Not buried in the next lump.
            for (int step = 0; step < 8 && surface.Holds(spot + hang * drop); step++)
                spot += normal * (radius * 0.35f);
            spot.y = Mathf.Max(spot.y, 0.27f);
            return new TreeFruitPoint(spot, hang, fruit.Size);
        }

        /// <summary>Moves fruit that came to lie too close together apart (those from <paramref name="first"/> on).</summary>
        private static void KeepApart(List<TreeFruitPoint> points, int first, LeafSurface surface, float gap, float drop)
        {
            for (int pass = 0; pass < 6; pass++)
            {
                bool moved = false;
                for (int i = first; i < points.Count; i++)
                    for (int j = 0; j < i; j++)
                    {
                        Vector3 way = points[i].Position - points[j].Position;
                        float distance = way.magnitude;
                        if (distance >= gap)
                            continue;
                        way = distance > 1e-4f ? way / distance : Horizontal(i * GoldenAngle);
                        TreeFruitPoint p = points[i];
                        p.Position += way * (gap - distance + 0.004f);
                        p.Position.y = Mathf.Max(p.Position.y, 0.27f);
                        Vector3 out_ = new Vector3(p.Hang.x, 0f, p.Hang.z).normalized;
                        for (int step = 0; step < 4 && surface.Holds(p.Position + p.Hang * (drop * p.Size)); step++)
                            p.Position += out_ * 0.03f;
                        points[i] = p;
                        moved = true;
                    }
                if (!moved)
                    return;
            }
        }

        /// <summary>The crown's leaves as they are drawn, to ask where they begin.</summary>
        private sealed class LeafSurface
        {
            private readonly List<TreeShell> lumps;
            private readonly Bounds[] bounds;

            public LeafSurface(List<TreeShell> lumps)
            {
                this.lumps = lumps;
                bounds = new Bounds[lumps.Count];
                for (int i = 0; i < bounds.Length; i++)
                {
                    List<Vector3> points = lumps[i].Points;
                    var box = new Bounds(points.Count > 0 ? points[0] : Vector3.zero, Vector3.zero);
                    foreach (Vector3 p in points)
                        box.Encapsulate(p);
                    bounds[i] = box;
                }
            }

            /// <summary>The first leaves a ray meets from outside: how far away, and which way they face there.</summary>
            public bool Hit(Vector3 from, Vector3 direction, float reach, out float distance, out Vector3 normal)
            {
                distance = reach;
                normal = -direction;
                bool any = false;
                var ray = new Ray(from, direction);
                for (int i = 0; i < bounds.Length; i++)
                {
                    if (!bounds[i].Contains(from) && (!bounds[i].IntersectRay(ray, out float near) || near > distance))
                        continue;
                    TreeShell lump = lumps[i];
                    for (int f = 0; f < lump.Faces.Count; f += 3)
                        if (Meets(from, direction, lump.Points[lump.Faces[f]], lump.Points[lump.Faces[f + 1]], lump.Points[lump.Faces[f + 2]], out float at, out Vector3 n) &&
                            at < distance && Vector3.Dot(n, direction) < 0f)
                        {
                            distance = at;
                            normal = n / Mathf.Sqrt(n.sqrMagnitude);
                            any = true;
                        }
                }
                return any;
            }

            /// <summary>Is a point inside the leaves?</summary>
            public bool Holds(Vector3 point)
            {
                // (A slanting way up: it passes the edges and corners of the lumps by.)
                var up = new Vector3(0.1733f, 0.9561f, 0.2361f);
                for (int i = 0; i < bounds.Length; i++)
                {
                    if (!bounds[i].Contains(point))
                        continue;
                    TreeShell lump = lumps[i];
                    int crossed = 0;
                    for (int f = 0; f < lump.Faces.Count; f += 3)
                        if (Meets(point, up, lump.Points[lump.Faces[f]], lump.Points[lump.Faces[f + 1]], lump.Points[lump.Faces[f + 2]], out _, out _))
                            crossed++;
                    if (crossed % 2 != 0)
                        return true;
                }
                return false;
            }

            private static bool Meets(Vector3 from, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out float at, out Vector3 normal)
            {
                at = 0f;
                Vector3 ab = b - a, ac = c - a;
                normal = Vector3.Cross(ab, ac);
                float det = -Vector3.Dot(direction, normal);
                if (det > -1e-9f && det < 1e-9f)
                    return false;
                Vector3 to = from - a, turn = Vector3.Cross(to, direction);
                float u = Vector3.Dot(ac, turn) / det, v = -Vector3.Dot(ab, turn) / det;
                if (u < 0f || v < 0f || u + v > 1f)
                    return false;
                at = Vector3.Dot(to, normal) / det;
                return at > 1e-5f;
            }
        }

        private static float Area(Vector3 radii) => (radii.x * radii.y + radii.y * radii.z + radii.x * radii.z) / 3f;

        private static bool Inside(Vector3 p, Crown crown, float scale)
        {
            Vector3 d = p - crown.Centre;
            Vector3 r = crown.Radii * scale;
            return (d.x * d.x) / (r.x * r.x) + (d.y * d.y) / (r.y * r.y) + (d.z * d.z) / (r.z * r.z) < 1f;
        }

        private struct Face
        {
            public Piece Piece;
            public Vector3 Normal;
            /// <summary>
            /// The direction of the smooth surface the face is a facet of (the mean of its corners' normals): worked out
            /// for mushroom caps, whose snow line follows it; the face's own normal for every other part.
            /// </summary>
            public Vector3 Smooth;
        }

        public LowPolyTreeMeshData Bake()
        {
            // The fruit points first: their twigs are wood.
            TreeFruitPoint[] fruit = PlaceFruit();

            // Roots, trunk feet and clusters that reach below the ground end flat on it.
            foreach (Piece piece in wood)
                piece.Shell.ClampAboveGround();
            foreach (Piece piece in leaves)
                piece.Shell.ClampAboveGround();

            // The canopy's height range (the wood's, without leaves) for the light-to-dark gradient of the leaves.
            float low = float.MaxValue, high = float.MinValue;
            foreach (Piece piece in leaves)
                if (piece.Paint == Paint.Leaves)
                    foreach (Vector3 p in piece.Shell.Points)
                    {
                        low = Mathf.Min(low, p.y);
                        high = Mathf.Max(high, p.y);
                    }
            if (high < low)
                foreach (Piece piece in wood)
                    foreach (Vector3 p in piece.Shell.Points)
                    {
                        low = Mathf.Min(low, p.y);
                        high = Mathf.Max(high, p.y);
                    }

            // Flatten: wood first, then leaves, three corners of its own per face.
            var positions = new List<Vector3>();
            var faces = new List<Face>();
            var shellStarts = new List<int>();
            Flatten(wood, positions, faces, shellStarts);
            int woodTriangles = faces.Count;
            Flatten(leaves, positions, faces, shellStarts);

            Vector3 min = Vector3.zero, max = Vector3.zero;
            for (int i = 0; i < positions.Count; i++)
            {
                min = i == 0 ? positions[i] : Vector3.Min(min, positions[i]);
                max = i == 0 ? positions[i] : Vector3.Max(max, positions[i]);
            }

            // Baked shading: how much of its sky each face sees, and (for snow) whether anything is above it.
            var indices = new int[positions.Count];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = i;
            var occlusion = new TreeOcclusion(positions, indices);
            Vector3 size = max - min;
            // A small plant's shade comes from its own leaves close by, not from the ground a metre round it.
            small = LowPolyTreeCatalog.IsSmallPlant(Species);
            float extent = Mathf.Max(size.y, Mathf.Max(size.x, size.z));
            float reach = small ? Mathf.Clamp(extent * 0.4f, 0.06f, 0.7f) : Mathf.Clamp(extent * 0.35f, 1f, 4f);
            bool snowy = Snowfall;
            float canopy = Mathf.Max(0.01f, high - low);

            var data = new LowPolyTreeMeshData
            {
                Vertices = positions.ToArray(),
                Normals = new Vector3[positions.Count],
                Uvs = new Vector2[positions.Count],
                Colors = new Color32[positions.Count],
                Triangles = indices,
                WoodTriangleCount = woodTriangles,
                ShellStarts = shellStarts.ToArray(),
                Min = min,
                Max = max,
                Detail = Detail,
                FruitPoints = fruit,
            };
            // The occlusion of every face (the slow part: rays through the tree), on every core where there are threads;
            // each face's answer depends on the triangles alone, so the result is the same either way.
            var hidden = new float[faces.Count];
            var open = new bool[faces.Count];
            void Shade(int t)
            {
                hidden[t] = occlusion.Occlusion(t, reach);
                open[t] = snowy && occlusion.SeesSky(t);
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            for (int t = 0; t < faces.Count; t++)
                Shade(t);
#else
            Parallel.For(0, faces.Count, Shade);
#endif
            for (int t = 0; t < faces.Count; t++)
            {
                Face face = faces[t];
                Vector3 centre = occlusion.Centre(t);
                float ao = hidden[t];
                bool sky = open[t];
                float height = Mathf.Clamp01((centre.y - low) / canopy);
                Tone(face.Piece, centre, face.Normal, face.Smooth, height, ao, sky, out TreeSwatch swatch, out float tone);
                int shade = LowPolyTreePalette.ShadeOf(tone);
                Vector2 uv = LowPolyTreePalette.Uv(swatch, shade);
                Color32 colour = LowPolyTreePalette.Color(swatch, shade);
                for (int k = 0; k < 3; k++)
                {
                    data.Normals[t * 3 + k] = face.Normal;
                    data.Uvs[t * 3 + k] = uv;
                    data.Colors[t * 3 + k] = colour;
                }
            }
            return data;
        }

        private static void Flatten(List<Piece> pieces, List<Vector3> positions, List<Face> faces, List<int> shellStarts)
        {
            foreach (Piece piece in pieces)
            {
                TreeShell shell = piece.Shell;
                int first = faces.Count;
                // A cap's corner normals: the sum of the (area-weighted) normals of the faces round each corner.
                Vector3[] corners = null;
                if (piece.Paint == Paint.Cap || piece.Creased)
                {
                    corners = new Vector3[shell.Points.Count];
                    for (int f = 0; f < shell.Faces.Count; f += 3)
                    {
                        int i = shell.Faces[f], j = shell.Faces[f + 1], k = shell.Faces[f + 2];
                        Vector3 n = Vector3.Cross(shell.Points[j] - shell.Points[i], shell.Points[k] - shell.Points[i]);
                        corners[i] += n;
                        corners[j] += n;
                        corners[k] += n;
                    }
                }
                for (int f = 0; f < shell.Faces.Count; f += 3)
                {
                    Vector3 a = shell.Points[shell.Faces[f]];
                    Vector3 b = shell.Points[shell.Faces[f + 1]];
                    Vector3 c = shell.Points[shell.Faces[f + 2]];
                    Vector3 normal = Vector3.Cross(b - a, c - a);
                    float length = normal.magnitude;
                    if (length < 1e-9f)
                        continue;
                    positions.Add(a);
                    positions.Add(b);
                    positions.Add(c);
                    normal /= length;
                    Vector3 smooth = normal;
                    if (corners != null)
                    {
                        Vector3 sum = corners[shell.Faces[f]].normalized + corners[shell.Faces[f + 1]].normalized + corners[shell.Faces[f + 2]].normalized;
                        float size = sum.magnitude;
                        if (size > 1e-6f)
                            smooth = sum / size;
                    }
                    faces.Add(new Face { Piece = piece, Normal = normal, Smooth = smooth });
                }
                if (faces.Count > first)
                    shellStarts.Add(first);
            }
        }

        // ------------------------------------------------------------------ colours

        /// <summary>
        /// The colour of one face: its swatch and a tone from 0 (darkest) to 1 (lightest). <paramref name="smooth"/> is
        /// the direction of the smooth surface it is a facet of (see <see cref="Face.Smooth"/>), <paramref name="height"/>
        /// its place in the canopy (0 bottom, 1 top), <paramref name="ao"/> how much of its sky is hidden, and
        /// <paramref name="sky"/> whether it sees the sky straight up (only worked out for snowy trees).
        /// </summary>
        private void Tone(Piece piece, Vector3 centre, Vector3 normal, Vector3 smooth, float height, float ao, bool sky, out TreeSwatch swatch, out float tone)
        {
            bool snowy = Snowfall;
            swatch = piece.Swatch;
            switch (piece.Paint)
            {
                case Paint.Bark:
                case Paint.BirchBark:
                case Paint.PalmBark:
                case Paint.Cactus:
                    if (piece.Cuts != null && OnCut(piece.Cuts, centre, normal, out float ring))
                    {
                        if (snowy && sky && normal.y > 0.5f)
                        {
                            Snow(normal, ao, out swatch, out tone);
                            return;
                        }
                        if (ring > 0.9f)
                        {
                            // The bark round the rim of the cut.
                            tone = 0.22f + paint.Range(0f, 0.08f) - 0.2f * ao;
                            return;
                        }
                        // Tree rings: light and dark bands from the heart out.
                        swatch = TreeSwatch.CutWood;
                        int band = Mathf.FloorToInt(ring * 4.4f);
                        tone = (band % 2 == 0 ? 0.5f : 0.82f) + paint.Range(-0.04f, 0.04f) - 0.3f * ao;
                        return;
                    }
                    if (snowy && sky && normal.y > 0.55f + paint.Range(0f, 0.15f))
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    if (piece.Paint == Paint.BirchBark)
                    {
                        // White bark with dark marks, more of them at the foot.
                        bool mark = paint.Chance(centre.y < 0.6f ? 0.55f : 0.2f);
                        swatch = mark ? TreeSwatch.BirchMark : TreeSwatch.BirchBark;
                        tone = mark ? paint.Range(0.12f, 0.45f) : 0.68f + 0.12f * normal.y + paint.Range(-0.08f, 0.08f) - 0.5f * ao;
                    }
                    else if (piece.Paint == Paint.PalmBark && normal.y > 0.55f)
                    {
                        // The dark step under each ring of a palm trunk.
                        tone = paint.Range(0.08f, 0.2f);
                    }
                    else if (piece.Paint == Paint.Cactus)
                    {
                        tone = 0.5f + 0.16f * normal.y + paint.Range(-0.05f, 0.05f) - 0.5f * ao;
                    }
                    else
                    {
                        tone = 0.52f + 0.14f * normal.y + piece.ShadeOffset + paint.Range(-0.08f, 0.08f) - 0.45f * ao;
                        // Cherry bark: dark bands of lenticels round the trunk and limbs.
                        if (piece.Swatch == TreeSwatch.CherryBark && Mathf.Repeat(centre.y * 4.6f + (centre.x + centre.z) * 0.9f, 1f) < 0.17f)
                            tone -= 0.2f;
                    }
                    return;
                case Paint.Fruit:
                    tone = paint.Range(0.18f, 0.45f) - 0.35f * ao;
                    return;
                case Paint.Bud:
                    if (Foliage == TreeFoliage.Blossom)
                        tone = 0.55f + 0.25f * normal.y + paint.Range(-0.08f, 0.08f) - 0.3f * ao;
                    else
                    {
                        swatch = TreeSwatch.CactusSkin;
                        tone = 0.72f + 0.1f * normal.y - 0.3f * ao;
                    }
                    return;
                case Paint.Moss:
                    if (snowy && sky && normal.y > 0.05f)
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = 0.42f + 0.25f * normal.y + paint.Range(-0.06f, 0.06f) - 0.5f * ao;
                    return;
                case Paint.Vine:
                    if (snowy && sky && normal.y > 0.45f)
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = (Foliage == TreeFoliage.Glowing ? 0.5f : 0.24f) + paint.Range(-0.06f, 0.06f) - 0.25f * ao;
                    return;
                case Paint.Stem:
                    if (snowy && sky && normal.y > 0.6f)
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = 0.76f + 0.12f * normal.y + piece.ShadeOffset + paint.Range(-0.05f, 0.05f) - 0.42f * ao;
                    return;
                case Paint.Cap:
                    // The gills: the underside, which faces well down (a bell's hollow too), ending at the crease of the
                    // rim, whose narrow band leans out at many angles and keeps the cap's colour.
                    if (normal.y < -0.6f)
                    {
                        // The gills under the cap: light, in glowing foliage the brightest part of the mushroom (an ink
                        // cap's black gills stay black).
                        if (Foliage == TreeFoliage.Glowing && piece.Underside != TreeSwatch.InkBlack)
                            tone = 0.9f + paint.Range(-0.05f, 0.05f) - 0.15f * ao;
                        else
                        {
                            swatch = piece.Underside;
                            tone = (piece.Underside == TreeSwatch.InkBlack ? 0.3f : 0.66f) + paint.Range(-0.05f, 0.05f) - 0.35f * ao;
                        }
                        return;
                    }
                    if (snowy && sky)
                    {
                        // The snow line follows the smooth cap, not each facet: the two triangles of a facet pair lean a
                        // little differently, and deciding by each would stripe the cap all round where the line falls.
                        float line = 0.25f + paint.Range(0f, 0.15f);
                        if (normal.y > 0.05f && (smooth.y > line || normal.y > 0.58f))
                        {
                            Snow(normal, ao, out swatch, out tone);
                            return;
                        }
                    }
                    if (piece.InkAxis != Vector3.zero && Vector3.Dot(centre - piece.InkOrigin, piece.InkAxis) < 0f)
                    {
                        // An ink cap's rim, melting into black ink.
                        swatch = TreeSwatch.InkBlack;
                        tone = 0.34f + 0.12f * normal.y + paint.Range(-0.05f, 0.05f) - 0.25f * ao;
                        return;
                    }
                    tone = 0.46f + 0.22f * normal.y + piece.ShadeOffset + paint.Range(-0.04f, 0.04f) - 0.5f * ao;
                    return;
                case Paint.Flesh:
                    if (snowy && sky && normal.y > 0.42f + paint.Range(0f, 0.15f))
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = 0.52f + 0.2f * normal.y + piece.ShadeOffset + paint.Range(-0.04f, 0.04f) - 0.5f * ao;
                    // The faces down in a pit lean away from the smooth surface; the ridges between the pits lie on it.
                    if (piece.Creased && Vector3.Dot(normal, smooth) < 0.9f)
                        tone -= 0.22f;
                    return;
                case Paint.Crystal:
                    if (snowy && sky && normal.y > 0.42f + paint.Range(0f, 0.15f))
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    // Every facet catches the light its own way: a strong random tone, lighter facing up.
                    tone = 0.5f + 0.22f * normal.y + piece.ShadeOffset + paint.Range(-0.17f, 0.17f) - 0.3f * ao;
                    return;
                case Paint.Spot:
                    if (snowy && sky && normal.y > 0.3f)
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = 0.78f + 0.14f * normal.y + piece.ShadeOffset + paint.Range(-0.04f, 0.04f) - 0.3f * ao;
                    return;
                case Paint.Golden:
                    if (snowy && sky && normal.y > 0.45f)
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = 0.58f + 0.22f * normal.y + paint.Range(-0.06f, 0.06f) - 0.3f * ao;
                    return;
                case Paint.Stalk:
                    if (snowy && sky && normal.y > 0.6f)
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = (small ? 0.56f : 0.5f) + 0.16f * normal.y + piece.ShadeOffset + paint.Range(-0.05f, 0.05f) - (small ? 0.3f : 0.4f) * ao;
                    return;
                case Paint.Petal:
                    if (snowy && sky && normal.y > 0.55f)
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    tone = (small ? 0.68f : 0.64f) + 0.2f * normal.y + piece.ShadeOffset + paint.Range(-0.05f, 0.05f) - (small ? 0.24f : 0.32f) * ao;
                    return;
                case Paint.Glow:
                    // Light from within: light shades all over (the emission map dims the darker shades), barely shaded.
                    tone = 0.74f + 0.16f * normal.y + paint.Range(-0.05f, 0.05f) - 0.15f * ao;
                    return;
                default:
                    if (snowy && sky && normal.y > SnowSlope + paint.Range(0f, 0.15f))
                    {
                        Snow(normal, ao, out swatch, out tone);
                        return;
                    }
                    if (Foliage == TreeFoliage.Autumn && (IsBroadleaf || IsDeciduousFruit) && paint.Chance(0.12f))
                        swatch = AutumnSwatch();
                    // Darker low in the canopy, on faces turned down and where the sky is hidden; lighter on top. (A small
                    // plant's leaves are thin and lit through, so they darken less: a fresh green from the ground up.)
                    if (small)
                        tone = 0.44f + 0.3f * height + 0.14f * normal.y + piece.ShadeOffset + paint.Range(-0.04f, 0.04f) - 0.42f * ao;
                    else
                        tone = 0.3f + 0.4f * height + 0.14f * normal.y + piece.ShadeOffset + paint.Range(-0.04f, 0.04f) - 0.62f * ao;
                    return;
            }
        }

        /// <summary>The steepest leaves snow settles on (a conifer's tiers and a cypress's flame are steep, so it holds on steeper faces there).</summary>
        private float SnowSlope =>
            Species == TreeSpecies.Pine || Species == TreeSpecies.Fir || Species == TreeSpecies.Bamboo || Species == TreeSpecies.PyramidTree ? 0.3f :
            Species == TreeSpecies.Cypress ? 0.18f : 0.42f;

        private void Snow(Vector3 normal, float ao, out TreeSwatch swatch, out float tone)
        {
            swatch = TreeSwatch.Snow;
            tone = 0.62f + 0.3f * normal.y + paint.Range(-0.03f, 0.03f) - 0.35f * ao;
        }

        /// <summary>True when the face lies on a cut; <paramref name="ring"/> is its distance from the heart (1 = the rim).</summary>
        private static bool OnCut(Cut[] cuts, Vector3 centre, Vector3 normal, out float ring)
        {
            foreach (Cut cut in cuts)
            {
                if (Vector3.Dot(normal, cut.Normal) < 0.8f)
                    continue;
                Vector3 offset = centre - cut.Centre;
                offset -= cut.Normal * Vector3.Dot(offset, cut.Normal);
                ring = offset.magnitude / Mathf.Max(0.01f, cut.Radius);
                if (ring <= 1.1f)
                    return true;
            }
            ring = 0f;
            return false;
        }

        /// <summary>The colour of one leaf cluster, frond or strand for this foliage.</summary>
        private TreeSwatch LeafSwatch(TreeSwatch green)
        {
            switch (Foliage)
            {
                case TreeFoliage.Autumn:
                    switch (Species)
                    {
                        case TreeSpecies.Palm: return paint.Chance(0.3f) ? TreeSwatch.AutumnYellow : green;
                        case TreeSpecies.Acacia: return paint.Chance(0.6f) ? TreeSwatch.AutumnYellow : green;
                        case TreeSpecies.Willow: return paint.Chance(0.75f) ? TreeSwatch.AutumnYellow : green;
                        case TreeSpecies.GoldenWillow: return paint.Chance(0.85f) ? TreeSwatch.AutumnYellow : TreeSwatch.AutumnOrange;
                        case TreeSpecies.ColumnTree: return paint.Chance(0.8f) ? TreeSwatch.AutumnYellow : TreeSwatch.AutumnOrange;
                        case TreeSpecies.Birch: return paint.Chance(0.8f) ? TreeSwatch.AutumnYellow : TreeSwatch.AutumnOrange;
                        case TreeSpecies.Maple:
                        {
                            float v = paint.Value;
                            return v < 0.55f ? TreeSwatch.MapleRed : v < 0.85f ? TreeSwatch.AutumnOrange : TreeSwatch.AutumnYellow;
                        }
                        case TreeSpecies.Bush:
                        {
                            float v = paint.Value;
                            return v < 0.5f ? TreeSwatch.AutumnRed : v < 0.8f ? TreeSwatch.AutumnOrange : TreeSwatch.AutumnYellow;
                        }
                        case TreeSpecies.Oak:
                        case TreeSpecies.AncientOak:
                        case TreeSpecies.WorldTree:
                        case TreeSpecies.CubeTree:
                        case TreeSpecies.CloudTree:
                            return AutumnSwatch();
                        // The fruit trees turn their own colours: pears and blueberries crimson, peaches and currants yellow.
                        case TreeSpecies.AppleTree: return Mix(0.45f, TreeSwatch.AutumnYellow, 0.75f, TreeSwatch.AutumnOrange, green);
                        case TreeSpecies.PearTree: return Mix(0.45f, TreeSwatch.AutumnRed, 0.65f, TreeSwatch.MapleRed, paint.Chance(0.6f) ? TreeSwatch.AutumnOrange : TreeSwatch.AutumnYellow);
                        case TreeSpecies.CherryTree: return Mix(0.4f, TreeSwatch.AutumnOrange, 0.75f, TreeSwatch.AutumnRed, TreeSwatch.AutumnYellow);
                        case TreeSpecies.PlumTree: return Mix(0.5f, TreeSwatch.AutumnYellow, 0.8f, TreeSwatch.AutumnOrange, TreeSwatch.AutumnRed);
                        case TreeSpecies.PeachTree: return Mix(0.7f, TreeSwatch.AutumnYellow, 0.95f, TreeSwatch.AutumnOrange, green);
                        case TreeSpecies.CoconutPalm: return paint.Chance(0.3f) ? TreeSwatch.AutumnYellow : green;
                        case TreeSpecies.BlueberryBush: return Mix(0.45f, TreeSwatch.MapleRed, 0.85f, TreeSwatch.AutumnRed, TreeSwatch.AutumnOrange);
                        case TreeSpecies.RaspberryBush: return Mix(0.6f, TreeSwatch.AutumnYellow, 0.85f, TreeSwatch.AutumnOrange, green);
                        case TreeSpecies.BlackberryBush: return Mix(0.45f, TreeSwatch.AutumnRed, 0.65f, TreeSwatch.MapleRed, paint.Chance(0.55f) ? TreeSwatch.AutumnOrange : green);
                        case TreeSpecies.RedcurrantBush: return Mix(0.7f, TreeSwatch.AutumnYellow, 0.95f, TreeSwatch.AutumnOrange, green);
                        // The small plants yellow and dry out; ferns go bronze, grasses to straw, strawberries red.
                        case TreeSpecies.Fern: return Mix(0.45f, TreeSwatch.AutumnOrange, 0.75f, TreeSwatch.Straw, TreeSwatch.AutumnYellow);
                        case TreeSpecies.GrassTuft:
                        case TreeSpecies.Reeds:
                        case TreeSpecies.Wheat:
                        case TreeSpecies.Corn:
                            return Mix(0.55f, TreeSwatch.Straw, 0.8f, TreeSwatch.DeadStalk, TreeSwatch.AutumnYellow);
                        case TreeSpecies.WaterLily: return Mix(0.35f, TreeSwatch.AutumnYellow, 0.55f, TreeSwatch.AutumnRed, green);
                        case TreeSpecies.Strawberry: return Mix(0.45f, TreeSwatch.AutumnRed, 0.7f, TreeSwatch.MapleRed, green);
                        case TreeSpecies.Rose: return Mix(0.4f, TreeSwatch.AutumnYellow, 0.6f, TreeSwatch.AutumnOrange, green);
                        case TreeSpecies.GlowberryBush: return Mix(0.45f, TreeSwatch.AutumnRed, 0.7f, TreeSwatch.MapleRed, green);
                        case TreeSpecies.StarfruitTree: return Mix(0.5f, TreeSwatch.AutumnYellow, 0.8f, TreeSwatch.AutumnOrange, green);
                        default:
                            return LowPolyTreeCatalog.IsSmallPlant(Species) ? Mix(0.35f, TreeSwatch.AutumnYellow, 0.6f, TreeSwatch.Straw, green) : green;
                    }
                case TreeFoliage.Blossom:
                    if (Species == TreeSpecies.Acacia)
                        return paint.Chance(0.55f) ? TreeSwatch.AutumnYellow : green;
                    // The fruit trees in bloom, with their first leaves among the flowers: apples pink-white, pears and
                    // plums white, cherries pink, peaches deep pink.
                    switch (Species)
                    {
                        case TreeSpecies.AppleTree: return Mix(0.55f, TreeSwatch.BlossomLight, 0.75f, TreeSwatch.MushroomSpot, paint.Chance(0.5f) ? TreeSwatch.Blossom : green);
                        case TreeSpecies.PearTree: return Mix(0.8f, TreeSwatch.MushroomSpot, 0.9f, TreeSwatch.BlossomLight, green);
                        case TreeSpecies.CherryTree: return Mix(0.55f, TreeSwatch.Blossom, 0.95f, TreeSwatch.BlossomLight, green);
                        case TreeSpecies.PlumTree: return Mix(0.65f, TreeSwatch.MushroomSpot, 0.88f, TreeSwatch.BlossomLight, green);
                        case TreeSpecies.PeachTree: return Mix(0.5f, TreeSwatch.Flower, 0.88f, TreeSwatch.Blossom, green);
                        case TreeSpecies.StarfruitTree: return Mix(0.6f, TreeSwatch.PetalViolet, 0.85f, TreeSwatch.BlossomLight, green);
                    }
                    // Stylized trees blossom block by block (pad by pad), broadleaves cluster by cluster.
                    if (!IsBroadleaf && Species != TreeSpecies.CubeTree && Species != TreeSpecies.CloudTree)
                        return green;
                    return paint.Chance(0.62f) ? TreeSwatch.Blossom : TreeSwatch.BlossomLight;
                case TreeFoliage.Glowing:
                    // Glowing leaves: teal, now and then a cyan cluster.
                    return paint.Chance(0.2f) ? TreeSwatch.GlowCyan : TreeSwatch.GlowLeaf;
                default:
                    return green;
            }
        }

        private TreeSwatch AutumnSwatch()
        {
            float v = paint.Value;
            return v < 0.45f ? TreeSwatch.AutumnOrange : v < 0.72f ? TreeSwatch.AutumnRed : TreeSwatch.AutumnYellow;
        }

        /// <summary>One of three colours: <paramref name="a"/> with chance <paramref name="pa"/>, <paramref name="b"/> up to <paramref name="pb"/>, else <paramref name="rest"/>.</summary>
        private TreeSwatch Mix(float pa, TreeSwatch a, float pb, TreeSwatch b, TreeSwatch rest)
        {
            float v = paint.Value;
            return v < pa ? a : v < pb ? b : rest;
        }

        /// <summary>The fruit trees and berry bushes that shed their leaves (all but citrus and the coconut palm).</summary>
        private bool IsDeciduousFruit =>
            Species == TreeSpecies.AppleTree || Species == TreeSpecies.PearTree || Species == TreeSpecies.CherryTree ||
            Species == TreeSpecies.PlumTree || Species == TreeSpecies.PeachTree || Species == TreeSpecies.BlueberryBush ||
            Species == TreeSpecies.RaspberryBush || Species == TreeSpecies.BlackberryBush || Species == TreeSpecies.RedcurrantBush;

        /// <summary>The trees whose leaves change colour leaf by leaf in autumn and blossom in spring.</summary>
        private bool IsBroadleaf =>
            Species == TreeSpecies.Oak || Species == TreeSpecies.AncientOak || Species == TreeSpecies.Birch ||
            Species == TreeSpecies.Maple || Species == TreeSpecies.Bush || Species == TreeSpecies.WorldTree;
    }
}
