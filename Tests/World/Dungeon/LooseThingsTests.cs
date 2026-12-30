#if UNITY_INCLUDE_TESTS
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProceduralDungeon;
using UnityEngine;

namespace ProceduralDungeon.Tests
{
    /// <summary>
    /// Edit Mode tests of what players can take off tables and shelves and gather from plants: everything that lies loose on a
    /// built-in model is a real item (or money) with a picture and a model of its own, taking one thing removes that thing and
    /// nothing else (its light goes out, a box that only it stood in is out of the way), the same seed finds the same, all of it
    /// is within an arm's reach, a dungeon's switches count, and the herbs of the deep grow in caves only.
    /// </summary>
    public class LooseThingsTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void Clean()
        {
            foreach (GameObject go in made)
                if (go != null)
                    Object.DestroyImmediate(go);
            made.Clear();
        }

        private GameObject Make(DungeonPrimitive kind, int version)
        {
            GameObject go = new DungeonPrimitives(null).Create(kind, kind.ToString(), Color.white, 0f, version);
            made.Add(go);
            return go;
        }

        private static IEnumerable<(PropModels.Model model, int version, PropDesign design)> Designs()
        {
            foreach (PropModels.Model m in PropModels.All)
                for (int v = 0; v < m.Versions; v++)
                    yield return (m, v, m.Design(new PropPalette(), v, m.Sized ? 4.5f : 0f));
        }

        private static bool Takeable(string id)
        {
            LooseThing kind = Goods.Thing(id);
            return kind == null || kind.canBeTaken;
        }

        [Test]
        public void EverythingThatLiesLooseIsARealItem()
        {
            var ids = new HashSet<string>();
            int things = 0;
            foreach ((PropModels.Model model, int version, PropDesign d) in Designs())
                foreach (PropThing t in d.Things)
                {
                    things++;
                    Assert.IsFalse(string.IsNullOrWhiteSpace(t.Id), $"{model.Name}, version {version}: a thing without a name");
                    Assert.Greater(t.Count, 0, $"{model.Name}: '{t.Id}'");
                    ids.Add(t.Id);
                }
            Assert.Greater(things, 1500, "the models have many loose things");
            foreach (string id in ids)
            {
                LooseThing kind = Goods.Thing(id);
                if (kind == null || (kind.canBeTaken && kind.finds.Count == 0))
                    Assert.IsTrue(Goods.IsMoney(id) || Goods.Item(id) != null, $"'{id}' is no item, and nobody says what it is");
            }
            foreach (LooseThing kind in Goods.Things)
                foreach (Find f in kind.finds)
                    Assert.IsNotNull(Goods.NameOf(f.id), $"'{kind.name}' may turn out to be '{f.id}', which does not exist");
        }

        [Test]
        public void EveryThingIsOneWholePieceOfItsModel()
        {
            foreach ((PropModels.Model model, int version, PropDesign d) in Designs())
            {
                int last = 0;
                foreach (PropThing t in d.Things)
                {
                    PropPiece p = t.Piece;
                    string what = $"{model.Name}, version {version}: '{t.Id}'";
                    Assert.IsTrue(p.from >= last && p.to > p.from && p.to <= d.Mesh.VertexCount, $"{what} is drawn in one go, after the one before it");
                    last = p.to;
                    bool any = false;
                    for (int f = 0; f < PropMesh.Finishes; f++)
                    {
                        IReadOnlyList<int> corners = d.Mesh.Triangles((PaintFinish)f);
                        for (int i = p.first[f]; i < p.end[f]; i++)
                        {
                            any = true;
                            Assert.IsTrue(corners[i] >= p.from && corners[i] < p.to, $"{what}: one of its triangles is part of something else");
                        }
                    }
                    Assert.IsTrue(any, $"{what} can be seen");
                }
            }
        }

        [Test]
        public void WhatCanBeTakenIsWithinReach()
        {
            foreach ((PropModels.Model model, int version, PropDesign d) in Designs())
                foreach (PropThing t in d.Things)
                    if (Takeable(t.Id))
                        Assert.Less(t.Piece.bounds.center.y, 2.5f, $"{model.Name}, version {version}: '{t.Id}' hangs too high for anybody's arm");
        }

