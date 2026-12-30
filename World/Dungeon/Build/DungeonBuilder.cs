using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace ProceduralDungeon
{
    /// <summary>
    /// Creates a dungeon's scene objects from its layout and mesh data, on the main thread, a few milliseconds per
    /// frame: per floor the generated geometry (or the theme's tile kit), the water of flooded floors, stairs and drops,
    /// prefab rooms, secret doors, portals, props, loot and the mechanics (gates, vault doors and keys, puzzle plates,
    /// shortcut doors, room event controllers); then each floor's NavMesh (built in the background, joined across floors
    /// by NavMeshLinks on the stairs) and finally the mobs, placed on the NavMesh. Objects of a room's event (ambush waves,
    /// rewards) are created hidden. The dungeon is reported playable as soon as the first floors are done; deeper floors
    /// keep building behind the player.
    /// </summary>
    public sealed class DungeonBuilder
    {
        public sealed class Settings
        {
            /// <summary>No frame budget, synchronous NavMesh (editor preview, tests).</summary>
            public bool Immediate;
            public DungeonPortal.PortalAction ExitAction = DungeonPortal.PortalAction.CompleteDungeon;
            /// <summary>Floors that must be complete (with NavMesh and mobs) before the dungeon counts as playable.</summary>
            public int PlayableFloors = 2;
            public Action<float, string> Progress;
            public Action<DungeonInstance> Playable;
            /// <summary>
            /// A network client's presentation-only copy (see <see cref="BeginReplica"/>): geometry, lights, decoration and
            /// the visible part of interactive objects; no mobs, no item pickups, no NavMesh, no gameplay decisions.
            /// </summary>
            public bool Replica;
        }

        private readonly CompiledProfile profile;
        private readonly DungeonLayout layout;
        private readonly List<FloorMeshData> meshes;
        private readonly DungeonObjectPool pool;
        private readonly DungeonMaterials materials;
        private readonly DungeonPrimitives primitives;
        private readonly List<Mesh> createdMeshes = new List<Mesh>();
        private readonly List<NavMeshData> createdNavMeshes = new List<NavMeshData>();
        private readonly List<GameObject> pooledInstances = new List<GameObject>();
        // The current floor's collider meshes, cooked on job threads while the rest of the floor is built.
        private readonly MeshColliderBaker.Batch colliderBakes = new MeshColliderBaker.Batch();
        // True while a floor is being built: colliders added then are cooked with the floor's and assigned before its bake.
        private bool collectingColliders;
        private readonly Stopwatch watch = new Stopwatch();
        // Custom stages that build what they placed (see IDungeonBuildExtension), and this build's sessions of them.
        private readonly List<IDungeonBuildExtension> extensions = new List<IDungeonBuildExtension>();
        private readonly List<IDungeonBuildSession> sessions = new List<IDungeonBuildSession>();
        private Settings settings;
        private GameObject root;
        private Transform[] floorRoots;
        private NavMeshSurface[] surfaces;
        private AsyncOperation[] bakes;
        private int stepsDone, stepsTotal;

        public DungeonInstance Instance { get; private set; }

        public DungeonBuilder(CompiledProfile profile, DungeonLayout layout, List<FloorMeshData> meshes, DungeonObjectPool pool)
        {
            this.profile = profile;
            this.layout = layout;
            this.meshes = meshes;
            this.pool = pool ?? new DungeonObjectPool();
            materials = new DungeonMaterials(profile.Theme);
            primitives = new DungeonPrimitives(profile.Theme, profile.Type);
            foreach (DungeonStageAsset stage in profile.CustomStages)
                if (stage is IDungeonBuildExtension extension)
                    extensions.Add(extension);
        }

        private BuildSettings B => profile.Build;

        /// <summary>Building a client's presentation-only copy.</summary>
        private bool Replica => settings != null && settings.Replica;

        /// <summary>Bake NavMeshes (never on a client's copy: mobs only run on the server).</summary>
        private bool BakeNavMesh => B.bakeNavMesh && !Replica;

        private bool Tick()
        {
            if (settings.Immediate)
                return false;
            if (watch.Elapsed.TotalMilliseconds < Mathf.Max(0.5f, B.frameBudgetMs))
                return false;
            watch.Restart();
            return true;
        }

        private void Report(string what)
        {
            stepsDone++;
            settings.Progress?.Invoke(stepsTotal > 0 ? Mathf.Clamp01(stepsDone / (float)stepsTotal) : 1f, what);
        }

        // ------------------------------------------------------------------ build

        public IEnumerator Build(Transform parent, Settings s)
        {
            settings = s ?? new Settings();
            watch.Restart();
            int floors = layout.Floors.Count;
            stepsTotal = floors * 3 + 1;
            string label = string.IsNullOrEmpty(layout.Request?.label) ? $"Dungeon {layout.Seed}" : layout.Request.label;

            root = new GameObject(label);
            root.transform.SetParent(parent, false);
            floorRoots = new Transform[floors];
            surfaces = new NavMeshSurface[floors];
            bakes = new AsyncOperation[floors];
            for (int f = 0; f < floors; f++)
                floorRoots[f] = CreateFloorRoot(f);
            Instance = root.AddComponent<DungeonInstance>();
            Instance.Initialize(layout, profile, floorRoots);
            if (profile.Population.placeholderMobs)
                Instance.PlaceholderMob = (e, variant) => primitives.Create(e.Placeholder, e.Name, Color.white, 0f, variant);
            BeginSessions();
            PrepareProps(0, floors - 1);

            int playable = Mathf.Clamp(settings.PlayableFloors, 1, floors);
            bool reported = false;
            var mobsDone = new bool[floors];
            for (int f = 0; f < floors; f++)
            {
                IEnumerator floorBuild = BuildFloor(f);
                while (floorBuild.MoveNext())
                    yield return floorBuild.Current;
                if (BakeNavMesh)
                    StartBake(f);
                Report($"Floor {f} built");

                if (!reported && f == playable - 1)
                {
                    IEnumerator ready = FinishFloors(0, f, mobsDone);
                    while (ready.MoveNext())
                        yield return ready.Current;
                    reported = true;
                    AddStreamer();
                    settings.Playable?.Invoke(Instance);
                }
            }

            IEnumerator rest = FinishFloors(0, floors - 1, mobsDone);
            while (rest.MoveNext())
                yield return rest.Current;
            if (!reported)
            {
                AddStreamer();
                settings.Playable?.Invoke(Instance);
            }
            Report("Done");
            Instance.MarkFullyBuilt();
            foreach (IDungeonBuildSession session in sessions)
                Guard(() => session.OnFullyBuilt());
        }

        // ------------------------------------------------------------------ client copies (network sessions)

        /// <summary>
        /// Starts a network client's presentation-only copy (see <see cref="Settings.Replica"/>): the dungeon root and its
        /// <see cref="DungeonInstance"/> (with <see cref="DungeonInstance.IsReplica"/>), but no floor yet. The layout holds
        /// the floors received so far; <see cref="BuildReplicaFloor"/> builds each one as it arrives, in order.
        /// </summary>
        public DungeonInstance BeginReplica(Transform parent, int floorCount, string label, Settings s)
        {
            settings = s ?? new Settings();
            settings.Replica = true;
            watch.Restart();
            floorCount = Mathf.Max(1, floorCount);
            stepsTotal = floorCount;
            root = new GameObject(string.IsNullOrEmpty(label) ? "Dungeon" : label);
            root.transform.SetParent(parent, false);
            floorRoots = new Transform[floorCount];
            surfaces = new NavMeshSurface[floorCount];
            bakes = new AsyncOperation[floorCount];
            Instance = root.AddComponent<DungeonInstance>();
            Instance.InitializeReplica(layout, profile, floorRoots);
            BeginSessions();
            AddStreamer();
            return Instance;
        }

        /// <summary>Hands the builder the mesh data of floor <paramref name="f"/> (client copies: meshed when the floor arrives).</summary>
        public void SetFloorMeshes(int f, FloorMeshData data)
        {
            while (meshes.Count <= f)
                meshes.Add(null);
            meshes[f] = data;
        }

        /// <summary>Is floor <paramref name="f"/> of a client's copy built?</summary>
        public bool IsFloorBuilt(int f) => floorRoots != null && f >= 0 && f < floorRoots.Length && floorRoots[f] != null && Instance != null && Instance.IsFloorPopulated(f);

        /// <summary>
        /// Builds floor <paramref name="f"/> of a client's copy (its layout and meshes must be there): geometry, links,
        /// rooms, doors and the placements clients see; the server-only components are switched off.
        /// </summary>
        public IEnumerator BuildReplicaFloor(int f)
        {
            if (!Replica || root == null || f < 0 || f >= floorRoots.Length || f >= layout.Floors.Count || f >= meshes.Count || meshes[f] == null)
                yield break;
            if (floorRoots[f] == null)
                floorRoots[f] = CreateFloorRoot(f);
            PrepareProps(f, f);
            watch.Restart();
            IEnumerator floorBuild = BuildFloor(f);
            while (floorBuild.MoveNext())
                yield return floorBuild.Current;
            DungeonNet.PrepareReplica(floorRoots[f].gameObject);
            Instance.MarkFloorPopulated(f);
            Report($"Floor {f} built");
        }

        private Transform CreateFloorRoot(int f)
        {
            var go = new GameObject($"Floor {f} ({layout.Floors[f].Spec.Style})");
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = new Vector3(0f, layout.Floors[f].Spec.BaseY, 0f);
            go.layer = B.geometryLayer;
            return go.transform;
        }

        /// <summary>Waits for the NavMesh of floors first..last and places their mobs.</summary>
        private IEnumerator FinishFloors(int first, int last, bool[] mobsDone)
        {
            for (int f = first; f <= last; f++)
            {
                if (mobsDone[f])
                    continue;
                while (bakes[f] != null && !bakes[f].isDone)
                    yield return null;
                IEnumerator mobs = SpawnMobs(f);
                while (mobs.MoveNext())
                    yield return mobs.Current;
                mobsDone[f] = true;
                Instance.MarkFloorPopulated(f);
                Report($"Floor {f} populated");
            }
        }

        private void AddStreamer()
        {
            var streamer = root.GetComponent<DungeonFloorStreamer>();
            if (streamer == null)
                streamer = root.AddComponent<DungeonFloorStreamer>();
            streamer.streaming = B.streamFloors;
            streamer.floorsAround = Mathf.Max(1, B.floorsAround);
            if (root.GetComponent<DungeonFloorAtmosphere>() == null)
                root.AddComponent<DungeonFloorAtmosphere>();
            if (root.GetComponent<DungeonSounds>() == null)
                root.AddComponent<DungeonSounds>();
            // Hides what the walls block from the camera (no baking; does nothing on a server without graphics).
            if (root.GetComponent<DungeonOcclusionCuller>() == null)
                root.AddComponent<DungeonOcclusionCuller>();
            // Lights the lamps nearest to the camera only.
            if (B.maxLampsLit > 0 && root.GetComponent<DungeonLampLimiter>() == null)
                root.AddComponent<DungeonLampLimiter>().maxLit = B.maxLampsLit;
        }

        private IEnumerator BuildFloor(int f)
        {
            collectingColliders = true;
            FloorLayout floor = layout.Floors[f];
            Transform fr = floorRoots[f];
            Transform geometry = Child(fr, "Geometry");

            // Generated geometry.
            FloorMeshData data = meshes[f];
            foreach (MeshBuffers chunk in data.Chunks)
            {
                CreateMeshObject($"Chunk {chunk.Chunk.x},{chunk.Chunk.y}", geometry, chunk, null);
                if (Tick())
                    yield return null;
            }
            foreach (MeshBuffers frames in data.Frames)
            {
                GameObject go = CreateMeshObject($"Door Frames {frames.Chunk.x},{frames.Chunk.y}", geometry, frames, null);
                go.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
                if (Tick())
                    yield return null;
            }
            foreach (MeshBuffers details in data.Details)
            {
                CreateVisualOnly($"Architecture {details.Chunk.x},{details.Chunk.y}", geometry, details, B.castShadows);
                if (Tick())
                    yield return null;
            }
            if (data.Liquid != null && !data.Liquid.IsEmpty)
                CreateVisualOnly("Water", geometry, data.Liquid);
            if (data.Void != null && !data.Void.IsEmpty)
            {
                // The chasm's bottom: solid (it catches fallers) but never walked on by mobs.
                GameObject bottom = CreateMeshObject("Void", geometry, data.Void, null);
                bottom.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
            }

            // Stairs, spirals, drops and climbs built into this floor.
            foreach (LinkMeshData link in data.Links)
            {
                VerticalLink vl = layout.Links[link.LinkId];
                string name = link.NavLink ? $"{vl.Kind} {vl.Id} (from floor {vl.UpperFloor})" : $"{vl.Kind} {vl.Id} (top)";
                GameObject go = CreateMeshObject(name, Child(fr, "Links"), link.Visual, link.Collider);
                if (BakeNavMesh && link.NavLink)
                {
                    var nl = go.AddComponent<NavMeshLink>();
                    nl.agentTypeID = B.navMeshAgentTypeId;
                    nl.startPoint = link.LinkStart;
                    nl.endPoint = link.LinkEnd;
                    nl.width = link.LinkWidth;
                    nl.bidirectional = link.Bidirectional;
                    nl.UpdateLink();
                }
                if (vl.Kind == LinkKind.Climb)
                {
                    AddClimb(go, link);
                    DungeonNetIds.Assign(Instance, go, DungeonNetIds.ForLink(vl.Id), f);
                }
                if (Tick())
                    yield return null;
            }

            // Tile kit.
            if (B.useTileKit && ((profile.HasTileKit && profile.Theme != null) || profile.HasRoomPieces))
            {
                IEnumerator kit = BuildTileKit(floor, Child(fr, "Tiles"));
                while (kit.MoveNext())
                    yield return kit.Current;
            }

            BuildPrefabRooms(floor, Child(fr, "Rooms"));
            BuildDoors(floor, Child(fr, "Doors"));
            AddFloorMechanics(f);
            if (Tick())
                yield return null;

            // Portals, props and loot (mobs come after the NavMesh).
            Transform props = Child(fr, "Props");
            for (int i = 0; i < layout.Placements.Count; i++)
            {
                Placement p = layout.Placements[i];
                if (p.Floor != f || p.Kind == PlacementKind.Mob || p.Kind == PlacementKind.Boss || !ShouldBuild(p, i))
                    continue;
                SpawnPlacement(p, i, props);
                if (Tick())
                    yield return null;
            }

            // What the profile's custom stages add to the floor (rock formations...), before its colliders are assigned
            // and its NavMesh is baked, so those count.
            foreach (IDungeonBuildSession session in sessions)
            {
                IEnumerator extra = null;
                Guard(() => extra = session.BuildFloor(f));
                while (extra != null)
                {
                    bool more = false;
                    Guard(() => more = extra.MoveNext());
                    if (!more)
                        break;
                    yield return extra.Current;
                }
            }

            // The floor's colliders (their NavMesh is baked from them next): the cooking has been running on job
            // threads meanwhile, so this usually doesn't wait at all.
            while (!settings.Immediate && !colliderBakes.IsCompleted)
                yield return null;
            colliderBakes.Finish();
            collectingColliders = false;
            Report($"Floor {f} objects");
        }

        // ------------------------------------------------------------------ meshes

        private static Transform Child(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if (t != null)
                return t;
            var go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private Mesh ToMesh(MeshBuffers b, string name, out Material[] mats)
        {
            var mesh = new Mesh { name = name };
            if (b.Vertices.Count > 65000)
                mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(b.Vertices);
            mesh.SetNormals(b.Normals);
            mesh.SetUVs(0, b.Uvs);
            const int hidden = (int)DungeonSurface.Hidden;
            var used = new List<int>();
            for (int s = 0; s < b.Triangles.Length; s++)
                if (b.Triangles[s].Count > 0 && s != hidden)
                    used.Add(s);
            int seen = used.Count;
            if (b.Triangles[hidden].Count > 0)
                used.Add(hidden);   // last, without a material: it is part of the collider, but nothing draws it
            mesh.subMeshCount = Mathf.Max(1, used.Count);
            mats = new Material[seen];
            bool tangents = false;
            for (int i = 0; i < used.Count; i++)
            {
                mesh.SetTriangles(b.Triangles[used[i]], i, false);
                if (i >= seen)
                    continue;
                mats[i] = used[i] < (int)DungeonSurface.Count ? materials.BySurface[used[i]] : profile.Walls.Materials[used[i] - (int)DungeonSurface.Count];
                tangents |= NeedsTangents(mats[i]);
            }
            mesh.RecalculateBounds();
            if (tangents)
                mesh.RecalculateTangents();
            createdMeshes.Add(mesh);
            return mesh;
        }

        /// <summary>Has the material a normal map, or a shader that may have one (tangents take time to work out)?</summary>
        private bool NeedsTangents(Material m)
        {
            if (profile.Theme == null || m == null)
                return false;
            if (!m.HasProperty("_BumpMap"))
                return true;   // a shader of its own: it may use them
            return m.GetTexture("_BumpMap") != null || (m.HasProperty("_DetailNormalMap") && m.GetTexture("_DetailNormalMap") != null);
        }

        /// <summary>A mesh without a collider (water: players and mobs wade through it; the walls' architecture). The NavMesh ignores it.</summary>
        private GameObject CreateVisualOnly(string name, Transform parent, MeshBuffers visual, bool shadows = false)
        {
            var go = new GameObject(name);
            go.layer = B.geometryLayer;
            go.transform.SetParent(parent, false);
            Mesh mesh = ToMesh(visual, name, out Material[] mats);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = mats;
            renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            var modifier = go.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            return go;
        }

        private GameObject CreateMeshObject(string name, Transform parent, MeshBuffers visual, MeshBuffers collider)
        {
            var go = new GameObject(name);
            go.layer = B.geometryLayer;
            go.transform.SetParent(parent, false);
            Mesh mesh = ToMesh(visual, name, out Material[] mats);
            if (mats.Length > 0)
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = mats;
                renderer.shadowCastingMode = B.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            }
            // Cooked on a job thread with the collider's cooking options and assigned at the end of the floor
            // (see BuildFloor): nothing is cooked on the main thread, and no "missing pre-baked collision" warning.
            var mc = go.AddComponent<MeshCollider>();
            colliderBakes.Add(mc, collider != null && !collider.IsEmpty ? ToMesh(collider, name + " Collider", out _) : mesh);
#if UNITY_EDITOR
            if (!Application.isPlaying && B.markStatic)
                go.isStatic = true;
#endif
            return go;
        }

        // ------------------------------------------------------------------ tile kit, prefab rooms, doors

        private IEnumerator BuildTileKit(FloorLayout floor, Transform parent)
        {
            DungeonTheme t = profile.Theme;
            bool themeKit = profile.HasTileKit && t != null;
            float module = profile.TileKit.ModuleSize > 0f ? profile.TileKit.ModuleSize : 2f;
            float wallHeight = profile.TileKit.WallPrefabHeight > 0f ? profile.TileKit.WallPrefabHeight : 4f;
            List<TileKitItem> items = TileKitPlanner.Plan(floor, new TileKitPlanner.Options
            {
                CellSize = layout.CellSize,
                ModuleSize = module,
                WallPrefabHeight = wallHeight,
                ScaleWallsToCeiling = profile.TileKit.ScaleWallsToCeiling,
                Ceilings = B.buildCeilings,
                DoorFrames = B.doorFrames,
                DoubleDoorFrames = themeKit && t.doubleDoorFrame != null && !profile.HasRoomPieces,
            });
            RoomPiecesInfo[] cellPieces = RoomPiecesMap.Cells(profile, floor);
            foreach (TileKitItem item in items)
            {
                // The room's own piece first, else the theme's tile kit.
                RoomPiecesInfo rp = cellPieces != null && item.Cell >= 0 && item.Cell < cellPieces.Length ? cellPieces[item.Cell] : null;
                GameObject prefab = rp != null && rp.Has(item.Piece) ? rp.Source.For(item.Piece) : null;
                Vector3 scale = item.Scale;
                if (prefab != null)
                {
                    // Pieces of another module size / wall height than the theme's are scaled to fit the cell.
                    float r = rp.ModuleSize > 0f ? module / rp.ModuleSize : 1f;
                    float h = rp.WallPrefabHeight > 0f ? wallHeight / rp.WallPrefabHeight : 1f;
                    scale = item.Piece == TileKitPiece.Wall ? new Vector3(scale.x * r, scale.y * h, scale.z)
                        : item.Piece == TileKitPiece.Pillar ? new Vector3(scale.x * r, scale.y * h, scale.z * r)
                        : new Vector3(scale.x * r, scale.y, scale.z * r);
                }
                else if (themeKit)
                {
                    switch (item.Piece)
                    {
                        case TileKitPiece.Floor: prefab = t.floorTile; break;
                        case TileKitPiece.Wall: prefab = t.wallSegment; break;
                        case TileKitPiece.Ceiling: prefab = t.ceilingTile; break;
                        case TileKitPiece.DoorFrame: prefab = t.doorFrame; break;
                        case TileKitPiece.DoubleDoorFrame: prefab = t.doubleDoorFrame; break;
                        default: prefab = t.pillar; break;
                    }
                }
                if (prefab == null)
                    continue;   // the generated geometry is there
                GameObject go = pool.Get(prefab, parent, item.Position, Quaternion.Euler(0f, item.Yaw, 0f));
                go.transform.localScale = Vector3.Scale(prefab.transform.localScale, scale);
                if (item.Height > 0f)
                    FitTo(go, item.Height);
                pooledInstances.Add(go);
                if (Tick())
                    yield return null;
            }
        }

        private void BuildPrefabRooms(FloorLayout floor, Transform parent)
        {
            float cs = layout.CellSize;
            TileGrid g = floor.Grid;
            foreach (Area area in floor.Areas)
            {
                if (area.TemplateIndex < 0 || !area.TemplateApplied)
                    continue;
                TemplateInfo t = profile.Templates[area.TemplateIndex];
                if (!t.IsPrefab || t.Source == null || t.Source.prefab == null)
                    continue;
                RoomTemplate src = t.Source;
                Vector2Int o = area.TemplateOrigin;
                Vector3 pos;
                switch (src.pivot)
                {
                    case RoomTemplate.Pivot.SouthWestCorner: pos = new Vector3(o.x * cs, 0f, o.y * cs); break;
                    case RoomTemplate.Pivot.NorthWestCorner: pos = new Vector3(o.x * cs, 0f, (o.y + t.Height) * cs); break;
                    default: pos = new Vector3((o.x + t.Width * 0.5f) * cs, 0f, (o.y + t.Height * 0.5f) * cs); break;
                }
                GameObject go = pool.Get(src.prefab, parent, pos + src.prefabOffset, Quaternion.identity);
                go.name = $"{src.name} (area {area.Id})";
                pooledInstances.Add(go);

                var used = new bool[t.Sockets.Count];
                for (int i = 0; i < t.Sockets.Count; i++)
                {
                    Vector3Int sck = t.Sockets[i];
                    var front = new Vector2Int(o.x + sck.x, o.y + sck.y) + ((Dir4)sck.z).Delta();
                    used[i] = g.InBounds(front) && g.IsWalkable(g.Index(front));
                }

                if (t.Legacy)
                {
                    // Sockets are North, South, East, West - RoomBehaviour's wall order.
                    var legacy = go.GetComponent<RoomBehaviour>();
                    if (legacy != null)
                        legacy.UpdateRoom(used);
                }
                else if (src.sockets != null)
                {
                    for (int i = 0; i < src.sockets.Count && i < used.Length; i++)
                    {
                        RoomTemplate.Socket sck = src.sockets[i];
                        SetChildActive(go.transform, sck.openChild, used[i]);
                        SetChildActive(go.transform, sck.closedChild, !used[i]);
                    }
                }
            }
        }

        private static void SetChildActive(Transform root, string path, bool active)
        {
            if (string.IsNullOrEmpty(path))
                return;
            Transform t = root.Find(path);
            if (t != null)
                t.gameObject.SetActive(active);
        }

        private void BuildDoors(FloorLayout floor, Transform parent)
        {
            TileGrid g = floor.Grid;
            float cs = layout.CellSize;
            DungeonTheme theme = profile.Theme;
            // Secret doors opened by a hidden lever (wine cellars) can't be found by searching.
            var leverDoors = new HashSet<int>();
            // Doorways with a gate, a vault door or a shortcut door of their own.
            var taken = new HashSet<int>();
            foreach (Placement p in layout.Placements)
            {
                if (p.Floor != floor.Index)
                    continue;
                if (p.Kind == PlacementKind.Lever && p.Entry == 0)
                    leverDoors.Add(p.Link);
                if (p.Kind == PlacementKind.Gate || p.Kind == PlacementKind.LockedDoor || p.Kind == PlacementKind.Shortcut || p.Kind == PlacementKind.ShiftingWall)
                {
                    var at = Vector2Int.FloorToInt(p.Cell);
                    if (g.InBounds(at))
                        taken.Add(g.Index(at));
                }
            }
            int seed = layout.FloorBuildSeed(floor.Index);
            float doorHeight = profile.Ceilings != null ? profile.Ceilings.doorHeight : 2.6f;
            var secrets = new Dictionary<int, DungeonSecretDoor>();
            // Every doorway that has a door: those first, a secret one's block too.
            var hung = new HashSet<int>(taken);
            for (int i = 0; i < g.Count; i++)
                if (g.Type[i] == CellType.Door && g.Has(i, CellFlags.Secret))
                    hung.Add(i);
            for (int i = 0; i < g.Count; i++)
            {
                if (g.Type[i] != CellType.Door || g.Has(i, CellFlags.Prefab))
                    continue;
                int x = i % g.Width, y = i / g.Width;
                bool passageNS = g.IsWalkable(g.Neighbor(i, 0)) && g.IsWalkable(g.Neighbor(i, 2));
                var center = new Vector3((x + 0.5f) * cs, g.FloorHeight[i], (y + 0.5f) * cs);
                Quaternion rot = Quaternion.Euler(0f, passageNS ? 0f : 90f, 0f);

                if (g.Has(i, CellFlags.Secret))
                {
                    GameObject door;
                    float height = g.CeilingHeight[i] - g.FloorHeight[i];
                    if (theme != null && theme.secretDoor != null)
                    {
                        door = pool.Get(theme.secretDoor, parent, center, rot);
                        FitTo(door, height);
                        pooledInstances.Add(door);
                    }
                    else
                    {
                        door = SecretWall(parent, center, rot, height, seed, i);
                    }
                    var secret = door.GetComponent<DungeonSecretDoor>();
                    if (secret == null)
                        secret = door.AddComponent<DungeonSecretDoor>();
                    // (A wide one has two halves that open together.)
                    int half = g.DoorTwin(i);
                    secret.searchable = !leverDoors.Contains(i) && !leverDoors.Contains(half);
                    secret.Twin = null;
                    if (secrets.TryGetValue(half, out DungeonSecretDoor twinDoor))
                    {
                        secret.Twin = twinDoor;
                        twinDoor.Twin = secret;
                    }
                    secrets[i] = secret;
                    Instance.RegisterSecretDoor(floor.Index, i, secret);
                    DungeonNetIds.Assign(Instance, door, DungeonNetIds.ForSecretDoor(floor.Index, i), floor.Index);
                    // (Explicit null checks: in the editor GetComponent returns a "fake null" that ?? doesn't see.)
                    var modifier = door.GetComponent<NavMeshModifier>();
                    if (modifier == null)
                        modifier = door.AddComponent<NavMeshModifier>();
                    modifier.ignoreFromBuild = true;
                    var obstacle = door.GetComponent<NavMeshObstacle>();
                    if (obstacle == null)
                        obstacle = door.AddComponent<NavMeshObstacle>();
                    obstacle.carving = true;
                    obstacle.shape = NavMeshObstacleShape.Box;
                    var box = door.GetComponent<BoxCollider>();
                    obstacle.center = box != null ? box.center : Vector3.up * (height * 0.5f);
                    obstacle.size = box != null ? box.size : new Vector3(cs, height, cs * 0.9f);
                    continue;
                }

                // (No door between a corridor and a cave: its leaf would open into the rock.)
                if (g.Has(i, CellFlags.Organic) || taken.Contains(i) || OntoRock(g, i, passageNS))
                    continue;
                int twin = g.DoorTwin(i);
                if (twin >= 0 && (twin < i || taken.Contains(twin) || OntoRock(g, twin, passageNS)))
                    continue;   // (the pair has one door)
                // (A theme with a door but without a double door has two single ones there.)
                bool pair = twin >= 0 && theme != null && theme.doubleDoor == null && theme.door != null;
                GameObject prefab = theme == null ? null : twin >= 0 && !pair ? theme.doubleDoor : theme.door;
                if ((prefab == null && !B.builtInDoors) || PlacementRandom.Value(seed, 0x444F4F52, i, 0, 1) >= B.doorChance)
                    continue;
                // Two doorways one after the other: only the first has a door, their leaves would meet.
                if (DoorAhead(g, hung, i, passageNS) || (twin >= 0 && DoorAhead(g, hung, twin, passageNS)))
                    continue;
                hung.Add(i);
                if (twin >= 0)
                    hung.Add(twin);
                if (twin >= 0)
                    center = new Vector3((g.Center(i).x + g.Center(twin).x) * 0.5f * cs, center.y, (g.Center(i).y + g.Center(twin).y) * 0.5f * cs);
                float doorway = g.DoorwayHeight(i, doorHeight);
                if (pair)
                    AddPair(prefab, parent, center, rot, doorway, floor.Index, i, twin, seed);
                else
                    AddDoor(prefab, parent, center, rot, doorway, floor.Index, i, seed);
            }
        }

        /// <summary>
        /// Two single doors side by side in a wide doorway: their hinges on the outer sides, meeting in the middle, each wide
        /// enough to fill its half of the frame.
        /// </summary>
        private void AddPair(GameObject prefab, Transform parent, Vector3 center, Quaternion rot, float height, int floor, int cell, int twin, int seed)
        {
            float cs = layout.CellSize;
            PropBox box = PropBox.Measure(prefab, null, DungeonPrimitive.None, PropPlacement.Doorway, 0f);
            float own = Mathf.Max(0.1f, box.Width) * CellScale(prefab), middle = (box.Min.x + box.Max.x) * 0.5f / Mathf.Max(0.1f, box.Width);
            // The tile kit's single frame is there twice as wide (see TileKitPlanner), the generated one has slimmer posts.
            bool stretched = profile.HasTileKit && profile.TileKit.HasDoorFrame && B.doorFrames;
            float width = stretched ? own : Mathf.Clamp(B.doorFrames ? cs - 0.22f : cs, own * 0.8f, own * 1.5f);
            if (Fills(prefab))
            {
                own = width = OpeningOf(layout.Floors[floor].Grid, cell).x * 0.5f;
                middle = 0f;
            }
            DungeonDoor first = null;
            for (int k = 0; k < 2; k++)
            {
                // (A door's hinge is at its -x side.)
                Quaternion turned = k == 0 ? rot : rot * Quaternion.Euler(0f, 180f, 0f);
                Vector3 at = center + turned * new Vector3(-width * 0.5f - middle * width, 0f, 0f);
                DungeonDoor door = AddDoor(prefab, parent, at, turned, height, floor, k == 0 ? cell : twin, seed, width / own, k == 0 ? 0 : 180, cell);
                if (door != null && first != null)
                {
                    first.Other = door;
                    door.Other = first;
                }
                first = door;
            }
        }

        private static bool OntoRock(TileGrid g, int cell, bool passageNS)
        {
            int before = g.Neighbor(cell, passageNS ? 0 : 1), behind = g.Neighbor(cell, passageNS ? 2 : 3);
            return (before >= 0 && g.Has(before, CellFlags.Organic)) || (behind >= 0 && g.Has(behind, CellFlags.Organic));
        }

        /// <summary>Is there a door already in the way of this one's leaf: within two cells along its passage, or beside that?</summary>
        private static bool DoorAhead(TileGrid g, HashSet<int> hung, int cell, bool passageNS)
        {
            int x = g.X(cell), y = g.Y(cell);
            for (int along = -2; along <= 2; along++)
                for (int across = -1; across <= 1; across++)
                {
                    var at = passageNS ? new Vector2Int(x + across, y + along) : new Vector2Int(x + along, y + across);
                    if (along != 0 && g.InBounds(at) && hung.Contains(g.Index(at)))
                        return true;
                }
            return false;
        }

        /// <summary>
        /// An ordinary door that opens and closes, some of them left open. The same on the server and every client. Half of a
        /// wide doorway (<paramref name="turn"/>: how far it was turned round): made <paramref name="wider"/>, and open the same
        /// way as the other half (<paramref name="like"/>: the doorway's cell that decides). Without a prefab: the built-in one.
        /// </summary>
        private DungeonDoor AddDoor(GameObject prefab, Transform parent, Vector3 center, Quaternion rot, float height, int floor, int cell, int seed,
            float wider = 1f, int turn = -1, int like = -1)
        {
            // Turned either way round, so not every door has its hinges on the same side.
            if (turn < 0 && PlacementRandom.Value(seed, 0x444F4F52, cell, 0, 2) < 0.5f)
                rot *= Quaternion.Euler(0f, 180f, 0f);
            GameObject go;
            if (prefab != null)
            {
                go = pool.Get(prefab, parent, center, rot);
                pooledInstances.Add(go);
                Vector2 opening = OpeningOf(layout.Floors[floor].Grid, cell);
                FitDoor(go, prefab, height, turn >= 0 ? new Vector2(opening.x * 0.5f, opening.y) : opening, wider);
            }
            else
            {
                go = primitives.Door("Door", BuiltInDoor(layout.Floors[floor], cell, seed));
                go.transform.SetParent(parent, false);
                go.transform.localPosition = center;
                go.transform.localRotation = rot;
            }
            var modifier = go.GetComponent<NavMeshModifier>();
            if (modifier == null)
                modifier = go.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            var door = go.GetComponentInChildren<DungeonDoor>();
            if (door == null && go.GetComponentInChildren<Interactable>() == null)
                door = go.AddComponent<DungeonDoor>();
            DungeonNetIds.Assign(Instance, go, DungeonNetIds.ForSecretDoor(floor, cell), floor);
            if (door == null)
                return null;
            door.Other = null;
            int decides = like >= 0 ? like : cell;
            if (PlacementRandom.Value(seed, 0x444F4F52, decides, 0, 3) < 0.3f)
                door.StartOpen((PlacementRandom.Value(seed, 0x444F4F52, decides, 0, 4) < 0.5f ? 1 : -1) * (turn == 180 ? -1 : 1));
            return door;
        }

        /// <summary>
        /// Which built-in door a doorway gets: the one of the dungeon's kind (see <see cref="PropModels.Door"/>), made to fill the
        /// opening of the generated frame, a wide one with two leaves.
        /// </summary>
        private DoorOrder BuiltInDoor(FloorLayout floor, int cell, int seed)
        {
            Vector2 opening = OpeningOf(floor.Grid, cell);
            // Most doors of a floor are alike.
            int like = PlacementRandom.Value(seed, 0x444F4F52, cell, 0, 5) < 0.7f ? -1 : cell;
            int version = (int)(PlacementRandom.Value(seed, 0x444F4F52, like, 0, 6) * PropModels.DoorVersions);
            return new DoorOrder(profile.Type, opening.x, opening.y, version, floor.Grid.DoorTwin(cell) >= 0);
        }

        /// <summary>The opening of a doorway, both halves of a wide one: between the posts of its generated frame and up to the lintel (meters).</summary>
        private Vector2 OpeningOf(TileGrid g, int cell)
        {
            float cs = layout.CellSize, doorHeight = profile.Ceilings != null ? profile.Ceilings.doorHeight : 2.6f;
            bool wide = g.DoorTwin(cell) >= 0;
            float across = wide ? cs * 2f : cs;
            return B.doorFrames
                ? new Vector2(across - DungeonMesher.DoorPost(cs, wide) * 2f, g.DoorOpening(cell, doorHeight))
                : new Vector2(across, g.DoorwayHeight(cell, doorHeight));
        }

        /// <summary>Is a prefab made to fill the opening it stands in (<see cref="DungeonFit.FitMode.Fill"/>)?</summary>
        private static bool Fills(GameObject prefab) => prefab.TryGetComponent(out DungeonFit fit) && fit.mode == DungeonFit.FitMode.Fill;

        /// <summary>
        /// What spans a passage (mine timbers, a tripwire) and is made to fill it is made as wide as the passage; its height stays
        /// (but for the placement's own <paramref name="scale"/>). False: the prefab is no such model.
        /// </summary>
        private static bool FillAcross(GameObject go, GameObject prefab, float across, float scale = 1f)
        {
            if (!Fills(prefab))
                return false;
            var fit = go.GetComponent<DungeonFit>();
            fit.Fill(across, fit.height * (scale > 0f ? scale : 1f));
            return true;
        }

        /// <summary>
        /// Fits a door or a gate into its place: one that is made to fill it gets the size of the <paramref name="opening"/>,
        /// another one is made as wide as the cells ask for (and <paramref name="wider"/>) and fitted to the doorway's height.
        /// </summary>
        private void FitDoor(GameObject go, GameObject prefab, float height, Vector2 opening, float wider = 1f)
        {
            if (Fills(prefab))
            {
                go.GetComponent<DungeonFit>().Fill(opening.x, opening.y);
                return;
            }
            ScaleToCell(go, prefab);
            if (Mathf.Abs(wider - 1f) > 0.005f)
                go.transform.localScale = Vector3.Scale(go.transform.localScale, new Vector3(wider, 1f, 1f));
            FitTo(go, height);
        }

        /// <summary>
        /// A piece made to fit (<see cref="DungeonFit"/>) for another module size than the cells is made wider or narrower;
        /// others keep the size they have.
        /// </summary>
        private void ScaleToCell(GameObject go, GameObject prefab)
        {
            float s = CellScale(prefab);
            if (Mathf.Abs(s - 1f) > 0.005f)
                go.transform.localScale = Vector3.Scale(prefab.transform.localScale, new Vector3(s, 1f, s));
        }

        /// <summary>How much wider a piece has to be than it was made (1 = it keeps its size).</summary>
        private float CellScale(GameObject prefab) =>
            prefab.TryGetComponent(out DungeonFit fit) && fit.mode != DungeonFit.FitMode.Fill ? layout.CellSize / Mathf.Max(0.1f, profile.TileKit.ModuleSize) : 1f;

        /// <summary>A model with a <see cref="DungeonFit"/> is fitted to the height of its place.</summary>
        private static void FitTo(GameObject go, float height)
        {
            var fit = go.GetComponent<DungeonFit>();
            if (fit != null && height > 0.1f)
                fit.Fit(height / Mathf.Max(0.01f, go.transform.localScale.y));
        }

        /// <summary>
        /// The block of wall that hides a secret passage: the same material, its texture running on from the walls beside it,
        /// with the theme's plinth at its foot - only a hair's breadth behind their faces.
        /// </summary>
        private GameObject SecretWall(Transform parent, Vector3 center, Quaternion rot, float height, int seed, int cell)
        {
            float cs = layout.CellSize;
            var go = new GameObject("Secret Door") { layer = B.geometryLayer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rot;
            var size = new Vector3(cs * 1.02f, height + 0.2f, cs - 0.03f);
            // Laid out where it stands (textures follow the floor's coordinates), then moved to its own pivot.
            bool turned = Mathf.Abs(Mathf.DeltaAngle(rot.eulerAngles.y, 90f)) < 1f || Mathf.Abs(Mathf.DeltaAngle(rot.eulerAngles.y, 270f)) < 1f;
            Vector3 half = (turned ? new Vector3(size.z, size.y, size.x) : size) * 0.5f;
            var block = new MeshBuffers(profile.Walls.Materials.Count) { TextureScale = profile.TextureScale };
            Vector3 middle = center + Vector3.up * (size.y * 0.5f - 0.05f);
            block.Box(middle - half, middle + half, DungeonSurface.BuiltWall);
            // The plinth of the walls beside it runs on along both of its sides.
            if (profile.Walls.Base is PieceMesh foot)
                for (int side = 0; side < 2; side++)
                {
                    float yaw = rot.eulerAngles.y + side * 180f;
                    Vector3 face = center + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0f, size.z * 0.5f);
                    WallDetails.Place(block, foot.For(seed, cell, side), new Vector2(face.x, face.z), yaw, profile.Walls.ScaleOf(foot, cs), v => center.y + v.y);
                }
            Quaternion back = Quaternion.Inverse(rot);
            for (int k = 0; k < block.Vertices.Count; k++)
            {
                block.Vertices[k] = back * (block.Vertices[k] - center);
                block.Normals[k] = back * block.Normals[k];
            }
            Mesh mesh = ToMesh(block, "Secret Door", out Material[] mats);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = mats;
            var box = go.AddComponent<BoxCollider>();
            box.center = Vector3.up * (size.y * 0.5f - 0.05f);
            box.size = size;
            return go;
        }

        // ------------------------------------------------------------------ floor mechanics

        /// <summary>Climbable vines round a giant root up the middle of a climb shaft, and its climbing volume.</summary>
        private void AddClimb(GameObject go, LinkMeshData link)
        {
            Bounds v = link.ClimbVolume;
            if (v.size.y <= 0f)
                return;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = v.center;
            box.size = new Vector3(Mathf.Max(0.5f, v.size.x - 0.2f), v.size.y, Mathf.Max(0.5f, v.size.z - 0.2f));
            go.AddComponent<DungeonClimbable>();
            var foot = new Vector3(v.center.x, v.min.y, v.center.z);
            GameObject model = profile.Theme != null ? profile.Theme.climb : null;
            if (model != null)
            {
                GameObject climb = pool.Get(model, go.transform, foot, Quaternion.identity);
                pooledInstances.Add(climb);
                FitTo(climb, v.size.y);
                return;
            }
            GameObject vines = primitives.ClimbingRoot(v.size.y, Mathf.Min(v.size.x, v.size.z));
            vines.transform.SetParent(go.transform, false);
            vines.transform.localPosition = foot;
        }

        /// <summary>
        /// The black fog filling a chasm whose fall kills: a dark sheet at <paramref name="fogTop"/> (below the ledges and
        /// under the bridges) over an opaque black floor a little lower - no colliders, falling players pass into it and die.
        /// </summary>
        private void BuildVoidFog(FloorLayout floor, Transform parent, float fogTop)
        {
            TileGrid g = floor.Grid;
            float cs = layout.CellSize;
            Color color = profile.Theme != null ? profile.Theme.voidColor : new Color(0.01f, 0.01f, 0.025f);
            var layers = new (float y, Material mat)[]
            {
                (fogTop - 1.2f, materials.Flat(Color.black)),
                (fogTop - 0.8f, materials.Fog(color, 0.55f)),
                (fogTop - 0.4f, materials.Fog(color, 0.55f)),
                (fogTop, materials.Fog(color, 0.6f)),
            };
            foreach (var (y, mat) in layers)
            {
                var verts = new List<Vector3>();
                var tris = new List<int>();
                for (int i = 0; i < g.Count; i++)
                {
                    if (!g.IsChasm(i) && !g.IsBridge(i))
                        continue;
                    // A little wider than the cell, so the sheet has no seams and tucks under the cliffs.
                    float x0 = (g.X(i) - 0.05f) * cs, x1 = (g.X(i) + 1.05f) * cs, z0 = (g.Y(i) - 0.05f) * cs, z1 = (g.Y(i) + 1.05f) * cs;
                    int v = verts.Count;
                    verts.Add(new Vector3(x0, y, z0));
                    verts.Add(new Vector3(x0, y, z1));
                    verts.Add(new Vector3(x1, y, z1));
                    verts.Add(new Vector3(x1, y, z0));
                    tris.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
                }
                if (verts.Count == 0)
                    return;
                var mesh = new Mesh { name = "Void Fog" };
                if (verts.Count > 65000)
                    mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                createdMeshes.Add(mesh);
                var go = new GameObject("Void Fog");
                go.layer = B.geometryLayer;
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                go.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
            }
        }

        /// <summary>The floor-wide mechanics: falls into the chasm, astral gravity flips, shifting walls.</summary>
        private void AddFloorMechanics(int f)
        {
            FloorLayout floor = layout.Floors[f];
            GameObject go = floorRoots[f].gameObject;
            RoomEventSettings m = profile.Mechanics ?? new RoomEventSettings();
            bool chasm = floor.Spec.Style.HasChasm();
            for (int i = 0; i < floor.Grid.Count && !chasm; i++)
                chasm = floor.Grid.IsChasm(i);
            if (chasm)
            {
                bool kills = m.chasmFallRule == ChasmFall.Death || (m.chasmFallRule == ChasmFall.FloorBelowElseDeath && floor.Spec.IsLast);
                float fogTop = -Mathf.Max(0.5f, m.voidFogDepth);
                go.AddComponent<DungeonChasm>().Setup(Instance, f, m.chasmFallRule, m.fallDamage, kills ? fogTop : float.NaN);
                if (kills)
                    BuildVoidFog(floor, Child(go.transform, "Geometry"), fogTop);
            }
            AstralSettings astral = profile.Astral ?? new AstralSettings();
            if (floor.Spec.Style == FloorStyle.Astral && astral.flipInterval.max > 0f)
                go.AddComponent<DungeonGravityShift>().Setup(Instance, f, new Vector2(astral.flipInterval.min, astral.flipInterval.max), astral.flipDuration, astral.floatHeight);
            foreach (Placement p in layout.Placements)
                if (p.Floor == f && p.Kind == PlacementKind.ShiftingWall)
                {
                    go.AddComponent<DungeonShiftingFloor>().Setup(Instance, f, new Vector2(m.shiftInterval.min, m.shiftInterval.max));
                    break;
                }
        }

        // ------------------------------------------------------------------ placements

        private GameObject SpawnPlacement(Placement p, int index, Transform parent)
        {
            float cs = layout.CellSize;
            var local = new Vector3(p.Cell.x * cs, p.Height, p.Cell.y * cs);
            Quaternion rot = Quaternion.Euler(0f, p.Yaw, 0f);
            GameObject prefab = null;
            GameObject go = null;
            string entryName = p.Kind.ToString();
            DungeonTheme theme = profile.Theme;
            if (Replica && !BuiltOnClients(p))
                return null;
            // Its number in the server's layout: what a stand-in looks like must be the same for every player.
            int id = layout.PlacementId(index);

            switch (p.Kind)
            {
                case PlacementKind.PlayerSpawn:
                    go = new GameObject("Player Spawn");
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = local;
                    go.transform.localRotation = rot;
                    return go;
                case PlacementKind.EntrancePortal:
                case PlacementKind.ExitPortal:
                {
                    bool entrance = p.Kind == PlacementKind.EntrancePortal;
                    prefab = theme != null ? (entrance ? theme.entrancePortal : theme.exitPortal) : null;
                    go = prefab != null
                        ? pool.Get(prefab, parent, local, rot)
                        : Primitive(entrance ? DungeonPrimitive.EntrancePortal : DungeonPrimitive.ExitPortal, entrance ? "Entrance Portal" : "Exit Portal", Color.white, 0f, 0, parent, local, rot);
                    var portal = go.GetComponent<DungeonPortal>();
                    if (portal == null)
                        portal = go.AddComponent<DungeonPortal>();
                    portal.action = entrance ? DungeonPortal.PortalAction.ReturnToWorld : settings.ExitAction;
                    break;
                }
                case PlacementKind.Key:
                    prefab = theme != null ? theme.key : null;
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(DungeonPrimitive.Key, "Vault Key", Color.white, 0f, id, parent, local, rot);
                    if (go.GetComponent<DungeonKey>() == null)
                        go.AddComponent<DungeonKey>();
                    entryName = "Vault Key";
                    break;
                case PlacementKind.Gate:
                case PlacementKind.LockedDoor:
                case PlacementKind.Shortcut:
                    go = Barrier(p, index, parent, local, rot, out prefab, out entryName);
                    break;
                case PlacementKind.Switch:
                    prefab = theme != null ? theme.pressurePlate : null;
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(DungeonPrimitive.PressurePlate, "Pressure Plate", Color.white, 0f, id, parent, local, rot);
                    if (go.GetComponent<DungeonPressurePlate>() == null)
                        go.AddComponent<DungeonPressurePlate>();
                    entryName = "Pressure Plate";
                    break;
                case PlacementKind.RoomController:
                {
                    var mode = (RoomEventMode)p.Link;
                    go = new GameObject($"Room Event {mode} (area {p.Area})");
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = local;
                    if (mode == RoomEventMode.Puzzle)
                        go.AddComponent<DungeonPuzzle>().Setup(Instance, p.Floor, p.Area);
                    else
                        go.AddComponent<DungeonRoomEvent>().Setup(Instance, p.Floor, p.Area, mode, p.Tier);
                    entryName = mode.ToString();
                    break;
                }
                case PlacementKind.Teleporter:
                {
                    bool painting = p.Entry == 1;
                    prefab = theme == null ? null : painting ? theme.magicPainting : theme.teleporter;
                    entryName = painting ? "Magic Painting" : "Teleport Pad";
                    go = prefab != null ? pool.Get(prefab, parent, local, rot)
                        : Primitive(painting ? DungeonPrimitive.MagicPainting : DungeonPrimitive.Teleporter, entryName, Color.white, 0f, id, parent, local, rot);
                    var tp = go.GetComponent<DungeonTeleporter>();
                    if (tp == null)
                        tp = go.AddComponent<DungeonTeleporter>();
                    tp.style = painting ? DungeonTeleporter.Style.Painting : DungeonTeleporter.Style.Pad;
                    break;
                }
                case PlacementKind.MovingPlatform:
                    go = MovingPlatform(p, index, parent, local, rot, out prefab);
                    entryName = "Moving Platform";
                    break;
                case PlacementKind.Tripwire:
                {
                    prefab = theme != null ? theme.tripwire : null;
                    // From wall to wall (it hangs in the middle of the passage).
                    int cells = CellsAcross(p, Dir4Util.FromYaw(p.Yaw));
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(DungeonPrimitive.Tripwire, "Tripwire", Color.white, layout.CellSize * cells, id, parent, local, rot);
                    if (prefab != null && !FillAcross(go, prefab, layout.CellSize * cells))
                    {
                        ScaleToCell(go, prefab);
                        if (cells > 1)
                            go.transform.localScale = Vector3.Scale(go.transform.localScale, new Vector3(cells, 1f, 1f));
                    }
                    var wire = go.GetComponent<DungeonTripwire>();
                    if (wire == null)
                        wire = go.AddComponent<DungeonTripwire>();
                    wire.halfLength = layout.CellSize * cells * 0.5f / Mathf.Max(0.01f, Mathf.Abs(go.transform.localScale.x));
                    break;
                }
                case PlacementKind.ArrowLauncher:
                {
                    prefab = theme != null ? theme.arrowLauncher : null;
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(DungeonPrimitive.DartTrap, "Arrow Launcher", Color.white, 0f, id, parent, local, rot);
                    var trap = go.GetComponent<DungeonDartTrap>();
                    if (trap == null)
                        trap = go.AddComponent<DungeonDartTrap>();
                    trap.triggeredOnly = true;
                    trap.volley = 2;
                    // Its arrows fly right across the passage.
                    trap.range = layout.CellSize * Mathf.Max(2, CellsAcross(p, Dir4Util.FromYaw(p.Yaw).Right()));
                    trap.element = ElementType.None;
                    break;
                }
                case PlacementKind.ShiftingWall:
                    go = Barrier(p, index, parent, local, rot, out prefab, out entryName);
                    break;
                case PlacementKind.Lever:
                {
                    // Tier 1: no wall to hang on (a room over the void) - the one with a post, or a plain post down to the
                    // floor, 1.1 m below (the height the population puts levers at).
                    bool standing = p.Tier == 1;
                    prefab = theme == null ? null : standing && theme.standingLever != null ? theme.standingLever : theme.lever;
                    // (Its versions: two plain ones, then two that shut a pipe.)
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(DungeonPrimitive.Lever, "Lever", Color.white, 0f, (p.Entry == 1 ? 2 : 0) + (id & 1), parent, local, rot);
                    if (standing && (theme == null || prefab != theme.standingLever))
                        primitives.AddPost(go, 1.1f);
                    var lever = go.GetComponent<DungeonLever>();
                    if (lever == null)
                        lever = go.AddComponent<DungeonLever>();
                    lever.action = p.Entry == 1 ? DungeonLever.LeverAction.CloseGasValve : DungeonLever.LeverAction.OpenSecretDoor;
                    entryName = p.Entry == 1 ? "Gas Valve" : "Hidden Lever";
                    break;
                }
                case PlacementKind.Nest:
                {
                    prefab = theme != null ? theme.nest : null;
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(DungeonPrimitive.Nest, "Nest", Color.white, 0f, id, parent, local, rot);
                    var nest = go.GetComponent<DungeonNest>();
                    if (nest == null)
                    {
                        nest = go.AddComponent<DungeonNest>();
                        nest.uses = 0;
                        nest.cooldown = 0.6f;
                        nest.holdToUse = 1.4f;
                        nest.useDistance = 2.2f;
                    }
                    nest.encounter = p.Table == PlacementTable.Encounters && p.Entry >= 0 && p.Entry < profile.Encounters.Count ? profile.Encounters[p.Entry] : null;
                    break;
                }
                case PlacementKind.AreaEffect:
                {
                    go = new GameObject($"Poison Gas (area {p.Area})");
                    go.transform.SetParent(parent, false);
                    go.transform.localPosition = local;
                    var gas = go.AddComponent<DungeonGasCloud>();
                    gas.Setup(Instance, p.Floor, p.Area, materials.Flat(gas.color, 0.8f));
                    entryName = "Poison Gas";
                    break;
                }
                case PlacementKind.Loot:
                {
                    LootInfo e = profile.Loot[p.Entry];
                    entryName = e.Name;
                    prefab = e.Prefab;
                    if (DungeonNet.ServerSession && IsItemPickup(prefab))
                        return SpawnNetworkPickup(p, index, parent, local, rot, prefab, entryName);
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(e.Placeholder, e.Name, Color.white, 0f, LootLook(p, index), parent, local, rot);
                    if (prefab != null && e.AddMechanics)
                        primitives.GiveMechanics(go, e.Placeholder, 0f, LootLook(p, index));   // a chest / urn prefab without its script works anyway
                    GiveDropTable(go, e.DropTable);
                    DungeonThings.Fill(go, ThingSeed(p, id), profile.Things);
                    break;
                }
                default:
                {
                    if (TryBuildFromExtension(p, index, parent, local, rot, out go, out prefab, out entryName))
                        break;
                    if (p.Table != PlacementTable.Props)
                        return null;
                    PropInfo e = profile.Props[p.Entry];
                    entryName = e.Name;
                    // (One of its versions, the same one on the server and every client.)
                    prefab = e.Variants.Length > 1 ? e.Variants[(int)(PlacementRandom.Value(layout.FloorBuildSeed(p.Floor), 0x56415249, layout.PlacementId(index), 0, 1) * e.Variants.Length) % e.Variants.Length] : e.Prefab;
                    float range = SizeOf(p, e);
                    int look = Look(p, index, e.Placeholder);
                    go = prefab != null ? pool.Get(prefab, parent, local, rot) : Primitive(e.Placeholder, e.Name, e.LightColor, range, look, parent, local, rot, id);
                    if (prefab != null && e.AddMechanics)
                        primitives.GiveMechanics(go, e.Placeholder, range, look, id);   // a trap prefab without its script works anyway
                    if (p.Scale > 0f && Mathf.Abs(p.Scale - 1f) > 0.001f)
                        go.transform.localScale = go.transform.localScale * p.Scale;
                    if (prefab != null && !FillAcross(go, prefab, layout.CellSize * CellsAcross(p, Dir4Util.FromYaw(p.Yaw)), p.Scale))
                        FitTo(go, CeilingAt(p));
                    e.Trap?.ApplyTo(go);
                    if (p.Link == PlacementLinks.TimedTrap)
                        DungeonPrimitives.PutOnCycle(go, id);   // it can't be walked around: it leaves a moment to pass
                    GiveDropTable(go, e.DropTable);
                    DungeonBooks.Fill(go, ThingSeed(p, id), BooksAbout(p), profile.Books);
                    DungeonThings.Fill(go, ThingSeed(p, id), profile.Things, e.Taking);
                    break;
                }
            }

            if (go == null)
                return null;
            if (prefab != null)
                pooledInstances.Add(go);
            Tag(go, p, index, entryName, prefab);
            if (p.Dormant)
                go.SetActive(false);   // revealed by its room's event
            return go;
        }

        /// <summary>
        /// Which version of a stand-in a placement gets: things people buy by the dozen (pews, chairs, beds, torches) look alike in a
        /// room, crates, bones and shelves do not. The same on the server and on every client.
        /// </summary>
        private int Look(Placement p, int index, DungeonPrimitive kind)
        {
            int id = layout.PlacementId(index);
            if (!PropModels.TryGet(kind, out PropModels.Model model))
                return id;
            int seed = layout.FloorBuildSeed(p.Floor);
            float v = model.Matching ? PlacementRandom.Value(seed, 0x4C6F6F6B, p.Area, p.Entry, 1) : PlacementRandom.Value(seed, 0x4C6F6F6B, id, 0, 0);
            return Mathf.Min(model.Versions - 1, (int)(v * model.Versions));
        }

        /// <summary>A chest shows how good it is (plain, ornate); other loot has the versions every prop has.</summary>
        private int LootLook(Placement p, int index)
        {
            LootInfo e = profile.Loot[p.Entry];
            return e.Placeholder == DungeonPrimitive.Chest ? e.Tier : Look(p, index, e.Placeholder);
        }

        /// <summary>
        /// What a stand-in is given besides its colour: the height of the ceiling for what hangs from it or reaches up to it, the width
        /// of the passage for what spans it, else how far its light reaches.
        /// </summary>
        private float SizeOf(Placement p, PropInfo e)
        {
            if (!PropModels.TryGet(e.Placeholder, out PropModels.Model model) || !model.Sized)
                return e.LightRange;
            if (model.Spans)
                return layout.CellSize * CellsAcross(p, Dir4Util.FromYaw(p.Yaw));
            float ceiling = CeilingAt(p) / Mathf.Max(0.1f, p.Scale);
            // (Nobody builds a pillar up to the roof of a cavern a whole city stands in.)
            return e.Placeholder == DungeonPrimitive.Pillar && ceiling > 12f ? 4.2f : ceiling;
        }

        /// <summary>What decides which books stand on a shelf and what is in the jars: the same on the server and on every client.</summary>
        private uint ThingSeed(Placement p, int id) => BookDice.Mix(unchecked((uint)layout.FloorBuildSeed(p.Floor)), (uint)id);

        private BookSubject BooksAbout(Placement p)
        {
            if (profile.Books.about != BookSubject.None)
                return profile.Books.about;
            Area area = p.Area >= 0 && p.Area < layout.Floors[p.Floor].Areas.Count ? layout.Floors[p.Floor].Areas[p.Area] : null;
            return DungeonBooks.SubjectOf(profile.Type, area != null ? area.Role : AreaRole.None, area != null ? area.Tag : "");
        }

        /// <summary>Has the worker threads put the built-in props of floors <paramref name="first"/>..<paramref name="last"/> together while the rooms are built.</summary>
        private void PrepareProps(int first, int last)
        {
            if (settings.Immediate || !Application.isPlaying)
                return;
            var orders = new List<PropOrder>();
            for (int i = 0; i < layout.Placements.Count; i++)
            {
                Placement p = layout.Placements[i];
                if (p.Floor < first || p.Floor > last)
                    continue;
                PropModels.Model model;
                if (p.Kind == PlacementKind.Loot && p.Entry >= 0 && p.Entry < profile.Loot.Count)
                {
                    LootInfo e = profile.Loot[p.Entry];
                    if (e.Prefab == null && PropModels.TryGet(e.Placeholder, out model))
                        orders.Add(new PropOrder(model, LootLook(p, i), 0f, Color.white));
                }
                else if (p.Table == PlacementTable.Props && p.Entry >= 0 && p.Entry < profile.Props.Count)
                {
                    PropInfo e = profile.Props[p.Entry];
                    if (!e.HasPrefab && PropModels.TryGet(e.Placeholder, out model))
                        orders.Add(new PropOrder(model, Look(p, i, e.Placeholder), SizeOf(p, e), e.LightColor));
                }
            }
            // (A few doors at most: every floor has its own version.)
            var doors = new List<DoorOrder>();
            foreach (FloorLayout floor in layout.Floors)
            {
                if (!B.builtInDoors || floor.Index < first || floor.Index > last)
                    continue;
                int seed = layout.FloorBuildSeed(floor.Index);
                for (int i = 0; i < floor.Grid.Count; i++)
                    if (floor.Grid.Type[i] == CellType.Door && !floor.Grid.Has(i, CellFlags.Secret | CellFlags.Prefab | CellFlags.Organic))
                        doors.Add(BuiltInDoor(floor, i, seed));
            }
            primitives.Workshop.Prepare(orders, DungeonWorkers.Pool, doors);
        }

        /// <summary>
        /// Does a client build this placement? Not mobs (network-spawned by the server), item pickups (networked world
        /// items) or room event controllers (the server runs the fights and replicates gates and reveals).
        /// </summary>
        public static bool BuiltOnClients(Placement p, CompiledProfile profile)
        {
            switch (p.Kind)
            {
                case PlacementKind.Mob:
                case PlacementKind.Boss:
                case PlacementKind.RoomController:
                    return false;
                case PlacementKind.Loot:
                    return profile == null || p.Entry < 0 || p.Entry >= profile.Loot.Count || !IsItemPickup(profile.Loot[p.Entry].Prefab);
                default:
                    return true;
            }
        }

        private bool BuiltOnClients(Placement p) => BuiltOnClients(p, profile);

        /// <summary>A loot prefab that is an item lying on the ground (rather than a container): networked as a world item.</summary>
        public static bool IsItemPickup(GameObject prefab) =>
            prefab != null && prefab.GetComponentInChildren<ItemPickable>(true) != null;

        /// <summary>
        /// Server: an item pickup placed by the layout becomes a networked world item at the scene root of the dungeon's
        /// scene (Fish-Net spawns root objects only). A dormant one is kept back until its room's event reveals it.
        /// </summary>
        private GameObject SpawnNetworkPickup(Placement p, int index, Transform parent, Vector3 local, Quaternion rot, GameObject prefab, string entryName)
        {
            Vector3 world = parent.TransformPoint(local);
            Quaternion worldRot = parent.rotation * rot;
            GameObject go = WorldItems.InstantiatePickable(prefab, world, worldRot, out bool carrier);
            if (go == null)
                return null;
            if (carrier)
                WorldItems.Prepare(go);
            if (go.transform.parent == null && root.scene.IsValid() && go.scene != root.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, root.scene);
            Tag(go, p, index, entryName, null);
            if (p.Dormant)
                go.SetActive(false);   // published when its room's event reveals it
            else
                DungeonNet.SpawnContent(Instance, go, p.Floor, false);   // once its floor is sent to the run's clients
            return go;
        }

        /// <summary>The entry's Item Drop Table goes to the chest / breakable it placed (kept as it is when the entry has none).</summary>
        private static void GiveDropTable(GameObject go, ItemDropTable table)
        {
            if (go == null || table == null)
                return;
            foreach (DungeonChest chest in go.GetComponentsInChildren<DungeonChest>(true))
                chest.dropTable = table;
            foreach (DungeonBreakable b in go.GetComponentsInChildren<DungeonBreakable>(true))
                b.dropTable = table;
        }

        /// <summary>
        /// A platform floating across a chasm along its connection's track (from the cell next to one ledge to the cell
        /// next to the other, its deck level with the ledges).
        /// </summary>
        private GameObject MovingPlatform(Placement p, int index, Transform parent, Vector3 local, Quaternion rot, out GameObject prefab)
        {
            DungeonTheme theme = profile.Theme;
            prefab = theme != null ? theme.movingPlatform : null;
            FloorLayout floor = layout.Floors[p.Floor];
            TileGrid g = floor.Grid;
            float cs = layout.CellSize;
            Connection c = p.Link >= 0 && p.Link < floor.Connections.Count ? floor.Connections[p.Link] : null;
            float ha = c != null && c.DoorA >= 0 ? g.FloorHeight[c.DoorA] : p.Height;
            float hb = c != null && c.DoorB >= 0 ? g.FloorHeight[c.DoorB] : p.Height;
            var waypoints = new List<Vector3>();
            if (c != null)
                for (int k = 0; k < c.Track.Count; k++)
                {
                    int cell = c.Track[k];
                    float t = c.Track.Count > 1 ? k / (float)(c.Track.Count - 1) : 0f;
                    waypoints.Add(new Vector3((g.X(cell) + 0.5f) * cs, Mathf.Lerp(ha, hb, t), (g.Y(cell) + 0.5f) * cs));
                }
            if (waypoints.Count == 0)
                waypoints.Add(new Vector3(local.x, ha, local.z));
            GameObject go = prefab != null ? pool.Get(prefab, parent, waypoints[0], rot)
                : Primitive(DungeonPrimitive.MovingPlatform, "Moving Platform", Color.white, cs, layout.PlacementId(index), parent, waypoints[0], rot);
            var mover = go.GetComponent<DungeonMovingPlatform>();
            if (mover == null)
                mover = go.AddComponent<DungeonMovingPlatform>();
            mover.waypoints = waypoints;
            mover.halfSize = new Vector2(cs * 0.48f, cs * 0.48f);
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null)
                rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var modifier = go.GetComponent<NavMeshModifier>();
            if (modifier == null)
                modifier = go.AddComponent<NavMeshModifier>();
            modifier.ignoreFromBuild = true;
            return go;
        }

        /// <summary>How far the ceiling is above a placement, right over it (in caves it is not level).</summary>
        private float CeilingAt(Placement p)
        {
            TileGrid g = layout.Floors[p.Floor].Grid;
            var cell = Vector2Int.FloorToInt(p.Cell);
            if (!g.InBounds(cell))
                return 4f;
            return GridSurface.Ceiling(g, g.Index(cell), p.Cell) - p.Height;
        }

        /// <summary>A gate, vault door or shortcut door filling its doorway (the theme's prefab or a stand-in).</summary>
        private GameObject Barrier(Placement p, int index, Transform parent, Vector3 local, Quaternion rot, out GameObject prefab, out string name)
        {
            DungeonTheme theme = profile.Theme;
            DungeonPrimitive kind;
            switch (p.Kind)
            {
                case PlacementKind.Gate: prefab = theme != null ? theme.gate : null; kind = DungeonPrimitive.Gate; name = "Gate"; break;
                case PlacementKind.LockedDoor: prefab = theme != null ? theme.lockedDoor : null; kind = DungeonPrimitive.LockedDoor; name = "Vault Door"; break;
                case PlacementKind.ShiftingWall: prefab = theme != null ? theme.shiftingWall : null; kind = DungeonPrimitive.Debris; name = "Shifting Wall"; break;
                default: prefab = theme != null ? theme.shortcutDoor : null; kind = DungeonPrimitive.None; name = "Shortcut Door"; break;
            }
            // Doorways run across the cell: the barrier spans it, facing along the passage.
            Quaternion across = rot;
            bool turned = false;
            GameObject go;
            float ceiling = CeilingAt(p), height = Mathf.Min(ceiling, Mathf.Max(3f, profile.Ceilings != null ? profile.Ceilings.doorHeight + 0.4f : 3.2f));
            bool swings = p.Kind == PlacementKind.LockedDoor || p.Kind == PlacementKind.Shortcut;
            if (swings)
            {
                // The two halves of a wide doorway have their hinges on the outer sides.
                TileGrid g = layout.Floors[p.Floor].Grid;
                var at = Vector2Int.FloorToInt(p.Cell);
                int twin = g.InBounds(at) ? g.DoorTwin(g.Index(at)) : -1;
                if (twin >= 0)
                {
                    Vector2 beside = g.Center(twin) - g.Center(g.Index(at));
                    turned = Vector3.Dot(rot * Vector3.right, new Vector3(beside.x, 0f, beside.y)) < 0f;
                    if (turned)
                        across = rot * Quaternion.Euler(0f, 180f, 0f);
                }
            }
            if (prefab != null)
            {
                go = pool.Get(prefab, parent, local, across);
                FitDoor(go, prefab, height, new Vector2(layout.CellSize * 1.02f, height));
            }
            else
            {
                go = primitives.Barrier(kind, name, layout.CellSize * 1.02f, height, layout.PlacementId(index), turned);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = local;
                go.transform.localRotation = across;
            }
            switch (p.Kind)
            {
                case PlacementKind.Gate:
                    if (go.GetComponent<DungeonGate>() == null)
                        go.AddComponent<DungeonGate>();
                    break;
                case PlacementKind.LockedDoor:
                    if (go.GetComponent<DungeonLockedDoor>() == null)
                        go.AddComponent<DungeonLockedDoor>();
                    break;
                case PlacementKind.ShiftingWall:
                    if (go.GetComponent<DungeonShiftingWall>() == null)
                        go.AddComponent<DungeonShiftingWall>();
                    break;
                default:
                    var shortcut = go.GetComponent<DungeonShortcutDoor>();
                    if (shortcut == null)
                        shortcut = go.AddComponent<DungeonShortcutDoor>();
                    shortcut.fromBehind = turned;
                    break;
            }
            var barrier = go.GetComponent<DungeonBarrier>();
            if (prefab == null && swings)
            {
                // The built-in doors have a leaf on hinges; open, it stands along the passage's wall.
                barrier.opens = DungeonBarrier.OpenMode.Swing;
                barrier.openAngle = 92f;
            }
            // A portcullis under a high ceiling would hang in the air: there it goes into the floor.
            if (barrier != null && barrier.opens == DungeonBarrier.OpenMode.Rise && ceiling > height + 0.6f)
                barrier.opens = DungeonBarrier.OpenMode.Sink;
            DungeonBarrier.PrepareForNavMesh(go);
            if (p.Kind == PlacementKind.Gate || p.Kind == PlacementKind.ShiftingWall)
            {
                // Gates and shifting walls start open: out of the way (and out of the bake) until their room's fight begins.
                foreach (Collider c in go.GetComponentsInChildren<Collider>())
                    if (!c.isTrigger)
                        c.enabled = false;
            }
            return go;
        }

        /// <summary>How many cells wide the passage is where this stands, when it runs <paramref name="along"/> this way.</summary>
        private int CellsAcross(in Placement p, Dir4 along)
        {
            TileGrid g = layout.Floors[p.Floor].Grid;
            var under = Vector2Int.FloorToInt(p.Cell);
            var across = new List<int>();
            return g.InBounds(under) && g.Across(g.Index(under), 6, across, along) ? across.Count : 1;
        }

        // ------------------------------------------------------------------ build extensions (custom stages)

        /// <summary>A session per custom stage that builds what it placed (see <see cref="IDungeonBuildExtension"/>).</summary>
        /// <summary>A build session's collider: with its floor's while a floor is built, else assigned at once.</summary>
        private void AddSessionCollider(MeshCollider collider, Mesh mesh)
        {
            if (collider == null || mesh == null)
                return;
            if (collectingColliders)
                colliderBakes.Add(collider, mesh);
            else
                collider.sharedMesh = mesh;
        }

        private void BeginSessions()
        {
            sessions.Clear();
            if (extensions.Count == 0)
                return;
            var context = new DungeonBuildContext(Instance, layout, profile, materials, primitives, pool, Replica, settings.Immediate, Tick,
                AddSessionCollider, f => f >= 0 && floorRoots != null && f < floorRoots.Length ? floorRoots[f] : null,
                createdMeshes, pooledInstances);
            foreach (IDungeonBuildExtension extension in extensions)
            {
                IDungeonBuildSession session = null;
                Guard(() => session = extension.BeginBuild(context));
                if (session != null)
                    sessions.Add(session);
            }
        }

        /// <summary>False when a custom stage leaves placement <paramref name="index"/> out of this build.</summary>
        private bool ShouldBuild(Placement p, int index)
        {
            foreach (IDungeonBuildSession session in sessions)
            {
                bool build = true;
                Guard(() => build = session.ShouldBuild(p, index));
                if (!build)
                    return false;
            }
            return true;
        }

        private bool TryBuildFromExtension(Placement p, int index, Transform parent, Vector3 local, Quaternion rot, out GameObject go, out GameObject prefab, out string entryName)
        {
            go = null;
            prefab = null;
            entryName = p.Kind.ToString();
            foreach (IDungeonBuildSession session in sessions)
            {
                bool done = false;
                GameObject built = null, from = null;
                string label = entryName;
                Guard(() => done = session.TryBuildPlacement(p, index, parent, local, rot, out built, out from, out label));
                if (!done)
                    continue;
                go = built;
                prefab = from;
                entryName = string.IsNullOrEmpty(label) ? entryName : label;
                return true;
            }
            return false;
        }

        /// <summary>A custom stage's mistake is logged, never allowed to break the dungeon's build.</summary>
        private static void Guard(Action call)
        {
            try
            {
                call();
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogException(e);
            }
        }

        private GameObject Primitive(DungeonPrimitive kind, string name, Color light, float range, int variant, Transform parent, Vector3 local, Quaternion rot, int rhythm = -1)
        {
            GameObject go = primitives.Create(kind, name, light, range, variant, rhythm);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            go.transform.localRotation = rot;
            return go;
        }

        private void Tag(GameObject go, Placement p, int index, string entryName, GameObject prefab)
        {
            var tag = go.GetComponent<DungeonSpawned>();
            if (tag == null)
                tag = go.AddComponent<DungeonSpawned>();
            tag.kind = p.Kind;
            tag.floor = p.Floor;
            tag.area = p.Area;
            tag.tier = p.Tier;
            tag.group = p.Group;
            tag.placementIndex = layout.PlacementId(index);
            tag.entryName = entryName;
            tag.dormant = p.Dormant;
            tag.wave = p.Wave;
            tag.elite = p.Elite;
            tag.link = p.Link;
            tag.order = p.Order;
            tag.SourcePrefab = prefab;
            Instance.Register(tag);
            // Interactive objects get a network id (mobs and pickups are network objects of their own).
            if (p.Kind != PlacementKind.Mob && p.Kind != PlacementKind.Boss && go.transform.IsChildOf(root.transform))
                DungeonNetIds.Assign(Instance, go, DungeonNetIds.ForPlacement(tag.placementIndex), p.Floor);
            foreach (IDungeonBuildSession session in sessions)
                Guard(() => session.OnBuilt(go, p, index));
        }

        private IEnumerator SpawnMobs(int f)
        {
            Transform parent = Child(floorRoots[f], "Mobs");
            float cs = layout.CellSize;
            for (int i = 0; i < layout.Placements.Count; i++)
            {
                Placement p = layout.Placements[i];
                if (p.Floor != f || (p.Kind != PlacementKind.Mob && p.Kind != PlacementKind.Boss) || p.Table != PlacementTable.Encounters || !ShouldBuild(p, i))
                    continue;
                EncounterInfo e = profile.Encounters[p.Entry];
                if (!e.HasPrefab && !profile.Population.placeholderMobs)
                    continue;
                SpawnMob(e, p, i, parent, cs);
                if (Tick())
                    yield return null;
            }
        }

        /// <summary>Creates one mob for a placement (also used by the respawn director).</summary>
        internal GameObject SpawnMob(EncounterInfo e, Placement p, int index, Transform parent, float cs)
        {
            // Mobs exist on the server (or offline) only; clients get the networked mob. Stand-ins have no network
            // identity, so in a session nobody but the server would see them: they are left out.
            if (Replica || !GameNet.NetSpawn.ShouldSpawnHere)
                return null;
            if (!(e.HasPrefab && e.Prefab != null) && GameNet.NetAuthority.IsNetworked)
                return null;
            Vector3 world = parent.parent.TransformPoint(new Vector3(p.Cell.x * cs, p.Height, p.Cell.y * cs));
            if (B.bakeNavMesh && NavMesh.SamplePosition(world, out NavMeshHit hit, 2.5f, NavMesh.AllAreas))
                world = hit.position;
            Quaternion rot = parent.rotation * Quaternion.Euler(0f, p.Yaw, 0f);
            GameObject go;
            if (e.HasPrefab && e.Prefab != null)
            {
                go = Object.Instantiate(e.Prefab, world, rot, parent);
                var agent = go.GetComponent<NavMeshAgent>();
                if (agent != null && agent.isActiveAndEnabled)
                    agent.Warp(world);
            }
            else
            {
                go = primitives.Create(e.Placeholder, e.Name, Color.white, 0f, index);
                go.transform.SetParent(parent, true);
                go.transform.SetPositionAndRotation(world, rot);
            }
            if (p.Elite && p.Scale > 0f)
                go.transform.localScale *= p.Scale;
            string label = p.Order == MobOrder.Champion ? "Champion " + e.Name : p.Order == MobOrder.Roam ? "Roaming " + e.Name : p.Elite ? "Elite " + e.Name : e.Name;
            Tag(go, p, index, label, null);
            switch (p.Order)
            {
                case MobOrder.Sleep:
                    if (go.GetComponent<DungeonSleeper>() == null)
                        go.AddComponent<DungeonSleeper>();
                    break;
                case MobOrder.Roam:
                    if (go.GetComponent<DungeonRoamer>() == null)
                        go.AddComponent<DungeonRoamer>();
                    break;
            }
            if (p.Dormant)
                go.SetActive(false);   // an ambush wave: revealed (and, on a server, network-spawned) by its room's event
            else
                DungeonNet.SpawnContent(Instance, go, p.Floor, true);   // on a server: once its floor is sent to the run's clients
            return go;
        }

        // ------------------------------------------------------------------ navmesh

        private void StartBake(int f)
        {
            Transform fr = floorRoots[f];
            var s = fr.gameObject.AddComponent<NavMeshSurface>();
            s.agentTypeID = B.navMeshAgentTypeId;
            s.collectObjects = CollectObjects.Children;
            s.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            s.layerMask = ~0;
            surfaces[f] = s;
            if (settings.Immediate)
            {
                s.BuildNavMesh();
                if (s.navMeshData != null)
                    createdNavMeshes.Add(s.navMeshData);
                return;
            }
            Physics.SyncTransforms();
            var data = new NavMeshData(s.agentTypeID)
            {
                name = fr.name + " NavMesh",
                position = fr.position,
                rotation = fr.rotation,
            };
            createdNavMeshes.Add(data);
            s.navMeshData = data;
            s.AddData();
            bakes[f] = s.UpdateNavMesh(data);
        }

        // ------------------------------------------------------------------ teardown

        /// <summary>Removes everything this builder created (pooled prefab instances go back to the pool).</summary>
        public void Teardown()
        {
            // The custom stages' parts first: their pooled objects leave the dungeon before it is destroyed.
            foreach (IDungeonBuildSession session in sessions)
                Guard(() => session.Teardown());
            sessions.Clear();
            // A cancelled build may still be cooking meshes that are destroyed below.
            colliderBakes.Cancel();
            // Network-spawned mobs and item pickups live outside the dungeon's hierarchy (server only).
            if (Instance != null)
                Instance.DespawnDetached();
            foreach (GameObject go in pooledInstances)
            {
                if (go == null)
                    continue;
                // A pooled object keeps no network identity: it may come back as something else.
                DungeonElement element = go.GetComponent<DungeonElement>();
                if (element != null)
                {
                    element.Id = -1;
                    element.Dungeon = null;
                    element.ResetStates();
                }
                pool.Release(go);
            }
            pooledInstances.Clear();
            if (root != null)
                DungeonMaterials.Destroy(root);
            root = null;
            foreach (Mesh m in createdMeshes)
                DungeonMaterials.Destroy(m);
            createdMeshes.Clear();
            foreach (NavMeshData d in createdNavMeshes)
                DungeonMaterials.Destroy(d);
            createdNavMeshes.Clear();
            primitives.Dispose();
            materials.Dispose();
        }
    }
}
