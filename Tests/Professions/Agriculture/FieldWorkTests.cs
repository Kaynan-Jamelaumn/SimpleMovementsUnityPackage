#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace AgricultureSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of working a field in the world (plain C#: no scene): what each thing in hand does to the spot aimed
    /// at, what the hands do, why something cannot be done (only from what can be seen), and the requests sent to the rules.
    /// </summary>
    public class AgricultureFieldWorkTests
    {
        private static readonly AgriCatalog Cat = AgriCatalog.BuiltIn();

        // Never a cause, a remedy or a number in what the hints say.
        private static readonly Regex Hidden = new Regex(
            @"nitrogen|phosph|potass|calcium|magnes|sulfur|\biron\b|deficien|\bacid|alkal|\bph\b|\bneeds?\b|\blacks?\b|too much|too little|should|because|\d",
            RegexOptions.IgnoreCase);

        private static PlantState Plant(string species, PlantStage stage, float size = 0.6f, int id = 7)
        {
            var p = new PlantState { id = id, species = species, stage = stage, size = size, position = new Vector2(0.5f, 0.5f), planted = 1.0, last = 1.0 };
            p.Repair();
            p.data = Cat.Species(species);
            Assert.IsNotNull(p.data, $"no species '{species}'");
            return p;
        }

        private static FruitState Piece(int id, ProduceStage stage) => new FruitState { id = id, stage = stage, size = 0.8f, slot = id * 0.2f };

        private static FieldAim Aim(PlantState p = null, bool ground = false, FruitState piece = null) => new FieldAim
        {
            onField = true,
            ground = ground,
            spot = p != null ? p.position : new Vector2(0.2f, 0.2f),
            cell = 3,
            plant = p,
            piece = piece,
            inReach = true,
        };

        private static HeldThing Tool(FarmToolKind k, int count = 1) =>
            new HeldThing { kind = HeldKind.Tool, tool = k, id = k.ToString().ToLowerInvariant(), name = k.ToString(), count = count };

        private static HeldThing Seeds(string species, int count) => new HeldThing { kind = HeldKind.Seeds, id = species, name = species, count = count };

        private static HeldThing Material(string id, int count = 5)
        {
            SoilAmendmentData a = Cat.Amendment(id);
            Assert.IsNotNull(a, $"no material '{id}'");
            return new HeldThing { kind = HeldKind.Material, id = id, material = a, name = a.name, count = count };
        }

        private static HeldThing Can(float litres) => new HeldThing { kind = HeldKind.Water, id = "watering_can", name = "Watering Can", litres = litres, spread = 0.4f, count = 1 };

        private static List<FieldChoice> Uses(HeldThing held, FieldAim aim)
        {
            var list = new List<FieldChoice>();
            FieldWork.UseChoices(held, aim, list);
            return list;
        }

        private static List<FieldChoice> Hands(FieldAim aim)
        {
            var list = new List<FieldChoice>();
            FieldWork.HandChoices(aim, list);
            return list;
        }

        private static bool Has(List<FieldChoice> list, FarmActionKind kind)
        {
            foreach (FieldChoice c in list)
                if (c.kind == kind && c.local == FieldLocal.None) return true;
            return false;
        }

        private static FieldChoice First(List<FieldChoice> list, FarmActionKind kind)
        {
            foreach (FieldChoice c in list)
                if (c.kind == kind && c.local == FieldLocal.None) return c;
            Assert.Fail($"no {kind} among {string.Join(", ", list.ConvertAll(c => c.verb))}");
            return default;
        }

        // ================================================================== the thing in hand
        [Test]
        public void HoeTillsRowsAndClearsStones()
        {
            HeldThing hoe = Tool(FarmToolKind.Hoe);
            Assert.IsTrue(FieldWork.AimsAtGround(hoe), "a hoe works the soil past the plants");
            List<FieldChoice> u = Uses(hoe, Aim());
            Assert.AreEqual(FarmActionKind.Till, u[0].kind);
            Assert.IsTrue(u[0].repeat, "held down, a hoe tills a row");
            Assert.AreEqual(FarmActionKind.ClearStones, u[1].kind);
            Assert.AreEqual(2, u.Count);
        }

        [Test]
        public void ShovelLiftsAPlantButDigsBareSoil()
        {
            HeldThing shovel = Tool(FarmToolKind.Shovel);
            Assert.IsFalse(FieldWork.AimsAtGround(shovel), "a shovel aims at plants first");
            List<FieldChoice> onPlant = Uses(shovel, Aim(Plant("carrot", PlantStage.Vegetative)));
            Assert.AreEqual(FarmActionKind.HarvestPlant, onPlant[0].kind);
            Assert.IsTrue(onPlant[0].needsPlant);
            List<FieldChoice> onSoil = Uses(shovel, Aim());
            Assert.AreEqual(FarmActionKind.Dig, onSoil[0].kind);
            Assert.AreEqual(FieldHold.Seconds, onSoil[0].hold, "the time held is how deep it digs");
            Assert.IsTrue(Has(onSoil, FarmActionKind.Till) && Has(onSoil, FarmActionKind.ClearStones));
        }

        [Test]
        public void ShearsCutTheWayThePlantGrows()
        {
            List<FieldChoice> woody = Uses(Tool(FarmToolKind.PruningShears), Aim(Plant("tomato", PlantStage.Vegetative)));
            List<FieldChoice> soft = Uses(Tool(FarmToolKind.PruningShears), Aim(Plant("carrot", PlantStage.Vegetative)));
            Assert.AreEqual(6, woody.Count);
            Assert.AreEqual(6, soft.Count);
            Assert.AreEqual((int)PruneKind.Thin, woody[0].option, "a climbing tomato is thinned first");
            Assert.AreEqual((int)PruneKind.Pinch, soft[0].option, "a soft plant is pinched first");
            foreach (FieldChoice c in woody) Assert.AreEqual(FarmActionKind.Prune, c.kind);
            Assert.AreEqual("Aim at a plant", FieldWork.Blocked(woody[0], Aim(), Tool(FarmToolKind.PruningShears)));
        }

        [Test]
        public void BrushTakesPollenThenGivesIt()
        {
            FieldAim aim = Aim(Plant("tomato", PlantStage.Flowering));
            Assert.AreEqual(FarmActionKind.CollectPollen, Uses(Tool(FarmToolKind.PollinationBrush), aim)[0].kind);
            aim.pollen = true;
            Assert.AreEqual(FarmActionKind.Pollinate, Uses(Tool(FarmToolKind.PollinationBrush), aim)[0].kind);
        }

        [Test]
        public void StakesRunOutAndAPlantIsStakedOnce()
        {
            PlantState p = Plant("tomato", PlantStage.Vegetative);
            FieldChoice stake = Uses(Tool(FarmToolKind.Stakes, 3), Aim(p))[0];
            Assert.AreEqual(FarmActionKind.Support, stake.kind);
            Assert.IsNull(FieldWork.Blocked(stake, Aim(p), Tool(FarmToolKind.Stakes, 3)));
            Assert.AreEqual("No stakes left", FieldWork.Blocked(stake, Aim(p), Tool(FarmToolKind.Stakes, 0)));
            p.supported = true;
            Assert.AreEqual("It has a stake", FieldWork.Blocked(stake, Aim(p), Tool(FarmToolKind.Stakes, 3)));
        }

        [Test]
        public void SeedsAreSownInRowsUntilNoneAreLeft()
        {
            HeldThing seeds = Seeds("carrot", 12);
            Assert.IsTrue(FieldWork.AimsAtGround(seeds));
            List<FieldChoice> u = Uses(seeds, Aim(ground: true));
            Assert.AreEqual(1, u.Count);
            Assert.AreEqual(FarmActionKind.Sow, u[0].kind);
            Assert.AreEqual("carrot", u[0].item);
            Assert.IsTrue(u[0].repeat);
            Assert.IsNull(FieldWork.Blocked(u[0], Aim(ground: true), seeds));
            Assert.AreEqual("No seeds left", FieldWork.Blocked(u[0], Aim(ground: true), Seeds("carrot", 0)));
            PlantState sown = Plant("carrot", PlantStage.Seed);
            Assert.AreEqual("Already sown here", FieldWork.Blocked(u[0], Aim(sown, ground: true), seeds));
        }

        [Test]
        public void WaterIsPouredWhileHeldUntilTheCanIsEmpty()
        {
            List<FieldChoice> u = Uses(Can(4f), Aim());
            Assert.AreEqual(FarmActionKind.Water, u[0].kind);
            Assert.AreEqual(FieldHold.Seconds, u[0].hold);
            Assert.AreEqual(0.4f, u[0].radius, 1e-4f, "the ring shows how far the can spreads water");
            Assert.IsNull(FieldWork.Blocked(u[0], Aim(), Can(4f)));
            Assert.AreEqual("It is empty", FieldWork.Blocked(u[0], Aim(), Can(0f)));
        }

        [Test]
        public void MaterialsAreSpreadPutAroundOrUsedOnPlants()
        {
            PlantState p = Plant("tomato", PlantStage.Vegetative);
            List<FieldChoice> bare = Uses(Material("compost"), Aim());
            List<FieldChoice> near = Uses(Material("compost"), Aim(p));
            Assert.AreEqual(FarmActionKind.Amend, bare[0].kind);
            Assert.AreEqual(0, bare[0].option, "on bare soil compost is spread wide first");
            Assert.AreEqual(1, near[0].option, "at a plant it is put around it first");
            Assert.AreEqual(FieldHold.Portions, bare[0].hold);
            Assert.IsFalse(Has(bare, FarmActionKind.Treat), "compost treats nothing");

            List<FieldChoice> ladybirds = Uses(Material("ladybirds"), Aim(p));
            Assert.AreEqual(1, ladybirds.Count);
            Assert.AreEqual(FarmActionKind.Amend, ladybirds[0].kind);

            List<FieldChoice> spray = Uses(Material("herbal_spray"), Aim(p));
            Assert.AreEqual(FarmActionKind.Treat, spray[0].kind);
            Assert.IsFalse(Has(spray, FarmActionKind.Amend), "a spray that does nothing to the soil is only used on plants");
            Assert.AreEqual("Aim at a plant", FieldWork.Blocked(spray[0], Aim(), Material("herbal_spray")));
            Assert.AreEqual("None left", FieldWork.Blocked(spray[0], Aim(p), Material("herbal_spray", 0)));
        }

        [Test]
        public void InstrumentsMeasureTheSpot()
        {
            var probe = new HeldThing { kind = HeldKind.Instrument, id = "ph_probe", name = "pH Probe", count = 1 };
            List<FieldChoice> u = Uses(probe, Aim());
            Assert.AreEqual(1, u.Count);
            Assert.AreEqual(FarmActionKind.Measure, u[0].kind);
            Assert.AreEqual("ph_probe", u[0].item);
        }

        [Test]
        public void NothingInHandMeansTheHands()
        {
            Assert.AreEqual(0, Uses(HeldThing.Nothing, Aim()).Count);
            Assert.IsFalse(FieldWork.AimsAtGround(HeldThing.Nothing));
        }

        // ================================================================== the hands
        [Test]
        public void HandsPickThePieceAimedAtWhenItCanBePicked()
        {
            PlantState p = Plant("tomato", PlantStage.FruitMaturation);
            FruitState ripe = Piece(1, ProduceStage.Ripe), young = Piece(2, ProduceStage.Set);
            p.fruits.Add(ripe);
            p.fruits.Add(young);
            List<FieldChoice> atRipe = Hands(Aim(p, piece: ripe));
            Assert.AreEqual(FarmActionKind.Harvest, atRipe[0].kind);
            Assert.AreEqual(1, atRipe[0].piece);
            List<FieldChoice> atYoung = Hands(Aim(p, piece: young));
            foreach (FieldChoice c in atYoung)
                Assert.IsFalse(c.kind == FarmActionKind.Harvest && c.piece == 2, "a fruit just set is not picked");
            FieldChoice all = First(atYoung, FarmActionKind.Harvest);
            Assert.AreEqual(0, all.piece, "everything ripe can still be picked");
            var pickYoung = new FieldChoice { kind = FarmActionKind.Harvest, piece = 2, needsPlant = true };
            Assert.AreEqual("Not ready", FieldWork.Blocked(pickYoung, Aim(p, piece: young), HeldThing.Nothing));
            p.fruits.Remove(ripe);
            Assert.AreEqual("Nothing to pick yet", FieldWork.Blocked(all, Aim(p), HeldThing.Nothing));
        }

        [Test]
        public void HandsCoverSeedsFillHolesAndClearDeadPlants()
        {
            PlantState seed = Plant("carrot", PlantStage.Seed);
            Assert.AreEqual(FarmActionKind.Cover, Hands(Aim(seed))[0].kind);
            seed.covered = true;
            Assert.IsFalse(Has(Hands(Aim(seed)), FarmActionKind.Cover), "a covered seed is left alone");
            FieldAim hole = Aim();
            hole.hole = 5;
            Assert.AreEqual("Fill the hole", Hands(hole)[0].verb);

            PlantState dead = Plant("carrot", PlantStage.Dead);
            List<FieldChoice> h = Hands(Aim(dead));
            Assert.AreEqual(FarmActionKind.Uproot, h[0].kind);
            Assert.AreEqual("Clear it away", h[0].verb);
            int uproots = 0;
            foreach (FieldChoice c in h)
                if (c.kind == FarmActionKind.Uproot) uproots++;
            Assert.AreEqual(1, uproots, "the same way is listed once");
        }

        [Test]
        public void RootCropsComeUpWholeAndGrainWantsASickle()
        {
            PlantState carrot = Plant("carrot", PlantStage.HarvestReady);
            Assert.IsTrue(FieldWork.ReadyWhole(carrot));
            List<FieldChoice> h = Hands(Aim(carrot));
            FieldChoice harvest = First(h, FarmActionKind.HarvestPlant);
            FieldChoice remove = First(h, FarmActionKind.Uproot);
            Assert.AreNotEqual(harvest.verb, remove.verb, "harvesting and throwing away read differently");
            Assert.Less(h.IndexOf(harvest), h.IndexOf(remove));

            PlantState wheat = Plant("wheat", PlantStage.HarvestReady);
            Assert.IsFalse(FieldWork.ReadyWhole(wheat), "grain is cut with a sickle, not pulled by hand");
            Assert.AreEqual(FarmActionKind.HarvestPlant, Uses(Tool(FarmToolKind.Sickle), Aim(wheat))[0].kind);
        }

        [Test]
        public void PestsArePickedOffOnlyWhenTheyCanBeSeen()
        {
            PlantState p = Plant("cabbage", PlantStage.Vegetative);
            p.pests[(int)PestKind.Caterpillars] = FieldWork.VisiblePests * 0.5f;
            Assert.IsFalse(Has(Hands(Aim(p)), FarmActionKind.RemovePests));
            p.pests[(int)PestKind.RootParasites] = 1f;
            Assert.IsFalse(Has(Hands(Aim(p)), FarmActionKind.RemovePests), "what lives in the roots is not seen");
            p.pests[(int)PestKind.Caterpillars] = FieldWork.VisiblePests + 0.1f;
            Assert.IsTrue(Has(Hands(Aim(p)), FarmActionKind.RemovePests));
        }

        [Test]
        public void HandsAlwaysLookAndOpenTheNotebook()
        {
            List<FieldChoice> h = Hands(Aim());
            Assert.AreEqual(FarmActionKind.Inspect, h[0].kind);
            Assert.IsTrue(h.Exists(c => c.local == FieldLocal.Notebook));
            FieldAim reading = Aim();
            reading.reading = true;
            Assert.AreEqual(FieldLocal.WriteDown, Hands(reading)[0].local, "a reading waiting is written down first");
            PlantState p = Plant("tomato", PlantStage.Vegetative);
            Assert.IsTrue(Hands(Aim(p)).Exists(c => c.local == FieldLocal.Mark && c.verb == "Mark it"));
            p.label = "Best one";
            Assert.IsTrue(Hands(Aim(p)).Exists(c => c.local == FieldLocal.Mark && c.verb == "Change its label"));
        }

        // ================================================================== refusals and requests
        [Test]
        public void TooFarAndOffTheFieldAreSaidFirst()
        {
            FieldChoice till = Uses(Tool(FarmToolKind.Hoe), Aim())[0];
            FieldAim far = Aim();
            far.inReach = false;
            Assert.AreEqual("Too far", FieldWork.Blocked(till, far, Tool(FarmToolKind.Hoe)));
            Assert.AreEqual("Aim at the soil", FieldWork.Blocked(till, FieldAim.None, Tool(FarmToolKind.Hoe)));
            var notebook = new FieldChoice { kind = FarmActionKind.Inspect, local = FieldLocal.Notebook };
            Assert.IsNull(FieldWork.Blocked(notebook, FieldAim.None, HeldThing.Nothing), "the notebook opens anywhere");
        }

        [Test]
        public void ADigIsRefusedOnAPlantsSpotOnly()
        {
            PlantState p = Plant("carrot", PlantStage.Vegetative);
            FieldChoice dig = Uses(Tool(FarmToolKind.Trowel), Aim(ground: true))[0];
            Assert.AreEqual(FarmActionKind.Dig, dig.kind);
            FieldAim onIt = Aim(p, ground: true);
            Assert.AreEqual("A plant is here", FieldWork.Blocked(dig, onIt, Tool(FarmToolKind.Trowel)));
            onIt.spot += new Vector2(FarmActions.SpotRadius * 2f, 0f);
            Assert.IsNull(FieldWork.Blocked(dig, onIt, Tool(FarmToolKind.Trowel)));
        }

        [Test]
        public void HintsTellOnlyWhatCanBeSeen()
        {
            var said = new HashSet<string>();
            var aims = new List<FieldAim> { Aim(), FieldAim.None };
            foreach (PlantStage stage in new[] { PlantStage.Seed, PlantStage.Seedling, PlantStage.Vegetative, PlantStage.Flowering, PlantStage.HarvestReady, PlantStage.Dead })
                foreach (string species in new[] { "tomato", "carrot", "wheat", "cabbage" })
                {
                    PlantState p = Plant(species, stage);
                    p.fruits.Add(Piece(1, ProduceStage.Bud));
                    aims.Add(Aim(p));
                    aims.Add(Aim(p, ground: true));
                    aims.Add(Aim(p, piece: p.fruits[0]));
                }
            var helds = new List<HeldThing> { HeldThing.Nothing, Seeds("carrot", 0), Seeds("tomato", 4), Can(0f), Can(3f), Material("compost", 0), Material("fungicide"), Material("ladybirds") };
            foreach (FarmToolKind t in (FarmToolKind[])System.Enum.GetValues(typeof(FarmToolKind)))
            {
                helds.Add(Tool(t));
                helds.Add(Tool(t, 0));
            }
            foreach (FieldAim a in aims)
                foreach (HeldThing held in helds)
                {
                    var choices = new List<FieldChoice>(Uses(held, a));
                    choices.AddRange(Hands(a));
                    foreach (FieldChoice c in choices)
                    {
                        Assert.IsFalse(string.IsNullOrEmpty(c.verb), $"{c.kind} has no name");
                        Assert.IsFalse(Hidden.IsMatch(c.verb), $"'{c.verb}' gives something away");
                        string why = FieldWork.Blocked(c, a, held);
                        if (why != null) said.Add(why);
                    }
                }
            Assert.Greater(said.Count, 5);
            foreach (string why in said)
            {
                Assert.IsFalse(Hidden.IsMatch(why), $"'{why}' gives something away");
                Assert.LessOrEqual(why.Length, 24, $"'{why}' is too long for a hint");
            }
        }

        [Test]
        public void RequestsCarryTheSpotThePlantAndTheAmount()
        {
            PlantState p = Plant("tomato", PlantStage.Vegetative, id: 42);
            FieldChoice prune = Uses(Tool(FarmToolKind.PruningShears), Aim(p))[0];
            FarmRequest r = FieldWork.Request(prune, Aim(p), 0f);
            Assert.AreEqual(FarmActionKind.Prune, r.kind);
            Assert.AreEqual(42, r.plant);
            Assert.AreEqual(p.position, r.spot);
            Assert.AreEqual(prune.option, r.option);

            FieldChoice sow = Uses(Seeds("carrot", 5), Aim(ground: true))[0];
            FarmRequest s = FieldWork.Request(sow, Aim(p, ground: true), 0f);
            Assert.AreEqual(0, s.plant, "aimed at the ground, the rules find what stands there");
            Assert.AreEqual("carrot", s.item);

            FieldChoice pour = Uses(Can(4f), Aim())[0];
            Assert.AreEqual(2.5f, FieldWork.Request(pour, Aim(), 2.5f).amount, 1e-4f);
            Assert.AreEqual(0.1f, FieldWork.Request(pour, Aim(), 0f).amount, 1e-4f, "a tap still pours a little");

            FieldChoice spread = Uses(Material("compost"), Aim())[0];
            Assert.AreEqual(3f, FieldWork.Request(spread, Aim(), 2.6f).amount, 1e-4f, "portions are whole");
            Assert.AreEqual(1f, FieldWork.Request(spread, Aim(), 0f).amount, 1e-4f);
        }

        [Test]
        public void PortionsGrowWhileHeldUpToWhatIsInHand()
        {
            Assert.AreEqual(1, FieldWork.Portions(0f, 10));
            Assert.AreEqual(3, FieldWork.Portions(0.95f, 10));
            Assert.AreEqual(5, FieldWork.Portions(100f, 5));
            Assert.AreEqual(20, FieldWork.Portions(100f, 99));
            Assert.AreEqual(1, FieldWork.Portions(5f, 0));
        }

        [Test]
        public void ThePickedWayIsRemembered()
        {
            List<FieldChoice> u = Uses(Tool(FarmToolKind.Shovel), Aim());
            Assert.Greater(u.Count, 2);
            Assert.AreEqual(0, FieldWork.IndexOf(u, null));
            Assert.AreEqual(2, FieldWork.IndexOf(u, u[2]));
            var gone = new FieldChoice { kind = FarmActionKind.Pollinate };
            Assert.AreEqual(0, FieldWork.IndexOf(u, gone), "a way that is not there falls back to the first");
        }
    }
}
#endif
