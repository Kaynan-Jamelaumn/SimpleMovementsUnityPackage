using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// The kinds of tree <see cref="LowPolyTreeBuilder"/> makes (sizes, colours and biomes: <see cref="LowPolyTreeCatalog"/>).
/// New kinds are added at the end, so the values saved in prefabs keep their meaning.
/// </summary>
public enum TreeSpecies
{
    /// <summary>A broad oak: a short thick trunk forking into branches under lumpy round leaf clusters (about 6.5 m tall).</summary>
    Oak,
    /// <summary>A broad conifer: a straight trunk under stacked tiers of jagged, drooping needles (about 9 m tall).</summary>
    Pine,
    /// <summary>A slender white birch with dark marks and small clusters in a loose oval crown (about 9 m tall).</summary>
    Birch,
    /// <summary>A palm: a curved, ringed trunk with a crown of arching, serrated fronds and coconuts (about 8 m tall).</summary>
    Palm,
    /// <summary>A huge old oak for landmarks: buttress roots, a massive trunk and a wide canopy (about 11 m tall and wide).</summary>
    AncientOak,
    /// <summary>A maple: a central trunk under a tall, dense oval crown; bright red in autumn (about 8.5 m tall).</summary>
    Maple,
    /// <summary>A slim fir: a narrow spire of many small drooping tiers (about 11.5 m tall).</summary>
    Fir,
    /// <summary>A Mediterranean cypress: a tall, narrow flame of dark foliage (about 9.5 m tall, 2 m wide).</summary>
    Cypress,
    /// <summary>A weeping willow: a leaning trunk, a wide dome and curtains of hanging leaf strands (about 7 m tall).</summary>
    Willow,
    /// <summary>A savanna acacia: a forked, leaning trunk under flat, layered umbrella pads (about 6 m tall, 8 m wide).</summary>
    Acacia,
    /// <summary>A rainforest giant: buttress roots, a tall straight trunk, a wide layered crown and hanging vines (about 13 m tall).</summary>
    JungleTree,
    /// <summary>A bare, dead tree: a gnarled trunk and forked, pointed branches (about 7 m tall).</summary>
    DeadTree,
    /// <summary>A desert saguaro: a ribbed column with arms bending upwards and buds on top (about 4.5 m tall).</summary>
    Cactus,
    /// <summary>A round bush of lumpy leaf clusters hugging the ground (about 1.3 m tall).</summary>
    Bush,
    /// <summary>A cut tree stump with roots, rings on its cut face and patches of moss (about 0.7 m tall).</summary>
    Stump,
    /// <summary>A fallen log lying on the ground: cut ends with rings, broken branch stubs and moss (about 3.8 m long).</summary>
    FallenLog,
    /// <summary>A bamboo cluster: a clump of tall, jointed culms arching out, with sprays of narrow leaves (about 7 m tall).</summary>
    Bamboo,
    /// <summary>A cluster of small mushrooms of mixed kinds: spotted toadstools, fat boletes, bell caps and parasols (about 0.6 m tall).</summary>
    MushroomCluster,
    /// <summary>
    /// A fantasy giant mushroom: a thick stem with a skirt under a huge cap - a spotted toadstool, a bun-capped bolete or a
    /// wide parasol - standing alone on its flared foot (about 7 m tall).
    /// </summary>
    GiantMushroom,
    /// <summary>A fantasy mushroom tree: a twisted trunk branching into stems that end in caps, with shelf fungi on the trunk (about 8 m tall).</summary>
    MushroomTree,
    /// <summary>A giant redwood: a massive fluted, reddish trunk, bare below, under a narrow crown of drooping sprays (about 32 m tall).</summary>
    Redwood,
    /// <summary>
    /// A fantasy world tree for landmarks: a trunk of twisted, intertwined trunks on arching roots, huge spreading limbs, a vast
    /// layered canopy, hanging vines and golden fruit (about 24 m tall, 30 m wide).
    /// </summary>
    WorldTree,
    /// <summary>
    /// A golden weeping willow shaped like a fountain: a tall straight trunk, long limbs rising and arching over, and tiers
    /// of golden-green curtains hanging from them almost to the ground (about 9 m tall).
    /// </summary>
    GoldenWillow,
    /// <summary>A giant morel: a tall cone of honeycomb ridges and deep pits, honey brown, on a thick pale stem (about 5 m tall).</summary>
    GiantMorel,
    /// <summary>
    /// Giant shaggy ink caps: a clump of tall white bell caps with shaggy scales and inky black rims, on slender stems
    /// (about 5 m tall).
    /// </summary>
    InkCap,
    /// <summary>A giant funnel mushroom: golden-orange trumpets with wavy rims and ridged undersides, rising from one foot (about 4.5 m tall).</summary>
    FunnelMushroom,
    /// <summary>A giant coral fungus: a branching coral of pink fingers with rounded tips on a pale foot (about 3.5 m tall).</summary>
    CoralFungus,
    /// <summary>A fantasy tiered mushroom: a curving stalk with flat blue-violet caps stacked up it like a pagoda (about 7 m tall).</summary>
    TieredMushroom,
    /// <summary>A stylized tree whose leaves are cubes: a forked trunk holding bevelled blocks of leaves (about 6.5 m tall).</summary>
    CubeTree,
    /// <summary>A stylized conifer of stacked square pyramids, each tier turned against the one below (about 8 m tall).</summary>
    PyramidTree,
    /// <summary>A stylized poplar whose crown is a bundle of upright hexagonal columns (about 9 m tall).</summary>
    ColumnTree,
    /// <summary>A stylized cloud tree: a twisting trunk and branches holding flat, bevelled octagonal pads of leaves in layers (about 5.5 m tall).</summary>
    CloudTree,
    /// <summary>A fantasy crystal tree: a twisted trunk whose branches end in clusters of pointed hexagonal crystals (about 6 m tall).</summary>
    CrystalTree,
    // The fruit trees and berry bushes. Their fruit is not part of the tree's mesh: the tree records where it hangs
    // (LowPolyTreeMeshData.FruitPoints) and the fruit is drawn on its own (LowPolyFruitBuilder), so it can grow, ripen,
    // be picked and fall.
    /// <summary>An apple tree: a short trunk, scaffold limbs and a broad, rounded crown that bows under its apples (about 4.5 m tall).</summary>
    AppleTree,
    /// <summary>A pear tree: a straight central trunk with branches swept upwards in a tall, narrow crown (about 6 m tall).</summary>
    PearTree,
    /// <summary>A cherry tree: reddish bark banded with dark lenticels, long limbs spreading into a wide crown (about 5.5 m tall).</summary>
    CherryTree,
    /// <summary>A plum tree: a dark, crooked trunk and many limbs in a rounded, slightly ragged crown (about 4.8 m tall).</summary>
    PlumTree,
    /// <summary>A peach tree: a low, open vase of limbs with no centre, holding long clusters of narrow leaves (about 3.8 m tall).</summary>
    PeachTree,
    /// <summary>An orange tree: an evergreen dome of dark, glossy leaves reaching almost to the ground (about 4.2 m tall).</summary>
    OrangeTree,
    /// <summary>A lemon tree: a smaller, looser evergreen crown, lighter green, with branches poking out (about 3.6 m tall).</summary>
    LemonTree,
    /// <summary>A coconut palm: a tall curved, ringed trunk and a crown of long fronds over bunches of coconuts (about 8.5 m tall).</summary>
    CoconutPalm,
    /// <summary>A blueberry bush: many thin reddish stems in a round, open bush of small blue-green leaves (about 1.1 m tall).</summary>
    BlueberryBush,
    /// <summary>A raspberry bush: a thicket of upright canes, leafy along their tops, arching a little outwards (about 1.6 m tall).</summary>
    RaspberryBush,
    /// <summary>A blackberry bramble: long purple canes arching up and out and back down towards the ground (about 1.3 m tall, 2.6 m wide).</summary>
    BlackberryBush,
    /// <summary>A redcurrant bush: an upright vase of grey-brown stems with bright green clusters (about 1.3 m tall).</summary>
    RedcurrantBush,
    // The small plants: herbs, flowers, wild plants, mushrooms and vegetables. Like the fruit trees, most of them record
    // where their produce grows (LowPolyTreeMeshData.FruitPoints) - flower heads, sprigs, mushrooms, roots, heads, pods -
    // and the produce is drawn on its own (LowPolyFruitBuilder), so it can grow, ripen and be picked. Characters walk
    // through them: they get a trigger collider to be aimed at, not a solid one (LowPolyTreeCatalog.IsSmallPlant).
    /// <summary>Chamomile: a clump of slender, branching stems with feathery leaves and small white daisy heads (about 0.4 m tall).</summary>
    Chamomile,
    /// <summary>Lavender: a rounded mound of grey-green needle leaves with tall stems topped by violet spikes (about 0.6 m tall).</summary>
    Lavender,
    /// <summary>Mint: a dense clump of upright stems with pairs of bright, oval, toothed leaves and leafy tips to pick (about 0.4 m tall).</summary>
    Mint,
    /// <summary>Sage: a low, woody mound of soft grey-green leaves, with leafy shoots to pick and a few violet spikes (about 0.45 m tall).</summary>
    Sage,
    /// <summary>Rosemary: an upright woody shrublet of stems clothed in dark needle leaves, with pale blue flowers (about 0.65 m tall).</summary>
    Rosemary,
    /// <summary>Basil: a bushy, compact herb of glossy, cupped, bright green leaves in pairs (about 0.4 m tall).</summary>
    Basil,
    /// <summary>Fantasy mandrakes: a patch of mounds, each a rosette of broad, wrinkled leaves round purple bells over a man-shaped root (about 0.3 m tall).</summary>
    Mandrake,
    /// <summary>Nightshade: a bushy herb of dark, purple-tinged leaves, purple star flowers and glossy black berries (about 0.7 m tall).</summary>
    Nightshade,
    /// <summary>Fantasy moonpetal: a clump of silvery leaves with slender stalks of pale, glowing silver-blue flowers (about 0.5 m tall).</summary>
    Moonpetal,
    /// <summary>Fantasy emberroot: a patch of scorched earth with glowing coals and red, flame-shaped leaves over glowing roots (about 0.35 m tall).</summary>
    Emberroot,
    /// <summary>Fantasy frostbloom: a clump of icy, pale blue leaves with stalks of crystalline ice-blue flowers that glow faintly (about 0.45 m tall).</summary>
    Frostbloom,
    /// <summary>Fantasy twilight bloom: tall stems over dark, purple-green leaves, with glowing indigo trumpets (about 0.8 m tall).</summary>
    TwilightBloom,
    /// <summary>Daisies: a rosette of spoon-shaped leaves and thin stalks with white, yellow-hearted flower heads (about 0.25 m tall).</summary>
    Daisy,
    /// <summary>Poppies: feathery grey-green leaves and wiry stalks with red cups round a black heart; seed pods when they go over (about 0.6 m tall).</summary>
    Poppy,
    /// <summary>Sunflowers: tall, thick stalks with big heart-shaped leaves and huge yellow heads of seeds turned to the sun (about 2 m tall).</summary>
    Sunflower,
    /// <summary>Tulips: broad blue-green leaves and stalks with cup-shaped flowers - red, yellow or pink (about 0.45 m tall).</summary>
    Tulip,
    /// <summary>Bluebells: a clump of strap leaves and arching stalks hung with blue bells along one side (about 0.35 m tall).</summary>
    Bluebell,
    /// <summary>A rose bush: arching thorny canes with dark leaflets and roses - red, pink or white - that turn to hips (about 1 m tall).</summary>
    Rose,
    /// <summary>Lilies: tall stems in whorls of narrow leaves, topped by large trumpet flowers - white or orange (about 0.9 m tall).</summary>
    Lily,
    /// <summary>Foxgloves: a rosette of large soft leaves and tall spikes of purple-pink bells (about 1.2 m tall).</summary>
    Foxglove,
    /// <summary>Dandelions: a flat rosette of toothed leaves and hollow stalks with yellow heads that turn to seed clocks (about 0.25 m tall).</summary>
    Dandelion,
    /// <summary>A fern: a rosette of arching fronds, each a stalk lined with leaflets (about 0.9 m tall, 1.4 m wide).</summary>
    Fern,
    /// <summary>A tuft of grass: a dense clump of thin blades arching out, with a few seed heads (about 0.5 m tall).</summary>
    GrassTuft,
    /// <summary>Reeds: a clump of tall strap leaves and stalks with brown cattail heads, for the water's edge (about 1.8 m tall).</summary>
    Reeds,
    /// <summary>A water lily: round, notched pads and white-pink flowers floating on the water (the pivot on its surface; about 1.6 m across).</summary>
    WaterLily,
    /// <summary>Fly agarics: a group of red, white-spotted toadstools, one big and smaller ones round it (about 0.13 m tall).</summary>
    FlyAgaric,
    /// <summary>Porcini: a group of fat, brown-capped boletes on bulbous stems (about 0.1 m tall).</summary>
    Porcini,
    /// <summary>Chanterelles: two or three tight clusters of golden funnels with wavy rims (about 0.06 m tall).</summary>
    Chanterelle,
    /// <summary>Morels: a group of honeycombed cones on pale stems (about 0.1 m tall).</summary>
    Morel,
    /// <summary>Puffballs: a huddle of round white puffballs that turn brown and split when old (about 0.07 m tall).</summary>
    Puffball,
    /// <summary>Shaggy ink caps: a clump of tall, white, shaggy bells that melt into black ink as they age (about 0.17 m tall).</summary>
    ShaggyInkCap,
    /// <summary>Parasols: two or three tall, slender stems under wide, scaly caps (about 0.22 m tall).</summary>
    Parasol,
    /// <summary>Fantasy glowcaps: tufts of slender glowing blue bells, each tuft from one spot (about 0.08 m tall).</summary>
    Glowcap,
    /// <summary>Carrots: a row of earth where feathery tops grow over orange roots (about 0.35 m tall).</summary>
    Carrot,
    /// <summary>A potato plant: a leafy bush with white and purple flowers on an earthed-up mound, potatoes showing at its foot (about 0.55 m tall).</summary>
    Potato,
    /// <summary>A tomato plant: a stem tied to a cane, compound leaves and trusses of tomatoes (about 1.2 m tall).</summary>
    Tomato,
    /// <summary>Cabbages: a bed of blue-green outer leaves round tight round heads (about 0.35 m tall).</summary>
    Cabbage,
    /// <summary>Lettuces: a bed of earth where loose, frilly light-green heads grow (about 0.2 m tall).</summary>
    Lettuce,
    /// <summary>A pumpkin patch: a sprawling vine of big lobed leaves and tendrils, with ribbed pumpkins on the ground (about 0.5 m tall, 2.5 m wide).</summary>
    Pumpkin,
    /// <summary>Corn: a few tall stalks with long arching leaves, tassels on top and cobs in green husks (about 2 m tall).</summary>
    Corn,
    /// <summary>Wheat: a patch of stalks with thin leaves and ears that turn golden (about 0.9 m tall).</summary>
    Wheat,
    /// <summary>Climbing beans: a vine twining up a pole, with leaves of three leaflets and hanging pods (about 1.8 m tall).</summary>
    Bean,
    /// <summary>Onions: a row of earth with bulbs half out of the ground under tubular blue-green leaves (about 0.35 m tall).</summary>
    Onion,
    /// <summary>Beetroot: a row of earth with red-veined leaves on red stems over round red roots (about 0.3 m tall).</summary>
    Beetroot,
    /// <summary>A pepper plant: a small bushy plant of glossy leaves with bell peppers hanging - red or yellow (about 0.6 m tall).</summary>
    Pepper,
    /// <summary>Strawberries: low clumps of toothed leaves in threes, with runners and berries hanging near the ground (about 0.2 m tall).</summary>
    Strawberry,
    /// <summary>A fantasy moonfruit tree: a slender silver trunk under weeping silvery-blue leaves, with pale glowing fruit (about 5 m tall).</summary>
    MoonfruitTree,
    /// <summary>A fantasy emberfruit tree: a charred trunk with glowing cracks under flame-red leaves, with glowing ember-shaped fruit (about 4.5 m tall).</summary>
    EmberfruitTree,
    /// <summary>A fantasy starfruit tree: a smooth trunk under layered teal clusters, with golden star-shaped fruit (about 4.8 m tall).</summary>
    StarfruitTree,
    /// <summary>A fantasy gemfruit tree: a twisted dark trunk under deep green clusters, with faceted gem fruit - amethyst, ruby or emerald (about 4.5 m tall).</summary>
    GemfruitTree,
    /// <summary>A fantasy frostberry bush: a round bush of icy pale-blue leaves with clusters of frosted blue berries that ripen in winter (about 1.2 m tall).</summary>
    FrostberryBush,
    /// <summary>A fantasy glowberry bush: dark purple-green leaves with clusters of glowing cyan berries (about 1.1 m tall).</summary>
    GlowberryBush,
    // The single mushrooms: one of each herb-sized mushroom on its own (the species above of the same name are groups).
    /// <summary>A single fly agaric: one red, white-spotted toadstool (about 0.12 m tall).</summary>
    FlyAgaricSingle,
    /// <summary>A single porcini: one fat, brown-capped bolete on a bulbous stem (about 0.1 m tall).</summary>
    PorciniSingle,
    /// <summary>A single chanterelle: one golden funnel with a wavy rim (about 0.06 m tall).</summary>
    ChanterelleSingle,
    /// <summary>A single morel: one honeycombed cone on a pale stem (about 0.1 m tall).</summary>
    MorelSingle,
    /// <summary>A single puffball: one round white puffball (about 0.07 m tall).</summary>
    PuffballSingle,
    /// <summary>A single shaggy ink cap: one tall, white, shaggy bell (about 0.17 m tall).</summary>
    ShaggyInkCapSingle,
    /// <summary>A single parasol: one tall, slender stem under a wide, scaly cap (about 0.22 m tall).</summary>
    ParasolSingle,
    /// <summary>A single fantasy glowcap: two or three glowing blue bells from one foot (about 0.08 m tall).</summary>
    GlowcapSingle,
}

