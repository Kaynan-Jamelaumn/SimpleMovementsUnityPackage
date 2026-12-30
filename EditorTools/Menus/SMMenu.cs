/// <summary>
/// The menus of the package, in one place: what the menu bar shows and in which order.
/// <code>
/// Setup         checks, scenes and prefabs, settings and databases, input        (EditorTools/Setup, Validation, Project)
/// Characters    player, HUD, mobs, NPCs, abilities, injuries, rune magic         (Characters, Combat, UI)
/// Items         windows for items, the inventory UI, starter items, books        (Items)
/// Professions   alchemy, crafting, harvesting, agriculture, animals              (Professions)
/// World         hub world, dungeon, caves, weather, houses, plants, water, sound (World, Scenery, Audio)
/// Network       scenes, networked prefabs, play / run / build, accounts, security (Networking)
/// Help          Help ▸ SimpleMovements: the documentation and one page per system
/// </code>
/// In the menu bar the six names begin with the <see cref="Mark"/>.
/// Where things go: a tool lives in the menu of the thing it makes or changes; every check is in Setup ▸ Validate and every
/// settings asset or database in Setup ▸ Create Settings and Databases. One entry per tool: nothing is listed twice, and nothing
/// is in Unity's own Tools and Window menus. Names end in "..." when a window or a dialog opens first.
/// <para>To add an entry: <c>[MenuItem(SMMenu.Crafting + "Create Something", false, SMMenu.Order.Crafting + 20)]</c>. Unity sorts
/// by the number and draws a line wherever two neighbours differ by more than 10, so 0, 1, 2... are one block, 20, 21... the next.</para>
/// <para>To have it all under one menu again, change the names of the six menus (for example <c>Setup = "Tools/Setup/"</c>).</para>
/// </summary>
public static class SMMenu
{
    /// <summary>
    /// Stands before the name of each of the six menus, to tell them from the menus of Unity and of other packages (Unity has no colours
    /// for menus). Put another symbol here to change it everywhere at once, for example "● " or "◆ ".
    /// </summary>
    public const string Mark = "★ ";

    // ---------------------------------------------------------------- the project: checks, scenes, prefabs, settings
    public const string Setup = Mark + "Setup/";
    public const string ScenesAndPrefabs = Setup + "Scenes and Prefabs/";
    public const string Databases = Setup + "Create Settings and Databases/";
    public const string Input = Setup + "Input/";
    public const string Validate = Setup + "Validate/";
    public const string AutoAssign = Setup + "Auto-Assign/";
    public const string MissingScripts = Setup + "Remove Missing Scripts/";
    public const string ProjectFiles = Setup + "Project Files/";

    // ---------------------------------------------------------------- players, mobs, NPCs and what they can do
    public const string Characters = Mark + "Characters/";
    public const string Player = Characters + "Player/";
    public const string PlayerHUD = Characters + "Player HUD/";
    public const string Mobs = Characters + "Mobs/";
    public const string NPCs = Characters + "NPCs/";
    public const string Abilities = Characters + "Abilities and Traits/";
    public const string Injuries = Characters + "Injuries/";
    public const string RuneMagic = Characters + "Rune Magic/";

    // ---------------------------------------------------------------- items, the inventory and books
    public const string Items = Mark + "Items/";
    public const string Books = Items + "Books/";

    // ---------------------------------------------------------------- what players make and grow
    public const string Professions = Mark + "Professions/";
    public const string Alchemy = Professions + "Alchemy/";
    public const string Crafting = Professions + "Crafting/";
    public const string Harvesting = Professions + "Harvesting/";
    public const string Agriculture = Professions + "Agriculture/";
    public const string Animals = Professions + "Animals/";

    // ---------------------------------------------------------------- places, buildings, plants, water and sound
    public const string World = Mark + "World/";
    public const string HubWorld = World + "Hub World/";
    public const string Dungeon = World + "Dungeon/";
    public const string Caves = World + "Caves/";
    public const string Weather = World + "Weather/";
    public const string Housing = World + "Housing/";
    public const string MedievalHouses = World + "Medieval Houses/";
    public const string Minigames = World + "Minigames/";
    public const string LowPolyTrees = World + "Low Poly Trees/";
    public const string PaintedTerrain = World + "Painted Terrain/";
    public const string Sound = World + "Sound/";

    // ---------------------------------------------------------------- multiplayer: networked prefabs, playing, building, accounts, security
    public const string Network = Mark + "Network/";
    public const string MakeNetworked = Network + "Make Selected Networked/";
    public const string PlayInEditor = Network + "Play In Editor As/";
    public const string Run = Network + "Run/";
    public const string Build = Network + "Build/";
    public const string Accounts = Network + "Accounts/";
    public const string Persistence = Network + "Persistence/";
    public const string Security = Network + "Security/";
    public const string LoadTest = Network + "Load Test/";

    // ---------------------------------------------------------------- the documentation
    public const string Help = "Help/SimpleMovements/";

    /// <summary>Where each menu and section stands: sections 1 apart form one block, blocks are separated by a line.</summary>
    public static class Order
    {
        public const int Setup = 0;
        public const int ScenesAndPrefabs = Setup + 20;
        public const int Databases = Setup + 21;
        public const int Input = Setup + 22;
        public const int Validate = Setup + 40;
        public const int AutoAssign = Setup + 41;
        public const int MissingScripts = Setup + 42;
        public const int ProjectFiles = Setup + 60;

        public const int Characters = 1000;
        public const int Player = Characters;
        public const int PlayerHUD = Characters + 1;
        public const int Mobs = Characters + 2;
        public const int NPCs = Characters + 3;
        public const int Abilities = Characters + 20;
        public const int Injuries = Characters + 21;
        public const int RuneMagic = Characters + 22;

        public const int Items = 2000;
        public const int Books = Items + 60;

        public const int Professions = 3000;
        public const int Alchemy = Professions;
        public const int Crafting = Professions + 1;
        public const int Harvesting = Professions + 2;
        public const int Agriculture = Professions + 3;
        public const int Animals = Professions + 4;

        public const int World = 4000;
        public const int HubWorld = World;
        public const int Dungeon = World + 1;
        public const int Caves = World + 2;
        public const int Weather = World + 3;
        public const int Housing = World + 20;
        public const int MedievalHouses = World + 21;
        public const int Minigames = World + 22;
        public const int LowPolyTrees = World + 42;
        public const int PaintedTerrain = World + 43;
        public const int Sound = World + 60;

        public const int Network = 5000;
        public const int MakeNetworked = Network + 22;
        public const int PlayInEditor = Network + 40;
        public const int Run = Network + 41;
        public const int Build = Network + 42;
        public const int Accounts = Network + 60;
        public const int Persistence = Network + 61;
        public const int Security = Network + 62;
        public const int LoadTest = Network + 63;

        public const int Help = 6000;
    }
}
