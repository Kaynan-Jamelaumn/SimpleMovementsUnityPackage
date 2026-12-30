using UnityEngine;
using UnityEngine.AI;
using System.Collections.Generic;
using Unity.AI.Navigation;
using Unity.Jobs;
using static DataStructure;

// EndlessTerrain, part 2 of 2: one terrain chunk - its meshes, water, objects, NavMesh and visibility, and
// freeing all of it when it is unloaded (see EndlessTerrain.cs).
public partial class EndlessTerrain : MonoBehaviour
{
    /// <summary>
    /// Represents a single terrain chunk in the endless terrain system.
    /// Manages its mesh, texture, collision, navigation mesh, objects and spawner systems.
    ///
    /// Its life: generated on a worker thread (heights, water, mesh data, biomes, splat pixels) -> applied on the
    /// main thread (material, mesh, water; the collider is cooked on a job thread) -> objects decided on a worker
    /// thread and created a few per frame -> NavMesh built in the background once it is near the viewer -> mob and
    /// portal spawners started. <see cref="Unload"/> cancels whatever is still pending and destroys everything it made.
    /// </summary>
    public class TerrainChunk
    {
        bool shouldUseHDRPShaders = false;
        bool enableDebugging = false;

        readonly EndlessTerrain owner;
        readonly Vector2 coord;
        GameObject meshObject;
        Vector2 position;
        // The area the chunk covers (its mesh spans position .. position + size), for distances and visibility.
        Vector2 boundsMin, boundsMax;

        MeshRenderer meshRenderer;
        MeshFilter meshFilter;
        MeshCollider meshCollider;

        NavMeshSurface navMeshSurface;
        private TerrainGenerator terrainGenerator;
        public float[,] heightmap;

        /// <summary>
        /// Debug-only: per-cell erosion delta captured alongside <see cref="heightmap"/> when
        /// <see cref="TerrainGenerator.VisualizeErosionDebug"/> is enabled. Positive = erosion removed
        /// material at that cell, negative = erosion deposited material. Null otherwise.
        /// </summary>
        public float[,] erosionDeltaMap;

        /// <summary>Per-cell water (surface, type, shoreline level). Null when <see cref="TerrainGenerator.EnableWater"/> is off. See <see cref="WaterGenerator"/>.</summary>
        public WaterMapData waterData;

        // Distance LOD (see TerrainGenerator.LodForDistance): this chunk's mesh at each level of detail
        // (0-6) once built, and which one is showing. The full-detail mesh is also the collider's.
        Mesh baseMesh;
        readonly Mesh[] lodMeshes = new Mesh[7];
        readonly bool[] lodRequested = new bool[7];
        int currentLod = -1;

        GameObject waterObject;
        MeshFilter waterMeshFilter;
        MeshRenderer waterMeshRenderer;
        BoxCollider waterCollider;
        Mesh waterMesh;

        // Built-in fallback water materials (one per water type), shared by every chunk - unlike the
        // terrain material (which bakes per-chunk texture data into a unique Material instance), these
        // have nothing chunk-specific in them, so one shared instance each is fine.
        private static readonly Material[] fallbackWaterMaterials = new Material[WaterMeshData.SubmeshCount];
        private static readonly bool[] fallbackWaterMaterialAttempted = new bool[WaterMeshData.SubmeshCount];
        // The missing "Ground" tag is reported once, not per chunk.
        private static bool missingGroundTagReported;

        Vector2 globalOffset;
        float maxViewDistance;
        float scaleFactor = 1f;

        // Lifecycle: pending work is cancelled through the token when the chunk is unloaded.
        readonly WorkToken token = new WorkToken();
        bool unloaded;
        DataStructure.TerrainData generatedData;
        bool hasGeneratedData;
        PlacementResult placements;
        GameObject[] objects;
        PlacementInstantiator.Batch objectBatch;
        FarObjectSwitcher.Chunk farObjects;
        Dictionary<GameObject, int> objectIndices;
        bool objectsReady;
        // What its objects are decided from, as long as it is too far away for them (see ObjectsWithin).
        DataStructure.TerrainData? waitingForObjects;
        // Painted trees: drawn together with those of the other chunks while this one is shown. Only their colliders are
        // objects of the chunk, and some wait for a viewer to come near (see UpdateTreeColliders).
        bool treesShown, treeCollidersWait;
        Material terrainMaterial;
        // Between the steps of applying the chunk's data (see OnTerrainDataReceived): the uploaded mesh that isn't
        // shown yet, and the time the steps have taken so far.
        Mesh pendingMesh;
        double applyMs;
        JobHandle colliderBake;
        bool colliderBaking;
        // Generation Stats timestamps (see GenerationStats): when the chunk was requested, its collider scheduled, its NavMesh started.
        long requestedAt, colliderScheduledAt, navMeshStartedAt;
        NavMeshData navMeshData;
        AsyncOperation navMeshBuild;
        bool navMeshBuilt;
        Mesh trunks;   // of the painted trees, while the NavMesh is built around them
        Mesh plainWater; // the water's surface without extra points for waves, while the NavMesh is built
        bool spawnersStarted;
        PortalSpawner portalSpawner;
        MobSpawner mobSpawner;
        ProceduralCaves.CaveEntranceSpawner caveSpawner;
        LoadedTerrain.Chunk loaded;

        public Vector2 Position { get { return position; } }
        /// <summary>The chunk's coordinate in the chunk grid.</summary>
        public Vector2 Coord { get { return coord; } }
        /// <summary>True once its objects exist (see <see cref="Objects"/>).</summary>
        public bool ObjectsReady { get { return objectsReady; } }
        /// <summary>The created objects by placement index (null until created, and where removed).</summary>
        public IReadOnlyList<GameObject> Objects { get { return objects; } }
        /// <summary>The chunk's GameObject (the parent of its water and objects).</summary>
        public GameObject GameObject { get { return meshObject; } }

