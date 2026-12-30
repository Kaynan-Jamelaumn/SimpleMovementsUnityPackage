using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// "Renting" in the inspector of a <see cref="HouseModel"/>: rents the house out with one button (<see cref="HouseRentingSetup"/>),
/// shows what is let and what the Housing system's checks say of it, and takes it all away again. For several houses at once too.
/// </summary>
public sealed class HouseRentingSection
{
    private const double CheckEvery = 1.0; // seconds
    private static bool show = true;
    private static Vector2Int gardenSize = new Vector2Int(8, 6);
    private static string district = "";

    // What was chosen for the houses shown. Empty: as it suits each house.
    private HouseRenting.Letting? letting;
    private HouseRenting.GardenSide? garden;
    private bool? furnish;
    private readonly HashSet<string> rooms = new HashSet<string>();
    private bool roomsChosen;

    // What is known of them, looked up again once a second.
    private double next;
    private List<HouseModel> free = new List<HouseModel>();
    private List<HouseRenting> let = new List<HouseRenting>();
    private string whyNot;
    private HouseModel copyOf;
    private bool noRealtor, offlineGarden;
    private List<KeyValuePair<MessageType, string>> checks = new List<KeyValuePair<MessageType, string>>();
    private Action repaint;

    public void Draw(List<HouseModel> houses, Action repaint)
    {
        this.repaint = repaint;
        // Only on Layout: the number of lines must not change between Layout and Repaint.
        if (Event.current.type == EventType.Layout && EditorApplication.timeSinceStartup >= next) LookAt(houses);
        EditorGUILayout.Space();
        string title = houses.Count == 1 ? (let.Count == 1 ? "Renting (rented out)" : "Renting") : $"Renting ({let.Count} of {houses.Count} rented out)";
        show = EditorGUILayout.Foldout(show, title, true, EditorStyles.foldoutHeader);
        if (!show) return;
        if (Application.isPlaying)
        {
            EditorGUILayout.HelpBox("Houses are rented out while the game does not run.", MessageType.None);
            return;
        }
        if (let.Count == 1 && houses.Count == 1) RentedOut(let[0]);
        else if (let.Count > 0) RentedOut();
        if (free.Count > 0) RentOut(houses.Count > 1);
        else if (whyNot != null) EditorGUILayout.HelpBox(whyNot, MessageType.Info);
    }

    private void LookAt(List<HouseModel> houses)
    {
        next = EditorApplication.timeSinceStartup + CheckEvery;
        let = houses.Select(HouseRentingSetup.RentingOf).Where(r => r != null).ToList();
        free.Clear();
        whyNot = null;
        foreach (HouseModel house in houses.Where(h => HouseRentingSetup.RentingOf(h) == null))
        {
            string why = HouseRentingSetup.WhyNot(house);
            if (why == null) free.Add(house);
            else whyNot ??= why;
        }
        checks.Clear();
        copyOf = null;
        noRealtor = offlineGarden = false;
        if (let.Count != 1 || houses.Count != 1 || !show || Application.isPlaying) return;
        HouseRenting renting = let[0];
        if (EditorUtility.IsPersistent(renting)) return;
        copyOf = HouseRentingSetup.CopyOf(renting);
        checks = HouseRentingSetup.Check(renting);
        noRealtor = renting.homes.Count > 0 && HousingSceneObjects.Cached().realtors.Count == 0;
        offlineGarden = NetworkedField != typeof(void) && Gardens(renting).Any(g => g.GetComponent(NetworkedField) == null);
    }

    private static IEnumerable<SoilField> Gardens(HouseRenting renting) => renting.homes.Where(h => h.property != null).SelectMany(h => HousingEditors.GardensOf(h.property));

    /// <summary>The part that lets players work a garden online, when Fish-Net is in the project (else void).</summary>
    private static Type NetworkedField => networkedField ??= Type.GetType("GameNet.NetSoilField, Assembly-CSharp") ?? typeof(void);
    private static Type networkedField;

    /// <summary>Runs it after the inspector is drawn: it makes and takes away objects, and may ask something.</summary>
    private void Do(Action action)
    {
        EditorApplication.delayCall += () =>
        {
            action();
            HousingSceneObjects.Forget(); // what it remembers of the scene is a moment old
            next = 0;
            repaint?.Invoke();
        };
    }

