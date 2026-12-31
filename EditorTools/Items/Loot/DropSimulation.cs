#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>What comes out of a drop table, found by rolling it a few thousand times.</summary>
public sealed class DropSimulation
{
    /// <summary>One item: in which share of the drops it is, how many on average in those, and the least and most seen.</summary>
    public struct Line
    {
        public ItemSO item;
        public float share, average;
        public int least, most;
    }

    public readonly int tier, runs;
    /// <summary>The share of the drops that gave nothing.</summary>
    public readonly float empty;
    /// <summary>How many different items a drop has, and what it is worth, on average.</summary>
    public readonly float kinds, worth;
    /// <summary>Every item that came out, the most frequent first.</summary>
    public readonly List<Line> lines = new List<Line>();

    public DropSimulation(ItemDropTable table, int tier, int runs = 3000, int seed = 12345)
    {
        this.tier = tier;
        this.runs = Mathf.Max(1, runs);
        var rng = new System.Random(seed);
        var seen = new Dictionary<ItemSO, Line>();
        var drop = new List<ItemStack>();
        ItemDropManager m = ItemDropManager.Instance;
        int nothing = 0;
        long all = 0;
        double value = 0d;
        for (int r = 0; r < this.runs; r++)
        {
            drop.Clear();
            table.Roll(tier, rng, drop, m.dropChanceMultiplier, m.quantityMultiplier);
            if (drop.Count == 0)
                nothing++;
            all += drop.Count;
            foreach (ItemStack s in drop)
            {
                if (!seen.TryGetValue(s.item, out Line l))
                    l = new Line { item = s.item, least = int.MaxValue };
                l.share++;
                l.average += s.quantity;
                l.least = Mathf.Min(l.least, s.quantity);
                l.most = Mathf.Max(l.most, s.quantity);
                seen[s.item] = l;
                value += (double)s.item.Price * s.quantity;
            }
        }
        empty = nothing / (float)this.runs;
        kinds = all / (float)this.runs;
        worth = (float)(value / this.runs);
        foreach (Line l in seen.Values)
            lines.Add(new Line { item = l.item, share = l.share / this.runs, average = l.average / l.share, least = l.least, most = l.most });
        lines.Sort((a, b) => b.share != a.share ? b.share.CompareTo(a.share) : string.CompareOrdinal(a.item.Name, b.item.Name));
    }

    /// <summary>The share of the drops this item is in.</summary>
    public float ShareOf(ItemSO item)
    {
        foreach (Line l in lines)
            if (l.item == item)
                return l.share;
        return 0f;
    }

    /// <summary>A number that changes when a table, or one it rolls as a group, does.</summary>
    public static int Stamp(ItemDropTable table, int depth = 0)
    {
        if (table == null || depth > 8)
            return 0;
        unchecked
        {
            int h = 17;
            void Add(float v) => h = h * 31 + v.GetHashCode();
            void Entry(ItemDropEntry d)
            {
                h = h * 31 + (d?.item == null ? 0 : d.item.GetHashCode());
                if (d == null)
                    return;
                Add(d.weight);
                Add(d.chance);
                Add(d.quantity.min);
                Add(d.quantity.max);
                Add(d.quantityPerTier);
                Add(d.minTier);
                Add(d.maxTier);
            }
            foreach (ItemDropEntry d in table.guaranteed)
                Entry(d);
            Add(table.rolls.min);
            Add(table.rolls.max);
            Add(table.extraRollsPerTier);
            Add(table.nothingChance);
            Add(table.uniquePicks ? 1f : 0f);
            foreach (ItemDropEntry d in table.pool)
                Entry(d);
            foreach (ItemDropGroup g in table.groups)
            {
                h = h * 31 + (g == null ? 0 : Stamp(g.table, depth + 1));
                if (g == null)
                    continue;
                Add(g.weight);
                Add(g.minTier);
                Add(g.maxTier);
            }
            ItemDropManager m = ItemDropManager.Instance;
            Add(m.dropChanceMultiplier);
            Add(m.quantityMultiplier);
            Add(m.blockedItems != null ? m.blockedItems.Count : 0);
            return h;
        }
    }

