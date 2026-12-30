#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Menus of the smithing, smelting and leatherworking system: the project's Crafting Database, ready stations in the
/// scene (a smithy, a smeltery, a tannery, a leatherworks, a complete workshop, and a test station with everything),
/// ore deposits, stock item assets (bars, ores, hides, blanks, fuel, supplies, agents, fasteners) with generated
/// icons, the design templates (a weapon or armour asset per design: the attacks and models crafted items copy),
/// validation and the documentation.
/// </summary>
public static class CraftingEditorTools
{

    /// <summary>What a station preset has.</summary>
    public enum StationPreset { Smithy, Smeltery, Tannery, Leatherworks, Complete, Test, Woodshop, Tailor, Armourer, Spinnery, Lapidary, Jeweller, Kitchen }

    [MenuItem(SMMenu.Databases + "Crafting Database", false, SMMenu.Order.Databases + 61)]
    public static CraftDatabase CreateDatabaseMenu() => ProjectDatabase(true);

    [MenuItem(SMMenu.Crafting + "Create Station/Smithy (forge, anvil, quench, grinder)", false, SMMenu.Order.Crafting)]
    private static void SmithyMenu() => CreateStation(StationPreset.Smithy);

    [MenuItem(SMMenu.Crafting + "Create Station/Smeltery (ore bench, furnace, crucible)", false, SMMenu.Order.Crafting + 1)]
    private static void SmelteryMenu() => CreateStation(StationPreset.Smeltery);

    [MenuItem(SMMenu.Crafting + "Create Station/Tannery (beam, vats, frame, rack)", false, SMMenu.Order.Crafting + 3)]
    private static void TanneryMenu() => CreateStation(StationPreset.Tannery);

    [MenuItem(SMMenu.Crafting + "Create Station/Leatherworks (cutting and assembly)", false, SMMenu.Order.Crafting + 4)]
    private static void LeatherworksMenu() => CreateStation(StationPreset.Leatherworks);

    [MenuItem(SMMenu.Crafting + "Create Station/Woodshop (froe, saws, steam box, drying, finishing)", false, SMMenu.Order.Crafting + 5)]
    private static void WoodshopMenu() => CreateStation(StationPreset.Woodshop);

    [MenuItem(SMMenu.Crafting + "Create Station/Tailor's (spinning wheel, loom, tailor's table)", false, SMMenu.Order.Crafting + 7)]
    private static void TailorMenu() => CreateStation(StationPreset.Tailor);

    [MenuItem(SMMenu.Crafting + "Create Station/Armourer (smithy, leather bench, tailor's table)", false, SMMenu.Order.Crafting + 2)]
    private static void ArmourerMenu() => CreateStation(StationPreset.Armourer);

    [MenuItem(SMMenu.Crafting + "Create Station/Spinnery (fibre bench, spinning wheel, loom)", false, SMMenu.Order.Crafting + 6)]
    private static void SpinneryMenu() => CreateStation(StationPreset.Spinnery);

    [MenuItem(SMMenu.Crafting + "Create Station/Lapidary (gem bench, trim saw, faceting machine)", false, SMMenu.Order.Crafting + 8)]
    private static void LapidaryMenu() => CreateStation(StationPreset.Lapidary);

    [MenuItem(SMMenu.Crafting + "Create Station/Jeweller's (jeweller's bench, buffing wheel, assembly)", false, SMMenu.Order.Crafting + 9)]
    private static void JewellerMenu() => CreateStation(StationPreset.Jeweller);

    [MenuItem(SMMenu.Crafting + "Create Station/Kitchen (hearth, butcher's bench, cold box)", false, SMMenu.Order.Crafting + 10)]
    private static void KitchenMenu() => CreateStation(StationPreset.Kitchen);

    [MenuItem(SMMenu.Crafting + "Create Station/Complete Workshop", false, SMMenu.Order.Crafting + 30)]
    private static void CompleteMenu() => CreateStation(StationPreset.Complete);

    [MenuItem(SMMenu.Crafting + "Create Station/Test Station (everything, free materials, numbers shown)", false, SMMenu.Order.Crafting + 31)]
    private static void TestMenu() => CreateStation(StationPreset.Test);

    [MenuItem(SMMenu.Crafting + "Create Ore Deposit", false, SMMenu.Order.Crafting + 1)]
    private static void DepositMenu() => CreateDeposit("hematite");

    [MenuItem(SMMenu.Crafting + "Create Stock Items", false, SMMenu.Order.Crafting + 20)]
    private static void StockMenu()
    {
        List<CraftStockItemSO> made = CreateStockItems(true);
        EditorUtility.DisplayDialog("Crafting", $"{made.Count} stock item(s) in {SMAssets.FolderPath(SMAssets.CraftingStock)}. " +
            "Add them to merchants, loot tables or starting items; ore deposits give their ore by themselves.", "OK");
    }

    [MenuItem(SMMenu.Crafting + "Create Design Templates", false, SMMenu.Order.Crafting + 21)]
    private static void TemplatesMenu()
    {
        int n = CreateDesignTemplates(ProjectDatabase(false), true);
        EditorUtility.DisplayDialog("Crafting", $"{n} design template(s) in {SMAssets.FolderPath(SMAssets.CraftingTemplates)}, assigned in the Crafting " +
            "Database. Crafted items copy their template's attacks, models and sounds; their numbers come from how they were made.", "OK");
    }

    [MenuItem(SMMenu.Validate + "Crafting Database", false, SMMenu.Order.Validate + 41)]
    private static void ValidateMenu()
    {
        CraftDatabase db = CraftDatabase.Instance;
        var errors = new List<string>();
        var warnings = new List<string>();
        db.MarkChanged();
        db.Validate(errors, warnings);
        foreach (string e in errors) Debug.LogError("[Crafting] " + e, db);
        foreach (string w in warnings) Debug.LogWarning("[Crafting] " + w, db);
        Debug.Log($"[Crafting] {db.name}: {errors.Count} error(s), {warnings.Count} warning(s).", db);
    }

    [MenuItem(SMMenu.Help + "Crafting", false, SMMenu.Order.Help + 41)]
    private static void HelpMenu()
    {
        foreach (string g in AssetDatabase.FindAssets("README"))
        {
            string path = AssetDatabase.GUIDToAssetPath(g);
            if (path.Replace('\\', '/').Contains("Documentation/Crafting/"))
            {
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(path);
                EditorGUIUtility.PingObject(Selection.activeObject);
                return;
            }
        }
        EditorUtility.DisplayDialog("Crafting", "See Documentation/Crafting/README.md.", "OK");
    }

