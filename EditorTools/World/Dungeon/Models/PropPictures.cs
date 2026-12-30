#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>The colours the built-in props are shown in: those of a kind of dungeon and its theme.</summary>
    public sealed class PropLook
    {
        public readonly DungeonType Type;
        /// <summary>The theme the colours come from (null = those of the kind of dungeon).</summary>
        public readonly DungeonTheme Theme;
        public readonly PropPalette Colors;
        /// <summary>The same for looks with the same colours.</summary>
        public readonly int Key;
        private static PropLook last;

        private PropLook(DungeonType type, DungeonTheme theme, int key)
        {
            Type = type;
            Theme = theme;
            Colors = PropPalette.Of(type, theme);
            Key = key;
        }

        /// <summary>
        /// A model as a mesh with its materials: what is made of the building's own wall or trim gets the theme's material for that,
        /// where it has one, with the texture as large as on its walls.
        /// </summary>
        internal Mesh MeshOf(PropMesh model, string name, out Material[] materials)
        {
            Mesh mesh = model.ToMesh(name);
            materials = PropPaint.For(model);
            List<PaintFinish> finishes = model.UsedFinishes();
            Vector2[] uvs = null;
            for (int i = 0; i < finishes.Count && Theme != null; i++)
            {
                Material own = finishes[i] == PaintFinish.Wall ? Theme.builtWall : finishes[i] == PaintFinish.Trim ? Theme.trim : null;
                if (own == null)
                    continue;
                materials[i] = own;
                uvs ??= mesh.uv;
                var surface = new MeshBuffers { TextureScale = Theme.textureScale };
                foreach (int v in model.Triangles(finishes[i]))
                    uvs[v] = surface.UvAt(model.Points[v], model.Normals[v]);
            }
            if (uvs != null)
                mesh.uv = uvs;
            return mesh;
        }

        /// <summary>What it is called: the theme, or the kind of dungeon.</summary>
        public string Name => Theme != null ? Theme.name : ObjectNames.NicifyVariableName(Type.ToString());

        public static PropLook Of(DungeonType type, DungeonTheme theme = null)
        {
            int key = (int)type + 1;
            if (theme != null)
            {
                foreach (Color c in new[] { theme.builtWallColor, theme.caveWallColor, theme.torchColor, theme.portalColor, theme.exitPortalColor, theme.trimColor })
                    key = unchecked(key * 486187739 + c.GetHashCode());
                foreach (Material m in new[] { theme.builtWall, theme.trim })
                    key = unchecked(key * 486187739 + (m != null ? m.GetHashCode() : 0));
            }
            return last != null && last.Key == key && last.Theme == theme ? last : last = new PropLook(type, theme, key);
        }
    }

    /// <summary>A built-in prop as meshes that can be drawn without a scene: its body, its moving parts, the books on its boards.</summary>
    internal sealed class PropModelView : IDisposable
    {
        private readonly List<(Mesh mesh, Material[] materials, Matrix4x4 at)> pieces = new List<(Mesh, Material[], Matrix4x4)>();
        private readonly PropLook look;
        private Bounds bounds;
        public Bounds Bounds => pieces.Count > 0 ? bounds : new Bounds(Vector3.up * 0.5f, Vector3.one);
        public int Triangles { get; private set; }
        /// <summary>Does it shine?</summary>
        public readonly bool Lit;

        /// <param name="look">Whose walls it is built into (null = it is painted all over).</param>
        public PropModelView(PropDesign d, PropLook look = null)
        {
            this.look = look;
            Lit = d.Lights.Count > 0;
            Add(d.Mesh, Matrix4x4.identity);
            var places = new Dictionary<PropPart, Matrix4x4>();
            foreach (PropPart part in d.Parts)
            {
                Matrix4x4 at = Matrix4x4.TRS(part.Position, Quaternion.Euler(part.Euler), Vector3.one);
                if (part.On != null && places.TryGetValue(part.On, out Matrix4x4 on))
                    at = on * at;
                places[part] = at;
                Add(part.Mesh, at);
            }
            if (d.Boards.Count > 0 && (d.Shows == BookShelfShows.Books || d.Shows == BookShelfShows.OneOpenBook))
                Add(Books(d), Matrix4x4.identity);
        }

        private static PropMesh Books(PropDesign d)
        {
            const uint seed = 7u;
            bool open = d.Shows == BookShelfShows.OneOpenBook;
            BookCollectionSO from = BookCollectionSO.Default;
            return ShelfPictures.Books(d.Boards, open
                ? BookShelfLayout.OneOpen(d.Boards, from, BookSubject.Anything, seed)
                : BookShelfLayout.Fill(d.Boards, from, BookSubject.Anything, d.Fill, d.Piles, d.Scrolls, seed), open);
        }

        private void Add(PropMesh model, Matrix4x4 at)
        {
            if (model.IsEmpty)
                return;
            Material[] materials;
            Mesh mesh;
            if (look != null)
                mesh = look.MeshOf(model, "Picture", out materials);
            else
            {
                mesh = model.ToMesh("Picture");
                materials = PropPaint.For(model);
            }
            mesh.hideFlags = HideFlags.HideAndDontSave;
            Bounds b = mesh.bounds;
            for (int k = 0; k < 8; k++)
            {
                Vector3 corner = at.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, Corner(k)));
                if (pieces.Count == 0 && k == 0)
                    bounds = new Bounds(corner, Vector3.zero);
                else
                    bounds.Encapsulate(corner);
            }
            for (int i = 0; i < mesh.subMeshCount; i++)
                Triangles += (int)mesh.GetIndexCount(i) / 3;
            pieces.Add((mesh, materials, at));
        }

        private static Vector3 Corner(int k) => new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f);

        public void Draw(PreviewRenderUtility scene)
        {
            foreach ((Mesh mesh, Material[] materials, Matrix4x4 at) in pieces)
                for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
                    scene.DrawMesh(mesh, at, materials[i], i);
        }

        /// <summary>Light, background and lens of a picture.</summary>
        public static void SetUp(PreviewRenderUtility scene)
        {
            Camera camera = scene.camera;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = EditorGUIUtility.isProSkin ? new Color(0.15f, 0.15f, 0.165f) : new Color(0.6f, 0.61f, 0.63f);
            camera.fieldOfView = 26f;
            scene.lights[0].intensity = 1.3f;
            scene.lights[0].transform.rotation = Quaternion.Euler(42f, 165f, 0f);
            scene.lights[1].intensity = 0.5f;
            scene.lights[1].transform.rotation = Quaternion.Euler(15f, 280f, 0f);
            scene.ambientColor = new Color(0.36f, 0.36f, 0.4f);
        }

        /// <summary>Puts the camera where all of <paramref name="b"/> just fits in, looking along <paramref name="turn"/> (degrees to the side, down).</summary>
        public static void Aim(Camera camera, Bounds b, Vector2 turn, float aspect)
        {
            Quaternion rotation = Quaternion.Euler(turn.y, turn.x, 0f), back = Quaternion.Inverse(rotation);
            float up = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad), across = up * Mathf.Max(0.1f, aspect), far = 0.1f, deep = 0.05f;
            for (int k = 0; k < 8; k++)
            {
                Vector3 corner = back * Vector3.Scale(b.extents, Corner(k));
                far = Mathf.Max(far, Mathf.Max(Mathf.Abs(corner.x) / across, Mathf.Abs(corner.y) / up) - corner.z);
                deep = Mathf.Max(deep, Mathf.Abs(corner.z));
            }
            far *= 1.05f;
            camera.transform.SetPositionAndRotation(b.center - rotation * Vector3.forward * far, rotation);
            camera.nearClipPlane = Mathf.Max(0.01f, (far - deep) * 0.5f);
            camera.farClipPlane = far + deep * 2f + 1f;
        }

        public void Dispose()
        {
            foreach ((Mesh mesh, Material[] _, Matrix4x4 _) in pieces)
                Object.DestroyImmediate(mesh);
            pieces.Clear();
        }
    }

    /// <summary>What the builder makes to measure where the theme has no prefab for it.</summary>
    internal enum BuiltInDoor
    {
        None, Door, DoubleDoor, Gate, VaultDoor, ShortcutDoor, ShiftingWall, ClimbingRoot, StandingLever,
    }

    /// <summary>
    /// Small pictures of props for lists and pickers: the built-in models are drawn here, a few at a time so that the editor never
    /// waits for them; prefabs have Unity's own previews. While a picture is not there yet its place stays dark -
    /// <see cref="Made"/> tells when to draw again.
    /// </summary>
    public static class PropPictures
    {
        private const int Size = 96, Most = 1500;
        /// <summary>Seen a little from its right and from above (it faces +z).</summary>
        internal static readonly Vector2 FromTheFront = new Vector2(207f, 15f);

        /// <summary>New pictures are there.</summary>
        public static event Action Made;

        /// <summary>Has everything that shows pictures drawn again: one that was not there yet can be shown now.</summary>
        internal static void Tell() => Made?.Invoke();

        private sealed class Picture
        {
            public Func<PropDesign> design;
            public PropLook look;
            public Texture2D texture;
            public double asked;
            public bool queued;
        }

        private static readonly Dictionary<(DungeonPrimitive kind, int version, int look), Picture> pictures = new Dictionary<(DungeonPrimitive, int, int), Picture>();
        private static readonly Dictionary<(BuiltInDoor kind, int version, int look), Picture> doors = new Dictionary<(BuiltInDoor, int, int), Picture>();
        private static readonly Dictionary<string, Picture> others = new Dictionary<string, Picture>();
        private static readonly List<Picture> queue = new List<Picture>();
        private static PreviewRenderUtility scene;
        private static bool working, prefabs, cacheSet, hooked;
        private static double nextLook;

        /// <summary>The picture of a table entry: of its prefab, or of the built-in model that stands in for it.</summary>
        public static Texture Of(PropEntry e, PropLook look)
        {
            GameObject prefab = PrefabOf(e.prefab, e.variants);
            return prefab != null ? Of(prefab) : Of(e.placeholder, 0, look);
        }

        /// <summary>The first prefab of an entry (null = it has none).</summary>
        public static GameObject PrefabOf(GameObject prefab, List<GameObject> variants) =>
            prefab != null || variants == null ? prefab : variants.Find(v => v != null);

        /// <summary>Unity's preview of a prefab (its icon until that is there).</summary>
        public static Texture Of(GameObject prefab)
        {
            if (!cacheSet)
            {
                // (Unity keeps 50 at a time by default: a long list would never be done.)
                cacheSet = true;
                AssetPreview.SetPreviewTextureCacheSize(400);
            }
            Texture2D picture = AssetPreview.GetAssetPreview(prefab);
            if (picture != null)
                return picture;
            prefabs = true;
            Work(true);
            return AssetPreview.GetMiniThumbnail(prefab);
        }

        /// <summary>The picture of a built-in prop (null while it is still to be drawn, or when it has no model).</summary>
        public static Texture Of(DungeonPrimitive kind, int version, PropLook look)
        {
            if (!PropModels.TryGet(kind, out PropModels.Model model))
                return null;
            version = ((version % model.Versions) + model.Versions) % model.Versions;
            var key = (kind, version, look.Key);
            if (!pictures.TryGetValue(key, out Picture p))
            {
                if (pictures.Count >= Most)
                    Forget();
                pictures[key] = p = new Picture { design = () => model.Design(look.Colors, version, model.Sized ? DefaultSize(model) : 0f) };
            }
            return Ask(p);
        }

        /// <summary>The picture of one of the doors, gates and roots the builder makes to measure (null while it is still to be drawn).</summary>
        internal static Texture Of(BuiltInDoor kind, PropLook look, int version = 0)
        {
            var key = (kind, version, look.Key);
            if (!doors.TryGetValue(key, out Picture p))
                doors[key] = p = new Picture { design = () => Design(kind, look, version) };
            return Ask(p);
        }

        /// <summary>
        /// The picture of anything else that is put together like a prop (null while it is still to be drawn). <paramref name="key"/>
        /// says what it looks like: another key, another picture. <paramref name="look"/>: whose walls it is built into, if it is.
        /// </summary>
        internal static Texture Of(string key, Func<PropDesign> design, PropLook look = null)
        {
            if (!others.TryGetValue(key, out Picture p))
            {
                if (others.Count >= 700)
                    Forget();
                others[key] = p = new Picture { design = design, look = look };
            }
            return Ask(p);
        }

        /// <summary>The usual size of a doorway's opening, of one with two cells, and of what closes a cell of one (metres): in a dungeon with cells of 1.5 m.</summary>
        internal const float DoorWidth = 1.26f, DoubleDoorWidth = 2.56f, BarrierWidth = 1.53f, DoorHeight = 3f;
        /// <summary>How high above the floor a lever hangs (metres).</summary>
        internal const float LeverHeight = 1.1f;

        /// <summary>One of them, for a doorway of the usual size.</summary>
        internal static PropDesign Design(BuiltInDoor kind, PropLook look, int version = 0)
        {
            PropPalette colors = look.Colors;
            switch (kind)
            {
                case BuiltInDoor.Door: return PropModels.Door(colors, look.Type, DoorWidth, DoorHeight, version);
                case BuiltInDoor.DoubleDoor: return PropModels.DoubleDoor(colors, look.Type, DoubleDoorWidth, DoorHeight, version);
                case BuiltInDoor.Gate: return PropModels.Barrier(colors, DungeonPrimitive.Gate, BarrierWidth, DoorHeight, version);
                case BuiltInDoor.VaultDoor: return PropModels.Barrier(colors, DungeonPrimitive.LockedDoor, BarrierWidth, DoorHeight, version);
                case BuiltInDoor.ShortcutDoor: return PropModels.Barrier(colors, DungeonPrimitive.None, BarrierWidth, DoorHeight, version);
                case BuiltInDoor.ShiftingWall: return PropModels.Barrier(colors, DungeonPrimitive.Debris, BarrierWidth, DoorHeight, version);
                case BuiltInDoor.StandingLever:
                {
                    PropModels.TryGet(DungeonPrimitive.Lever, out PropModels.Model lever);
                    PropDesign d = lever.Design(colors, version);
                    d.Mesh.Add(PropModels.LeverPost(colors, LeverHeight).Mesh, Vector3.zero);
                    return d;
                }
                default: return PropModels.ClimbingRoot(colors, 5f, 1.5f, version);
            }
        }

        private static Texture Ask(Picture p)
        {
            p.asked = EditorApplication.timeSinceStartup;
            if (p.texture == null && !p.queued)
            {
                p.queued = true;
                queue.Add(p);
                Work(true);
            }
            return p.texture;
        }

        /// <summary>Draws a prop's picture in a list.</summary>
        public static void Draw(Rect r, Texture picture)
        {
            SMEditorGUI.Paint(r, SMEditorGUI.GrooveColor);
            if (picture != null && Event.current.type == EventType.Repaint)
                GUI.DrawTexture(r, picture, ScaleMode.ScaleToFit);
        }

        private static void Work(bool on)
        {
            if (!hooked)
            {
                hooked = true;
                AssemblyReloadEvents.beforeAssemblyReload += Forget;
                EditorApplication.quitting += Forget;
            }
            if (working == on)
                return;
            working = on;
            if (on)
                EditorApplication.update += Step;
            else
                EditorApplication.update -= Step;
        }

        private static void Step()
        {
            double now = EditorApplication.timeSinceStartup;
            bool made = false;
            // The ones asked for last are the ones in view.
            while (queue.Count > 0 && EditorApplication.timeSinceStartup - now < 0.015)
            {
                Picture p = queue[queue.Count - 1];
                queue.RemoveAt(queue.Count - 1);
                p.queued = false;
                if (now - p.asked > 2.0)
                    continue;   // scrolled away: it is asked for again when it comes back
                p.texture = Take(p);
                made = true;
            }
            if (prefabs && now >= nextLook)
            {
                nextLook = now + 0.25;
                prefabs = AssetPreview.IsLoadingAssetPreviews();
                made = true;
            }
            if (queue.Count == 0 && !prefabs)
                Work(false);
            if (made)
                Made?.Invoke();
        }

        private static Texture2D Take(Picture p)
        {
            bool later = ShaderUtil.allowAsyncCompilation;
            PropModelView view = null;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;   // (or the first pictures would be cyan)
                view = new PropModelView(p.design(), p.look);
                if (scene == null)
                {
                    scene = new PreviewRenderUtility();
                    PropModelView.SetUp(scene);
                }
                PropModelView.Aim(scene.camera, view.Bounds, FromTheFront, 1f);
                scene.BeginStaticPreview(new Rect(0f, 0f, Size, Size));
                view.Draw(scene);
                scene.Render(true, false);
                Texture2D picture = scene.EndStaticPreview();
                picture.hideFlags = HideFlags.HideAndDontSave;
                return picture;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };   // (once is enough)
            }
            finally
            {
                view?.Dispose();
                ShaderUtil.allowAsyncCompilation = later;
            }
        }

        /// <summary>A size to show things in that follow their place: a passage's width, or a room's height.</summary>
        internal static float DefaultSize(PropModels.Model model) => model.Spans ? 3f : 4.5f;

        private static void Forget()
        {
            foreach (Picture p in pictures.Values)
                if (p.texture != null)
                    Object.DestroyImmediate(p.texture);
            foreach (Picture p in doors.Values)
                if (p.texture != null)
                    Object.DestroyImmediate(p.texture);
            foreach (Picture p in others.Values)
                if (p.texture != null)
                    Object.DestroyImmediate(p.texture);
            pictures.Clear();
            doors.Clear();
            others.Clear();
            queue.Clear();
            scene?.Cleanup();
            scene = null;
        }
    }

    /// <summary>One prop in a large picture that turns when it is dragged. Belongs to one window or inspector, which disposes of it.</summary>
    public sealed class PropTurntable : IDisposable
    {
        private static readonly int Hint = "PropTurntable".GetHashCode();
        private PreviewRenderUtility scene;
        private PropModelView view;
        private string shown;
        private Editor prefabView;
        private Vector2 turn = PropPictures.FromTheFront;

        /// <summary>The size of what is shown (metres).</summary>
        public Vector3 Size => view != null ? view.Bounds.size : Vector3.zero;
        public int Triangles => view?.Triangles ?? 0;
        /// <summary>Does the built-in prop shine?</summary>
        public bool Lit => view != null && view.Lit;

        /// <summary>A built-in prop.</summary>
        public void Draw(Rect r, DungeonPrimitive kind, int version, PropLook look)
        {
            Turn(r);
            if (!PropModels.TryGet(kind, out PropModels.Model model))
            {
                SMEditorGUI.Paint(r, SMEditorGUI.GrooveColor);
                GUI.Label(r, "Nothing", SMEditorGUI.Centred);
                return;
            }
            Show(r, $"{(int)kind}.{version}.{look.Key}", () => model.Design(look.Colors, version, model.Sized ? PropPictures.DefaultSize(model) : 0f));
        }

        /// <summary>
        /// Anything else that is put together like a prop. It is made anew when <paramref name="key"/> is another one.
        /// <paramref name="look"/>: whose walls it is built into, if it is.
        /// </summary>
        internal void Draw(Rect r, string key, Func<PropDesign> design, PropLook look = null)
        {
            Turn(r);
            Show(r, key, design, look);
        }

        private void Show(Rect r, string key, Func<PropDesign> design, PropLook look = null)
        {
            if (view == null || shown != key)
            {
                view?.Dispose();
                view = new PropModelView(design(), look);
                shown = key;
            }
            if (Event.current.type != EventType.Repaint || r.width < 2f || r.height < 2f)
                return;
            if (scene == null)
            {
                scene = new PreviewRenderUtility();
                PropModelView.SetUp(scene);
            }
            PropModelView.Aim(scene.camera, view.Bounds, turn, r.width / r.height);
            scene.BeginPreview(r, GUIStyle.none);
            view.Draw(scene);
            scene.Render(true, false);
            scene.EndAndDrawPreview(r);
        }

        /// <summary>A prefab, in Unity's own preview.</summary>
        public void Draw(Rect r, GameObject prefab)
        {
            Editor.CreateCachedEditor(prefab, null, ref prefabView);
            if (prefabView != null && prefabView.HasPreviewGUI())
                prefabView.OnInteractivePreviewGUI(r, EditorStyles.helpBox);
            else
                PropPictures.Draw(r, PropPictures.Of(prefab));
        }

        private void Turn(Rect r) => Orbit(r, ref turn);

        /// <summary>Dragging a picture turns what is in it (degrees to the side, down).</summary>
        internal static void Orbit(Rect r, ref Vector2 turn)
        {
            int id = GUIUtility.GetControlID(Hint, FocusType.Passive);
            Event e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && r.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    turn.x = Mathf.Repeat(turn.x + e.delta.x * 0.8f, 360f);
                    turn.y = Mathf.Clamp(turn.y + e.delta.y * 0.6f, -30f, 89f);
                    GUI.changed = true;
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
            }
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Orbit);
        }

        public void Dispose()
        {
            view?.Dispose();
            view = null;
            scene?.Cleanup();
            scene = null;
            if (prefabView != null)
                Object.DestroyImmediate(prefabView);
        }
    }
}
#endif