        /// <param name="cachedData">The chunk's data from a previous visit (skips generating it again); null to generate it.</param>
        /// <param name="cachedPlacements">Its object placements from that visit.</param>
        public TerrainChunk(EndlessTerrain owner, Vector2 coord, int size, float scaleFactor, Transform parent, PortalSettings portalSettings, MobSettings mobSettings, int count,
            bool shouldUseHDRPShaders, bool enableDebugging, float maxViewDistance, DataStructure.TerrainData? cachedData = null, PlacementResult cachedPlacements = null)
        {
            this.owner = owner;
            this.coord = coord;
            this.shouldUseHDRPShaders = shouldUseHDRPShaders;
            this.enableDebugging = enableDebugging;
            this.maxViewDistance = maxViewDistance;
            this.scaleFactor = scaleFactor;

            position = coord * size;
            boundsMin = position;
            boundsMax = position + Vector2.one * (size * scaleFactor);
            Vector3 positionV3 = new Vector3(position.x, 0, position.y);

            // Fix: Use position directly for globalOffset, not position * scaleFactor
            globalOffset = position;

            if (enableDebugging)
                Debug.Log($"Creating TerrainChunk {count} at coord: {coord}, position: {position}, size: {size}, scaleFactor: {scaleFactor}, globalOffset: {globalOffset}");

            // (Named by its place: an object on it has the same path on the server and on every client, see SceneObjectPath.)
            meshObject = new GameObject($"Terrain Chunk {Mathf.RoundToInt(coord.x)},{Mathf.RoundToInt(coord.y)}")
            {
                hideFlags = parent != null ? parent.gameObject.hideFlags : HideFlags.None
            };
            // Used by TerrainMonitor and gameplay code to recognise the ground. An undefined tag throws, which would
            // abort the chunk: warn once instead (add "Ground" under Project Settings > Tags and Layers).
            try
            {
                meshObject.tag = "Ground";
            }
            catch (UnityException)
            {
                if (!missingGroundTagReported)
                {
                    missingGroundTagReported = true;
                    Debug.LogWarning("EndlessTerrain: the 'Ground' tag isn't defined - terrain chunks stay Untagged. Add it under Project Settings > Tags and Layers.");
                }
            }
            meshRenderer = meshObject.AddComponent<MeshRenderer>();
            meshFilter = meshObject.AddComponent<MeshFilter>();
            meshCollider = meshObject.AddComponent<MeshCollider>();

            if (!owner.OnlyToLookAt)
            {
                navMeshSurface = meshObject.AddComponent<NavMeshSurface>();
                navMeshSurface.collectObjects = CollectObjects.Children;

                // The chunk's portals and mobs (started by StartSpawners once the chunk is ready, stopped by Unload).
                portalSpawner = meshObject.AddComponent<PortalSpawner>();
                portalSpawner.SetSettings(portalSettings);
                mobSpawner = meshObject.AddComponent<MobSpawner>();
                mobSpawner.SetSettings(mobSettings);
                // Its cave entrances (scenery every machine builds the same way; going in is the server's decision).
                caveSpawner = meshObject.AddComponent<ProceduralCaves.CaveEntranceSpawner>();
                caveSpawner.SetSettings(owner.Caves);
            }

            meshObject.transform.position = positionV3;
            meshObject.transform.parent = parent;
            SetVisible(false);

            requestedAt = GenerationStats.Start();
            if (cachedData.HasValue)
            {
                // Back from the data cache: only the main-thread part is left (still within the per-frame budget).
                DataStructure.TerrainData data = cachedData.Value;
                mapGenerator.RunOnMainThread(() =>
                {
                    if (!unloaded)
                        OnTerrainDataReceived(data, cachedPlacements);
                });
            }
            else
            {
                mapGenerator.RequestChunkData(data => OnTerrainDataReceived(data, null), globalOffset, DistanceToViewer, token, owner.PackageShaderMeshes);
            }
        }

        /// <summary>
        /// The chunk's generated data arrived (main thread): material, mesh, collider, water - then its objects
        /// are decided (or taken from <paramref name="cachedPlacements"/>).
        /// <para>Done in three steps, each its own action for the generator's main thread budget (see
        /// <see cref="TerrainGenerator.RunNextOnMainThread"/>): the material and its textures here, then the mesh
        /// upload, then everything that shows the chunk. The steps run back to back, ahead of any other chunk's
        /// work, and nothing of the chunk changes on screen before the last one - so the result is what one call
        /// gave, but a heavy chunk can spread over frames instead of landing whole in one.</para>
        /// </summary>
        void OnTerrainDataReceived(DataStructure.TerrainData terrainData, PlacementResult cachedPlacements)
        {
            if (unloaded)
                return;
            if (enableDebugging)
                Debug.Log($"OnTerrainDataReceived for chunk at {globalOffset}");
            long stage = GenerationStats.Start();
            TerrainGenerator generator = terrainData.terrainGenerator;

            // A headless server draws nothing: no material and textures (the mesh, collider and NavMesh are kept).
            bool presentation = !GameNet.NetAuthority.IsHeadless;

            // Material: the biome textures every chunk shares, plus this chunk's splat maps and wetness map.
            if (presentation && terrainData.splatPixels != null)
            {
                terrainMaterial = TextureGenerator.CreateChunkMaterial(terrainData.splatPixels, generator.ChunkSize, generator, shouldUseHDRPShaders, terrainData.usedSplatMaps);
                if (terrainMaterial != null)
                    ApplyWetnessMap(terrainMaterial, terrainData.waterData, terrainData.wetnessTexels);
                GenerationStats.Record(GenerationStats.ApplyMaterial, stage);
            }

            applyMs = MillisecondsSince(stage);
            mapGenerator.RunNextOnMainThread(() => UploadTerrainMesh(terrainData, cachedPlacements, presentation));
        }

        /// <summary>Second step of <see cref="OnTerrainDataReceived"/>: the terrain mesh is uploaded (and kept aside, not shown yet).</summary>
        void UploadTerrainMesh(DataStructure.TerrainData terrainData, PlacementResult cachedPlacements, bool presentation)
        {
            if (unloaded)
                return;
            long stage = GenerationStats.Start();
            if (presentation)
            {
                AddChannelsIfNeeded(terrainData.meshData, terrainData.terrainGenerator.LevelOfDetail, terrainData.terrainGenerator, terrainData.heightMap,
                    terrainData.waterData, terrainMaterial != null ? terrainMaterial : meshRenderer.sharedMaterial);
            }
            pendingMesh = terrainData.meshData.UpdateMesh();
            GenerationStats.Record(GenerationStats.ApplyMesh, stage);

            applyMs += MillisecondsSince(stage);
            // The surface of a lake or ocean with waves has many points: a step of its own.
            if (presentation && terrainData.waterMeshData != null && terrainData.waterMeshData.IsFiner)
                mapGenerator.RunNextOnMainThread(() => UploadWaterMesh(terrainData, cachedPlacements));
            else
                mapGenerator.RunNextOnMainThread(() => ShowTerrain(terrainData, cachedPlacements, presentation));
        }

        /// <summary>Extra step of <see cref="OnTerrainDataReceived"/> for a detailed water surface: its mesh is uploaded.</summary>
        void UploadWaterMesh(DataStructure.TerrainData terrainData, PlacementResult cachedPlacements)
        {
            if (unloaded)
                return;
            long stage = GenerationStats.Start();
            waterMesh = terrainData.waterMeshData.BuildMesh();
            applyMs += MillisecondsSince(stage);
            mapGenerator.RunNextOnMainThread(() => ShowTerrain(terrainData, cachedPlacements, true));
        }