    // ------------------------------------------------------------------ the database
    /// <summary>The project's Crafting Database (Resources/SimpleMovements/Settings), made from the built-in content when missing.</summary>
    public static CraftDatabase ProjectDatabase(bool select)
    {
        CraftDatabase db = SMAssetsEditor.FindOrCreate<CraftDatabase>(SMAssets.Settings, CraftDatabase.ResourcesName, d => CraftDefaults.Fill(d), select);
        CraftDatabase.Override(null);
        return db;
    }

    // ------------------------------------------------------------------ stations
    public static CraftTools ToolsOf(StationPreset p)
    {
        switch (p)
        {
            case StationPreset.Smithy: return CraftTools.Smithy;
            case StationPreset.Smeltery: return CraftTools.Smeltery;
            case StationPreset.Tannery: return CraftTools.Tannery;
            case StationPreset.Leatherworks: return CraftTools.Leatherworks;
            case StationPreset.Woodshop: return CraftTools.Woodshop;
            case StationPreset.Tailor: return CraftTools.Tailor;
            case StationPreset.Armourer: return CraftTools.Armourer;
            case StationPreset.Spinnery: return CraftTools.Spinnery;
            case StationPreset.Lapidary: return CraftTools.Lapidary;
            case StationPreset.Jeweller: return CraftTools.Jeweller;
            case StationPreset.Kitchen: return CraftTools.None; // a kitchen works with its hearth and bench, no workshop tools
            default: return CraftTools.Everything;
        }
    }

