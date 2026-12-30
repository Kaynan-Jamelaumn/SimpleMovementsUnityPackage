#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// TreeStand and TreeBatch: trees that join a field while the game runs and leave it again keep their numbers as long as they
/// are there, and what is drawn is always exactly what stands.
/// </summary>
public class TreeStandTests
{
    private GeneratedWorld world; // (holds what a test makes)
    private TreeKind[] kinds;
    private TreeField field;
    private System.Random random;

    [SetUp]
    public void Begin()
    {
        world = new GeneratedWorld();
        kinds = new[] { world.Kind("Birch"), world.Kind("Oak", 0.4f, 3f, 9f), world.Kind("Bush", 0.1f, 1f, 2f) };
        random = new System.Random(11);
    }

    [TearDown]
    public void End() => world.Dispose();

    private float Some(float from, float to) => Mathf.Lerp(from, to, (float)random.NextDouble());

    private PlacedTree[] Trees(int count, float x, float z, int ofKinds)
    {
        var trees = new PlacedTree[count];
        for (int i = 0; i < count; i++)
        {
            float size = Some(0.7f, 1.4f);
            trees[i] = new PlacedTree
            {
                x = x + Some(0f, 100f), y = Some(0f, 5f), z = z + Some(0f, 100f), sizeX = size, sizeY = size, sizeZ = size,
                random = (byte)random.Next(256), kind = random.Next(ofKinds)
            };
            trees[i].Stand(Some(-0.1f, 0.1f), 1f, Some(-0.1f, 0.1f), Some(0f, 6f));
        }
        return trees;
    }

    /// <summary>A group with some of the kinds, in an order of its own.</summary>
    private TreeBatch Group(int count, float x, float z)
    {
        TreeKind[] own = kinds.OrderBy(k => random.Next()).Take(random.Next(1, kinds.Length + 1)).ToArray();
        return new TreeBatch(Trees(count, x, z, own.Length), own, TreeKindLook.Of(own), Matrix4x4.identity);
    }

    private void MakeField(int painted)
    {
        var data = world.Keep(ScriptableObject.CreateInstance<TreeFieldData>());
        foreach (TreeKind kind in kinds) data.Add(kind);
        data.SetTrees(Trees(painted, -50f, -50f, kinds.Length));
        GameObject holder = world.Keep(new GameObject("Field"));
        holder.SetActive(false);
        field = holder.AddComponent<TreeField>();
        field.Data = data;
        holder.SetActive(true);
    }

    /// <summary>Everything a camera that sees the whole world would draw, by the trees' numbers.</summary>
    private Dictionary<int, TreeStand.Placed> Drawn()
    {
        var drawn = new Dictionary<int, TreeStand.Placed>();
        if (!field.Stand.Sync(false)) return drawn;
        TreeCuller culler = field.Stand.Culler;
        for (int k = 0; k < culler.Kinds.Length; k++)
        {
            culler.Kinds[k] = new TreeLods();
            culler.Kinds[k].Set(new[] { GrassMath.Never }, 1, 1f, 5000f, 0f);
        }
        for (int side = 0; side < 6; side++) culler.SetPlane(side, 0f, 0f, 0f, 1f);
        culler.SetEye(0f, 0f, 0f, new GrassLens(1f, 0f), 0f, -1f, 0f, 0f);
        culler.Look();
        for (int l = 0; l < culler.Lists.Length; l++)
            for (int i = 0; i < culler.Lists[l].Count; i++)
            {
                int spot = culler.Lists[l].Items[i].Spot, tree = culler.Spots[spot].Tree;
                Assert.That(drawn.ContainsKey(tree), Is.False, "tree " + tree + " twice");
                Assert.That(field.Stand.SpotOf(tree), Is.EqualTo(spot));
                Assert.That(culler.Kinds.Length, Is.GreaterThan(culler.Spots[spot].Kind));
                Assert.That(field.Stand.TryGet(tree, out _), Is.True);
                drawn.Add(tree, field.Stand.Trees[spot]);
            }
        return drawn;
    }