        /// <summary>
        /// Last step of <see cref="OnTerrainDataReceived"/>: the chunk gets its material and mesh, its collider is
        /// scheduled, its water is built, it is registered and its objects are requested.
        /// </summary>
        void ShowTerrain(DataStructure.TerrainData terrainData, PlacementResult cachedPlacements, bool presentation)
        {
            if (unloaded)
                return;
            long applyStart = GenerationStats.Start();
            long stage;
            Mesh mesh = pendingMesh;
            pendingMesh = null;

            terrainGenerator = terrainData.terrainGenerator;
            heightmap = terrainData.heightMap;
            erosionDeltaMap = terrainData.erosionDeltaMap;
            waterData = terrainData.waterData;
            if (terrainMaterial != null)
                meshRenderer.sharedMaterial = terrainMaterial;

            if (enableDebugging)
                Debug.Log($"Mesh stats - Vertices: {mesh.vertexCount}, Bounds: {mesh.bounds}");

            if (mesh != null && mesh.vertexCount > 0)
            {
                meshFilter.sharedMesh = mesh;
                baseMesh = mesh;
                currentLod = Mathf.Clamp(terrainGenerator.LevelOfDetail, 0, lodMeshes.Length - 1);
                lodMeshes[currentLod] = mesh;
                lodRequested[currentLod] = true;

                // Cooking the collider is the slowest part of applying a chunk, so it runs on a job thread, with the
                // same cooking options the collider is given; the collider gets the mesh once it is done (see
                // UpdateTerrainChunk), so it finds the pre-baked data and nothing is cooked on the main thread.
                if (!owner.OnlyToLookAt)
                {
                    colliderBake = MeshColliderBaker.Schedule(mesh);
                    colliderBaking = true;
                    colliderScheduledAt = GenerationStats.Start();
                }
            }
            else
            {
                Debug.LogError($"Invalid mesh generated for chunk at {globalOffset}");
            }

            stage = GenerationStats.Start();
            UpdateWaterMesh(terrainData, presentation);
            if (terrainData.waterMeshData != null)
                GenerationStats.Record(GenerationStats.ApplyWater, stage);
            if (IsVisible())
                UpdateLod(LodDistance());

            // Kept for the data cache (see EndlessTerrain) - without what is only needed once.
            generatedData = terrainData;
            generatedData.splatBlend = null;
            generatedData.wetnessTexels = null;
            hasGeneratedData = true;

            loaded = new LoadedTerrain.Chunk
            {
                Coord = new Vector2Int((int)coord.x, (int)coord.y),
                OriginX = Mathf.RoundToInt(globalOffset.x),
                OriginZ = Mathf.RoundToInt(globalOffset.y),
                Span = terrainGenerator.ChunkSize - 1,
                LodFactor = terrainGenerator.LevelOfDetail > 0 ? terrainGenerator.LevelOfDetail * 2 : 1,
                Heights = heightmap,
                Water = waterData,
                Drawn = terrainData.waterMeshData != null ? terrainData.waterMeshData.Drawn : null,
                Biomes = terrainData.biomeMap,
                Root = meshObject.transform,
            };
            loaded.IsRemoved = index => owner.IsRemoved(coord, index);
            LoadedTerrain.Register(loaded);

            if (cachedPlacements != null)
                OnPlacementsReady(cachedPlacements);
            else if (DistanceToViewer() > owner.ObjectsWithin)
                waitingForObjects = terrainData;
            else
                mapGenerator.RequestObjectPlacement(OnPlacementsReady, terrainData, DistanceToViewer, token);
            // The placement job has what it needs; the environment it reads is dropped with it.
            generatedData.placementFields = null;

            // The three steps' own time, not the frames that may lie between them.
            GenerationStats.Add(GenerationStats.ApplyTotal, applyMs + MillisecondsSince(applyStart));
            GenerationStats.Record(GenerationStats.ChunkVisible, requestedAt);
            GenerationStats.Count(GenerationStats.ChunksApplied);
            GenerationStats.MarkChunkVisible();
        }

        /// <summary>The chunk is too far away for objects as yet (see <see cref="EndlessTerrain.ObjectsWithin"/>).</summary>
        internal bool WaitsForObjects { get { return waitingForObjects.HasValue; } }

        /// <summary>Its ground is there, and its objects as far as it gets any.</summary>
        internal bool IsComplete { get { return baseMesh != null && (objectsReady || WaitsForObjects); } }

        /// <summary>Its objects that exist (painted trees have none where only their picture is needed).</summary>
        internal int ObjectCount { get { return objectIndices != null ? objectIndices.Count : 0; } }

        /// <summary>The chunk's objects were decided: create them a few per frame, nearest chunks first.</summary>
        void OnPlacementsReady(PlacementResult result)
        {
            if (unloaded)
                return;
            placements = result;
            if (loaded != null)
            {
                loaded.Placements = result;
                loaded.Plan = result.Plan;
            }
            ShowTrees();
            objectBatch = mapGenerator.ObjectInstantiator.Enqueue(meshObject.transform, result.Plan, result, DistanceToViewer, token,
                index => owner.IsRemoved(coord, index) || TreeColliderCanWait(index), OnObjectsCreated);
        }

        void OnObjectsCreated(PlacementInstantiator.Batch batch)
        {
            if (unloaded)
                return;
            objects = batch.Created;
            objectIndices = new Dictionary<GameObject, int>(objects.Length);
            for (int i = 0; i < objects.Length; i++)
            {
                if (objects[i] != null)
                    objectIndices[objects[i]] = i;
            }
            if (loaded != null)
                loaded.Objects = objects;
            objectsReady = true;
            GenerationStats.Record(GenerationStats.ChunkObjects, requestedAt);
            GenerationStats.MarkObjectsCreated();
            // Only chunks near the viewer keep their full objects (see Far Objects).
            if (!owner.OnlyToLookAt)
                farObjects = mapGenerator.FarObjects.Track(meshObject.transform, objects, DistanceToViewer);
            if (enableDebugging)
                Debug.Log($"Chunk at {globalOffset}: {objectIndices.Count} objects created");
        }

        /// <summary>The chunk's painted trees are drawn as long as the chunk is shown.</summary>
        void ShowTrees()
        {
            ChunkTrees trees = placements != null ? placements.Trees : null;
            bool show = trees != null && !unloaded && IsVisible();
            if (show == treesShown)
                return;
            treesShown = show;
            owner.ShowTrees(new Vector2Int((int)coord.x, (int)coord.y), trees, show);
        }

        bool IsPaintedTree(int index)
        {
            return placements.Plan.Types[placements.Objects[index].Type].TreeNumber >= 0;
        }

        /// <summary>
        /// Must painted trees have their colliders at this distance from the viewer? Not where other objects' colliders are
        /// switched off, too (see Full Object Distance), unless a NavMesh is built from them.
        /// </summary>
        bool TreeCollidersNeeded(float distance)
        {
            return !owner.OnlyToLookAt && (mapGenerator.FarObjects.KeepsColliders(distance)
                || (owner.bakeNavMesh && navMeshSurface != null && navMeshSurface.useGeometry == NavMeshCollectGeometry.PhysicsColliders));
        }

