#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>Makes the assets a dungeon consists of, each beside its profile and named after it.</summary>
    internal static class DungeonParts
    {
        /// <summary>Where a new asset that belongs to a profile goes: "[folder of the profile]/[name].asset".</summary>
        public static string PathFor(DungeonProfile of, string name)
        {
            string path = of != null ? AssetDatabase.GetAssetPath(of) : null;
            string folder = string.IsNullOrEmpty(path) ? SMAssetsEditor.Folder(SMAssets.Dungeons) : path.Substring(0, path.LastIndexOf('/'));
            return AssetDatabase.GenerateUniqueAssetPath($"{folder}/{SMAssetsEditor.CleanFileName(name)}.asset");
        }

        private static T Make<T>(DungeonProfile of, string name, Action<T> fill) where T : ScriptableObject
        {
            var made = ScriptableObject.CreateInstance<T>();
            fill?.Invoke(made);
            AssetDatabase.CreateAsset(made, PathFor(of, $"{(of != null ? of.name : "Dungeon")} {name}"));
            return made;
        }

        /// <summary>A theme with the colours, lights and air of the profile's kind of dungeon.</summary>
        public static DungeonTheme Look(DungeonProfile of) => Make<DungeonTheme>(of, "Look", t =>
        {
            DungeonType kind = DungeonTypes.Of(of);
            if (kind != DungeonType.Classic)
                DungeonTypes.ApplyTheme(t, kind);
        });

        /// <summary>A prop table with every built-in prop in it.</summary>
        public static DungeonPropTable Props(DungeonProfile of) => Make<DungeonPropTable>(of, "Props", t => DungeonSetupMenu.AddMissingProps(t, of != null ? of.theme : null));

        /// <summary>A loot table with the built-in chests in it.</summary>
        public static DungeonLootTable Chests(DungeonProfile of) => Make<DungeonLootTable>(of, "Chests", t => t.entries.AddRange(BuiltInChests()));

        /// <summary>A mob table, empty.</summary>
        public static DungeonEncounterTable Mobs(DungeonProfile of) => Make<DungeonEncounterTable>(of, "Mobs", null);

        /// <summary>A table of sounds, empty: what is left empty sounds like the kind of dungeon.</summary>
        public static DungeonSoundTable Sounds(DungeonProfile of) => Make<DungeonSoundTable>(of, "Sounds", null);

        /// <summary>A book collection like the one the project uses otherwise.</summary>
        public static BookCollectionSO Books(DungeonProfile of) => Make<BookCollectionSO>(of, "Books", b =>
        {
            if (BookCollectionSO.Default != null)
                EditorUtility.CopySerialized(BookCollectionSO.Default, b);
        });

        /// <summary>The chests a dungeon has when it is given none, as entries of a table.</summary>
        public static IEnumerable<LootEntry> BuiltInChests() => DungeonDefaults.Loot().Select(l => new LootEntry
        {
            name = l.Name, placeholder = l.Placeholder, weight = l.Weight, tier = l.Tier, progress = l.Progress,
            styles = l.Styles, placement = l.Placement, minFloor = l.MinFloor, maxFloor = l.MaxFloor,
        });
    }

    /// <summary>The pages of the <see cref="DungeonStudioWindow"/>.</summary>
    internal enum StudioPage
    {
        Overview,
        Floors,
        Rooms,
        Props,
        Chests,
        Mobs,
        Look,
        Books,
        Rules,
        Test,
        Things,
        Sound,
    }

    /// <summary>What is wrong with a dungeon, or worth knowing, and how to put it right.</summary>
    internal sealed class DungeonCheck
    {
        public string Text;
        public MessageType Type = MessageType.Warning;
        /// <summary>Where one can see to it.</summary>
        public StudioPage Page;
        /// <summary>The button that puts it right (null = there is none), and what it does.</summary>
        public string Cure, CureMeans;
        public Action Fix;

        /// <summary>Everything about a profile. <paramref name="tried"/>: a dungeon made from it (null = none was made).</summary>
        public static List<DungeonCheck> Of(DungeonProfile p, TestDungeon tried)
        {
            var all = new List<DungeonCheck>();
            void Add(MessageType type, StudioPage page, string text, string cure = null, Action fix = null, string means = null) =>
                all.Add(new DungeonCheck { Type = type, Page = page, Text = text, Cure = cure, CureMeans = means, Fix = fix == null ? null : () => SMEditorGUI.Change(p, cure, fix) });

            // What keeps dungeons from being made.
            if (p.styles == null || p.styles.Total <= 0f)
                Add(MessageType.Error, StudioPage.Floors, "No kind of floor may appear: all their weights are 0.", "Use Rooms", () => (p.styles ??= new StyleWeights()).rooms = 1f);
            if (p.sizeClasses == null || p.sizeClasses.All(s => s == null))
                Add(MessageType.Error, StudioPage.Floors, "It has no sizes: how large a small or a large dungeon is.", "Put Them Back", () => p.sizeClasses = Fresh(f => f.sizeClasses));
            if (p.rooms == null || p.rooms.sizes == null || p.rooms.sizes.All(s => s == null || s.weight <= 0f))
                Add(MessageType.Error, StudioPage.Rooms, "It has no sizes of rooms to choose from.", "Put Them Back", () => (p.rooms ??= new RoomSettings()).sizes = new RoomSettings().sizes);
            if (tried != null && tried.Problem != null && all.Count == 0)
                Add(MessageType.Error, StudioPage.Overview, "These settings make no dungeon: " + tried.Problem);

            // What cuts something off.
            if (p.ceilings != null && !p.ceilings.autoFloorSpacing)
            {
                float needed = p.TallestCeiling() + (p.caves != null ? p.caves.floorHeightAmplitude : 0f) + p.ceilings.rockBetweenFloors;
                if (p.floorSpacing < needed - 0.05f)
                    Add(MessageType.Warning, StudioPage.Floors, $"The floors are {p.floorSpacing:0.#} m apart, the highest ceilings need {needed:0.#} m: they are cut off.", "Make Room", () => p.ceilings.autoFloorSpacing = true, "Floors move as far apart as their ceilings need.");
            }
            float way = p.connections != null ? p.connections.minPassageWidth : 3f;
            if (way < 2.3f)
                Add(MessageType.Warning, StudioPage.Floors, $"Ways may be only {Mathf.Max(way, p.cellSize):0.#} m wide: tight for large mobs, and for a camera behind the player.", "Make Them 3 m", () => p.connections.minPassageWidth = 3f);
            GameObject widest = Widest(p, out float wide);
            if (widest != null && wide > way - 0.2f && way >= 2.3f)
            {
                float better = Mathf.Min(6f, Mathf.Ceil((wide + 0.4f) * 2f) / 2f);
                Add(MessageType.Warning, StudioPage.Floors, $"{widest.name} is {wide:0.#} m wide and does not fit through ways of {way:0.#} m.", better > way ? $"Make Them {better:0.#} m" : null, better > way ? () => p.connections.minPassageWidth = better : (Action)null);
            }
            if (p.population != null && p.population.arrangeFurniture && p.population.clearWay < 1f)
                Add(MessageType.Warning, StudioPage.Floors, "Furniture may stand so close that players and mobs hardly get through.", "Keep 1.8 m Free", () => p.population.clearWay = 1.8f);

            // What is missing.
            List<RoleRule> roles = p.roles ?? new List<RoleRule>();
            bool Has(Func<RoleRule, bool> what) => roles.Exists(r => r != null && r.enabled && r.maxTotal != 0 && what(r));
            if (!Has(r => true))
                Add(MessageType.Warning, StudioPage.Rooms, "It has no special rooms: no boss, no treasure, nothing but ordinary rooms.", "Add Them", () => p.roles = DungeonProfile.DefaultRoles());
            else if (!Has(r => r.role == AreaRole.Boss))
                Add(MessageType.Info, StudioPage.Rooms, "It has no boss room.", "Add One", () => p.roles.Insert(0, DungeonProfile.DefaultRoles().First(r => r.role == AreaRole.Boss)));
            DungeonEncounterTable mobs = p.population?.encounters;
            bool any = mobs != null && mobs.entries != null && mobs.entries.Exists(e => e != null && e.enabled && e.weight > 0f);
            if (mobs != null && !any)
                Add(MessageType.Warning, StudioPage.Mobs, $"There is nobody in its mob table '{mobs.name}': the dungeon has no mobs.");
            else if (!any)
                Add(MessageType.Info, StudioPage.Mobs, p.population != null && !p.population.placeholderMobs ? "It has no mobs." : "It has no mobs of yours yet: stand-ins made of simple shapes take their places.");
            else if (Has(r => r.role == AreaRole.Boss) && !mobs.entries.Exists(e => e != null && e.enabled && e.boss && e.weight > 0f))
                Add(MessageType.Warning, StudioPage.Mobs, $"None of the mobs in '{mobs.name}' is a boss: the boss room stays empty.");
            if (p.theme == null)
                Add(MessageType.Info, StudioPage.Look, "It has no look of its own yet: plain surfaces, no fog.");

            // What players take along.
            if (p.population?.props != null)
                foreach (PropEntry e in p.population.props.entries.Where(e => e != null && e.chance > 0f && e.taking != null && e.taking.take == PropTake.TheWholeProp &&
                             !e.taking.finds.Exists(f => f != null && f.share > 0f && (f.item != null || Goods.NameOf(f.id) != null || Goods.Thing(f.id) != null))).Take(3))
                    Add(MessageType.Warning, StudioPage.Props, $"'{e.name}' is to be taken along as a whole, but nobody has said which item it is.");
            foreach (string w in EverydayThingsWindow.Problems().Take(3))
                Add(MessageType.Warning, StudioPage.Things, w);

            if (tried != null && tried.Compiled != null)
                foreach (string w in tried.Compiled.Warnings.Distinct().Take(5))
                    Add(MessageType.Warning, StudioPage.Test, w);
            return all;
        }

        /// <summary>A default of a new profile.</summary>
        public static T Fresh<T>(Func<DungeonProfile, T> of)
        {
            var fresh = ScriptableObject.CreateInstance<DungeonProfile>();
            try
            {
                return of(fresh);
            }
            finally
            {
                Object.DestroyImmediate(fresh);
            }
        }

        /// <summary>The widest of the mobs, by its Nav Mesh Agent (null = none is known).</summary>
        public static GameObject Widest(DungeonProfile p, out float width)
        {
            width = 0f;
            GameObject widest = null;
            List<EncounterEntry> mobs = p.population?.encounters != null ? p.population.encounters.entries : null;
            if (mobs == null)
                return null;
            foreach (EncounterEntry e in mobs)
            {
                var agent = e != null && e.enabled && e.prefab != null ? e.prefab.GetComponentInChildren<NavMeshAgent>(true) : null;
                if (agent == null)
                    continue;
                Vector3 scale = agent.transform.lossyScale;
                float w = agent.radius * 2f * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
                if (w <= width)
                    continue;
                width = w;
                widest = e.prefab;
            }
            return widest;
        }
    }
}
#endif
