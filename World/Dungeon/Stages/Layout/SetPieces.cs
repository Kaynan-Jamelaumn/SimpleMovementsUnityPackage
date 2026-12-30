using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// Painted rooms (<see cref="RoomTemplate"/>) that need their place before a floor is filled: the hall of a rule that
    /// always gets a room at the end of the main path - the boss's. It goes in front of the way out, which then only leads
    /// through it, and the layout puts its rooms around it. Every other painted room is fitted into what the layout made
    /// (see <see cref="RolesStage"/>).
    /// </summary>
    public static class SetPieces
    {
        /// <summary>The cells between a hall and the way out: the fewest, the most, and the best number.</summary>
        private const int Nearest = 2, Farthest = 9, Best = 3;

        /// <summary>Layouts that build around a room that is already there (the others have a place of their own for the boss).</summary>
        private static bool Suits(FloorStyle style)
        {
            switch (style)
            {
                case FloorStyle.Rooms:
                case FloorStyle.Bsp:
                case FloorStyle.Caverns:
                case FloorStyle.Hybrid:
                case FloorStyle.GridMaze:
                case FloorStyle.Citadel:
                case FloorStyle.Catacombs:
                    return true;
                default:
                    return false;
            }
        }

        public static void Reserve(DungeonContext ctx, FloorLayout floor)
        {
            if (!Suits(floor.Spec.Style) || floor.DepartureCell < 0)
                return;
            int leaving = floor.Grid.Area[floor.DepartureCell];
            if (leaving < 0 || leaving == floor.Grid.Area[floor.ArrivalCell])
                return;
            foreach (RoleRuleInfo rule in ctx.Profile.Roles)
            {
                if (!rule.Required || rule.Templates.Length == 0 || rule.Placement != RolePlacement.EndOfMainPath || !IsFor(rule, floor, ctx.Layout.Floors.Count))
                    continue;
                if (Place(ctx, floor, rule, floor.Areas[leaving]))
                    return;
            }
        }

        /// <summary>Does the rule give this floor a room? (A rule with a total uses it up on the first floors it may be on.)</summary>
        private static bool IsFor(RoleRuleInfo rule, FloorLayout floor, int floors)
        {
            if (rule.LastFloorOnly)
                return floor.Index == floors - 1;
            if (floor.Index < rule.MinFloor || (rule.MaxFloor >= 0 && floor.Index > rule.MaxFloor))
                return false;
            return rule.MaxTotal < 0 || floor.Index - Mathf.Max(0, rule.MinFloor) < rule.MaxTotal;
        }

        private static bool Place(DungeonContext ctx, FloorLayout floor, RoleRuleInfo rule, Area leaving)
        {
            DungeonRandom rng = ctx.Random("SetPieces", floor.Index);
            var templates = new List<TemplateInfo>();
            var weights = new List<float>();
            foreach (int i in rule.Templates)
            {
                templates.Add(ctx.Profile.Templates[i]);
                weights.Add(StyleOf(ctx.Profile.Templates[i], rule, out _) ? ctx.Profile.Templates[i].Weight : 0f);
            }
            bool[] allowed = LayoutUtil.FootprintMask(floor);
            while (true)
            {
                int pick = rng.WeightedIndex(weights);
                if (pick < 0)
                    return false;
                TemplateInfo t = templates[pick];
                weights[pick] = 0f;
                StyleOf(t, rule, out ZoneStyle style);
                if (!FindPlace(floor, t, leaving, allowed, rng, out Vector2Int at))
                    continue;
                Area hall = TemplateStamp.Stamp(floor, t, at.x, at.y, style);
                hall.Hint = rule.Role;
                hall.Role = AreaRole.None;   // (the rule gives it, with everything that comes with it)
                floor.PresetConnections.Add(new Vector2Int(hall.Id, leaving.Id));
                leaving.Sealed = true;
                return true;
            }
        }

        private static bool StyleOf(TemplateInfo t, RoleRuleInfo rule, out ZoneStyle style)
        {
            style = ZoneStyle.Built;
            if (t.Styles.Contains(style) && rule.Styles.Contains(style))
                return true;
            style = ZoneStyle.Cavern;
            return t.Styles.Contains(style) && rule.Styles.Contains(style);
        }

        /// <summary>
        /// A place in the rock near the way out, with room for passages around it: close by, and rather on the side the
        /// players come from.
        /// </summary>
        private static bool FindPlace(FloorLayout floor, TemplateInfo t, Area leaving, bool[] allowed, DungeonRandom rng, out Vector2Int at)
        {
            var plan = new ShapeMask(t.Width, t.Height) { Floor = t.Floor, Pillar = t.Pillar };
            RectInt b = leaving.Bounds;
            Vector2 from = floor.Grid.Center(floor.ArrivalCell), toArrival = (from - b.center).normalized;
            var places = new List<(float score, Vector2Int at)>();
            for (int y = b.yMin - t.Height - Farthest; y <= b.yMax + Farthest; y++)
                for (int x = b.xMin - t.Width - Farthest; x <= b.xMax + Farthest; x++)
                {
                    int gapX = Mathf.Max(b.xMin - (x + t.Width), x - b.xMax), gapY = Mathf.Max(b.yMin - (y + t.Height), y - b.yMax);
                    int gap = Mathf.Max(gapX, gapY);
                    if (gap < Nearest || gap > Farthest || (gapX > 0 && gapY > 0))
                        continue;   // (side by side, so that a straight passage joins them)
                    var middle = new Vector2(x + t.Width * 0.5f, y + t.Height * 0.5f);
                    float side = Vector2.Dot((middle - b.center).normalized, toArrival);
                    places.Add((side * 3f - Mathf.Abs(gap - Best) + rng.Value() * 2f, new Vector2Int(x, y)));
                }
            places.Sort((a, c) => a.score != c.score ? c.score.CompareTo(a.score) : a.at.y != c.at.y ? a.at.y.CompareTo(c.at.y) : a.at.x.CompareTo(c.at.x));
            for (int spacing = Best; spacing >= Nearest; spacing--)
                foreach ((float _, Vector2Int place) in places)
                    if (LayoutUtil.CanPlace(floor, plan, place.x, place.y, spacing, allowed))
                    {
                        at = place;
                        return true;
                    }
            at = default;
            return false;
        }
    }
}
