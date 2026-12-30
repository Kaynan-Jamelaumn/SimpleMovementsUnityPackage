#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// The rooms of a test dungeon as players will see them. The game's own builder makes them - walls, tile kit, doors, props,
    /// lamps, the theme's light and fog - in a scene of its own that only this picture shows. One looks around from inside, or
    /// from above with the ceiling taken off. When something changes, new rooms are made in the background and take the place of
    /// the old ones once they are there. Belongs to one window or inspector, which disposes of it.
    /// </summary>
    internal sealed class DungeonRoomView : IDisposable
    {
        /// <summary>A place to look at.</summary>
        private sealed class Place
        {
            public string Name;
            public Area Area;
            public List<int> Cells;
            public Vector2 Eye;
            public float Turn;
        }

        /// <summary>The rooms of one dungeon, built.</summary>
        private sealed class Rooms
        {
            public DungeonLayout Layout;
            /// <summary>Which of its floors was built.</summary>
            public int Floor;
            public DungeonBuilder Builder;
            public GameObject Stage;
            public Light[] Lights;
            public readonly List<Place> Places = new List<Place>();

            public void Destroy()
            {
                Builder?.Teardown();
                if (Stage != null)
                    Object.DestroyImmediate(Stage);
            }
        }

        /// <summary>Rooms in the making: planned on another thread, then built a little at a time, out of sight.</summary>
        private sealed class Job
        {
            public readonly WorkToken Token = new WorkToken();
            public readonly Rooms Rooms = new Rooms();
            public CompiledProfile Compiled;
            public Task<(DungeonLayout layout, List<FloorMeshData> meshes)> Plan;
            public IEnumerator Build;
        }

        /// <summary>Height of the eyes above the floor, and where the room is cut open when seen from above (metres).</summary>
        private const float EyeHeight = 1.7f, CutHeight = 3.1f;
        /// <summary>How long nothing must have changed before new rooms are made, and how much of a moment is spent on them (seconds).</summary>
        private const double Pause = 0.5, Slice = 0.014;
        private static readonly int Hint = "DungeonRoomView".GetHashCode();
        private static readonly string[] views = { "Inside", "Above" }, lamps = { "Game Light", "Bright" };

        private readonly Action repaint;

        // What is shown: the rooms of a small dungeon it makes from a profile, or those of a floor it was given.
        private TestDungeon given;
        private int floor;
        private DungeonProfile profile;
        private DungeonTheme theme;
        private DungeonType type;
        private int seed = 1;
        private AreaRole askedRole = AreaRole.None;
        private string askedTag;
        private bool fromAbove, bright;

        // What was built for it, and what is being built.
        private PreviewRenderUtility scene;
        private Rooms rooms;
        private Job job;
        private int at;
        private string problem;

        // When to build it again, and when to draw it again.
        private long builtFor, paintedFor;
        private double due;
        private bool waiting;
        private Texture picture;
        private Vector2 pictureSize;
        private bool redraw;

        private Vector2 look;                         // to the side, down (degrees), from inside
        private Vector2 orbit = new Vector2(20f, 62f); // the same, from above

        public DungeonRoomView(Action repaint)
        {
            this.repaint = repaint;
            EditorApplication.playModeStateChanged += PlayModeChanged;
        }

        /// <summary>
        /// Which dungeon the rooms are from: a profile's, or any one of that kind (<paramref name="of"/> = null), with
        /// <paramref name="look"/> as its theme.
        /// </summary>
        public void Set(DungeonProfile of, DungeonType kind, DungeonTheme look)
        {
            given = null;
            floor = 0;
            profile = of;
            type = of != null ? DungeonTypes.Of(of) : kind;
            theme = look;
        }

        /// <summary>Shows the rooms on a floor of a test dungeon that is made elsewhere (for a map beside this picture).</summary>
        public void Set(TestDungeon of, int floor)
        {
            given = of;
            this.floor = floor;
            CompiledProfile c = of.Compiled;
            profile = c?.Source;
            type = c != null ? c.Type : DungeonType.Classic;
            theme = c?.Theme;
        }

        /// <summary>The room that is shown (null = none, or a passage).</summary>
        public Area Shown => Places.Count > 0 ? Places[at].Area : null;

        /// <summary>The dungeon the rooms are from.</summary>
        public DungeonLayout Layout => rooms?.Layout;

        /// <summary>Goes to a room of the dungeon that is shown. False = it is not there (yet).</summary>
        public bool Show(Area a)
        {
            int there = a == null ? -1 : Places.FindIndex(p => p.Area == a);
            if (there >= 0 && there != at)
                Go(there);
            return there >= 0;
        }

        /// <summary>Shows a room with this role, or (Custom, or no role) with this tag.</summary>
        public void Ask(AreaRole role, string tag)
        {
            if (askedRole == role && askedTag == tag)
                return;
            askedRole = role;
            askedTag = tag;
            int there = rooms != null ? Places.FindIndex(IsAsked) : -1;
            if (there >= 0)
                Go(there);
            else
                builtFor = 0;
        }

        private static readonly List<Place> none = new List<Place>();
        private List<Place> Places => rooms != null ? rooms.Places : none;

        private bool Asks => askedRole != AreaRole.None || !string.IsNullOrEmpty(askedTag);

        private bool IsAsked(Place p) => p.Area != null && Asks &&
            (string.IsNullOrEmpty(askedTag) ? p.Area.Role == askedRole : p.Area.Tag == askedTag && (askedRole == AreaRole.None || p.Area.Role == askedRole));

        // ------------------------------------------------------------------ drawing

        /// <summary>The line above the picture: which room, from where, in which light, another dungeon.</summary>
        public void DrawBar()
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            if (given == null && GUI.Button(row.Right(64f), SMEditorGUI.Text("Another", "Rooms of another test dungeon."), EditorStyles.miniButton))
            {
                seed++;
                builtFor = 0;
            }
            float half = Mathf.Min(150f, row.rest.width * 0.36f);
            Rect lamp = row.rest.width > 420f ? row.Right(half) : default, from = row.Right(half);
            Set(ref fromAbove, GUI.Toolbar(from, fromAbove ? 1 : 0, views, EditorStyles.miniButton) == 1);
            if (lamp.width > 0f)
                Set(ref bright, GUI.Toolbar(lamp, bright ? 1 : 0, lamps, EditorStyles.miniButton) == 1);
            using (new EditorGUI.DisabledScope(Places.Count < 2))
            {
                if (GUI.Button(row.Left(22f, 0f), SMEditorGUI.Text("‹", "The room before."), EditorStyles.miniButtonLeft))
                    Go((at + Places.Count - 1) % Places.Count);
                if (GUI.Button(row.Right(22f), SMEditorGUI.Text("›", "The next room."), EditorStyles.miniButtonRight))
                    Go((at + 1) % Places.Count);
                Rect name = row.rest;
                if (EditorGUI.DropdownButton(name, SMEditorGUI.Text(Places.Count > 0 ? Places[at].Name : "", "Which room."), FocusType.Passive, EditorStyles.miniPullDown))
                {
                    var menu = new GenericMenu();
                    for (int i = 0; i < Places.Count; i++)
                    {
                        string to = Places[i].Name;
                        menu.AddItem(new GUIContent(to), i == at, () =>
                        {
                            Go(Mathf.Max(0, Places.FindIndex(p => p.Name == to)));
                            repaint();
                        });
                    }
                    menu.DropDown(name);
                }
            }
        }

        private void Set(ref bool field, bool value)
        {
            if (field == value)
                return;
            field = value;
            redraw = true;
        }

        /// <summary>The picture; dragging it looks around.</summary>
        public void Draw(Rect r)
        {
            int id = GUIUtility.GetControlID(Hint, FocusType.Keyboard, r);
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Say(r, "Not while the game runs.");
                return;
            }
            Turn(r, id);
            if (Event.current.type != EventType.Repaint || r.width < 8f || r.height < 8f)
                return;
            Keep();
            if (rooms == null)
            {
                Say(r, problem ?? (given != null && given.Layout == null ? "" : "Building the rooms..."));
                return;
            }
            if (picture == null || redraw || pictureSize != r.size)
                Take(r);
            GUI.DrawTexture(r, picture, ScaleMode.StretchToFill, false);
            if (problem != null || job != null)
            {
                float high = problem != null ? 32f : 18f;
                var note = new Rect(r.x + 6f, r.yMax - high - 6f, problem != null ? r.width - 12f : 72f, high);
                EditorGUI.DrawRect(note, new Color(0f, 0f, 0f, 0.6f));
                GUI.Label(note, SMEditorGUI.Text(problem ?? "changing...", problem), OnPicture);
            }
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Orbit);
        }

        private static GUIStyle onPicture;
        private static GUIStyle OnPicture => onPicture ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, wordWrap = true, padding = new RectOffset(5, 5, 0, 0), normal = { textColor = new Color(0.9f, 0.9f, 0.9f) } };

        /// <summary>The line below the picture: what one sees.</summary>
        public string Caption
        {
            get
            {
                if (Places.Count == 0)
                    return "";
                Place p = Places[at];
                TileGrid g = Grid;
                float highest = 0f, cs = rooms.Layout.CellSize;
                foreach (int c in p.Cells)
                    highest = Mathf.Max(highest, g.CeilingHeight[c] - g.FloorHeight[c]);
                string size = p.Area != null ? $"{p.Area.Bounds.width * cs:0.#} × {p.Area.Bounds.height * cs:0.#} m, " : "";
                string how = fromAbove ? "drag it to turn it" : "drag to look around, click it to walk with the arrow keys";
                return $"{size}{highest:0.#} m high · {how}";
            }
        }

        private static void Say(Rect r, string text)
        {
            SMEditorGUI.Paint(r, SMEditorGUI.GrooveColor);
            GUI.Label(r, text, SMEditorGUI.Centred);
        }

        private TileGrid Grid => rooms.Layout.Floors[rooms.Floor].Grid;

        private void Turn(Rect r, int id)
        {
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition):
                    GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    if (fromAbove)
                        orbit = new Vector2(Mathf.Repeat(orbit.x + e.delta.x * 0.6f, 360f), Mathf.Clamp(orbit.y + e.delta.y * 0.4f, 25f, 89f));
                    else
                        look = new Vector2(Mathf.Repeat(look.x + e.delta.x * 0.3f, 360f), Mathf.Clamp(look.y + e.delta.y * 0.3f, -80f, 80f));
                    redraw = true;
                    repaint();
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
                case EventType.ScrollWheel when !fromAbove && GUIUtility.keyboardControl == id && r.Contains(e.mousePosition):
                    Walk(0f, -Mathf.Sign(e.delta.y));
                    e.Use();
                    break;
                case EventType.KeyDown when !fromAbove && GUIUtility.keyboardControl == id:
                    switch (e.keyCode)
                    {
                        case KeyCode.UpArrow: Walk(0f, 1f); break;
                        case KeyCode.DownArrow: Walk(0f, -1f); break;
                        case KeyCode.LeftArrow: Walk(-1f, 0f); break;
                        case KeyCode.RightArrow: Walk(1f, 0f); break;
                        default: return;
                    }
                    e.Use();
                    break;
            }
        }

        /// <summary>A step of the eyes, as far as there is floor (through doors too).</summary>
        private void Walk(float aside, float ahead)
        {
            if (Places.Count == 0)
                return;
            Place p = Places[at];
            float rad = look.x * Mathf.Deg2Rad, cs = rooms.Layout.CellSize, step = 0.5f / cs;
            Vector2 go = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * ahead + new Vector2(Mathf.Cos(rad), -Mathf.Sin(rad)) * aside;
            foreach (Vector2 way in new[] { go, new Vector2(go.x, 0f), new Vector2(0f, go.y) })   // (else along the wall)
            {
                Vector2 to = p.Eye + way * step;
                if (way.sqrMagnitude < 0.01f || !IsFree(to, 0.25f / cs))
                    continue;
                p.Eye = to;
                redraw = true;
                repaint();
                return;
            }
        }

        private bool IsFree(Vector2 where, float around)
        {
            TileGrid g = Grid;
            for (int k = 0; k < 4; k++)
            {
                int x = Mathf.FloorToInt(where.x + ((k & 1) == 0 ? -around : around)), y = Mathf.FloorToInt(where.y + ((k & 2) == 0 ? -around : around));
                if (!g.InBounds(x, y) || !g.IsWalkable(g.Index(x, y)))
                    return false;
            }
            return true;
        }

        private void Go(int to)
        {
            at = to;
            look = new Vector2(Places[at].Turn, 6f);
            redraw = true;
        }

        // ------------------------------------------------------------------ the picture

        private void Take(Rect r)
        {
            Place p = Places[at];
            Camera camera = scene.camera;
            camera.cullingMask = -1;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.ResetProjectionMatrix();
            bool foggy = !bright && !fromAbove && theme != null && theme.applyAtmosphere && theme.fog;
            Color dark = new Color(0.21f, 0.23f, 0.26f), fogs = Color.black;
            float dense = 0f;
            if (theme != null && theme.applyAtmosphere)
            {
                bool twist = profile == null || profile.floorModifiers == null || profile.floorModifiers.atmosphere;
                DungeonAtmosphere.Of(theme, twist ? rooms.Layout.Floors[rooms.Floor].Spec.Modifier : FloorModifier.None, out dark, out fogs, out dense);
            }
            camera.backgroundColor = foggy ? fogs : fromAbove ? new Color(0.1f, 0.1f, 0.11f) : Color.black;
            scene.ambientColor = fromAbove ? new Color(0.42f, 0.42f, 0.45f) : bright ? new Color(0.5f, 0.5f, 0.52f) : dark;
            scene.lights[0].intensity = fromAbove ? 0.9f : bright ? 0.6f : 0f;
            scene.lights[0].transform.rotation = Quaternion.Euler(58f, 150f, 0f);
            scene.lights[1].intensity = 0f;
            if (fromAbove)
                LookFromAbove(camera, p, r.width / r.height);
            else
                LookFromInside(camera, p);
            LightLamps(camera.transform.position);

            scene.BeginPreview(r, GUIStyle.none);
            // (The preview has light settings of its own now. Should that ever not be so, the scene gets its own back.)
            bool fog = RenderSettings.fog;
            Color fogColor = RenderSettings.fogColor;
            FogMode fogMode = RenderSettings.fogMode;
            float fogDensity = RenderSettings.fogDensity;
            try
            {
                RenderSettings.fog = foggy;
                if (foggy)
                {
                    RenderSettings.fogColor = fogs;
                    RenderSettings.fogMode = FogMode.ExponentialSquared;
                    RenderSettings.fogDensity = dense;
                }
                if (fromAbove)
                    CutOpen(camera, HeightOf(p) + CutHeight);
                scene.Render(true, false);
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderSettings.fogColor = fogColor;
                RenderSettings.fogMode = fogMode;
                RenderSettings.fogDensity = fogDensity;
                picture = scene.EndPreview();
            }
            pictureSize = r.size;
            redraw = false;
        }

        private void LookFromInside(Camera camera, Place p)
        {
            TileGrid g = Grid;
            int cell = g.Index(Mathf.FloorToInt(p.Eye.x), Mathf.FloorToInt(p.Eye.y));
            float cs = rooms.Layout.CellSize;
            camera.fieldOfView = 62f;
            camera.nearClipPlane = 0.06f;
            camera.farClipPlane = 140f;
            camera.transform.SetPositionAndRotation(new Vector3(p.Eye.x * cs, GridSurface.Floor(g, cell, p.Eye) + EyeHeight, p.Eye.y * cs), Quaternion.Euler(look.y, look.x, 0f));
        }

        private void LookFromAbove(Camera camera, Place p, float aspect)
        {
            TileGrid g = Grid;
            float cs = rooms.Layout.CellSize;
            var b = new Bounds();
            for (int i = 0; i < p.Cells.Count; i++)
            {
                var middle = new Vector3((g.X(p.Cells[i]) + 0.5f) * cs, g.FloorHeight[p.Cells[i]] + CutHeight * 0.5f, (g.Y(p.Cells[i]) + 0.5f) * cs);
                var cell = new Bounds(middle, new Vector3(cs * 1.6f, CutHeight, cs * 1.6f));
                if (i == 0)
                    b = cell;
                else
                    b.Encapsulate(cell);
            }
            camera.fieldOfView = 30f;
            PropModelView.Aim(camera, b, orbit, aspect);
            camera.nearClipPlane = 0.3f;
            camera.farClipPlane = 400f;
        }

        /// <summary>Leaves away everything above a height: the camera's near plane becomes that plane.</summary>
        private static void CutOpen(Camera camera, float height)
        {
            Matrix4x4 toCamera = camera.worldToCameraMatrix;
            Vector3 on = toCamera.MultiplyPoint(new Vector3(0f, height, 0f)), below = toCamera.MultiplyVector(Vector3.down).normalized;
            camera.projectionMatrix = camera.CalculateObliqueMatrix(new Vector4(below.x, below.y, below.z, -Vector3.Dot(on, below)));
        }

        private float HeightOf(Place p)
        {
            float lowest = float.MaxValue;
            foreach (int c in p.Cells)
                lowest = Mathf.Min(lowest, Grid.FloorHeight[c]);
            return lowest;
        }

        /// <summary>The lamps nearest to the eyes only, as in the game (Build > Max Lamps Lit).</summary>
        private void LightLamps(Vector3 eyes)
        {
            int most = profile != null && profile.build != null && profile.build.maxLampsLit > 0 ? profile.build.maxLampsLit : 28;
            Vector2 there = Places[at].Eye * rooms.Layout.CellSize;
            Vector3 middle = fromAbove ? new Vector3(there.x, 0f, there.y) : eyes;
            Light[] lights = rooms.Lights;
            Array.Sort(lights, (a, b) => (a.transform.position - middle).sqrMagnitude.CompareTo((b.transform.position - middle).sqrMagnitude));
            for (int i = 0; i < lights.Length; i++)
                lights[i].enabled = i < most;
        }

        // ------------------------------------------------------------------ building

        /// <summary>Sees whether what is shown is still true; if not, new rooms are made once nothing has changed for a moment.</summary>
        private void Keep()
        {
            long paint = MaterialsStamp();
            redraw |= paint != paintedFor;
            paintedFor = paint;
            if (given != null && given.Layout == null)
                return;
            long now = Stamp();
            if (now == builtFor)
                return;
            bool first = rooms == null && problem == null;
            due = EditorApplication.timeSinceStartup + (first ? 0.0 : builtFor == 0 || given != null ? 0.05 : Pause);
            builtFor = now;
            Drop(ref job);
            Wait(true);
        }

        /// <summary>Changes when one of the theme's materials is edited: then the picture is drawn again, nothing is built.</summary>
        private long MaterialsStamp()
        {
            long s = 0;
            if (theme != null)
                foreach (Material m in new[] { theme.builtFloor, theme.builtWall, theme.builtCeiling, theme.caveFloor, theme.caveWall, theme.caveCeiling, theme.stairs, theme.trim, theme.liquid, theme.voidMaterial })
                    s = s * 31 + (m != null ? EditorUtility.GetDirtyCount(m) : 0);
            return s;
        }

        private long Stamp() => given != null ? -1L - (given.Version * 64L + floor) : DungeonEdits.Of(profile, theme, seed * 32L + (int)type);

        private void Wait(bool on)
        {
            if (waiting == on)
                return;
            waiting = on;
            if (on)
                EditorApplication.update += Step;
            else
                EditorApplication.update -= Step;
        }

        private void Step()
        {
            double now = EditorApplication.timeSinceStartup;
            try
            {
                if (job == null)
                {
                    if (now < due)
                        return;
                    Begin();
                }
                else if (job.Build == null)
                {
                    if (!job.Plan.IsCompleted)
                        return;
                    StartBuilding();
                }
                else
                    for (bool more = true; more && EditorApplication.timeSinceStartup - now < Slice;)
                        if (!(more = job.Build.MoveNext()))
                            Finish();
            }
            catch (Exception e)
            {
                Drop(ref job);
                Wait(false);
                Exception why = e is AggregateException all ? all.GetBaseException() : e;
                bool cannot = why is DungeonGenerationException;
                problem = (cannot ? "No dungeon could be made with these settings: " : "The rooms could not be built: ") + why.Message.Split('\n')[0];
                if (!cannot)
                    Debug.LogException(why);
            }
            if (job == null)
                repaint();
        }

        private void Begin()
        {
            if (given != null)
            {
                // (The layout is there, and nothing changes it any more.)
                DungeonLayout layout = given.Layout;
                CompiledProfile with = given.Compiled;
                int f = Mathf.Clamp(floor, 0, layout.Floors.Count - 1);
                job = new Job { Compiled = with, Plan = Task.Run(() => (layout, new List<FloorMeshData> { DungeonMeshing.BuildFloor(layout, with, f) })) };
                job.Rooms.Floor = f;
                return;
            }
            var j = new Job { Compiled = Compile() };
            DungeonPipeline pipeline = DungeonPipeline.CreateDefault(j.Compiled.CustomStages);
            int of = 2027 + seed * 7919;
            Func<DungeonLayout, bool> fits = Asks ? l => l.Floors[0].Areas.Exists(a => a.Cells.Count > 0 && IsAsked(new Place { Area = a })) : (Func<DungeonLayout, bool>)null;
            j.Plan = Task.Run(() =>
            {
                DungeonLayout layout = PlanOne(pipeline, j.Compiled, of, fits, j.Token);
                return (layout, DungeonMeshing.BuildAll(layout, j.Compiled));
            });
            job = j;
        }

        /// <summary>A test dungeon - one that has the room that was asked for, if one of a few has.</summary>
        private static DungeonLayout PlanOne(DungeonPipeline pipeline, CompiledProfile compiled, int seed, Func<DungeonLayout, bool> fits, WorkToken token)
        {
            DungeonLayout first = null;
            for (int turn = 0; turn < (fits != null ? 6 : 1); turn++)
            {
                DungeonLayout made = pipeline.Generate(new DungeonRequest { seed = seed + turn * 104729, size = SizeClass.Small }, compiled, token);
                first ??= made;
                if (fits == null || fits(made))
                    return made;
            }
            return first;
        }

        private void StartBuilding()
        {
            (DungeonLayout layout, List<FloorMeshData> meshes) = job.Plan.Result;   // (throws what went wrong)
            scene ??= new PreviewRenderUtility();
            Rooms r = job.Rooms;
            r.Layout = layout;
            while (meshes.Count <= r.Floor)
                meshes.Insert(0, null);
            r.Stage = new GameObject("Dungeon Room View") { hideFlags = HideFlags.HideAndDontSave };
            r.Stage.SetActive(false);
            scene.AddSingleGO(r.Stage);
            r.Stage.transform.position = new Vector3(0f, -layout.Floors[r.Floor].Spec.BaseY, 0f);   // (the floor is at 0)
            r.Builder = new DungeonBuilder(job.Compiled, layout, meshes, new DungeonObjectPool());
            r.Builder.BeginReplica(r.Stage.transform, layout.Floors.Count, "Rooms", new DungeonBuilder.Settings());
            job.Build = r.Builder.BuildReplicaFloor(r.Floor);
        }

        private void Finish()
        {
            Rooms made = job.Rooms, before = rooms;
            string there = Places.Count > 0 ? Places[at].Name : null;
            Vector2 eye = there != null ? Places[at].Eye : default, was = look;
            ListPlaces(made);
            made.Lights = made.Stage.GetComponentsInChildren<Light>(true);
            before?.Stage.SetActive(false);
            made.Stage.SetActive(true);
            rooms = made;
            job = null;
            problem = null;
            Wait(false);

            // The same room as before - from the same spot when only its look has changed.
            int asked = Asks ? Places.FindIndex(IsAsked) : -1, same = Places.FindIndex(p => p.Name == there);
            Go(asked >= 0 && (same < 0 || !IsAsked(Places[same])) ? asked : Mathf.Max(0, same));
            if (before != null && Places[at].Name == there && before.Layout.Seed == made.Layout.Seed && before.Floor == made.Floor && IsFree(eye, 0.1f))
            {
                Places[at].Eye = eye;
                look = was;
            }
            before?.Destroy();
        }

        private static void Drop(ref Job j)
        {
            if (j == null)
                return;
            j.Token.Cancel();
            j.Rooms.Destroy();
            j = null;
        }

        /// <summary>The profile, made to have one small floor with every room on it.</summary>
        private CompiledProfile Compile()
        {
            DungeonProfile p = null;
            try
            {
                if (profile != null)
                    p = Object.Instantiate(profile);
                else
                {
                    p = ScriptableObject.CreateInstance<DungeonProfile>();
                    DungeonTypes.Apply(p, type);
                }
                p.hideFlags = HideFlags.HideAndDontSave;
                p.kind = (DungeonTypeChoice)((int)type + 1);
                p.theme = theme;
                p.floorCount = Vector2Int.one;
                p.overrideLastFloorStyle &= p.styles == null || p.styles.Total <= 0f;
                p.floorModifiers = null;
                foreach (RoleRule r in p.roles)
                {
                    r.minFloor = 0;
                    r.maxFloor = -1;
                    r.lastFloorOnly = false;
                    if (Asks && (string.IsNullOrEmpty(askedTag) ? r.role == askedRole : r.tag == askedTag || r.name == askedTag))
                    {
                        r.enabled = true;
                        r.chance = 1f;
                        r.perFloor = new IntRange(1, Mathf.Max(1, r.perFloor.max));
                    }
                }
                return CompiledProfile.Compile(p);
            }
            finally
            {
                if (p != null)
                    Object.DestroyImmediate(p);
            }
        }

        private static void ListPlaces(Rooms of)
        {
            List<Place> places = of.Places;
            FloorLayout floor = of.Layout.Floors[of.Floor];
            var many = new Dictionary<string, int>();
            foreach (Area a in floor.Areas)
                if (a.Cells.Count > 0 && a.Kind != AreaKind.Corridor)
                    places.Add(new Place { Name = DungeonWords.Of(a), Area = a, Cells = a.Cells });
            places.Sort((a, b) => Rank(a).CompareTo(Rank(b)) is int x && x != 0 ? x : string.CompareOrdinal(a.Name, b.Name) is int y && y != 0 ? y : b.Cells.Count.CompareTo(a.Cells.Count));

            // The longest passage: a hallway is half of what players see.
            Connection hall = null;
            foreach (Connection c in floor.Connections)
                if (!c.Failed && (c.Kind == ConnectionKind.Corridor || c.Kind == ConnectionKind.Tunnel || c.Kind == ConnectionKind.Breach || c.Kind == ConnectionKind.Bridge) && c.Cells.Count > (hall?.Cells.Count ?? 5))
                    hall = c;
            if (hall != null)
                places.Add(new Place { Name = hall.Kind == ConnectionKind.Tunnel ? "A Tunnel" : hall.Kind == ConnectionKind.Bridge ? "A Bridge" : "A Hallway", Cells = new List<int>(hall.Cells) });

            foreach (Place p in places)
            {
                many[p.Name] = many.TryGetValue(p.Name, out int n) ? n + 1 : 1;
                if (n > 0)
                    p.Name += " " + (n + 1);
                if (p.Area != null)
                    StandInCorner(floor.Grid, p);
                else
                    StandAtEnd(floor.Grid, p);
            }
            if (places.Count == 0)
                throw new InvalidOperationException("the test dungeon has no rooms");
        }

        private static int Rank(Place p) => p.Area.Role == AreaRole.None ? string.IsNullOrEmpty(p.Area.Tag) ? 2 : 1 : 0;

        /// <summary>The free place farthest from the middle of the room, looking there.</summary>
        private static void StandInCorner(TileGrid g, Place p)
        {
            Vector2 middle = Vector2.zero;
            foreach (int c in p.Cells)
                middle += g.Center(c);
            middle /= p.Cells.Count;
            float best = float.MinValue;
            foreach (int c in p.Cells)
            {
                if (!g.IsWalkable(c))
                    continue;
                float score = (g.Center(c) - middle).magnitude - (g.Has(c, CellFlags.Occupied) ? 6f : 0f);
                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(c, d);
                    if (nb >= 0 && g.IsWalkable(nb))
                        score += g.Has(nb, CellFlags.Occupied) ? 0.1f : 0.5f;
                }
                if (score <= best)
                    continue;
                best = score;
                p.Eye = g.Center(c);
            }
            Vector2 to = middle - p.Eye;
            p.Turn = to.sqrMagnitude > 0.01f ? Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg : 0f;
        }

        /// <summary>At one end of a passage, looking along it.</summary>
        private static void StandAtEnd(TileGrid g, Place p)
        {
            List<int> way = p.Cells.FindAll(g.IsWalkable);
            if (way.Count == 0)
                way = p.Cells;
            int from = Mathf.Min(1, way.Count - 1);
            p.Eye = g.Center(way[from]);
            Vector2 to = g.Center(way[Mathf.Min(way.Count - 1, from + 4)]) - p.Eye;
            p.Turn = to.sqrMagnitude > 0.01f ? Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg : 0f;
        }

        // ------------------------------------------------------------------ the end

        private void PlayModeChanged(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode)
                TearDown();
            builtFor = 0;
        }

        private void TearDown()
        {
            Wait(false);
            Drop(ref job);
            rooms?.Destroy();
            rooms = null;
            scene?.Cleanup();
            scene = null;
            picture = null;
            at = 0;
        }

        public void Dispose()
        {
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            TearDown();
        }
    }
}
#endif
