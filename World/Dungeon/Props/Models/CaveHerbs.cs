using UnityEngine;

namespace ProceduralDungeon
{
    // What grows where no sun ever shines: every one of these is found in caves and nowhere else, and can be gathered.
    public static partial class PropModels
    {
        /// <summary>The group of the models that grow in caves only (<see cref="Model.Group"/>).</summary>
        public const string CavePlants = "Cave Plants";

        private static void CaveHerbs()
        {
            const string g = CavePlants;
            Add(DungeonPrimitive.Glowcaps, "Glowcaps", g, 3, Lies(0.8f, 0.8f, 0.3f), d => Patch(d, 5, 0.3f, "glowing_mushroom", (p, i) => Glowcap(d, p, d.Dice.Between(0.1f, 0.2f)), true));
            Add(DungeonPrimitive.Nightcaps, "Nightcaps", g, 3, Lies(0.7f, 0.7f, 0.28f), d => Patch(d, 4, 0.26f, "ingredient:nightcap", (p, i) => Nightcap(d, p, d.Dice.Between(0.1f, 0.19f)), true));
            Add(DungeonPrimitive.Embercaps, "Embercaps", g, 3, Lies(0.7f, 0.7f, 0.28f), EmbercapPatch);
            Add(DungeonPrimitive.Giantcaps, "Giantcaps", g, 3, Lies(1f, 1f, 0.88f), d => Patch(d, 2 + d.Variant % 2, 0.3f, "ingredient:giantcap", (p, i) => Giantcap(d, p, 0.62f - 0.18f * i), true));
            Add(DungeonPrimitive.Dripbells, "Dripbells", g, 3, Lies(0.8f, 0.8f, 0.36f), d => Patch(d, 5, 0.27f, "ingredient:dripbell", (p, i) => Dripbell(d, p, i * 97f, d.Dice.Between(0.85f, 1.2f)), true));
            Add(DungeonPrimitive.Stoneblooms, "Stoneblooms", g, 3, Lies(0.7f, 0.7f, 0.2f), d => Patch(d, 3, 0.22f, "ingredient:stonebloom", (p, i) => Stonebloom(d, p, d.Dice.Between(0.9f, 1.25f)), false));
            Add(DungeonPrimitive.WidowsLace, "Widow's Lace", g, 3, Lies(0.7f, 0.7f, 0.32f), d => Patch(d, 3 + d.Variant % 2, 0.24f, "ingredient:widow's_lace", (p, i) => WidowsLace(d, p, d.Dice.Between(0.9f, 1.25f)), true));
            Add(DungeonPrimitive.Wyrmroots, "Wyrmroot", g, 3, Lies(1f, 1f, 0.36f), WyrmrootPatch);
            Add(DungeonPrimitive.VoidLilies, "Void Lily", g, 3, Lies(0.7f, 0.7f, 0.44f), VoidLilyPatch);
            Add(DungeonPrimitive.Gloomberries, "Gloomberries", g, 3, Lies(1f, 1f, 0.24f), GloomberryPatch);
            Add(DungeonPrimitive.Truffles, "Truffles", g, 3, Lies(0.7f, 0.7f, 0.12f), TrufflePatch);
            Add(DungeonPrimitive.TrollMoss, "Troll Moss", g, 3, Lies(0.8f, 0.8f, 0.16f), d => Patch(d, 3, 0.24f, "ingredient:troll_moss", (p, i) => MossTuft(d, p, 0.2f - 0.03f * i, new Color(0.42f, 0.46f, 0.36f)), false));
            Add(DungeonPrimitive.BloodMoss, "Bloodmoss", g, 3, Lies(0.8f, 0.8f, 0.16f), d => Patch(d, 3, 0.24f, "ingredient:bloodmoss", (p, i) => MossTuft(d, p, 0.19f - 0.03f * i, new Color(0.42f, 0.06f, 0.07f)), false));
            Add(DungeonPrimitive.GlimmerMoss, "Glimmer Moss", g, 3, OnWall(0.96f, 0.48f, 1.66f, 0.06f, 0.18f), GlimmerMossOnWall);
            Add(DungeonPrimitive.EchoOrchids, "Echo Orchid", g, 3, OnWall(1.12f, 0.56f, 1.72f, 0.06f, 0.36f), EchoOrchidsOnWall);
            Add(DungeonPrimitive.GlacierLichen, "Glacier Lichen", g, 3, OnWall(0.96f, 0.46f, 1.66f, 0.06f, 0.1f), LichenOnWall);
            Add(DungeonPrimitive.SulphurCrust, "Sulphur Crust", g, 3, OnWall(0.92f, 0.36f, 1.66f, 0.06f, 0.2f), d => CrustOnWall(d, "ingredient:cave_sulphur", new Color(0.95f, 0.85f, 0.15f), 0.07f));
            Add(DungeonPrimitive.SaltpetreCrust, "Saltpetre Crust", g, 3, OnWall(0.92f, 0.36f, 1.66f, 0.06f, 0.2f), d => CrustOnWall(d, "ingredient:cave_saltpetre", new Color(0.94f, 0.94f, 0.9f), 0.1f));
        }