/// <summary>
/// The colour of a tree's leaves. Only colours change between foliages: the same species and seed give the same
/// shape in every foliage, so a green tree can be swapped for its autumn or snowy twin. Not every species has every
/// foliage (<see cref="LowPolyTreeCatalog.Supports"/>): conifers have no autumn, a dead tree has no leaves to colour.
/// </summary>
public enum TreeFoliage
{
    /// <summary>Summer green (a dead tree, a stump, a log or a mushroom: their usual look).</summary>
    Green,
    /// <summary>Orange, red and yellow leaves; birches and willows turn yellow, maples red, palms and acacias dry out.</summary>
    Autumn,
    /// <summary>Snow on every upward-facing leaf and branch that sees the sky.</summary>
    Snowy,
    /// <summary>Pink and white blossom; acacias flower yellow, cacti flower pink.</summary>
    Blossom,
    /// <summary>
    /// Fantasy colours that give off their own light: glowing mushroom caps, gills and spots, a world tree's glowing leaves
    /// and fruit (the material's emission map: <see cref="LowPolyTreePalette.Emission"/>).
    /// </summary>
    Glowing,
    /// <summary>
    /// No leaves: the bare branches and twigs of a tree that has shed them (late autumn, a winter without snow, early
    /// spring). The fruit trees and berry bushes that lose their leaves come in it.
    /// </summary>
    Bare,
    /// <summary>Bare branches with snow on every upward-facing branch and twig that sees the sky: a leafless tree in winter.</summary>
    Winter,
}

