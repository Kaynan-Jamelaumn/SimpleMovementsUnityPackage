using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    public enum TileKitPiece : byte
    {
        Floor,
        Wall,
        Ceiling,
        DoorFrame,
        Pillar,
        /// <summary>One frame for a doorway two cells wide.</summary>
        DoubleDoorFrame,
    }

    /// <summary>One modular piece to place (floor-local position, yaw, scale).</summary>
    public struct TileKitItem
    {
        public TileKitPiece Piece;
        public Vector3 Position;
        public float Yaw;
        public Vector3 Scale;
        public int Cell;
        /// <summary>Door frames: the height of the doorway (a <see cref="DungeonFit"/> is fitted to it).</summary>
        public float Height;
    }

    /// <summary>
    /// Plans where a theme's modular pieces go in built areas - pure data. Every wall edge is owned by exactly one
    /// open cell (the one it faces), so walls are never doubled - which is what the old WallCollision script tried to
    /// clean up after the fact with physics queries.
    /// </summary>
    public static class TileKitPlanner
    {
        public sealed class Options
        {
            public float CellSize = 1.5f;
            public float ModuleSize = 2f;
            public float WallPrefabHeight = 4f;
            public bool ScaleWallsToCeiling = true;
            public bool Ceilings = true;
            public bool DoorFrames = true;
            /// <summary>There is a frame for doorways two cells wide (else each half gets its own).</summary>
            public bool DoubleDoorFrames;
        }

        public static List<TileKitItem> Plan(FloorLayout floor, Options o)
        {
            var items = new List<TileKitItem>();
            TileGrid g = floor.Grid;
            float cs = o.CellSize;
            float s = cs / Mathf.Max(0.01f, o.ModuleSize);

            for (int i = 0; i < g.Count; i++)
            {
                bool open = g.IsWalkable(i);
                int x = i % g.Width, y = i / g.Width;
                var center = new Vector3((x + 0.5f) * cs, 0f, (y + 0.5f) * cs);

                if (!open)
                {
                    if (g.Has(i, CellFlags.Pillar))
                    {
                        float ceiling = 0f;
                        int n = 0;
                        for (int d = 0; d < 4; d++)
                        {
                            int nb = g.Neighbor(i, d);
                            if (nb >= 0 && g.IsWalkable(nb) && !g.Has(nb, CellFlags.Organic))
                            {
                                ceiling += g.CeilingHeight[nb];
                                n++;
                            }
                        }
                        if (n > 0)
                            items.Add(new TileKitItem { Piece = TileKitPiece.Pillar, Position = center, Scale = new Vector3(s, (ceiling / n) / Mathf.Max(0.01f, o.WallPrefabHeight), s), Cell = i });
                    }
                    continue;
                }
                if (g.Has(i, CellFlags.Organic | CellFlags.Prefab))
                    continue;

                float floorH = g.FloorHeight[i], ceilH = g.CeilingHeight[i];
                items.Add(new TileKitItem { Piece = TileKitPiece.Floor, Position = center + Vector3.up * floorH, Scale = new Vector3(s, 1f, s), Cell = i });
                if (o.Ceilings && !g.Has(i, CellFlags.NoCeiling))
                    items.Add(new TileKitItem { Piece = TileKitPiece.Ceiling, Position = center + Vector3.up * ceilH, Scale = new Vector3(s, 1f, s), Cell = i });

                for (int d = 0; d < 4; d++)
                {
                    int nb = g.Neighbor(i, d);
                    var dir = (Dir4)d;
                    Vector2Int delta = dir.Delta();
                    if (nb >= 0 && g.Type[nb] != CellType.Solid)
                    {
                        // Open, shaft or prefab: no wall - but above a lower opening (a doorway, the passage into a hall)
                        // it goes on from that ceiling up to this one.
                        float above = ceilH - g.CeilingHeight[nb];
                        if (above > 0f && g.CeilingStep(i, nb))
                            items.Add(new TileKitItem
                            {
                                Piece = TileKitPiece.Wall,
                                Position = center + new Vector3(delta.x * cs * 0.5f, g.CeilingHeight[nb], delta.y * cs * 0.5f),
                                Yaw = dir.Opposite().Yaw(),
                                Scale = new Vector3(s, above / Mathf.Max(0.01f, o.WallPrefabHeight), 1f),
                                Cell = i,
                            });
                        continue;
                    }
                    float height = o.ScaleWallsToCeiling ? (ceilH - floorH) / Mathf.Max(0.01f, o.WallPrefabHeight) : 1f;
                    items.Add(new TileKitItem
                    {
                        Piece = TileKitPiece.Wall,
                        Position = center + new Vector3(delta.x * cs * 0.5f, floorH, delta.y * cs * 0.5f),
                        Yaw = dir.Opposite().Yaw(),
                        Scale = new Vector3(s, height, 1f),
                        Cell = i,
                    });
                }

                if (o.DoorFrames && g.Type[i] == CellType.Door && !g.Has(i, CellFlags.Secret))
                {
                    bool passageNS = g.IsWalkable(g.Neighbor(i, 0)) && g.IsWalkable(g.Neighbor(i, 2));
                    int twin = g.DoorTwin(i);
                    if (twin >= 0 && twin < i)
                        continue;   // (the pair has one frame)
                    if (twin >= 0)
                    {
                        var other = new Vector3((g.X(twin) + 0.5f) * cs, 0f, (g.Y(twin) + 0.5f) * cs);
                        passageNS = g.Y(twin) == y;
                        center = (center + other) * 0.5f;
                    }
                    items.Add(new TileKitItem
                    {
                        Piece = twin >= 0 && o.DoubleDoorFrames ? TileKitPiece.DoubleDoorFrame : TileKitPiece.DoorFrame,
                        Position = center + Vector3.up * floorH,
                        Yaw = passageNS ? 0f : 90f,
                        // (Without a frame made for two cells, the single one twice as wide: never a post in the middle of the way.)
                        Scale = new Vector3(twin >= 0 && !o.DoubleDoorFrames ? s * 2f : s, 1f, s),
                        Cell = i,
                        Height = ceilH - floorH,
                    });
                }
            }
            return items;
        }
    }
}