        [Test]
        public void TakingAThingTakesNothingElse()
        {
            GameObject table = Make(DungeonPrimitive.LongTable, 0);
            var things = table.GetComponentInChildren<LooseThings>(true);
            Assert.IsNotNull(things, "a laid table has things on it");
            var seen = things.GetComponentInParent<MeshFilter>(true);
            int whole = Corners(seen.sharedMesh), left = things.Left;
            Assert.Greater(left, 10, "plates, mugs, bread...");
            int which = Enumerable.Range(0, things.Count).First(things.Has);
            PropPiece piece = things.Places[which].piece;
            int own = 0;
            for (int f = 0; f < PropMesh.Finishes; f++)
                own += piece.end[f] - piece.first[f];
            var gone = new byte[(things.Count + 7) / 8];
            gone[which >> 3] |= (byte)(1 << (which & 7));
            things.Apply(gone);
            Assert.IsFalse(things.Has(which), "it is gone");
            Assert.AreEqual(left - 1, things.Left, "the others are there still");
            Assert.AreEqual(whole - own, Corners(seen.sharedMesh), "only its own triangles have gone");
            things.Apply(null);
            Assert.AreEqual(left, things.Left);
            Assert.AreEqual(whole, Corners(seen.sharedMesh), "and it can be put back");
        }

        private static int Corners(Mesh mesh)
        {
            int n = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
                n += (int)mesh.GetIndexCount(s);
            return n;
        }

        [Test]
        public void WhatWasTakenInTheOpenWorldStaysGone()
        {
            // Chunks of an endless world are taken down and built again: the same place remembers, another one does not.
            var maker = new DungeonPrimitives(null, DungeonType.Classic);
            Vector3 here = new Vector3(812.3f, 14f, -455.1f), there = here + Vector3.right * 20f;
            LooseThings At(Vector3 place)
            {
                LooseThings t = maker.Create(DungeonPrimitive.HerbPatch, "Herbs", Color.white, 0f, 0).GetComponentInChildren<LooseThings>(true);
                t.transform.root.position = place;
                t.OnTakenFromPool();   // (what an endless world calls once it is placed)
                return t;
            }
            LooseThings herbs = At(here), others = null, again = null;
            try
            {
                int all = herbs.Left, first = 0;
                Assert.Greater(all, 1, "herbs to gather");
                while (!herbs.Has(first))
                    first++;
                herbs.Recall(new[] { new KeyValuePair<int, float>(first, 0f) });   // (as if a player had just gathered it)
                Assert.AreEqual(all - 1, herbs.Left);
                Object.DestroyImmediate(herbs.transform.root.gameObject);

                again = At(here);
                Assert.AreEqual(all - 1, again.Left, "what was gathered here is not there again");
                Assert.IsFalse(again.Has(first));
                others = At(there);
                Assert.AreEqual(all, others.Left, "nobody was at the other place");
                again.OnReturnedToPool();
                again.transform.root.position = there + Vector3.right * 20f;
                again.OnTakenFromPool();
                Assert.AreEqual(all, again.Left, "the same object somewhere else is as new");
            }
            finally
            {
                foreach (LooseThings t in new[] { herbs, others, again })
                    if (t != null)
                    {
                        t.Restock();
                        Object.DestroyImmediate(t.transform.root.gameObject);
                    }
            }
        }

        [Test]
        public void ALanternTakesItsLightAlong()
        {
            GameObject lantern = Make(DungeonPrimitive.Lantern, 0);
            var light = lantern.GetComponentInChildren<Light>(true);
            Assert.IsTrue(light.gameObject.activeSelf, "it burns");
            lantern.GetComponentInChildren<LooseThings>(true).Apply(new byte[] { 1 });
            Assert.IsFalse(light.gameObject.activeSelf, "it is dark where it stood");
        }

        [Test]
        public void NobodyRunsIntoWhatIsGone()
        {
            GameObject bucket = Make(DungeonPrimitive.Bucket, 0);
            BoxCollider solid = bucket.GetComponents<BoxCollider>().First(b => !b.isTrigger);
            Assert.IsTrue(solid.enabled);
            bucket.GetComponentInChildren<LooseThings>(true).Apply(new byte[] { 1 });
            Assert.IsFalse(solid.enabled, "the bucket is gone, and so is its box");
            // A table stays in the way, whatever is on it.
            GameObject table = Make(DungeonPrimitive.LongTable, 0);
            var things = table.GetComponentInChildren<LooseThings>(true);
            things.Apply(Enumerable.Repeat((byte)255, (things.Count + 7) / 8).ToArray());
            Assert.AreEqual(0, things.Left);
            Assert.IsTrue(table.GetComponents<BoxCollider>().Any(b => !b.isTrigger && b.enabled), "the table itself");
        }

        [Test]
        public void TheSameSeedFindsTheSame()
        {
            var a = Make(DungeonPrimitive.PotionShelf, 0).GetComponentInChildren<LooseThings>(true);
            var b = Make(DungeonPrimitive.PotionShelf, 0).GetComponentInChildren<LooseThings>(true);
            var different = new HashSet<string>();
            for (int seed = 1; seed <= 12; seed++)
            {
                a.Setup(seed);
                b.Setup(seed);
                string names = string.Join(", ", Enumerable.Range(0, a.Count).Select(a.NameAt));
                Assert.AreEqual(names, string.Join(", ", Enumerable.Range(0, b.Count).Select(b.NameAt)), $"seed {seed}");
                different.Add(names);
            }
            Assert.Greater(different.Count, 9, "another shelf holds other flasks");
        }

