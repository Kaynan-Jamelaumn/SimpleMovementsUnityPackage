#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// What the inspectors of the things that stand in a dungeon have in common (chests, doors, levers, traps, shrines...): a line
    /// about what it is, what is wrong with it and a button that puts it right, its own settings in words, how players use it, the
    /// dungeons it is in, and every setting under its own name at the end. Several at once are shown the plain way.
    /// </summary>
    public abstract class DungeonObjectEditor : Editor
    {
        /// <summary>Done when the fields of this pass are drawn (and written back).</summary>
        protected Action later;

        private double lookAgain;
        private bool looked;
        private DungeonObjectPlaces places;

        // What was found when it was last looked at.
        private bool hasCollider, isStatic, hidden;
        private GameObject prefab;

        /// <summary>What it is and what happens with it, in a sentence or two.</summary>
        protected abstract string What { get; }

        /// <summary>Its own settings.</summary>
        protected abstract void DrawOwn();

        /// <summary>Looks around twice a second for what takes a while to find out (other things in the scene).</summary>
        protected virtual void Look()
        {
        }

        /// <summary>What else is wrong with it.</summary>
        protected virtual void DrawChecks()
        {
        }

        /// <summary>What it is like right now, while the game runs, and buttons to try it.</summary>
        protected virtual void DrawNow()
        {
        }

        /// <summary>Does something of it move while the game runs? (Then it must not be marked as static.)</summary>
        protected virtual bool Moves => true;

        /// <summary>What it cannot do without a collider ("Weapons cannot hit it"; null = it needs none).</summary>
        protected virtual string NeedsCollider => target is DungeonInteractable ? "Players cannot aim at it" : null;

        /// <summary>Where such a thing belongs in a dungeon.</summary>
        internal virtual DungeonObjectPlaces.Kind Belongs => default;

        protected Component Its => (Component)target;
        protected Transform Root => Its.transform;

        /// <summary>Is it a prefab (or open as one), rather than something that stands in a scene?</summary>
        protected internal bool InPrefab => EditorUtility.IsPersistent(target) || EditorSceneManager.IsPreviewSceneObject(target);

        protected SerializedProperty P(string path) => serializedObject.FindProperty(path);

        protected virtual void OnDisable() => places = null;

        public override bool RequiresConstantRepaint() => Application.isPlaying && !InPrefab;

        /// <summary>Has it looked again at the next chance (something was changed).</summary>
        protected void LookAgain() => lookAgain = 0.0;

        public override void OnInspectorGUI()
        {
            if (targets.Length > 1)
            {
                SMEditorGUI.Explain("Several at once: what you change here is changed for all of them.");
                DrawDefaultInspector();
                return;
            }
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                serializedObject.Update();
                if (Event.current.type == EventType.Layout && (!looked || EditorApplication.timeSinceStartup >= lookAgain))
                {
                    looked = true;
                    lookAgain = EditorApplication.timeSinceStartup + 0.5;
                    LookAtIt();
                    Look();
                }
                SMEditorGUI.Explain(What);
                if (Application.isPlaying && !InPrefab)
                    DrawNow();
                else
                {
                    DrawUsualChecks();
                    DrawChecks();
                }
                DrawOwn();
                if (target is DungeonInteractable)
                    DrawUse();
                if (Belongs.Any)
                {
                    places ??= new DungeonObjectPlaces(Its, Belongs, Repaint);
                    places.Draw(prefab, ref later);
                }
                if (SMEditorGUI.Section("DungeonObject.Everything", "Everything", null, false, "Every setting under its own name."))
                    DrawPropertiesExcluding(serializedObject, "m_Script");
                serializedObject.ApplyModifiedProperties();
                Action now = later;
                later = null;
                if (now == null)
                    return;
                now();
                serializedObject.Update();
                LookAgain();
            }
        }

        // ------------------------------------------------------------------ what is wrong

        private void LookAtIt()
        {
            hasCollider = Root.GetComponentInChildren<Collider>(true) != null;
            isStatic = Moves && Root.GetComponentsInChildren<Transform>(true).Any(t => t.gameObject.isStatic);
            hidden = !Root.gameObject.activeInHierarchy && !InPrefab;
            prefab = PrefabOf(Its);
        }

        private void DrawUsualChecks()
        {
            if (hidden)
                SMEditorGUI.Note("It is switched off: it is not there until something switches it on.", MessageType.Info);
            if (!hasCollider && NeedsCollider != null && SMEditorGUI.Note($"{NeedsCollider}: it has no collider.", MessageType.Warning, "Add One", "A box round all that is seen of it."))
                later += () => AddBox(Root.gameObject, false);
            if (isStatic && SMEditorGUI.Note("It is marked as static: it cannot move while the game runs.", MessageType.Warning, "Let It Move", "Takes the mark away, from its parts too."))
                later += () =>
                {
                    foreach (Transform t in Root.GetComponentsInChildren<Transform>(true))
                    {
                        Undo.RecordObject(t.gameObject, "Let it move");
                        GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                        EditorUtility.SetDirty(t.gameObject);
                    }
                };
        }

        /// <summary>Gives something a box collider round all that is seen of it.</summary>
        protected static BoxCollider AddBox(GameObject to, bool trigger, float least = 0f)
        {
            var box = Undo.AddComponent<BoxCollider>(to);
            box.isTrigger = trigger;
            if (DungeonModelParts.TryMeasure(to.transform, to.transform, out Bounds b))
            {
                float low = b.min.y;
                Vector3 size = b.size;
                size.y = Mathf.Max(size.y, least);
                box.center = new Vector3(b.center.x, low + size.y * 0.5f, b.center.z);
                box.size = size;
            }
            else
                box.center = Vector3.up * 0.5f;
            EditorUtility.SetDirty(to);
            return box;
        }

        // ------------------------------------------------------------------ how players use it

        private static readonly string[] beside = { "Does Nothing", "Uses It, Without A Key", "Uses It, Always" };
        private static readonly string[] besideMeans =
        {
            "Only the Interact key uses it.",
            "For players who have no Interact key at all (a bare test character): they use it by standing next to it.",
            "Whoever stands next to it uses it, without pressing anything.",
        };

        private void DrawUse()
        {
            SerializedProperty hold = P("interactHold"), uses = P("uses"), near = P("useDistance"), stand = P("standToUse"), after = P("holdToUse"), pause = P("cooldown");
            string often = uses.intValue == 0 ? "again and again" : uses.intValue == 1 ? "once" : $"{uses.intValue} times";
            if (!SMEditorGUI.Section("DungeonObject.Use", "How It Is Used", $"{(hold.floatValue > 0f ? $"hold {hold.floatValue:0.#} s" : "a press")}, {often}", false, "What players have to do, how near and how often."))
                return;
            DungeonFields.Number(hold, "Hold The Key", hold.floatValue <= 0f ? "seconds (0 = a press)" : "seconds");
            DungeonFields.Number(near, "How Near", "m", least: 0.3f);
            DungeonFields.Number(uses, "How Often", uses.intValue == 0 ? "= again and again" : uses.intValue == 1 ? "time (0 = no end)" : "times (0 = no end)");
            if (uses.intValue != 1)
                DungeonFields.Number(pause, "Then Wait", "seconds");
            int at = stand.boolValue ? 2 : after.floatValue > 0f ? 1 : 0;
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("Standing By It", "What happens when a player only stands next to it."));
            int now = EditorGUI.Popup(r, at, beside);
            if (now != at)
            {
                stand.boolValue = now == 2;
                if (now == 0)
                    after.floatValue = 0f;
                else if (after.floatValue <= 0f)
                    after.floatValue = 1.2f;
            }
            if (at > 0)
                DungeonFields.Number(after, "After", "seconds");
            SMEditorGUI.Explain(besideMeans[at]);
        }

        // ------------------------------------------------------------------ shared rows

        /// <summary>
        /// A part of the model: chosen from a menu of all its parts, or found by its name. <paramref name="byName"/>: the one that is
        /// found when none is chosen (null = none is).
        /// </summary>
        protected void Part(SerializedProperty property, string label, Transform byName, string none, string tooltip = null)
        {
            var now = property.objectReferenceValue as Transform;
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip ?? SMEditorGUI.TooltipOf(property)));
            string says = now != null ? now.name : byName != null ? $"{byName.name} (by its name)" : none;
            if (!EditorGUI.DropdownButton(r, SMEditorGUI.Text(says, "Which part of the model it is."), FocusType.Keyboard))
                return;
            string path = property.propertyPath;
            PartsMenu(r, byName != null ? $"By Its Name ({byName.name})" : none, now == null, t => t == now, t =>
            {
                serializedObject.Update();
                serializedObject.FindProperty(path).objectReferenceValue = t;
                serializedObject.ApplyModifiedProperties();
                Changed();
            });
        }

        /// <summary>Several parts of the model, in a list. <paramref name="byName"/>: those that are found when none is chosen.</summary>
        protected void Parts(SerializedProperty list, IReadOnlyList<Transform> byName, string add, string none)
        {
            var chosen = new List<Transform>();
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue is Transform t && t != null)
                    chosen.Add(t);
            bool own = chosen.Count > 0;
            string path = list.propertyPath;
            List<string> names = (own ? chosen : byName).Select(t => own ? t.name : t.name + " (by its name)").ToList();
            int hit = SMEditorGUI.Chosen(names, add, out Rect at, none, "Another part of the model.");
            if (hit >= 0 && own)
                later += () => Set(chosen.Where((_, i) => i != hit).ToList());
            else if (hit == -2 || hit >= 0)
                PartsMenu(at, "Those Named \"Leaf...\"", !own, chosen.Contains, t => Set(t == null ? new List<Transform>() : chosen.Contains(t) ? chosen.Where(c => c != t).ToList() : chosen.Append(t).ToList()));

            void Set(List<Transform> to)
            {
                serializedObject.Update();
                SerializedProperty all = serializedObject.FindProperty(path);
                all.arraySize = to.Count;
                for (int i = 0; i < to.Count; i++)
                    all.GetArrayElementAtIndex(i).objectReferenceValue = to[i];
                serializedObject.ApplyModifiedProperties();
                Changed();
            }
        }

        /// <summary>A menu of all the parts of the model, by where they hang.</summary>
        private void PartsMenu(Rect under, string none, bool isNone, Predicate<Transform> on, Action<Transform> chosen)
        {
            var menu = new GenericMenu();
            if (none != null)
            {
                menu.AddItem(new GUIContent(none.Replace('/', '-')), isNone, () => chosen(null));
                menu.AddSeparator("");
            }
            var names = new HashSet<string>();
            foreach (Transform t in Root.GetComponentsInChildren<Transform>(true))
            {
                if (t == Root)
                    continue;
                Transform part = t;
                // (Inside something else: written as "Body > Lid", because a menu item cannot be a sub-menu as well.)
                string name = part.name;
                for (Transform up = part.parent; up != null && up != Root; up = up.parent)
                    name = up.name + " > " + name;
                name = name.Replace('/', '-');
                for (int n = 2; !names.Add(name); n++)
                    name = $"{name.Split('#')[0].Trim()} #{n}";
                menu.AddItem(new GUIContent(name), on(part), () => chosen(part));
            }
            if (names.Count == 0)
                menu.AddDisabledItem(new GUIContent("The Model Is One Piece"));
            menu.DropDown(under);
        }

        /// <summary>
        /// A picture of it with a slider that moves its parts as the game does. <paramref name="rig"/>: see <see cref="PosedView.Draw"/>.
        /// <paramref name="from"/>: -1 when it moves to both sides.
        /// </summary>
        internal void Pose(PosedView view, string shut, string open, Func<GameObject, Action<float>> rig, float from = 0f)
        {
            Rect picture = EditorGUILayout.GetControlRect(false, 150f);
            view.Draw(picture, Root.gameObject, rig, from);
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            GUI.Label(row.Left(44f), from < 0f ? open : shut, SMEditorGUI.MutedRight);
            GUI.Label(row.Right(44f), open, SMEditorGUI.MutedLine);
            view.At = GUI.HorizontalSlider(row.rest, view.At, from, 1f);
        }

        /// <summary>Told when a part of the model was chosen: pictures of it are made anew.</summary>
        protected virtual void Changed() => LookAgain();

        /// <summary>
        /// The things of one kind that belong to this one, as names with a menu for more: those that stand in the open scenes, the
        /// nearest first. <paramref name="toggle"/> gets the one that was chosen, or whose × was pressed.
        /// </summary>
        internal void Linked<T>(IReadOnlyList<T> linked, IReadOnlyList<T> all, string add, string none, Action<T> toggle, Action<GenericMenu> more = null, string nobody = null) where T : Component
        {
            linked = linked.Where(l => l != null).ToList();
            int hit = SMEditorGUI.Chosen(linked.Select(l => l.name).ToList(), add, out Rect at, none, "What stands in the open scenes, the nearest first.");
            if (hit >= 0)
            {
                T it = linked[hit];
                later += () => toggle(it);
            }
            else if (hit == -2)
            {
                var menu = new GenericMenu();
                foreach ((T it, string name) in Named(all.Where(a => a != null && a != target)))
                    menu.AddItem(new GUIContent(name), linked.Contains(it), () => toggle(it));
                if (menu.GetItemCount() == 0)
                    menu.AddDisabledItem(new GUIContent(nobody ?? "There Is None In The Open Scenes"));
                if (more != null)
                {
                    menu.AddSeparator("");
                    more(menu);
                }
                menu.DropDown(at);
            }
        }

        /// <summary>Things of a scene with a name each that tells them apart: "Gate (4 m)", the nearest first.</summary>
        internal IEnumerable<(T it, string name)> Named<T>(IEnumerable<T> things) where T : Component
        {
            var names = new HashSet<string>();
            foreach (T it in things.OrderBy(t => (t.transform.position - Root.position).sqrMagnitude))
            {
                string name = $"{it.name.Replace('/', '-')}  ({(it.transform.position - Root.position).magnitude:0} m)";
                for (int n = 2; !names.Add(name); n++)
                    name = $"{it.name.Replace('/', '-')}  ({(it.transform.position - Root.position).magnitude:0} m, {n})";
                yield return (it, name);
            }
        }

        /// <summary>Everything of a kind that this one can be linked with: in the open scenes, or in the same prefab.</summary>
        internal List<T> Around<T>() where T : Component =>
            InPrefab ? Root.root.GetComponentsInChildren<T>(true).ToList() : UnityVersionCompat.FindObjectsByType<T>(FindObjectsInactive.Include).ToList();

        /// <summary>Writes something into another object, so that it can be undone.</summary>
        internal static void Write(Object to, Action<SerializedObject> what)
        {
            var so = new SerializedObject(to);
            what(so);
            so.ApplyModifiedProperties();
        }

        /// <summary>A line of buttons to try it with, while the game runs.</summary>
        protected static void Try(params (string label, string tooltip, bool works, Action act)[] buttons)
        {
            Rect r = EditorGUILayout.GetControlRect(false, 22f);
            float w = (r.width - (buttons.Length - 1) * 4f) / buttons.Length;
            for (int i = 0; i < buttons.Length; i++)
                using (new EditorGUI.DisabledScope(!buttons[i].works))
                    if (GUI.Button(new Rect(r.x + i * (w + 4f), r.y, w, r.height), SMEditorGUI.Text(buttons[i].label, buttons[i].tooltip)))
                        buttons[i].act();
        }

        /// <summary>A line of text with something in front of it.</summary>
        protected static void Says(string label, string what, string tooltip = null) =>
            GUI.Label(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text(label, tooltip)), SMEditorGUI.Text(what, tooltip ?? what), SMEditorGUI.RowName);

        /// <summary>The prefab something is of: itself, the one that is open, or the one it was made from. Null when it is none.</summary>
        internal static GameObject PrefabOf(Component c)
        {
            GameObject root = c.transform.root.gameObject;
            if (EditorUtility.IsPersistent(c))
                return root;
            PrefabStage stage = PrefabStageUtility.GetPrefabStage(c.gameObject);
            if (stage != null)
                return AssetDatabase.LoadAssetAtPath<GameObject>(stage.assetPath);
            GameObject nearest = PrefabUtility.GetNearestPrefabInstanceRoot(c.gameObject);
            return nearest != null ? PrefabUtility.GetCorrespondingObjectFromSource(nearest) : null;
        }

        // ------------------------------------------------------------------ in the scene

        /// <summary>What is drawn in the scene while it is selected.</summary>
        protected virtual void DrawInScene()
        {
        }

        protected virtual void OnSceneGUI()
        {
            if (targets.Length == 1 && target != null)
                DrawInScene();
        }

        /// <summary>A circle on the ground with a word at its edge.</summary>
        protected static void Ring(Vector3 at, float radius, Color color, string label = null)
        {
            using (new Handles.DrawingScope(color))
            {
                Handles.DrawWireDisc(at + Vector3.up * 0.03f, Vector3.up, radius);
                if (label != null)
                    Handles.Label(at + Vector3.right * radius, label);
            }
        }

        /// <summary>A dotted line to something it belongs to.</summary>
        protected static void Thread(Vector3 from, Vector3 to, Color color)
        {
            using (new Handles.DrawingScope(color))
                Handles.DrawDottedLine(from, to, 4f);
        }
    }

    /// <summary>
    /// The picture of an object whose parts can be moved, by the same code as in the game: a copy of it stands in a scene of its own.
    /// Drag the picture to look at it from another side.
    /// </summary>
    internal sealed class PosedView : IDisposable
    {
        private PreviewRenderUtility scene;
        private GameObject copy, of;
        private Action<float> pose;
        private Bounds bounds;
        private Vector2 turn;
        private float shown = float.NaN;
        private string problem;

        /// <param name="from">From where it is looked at first (degrees to the side, down).</param>
        public PosedView(Vector2? from = null) => turn = from ?? PropPictures.FromTheFront;

        /// <summary>How far it is open (0-1), as the slider below the picture says.</summary>
        public float At { get; set; }

        /// <summary>Makes a new copy at the next chance: a part was chosen, or the model is another one.</summary>
        public void Forget()
        {
            if (copy != null)
                Object.DestroyImmediate(copy);
            copy = null;
            of = null;
            pose = null;
            shown = float.NaN;
        }

        /// <summary>
        /// Draws it. <paramref name="rig"/> gets the copy and gives back what moves its parts (0 = shut ... 1 = open), or null when
        /// nothing moves.
        /// </summary>
        public void Draw(Rect r, GameObject model, Func<GameObject, Action<float>> rig, float from = 0f)
        {
            PropTurntable.Orbit(r, ref turn);
            if (Event.current.type != EventType.Repaint || r.width < 2f || r.height < 2f)
                return;
            if (of != model || copy == null)
                Copy(model, rig, from);
            if (problem != null)
            {
                SMEditorGUI.Paint(r, SMEditorGUI.GrooveColor);
                GUI.Label(r, problem, SMEditorGUI.Centred);
                return;
            }
            if (shown != At)
            {
                pose?.Invoke(At);
                shown = At;
            }
            PropModelView.Aim(scene.camera, bounds, turn, r.width / r.height);
            scene.BeginPreview(r, GUIStyle.none);
            scene.Render(true, false);
            scene.EndAndDrawPreview(r);
        }

        private void Copy(GameObject model, Func<GameObject, Action<float>> rig, float from)
        {
            Forget();
            of = model;
            problem = null;
            if (scene == null)
            {
                scene = new PreviewRenderUtility();
                PropModelView.SetUp(scene);
            }
            copy = Mirror(model.transform, null);
            copy.SetActive(true);
            scene.AddSingleGO(copy);
            // Seen from its own front, but turned over if it is turned over.
            copy.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Inverse(Heading(model.transform)) * model.transform.rotation);
            copy.transform.localScale = model.transform.lossyScale;
            try
            {
                pose = rig(copy);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            // As much room as it takes in every position.
            bool any = false;
            for (int i = 0; i <= 4; i++)
            {
                pose?.Invoke(Mathf.Lerp(from, 1f, i / 4f));
                if (!DungeonModelParts.TryMeasure(copy.transform, null, out Bounds b))
                    continue;
                if (any)
                    bounds.Encapsulate(b);
                else
                    bounds = b;
                any = true;
            }
            if (!any)
                problem = "There is nothing to see of it";
        }

        /// <summary>Which way something looks, however it is turned over: upright, with its right side to the right.</summary>
        public static Quaternion Heading(Transform t)
        {
            Vector3 right = Vector3.ProjectOnPlane(t.right, Vector3.up);
            if (right.sqrMagnitude < 0.01f)
                right = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            return Quaternion.LookRotation(Vector3.Cross(right, Vector3.up), Vector3.up);
        }

        /// <summary>A copy of what is seen of something, part by part, without its scripts (they would run while the game does).</summary>
        private static GameObject Mirror(Transform t, Transform parent)
        {
            var made = new GameObject(t.name) { hideFlags = HideFlags.HideAndDontSave };
            made.transform.SetParent(parent, false);
            made.transform.localPosition = t.localPosition;
            made.transform.localRotation = t.localRotation;
            made.transform.localScale = t.localScale;
            Renderer from = t.GetComponent<MeshRenderer>();
            Mesh mesh = null;
            if (from != null)
                mesh = t.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            else if (t.TryGetComponent(out SkinnedMeshRenderer skin))
            {
                from = skin;
                mesh = skin.sharedMesh;
            }
            if (mesh != null && from.enabled)
            {
                made.AddComponent<MeshFilter>().sharedMesh = mesh;
                made.AddComponent<MeshRenderer>().sharedMaterials = from.sharedMaterials;
            }
            for (int i = 0; i < t.childCount; i++)
                Mirror(t.GetChild(i), made.transform);
            made.SetActive(t.gameObject.activeSelf);
            return made;
        }

        /// <summary>The part of a copy that is the same as <paramref name="part"/> is in the original.</summary>
        public static Transform Same(Transform part, Transform original, Transform copy)
        {
            if (part == null || part == original)
                return part == null ? null : copy;
            Transform up = Same(part.parent, original, copy);
            return up != null && part.GetSiblingIndex() < up.childCount ? up.GetChild(part.GetSiblingIndex()) : null;
        }

        public void Dispose()
        {
            Forget();
            scene?.Cleanup();
            scene = null;
        }
    }
}
#endif