        /// <summary>A painted tree nobody can reach yet: a far forest is drawn, and costs no objects at all.</summary>
        bool TreeColliderCanWait(int index)
        {
            if (!IsPaintedTree(index) || TreeCollidersNeeded(DistanceToViewer()))
                return false;
            treeCollidersWait = true;
            return true;
        }

        /// <summary>Makes the colliders of painted trees that waited, once a viewer is near enough.</summary>
        void UpdateTreeColliders(float distance)
        {
            if (!treeCollidersWait || !objectsReady || !TreeCollidersNeeded(distance))
                return;
            treeCollidersWait = false;
            GameObject[] into = objects;
            mapGenerator.ObjectInstantiator.Enqueue(meshObject.transform, placements.Plan, placements, DistanceToViewer, token,
                index => !IsPaintedTree(index) || into[index] != null || owner.IsRemoved(coord, index) || TreeColliderCanWait(index),
                OnTreeCollidersCreated, into);
        }

        void OnTreeCollidersCreated(PlacementInstantiator.Batch batch)
        {
            if (unloaded)
                return;
            for (int i = 0; i < batch.Created.Length; i++)
            {
                if (batch.Created[i] != null && IsPaintedTree(i))
                    objectIndices[batch.Created[i]] = i;
            }
        }

        /// <summary>The generated data of a fully generated chunk (for the data cache).</summary>
        public bool TryGetGeneratedData(out DataStructure.TerrainData data, out PlacementResult placementResult)
        {
            data = generatedData;
            placementResult = placements;
            return hasGeneratedData && placements != null;
        }

        /// <summary>The placement index of one of this chunk's objects.</summary>
        public bool TryGetObjectIndex(GameObject placedObject, out int index)
        {
            index = -1;
            return objectIndices != null && objectIndices.TryGetValue(placedObject, out index);
        }

        /// <summary>
        /// Takes one of this chunk's objects out of it by placement index - also while its objects are still being created -
        /// and returns it for the caller to destroy (null when it does not exist or was already taken).
        /// </summary>
        public GameObject TakeObject(int index)
        {
            TakeTreeAway(index);
            GameObject[] created = objects ?? objectBatch?.Created;
            if (created == null || index < 0 || index >= created.Length)
                return null;
            GameObject instance = created[index];
            created[index] = null;
            if (instance != null && objectIndices != null)
                objectIndices.Remove(instance);
            return instance;
        }

        /// <summary>Forgets an object that is being destroyed (see <see cref="EndlessTerrain.RemovePlacedObject"/>).</summary>
        public void ForgetObject(int index)
        {
            TakeTreeAway(index);
            if (objects == null || index < 0 || index >= objects.Length)
                return;
            if (objects[index] != null)
                objectIndices.Remove(objects[index]);
            objects[index] = null;
        }

        /// <summary>If the object is a painted tree: it is not drawn any more (it may well have no colliders).</summary>
        void TakeTreeAway(int index)
        {
            if (placements != null && placements.Trees != null)
                owner.PaintedTrees?.TakeAway(placements.Trees, index);
        }

        /// <summary>
        /// Distance from the nearest viewer to the nearest point of the chunk (thread-safe: plain arithmetic, used as the
        /// chunk's work priority). With several viewers (see <see cref="EndlessTerrain.SetViewers"/>) a chunk near any
        /// of them is shown, kept and given its NavMesh.
        /// </summary>
        public float DistanceToViewer()
        {
            return owner.DistanceToNearestViewer(boundsMin, boundsMax);
        }

        /// <summary>Distance from a world (x, z) point to the nearest point of the chunk.</summary>
        public float DistanceTo(Vector2 point)
        {
            return GameNet.WorldChunkMath.DistanceToRect(point, boundsMin, boundsMax);
        }

        /// <summary>
        /// Distance from the primary viewer (the one this machine looks through) to the nearest point of the chunk's mesh,
        /// which decides its level of detail - chunks streamed only for other viewers (a server's other players) keep
        /// coarse meshes; their collider and NavMesh always use the full-detail mesh.
        /// </summary>
        float LodDistance()
        {
            return owner.DistanceToPrimaryViewer(boundsMin, boundsMax);
        }

        /// <summary>
        /// Shows the mesh for the level of detail this distance calls for, requesting it (built in the
        /// background) the first time it is needed; the current mesh stays until the new one is ready.
        /// </summary>
        void UpdateLod(float distance)
        {
            // A headless server keeps the full-detail mesh (the collider's and NavMesh's) and builds no coarser ones.
            if (baseMesh == null || terrainGenerator == null || GameNet.NetAuthority.IsHeadless)
                return;

            int lod = Mathf.Clamp(terrainGenerator.LodForDistance(distance), 0, lodMeshes.Length - 1);
            if (lod == currentLod)
                return;

            if (lodMeshes[lod] != null)
            {
                meshFilter.sharedMesh = lodMeshes[lod];
                currentLod = lod;
            }
            else if (!lodRequested[lod])
            {
                lodRequested[lod] = true;
                terrainGenerator.RequestLodMesh(meshData => OnLodMeshReceived(lod, meshData), heightmap, waterData, lod, globalOffset, LodDistance, token, owner.PackageShaderMeshes);
            }
        }

        void OnLodMeshReceived(int lod, MeshData meshData)
        {
            if (unloaded)
                return;
            if (!GameNet.NetAuthority.IsHeadless)
                AddChannelsIfNeeded(meshData, lod, terrainGenerator, heightmap, waterData, meshRenderer.sharedMaterial);
            Mesh mesh = meshData.UpdateMesh();
            mesh.name = "Terrain Mesh LOD " + lod;
            lodMeshes[lod] = mesh;
            if (IsVisible())
                UpdateLod(LodDistance());
        }

        /// <summary>
        /// A mesh generated for the package terrain shader has no texture UV and no vertex colors (that shader reads
        /// neither). If this chunk is drawn by anything else after all - the shader setting changed since the mesh was
        /// requested or cached, or the chunk has no material of its own - the mesh gets both now, with the values
        /// it would have been generated with.
        /// </summary>
        /// <param name="material">The material the mesh is (or is about to be) drawn with.</param>
        void AddChannelsIfNeeded(MeshData meshData, int lod, TerrainGenerator generator, float[,] heightMap, WaterMapData water, Material material)
        {
            if (meshData == null || meshData.uvs != null || generator == null || heightMap == null || TextureGenerator.IsPackageShader(material))
                return;
            MeshGenerator.AddOptionalChannels(meshData, generator, heightMap, lod,
                generator.EnableTextureVariations ? globalOffset : Vector2.zero, water != null ? water.Wetness : null);
        }