/// <summary>
/// How finely a tree is built. The detail changes the facets, not the tree: the same species and seed give the same
/// trunk, branches and crown at every detail (only High and Ultra add small parts, like twigs and lumps).
/// </summary>
public enum TreeDetail
{
    /// <summary>The classic low poly look: few, large facets (about 450 to 4,500 triangles a tree).</summary>
    Low,
    /// <summary>
    /// The same faceted look with more, smaller facets: rounder trunks and branches that bend smoothly, leaf clusters made
    /// of many lumps, conifer tiers with more and longer points (about 1,700 to 20,000 triangles a tree).
    /// </summary>
    High,
    /// <summary>
    /// Smaller facets still, for trees seen up close: round trunks, leaf clusters of many small lumps, conifer tiers with
    /// half as many points again (about 2,000 to 40,000 triangles a tree; the biggest need 32-bit mesh indices).
    /// </summary>
    Ultra,
}

/// <summary>
/// The fruit a fruit tree or berry bush bears, or the produce a small plant gives - flower heads, sprigs, mushrooms, roots,
/// heads, pods, ears (<see cref="LowPolyTreeCatalog.Fruit"/>); None for every other species.
/// </summary>
public enum TreeFruit
{
    None,
    Apple,
    Pear,
    Cherry,
    Plum,
    Peach,
    Orange,
    Lemon,
    Coconut,
    Blueberry,
    Raspberry,
    Blackberry,
    Redcurrant,
    // The produce of the herbs, flowers, mushrooms, vegetables and fantasy plants.
    Chamomile,
    Lavender,
    Mint,
    Sage,
    Rosemary,
    Basil,
    Mandrake,
    Nightshade,
    Moonpetal,
    Emberroot,
    Frostbloom,
    TwilightBloom,
    Daisy,
    Poppy,
    Sunflower,
    Tulip,
    Bluebell,
    Rose,
    Lily,
    Foxglove,
    Dandelion,
    FlyAgaric,
    Porcini,
    Chanterelle,
    Morel,
    Puffball,
    ShaggyInkCap,
    Parasol,
    Glowcap,
    Carrot,
    Potato,
    Tomato,
    Cabbage,
    Lettuce,
    Pumpkin,
    Corn,
    Wheat,
    Bean,
    Onion,
    Beetroot,
    Pepper,
    Strawberry,
    Moonfruit,
    Emberfruit,
    Starfruit,
    Gemfruit,
    Frostberry,
    Glowberry,
}

