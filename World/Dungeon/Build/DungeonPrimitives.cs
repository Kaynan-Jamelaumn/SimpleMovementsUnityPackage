using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Builds the props of a dungeon that no prefab was given for: furniture, statues, plants, traps, portals, doors, levers,
    /// placeholder creatures... Their shapes are put together in code (see <see cref="PropModels"/>, grouped by theme in
    /// Props/Models) in the colours of the dungeon's kind and theme, with colliders, lights where they glow, real books on
    /// their shelves and the components that make them work: a chest opens, a shrine heals, a trap hurts (see
    /// DungeonPrimitivesMore.cs). Every object's pivot is at its base, facing +z.
    /// </summary>
    public sealed partial class DungeonPrimitives
    {
        private readonly DungeonTheme theme;
        private readonly DungeonType type;

        public DungeonPrimitives(DungeonTheme theme, DungeonType type = DungeonType.Classic)
        {
            this.theme = theme;
            this.type = type;
            workshop = new PropWorkshop(PropPalette.Of(type, theme));
        }

        /// <summary>
        /// A built-in prop. <paramref name="variant"/> says which of its versions; <paramref name="lightRange"/> how far its light
        /// reaches - or, for what hangs from the ceiling or spans a passage, how high or wide that is. Traps that take turns are
        /// shifted by <paramref name="rhythm"/> (-1 = by the variant).
        /// </summary>
        public GameObject Create(DungeonPrimitive kind, string name, Color lightColor, float lightRange, int variant, int rhythm = -1) =>
            Create(kind, name, lightColor, lightRange, variant, rhythm, false);

        // (A stand-in only shows what it can do: a model of your own gets its mechanics.)
        private GameObject Create(DungeonPrimitive kind, string name, Color lightColor, float lightRange, int variant, int rhythm, bool standIn)
        {
            var root = new GameObject(string.IsNullOrEmpty(name) ? kind.ToString() : name);
            if (!FromModel(root, kind, lightColor, lightRange, variant, out PropDesign d, out List<GameObject> lights))
            {
                // "None", or a model that could not be put together: a block of stone.
                if (plain == null)
                    plain = new PropMesh().Paint(workshop.Colors.Stone).Block(new Vector3(0f, 0.25f, 0f), Vector3.one * 0.5f, 0.03f);
                Show(root, plain, true);
                Collider(root, new Vector3(0f, 0.25f, 0f), Vector3.one * 0.5f);
            }
            Mechanics(root, kind, variant, rhythm >= 0 ? rhythm : Mathf.Abs(variant), standIn);
            if (d != null && d.Things.Count > 0 && !standIn)
                GiveThings(root, d, lights);
            // Herbs lie in nobody's way, but players must be able to aim at them.
            if (root.GetComponentInChildren<Collider>(true) == null && root.GetComponent<DungeonInteractable>() != null && root.TryGetComponent(out MeshFilter seen) && seen.sharedMesh != null)
                AimAt(root, seen.sharedMesh.bounds);
            return root;
        }

        /// <summary>A box players can aim at and walk through.</summary>
        private static void AimAt(GameObject root, Bounds at)
        {
            var box = root.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = at.center;
            box.size = at.size + new Vector3(0.03f, 0.03f, 0.03f);
        }

        private PropMesh plain;

        /// <summary>
        /// A gate (iron bars), a locked vault door, a shifting wall (stone, kind Debris) or a shortcut door (a wooden one with a
        /// bar, any other kind), <paramref name="width"/> across (along X) and <paramref name="height"/> tall, with a blocking
        /// collider. Doors have a "Leaf" that can swing open, its hinge on their left. The builder adds the component.
        /// <paramref name="behind"/>: a shortcut door's bar is on its back.
        /// </summary>
        public GameObject Barrier(DungeonPrimitive kind, string name, float width, float height, int variant = 0, bool behind = false)
        {
            var root = new GameObject(name);
            var key = (kind, Mathf.RoundToInt(width * 100f), Mathf.RoundToInt(height * 100f), (variant & 0x7fffffff) % 3, behind);
            if (!barriers.TryGetValue(key, out PropDesign d))
                barriers[key] = d = PropModels.Barrier(workshop.Colors, kind, width, height, key.Item4, behind);
            Assemble(root, d, PropDesign.DefaultRange);
            return root;
        }

        // Every doorway of a dungeon is as wide as the others: the same few designs again and again.
        private readonly Dictionary<(DungeonPrimitive, int, int, int, bool), PropDesign> barriers = new Dictionary<(DungeonPrimitive, int, int, int, bool), PropDesign>();

        /// <summary>
        /// The ordinary door of this kind of dungeon (<see cref="PropModels.Door"/>), filling a doorway <paramref name="width"/>
        /// across (along X) and <paramref name="height"/> tall, in one of its <see cref="PropModels.DoorVersions"/> versions: a "Leaf" that
        /// can swing open with its collider, or two that meet in the middle (<paramref name="twoLeaves"/>). The builder adds the component.
        /// </summary>
        public GameObject Door(string name, float width, float height, int version = 0, bool twoLeaves = false) =>
            Door(name, new DoorOrder(type, width, height, version, twoLeaves));

        /// <inheritdoc cref="Door(string, float, float, int, bool)"/>
        public GameObject Door(string name, DoorOrder order)
        {
            var root = new GameObject(name);
            Assemble(root, workshop.Get(order), PropDesign.DefaultRange);
            return root;
        }

        /// <summary>A giant root up the middle of a climb shaft, wound with vines (no collider: the shaft is climbed round it).</summary>
        public GameObject ClimbingRoot(float height, float width, int variant = 0)
        {
            var root = new GameObject("Climbing Root");
            Assemble(root, PropModels.ClimbingRoot(workshop.Colors, height, width, variant), PropDesign.DefaultRange);
            return root;
        }

        // ------------------------------------------------------------------ helpers

        private static void Collider(GameObject root, Vector3 center, Vector3 size)
        {
            var box = root.AddComponent<BoxCollider>();
            box.center = center;
            box.size = size;
        }

        private static GameObject Light(GameObject root, Vector3 position, Color color, float range, float intensity, bool flicker)
        {
            var go = new GameObject("Light");
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = position;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
            if (flicker)
                go.AddComponent<DungeonFlicker>();
            return go;
        }
    }
}
