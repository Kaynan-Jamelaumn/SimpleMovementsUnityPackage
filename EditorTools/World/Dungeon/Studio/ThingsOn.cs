#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ProceduralDungeon.EditorTools
{
    /// <summary>What lies on a prop and grows on it, for lists of the editor: which things, how many of them, what they turn out to be.</summary>
    internal static class ThingsOn
    {
        /// <summary>One kind of thing.</summary>
        internal sealed class Lot
        {
            /// <summary>What it is ("bottle", "ingredient:nightcap").</summary>
            public string Id = "";
            /// <summary>Or an item of the project.</summary>
            public ItemSO Item;
            public bool Grows;
            /// <summary>How many there are, on average.</summary>
            public float Count;
            /// <summary>On the version with the fewest, and on the one with the most.</summary>
            public int Least, Most;

            public string Name => Item != null ? Item.Name : Goods.Thing(Id)?.name ?? Goods.NameOf(Id) ?? Id;

            public Sprite Picture
            {
                get
                {
                    if (Item != null)
                        return Item.Icon;
                    return ThingPlaces.Look(Id);
                }
            }

            /// <summary>Do players get anything when they take it?</summary>
            public bool CanBeTaken => Item != null || (Goods.Choose(Goods.Thing(Id), Id, 1u, out string what, out ItemSO item) && (item != null || Goods.NameOf(what) != null));

            /// <summary>What it may turn out to be, the likeliest first ("" = it is what it is).</summary>
            public string Becomes
            {
                get
                {
                    LooseThing t = Item != null ? null : Goods.Thing(Id);
                    if (t == null)
                        return "";
                    string[] names = t.finds.Where(f => f != null && f.share > 0f).OrderByDescending(f => f.share).Select(f => GameItems.NameOf(f.item, f.id)).Where(n => n != null).Distinct().ToArray();
                    return names.Length == 1 && names[0] == Name ? "" : string.Join(", ", names);
                }
            }

            /// <summary>What one of it is worth and weighs, on average over what it may turn out to be.</summary>
            public (float price, float weight) Worth()
            {
                if (Item != null)
                    return (Item.Price, Item.Weight);
                LooseThing t = Goods.Thing(Id);
                if (t == null || t.finds.Count == 0)
                    return Of(null, Id);
                float price = 0f, weight = 0f, sum = 0f;
                foreach (Find f in t.finds)
                {
                    if (f == null || f.share <= 0f)
                        continue;
                    (float p, float w) = Of(f.item, f.id);
                    price += p * f.share;
                    weight += w * f.share;
                    sum += f.share;
                }
                return sum > 0f ? (price / sum, weight / sum) : (0f, 0f);

                static (float, float) Of(ItemSO item, string id)
                {
                    if (item == null && Goods.IsMoney(id))
                        return (Goods.MoneyWorth(id, 1), 0f);
                    if (item == null)
                        item = Goods.Item(id);
                    return item != null ? (item.Price, item.Weight) : (0f, 0f);
                }
            }
        }

        private static readonly Dictionary<DungeonPrimitive, List<Lot>> models = new Dictionary<DungeonPrimitive, List<Lot>>();
        private static readonly List<Lot> none = new List<Lot>();

        /// <summary>What is on a built-in model.</summary>
        public static IReadOnlyList<Lot> Model(DungeonPrimitive kind)
        {
            if (models.TryGetValue(kind, out List<Lot> known))
                return known;
            if (!PropModels.TryGet(kind, out PropModels.Model m))
                return none;
            return models[kind] = Sum(Enumerable.Range(0, m.Versions).Select(v =>
                m.Design(PropPalette.Of(DungeonType.Classic), v, m.Sized ? 4.5f : 0f).Things.Select(t => (t.Id, (ItemSO)null, t.Grows))));
        }

        /// <summary>What is on prefabs that have a <see cref="LooseThings"/> (each of them is one version).</summary>
        public static IReadOnlyList<Lot> Prefabs(IEnumerable<GameObject> prefabs) => Sum(prefabs.Where(g => g != null).Select(g =>
            g.GetComponentsInChildren<LooseThings>(true).Where(l => l.CanBeTaken).SelectMany(l => l.Places).Where(p => p.item != null || !string.IsNullOrWhiteSpace(p.thing)).Select(p => (p.item != null ? "" : p.thing, p.item, p.grows))));

        private static List<Lot> Sum(IEnumerable<IEnumerable<(string id, ItemSO item, bool grows)>> versions)
        {
            var all = new List<(Lot lot, List<int> counts)>();
            int n = 0;
            foreach (IEnumerable<(string id, ItemSO item, bool grows)> version in versions)
            {
                foreach ((string id, ItemSO item, bool grows) in version)
                {
                    int at = all.FindIndex(a => a.lot.Id == id && a.lot.Item == item && a.lot.Grows == grows);
                    if (at < 0)
                    {
                        at = all.Count;
                        all.Add((new Lot { Id = id, Item = item, Grows = grows }, new List<int>()));
                    }
                    while (all[at].counts.Count <= n)
                        all[at].counts.Add(0);
                    all[at].counts[n]++;
                }
                n++;
            }
            foreach ((Lot lot, List<int> counts) in all)
            {
                lot.Most = counts.Max();
                lot.Least = counts.Count < n ? 0 : counts.Min();
                lot.Count = counts.Sum() / (float)Mathf.Max(1, n);
            }
            return all.Select(a => a.lot).OrderByDescending(l => l.Count).ToList();
        }

        /// <summary>
        /// Draws them one below the other, each with its picture and with what it may turn out to be. A click on one shows it among the
        /// Everyday Things (an item of the project: the item). <paramref name="count"/> says how many there are.
        /// </summary>
        public static void Draw(IReadOnlyList<Lot> lots, Func<Lot, string> count = null, int most = 0)
        {
            int n = most > 0 && lots.Count > most + 1 ? most : lots.Count;
            for (int i = 0; i < n; i++)
                Row(EditorGUILayout.GetControlRect(false, 28f), lots[i], i, count != null ? count(lots[i]) : lots[i].Most <= 1 ? "" : lots[i].Least == lots[i].Most ? $"×{lots[i].Most}" : $"×{lots[i].Least}-{lots[i].Most}");
            if (n < lots.Count)
                SMEditorGUI.Explain($"... and {lots.Count - n} more kinds.");
        }

        public static void Row(Rect r, Lot l, int line, string count)
        {
            bool can = l.CanBeTaken;
            SMEditorGUI.Paint(r, line % 2 == 0 ? SMEditorGUI.StripeColor : Color.clear);
            var row = new SMEditorGUI.Row(new Rect(r.x + 1f, r.y, r.width - 5f, r.height));
            Rect picture = SMEditorGUI.Middle(row.Left(26f, 6f), 26f);
            if (Event.current.type == EventType.Repaint)
                SMEditorGUI.Icon(picture, l.Picture);
            Color before = GUI.color;
            if (!can)
                GUI.color = new Color(before.r, before.g, before.b, before.a * 0.55f);
            GUI.Label(row.Right(46f, 6f), count, SMEditorGUI.MutedRight);
            string says = !can ? "stays: decoration" : l.Becomes.Length > 0 ? l.Becomes : l.Grows ? "gathered" : "";
            float name = Mathf.Min(SMEditorGUI.RowName.CalcSize(SMEditorGUI.Text(l.Name)).x + 8f, row.rest.width * (says.Length > 0 ? 0.6f : 1f));
            GUI.Label(row.Left(name), l.Name, SMEditorGUI.RowName);
            GUI.Label(row.rest, says, SMEditorGUI.MutedLine);
            GUI.color = before;
            SMEditorGUI.Tip(r, (l.Item != null ? "An item of yours." : can && l.Becomes.Length > 0 ? "It turns out to be: " + l.Becomes + "." : l.Id) + "\nClick to see it, and to change what it is.");
            bool enabled = GUI.enabled;
            GUI.enabled = true;   // (looking is always allowed)
            if (GUI.Button(r, GUIContent.none, GUIStyle.none))
            {
                if (l.Item != null)
                    SMEditorGUI.Show(l.Item);
                else
                    EverydayThingsWindow.Open(l.Id);
            }
            GUI.enabled = enabled;
        }

        // ------------------------------------------------------------------ in a dungeon

        /// <summary>What an extension (caves) puts into a dungeon, for a placement that is its own (null = it is not).</summary>
        public static readonly List<Func<DungeonProfile, Placement, IReadOnlyList<Lot>>> Extensions = new List<Func<DungeonProfile, Placement, IReadOnlyList<Lot>>>();

        /// <summary>What players can take from a prop of a dungeon.</summary>
        private static IReadOnlyList<Lot> Of(PropInfo e)
        {
            PropTake take = e.Taking != null ? e.Taking.take : PropTake.WhatLiesOnIt;
            if (take == PropTake.Nothing)
                return none;
            if (take == PropTake.TheWholeProp)
            {
                Find first = e.Taking.finds.FirstOrDefault(f => f != null && f.share > 0f);
                return first == null ? none : new List<Lot> { new Lot { Id = first.id ?? "", Item = first.item, Grows = e.Taking.grows, Count = 1f, Least = 1, Most = 1 } };
            }
            return e.HasPrefab ? Prefabs(e.Variants.Length > 0 ? e.Variants : new[] { e.Prefab }) : Model(e.Placeholder);
        }

        /// <summary>Everything there is to take in a dungeon, the most frequent first.</summary>
        public static List<Lot> In(DungeonProfile profile, DungeonLayout layout, CompiledProfile compiled)
        {
            var all = new Dictionary<(string, ItemSO, bool), Lot>();
            var known = new Dictionary<int, IReadOnlyList<Lot>>();
            foreach (Placement p in layout.Placements)
            {
                IReadOnlyList<Lot> lots = null;
                foreach (Func<DungeonProfile, Placement, IReadOnlyList<Lot>> more in Extensions)
                    lots ??= more(profile, p);
                if (lots == null && p.Table == PlacementTable.Props && p.Entry >= 0 && p.Entry < compiled.Props.Count && !known.TryGetValue(p.Entry, out lots))
                    known[p.Entry] = lots = Of(compiled.Props[p.Entry]);
                if (lots == null)
                    continue;
                foreach (Lot l in lots)
                {
                    if (!all.TryGetValue((l.Id, l.Item, l.Grows), out Lot sum))
                        all[(l.Id, l.Item, l.Grows)] = sum = new Lot { Id = l.Id, Item = l.Item, Grows = l.Grows };
                    sum.Count += l.Count;
                }
            }
            return all.Values.OrderByDescending(l => l.Count).ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>A list of what there is to take in the dungeon on the map.</summary>
    internal sealed class ThingsHere
    {
        private List<ThingsOn.Lot> all;
        private float price, weight;
        private (DungeonProfile, int, bool, bool) madeFor;
        private string search = "";
        private readonly UnityEditor.IMGUI.Controls.SearchField field = new UnityEditor.IMGUI.Controls.SearchField();

        /// <summary>Draws it (<paramref name="tried"/> = the dungeon on the map).</summary>
        public void Draw(DungeonProfile profile, TestDungeon tried)
        {
            if (tried == null || tried.Layout == null || tried.Compiled == null)
            {
                SMEditorGUI.Explain(tried != null && tried.Problem != null ? "These settings make no dungeon to look in." : "Making a dungeon to look in...");
                return;
            }
            DungeonThingSettings rules = profile.things ?? new DungeonThingSettings();
            bool Can(ThingsOn.Lot l) => (l.Grows ? rules.canBeGathered : rules.canBeTaken) && l.CanBeTaken;
            // (Only between two passes: what a pass shows must stay as it was laid out.)
            var now = (profile, tried.Version, rules.canBeTaken, rules.canBeGathered);
            if (all == null || !madeFor.Equals(now) && Event.current.type == EventType.Layout)
            {
                madeFor = now;
                all = ThingsOn.In(profile, tried.Layout, tried.Compiled);
                price = weight = 0f;
                foreach (ThingsOn.Lot l in all.Where(Can))
                {
                    (float p, float w) = l.Worth();
                    price += p * l.Count * (l.Id.EndsWith("_coins", StringComparison.Ordinal) ? rules.coins : 1f);
                    weight += w * l.Count;
                }
            }
            float things = 0f, plants = 0f, coins = 0f;
            foreach (ThingsOn.Lot l in all)
            {
                if (!Can(l))
                    continue;
                if (l.Grows)
                    plants += l.Count;
                else
                    things += l.Count;
                if (l.Id.EndsWith("_coins", StringComparison.Ordinal))
                    coins += l.Count;
            }
            float there = Mathf.Clamp01(rules.there);
            SMEditorGUI.Explain($"In the dungeon on the map there are about <b>{things * there:#,0}</b> things to take" + (coins > 0f ? $" ({coins * there:#,0} of them coins)" : "") + $" and <b>{plants * there:#,0}</b> plants to gather, of {all.Count(Can)} kinds. Together they are worth about <b>{price * there:#,0}</b> and weigh {weight * there:#,0} kg.");
            SMEditorGUI.Explain("A click on one shows what it turns out to be.");
            if (all.Count == 0)
                return;
            search = field.OnGUI(EditorGUILayout.GetControlRect(), search);
            int line = 0;
            foreach (ThingsOn.Lot l in all)
            {
                if (search.Length > 0 && l.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 && l.Becomes.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                float n = l.Count * there;
                ThingsOn.Row(EditorGUILayout.GetControlRect(false, 28f), l, line++, n < 0.95f ? "<1" : $"{n:#,0}");
            }
            if (line == 0)
                SMEditorGUI.Explain("Nothing is called that.");
        }
    }
}
#endif