/// <summary>
/// Where one fruit hangs on a fruit tree or bush (see <see cref="LowPolyTreeMeshData.FruitPoints"/>): on the outside of
/// its leaf clusters, mostly low and to the side, on the end of a thin twig that shows when the tree is bare. On a small
/// plant, where a piece of its produce grows: a flower head on its stalk, a mushroom or a root in the ground (those stand
/// up from the spot: <see cref="Hang"/> points up).
/// </summary>
[System.Serializable]
public struct TreeFruitPoint
{
    /// <summary>Where the fruit's stalk meets its twig, in the tree's space (metres, the pivot at the foot of the trunk).</summary>
    public Vector3 Position;
    /// <summary>
    /// The way the fruit hangs from <see cref="Position"/>: down, and a little out from its cluster (a unit vector). Up for
    /// produce that stands on its spot (a flower head on its stalk's tip, a mushroom, a carrot, a pumpkin on the ground).
    /// </summary>
    public Vector3 Hang;
    /// <summary>How big the fruit grows there, as a share of its kind's usual size (about 0.85 to 1.15).</summary>
    public float Size;

    public TreeFruitPoint(Vector3 position, Vector3 hang, float size)
    {
        Position = position;
        Hang = hang;
        Size = size;
    }
}

/// <summary>Which part of a tree a triangle belongs to.</summary>
public enum TreePart
{
    /// <summary>The trunk, branches and roots (and a cactus's body, a bamboo culm, a mushroom's stem).</summary>
    Wood,
    /// <summary>The leaves, needles, fronds, vines, flowers, fruit and moss (and a mushroom's cap and its spots).</summary>
    Leaves,
}

