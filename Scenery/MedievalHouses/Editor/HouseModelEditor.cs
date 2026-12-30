using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The inspector of a <see cref="HouseModel"/>: its roof and its walls (the pack's materials to click on, or your own material,
/// texture and colour), a "works" and an "open" tick for every door and window, the parts that turn by themselves, the
/// decorations one by one, the stations, card tables, pens and fields in it (<see cref="HouseStations"/>), and renting it out (<see cref="HouseRentingSection"/>). With several houses selected it changes all
/// of them.
/// </summary>
[CustomEditor(typeof(HouseModel)), CanEditMultipleObjects]
public class HouseModelEditor : Editor
{
    private const float RoofSwatch = 58f, WallSwatch = 44f;
    private static bool showRoof = true, showWalls = true, showDoors = true, showWindows, showDecorations = true, showStations = true;
    private static string shownWall = "";

    private SerializedProperty roofMaterial, roofTexture, roofTextureMetres, tintRoof, roofTint;
    private List<Material> packRoofs, packWalls;
    private SerializedObject[] houses; // each by itself: the same walls may stand at another place in another house's list
    private readonly HouseRentingSection renting = new HouseRentingSection();

    private IEnumerable<HouseModel> Houses => targets.OfType<HouseModel>();
    private bool Several => targets.Length > 1;

    private void OnEnable()
    {
        roofMaterial = serializedObject.FindProperty("roofMaterial");
        roofTexture = serializedObject.FindProperty("roofTexture");
        roofTextureMetres = serializedObject.FindProperty("roofTextureMetres");
        tintRoof = serializedObject.FindProperty("tintRoof");
        roofTint = serializedObject.FindProperty("roofTint");
        packRoofs = MedievalHousesSetup.Roofs();
        packWalls = MedievalHousesSetup.Walls();
        houses = targets.Where(t => t != null).Select(t => new SerializedObject(t)).ToArray();
    }

    private void OnDisable()
    {
        if (houses == null) return;
        foreach (SerializedObject house in houses) house.Dispose();
    }

    public override void OnInspectorGUI()
    {
        Roof();
        Walls();
        Doors();
        Windows();
        MovingParts();
        Decorations();
        Stations();
        renting.Draw(Houses.ToList(), Repaint);
    }

    // ------------------------------------------------------------------ the roof
    private void Roof()
    {
        showRoof = EditorGUILayout.Foldout(showRoof, "Roof", true, EditorStyles.foldoutHeader);
        if (!showRoof) return;
        serializedObject.Update();
        Material current = ((HouseModel)target).RoofMaterial;
        Material picked = Swatches(packRoofs, Houses.All(h => h.RoofMaterial == current) ? current : null, RoofSwatch);
        if (picked != null)
        {
            roofMaterial.objectReferenceValue = picked;
            roofTexture.objectReferenceValue = null;
            tintRoof.boolValue = false;
        }
        EditorGUILayout.PropertyField(roofMaterial);
        EditorGUILayout.PropertyField(roofTexture);
        if (roofTexture.objectReferenceValue != null)
            using (new EditorGUI.IndentLevelScope())
                EditorGUILayout.PropertyField(roofTextureMetres, new GUIContent("Metres Per Repeat", roofTextureMetres.tooltip));
        using (new EditorGUILayout.HorizontalScope())
        {
            EditorGUILayout.PropertyField(tintRoof);
            if (tintRoof.boolValue) EditorGUILayout.PropertyField(roofTint, GUIContent.none);
        }
        if (GUILayout.Button(new GUIContent("Roof As It Was Made", "Takes away the material, texture and colour chosen here.")))
        {
            roofMaterial.objectReferenceValue = null;
            roofTexture.objectReferenceValue = null;
            roofTextureMetres.floatValue = HouseModel.MetresPerRepeat;
            tintRoof.boolValue = false;
            roofTint.colorValue = Color.white;
        }
        serializedObject.ApplyModifiedProperties(); // the house shows it at once (OnValidate)
    }

    // ------------------------------------------------------------------ the walls
    private void Walls()
    {
        string[] names = Houses.SelectMany(h => h.Walls).OrderBy(w => w.Where).Select(w => w.Name).Distinct().ToArray();
        if (names.Length == 0) return;
        EditorGUILayout.Space();
        showWalls = EditorGUILayout.Foldout(showWalls, "Walls", true, EditorStyles.foldoutHeader);
        if (!showWalls) return;
        int shown = Mathf.Max(0, System.Array.IndexOf(names, shownWall));
        if (names.Length > 1) shown = GUILayout.SelectionGrid(shown, names, Mathf.Clamp(Mathf.FloorToInt(EditorGUIUtility.currentViewWidth / 95f), 1, names.Length));
        shownWall = names[shown];

        foreach (SerializedObject house in houses) house.UpdateIfRequiredOrScript();
        List<SerializedProperty> walls = houses.SelectMany(h => WallsOf(h)).Where(w => w.FindPropertyRelative("name").stringValue == shownWall).ToList();
        List<HouseWall> now = Houses.SelectMany(h => h.Walls).Where(w => w.Name == shownWall).ToList();
        Material picked = Swatches(packWalls, now.All(w => w.Material == now[0].Material) ? now[0].Material : null, WallSwatch);
        if (picked != null)
            foreach (SerializedProperty w in walls)
            {
                w.FindPropertyRelative("material").objectReferenceValue = picked;
                w.FindPropertyRelative("texture").objectReferenceValue = null;
                w.FindPropertyRelative("tinted").boolValue = false;
            }
        Field(walls, "material", "Wall Material", (r, label, p) => p.objectReferenceValue = EditorGUI.ObjectField(r, label, p.objectReferenceValue, typeof(Material), false));
        SerializedProperty texture = Field(walls, "texture", "Wall Texture", (r, label, p) => p.objectReferenceValue = EditorGUI.ObjectField(r, label, p.objectReferenceValue, typeof(Texture2D), false));
        if (texture.objectReferenceValue != null)
            using (new EditorGUI.IndentLevelScope())
                Field(walls, "textureMetres", "Metres Per Repeat", (r, label, p) => p.floatValue = Mathf.Max(0.1f, EditorGUI.FloatField(r, label, p.floatValue)));
        using (new EditorGUILayout.HorizontalScope())
        {
            SerializedProperty tinted = Field(walls, "tinted", "Tint Walls", (r, label, p) => p.boolValue = EditorGUI.Toggle(r, label, p.boolValue));
            if (tinted.boolValue) Field(walls, "tint", null, (r, label, p) => p.colorValue = EditorGUI.ColorField(r, label, p.colorValue));
        }
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent(names.Length > 1 ? shownWall + " As Made" : "Walls As They Were Made", "Takes away the material, texture and colour chosen here."))) AsMade(walls);
            if (names.Length > 1 && GUILayout.Button(new GUIContent("All Walls As Made", "Does the same for all the walls: " + string.Join(", ", names) + "."))) AsMade(houses.SelectMany(h => WallsOf(h)));
        }
        foreach (SerializedObject house in houses) house.ApplyModifiedProperties(); // the house shows it at once (OnValidate)
    }

    private static IEnumerable<SerializedProperty> WallsOf(SerializedObject house)
    {
        SerializedProperty walls = house.FindProperty("walls");
        for (int i = 0; i < walls.arraySize; i++) yield return walls.GetArrayElementAtIndex(i);
    }

    private static void AsMade(IEnumerable<SerializedProperty> walls)
    {
        foreach (SerializedProperty w in walls)
        {
            w.FindPropertyRelative("material").objectReferenceValue = null;
            w.FindPropertyRelative("texture").objectReferenceValue = null;
            w.FindPropertyRelative("textureMetres").floatValue = HouseModel.MetresPerRepeat;
            w.FindPropertyRelative("tinted").boolValue = false;
            w.FindPropertyRelative("tint").colorValue = Color.white;
        }
    }

    /// <summary>One field for the same value of several walls: shows the first one's, a change goes to all of them. Returns the first one's.</summary>
    private static SerializedProperty Field(List<SerializedProperty> walls, string name, string label, System.Action<Rect, GUIContent, SerializedProperty> draw)
    {
        SerializedProperty first = walls[0].FindPropertyRelative(name);
        Rect r = EditorGUILayout.GetControlRect(label != null);
        GUIContent text = EditorGUI.BeginProperty(r, label == null ? GUIContent.none : new GUIContent(label, first.tooltip), first);
        EditorGUI.showMixedValue = walls.Any(w => !SerializedProperty.DataEquals(w.FindPropertyRelative(name), first));
        EditorGUI.BeginChangeCheck();
        draw(r, text, first);
        bool changed = EditorGUI.EndChangeCheck();
        EditorGUI.showMixedValue = false;
        EditorGUI.EndProperty();
        if (changed)
            foreach (SerializedProperty w in walls.Skip(1))
                Copy(first, w.FindPropertyRelative(name));
        return first;
    }

    private static void Copy(SerializedProperty from, SerializedProperty to)
    {
        switch (from.propertyType)
        {
            case SerializedPropertyType.ObjectReference: to.objectReferenceValue = from.objectReferenceValue; break;
            case SerializedPropertyType.Float: to.floatValue = from.floatValue; break;
            case SerializedPropertyType.Boolean: to.boolValue = from.boolValue; break;
            case SerializedPropertyType.Color: to.colorValue = from.colorValue; break;
        }
    }

    // ------------------------------------------------------------------ materials to click on
    /// <summary>Some of the pack's materials; the one in use has a frame. Returns the one that was clicked, or null.</summary>
    private static Material Swatches(List<Material> materials, Material current, float size)
    {
        Material picked = null;
        float width = EditorGUIUtility.currentViewWidth - 40f;
        int columns = Mathf.Max(1, Mathf.FloorToInt(width / (size + 4f)));
        for (int i = 0; i < materials.Count; i += columns)
        {
            Rect row = GUILayoutUtility.GetRect(width, size + 4f, GUILayout.ExpandWidth(false));
            for (int k = 0; k < columns && i + k < materials.Count; k++)
            {
                Material m = materials[i + k];
                if (m == null) continue;
                Rect r = new Rect(row.x + k * (size + 4f), row.y + 2f, size, size);
                if (GUI.Button(r, new GUIContent("", NiceName(m)))) picked = m;
                if (Event.current.type != EventType.Repaint) continue;
                if (m == current) EditorGUI.DrawRect(new Rect(r.x - 2f, r.y - 2f, r.width + 4f, r.height + 4f), new Color(0.25f, 0.55f, 1f));
                Color old = GUI.color;
                GUI.color = Opaque(ColourOf(m));
                GUI.DrawTextureWithTexCoords(r, TextureOf(m), new Rect(0f, 0f, 0.5f, 0.5f));
                GUI.color = old;
            }
        }
        return picked;
    }

    private static string NiceName(Material m) => ObjectNames.NicifyVariableName(m.name.Replace("Roof_", "").Replace('_', ' '));
    private static Color ColourOf(Material m) => m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
    private static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1f);

    private static Texture TextureOf(Material m)
    {
        Texture t = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
        return t != null ? t : EditorGUIUtility.whiteTexture;
    }

    // ------------------------------------------------------------------ doors
    private void Doors()
    {
        DoorController[] doors = Houses.SelectMany(h => h.GetComponentsInChildren<DoorController>(true)).ToArray();
        if (doors.Length == 0) return;
        EditorGUILayout.Space();
        showDoors = EditorGUILayout.Foldout(showDoors, $"Doors ({doors.Count(Works)} of {doors.Length} work)", true, EditorStyles.foldoutHeader);
        if (!showDoors) return;
        All("Works", on => { foreach (DoorController d in doors) SetWorks(d, on); }, "Open", open => { foreach (DoorController d in doors) SetOpen(d, open); });
        if (Several) return;
        foreach (DoorController d in doors)
            Row(d.transform.parent != null ? d.transform.parent.name : d.name, d.gameObject, Works(d), on => SetWorks(d, on), d.IsOpen, open => SetOpen(d, open));
    }

    private static bool Works(DoorController door) => HouseModel.PartsOf(door).All(b => b.enabled);

    private static void SetWorks(DoorController door, bool on)
    {
        foreach (Behaviour part in HouseModel.PartsOf(door)) Enable(part, on);
    }

    internal static void SetOpen(DoorController door, bool open)
    {
        if (Application.isPlaying)
        {
            if (open) door.OpenDoor();
            else door.CloseDoor();
            return;
        }
        var so = new SerializedObject(door);
        SerializedProperty state = so.FindProperty("isOpen");
        SerializedProperty angle = so.FindProperty(open ? "openAngle" : "closeAngle");
        if (state == null || angle == null) return;
        state.boolValue = open;
        so.ApplyModifiedProperties();
        Turn(door.transform, angle.floatValue); // it stands like that from the start, instead of swinging there
        PairedDoorLeaf pair = HouseModel.PairOf(door);
        if (pair != null) Turn(pair.transform, -angle.floatValue);
    }

    private static void Turn(Transform leaf, float angle)
    {
        Undo.RecordObject(leaf, "Open Door");
        leaf.localRotation = Quaternion.Euler(0f, angle, 0f);
        PrefabUtility.RecordPrefabInstancePropertyModifications(leaf);
    }

    // ------------------------------------------------------------------ windows
    private void Windows()
    {
        HouseWindow[] windows = Houses.SelectMany(h => h.GetComponentsInChildren<HouseWindow>(true)).ToArray();
        if (windows.Length == 0) return;
        EditorGUILayout.Space();
        showWindows = EditorGUILayout.Foldout(showWindows, $"Windows ({windows.Count(w => w.enabled)} of {windows.Length} work)", true, EditorStyles.foldoutHeader);
        if (!showWindows) return;
        All("Works", on => { foreach (HouseWindow w in windows) Enable(w, on); }, "Open", open => { foreach (HouseWindow w in windows) SetOpen(w, open); });
        if (Several) return;
        foreach (HouseWindow w in windows)
            Row(w.name, w.gameObject, w.enabled, on => Enable(w, on), w.IsOpen, open => SetOpen(w, open));
    }

    private static void SetOpen(HouseWindow window, bool open)
    {
        if (Application.isPlaying)
        {
            window.SetOpen(open);
            return;
        }
        foreach (HouseWindow.Leaf leaf in window.Leaves)
            if (leaf.part != null)
                Turn(leaf.part, open ? leaf.openAngle : 0f);
        var so = new SerializedObject(window);
        so.FindProperty("isOpen").boolValue = open;
        so.ApplyModifiedProperties();
    }

    // ------------------------------------------------------------------ sails and wheels, decorations
    private void MovingParts()
    {
        TurningPart[] parts = Houses.SelectMany(h => h.GetComponentsInChildren<TurningPart>(true)).ToArray();
        if (parts.Length == 0) return;
        var label = new GUIContent("Moving Parts", "The sails or the water wheel turn while the game runs. Their speed is on the part itself (Turning Part).");
        if (!Tick(label, parts.Count(p => p.enabled), parts.Length, out bool on)) return;
        foreach (TurningPart p in parts) Enable(p, on);
    }

    private void Decorations()
    {
        List<GameObject> decorations = Houses.Select(h => h.Decorations).Where(d => d != null).ToList();
        if (decorations.Count == 0) return;
        if (Tick(new GUIContent("Decorations", "Barrels, plants, signs and the like: all of them at once."), decorations.Count(d => d.activeSelf), decorations.Count, out bool on))
            foreach (GameObject d in decorations) Show(d, on);
        if (Several) return;
        List<GameObject> things = decorations[0].transform.Cast<Transform>().Select(t => t.gameObject).ToList();
        if (things.Count == 0) return;
        using (new EditorGUI.IndentLevelScope())
            showDecorations = EditorGUILayout.Foldout(showDecorations, $"One by one ({things.Count(t => t.activeSelf)} of {things.Count} shown)", true);
        if (!showDecorations) return;
        GameObject unwanted = null;
        using (new EditorGUI.DisabledScope(!decorations[0].activeSelf))
            foreach (GameObject thing in things)
                if (Row(thing))
                    unwanted = thing;
        if (unwanted == null) return;
        Undo.DestroyObjectImmediate(unwanted); // of a placed house: kept as a change of that house, the prefab still has it
        GUIUtility.ExitGUI();
    }

    // ------------------------------------------------------------------ stations, card tables, pens, fields, wells
    private void Stations()
    {
        List<Component> all = Houses.SelectMany(HouseStations.In).ToList();
        if (all.Count == 0) return;
        EditorGUILayout.Space();
        showStations = EditorGUILayout.Foldout(showStations, $"To Work And Play At ({all.Count})", true, EditorStyles.foldoutHeader);
        if (!showStations) return;
        GameObject unwanted = null;
        if (!Several)
            foreach (Component c in all)
                if (Row(c.gameObject, $"{c.name}  ({HouseStations.KindOf(c).ToLowerInvariant()})"))
                    unwanted = c.gameObject;
        bool persistent = Houses.Any(EditorUtility.IsPersistent);
        if (!persistent && !Application.isPlaying && HouseStations.CanBeNetworked)
        {
            int offline = all.Count(HouseStations.IsOffline);
            if (offline > 0)
            {
                EditorGUILayout.HelpBox($"Multiplayer: {offline} of these are not networked yet, so every player would have a game or a workshop of their own there.", MessageType.Info);
                if (GUILayout.Button(new GUIContent("Make Them Work In Multiplayer", "Adds the project's own network parts (Fish-Net) to the stations, card tables and fields of this house."))) HouseStations.MakeNetworked(all);
            }
        }
        if (unwanted == null) return;
        Undo.DestroyObjectImmediate(unwanted);
        GUIUtility.ExitGUI();
    }

    /// <summary>One decoration: shown or not, select it, delete it. True when it is to go.</summary>
    private static bool Row(GameObject thing, string label = null)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(18f);
            bool shown = EditorGUILayout.ToggleLeft(label ?? thing.name, thing.activeSelf, GUILayout.MinWidth(60f));
            if (shown != thing.activeSelf) Show(thing, shown);
            if (GUILayout.Button(new GUIContent("Select", "Selects it, to move it, turn it or copy it."), EditorStyles.miniButtonLeft, GUILayout.Width(50f))) Selection.activeGameObject = thing;
            using (new EditorGUI.DisabledScope(EditorUtility.IsPersistent(thing))) // in the prefab itself: open it first
                return GUILayout.Button(new GUIContent("Delete", "Takes it away. Ctrl+Z brings it back."), EditorStyles.miniButtonRight, GUILayout.Width(50f));
        }
    }

    private static void Show(GameObject thing, bool on)
    {
        if (thing.activeSelf == on) return;
        Undo.RecordObject(thing, on ? "Show Decoration" : "Hide Decoration");
        thing.SetActive(on);
        PrefabUtility.RecordPrefabInstancePropertyModifications(thing);
    }

    // ------------------------------------------------------------------ rows
    private const float TickWidth = 62f;

    /// <summary>One tick for several things, of which some are on. True when it was clicked.</summary>
    private static bool Tick(GUIContent label, int ticked, int all, out bool on)
    {
        EditorGUILayout.Space();
        EditorGUI.showMixedValue = ticked > 0 && ticked < all;
        EditorGUI.BeginChangeCheck();
        on = EditorGUILayout.ToggleLeft(label, ticked == all);
        EditorGUI.showMixedValue = false;
        return EditorGUI.EndChangeCheck();
    }

    private static void All(string a, System.Action<bool> setA, string b, System.Action<bool> setB)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("All of them", EditorStyles.miniLabel);
            GUILayout.FlexibleSpace();
            foreach ((string name, System.Action<bool> set) in new[] { (a, setA), (b, setB) })
            {
                if (GUILayout.Button(new GUIContent("✓", name + ": all"), EditorStyles.miniButtonLeft, GUILayout.Width(TickWidth / 2f - 2f))) set(true);
                if (GUILayout.Button(new GUIContent("–", name + ": none"), EditorStyles.miniButtonRight, GUILayout.Width(TickWidth / 2f - 2f))) set(false);
            }
        }
    }

    private static void Row(string label, GameObject at, bool works, System.Action<bool> setWorks, bool open, System.Action<bool> setOpen)
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent(label, "Shows it in the hierarchy."), EditorStyles.label)) EditorGUIUtility.PingObject(at);
            GUILayout.FlexibleSpace();
            bool w = EditorGUILayout.ToggleLeft("Works", works, GUILayout.Width(TickWidth));
            bool o = EditorGUILayout.ToggleLeft("Open", open, GUILayout.Width(TickWidth));
            if (w != works) setWorks(w);
            if (o != open) setOpen(o);
        }
    }

    internal static void Enable(Behaviour part, bool on)
    {
        if (part.enabled == on) return;
        Undo.RecordObject(part, on ? "Works" : "Does Not Work");
        part.enabled = on;
        PrefabUtility.RecordPrefabInstancePropertyModifications(part);
    }
}