        /// <summary>Milliseconds since a <see cref="GenerationStats.Start"/> time (0 while timing is off).</summary>
        static double MillisecondsSince(long start)
        {
            return start == 0L ? 0.0 : (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        /// <summary>
        /// Gives the terrain material a "_WetnessMap" texture (one texel per height map cell, laid out like the
        /// splat maps - sample it with the same UV) from the chunk's ground wetness near water, for a terrain shader
        /// that darkens and adds gloss to wet ground (the package shader does). A mesh built for any other shader
        /// also has the same value in its vertex color (red). Only created when the material's shader has _WetnessMap.
        /// </summary>
        /// <param name="material">The chunk's terrain material.</param>
        /// <param name="texels">The texture's bytes when a worker thread already worked them out (<see cref="WaterMapData.WetnessTexels"/>), else null.</param>
        void ApplyWetnessMap(Material material, WaterMapData water, byte[] texels = null)
        {
            if (material == null || water == null || !material.HasProperty("_WetnessMap"))
                return;

            int size = water.Size;
            if (texels != null && texels.Length != size * size)
                texels = null;

            // No wet ground in this chunk: the package shader reads a material without a wetness map as dry everywhere
            // (the property defaults to black and only its red is read) - what an all-zero texture shows, without
            // making one. Other shaders may read the map differently, so they still get it.
            if (texels == null && water.HasSummary && !water.HasWetness
                && material.shader != null && material.shader.name == TextureGenerator.PackageShaderName)
            {
                // A copy of a custom material may carry that material's own texture here: the chunk's map always
                // replaced it, so it is cleared - and never mistaken for this chunk's texture when the material is freed.
                material.SetTexture("_WetnessMap", null);
                return;
            }

            bool r8 = SystemInfo.SupportsTextureFormat(TextureFormat.R8);
            var texture = new Texture2D(size, size, r8 ? TextureFormat.R8 : TextureFormat.RGBA32, false, true)
            {
                name = "Wetness",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            if (texels == null)
            {
                texels = new byte[size * size];
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                        texels[y * size + x] = WaterMapData.WetnessTexel(water.Wetness[x, y]);
            }
            if (r8)
            {
                texture.SetPixelData(texels, 0);
            }
            else
            {
                var pixels = new Color32[size * size];
                for (int i = 0; i < pixels.Length; i++)
                {
                    byte value = texels[i];
                    pixels[i] = new Color32(value, value, value, 255);
                }
                texture.SetPixels32(pixels);
            }
            texture.Apply(false, true);
            // Freed with the material (see TextureGenerator.ReleaseChunkMaterial).
            material.SetTexture("_WetnessMap", texture);
        }

        /// <summary>
        /// Builds (or updates) this chunk's water GameObject from the water map computed alongside its
        /// heightmap - see <see cref="HeightGenerator"/>/<see cref="WaterGenerator"/>. One mesh, one
        /// submesh (and material) per water type. A no-op if water is disabled or this chunk is dry.
        /// Without <paramref name="presentation"/> (a headless server) only the swim trigger is made - no mesh, no renderer.
        /// </summary>
        void UpdateWaterMesh(DataStructure.TerrainData terrainData, bool presentation = true)
        {
            if (!terrainGenerator.EnableWater || terrainData.waterData == null)
                return;

            // Normally built on the worker thread with the rest of the chunk.
            WaterMeshData waterMeshData = terrainData.waterMeshData ?? (terrainData.waterMeshData =
                MeshGenerator.GenerateWaterMesh(terrainGenerator, terrainData.heightMap, terrainData.waterData, terrainGenerator.LevelOfDetail, globalOffset, terrainGenerator.GetWaterLooks()));
            if (waterMeshData == null)
                return;

            if (presentation && waterMesh == null)
                waterMesh = waterMeshData.BuildMesh();

            if (waterObject == null)
            {
                waterObject = new GameObject("Water") { hideFlags = meshObject.hideFlags };
                waterObject.transform.parent = meshObject.transform;
                waterObject.transform.localPosition = Vector3.zero;
                waterObject.transform.localRotation = Quaternion.identity;

                if (presentation)
                {
                    waterMeshFilter = waterObject.AddComponent<MeshFilter>();
                    waterMeshRenderer = waterObject.AddComponent<MeshRenderer>();
                    waterMeshRenderer.sharedMaterials = GetWaterMaterials(terrainGenerator, waterMeshData);
                }

                if (terrainGenerator.EnableSwimDetection)
                {
                    waterCollider = waterObject.AddComponent<BoxCollider>();
                    waterCollider.isTrigger = true;
                    waterObject.AddComponent<WaterVolume>();
                }

                // Best-effort: the consuming project may not have defined a "Water" tag, and an
                // undefined tag throws rather than silently no-opping - water still works fine
                // untagged, so this is guarded rather than allowed to abort chunk setup entirely.
                try
                {
                    waterObject.tag = "Water";
                }
                catch (UnityException)
                {
                    if (enableDebugging)
                        Debug.LogWarning("TerrainChunk: no 'Water' tag defined in this project - water objects will stay 'Untagged'. Add a 'Water' tag under Project Settings > Tags and Layers if you want to filter/query by it.");
                }
            }

            if (waterMeshFilter != null)
                waterMeshFilter.sharedMesh = waterMesh;

            if (waterCollider != null)
            {
                UpdateWaterColliderBounds(waterCollider, terrainData.heightMap, terrainData.waterData);
            }
        }

        /// <summary>
        /// Sizes this chunk's water trigger volume as a single axis-aligned box spanning the chunk's
        /// full XZ footprint and just tall enough (from the lowest water bed to the highest water
        /// surface actually present) to contain every wet cell. This is a coarse approximation of the
        /// water body's true shape, not an exact fit - see <see cref="WaterVolume"/>'s remarks for why
        /// that's an acceptable tradeoff here (a universally trigger-compatible primitive collider
        /// rather than a non-convex mesh collider, whose trigger support varies by Unity version).
        /// </summary>
        void UpdateWaterColliderBounds(BoxCollider collider, float[,] heightMap, WaterMapData water)
        {
            int width = water.Size;
            int depth = water.Size;

            float minY = float.MaxValue;
            float maxY = float.MinValue;
            bool anyWater = false;

            if (water.HasSummary)
            {
                // Worked out with the map on its worker thread: the same lowest bed and highest surface as the scan below.
                anyWater = water.WetCells > 0;
                minY = water.LowestBed;
                maxY = water.HighestSurface;
            }
            else
            {
                for (int y = 0; y < depth; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        if (!water.IsWet(x, y))
                            continue;

                        anyWater = true;
                        float surface = water.Surface[x, y];
                        if (surface > maxY) maxY = surface;

                        // A wet cell's terrain is always below its water surface - it's that cell's floor.
                        float bed = heightMap[x, y];
                        if (bed < minY) minY = bed;
                    }
                }
            }

            if (!anyWater)
            {
                collider.enabled = false;
                return;
            }

            collider.enabled = true;

            float chunkWorldSize = (width - 1) * scaleFactor;
            float centerY = (minY + maxY) * 0.5f;

            collider.center = new Vector3(chunkWorldSize * 0.5f, centerY, chunkWorldSize * 0.5f);
            collider.size = new Vector3(chunkWorldSize, Mathf.Max(0.1f, maxY - minY), chunkWorldSize);
        }

        /// <summary>
        /// One material per water mesh submesh (ocean, lake, pond, river - see <see cref="WaterMeshData.SubmeshIndex"/>, or the looks
        /// the mesh was made for): whatever the TerrainGenerator, or the biome of a lake, assigns for it, otherwise a simple built-in
        /// transparent fallback tinted per type (created once and shared by every chunk).
        /// </summary>
        static Material[] GetWaterMaterials(TerrainGenerator terrainGenerator, WaterMeshData mesh)
        {
            if (mesh.LookNumbers != null)
            {
                var own = new Material[mesh.LookNumbers.Length];
                for (int i = 0; i < own.Length; i++)
                {
                    WaterLooks.Look look = mesh.Looks.All[mesh.LookNumbers[i]];
                    own[i] = look.Material != null ? look.Material : GetFallbackWaterMaterial(WaterMeshData.SubmeshIndex(look.Type));
                }
                return own;
            }

            Material[] materials = new Material[WaterMeshData.SubmeshCount];
            for (int i = 0; i < materials.Length; i++)
            {
                WaterBodyType type = WaterMeshData.SubmeshType(i);
                Material assigned = terrainGenerator.GetWaterMaterial(type);
                materials[i] = assigned != null ? assigned : GetFallbackWaterMaterial(i);
            }
            return materials;
        }

        static Material GetFallbackWaterMaterial(int submesh)
        {
            if (fallbackWaterMaterials[submesh] == null && !fallbackWaterMaterialAttempted[submesh])
            {
                fallbackWaterMaterialAttempted[submesh] = true;
                fallbackWaterMaterials[submesh] = CreatePackageWaterMaterial(submesh) ?? CreateFallbackWaterMaterial(FallbackWaterColor(submesh));
            }

            return fallbackWaterMaterials[submesh];
        }

        // Fully qualified: this file also has a stray `using System.Drawing;`, whose Color type would
        // otherwise make the bare `Color` identifier ambiguous with UnityEngine.Color (see the same fix in
        // DrawErosionGizmos below).
        static UnityEngine.Color FallbackWaterColor(int submesh)
        {
            switch (WaterMeshData.SubmeshType(submesh))
            {
                case WaterBodyType.Ocean: return new UnityEngine.Color(0.06f, 0.24f, 0.42f, 0.78f); // deep blue, most opaque
                case WaterBodyType.Lake: return new UnityEngine.Color(0.10f, 0.34f, 0.42f, 0.62f);  // clear blue-teal
                case WaterBodyType.Pond: return new UnityEngine.Color(0.20f, 0.34f, 0.24f, 0.66f);  // murky green
                case WaterBodyType.Waterfall: return new UnityEngine.Color(0.78f, 0.86f, 0.90f, 0.72f); // white water
                default: return new UnityEngine.Color(0.22f, 0.44f, 0.50f, 0.55f);                  // river: lighter, shallower
            }
        }

        /// <summary>
        /// The package's own water shader ("SimpleMovements/Water", in Water/Resources): shallow-to-deep colour,
        /// waves, ripples that follow the river flow and foam on shores, rapids and waterfalls, all read from the
        /// water mesh. It supports URP and the Built-in pipeline; null under HDRP (or if the shader is missing),
        /// so the plain fallback below is used instead.
        /// </summary>
        static Material CreatePackageWaterMaterial(int submesh)
        {
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            if (pipeline != null && !pipeline.GetType().Name.Contains("Universal"))
                return null;

            Shader shader = Shader.Find("SimpleMovements/Water");
            if (shader == null || !shader.isSupported)
                return null;

            UnityEngine.Color deep = FallbackWaterColor(submesh);
            UnityEngine.Color shallow = UnityEngine.Color.Lerp(deep, new UnityEngine.Color(0.45f, 0.75f, 0.72f, 0.4f), 0.55f);
            Material material = new Material(shader) { name = "Water (" + WaterMeshData.SubmeshType(submesh) + ")" };
            material.SetColor("_DeepColor", deep);
            material.SetColor("_ShallowColor", shallow);
            switch (WaterMeshData.SubmeshType(submesh))
            {
                case WaterBodyType.Ocean:
                    material.SetFloat("_DepthRange", 0.8f);
                    break;
                case WaterBodyType.River:
                    material.SetFloat("_DepthRange", 0.3f);
                    break;
                case WaterBodyType.Waterfall:
                    material.SetFloat("_ForceFoam", 1f);
                    material.SetFloat("_FlowSpeed", 1.4f);
                    break;
            }
            return material;
        }

        /// <summary>
        /// Tries a small list of shaders, in order, that are likely to exist depending on the host
        /// project's render pipeline (URP, Built-in/Standard, or an ancient/stripped project that only
        /// has the truly universal legacy/unlit ones), so this works out of the box without knowing
        /// which pipeline the consuming project uses. Used when the package's own water shader (see
        /// <see cref="CreatePackageWaterMaterial"/>) can't be: under HDRP, or if it was removed. Assign
        /// materials on the TerrainGenerator for full control over the look (reflections, refraction, etc).
        /// </summary>
        static Material CreateFallbackWaterMaterial(UnityEngine.Color waterColor)
        {
            string[] candidateShaders =
            {
                "Universal Render Pipeline/Lit",
                "Standard",
                "Legacy Shaders/Transparent/Diffuse",
                "Unlit/Transparent",
                "Sprites/Default",
            };

            foreach (string shaderName in candidateShaders)
            {
                Shader shader = Shader.Find(shaderName);
                if (shader == null)
                    continue;

                Material material = new Material(shader) { color = waterColor };

                // Property names vary per shader/pipeline, so each is set only if actually present
                // rather than assumed - these are best-effort transparency hints, not required for the
                // material to work at all.
                if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", waterColor);
                if (material.HasProperty("_Surface")) material.SetFloat("_Surface", 1f); // URP: 1 = Transparent
                if (material.HasProperty("_Mode")) material.SetFloat("_Mode", 3f); // Standard shader: 3 = Transparent
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

                return material;
            }

            Debug.LogWarning("TerrainChunk: none of the fallback shaders (URP/Standard/legacy/unlit/sprite) were found - water will render with Unity's default material. Assign water materials on the TerrainGenerator to fix this.");
            return null;
        }

        /// <summary>
        /// Builds the chunk's NavMesh in the background once its objects exist and it is near the viewer (see
        /// EndlessTerrain's NavMesh settings), then starts its mob and portal spawners.
        /// </summary>
        void UpdateNavMesh()
        {
            if (!objectsReady || spawnersStarted)
                return;
            if (!owner.bakeNavMesh || navMeshSurface == null)
            {
                StartSpawners();
                return;
            }

            if (navMeshBuild != null)
            {
                if (!navMeshBuild.isDone)
                    return;
                GenerationStats.Record(GenerationStats.NavMesh, navMeshStartedAt);
                navMeshBuild = null;
                navMeshBuilt = true;
                DestroyAsset(trunks);
                trunks = null;
                DestroyAsset(plainWater);
                plainWater = null;
                if (loaded != null)
                    loaded.HasNavMesh = true;
                StartSpawners();
                return;
            }

            float limit = owner.navMeshDistance > 0f ? owner.navMeshDistance : maxViewDistance;
            if (navMeshBuilt || !IsVisible() || DistanceToViewer() > limit)
                return;

            if (navMeshSurface.navMeshData == null)
            {
                navMeshData = new NavMeshData(navMeshSurface.agentTypeID)
                {
                    name = meshObject.name + " NavMesh",
                    position = meshObject.transform.position,
                    rotation = meshObject.transform.rotation,
                };
                navMeshSurface.navMeshData = navMeshData;
                navMeshSurface.AddData();
            }

            // Always from the full-detail mesh, whatever level distance LOD is showing (the sources are gathered
            // right here; the build itself runs in the background).
            Mesh shown = meshFilter.sharedMesh;
            if (baseMesh != null)
                meshFilter.sharedMesh = baseMesh;
            // A NavMesh built from colliders must see the objects' colliders, even while the chunk is far.
            bool fromColliders = farObjects != null && navMeshSurface.useGeometry == NavMeshCollectGeometry.PhysicsColliders;
            if (fromColliders)
                mapGenerator.FarObjects.SetSwitchedCollidersEnabled(farObjects, true);
            navMeshStartedAt = GenerationStats.Start();
            // One that is built from what is drawn doesn't see painted trees, which have no renderers: for this moment
            // there is one with the shapes of their colliders.
            GameObject standIn = navMeshSurface.useGeometry == NavMeshCollectGeometry.RenderMeshes ? ShowTrunks() : null;
            // A detailed water surface is the same one with many more triangles, which would only make the build slow.
            bool simplerWater = waterMeshFilter != null && generatedData.waterMeshData != null && generatedData.waterMeshData.IsFiner
                && navMeshSurface.useGeometry == NavMeshCollectGeometry.RenderMeshes;
            if (simplerWater)
            {
                WaterMeshData plain = MeshGenerator.GenerateWaterMesh(terrainGenerator, heightmap, waterData, terrainGenerator.LevelOfDetail, globalOffset);
                waterMeshFilter.sharedMesh = plainWater = plain.BuildMesh();
            }
            navMeshBuild = navMeshSurface.UpdateNavMesh(navMeshSurface.navMeshData);
            if (simplerWater)
                waterMeshFilter.sharedMesh = waterMesh;
            if (standIn != null)
            {
                standIn.SetActive(false);
                Discard(standIn);
            }
            if (fromColliders)
                mapGenerator.FarObjects.SetSwitchedCollidersEnabled(farObjects, false);
            meshFilter.sharedMesh = shown;
        }

        GameObject ShowTrunks()
        {
            Vector3 origin = meshObject.transform.position;
            trunks = TreeTrunks.Make(placements, index => owner.IsRemoved(coord, index), origin);
            if (trunks == null)
                return null;
            var holder = new GameObject("Tree Trunks") { layer = meshObject.layer };
            holder.transform.position = origin;
            holder.transform.SetParent(meshObject.transform, true);
            holder.AddComponent<MeshFilter>().sharedMesh = trunks;
            holder.AddComponent<MeshRenderer>();
            return holder;
        }

        void StartSpawners()
        {
            spawnersStarted = true;
            if (enableDebugging)
                Debug.Log($"Starting spawners for chunk at {globalOffset}");

            // The chunk's data, objects and NavMesh exist: its spawners can judge the ground (see LoadedTerrain).
            var chunkCoord = new Vector2Int((int)coord.x, (int)coord.y);
            float span = terrainGenerator.ChunkSize - 1;
            if (portalSpawner != null)
                portalSpawner.Begin(owner, terrainGenerator, chunkCoord, globalOffset, span);
            if (mobSpawner != null)
                mobSpawner.Begin(owner, terrainGenerator, chunkCoord, globalOffset, span);
            if (caveSpawner != null)
                caveSpawner.Begin(owner, terrainGenerator, chunkCoord, globalOffset, span);
        }

        /// <summary>
        /// Updates the visibility of this chunk based on its distance to the viewer, and moves along its pending
        /// work (level of detail, collider, NavMesh).
        /// </summary>
        public void UpdateTerrainChunk()
        {
            if (unloaded)
                return;

            float distance = DistanceToViewer();
            bool visible = distance <= (owner.OnlyToLookAt ? owner.maxViewDst : maxViewDistance);
            SetVisible(visible);
            if (visible)
                UpdateLod(LodDistance());
            // Hidden chunks' objects are inactive anyway: they are switched when the chunk shows again.
            if (visible && farObjects != null && mapGenerator != null)
                mapGenerator.FarObjects.Refresh(farObjects, distance);
            if (visible)
                UpdateTreeColliders(distance);
            if (waitingForObjects.HasValue && distance <= owner.ObjectsWithin)
            {
                DataStructure.TerrainData data = waitingForObjects.Value;
                waitingForObjects = null;
                mapGenerator.RequestObjectPlacement(OnPlacementsReady, data, DistanceToViewer, token);
            }

            if (colliderBaking && colliderBake.IsCompleted)
            {
                colliderBake.Complete();
                colliderBaking = false;
                if (baseMesh != null)
                {
                    MeshColliderBaker.Assign(meshCollider, baseMesh);   // already cooked: no cooking on the main thread
                    if (loaded != null)
                        loaded.ColliderReady = true;
                }
                GenerationStats.Record(GenerationStats.ColliderReady, colliderScheduledAt);
            }

            if (!owner.OnlyToLookAt)
                UpdateNavMesh();
        }

        public void SetVisible(bool visible)
        {
            if (meshObject != null && meshObject.activeSelf != visible)
            {
                meshObject.SetActive(visible);
                ShowTrees();
            }
        }

        public bool IsVisible()
        {
            return meshObject != null && meshObject.activeSelf;
        }

        /// <summary>
        /// Destroys the chunk and frees everything it made: its GameObject with its objects, water and spawners,
        /// every mesh (all levels of detail and the water), its material with its splat and wetness maps, and
        /// its NavMesh. Pending background work for it is cancelled and its results are dropped.
        /// </summary>
        public void Unload()
        {
            if (unloaded)
                return;
            unloaded = true;
            token.Cancel();
            ShowTrees();
            // Spawners first: they remove their portals and mobs without counting them as killed or used.
            if (portalSpawner != null)
                portalSpawner.End();
            if (mobSpawner != null)
                mobSpawner.End();
            if (caveSpawner != null)
                caveSpawner.End();
            LoadedTerrain.Unregister(new Vector2Int((int)coord.x, (int)coord.y));

            if (colliderBaking)
            {
                colliderBake.Complete();
                colliderBaking = false;
            }

            if (navMeshSurface != null)
            {
                if (navMeshBuild != null && !navMeshBuild.isDone && navMeshSurface.navMeshData != null)
                    NavMeshBuilder.Cancel(navMeshSurface.navMeshData);
                navMeshSurface.RemoveData();
                navMeshSurface.navMeshData = null;
            }
            DestroyAsset(navMeshData);
            navMeshData = null;
            navMeshBuild = null;
            DestroyAsset(trunks);
            trunks = null;
            DestroyAsset(plainWater);
            plainWater = null;

            if (meshCollider != null)
                meshCollider.sharedMesh = null;
            for (int i = 0; i < lodMeshes.Length; i++)
            {
                if (lodMeshes[i] != null && lodMeshes[i] != baseMesh)
                    DestroyAsset(lodMeshes[i]);
                lodMeshes[i] = null;
            }
            DestroyAsset(baseMesh);
            baseMesh = null;
            // Uploaded but never shown: the chunk was unloaded between two steps of applying its data.
            DestroyAsset(pendingMesh);
            pendingMesh = null;
            DestroyAsset(waterMesh);
            waterMesh = null;

            TextureGenerator.ReleaseChunkMaterial(terrainMaterial);
            terrainMaterial = null;

            ReleaseObjects();
            if (meshObject != null)
                Discard(meshObject);
            meshObject = null;

            waitingForObjects = null;
            objects = null;
            objectIndices = null;
            heightmap = null;
            erosionDeltaMap = null;
            waterData = null;
            generatedData = default;
            placements = null;
            loaded = null;
        }

        /// <summary>Hands the chunk's objects (also those of a batch still being created) back for reuse (see Object Pooling).</summary>
        void ReleaseObjects()
        {
            // Far objects get back what was switched off, after they are pooled (inactive) and with the chunk switched
            // off first, so restoring doesn't wake any script up (the chunk is destroyed right after anyway).
            FarObjectSwitcher.Chunk far = farObjects;
            farObjects = null;
            bool restore = far != null && far.HasChanges;
            if (restore && meshObject != null)
                meshObject.SetActive(false);

            GameObject[] created = objects ?? objectBatch?.Created;
            objectBatch = null;
            if (created != null && placements != null && placements.Plan != null && mapGenerator != null)
            {
                PlacementInstantiator instantiator = mapGenerator.ObjectInstantiator;
                Transform chunk = meshObject != null ? meshObject.transform : null;
                for (int i = 0; i < created.Length && i < placements.Objects.Count; i++)
                {
                    GameObject instance = created[i];
                    // Objects the game moved out of the chunk (picked up, re-parented) are no longer the chunk's to reuse.
                    if (instance == null || instance.transform.parent != chunk)
                        continue;
                    int type = placements.Objects[i].Type;
                    instantiator.Release(type < placements.Plan.Types.Length ? placements.Plan.Types[type] : null, instance);
                    created[i] = null;
                }
            }

            if (far != null && mapGenerator != null)
                mapGenerator.FarObjects.Remove(far, restore);
        }

        static void DestroyAsset(Object asset)
        {
            if (asset != null)
                Discard(asset);
        }

        /// <summary>
        /// Draws one Scene-view gizmo cube per sampled cell where erosion changed this chunk's height
        /// by more than <see cref="TerrainGenerator.ErosionDebugMinDelta"/>: red/orange where erosion
        /// removed material, blue/cyan where it deposited material, with color intensity and cube size
        /// both scaling toward <see cref="TerrainGenerator.ErosionDebugMaxDelta"/>. Only called when
        /// <see cref="TerrainGenerator.VisualizeErosionDebug"/> is enabled (see <see cref="EndlessTerrain.OnDrawGizmos"/>).
        /// </summary>
        public void DrawErosionGizmos(TerrainGenerator generator)
        {
            if (erosionDeltaMap == null || heightmap == null || meshObject == null || !meshObject.activeSelf)
                return;

            int width = erosionDeltaMap.GetLength(0);
            int depth = erosionDeltaMap.GetLength(1);
            int stride = Mathf.Max(1, generator.ErosionDebugStride);
            float minDelta = Mathf.Max(0f, generator.ErosionDebugMinDelta);
            float maxDelta = Mathf.Max(0.0001f, generator.ErosionDebugMaxDelta);
            float baseSize = Mathf.Max(0.01f, generator.ErosionDebugGizmoSize);
            float heightOffset = generator.ErosionDebugHeightOffset;
            int maxGizmos = Mathf.Max(0, generator.ErosionDebugMaxGizmosPerChunk);

            Vector3 origin = meshObject.transform.position;
            int drawn = 0;

            for (int y = 0; y < depth && drawn < maxGizmos; y += stride)
            {
                for (int x = 0; x < width && drawn < maxGizmos; x += stride)
                {
                    float delta = erosionDeltaMap[x, y];
                    float magnitude = Mathf.Abs(delta);
                    if (magnitude < minDelta)
                        continue;

                    float t = Mathf.Clamp01(magnitude / maxDelta);

                    // Erosion (material removed): orange -> red. Deposition (material added): cyan -> blue.
                    // Fully qualified: this file also has a stray `using System.Drawing;`, whose Color type
                    // would otherwise make the bare `Color` identifier ambiguous with UnityEngine.Color.
                    Gizmos.color = delta > 0f
                        ? UnityEngine.Color.Lerp(new UnityEngine.Color(1f, 0.75f, 0f, 0.55f), new UnityEngine.Color(1f, 0f, 0f, 0.95f), t)
                        : UnityEngine.Color.Lerp(new UnityEngine.Color(0f, 0.85f, 1f, 0.55f), new UnityEngine.Color(0.1f, 0.1f, 1f, 0.95f), t);

                    float worldHeight = heightmap[x, y];
                    Vector3 worldPos = origin + new Vector3(x * scaleFactor, worldHeight + heightOffset, y * scaleFactor);
                    float cubeSize = Mathf.Max(0.02f, Mathf.Lerp(baseSize * 0.35f, baseSize, t) * scaleFactor);

                    Gizmos.DrawCube(worldPos, Vector3.one * cubeSize);
                    drawn++;
                }
            }
        }
    }
}