        [Test]
        public void ADungeonsSwitchesCount()
        {
            GameObject patch = Make(DungeonPrimitive.HerbPatch, 0), table = Make(DungeonPrimitive.LongTable, 0);
            LooseThings herbs = patch.GetComponentInChildren<LooseThings>(true), things = table.GetComponentInChildren<LooseThings>(true);
            int all = things.Left, plants = herbs.Left;
            Assert.Greater(plants, 2, "a patch of herbs to gather");

            DungeonThings.Fill(table, 5u, new DungeonThingSettings { canBeTaken = false });
            DungeonThings.Fill(patch, 5u, new DungeonThingSettings { canBeTaken = false });
            Assert.AreEqual(0, things.Left, "nothing can be taken");
            Assert.AreEqual(plants, herbs.Left, "what grows can still be gathered");

            DungeonThings.Fill(patch, 5u, new DungeonThingSettings { canBeGathered = false });
            Assert.AreEqual(0, herbs.Left, "nothing can be gathered");

            DungeonThings.Fill(table, 5u, new DungeonThingSettings { there = 0.5f });
            Assert.IsTrue(things.Left > all * 0.2f && things.Left < all * 0.8f, $"about half of it is there ({things.Left} of {all})");
            DungeonThings.Fill(table, 5u, new DungeonThingSettings());
            Assert.AreEqual(all, things.Left);
        }

        [Test]
        public void AWholePropCanBeTaken()
        {
            GameObject boulder = Make(DungeonPrimitive.Boulder, 0);
            DungeonThings all = DungeonThings.Fill(boulder, 3u, null, new PropTaking { take = PropTake.TheWholeProp, finds = new List<Find> { new Find("skull") }, count = new IntRange(2, 2) });
            LooseThings things = all.Holders[0];
            Assert.AreEqual(1, things.Left);
            Assert.AreEqual("Skull ×2", things.NameAt(0));
            things.Apply(new byte[] { 1 });
            Assert.IsTrue(boulder.GetComponentsInChildren<Renderer>(true).All(r => !r.enabled), "nothing is seen of it");
            Assert.IsTrue(boulder.GetComponentsInChildren<Collider>(true).All(c => !c.enabled), "nobody runs into it");
        }

        [Test]
        public void EveryItemOfThemHasAPictureOfItsOwn()
        {
            var ids = Goods.All.Select(g => g.id).Concat(AlchemyDefaults.Ingredients().Where(p => p.kind == MaterialKind.Herb).Select(p => AlchemyItems.IngredientPrefix + p.id)).ToList();
            var pictures = new Dictionary<string, string>();
            foreach (string id in ids)
            {
                PropMesh shape = GoodsLook.Shape(id);
                Assert.IsNotNull(shape, $"'{id}' has no shape");
                Assert.Less(shape.VertexCount, 6000, $"'{id}' is a small thing");
                Color32[] picture = PropIcon.Paint(shape, 48, GoodsLook.Turn(shape));
                int painted = picture.Count(c => c.a > 128);
                Assert.Greater(painted, picture.Length / 25, $"'{id}': there is something to see");
                string look = string.Join("", picture.Select(c => (char)(c.a > 128 ? 32 + (c.r >> 4) * 3 + (c.g >> 4) * 5 + (c.b >> 4) : 31)));
                Assert.IsFalse(pictures.TryGetValue(look, out string other), $"'{id}' looks exactly like '{other}'");
                pictures[look] = id;
            }
        }

        [Test]
        public void TheHerbsOfTheDeepGrowInCavesOnly()
        {
            var deep = new HashSet<DungeonPrimitive>(PropModels.All.Where(m => m.Group == PropModels.CavePlants).Select(m => m.Kind));
            Assert.GreaterOrEqual(deep.Count, 15);
            int found = 0;
            foreach (DungeonType type in System.Enum.GetValues(typeof(DungeonType)))
            {
                var profile = ScriptableObject.CreateInstance<DungeonProfile>();
                DungeonTypes.Apply(profile, type);
                CompiledProfile p = CompiledProfile.Compile(profile);
                foreach (PropInfo e in p.Props)
                    if (deep.Contains(e.Placeholder))
                    {
                        found++;
                        Assert.IsTrue(e.Types == DungeonTypeMask.FungalHive || (e.Styles != 0 && (e.Styles & ~ZoneMask.Cavern) == 0), $"{type}: '{e.Name}' would grow in rooms that somebody built");
                    }
                Object.DestroyImmediate(profile);
            }
            Assert.Greater(found, 0, "caves have them");
        }
    }
}
#endif
