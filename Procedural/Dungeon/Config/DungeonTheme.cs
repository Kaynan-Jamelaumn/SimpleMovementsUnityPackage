using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// How a dungeon looks. Everything is optional: with an empty theme the builder generates meshes with flat-colour
    /// materials and primitive props. Give it materials to texture the generated meshes; give it a tile kit (floor, wall,
    /// ceiling prefabs) to build constructed areas from your own modular pieces, or architecture pieces (plinths, pilasters,
    /// cornices, frames) that dress the generated walls; give it portal / door prefabs to replace the primitive stand-ins.
    /// </summary>
    [CreateAssetMenu(menuName = "SimpleMovements/Dungeon/Dungeon Theme", fileName = "DungeonTheme")]
    public class DungeonTheme : ScriptableObject
    {
        // Edited: generations kept for its profiles (Build > Keep Generated) are not reused.
        private void OnValidate() => DungeonProfile.MarkEdited();

        [Header("Materials (empty = generated flat colours)")]
        [Tooltip("Material of generated floors in built areas (rooms, corridors). Tiling uses Texture Scale. Empty = Built Floor Color.")]
        public Material builtFloor;
        [Tooltip("Material of generated walls in built areas. Empty = Built Wall Color.")]
        public Material builtWall;
        [Tooltip("Material of generated ceilings in built areas. Empty = Built Ceiling Color.")]
        public Material builtCeiling;
        [Tooltip("Material of cave floors. Empty = Cave Floor Color.")]
        public Material caveFloor;
        [Tooltip("Material of cave walls. Empty = Cave Wall Color.")]
        public Material caveWall;
        [Tooltip("Material of cave ceilings. Empty = Cave Ceiling Color.")]
        public Material caveCeiling;
        [Tooltip("Material of stairs and stair wells. Empty = Stairs Color.")]
        public Material stairs;
        [Tooltip("Material of door frames and other trim. Empty = Trim Color.")]
        public Material trim;
        [Tooltip("Material of the water on flooded floors. Empty = Liquid Color.")]
        public Material liquid;
        [Tooltip("Material of the dark bottom of chasms and the void (islands and astral floors). Empty = Void Color.")]
        public Material voidMaterial;
        [Tooltip("Meters per texture repeat on generated meshes (world-aligned UVs, so textures line up across chunks).")]
        [Min(0.1f)] public float textureScale = 3f;

        [Header("Fallback colours (used where a material above is empty)")]
        [Tooltip("Colour of built floors without a material.")]
        public Color builtFloorColor = new Color(0.36f, 0.34f, 0.31f);
        [Tooltip("Colour of built walls without a material.")]
        public Color builtWallColor = new Color(0.52f, 0.49f, 0.44f);
        [Tooltip("Colour of built ceilings without a material.")]
        public Color builtCeilingColor = new Color(0.28f, 0.27f, 0.25f);
        [Tooltip("Colour of cave floors without a material.")]
        public Color caveFloorColor = new Color(0.30f, 0.26f, 0.22f);
        [Tooltip("Colour of cave walls without a material.")]
        public Color caveWallColor = new Color(0.38f, 0.33f, 0.28f);
        [Tooltip("Colour of cave ceilings without a material.")]
        public Color caveCeilingColor = new Color(0.24f, 0.21f, 0.18f);
        [Tooltip("Colour of stairs without a material.")]
        public Color stairsColor = new Color(0.45f, 0.42f, 0.38f);
        [Tooltip("Colour of trim (door frames) without a material.")]
        public Color trimColor = new Color(0.25f, 0.18f, 0.12f);
        [Tooltip("Colour of the water on flooded floors without a material.")]
        public Color liquidColor = new Color(0.1f, 0.24f, 0.28f);
        [Tooltip("Colour of a chasm's bottom without a material: near black, so the drop looks bottomless.")]
        public Color voidColor = new Color(0.01f, 0.01f, 0.025f);

        [Header("Tile kit (optional; replaces generated geometry in built areas)")]
        [Tooltip("REQUIRED for the tile kit (with Wall Segment). Floor tile one module square, pivot at its centre, top surface at y = 0. It needs its own collider (the NavMesh is baked from colliders).")]
        public GameObject floorTile;
        [Tooltip("REQUIRED for the tile kit (with Floor Tile). Wall segment one module wide, pivot at the bottom centre of its face, facing +z (into the room). Needs a collider.")]
        public GameObject wallSegment;
        [Tooltip("Optional. Ceiling tile one module square, pivot at its centre, bottom surface at y = 0. Empty = generated ceilings.")]
        public GameObject ceilingTile;
        [Tooltip("Optional. Door frame placed at door cells, pivot at the bottom centre, opening along z. Works with generated walls too. With a Dungeon Fit on it, it is fitted to the profile's door height. Empty = generated frames.")]
        public GameObject doorFrame;
        [Tooltip("Optional. Frame of a doorway two cells wide, pivot at the bottom centre between them, opening along z. Empty = generated frames there.")]
        public GameObject doubleDoorFrame;
        [Tooltip("Optional. Pillar for pillar cells (pillared halls, templates), pivot at the bottom centre. Works with generated walls too (with a Dungeon Fit its shaft is stretched to the ceiling).")]
        public GameObject pillar;
        [Tooltip("Size of one tile-kit module (meters) - the width of Wall Segment, and of the architecture pieces below. Pieces are scaled to the profile's Cell Size (set Cell Size equal to it to avoid scaling).")]
        [Min(0.1f)] public float moduleSize = 2f;
        [Tooltip("Height of the Wall Segment prefab (meters): used to stretch walls to the ceiling.")]
        [Min(0.1f)] public float wallPrefabHeight = 4f;
        [Tooltip("Stretch wall segments vertically to the room's ceiling height. Off = walls keep their own height.")]
        public bool scaleWallsToCeiling = true;

        [Header("Architecture (optional; dresses the generated walls of rooms and corridors)")]
        [Tooltip("Optional. Foot of the walls (plinth), one module wide; pivot at the bottom centre on the wall's face, facing +z. These pieces are only seen, never collided with, and are merged into one mesh per chunk: their models need Read/Write in the import settings.")]
        public GameObject wallBase;
        [Tooltip("Optional. Top of the walls (cornice), one module wide; pivot at its top centre on the wall's face (it hangs down from the ceiling), facing +z.")]
        public GameObject wallTop;
        [Tooltip("Optional. A string course, a rail or a frieze that runs along the walls above the doorways, one module wide; pivot at the bottom centre on the wall's face, facing +z. Only where there is a meter of wall left above it.")]
        public GameObject wallBand;
        [Tooltip("Height of the Wall Band above the floor (meters). The doorways end 0.4 m above the profile's Door Height: a little higher and it passes over them.")]
        [Min(0.5f)] public float bandHeight = 3.5f;
        [Tooltip("Optional. Half column on the walls between the bays of a room and along corridors; pivot at the bottom centre on the wall's face, facing +z. Fitted from the floor to the ceiling, or to the spring of an arch (put a Dungeon Fit on it to say which part is stretched). Furniture is placed between them.")]
        public GameObject pilaster;
        [Tooltip("Optional. Covers corners that stick out into a room; pivot at the bottom on the corner's edge, the wall at its back lying towards -x and -z. Fitted from floor to ceiling.")]
        public GameObject wallCorner;
        [Tooltip("Arches across rooms and corridors where two pilasters face each other (their underside in the Trim material, the wall above them in the Built Wall material).")]
        public bool arches;
        [Tooltip("Thickness of the arches (meters).")]
        [Range(0.1f, 1f)] public float archWidth = 0.36f;
        [Tooltip("Optional. A beam under level ceilings from one pilaster to the one across, where there is no arch: made one meter long along x (it is stretched to its span), its pivot in the middle of its upper side.")]
        public GameObject ceilingBeam;
        [Tooltip("Wished width of a room's bays (meters): the distance between pilasters. Every wall gets an odd number of bays, so its middle stays free.")]
        [Min(1f)] public float bayLength = 4.2f;
        [Tooltip("Distance between the pilasters (and arches) of corridors (meters).")]
        [Min(1.5f)] public float corridorBayLength = 6f;
        [Tooltip("Things on the walls: blind windows, reliefs and grilles for the upper part of tall walls (every room picks one kind, and it goes in the middle of each bay where the wall is high enough), something above the doors, cracks here and there.")]
        public List<WallFeature> wallFeatures = new List<WallFeature>();

        /// <summary>Something for the walls: for the upper part of tall ones, for the place above a door, for anywhere.</summary>
        [Serializable]
        public class WallFeature
        {
            [Tooltip("Pivot at the bottom centre on the wall's face, facing +z. Merged into the walls' mesh (no scripts, no lights; Read/Write on).")]
            public GameObject prefab;
            [Tooltip("Where it goes: in the middle of each bay of a room's walls (Bays), on the wall above doorways (Over Doors), high up in the end walls of vaulted rooms (Gables: its pivot is its middle there), or by chance on any piece of wall (Anywhere: for flat things like cracks and moss).")]
            public WallSpot spot = WallSpot.Bays;
            [Tooltip("How often a room picks this one, compared with the others that suit it.")]
            [Min(0f)] public float weight = 1f;
            [Tooltip("Chance that a room which picked it has it at all (Anywhere: the chance for every cell of wall, so 0.05 is a lot).")]
            [Range(0f, 1f)] public float chance = 0.7f;
            [Tooltip("Height of its pivot above the floor (meters). Above 3.2 it stays clear of furniture and banners.")]
            [Min(0f)] public float bottom = 3.3f;
            [Tooltip("Anywhere: its pivot is somewhere between Bottom and this height (meters). 0 = always at Bottom.")]
            [Min(0f)] public float highest;
            [Tooltip("Only on walls at least this high (meters).")]
            [Min(0f)] public float minWallHeight = 6f;
            [Tooltip("Only in rooms with one of these roles (empty = any room, unless Area Tag is set).")]
            public List<AreaRole> roles = new List<AreaRole>();
            [Tooltip("Only in rooms with this tag (\"Chapel\", \"Study\", \"Dining\"...). Roles or tag: one of them is enough.")]
            public string areaTag = "";
            [Tooltip("Along corridors too.")]
            public bool corridors;
        }

        [Header("Special objects (empty = primitive stand-ins)")]
        [Tooltip("Optional. The portal the player arrives through (placed against the entrance room's back wall). It gets a DungeonPortal (leave) and a trigger if it has none.")]
        public GameObject entrancePortal;
        [Tooltip("Optional. The exit portal on the last floor (completes the dungeon). It gets a DungeonPortal and a trigger if it has none.")]
        public GameObject exitPortal;
        [Tooltip("Optional. A door for ordinary doorways: pivot at the bottom centre, spanning along X. Its children named \"Leaf...\" (pivot at the hinge) swing open; without such children the whole object does. Gets a Dungeon Door (opened with the Interact input, by mobs that come through, and closed again) unless it has an interactable script of its own. The profile's Build > Door Chance says how many doorways have one.")]
        public GameObject door;
        [Tooltip("Optional. The same for doorways two cells wide (pivot at the bottom centre between them, two leaves). Empty = those stay open archways.")]
        public GameObject doubleDoor;
        [Tooltip("Optional. The wall piece hiding a secret passage (it opens when the player comes close); pivot at the bottom centre, spanning along X. Empty = a block of wall in the Built Wall material, which hides it best.")]
        public GameObject secretDoor;
        [Tooltip("Optional. Gate closing the ways into event rooms (boss, arena, guardian, ambush) while they're fought. Pivot at the bottom centre, spanning along X. Gets a DungeonGate. Empty = iron bars.")]
        public GameObject gate;
        [Tooltip("Optional. Locked vault door (opens with the vault's key). Pivot at the bottom centre, spanning along X. Gets a DungeonLockedDoor. Empty = a studded door.")]
        public GameObject lockedDoor;
        [Tooltip("Optional. One-way shortcut door (opens from its forward side only). Gets a DungeonShortcutDoor. Empty = a wooden door.")]
        public GameObject shortcutDoor;
        [Tooltip("Optional. Vault key pickup. Gets a DungeonKey. Empty = a golden key.")]
        public GameObject key;
        [Tooltip("Optional. Puzzle pressure plate (put a Light in it: it shows the order). Gets a DungeonPressurePlate. Empty = a rune plate.")]
        public GameObject pressurePlate;
        [Tooltip("Optional. Teleport pad (astral portals; pivot at its base). Gets a DungeonTeleporter. Empty = a glowing rune circle.")]
        public GameObject teleporter;
        [Tooltip("Optional. The magic painting of galleries that carries players elsewhere (pivot on the floor, its back at the wall, facing +z). Gets a DungeonTeleporter. Empty = a framed glow.")]
        public GameObject magicPainting;
        [Tooltip("Optional. Moving platform (pivot at the centre of its top, about one cell across, with a collider). Gets a DungeonMovingPlatform. Empty = a stone slab.")]
        public GameObject movingPlatform;
        [Tooltip("Optional. Lever / valve on a wall (pivot at its back, facing +z). Gets a DungeonLever. Empty = an iron lever.")]
        public GameObject lever;
        [Tooltip("Optional. The same lever on a post of its own, for places without a wall (pivot at the lever's height, 1.1 m above the floor). Empty = the lever with a plain post.")]
        public GameObject standingLever;
        [Tooltip("Optional. Monster nest (with a collider). Gets a DungeonNest. Empty = an egg-covered mound.")]
        public GameObject nest;
        [Tooltip("Optional. Tripwire across a corridor, one cell wide along X (a child named \"Wire\" disappears when it is cut or triggered). Gets a DungeonTripwire. Empty = two posts and a wire.")]
        public GameObject tripwire;
        [Tooltip("Optional. The launcher a tripwire sets off, on a wall (pivot on the floor, its back at the wall, facing +z, muzzle at 1.2 m). Gets a DungeonDartTrap. Empty = a plate with holes.")]
        public GameObject arrowLauncher;
        [Tooltip("Optional. The wall that rises out of the floor to shut a passage of a labyrinth, and sinks again (like Gate; with a Dungeon Fit it is made as high as the passage). Gets a DungeonShiftingWall. Empty = a stone slab.")]
        public GameObject shiftingWall;
        [Tooltip("Optional. What players climb in a climb shaft: a giant root, vines, a ladder (pivot at its foot; with a Dungeon Fit it is made as high as the shaft). Empty = a root with vines.")]
        public GameObject climb;

        [Header("Lights")]
        [Tooltip("Colour of torch and brazier lights.")]
        public Color torchColor = new Color(1f, 0.62f, 0.3f);
        [Tooltip("Intensity of torch lights.")]
        [Min(0f)] public float torchIntensity = 2.2f;
        [Tooltip("Range of torch lights (meters). Many long-range lights cost performance.")]
        [Min(0f)] public float torchRange = 9f;
        [Tooltip("Colour of cave crystals' glow.")]
        public Color crystalColor = new Color(0.35f, 0.75f, 1f);
        [Tooltip("Colour of the entrance portal's glow.")]
        public Color portalColor = new Color(0.45f, 0.35f, 1f);
        [Tooltip("Colour of the exit portal's glow.")]
        public Color exitPortalColor = new Color(0.3f, 1f, 0.55f);

        [Header("Atmosphere (applied while the player is in the dungeon)")]
        [Tooltip("Replace the scene's ambient light and fog (and switch off directional lights - the sun) while inside; restored on leaving.")]
        public bool applyAtmosphere = true;
        [Tooltip("Ambient light inside (dark keeps torches meaningful).")]
        public Color ambientLight = new Color(0.12f, 0.11f, 0.13f);
        [Tooltip("Use fog inside.")]
        public bool fog = true;
        [Tooltip("Fog colour inside.")]
        public Color fogColor = new Color(0.05f, 0.045f, 0.06f);
        [Tooltip("Fog density (exponential squared). 0.02-0.05 hides far corridors.")]
        [Min(0f)] public float fogDensity = 0.035f;

        public bool HasTileKit => floorTile != null && wallSegment != null;
    }
}