    // ------------------------------------------------------------------ not rented out yet
    private void RentOut(bool several)
    {
        HousePlans.Plan plan = several ? null : HousePlans.Of(free[0]);
        List<HouseRenting.Letting> lettings = ((HouseRenting.Letting[])Enum.GetValues(typeof(HouseRenting.Letting))).Where(l => free.Any(h => HouseRentingSetup.Offers(HousePlans.Of(h), l))).ToList();
        letting = Choice("What To Let", "The whole house, each home of a row, or rooms by the night (an inn with its innkeeper).", letting, lettings, plan == null ? (HouseRenting.Letting?)null : HouseRentingSetup.Usual(plan), l => Text(l, plan));
        HouseRenting.Letting? now = letting ?? (plan == null ? (HouseRenting.Letting?)null : HouseRentingSetup.Usual(plan));
        using (new EditorGUI.IndentLevelScope())
        {
            if (now == HouseRenting.Letting.RoomsByTheNight && plan != null) Rooms(plan);
            if (now != HouseRenting.Letting.RoomsByTheNight) Garden(plan, now);
        }
        if (now != HouseRenting.Letting.RoomsByTheNight && (plan == null || Unfurnished(plan, now)))
        {
            bool usual = plan == null || plan.lives;
            var text = new GUIContent("Bed And Chest", "Puts a bed and a chest into homes that have none. The beds and chests that are part of a house work in any case.");
            EditorGUI.BeginChangeCheck();
            EditorGUI.showMixedValue = plan == null && furnish == null;
            bool on = EditorGUILayout.Toggle(text, furnish ?? usual);
            EditorGUI.showMixedValue = false;
            if (EditorGUI.EndChangeCheck()) furnish = on;
        }
        List<string> districts = HouseRentingSetup.Districts();
        if (districts.Count > 1)
        {
            int at = Mathf.Max(0, districts.IndexOf(district.Length > 0 ? district : "City"));
            district = districts[EditorGUILayout.Popup(new GUIContent("District", "A part of the city, from the Housing Settings: rents differ between them."), at, districts.Select(d => new GUIContent(d)).ToArray())];
        }
        bool noRoom = plan != null && now == HouseRenting.Letting.RoomsByTheNight && rooms.Count == 0;
        if (noRoom) EditorGUILayout.HelpBox("Tick at least one room.", MessageType.None);
        using (new EditorGUI.DisabledScope(noRoom))
            if (GUILayout.Button(new GUIContent(free.Count == 1 ? "Rent Out" : $"Rent Out {free.Count} Houses", "Makes everything a tenant needs: the property or the inn, locks, beds and chests that work, the garden and the land."), GUILayout.Height(26f)))
            {
                var options = new HouseRentingSetup.Options { letting = letting, garden = garden, gardenSize = gardenSize, furnish = furnish, district = district, rooms = plan != null && roomsChosen ? new HashSet<string>(rooms) : null };
                List<HouseModel> which = free.ToList();
                Do(() => HouseRentingSetup.RentOut(which, options));
            }
    }

    private static string Text(HouseRenting.Letting letting, HousePlans.Plan plan)
    {
        switch (letting)
        {
            case HouseRenting.Letting.EachHome: return plan == null ? "Each home of a row by itself" : $"Each of its {plan.homes.Length} homes by itself";
            case HouseRenting.Letting.RoomsByTheNight: return "Rooms by the night (an inn)";
            default: return "The whole house";
        }
    }

    private static string Text(HouseRenting.GardenSide side)
    {
        switch (side)
        {
            case HouseRenting.GardenSide.Behind: return "Behind the house";
            case HouseRenting.GardenSide.Left: return "Left of it (seen from the street)";
            case HouseRenting.GardenSide.Right: return "Right of it (seen from the street)";
            default: return "None";
        }
    }

    /// <summary>A popup with what is possible. <paramref name="usual"/>: what is meant when nothing was chosen; empty when that differs from house to house.</summary>
    private static T? Choice<T>(string label, string tooltip, T? chosen, List<T> possible, T? usual, Func<T, string> text) where T : struct
    {
        var names = possible.Select(p => new GUIContent(text(p))).ToList();
        if (usual == null) names.Insert(0, new GUIContent("As it suits each house"));
        int first = usual == null ? 1 : 0;
        int at = possible.IndexOf(chosen ?? usual ?? default) + first;
        if (chosen == null && usual == null || at < first) at = 0;
        EditorGUI.BeginChangeCheck();
        at = EditorGUILayout.Popup(new GUIContent(label, tooltip), at, names.ToArray());
        if (!EditorGUI.EndChangeCheck()) return chosen;
        return at < first ? (T?)null : possible[at - first];
    }

    private void Rooms(HousePlans.Plan plan)
    {
        if (!roomsChosen)
        {
            rooms.Clear();
            rooms.UnionWith(plan.rooms.Where(r => r.sleep).Select(r => r.name));
            if (rooms.Count == 0) rooms.UnionWith(plan.rooms.Select(r => r.name));
        }
        float scale = Mathf.Abs(free[0].transform.lossyScale.x * free[0].transform.lossyScale.z);
        foreach (HousePlans.Room room in plan.rooms)
        {
            bool was = rooms.Contains(room.name);
            bool on = EditorGUILayout.ToggleLeft($"{room.name} · {room.size * scale:0} m²", was);
            if (on == was) continue;
            roomsChosen = true;
            if (on) rooms.Add(room.name);
            else rooms.Remove(room.name);
        }
    }

