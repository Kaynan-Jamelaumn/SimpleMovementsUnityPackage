using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// What a dungeon's ordinary built rooms are: storerooms, guardrooms, quarters, dining rooms, studies, chapels, burial
    /// rooms, workshops and collapsed rooms. The Roles stage gives the special rooms their roles; every other built room
    /// gets a purpose here - as its <see cref="Area.Tag"/> - by its size, its place in the dungeon and the kind of floor.
    /// Two special rooms get one as well: an ambush waits in what looks like any other room, and the rooms above and below
    /// a hole in the floor are what is left of a collapse.
    /// The Prop table's entries with that Area Tag (or the built-in ones) furnish it. See <see cref="PurposeSettings"/>.
    /// </summary>
    public static class RoomPurposes
    {
        public const string Storeroom = "Storeroom";
        public const string Guardroom = "Guardroom";
        public const string Quarters = "Quarters";
        public const string Dining = "Dining";
        public const string Study = "Study";
        public const string Chapel = "Chapel";
        public const string Burial = "Burial";
        public const string Workshop = "Workshop";
        public const string Collapsed = "Collapsed";

        /// <summary>The purposes, in the order of <see cref="PurposeSettings"/>' weights.</summary>
        public static readonly string[] All = { Storeroom, Guardroom, Quarters, Dining, Study, Chapel, Burial, Workshop, Collapsed };

        /// <summary>The tag of the rooms of an undercity's buildings before they get a purpose.</summary>
        public const string Building = "Building";

        /// <summary>Gives the plain built rooms of every floor their purposes (own random stream: nothing else changes with them).</summary>
        internal static void Assign(DungeonContext ctx)
        {
            PurposeSettings s = ctx.Profile.Purposes;
            if (s == null || s.chance <= 0f)
                return;
            // A project that furnishes buildings by their own tag keeps that.
            bool buildings = true;
            foreach (PropInfo e in ctx.Profile.Props)
                buildings &= e.AreaTag != Building;
            foreach (FloorLayout floor in ctx.Layout.Floors)
            {
                DungeonRandom rng = ctx.Random("Purposes", floor.Index);
                var used = new int[All.Length];
                var weights = new float[All.Length];
                foreach (Area area in floor.Areas)
                {
                    if ((area.Role == AreaRole.DropSource || area.Role == AreaRole.DropLanding) && Untold(area) && s.collapsed > 0f)
                    {
                        area.Tag = Collapsed;
                        continue;
                    }
                    if (!Plain(area, buildings) || !rng.Chance(s.chance))
                        continue;
                    Weigh(s, floor, area, weights);
                    // Not the same room over and over.
                    for (int i = 0; i < weights.Length; i++)
                        weights[i] *= Mathf.Pow(0.45f, used[i]);
                    int pick = rng.WeightedIndex(weights);
                    if (pick < 0)
                        continue;
                    used[pick]++;
                    area.Tag = All[pick];
                }
            }
        }

        /// <summary>An ordinary built room: no role, no tag of its own, not made by a template or a prefab.</summary>
        private static bool Plain(Area area, bool buildings)
        {
            if ((area.Role != AreaRole.None && area.Role != AreaRole.Ambush) || area.AnchorIndex >= 0 || area.Fixed || area.Cells.Count < 6)
                return false;
            if (area.Kind != AreaKind.Room && area.Kind != AreaKind.Hall)
                return false;
            return Untold(area) || (buildings && area.Tag == Building && area.TemplateIndex < 0 && area.Style != ZoneStyle.Cavern);
        }

        /// <summary>A built place that nothing says yet what it is.</summary>
        private static bool Untold(Area area) => string.IsNullOrEmpty(area.Tag) && area.TemplateIndex < 0 && area.Style != ZoneStyle.Cavern;

        private static void Weigh(PurposeSettings s, FloorLayout floor, Area area, float[] w)
        {
            int n = area.Cells.Count;
            bool small = n < 14, medium = n >= 14 && n < 45, big = n >= 45;
            float leaf = area.IsLeaf ? 1f : 0f, main = area.OnMainPath ? 1f : 0f;
            w[0] = s.storeroom * (n <= 20 ? 2.2f : n <= 40 ? 1f : n <= 70 ? 0.35f : 0.1f) * (1f + 0.6f * leaf) * (1f - 0.4f * main);
            w[1] = s.guardroom * (small ? 0.5f : medium ? 1f : 0.5f) * (1f + 0.8f * main) * (1f - 0.4f * leaf);
            w[2] = s.quarters * (small ? 0.6f : medium ? 1f : 0.5f) * (1f + 0.3f * leaf) * (1f - 0.3f * main);
            w[3] = s.dining * (n < 28 ? 0f : big ? 1.6f : 0.8f);
            w[4] = s.study * (n < 9 ? 0.3f : big ? 0.5f : 1f) * (1f - 0.3f * main);
            w[5] = s.chapel * (n < 25 ? 0f : big ? 1.5f : 0.8f) * (area.Vaulted ? 1.4f : 1f);
            w[6] = s.burial * (n < 12 ? 0.3f : 1f) * (0.8f + 0.5f * area.Progress);
            w[7] = s.workshop * (small ? 0.3f : medium ? 1f : 0.7f);
            w[8] = s.collapsed * (n > 90 ? 0.4f : 1f);

            void Times(float storeroom, float guardroom, float quarters, float dining, float study, float chapel, float burial, float workshop, float collapsed)
            {
                w[0] *= storeroom;
                w[1] *= guardroom;
                w[2] *= quarters;
                w[3] *= dining;
                w[4] *= study;
                w[5] *= chapel;
                w[6] *= burial;
                w[7] *= workshop;
                w[8] *= collapsed;
            }

            if (area.Tag == Building)
                Times(1f, 0.3f, 2f, 1.3f, 0.8f, 0.2f, 0f, 1.5f, 0.8f);
            else
                switch (floor.Spec.Style)
                {
                    case FloorStyle.Catacombs: Times(0.5f, 0.15f, 0.1f, 0.05f, 0.4f, 1.6f, 5f, 0.1f, 1.5f); break;
                    case FloorStyle.Citadel: Times(1f, 1.6f, 1.5f, 1.4f, 1f, 0.8f, 0.3f, 1f, 0.5f); break;
                    case FloorStyle.GridMaze: Times(1.4f, 1f, 0.6f, 0.4f, 0.8f, 0.6f, 1.2f, 0.6f, 1.6f); break;
                    case FloorStyle.Tower: Times(1f, 1.2f, 1.4f, 1f, 1.5f, 0.6f, 0.2f, 1f, 0.5f); break;
                }
            if (area.Style == ZoneStyle.Ruins)
                Times(0.4f, 0.2f, 0.25f, 0.2f, 0.25f, 0.5f, 0.8f, 0.3f, 7f);
        }
    }
}
