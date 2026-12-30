#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

/// <summary>
/// TreeCuller and TreeLods (pure C#): against the plain way of asking every tree, nothing in the picture is missing,
/// nothing beside it is drawn, shadows are found where they fall, and levels fade into each other without a hole.
/// </summary>
public class TreeCullerTests
{
    private static readonly float[] HandOver = { 30f, 60f, 120f, GrassMath.Never };

    private static TreeLods Lods(float distance = 400f, float shadow = 80f)
    {
        var lods = new TreeLods();
        lods.Set(HandOver, HandOver.Length, 1f, distance, shadow);
        return lods;
    }

    private static List<TreeCuller.Spot> Forest(int count, float half, int kinds)
    {
        var spots = new List<TreeCuller.Spot>();
        uint state = 3;
        for (int i = 0; i < count; i++)
            spots.Add(new TreeCuller.Spot
            {
                X = (GrassScatter.Next(ref state) * 2 - 1) * half, Y = 3f + GrassScatter.Next(ref state) * 4f, Z = (GrassScatter.Next(ref state) * 2 - 1) * half,
                Radius = 2f + 4f * GrassScatter.Next(ref state), Size = 0.6f + GrassScatter.Next(ref state), Kind = i % kinds, Tree = i
            });
        return spots;
    }

    /// <summary>A view from (0, 2, 0) that looks along +z, turned by yaw; 90 degrees wide and high.</summary>
    private static float[] Aim(TreeCuller culler, double yaw)
    {
        double s = Math.Sin(yaw), c = Math.Cos(yaw), h = Math.Sqrt(0.5);
        var planes = new float[24];
        void Put(int i, double right, double up, double ahead, double d)
        {
            double x = right * c + ahead * s, z = -right * s + ahead * c;
            planes[i * 4] = (float)x;
            planes[i * 4 + 1] = (float)up;
            planes[i * 4 + 2] = (float)z;
            planes[i * 4 + 3] = (float)(d - up * 2);
            culler.SetPlane(i, planes[i * 4], planes[i * 4 + 1], planes[i * 4 + 2], planes[i * 4 + 3]);
        }
        Put(0, h, 0, h, 0);
        Put(1, -h, 0, h, 0);
        Put(2, 0, h, h, 0);
        Put(3, 0, -h, h, 0);
        Put(4, 0, 0, 1, -0.3);
        Put(5, 0, 0, -1, 1000);
        return planes;
    }

    private static bool Touches(float[] planes, float x, float y, float z, float radius)
    {
        for (int p = 0; p < 24; p += 4)
            if (planes[p] * x + planes[p + 1] * y + planes[p + 2] * z + planes[p + 3] < -radius) return false;
        return true;
    }

    [Test]
    public void Look_FindsExactlyWhatEveryTreeAskedAloneWouldFind()
    {
        List<TreeCuller.Spot> forest = Forest(4000, 500f, 3);
        var culler = new TreeCuller();
        culler.SetTrees(forest, 3);
        for (int k = 0; k < 3; k++) culler.Kinds[k] = Lods();
        var lens = new GrassLens(1f, 0f);
        for (int view = 0; view < 12; view++)
        {
            float[] planes = Aim(culler, view * 0.7);
            culler.SetEye(0, 2, 0, lens, 0.6f, -0.6f, 0.53f, 40f);
            culler.Look();
            var seen = new Dictionary<int, float>();
            var casting = new HashSet<int>();
            for (int l = 0; l < culler.Lists.Length; l++)
            {
                TreeCuller.List list = culler.Lists[l];
                for (int i = 0; i < list.Count; i++)
                {
                    TreeCuller.Spot s = culler.Spots[list.Items[i].Spot];
                    Assert.That(s.Kind, Is.EqualTo(l / TreeCuller.ListsPerKind));
                    Assert.That(s.X - s.Radius, Is.GreaterThanOrEqualTo(list.MinX));
                    Assert.That(s.Z + s.Radius, Is.LessThanOrEqualTo(list.MaxZ));
                    if (l % TreeCuller.ListsPerKind >= TreeCuller.Shadows) Assert.That(casting.Add(s.Tree), "once in the shadows");
                    else
                    {
                        seen.TryGetValue(s.Tree, out float share);
                        float fade = list.Items[i].Fade;
                        seen[s.Tree] = share + (fade > 0f ? fade : 1f + fade);
                    }
                }
            }
            int inView = 0;
            foreach (TreeCuller.Spot s in forest)
            {
                float away = (float)Math.Sqrt(s.X * s.X + (s.Y - 2) * (s.Y - 2) + s.Z * s.Z);
                bool expected = away < 400f && Touches(planes, s.X, s.Y, s.Z, s.Radius);
                Assert.That(seen.ContainsKey(s.Tree), Is.EqualTo(expected), "tree " + s.Tree);
                if (expected) inView++;
                if (expected && away < 360f) Assert.That(seen[s.Tree], Is.EqualTo(1f).Within(1e-4f), "both levels together make a whole tree");
                // Everything whose shadow can be in the picture: the ball anywhere on its way.
                bool shadow = false;
                for (float t = 0; t <= 40f && away - s.Radius < 79.9f; t += 0.5f) shadow |= Touches(planes, s.X + 0.6f * t, s.Y - 0.6f * t, s.Z + 0.53f * t, s.Radius);
                if (shadow) Assert.That(casting.Contains(s.Tree), "the shadow of tree " + s.Tree);
            }
            Assert.That(culler.InView, Is.EqualTo(inView));
            Assert.That(casting.Count, Is.EqualTo(culler.InShadows).And.LessThan(200), "not everybody's shadow");
        }
    }

