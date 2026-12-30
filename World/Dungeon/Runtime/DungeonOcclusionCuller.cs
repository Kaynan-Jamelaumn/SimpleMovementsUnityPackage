using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ProceduralDungeon
{
    /// <summary>
    /// Hides what the walls of a generated dungeon block from the camera, with no baking: Unity's baked occlusion
    /// culling cannot know a dungeon that is generated at runtime. Added to the dungeon root by the builder.
    ///
    /// How: the floor the main camera stands on is a grid of cells (<see cref="TileGrid"/>). Rock cells block sight;
    /// <see cref="GridVisibility"/> works out exactly which cells straight lines from the camera can reach. Every
    /// still mesh of that floor covers some cells (its bounds, widened by <see cref="objectMargin"/> cells); a mesh
    /// none of whose cells can be seen is switched off with <see cref="Renderer.forceRenderingOff"/>, which only
    /// stops drawing (colliders, scripts and animation carry on). Other floors are left alone (the floor streamer
    /// handles those).
    ///
    /// It errs on the side of showing: pillars, prefab rooms and secret doors never block; cave walls (rough,
    /// bulging rock) are shrunk by <see cref="caveWallMargin"/>; meshes that move or animate (rigidbodies,
    /// animators, moving platforms, skinned meshes, particles) and characters (anything under a Combat Entity, a Nav
    /// Mesh Agent or a Character Controller) are never hidden - what the player's character can see of characters is
    /// <see cref="CharacterVision"/>'s business; floors under an open cavern sky
    /// (undercity buildings with roofs) are not culled; a camera inside rock or outside the dungeon culls nothing.
    /// It restores only the renderers it hid itself, and does nothing on a server without graphics. Players turn
    /// it off with Settings ▸ Graphics ▸ Occlusion Culling (<see cref="GameSettings.OcclusionCulling"/>).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(DungeonInstance))]
    [DefaultExecutionOrder(10000)] // after camera rigs, which move the camera in LateUpdate
    public sealed class DungeonOcclusionCuller : MonoBehaviour
    {
        [Tooltip("Cells around each object that count as its own: it stays drawn while any of them can be seen (also keeps shadows near doorways).")]
        [Range(0, 3)] public int objectMargin = 1;
        [Tooltip("How much of each built wall's open sides counts as see-through, in cells (built walls run along cell edges).")]
        [Range(0f, 0.45f)] public float builtWallMargin = 0.2f;
        [Tooltip("The same for floors with caves, whose rough walls cut corners and bulge (0.45 = the most).")]
        [Range(0f, 0.45f)] public float caveWallMargin = 0.45f;
        [Tooltip("Visibility is worked out again when the camera has moved this far (cells).")]
        [Range(0.05f, 1f)] public float moveThreshold = 0.25f;
        [Tooltip("Seconds between looks for objects that appeared or moved on the current floor.")]
        [Range(0.5f, 10f)] public float rescanInterval = 2f;

        // A camera this far (m) above the floor's ceiling or below its base is not on the floor.
        private const float BandSlack = 1f;
        // At most 20 visibility passes a second, however fast the camera moves (objectMargin covers the gap).
        private const float MinCullInterval = 0.05f;

        private struct Entry
        {
            public Renderer Renderer;
            public int MinX, MinY, MaxX, MaxY;
        }

        private struct Footprint
        {
            public bool Cullable;
            public int MinX, MinY, MaxX, MaxY;
            public Vector3 Position;
        }

        private DungeonInstance dungeon;
        private GridVisibility visibility;
        private readonly Dictionary<int, bool[]> blockingByFloor = new Dictionary<int, bool[]>();
        private readonly Dictionary<int, bool> cavesByFloor = new Dictionary<int, bool>();
        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<Renderer> scan = new List<Renderer>();
        private readonly Dictionary<Renderer, Footprint> footprints = new Dictionary<Renderer, Footprint>(ReferenceComparer<Renderer>.Instance);
        private readonly HashSet<Renderer> hidden = new HashSet<Renderer>(ReferenceComparer<Renderer>.Instance);
        private readonly HashSet<Renderer> present = new HashSet<Renderer>(ReferenceComparer<Renderer>.Instance);
        private readonly List<Renderer> stale = new List<Renderer>();
        private int floor = -1;
        private Vector2 lastEye;
        private float nextScan;
        private float nextCull;
        private bool dirty = true;
        private bool settingsOn = true;

        /// <summary>Renderers this component has switched off right now.</summary>
        public int HiddenCount => hidden.Count;

        /// <summary>Renderers of the current floor it looks after.</summary>
        public int TrackedCount => entries.Count;

        private static bool Headless => Application.isBatchMode || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null;

        private void Awake()
        {
            dungeon = GetComponent<DungeonInstance>();
            if (Headless)
                enabled = false;
        }

        private void OnEnable()
        {
            GameSettings.Changed += OnSettingsChanged;
            settingsOn = GameSettings.OcclusionCulling;
            dirty = true;
        }

        private void OnDisable()
        {
            GameSettings.Changed -= OnSettingsChanged;
            RestoreAll();
            floor = -1;
        }

        private void OnSettingsChanged()
        {
            settingsOn = GameSettings.OcclusionCulling;
            dirty = true;
        }

        private void LateUpdate()
        {
            Camera cam = settingsOn && dungeon != null && dungeon.Layout != null ? Camera.main : null;
            if (cam == null || !TryEye(cam.transform.position, out int eyeFloor, out Vector2 eye))
            {
                Stop();
                return;
            }

            if (eyeFloor != floor)
            {
                RestoreAll();
                entries.Clear();
                floor = eyeFloor;
                nextScan = 0f;
            }

            float now = Time.unscaledTime;
            if (now >= nextScan)
            {
                Rescan();
                nextScan = now + rescanInterval;
                dirty = true;
            }

            if (!dirty && ((eye - lastEye).sqrMagnitude < moveThreshold * moveThreshold || now < nextCull))
                return;
            dirty = false;
            lastEye = eye;
            nextCull = now + MinCullInterval;
            Cull(cam, eye);
        }

        private void Stop()
        {
            if (hidden.Count > 0)
                RestoreAll();
            if (floor != -1)
            {
                floor = -1;
                entries.Clear();
            }
        }

        /// <summary>The floor the camera stands on and its position in cells, when culling can run there.</summary>
        private bool TryEye(Vector3 world, out int eyeFloor, out Vector2 eye)
        {
            eye = default;
            eyeFloor = -1;
            DungeonLayout layout = dungeon.Layout;
            if (layout.Floors.Count == 0 || layout.CellSize <= 0f)
                return false;
            eyeFloor = dungeon.FloorAt(world);
            if (eyeFloor < 0 || eyeFloor >= layout.Floors.Count)
                return false;
            FloorLayout floorLayout = layout.Floors[eyeFloor];
            if (floorLayout == null || floorLayout.Grid == null || floorLayout.Spec == null || dungeon.FloorRoot(eyeFloor) == null)
                return false;
            // Buildings under an open cavern sky: the camera can see over their roofs.
            if (floorLayout.Grid.RoofHeight != null)
                return false;
            Vector3 local = dungeon.transform.InverseTransformPoint(world);
            FloorSpec spec = floorLayout.Spec;
            if (local.y < spec.BaseY - BandSlack || local.y > spec.BaseY + spec.MaxCeiling + BandSlack)
                return false;
            eye = new Vector2(local.x / layout.CellSize, local.z / layout.CellSize);
            return true;
        }

        private void Cull(Camera cam, Vector2 eye)
        {
            TileGrid grid = dungeon.Layout.Floors[floor].Grid;
            if (visibility == null || visibility.Width != grid.Width || visibility.Height != grid.Height)
                visibility = new GridVisibility(grid.Width, grid.Height);

            bool[] blocking = Blocking(floor, grid);
            float margin = cavesByFloor[floor] ? caveWallMargin : builtWallMargin;
            double radius = cam.farClipPlane / dungeon.Layout.CellSize + objectMargin + 1;
            bool known = visibility.Compute(blocking, eye.x, eye.y, radius, margin);

            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                Renderer r = e.Renderer;
                if (r == null)
                    continue;
                bool seen = !known || visibility.AnyVisible(e.MinX, e.MinY, e.MaxX, e.MaxY);
                if (seen)
                {
                    if (hidden.Remove(r))
                        r.forceRenderingOff = false;
                }
                else if (!hidden.Contains(r) && !r.forceRenderingOff)
                {
                    r.forceRenderingOff = true;
                    hidden.Add(r);
                }
            }
        }

        /// <summary>Which cells block sight on a floor (worked out once per floor: the grid never changes after building).</summary>
        private bool[] Blocking(int f, TileGrid grid)
        {
            if (blockingByFloor.TryGetValue(f, out bool[] blocking) && blocking.Length == grid.Count)
                return blocking;
            blocking = new bool[grid.Count];
            bool caves = false;
            const CellFlags seeThrough = CellFlags.Pillar | CellFlags.Prefab | CellFlags.Secret;
            for (int i = 0; i < blocking.Length; i++)
            {
                blocking[i] = grid.IsRock(i) && (grid.Flags[i] & seeThrough) == 0;
                if ((grid.Flags[i] & CellFlags.Organic) != 0)
                    caves = true;
            }
            blockingByFloor[f] = blocking;
            cavesByFloor[f] = caves;
            return blocking;
        }

        /// <summary>Finds the still meshes of the current floor (new ones, and ones that moved since the last look).</summary>
        private void Rescan()
        {
            entries.Clear();
            present.Clear();
            Transform root = dungeon.FloorRoot(floor);
            if (root == null)
                return;
            scan.Clear();
            root.GetComponentsInChildren(true, scan);
            float cell = dungeon.Layout.CellSize;
            for (int i = 0; i < scan.Count; i++)
            {
                Renderer r = scan[i];
                if (r == null)
                    continue;
                if (!footprints.TryGetValue(r, out Footprint fp) || (fp.Cullable && (r.transform.position - fp.Position).sqrMagnitude > 0.25f * cell * cell))
                {
                    fp = Measure(r, root);
                    footprints[r] = fp;
                }
                if (!fp.Cullable)
                    continue;
                present.Add(r);
                entries.Add(new Entry { Renderer = r, MinX = fp.MinX, MinY = fp.MinY, MaxX = fp.MaxX, MaxY = fp.MaxY });
            }
            scan.Clear();

            // Renderers that left the floor (picked up, destroyed, moved elsewhere): give back what was hidden.
            stale.Clear();
            foreach (Renderer r in hidden)
                if (r == null || !present.Contains(r))
                    stale.Add(r);
            foreach (Renderer r in stale)
            {
                hidden.Remove(r);
                if (r != null)
                    r.forceRenderingOff = false;
            }
            stale.Clear();
            foreach (KeyValuePair<Renderer, Footprint> pair in footprints)
                if (pair.Key == null)
                    stale.Add(pair.Key);
            foreach (Renderer r in stale)
                footprints.Remove(r);
            stale.Clear();
        }

        /// <summary>Whether a renderer may be hidden, and the cells it covers.</summary>
        private Footprint Measure(Renderer r, Transform floorRoot)
        {
            var fp = new Footprint { Position = r.transform.position };
            // Only plain meshes: skinned meshes, particles, trails and lines move or change size.
            if (!(r is MeshRenderer))
                return fp;
            // Never hide what moves or animates (its cells would go stale, and animators can stop when unseen), nor
            // characters: a mob with a plain mesh and a Nav Mesh Agent walks off its cells between two looks.
            for (Transform t = r.transform; t != null; t = t.parent)
            {
                if (t.TryGetComponent(out Rigidbody _) || t.TryGetComponent(out Animator _) || t.TryGetComponent(out Animation _)
                    || t.TryGetComponent(out DungeonMovingPlatform _) || t.TryGetComponent(out CombatEntity _)
                    || t.TryGetComponent(out UnityEngine.AI.NavMeshAgent _) || t.TryGetComponent(out CharacterController _))
                    return fp;
                if (t == floorRoot)
                    break;
            }
            Bounds b = r.bounds;
            if (b.size.sqrMagnitude <= 0f)
                return fp;

            Transform space = dungeon.transform;
            Vector3 min = new Vector3(float.PositiveInfinity, 0f, float.PositiveInfinity);
            Vector3 max = new Vector3(float.NegativeInfinity, 0f, float.NegativeInfinity);
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 p = new Vector3(
                    (corner & 1) == 0 ? b.min.x : b.max.x,
                    (corner & 2) == 0 ? b.min.y : b.max.y,
                    (corner & 4) == 0 ? b.min.z : b.max.z);
                Vector3 local = space.InverseTransformPoint(p);
                min.x = Mathf.Min(min.x, local.x);
                min.z = Mathf.Min(min.z, local.z);
                max.x = Mathf.Max(max.x, local.x);
                max.z = Mathf.Max(max.z, local.z);
            }
            float cell = dungeon.Layout.CellSize;
            fp.MinX = Mathf.FloorToInt(min.x / cell) - objectMargin;
            fp.MinY = Mathf.FloorToInt(min.z / cell) - objectMargin;
            fp.MaxX = Mathf.FloorToInt(max.x / cell) + objectMargin;
            fp.MaxY = Mathf.FloorToInt(max.z / cell) + objectMargin;
            fp.Cullable = true;
            return fp;
        }

        /// <summary>Draws again every renderer this component hid.</summary>
        public void RestoreAll()
        {
            foreach (Renderer r in hidden)
                if (r != null)
                    r.forceRenderingOff = false;
            hidden.Clear();
        }
    }
}