    private static void IsAt(TreeStand.Placed drawn, PlacedTree tree, string what)
    {
        Assert.That(new Vector3(drawn.X.w - tree.x, drawn.Y.w - tree.y, drawn.Z.w - tree.z).magnitude, Is.LessThan(1e-3f), what);
        Assert.That(drawn.Size, Is.EqualTo(tree.sizeX).Within(1e-3f), what);
        Assert.That(drawn.Random * 255f, Is.EqualTo((float)tree.random).Within(0.01f), what);
    }

    [Test]
    public void WhateverComesAndGoes_WhatStandsIsDrawn_AndNothingElse()
    {
        MakeField(40);
        var gone = new HashSet<int>();
        var groups = new List<(TreeBatch group, HashSet<int> gone)>();
        int most = 0;
        for (int step = 0; step < 400; step++)
        {
            int what = random.Next(8);
            if (what < 3 && groups.Count < 14)
            {
                TreeBatch group = Group(random.Next(1, 90), random.Next(-5, 5) * 100f, random.Next(-5, 5) * 100f);
                field.Add(group);
                groups.Add((group, new HashSet<int>()));
            }
            else if (what < 5 && groups.Count > 0)
            {
                int i = random.Next(groups.Count);
                field.Remove(groups[i].group);
                Assert.That(groups[i].group.Field, Is.Null);
                groups.RemoveAt(i);
            }
            else if (what < 7 && groups.Count > 0)
            {
                (TreeBatch group, HashSet<int> felled) = groups[random.Next(groups.Count)];
                int tree = random.Next(group.Count);
                bool standing = felled.Remove(tree);
                if (!standing) felled.Add(tree);
                field.SetStanding(group.First + tree, standing);
            }
            else if (random.Next(4) == 0)
            {
                // Somebody paints: other trees, more or fewer. (Numbers that are gone stay gone.)
                field.Data.SetTrees(Trees(random.Next(0, 120), -50f, -50f, kinds.Length));
            }
            else if (field.Data.Trees.Count > 0)
            {
                int tree = random.Next(field.Data.Trees.Count);
                bool standing = gone.Remove(tree);
                if (!standing) gone.Add(tree);
                field.SetStanding(tree, standing);
            }
            // Several things can happen between two pictures.
            if (random.Next(3) == 0) continue;

            Dictionary<int, TreeStand.Placed> drawn = Drawn();
            int expected = field.Data.Trees.Count - gone.Count(t => t < field.Data.Trees.Count);
            for (int t = 0; t < field.Data.Trees.Count; t++)
            {
                Assert.That(drawn.ContainsKey(t), Is.EqualTo(!gone.Contains(t)), "step " + step + ", painted " + t);
                Assert.That(field.IsStanding(t), Is.EqualTo(!gone.Contains(t)));
                if (!gone.Contains(t)) IsAt(drawn[t], field.Data.Trees[t], "step " + step + ", painted " + t);
            }
            foreach ((TreeBatch group, HashSet<int> felled) in groups)
            {
                Assert.That(group.First, Is.GreaterThanOrEqualTo(field.Data.Trees.Count));
                expected += group.Count - felled.Count;
                for (int t = 0; t < group.Count; t++)
                {
                    string which = "step " + step + ", tree " + t + " of the group at " + group.First;
                    Assert.That(drawn.ContainsKey(group.First + t), Is.EqualTo(!felled.Contains(t)), which);
                    Assert.That(field.IsStanding(group.First + t), Is.EqualTo(!felled.Contains(t)));
                    if (felled.Contains(t)) continue;
                    IsAt(drawn[group.First + t], group.Trees[t], which);
                    Assert.That(field.Data.Kinds[field.Stand.Culler.Spots[field.Stand.SpotOf(group.First + t)].Kind], Is.SameAs(group.Kinds[group.Trees[t].kind]), which);
                }
            }
            Assert.That(drawn.Count, Is.EqualTo(expected), "step " + step);
            Assert.That(field.Stand.Count, Is.EqualTo(field.Data.Trees.Count + groups.Sum(g => g.group.Count)));
            most = Mathf.Max(most, groups.Count);
        }
        Assert.That(most, Is.GreaterThan(6), "the test tried enough");
    }

