using System.Collections.Generic;
using UnityEngine;

// The herb-sized mushrooms: fly agarics, porcini, chanterelles, morels, puffballs, shaggy ink caps, parasols and glowcaps,
// in groups or one on its own. The mushrooms are the produce, standing on the spots the species records, coming up after
// rain and ageing as they ripen. They stand straight on the ground with nothing under them: the rest of the fungus is
// underground, so the plant itself has no mesh and only its mushrooms show (none at all between flushes).
public static partial class LowPolyTreeBuilder
{
    private static void BuildFlyAgaric(Assembly tree) => MushroomGroup(tree, tree.Shape.Range(3, 6), 0.13f, 0.075f, 0.16f);

    private static void BuildPorcini(Assembly tree) => MushroomGroup(tree, tree.Shape.Range(2, 5), 0.12f, 0.085f, 0.1f);

    private static void BuildChanterelle(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // Two or three tight clusters, each fanning out from one spot.
        int clusters = rng.Range(2, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int c = 0; c < clusters; c++)
        {
            Vector3 centre = c == 0 ? Vector3.zero : Horizontal(yaw0 + c * Mathf.PI * 2f / (clusters - 1) + rng.Range(-0.4f, 0.4f)) * rng.Range(0.07f, 0.11f);
            Tuft(tree, centre, rng.Range(3, 5), 0.022f, 0.3f, c == 0 ? 1f : 0.9f);
        }
    }

    private static void BuildMorel(Assembly tree) => MushroomGroup(tree, tree.Shape.Range(3, 6), 0.12f, 0.055f, 0.1f);

    private static void BuildPuffball(Assembly tree) => MushroomGroup(tree, tree.Shape.Range(3, 6), 0.09f, 0.06f, 0.04f);

    // Close together, as they come up.
    private static void BuildShaggyInkCap(Assembly tree) => MushroomGroup(tree, tree.Shape.Range(3, 7), 0.08f, 0.045f, 0.1f);

    private static void BuildParasol(Assembly tree) => MushroomGroup(tree, tree.Shape.Range(2, 4), 0.15f, 0.15f, 0.12f);

    private static void BuildGlowcap(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        // Tufts of slender glowing bells, each tuft from one spot, leaning out like a posy.
        int tufts = rng.Range(2, 4);
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int c = 0; c < tufts; c++)
        {
            Vector3 centre = c == 0 ? Vector3.zero : Horizontal(yaw0 + c * Mathf.PI * 2f / (tufts - 1) + rng.Range(-0.4f, 0.4f)) * rng.Range(0.05f, 0.08f);
            Tuft(tree, centre, rng.Range(3, 6), 0.014f, 0.45f, c == 0 ? 1f : 0.85f);
        }
    }

    /// <summary>
    /// A single mushroom of the species' kind (<see cref="LowPolyTreeCatalog.Fruit"/>) on its own: a fine one, standing
    /// on the pivot, leaning a little. A single glowcap is two or three glowcaps from one foot (one alone is too small to
    /// see).
    /// </summary>
    private static void BuildSingleMushroom(Assembly tree)
    {
        TreeRandom rng = tree.Shape;
        if (LowPolyTreeCatalog.Fruit(tree.Species) == TreeFruit.Glowcap)
        {
            Tuft(tree, Vector3.zero, rng.Range(2, 4), 0.01f, 0.35f, 1.15f);
            return;
        }
        tree.FruitAt(Vector3.zero, Vector3.up + rng.OnCircle() * rng.Range(0.03f, 0.1f), rng.Range(1.05f, 1.2f));
    }

    /// <summary>
    /// A group of <paramref name="count"/> mushrooms on the ground within <paramref name="spread"/> of the middle, at least
    /// <paramref name="apart"/> from each other (as far as they fit): the biggest near the middle, smaller ones round it,
    /// each leaning out by up to <paramref name="lean"/> (more at the edge).
    /// </summary>
    private static void MushroomGroup(Assembly tree, int count, float spread, float apart, float lean)
    {
        TreeRandom rng = tree.Shape;
        var placed = new List<Vector3>(count);
        for (int attempt = 0; attempt < count * 30 && placed.Count < count; attempt++)
        {
            // The first stands near the middle; the others ring it.
            float reach = placed.Count == 0 ? spread * 0.25f : spread;
            Vector3 at = rng.OnCircle() * (reach * Mathf.Sqrt(rng.Value));
            bool free = true;
            foreach (Vector3 other in placed)
                if ((other - at).sqrMagnitude < apart * apart)
                {
                    free = false;
                    break;
                }
            if (!free)
                continue;
            float size = placed.Count == 0 ? rng.Range(1f, 1.15f) : rng.Range(0.62f, 1f);
            placed.Add(at);
            Vector3 tilt = at.sqrMagnitude > 1e-6f ? at.normalized * (lean * Mathf.Sqrt(at.magnitude / spread)) : Vector3.zero;
            tree.FruitAt(at, Vector3.up + tilt + rng.OnCircle() * (lean * 0.3f), size);
        }
    }

    /// <summary>
    /// <paramref name="count"/> mushrooms coming up together from one spot round <paramref name="centre"/>, within
    /// <paramref name="radius"/> of it, fanning out by <paramref name="fan"/> (how far each leans from upright), their
    /// sizes up to <paramref name="scale"/>.
    /// </summary>
    private static void Tuft(Assembly tree, Vector3 centre, int count, float radius, float fan, float scale)
    {
        TreeRandom rng = tree.Shape;
        float yaw0 = rng.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < count; i++)
        {
            Vector3 outward = Horizontal(yaw0 + i * Mathf.PI * 2f / count + rng.Range(-0.35f, 0.35f));
            float d = i == 0 ? radius * 0.2f : radius * rng.Range(0.6f, 1f);
            float size = (i == 0 ? rng.Range(0.95f, 1.05f) : rng.Range(0.7f, 0.95f)) * scale;
            tree.FruitAt(centre + outward * d, Vector3.up + outward * (i == 0 ? fan * 0.25f : fan * rng.Range(0.7f, 1.1f)), size);
        }
    }
}