    /// <summary>
    /// A station in the open scene at the Scene view's pivot: the work places for its tools laid out in a row (built from
    /// primitives - replace them with your own art), a collider, the station, its visuals (fire glow, sparks, steam) and
    /// its surroundings. A test station has everything, free materials and shows the numbers.
    /// </summary>
    public static CraftStation CreateStation(StationPreset preset)
    {
        Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        bool test = preset == StationPreset.Test;
        string title = test ? "Crafting Test Station" : preset == StationPreset.Complete ? "Workshop" : preset.ToString();
        var root = new GameObject(title);
        Undo.RegisterCreatedObjectUndo(root, "Create Crafting Station");
        root.transform.position = at;
        CraftTools tools = ToolsOf(preset);

        Color iron = new Color(0.2f, 0.2f, 0.22f), stone = new Color(0.42f, 0.4f, 0.38f), wood = new Color(0.42f, 0.29f, 0.17f), water = new Color(0.25f, 0.4f, 0.55f);
        var places = new List<(string name, Transform point)>();
        float x = 0f;
        Transform Place(string name, float width)
        {
            var p = new GameObject(name);
            p.transform.SetParent(root.transform, false);
            p.transform.localPosition = new Vector3(x + width * 0.5f, 0f, 0f);
            x += width + 0.3f;
            places.Add((name, p.transform));
            return p.transform;
        }

        Transform forge = null, anvil = null, quench = null, furnace = null, grinder = null, vats = null;
        Transform finishing = null, oreBench = null, crucible = null, assembly = null;
        if ((tools & CraftTools.Forge) != 0)
        {
            forge = Place("Forge", 1.2f);
            Shape(PrimitiveType.Cube, "Hearth", forge, new Vector3(0f, 0.4f, 0f), new Vector3(1.2f, 0.8f, 0.9f), stone);
            Shape(PrimitiveType.Cube, "Hood", forge, new Vector3(0f, 1.8f, 0.2f), new Vector3(1f, 0.6f, 0.6f), stone);
        }
        if ((tools & CraftTools.Anvil) != 0)
        {
            anvil = Place("Anvil", 0.8f);
            Shape(PrimitiveType.Cylinder, "Stump", anvil, new Vector3(0f, 0.3f, 0f), new Vector3(0.45f, 0.3f, 0.45f), wood);
            Shape(PrimitiveType.Cube, "Anvil Body", anvil, new Vector3(0f, 0.72f, 0f), new Vector3(0.55f, 0.2f, 0.2f), iron);
            Shape(PrimitiveType.Cube, "Horn", anvil, new Vector3(-0.38f, 0.75f, 0f), new Vector3(0.22f, 0.1f, 0.1f), iron);
        }
        if ((tools & CraftTools.QuenchTank) != 0)
        {
            quench = Place("Quench Tank", 0.8f);
            Shape(PrimitiveType.Cylinder, "Tank", quench, new Vector3(0f, 0.3f, 0f), new Vector3(0.7f, 0.3f, 0.7f), wood);
            Shape(PrimitiveType.Cylinder, "Water", quench, new Vector3(0f, 0.58f, 0f), new Vector3(0.62f, 0.02f, 0.62f), water);
        }
        if ((tools & CraftTools.Oven) != 0)
        {
            Transform oven = Place("Tempering Oven", 0.7f);
            Shape(PrimitiveType.Cube, "Oven", oven, new Vector3(0f, 0.5f, 0f), new Vector3(0.7f, 1f, 0.6f), iron);
        }
        if ((tools & CraftTools.Grinder) != 0)
        {
            grinder = Place("Grinding Wheel", 0.8f);
            GameObject wheel = Shape(PrimitiveType.Cylinder, "Wheel", grinder, new Vector3(0f, 0.75f, 0f), new Vector3(0.6f, 0.06f, 0.6f), stone);
            wheel.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Shape(PrimitiveType.Cube, "Frame", grinder, new Vector3(0f, 0.35f, 0f), new Vector3(0.5f, 0.7f, 0.3f), wood);
        }
        if ((tools & (CraftTools.Files | CraftTools.Whetstone | CraftTools.Polishing)) != 0)
        {
            finishing = Place("Finishing Bench", 1f);
            Shape(PrimitiveType.Cube, "Bench", finishing, new Vector3(0f, 0.4f, 0f), new Vector3(1f, 0.8f, 0.6f), wood);
        }
        if ((tools & CraftTools.OreBench) != 0)
        {
            oreBench = Place("Ore Bench", 1f);
            Shape(PrimitiveType.Cube, "Bench", oreBench, new Vector3(0f, 0.4f, 0f), new Vector3(1f, 0.8f, 0.7f), stone);
        }
        if ((tools & CraftTools.Furnace) != 0)
        {
            furnace = Place("Bloomery", 1f);
            Shape(PrimitiveType.Cylinder, "Shaft", furnace, new Vector3(0f, 0.8f, 0f), new Vector3(0.9f, 0.8f, 0.9f), new Color(0.5f, 0.33f, 0.24f));
        }
        if ((tools & CraftTools.Crucible) != 0)
        {
            crucible = Place("Crucible", 0.6f);
            Shape(PrimitiveType.Cylinder, "Crucible", crucible, new Vector3(0f, 0.15f, 0f), new Vector3(0.3f, 0.15f, 0.3f), new Color(0.45f, 0.4f, 0.36f));
        }
        if ((tools & (CraftTools.FleshingBeam | CraftTools.Frame | CraftTools.Rack)) != 0)
        {
            Transform beam = Place("Fleshing Beam and Frame", 1.4f);
            GameObject log = Shape(PrimitiveType.Cylinder, "Beam", beam, new Vector3(-0.3f, 0.5f, 0f), new Vector3(0.25f, 0.6f, 0.25f), wood);
            log.transform.localRotation = Quaternion.Euler(0f, 0f, 60f);
            Shape(PrimitiveType.Cube, "Frame", beam, new Vector3(0.4f, 0.9f, 0f), new Vector3(0.8f, 1.6f, 0.06f), wood);
        }
        if ((tools & CraftTools.Vats) != 0)
        {
            vats = Place("Vats", 2f);
            for (int i = 0; i < 3; i++)
                Shape(PrimitiveType.Cylinder, $"Vat {i + 1}", vats, new Vector3(-0.65f + i * 0.65f, 0.35f, 0f), new Vector3(0.55f, 0.35f, 0.55f), new Color(0.35f, 0.25f, 0.15f));
        }
        if ((tools & CraftTools.ChoppingBlock) != 0)
        {
            Transform block = Place("Chopping Block", 0.7f);
            Shape(PrimitiveType.Cylinder, "Block", block, new Vector3(0f, 0.25f, 0f), new Vector3(0.6f, 0.25f, 0.6f), wood);
        }
        if ((tools & CraftTools.Sawhorse) != 0)
        {
            Transform horses = Place("Sawhorses", 1.2f);
            Shape(PrimitiveType.Cube, "Horse A", horses, new Vector3(-0.4f, 0.35f, 0f), new Vector3(0.08f, 0.7f, 0.6f), wood);
            Shape(PrimitiveType.Cube, "Horse B", horses, new Vector3(0.4f, 0.35f, 0f), new Vector3(0.08f, 0.7f, 0.6f), wood);
        }
        if ((tools & CraftTools.SteamBox) != 0)
        {
            Transform steam = Place("Steam Box and Forms", 1.4f);
            Shape(PrimitiveType.Cube, "Steam Box", steam, new Vector3(-0.3f, 0.6f, 0f), new Vector3(0.9f, 0.3f, 0.3f), wood);
            Shape(PrimitiveType.Cylinder, "Kettle", steam, new Vector3(-0.3f, 0.2f, 0f), new Vector3(0.3f, 0.2f, 0.3f), iron);
            Shape(PrimitiveType.Cylinder, "Form", steam, new Vector3(0.45f, 0.5f, 0f), new Vector3(0.4f, 0.05f, 0.4f), wood);
        }
        if ((tools & CraftTools.DryingStack) != 0)
        {
            Transform stack = Place("Drying Stack", 1.4f);
            for (int i = 0; i < 4; i++)
                Shape(PrimitiveType.Cube, $"Boards {i + 1}", stack, new Vector3(0f, 0.15f + i * 0.12f, 0f), new Vector3(1.3f, 0.06f, 0.5f), wood);
            Shape(PrimitiveType.Cube, "Roof", stack, new Vector3(0f, 1.1f, 0f), new Vector3(1.5f, 0.05f, 0.8f), new Color(0.3f, 0.3f, 0.32f));
        }
        if ((tools & CraftTools.FinishingBench) != 0)
        {
            Transform bench = Place("Finishing Bench (wood)", 1f);
            Shape(PrimitiveType.Cube, "Bench", bench, new Vector3(0f, 0.4f, 0f), new Vector3(1f, 0.8f, 0.5f), wood);
        }
        if ((tools & CraftTools.ShavingHorse) != 0)
        {
            Transform horse = Place("Shaving Horse", 1.2f);
            GameObject seat = Shape(PrimitiveType.Cube, "Bench", horse, new Vector3(0f, 0.4f, 0f), new Vector3(1.2f, 0.08f, 0.3f), wood);
            seat.transform.localRotation = Quaternion.Euler(0f, 0f, 8f);
            Shape(PrimitiveType.Cube, "Jaw", horse, new Vector3(0.3f, 0.6f, 0f), new Vector3(0.08f, 0.4f, 0.3f), wood);
        }
        if ((tools & CraftTools.FibreBench) != 0)
        {
            Transform fb = Place("Fibre Bench and Scouring Tubs", 1.6f);
            Shape(PrimitiveType.Cube, "Picking Table", fb, new Vector3(-0.4f, 0.4f, 0f), new Vector3(0.8f, 0.8f, 0.6f), wood);
            Shape(PrimitiveType.Cylinder, "Tub", fb, new Vector3(0.5f, 0.3f, 0f), new Vector3(0.6f, 0.3f, 0.6f), iron);
        }
        if ((tools & CraftTools.GemBench) != 0)
        {
            Transform gb = Place("Gem Bench and Trim Saw", 1.2f);
            Shape(PrimitiveType.Cube, "Bench", gb, new Vector3(0f, 0.4f, 0f), new Vector3(1.1f, 0.8f, 0.6f), wood);
            GameObject saw = Shape(PrimitiveType.Cylinder, "Saw Blade", gb, new Vector3(0.3f, 0.95f, 0f), new Vector3(0.25f, 0.01f, 0.25f), iron);
            saw.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        }
        if ((tools & CraftTools.FacetingMachine) != 0)
        {
            Transform fm = Place("Faceting Machine", 0.9f);
            Shape(PrimitiveType.Cube, "Stand", fm, new Vector3(0f, 0.4f, 0f), new Vector3(0.7f, 0.8f, 0.5f), iron);
            Shape(PrimitiveType.Cylinder, "Lap", fm, new Vector3(0f, 0.82f, 0f), new Vector3(0.3f, 0.02f, 0.3f), new Color(0.6f, 0.6f, 0.65f));
            Shape(PrimitiveType.Cube, "Mast and Quill", fm, new Vector3(0.25f, 1f, 0f), new Vector3(0.05f, 0.4f, 0.05f), iron);
        }
        if ((tools & CraftTools.JewelersBench) != 0)
        {
            Transform jb = Place("Jeweller's Bench", 1.2f);
            Shape(PrimitiveType.Cube, "Bench", jb, new Vector3(0f, 0.45f, 0f), new Vector3(1.1f, 0.9f, 0.6f), wood);
            GameObject mandrel = Shape(PrimitiveType.Cylinder, "Ring Mandrel", jb, new Vector3(-0.3f, 1f, 0f), new Vector3(0.04f, 0.12f, 0.04f), iron);
            mandrel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            Shape(PrimitiveType.Cylinder, "Buffing Wheel", jb, new Vector3(0.35f, 1f, 0f), new Vector3(0.2f, 0.03f, 0.2f), new Color(0.85f, 0.8f, 0.7f));
        }
        if ((tools & CraftTools.SpinningWheel) != 0)
        {
            Transform spin = Place("Spinning Wheel", 0.8f);
            GameObject wheelGo = Shape(PrimitiveType.Cylinder, "Wheel", spin, new Vector3(0f, 0.7f, 0f), new Vector3(0.6f, 0.02f, 0.6f), wood);
            wheelGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Shape(PrimitiveType.Cube, "Stand", spin, new Vector3(0f, 0.25f, 0f), new Vector3(0.5f, 0.5f, 0.2f), wood);
        }
        if ((tools & CraftTools.Loom) != 0)
        {
            Transform loom = Place("Loom", 1.4f);
            Shape(PrimitiveType.Cube, "Post L", loom, new Vector3(-0.6f, 0.6f, 0f), new Vector3(0.08f, 1.2f, 0.08f), wood);
            Shape(PrimitiveType.Cube, "Post R", loom, new Vector3(0.6f, 0.6f, 0f), new Vector3(0.08f, 1.2f, 0.08f), wood);
            GameObject beam = Shape(PrimitiveType.Cylinder, "Warp Beam", loom, new Vector3(0f, 0.3f, 0.2f), new Vector3(0.12f, 0.6f, 0.12f), wood);
            beam.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            Shape(PrimitiveType.Cube, "Warp", loom, new Vector3(0f, 0.8f, 0f), new Vector3(1.1f, 0.7f, 0.01f), new Color(0.85f, 0.82f, 0.72f));
            Shape(PrimitiveType.Cube, "Reed", loom, new Vector3(0f, 0.75f, -0.05f), new Vector3(1.15f, 0.06f, 0.05f), wood);
        }
        if ((tools & CraftTools.TailorTable) != 0)
        {
            Transform table = Place("Tailor's Table", 1.4f);
            Shape(PrimitiveType.Cube, "Table", table, new Vector3(0f, 0.4f, 0f), new Vector3(1.4f, 0.8f, 0.8f), wood);
            Shape(PrimitiveType.Cube, "Cloth", table, new Vector3(0f, 0.81f, 0f), new Vector3(1f, 0.01f, 0.6f), new Color(0.85f, 0.82f, 0.72f));
        }
        if ((tools & (CraftTools.LeatherBench | CraftTools.AssemblyBench)) != 0)
        {
            assembly = Place("Assembly Bench", 1.4f);
            Shape(PrimitiveType.Cube, "Bench", assembly, new Vector3(0f, 0.4f, 0f), new Vector3(1.4f, 0.8f, 0.7f), wood);
        }
        // A kitchen (also part of a complete workshop and the test station): an open hearth with a trammel to hang the pan,
        // grill or pot from, a butcher's bench with its grinder and stuffer, and a cold box.
        bool kitchen = preset == StationPreset.Kitchen || preset == StationPreset.Complete || test;
        if (kitchen)
        {
            Transform hearth = Place("Kitchen Hearth", 1.2f);
            Shape(PrimitiveType.Cube, "Hearth Stones", hearth, new Vector3(0f, 0.15f, 0f), new Vector3(1.1f, 0.3f, 0.9f), stone);
            Shape(PrimitiveType.Cube, "Crane Post", hearth, new Vector3(-0.5f, 0.8f, 0f), new Vector3(0.06f, 1.6f, 0.06f), iron);
            Shape(PrimitiveType.Cube, "Crane Arm", hearth, new Vector3(-0.15f, 1.55f, 0f), new Vector3(0.75f, 0.05f, 0.05f), iron);
            Shape(PrimitiveType.Cube, "Trammel", hearth, new Vector3(0.15f, 1.15f, 0f), new Vector3(0.03f, 0.8f, 0.03f), iron);
            Shape(PrimitiveType.Cylinder, "Pot", hearth, new Vector3(0.15f, 0.62f, 0f), new Vector3(0.36f, 0.15f, 0.36f), iron);
            Transform bench = Place("Butcher's Bench", 1.3f);
            Shape(PrimitiveType.Cube, "Block Top", bench, new Vector3(0f, 0.4f, 0f), new Vector3(1.2f, 0.8f, 0.7f), wood);
            Shape(PrimitiveType.Cylinder, "Grinder", bench, new Vector3(-0.35f, 0.95f, 0f), new Vector3(0.14f, 0.15f, 0.14f), iron);
            Shape(PrimitiveType.Cylinder, "Stuffer", bench, new Vector3(0.35f, 1f, 0f), new Vector3(0.16f, 0.2f, 0.16f), iron);
            Transform cold = Place("Cold Box", 0.7f);
            Shape(PrimitiveType.Cube, "Box", cold, new Vector3(0f, 0.4f, 0f), new Vector3(0.65f, 0.8f, 0.6f), new Color(0.55f, 0.6f, 0.62f));
        }
        // Centre the row on the root and cover it with one collider (the interaction point is its middle).
        foreach ((string _, Transform t) in places)
            t.localPosition -= new Vector3(x * 0.5f, 0f, 0f);
        foreach (Collider c in root.GetComponentsInChildren<Collider>())
            Object.DestroyImmediate(c);
        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, 0.6f, 0f);
        box.size = new Vector3(Mathf.Max(1f, x), 1.2f, 1f);

