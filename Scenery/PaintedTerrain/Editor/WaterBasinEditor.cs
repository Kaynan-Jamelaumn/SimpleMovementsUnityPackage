using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>The Inspector of a <see cref="WaterBasin"/>: the level, the look, and what is not right yet.</summary>
[CustomEditor(typeof(WaterBasin))]
public sealed class WaterBasinEditor : Editor
{
    private static readonly GUIContent LevelLabel = new GUIContent("Water Level", "Height of the surface. The same as moving the object up and down.");
    private static readonly GUIContent LookLabel = new GUIContent("Look", "The material of the water. Change its colours and waves further down, or make your own copy of one.");

    private SerializedProperty waves, current, currentDirection, detail, ground;
    private Material[] looks;
    private string[] lookNames;
    private bool searched, measured, found, cutHoles;
    private Vector3 searchedAt;
    private HoleFill.Levels hole;
    private float swimmable, swimDepth;
    private List<string> urp = new List<string>();
    private double nextFill;

    private void OnEnable()
    {
        waves = serializedObject.FindProperty("waves");
        current = serializedObject.FindProperty("current");
        currentDirection = serializedObject.FindProperty("currentDirection");
        detail = serializedObject.FindProperty("detail");
        ground = serializedObject.FindProperty("ground");
        looks = PaintedTerrainMenu.Waters();
        lookNames = looks.Select(m => ObjectNames.NicifyVariableName(m.name.Replace("Water_", ""))).ToArray();
        swimDepth = new SwimSettings().minWaterDepth;
        WaterFollowsGround.Filled += Forget;
    }

    private void OnDisable() => WaterFollowsGround.Filled -= Forget;

    private void Forget(bool groundChanged)
    {
        measured = false;
        if (groundChanged)
            searched = false;
        Repaint();
    }

    public override void OnInspectorGUI()
    {
        var water = (WaterBasin)target;
        if (EditorUtility.IsPersistent(water))
        {
            EditorGUILayout.HelpBox("Water belongs to the ground of a scene: put this in a scene to fill a hole with it.", MessageType.Info);
            return;
        }
        Look(water);

        float level = water.Level;
        EditorGUI.BeginChangeCheck();
        level = found
            ? EditorGUILayout.Slider(LevelLabel, level, Mathf.Min(level, hole.Bottom + 0.05f), Mathf.Max(level, hole.Highest))
            : EditorGUILayout.FloatField(LevelLabel, level);
        if (EditorGUI.EndChangeCheck())
            SetLevel(water, level);
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(EditorGUIUtility.labelWidth);
            using (new EditorGUI.DisabledScope(!found))
                if (GUILayout.Button(new GUIContent("Fit To The Hole", "A little under the lowest place of the rim.")))
                    SetLevel(water, hole.Suggested);
            if (GUILayout.Button(new GUIContent("Fill Again", "Works out the shape again. Happens by itself when you sculpt the terrain or move the water.")))
                WaterFollowsGround.Fill(water);
        }

        LookGUI(water);

        serializedObject.Update();
        EditorGUI.BeginChangeCheck();
        EditorGUILayout.PropertyField(waves);
        EditorGUILayout.PropertyField(current);
        using (new EditorGUI.DisabledScope(current.floatValue <= 0f && !current.hasMultipleDifferentValues))
            EditorGUILayout.PropertyField(currentDirection);
        bool redraw = EditorGUI.EndChangeCheck();
        EditorGUI.BeginChangeCheck();
        EditorGUILayout.PropertyField(detail);
        EditorGUILayout.PropertyField(ground, true);
        bool refill = EditorGUI.EndChangeCheck();
        serializedObject.ApplyModifiedProperties();
        if (refill)
            WaterFollowsGround.Fill(water, true);
        else if (redraw)
            water.Build();

        if (!water.TryGetComponent(out WaterWaveVariations _) && WaveVariation.Has(water.Material) && GUILayout.Button(new GUIContent("Give This Water Its Own Waves",
                "Adds Water Wave Variations: switch every kind of wave on or off and set it, for this water only. Without it, all water with this look has the waves of the material.")))
            Undo.AddComponent<WaterWaveVariations>(water.gameObject);
        if (water.Material != null && PlainUnderwater(water.Material) && GUILayout.Button(new GUIContent("Switch On The Underwater Effects",
                "Beams that objects block, darker and bluer with the depth, a gentle wobble, floating specks and bubbles. For all water with this look. " +
                "Each has its own slider in the material, under Below The Surface: 0 = off.")))
            SwitchOnUnderwater(water.Material);