/// <summary>
/// Which leaves get a collider of their own (on the tree's child "Leaves Collider"), next to the wood's. The wood (trunk,
/// branches, roots, a mushroom's stem) always collides, with a collider that is exactly its drawn shape (never a hull
/// round the tree), so characters can walk right up to the bark, between the roots and under the branches.
/// </summary>
public enum TreeLeavesCollision
{
    /// <summary>
    /// Only "leaves" that are solid things collide: mushroom caps (and crystals). Leaves, needles, fronds, strands and
    /// flowers do not, so characters walk through the foliage up to the trunk and branches. The default.
    /// </summary>
    SolidOnly,
    /// <summary>Every tree's leaves collide too, each with exactly its drawn shape: characters bump into leaf clusters and stand on them.</summary>
    All,
    /// <summary>Only the wood collides; characters and rays pass through every leaf and cap.</summary>
    None,
}

/// <summary>
/// A generated tree as plain arrays, ready for a <c>Mesh</c>: flat shaded (every triangle has its own three vertices,
/// all with the triangle's normal), coloured through <see cref="LowPolyTreePalette"/> (UVs on a palette swatch, the same
/// colour in the vertex colours), Unity's clockwise winding, the pivot at the foot of the trunk (y = 0 is the ground).
/// Every part is a closed surface, so the mesh, or each of its two parts (<see cref="PartGeometry"/>), works as an exact
/// (non-convex) MeshCollider.
/// </summary>
public sealed class LowPolyTreeMeshData
{
    public Vector3[] Vertices;
    public Vector3[] Normals;
    public Vector2[] Uvs;
    public Color32[] Colors;
    public int[] Triangles;