    private void Garden(HousePlans.Plan plan, HouseRenting.Letting? now)
    {
        var sides = ((HouseRenting.GardenSide[])Enum.GetValues(typeof(HouseRenting.GardenSide))).ToList();
        if (plan != null) sides.RemoveAll(s => s != HouseRenting.GardenSide.None && !Homes(plan, now).Any(h => HouseLand.HasGardenGround(free[0], h, s)));
        HouseRenting.GardenSide? usual = plan == null ? (HouseRenting.GardenSide?)null : plan.lives && sides.Contains(HouseRenting.GardenSide.Behind) ? HouseRenting.GardenSide.Behind : HouseRenting.GardenSide.None;
        if (garden != null && !sides.Contains(garden.Value)) garden = null;
        if (sides.Count == 1) return;
        garden = Choice("Garden", "Soil the tenant can work, on the house's own land.", garden, sides, usual, Text);
        if ((garden ?? usual) == HouseRenting.GardenSide.None) return;
        gardenSize = Vector2Int.Max(new Vector2Int(2, 2), Vector2Int.Min(new Vector2Int(30, 30), EditorGUILayout.Vector2IntField(new GUIContent("Garden Size", "Metres along the house and away from it. Where there is less room it gets smaller."), gardenSize)));
    }

    private static IEnumerable<HousePlans.Home> Homes(HousePlans.Plan plan, HouseRenting.Letting? letting) => letting == HouseRenting.Letting.EachHome ? plan.homes : new[] { plan.whole };
    private static bool Unfurnished(HousePlans.Plan plan, HouseRenting.Letting? letting) => Homes(plan, letting).Any(h => h.beds.Concat(h.chests).Any(s => !s.made));

    // ------------------------------------------------------------------ rented out
    private void RentedOut(HouseRenting renting)
    {
        foreach (HouseRenting.Home home in renting.homes)
            if (home.property != null)
                Place(home.property, home.property.DisplayName, $"{HousingGeometry.Area(home.property.land):0} m² of land" + (home.garden != null ? $", a garden of {home.gardenSize.x:0} × {home.gardenSize.y:0} m" : ""));
        if (renting.inn != null)
            Place(renting.inn, renting.inn.DisplayName, $"{renting.inn.rooms.Count} room{(renting.inn.rooms.Count == 1 ? "" : "s")} by the night");
        Buttons(new List<HouseRenting> { renting });

        if (copyOf != null)
        {
            EditorGUILayout.HelpBox($"This house and '{copyOf.name}' have the same ids: one is a copy of the other. As it is, one tenant would get both.", MessageType.Error);
            if (GUILayout.Button(new GUIContent("Give It Ids Of Its Own", "The house selected gets new ids and a new name; the other one keeps its tenants."))) Do(() => HouseRentingSetup.GiveOwnIds(renting));
        }
        foreach (KeyValuePair<MessageType, string> c in checks) EditorGUILayout.HelpBox(c.Value, c.Key);
        if (noRealtor)
        {
            EditorGUILayout.HelpBox("There is no Realtor in the open scenes: nobody lets the houses.", MessageType.Warning);
            if (GUILayout.Button(new GUIContent("Create Realtor", "An NPC in the middle of the Scene view: move it to where players look for a house. One is enough for all houses."))) Do(() => HousingEditors.CreateRealtor());
        }
        if (offlineGarden && GUILayout.Button(new GUIContent("Make Garden Networked", "For multiplayer (Fish-Net): without this only the host can work the garden.")))
            Do(() =>
            {
                foreach (HouseRenting.Home home in renting.homes.Where(h => h.property != null)) Debug.Log($"[Medieval Houses] {HousingEditors.MakeGardensNetworked(home.property)}", home.property);
            });
    }

    private void RentedOut()
    {
        EditorGUILayout.LabelField($"Rented out: {let.Sum(r => r.homes.Count)} homes, {let.Count(r => r.inn != null)} inns.", EditorStyles.miniLabel);
        Buttons(let.ToList());
    }

    private static void Place(Component place, string name, string text)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.LabelField(new GUIContent(name), new GUIContent(text));
            if (GUILayout.Button(new GUIContent("Select", "Its own inspector: name, rent, land, what belongs to it."), GUILayout.Width(56f))) Selection.activeGameObject = place.gameObject;
        }
    }

    private void Buttons(List<HouseRenting> which)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            if (which.Any(r => r.homes.Count > 0) && GUILayout.Button(new GUIContent("Fit Land Again", "After a house was moved or something was built beside it: the land ends half way to the neighbours, and the garden is laid out anew.")))
                Do(() => HouseRentingSetup.FitAgain(which, true));
            if (GUILayout.Button(new GUIContent("Stop Renting Out", "Takes away all that was made to rent it out: the property or the inn, the garden, the beds, chests and locks. The house stays.")))
                Do(() => HouseRentingSetup.TakeAway(which));
        }
    }
}

/// <summary>The inspector of what was made to rent a house out: it is changed at the house.</summary>
[CustomEditor(typeof(HouseRenting))]
public class HouseRentingEditor : Editor
{
    public override void OnInspectorGUI()
    {
        HouseModel house = ((HouseRenting)target).House;
        EditorGUILayout.HelpBox("Made by the house's own inspector (House Model ▸ Renting), which also takes it away again. The property or the inn below has an inspector of its own.", MessageType.Info);
        if (house != null && GUILayout.Button("Select The House")) Selection.activeGameObject = house.gameObject;
    }
}