        /// <summary>A few of a kind on a bit of earth, the largest in the middle; each is gathered by itself.</summary>
        private static void Patch(PropDesign d, int count, float spread, string id, System.Action<Vector3, int> one, bool moss)
        {
            d.Into.Paint(d.Vary(moss ? Mix(d.Colors.Soil, d.Colors.Moss, 0.35f) : Mix(d.Colors.Soil, d.Colors.Rock, 0.6f)));
            Blot(d, V(0f, 0.005f, 0f), spread + 0.08f, 11, 0.32f);
            Stones(d, Vector3.zero, spread + 0.04f, 4, 0.03f, 0.08f, d.Colors.Rock);
            for (int i = 0; i < count; i++)
                Plant(d, id, () => one(Round(i * 137.5f + d.Variant * 53f, i == 0 ? spread * 0.12f : spread * Mathf.Sqrt((i + 0.4f) / count)), i));
        }

        // ------------------------------------------------------------------ mushrooms

        private static void Glowcap(PropDesign d, Vector3 foot, float height) =>
            Toadstool(d, foot, height, height * 0.42f, new Color(0.62f, 0.95f, 0.85f), Light(d.Colors.Linen, 0.2f), 0.9f);

        private static void Nightcap(PropDesign d, Vector3 foot, float height)
        {
            // Black, with a rim that catches what light there is.
            Toadstool(d, foot, height, height * 0.46f, new Color(0.07f, 0.06f, 0.1f), new Color(0.4f, 0.38f, 0.42f));
            d.Into.Shine(new Color(0.45f, 0.3f, 0.75f), 0.7f).Hoop(foot + V(0f, height * 0.985f, 0f), height * 0.4f, 0.006f, 0.005f, 9);
        }

        private static void Embercap(PropDesign d, Vector3 foot, float height) =>
            Toadstool(d, foot, height, height * 0.44f, d.Colors.Ember, new Color(0.3f, 0.16f, 0.12f), 1.7f);

        /// <summary>As big as a shield, brown, with pale warts.</summary>
        private static void Giantcap(PropDesign d, Vector3 foot, float height) =>
            Toadstool(d, foot, height, height * 0.6f, new Color(0.46f, 0.3f, 0.17f), Mix(d.Colors.Linen, d.Colors.Straw, 0.3f), 0f, true, 4f);

        private static void EmbercapPatch(PropDesign d)
        {
            Patch(d, 5, 0.26f, "ingredient:embercap", (p, i) => Embercap(d, p, d.Dice.Between(0.1f, 0.19f)), false);
            d.Shines(V(0f, 0.4f, 0f), d.LightOr(d.Colors.Ember), 0.35f, 3f);
        }

        // ------------------------------------------------------------------ moss and lichen

        /// <summary>A cushion of moss, <paramref name="size"/> across.</summary>
        private static void MossTuft(PropDesign d, Vector3 foot, float size, Color color)
        {
            for (int i = 0; i < 6; i++)
            {
                float s = size * (i == 0 ? 0.36f : 0.24f);
                d.Into.Paint(d.Vary(color, 0.18f)).Rock(foot + Round(i * 72f, i == 0 ? 0f : size * 0.3f, s * 0.3f), V(s * 1.5f, s, s * 1.5f), i, V(0f, i * 50f, 0f), 0.4f);
            }
            for (int i = 0; i < 9; i++)
            {   // fine stalks that stand out of it
                Vector3 p = foot + Round(i * 137.5f, size * 0.36f * Mathf.Sqrt(i / 9f), size * 0.16f);
                d.Into.Paint(Light(color, 0.22f)).Rod(p, p + V(0f, size * 0.22f, 0f), size * 0.012f, null, 3).Ball(p + V(0f, size * 0.23f, 0f), Vector3.one * size * 0.028f, 4, 2);
            }
        }

