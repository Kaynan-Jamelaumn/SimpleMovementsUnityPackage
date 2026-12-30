using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// The colours the built-in props of a dungeon are painted in: its stone comes from the theme's walls, its wood, cloth and
    /// plants from the kind of dungeon it is - so the same table is dark in a crypt, bleached in the ice and mossy in a ruin.
    /// </summary>
    public sealed class PropPalette
    {
        // Cut stone and the rock of caves.
        public Color Stone = new Color(0.5f, 0.48f, 0.45f), DarkStone = new Color(0.33f, 0.31f, 0.3f), PaleStone = new Color(0.66f, 0.64f, 0.6f);
        public Color Rock = new Color(0.38f, 0.33f, 0.28f), DarkRock = new Color(0.27f, 0.23f, 0.2f);
        // The dungeon's own walls and its door frames (what is built into them looks like them, see PaintFinish.Wall).
        public Color Wall = new Color(0.52f, 0.49f, 0.44f), Frame = new Color(0.25f, 0.18f, 0.12f);
        // Wood.
        public Color Wood = new Color(0.45f, 0.29f, 0.16f), DarkWood = new Color(0.27f, 0.17f, 0.1f), PaleWood = new Color(0.62f, 0.45f, 0.27f);
        // Metal.
        public Color Iron = new Color(0.3f, 0.3f, 0.32f), Steel = new Color(0.62f, 0.64f, 0.67f), Brass = new Color(0.78f, 0.58f, 0.24f);
        public Color Gold = new Color(0.98f, 0.76f, 0.22f), Silver = new Color(0.8f, 0.82f, 0.85f), Copper = new Color(0.72f, 0.42f, 0.26f), Rust = new Color(0.45f, 0.24f, 0.14f);
        // Cloth, leather, paper.
        public Color Cloth = new Color(0.52f, 0.09f, 0.11f), DarkCloth = new Color(0.33f, 0.05f, 0.08f), OtherCloth = new Color(0.16f, 0.22f, 0.45f), Trim = new Color(0.86f, 0.66f, 0.26f);
        public Color Linen = new Color(0.83f, 0.78f, 0.67f), Straw = new Color(0.8f, 0.67f, 0.36f), Rope = new Color(0.62f, 0.5f, 0.32f);
        public Color Leather = new Color(0.42f, 0.26f, 0.15f), Paper = new Color(0.9f, 0.84f, 0.68f), Ink = new Color(0.16f, 0.12f, 0.12f), Wax = new Color(0.92f, 0.87f, 0.73f);
        // Clay and glass.
        public Color Clay = new Color(0.62f, 0.36f, 0.22f), DarkClay = new Color(0.36f, 0.24f, 0.18f), Glaze = new Color(0.25f, 0.42f, 0.5f), Glass = new Color(0.45f, 0.62f, 0.55f);
        public Color Bone = new Color(0.88f, 0.84f, 0.73f), OldBone = new Color(0.68f, 0.62f, 0.5f);
        // Growing things.
        public Color Leaf = new Color(0.27f, 0.47f, 0.19f), DarkLeaf = new Color(0.16f, 0.32f, 0.14f), Moss = new Color(0.36f, 0.46f, 0.18f), Bark = new Color(0.34f, 0.24f, 0.16f);
        public Color Flower = new Color(0.85f, 0.32f, 0.4f), OtherFlower = new Color(0.95f, 0.82f, 0.35f), Soil = new Color(0.24f, 0.17f, 0.12f);
        // Food.
        public Color Bread = new Color(0.72f, 0.46f, 0.2f), Meat = new Color(0.58f, 0.24f, 0.16f), Cheese = new Color(0.95f, 0.78f, 0.32f), Wine = new Color(0.38f, 0.05f, 0.12f);
        // Light and liquids.
        public Color Fire = new Color(1f, 0.58f, 0.2f), Ember = new Color(1f, 0.3f, 0.06f), Lava = new Color(1f, 0.38f, 0.05f), Magic = new Color(0.45f, 0.72f, 1f), Curse = new Color(0.6f, 0.25f, 0.95f);
        public Color Poison = new Color(0.55f, 0.9f, 0.3f), Ice = new Color(0.68f, 0.86f, 0.98f), Snow = new Color(0.92f, 0.95f, 0.98f), Water = new Color(0.16f, 0.34f, 0.42f), Blood = new Color(0.42f, 0.03f, 0.04f);
        public Color Crystal = new Color(0.5f, 0.8f, 1f), Fungus = new Color(0.72f, 0.35f, 0.62f), Flesh = new Color(0.62f, 0.35f, 0.38f), Coral = new Color(0.95f, 0.45f, 0.4f), Portal = new Color(0.45f, 0.35f, 1f), ExitPortal = new Color(0.3f, 1f, 0.55f);
        public Color Soot = new Color(0.12f, 0.11f, 0.11f);

        /// <summary>The colours of a dungeon of a kind, with the stone, the flames and the portals of its theme (null = the kind's own).</summary>
        public static PropPalette Of(DungeonType type, DungeonTheme theme = null)
        {
            var p = new PropPalette();
            p.ForType(type);
            if (theme != null)
            {
                // A little lighter and darker than the walls, or nothing would stand out before them.
                p.Stone = Color.Lerp(theme.builtWallColor, p.Stone, 0.3f) * 1.04f;
                p.Rock = Color.Lerp(theme.caveWallColor, p.Rock, 0.25f);
                p.Wall = theme.builtWallColor;
                p.Frame = theme.trimColor;
                p.Fire = Color.Lerp(theme.torchColor, p.Fire, 0.25f);
                p.Portal = theme.portalColor;
                p.ExitPortal = theme.exitPortalColor;
            }
            p.DarkStone = Dark(p.Stone, 0.64f);
            p.PaleStone = Color.Lerp(p.Stone, new Color(0.92f, 0.9f, 0.85f), 0.42f);
            p.DarkRock = Dark(p.Rock, 0.68f);
            return p;
        }

        private static Color Dark(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k);

        private void ForType(DungeonType type)
        {
            switch (type)
            {
                case DungeonType.Crypt:
                    Woods(0.33f, 0.24f, 0.18f);
                    Cloths(new Color(0.3f, 0.2f, 0.36f), new Color(0.2f, 0.22f, 0.24f), new Color(0.62f, 0.6f, 0.55f));
                    Flower = new Color(0.45f, 0.3f, 0.5f);
                    break;
                case DungeonType.DeepCaves:
                    Woods(0.42f, 0.29f, 0.18f);
                    Cloths(new Color(0.36f, 0.3f, 0.2f), new Color(0.24f, 0.32f, 0.3f), new Color(0.6f, 0.5f, 0.34f));
                    break;
                case DungeonType.Fortress:
                    Woods(0.42f, 0.28f, 0.17f);
                    Cloths(new Color(0.14f, 0.24f, 0.5f), new Color(0.5f, 0.1f, 0.1f), new Color(0.86f, 0.72f, 0.34f));
                    break;
                case DungeonType.Labyrinth:
                    Cloths(new Color(0.55f, 0.36f, 0.12f), new Color(0.2f, 0.34f, 0.34f), new Color(0.88f, 0.78f, 0.5f));
                    break;
                case DungeonType.SunkenTemple:
                    Woods(0.35f, 0.31f, 0.24f);
                    Cloths(new Color(0.1f, 0.42f, 0.44f), new Color(0.2f, 0.26f, 0.5f), new Color(0.85f, 0.75f, 0.42f));
                    Leaf = new Color(0.18f, 0.46f, 0.36f);
                    DarkLeaf = new Color(0.1f, 0.3f, 0.26f);
                    Moss = new Color(0.24f, 0.44f, 0.3f);
                    Iron = new Color(0.3f, 0.34f, 0.32f);
                    Brass = new Color(0.45f, 0.62f, 0.48f);
                    break;
                case DungeonType.VolcanicForge:
                    Woods(0.33f, 0.21f, 0.14f);
                    Cloths(new Color(0.55f, 0.2f, 0.06f), new Color(0.2f, 0.17f, 0.17f), new Color(0.95f, 0.6f, 0.2f));
                    Iron = new Color(0.25f, 0.23f, 0.23f);
                    Leaf = new Color(0.4f, 0.36f, 0.18f);
                    break;
                case DungeonType.Cathedral:
                    Woods(0.4f, 0.24f, 0.14f);
                    Cloths(new Color(0.56f, 0.08f, 0.13f), new Color(0.18f, 0.2f, 0.5f), new Color(0.93f, 0.74f, 0.3f));
                    break;
                case DungeonType.Prison:
                    Woods(0.34f, 0.26f, 0.18f);
                    Cloths(new Color(0.34f, 0.3f, 0.26f), new Color(0.26f, 0.28f, 0.33f), new Color(0.5f, 0.46f, 0.4f));
                    break;
                case DungeonType.FrozenDepths:
                    Woods(0.4f, 0.35f, 0.31f);
                    Cloths(new Color(0.24f, 0.38f, 0.56f), new Color(0.5f, 0.42f, 0.36f), new Color(0.86f, 0.88f, 0.92f));
                    Leaf = new Color(0.32f, 0.46f, 0.42f);
                    Moss = new Color(0.55f, 0.65f, 0.66f);
                    Straw = new Color(0.72f, 0.66f, 0.5f);
                    break;
                case DungeonType.OvergrownRuins:
                    Woods(0.38f, 0.31f, 0.19f);
                    Cloths(new Color(0.25f, 0.38f, 0.18f), new Color(0.48f, 0.3f, 0.14f), new Color(0.78f, 0.72f, 0.42f));
                    Rust = new Color(0.4f, 0.3f, 0.18f);
                    break;
                case DungeonType.Tower:
                    Woods(0.46f, 0.28f, 0.15f);
                    Cloths(new Color(0.17f, 0.18f, 0.44f), new Color(0.42f, 0.14f, 0.32f), new Color(0.84f, 0.78f, 0.5f));
                    break;
                case DungeonType.Undercity:
                    Woods(0.42f, 0.29f, 0.18f);
                    Cloths(new Color(0.62f, 0.34f, 0.12f), new Color(0.16f, 0.36f, 0.42f), new Color(0.86f, 0.78f, 0.6f));
                    break;
                case DungeonType.FungalHive:
                    Woods(0.36f, 0.26f, 0.22f);
                    Cloths(new Color(0.46f, 0.2f, 0.4f), new Color(0.3f, 0.36f, 0.2f), new Color(0.7f, 0.62f, 0.5f));
                    Leaf = new Color(0.42f, 0.36f, 0.42f);
                    Moss = new Color(0.45f, 0.42f, 0.24f);
                    Crystal = new Color(0.6f, 1f, 0.7f);
                    break;
                case DungeonType.ChasmIslands:
                    Woods(0.48f, 0.36f, 0.24f);
                    Cloths(new Color(0.75f, 0.4f, 0.12f), new Color(0.16f, 0.44f, 0.55f), new Color(0.95f, 0.88f, 0.7f));
                    break;
                case DungeonType.DragonsDen:
                    Woods(0.32f, 0.2f, 0.13f);
                    Cloths(new Color(0.48f, 0.1f, 0.06f), new Color(0.26f, 0.2f, 0.14f), new Color(0.9f, 0.65f, 0.25f));
                    Leaf = new Color(0.42f, 0.38f, 0.2f);
                    break;
                case DungeonType.AstralVoid:
                    Woods(0.32f, 0.28f, 0.42f);
                    Cloths(new Color(0.34f, 0.22f, 0.62f), new Color(0.14f, 0.36f, 0.56f), new Color(0.8f, 0.84f, 1f));
                    Brass = new Color(0.72f, 0.74f, 0.92f);
                    Leaf = new Color(0.36f, 0.42f, 0.72f);
                    DarkLeaf = new Color(0.24f, 0.26f, 0.5f);
                    Crystal = new Color(0.72f, 0.7f, 1f);
                    break;
            }
        }

        private void Woods(float r, float g, float b)
        {
            Wood = new Color(r, g, b);
            DarkWood = Dark(Wood, 0.6f);
            PaleWood = Color.Lerp(Wood, new Color(0.85f, 0.7f, 0.48f), 0.45f);
        }

        private void Cloths(Color main, Color other, Color trim)
        {
            Cloth = main;
            DarkCloth = Dark(main, 0.62f);
            OtherCloth = other;
            Trim = trim;
        }
    }
}
