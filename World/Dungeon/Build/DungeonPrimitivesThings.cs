using System.Collections.Generic;
using UnityEngine;

namespace ProceduralDungeon
{
    /// <summary>
    /// What lies loose on the built-in props, for players to take (see <see cref="PropDesign.Things"/> and <see cref="LooseThings"/>).
    /// </summary>
    public sealed partial class DungeonPrimitives
    {
        // More boxes to aim at than this are too many: things near each other share one.
        private const int MostAims = 6;

        /// <summary>
        /// Makes what lies loose on a prop something players can take. The prop's own use comes first: beside a chest's, a shrine's or a
        /// shelf's component they are on an object of their own ("Things").
        /// </summary>
        private void GiveThings(GameObject root, PropDesign d, List<GameObject> lights)
        {
            bool any = false;
            foreach (PropThing t in d.Things)
            {
                LooseThing kind = Goods.Thing(t.Id);
                any |= kind == null || kind.canBeTaken;
            }
            if (!any || !root.TryGetComponent(out MeshFilter model))
                return;
            bool busy = root.GetComponent<Interactable>() != null || root.GetComponent<IInteractable>() != null;
            GameObject on = root;
            if (busy)
            {
                on = new GameObject("Things") { layer = root.layer };
                on.transform.SetParent(root.transform, false);
            }
            var places = new List<LooseThings.Place>();
            var boxes = new List<Bounds>();
            foreach (PropThing t in d.Things)
            {
                places.Add(new LooseThings.Place { thing = t.Id, count = t.Count, grows = t.Grows, piece = t.Piece });
                LooseThing kind = Goods.Thing(t.Id);
                if (kind != null && !kind.canBeTaken)
                    continue;
                Bounds b = t.Piece.bounds;
                b.Expand(0.03f);
                if (busy)
                    b = OutOf(b, d.Solid);
                else if (Inside(b, d.Solid))
                    continue;   // the prop's own box is aimed at
                boxes.Add(b);
            }
            Join(boxes);
            var aims = new List<Collider>();
            foreach (Bounds b in boxes)
            {
                var box = on.AddComponent<BoxCollider>();
                box.isTrigger = true;
                box.center = b.center;
                box.size = b.size;
                aims.Add(box);
            }
            var glows = new List<LooseThings.Glow>();
            for (int l = 0; l < d.Lights.Count && l < lights.Count; l++)
                if (d.Lights[l].Shares != null)
                    glows.Add(new LooseThings.Glow { light = lights[l], shares = new List<float>(d.Lights[l].Shares) });
            // (The boxes of the design are the first colliders its object got, in their order.)
            var blocks = new List<LooseThings.Block>();
            if (d.Blocks.Count > 0)
            {
                BoxCollider[] solid = root.GetComponents<BoxCollider>();
                foreach (PropBlock b in d.Blocks)
                    if (b.Solid < solid.Length)
                        blocks.Add(new LooseThings.Block { collider = solid[b.Solid], things = new List<int>(b.Things) });
            }
            on.AddComponent<LooseThings>().Build(places, model, d.Mesh.UsedFinishes(), glows, aims, blocks);
        }

        private static bool Inside(Bounds b, List<Bounds> solid)
        {
            foreach (Bounds s in solid)
                if (s.Contains(b.min) && s.Contains(b.max))
                    return true;
            return false;
        }

        /// <summary>A box that reaches out of the solid ones it stands in, where their side is near: a bottle in a cupboard is aimed at through its front.</summary>
        private static Bounds OutOf(Bounds b, List<Bounds> solid)
        {
            const float near = 0.36f, over = 0.02f;
            Bounds r = b;
            foreach (Bounds s in solid)
            {
                if (!s.Intersects(b))
                    continue;
                Vector3 low = r.min, high = r.max;
                for (int a = 0; a < 3; a++)
                {
                    if (s.max[a] - b.max[a] < near)
                        high[a] = Mathf.Max(high[a], s.max[a] + over);
                    if (a != 1 && b.min[a] - s.min[a] < near)
                        low[a] = Mathf.Min(low[a], s.min[a] - over);
                }
                r.SetMinMax(low, high);
            }
            return r;
        }

        /// <summary>Joins boxes that are near each other, until there are few enough of them.</summary>
        private static void Join(List<Bounds> boxes)
        {
            while (boxes.Count > 1)
            {
                int first = -1, second = -1;
                float least = float.MaxValue;
                for (int i = 0; i < boxes.Count; i++)
                    for (int k = i + 1; k < boxes.Count; k++)
                    {
                        Bounds both = boxes[i];
                        both.Encapsulate(boxes[k]);
                        float more = Volume(both) - Volume(boxes[i]) - Volume(boxes[k]);
                        if (more >= least)
                            continue;
                        least = more;
                        first = i;
                        second = k;
                    }
                // (As long as little is added that is not one of the things.)
                if (boxes.Count <= MostAims && least > 0.004f)
                    return;
                Bounds joined = boxes[first];
                joined.Encapsulate(boxes[second]);
                boxes[first] = joined;
                boxes.RemoveAt(second);
            }
        }

        private static float Volume(Bounds b) => b.size.x * b.size.y * b.size.z;
    }
}