    /// <summary>
    /// Triangles [0, WoodTriangleCount) are wood (trunk, branches, roots); the rest are leaves, flowers, fruit and moss.
    /// A tree without leaves (a dead tree, a cactus without buds) is wood only.
    /// </summary>
    public int WoodTriangleCount;

    /// <summary>
    /// The first triangle of each closed shell (the trunk, a branch, a leaf cluster, a frond...), in order. The last
    /// shell ends at <see cref="TriangleCount"/>.
    /// </summary>
    public int[] ShellStarts;

    /// <summary>The box around the vertices.</summary>
    public Vector3 Min, Max;

    /// <summary>How finely the tree was built.</summary>
    public TreeDetail Detail;

    /// <summary>
    /// Where the fruit of a fruit tree or berry bush hangs (empty for every other species), in an order that is the same
    /// at every detail and in every foliage: the same seed gives the same points, so a fruit's index means the same
    /// fruit on the green, autumn and bare tree.
    /// </summary>
    public TreeFruitPoint[] FruitPoints = new TreeFruitPoint[0];

    public int TriangleCount => Triangles == null ? 0 : Triangles.Length / 3;

    /// <summary>The part a triangle of this mesh belongs to.</summary>
    public TreePart PartOf(int triangle) => triangle < WoodTriangleCount ? TreePart.Wood : TreePart.Leaves;

