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
    /// Inspector for a <see cref="DungeonManager"/>: which dungeon it builds and which one of them, when it is built and what its exit
    /// does, what rests while somebody is inside and whether mobs come back - with what is wrong and buttons that put it right. In
    /// Play mode it shows the building and what came out; outside of it a dungeon can be built in the scene to look at.
    /// </summary>
    [CustomEditor(typeof(DungeonManager))]
    public class DungeonManagerEditor : Editor
    {
        private const string Keys = "Manager.";

        private Action later;
        private SerializedObject returns;

        private void OnEnable() => PropPictures.Made += Repaint;

        private void OnDisable() => PropPictures.Made -= Repaint;

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        private SerializedProperty P(string path) => serializedObject.FindProperty(path);

        public override void OnInspectorGUI()
        {
            var m = (DungeonManager)target;
            bool prefab = EditorUtility.IsPersistent(m) || EditorSceneManager.IsPreviewSceneObject(m);
            using (new SMEditorGUI.Column(SMEditorGUI.Width))
            {
                serializedObject.Update();
                if (Application.isPlaying && !prefab)
                    DrawNow(m);
                DrawDungeon(m, prefab);
                DrawWhich(m, prefab);
                DrawBuilding();
                DrawInside(prefab);
                DrawReturning(m);
                if (!Application.isPlaying)
                    DrawTry(m, prefab);
                if (SMEditorGUI.Section(Keys + "Everything", "Everything", null, false, "Every setting under its own name."))
                    DrawPropertiesExcluding(serializedObject, "m_Script");
                serializedObject.ApplyModifiedProperties();
                Action now = later;
                later = null;
                now?.Invoke();
            }
        }

        // ------------------------------------------------------------------ which dungeon

        private void DrawDungeon(DungeonManager m, bool prefab)
        {
            SerializedProperty profile = P("profile");
            DungeonCard.Field(profile, "Dungeon");
            if (m.profile != null)
            {
                DungeonCard.Draw(m.profile);
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 24f), SMEditorGUI.Text("Open In The Dungeon Studio", "Everything about this dungeon in one window: its rooms, props, chests, mobs and look, beside a map that follows every change.")))
                    later += () => DungeonStudioWindow.Open(m.profile);
            }
            else
                SMEditorGUI.Note(prefab ? "It has no dungeon yet: press New and choose a kind. (A portal that names a dungeon of its own can do without.)" : "It has no dungeon yet: press New and choose a kind.", MessageType.Warning);

            bool onStart = P("generateOnStart").boolValue;
            if (prefab && onStart)
            {
                if (SMEditorGUI.Note("It builds a dungeon by itself as soon as it appears. A portal that uses it would get a second one, any other.", MessageType.Warning, "Turn It Off"))
                    P("generateOnStart").boolValue = false;
            }
            else
                SMEditorGUI.Explain(prefab
                    ? "For portals: each visit gets a copy of it far below the world, which builds the dungeon and is taken away when the players leave."
                    : onStart ? "It builds its dungeon as soon as the scene starts." : "It builds a dungeon when a portal or your code asks for one: Generate().");
            if (prefab && EditorUtility.IsPersistent(m) && GUI.Button(EditorGUILayout.GetControlRect(false, 18f), SMEditorGUI.Text("Make A Portal That Leads There", "Makes a portal beside it: a frame of stone with a trigger, a light, and this manager in it. It can be put into the world, or spawned by the terrain."), EditorStyles.miniButton))
                later += () => MakePortal(m);
        }

        private static void MakePortal(DungeonManager m)
        {
            string path = AssetDatabase.GetAssetPath(m);
            GameObject portal = PortalSetupMenu.CreatePortalPrefab(path.Substring(0, path.LastIndexOf('/')), m, null);
            PortalSetupMenu.OfferToAddToTerrain(portal);
            SMEditorGUI.Show(portal);
        }

        private void DrawWhich(DungeonManager m, bool prefab)
        {
            SerializedProperty request = P("request"), seed = request.FindPropertyRelative("seed"), size = request.FindPropertyRelative("size");
            if (!SMEditorGUI.Section(Keys + "Which", "Which One", seed.intValue == 0 ? "another one each time" : $"seed {seed.intValue}", !prefab, "What it makes on its own: at the start of the scene, by Generate() and with the buttons here. A portal asks for one by its place in the world, with its own size and difficulty."))
                return;
            if (prefab)
                SMEditorGUI.Explain("Only for what it builds by itself: a portal asks for a dungeon of its own, with its own size and difficulty.");
            RequestFields.Seed(seed, "any one");
            RequestFields.Size(size, m.profile);
            RequestFields.Difficulty(request.FindPropertyRelative("difficulty"));
            RequestFields.Floors(request.FindPropertyRelative("floorCount"), m.profile, (SizeClass)size.enumValueIndex);
            RequestFields.Layout(request.FindPropertyRelative("overrideStyle"), request.FindPropertyRelative("style"));
            DungeonFields.Number(request.FindPropertyRelative("depth"), "Deeper By", "dungeons (0 = the first)");
            DungeonFields.Words(request.FindPropertyRelative("label"), "Called");
        }

        // ------------------------------------------------------------------ building it

        // (In the order of DungeonPortal.PortalAction.)
        private static readonly string[] exits = { "Back To The World", "Done, Back To The World", "On To A Deeper One" };
        private static readonly string[] exitMeans =
        {
            "The players come back in front of the portal. The dungeon does not count as completed.",
            "The dungeon counts as completed (a portal that closes after that does), and the players come back in front of it.",
            "The way out leads into the next dungeon, which is a little harder; from there into the next.",
        };

        private void DrawBuilding()
        {
            if (!SMEditorGUI.Section(Keys + "Building", "From The Start To The Exit", null, true, "When it is built, how much of it before the players get in, and what the exit does."))
                return;
            DungeonFields.Toggle(P("generateOnStart"), "At The Start", "Builds a dungeon as soon as the scene starts: for a scene that is a dungeon, or to try one. Off for a prefab that a portal uses.");
            DungeonFields.Toggle(P("useWorkerThread"), "In The Background", null);
            if (!P("useWorkerThread").boolValue)
                SMEditorGUI.Explain("The game stands still while the dungeon is thought out (50 to 200 ms).");
            DungeonFields.Slider(P("playableFloors"), "Ready At First", 1f, 4f, P("playableFloors").intValue == 1 ? "floor" : "floors", "How many floors must be finished - with their mobs and what mobs need to find their way - before the players are let in. The deeper ones are built meanwhile. 1 = in soonest.");
            DungeonFields.Choice(P("exitPortalAction"), "At Its Exit", exits, exitMeans);
        }

        // ------------------------------------------------------------------ while somebody is inside

        private void DrawInside(bool prefab)
        {
            SerializedProperty rest = P("pauseWhileInside"), hidden = P("hideWhileInside");
            string note = rest.arraySize + hidden.arraySize == 0 ? "the world" : $"the world, {rest.arraySize + hidden.arraySize} more";
            if (!SMEditorGUI.Section(Keys + "Inside", "What Rests Meanwhile", note, false, "What is switched off while the players are in the dungeon."))
                return;
            SMEditorGUI.Explain("The terrain, the weather and whatever spawns things in the world rest by themselves while the players are inside. Name here what else should.");
            if (prefab)
                SMEditorGUI.Explain("(A prefab cannot name things of a scene. For that, put the manager into the scene and give that one to the portals.)");
            List(rest, "Components That Stop", o => o is Behaviour, "Drop objects here: what is on them stops");
            List(hidden, "Objects That Vanish", o => o is GameObject, "Drop objects here: they are hidden");
        }

        private void List(SerializedProperty list, string title, Func<Object, bool> takes, string drop)
        {
            GUILayout.Label(SMEditorGUI.Text(title, SMEditorGUI.TooltipOf(list)), EditorStyles.miniBoldLabel);
            for (int i = 0; i < list.arraySize; i++)
            {
                var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
                int at = i;
                if (GUI.Button(row.Right(18f, 2f), SMEditorGUI.Text("×", "Takes it off the list."), SMEditorGUI.Cross))
                    later += () => Edit(list.propertyPath, l => TakeOut(l, at));
                EditorGUI.ObjectField(row.rest, list.GetArrayElementAtIndex(i), GUIContent.none);
            }
            Rect zone = EditorGUILayout.GetControlRect(false, 26f);
            List<Object> dropped = SMEditorGUI.Dropped<Object>(zone, o => takes(o) || o is GameObject);
            GUI.Label(zone, drop, SMEditorGUI.DropStyle);
            if (dropped == null)
                return;
            var menu = new GenericMenu();
            foreach (Object o in dropped)
            {
                if (takes(o))
                {
                    later += () => Edit(list.propertyPath, l => PutIn(l, o));
                    continue;
                }
                // (An object dropped where components belong: ask which of them, when it has several.)
                Behaviour[] on = ((GameObject)o).GetComponents<Behaviour>();
                if (on.Length == 1)
                    later += () => Edit(list.propertyPath, l => PutIn(l, on[0]));
                else
                    foreach (Behaviour b in on)
                        menu.AddItem(new GUIContent($"{o.name.Replace('/', '-')}: {ObjectNames.NicifyVariableName(b.GetType().Name)}"), false, () => Edit(list.propertyPath, l => PutIn(l, b)));
            }
            if (menu.GetItemCount() > 0)
                menu.ShowAsContext();
        }

        private void Edit(string path, Action<SerializedProperty> change)
        {
            serializedObject.Update();
            change(P(path));
            serializedObject.ApplyModifiedProperties();
        }

        private static void PutIn(SerializedProperty list, Object o)
        {
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == o)
                    return;
            list.arraySize++;
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = o;
        }

        private static void TakeOut(SerializedProperty list, int at)
        {
            if (at >= list.arraySize)
                return;
            list.GetArrayElementAtIndex(at).objectReferenceValue = null;
            list.DeleteArrayElementAtIndex(at);
        }

        // ------------------------------------------------------------------ mobs that come back

        private void DrawReturning(DungeonManager m)
        {
            var director = m.GetComponent<DungeonRespawnDirector>();
            bool on = director != null && director.enabled;
            if (!SMEditorGUI.Section(Keys + "Returning", "Mobs That Come Back", on ? "yes" : "no", false, "Whether new mobs come after a while in place of those that were killed."))
                return;
            bool wants = EditorGUI.Toggle(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("They Come Back", "Puts a Dungeon Respawn Director beside the manager, which brings mobs back where the dungeon had put them: never at the entrance, never in sight."), on);
            if (wants != on)
                later += () => Returning(m, wants);
            if (!on)
            {
                SMEditorGUI.Explain("A mob that is killed stays dead.");
                return;
            }
            if (returns == null || returns.targetObject != director)
                returns = new SerializedObject(director);
            returns.Update();
            SerializedProperty interval = returns.FindProperty("interval");
            EditorGUI.BeginChangeCheck();
            Vector2 every = DungeonFields.FromTo("One Every", interval.vector2Value, "seconds", SMEditorGUI.TooltipOf(interval));
            if (EditorGUI.EndChangeCheck())
                interval.vector2Value = every;
            DungeonFields.Chance(returns.FindProperty("maxShareAlive"), "Up To", "It stops when this share of the mobs the floor had at first is alive.");
            DungeonFields.Number(returns.FindProperty("minDistance"), "Not Within", "m of a player");
            DungeonFields.Toggle(returns.FindProperty("avoidCameraView"), "Out Of Sight");
            returns.ApplyModifiedProperties();
        }

        private static void Returning(DungeonManager m, bool on)
        {
            var director = m.GetComponent<DungeonRespawnDirector>();
            if (director == null)
                director = Undo.AddComponent<DungeonRespawnDirector>(m.gameObject);
            SMEditorGUI.Change(director, "Mobs that come back", () =>
            {
                director.enabled = on;
                director.manager = m;
            });
        }

        // ------------------------------------------------------------------ trying it

        private void DrawTry(DungeonManager m, bool prefab)
        {
            if (m.profile == null || !SMEditorGUI.Section(Keys + "Try", "Look At One", null, true, "Builds one in the open scene, without starting the game."))
                return;
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
            bool there = DungeonSceneBuild.Exists;
            if (there && GUI.Button(row.Right(70f), SMEditorGUI.Text("Remove It", "Takes the dungeon out of the scene again.")))
                later += DungeonSceneBuild.Clear;
            if (GUI.Button(row.rest, SMEditorGUI.Text(there ? "Build Another" : "Build One In The Scene", "Builds a whole dungeon in the open scene to walk around in with the camera. It is only for looking: it is not saved with the scene's own things and can be removed again.")))
            {
                DungeonRequest request = m.request != null ? m.request.Clone() : new DungeonRequest();
                if (request.seed == 0)
                    request.seed = UnityEngine.Random.Range(1, 1000000);
                later += () => DungeonSceneBuild.Build(m.profile, request);
            }
            SMEditorGUI.Explain("In the Dungeon Studio, on the page Test, there is a map of one, and the figures of twenty.");
        }

        private void DrawNow(DungeonManager m)
        {
            DungeonLayout l = m.Current != null ? m.Current.Layout : null;
            if (!SMEditorGUI.Section(Keys + "Now", "Now", m.IsGenerating ? "building" : l != null ? "built" : "nothing built"))
                return;
            if (m.IsGenerating)
                SMEditorGUI.Bar(EditorGUILayout.GetControlRect(false, 18f), m.Progress, $"{m.Status}  {SMEditorGUI.Percent(m.Progress)}");
            else if (l == null)
                SMEditorGUI.Caption(m.Status);
            if (l != null)
            {
                GUILayout.Label($"Seed {l.Seed}: {l.Floors.Count} floor{(l.Floors.Count == 1 ? "" : "s")}, {l.Floors.Sum(f => f.Areas.Count)} rooms, {DungeonFigures.Of(l, PreviewThings.Chests)} chests, {DungeonFigures.Of(l, PreviewThings.Mobs)} mobs, {DungeonFigures.WayThrough(l):#,0} m to the exit.", SMEditorGUI.Wrapped);
                if (m.request != null && m.request.seed != l.Seed)
                {
                    var seeds = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 18f));
                    if (GUI.Button(seeds.Left(92f), SMEditorGUI.Text("Keep This Seed", "Always this dungeon from now on. (While playing, what is changed on an object of the scene is gone afterwards: copy the number then.)"), EditorStyles.miniButton))
                        P("request").FindPropertyRelative("seed").intValue = l.Seed;
                    if (GUI.Button(seeds.Left(50f), SMEditorGUI.Text("Copy", "Puts the number on the clipboard."), EditorStyles.miniButton))
                        EditorGUIUtility.systemCopyBuffer = l.Seed.ToString();
                }
            }

            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 22f));
            float each = Mathf.Floor((row.rest.width - 8f) / 3f);
            using (new EditorGUI.DisabledScope(m.profile == null || m.IsGenerating))
            {
                if (GUI.Button(row.Left(each), SMEditorGUI.Text("Another", "Builds one with another seed.")))
                    later += () => Generate(m, UnityEngine.Random.Range(1, 1000000));
                if (GUI.Button(row.Left(each), SMEditorGUI.Text("Again", "Builds the one described below: with its seed the same again, without one any other.")))
                    later += () => m.Generate();
            }
            using (new EditorGUI.DisabledScope(!m.IsGenerating && l == null))
                if (GUI.Button(row.rest, SMEditorGUI.Text(m.IsGenerating ? "Stop" : "Take It Away")))
                    later += () =>
                    {
                        m.Cancel();
                        m.Clear();
                    };
            DrawVisit(m);
            DrawReport(m);
        }

        private static void Generate(DungeonManager m, int seed)
        {
            DungeonRequest request = m.request != null ? m.request.Clone() : new DungeonRequest();
            request.seed = seed;
            m.Generate(request);
        }

        /// <summary>Sends the player of this machine in or back, to try it without a portal.</summary>
        private void DrawVisit(DungeonManager m)
        {
            CombatEntity local = PlayerLocator.Local;
            if (local == null || !GameNet.NetAuthority.IsServer)
                return;
            GameObject who = PlayerLocator.MovableRoot(local);
            DungeonRun run = DungeonSession.RunOf(who);
            if (run != null)
            {
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 20f), SMEditorGUI.Text("Bring Me Back", "The player leaves the dungeon and comes back to where they were.")))
                    later += () => DungeonSession.Exit(run, false);
                return;
            }
            using (new EditorGUI.DisabledScope(m.profile == null || m.IsGenerating || !DungeonSession.CanEnterFor(who)))
                if (GUI.Button(EditorGUILayout.GetControlRect(false, 20f), SMEditorGUI.Text("Send Me In", "Builds the dungeon described below and puts the player at its entrance, as a portal does; at its exit they come back to where they are now.")))
                    later += () => DungeonSession.Enter(who, m.request != null ? m.request.Clone() : new DungeonRequest(), m);
        }

        private static void DrawReport(DungeonManager m)
        {
            GenerationReport report = m.LastReport;
            if (report == null)
                return;
            bool open = SMEditorGUI.IsOpen(Keys + "Report", false), now = EditorGUILayout.Foldout(open, $"How It Went ({report.TotalMilliseconds:0} ms{(report.Attempts > 1 ? $", {report.Attempts} attempts" : "")})", true);
            if (open != now)
                SMEditorGUI.SetOpen(Keys + "Report", now);
            if (!open)
                return;
            foreach (GenerationReport.StageTime s in report.Stages.OrderByDescending(s => s.Milliseconds).Take(5))
                SMEditorGUI.Caption($"{ObjectNames.NicifyVariableName(s.Stage)}: {s.Milliseconds:0.0} ms");
            foreach (string w in report.Warnings.Take(8))
                SMEditorGUI.Explain("• " + w);
            if (report.Warnings.Count > 8)
                SMEditorGUI.Explain($"… and {report.Warnings.Count - 8} more.");
        }
    }
}
#endif