        var station = root.AddComponent<CraftStation>();
        var so = new SerializedObject(station);
        so.FindProperty("stationName").stringValue = title;
        so.FindProperty("tools").intValue = (int)tools;
        so.FindProperty("testStation").boolValue = test;
        so.FindProperty("kitchen").boolValue = kitchen;
        // What the tank may be filled with: water from the well, brine and quenching oil (oil hardens a blade of high
        // carbon steel without cracking it; the stock items include a Quenching Oil) - a test station every quenchant.
        List<string> quenchants = CraftThermal.PresetQuenchants(CraftDatabase.Instance.Rules, tools, test);
        SerializedProperty qp = so.FindProperty("quenchants");
        qp.arraySize = quenchants.Count;
        for (int i = 0; i < quenchants.Count; i++) qp.GetArrayElementAtIndex(i).stringValue = quenchants[i];
        // The instruments each kind of workshop keeps at hand: a lapidary the gem tester's kit, a woodshop its moisture meter.
        CraftInstruments kit = CraftInstruments.Magnet | CraftInstruments.TestFile;
        if ((tools & (CraftTools.GemBench | CraftTools.FacetingMachine | CraftTools.JewelersBench)) != 0) kit |= CraftInstruments.GemKit | CraftInstruments.Calipers;
        if ((tools & (CraftTools.DryingStack | CraftTools.ShavingHorse)) != 0) kit |= CraftInstruments.MoistureMeter;
        if ((tools & CraftTools.FibreBench) != 0) kit |= CraftInstruments.Thermometer | CraftInstruments.Scale;
        // the ore bench: a streak plate (the colour of an ore's powder tells hematite from magnetite, galena from tin stone)
        // and a balance for its lumps
        if ((tools & CraftTools.OreBench) != 0) kit |= CraftInstruments.StreakPlate | CraftInstruments.Scale;
        // a kitchen by itself: no instruments (the cook goes by the sizzle, the colour and the feel; tick a Thermometer on the
        // station to show degrees on the hearth and bench screens)
        if (preset == StationPreset.Kitchen) kit = CraftInstruments.None;
        so.FindProperty("instruments").intValue = (int)(test ? CraftInstruments.All : kit);
        so.FindProperty("range").floatValue = Mathf.Max(3f, x * 0.5f + 1.5f);
        so.ApplyModifiedPropertiesWithoutUndo();
        root.AddComponent<AlchemySurroundings>();

