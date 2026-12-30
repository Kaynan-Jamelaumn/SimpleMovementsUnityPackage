using System;
using System.Collections.Generic;
using System.Linq;
using SimpleMovements.Setup;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// What of the project's own systems stands in the houses: crafting stations and alchemist's cauldrons, card tables, animal pens,
/// fields and wells.
/// <para>A station, a pen and a field keep what is in them under an id. In the prefab every one has the same id, so each one placed in
/// a scene gets an id of its own here, by itself: soon after it was placed or copied, and at the latest when the scene is saved or
/// played.</para>
/// </summary>
[InitializeOnLoad]
public static class HouseStations
{
    /// <summary>Who has which id: when two have the same one, it stays with the one that had it first.</summary>
    private static readonly Dictionary<string, Component> owners = new Dictionary<string, Component>();
    private static bool soon;

    static HouseStations()
    {
        EditorApplication.hierarchyChanged += Soon;
        EditorSceneManager.sceneSaving += (scene, path) => GiveOwnIds();
        EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.ExitingEditMode) GiveOwnIds();
        };
    }

    private static void Soon()
    {
        if (soon || EditorApplication.isPlayingOrWillChangePlaymode) return;
        soon = true;
        EditorApplication.delayCall += () =>
        {
            soon = false;
            GiveOwnIds();
        };
    }

    // ------------------------------------------------------------------ what there is
    /// <summary>What stands in the house, one kind after the other.</summary>
    public static List<Component> In(HouseModel house) =>
        Own<CraftStation>(house).Cast<Component>().Concat(Own<AlchemyStation>(house)).Concat(Own<CardTable>(house)).Concat(Own<AnimalPen>(house)).Concat(Own<SoilField>(house)).Concat(Own<WaterSource>(house)).ToList();

    /// <summary>What came with the house: without the garden that was laid out to rent it.</summary>
    public static IEnumerable<T> Own<T>(HouseModel house) where T : Component => house.GetComponentsInChildren<T>(true).Where(c => c.GetComponentInParent<HouseRenting>(true) == null);

    /// <summary>What it is, in a word or two.</summary>
    public static string KindOf(Component c) => c is CraftStation ? "Crafting" : c is AlchemyStation ? "Alchemy" : c is CardTable ? "Card table" : c is AnimalPen ? "Animals" : c is SoilField ? "Field" : "Water";

    // ------------------------------------------------------------------ ids
    private static string IdField(Component c) => c is CraftStation || c is AlchemyStation ? "stationId" : c is AnimalPen ? "penId" : c is SoilField ? "fieldId" : null;

    /// <summary>The pack's own only: in one of its houses, or a station of the pack that stands by itself.</summary>
    private static bool Ours(Component c) => c.GetComponentInParent<HouseModel>(true) != null ? c.GetComponentInParent<HouseRenting>(true) == null : c.GetComponentInChildren<HouseDecoration>(true) != null;

    /// <summary>Gives every station, pen and field in the open scenes that still has the prefab's id, or the id of another one, an id of its own. Returns how many.</summary>
    public static int GiveOwnIds()
    {
        if (Application.isPlaying) return 0;
        var all = new List<Component>();
        all.AddRange(UnityVersionCompat.FindObjectsByType<CraftStation>(FindObjectsInactive.Include));
        all.AddRange(UnityVersionCompat.FindObjectsByType<AlchemyStation>(FindObjectsInactive.Include));
        all.AddRange(UnityVersionCompat.FindObjectsByType<AnimalPen>(FindObjectsInactive.Include));
        all.AddRange(UnityVersionCompat.FindObjectsByType<SoilField>(FindObjectsInactive.Include));
        all.RemoveAll(c => !InScene(c) || !Ours(c));
        int given = 0;
        foreach (Component c in all.OrderBy(c => IsOwner(c) ? 0 : 1).ToList())
        {
            var so = new SerializedObject(c);
            SerializedProperty id = so.FindProperty(IdField(c));
            if (id == null) continue;
            if (string.IsNullOrEmpty(id.stringValue) || id.stringValue == IdInPrefab(c) || (owners.TryGetValue(id.stringValue, out Component other) && other != null && other != c && InScene(other)))
            {
                string made = Guid.NewGuid().ToString("N");
                id.stringValue = c is CraftStation || c is AlchemyStation ? made : made.Substring(0, 12);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(c);
                if (!EditorApplication.isPlayingOrWillChangePlaymode) EditorSceneManager.MarkSceneDirty(c.gameObject.scene);
                given++;
            }
            owners[id.stringValue] = c;
        }
        return given;
    }

    private static bool InScene(Component c)
    {
        Scene scene = c.gameObject.scene;
        return scene.IsValid() && scene.isLoaded && !EditorSceneManager.IsPreviewScene(scene);
    }

    private static string IdOf(Component c) => new SerializedObject(c).FindProperty(IdField(c))?.stringValue;
    private static bool IsOwner(Component c) => owners.TryGetValue(IdOf(c) ?? "", out Component owner) && owner == c;

    private static string IdInPrefab(Component c)
    {
        Component made = PrefabUtility.GetCorrespondingObjectFromSource(c);
        return made == null ? null : IdOf(made);
    }

    // ------------------------------------------------------------------ multiplayer
    /// <summary>Is Fish-Net in the project?</summary>
    public static bool CanBeNetworked => SetupUtil.TypeByName("FishNet.Object.NetworkObject") != null;

    private static string NetName(Component c) => c is CraftStation ? "GameNet.NetCraftStation" : c is AlchemyStation ? "GameNet.NetAlchemyStation" : c is CardTable ? "GameNet.NetCardTable" : c is SoilField ? "GameNet.NetSoilField" : null;

    /// <summary>Does it lack what a network session needs? (Pens and wells need nothing of their own: NetAnimals looks after all animals.)</summary>
    public static bool IsOffline(Component c)
    {
        string name = NetName(c);
        Type net = name == null ? null : SetupUtil.TypeByName(name);
        return net != null && c.GetComponent(net) == null;
    }

    /// <summary>Gives them what a network session needs, with the project's own tools. Returns how many were changed.</summary>
    public static int MakeNetworked(IEnumerable<Component> all)
    {
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Make Them Work In Multiplayer");
        int step = Undo.GetCurrentGroup(), made = 0;
        foreach (Component c in all.Where(c => c != null && IsOffline(c)).ToList())
        {
            if (c is CraftStation) CraftingEditorTools.MakeNetworked(c.gameObject);
            else if (c is AlchemyStation) AlchemyEditorTools.MakeNetworked(c.gameObject);
            else if (c is CardTable) CardTableTools.MakeNetworked(c.gameObject);
            else if (c is SoilField field) AgricultureEditors.MakeNetworked(field);
            if (!IsOffline(c)) made++;
        }
        Undo.CollapseUndoOperations(step);
        return made;
    }

    [MenuItem(SMMenu.MedievalHouses + "Make Stations And Card Tables Work In Multiplayer", false, SMMenu.Order.MedievalHouses + 42)]
    private static void MakeNetworkedMenu()
    {
        if (!CanBeNetworked)
        {
            EditorUtility.DisplayDialog("Medieval Houses", "Fish-Net is not in the project: everything works offline as it is.", "OK");
            return;
        }
        List<Component> all = UnityVersionCompat.FindObjectsByType<HouseModel>(FindObjectsInactive.Include).Where(h => InScene(h)).SelectMany(In).ToList();
        int made = MakeNetworked(all);
        EditorUtility.DisplayDialog("Medieval Houses", $"{made} stations, card tables and fields in the houses of the open scenes were made ready for multiplayer; {all.Count(c => NetName(c) != null) - made} were ready before.", "OK");
    }

    [MenuItem(SMMenu.MedievalHouses + "Make Stations And Card Tables Work In Multiplayer", true)]
    private static bool MakeNetworkedValidate() => !Application.isPlaying;
}
