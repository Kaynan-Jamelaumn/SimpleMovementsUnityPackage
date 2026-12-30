using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Rents out the houses of the pack with the project's Housing system, in one go (House Model ▸ Renting, and World ▸ Medieval
/// Houses): the whole house as a property, each home of a row as a property of its own, or its rooms by the night as an inn with its
/// innkeeper. Every door gets a lock, every bed and chest works (where there is none, one is put in), a garden is laid out, and the
/// land is fitted between the neighbours (<see cref="HouseLand"/>). Where all of that is comes from <see cref="HousePlans"/>.
/// <para>All of it stands on a child "Renting" of the house and can be taken away again; each run is one step to undo.</para>
/// </summary>
public static class HouseRentingSetup
{
    private const string StepName = "Rent Out Houses";
    private const int IgnoreRaycast = 2; // the layer of the boxes over beds and chests that are part of a house: players' aim finds them, other rays do not
    private const float NightlyPrice = 20f;

    /// <summary>How to rent a house out. What is left empty is chosen as it suits each house.</summary>
    public sealed class Options
    {
        /// <summary>Empty: inns by the night, rows home by home, all others whole. A house without such homes or rooms is let whole.</summary>
        public HouseRenting.Letting? letting;
        /// <summary>Empty: behind the houses to live in, none at a barn, a chapel or a hall.</summary>
        public HouseRenting.GardenSide? garden;
        /// <summary>Metres along the house and away from it.</summary>
        public Vector2Int gardenSize = new Vector2Int(8, 6);
        /// <summary>A bed and a chest for a home that has none. Empty: only for houses to live in. (Rooms by the night always get theirs.)</summary>
        public bool? furnish;
        /// <summary>The part of the city, one of the Housing Settings' districts. Empty: "City", or the first there is.</summary>
        public string district = "";
        /// <summary>The names of the rooms to let by the night. Null: all that are meant to sleep in.</summary>
        public ICollection<string> rooms;
    }

    // ================================================================== what is possible
    /// <summary>Why the house cannot be rented out, or null when it can.</summary>
    public static string WhyNot(HouseModel house)
    {
        if (EditorUtility.IsPersistent(house) || EditorSceneManager.IsPreviewScene(house.gameObject.scene))
            return "Houses are rented out in the scene, not in the prefab: every copy needs ids of its own.";
        if (HousePlans.Of(house) == null) return "This is not one of the pack's houses.";
        if (HousePlans.IsClosed(house)) return "The doors of this version do not open. Use the house without \"_Closed\" to rent it out.";
        Component owner = house.GetComponentInParent<Property>(true);
        if (owner == null) owner = house.GetComponentInParent<Inn>(true);
        if (owner != null) return $"This house belongs to '{owner.name}', which was made by hand.";
        foreach (Property p in HousingSceneObjects.Cached().properties)
            if (p != null && p.GetComponentInParent<HouseRenting>(true) == null && (p.parts.Contains(house.gameObject) || p.doors.Any(d => d != null && d.transform.IsChildOf(house.transform))))
                return $"This house belongs to '{p.DisplayName}', which was made by hand.";
        return null;
    }

    /// <summary>What of the house can be let.</summary>
    public static bool Offers(HousePlans.Plan plan, HouseRenting.Letting letting) =>
        letting == HouseRenting.Letting.WholeHouse || (letting == HouseRenting.Letting.EachHome ? plan.homes.Length > 0 : plan.rooms.Length > 0);

    /// <summary>How the house is let unless one chooses otherwise.</summary>
    public static HouseRenting.Letting Usual(HousePlans.Plan plan) =>
        plan.letAs == "homes" ? HouseRenting.Letting.EachHome : plan.letAs == "rooms" ? HouseRenting.Letting.RoomsByTheNight : HouseRenting.Letting.WholeHouse;

    /// <summary>The Housing Settings' districts.</summary>
    public static List<string> Districts() => HousingSettings.Instance.DistrictNames();

    private static string District(string wanted)
    {
        if (!string.IsNullOrWhiteSpace(wanted)) return wanted;
        List<string> all = Districts();
        return all.Count == 0 || all.Contains("City") ? "City" : all[0];
    }

