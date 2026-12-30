#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using Kind = ProceduralDungeon.DungeonPrimitive;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>
    /// What a prefab probably is, by its name and its size - so that a barrel dropped on a prop table stands in the corners and
    /// breaks like the built-in one, without filling in a form.
    /// </summary>
    public static class PropGuess
    {
        /// <summary>Other words for the built-in models.</summary>
        private static readonly Dictionary<string, Kind> words = new Dictionary<string, Kind>
        {
            ["bookcase"] = Kind.Bookshelf, ["bookshelves"] = Kind.Bookshelf, ["bookrack"] = Kind.Bookshelf, ["library"] = Kind.Bookshelf,
            ["shelf"] = Kind.StorageShelf, ["shelves"] = Kind.StorageShelf, ["shelving"] = Kind.StorageShelf, ["scrolls"] = Kind.ScrollRack,
            ["books"] = Kind.TableBooks, ["book"] = Kind.TableBooks, ["scroll"] = Kind.MapsAndRolls, ["papers"] = Kind.LoosePapers, ["paper"] = Kind.LoosePapers,
            ["box"] = Kind.Crate, ["cask"] = Kind.Barrel, ["keg"] = Kind.Barrel, ["coffer"] = Kind.Chest, ["strongbox"] = Kind.Chest, ["sack"] = Kind.Sacks, ["bag"] = Kind.Sacks, ["bags"] = Kind.Sacks,
            ["basket"] = Kind.Baskets, ["pot"] = Kind.Pots, ["vase"] = Kind.Urn, ["jar"] = Kind.Urn, ["jug"] = Kind.Urn, ["amphora"] = Kind.Amphorae, ["pail"] = Kind.Bucket,
            ["sconce"] = Kind.WallSconce, ["lamp"] = Kind.Lantern, ["candle"] = Kind.Candles, ["candelabra"] = Kind.Candelabrum, ["firebowl"] = Kind.Brazier, ["bonfire"] = Kind.Campfire, ["firepit"] = Kind.Campfire,
            ["fireplace"] = Kind.Hearth, ["oven"] = Kind.Stove, ["kettle"] = Kind.Cauldron,
            ["tomb"] = Kind.Sarcophagus, ["casket"] = Kind.Coffin, ["grave"] = Kind.Headstone, ["tombstone"] = Kind.Headstone, ["gravestone"] = Kind.Headstone, ["skeleton"] = Kind.Bones, ["bone"] = Kind.Bones,
            ["skull"] = Kind.SkullPile, ["skulls"] = Kind.SkullPile,
            ["bunk"] = Kind.Bed, ["bunkbed"] = Kind.Bed, ["mattress"] = Kind.StrawBed, ["armchair"] = Kind.Chair, ["seat"] = Kind.Chair, ["pew"] = Kind.Bench,
            ["cabinet"] = Kind.Cupboard, ["closet"] = Kind.Wardrobe, ["dresser"] = Kind.Sideboard, ["drawers"] = Kind.Sideboard, ["nightstand"] = Kind.SideTable,
            ["carpet"] = Kind.Rug, ["mat"] = Kind.Rug, ["flag"] = Kind.Banner, ["tapestry"] = Kind.Tapestry, ["curtain"] = Kind.Tapestry, ["picture"] = Kind.Painting, ["portrait"] = Kind.Painting,
            ["column"] = Kind.Pillar, ["bust"] = Kind.Statue, ["sculpture"] = Kind.Statue, ["idol"] = Kind.SerpentIdol, ["gargoyle"] = Kind.Gargoyle, ["plinth"] = Kind.StonePlinth, ["shrine"] = Kind.Altar,
            ["shield"] = Kind.WallShield, ["swords"] = Kind.WallWeapons, ["armour"] = Kind.ArmorStand, ["armor"] = Kind.ArmorStand, ["dummy"] = Kind.TrainingDummy, ["target"] = Kind.ArcheryTarget,
            ["cell"] = Kind.Cage, ["shackles"] = Kind.WallShackles, ["chains"] = Kind.WallShackles, ["gibbet"] = Kind.HangingCage,
            ["rock"] = Kind.Boulder, ["rocks"] = Kind.Rubble, ["stone"] = Kind.Boulder, ["stones"] = Kind.Rubble, ["gem"] = Kind.Crystal, ["gems"] = Kind.Crystal, ["crystals"] = Kind.CrystalCluster, ["ore"] = Kind.OreVein,
            ["tree"] = Kind.YoungTree, ["shrub"] = Kind.Bush, ["fern"] = Kind.Ferns, ["flower"] = Kind.WildFlowers, ["flowers"] = Kind.WildFlowers, ["grass"] = Kind.TallGrass, ["ivy"] = Kind.Vines, ["vine"] = Kind.Vines,
            ["mushrooms"] = Kind.Mushroom, ["toadstool"] = Kind.Mushroom, ["root"] = Kind.GiantRoot, ["roots"] = Kind.HangingRoots, ["moss"] = Kind.MossPatch, ["leaves"] = Kind.FallenLeaves, ["stump"] = Kind.TreeStump, ["log"] = Kind.FallenLog,
            ["web"] = Kind.Cobweb, ["spiderweb"] = Kind.Cobweb, ["egg"] = Kind.EggSac, ["eggs"] = Kind.EggSac, ["wagon"] = Kind.Cart, ["wheelbarrow"] = Kind.Handcart, ["boat"] = Kind.Rowboat, ["net"] = Kind.FishingNet,
            ["forge"] = Kind.Furnace, ["rope"] = Kind.RopeCoil, ["tools"] = Kind.ToolRack, ["logs"] = Kind.Firewood, ["wood"] = Kind.Firewood, ["hay"] = Kind.HayBale, ["plate"] = Kind.PlaceSetting, ["plates"] = Kind.PlaceSetting,
            ["mug"] = Kind.BottlesAndMugs, ["bottle"] = Kind.BottlesAndMugs, ["bottles"] = Kind.BottlesAndMugs, ["potion"] = Kind.PotionBottles, ["bread"] = Kind.BreadAndCheese, ["fruit"] = Kind.FruitBowl,
            ["spikes"] = Kind.SpikeTrap, ["coins"] = Kind.GoldPile, ["treasure"] = Kind.TreasureHeap, ["sign"] = Kind.Signpost, ["stall"] = Kind.MarketStall, ["mirror"] = Kind.StandingMirror, ["fence"] = Kind.Railing,
        };

        /// <summary>The words of a name: "SM_WoodenBarrel_02" is wooden, barrel.</summary>
        internal static List<string> WordsOf(string name)
        {
            var list = new List<string>();
            var word = new StringBuilder();
            void End()
            {
                if (word.Length > 1)
                    list.Add(word.ToString().ToLowerInvariant());
                word.Clear();
            }
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (!char.IsLetter(c))
                {
                    End();
                    continue;
                }
                if (char.IsUpper(c) && i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                    End();
                word.Append(c);
            }
            End();
            return list;
        }

        /// <summary>The built-in prop a name speaks of (None = none).</summary>
        public static Kind KindOf(string name)
        {
            List<string> has = WordsOf(name);
            if (has.Count == 0)
                return Kind.None;
            bool Has(string w) => has.Contains(w) || has.Contains(w + "s") || (w.EndsWith("s") && has.Contains(w.Substring(0, w.Length - 1)));
            string joined = string.Concat(has);
            Kind best = Kind.None;
            int most = 0;
            foreach (PropModels.Model m in PropModels.All)
            {
                if (m.Group == "Mechanisms" || m.Kind == Kind.PlaceholderMob || m.Kind == Kind.PlaceholderBoss)
                    continue;
                List<string> name_ = WordsOf(m.Name), kind = WordsOf(m.Kind.ToString());
                // All words of the model's name: the more there are, the surer it is. ("Book Shelf" is a bookshelf, too.)
                int score = name_.All(Has) ? name_.Count * 10 : kind.All(Has) ? kind.Count * 10 : joined.Contains(string.Concat(kind)) ? 9 : 0;
                if (score > 0 && Has(name_[name_.Count - 1]) && (has[has.Count - 1].StartsWith(name_[name_.Count - 1]) || name_[name_.Count - 1].StartsWith(has[has.Count - 1])))
                    score += 3;   // "BarrelStand": the last word says what it is
                if (score > most)
                {
                    most = score;
                    best = m.Kind;
                }
            }
            if (most >= 10)
                return best;
            for (int i = has.Count - 1; i >= 0; i--)
                if (words.TryGetValue(has[i], out Kind other))
                    return other;
            return best;
        }

        /// <summary>The item a small prefab is by its name (null = it is none, or it does something else).</summary>
        private static Find TakenAs(GameObject prefab, PropEntry e)
        {
            if (e.kind != PlacementKind.Decoration || prefab.GetComponentInChildren<LooseThings>(true) != null || prefab.GetComponentInChildren<DungeonInteractable>(true) != null ||
                prefab.GetComponentInChildren<DungeonBreakable>(true) != null || prefab.GetComponentInChildren<IInteractable>(true) != null || prefab.GetComponentInChildren<ItemPickable>(true) != null)
                return null;
            if (!ThingGuess.Of(prefab.name, out string id, out ItemSO item))
                return null;
            return item != null ? new Find("") { item = item } : Goods.Thing(id) == null || Goods.Thing(id).canBeTaken ? new Find(id) : null;
        }

        /// <summary>
        /// An entry for a prefab: placed like the built-in prop it seems to be (<paramref name="like"/> says which, null = to be
        /// guessed), or by its size when it is none of them.
        /// </summary>
        public static PropEntry EntryFor(GameObject prefab, DungeonTheme theme, Kind? like = null)
        {
            Kind kind = like ?? KindOf(prefab.name);
            PropEntry e = null;
            if (kind != Kind.None)
            {
                // The one with the fewest conditions: a barrel for any room rather than one for wine cellars.
                PropInfo model = DungeonDefaults.Props(theme).Concat(DungeonThemeProps.All()).Where(p => p.Placeholder == kind)
                    .OrderBy(p => (p.Dedicated ? 2 : 0) + (p.Modifiers != FloorModifierMask.Any ? 2 : 0) + (p.Dressing ? 1 : 0)).FirstOrDefault();
                if (model != null)
                    e = DungeonSetupMenu.ToEntry(model);
                else
                    e = new PropEntry { placeholder = kind };
                e.types = DungeonTypeMask.Any;
                e.layouts = FloorStyleMask.Any;
            }
            PropBox box = PropBox.Measure(prefab, null, kind, e?.placement ?? PropPlacement.WallAdjacent, 0f);
            Vector3 size = box.Max - box.Min;
            if (e == null)
            {
                e = new PropEntry { placeholder = Kind.None, chance = 0.6f, perArea = new IntRange(1, 1), spacing = 2.5f };
                float across = Mathf.Max(size.x, size.z);
                if (across < 0.45f && size.y < 0.5f)
                    e.placement = PropPlacement.OnFurniture;
                else if (size.y < 0.15f)
                    e.placement = PropPlacement.Anywhere;
                else if (Mathf.Min(size.x, size.z) < 0.2f && size.y > 0.3f)
                {
                    e.placement = PropPlacement.WallAdjacent;
                    e.heightOffset = size.y < 1.5f ? 1.4f : 0f;
                }
                else if (Mathf.Min(size.x, size.z) > 1.8f)
                    e.placement = PropPlacement.Center;
            }
            // Its own light, its own height: what the stand-in needed is not for it.
            e.name = NameOf(prefab.name);
            e.prefab = prefab;
            if (e.topHeight > 0f || (PropModels.TryGet(kind, out PropModels.Model m) && m.Top > 0f))
                e.topHeight = TopOf(prefab);
            PieceFit.PutOnTheFloor(e);
            // A mug, an apple, a candlestick by itself: players can take it along.
            if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < 0.75f && TakenAs(prefab, e) is Find find)
                e.taking = new PropTaking { take = PropTake.TheWholeProp, finds = new List<Find> { find }, grows = LooseThingsEditor.Grows(find.id) };
            return e;
        }

        /// <summary>"SM_WoodenBarrel_02" is a Wooden Barrel.</summary>
        internal static string NameOf(string asset)
        {
            List<string> parts = ObjectNames.NicifyVariableName(asset.Replace('_', ' ').Replace('-', ' ')).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            while (parts.Count > 1 && Array.IndexOf(new[] { "sm", "pf", "p", "prefab", "prop" }, parts[0].ToLowerInvariant()) >= 0)
                parts.RemoveAt(0);
            while (parts.Count > 1 && parts[parts.Count - 1].All(char.IsDigit))
                parts.RemoveAt(parts.Count - 1);
            return parts.Count > 0 ? string.Join(" ", parts) : asset;
        }

        // ------------------------------------------------------------------ the free top of a piece of furniture

        /// <summary>
        /// How high above its pivot a prefab has a top that small things may stand on (metres, 0 = none): what most of the middle of
        /// it looks like from above - a table's board, not the frame of a chair's back.
        /// </summary>
        public static float TopOf(GameObject prefab)
        {
            var triangles = new List<Vector3>();
            foreach (MeshFilter f in prefab.GetComponentsInChildren<MeshFilter>())
                if (f.sharedMesh != null && f.TryGetComponent(out MeshRenderer r) && r.enabled)
                    Collect(f.sharedMesh, Placed(f.transform, prefab.transform), triangles);
            if (triangles.Count == 0)
                return 0f;
            var bounds = new Bounds(triangles[0], Vector3.zero);
            foreach (Vector3 v in triangles)
                bounds.Encapsulate(v);

            // Looked at from above in a grid over its middle.
            const int Across = 15;
            var tops = new float[Across * Across];
            for (int i = 0; i < tops.Length; i++)
                tops[i] = float.NegativeInfinity;
            float x0 = bounds.center.x - bounds.extents.x * 0.8f, z0 = bounds.center.z - bounds.extents.z * 0.8f;
            float dx = bounds.extents.x * 1.6f / (Across - 1), dz = bounds.extents.z * 1.6f / (Across - 1);
            if (dx <= 0f || dz <= 0f)
                return 0f;
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                Vector3 a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                float area = (b.x - a.x) * (c.z - a.z) - (b.z - a.z) * (c.x - a.x);
                if (Mathf.Abs(area) < 1e-9f)
                    continue;
                int i0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - x0) / dx)), i1 = Mathf.Min(Across - 1, Mathf.FloorToInt((Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - x0) / dx));
                int j0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.z, Mathf.Min(b.z, c.z)) - z0) / dz)), j1 = Mathf.Min(Across - 1, Mathf.FloorToInt((Mathf.Max(a.z, Mathf.Max(b.z, c.z)) - z0) / dz));
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        float x = x0 + i * dx, z = z0 + j * dz;
                        float u = ((b.x - x) * (c.z - z) - (b.z - z) * (c.x - x)) / area, v = ((c.x - x) * (a.z - z) - (c.z - z) * (a.x - x)) / area, w = 1f - u - v;
                        if (u >= -0.001f && v >= -0.001f && w >= -0.001f)
                            tops[j * Across + i] = Mathf.Max(tops[j * Across + i], a.y * u + b.y * v + c.y * w);
                    }
            }
            // The height that most of the grid shares.
            float best = 0f;
            int most = 0;
            foreach (float top in tops)
            {
                if (float.IsNegativeInfinity(top))
                    continue;
                int same = tops.Count(o => Mathf.Abs(o - top) < 0.03f);
                if (same <= most)
                    continue;
                most = same;
                best = top;
            }
            return most >= tops.Length * 0.4f && best > 0.15f ? Mathf.Round(best * 100f) / 100f : 0f;
        }

        /// <summary>A child's place in the prefab (whose own position does not count, its scale does).</summary>
        internal static Matrix4x4 Placed(Transform t, Transform root)
        {
            Matrix4x4 m = Matrix4x4.identity;
            for (; t != root && t != null; t = t.parent)
                m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
            return Matrix4x4.Scale(root.localScale) * m;
        }

        /// <summary>Adds the corners of a mesh's triangles, three for each.</summary>
        internal static void Collect(Mesh mesh, Matrix4x4 at, List<Vector3> into)
        {
            // (Also reads meshes that are imported without Read/Write.)
            using (Mesh.MeshDataArray all = MeshUtility.AcquireReadOnlyMeshData(mesh))
            {
                Mesh.MeshData data = all[0];
                using (var points = new NativeArray<Vector3>(data.vertexCount, Allocator.Temp))
                {
                    data.GetVertices(points);
                    for (int s = 0; s < data.subMeshCount; s++)
                    {
                        UnityEngine.Rendering.SubMeshDescriptor part = data.GetSubMesh(s);
                        if (part.topology != MeshTopology.Triangles)
                            continue;
                        using (var corners = new NativeArray<int>(part.indexCount, Allocator.Temp))
                        {
                            data.GetIndices(corners, s);
                            for (int i = 0; i < corners.Length; i++)
                                into.Add(at.MultiplyPoint3x4(points[corners[i]]));
                        }
                    }
                }
            }
        }
    }
}
#endif
