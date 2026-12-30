#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// A piece of the architecture a kind of dungeon has on its walls (<see cref="PropModels.Walls"/>), to look at and to make
    /// prefabs of: a plinth, a half column, a window. Its versions are those that take turns along a wall, and the heights it is
    /// made for.
    /// </summary>
    internal sealed class WallModel
    {
        /// <summary>The kind of dungeon that has it.</summary>
        public readonly DungeonType Type;
        public readonly WallPart Part;
        public readonly string Name;
        /// <summary>Where on the walls it goes (a <see cref="WallPart.Feature"/>).</summary>
        public readonly WallSpot Spot;
        /// <summary>The rooms it is for ("Library, Study"; null = all of them).</summary>
        public readonly string Rooms;
        /// <summary>Which pieces of its set they are, one for each version.</summary>
        private readonly int[] pieces;

        private static readonly Dictionary<DungeonType, WallModel[]> models = new Dictionary<DungeonType, WallModel[]>();
        private static readonly Dictionary<(DungeonType type, int look, float cell), WallSet> sets = new Dictionary<(DungeonType, int, float), WallSet>();

        private WallModel(DungeonType type, WallPiece first, int[] pieces)
        {
            Type = type;
            Part = first.Part;
            Name = first.Name;
            Spot = first.Spot;
            var rooms = new List<string>();
            foreach (AreaRole role in first.Roles ?? Array.Empty<AreaRole>())
                rooms.Add(ObjectNames.NicifyVariableName(role.ToString()));
            if (!string.IsNullOrEmpty(first.Tag))
                rooms.Add(first.Tag);
            Rooms = rooms.Count > 0 ? string.Join(", ", rooms) : null;
            this.pieces = pieces;
        }

        public int Versions => pieces.Length;
        /// <summary>The same for the same piece, now and the next time the editor runs.</summary>
        public string Key => $"{Type}/{Part}/{Name}";

        /// <summary>The architecture of a kind of dungeon, in the order it was made.</summary>
        public static WallModel[] AllOf(DungeonType type)
        {
            if (models.TryGetValue(type, out WallModel[] all))
                return all;
            List<WallPiece> of = SetOf(type, PropLook.Of(type)).Pieces;
            return models[type] = Enumerable.Range(0, of.Count).GroupBy(i => (of[i].Part, of[i].Name)).Select(g => new WallModel(type, of[g.First()], g.ToArray())).ToArray();
        }

        /// <summary>How wide the modules are that the pieces are made for: as wide as an ordinary dungeon's cells.</summary>
        public const float Module = 1.5f;

        /// <summary>
        /// The whole architecture of a kind of dungeon in the colours of a look. For a theme with modules of its own it is made as wide
        /// as those: the dungeon fits all of them to its cells.
        /// </summary>
        public static WallSet SetOf(DungeonType type, PropLook look)
        {
            var key = (type, look.Key, look.Theme != null && HasModules(look.Theme) ? Mathf.Clamp(look.Theme.moduleSize, 0.5f, 6f) : Module);
            if (sets.TryGetValue(key, out WallSet set))
                return set;
            // (Thousands of points each: only the last few looks are kept.)
            if (sets.Count >= 20)
                sets.Clear();
            return sets[key] = PropModels.Walls(look.Colors, type, key.Item3, PropPictures.DoorHeight);
        }

        /// <summary>
        /// Has a theme prefabs that are made as wide as the dungeon's cells by its Module Size? As long as it has none, the first one
        /// that comes says how wide a module is. <paramref name="but"/>: a field that does not count.
        /// </summary>
        public static bool HasModules(DungeonTheme theme, string but = null)
        {
            bool Has(string field, GameObject prefab) => prefab != null && field != but;
            // (Doors are fitted to their cell only with a Dungeon Fit on them.)
            bool Fits(string field, GameObject prefab) => Has(field, prefab) && prefab.TryGetComponent(out DungeonFit fit) && fit.mode != DungeonFit.FitMode.Fill;
            return Has("floorTile", theme.floorTile) || Has("wallSegment", theme.wallSegment) || Has("ceilingTile", theme.ceilingTile) || Has("doorFrame", theme.doorFrame) ||
                   Has("doubleDoorFrame", theme.doubleDoorFrame) || Has("pillar", theme.pillar) || Has("wallBase", theme.wallBase) || Has("wallTop", theme.wallTop) || Has("wallBand", theme.wallBand) ||
                   Fits("door", theme.door) || Fits("doubleDoor", theme.doubleDoor) || Fits("gate", theme.gate) || Fits("lockedDoor", theme.lockedDoor) || Fits("shortcutDoor", theme.shortcutDoor) ||
                   Fits("secretDoor", theme.secretDoor);
        }

        /// <summary>Is it a prefab that was made of a built-in piece, and stands where those are kept?</summary>
        public static bool IsMade(GameObject prefab) =>
            prefab != null && AssetDatabase.GetAssetPath(prefab) is string path && path.StartsWith(PropPrefabs.Folder + "/", StringComparison.Ordinal) && path.Contains("/" + BuiltInModel.Architecture);

        /// <summary>One of its versions in the colours of a look.</summary>
        public WallPiece Of(int version, PropLook look) => SetOf(Type, look).Pieces[pieces[((version % pieces.Length) + pieces.Length) % pieces.Length]];

        /// <summary>One of its versions for a picture: a crack or a stain is shown on a piece of the wall.</summary>
        public PropDesign Shown(int version, PropLook look)
        {
            WallPiece w = Of(version, look);
            if (w.Part != WallPart.Feature || w.Spot != WallSpot.Anywhere)
                return w.Design;
            const float round = 0.18f, behind = -0.005f;
            Bounds b = w.Design.Mesh.Bounds;
            float x0 = b.min.x - round, x1 = b.max.x + round, y0 = b.min.y - round, y1 = b.max.y + round;
            var d = new PropDesign(look.Colors, 1u, 0);
            d.Into.Add(w.Design.Mesh, Vector3.zero);
            d.Into.Paint(look.Colors.Wall, PaintFinish.Wall).Quad(new Vector3(x0, y0, behind), new Vector3(x1, y0, behind), new Vector3(x1, y1, behind), new Vector3(x0, y1, behind), Vector3.forward);
            return d;
        }

        /// <summary>Is it fitted to the height of its wall or doorway?</summary>
        public bool FitsItsPlace => Part == WallPart.HalfColumn || Part == WallPart.Corner || Part == WallPart.Pillar || Part == WallPart.DoorFrame || Part == WallPart.WideDoorFrame;

        /// <summary>Where it goes.</summary>
        public string Does
        {
            get
            {
                switch (Part)
                {
                    case WallPart.Foot: return "Runs along the foot of the walls.";
                    case WallPart.Band: return "Runs along the walls above the doorways.";
                    case WallPart.Top: return "Runs along the walls under the ceiling.";
                    case WallPart.HalfColumn: return "Stands at the walls between the bays of a room.";
                    case WallPart.Corner: return "Covers corners that stick out into a room.";
                    case WallPart.Pillar: return "A pillar of a hall.";
                    case WallPart.DoorFrame: return "Goes round a doorway one cell wide.";
                    case WallPart.WideDoorFrame: return "Goes round a doorway two cells wide.";
                    case WallPart.Beam: return "Lies under a level ceiling, from one half column to the one across. It is made one metre long and stretched.";
                }
                string where = Spot switch
                {
                    WallSpot.OverDoors => "Hangs on the wall above doorways",
                    WallSpot.Gables => "High up in the end walls of vaulted rooms",
                    WallSpot.Anywhere => "Here and there on the walls",
                    _ => "On the walls between half columns, above the furniture",
                };
                return where + (Rooms != null ? $" ({Rooms})." : ".");
            }
        }

        /// <summary>
        /// How far below its pivot a piece reaches that has it at its foot as a prefab: something for the middle of a bay or for the
        /// place above a door. (What hangs in a gable has its pivot in its middle, marks have it anywhere.)
        /// </summary>
        public static float FootOf(WallPiece w) => w.Part == WallPart.Feature && (w.Spot == WallSpot.Bays || w.Spot == WallSpot.OverDoors) ? w.Design.Mesh.Bounds.min.y : 0f;

        /// <summary>What a theme has to say about one of its versions to put it where the built-in one goes.</summary>
        public DungeonTheme.WallFeature Feature(int version, PropLook look, GameObject prefab)
        {
            WallPiece w = Of(version, look);
            return new DungeonTheme.WallFeature
            {
                prefab = prefab, spot = w.Spot, weight = w.Weight, chance = w.Chance, bottom = Mathf.Round((w.Bottom + FootOf(w)) * 100f) / 100f, highest = w.Highest,
                minWallHeight = Mathf.Ceil((w.Bottom + w.Design.Mesh.Bounds.max.y + w.Above) * 20f - 0.01f) / 20f,
                roles = new List<AreaRole>(w.Roles ?? Array.Empty<AreaRole>()), areaTag = w.Tag ?? "", corridors = w.Corridors,
            };
        }
    }
}
#endif
