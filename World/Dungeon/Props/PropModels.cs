using System;
using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Every built-in prop that is modelled in code: what it is called, which theme it belongs to, how much room it takes and
    /// how it is put together. Pure data and safe on any thread. The models are in Props/Models, grouped by theme; what makes
    /// them work (a chest opens, a shrine heals) is added by <see cref="DungeonPrimitives"/>.
    /// </summary>
    public static partial class PropModels
    {
        /// <summary>One built-in prop.</summary>
        public sealed class Model
        {
            public DungeonPrimitive Kind;
            public string Name;
            /// <summary>What it belongs to ("Furniture", "Church", "Mine"...): the groups of the editor's prop picker.</summary>
            public string Group;
            /// <summary>How many versions of it there are; every placed prop is one of them.</summary>
            public int Versions = 1;
            /// <summary>The room it takes in the largest of its versions.</summary>
            public PropBox Box;
            /// <summary>All of them in one room are the same version: pews, chairs, beds, torches.</summary>
            public bool Matching;
            /// <summary>How high its top is, where small things may stand in every version (metres, 0 = nowhere).</summary>
            public float Top;
            /// <summary>Has it boards with real books in some of its versions (see <see cref="PropDesign.Boards"/>)?</summary>
            public bool Books;
            /// <summary>Its height or width follows the room (<see cref="PropDesign.Size"/>): a chandelier's chain, a stalactite.</summary>
            public bool Sized;
            /// <summary>It spans a passage from wall to wall: its size is the passage's width (else, when it has one, the height of the ceiling).</summary>
            public bool Spans;
            /// <summary>What lies on it can be taken (see <see cref="PropDesign.Thing"/>). Off = it is all of one piece: a statue and the sword in its hands.</summary>
            public bool Loose = true;
            public Action<PropDesign> Build;

            /// <summary>Puts a version of it together. Any number may be given: they repeat after <see cref="Versions"/>.</summary>
            public PropDesign Design(PropPalette colors, int version = 0, float size = 0f, Color? light = null)
            {
                int v = ((version % Versions) + Versions) % Versions;
                var d = new PropDesign(colors, BookDice.Mix(0x50726F70u, (uint)Kind), v, size, light) { Loose = Loose };
                Build(d);
                d.ShareLights();
                d.FindBlocks();
                return d;
            }
        }

        // Statues with their arms, altars with what was laid on them for good, lamps far above everybody's head.
        private static readonly DungeonPrimitive[] OneWhole =
        {
            DungeonPrimitive.Statue, DungeonPrimitive.AngelStatue, DungeonPrimitive.MournerStatue, DungeonPrimitive.BeastStatue, DungeonPrimitive.MinotaurStatue, DungeonPrimitive.FishStatue,
            DungeonPrimitive.SerpentIdol, DungeonPrimitive.IvyStatue, DungeonPrimitive.Gargoyle, DungeonPrimitive.FrozenFigure, DungeonPrimitive.PlaceholderMob, DungeonPrimitive.PlaceholderBoss,
            DungeonPrimitive.Spectators, DungeonPrimitive.TrainingDummy, DungeonPrimitive.BloodAltar, DungeonPrimitive.CursedAltar, DungeonPrimitive.Reliquary, DungeonPrimitive.Throne, DungeonPrimitive.Headstone,
            DungeonPrimitive.HuntingTrophy, DungeonPrimitive.Signpost, DungeonPrimitive.ChainedSkeleton, DungeonPrimitive.HangingCage, DungeonPrimitive.HangingHooks, DungeonPrimitive.SlimePool, DungeonPrimitive.OwlPerch,
            DungeonPrimitive.Torch, DungeonPrimitive.LampPost, DungeonPrimitive.Chandelier, DungeonPrimitive.WallSconce, DungeonPrimitive.Candelabrum, DungeonPrimitive.Key, DungeonPrimitive.EntrancePortal, DungeonPrimitive.ExitPortal,
            DungeonPrimitive.MagicPainting, DungeonPrimitive.SpikeTrap, DungeonPrimitive.DartTrap,
        };

        private static Dictionary<DungeonPrimitive, Model> byKind;
        private static List<Model> all;
        private static readonly object gate = new object();

        /// <summary>All of them, group by group.</summary>
        public static IReadOnlyList<Model> All
        {
            get
            {
                Load();
                return all;
            }
        }

        public static bool TryGet(DungeonPrimitive kind, out Model model)
        {
            Load();
            return byKind.TryGetValue(kind, out model);
        }

        private static void Load()
        {
            if (byKind != null)
                return;
            lock (gate)
            {
                if (byKind != null)
                    return;
                all = new List<Model>();
                Furniture();
                TablesAndStands();
                Figures();
                Church();
                Graves();
                Arms();
                Caves();
                CaveHerbs();
                Plants();
                Water();
                Magic();
                Street();
                Household();
                OnTables();
                WornPlaces();
                Wonders();
                Depths();
                Works();
                var map = new Dictionary<DungeonPrimitive, Model>();
                foreach (Model m in all)
                    map[m.Kind] = m;
                foreach (DungeonPrimitive kind in OneWhole)
                    map[kind].Loose = false;
                byKind = map;
            }
        }

        private static Model Add(DungeonPrimitive kind, string name, string group, int versions, PropBox box, Action<PropDesign> build, bool sized = false, bool matching = false, bool books = false, float top = 0f)
        {
            var m = new Model { Kind = kind, Name = name, Group = group, Versions = Mathf.Max(1, versions), Box = box, Build = build, Sized = sized, Matching = matching, Books = books, Top = top };
            all.Add(m);
            return m;
        }

        // ------------------------------------------------------------------ room taken

        private static PropBox Stands(float width, float depth, float height) =>
            new PropBox(-width * 0.5f, width * 0.5f, 0f, height, -depth * 0.5f, depth * 0.5f, PropBody.Solid);

        private static PropBox Lies(float width, float depth, float height = 0.1f) =>
            new PropBox(-width * 0.5f, width * 0.5f, 0f, height, -depth * 0.5f, depth * 0.5f, PropBody.Flat);

        private static PropBox OnWall(float width, float low, float high, float back, float front) =>
            new PropBox(-width * 0.5f, width * 0.5f, low, high, -back, front, PropBody.Wall);

        private static PropBox Hangs(float width, float depth, float low, float high) =>
            new PropBox(-width * 0.5f, width * 0.5f, low, high, -depth * 0.5f, depth * 0.5f, PropBody.Hanging);

        private static PropBox Covers(float width, float depth) =>
            new PropBox(-width * 0.5f, width * 0.5f, 0f, 0.03f, -depth * 0.5f, depth * 0.5f, PropBody.Cover);
    }
}
