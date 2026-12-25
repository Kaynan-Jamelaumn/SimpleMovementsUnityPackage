using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>How a prop stands in a room: what it blocks and what may share its place.</summary>
    public enum PropBody : byte
    {
        /// <summary>Stands on the floor, in the way.</summary>
        Solid = 0,
        /// <summary>Lies on the floor and is walked over (traps, bones, rugs, plates).</summary>
        Flat = 1,
        /// <summary>Hangs on a wall, its back against it (torches, banners, paintings).</summary>
        Wall = 2,
        /// <summary>Hangs from the ceiling or floats (chandeliers, pendulums, stalactites).</summary>
        Hanging = 3,
        /// <summary>Covers the floor: other things may stand on it (rugs).</summary>
        Cover = 4,
    }

    /// <summary>
    /// The room a prop takes: the box round it in meters, relative to its pivot, facing +z. The furnishing step uses it to
    /// put things right against the wall, side by side without overlapping, and never across a way through. Built-in
    /// stand-ins have their sizes here; prefabs are measured when the profile is compiled.
    /// </summary>
    public struct PropBox
    {
        public Vector3 Min, Max;
        public PropBody Body;

        public PropBox(float x0, float x1, float y0, float y1, float z0, float z1, PropBody body)
        {
            Min = new Vector3(x0, y0, z0);
            Max = new Vector3(x1, y1, z1);
            Body = body;
        }

        public float Width => Max.x - Min.x;
        public float Depth => Max.z - Min.z;
        /// <summary>From the pivot to its back (what goes against a wall).</summary>
        public float Back => -Min.z;

        private static PropBox Solid(float width, float depth, float height) =>
            new PropBox(-width * 0.5f, width * 0.5f, 0f, height, -depth * 0.5f, depth * 0.5f, PropBody.Solid);

        private static PropBox Flat(float width, float depth, float height = 0.1f) =>
            new PropBox(-width * 0.5f, width * 0.5f, 0f, height, -depth * 0.5f, depth * 0.5f, PropBody.Flat);

        private static PropBox Wall(float width, float y0, float y1, float back, float front) =>
            new PropBox(-width * 0.5f, width * 0.5f, y0, y1, -back, front, PropBody.Wall);

        private static PropBox Hanging(float width, float depth, float y0, float y1) =>
            new PropBox(-width * 0.5f, width * 0.5f, y0, y1, -depth * 0.5f, depth * 0.5f, PropBody.Hanging);

        /// <summary>
        /// The room a prefab (with all its <paramref name="versions"/>) takes, measured from its meshes - main thread only.
        /// It is treated like its <paramref name="placeholder"/> (stands, lies, hangs...), unless it plainly hangs well above
        /// the floor or lies flat on it. Without a prefab, or one without meshes, the placeholder's own size.
        /// Children named "Active" (a jet's flame, a vent's cloud) and inactive ones don't count.
        /// </summary>
        public static PropBox Measure(GameObject prefab, GameObject[] versions, DungeonPrimitive placeholder, PropPlacement placement, float height)
        {
            PropBox like = Of(placeholder);
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 max = -min;
            if (versions != null && versions.Length > 0)
            {
                foreach (GameObject v in versions)
                    if (v != null)
                        Grow(v.transform, Matrix4x4.Scale(v.transform.localScale), ref min, ref max);
            }
            else if (prefab != null)
                Grow(prefab.transform, Matrix4x4.Scale(prefab.transform.localScale), ref min, ref max);
            if (min.x > max.x)
                return like;

            var box = new PropBox { Min = min, Max = max, Body = like.Body };
            if (like.Body == PropBody.Solid || like.Body == PropBody.Flat)
            {
                bool wall = placement == PropPlacement.WallAdjacent || placement == PropPlacement.BackWall || placement == PropPlacement.Corner ||
                            placement == PropPlacement.CorridorWall || placement == PropPlacement.Flanking;
                if (min.y + height > 0.9f)
                    box.Body = wall ? PropBody.Wall : PropBody.Hanging;
                else if (max.y + height < 0.12f)
                    box.Body = PropBody.Flat;
            }
            return box;
        }

        private static void Grow(Transform t, Matrix4x4 toRoot, ref Vector3 min, ref Vector3 max)
        {
            Mesh mesh = null;
            Bounds bounds = default;
            if (t.TryGetComponent(out MeshFilter filter) && t.TryGetComponent(out MeshRenderer renderer) && renderer.enabled)
            {
                mesh = filter.sharedMesh;
                if (mesh != null)
                    bounds = mesh.bounds;
            }
            else if (t.TryGetComponent(out SkinnedMeshRenderer skin) && skin.enabled)
            {
                mesh = skin.sharedMesh;
                bounds = skin.localBounds;
            }
            if (mesh != null)
                for (int k = 0; k < 8; k++)
                {
                    Vector3 corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f));
                    corner = toRoot.MultiplyPoint3x4(corner);
                    min = Vector3.Min(min, corner);
                    max = Vector3.Max(max, corner);
                }
            for (int i = 0; i < t.childCount; i++)
            {
                Transform child = t.GetChild(i);
                if (child.gameObject.activeSelf && child.name != "Active")
                    Grow(child, toRoot * Matrix4x4.TRS(child.localPosition, child.localRotation, child.localScale), ref min, ref max);
            }
        }

        /// <summary>The size of a built-in stand-in (see DungeonPrimitives).</summary>
        public static PropBox Of(DungeonPrimitive kind)
        {
            switch (kind)
            {
                case DungeonPrimitive.Chest: return new PropBox(-0.49f, 0.49f, 0f, 0.66f, -0.31f, 0.33f, PropBody.Solid);
                case DungeonPrimitive.Barrel: return Solid(0.64f, 0.64f, 0.9f);
                case DungeonPrimitive.Crate: return Solid(0.84f, 0.84f, 0.8f);
                case DungeonPrimitive.Torch: return Wall(0.14f, -0.13f, 0.5f, 0.11f, 0.2f);
                case DungeonPrimitive.Brazier: return Solid(0.7f, 0.7f, 1.25f);
                case DungeonPrimitive.Crystal: return Solid(0.7f, 0.55f, 1.02f);
                case DungeonPrimitive.Altar: return Solid(1.8f, 1.06f, 1.35f);
                case DungeonPrimitive.Pillar: return Solid(0.8f, 0.8f, 3.2f);
                case DungeonPrimitive.Rubble: return Flat(1.4f, 1.4f, 0.4f);
                case DungeonPrimitive.SpikeTrap: return Flat(1.2f, 1.2f, 0.22f);
                case DungeonPrimitive.Fountain: return Solid(2f, 2f, 1.5f);
                case DungeonPrimitive.Bookshelf: return Solid(1.4f, 0.46f, 2.2f);
                case DungeonPrimitive.Bones: return Flat(1.1f, 1.05f, 0.23f);
                case DungeonPrimitive.Mushroom: return Flat(0.8f, 0.6f, 0.54f);
                case DungeonPrimitive.PlaceholderMob: return Solid(0.8f, 0.8f, 2f);
                case DungeonPrimitive.PlaceholderBoss: return Solid(1.36f, 1.36f, 3.4f);
                case DungeonPrimitive.EntrancePortal:
                case DungeonPrimitive.ExitPortal: return Solid(3.2f, 1f, 2.9f);
                case DungeonPrimitive.Sarcophagus: return Solid(1.08f, 2.2f, 0.9f);
                case DungeonPrimitive.WeaponRack: return new PropBox(-0.7f, 0.7f, 0f, 1.7f, -0.2f, 0.1f, PropBody.Solid);
                case DungeonPrimitive.ArmorStand: return Solid(0.6f, 0.5f, 1.8f);
                case DungeonPrimitive.Cage: return Solid(1.14f, 1.14f, 2.03f);
                case DungeonPrimitive.AlchemyTable: return Solid(1.4f, 0.7f, 1.12f);
                case DungeonPrimitive.Cauldron: return Solid(1.1f, 1.1f, 0.93f);
                case DungeonPrimitive.Throne: return new PropBox(-1.1f, 1.1f, 0f, 3.5f, -1f, 0.9f, PropBody.Solid);
                case DungeonPrimitive.Banner: return Wall(1.2f, 1.1f, 3.13f, 0.08f, 0f);
                case DungeonPrimitive.Statue: return Solid(0.9f, 0.9f, 2.66f);
                case DungeonPrimitive.Table: return Solid(1.6f, 0.9f, 0.94f);
                case DungeonPrimitive.Candles: return Flat(0.4f, 0.4f, 0.42f);
                case DungeonPrimitive.Vines: return Wall(1.16f, 0f, 2.31f, 0.25f, 0f);
                case DungeonPrimitive.PressurePlate: return Flat(1.1f, 1.1f);
                case DungeonPrimitive.Key: return Hanging(0.4f, 0.4f, 0.33f, 0.91f);
                case DungeonPrimitive.LavaPool: return Flat(3.4f, 3.2f);
                case DungeonPrimitive.IceSpikes: return Solid(1f, 0.6f, 1.1f);
                case DungeonPrimitive.SporeVent: return Flat(0.7f, 0.7f, 0.16f);
                case DungeonPrimitive.DartTrap: return Wall(0.6f, 0.9f, 1.5f, 0.18f, 0f);
                case DungeonPrimitive.FireTrap: return Flat(1.2f, 1.2f);
                case DungeonPrimitive.BladeTrap: return Hanging(1.6f, 0.5f, 0.83f, 5f);
                case DungeonPrimitive.Pedestal: return Solid(0.6f, 0.6f, 1.3f);
                case DungeonPrimitive.HerbPatch: return Flat(0.8f, 0.8f, 0.34f);
                case DungeonPrimitive.Cobweb: return Wall(0.9f, -0.64f, 0.64f, 0.57f, 0.45f);
                case DungeonPrimitive.LampPost: return Solid(0.4f, 0.4f, 3.4f);
                case DungeonPrimitive.MarketStall: return new PropBox(-1.05f, 1.05f, 0f, 2.54f, -0.64f, 0.84f, PropBody.Solid);
                case DungeonPrimitive.Cart: return new PropBox(-0.73f, 0.73f, 0f, 1.23f, -1.05f, 2.3f, PropBody.Solid);
                case DungeonPrimitive.Well: return Solid(1.9f, 1.6f, 2.44f);
                case DungeonPrimitive.Bed: return new PropBox(-0.48f, 0.48f, 0f, 0.83f, -1.06f, 1.03f, PropBody.Solid);
                case DungeonPrimitive.LongTable: return Solid(3.2f, 1f, 1.04f);
                case DungeonPrimitive.Bench: return Solid(2.4f, 0.38f, 0.5f);
                case DungeonPrimitive.Stove: return new PropBox(-0.85f, 0.85f, 0f, 3.15f, -0.64f, 0.44f, PropBody.Solid);
                case DungeonPrimitive.Pots: return new PropBox(-0.65f, 0.65f, 0f, 0.6f, -0.25f, 0.51f, PropBody.Solid);
                case DungeonPrimitive.Painting: return Wall(1.76f, 1.22f, 2.58f, 0.07f, 0.03f);
                case DungeonPrimitive.Planter: return Solid(1.6f, 0.7f, 1.09f);
                case DungeonPrimitive.RareHerb: return Solid(0.6f, 0.6f, 0.57f);
                case DungeonPrimitive.PoisonPlant: return Flat(0.9f, 0.9f, 0.86f);
                case DungeonPrimitive.WineRack: return Solid(1.6f, 0.6f, 2f);
                case DungeonPrimitive.WineBarrel: return new PropBox(-0.49f, 0.49f, 0f, 1.18f, -0.63f, 0.68f, PropBody.Solid);
                case DungeonPrimitive.MapTable: return Solid(2.2f, 1.6f, 1.1f);
                case DungeonPrimitive.BloodAltar: return Solid(1.7f, 1.06f, 1.27f);
                case DungeonPrimitive.CursedAltar: return Solid(1.7f, 1.06f, 1.75f);
                case DungeonPrimitive.Nest: return Solid(2f, 2f, 0.85f);
                case DungeonPrimitive.Spectators: return new PropBox(-1.5f, 1.5f, 0f, 2.64f, -1.1f, 0.2f, PropBody.Solid);
                case DungeonPrimitive.GoldPile: return Flat(2.2f, 2f, 0.6f);
                case DungeonPrimitive.EggSac: return Solid(1f, 1f, 0.7f);
                case DungeonPrimitive.Fungus: return new PropBox(-0.7f, 0.7f, 0f, 2.8f, -0.7f, 0.7f, PropBody.Solid);
                case DungeonPrimitive.GiantRoot: return Solid(1.2f, 1.2f, 5f);
                case DungeonPrimitive.LogTrap: return Hanging(1.9f, 0.7f, 0.55f, 5f);
                case DungeonPrimitive.GasVent: return Flat(0.8f, 0.8f);
                case DungeonPrimitive.Lever: return Wall(0.36f, -0.25f, 0.32f, 0.1f, 0.37f);
                case DungeonPrimitive.Teleporter: return Flat(1.5f, 1.5f, 0.6f);
                case DungeonPrimitive.Stalactite: return Hanging(1.2f, 0.6f, 2.8f, 5f);
                case DungeonPrimitive.StarMote: return Hanging(0.46f, 0.3f, 1.37f, 3.3f);
                case DungeonPrimitive.DragonBones: return new PropBox(-1.05f, 1.05f, 0f, 1.42f, -2f, 3.04f, PropBody.Solid);
                case DungeonPrimitive.Debris: return Solid(1.6f, 1.4f, 0.55f);
                case DungeonPrimitive.Rug: return new PropBox(-1.5f, 1.5f, 0f, 0.03f, -1f, 1f, PropBody.Cover);
                case DungeonPrimitive.Chandelier: return Hanging(1.3f, 1.3f, 2.7f, 5f);
                case DungeonPrimitive.Chair: return Solid(0.46f, 0.5f, 0.95f);
                case DungeonPrimitive.StorageShelf: return Solid(1.5f, 0.5f, 1.9f);
                case DungeonPrimitive.Sacks: return Solid(0.8f, 0.7f, 0.6f);
                case DungeonPrimitive.Urn: return Solid(0.5f, 0.5f, 0.85f);
                case DungeonPrimitive.Workbench: return Solid(1.9f, 0.8f, 1.1f);
                case DungeonPrimitive.Hearth: return Solid(2.2f, 0.7f, 2.6f);
                case DungeonPrimitive.BurialShelf: return Solid(2.2f, 0.7f, 1.65f);
                case DungeonPrimitive.Carpet: return new PropBox(-0.75f, 0.75f, 0f, 0.02f, -1f, 1f, PropBody.Cover);
                case DungeonPrimitive.Obelisk: return Solid(1.1f, 1.1f, 3.3f);
                case DungeonPrimitive.Runestone: return Solid(1.2f, 0.6f, 1.9f);
                case DungeonPrimitive.MagicCircle: return Flat(2.6f, 2.6f, 0.03f);
                case DungeonPrimitive.ArcaneOrb: return Solid(0.74f, 0.74f, 1.5f);
                case DungeonPrimitive.FloatingBook: return Solid(0.66f, 0.66f, 1.6f);
                case DungeonPrimitive.Boulder: return Solid(1.5f, 1.2f, 0.95f);
                case DungeonPrimitive.Stalagmite: return Solid(1.1f, 1f, 1.6f);
                default: return Solid(0.8f, 0.8f, 1f);
            }
        }
    }
}
