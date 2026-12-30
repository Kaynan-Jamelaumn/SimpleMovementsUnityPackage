using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Fills a hole with water: started from the menu, then one click in the hole in the Scene view. Makes an object with a
/// <see cref="WaterBasin"/> and a level a little under the lowest place of the rim.
/// </summary>
public static class FillHoleTool
{
    private const string Title = "Fill a Hole With Water", AskedKey = "PaintedTerrain.AskedUrp";
    private static bool active;
    private static Object[] selected = new Object[0];

    /// <summary>Waits for a click in the Scene view.</summary>
    public static void Begin()
    {
        StageUtility.GoToMainStage(); // not in a prefab that is open
        if (!active)
        {
            active = true;
            // With the terrain selected, its brush would take the click and paint.
            selected = Selection.objects;
            Selection.objects = new Object[0];
            SceneView.duringSceneGui += OnScene;
        }
        SceneView view = SceneView.lastActiveSceneView;
        if (view == null)
            view = EditorWindow.GetWindow<SceneView>();
        view.Focus();
        view.Repaint();
    }

    private static void End()
    {
        active = false;
        SceneView.duringSceneGui -= OnScene;
        SceneView.RepaintAll();
    }

    private static void OnScene(SceneView view)
    {
        Event e = Event.current;
        int id = GUIUtility.GetControlID(Title.GetHashCode(), FocusType.Passive);
        if (e.type == EventType.Layout)
            HandleUtility.AddDefaultControl(id); // a click must not select the terrain

        bool hit = FindGround(e.mousePosition, out RaycastHit ground);
        if (e.type == EventType.Repaint && hit)
        {
            Handles.color = new Color(0.25f, 0.85f, 1f, 1f);
            float size = HandleUtility.GetHandleSize(ground.point);
            Handles.DrawWireDisc(ground.point, ground.normal, size * 0.35f, 3f);
            Handles.DrawSolidDisc(ground.point, ground.normal, size * 0.06f);
        }

        Handles.BeginGUI();
        var box = new Rect(view.camera.pixelWidth / EditorGUIUtility.pixelsPerPoint * 0.5f - 190f, 12f, 380f, 46f);
        EditorGUI.DrawRect(box, new Color(0.12f, 0.14f, 0.17f, 0.9f));
        GUI.Label(new Rect(box.x + 10f, box.y + 6f, 280f, 34f), "Click in the hole that gets water.\nEsc = cancel.", EditorStyles.whiteLabel);
        bool cancel = GUI.Button(new Rect(box.xMax - 80f, box.y + 12f, 70f, 22f), "Cancel");
        Handles.EndGUI();
        if (cancel || (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape))
        {
            End();
            Selection.objects = selected;
            if (e.type == EventType.KeyDown)
                e.Use();
            return;
        }

        if (e.type == EventType.MouseMove)
            view.Repaint();
        else if (e.type == EventType.MouseDown && e.button == 0 && !e.alt && !box.Contains(e.mousePosition))
        {
            e.Use();
            if (!hit)
            {
                view.ShowNotification(new GUIContent("No ground there"), 1.5);
                return;
            }
            End();
            Vector3 point = ground.point;
            Collider collider = ground.collider;
            EditorApplication.delayCall += () =>
            {
                WaterBasin made = collider != null ? Fill(point, collider) : null;
                if (made == null && Selection.activeObject == null)
                    Selection.objects = selected; // to dig on
                if (made == null || SessionState.GetBool(AskedKey, false))
                    return;
                SessionState.SetBool(AskedKey, true); // once; the Inspector of the water tells it too
                WaterUrpSettings.Ask();
            };
        }
    }

    // The terrain under the mouse even where a tree or a rock is in front of it; without a terrain, what is nearest.
    private static bool FindGround(Vector2 mouse, out RaycastHit ground)
    {
        Physics.SyncTransforms();
        RaycastHit[] hits = Physics.RaycastAll(HandleUtility.GUIPointToWorldRay(mouse), 20000f, ~0, QueryTriggerInteraction.Ignore);
        ground = default;
        if (hits.Length == 0)
            return false;
        ground = hits.OrderBy(h => h.collider is TerrainCollider ? 0 : 1).ThenBy(h => h.distance).First();
        return true;
    }

    /// <summary>Fills the hole around a point of the ground. Null when there is no hole.</summary>
    public static WaterBasin Fill(Vector3 point, Collider ground)
    {
        foreach (WaterBasin other in WaterBasin.All)
            if (other != null && other.DepthAt(point) > 0f && other.Level > point.y - 0.1f)
            {
                Selection.activeGameObject = other.gameObject;
                EditorUtility.DisplayDialog(Title, "There is water in this hole already: '" + other.name + "' is selected now. Change its level in the Inspector.", "OK");
                return null;
            }

        Collider[] own = ground is TerrainCollider ? new Collider[0] : new[] { ground };
        if (!HoleFill.FindLevels(new WaterGround(own).HeightAt, point.x, point.z, out HoleFill.Levels hole))
        {
            EditorUtility.DisplayDialog(Title,
                "There is no hole at this place: water would run away. Click lower down in the hole.\n\n" +
                "No hole yet? Select the terrain, choose the brush (Paint Terrain), Raise or Lower Terrain, and paint with Shift held down to dig. " +
                "A terrain cannot go lower than its own height 0: if the hole stays flat at the bottom, raise the whole ground first.", "OK");
            return null;
        }

        var made = new GameObject(GameObjectUtility.GetUniqueNameForSibling(null, "Water"));
        SceneManager.MoveGameObjectToScene(made, ground.gameObject.scene);
        made.transform.position = new Vector3(hole.BottomX, hole.Suggested, hole.BottomZ);
        WaterBasin water = made.AddComponent<WaterBasin>(); // brings the rest with it
        if (water.UnderwaterShader == null)
            water.Prepare();
        water.GetComponent<MeshRenderer>().sharedMaterial = PaintedTerrainMenu.Load<Material>("Water/Materials/Water_NaturalLake.mat");
        water.Ground = own;
        water.Refill();
        Undo.RegisterCreatedObjectUndo(made, Title);
        EditorSceneManager.MarkSceneDirty(made.scene);
        Selection.activeGameObject = made;
        SceneView.RepaintAll();
        return water;
    }
}