        private static void GlimmerMoss(PropDesign d, Vector3 foot, float size)
        {
            Color moss = new Color(0.12f, 0.36f, 0.34f);
            for (int i = 0; i < 6; i++)
            {
                float s = size * (i == 0 ? 0.38f : 0.25f);
                d.Into.Paint(d.Vary(moss, 0.16f)).Rock(foot + Round(i * 72f, i == 0 ? 0f : size * 0.3f, s * 0.3f), V(s * 1.5f, s, s * 1.5f), i + 3, V(0f, i * 50f, 0f), 0.4f);
            }
            for (int i = 0; i < 16; i++)
            {
                float r = size * 0.44f * Mathf.Sqrt(i / 16f);
                d.Into.Shine(d.Vary(new Color(0.3f, 1f, 0.85f), 0.12f), 1.8f).Ball(foot + Round(i * 137.5f, r, size * 0.31f - r * 0.34f), Vector3.one * size * 0.034f, 5, 3);
            }
        }

        private static void Lichen(PropDesign d, Vector3 foot, float size)
        {
            // Pale rosettes, one over the other.
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = foot + Round(i * 100f, i == 0 ? 0f : size * 0.55f, 0.004f + i * 0.003f);
                float r = size * (i == 0 ? 0.7f : 0.42f);
                for (int k = 0; k < 9; k++)
                    d.Into.Paint(d.Vary(Mix(new Color(0.72f, 0.88f, 0.92f), d.Colors.Linen, (k % 3) * 0.2f), 0.08f)).Leaf(p, p + Round(k * 40f + i * 17f, r, r * 0.22f), r * 0.6f, -r * 0.05f, 2);
                d.Into.Paint(new Color(0.42f, 0.62f, 0.68f)).Ball(p + V(0f, r * 0.12f, 0f), V(r * 0.2f, r * 0.12f, r * 0.2f), 6, 3);
            }
        }

        /// <summary>Things that grow on a wall: each sits at a height of its own and looks into the room.</summary>
        private static void OnTheWall(PropDesign d, int count, string id, float low, float high, System.Action<int> one, float wide = 0.3f)
        {
            for (int i = 0; i < count; i++)
                Plant(d, id, () =>
                {
                    // (Their up is the wall's outside.)
                    d.Into.Push(V(Mathf.Sin(i * 2.4f + d.Variant) * wide, Mathf.Lerp(low, high, (i + 0.5f) / count) + d.Dice.Between(-0.04f, 0.04f), 0f), V(90f, 0f, 0f));
                    one(i);
                    d.Into.Pop();
                });
        }

        private static void GlimmerMossOnWall(PropDesign d)
        {
            SmoothRock(d, 0.92f, 0.52f, 1.6f, Mix(d.Colors.Rock, new Color(0.1f, 0.3f, 0.28f), 0.3f), 0.42f);
            OnTheWall(d, 4 + d.Variant % 2, "ingredient:glimmer_moss", 0.58f, 1.5f, i => GlimmerMoss(d, Vector3.zero, d.Dice.Between(0.24f, 0.32f)));
            d.Shines(V(0f, 1.05f, 0.4f), d.LightOr(new Color(0.3f, 1f, 0.85f)), 0.4f, 3.5f);
        }

        private static void LichenOnWall(PropDesign d)
        {
            SmoothRock(d, 0.92f, 0.5f, 1.6f, Mix(d.Colors.Rock, d.Colors.Ice, 0.25f), 0.42f);
            OnTheWall(d, 5, "ingredient:glacier_lichen", 0.56f, 1.52f, i => Lichen(d, Vector3.zero, d.Dice.Between(0.12f, 0.17f)));
        }

        // ------------------------------------------------------------------ flowers of the deep