        var visuals = root.AddComponent<CraftStationVisuals>();
        var vso = new SerializedObject(visuals);
        vso.FindProperty("station").objectReferenceValue = station;
        if (forge != null) vso.FindProperty("forgePoint").objectReferenceValue = Point(forge, 0.85f);
        if (anvil != null) vso.FindProperty("anvilPoint").objectReferenceValue = Point(anvil, 0.85f);
        if (quench != null) vso.FindProperty("quenchPoint").objectReferenceValue = Point(quench, 0.6f);
        if (furnace != null) vso.FindProperty("furnacePoint").objectReferenceValue = Point(furnace, 1.65f);
        if (grinder != null) vso.FindProperty("grinderPoint").objectReferenceValue = Point(grinder, 0.75f);
        if (vats != null) vso.FindProperty("vatPoint").objectReferenceValue = Point(vats, 0.7f);
        // The work places worked by hand in 3D: where each stands (on the bench's top, at the tank's water...) and the
        // station's own model of it, which steps aside while the hands work there (they bring their own).
        if (finishing != null && (tools & CraftTools.Whetstone) != 0) vso.FindProperty("whetstonePoint").objectReferenceValue = Point(finishing, 0.8f, "Whetstone Point");
        if (assembly != null && (tools & CraftTools.AssemblyBench) != 0) vso.FindProperty("carvingPoint").objectReferenceValue = Point(assembly, 0.8f, "Carving Point");
        if (oreBench != null) vso.FindProperty("oreBenchPoint").objectReferenceValue = Point(oreBench, 0.8f, "Ore Bench Point");
        if (crucible != null) vso.FindProperty("mouldPoint").objectReferenceValue = Point(crucible, 0.45f, "Mould Point");
        var models = new List<CraftStationVisuals.WorkPlaceModel>();
        if (anvil != null) models.Add(new CraftStationVisuals.WorkPlaceModel(CraftHandsOnMode.Hammer, anvil));
        if (grinder != null) models.Add(new CraftStationVisuals.WorkPlaceModel(CraftHandsOnMode.Grind, grinder));
        if (finishing != null && (tools & CraftTools.Whetstone) != 0) models.Add(new CraftStationVisuals.WorkPlaceModel(CraftHandsOnMode.Sharpen, finishing));
        if (quench != null) models.Add(new CraftStationVisuals.WorkPlaceModel(CraftHandsOnMode.Quench, quench));
        if (crucible != null) models.Add(new CraftStationVisuals.WorkPlaceModel(CraftHandsOnMode.Pour, crucible));
        if (assembly != null && (tools & CraftTools.AssemblyBench) != 0) models.Add(new CraftStationVisuals.WorkPlaceModel(CraftHandsOnMode.Carve, assembly));
        if (oreBench != null) models.Add(new CraftStationVisuals.WorkPlaceModel(CraftHandsOnMode.Brush, oreBench));
        SerializedProperty list = vso.FindProperty("workPlaceModels");
        list.arraySize = models.Count;
        for (int i = 0; i < models.Count; i++)
        {
            SerializedProperty e = list.GetArrayElementAtIndex(i);
            e.FindPropertyRelative("place").enumValueIndex = (int)models[i].place;
            e.FindPropertyRelative("model").objectReferenceValue = models[i].model;
        }
        vso.ApplyModifiedPropertiesWithoutUndo();
        MakeNetworked(root); // with Fish-Net in the project: the server runs it, every client follows