    /// <summary>A table in a few words: "always 1 item, then 1-3 of 14, 20 % of them empty".</summary>
    public static string Describe(ItemDropTable t)
    {
        if (t == null)
            return "nothing";
        int always = t.guaranteed.Count(d => d?.item != null), items = t.pool.Count(d => d?.item != null), groups = t.groups.Count(g => g?.table != null);
        var parts = new List<string>();
        if (always > 0)
            parts.Add($"always {always} item{(always == 1 ? "" : "s")}");
        if (items + groups > 0)
        {
            string of = items > 0 ? $"{items} item{(items == 1 ? "" : "s")}" : "";
            if (groups > 0)
                of += $"{(items > 0 ? " and " : "")}{groups} table{(groups == 1 ? "" : "s")}";
            parts.Add($"{(always > 0 ? "then " : "")}{t.rolls} of {of}{(t.nothingChance > 0f ? $", {SMEditorGUI.Percent(t.nothingChance)} of them empty" : "")}");
        }
        if (t.playersChance > 0f && LootEditors.PlayersDo)
            parts.Add($"{SMEditorGUI.Percent(t.playersChance)} a player's piece{(parts.Count > 0 ? " on top" : "")}");
        return parts.Count > 0 ? string.Join(", ", parts) : "empty: it never drops anything";
    }

    /// <summary>
    /// Everything in the project that uses a table: the manager's defaults, tables that roll it as a group, dungeon loot and
    /// prop tables; with <paramref name="prefabs"/> also the prefabs that name it (slow in a large project).
    /// </summary>
    public static List<(Object asset, string how)> UsesOf(ItemDropTable table, bool prefabs)
    {
        var uses = new List<(Object, string)>();
        ItemDropManager m = ItemDropManager.Instance;
        void Default(ItemDropTable t, string how)
        {
            if (t == table)
                uses.Add((m, how));
        }
        Default(m.chestTable, "chests without a table of their own");
        Default(m.breakableTable, "urns, barrels and crates without a table of their own");
        Default(m.mobTable, "mobs");
        Default(m.eliteTable, "elites");
        Default(m.bossTable, "bosses");
        foreach (ItemDropTable t in SMEditorGUI.All<ItemDropTable>())
            if (t.groups.Exists(g => g != null && g.table == table))
                uses.Add((t, "one of its groups"));
        foreach (ProceduralDungeon.DungeonLootTable t in SMEditorGUI.All<ProceduralDungeon.DungeonLootTable>())
            foreach (string name in t.entries.Where(e => e != null && e.dropTable == table).Select(e => e.name))
                uses.Add((t, $"\"{name}\""));
        foreach (ProceduralDungeon.DungeonPropTable t in SMEditorGUI.All<ProceduralDungeon.DungeonPropTable>())
            foreach (string name in t.entries.Where(e => e != null && e.dropTable == table).Select(e => e.name))
                uses.Add((t, $"\"{name}\""));
        if (!prefabs)
            return uses;
        string path = AssetDatabase.GetAssetPath(table);
        string[] guids = AssetDatabase.FindAssets("t:Prefab");
        try
        {
            for (int i = 0; i < guids.Length; i++)
            {
                if (i % 50 == 0 && EditorUtility.DisplayCancelableProgressBar("Who drops this?", $"Prefab {i} of {guids.Length}", i / (float)guids.Length))
                    break;
                string prefab = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (System.Array.IndexOf(AssetDatabase.GetDependencies(prefab, false), path) >= 0)
                    uses.Add((AssetDatabase.LoadAssetAtPath<GameObject>(prefab), "prefab"));
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        return uses;
    }
}
#endif