        /// <summary>Pale bells on a bent stalk, a drop of water at each.</summary>
        private static void Dripbell(PropDesign d, Vector3 foot, float turn, float size)
        {
            PropMesh m = d.Into.Push(foot, V(0f, turn, 0f), size);
            m.Paint(d.Vary(Mix(d.Colors.DarkLeaf, d.Colors.Ice, 0.25f), 0.08f)).Path(new[] { Vector3.zero, V(0f, 0.13f, 0.008f), V(0f, 0.23f, 0.05f), V(0f, 0.255f, 0.11f), V(0f, 0.225f, 0.165f) }, 0.006f, 0.0025f, 5);
            for (int i = 0; i < 3; i++)
                m.Paint(d.Vary(d.Colors.DarkLeaf, 0.12f)).Leaf(V(0f, 0.004f, 0f), Round(i * 120f + 40f, 0.11f, 0.07f), 0.04f, 0.02f, 3);
            Vector3[] at = { V(0f, 0.246f, 0.08f), V(0f, 0.25f, 0.125f), V(0f, 0.222f, 0.166f) };
            for (int i = 0; i < 3; i++)
            {
                m.Shine(new Color(0.72f, 0.88f, 1f), 0.75f).Push(at[i], V(180f, 0f, 0f)).Turn(Vector3.zero, 7, 0.005f, 0f, 0.019f, 0.014f, 0.021f, 0.036f, 0.03f, 0.052f).Pop();
                m.Paint(Light(d.Colors.Water, 0.5f), Glossy).Ball(at[i] + V(0f, -0.066f, 0f), V(0.006f, 0.0085f, 0.006f), 5, 4);
            }
            m.Pop();
        }

        /// <summary>A flower with petals like chips of slate and a rusty heart.</summary>
        private static void Stonebloom(PropDesign d, Vector3 foot, float size)
        {
            PropMesh m = d.Into.Push(foot, V(0f, foot.x * 500f, 0f), size);
            Color slate = new Color(0.46f, 0.47f, 0.52f);
            for (int ring = 0; ring < 3; ring++)
            {
                int petals = 9 - ring * 2;
                for (int i = 0; i < petals; i++)
                {
                    float a = i * 360f / petals + ring * 17f, r = 0.125f - ring * 0.036f, h = 0.03f + ring * 0.034f;
                    Vector3 root = Round(a, 0.016f, 0.012f), tip = Round(a, r, h), side = Round(a + 90f, r * 0.24f), mid = Round(a, r * 0.55f, h * 0.72f + 0.012f);
                    m.Paint(d.Vary(Light(slate, ring * 0.12f), 0.1f)).Sheet(root, mid - side, tip, mid + side);
                }
            }
            m.Shine(new Color(0.85f, 0.34f, 0.12f), 1.1f).Ball(V(0f, 0.066f, 0f), V(0.02f, 0.016f, 0.02f), 7, 4);
            m.Pop();
        }

        /// <summary>A pale fungus under a veil of threads.</summary>
        private static void WidowsLace(PropDesign d, Vector3 foot, float size)
        {
            PropMesh m = d.Into.Push(foot, V(0f, foot.z * 700f, 0f), size);
            Color pale = Light(d.Colors.Linen, 0.35f);
            m.Paint(Dark(pale, 0.8f)).Ball(V(0f, 0.012f, 0f), V(0.028f, 0.02f, 0.028f), 7, 4).Paint(pale).Turn(Vector3.zero, 7, 0.018f, 0f, 0.014f, 0.1f, 0.012f, 0.19f);
            m.Paint(new Color(0.24f, 0.22f, 0.26f), Glossy).Turn(V(0f, 0.172f, 0f), 8, 0.03f, 0f, 0.028f, 0.018f, 0.016f, 0.044f, 0.004f, 0.052f);
            m.Paint(pale);
            const int threads = 11;
            for (int i = 0; i < threads; i++)
            {
                float a = i * 360f / threads, b = 180f / threads;
                Vector3 top = Round(a, 0.029f, 0.175f), mid = Round(a + b, 0.062f, 0.115f), low = Round(a, 0.084f, 0.05f), mid2 = Round(a - b, 0.062f, 0.115f);
                m.Rod(top, mid, 0.0022f, null, 3).Rod(top, mid2, 0.0022f, null, 3).Rod(mid, low, 0.0022f, null, 3).Rod(mid2, low, 0.0022f, null, 3);
            }
            m.Hoop(V(0f, 0.047f, 0f), 0.083f, 0.005f, 0.004f, threads).Pop();
        }

