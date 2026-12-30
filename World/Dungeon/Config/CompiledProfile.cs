using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>A room template as plain data (see <see cref="RoomTemplate.TryGetPlan"/>).</summary>
    public sealed class TemplateInfo
    {
        public int Index;
        public string Name;
        public bool IsPrefab;
        public int Width, Height;
        public bool[] Floor, Pillar;
        /// <summary>(x, y, side) in template cells.</summary>
        public List<Vector3Int> Sockets;
        public bool Legacy;
        public AreaRole Role;
        public string Tag;
        public float Weight;
        public ZoneMask Styles;
        public float CeilingHeight;
        public bool AllowPopulation;
        /// <summary>The template's own building pieces (null = none).</summary>
        public RoomPiecesInfo Pieces;
        /// <summary>Main thread only.</summary>
        public RoomTemplate Source;

        public int FloorCells
        {
            get
            {
                int n = 0;
                foreach (bool f in Floor)
                    if (f)
                        n++;
                return n;
            }
        }
    }

    public sealed class RoleRuleInfo
    {
        public string Name;
        public AreaRole Role;
        public string Tag;
        public bool Required;
        public IntRange PerFloor;
        public int MaxTotal;
        public int MinFloor, MaxFloor;
        public bool LastFloorOnly;
        public FloatRange Progress;
        public RolePlacement Placement;
        public SizePreference Size;
        public int MinCells;
        public ZoneMask Styles;
        public float Chance;
        public float Weight;
        public int[] Templates;
        public bool SecretEntrance;
        /// <summary>Ceiling of the room (meters, before Height Scale); 0 = the normal height.</summary>
        public float CeilingHeight;
        public bool Vaulted;
        /// <summary>A neighbouring dead end becomes a hidden room behind a secret door with a lever in this room.</summary>
        public bool HiddenRoom;
        /// <summary>Building pieces of the rooms of this role (null = none).</summary>
        public RoomPiecesInfo Pieces;
    }

    public sealed class EncounterInfo
    {
        public int Index;
        public string Name;
        public bool HasPrefab;
        public DungeonPrimitive Placeholder;
        public bool Boss;
        public float Weight;
        public int Cost;
        public IntRange PackSize;
        public float PackRadius;
        public int MinFloor, MaxFloor;
        public FloatRange Progress;
        public ZoneMask Styles;
        public AreaRole[] Roles;
        public float Clearance;
        public int Tier;
        /// <summary>Main thread only.</summary>
        public GameObject Prefab;
    }

    public sealed class LootInfo
    {
        public int Index;
        public string Name;
        public bool HasPrefab;
        public DungeonPrimitive Placeholder;
        public float Weight;
        public int Tier;
        public FloatRange Progress;
        public ZoneMask Styles;
        public PropPlacement Placement;
        public int MinFloor, MaxFloor;
        public GameObject Prefab;
        /// <summary>What the placed chest / breakable drops (null = the Item Drop Manager's default).</summary>
        public ItemDropTable DropTable;
        /// <summary>Only in these roles (empty = any).</summary>
        public AreaRole[] Roles = new AreaRole[0];
        /// <summary>A prefab gets the placeholder's mechanics when it has none.</summary>
        public bool AddMechanics = true;
        /// <summary>The room it takes (its prefab measured, or the stand-in's size).</summary>
        public PropBox Box;
    }

    public sealed class PropInfo
    {
        public int Index;
        /// <summary>Which entry of the profile's prop table it is (-1 = it came by itself: a built-in or theme prop).</summary>
        public int Entry = -1;
        public string Name;
        public PlacementKind Kind;
        public bool HasPrefab;
        public DungeonPrimitive Placeholder;
        public PropPlacement Placement;
        /// <summary>How several are arranged in a built room (Auto = by the placeholder).</summary>
        public PropPattern Pattern;
        public AreaRole[] Roles;
        /// <summary>The area tags it belongs in ("Study", or several: "Study, Quarters"); empty = any.</summary>
        public string AreaTag
        {
            get => areaTag;
            set
            {
                areaTag = value ?? "";
                tags = Words(areaTag);
            }
        }
        private string areaTag = "";
        private string[] tags = NoWords;
        private static readonly string[] NoWords = new string[0];

        private static string[] Words(string list)
        {
            if (string.IsNullOrWhiteSpace(list))
                return NoWords;
            string[] words = list.Split(',');
            for (int i = 0; i < words.Length; i++)
                words[i] = words[i].Trim();
            return words;
        }

        /// <summary>Is <paramref name="tag"/> one of the area tags it names ("-" stands for areas without one)?</summary>
        public bool HasTag(string tag) => System.Array.IndexOf(tags, string.IsNullOrEmpty(tag) ? "-" : tag) >= 0;

        /// <summary>With roles and tags: one of the two is enough (else both must fit).</summary>
        public bool RoleOrTag;

        /// <summary>Do an area's role and tag suit it?</summary>
        public bool Suits(AreaRole role, string tag)
        {
            bool roles = Roles.Length == 0 || System.Array.IndexOf(Roles, role) >= 0, named = tags.Length == 0 || HasTag(tag);
            return RoleOrTag && Roles.Length > 0 && tags.Length > 0 ? roles || named : roles && named;
        }

        /// <summary>Belongs to some rooms only (it names their role or tag).</summary>
        public bool Dedicated => Roles.Length > 0 || tags.Length > 0;

        /// <summary>One of the props that come with the kind of dungeon (see <see cref="DungeonThemeProps"/>) rather than from the table: put down last, with a limit of their own.</summary>
        public bool Dressing;
        /// <summary>What players can take from it (null = what lies on it).</summary>
        public PropTaking Taking;
        /// <summary>The kinds of dungeon it belongs in (those of another kind are not in a compiled profile).</summary>
        public DungeonTypeMask Types;
        /// <summary>
        /// The floors it belongs on by their layout, a bit for each <see cref="FloorStyle"/> (0 = all): what other kinds of dungeon
        /// lend to a floor that is laid out like theirs (see <see cref="DungeonThemeProps.AddTo"/>).
        /// </summary>
        public int Layouts;
        /// <summary>Does it belong on a floor with this layout?</summary>
        public bool SuitsLayout(FloorStyle layout) => Layouts == 0 || (Layouts & (1 << (int)layout)) != 0;
        /// <summary>What it goes round, or stands on: names of entries or of built-in props (see <see cref="PropEntry.around"/>).</summary>
        public string Around = "";
        /// <summary>The entries <see cref="Around"/> means; null when it names none.</summary>
        public HashSet<int> Targets;

        /// <summary>Finds the entries <see cref="Around"/> means.</summary>
        internal void FindTargets(List<PropInfo> all)
        {
            string[] names = Placement == PropPlacement.Around || Placement == PropPlacement.OnFurniture ? Words(Around) : NoWords;
            Targets = names.Length > 0 ? new HashSet<int>() : null;
            foreach (string name in names)
            {
                bool kind = System.Enum.TryParse(name.Replace(" ", ""), true, out DungeonPrimitive primitive) && !char.IsDigit(name[0]);
                foreach (PropInfo e in all)
                    if (e != this && (string.Equals(e.Name, name, System.StringComparison.OrdinalIgnoreCase) || (kind && e.Placeholder == primitive)))
                        Targets.Add(e.Index);
            }
        }

        /// <summary>How high its free top is above its pivot (meters, 0 = nothing stands on it).</summary>
        public float Top;
        public ZoneMask Styles;
        public MainPathFilter MainPath;
        public FloorModifierMask Modifiers;
        public float Chance;
        public IntRange PerArea;
        public float PerHundredCells;
        public float Spacing;
        public float AwayFromMobs;
        public FloatRange Progress;
        public int MinFloor, MaxFloor;
        public float HeightOffset;
        public FloatRange Scale;
        public Color LightColor;
        public float LightRange;
        public GameObject Prefab;
        /// <summary>The prefab and its other versions (empty = no prefab); see <see cref="PropEntry.variants"/>.</summary>
        public GameObject[] Variants = new GameObject[0];
        /// <summary>The room it takes at scale 1 (its prefabs measured, or the stand-in's size).</summary>
        public PropBox Box;
        /// <summary>There are books on it that people read and take along.</summary>
        public bool Books;
        /// <summary>How its prefab is fitted to its place (null = it keeps its size, or it is a built-in model: those are made for their place).</summary>
        public DungeonFit.FitMode? Fit;
        /// <summary>Is it as tall as the room is where it stands or hangs?</summary>
        public bool FollowsCeiling => HasPrefab
            ? Fit != null && Fit != DungeonFit.FitMode.Fill
            : PropModels.TryGet(Placeholder, out PropModels.Model model) && model.Sized && !model.Spans;
        /// <summary>Does it reach from one wall of its passage to the other (the timbers of a mine)?</summary>
        public bool Spans => HasPrefab ? Fit == DungeonFit.FitMode.Fill : PropModels.TryGet(Placeholder, out PropModels.Model model) && model.Spans;
        /// <summary>What a breakable / chest prop drops (null = the defaults).</summary>
        public ItemDropTable DropTable;
        /// <summary>A prefab gets the placeholder's mechanics when it has none.</summary>
        public bool AddMechanics = true;
        /// <summary>Trap overrides (null / off = the trap's own values).</summary>
        public TrapSettings Trap;
    }

    /// <summary>Which tile-kit pieces a theme has (plain data for the mesher).</summary>
    public sealed class TileKitInfo
    {
        public bool HasFloor, HasWall, HasCeiling, HasDoorFrame, HasPillar;
        public float ModuleSize = 2f;
        public float WallPrefabHeight = 4f;
        public bool ScaleWallsToCeiling = true;
    }

    /// <summary>
    /// A <see cref="DungeonProfile"/> turned into plain data on the main thread (settings cloned, templates parsed,
    /// tables flattened, prefab presence resolved), so generation can run on worker threads without touching any
    /// UnityEngine.Object - the same idea as the world's PlacementPlan. Fields marked "main thread only" hold asset
    /// references for the build step.
    /// </summary>
    public sealed class CompiledProfile
    {
        /// <summary>The kind of dungeon (see <see cref="DungeonProfile.kind"/>): which props furnish it and what they look like.</summary>
        public DungeonType Type;
        public float CellSize;
        /// <summary>The largest distance between two floors (most floors are closer: see <see cref="SpacingFor"/>).</summary>
        public float FloorSpacing;
        /// <summary>Stair length (cells) for <see cref="FloorSpacing"/>.</summary>
        public int StairLength;
        /// <summary>Distance between a floor of each style and the floor above it (index = (int)FloorStyle).</summary>
        public float[] StyleSpacing;
        public float MaxStairSlope = 33f;
        public bool OverrideLastFloorStyle;
        public FloorStyle LastFloorStyle;
        public Vector2Int FloorCount;
        public SizeClassSettings[] Sizes;
        public float FootprintVariation;
        public FloatRange Openness;
        public FloatRange Complexity;
        public StyleWeights Styles;
        public float NaturalWeightPerFloor;
        public float RepeatStylePenalty;
        public float DifficultyPerFloor;

        public RoomSettings Rooms;
        public BspSettings Bsp;
        public CaveSettings Caves;
        public HybridSettings Hybrid;
        public MazeSettings Maze;
        public CitadelSettings Citadel;
        public CatacombSettings Catacombs;
        public TowerSettings Tower;
        public UndercitySettings Undercity;
        public HiveSettings Hive;
        public IslandSettings Islands;
        public DenSettings Den;
        public AstralSettings Astral;
        public int[] MazeTemplates;
        public ConnectionSettings Connections;
        public LinkSettings Links;
        public PopulationSettings Population;
        public PurposeSettings Purposes;
        public DungeonBookSettings Books;
        public DungeonThingSettings Things;
        public ValidationSettings Validation;
        public BuildSettings Build;
        public CeilingSettings Ceilings;
        public RoomEventSettings Mechanics;
        public FloorModifierSettings FloorModifiers;

        public readonly List<RoleRuleInfo> Roles = new List<RoleRuleInfo>();
        public readonly List<TemplateInfo> Templates = new List<TemplateInfo>();
        public readonly List<EncounterInfo> Encounters = new List<EncounterInfo>();
        public readonly List<LootInfo> Loot = new List<LootInfo>();
        public readonly List<PropInfo> Props = new List<PropInfo>();
        public readonly List<string> Warnings = new List<string>();

        public bool HasTileKit;
        public readonly TileKitInfo TileKit = new TileKitInfo();
        /// <summary>The theme's architecture pieces for generated walls (never null; <see cref="WallKitInfo.IsUsed"/>).</summary>
        public WallKitInfo Walls = new WallKitInfo();
        /// <summary>Some template or role has its own building pieces.</summary>
        public bool HasRoomPieces;
        /// <summary>The room the theme's portals and nest take (or their stand-ins).</summary>
        public PropBox EntranceBox, ExitBox, NestBox, LauncherBox, PaintingBox;
        /// <summary>Meters per texture repeat on generated meshes.</summary>
        public float TextureScale = 3f;
        /// <summary>Custom stages from the profile (their Run is called on the worker thread).</summary>
        public readonly List<DungeonStageAsset> CustomStages = new List<DungeonStageAsset>();
        /// <summary>Main thread only.</summary>
        public DungeonProfile Source;
        /// <summary>Main thread only.</summary>
        public DungeonTheme Theme;
        /// <summary>What it sounds like (null = like its kind).</summary>
        public DungeonSoundTable Sounds;

        /// <summary>The narrowest a way between two rooms should be (cells). See <see cref="ConnectionSettings.minPassageWidth"/>.</summary>
        public int PassageCells => Mathf.Clamp(Mathf.CeilToInt(Connections.minPassageWidth / Mathf.Max(0.1f, CellSize) - 0.05f), 1, 4);

        /// <summary>Highest ceiling (above a floor's base) that still leaves rock under the floor above, at the largest spacing.</summary>
        public float MaxCeiling => MaxCeilingFor(FloorSpacing);

        /// <summary>Highest ceiling (above a floor's base) that leaves rock under a floor <paramref name="spacing"/> meters above.</summary>
        public float MaxCeilingFor(float spacing) => Mathf.Max(2.5f, spacing - Caves.floorHeightAmplitude - (Ceilings != null ? Ceilings.rockBetweenFloors : 0.8f));

        /// <summary>Distance between a floor of <paramref name="style"/> and the floor above it.</summary>
        public float SpacingFor(FloorStyle style)
        {
            int i = (int)style;
            return StyleSpacing != null && i >= 0 && i < StyleSpacing.Length && StyleSpacing[i] > 0f ? StyleSpacing[i] : FloorSpacing;
        }

        /// <summary>Length of a stair well (cells) climbing <paramref name="rise"/> meters at the profile's steepest slope.</summary>
        public int StairLengthFor(float rise)
        {
            float run = rise / Mathf.Tan(Mathf.Clamp(MaxStairSlope, 15f, 60f) * Mathf.Deg2Rad);
            return Mathf.Max(3, Mathf.CeilToInt(run / Mathf.Max(0.1f, CellSize)));
        }

        public SizeClassSettings GetSize(SizeClass size)
        {
            foreach (SizeClassSettings s in Sizes)
                if (s != null && s.size == size)
                    return s;
            foreach (SizeClassSettings s in Sizes)
                if (s != null && s.size == SizeClass.Medium)
                    return s;
            return new SizeClassSettings();
        }

        /// <summary>Compiles a profile. Main thread only. A null profile compiles the defaults.</summary>
        public static CompiledProfile Compile(DungeonProfile profile)
        {
            bool temporary = false;
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<DungeonProfile>();
                profile.build.builtInDoors = true;   // (as in a new one; the editor's Reset does not run in the game)
                temporary = true;
            }

            var c = new CompiledProfile
            {
                Type = DungeonTypes.Of(profile),
                CellSize = Mathf.Max(0.5f, profile.cellSize),
                FloorSpacing = profile.EffectiveFloorSpacing(),
                StairLength = profile.StairLengthCells(profile.EffectiveFloorSpacing()),
                FloorCount = new Vector2Int(Mathf.Max(1, profile.floorCount.x), Mathf.Max(Mathf.Max(1, profile.floorCount.x), profile.floorCount.y)),
                Sizes = DeepCopy.Copy(profile.sizeClasses) ?? new SizeClassSettings[0],
                FootprintVariation = profile.footprintVariation,
                Openness = profile.openness,
                Complexity = profile.complexity,
                Styles = DeepCopy.Copy(profile.styles) ?? new StyleWeights(),
                NaturalWeightPerFloor = profile.naturalWeightPerFloor,
                RepeatStylePenalty = profile.repeatStylePenalty,
                DifficultyPerFloor = profile.difficultyPerFloor,
                Rooms = DeepCopy.Copy(profile.rooms) ?? new RoomSettings(),
                Bsp = DeepCopy.Copy(profile.bsp) ?? new BspSettings(),
                Caves = DeepCopy.Copy(profile.caves) ?? new CaveSettings(),
                Hybrid = DeepCopy.Copy(profile.hybrid) ?? new HybridSettings(),
                Maze = DeepCopy.Copy(profile.maze) ?? new MazeSettings(),
                Citadel = DeepCopy.Copy(profile.citadel) ?? new CitadelSettings(),
                Catacombs = DeepCopy.Copy(profile.catacombs) ?? new CatacombSettings(),
                Tower = DeepCopy.Copy(profile.tower) ?? new TowerSettings(),
                Undercity = DeepCopy.Copy(profile.undercity) ?? new UndercitySettings(),
                Hive = DeepCopy.Copy(profile.hive) ?? new HiveSettings(),
                Islands = DeepCopy.Copy(profile.islands) ?? new IslandSettings(),
                Den = DeepCopy.Copy(profile.den) ?? new DenSettings(),
                Astral = DeepCopy.Copy(profile.astral) ?? new AstralSettings(),
                MaxStairSlope = profile.maxStairSlope,
                OverrideLastFloorStyle = profile.overrideLastFloorStyle,
                LastFloorStyle = profile.lastFloorStyle,
                Connections = DeepCopy.Copy(profile.connections) ?? new ConnectionSettings(),
                Links = DeepCopy.Copy(profile.links) ?? new LinkSettings(),
                Population = DeepCopy.Copy(profile.population) ?? new PopulationSettings(),
                Purposes = DeepCopy.Copy(profile.purposes) ?? new PurposeSettings(),
                Books = DeepCopy.Copy(profile.books) ?? new DungeonBookSettings(),
                Things = DeepCopy.Copy(profile.things) ?? new DungeonThingSettings(),
                Validation = DeepCopy.Copy(profile.validation) ?? new ValidationSettings(),
                Build = DeepCopy.Copy(profile.build) ?? new BuildSettings(),
                Ceilings = DeepCopy.Copy(profile.ceilings) ?? new CeilingSettings(),
                Mechanics = DeepCopy.Copy(profile.mechanics) ?? new RoomEventSettings(),
                FloorModifiers = DeepCopy.Copy(profile.floorModifiers) ?? new FloorModifierSettings(),
                Theme = profile.theme,
                Sounds = profile.sounds,
                Source = temporary ? null : profile,
            };
            var styleValues = (FloorStyle[])Enum.GetValues(typeof(FloorStyle));
            c.StyleSpacing = new float[styleValues.Length];
            foreach (FloorStyle style in styleValues)
                c.StyleSpacing[(int)style] = profile.EffectiveFloorSpacing(style);
            c.HasTileKit = profile.theme != null && profile.theme.HasTileKit;
            // (Not in front of the tile kit's walls: those bring their own.)
            if (c.Build.architecture && !(c.HasTileKit && c.Build.useTileKit))
            {
                c.Walls = WallKitInfo.From(profile.theme, c.Warnings);
                if (c.Build.builtInWalls == BuiltInWalls.InEveryGap || (c.Build.builtInWalls == BuiltInWalls.WhenTheThemeHasNone && !c.Walls.IsUsed))
                    c.Walls.Fill(PropModels.Walls(PropPalette.Of(c.Type, profile.theme), c.Type, c.CellSize, c.Ceilings.doorHeight));
                if (!c.Build.doorFrames)
                    c.Walls.DoorFrame = c.Walls.DoubleDoorFrame = null;
            }
            if (profile.theme != null)
            {
                DungeonTheme t = profile.theme;
                c.TextureScale = Mathf.Max(0.1f, t.textureScale);
                c.TileKit.HasFloor = t.floorTile != null;
                c.TileKit.HasWall = t.wallSegment != null;
                c.TileKit.HasCeiling = t.ceilingTile != null;
                c.TileKit.HasDoorFrame = t.doorFrame != null;
                c.TileKit.HasPillar = t.pillar != null;
                c.TileKit.ModuleSize = Mathf.Max(0.1f, t.moduleSize);
                c.TileKit.WallPrefabHeight = Mathf.Max(0.1f, t.wallPrefabHeight);
                c.TileKit.ScaleWallsToCeiling = t.scaleWallsToCeiling;
            }
            if (profile.customStages != null)
                foreach (DungeonStageAsset stage in profile.customStages)
                    if (stage != null)
                    {
                        // Its assets are read here, on the main thread; Run only gets plain data on the worker.
                        try
                        {
                            stage.Prepare();
                        }
                        catch (Exception e)
                        {
                            c.Warnings.Add($"Custom stage '{stage.name}' could not prepare: {e.Message}");
                        }
                        c.CustomStages.Add(stage);
                    }

            if (c.Rooms.sizes == null || c.Rooms.sizes.Length == 0)
                c.Rooms.sizes = new RoomSettings().sizes;

            // Templates: gathered from the maze settings and the role rules.
            var templateIndex = new Dictionary<RoomTemplate, int>();
            int AddTemplate(RoomTemplate t)
            {
                if (t == null)
                    return -1;
                if (templateIndex.TryGetValue(t, out int existing))
                    return existing;
                if (!t.TryGetPlan(out int w, out int h, out bool[] floor, out bool[] pillar, out List<Vector3Int> sockets, out string error))
                {
                    c.Warnings.Add(error);
                    templateIndex[t] = -1;
                    return -1;
                }
                if (t.mode == RoomTemplate.TemplateMode.Prefab && t.prefab == null)
                {
                    c.Warnings.Add($"Template '{t.name}' is in Prefab mode without a prefab; skipped.");
                    templateIndex[t] = -1;
                    return -1;
                }
                var info = new TemplateInfo
                {
                    Index = c.Templates.Count,
                    Name = t.name,
                    IsPrefab = t.mode == RoomTemplate.TemplateMode.Prefab,
                    Width = w,
                    Height = h,
                    Floor = floor,
                    Pillar = pillar,
                    Sockets = sockets,
                    Legacy = t.legacyRoomBehaviour,
                    Role = t.role,
                    Tag = t.tag ?? "",
                    Weight = Mathf.Max(0f, t.weight),
                    Styles = t.styles,
                    CeilingHeight = t.ceilingHeight,
                    AllowPopulation = t.allowPopulation,
                    Pieces = t.mode == RoomTemplate.TemplateMode.ShapeMask ? RoomPiecesInfo.From(t.pieces) : null,
                    Source = t,
                };
                c.HasRoomPieces |= info.Pieces != null;
                c.Templates.Add(info);
                templateIndex[t] = info.Index;
                return info.Index;
            }

            var maze = new List<int>();
            if (profile.maze != null && profile.maze.templates != null)
                foreach (RoomTemplate t in profile.maze.templates)
                {
                    int i = AddTemplate(t);
                    if (i >= 0)
                        maze.Add(i);
                }
            c.MazeTemplates = maze.ToArray();

            if (profile.roles != null)
            {
                foreach (RoleRule r in profile.roles)
                {
                    if (r == null || !r.enabled)
                        continue;
                    var templates = new List<int>();
                    if (r.templates != null)
                        foreach (RoomTemplate t in r.templates)
                        {
                            int i = AddTemplate(t);
                            if (i >= 0)
                                templates.Add(i);
                        }
                    c.Roles.Add(new RoleRuleInfo
                    {
                        Name = string.IsNullOrEmpty(r.name) ? r.role.ToString() : r.name,
                        Role = r.role,
                        Tag = r.tag ?? "",
                        Required = r.required,
                        PerFloor = r.perFloor,
                        MaxTotal = r.maxTotal,
                        MinFloor = r.minFloor,
                        MaxFloor = r.maxFloor,
                        LastFloorOnly = r.lastFloorOnly,
                        Progress = r.progress,
                        Placement = r.placement,
                        Size = r.size,
                        MinCells = r.minCells,
                        Styles = r.styles == ZoneMask.None ? ZoneMask.All : r.styles,
                        Chance = r.chance,
                        Weight = r.weight,
                        Templates = templates.ToArray(),
                        SecretEntrance = r.secretEntrance,
                        CeilingHeight = Mathf.Max(0f, r.ceilingHeight),
                        Vaulted = r.vaulted,
                        HiddenRoom = r.hiddenRoom,
                        Pieces = RoomPiecesInfo.From(r.pieces),
                    });
                    c.HasRoomPieces |= r.pieces != null && r.pieces.IsUsed;
                }
            }

            // Tables.
            PopulationSettings pop = profile.population ?? new PopulationSettings();
            if (pop.encounters != null)
            {
                foreach (EncounterEntry e in pop.encounters.entries)
                {
                    if (e == null || !e.enabled || e.weight <= 0f)
                        continue;
                    c.Encounters.Add(new EncounterInfo
                    {
                        Index = c.Encounters.Count,
                        Name = e.name,
                        HasPrefab = e.prefab != null,
                        Prefab = e.prefab,
                        Placeholder = e.placeholder,
                        Boss = e.boss,
                        Weight = e.weight,
                        Cost = Mathf.Max(1, e.cost),
                        PackSize = new IntRange(Mathf.Max(1, e.packSize.min), Mathf.Max(Mathf.Max(1, e.packSize.min), e.packSize.max)),
                        PackRadius = Mathf.Max(0.5f, e.packRadius),
                        MinFloor = e.minFloor,
                        MaxFloor = e.maxFloor,
                        Progress = e.progress,
                        Styles = e.styles == ZoneMask.None ? ZoneMask.All : e.styles,
                        Roles = e.roles != null ? e.roles.ToArray() : new AreaRole[0],
                        Clearance = Mathf.Max(0.5f, e.clearance),
                        Tier = e.tier,
                    });
                }
            }
            else if (pop.placeholderMobs)
            {
                c.Encounters.AddRange(DungeonDefaults.PlaceholderEncounters());
            }

            if (pop.loot != null)
            {
                foreach (LootEntry e in pop.loot.entries)
                {
                    if (e == null || !e.enabled || e.weight <= 0f)
                        continue;
                    c.Loot.Add(new LootInfo
                    {
                        Index = c.Loot.Count,
                        Name = e.name,
                        HasPrefab = e.prefab != null,
                        Prefab = e.prefab,
                        Placeholder = e.placeholder,
                        Weight = e.weight,
                        Tier = e.tier,
                        Progress = e.progress,
                        Styles = e.styles == ZoneMask.None ? ZoneMask.All : e.styles,
                        Placement = e.placement,
                        MinFloor = e.minFloor,
                        MaxFloor = e.maxFloor,
                        DropTable = e.dropTable,
                        Roles = e.roles != null ? e.roles.ToArray() : new AreaRole[0],
                        AddMechanics = e.addMechanics,
                        Box = PropBox.Measure(e.prefab, null, e.placeholder, e.placement, 0f),
                    });
                }
            }
            else if (pop.defaultLoot)
            {
                c.Loot.AddRange(DungeonDefaults.Loot());
            }

            c.Props.AddRange(PropsOf(pop, profile.theme, c.Type));
            foreach (PropInfo e in c.Props)
                e.FindTargets(c.Props);

            foreach (FloorStyle style in styleValues)
            {
                if (!profile.CanAppear(style))
                    continue;
                float needed = profile.TallestCeiling(style) + c.Caves.floorHeightAmplitude + c.Ceilings.rockBetweenFloors;
                float spacing = c.SpacingFor(style);
                if (spacing + 0.01f < needed)
                {
                    c.Warnings.Add($"Floor spacing {spacing} is tight for the ceilings of {style} floors; they are lowered to {c.MaxCeilingFor(spacing):0.0} m (turn on Heights > Auto Floor Spacing).");
                    break;
                }
            }

            DungeonTheme look = profile.theme;
            c.EntranceBox = PropBox.Measure(look != null ? look.entrancePortal : null, null, DungeonPrimitive.EntrancePortal, PropPlacement.BackWall, 0f);
            c.ExitBox = PropBox.Measure(look != null ? look.exitPortal : null, null, DungeonPrimitive.ExitPortal, PropPlacement.BackWall, 0f);
            c.NestBox = PropBox.Measure(look != null ? look.nest : null, null, DungeonPrimitive.Nest, PropPlacement.Anywhere, 0f);
            c.PaintingBox = PropBox.Measure(look != null ? look.magicPainting : null, null, DungeonPrimitive.MagicPainting, PropPlacement.WallAdjacent, 0f);
            c.LauncherBox = PropBox.Measure(look != null ? look.arrowLauncher : null, null, DungeonPrimitive.DartTrap, PropPlacement.CorridorWall, 0f);

            if (temporary)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(profile);
                else
                    UnityEngine.Object.DestroyImmediate(profile);
            }
            return c;
        }

        /// <summary>
        /// Every prop of a dungeon of this kind: the entries of its table, the built-in props for rooms the table has nothing for, and
        /// what belongs to the kind. With <paramref name="measure"/> off prefabs are not measured (lists in the editor). Main thread only.
        /// </summary>
        public static List<PropInfo> PropsOf(PopulationSettings population, DungeonTheme theme, DungeonType type, bool measure = true)
        {
            var props = new List<PropInfo>();
            DungeonPropTable table = population.props;
            if (table != null)
            {
                for (int i = 0; i < table.entries.Count; i++)
                {
                    PropEntry e = table.entries[i];
                    if (e == null || !e.types.Allows(type))
                        continue;
                    GameObject[] versions = Versions(e.prefab, e.variants);
                    props.Add(new PropInfo
                    {
                        Index = props.Count,
                        Entry = i,
                        Name = e.name,
                        Kind = e.kind,
                        HasPrefab = versions.Length > 0,
                        Prefab = versions.Length > 0 ? versions[0] : null,
                        Variants = versions,
                        Box = measure ? PropBox.Measure(e.prefab, versions, e.placeholder, e.placement, e.heightOffset) : PropBox.Of(e.placeholder),
                        Fit = versions.Length > 0 && versions[0].TryGetComponent(out DungeonFit fit) ? fit.mode : (DungeonFit.FitMode?)null,
                        Pattern = e.pattern,
                        Placeholder = e.placeholder,
                        Placement = e.placement,
                        Roles = e.roles != null ? e.roles.ToArray() : new AreaRole[0],
                        AreaTag = e.areaTag ?? "",
                        RoleOrTag = e.roleOrTag,
                        Dressing = e.placeLast,
                        Types = e.types,
                        Layouts = (int)e.layouts,
                        Around = e.around ?? "",
                        Top = e.topHeight > 0f || versions.Length > 0 ? e.topHeight : DungeonDefaults.TopOf(e.placeholder),
                        Styles = e.styles == ZoneMask.None ? ZoneMask.All : e.styles,
                        MainPath = e.mainPath,
                        Modifiers = e.modifiers,
                        Chance = e.chance,
                        PerArea = e.perArea,
                        PerHundredCells = e.perHundredCells,
                        Spacing = e.spacing,
                        AwayFromMobs = e.awayFromMobs,
                        Progress = e.progress,
                        MinFloor = e.minFloor,
                        MaxFloor = e.maxFloor,
                        HeightOffset = e.heightOffset,
                        Scale = e.scale,
                        LightColor = e.lightColor,
                        LightRange = e.lightRange,
                        DropTable = e.dropTable,
                        AddMechanics = e.addMechanics,
                        Trap = e.trap,
                        Taking = e.taking,
                    });
                }
                // Special rooms and floor modifiers the table has nothing for get the built-in props.
                if (population.fillMissingRoleProps)
                    DungeonDefaults.FillMissing(props, theme);
            }
            else if (population.defaultProps)
            {
                props.AddRange(DungeonDefaults.Props(theme));
            }
            // And every dungeon gets what belongs to its kind, besides what the table says.
            if (population.themeProps && (table != null || population.defaultProps))
                DungeonThemeProps.AddTo(props, table, type);
            foreach (PropInfo e in props)
                e.Books = HoldsBooks(e);
            return props;
        }

        /// <summary>Does a prop get books: its prefab brings shelves for them, or it is a built-in kind (or stands for one) that has some?</summary>
        private static bool HoldsBooks(PropInfo e)
        {
            foreach (GameObject version in e.Variants)
                if (version != null && version.GetComponentInChildren<BookShelf>(true) != null)
                    return true;
            return (e.Variants.Length == 0 || e.AddMechanics) && PropModels.TryGet(e.Placeholder, out PropModels.Model model) && model.Books;
        }

        /// <summary>An entry's prefab and its variants, without gaps.</summary>
        private static GameObject[] Versions(GameObject prefab, List<GameObject> variants)
        {
            var list = new List<GameObject>();
            if (prefab != null)
                list.Add(prefab);
            if (variants != null)
                foreach (GameObject v in variants)
                    if (v != null && !list.Contains(v))
                        list.Add(v);
            return list.ToArray();
        }
    }

    /// <summary>
    /// Deep copy of plain serializable settings (arrays, lists and [Serializable] classes are copied; strings, enums,
    /// primitives and UnityEngine.Object references are shared).
    /// </summary>
    public static class DeepCopy
    {
        private static readonly MethodInfo Memberwise = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        public static T Copy<T>(T source) where T : class => (T)CopyObject(source);

        private static object CopyObject(object source)
        {
            if (source == null)
                return null;
            Type type = source.GetType();
            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || typeof(UnityEngine.Object).IsAssignableFrom(type))
                return source;

            if (type.IsArray)
            {
                var array = (Array)((Array)source).Clone();
                Type element = type.GetElementType();
                if (element != null && !element.IsPrimitive && !element.IsEnum && element != typeof(string))
                    for (int i = 0; i < array.Length; i++)
                        array.SetValue(CopyObject(array.GetValue(i)), i);
                return array;
            }

            if (source is IList list && type.IsGenericType)
            {
                var copy = (IList)Activator.CreateInstance(type);
                foreach (object item in list)
                    copy.Add(CopyObject(item));
                return copy;
            }

            if (type.IsValueType)
                return source;

            object clone = Memberwise.Invoke(source, null);
            foreach (FieldInfo field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Type ft = field.FieldType;
                if (ft.IsPrimitive || ft.IsEnum || ft == typeof(string) || (ft.IsValueType && !ft.IsGenericType))
                    continue;
                field.SetValue(clone, CopyObject(field.GetValue(source)));
            }
            return clone;
        }
    }
}