        EditorGUILayout.Space();
        WaterShape s = water.Shape;
        if (s != null)
            EditorGUILayout.HelpBox($"{s.Area:#,0} m² of water, {s.MaxDepth:0.0} m deep at the deepest place." +
                (swimmable > 0f ? $" Characters swim where it is deeper than {swimDepth:0.0} m ({swimmable * 100f:0} % of it) and wade through the rest." : ""), MessageType.None);
        ProblemsGUI(water);

        // Moved with the Transform fields.
        if (water.Moved && Event.current.type == EventType.Repaint && GUIUtility.hotControl == 0)
            EditorApplication.delayCall += () => { if (water != null && water.Moved) WaterFollowsGround.Fill(water); };
    }

    private void LookGUI(WaterBasin water)
    {
        var view = water.GetComponent<MeshRenderer>();
        EditorGUI.BeginChangeCheck();
        Material chosen;
        using (new EditorGUILayout.HorizontalScope())
        {
            chosen = (Material)EditorGUILayout.ObjectField(LookLabel, view.sharedMaterial, typeof(Material), false);
            int at = System.Array.IndexOf(looks, view.sharedMaterial);
            int pick = EditorGUILayout.Popup(at, lookNames, GUILayout.Width(110f));
            if (pick != at && pick >= 0)
                chosen = looks[pick];
        }
        if (EditorGUI.EndChangeCheck())
            SetLook(view, chosen);
    }

    private static void SetLook(MeshRenderer view, Material look)
    {
        Undo.RecordObject(view, "Water Look");
        view.sharedMaterial = look;
        EditorUtility.SetDirty(view);
        PrefabUtility.RecordPrefabInstancePropertyModifications(view);
    }

    // What "Switch On The Underwater Effects" sets: gentle.
    private static readonly (string name, float value)[] Underwater =
    {
        ("_BeamShadows", 1f), ("_DepthLight", 0.6f), ("_UnderwaterWobble", 0.5f), ("_Specks", 0.6f), ("_Bubbles", 0.6f)
    };

    // Does this look have the effects under water, and are they all off?
    internal static bool PlainUnderwater(Material look)
    {
        foreach ((string name, float _) in Underwater)
            if (!look.HasProperty(name) || look.GetFloat(name) > 0f)
                return false;
        return true;
    }

    // Switches them on, for all water with this look.
    internal static void SwitchOnUnderwater(Material look)
    {
        Undo.RecordObject(look, "Underwater Effects");
        foreach ((string name, float value) in Underwater)
            look.SetFloat(name, value);
        EditorUtility.SetDirty(look);
    }

    private static bool FollowsCurrent(Material look) => look.HasProperty("_Flow") && look.IsKeywordEnabled("_FLOW");

    private void ProblemsGUI(WaterBasin water)
    {
        WaterShape s = water.Shape;
        if (s == null)
            EditorGUILayout.HelpBox("Nothing here is lower than the water. Raise the level, dig deeper, or move this object into the hole.", MessageType.Warning);
        else if (water.Overflows)
            EditorGUILayout.HelpBox("The water reaches the end of the ground: it ran over the rim of the hole. Lower the level" +
                (found ? $" (the rim is at {hole.Rim:0.0})" : "") + ". For a sea this is right.", MessageType.Warning);
        else if (found && water.Level > hole.Rim + 0.02f)
            EditorGUILayout.HelpBox($"The level is higher than the rim of this hole ({hole.Rim:0.0}): the water covers the land around it too.", MessageType.Info);
        if (s != null && s.MaxDepth < swimDepth)
            EditorGUILayout.HelpBox($"Too shallow to swim: characters wade through water less than {swimDepth:0.0} m deep. Dig deeper or raise the level.", MessageType.Warning);
        if (cutHoles)
            EditorGUILayout.HelpBox("The terrain under this water has holes cut with Paint Holes: characters fall through the bottom. " +
                "Paint over them with Shift held down, and dig with Raise or Lower Terrain instead.", MessageType.Warning);
        if (water.Material == null)
            EditorGUILayout.HelpBox("Choose a look, or the water is drawn pink.", MessageType.Warning);
        else if (water.Current > 0f && !FollowsCurrent(water.Material))
        {
            Material river = looks.FirstOrDefault(m => m.name == "Water_NaturalRiver");
            EditorGUILayout.HelpBox("This look does not show the current. Choose Natural River, or switch on Follow The Current in the material (under Rivers).", MessageType.Info);
            if (river != null && GUILayout.Button("Use The Look Natural River"))
                SetLook(water.GetComponent<MeshRenderer>(), river);
        }
        else if (water.Current <= 0f && FollowsCurrent(water.Material))
            EditorGUILayout.HelpBox("This look is made for rivers, and the water stands still. Set Current to let it run.", MessageType.Info);
        if (urp.Count > 0)
        {
            EditorGUILayout.HelpBox("Drawn more simply than it could be, because of the URP settings:\n• " + string.Join("\n• ", urp), MessageType.Info);
            if (GUILayout.Button("Switch On What The Water Needs"))
            {
                WaterUrpSettings.SwitchOn();
                measured = false;
            }
        }
    }

    // Looks at the hole and at the water in it once, and again when something changed.
    private void Look(WaterBasin water)
    {
        Vector3 p = water.transform.position;
        bool elsewhere = !Mathf.Approximately(p.x, searchedAt.x) || !Mathf.Approximately(p.z, searchedAt.z);
        if (!searched || (elsewhere && GUIUtility.hotControl == 0)) // not at every step while it is dragged
        {
            searched = true;
            searchedAt = p;
            found = HoleFill.FindLevels(new WaterGround(water.Ground).HeightAt, p.x, p.z, out hole);
        }
        if (measured)
            return;
        measured = true;
        urp = WaterUrpSettings.Problems();
        swimmable = 0f;
        cutHoles = false;
        WaterShape s = water.Shape;
        if (s == null)
            return;
        int wet = 0, deep = 0;
        for (int z = 0; z < s.Length; z++)
            for (int x = 0; x < s.Width; x++)
            {
                float d = s.DepthOf(x, z);
                if (d <= 0f)
                    continue;
                wet++;
                if (d >= swimDepth)
                    deep++;
            }
        swimmable = wet > 0 ? deep / (float)wet : 0f;
        cutHoles = water.Ground.All(c => c == null) && HasCutHoles(s, p);
    }

    private static bool HasCutHoles(WaterShape s, Vector3 origin)
    {
        foreach (Terrain t in Terrain.activeTerrains)
        {
            if (t == null || t.terrainData == null)
                continue;
            TerrainData data = t.terrainData;
            Vector3 corner = t.transform.position, size = data.size;
            int n = data.holesResolution;
            bool[,] solid = null;
            for (int z = 0; z < s.Length; z++)
                for (int x = 0; x < s.Width; x++)
                {
                    if (s.DepthOf(x, z) <= 0f)
                        continue;
                    int hx = Mathf.FloorToInt((origin.x + s.OriginX + x * s.Cell - corner.x) / size.x * n);
                    int hz = Mathf.FloorToInt((origin.z + s.OriginZ + z * s.Cell - corner.z) / size.z * n);
                    if (hx < 0 || hz < 0 || hx >= n || hz >= n)
                        continue;
                    solid ??= data.GetHoles(0, 0, n, n);
                    if (!solid[hz, hx])
                        return true;
                }
        }
        return false;
    }

    // Arrows on the water that show where it runs.
    private static void DrawCurrent(WaterBasin water)
    {
        WaterShape s = water.Shape;
        if (s == null || water.Current <= 0f || !water.isActiveAndEnabled)
            return;
        int step = Mathf.Max(1, Mathf.CeilToInt(Mathf.Sqrt(s.Area / 60f) / s.Cell));
        Vector3 origin = water.transform.position;
        Handles.color = new Color(1f, 0.85f, 0.2f, 0.9f);
        for (int z = step / 2; z < s.Length; z += step)
            for (int x = step / 2; x < s.Width; x += step)
            {
                if (s.DepthOf(x, z) <= 0f)
                    continue;
                Vector3 p = origin + new Vector3(s.OriginX + x * s.Cell, 0.1f, s.OriginZ + z * s.Cell);
                Vector2 runs = water.CurrentAt(p);
                if (runs.sqrMagnitude > 1e-6f)
                    Handles.ArrowHandleCap(0, p, Quaternion.LookRotation(new Vector3(runs.x, 0f, runs.y)), step * s.Cell * Mathf.Clamp(runs.magnitude / water.Current, 0.35f, 1f) * 0.8f, EventType.Repaint);
            }
    }

    private void SetLevel(WaterBasin water, float level)
    {
        Undo.RecordObject(water.transform, "Water Level");
        Vector3 p = water.transform.position;
        water.transform.position = new Vector3(p.x, level, p.z);
        PrefabUtility.RecordPrefabInstancePropertyModifications(water.transform);
        WaterFollowsGround.Fill(water);
    }

    private void OnSceneGUI()
    {
        var water = (WaterBasin)target;
        if (Event.current.type == EventType.Repaint)
            DrawCurrent(water);
        // Follows the Move tool, a few times a second.
        if (!water.Moved || Application.isPlaying)
            return;
        if (EditorApplication.timeSinceStartup >= nextFill)
        {
            double start = EditorApplication.timeSinceStartup;
            WaterFollowsGround.Fill(water);
            nextFill = EditorApplication.timeSinceStartup + (EditorApplication.timeSinceStartup - start) * 2.0; // a big lake takes longer
        }
        else
            HandleUtility.Repaint();
    }
}