        /// <summary>Grows out of a wall behind it (-z): straps of leaves, a bent stalk with violet flowers.</summary>
        private static void EchoOrchid(PropDesign d, Vector3 at, float turn, float size)
        {
            PropMesh m = d.Into.Push(at, V(0f, turn, 0f), size);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(Mix(d.Colors.Bark, d.Colors.PaleStone, 0.5f))).Path(new[] { V(0f, 0f, 0.015f), V((i - 1.5f) * 0.04f, -0.03f - 0.02f * (i % 2), 0.01f), V((i - 1.5f) * 0.07f, -0.1f, -0.004f) }, 0.006f, 0.002f, 4);
            for (int i = 0; i < 5; i++)
                m.Paint(d.Vary(d.Colors.DarkLeaf, 0.12f)).Leaf(V(0f, 0f, 0.01f), V((i - 2f) * 0.06f, 0.03f + 0.03f * (i % 2), 0.13f), 0.036f, 0.04f, 4);
            Vector3[] stalk = { V(0f, 0.01f, 0.01f), V(0.01f, 0.12f, 0.06f), V(0.03f, 0.18f, 0.14f), V(0.06f, 0.15f, 0.22f) };
            m.Paint(d.Colors.Leaf).Path(stalk, 0.0055f, 0.0025f, 5);
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = Vector3.Lerp(stalk[i / 2 + 1], stalk[i / 2 + 2 > 3 ? 3 : i / 2 + 2], i % 2 * 0.6f) + V(0.006f * i, 0.01f, 0f);
                Color violet = d.Vary(new Color(0.62f, 0.28f, 0.85f), 0.1f);
                for (int k = 0; k < 5; k++)
                {   // five petals that look at whoever comes
                    float a = k * 72f * Mathf.Deg2Rad;
                    m.Paint(k == 0 ? Light(violet, 0.25f) : violet).Leaf(p, p + V(Mathf.Sin(a) * 0.036f, Mathf.Cos(a) * 0.036f, 0.016f), 0.026f, 0f, 2);
                }
                m.Shine(new Color(1f, 0.72f, 0.95f), 1.3f).Ball(p + V(0f, -0.006f, 0.016f), V(0.009f, 0.011f, 0.012f), 6, 4);
            }
            m.Pop();
        }

        private static void EchoOrchidsOnWall(PropDesign d)
        {
            SmoothRock(d, 0.9f, 0.62f, 1.56f, Mix(d.Colors.Rock, d.Colors.DarkLeaf, 0.2f), 0.42f);
            for (int i = 0; i < 2 + d.Variant % 2; i++)
                Plant(d, "ingredient:echo_orchid", () => EchoOrchid(d, V((i - 0.6f) * 0.27f, 0.84f + (i * 5 + d.Variant * 3) % 4 * 0.16f, 0f), (i - 1) * 16f, d.Dice.Between(1.05f, 1.3f)));
        }

        /// <summary>A black flower round a violet spark.</summary>
        private static void VoidLily(PropDesign d, Vector3 foot, float turn, float size)
        {
            PropMesh m = d.Into.Push(foot, V(0f, turn, 0f), size);
            Color black = new Color(0.05f, 0.035f, 0.09f), violet = new Color(0.55f, 0.22f, 1f);
            for (int i = 0; i < 4; i++)
                m.Paint(d.Vary(Mix(black, d.Colors.DarkLeaf, 0.4f), 0.1f), Glossy).Leaf(V(0f, 0.004f, 0f), Round(i * 90f + 30f, 0.16f, 0.1f), 0.07f, 0.035f, 4);
            Vector3 top = V(0.01f, 0.27f, 0.02f);
            m.Paint(Mix(black, d.Colors.DarkLeaf, 0.3f)).Path(new[] { Vector3.zero, V(-0.01f, 0.14f, 0f), top }, 0.008f, 0.005f, 5);
            for (int i = 0; i < 12; i++)
            {
                bool inner = i > 5;
                float a = i * 60f + (inner ? 30f : 0f);
                m.Paint(d.Vary(inner ? Mix(black, violet, 0.3f) : black, 0.06f), Glossy).Leaf(top, top + Round(a, inner ? 0.05f : 0.1f, inner ? 0.075f : 0.045f), inner ? 0.032f : 0.046f, inner ? 0f : 0.03f, 4);
            }
            m.Shine(violet, 2.6f).Ball(top + V(0f, 0.03f, 0f), V(0.014f, 0.02f, 0.014f), 7, 5);
            for (int i = 0; i < 5; i++)
                m.Shine(violet, 1.8f).Rod(top, top + Round(i * 72f, 0.022f, 0.07f), 0.0015f, null, 3).Ball(top + Round(i * 72f, 0.022f, 0.072f), Vector3.one * 0.0045f, 4, 3);
            m.Pop();
        }

        private static void VoidLilyPatch(PropDesign d)
        {
            Patch(d, 1 + d.Variant, 0.2f, "ingredient:void_lily", (p, i) => VoidLily(d, p, i * 130f, d.Dice.Between(0.95f, 1.2f)), false);
            d.Shines(V(0f, 0.5f, 0f), d.LightOr(new Color(0.55f, 0.22f, 1f)), 0.4f, 3f);
        }

        // ------------------------------------------------------------------ roots, berries, truffles

        private static void WyrmrootPatch(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(Mix(d.Colors.Soil, d.Colors.Soot, 0.5f));
            Blot(d, V(0f, 0.005f, 0f), 0.36f, 11, 0.34f);
            Stones(d, Vector3.zero, 0.38f, 7, 0.05f, 0.13f, d.Colors.DarkRock);
            Color skin = new Color(0.24f, 0.06f, 0.05f);
            for (int i = 0; i < 3; i++)
                Plant(d, "ingredient:wyrmroot", () =>
                {   // it breaks out of the ground and goes back into it
                    float a = i * 120f + d.Variant * 40f, high = 0.13f + 0.05f * (i % 2);
                    Vector3 from = Round(a, 0.34f), to = Round(a + 150f, 0.24f);
                    Vector3 B(float t) => Vector3.Lerp(from, to, t) + V(Mathf.Sin(t * 9f + i) * 0.03f, Mathf.Sin(t * Mathf.PI) * high - 0.012f, Mathf.Cos(t * 8f + i) * 0.03f);
                    m.Paint(d.Vary(skin, 0.12f)).Path(new[] { B(0f), B(0.2f), B(0.4f), B(0.6f), B(0.8f), B(1f) }, 0.036f, 0.02f, 7);
                    m.Path(new[] { B(0.45f), B(0.5f) + Round(a + 60f, 0.07f, 0.07f), B(0.55f) + Round(a + 50f, 0.12f, 0.16f) }, 0.016f, 0.003f, 5);
                    m.Shine(d.Colors.Ember, 2.2f);
                    for (int k = 0; k < 7; k++)
                        m.Ball(B(0.12f + k * 0.125f) + V(0f, 0.024f, 0f) + Round(k * 90f, 0.008f), V(0.013f, 0.008f, 0.006f), 5, 3);
                });
            d.Shines(V(0f, 0.36f, 0f), d.LightOr(d.Colors.Ember), 0.3f, 3f);
        }

        private static void GloomberryPatch(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(Mix(d.Colors.Soil, d.Colors.Moss, 0.3f)));
            Blot(d, V(0f, 0.005f, 0f), 0.34f, 11, 0.32f);
            Color leaf = Mix(d.Colors.DarkLeaf, new Color(0.12f, 0.16f, 0.4f), 0.35f), berry = new Color(0.24f, 0.3f, 0.95f);
            for (int i = 0; i < 6; i++)
            {
                float a = i * 60f + d.Variant * 20f, l = d.Dice.Between(0.32f, 0.46f);
                Vector3[] way = { Round(a, 0.03f, 0.02f), Round(a + 8f, l * 0.4f, 0.13f), Round(a + 14f, l * 0.75f, 0.12f), Round(a + 20f, l, 0.03f) };
                m.Paint(d.Colors.Bark).Path(way, 0.007f, 0.003f, 4);
                for (int k = 0; k < 7; k++)
                {
                    float t = 0.4f + k * 0.36f;
                    Vector3 p = Vector3.Lerp(way[Mathf.Min(2, (int)t)], way[Mathf.Min(3, (int)t + 1)], t - (int)t);
                    m.Paint(d.Vary(leaf, 0.14f)).Leaf(p, p + Round(a + (k % 2 == 0 ? 80f : -70f), 0.065f, 0.03f), 0.036f, 0.006f, 2);
                }
                // (The berries hang at every second branch.)
                if (i % 2 == 0)
                    Plant(d, "ingredient:gloomberries", () =>
                    {
                        for (int k = 0; k < 8; k++)
                        {
                            Vector3 p = Vector3.Lerp(way[1], way[2], k / 8f) + Round(k * 137.5f, 0.026f, -0.022f - 0.006f * (k % 3));
                            if (k % 2 == 0)
                                m.Shine(berry, 1.1f);
                            else
                                m.Paint(Dark(berry, 0.55f), Glossy);
                            m.Ball(p, Vector3.one * 0.0145f, 6, 4);
                        }
                    });
            }
        }

        private static void Truffle(PropDesign d, Vector3 at, float size, int seed)
        {
            Color skin = d.Vary(new Color(0.17f, 0.12f, 0.1f), 0.12f);
            d.Into.Paint(skin).Rock(at, V(size, size * 0.8f, size * 0.9f), seed, default, 0.34f);
            for (int i = 0; i < 7; i++)   // warts
                d.Into.Paint(Light(skin, 0.12f)).Rock(at + Quaternion.Euler(i * 47f, i * 101f, 0f) * V(0f, size * 0.36f, 0f), Vector3.one * size * 0.24f, seed + i);
        }

        private static void TrufflePatch(PropDesign d)
        {
            PropMesh m = d.Into;
            m.Paint(d.Vary(d.Colors.Soil));
            Blot(d, V(0f, 0.005f, 0f), 0.3f, 11, 0.32f);
            for (int i = 0; i < 7; i++)   // earth that they pushed up
                m.Paint(d.Vary(d.Colors.Soil, 0.16f)).Rock(Round(i * 137.5f, 0.25f * Mathf.Sqrt((i + 0.5f) / 7f), 0.004f), V(0.12f, 0.05f, 0.11f), i);
            for (int i = 0; i < 2 + d.Variant; i++)
                Plant(d, "truffle", () => Truffle(d, Round(i * 137.5f + 60f, 0.05f + 0.15f * Mathf.Sqrt(i / 4f), 0.026f), 0.095f - 0.01f * i, i + 1));
        }

        // ------------------------------------------------------------------ crusts, eggs

        private static void CrustOnWall(PropDesign d, string id, Color color, float length)
        {
            SmoothRock(d, 0.88f, 0.4f, 1.6f, Mix(d.Colors.Rock, color, 0.16f), 0.42f);
            OnTheWall(d, 4, id, 0.5f, 1.45f, i =>
            {
                d.Into.Paint(d.Vary(Mix(d.Colors.Rock, color, 0.35f))).Rock(V(0f, 0.004f, 0f), V(0.27f, 0.1f, 0.24f), i);
                for (int k = 0; k < 19; k++)
                {
                    float t = k / 19f, lean = 40f * t;
                    Spike(d, Round(k * 137.5f, 0.11f * Mathf.Sqrt(t), 0.036f * (1f - t)), V(Mathf.Cos(k * 2.4f) * lean, 0f, -Mathf.Sin(k * 2.4f) * lean), length * d.Dice.Between(0.55f, 1f), length * 0.17f, color, 0f, 5);
                }
            });
        }

        private static void BroodEgg(PropDesign d, Vector3 at, float r)
        {
            Color shell = d.Vary(Mix(d.Colors.Linen, d.Colors.Flesh, 0.35f), 0.06f);
            d.Into.Paint(shell, Glossy).Ball(at, V(r, r * 1.2f, r), 8, 6).Shine(d.Colors.Ember, 1.2f).Ball(at + V(r * 0.2f, r * 0.2f, r * 0.62f), V(r * 0.4f, r * 0.5f, r * 0.42f), 6, 4);
        }
    }
}
