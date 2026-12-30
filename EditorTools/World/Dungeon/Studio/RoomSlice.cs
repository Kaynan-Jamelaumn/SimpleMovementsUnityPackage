#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// The floor plan of a room prefab as an architect draws it: the room cut open at the height of a chest and seen from above,
    /// exactly as large as the cells it covers. Finds its size and the openings in its walls.
    /// </summary>
    internal sealed class RoomSlice : IDisposable
    {
        /// <summary>The height it is cut at (metres), what counts as furniture, and how far below 0 a floor may be.</summary>
        private const float CutAt = 1.3f, Step = 0.35f, Below = -0.6f;
        /// <summary>Dots for each cell, unless the room is very large.</summary>
        private const int Dots = 16, Largest = 640;

        private const byte Nothing = 0, Floor = 1, Furniture = 2, Wall = 3;
        private static readonly Color32[] Colors =
        {
            new Color32(0, 0, 0, 0), new Color32(176, 168, 152, 255), new Color32(146, 133, 116, 255), new Color32(108, 92, 78, 255),
        };

        private Texture2D picture;
        private byte[] what;
        private int width, height, dots;
        private (GameObject room, Vector2Int cells, float cell, RoomTemplate.Pivot pivot, Vector3 offset, Hash128 state) shown;

        /// <summary>The plan of a prefab that is placed like this in a dungeon (null = it has nothing to see).</summary>
        public Texture2D Of(GameObject room, Vector2Int cells, float cell, RoomTemplate.Pivot pivot, Vector3 offset)
        {
            var now = (room, cells, cell, pivot, offset, AssetDatabase.GetAssetDependencyHash(AssetDatabase.GetAssetPath(room)));
            if (what == null || !shown.Equals(now))
            {
                shown = now;
                Forget();
                Cut(room, cells, cell, pivot, offset);
                Paint();
            }
            return picture;
        }

        /// <summary>Its south-west corner in the prefab's own space is where a dungeon's cell begins.</summary>
        private static Vector3 Corner(Vector2Int cells, float cell, RoomTemplate.Pivot pivot) => pivot switch
        {
            RoomTemplate.Pivot.SouthWestCorner => Vector3.zero,
            RoomTemplate.Pivot.NorthWestCorner => new Vector3(0f, 0f, cells.y * cell),
            _ => new Vector3(cells.x * cell * 0.5f, 0f, cells.y * cell * 0.5f),
        };

        private void Cut(GameObject room, Vector2Int cells, float cell, RoomTemplate.Pivot pivot, Vector3 offset)
        {
            dots = Mathf.Clamp(Largest / Mathf.Max(cells.x, cells.y), 4, Dots);
            width = cells.x * dots;
            height = cells.y * dots;
            what = new byte[width * height];
            var above = new int[what.Length];
            float scale = dots / cell;
            Vector3 at = Corner(cells, cell, pivot) + offset;
            var corners = new List<Vector3>();
            foreach (MeshFilter f in Shown(room))
            {
                Matrix4x4 m = PropGuess.Placed(f.transform, room.transform);
                int up = m.determinant < 0f ? -1 : 1;
                corners.Clear();
                PropGuess.Collect(f.sharedMesh, m, corners);
                for (int t = 0; t + 2 < corners.Count; t += 3)
                    Add(ToDots(corners[t]), ToDots(corners[t + 1]), ToDots(corners[t + 2]), up, above);
            }
            // Where more surfaces look up than down above the cut, the cut goes through something solid.
            for (int i = 0; i < what.Length; i++)
                if (above[i] > 0)
                    what[i] = Wall;

            Vector3 ToDots(Vector3 p) => new Vector3((p.x + at.x) * scale, p.y + at.y, (p.z + at.z) * scale);
        }

        private void Add(Vector3 a, Vector3 b, Vector3 c, int up, int[] above)
        {
            Line(a, b, c);
            float area = (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
            if (Mathf.Abs(area) < 1e-6f)
                return;
            // (Unity's front sides run clockwise: seen from above, that is a negative area.)
            bool top = area < 0f == up > 0;
            // Not quite the middle of the dots, so the seam between two triangles is never hit twice.
            const float X = 0.5137f, Z = 0.4871f;
            int x0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - X)), x1 = Mathf.Min(width - 1, Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - X));
            int z0 = Mathf.Max(0, Mathf.CeilToInt(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - Z)), z1 = Mathf.Min(height - 1, Mathf.FloorToInt(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - Z));
            for (int j = z0; j <= z1; j++)
                for (int i = x0; i <= x1; i++)
                {
                    float x = i + X, z = j + Z;
                    float u = ((b.x - x) * (c.z - z) - (b.z - z) * (c.x - x)) / area, v = ((c.x - x) * (a.z - z) - (c.z - z) * (a.x - x)) / area, w = 1f - u - v;
                    if (u < 0f || v < 0f || w < 0f)
                        continue;
                    float y = a.y * u + b.y * v + c.y * w;
                    int k = j * width + i;
                    if (y > CutAt)
                        above[k] += top ? 1 : -1;
                    else if (top && y > Below)
                        what[k] = (byte)Mathf.Max(what[k], y > Step ? Furniture : Floor);
                }
        }

        /// <summary>The line in which the cut goes through a triangle: also walls without any thickness are seen.</summary>
        private void Line(Vector3 a, Vector3 b, Vector3 c)
        {
            int found = 0;
            Vector2 from = default, to = default;
            Side(a, b);
            Side(b, c);
            Side(c, a);
            if (found < 2)
                return;
            int steps = Mathf.CeilToInt(Mathf.Max(Mathf.Abs(to.x - from.x), Mathf.Abs(to.y - from.y))) + 1;
            for (int s = 0; s <= steps; s++)
            {
                Vector2 p = Vector2.Lerp(from, to, s / (float)steps);
                // (What stands exactly on the edge is still seen.)
                int x = Mathf.FloorToInt(p.x), z = Mathf.FloorToInt(p.y);
                x = x == width && p.x < width + 0.5f ? width - 1 : x;
                z = z == height && p.y < height + 0.5f ? height - 1 : z;
                if (x >= 0 && z >= 0 && x < width && z < height)
                    what[z * width + x] = Wall;
            }

            void Side(Vector3 p, Vector3 q)
            {
                if (p.y > CutAt == q.y > CutAt)
                    return;
                float t = (CutAt - p.y) / (q.y - p.y);
                var at = new Vector2(Mathf.Lerp(p.x, q.x, t), Mathf.Lerp(p.z, q.z, t));
                if (found++ == 0)
                    from = at;
                else
                    to = at;
            }
        }

        private void Paint()
        {
            var colors = new Color32[what.Length];
            bool any = false;
            for (int i = 0; i < what.Length; i++)
            {
                colors[i] = Colors[what[i]];
                any |= what[i] != Nothing;
            }
            if (!any)
                return;
            picture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            picture.SetPixels32(colors);
            picture.Apply(false);
        }

        /// <summary>The meshes that are seen when the prefab is placed.</summary>
        private static IEnumerable<MeshFilter> Shown(GameObject room)
        {
            foreach (MeshFilter f in room.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null)
                    continue;
                bool on = true;
                for (Transform t = f.transform; on && t != null && t != room.transform; t = t.parent)
                    on = t.gameObject.activeSelf;
                if (on)
                    yield return f;
            }
        }

        // ------------------------------------------------------------------ what is found in it

        /// <summary>
        /// The cells at its edges where it is open (offsets as in <see cref="RoomTemplate.Socket"/>). Nothing for a room that is open
        /// nearly everywhere: then somebody has to choose.
        /// </summary>
        public List<(Dir4 side, int offset)> Openings()
        {
            var found = new List<(Dir4, int)>();
            if (what == null)
                return found;
            int all = 0;
            for (int side = 0; side < 4; side++)
            {
                bool across = side % 2 == 0;
                int cells = (across ? width : height) / dots;
                all += cells;
                for (int k = 0; k < cells; k++)
                {
                    int free = 0;
                    for (int i = k * dots; i < (k + 1) * dots; i++)
                    {
                        bool open = true, floor = false;
                        for (int deep = 0; deep < dots && open; deep++)
                        {
                            int x = side == 1 ? width - 1 - deep : side == 3 ? deep : i, z = side == 0 ? height - 1 - deep : side == 2 ? deep : i;
                            byte w = what[z * width + x];
                            open = w != Wall;
                            floor |= w != Nothing;
                        }
                        free += open && floor ? 1 : 0;
                    }
                    if (free >= dots * 0.7f)
                        found.Add(((Dir4)side, k));
                }
            }
            if (found.Count > all * 0.6f)
                found.Clear();
            return found;
        }

        /// <summary>The cells a room prefab covers, and where its middle is from its pivot (metres). False when there is nothing to measure.</summary>
        public static bool Measure(GameObject room, float cell, out Vector2Int cells, out Vector2 middle)
        {
            cells = Vector2Int.one;
            middle = Vector2.zero;
            bool any = false;
            var bounds = new Bounds();
            foreach (MeshFilter f in Shown(room))
            {
                Bounds b = f.sharedMesh.bounds;
                Matrix4x4 at = PropGuess.Placed(f.transform, room.transform);
                for (int k = 0; k < 8; k++)
                {
                    Vector3 p = at.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((k & 1) == 0 ? -1f : 1f, (k & 2) == 0 ? -1f : 1f, (k & 4) == 0 ? -1f : 1f)));
                    if (any)
                        bounds.Encapsulate(p);
                    else
                        bounds = new Bounds(p, Vector3.zero);
                    any = true;
                }
            }
            if (!any)
                return false;
            // (Its outer walls may stand out a little.)
            cells = new Vector2Int(Cells(bounds.size.x), Cells(bounds.size.z));
            middle = new Vector2(Mathf.Round(bounds.center.x * 100f) / 100f, Mathf.Round(bounds.center.z * 100f) / 100f);
            return true;

            int Cells(float metres) => Mathf.Clamp(Mathf.CeilToInt(metres / cell - 0.3f), 1, RoomPlan.Most);
        }

        private void Forget()
        {
            if (picture != null)
                Object.DestroyImmediate(picture);
            picture = null;
            what = null;
        }

        public void Dispose() => Forget();
    }
}
#endif