    /// <summary>How many of the mesh's triangles belong to a part (wood or leaves).</summary>
    public int TriangleCountOf(TreePart part) => part == TreePart.Wood ? WoodTriangleCount : TriangleCount - WoodTriangleCount;

    /// <summary>
    /// One part of the tree (the wood, or the leaves) as a collision mesh: exactly that part's drawn triangles, in the
    /// same order and winding, as positions only, every corner shared by the triangles that meet there (the drawn mesh
    /// repeats a corner for each flat-shaded triangle; a collider only needs it once). Every shell stays closed, so a
    /// non-convex MeshCollider on it has exactly the drawn shape. Both arrays are empty for a part the tree has none of.
    /// </summary>
    public void PartGeometry(TreePart part, out Vector3[] vertices, out int[] triangles)
    {
        int first = part == TreePart.Wood ? 0 : WoodTriangleCount;
        int count = TriangleCountOf(part);
        triangles = new int[count * 3];
        var index = new Dictionary<(float, float, float), int>(count * 3 / 4 + 1);
        var points = new List<Vector3>(count * 3 / 4 + 1);
        for (int k = 0; k < triangles.Length; k++)
        {
            Vector3 p = Vertices[Triangles[first * 3 + k]];
            if (!index.TryGetValue((p.x, p.y, p.z), out int i))
            {
                i = points.Count;
                index.Add((p.x, p.y, p.z), i);
                points.Add(p);
            }
            triangles[k] = i;
        }
        vertices = points.ToArray();
    }
}

/// <summary>Names and seeds of generated trees.</summary>
public static class LowPolyTreeNames
{
    /// <summary>"Oak_01", "Oak_Autumn_02", "Pine_Snowy_03" (variant counts from 0).</summary>
    public static string AssetName(TreeSpecies species, TreeFoliage foliage, int variant)
    {
        string number = (variant + 1).ToString("00", CultureInfo.InvariantCulture);
        return foliage == TreeFoliage.Green ? species + "_" + number : species + "_" + foliage + "_" + number;
    }

    /// <summary>
    /// The seed of a variant: depends on the base seed, the species and the variant only (not the foliage), so
    /// "Oak_02" and "Oak_Autumn_02" are the same tree in two seasons.
    /// </summary>
    public static int VariantSeed(int baseSeed, TreeSpecies species, int variant) =>
        TreeRandom.Hash(baseSeed, (int)species + 1, variant + 1);
}
