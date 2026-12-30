#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

// TerrainGeneratorEditor: the detailed hover text for every field (see TerrainGeneratorEditor.cs).
public partial class TerrainGeneratorEditor
{
    // ------------------------------------------------------------------ tooltips

    /// <summary>
    /// Detailed hover text per serialized field name: what the value does and what changing it implies.
    /// Fields not listed here fall back to their own [Tooltip] attribute in TerrainGenerator.cs.
    /// </summary>
    private static readonly Dictionary<string, string> FieldTips = new Dictionary<string, string>
    {
        // --- Terrain configuration
        { "terrainSize",
            "Heightmap cells per chunk side (Small 61, Medium 121, Large 181, Extra Large 241). Cells are one world unit apart, so a chunk spans Size - 1 world units (240 for Extra Large).\n\n" +
            "Implications: larger chunks mean fewer chunks and fewer seams, but each one takes longer to generate (cost grows with the square of the size). " +
            "Biome noise is sampled per chunk width, so changing this also changes how big every biome's hills are (see Biome Frequency)." },

        // --- Noise
        { "octaves",
            "How many noise layers are stacked for every biome's height. Layer 1 gives the big shapes; each extra layer adds finer detail on top.\n\n" +
            "Implications: more octaves = more small-scale roughness and slower generation (every cell samples each octave for each blended biome). " +
            "Layers stop early once they become too faint to matter (amplitude below 0.001). Typical: 4-6.\n\nOnly affects biomes using the Classic landform." },
        { "lacunarity",
            "How much faster each noise layer changes than the previous one (frequency multiplier per octave). 2 = each layer's bumps are half the size of the one before.\n\n" +
            "Implications: higher values make the detail layers much finer and noisier; values near 1 make all layers similar in size, which looks blurry. Typical: 1.8-2.2.\n\nOnly affects biomes using the Classic landform." },

        // --- Height & texture
        { "terrainTextureBasedOnVoronoiPoints",
            "ON: each cell is textured by the biome it belongs to (recommended, matches biome borders).\n" +
            "OFF: texture is picked by height, using each biome's Min/Max Height band and the tracked Min/Max Height below." },
        { "minHeight",
            "Lowest terrain height seen so far. Updated automatically while generating and only used when textures are height-based (Texture Based On Voronoi Points OFF). It only ever grows outward and isn't reset between Play sessions." },
        { "maxHeight",
            "Highest terrain height seen so far. Updated automatically while generating and only used when textures are height-based (Texture Based On Voronoi Points OFF)." },

        // --- Texture variations
        { "enableTextureVariations",
            "Master switch for every texture anti-tiling option below. OFF = textures repeat identically across the whole world, which shows as an obvious grid pattern. Strongly recommended ON." },
        { "enableUVRotation",
            "Rotates each chunk's texture coordinates by a seed-based angle so neighboring chunks don't show the same tile orientation. No runtime cost." },
        { "enableUVNoise",
            "Adds a smooth noise offset to texture coordinates so the texture grid wobbles slightly instead of forming straight repeating rows." },
        { "uvNoiseStrength",
            "How far (in texture tiles) the UV noise can shift the texture. 0 = none. Too high looks smeared or swimming; 0.2-0.4 usually hides tiling well." },
        { "uvNoiseScale",
            "Size of the UV noise pattern. Lower = large, slow wobbles; higher = small, busy distortions." },
        { "enableTextureScaleVariation",
            "Gives each chunk a slightly different texture scale so repeated tiles don't line up between chunks." },
        { "textureScaleVariationRange",
            "How much texture scale may vary per chunk (0.3 = up to +/-30%). Large values make neighboring chunks' texture sizes visibly different." },
        { "enableShaderEnhancements",
            "Passes extra variation parameters to the terrain shader (rotation, scale, blend sharpness). Only has an effect if the terrain material's shader supports these properties." },
        { "shaderUVRotationStrength", "Shader-side texture rotation strength (0 = none, 1 = full). Requires a shader that reads it." },
        { "shaderUVScaleVariation", "Shader-side texture scale variation. Requires a shader that reads it." },
        { "shaderTextureBlendSharpness", "How hard the edge between two blended textures is in the shader. Low = soft, wide blends; high = crisp transitions." },

        // --- Voronoi
        { "NumVoronoiPoints",
            "How many biome seed points are scattered in each Voronoi grid cell (a square of Voronoi Scale x Voronoi Scale world units). Every point becomes one biome region.\n\n" +
            "Implications: typical region width is about Voronoi Scale / sqrt(points). More points = smaller, more numerous biome patches (before clustering merges neighbors of the same type). " +
            "Also caps how wide biome transitions can get. Changing this reshuffles the whole biome layout." },
        { "VoronoiSeed",
            "Seed for the entire world: biome layout, climate, oceans, lakes, ponds and rivers all derive from it. Same seed + same settings = same world. Change it to get a different world." },
        { "VoronoiScale",
            "Size (world units) of one Voronoi grid cell. This is the base unit of the world's large-scale layout: climate, border warp, cluster radius, continents and islands are all set as multipliers of it.\n\n" +
            "Implications: doubling it doubles the size of biomes, climate zones, continents and oceans together, keeping their proportions." },
        { "useWeightedBiome",
            "ON: each biome's Weight makes it more or less likely to be picked for a seed point (Weight 2 = twice as likely as Weight 1). OFF: all biomes are equally likely (climate still applies)." },

        // --- Natural placement
        { "biomeClusterStrength",
            "How strongly a new seed point copies the biome of nearby points. 0 = every point rolls its biome independently (patchy confetti); 1 = large contiguous territories of one biome." },
        { "biomeClusterRadiusMultiplier",
            "How far (Voronoi Scale x this) a point looks for neighbors when clustering. Larger = territories influence each other from further away, producing bigger regions." },
        { "biomeRepeatPenalty",
            "Discourages the same biome from appearing again just outside its own territory, so the world alternates biomes instead of repeating one. 0 = off." },
        { "voronoiWarpStrength",
            "How far (world units) biome borders are pushed around by noise. 0 = straight polygon edges; higher = wavy, organic borders. Very high values can split regions into odd shapes." },
        { "voronoiWarpScaleMultiplier",
            "Size of the border warp pattern (Voronoi Scale x this). Small = tight, frequent wiggles; large = broad, gentle curves." },
        { "biomeBlendRange",
            "Width of the transition between biomes, as a fraction of Voronoi Scale (0.2 x 300 = a 60-unit band). 0 = hard cut (can leave cliffs at borders).\n\n" +
            "Implications: keep the band narrower than a biome region (about Voronoi Scale / sqrt(points)); wider than that, every point becomes a mix of several biomes and they all look alike. " +
            "Boundary Max Walkable Slope widens only the borders that need it. Landform relief uses its own, narrower fade (Relief Transition Width)." },
        { "useBiomeBlendedTexturing",
            "Also blends the two biome textures across the transition instead of switching abruptly at the border." },
        { "biomeBoundaryMaxSlopeDegrees",
            "Steepest slope (degrees) allowed where two biomes meet. If two neighbors differ a lot in height (mountains next to plains), the transition is widened until it is no steeper than this, so borders stay walkable. 0 = never widen. The widening is capped so it never exceeds a biome region's own size." },

        // --- Climate
        { "useNaturalClimatePlacement",
            "ON: each world position gets a temperature and moisture, and biomes are placed where their Ideal Temperature/Moisture match (deserts where hot and dry, tundra where cold). OFF: only Weight and clustering decide biomes.\n" +
            "Moisture still drives hydraulic erosion strength either way." },
        { "climateScaleMultiplier",
            "Size of climate zones (Voronoi Scale x this). Larger = broad climate belts spanning many biome regions; smaller = climate changes quickly, so biomes mix more.\n\n" +
            "Implications: also sets how far temperature drifts with latitude (coldest about 4x this away from world Y = 0) and how far wet and dry areas stretch, " +
            "which changes hydraulic erosion strength across the world. Ocean biomes follow the same climate." },

        // --- Water (summary tips; the fields also carry their own [Tooltip])
        { "enableWater", "Master switch for oceans, lakes, ponds and rivers. OFF = terrain is generated with no water shaping or water meshes at all (and no water cost)." },
        { "waterLevel", "Sea level (world Y) for oceans only. Lakes, ponds and rivers each find their own water level from the land around them. Land below this height is not automatically flooded; only the continent field decides where oceans are." },
        { "continentScaleMultiplier", "Size of continents and oceans (Voronoi Scale x this). Larger = bigger landmasses and bigger oceans, further apart. Smaller = more, smaller seas." },
        { "oceanThreshold", "How much of the world is ocean. Lower = rarer oceans (-0.2 is about 15% of the world, 0 about 50%). Changing it moves every coastline." },
        { "spawnLandRadius", "Radius (world units) around the world origin that is kept on land so players never spawn in the sea. 0 = no guarantee." },
        { "lakeSpacing", "Grid size (world units) for lake placement, at most one lake per cell. Doubling it means about a quarter as many lakes. Must be comfortably bigger than 2 x Max Radius." },
        { "pondSpacing", "Grid size (world units) for pond placement, at most one pond per cell. Must be comfortably bigger than 2 x Max Radius." },
        { "riverSpacing", "Grid size (world units) for river springs, at most one spring per cell. Smaller = more rivers (and more tracing work the first time an area is visited)." },
        { "riverMaxLength", "Longest a river can be traced (world units). Also how far each chunk searches for rivers that might pass through it, so very large values cost more on first visit. A river is at its full width after half of this." },
        { "riverSourceWidth", "River width at its source (world units); the spring itself is a narrower brook. At high Level Of Detail rivers are made wide enough for the terrain's mesh to show them without gaps: about 1.6 of its squares." },

        // --- Volcanoes
        { "enableVolcanoes",
            "Master switch for volcanoes and calderas. OFF = none anywhere, and terrain is exactly as it would be without them.\n\n" +
            "Implications: turning it on or off, or changing any volcano setting, reshapes the land wherever a volcano stands (up to about 2 km around it). " +
            "Rivers and lakes near a volcano are traced against it, so they move too. Works with or without a Volcanic biome (see the note below the settings)." },
        { "volcanoSpacing",
            "Size (world units) of the grid volcanoes are placed on - at most one per cell, and each volcano stays inside its own cell.\n\n" +
            "Implications: doubling it means a quarter as many volcanoes. It must be comfortably larger than 2 x Max Radius x 2.2 (the volcano plus its lava plain), " +
            "otherwise every volcano is squeezed into the middle of its cell and they look evenly spaced." },
        { "volcanoChance",
            "Chance a grid cell gets a volcano. 0 = none. With Spacing 5000, 0.35 is about one volcano every 8 km; 1 = one in every cell (a volcanic region).\n\n" +
            "Implications: which cells get one is fixed by the seed, so raising the chance keeps existing volcanoes and adds new ones." },
        { "volcanoMinRadius",
            "Smallest volcano radius (world units): the distance from the center to the foot of the cone. The lava plain around it reaches about 1.9x this.\n\n" +
            "Implications: with a small radius and a large height you get steep spikes; keep Height below about half the Radius for natural cones." },
        { "volcanoMaxRadius",
            "Largest volcano radius (world units). Each volcano gets a random size between Min and Max Radius.\n\n" +
            "Implications: larger volcanoes dominate more of the map and bury more of the land under them (hills and valleys within the cone are mostly smoothed away)." },
        { "volcanoMinHeight",
            "Lowest summit or caldera-rim height above the land the volcano stands on (world units)." },
        { "volcanoMaxHeight",
            "Highest summit or caldera-rim height above the surrounding land (world units). Each volcano picks a random height between Min and Max.\n\n" +
            "Implications: tall volcanoes can reach the snow of height-based texturing and make big waterfalls on rivers running off them." },
        { "calderaChance",
            "Chance a volcano is a caldera instead of a cone.\n" +
            "Cone: a concave peak with a small summit crater.\n" +
            "Caldera: a broad massif whose top has collapsed into a wide, flat-floored depression (roughly half the volcano's width) with steep, stepped walls " +
            "you have to find a way down, a rim that rises and dips, and sometimes a young cone on the floor. Lakes can form inside." },

        // --- Oceans & coasts
        { "enableOceans", "Generate oceans from a very large-scale continent field. OFF = no seas at all (lakes, ponds and rivers still work, and rivers end in lakes instead). Ocean biomes and coast settings are ignored." },
        { "beachWidth", "How far (world units) beaches rise from the waterline before the normal land takes over. Wider = broad sandy flats; narrow = the land meets the sea quickly. Cliff coasts ignore this." },
        { "beachHeight", "How high (above sea level) the beach rises across its width. Higher = a steeper beach. The land behind it (up to about 500 units inland) always stays above sea level, too." },
        { "coastBlendWidth", "Distance (world units) over which the beach blends into the normal inland terrain. Too small = hills that end abruptly at the beach; larger = a flatter coastal plain. Cliff tops stay flat a bit longer (up to 2.5x this)." },
        { "continentalShelfWidth", "Distance (world units) from the shore over which the seafloor slopes down to Ocean Depth. Wide = long shallow water you can wade into; narrow = deep water close to shore. Cliff coasts get a much narrower shelf automatically." },
        { "oceanDepth", "Depth of the open seafloor below sea level. Ocean biomes add their own relief (ravines, reefs) on top of this." },
        { "inlandRise", "How much the land gradually rises going inland from the coast (world units), on top of the biome heights. Helps rivers drain naturally toward the sea. 0 = none." },
        { "inlandRiseDistance", "Distance (world units) over which that inland rise builds up." },
        { "islandFrequency", "How often islands rise out of open ocean. 0 = none. Islands only appear away from the mainland shore." },
        { "islandScaleMultiplier", "Island size (Voronoi Scale x this). Larger = bigger, fewer islands." },
        { "islandPeakHeight", "Height of islands above the sea (plus some of the land biome's relief)." },
        { "coastCliffFrequency",
            "How much of the coastline is cliffs or rocky shore. 0 = all beaches (the coast looks exactly as before cliffs existed); 0.35 = about a third; 1 = almost all cliffs.\n\n" +
            "Coasts change character gradually along their length (every few hundred units), passing through rocky shores between beaches and cliffs, so both kinds always exist unless this is 0 or 1." },
        { "coastCliffHeight",
            "Height (world units) of the tallest sea cliffs. Height varies along the coast (lower stretches, notches and headlands).\n\n" +
            "Implications: anything above about 2x the player's jump height is a real barrier - players have to walk along the coast to a beach or a notch to reach the sea." },
        { "coastCliffTerraces",
            "How often cliffs are split into steps: up to three faces with walkable ledges between them, instead of one sheer face. 0 = always a single face; 1 = mostly stepped." },
        { "seaStackChance",
            "Chance a stretch of cliff coast gets sea stacks: tall rock towers (in groups of 1-3) standing 12-90 units offshore, with eroded, uneven tops and rocky bases. " +
            "Only near cliffs and rocky shores, never off beaches. 0 = none." },
        { "seaStackSpacing", "Grid size (world units) sea stack groups are placed on - at most one group per cell along cliff coasts. Larger = rarer stacks." },
        { "seaStackMaxHeight", "Tallest a sea stack rises above the water (world units). Each stack gets a random height up to this." },

        // --- Lakes, ponds & shores
        { "enableLakes", "Generate lakes: inland water in a natural basin, each with its own flat water level and a closed shoreline. Every lake looks for the best hollow in its grid cell and its shore runs where the ground rises, so little has to be dug. Rivers that come near flow into it. OFF = none." },
        { "lakeChance", "Base chance a grid cell gets a lake. It is then scaled by the site's biome Lake Likelihood and by how much the site is a natural hollow, so real counts are lower." },
        { "lakeMinRadius", "Smallest lake radius (world units). In a small hollow a lake can turn out smaller, down to about half." },
        { "lakeMaxRadius", "Largest lake radius (world units). Keep 2 x this well below Lake Spacing." },
        { "lakeMaxDepth", "Water depth at the center of the largest lakes; smaller lakes are proportionally shallower. Deeper = more of the basin is carved into the ground." },
        { "lakeMaxSiteSlope", "Steepest ground (rise per unit) a lake may be placed on. Lower = lakes only in flat lowlands; higher = also on gentle hillsides. Places where a lake would have to be dug deep into the land are never used." },
        { "lakeOutletChance", "Chance a lake overflows into an outlet river at the lowest point of its rim. Otherwise it is a closed lake." },
        { "enablePonds", "Generate ponds: small, shallow water bodies in minor hollows, never in the way of a river. OFF = none." },
        { "pondChance", "Base chance a grid cell gets a pond, then scaled by the biome's Pond Likelihood and the site's shape." },
        { "pondMinRadius", "Smallest pond radius (world units). At high Level Of Detail ponds are made at least about 1.6 squares of the terrain's mesh in radius (but never more than Max Radius), or only shreds of them would show." },
        { "pondMaxRadius", "Largest pond radius (world units)." },
        { "pondDepth", "Typical water depth at a pond's center." },
        { "pondMaxSiteSlope", "Steepest ground (rise per unit) a pond may be placed on. Places where it would have to be dug deep into the land are never used." },
        { "shoreRimWidth", "Width (world units) of the ring around every lake and pond where the ground is kept above the water, so water can never spill out. Wider = smoother, broader banks." },
        { "shoreFreeboard", "How high the rim stays above the water. Higher = more obvious banks; very low values can let water show through at coarse Level Of Detail." },

        // --- Rivers & waterfalls
        { "enableRivers", "Generate rivers: traced from springs (and lake outlets) downhill to the sea or a lake, carving a channel and valley. OFF = none (also no waterfalls)." },
        { "riverChance", "Base chance a grid cell has a spring, then scaled by the biome's River Spring Likelihood and by how high the spring is. Many springs are discarded because their river would be too short." },
        { "riverMinSpringElevation", "Springs only appear at least this high above sea level, so rivers start in the uplands rather than on the coast." },
        { "riverMinLength", "Rivers shorter than this are discarded. Higher = fewer but longer rivers." },
        { "riverMouthWidth", "How wide a big river gets (world units). Width grows from Source Width to this over half of River Max Length: a shorter river stays narrower, unless others flow into it. On steep ground it is only half as wide; right at the sea it widens further, into an estuary." },
        { "riverWidthVariation", "How much the width wobbles along the river: 0 = a smooth taper; 0.35 = up to 1.35 times as wide in one place, and 1.35 times as narrow in another." },
        { "riverMeander", "How strongly rivers wind away from the straight downhill line. 0 = direct paths; 1 = strongly meandering. On steep ground they always run straight down." },
        { "riverMeanderWavelength", "Typical length (world units) of one meander bend. Larger = long, lazy bends." },
        { "riverDepth", "Water depth at the mouth (shallower toward the source, and where the river is only a few squares of the terrain's mesh wide). Deeper rivers can't be waded." },
        { "riverValleySlope", "Steepness (degrees) of the valley walls a river carves where it has to cut through higher ground. Higher = narrow gorges; lower = wide gentle valleys. Beside steep mountainsides and waterfalls the walls are steeper by themselves." },
        { "riverMaxValleyWidth", "Furthest (world units) from the river's center its valley may reach." },
        { "riverBankFreeboard", "How far the banks stay above the river's water." },
        { "enableWaterfalls",
            "Where a river's water drops at least as steeply as Min Slope, shape the drop into real waterfalls: a steep fall, then a calmer pool, repeated as tiers for tall drops, " +
            "and a wider, deeper plunge pool at the foot. The water follows the land - pools are only cut a little way into the slope - so a mountain keeps its shape. " +
            "Happens naturally at cliffs, plateau and Highlands edges, mountain flanks, glacial valley walls and sea cliffs.\n\n" +
            "OFF = steep rapids instead. Steep water of the custom water system turns white by itself; with a material in the Waterfall slot, the steepest sheets get that one." },
        { "waterfallMinDrop", "Smallest total drop (world units) that becomes a waterfall. Lower = more, smaller falls; higher = only big ones." },
        { "waterfallTierHeight", "How high the ledges are, on average, over which water runs down a long steep slope. They are uneven, and there are none where it is too steep for pools; off the edge of a cliff the water falls in one drop. Smaller = more, lower ledges." },
        { "waterfallMinSlope", "How steep (degrees) a river's water must drop for the stretch to become a waterfall. Lower = more falls: steep hillsides become cascades of falls. Higher (40-60) = falls only at steep cliffs; rivers run as rapids elsewhere." },

        // --- Water materials & gameplay
        { "enableSwimDetection", "Adds trigger volumes to water so anything with an OxygenManager knows when it is underwater. Doesn't change how water looks." },

        // --- Erosion
        { "enableErosion", "Master switch for thermal (slope collapse) and hydraulic (water droplet) erosion. Erosion is the most expensive part of generation; turning it off is the quickest speed-up." },
        { "erosionPadding", "Extra cells generated around each chunk so erosion near the edge has neighbors to work with, then thrown away. Too small = visible seams between chunks; larger = slower (the padded area grows with its square). Should exceed Droplet Lifetime. With water it is at least 36, whatever is set here: that far around a chunk its waves and foam look." },
        { "thermalIterations", "Number of slope-collapse passes. More = smoother, more settled slopes, at a cost per pass." },
        { "talusAngle", "Slope angle (degrees) above which material slides downhill. Lower = flatter, gentler terrain overall; higher = steep cliffs survive. Each biome's Erosion Resistance raises or lowers this locally." },
        { "thermalErosionRate", "Fraction of the excess slope moved per pass. Higher = faster smoothing per pass (fewer passes needed), but can look blocky." },
        { "hydraulicDropletDensity", "Water droplets simulated per cell. Higher = deeper valleys and gullies but slower generation. 0 = no hydraulic erosion." },
        { "dropletLifetime", "Maximum steps a droplet travels. Longer = longer carved channels; keep it below Erosion Padding or chunk seams can appear." },
        { "dropletInertia", "How much a droplet keeps going straight instead of following the slope. Higher = straighter, smoother channels; lower = twisty, wandering paths." },
        { "sedimentCapacityFactor", "How much sediment fast, steep droplets can carry. Higher = more carving on slopes and more deposition in flats." },
        { "minSedimentCapacity", "Minimum carrying capacity, even on flat ground. Keeps droplets eroding slightly on gentle terrain." },
        { "erodeSpeed", "How quickly droplets pick up material. Higher = sharper, deeper cuts." },
        { "depositSpeed", "How quickly droplets drop material when overloaded. Higher = sediment settles close to where it was picked up." },
        { "evaporateSpeed", "Fraction of water lost per step. Higher = droplets die sooner, so erosion stays local." },
        { "erosionGravity", "How strongly slopes accelerate droplets. Higher = faster droplets that carry more sediment on steep ground." },
        { "erosionRadius", "Radius (cells) over which each droplet erodes. Larger = wider, softer channels; smaller = narrow, sharp gullies." },

        // --- Other
        { "levelOfDetail",
            "Mesh simplification. 0 = one vertex per cell (full detail). Higher values skip cells: vertices are 2 x LOD cells apart (LOD 6 = every 12th cell).\n\n" +
            "Implications: higher LOD = far fewer triangles and faster meshes, but small features (narrow rivers, small ponds, sharp ridges) disappear. Heights are still generated at full resolution." },

        // --- Biomes & objects
        { "biomeDefinitions", "Biomes the world can use. Each entry points to a Biome asset (its height shape, climate, erosion and water settings) and lists what is in it: objects, grass, clearings. At least one is required." },
        { "shouldSpawnObjects", "Whether the objects of the biomes (trees, rocks and so on, prefabs and painted trees) are placed on generated chunks. Grass has its own switch: Grass, Trees & Wind > Grow Ground Cover." },
        { "clusterBaseFrequency", "No longer used: each object has its own Density Noise and Clustering settings (on its entry in a biome's object list)." },
        { "clusterAmplitude", "No longer used: each object has its own Density Noise and Clustering settings (on its entry in a biome's object list)." },
    };

    /// <summary>Hover text for a property: the detailed text above, else its own [Tooltip].</summary>
    private static string TipFor(SerializedProperty property)
    {
        return FieldTips.TryGetValue(property.name, out string tip) ? tip : property.tooltip;
    }

    /// <summary>
    /// Draws a property with a custom label and its tooltip. Plain PropertyField(prop, new GUIContent(label))
    /// drops the field's tooltip, which is why labels here previously showed nothing on hover.
    /// </summary>
    private static void Field(SerializedProperty property, string label, bool includeChildren = false)
    {
        if (property == null)
            return;
        EditorGUILayout.PropertyField(property, new GUIContent(label, TipFor(property)), includeChildren);
    }
}
#endif