    [Test]
    public void Levels_FollowTheSizeOnTheScreen_AndTheFadeIsWithoutJumps()
    {
        var culler = new TreeCuller();
        foreach (float size in new[] { 0.5f, 1f, 3f })
            foreach (float zoom in new[] { 1f, 0.5f })
            {
                float before = -1f;
                for (float z = 5f; z < 420f; z += 0.25f)
                {
                    culler.SetTrees(new List<TreeCuller.Spot> { new TreeCuller.Spot { X = 0, Y = 2, Z = z, Radius = 1, Size = size } }, 1);
                    culler.Kinds[0] = Lods();
                    Aim(culler, 0);
                    culler.SetEye(0, 2, 0, new GrassLens(zoom, 0f), 0, -1, 0, 0f);
                    culler.Look();
                    // Which level, with the fade as a fraction of the next one.
                    float level = 0f, share = 0f;
                    for (int l = 0; l < 2 * TreeLods.Most; l++)
                        for (int i = 0; i < culler.Lists[l].Count; i++)
                        {
                            float fade = culler.Lists[l].Items[i].Fade, own = fade > 0f ? fade : 1f + fade;
                            level += l % TreeLods.Most * own;
                            share += own;
                        }
                    if (z >= 400f)
                    {
                        Assert.That(share, Is.EqualTo(0f));
                        continue;
                    }
                    Assert.That(share, Is.EqualTo(z > 368f ? (400f - z) / 32f : 1f).Within(1e-3f), $"at {z}");
                    level /= Math.Max(share, 1e-6f);
                    if (before >= 0f && z < 368f) Assert.That(level - before, Is.InRange(-1e-4f, 0.25f), $"at {z}: from {before} to {level}");
                    before = level;
                    float e = z * zoom / size;
                    if (z < 368f) Assert.That(level, Is.InRange(e < 33f ? 0f : e < 66f ? 0.99f : e < 132f ? 1.99f : 2.99f, e < 30f ? 0f : e < 60f ? 1.01f : e < 120f ? 2.01f : 3f), $"at {e} effective metres");
                }
            }
    }

    [Test]
    public void KindsThatCannotBeDrawn_AndEmptyFields_AreLeftOut()
    {
        var culler = new TreeCuller();
        culler.SetTrees(new List<TreeCuller.Spot>(), 0);
        culler.Look();
        Assert.That(culler.InView, Is.EqualTo(0));
        culler.SetTrees(Forest(100, 50f, 2), 2);
        culler.Kinds[0] = Lods();
        Aim(culler, 0);
        culler.SetEye(0, 2, 0, new GrassLens(1f, 0f), 0, -1, 0, 10f);
        culler.Look();
        Assert.That(culler.InView, Is.GreaterThan(0));
        for (int l = TreeCuller.ListsPerKind; l < culler.Lists.Length; l++) Assert.That(culler.Lists[l].Count, Is.EqualTo(0));
    }
}
#endif