    [Test]
    public void AGroupKeepsItsNumbers_WhileOthersComeAndGo()
    {
        MakeField(10);
        TreeBatch a = Group(20, 0f, 0f), b = Group(30, 100f, 0f), c = Group(40, 200f, 0f);
        field.Add(a);
        field.Add(b);
        field.Add(c);
        Assert.That(new[] { a.First, b.First, c.First }, Is.EqualTo(new[] { 10, 30, 60 }));
        Drawn();
        field.Remove(b);
        TreeBatch small = Group(5, 0f, 100f), large = Group(31, 0f, 200f), fits = Group(25, 0f, 300f);
        field.Add(large);
        Assert.That(large.First, Is.EqualTo(100), "it does not fit into the gap");
        field.Add(small);
        field.Add(fits);
        Assert.That(new[] { small.First, fits.First }, Is.EqualTo(new[] { 30, 35 }), "the gap is used again");
        Assert.That(new[] { a.First, c.First }, Is.EqualTo(new[] { 10, 60 }));
        Assert.That(Drawn().Count, Is.EqualTo(10 + 20 + 40 + 5 + 31 + 25));
        // The field was switched off and on again: everything is there.
        field.enabled = false;
        field.enabled = true;
        Assert.That(Drawn().Count, Is.EqualTo(10 + 20 + 40 + 5 + 31 + 25));
    }

    [Test]
    public void TheKindsMayChange_WhileTheTreesStand()
    {
        MakeField(0);
        TreeBatch group = Group(50, 0f, 0f);
        field.Add(group);
        TreeKind first = group.Kinds[0];
        Assert.That(Drawn().Count, Is.EqualTo(50));
        float radius = Radius(group, first);
        // The tree was modelled anew, twice as large: the ball a camera looks for grows with it.
        GeneratedWorld.Model(first, 0.8f, 6f, 20f);
        Assert.That(Drawn().Count, Is.EqualTo(50));
        Assert.That(Radius(group, first), Is.GreaterThan(radius * 1.5f));
    }

    private float Radius(TreeBatch group, TreeKind kind)
    {
        for (int t = 0; t < group.Count; t++)
            if (ReferenceEquals(group.Kinds[group.Trees[t].kind], kind))
                return field.Stand.Culler.Spots[field.Stand.SpotOf(group.First + t)].Radius / group.Trees[t].sizeX;
        Assert.Fail("no tree of this kind");
        return 0f;
    }

    [Test]
    public void WhoeverOwnsAGroup_DecidesWhatFellingOneMeans()
    {
        MakeField(3);
        TreeBatch group = Group(10, 0f, 0f);
        field.Add(group);
        var asked = new List<int>();
        group.Felled = asked.Add;
        field.SetStanding(group.First + 4, false);
        Assert.That(asked, Is.EqualTo(new[] { 4 }));
        Assert.That(field.IsStanding(group.First + 4), Is.True, "not before the owner says so");
        field.SetStanding(group.First + 4, true);
        field.SetStanding(1, false);
        Assert.That(asked.Count, Is.EqualTo(1));
        Assert.That(Drawn().Count, Is.EqualTo(12));
        Assert.That((Vector3)field.PlaceOf(group.First + 2).GetColumn(3), Is.EqualTo(new Vector3(group.Trees[2].x, group.Trees[2].y, group.Trees[2].z)));
    }

    [Test]
    public void TreesThatAreGoneBeforeTheFirstPicture_AreNotInIt()
    {
        MakeField(5);
        field.SetStanding(2, false);
        Assert.That(Drawn().Keys, Is.EquivalentTo(new[] { 0, 1, 3, 4 }));
    }

    [Test]
    public void ATreeThatShakes_IsForgottenWithItsGroup()
    {
        MakeField(0);
        TreeBatch group = Group(10, 0f, 0f), next = Group(10, 0f, 0f);
        field.Add(group);
        Drawn();
        field.FallingLeaves = false;
        field.Shake(group.First + 3, 1f);
        int spot = field.Stand.SpotOf(group.First + 3);
        Assert.That(field.Stand.ShakeOf(spot), Is.GreaterThan(0.5f));
        field.Remove(group);
        field.Add(next);
        Drawn();
        Assert.That(next.First, Is.Zero, "the same numbers");
        for (int i = 0; i < 10; i++) Assert.That(field.Stand.ShakeOf(i), Is.Zero);
    }
}
#endif
