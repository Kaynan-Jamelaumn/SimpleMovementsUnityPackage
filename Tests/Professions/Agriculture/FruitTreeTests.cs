#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace AgricultureSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of the fruit trees and berry bushes: the life of a fruit (every stage in its order, the seasons, a picked
    /// spot that bears again, fruit shaken off), what a hand gets, what is written down and saved, what a network session sends,
    /// and the items the fruit are.
    /// </summary>
    public class FruitTreeTests
    {
        private static readonly List<FruitCrop> Crops = FruitCrops.Defaults();
        private static FruitRules Rules => FruitRules.Default;

        private static FruitCrop Crop(TreeFruit fruit) => Crops.Find(c => c.fruit == fruit);

        private static FruitRules Seasons(int days = 12)
        {
            FruitRules rules = FruitRules.Default;
            rules.Seasons = true;
            rules.DaysPerSeason = days;
            return rules;
        }

        /// <summary>The farm hour of a moment of the year: 1.5 = the middle of the first summer.</summary>
        private static double Hour(double season, FruitRules rules) => season * rules.DaysPerSeason * 24.0;

        // ================================================================== the crops

        [Test]
        public void EveryFruitThatGrowsOnATreeOrBushHasACrop()
        {
            foreach (TreeSpecies species in LowPolyTreeCatalog.Species)
            {
                TreeFruit fruit = LowPolyTreeCatalog.Fruit(species);
                if (fruit != TreeFruit.None && LowPolyFruitBuilder.IsTreeFruit(fruit))
                    Assert.IsNotNull(Crop(fruit), $"{species} bears {fruit}, which has no crop");
            }
            var problems = new List<string>();
            foreach (FruitCrop c in Crops)
                c.Validate(problems);
            Assert.IsEmpty(problems);
            Assert.AreEqual(Crops.Count, Crops.Select(c => c.fruit).Distinct().Count(), "a fruit has two crops");
        }

        [Test]
        public void TheSettingsKnowEveryCropAndAProjectCanChangeOne()
        {
            FruitTreeSettings settings = ScriptableObject.CreateInstance<FruitTreeSettings>();
            foreach (FruitCrop c in Crops)
                Assert.IsNotNull(settings.CropOf(c.fruit), $"{c.fruit}");
            Assert.IsNull(settings.CropOf(TreeFruit.None));
            settings.fruits.Add(new FruitEntry { crop = new FruitCrop { fruit = TreeFruit.Apple, ripeDays = 99f } });
            settings.MarkChanged();
            Assert.AreEqual(99f, settings.CropOf(TreeFruit.Apple).ripeDays);
            Assert.AreEqual(Crop(TreeFruit.Pear).ripeDays, settings.CropOf(TreeFruit.Pear).ripeDays, "the others stay as they are built in");
            settings.AddMissing();
            Assert.AreEqual(Crops.Count, settings.fruits.Count);
            Assert.AreEqual(99f, settings.CropOf(TreeFruit.Apple).ripeDays, "filling the list up keeps what is there");
            UnityEngine.Object.DestroyImmediate(settings);
        }

        // ================================================================== a fruit's life

        [Test]
        public void ASpotNobodyTouchesRunsThroughEveryStageInItsOrder()
        {
            foreach (FruitCrop c in Crops)
                for (int spot = 0; spot < 4; spot++)
                {
                    SpotState last = FruitGrowth.At(c, Rules, 77, spot, 0.0);
                    var seen = new HashSet<FruitStage> { last.Stage };
                    for (double t = 0.5; t < c.LifeDays * 24.0 * 2.5; t += 0.5)
                    {
                        SpotState now = FruitGrowth.At(c, Rules, 77, spot, t);
                        seen.Add(now.Stage);
                        if (now.Stage == last.Stage)
                        {
                            Assert.GreaterOrEqual(now.Ripeness, last.Ripeness - 1e-4f, $"{c.fruit}: it does not grow younger ({now.Stage} at {t})");
                            Assert.GreaterOrEqual(now.Growth, last.Growth - 1e-4f, $"{c.fruit}: it does not shrink ({now.Stage} at {t})");
                        }
                        else
                        {
                            FruitStage next = last.Stage == FruitStage.Fallen || last.Stage == FruitStage.Overripe && !c.falls ? FruitStage.Empty : last.Stage + 1;
                            Assert.AreEqual(next, now.Stage, $"{c.fruit}: after {last.Stage}");
                            if (now.Stage >= FruitStage.Colouring && now.Stage != FruitStage.Empty)
                                Assert.Less(Mathf.Abs(now.Ripeness - last.Ripeness), 0.05f, $"{c.fruit}: its colour does not jump from {last.Stage} to {now.Stage}");
                        }
                        last = now;
                    }
                    Assert.AreEqual(c.falls ? 7 : 6, seen.Count, $"{c.fruit}: every stage is seen");
                }
        }

        [Test]
        public void ItIsTheSameOnEveryMachineAndDifferentOnEveryTree()
        {
            FruitCrop c = Crop(TreeFruit.Apple);
            int same = 0;
            for (int spot = 0; spot < 60; spot++)
            {
                SpotState a = FruitGrowth.At(c, Rules, 123, spot, 400.25), b = FruitGrowth.At(c, Rules, 123, spot, 400.25), other = FruitGrowth.At(c, Rules, 124, spot, 400.25);
                Assert.AreEqual(a.Stage, b.Stage);
                Assert.AreEqual(a.Ripeness, b.Ripeness);
                if (a.Stage == other.Stage && Mathf.Abs(a.Ripeness - other.Ripeness) < 0.02f)
                    same++;
            }
            Assert.Less(same, 30, "the next tree bears in the same way");
        }

        [Test]
        public void ANewWorldHasRipeFruitOnEveryTree()
        {
            foreach (FruitCrop c in Crops)
            {
                int ripe = 0, all = 0;
                for (int tree = 1; tree <= 100; tree++)
                {
                    int here = 0;
                    for (int spot = 0; spot < 40; spot++, all++)
                        if (FruitGrowth.At(c, Rules, tree * 7919, spot, 8.0).CanBePicked)
                            here++;
                    Assert.Greater(here, 3, $"{c.fruit}: tree {tree} has hardly a ripe fruit");
                    Assert.Less(here, 40, $"{c.fruit}: tree {tree} has nothing but ripe fruit");
                    ripe += here;
                }
                Assert.That(ripe / (float)all, Is.InRange(0.35f, 0.8f), $"{c.fruit}: how many hang ripe at once");
            }
        }

        [Test]
        public void APickedSpotIsEmptyFlowersAndBearsAgain()
        {
            foreach (FruitCrop c in Crops)
                for (int spot = 0; spot < 5; spot++)
                {
                    const double at = 1000.0;
                    var mark = new FruitMark(spot, FruitDeed.Picked, at);
                    Assert.AreEqual(FruitStage.Empty, FruitGrowth.At(c, Rules, 5, spot, at, mark).Stage, $"{c.fruit}: right after picking");
                    // (Each spot has its own pace: an eighth faster or slower.)
                    Assert.AreEqual(FruitStage.Flower, FruitGrowth.At(c, Rules, 5, spot, at + (c.restDays + c.flowerDays * 0.5) * 24.0, mark).Stage, $"{c.fruit}: it flowers");
                    Assert.IsFalse(FruitGrowth.At(c, Rules, 5, spot, at + c.RegrowDays * 24.0 * 0.7, mark).CanBePicked, $"{c.fruit}: too early");
                    Assert.IsTrue(FruitGrowth.At(c, Rules, 5, spot, at + c.RegrowDays * 24.0 * 1.15, mark).CanBePicked, $"{c.fruit}: it bears again");
                    // Before it was picked, the mark says nothing.
                    Assert.AreEqual(FruitGrowth.At(c, Rules, 5, spot, at - 30.0).Stage, FruitGrowth.At(c, Rules, 5, spot, at - 30.0, mark).Stage);
                }
        }

        [Test]
        public void AShakenFruitLiesInTheGrassRotsAndIsFollowedByANewOne()
        {
            FruitCrop c = Crop(TreeFruit.Apple);
            var mark = new FruitMark(3, FruitDeed.Shaken, 500.0, 0.8f);
            SpotState fresh = FruitGrowth.At(c, Rules, 9, 3, 500.1, mark);
            Assert.AreEqual(FruitStage.Fallen, fresh.Stage);
            Assert.IsTrue(fresh.CanBePicked);
            Assert.AreEqual(0.8f, fresh.Ripeness, 0.02f, "it is as ripe as it was on the tree");
            SpotState later = FruitGrowth.At(c, Rules, 9, 3, 500.0 + c.lyingDays * 24.0 * 0.85, mark);
            Assert.AreEqual(FruitStage.Fallen, later.Stage);
            Assert.Greater(later.Ripeness, 0.94f, "it rots");
            Assert.AreEqual(FruitStage.Empty, FruitGrowth.At(c, Rules, 9, 3, 500.0 + c.lyingDays * 24.0 * 1.2, mark).Stage);
            Assert.IsTrue(FruitGrowth.At(c, Rules, 9, 3, 500.0 + (c.lyingDays + c.RegrowDays) * 24.0 * 1.15, mark).CanBePicked);
        }

        [Test]
        public void TwiceTheSpeedIsHalfTheTime()
        {
            FruitCrop c = Crop(TreeFruit.Plum);
            FruitRules fast = Rules;
            fast.Speed = 2f;
            var mark = new FruitMark(0, FruitDeed.Picked, 0.0);
            Assert.AreEqual(FruitGrowth.RipeIn(c, Rules, 31, 0, 0.0, mark), FruitGrowth.RipeIn(c, fast, 31, 0, 0.0, mark) * 2.0, 1.0);
        }

        [Test]
        public void TheTimeUntilItIsRipeIsRight()
        {
            foreach (FruitRules rules in new[] { Rules, Seasons() })
                foreach (FruitCrop c in Crops)
                    for (int spot = 0; spot < 12; spot++)
                    {
                        double now = 100.0 + spot * 61.0, wait = FruitGrowth.RipeIn(c, rules, 17, spot, now);
                        Assert.IsFalse(double.IsInfinity(wait), $"{c.fruit}: it never bears");
                        Assert.IsTrue(FruitGrowth.At(c, rules, 17, spot, now + wait).CanBePicked, $"{c.fruit}: not ripe after {wait} hours");
                        if (wait > 1.0)
                            Assert.IsFalse(FruitGrowth.At(c, rules, 17, spot, now + wait - 0.6).CanBePicked, $"{c.fruit}: ripe before {wait} hours are over");
                    }
        }

        [Test]
        public void AMarkMattersUntilTheSpotHasBorneAgain()
        {
            foreach (FruitRules rules in new[] { Rules, Seasons() })
                foreach (FruitCrop c in Crops)
                    for (int spot = 0; spot < 6; spot++)
                    {
                        // (Picked when it is ripe, as it is.)
                        double at = Hour((c.ripeFrom + c.ripeUntil) * 0.5, rules), until = FruitGrowth.MattersFor(c, rules);
                        double wait = FruitGrowth.RipeIn(c, rules, 41, spot, at + 0.01, new FruitMark(spot, FruitDeed.Picked, at));
                        Assert.LessOrEqual(wait, until + 1.0, $"{c.fruit}: forgotten before it has borne again");
                    }
        }

        // ================================================================== the seasons

        [Test]
        public void WithTheSeasonsTreesBlossomInSpringAndBearInTheirTime()
        {
            FruitRules rules = Seasons();
            foreach (FruitCrop c in Crops.Where(c => !c.allYear))
            {
                int Ripe(double season) => Enumerable.Range(0, 40).Count(spot => FruitGrowth.At(c, rules, 3, spot, Hour(season, rules)).CanBePicked);
                int Flowers(double season) => Enumerable.Range(0, 40).Count(spot => FruitGrowth.At(c, rules, 3, spot, Hour(season, rules)).Stage == FruitStage.Flower);
                // (From the second year on: the first winter has no last year.)
                double middle = (c.ripeFrom + c.ripeUntil) * 0.5 + 4.0;
                Assert.Greater(Ripe(middle), 34, $"{c.fruit}: in the middle of its time nearly every spot is ripe");
                // (Last year's oranges still hang among this year's flowers.)
                if (c.ripeUntil < 4f + c.blossoms - 0.2f)
                    Assert.AreEqual(0, Ripe(4.0 + c.blossoms + 0.05), $"{c.fruit}: nothing is ripe while it blossoms");
                Assert.Greater(Flowers(4.0 + c.blossoms + 0.1), 10, $"{c.fruit}: it blossoms");
            }
            FruitCrop coconut = Crop(TreeFruit.Coconut);
            for (double season = 0.1; season < 4.0; season += 0.3)
                Assert.Greater(Enumerable.Range(0, 40).Count(s => FruitGrowth.At(coconut, rules, 3, s, Hour(season, rules)).CanBePicked), 2, $"coconuts hang there all year (season {season})");
        }

        [Test]
        public void PickedInItsSeasonATreeWaitsForNextYearAndABushBearsAgain()
        {
            FruitRules rules = Seasons();
            FruitCrop apple = Crop(TreeFruit.Apple), raspberry = Crop(TreeFruit.Raspberry);
            double picked = Hour(2.0, rules);
            Assert.AreEqual(FruitStage.Empty, FruitGrowth.At(apple, rules, 3, 1, Hour(2.6, rules), new FruitMark(1, FruitDeed.Picked, picked)).Stage);
            Assert.IsTrue(FruitGrowth.At(apple, rules, 3, 1, Hour(6.3, rules), new FruitMark(1, FruitDeed.Picked, picked)).CanBePicked, "next autumn there are apples again");
            double early = Hour(raspberry.ripeFrom + 0.2, rules);
            double again = FruitGrowth.RipeIn(raspberry, rules, 3, 1, early + 0.1, new FruitMark(1, FruitDeed.Picked, early));
            Assert.Less(again, raspberry.RegrowDays * 24.0 * 1.3, "a raspberry bush bears again in the same summer");
        }

        [Test]
        public void ATreeWearsItsSeason()
        {
            FruitCrop c = Crop(TreeFruit.Apple);
            FruitRules rules = Seasons();
            bool All(TreeFoliage f) => true;
            TreeFoliage At(double season, bool snow = true) => FruitGrowth.Wears(c, rules, 3, Hour(season, rules), All, snow);
            Assert.AreEqual(TreeFoliage.Blossom, At(4.4));
            Assert.AreEqual(TreeFoliage.Green, At(1.5));
            Assert.AreEqual(TreeFoliage.Autumn, At(2.6));
            Assert.AreEqual(TreeFoliage.Winter, At(3.5));
            Assert.AreEqual(TreeFoliage.Bare, At(3.5, false));
            Assert.AreEqual(TreeFoliage.Green, FruitGrowth.Wears(c, Rules, 3, Hour(3.5, rules), All, true), "without the seasons it is always green");
            Assert.AreEqual(TreeFoliage.Green, FruitGrowth.Wears(c, rules, 3, Hour(3.5, rules), f => f == TreeFoliage.Green, true), "an evergreen stays green");
        }

        // ================================================================== what a hand gets

        [Test]
        public void ARipeFruitIsTheBest()
        {
            SpotState S(FruitStage stage, float ripeness) => new SpotState { Stage = stage, Ripeness = ripeness, Growth = 1f };
            for (int spot = 0; spot < 20; spot++)
            {
                float ripe = FruitGrowth.Quality(S(FruitStage.Ripe, 0.8f), 1, spot, 50.0);
                Assert.That(ripe, Is.InRange(0.7f, 1f));
                Assert.Less(FruitGrowth.Quality(S(FruitStage.Colouring, 0.67f), 1, spot, 50.0), ripe - 0.2f, "not ripe yet");
                Assert.Less(FruitGrowth.Quality(S(FruitStage.Overripe, 0.93f), 1, spot, 50.0), ripe - 0.2f, "overripe");
                Assert.Less(FruitGrowth.Quality(S(FruitStage.Fallen, 0.8f), 1, spot, 50.0), ripe, "bruised");
            }
            Assert.AreEqual(ProduceStage.Mature, FruitGrowth.ProduceStageOf(S(FruitStage.Colouring, 0.68f)));
            Assert.AreEqual(ProduceStage.Ripe, FruitGrowth.ProduceStageOf(S(FruitStage.Ripe, 0.8f)));
            Assert.AreEqual(ProduceStage.Overripe, FruitGrowth.ProduceStageOf(S(FruitStage.Overripe, 0.9f)));
        }

        [Test]
        public void OnlyWhatIsRipeOrNearlySoCanBePicked()
        {
            foreach (FruitCrop c in Crops)
                for (double t = 0.0; t < c.LifeDays * 24.0; t += 1.0)
                {
                    SpotState s = FruitGrowth.At(c, Rules, 6, 2, t);
                    if (s.Stage == FruitStage.Ripe || s.Stage == FruitStage.Overripe)
                        Assert.IsTrue(s.CanBePicked, $"{c.fruit}: {s.Stage}");
                    if (s.Stage == FruitStage.Empty || s.Stage == FruitStage.Flower || s.Stage == FruitStage.Green)
                        Assert.IsFalse(s.CanBePicked, $"{c.fruit}: {s.Stage}");
                }
        }

        [Test]
        public void AHandTakesAsManyAsTheCropSays()
        {
            foreach (FruitCrop c in Crops)
                for (int spot = 0; spot < 200; spot++)
                    Assert.That(FruitGrowth.Pieces(c, 8, spot, 30.0), Is.InRange(c.piecesMin, c.piecesMax), $"{c.fruit}");
        }

        [Test]
        public void TheWordsForWaitingAreRight()
        {
            Assert.AreEqual("Ripe in a moment", FruitWords.Waiting(0.3));
            Assert.AreEqual("Ripe in an hour", FruitWords.Waiting(1.2));
            Assert.AreEqual("Ripe in 14 hours", FruitWords.Waiting(14.2));
            Assert.AreEqual("Ripe in 3 days", FruitWords.Waiting(70.0));
            Assert.AreEqual("No fruit", FruitWords.Waiting(double.PositiveInfinity));
        }

        // ================================================================== written down and sent

        [Test]
        public void AnyTreeIsKnownByItsPlace()
        {
            FruitPlace a = FruitPlace.Of("World", new Vector3(12.34f, 5f, -7.89f), TreeFruit.Apple), same = FruitPlace.Of("World", new Vector3(12.34f, 9f, -7.89f), TreeFruit.Apple);
            Assert.AreEqual(a, same, "how high the ground is does not matter");
            Assert.AreEqual(a.Number, same.Number);
            Assert.AreNotEqual(a, FruitPlace.Of("World", new Vector3(13f, 5f, -7.89f), TreeFruit.Apple));
            Assert.AreNotEqual(a, FruitPlace.Of("Cellar", new Vector3(12.34f, 5f, -7.89f), TreeFruit.Apple));
            Assert.AreNotEqual(a.Number, FruitPlace.Of("World", new Vector3(12.34f, 5f, -7.89f), TreeFruit.Pear).Number);
        }

        [Test]
        public void WhatWasPickedIsReadAsItWasWritten()
        {
            var marks = new List<FruitMark> { new FruitMark(12, FruitDeed.Picked, 483.25), new FruitMark(13, FruitDeed.Shaken, 484.5, 0.78f), new FruitMark(0, FruitDeed.Picked, 12345.678) };
            string line = FruitBook.Line(marks);
            Assert.AreEqual("12P483.25 13S484.5r78 0P12345.678", line);
            var read = new List<FruitMark>();
            FruitBook.Parse(line, read);
            Assert.AreEqual(3, read.Count);
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(marks[i].Spot, read[i].Spot);
                Assert.AreEqual(marks[i].Deed, read[i].Deed);
                Assert.AreEqual(marks[i].At, read[i].At, 0.001);
                Assert.AreEqual(marks[i].Ripeness, read[i].Ripeness, 0.006f);
            }
            read.Clear();
            FruitBook.Parse("  P5 xP3 4Pabc 7P1e999 9P20 -3P4 5S", read);
            Assert.AreEqual(1, read.Count, "what cannot be read is left out");
            Assert.AreEqual(9, read[0].Spot);
        }

        [Test]
        public void ASessionTellsWhatWasPickedInMessagesOfASize()
        {
            var trees = new List<FruitMessage.Tree>();
            for (int t = 0; t < 60; t++)
                trees.Add(new FruitMessage.Tree
                {
                    Place = new FruitPlace("World", t * 50 - 1000, 300 - t, t % 2 == 0 ? TreeFruit.Apple : TreeFruit.Cherry),
                    Marks = Enumerable.Range(0, 30).Select(i => new FruitMark(i * 2, i % 3 == 0 ? FruitDeed.Shaken : FruitDeed.Picked, 900.0 - i, 0.8f)).ToList(),
                });
            var area = new FruitMessage.Area { X = 1f, Z = 2f, Radius = 110f };
            List<byte[]> messages = FruitMessage.Pack(1000.0, trees, area);
            Assert.Greater(messages.Count, 1);
            var read = new List<FruitMessage.Tree>();
            for (int i = 0; i < messages.Count; i++)
            {
                Assert.LessOrEqual(messages[i].Length, FruitMessage.MostBytes);
                Assert.IsTrue(FruitMessage.Read(messages[i], "World", out double now, out FruitMessage.Area? of, read));
                Assert.AreEqual(1000.0, now);
                Assert.AreEqual(i == 0, of.HasValue, "only the first one clears the area");
            }
            Assert.AreEqual(60, read.Count);
            for (int t = 0; t < 60; t++)
            {
                Assert.AreEqual(trees[t].Place, read[t].Place);
                Assert.AreEqual(30, read[t].Marks.Count);
                Assert.AreEqual(trees[t].Marks[7].Spot, read[t].Marks[7].Spot);
                Assert.AreEqual(trees[t].Marks[7].Deed, read[t].Marks[7].Deed);
                Assert.AreEqual(trees[t].Marks[7].At, read[t].Marks[7].At, 0.01);
                Assert.AreEqual(0.8f, read[t].Marks[7].Ripeness, 0.01f);
            }
            Assert.AreEqual(1, FruitMessage.Pack(5.0, new List<FruitMessage.Tree>(), area).Count, "an area where nothing was picked is told, too");
        }

        [Test]
        public void ADamagedMessageIsNoneAtAll()
        {
            byte[] good = FruitMessage.Pack(10.0, new[] { new FruitMessage.Tree { Place = new FruitPlace("World", 1, 2, TreeFruit.Apple), Marks = new List<FruitMark> { new FruitMark(1, FruitDeed.Picked, 9.0) } } })[0];
            var read = new List<FruitMessage.Tree>();
            Assert.IsTrue(FruitMessage.Read(good, "World", out _, out _, read));
            for (int length = 0; length < good.Length; length++)
            {
                read.Clear();
                Assert.IsFalse(FruitMessage.Read(good.Take(length).ToArray(), "World", out _, out _, read), $"cut off after {length} bytes");
                Assert.IsEmpty(read);
            }
            Assert.IsFalse(FruitMessage.Read(null, "World", out _, out _, read));
            byte[] other = (byte[])good.Clone();
            other[0] = 9;
            Assert.IsFalse(FruitMessage.Read(other, "World", out _, out _, read), "another version");
        }

        // ================================================================== the items

        [Test]
        public void EveryLookOfEveryFruitIsAnItemWithAnIdOfItsOwn()
        {
            var ids = new HashSet<string>();
            foreach (FruitCrop c in Crops)
                for (int variety = 0; variety < LowPolyFruitBuilder.Varieties(c.fruit); variety++)
                {
                    FruitItemData d = FruitItems.Data(c.fruit, variety);
                    Assert.IsNotNull(d, $"{c.fruit} {variety}");
                    Assert.AreEqual(variety, d.variety, $"{c.fruit} {variety}: it has the data of another one");
                    Assert.IsTrue(ids.Add(FruitItems.IdOf(c.fruit, variety)), $"{d.key} is there twice");
                    Assert.Greater(d.food, 0f);
                    Assert.Greater(d.price, 0f);
                    Assert.IsNotEmpty(d.name);
                    Assert.IsNotEmpty(d.description);
                }
            Assert.AreEqual(FruitItems.All.Count, ids.Count);
            Assert.IsNull(FruitItems.Resolve("fruit:nothing"));
            Assert.IsNull(FruitItems.Resolve("ingredient:sage"));
        }

        [Test]
        public void AFruitItemHasAModelThatCanBePickedUp()
        {
            foreach (FruitItemData d in FruitItems.All)
            {
                ItemSO item = FruitItems.Item(d.fruit, d.variety);
                Assert.IsNotNull(item, d.key);
                Assert.AreSame(item, FruitItems.Resolve(FruitItems.IdOf(d.fruit, d.variety)), $"{d.key}: its id finds it");
                Assert.IsNotNull(item.Prefab, $"{d.key}: no model");
                Assert.IsNotNull(item.Prefab.GetComponent<ItemPickable>(), $"{d.key}: it cannot be picked up again");
                Assert.IsNotNull(item.Prefab.GetComponent<Collider>(), $"{d.key}: nothing to aim at");
                Mesh mesh = item.Prefab.GetComponent<MeshFilter>().sharedMesh;
                Assert.Greater(mesh.vertexCount, 50, d.key);
                Vector3 size = mesh.bounds.size;
                Assert.That(Mathf.Max(size.x, Mathf.Max(size.y, size.z)), Is.InRange(0.04f, 0.6f), $"{d.key}: how big it is");
            }
        }

        [Test]
        public void ItsPictureShowsTheFruit()
        {
            foreach (FruitItemData d in FruitItems.All)
            {
                const int side = 48;
                Color32[] picture = FruitIcon.Paint(d.fruit, d.variety, side);
                Assert.AreEqual(side * side, picture.Length, d.key);
                foreach (int corner in new[] { 0, side - 1, side * (side - 1), side * side - 1 })
                    Assert.Less(picture[corner].a, 40, $"{d.key}: its background is clear");
                float covered = picture.Count(p => p.a > 200) / (float)picture.Length;
                Assert.That(covered, Is.InRange(0.18f, 0.85f), $"{d.key}: how much of the picture it fills");
            }
        }
    }
}
#endif