    // ================================================================== renting out
    /// <summary>Rents these houses out; those that cannot be, or are already, are left as they are. One step to undo. Returns what was made.</summary>
    public static List<HouseRenting> RentOut(IEnumerable<HouseModel> houses, Options options)
    {
        var made = new List<HouseRenting>();
        List<string> notes = new List<string>(), hints = new List<string>();
        Object[] selected = Selection.objects;
        int step = Begin(StepName);
        List<HouseModel> all = houses.Where(h => h != null).Distinct().ToList();
        try
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (all.Count > 5) EditorUtility.DisplayProgressBar(StepName, all[i].name, (float)i / all.Count);
                if (RentingOf(all[i]) != null) continue;
                string why = WhyNot(all[i]);
                if (why == null) made.Add(Make(all[i], HousePlans.Of(all[i]), options, notes));
                else notes.Add($"'{all[i].name}' was left out. {why}");
            }
            if (all.Count > 5) EditorUtility.DisplayProgressBar(StepName, "Land and gardens", 1f);
            HouseLand.Fit(made, true, notes, hints);
            foreach (HouseRenting renting in made)
                foreach (KeyValuePair<MessageType, string> c in Check(renting))
                    if (c.Key == MessageType.Info) hints.Add(c.Value);
                    else notes.Add($"'{renting.House.name}': {c.Value}");
            if (made.Any(r => r.homes.Count > 0) && HousingSceneObjects.Open().realtors.Count == 0) hints.Add("Nobody lets the houses yet: House Model ▸ Renting makes a Realtor for you.");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
            Selection.objects = selected; // making an innkeeper selects it
            Undo.CollapseUndoOperations(step);
        }
        Tell(made.Count == 0 ? "No house was rented out." : $"Rented out: {string.Join("; ", made.Select(Name))}.", notes, hints, made.FirstOrDefault());
        return made;
    }

    /// <summary>What House Model made to rent the house out, or null.</summary>
    public static HouseRenting RentingOf(HouseModel house) => house.GetComponentInChildren<HouseRenting>(true);

    private static HouseRenting Make(HouseModel house, HousePlans.Plan plan, Options options, List<string> notes)
    {
        HouseRenting.Letting letting = options.letting ?? Usual(plan);
        if (!Offers(plan, letting)) letting = HouseRenting.Letting.WholeHouse;
        List<HousePlans.Room> rooms = plan.rooms.Where(r => options.rooms == null ? r.sleep : options.rooms.Contains(r.name)).ToList();
        if (letting == HouseRenting.Letting.RoomsByTheNight && rooms.Count == 0) rooms = plan.rooms.ToList();

        var root = new GameObject("Renting");
        root.transform.SetParent(house.transform, false);
        Vector3 scale = house.transform.lossyScale; // what is let is measured in metres, however big the house was made
        root.transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z);
        HouseRenting renting = root.AddComponent<HouseRenting>();
        renting.letting = letting;
        renting.gardenSide = letting == HouseRenting.Letting.RoomsByTheNight ? HouseRenting.GardenSide.None : options.garden ?? (plan.lives && !HouseStations.Own<SoilField>(house).Any() ? HouseRenting.GardenSide.Behind : HouseRenting.GardenSide.None);
        renting.gardenSize = Vector2Int.Max(options.gardenSize, new Vector2Int(2, 2));
        Undo.RegisterCreatedObjectUndo(root, StepName);

        Dictionary<string, LockableDoor> locks = Lock(house, renting);
        var keeps = new Dictionary<string, LockableDoor>(); // window -> the door it keeps to
        string district = District(options.district);
        bool furnish = options.furnish ?? plan.lives;
        if (letting == HouseRenting.Letting.WholeHouse)
        {
            // All doors but those that stay open to everyone: one that was added to the house by hand too.
            List<LockableDoor> doors = plan.whole.doors.Where(locks.ContainsKey).Concat(locks.Keys.Except(plan.whole.doors).Except(plan.whole.open)).Select(path => locks[path]).ToList();
            MakeProperty(renting, house, plan, plan.whole, -1, FreeName(plan.title, false), plan.about, doors, district, furnish, notes);
            foreach (HouseWindow w in house.GetComponentsInChildren<HouseWindow>(true)) keeps[PathOf(w.transform, house)] = doors.FirstOrDefault();
        }
        else if (letting == HouseRenting.Letting.EachHome)
            for (int i = 0; i < plan.homes.Length; i++)
            {
                HousePlans.Home home = plan.homes[i];
                List<LockableDoor> doors = Doors(home.doors, locks, house, notes);
                MakeProperty(renting, house, plan, home, i, FreeName(plan.homeTitle, true), plan.homeAbout, doors, district, furnish, notes);
                foreach (string w in home.windows) keeps[w] = doors.FirstOrDefault();
            }
        else
            MakeInn(renting, house, plan, rooms, locks, keeps, district, notes);

        foreach (HouseWindow w in house.GetComponentsInChildren<HouseWindow>(true))
            renting.windows.Add(new HouseRenting.Guarded { window = w, door = keeps.TryGetValue(PathOf(w.transform, house), out LockableDoor door) ? door : null });
        EditorUtility.SetDirty(renting);
        return renting;
    }

    // ------------------------------------------------------------------ doors
    /// <summary>
    /// Gives every door of the house a lock (one that no place lists stays open to everyone, but online its state is shown to all).
    /// Returns them by their paths below the house.
    /// </summary>
    private static Dictionary<string, LockableDoor> Lock(HouseModel house, HouseRenting renting)
    {
        var locks = new Dictionary<string, LockableDoor>();
        foreach (DoorController door in house.GetComponentsInChildren<DoorController>(true))
        {
            LockableDoor l = door.GetComponent<LockableDoor>();
            if (l == null)
            {
                l = Undo.AddComponent<LockableDoor>(door.gameObject);
                var so = new SerializedObject(l);
                so.FindProperty("displayName").stringValue = door.transform.parent != null ? door.transform.parent.name : door.name;
                so.FindProperty("door").objectReferenceValue = door;
                so.ApplyModifiedPropertiesWithoutUndo();
                _ = l.DoorId; // its id, made on first use
                renting.locks.Add(l);
            }
            locks[PathOf(door.transform, house)] = l;
        }
        return locks;
    }

    private static string PathOf(Transform part, HouseModel house) => AnimationUtility.CalculateTransformPath(part, house.transform);

    /// <summary>The locks at these paths, ready to keep strangers out: the doors work and are shut.</summary>
    private static List<LockableDoor> Doors(IEnumerable<string> paths, Dictionary<string, LockableDoor> locks, HouseModel house, List<string> notes)
    {
        var doors = new List<LockableDoor>();
        foreach (string path in paths)
            if (locks.TryGetValue(path, out LockableDoor door)) doors.Add(door);
            else notes.Add($"'{house.name}' has no door '{path}' any more.");
        return doors;
    }

    private static void Shut(IEnumerable<LockableDoor> doors, HouseModel house, List<string> notes)
    {
        bool on = false;
        foreach (LockableDoor l in doors)
        {
            DoorController door = l.GetComponent<DoorController>();
            if (door == null) continue;
            foreach (Behaviour part in HouseModel.PartsOf(door))
            {
                on |= !part.enabled;
                HouseModelEditor.Enable(part, true);
            }
            if (door.IsOpen) HouseModelEditor.SetOpen(door, false);
        }
        if (on) notes.Add($"The doors of '{house.name}' work again: a tenant has to get in.");
    }

    // ------------------------------------------------------------------ a house or a home
    private static void MakeProperty(HouseRenting renting, HouseModel house, HousePlans.Plan plan, HousePlans.Home home, int number, string name, string about, List<LockableDoor> doors, string district,
        bool furnish, List<string> notes)
    {
        List<Vector2> outline = HousePlans.Points(home.outline);
        Vector2 middle = HousingGeometry.Bounds(outline).center;
        Property p = Child(renting, renting.transform, name).AddComponent<Property>();
        p.transform.SetPositionAndRotation(house.transform.TransformPoint(middle.x, plan.lift, middle.y), Upright(house.transform));
        p.displayName = name;
        p.description = about;
        p.district = district;
        p.quality = plan.quality;
        p.floors = home.floors;
        p.floorHeight = Mathf.Max(1.5f, home.storey * Mathf.Abs(house.transform.lossyScale.y));
        p.house = OnGround(outline, house, p.Local);
        p.land = new List<Vector2>(p.house); // House Land gives it more
        p.parts.Add(house.gameObject);
        p.doors.AddRange(doors);
        Shut(doors, house, notes);
        Furnish(renting, p.transform, house, home.beds, home.chests, furnish, notes);
        if (number < 0) // the fields and the animals' pens of a farm go with it
        {
            p.gardens.AddRange(HouseStations.Own<SoilField>(house));
            p.pens.AddRange(HouseStations.Own<AnimalPen>(house));
        }
        p.Collect();
        _ = p.PropertyId; // its id, made on first use
        EditorUtility.SetDirty(p);
        renting.homes.Add(new HouseRenting.Home { property = p, number = number });
    }

    // ------------------------------------------------------------------ rooms by the night
    private static void MakeInn(HouseRenting renting, HouseModel house, HousePlans.Plan plan, List<HousePlans.Room> rooms, Dictionary<string, LockableDoor> locks, Dictionary<string, LockableDoor> keeps,
        string district, List<string> notes)
    {
        List<Vector2> outline = HousePlans.Points(plan.inn.Length > 0 ? plan.inn : plan.whole.outline);
        Vector2 middle = HousingGeometry.Bounds(outline).center;
        string name = FreeName(plan.title, false);
        Inn inn = Child(renting, renting.transform, name).AddComponent<Inn>();
        inn.transform.SetPositionAndRotation(house.transform.TransformPoint(middle.x, 0f, middle.y), Upright(house.transform));
        inn.displayName = name;
        inn.district = district;
        inn.nightlyPrice = Mathf.Max(1, Mathf.RoundToInt(NightlyPrice * plan.quality));
        inn.area = OnGround(outline, house, inn.Local);
        foreach (HousePlans.Room r in rooms)
        {
            List<Vector2> floor = HousePlans.Points(r.outline);
            middle = HousingGeometry.Bounds(floor).center;
            InnRoom room = Child(renting, inn.transform, r.name).AddComponent<InnRoom>();
            room.transform.SetPositionAndRotation(house.transform.TransformPoint(middle.x, r.y, middle.y), Upright(house.transform));
            room.displayName = r.name;
            room.area = OnGround(floor, house, room.Local);
            room.quality = Mathf.Clamp(Mathf.Round(HousingGeometry.Area(room.area) / 12f * 4f) / 4f, 1f, 2.5f); // 12 m² is an ordinary room
            List<LockableDoor> doors = Doors(r.doors, locks, house, notes);
            room.doors.AddRange(doors);
            Shut(doors, house, notes);
            Furnish(renting, room.transform, house, r.beds, r.chests, true, notes);
            room.Collect();
            _ = room.RoomId;
            EditorUtility.SetDirty(room);
            foreach (string w in r.windows) keeps[w] = doors.FirstOrDefault();
        }
        inn.Collect();
        _ = inn.InnId;
        EditorUtility.SetDirty(inn);
        renting.inn = inn;

        if (plan.keeper.Length < 4) return;
        Innkeeper keeper = HousingEditors.CreateInnkeeper(inn);
        if (keeper == null) return;
        Undo.SetTransformParent(keeper.transform, inn.transform, StepName);
        float turn = plan.keeper[3] * Mathf.Deg2Rad;
        keeper.transform.SetPositionAndRotation(house.transform.TransformPoint(plan.keeper[0], plan.keeper[1], plan.keeper[2]), Facing(house.transform, new Vector3(Mathf.Sin(turn), 0f, Mathf.Cos(turn))));
        renting.made.AddRange(keeper.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject));
    }

    // ------------------------------------------------------------------ beds and chests
    /// <summary>
    /// Makes the beds and chests of a home or a room usable: over those that are part of the house's model an invisible box with a
    /// Sleep Spot or a Storage is put, and where there is none (and <paramref name="add"/>), one of the pack's stands afterwards.
    /// </summary>
    private static void Furnish(HouseRenting renting, Transform place, HouseModel house, HousePlans.Spot[] beds, HousePlans.Spot[] chests, bool add, List<string> notes)
    {
        int n = 0;
        foreach (HousePlans.Spot s in beds)
        {
            if (!s.made && !add) continue;
            bool forTwo = s.w > 1.4f;
            GameObject bed = s.made ? Box(renting, place, house, s, 1.2f) : Furniture(renting, place, house, s, forTwo ? "Bed_Double" : "Bed_Single", 0.045f, notes);
            if (bed == null) continue;
            bed.name = ++n == 1 ? "Bed" : $"Bed {n}";
            if (bed.TryGetComponent(out SleepSpot _)) continue;
            var so = new SerializedObject(bed.AddComponent<SleepSpot>());
            so.FindProperty("displayName").stringValue = "Bed";
            so.FindProperty("capacity").intValue = forTwo ? 2 : 1;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
        n = 0;
        foreach (HousePlans.Spot s in chests)
        {
            if (!s.made && !add) continue;
            GameObject chest = s.made ? Box(renting, place, house, s, 1.05f) : Furniture(renting, place, house, s, "Chest", 0.015f, notes);
            if (chest == null) continue;
            chest.name = ++n == 1 ? "Chest" : $"Chest {n}";
            if (chest.TryGetComponent(out Storage _)) continue;
            Storage storage = chest.AddComponent<Storage>();
            storage.name = "Chest"; // the title of its window
            storage.size = 16;
        }
    }

    /// <summary>
    /// An invisible box over a bed or a chest that is part of the house's model. It is higher than the furniture: a player sees its
    /// upper part from everywhere around, past pillows and boards.
    /// </summary>
    private static GameObject Box(HouseRenting renting, Transform place, HouseModel house, HousePlans.Spot s, float high)
    {
        GameObject go = Child(renting, place, "Box");
        go.layer = IgnoreRaycast;
        Vector3 size = Put(go.transform, house, s, s.d * 0.5f);
        BoxCollider box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = Vector3.Scale(size, new Vector3(s.w, high, s.d));
        box.center = new Vector3(0f, box.size.y * 0.5f, 0f);
        return go;
    }

    /// <summary>One of the pack's beds or chests, its back at the wall. <paramref name="behind"/>: how much deeper than its place it is.</summary>
    private static GameObject Furniture(HouseRenting renting, Transform place, HouseModel house, HousePlans.Spot s, string prefab, float behind, List<string> notes)
    {
        string path = $"{MedievalHousesSetup.Folder()}/Furniture/{prefab}.prefab";
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = asset == null ? null : PrefabUtility.InstantiatePrefab(asset, place) as GameObject;
        if (go == null)
        {
            if (!notes.Contains($"{path} is missing: copy the pack again.")) notes.Add($"{path} is missing: copy the pack again.");
            return null;
        }
        renting.made.Add(go);
        go.transform.localScale = Put(go.transform, house, s, s.d * 0.5f + behind);
        return go;
    }

    /// <summary>
    /// Stands a thing at its place in the house: its back (+Z) to the wall, its middle <paramref name="fromWall"/> metres before it.
    /// Returns how much bigger than life the house is along the thing's own axes.
    /// </summary>
    private static Vector3 Put(Transform thing, HouseModel house, HousePlans.Spot s, float fromWall)
    {
        float yaw = s.yaw * Mathf.Deg2Rad;
        Vector3 back = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)), aside = new Vector3(back.z, 0f, -back.x);
        thing.SetPositionAndRotation(house.transform.TransformPoint(new Vector3(s.x, s.y, s.z) - back * fromWall), Facing(house.transform, back));
        return new Vector3(house.transform.TransformVector(aside).magnitude, house.transform.TransformVector(Vector3.up).magnitude, house.transform.TransformVector(back).magnitude);
    }

    // ------------------------------------------------------------------ helpers
    private static GameObject Child(HouseRenting renting, Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        renting.made.Add(go);
        return go;
    }

    /// <summary>The direction something looks in that looks along <paramref name="own"/> in the house: only turned, never tilted.</summary>
    private static Quaternion Facing(Transform house, Vector3 own)
    {
        Vector3 to = house.TransformVector(own);
        return Quaternion.Euler(0f, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, 0f);
    }

    private static Quaternion Upright(Transform house) => Facing(house, Vector3.forward);

    private static List<Vector2> OnGround(IEnumerable<Vector2> own, HouseModel house, Func<Vector3, Vector2> local) => own.Select(p => local(house.transform.TransformPoint(p.x, 0f, p.y))).ToList();

    /// <summary>The name, or the name and a number when another place has it already (or always: "Row house 1", "Row house 2").</summary>
    private static string FreeName(string name, bool always)
    {
        HousingSceneObjects scene = HousingSceneObjects.Open();
        var taken = new HashSet<string>(scene.properties.Select(p => p.displayName).Concat(scene.inns.Select(i => i.displayName)));
        if (!always && !taken.Contains(name)) return name;
        for (int i = always ? 1 : 2; ; i++)
            if (!taken.Contains($"{name} {i}")) return $"{name} {i}";
    }

    private static string Name(HouseRenting renting) =>
        renting.inn != null ? $"'{renting.inn.DisplayName}' ({renting.inn.rooms.Count} room{(renting.inn.rooms.Count == 1 ? "" : "s")} by the night)" :
            string.Join(", ", renting.homes.Where(h => h.property != null).Select(h => $"'{h.property.DisplayName}'"));

    private static int Begin(string name)
    {
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName(name);
        return Undo.GetCurrentGroup();
    }

    private static void Tell(string what, List<string> notes, List<string> hints, Object about)
    {
        string text = $"[Medieval Houses] {what}" + string.Concat(notes.Concat(hints).Distinct().Select(n => "\n• " + n));
        if (notes.Count > 0) Debug.LogWarning(text, about);
        else Debug.Log(text, about);
    }

    // ================================================================== changing it
    /// <summary>
    /// Fits the land (and the garden) again, after a house was moved or got a new neighbour. <paramref name="gardens"/>: gardens that
    /// were changed by hand are laid out anew too. One step to undo.
    /// </summary>
    public static void FitAgain(ICollection<HouseRenting> which, bool gardens)
    {
        List<string> notes = new List<string>(), hints = new List<string>();
        int step = Begin("Fit Land");
        HouseLand.Fit(which, gardens, notes, hints);
        Undo.CollapseUndoOperations(step);
        if (notes.Count + hints.Count > 0) Tell("The land was fitted again.", notes, hints, which.FirstOrDefault());
    }

    /// <summary>
    /// Takes away all that was made to rent the house out: the places with their beds and chests, the garden, the innkeeper and the
    /// locks. What was put among them by hand stays with the house. One step to undo.
    /// </summary>
    public static void TakeAway(IEnumerable<HouseRenting> which)
    {
        int step = Begin("Stop Renting Out");
        var notes = new List<string>();
        foreach (HouseRenting renting in which.Where(r => r != null).ToList())
        {
            HouseModel house = renting.House;
            var ours = new HashSet<GameObject>(renting.made.Where(g => g != null));
            foreach (Transform t in Strangers(renting.transform, ours))
            {
                Undo.SetTransformParent(t, house.transform, "Stop Renting Out");
                notes.Add($"'{t.name}' was put there by hand: it stands under '{house.name}' now.");
            }
            foreach (LockableDoor door in renting.locks)
                if (door != null && !ListedElsewhere(door, renting)) Undo.DestroyObjectImmediate(door);
            notes.Insert(0, $"'{house.name}' is not rented out any more.");
            Undo.DestroyObjectImmediate(renting.gameObject);
        }
        Undo.CollapseUndoOperations(step);
        Debug.Log("[Medieval Houses] " + string.Join("\n• ", notes));
    }

    /// <summary>What lies among the things this tool made without being one of them - and an innkeeper who was given a body or more by hand.</summary>
    private static List<Transform> Strangers(Transform at, HashSet<GameObject> ours)
    {
        var found = new List<Transform>();
        foreach (Transform child in at)
            if (!ours.Contains(child.gameObject) || (child.GetComponent<Innkeeper>() != null && Strangers(child, ours).Count > 0)) found.Add(child);
            else found.AddRange(Strangers(child, ours));
        return found;
    }

    private static bool ListedElsewhere(LockableDoor door, HouseRenting renting)
    {
        HousingSceneObjects scene = HousingSceneObjects.Open();
        return scene.properties.Any(p => p != null && !p.transform.IsChildOf(renting.transform) && p.doors.Contains(door)) ||
               scene.rooms.Any(r => r != null && !r.transform.IsChildOf(renting.transform) && r.doors.Contains(door));
    }

    // ================================================================== copies
    /// <summary>Another house in the open scenes whose places have the same ids: one of the two was copied from the other. Else null.</summary>
    public static HouseModel CopyOf(HouseRenting renting)
    {
        HousingSceneObjects scene = HousingSceneObjects.Cached();
        foreach (HouseRenting.Home home in renting.homes)
            foreach (Property p in scene.properties)
                if (p != null && home.property != null && p != home.property && p.PropertyId == home.property.PropertyId) return p.GetComponentInParent<HouseModel>(true);
        foreach (Inn inn in scene.inns)
            if (inn != null && renting.inn != null && inn != renting.inn && inn.InnId == renting.inn.InnId) return inn.GetComponentInParent<HouseModel>(true);
        return null;
    }

    /// <summary>Gives the places of a copied house, their chests, doors and gardens ids (and names) of their own. One step to undo.</summary>
    public static void GiveOwnIds(HouseRenting renting)
    {
        int step = Begin("Give Own Ids");
        foreach (HouseRenting.Home home in renting.homes)
        {
            Property p = home.property;
            if (p == null) continue;
            HousingValidation.RenewIds(p);
            foreach (SoilField field in HousingEditors.GardensOf(p)) HousingValidation.NewId(field, "fieldId");
            foreach (AnimalPen pen in HousingEditors.PensOf(p)) HousingValidation.NewId(pen, "penId");
            Undo.RecordObject(p, "Give Own Ids");
            p.displayName = OwnName(p.displayName);
            EditorUtility.SetDirty(p);
        }
        if (renting.inn != null)
        {
            HousingValidation.RenewIds(renting.inn);
            Undo.RecordObject(renting.inn, "Give Own Ids");
            renting.inn.displayName = OwnName(renting.inn.displayName);
            EditorUtility.SetDirty(renting.inn);
        }
        List<LockableDoor> doors = HousingSceneObjects.Open().doors;
        foreach (LockableDoor door in renting.House.GetComponentsInChildren<LockableDoor>(true))
            if (doors.Any(d => d != null && d != door && d.DoorId == door.DoorId)) HousingValidation.NewId(door, "doorId");
        List<string> notes = new List<string>(), hints = new List<string>();
        HouseLand.Fit(new[] { renting }, false, notes, hints); // it stands beside other houses now
        Undo.CollapseUndoOperations(step);
        if (notes.Count + hints.Count > 0) Tell($"{Name(renting)} has ids of its own.", notes, hints, renting);
    }

    /// <summary>"Bakery" -> "Bakery 2", "Row house 3" -> "Row house 4": the next name that nobody has.</summary>
    private static string OwnName(string name)
    {
        string bare = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd();
        return FreeName(bare.Length == 0 ? name : bare, bare.Length < name.Length);
    }

    // ================================================================== checking
    /// <summary>What the Housing system's own checks (and a few of ours) say of what is let here: errors, warnings and hints.</summary>
    public static List<KeyValuePair<MessageType, string>> Check(HouseRenting renting)
    {
        var found = new List<KeyValuePair<MessageType, string>>();
        List<string> errors = new List<string>(), warnings = new List<string>(), hints = new List<string>();
        HouseModel house = renting.House;
        foreach (HouseRenting.Home home in renting.homes)
        {
            Property p = home.property;
            if (p == null)
            {
                errors.Add("One of its properties was deleted: stop renting the house out, then rent it out again.");
                continue;
            }
            HousingValidation.CheckProperty(p, errors, warnings);
            HousingOverlaps over = HousingValidation.OverlapsOf(p);
            errors.AddRange(over.errors);
            warnings.AddRange(over.warnings);
        }
        if (renting.inn != null)
        {
            HousingValidation.CheckInn(renting.inn, errors, warnings);
            HousingOverlaps over = HousingValidation.OverlapsOf(renting.inn);
            errors.AddRange(over.errors);
            warnings.AddRange(over.warnings);
            if (!HousingSceneObjects.Open().innkeepers.Any(k => k != null && k.InnServed == renting.inn)) warnings.Add("The inn has no innkeeper: nobody lets its rooms.");
            float storey = LowestStorey(renting.inn);
            if (storey < InnRoom.StoreyHeight) errors.Insert(0, $"The house was scaled so low that its storeys are only {storey:0.00} m apart, and below {InnRoom.StoreyHeight:0.00} m the Housing system takes rooms above each other for one. Make it taller again (Scale Y), or let the whole house instead.");
        }
        IEnumerable<LockableDoor> listed = renting.homes.Where(h => h.property != null).SelectMany(h => h.property.doors).Concat(renting.inn == null ? new List<LockableDoor>() : renting.inn.rooms.Where(r => r != null).SelectMany(r => r.doors));
        foreach (LockableDoor door in listed.Where(d => d != null && d.transform.IsChildOf(house.transform)).Distinct())
            if (!door.enabled || !door.gameObject.activeInHierarchy || (door.TryGetComponent(out DoorController c) && !c.enabled)) warnings.Add($"The {door.DisplayName} does not work (see Doors above): a tenant cannot open it.");
            else if (door.IsOpen) warnings.Add($"The {door.DisplayName} stands open from the start: strangers can walk in.");
        if (Vector3.Angle(house.transform.up, Vector3.up) > 2f) warnings.Add("The house leans: homes and land are measured as if it stood upright.");
        string city = AgricultureEditors.CitySceneName();
        if (!string.IsNullOrEmpty(city) && house.gameObject.scene.name != city)
            hints.Add($"This scene is not the city ('{city}'): places to let belong there. The other scenes of the hub world are made again every cycle.");
        found.AddRange(errors.Distinct().Select(m => new KeyValuePair<MessageType, string>(MessageType.Error, m)));
        found.AddRange(warnings.Distinct().Select(m => new KeyValuePair<MessageType, string>(MessageType.Warning, m)));
        found.AddRange(hints.Select(m => new KeyValuePair<MessageType, string>(MessageType.Info, m)));
        return found;
    }

    /// <summary>The least height between two rooms that lie above each other; endless when there are none.</summary>
    private static float LowestStorey(Inn inn)
    {
        float least = float.PositiveInfinity;
        List<InnRoom> rooms = inn.rooms.Where(r => r != null).ToList();
        for (int i = 1; i < rooms.Count; i++)
            for (int j = 0; j < i; j++)
            {
                float apart = Mathf.Abs(rooms[i].transform.position.y - rooms[j].transform.position.y);
                if (apart > 1f && apart < least && HousingGeometry.Overlap(rooms[i].AreaWorld(), rooms[j].AreaWorld())) least = apart;
            }
        return least;
    }

    // ================================================================== menu
    [MenuItem(SMMenu.MedievalHouses + "Rent Out Selected Houses", false, SMMenu.Order.MedievalHouses + 40)]
    private static void RentOutMenu() => RentOut(Selected(), new Options());

    [MenuItem(SMMenu.MedievalHouses + "Rent Out Selected Houses", true)]
    private static bool RentOutValidate() => !Application.isPlaying && Selected().Any(h => RentingOf(h) == null);

    [MenuItem(SMMenu.MedievalHouses + "Stop Renting Out Selected Houses", false, SMMenu.Order.MedievalHouses + 41)]
    private static void TakeAwayMenu() => TakeAway(Selected().Select(RentingOf));

    [MenuItem(SMMenu.MedievalHouses + "Stop Renting Out Selected Houses", true)]
    private static bool TakeAwayValidate() => !Application.isPlaying && Selected().Any(h => RentingOf(h) != null);

    /// <summary>The houses selected in the scene, those below selected objects too.</summary>
    private static List<HouseModel> Selected() =>
        Selection.gameObjects.Where(g => g != null && !EditorUtility.IsPersistent(g)).SelectMany(g => g.GetComponentsInParent<HouseModel>(true).Concat(g.GetComponentsInChildren<HouseModel>(true))).Distinct().ToList();
}