        Selection.activeGameObject = root;
        EditorGUIUtility.PingObject(root);
        Debug.Log(test
            ? "[Crafting] Created a test station: every tool and instrument, every material free, and its window shows the numbers. Walk up to it and press Interact."
            : $"[Crafting] Created a {title.ToLowerInvariant()}. Give the player stock (Professions ▸ Crafting ▸ Create Stock Items) and press Interact at it.", root);
        return station;
    }

    /// <summary>
    /// Adds a NetworkObject and a NetCraftStation (Fish-Net), so the station works in a network session with the server
    /// deciding everything. False when Fish-Net is not in the project.
    /// </summary>
    public static bool MakeNetworked(GameObject root)
    {
        Type nob = SimpleMovements.Setup.SetupUtil.TypeByName("FishNet.Object.NetworkObject");
        Type net = SimpleMovements.Setup.SetupUtil.TypeByName("GameNet.NetCraftStation");
        if (root == null || nob == null || net == null)
            return false;
        if (root.GetComponent(nob) == null)
            Undo.AddComponent(root, nob);
        if (root.GetComponent(net) == null)
            Undo.AddComponent(root, net);
        return true;
    }

    private static Transform Point(Transform place, float height, string name = "Effects Point")
    {
        var p = new GameObject(name);
        p.transform.SetParent(place, false);
        p.transform.localPosition = new Vector3(0f, height, 0f);
        return p.transform;
    }

    /// <summary>A seam of <paramref name="ore"/> at the Scene view's pivot (a rough rock; replace it with your own).</summary>
    public static OreDeposit CreateDeposit(string ore)
    {
        Vector3 at = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        CraftOreDefinition o = CraftDatabase.Instance.Rules.Ore(ore);
        GameObject rock = Shape(PrimitiveType.Sphere, $"{o?.Name ?? "Ore"} Deposit", null, at + Vector3.up * 0.4f, new Vector3(1.4f, 0.8f, 1.1f), o != null ? Color.Lerp(o.gangueColor, o.color, 0.5f) : Color.gray);
        Undo.RegisterCreatedObjectUndo(rock, "Create Ore Deposit");
        var d = rock.AddComponent<OreDeposit>();
        var so = new SerializedObject(d);
        so.FindProperty("ore").stringValue = ore;
        so.ApplyModifiedPropertiesWithoutUndo();
        Selection.activeGameObject = rock;
        return d;
    }

    private static GameObject Shape(PrimitiveType type, string n, Transform parent, Vector3 localPos, Vector3 size, Color color)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = n;
        if (parent != null) go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = size;
        Renderer r = go.GetComponent<Renderer>();
        if (r != null)
        {
            Material m = NewMaterial(color);
            if (m != null) r.sharedMaterial = m;
        }
        return go;
    }

    private static Material NewMaterial(Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) return null;
        var m = new Material(shader) { color = color };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        return m;
    }

    // ------------------------------------------------------------------ stock
    /// <summary>
    /// Stock item assets (Resources/SimpleMovements/Items/Crafting/Stock) with generated icons: the stock metals (and the
    /// jeweller's wire and strip), every ore, hide, wood (blanks and green logs), rough gem, fuel, supply and agent of the
    /// database, and ready-made fasteners. Existing ones are kept, but a wooden blank or log still at the old default
    /// size takes the species' size - and the price of that size. Existing items priced otherwise than the rules make
    /// them worth on the bench (an older built-in price, or one an author set) are listed, and with
    /// <paramref name="askToReprice"/> (outside batch mode) the author is asked whether to bring them to the rules' prices:
    /// an item sold under what it is worth once put down on the bench is bought, worked a moment and sold at a profit.
    /// </summary>
    public static List<CraftStockItemSO> CreateStockItems(bool select, bool askToReprice = true)
    {
        CraftRules rules = CraftDatabase.Instance.Rules;
        var specs = new List<(CraftStockKind kind, string id)>();
        foreach (var m in CraftDefaults.StockMetals()) specs.Add((CraftStockKind.Metal, m.name));
        foreach (CraftOreDefinition o in rules.Ores) specs.Add((CraftStockKind.Ore, o.id));
        foreach (CraftHideDefinition h in rules.Hides) specs.Add((CraftStockKind.Hide, h.id));
        foreach (CraftWoodDefinition w in rules.Woods) specs.Add((CraftStockKind.Wood, w.id));
        foreach (CraftWoodDefinition w in rules.Woods) specs.Add((CraftStockKind.Log, w.id));
        foreach (CraftGemDefinition g in rules.Gems) specs.Add((CraftStockKind.Gem, g.id));
        foreach (string m in CraftDefaults.JewelleryMetals)
            foreach (var form in CraftDefaults.JewelleryForms) specs.Add((CraftStockKind.Metal, $"{m} {form.suffix}"));
        foreach (CraftFuel f in rules.Fuels) specs.Add((CraftStockKind.Fuel, f.id));
        foreach (CraftSupplyDefinition s in rules.Supplies) specs.Add((CraftStockKind.Supply, s.id));
        foreach (CraftTanningAgent a in rules.Agents)
            if (!string.IsNullOrEmpty(a.item)) specs.Add((CraftStockKind.Agent, a.id));
        foreach (CraftQuenchant q in rules.Quenchants)
            if (!string.IsNullOrEmpty(q.item)) specs.Add((CraftStockKind.Quenchant, q.id));
        foreach (CraftFastenerKind k in Enum.GetValues(typeof(CraftFastenerKind))) specs.Add((CraftStockKind.Fasteners, k.ToString()));

        var made = new List<CraftStockItemSO>();
        var priced = new List<(CraftStockItemSO item, float price)>();
        foreach ((CraftStockKind kind, string id) in specs)
        {
            CraftStockItemSO runtime = CraftItems.Stock(rules, kind, id);
            if (runtime == null) continue;
            string file = SMAssetsEditor.CleanFileName(runtime.Name);
            CraftStockItemSO item = SMAssetsEditor.FindOrCreate<CraftStockItemSO>(SMAssets.CraftingStock, file, a =>
            {
                EditorUtility.CopySerialized(runtime, a);
                a.hideFlags = HideFlags.None;
                a.name = file;
                // The runtime item's model is a generated object, not an asset: an asset keeps no model until you give it one.
                var so = new SerializedObject(a);
                SerializedProperty model = so.FindProperty("prefab");
                if (model != null) model.objectReferenceValue = null;
                so.ApplyModifiedPropertiesWithoutUndo();
            }, false);
            if (item.Icon == null || AssetDatabase.GetAssetPath(item.Icon) == "")
                item.SetArt(SaveIcon(file, runtime.Icon), null);
            if (!RefreshWoodSize(item, runtime) && PricedOtherwise(item.Price, runtime.Price))
                priced.Add((item, runtime.Price));
            RefreshSupplyWeight(item, runtime);
            EditorUtility.SetDirty(item);
            made.Add(item);
        }
        if (priced.Count > 0)
        {
            string list = string.Join("\n", priced.GetRange(0, Math.Min(12, priced.Count)).ConvertAll(x => $"{x.item.Name}: {x.item.Price:0.##} - worth {x.price:0.##}"))
                          + (priced.Count > 12 ? $"\n... and {priced.Count - 12} more" : "");
            if (askToReprice && !Application.isBatchMode && EditorUtility.DisplayDialog("Crafting",
                    $"{priced.Count} existing stock item(s) are priced otherwise than the crafting rules make them worth on the bench (an older built-in " +
                    $"price, or one you set):\n\n{list}\n\nAn item sold for less than it is worth there is bought, put down, taken back and sold at a profit. " +
                    "Bring them to the rules' prices?", "Update prices", "Keep their prices"))
                foreach ((CraftStockItemSO item, float price) in priced)
                    SetPrice(item, price);
            else
                Debug.Log($"[Crafting] Stock items priced otherwise than the rules make them worth (kept):\n{list}");
        }
        AssetDatabase.SaveAssets();
        if (select && made.Count > 0)
        {
            Selection.objects = made.ToArray();
            EditorGUIUtility.PingObject(made[0]);
        }
        return made;
    }

    /// <summary>
    /// An existing blank still at the metal bar's size every wooden blank got before woods had their own (a 20 cm
    /// stick), or a log still at the old 90 cm every log got, takes the species' size from the built-in stock - and its
    /// price and weight with it (the old price was a smaller piece's: a 2.2 m log sold at a 90 cm log's price is worth
    /// thirty times it on the bench). Sizes an author chose are kept. True when it was resized.
    /// </summary>
    private static bool RefreshWoodSize(CraftStockItemSO item, CraftStockItemSO runtime)
    {
        bool blank = item.StockKind == CraftStockKind.Wood && CraftStockItemSO.UnsetWoodSize(item.Size) && runtime.Size != item.Size;
        bool log = item.StockKind == CraftStockKind.Log && item.Size == new Vector3(900f, 240f, 240f) && runtime.Size != item.Size;
        if (!blank && !log)
            return false;
        var so = new SerializedObject(item);
        SerializedProperty size = so.FindProperty("size");
        if (size != null) size.vector3Value = runtime.Size;
        SerializedProperty weight = so.FindProperty("weight");
        if (weight != null) weight.floatValue = runtime.Weight;
        SerializedProperty price = so.FindProperty("price");
        if (price != null) price.floatValue = runtime.Price;
        so.ApplyModifiedPropertiesWithoutUndo();
        return true;
    }

    /// <summary>
    /// An existing supply item still at the 0.3 kg every supply weighed before supplies had their own weight takes its own
    /// (<see cref="CraftSupplyDefinition.ItemGrams"/>: a skein of thread a few grams, a batting 300 g) - what it weighs in
    /// the item it goes into. A weight an author chose is kept.
    /// </summary>
    private static void RefreshSupplyWeight(CraftStockItemSO item, CraftStockItemSO runtime)
    {
        if (item.StockKind != CraftStockKind.Supply || Math.Abs(item.Weight - 0.3f) > 1e-4f || Math.Abs(runtime.Weight - item.Weight) <= 1e-4f)
            return;
        var so = new SerializedObject(item);
        SerializedProperty weight = so.FindProperty("weight");
        if (weight == null)
            return;
        weight.floatValue = runtime.Weight;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>Is an asset's price other than the rules' (by more than a cent and half a per cent)?</summary>
    public static bool PricedOtherwise(float asset, float rules) => Math.Abs(asset - rules) > Math.Max(0.01f, 0.005f * Math.Abs(rules));

    private static void SetPrice(CraftStockItemSO item, float price)
    {
        var so = new SerializedObject(item);
        SerializedProperty p = so.FindProperty("price");
        if (p == null)
            return;
        p.floatValue = price;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(item);
    }

    /// <summary>Saves a generated sprite as a PNG sprite asset (Items/Crafting/Icons) and returns it.</summary>
    public static Sprite SaveIcon(string name, Sprite generated)
    {
        if (generated == null || generated.texture == null)
            return null;
        string folder = SMAssetsEditor.Folder(SMAssets.CraftingIcons);
        string path = $"{folder}/{SMAssetsEditor.CleanFileName(name)}.png";
        Sprite existing = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if (existing != null)
            return existing;
        File.WriteAllBytes(path, generated.texture.EncodeToPNG());
        AssetDatabase.ImportAsset(path);
        if (AssetImporter.GetAtPath(path) is TextureImporter ti)
        {
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    // ------------------------------------------------------------------ design templates
    /// <summary>The weapon template a design's weapons copy (attacks, chains, hit shapes).</summary>
    public static WeaponTemplates.Template TemplateFor(CraftDesign d)
    {
        switch (d.weaponCategory)
        {
            case WeaponCategory.Dagger: return WeaponTemplates.Template.Dagger;
            case WeaponCategory.Greatsword: return WeaponTemplates.Template.Greatsword;
            case WeaponCategory.Spear: return WeaponTemplates.Template.Spear;
            case WeaponCategory.Axe: return WeaponTemplates.Template.Axe;
            case WeaponCategory.Mace:
            case WeaponCategory.Hammer: return WeaponTemplates.Template.Hammer;
            case WeaponCategory.Tool: return d.toolType == ToolType.Axe || d.toolType == ToolType.Scythe ? WeaponTemplates.Template.Axe : WeaponTemplates.Template.Hammer;
            case WeaponCategory.Bow: return WeaponTemplates.Template.Bow;
            case WeaponCategory.Crossbow: return WeaponTemplates.Template.Crossbow;
            case WeaponCategory.Staff: return WeaponTemplates.Template.Staff;
            case WeaponCategory.Thrown: return WeaponTemplates.Template.ThrowingKnife;
            case WeaponCategory.Fist: return WeaponTemplates.Template.Knuckles;
            default: return WeaponTemplates.Template.Sword;
        }
    }

    /// <summary>
    /// A template asset per design (Items/Crafting/Templates): a weapon with the moveset of its kind, or an armour piece
    /// of its slot; assigned in <paramref name="db"/>. Templates already assigned are kept. Returns how many were made.
    /// </summary>
    public static int CreateDesignTemplates(CraftDatabase db, bool select)
    {
        if (db == null)
            return 0;
        CraftRules rules = db.Rules;
        Undo.RecordObject(db, "Create Design Templates");
        var made = new List<Object>();
        foreach (CraftDesign d in rules.Designs)
        {
            if (rules.TemplateOf(d) != null) continue;
            string file = SMAssetsEditor.CleanFileName(d.Name + " Template");
            ItemSO item;
            if (d.IsWeaponLike)
            {
                WeaponSO w = SMAssetsEditor.FindOrCreate<WeaponSO>(SMAssets.CraftingTemplates, file, null, false);
                WeaponTemplates.Apply(w, TemplateFor(d), false);
                w.SetStats(d.weaponCategory, d.damageMin, d.damageMax, d.critChance, d.critMultiplier, d.knockback, d.scaling);
                item = w;
            }
            else
            {
                ArmorSO a = SMAssetsEditor.FindOrCreate<ArmorSO>(SMAssets.CraftingTemplates, file, null, false);
                a.SetArmorStats(d.armorSlot, d.defense, d.magicDefense, null);
                item = a;
            }
            item.SetGridSize(d.gridSize);
            EditorUtility.SetDirty(item);
            db.SetTemplate(d.id, item);
            made.Add(item);
        }
        db.MarkChanged();
        EditorUtility.SetDirty(db);
        AssetDatabase.SaveAssets();
        if (select && made.Count > 0)
        {
            Selection.objects = made.ToArray();
            EditorGUIUtility.PingObject(made[0]);
        }
        return made.Count;
    }
}

[CustomEditor(typeof(CraftDatabase))]
public class CraftDatabaseEditor : Editor
{
    private readonly List<string> errors = new List<string>();
    private readonly List<string> warnings = new List<string>();
    private bool showWarnings;

    public override void OnInspectorGUI()
    {
        var db = (CraftDatabase)target;
        errors.Clear();
        warnings.Clear();
        db.Validate(errors, warnings);
        CraftRules rules = db.Rules;
        EditorGUILayout.HelpBox($"{rules.Elements.Length} elements · {rules.Classes.Length} metal classes · {rules.Ores.Length} ores · {rules.Hides.Length} hides · " +
                                $"{rules.Woods.Length} woods · {rules.Designs.Length} designs{(db.extensions != null && db.extensions.Count > 0 ? $" (with {db.extensions.Count} extension(s))" : "")}.\n" +
                                "What a metal is follows from what it is made of (its classes); what an item is worth follows from how it was made.", MessageType.None);
        foreach (string e in errors) EditorGUILayout.HelpBox(e, MessageType.Error);
        if (warnings.Count > 0)
        {
            showWarnings = EditorGUILayout.Foldout(showWarnings, $"{warnings.Count} warning(s)", true);
            if (showWarnings)
                foreach (string w in warnings) EditorGUILayout.HelpBox(w, MessageType.Warning);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("Create Design Templates", "A weapon or armour asset per design: the attacks and models crafted items copy.")))
                CraftingEditorTools.CreateDesignTemplates(db, true);
            if (GUILayout.Button(new GUIContent("Create Stock Items", "Item assets for the stock metals, ores, hides, woods, fuels, supplies and agents.")))
                CraftingEditorTools.CreateStockItems(true);
            if (GUILayout.Button(new GUIContent("Add Missing Built-in", "Add the built-in metals, ores, hides, woods, supplies, patterns and designs this database does not have yet (by id). Nothing already here changes.")))
            {
                Undo.RecordObject(db, "Add Missing Built-in Crafting Content");
                int added = db.content.AddMissing(CraftDefaults.Content());
                db.MarkChanged();
                EditorUtility.SetDirty(db);
                EditorUtility.DisplayDialog("Crafting", added > 0 ? $"Added {added} built-in entries. Run Create Design Templates and Create Stock Items for the new ones." : "Nothing was missing.", "OK");
            }
            if (GUILayout.Button(new GUIContent("Reset To Built-in", "Replace the content with the built-in metals, ores, hides and designs. The simulation settings (Simulation) are kept.")) &&
                EditorUtility.DisplayDialog("Crafting", "Replace every element, class, ore, hide, wood, supply and design with the built-in content? Your simulation settings (the step, the heat, the timing bars, mastery, the hands' pace) are kept.", "Replace", "Cancel"))
            {
                Undo.RecordObject(db, "Reset Crafting Database");
                db.content = CraftDefaults.Content(); // the content only: the author's tuning of the simulation stays
                db.MarkChanged(); // the compiled rules follow at once (the counts and warnings above, Play Mode)
                EditorUtility.SetDirty(db);
            }
        }
        EditorGUILayout.Space(4);
        EditorGUI.BeginChangeCheck();
        DrawDefaultInspector();
        if (EditorGUI.EndChangeCheck())
            db.MarkChanged();
    }
}

[CustomEditor(typeof(CraftStation))]
public class CraftStationEditor : Editor
{
    private readonly List<string> errors = new List<string>();
    private readonly List<string> warnings = new List<string>();

    public override void OnInspectorGUI()
    {
        var s = (CraftStation)target;
        errors.Clear();
        warnings.Clear();
        s.Validate(errors, warnings);
        foreach (string e in errors) EditorGUILayout.HelpBox(e, MessageType.Error);
        foreach (string warning in warnings) EditorGUILayout.HelpBox(warning, MessageType.Warning);
        if (SimpleMovements.Setup.SetupUtil.TypeByName("GameNet.NetCraftStation") is Type net && s.GetComponent(net) == null)
        {
            EditorGUILayout.HelpBox("Multiplayer: the station has no NetCraftStation (and NetworkObject); in a network session only the host's player could work it.", MessageType.Info);
            if (GUILayout.Button("Make Networked"))
                CraftingEditorTools.MakeNetworked(s.gameObject);
        }
        DrawDefaultInspector();
        if (!Application.isPlaying)
            return;

        EditorGUILayout.Space(8);
        EditorGUILayout.LabelField("Live", EditorStyles.boldLabel);
        CraftWorkshop w = s.Workshop;
        if (w == null)
        {
            EditorGUILayout.LabelField("No workshop.");
            Repaint();
            return;
        }
        CraftRules rules = s.Rules;
        EditorGUILayout.LabelField("Time", $"{CraftText.Clock(w.Elapsed)} (step {w.Step}){(w.IsSuspended ? " · paused" : "")} · ambient {w.Ambient:0} °C");
        if (s.Has(CraftTools.Forge))
            EditorGUILayout.LabelField("Forge", $"{w.Forge.temperature:0} °C · fuel {w.Forge.fuel:0.0} · level {w.Forge.level:0.00} · air {w.Forge.air:0.00} · vent {w.Forge.damper:0.00}");
        if (s.Has(CraftTools.Furnace))
            EditorGUILayout.LabelField("Furnace", $"{w.Furnace.fire.temperature:0} °C · slag {w.Furnace.slag:0} g · bloom {w.Furnace.BloomMass:0} g · pool {w.Furnace.PoolMass:0} g");
        if (s.Has(CraftTools.Crucible))
            EditorGUILayout.LabelField("Crucible", $"{w.Crucible.temperature:0} °C · {w.Crucible.Mass:0} g · dross {w.Crucible.dross:0.0} · cover {w.Crucible.cover:0.00}");
        foreach (CraftPiece p in w.Pieces)
        {
            CraftPieceReport r = CraftEvaluator.Piece(rules, p);
            string what = p.kind == CraftPieceKind.Metal ? $"{p.Profile(rules).ClassName} · {p.MaxTemperature:0} °C · {r.BodyHardness:0}/{r.EdgeHardness:0} HV · {r.Mass:0} g"
                : p.kind == CraftPieceKind.Hide ? $"tannage {r.Tannage:0.00} · moisture {r.Moisture:0.00} · stiffness {r.Stiffness:0.00}"
                : p.kind == CraftPieceKind.Ore ? $"{p.ore.fragments.Count} fragments · {p.ore.Mass:0} g"
                : p.kind == CraftPieceKind.Assembly ? (p.assembly.finished ? "finished" : "being assembled") : p.kind.ToString();
            EditorGUILayout.LabelField($"  {p.id} ({p.location})", what);
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(w.IsSuspended ? "Resume" : "Pause"))
            {
                if (w.IsSuspended) w.Resume();
                else w.Suspend();
            }
            if (GUILayout.Button(new GUIContent("Copy State JSON", "The whole workshop as JSON (bug reports, tests).")))
                EditorGUIUtility.systemCopyBuffer = w.Capture().ToJson(true);
            if (GUILayout.Button("Clear"))
                s.ClearWorkshop();
        }
        Repaint();
    }
}
#endif
