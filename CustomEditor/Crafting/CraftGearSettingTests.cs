#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using NUnit.Framework;

namespace CraftingSystem.Tests
{
    /// <summary>
    /// Edit Mode tests of fixing a jewel onto gear (pure rules, no scene): rivets set by the blow the material wants, leather
    /// crushed and brittle stones chipped by blows too hard, solder that takes only fluxed and hot enough, metal pitted past the
    /// flow, a sensitive stone cracked by the torch; the places each kind of gear has; and the "set:" definition - one text for
    /// one piece of work, its id its hash, and every text that could not have been written refused.
    /// </summary>
    public class CraftGearSettingTests
    {
        private static CraftGearFixWork Work(CraftGearMethod how, CraftGearMaterial m = CraftGearMaterial.Metal, double toughness = 1, bool sensitive = false, bool stone = true) =>
            new CraftGearFixWork
            {
                gearId = "sword", jewelId = "crafted:abc", site = "pommel", kind = CraftGearKind.Weapon, material = m, method = how,
                hasStone = stone, toughness = toughness, heatSensitive = sensitive,
            };

        /// <summary>The hammer request's force for a charge of the meter (a request's <c>a</c> is 4 × the charge).</summary>
        private static double Force(double charge) => 4 * charge;

        [Test]
        public void Rivets_SetByTheIdealBlow_Hold_AndOneLeftUnset_DoesNot()
        {
            var w = Work(CraftGearMethod.Rivet);
            string said = w.Strike(0, Force(CraftGearFixWork.IdealCharge(CraftGearMaterial.Metal)));
            StringAssert.Contains("set tight", said);
            Assert.IsFalse(w.Holds(out string why));
            StringAssert.Contains("Rivet 2", why);
            w.Strike(1, Force(0.8));
            Assert.IsTrue(w.Holds(out why), why);
            Assert.AreEqual(1.0, w.Fix, 1e-9);
        }

        [Test]
        public void ALightBlow_LeavesTheRivetLoose_AndStrikingItAgain_SetsANewOne()
        {
            var w = Work(CraftGearMethod.Rivet, CraftGearMaterial.Wood);
            w.Strike(0, Force(0.7));
            StringAssert.Contains("loose", w.Strike(1, Force(0.25)));
            Assert.IsFalse(w.Holds(out string why));
            StringAssert.Contains("Rivet 2 is loose", why);
            w.Strike(1, Force(0.7));
            Assert.IsTrue(w.Holds(out why), why);
            Assert.AreEqual(3, w.blows);
        }

        [Test]
        public void TheIdealBlow_FollowsTheMaterialUnderIt()
        {
            Assert.Less(CraftGearFixWork.IdealCharge(CraftGearMaterial.Leather), CraftGearFixWork.IdealCharge(CraftGearMaterial.Wood));
            Assert.Less(CraftGearFixWork.IdealCharge(CraftGearMaterial.Wood), CraftGearFixWork.IdealCharge(CraftGearMaterial.Metal));
            // the blow that sets a rivet tight in metal is too hard for leather
            var leather = Work(CraftGearMethod.Rivet, CraftGearMaterial.Leather);
            leather.Strike(0, Force(0.8));
            Assert.Less(leather.RivetHold(0), 0.85);
        }

        [Test]
        public void TooHardABlow_CrushesLeather_AndTakesFromTheHold_ButNotOnMetal()
        {
            var leather = Work(CraftGearMethod.Rivet, CraftGearMaterial.Leather);
            StringAssert.Contains("crushed the leather", leather.Strike(0, Force(1.0)));
            Assert.Greater(leather.gearHarm, 0);
            leather.Strike(1, Force(0.6));
            Assert.Less(leather.Fix, (leather.RivetHold(0) + leather.RivetHold(1)) / 2 - 1e-9, "crushed leather takes from the rivets' hold");

            var metal = Work(CraftGearMethod.Rivet, CraftGearMaterial.Metal);
            metal.Strike(0, Force(1.0));
            Assert.AreEqual(0, metal.gearHarm);
        }

        [Test]
        public void AHardBlow_ChipsABrittleStone_InItsSetting_ButNotATough_OneOrALightBlow()
        {
            var brittle = Work(CraftGearMethod.Rivet, toughness: 0.3);
            brittle.Strike(0, Force(0.7));
            Assert.AreEqual(0, brittle.harm, "a blow under the press that chips leaves it whole");
            StringAssert.Contains("chipped", brittle.Strike(1, Force(1.0)));
            Assert.Greater(brittle.harm, 0);

            var tough = Work(CraftGearMethod.Rivet, toughness: 0.9);
            tough.Strike(0, Force(1.0));
            Assert.AreEqual(0, tough.harm);

            var none = Work(CraftGearMethod.Rivet, toughness: 0.3, stone: false);
            none.Strike(0, Force(1.0));
            Assert.AreEqual(0, none.harm, "a jewel with no stone known has nothing to chip");
        }

        [Test]
        public void Solder_TakesOnlyFluxedAndHotEnough()
        {
            var w = Work(CraftGearMethod.Solder);
            StringAssert.Contains("Not hot enough", w.Heat(0.7));
            Assert.IsFalse(w.Holds(out string why));
            StringAssert.Contains("flux", why);
            w.Heat(1.0);
            Assert.Less(w.solder, CraftGearFixWork.SolderHolds, "unfluxed, the solder balls up");
            w.ApplyFlux(1);
            StringAssert.Contains("flows", w.Heat(1.0));
            Assert.IsTrue(w.Holds(out why), why);
            Assert.Greater(w.Fix, 0.8);
        }

        [Test]
        public void Overheating_PitsTheMetal_AndTakesFromTheJoint()
        {
            var even = Work(CraftGearMethod.Solder);
            even.ApplyFlux(1);
            even.Heat(1.0);
            var hot = Work(CraftGearMethod.Solder);
            hot.ApplyFlux(1);
            StringAssert.Contains("pits", hot.Heat(1.4));
            Assert.Greater(hot.overheated, 0);
            Assert.Less(hot.Fix, even.Fix);
        }

        [Test]
        public void TheTorch_CracksASensitiveStone_AlreadyInItsSetting_WhileRivetsLeaveItWhole()
        {
            var soldered = Work(CraftGearMethod.Solder, sensitive: true, toughness: 0.7);
            soldered.ApplyFlux(1);
            StringAssert.Contains("reached the stone", soldered.Heat(1.0));
            Assert.Greater(soldered.harm, 0.5, "an emerald soldered on in its setting is badly hurt");

            var riveted = Work(CraftGearMethod.Rivet, sensitive: true, toughness: 0.7);
            riveted.Strike(0, Force(0.8));
            riveted.Strike(1, Force(0.8));
            Assert.AreEqual(0, riveted.harm);

            var hardy = Work(CraftGearMethod.Solder, sensitive: false, toughness: 0.9);
            hardy.ApplyFlux(1);
            hardy.Heat(1.0);
            Assert.AreEqual(0, hardy.harm, "a sapphire takes the heat");
        }

        [Test]
        public void Solder_NeedsMetal()
        {
            Assert.IsTrue(CraftGearFixWork.Takes(CraftGearMaterial.Metal, CraftGearMethod.Solder));
            Assert.IsFalse(CraftGearFixWork.Takes(CraftGearMaterial.Leather, CraftGearMethod.Solder));
            Assert.IsFalse(CraftGearFixWork.Takes(CraftGearMaterial.Wood, CraftGearMethod.Solder));
            Assert.IsTrue(CraftGearFixWork.Takes(CraftGearMaterial.Wood, CraftGearMethod.Rivet));
        }

        [Test]
        public void TheJewelsStrength_FollowsItsHold_AndItsStonesHarm()
        {
            Assert.AreEqual(1.0, new CraftFixedJewel { fix = 1 }.Strength, 1e-9);
            Assert.AreEqual(0.5, new CraftFixedJewel { fix = 0 }.Strength, 1e-9);
            Assert.AreEqual(0.0, new CraftFixedJewel { fix = 1, harm = 1 }.Strength, 1e-9);
            Assert.AreEqual(0.75 * 0.5, new CraftFixedJewel { fix = 0.5, harm = 0.5 }.Strength, 1e-9);
        }

        [Test]
        public void EachKindOfGear_HasItsPlaces()
        {
            CollectionAssert.AreEqual(new[] { "pommel", "guard" }, CraftGearSites.Of(CraftGearKind.Weapon));
            CollectionAssert.AreEqual(new[] { "boss", "face" }, CraftGearSites.Of(CraftGearKind.Shield));
            CollectionAssert.AreEqual(new[] { "brow" }, CraftGearSites.Of(CraftGearKind.Helmet));
            Assert.IsTrue(CraftGearSites.IsSite("buckle"));
            Assert.IsFalse(CraftGearSites.IsSite("blade"));
            Assert.IsEmpty(CraftGearSites.Of((CraftGearKind)200));
        }

        // ------------------------------------------------------------------ the definition
        private static CraftSetGear Sword() => new CraftSetGear
        {
            baseId = "Iron Sword #2",
            jewels =
            {
                new CraftFixedJewel { jewelId = "crafted:0f1e", site = "pommel", method = CraftGearMethod.Rivet, fix = 0.91, harm = 0 },
                new CraftFixedJewel { jewelId = "Lucky Coin", site = "guard", method = CraftGearMethod.Solder, fix = 0.6, harm = 0.125 },
            },
        };

        [Test]
        public void ADefinition_ReadsBackToTheSameText_AndItsIdIsItsHash()
        {
            CraftSetGear g = Sword();
            string text = g.Encode();
            Assert.IsTrue(CraftSetGear.TryDecode(text, out CraftSetGear back, out string problem), problem);
            Assert.AreEqual(text, back.Encode());
            Assert.AreEqual("Iron Sword #2", back.baseId);
            Assert.AreEqual(2, back.jewels.Count);
            Assert.AreEqual(CraftGearMethod.Solder, back.jewels[1].method);
            Assert.AreEqual(0.125, back.jewels[1].harm, 1e-9);
            Assert.AreEqual(CraftSetGear.IdOf(text), g.Id());
            Assert.IsTrue(CraftSetGear.IsSetId(g.Id()));
            Assert.AreEqual(g.Id(), Sword().Id(), "the same work is the same item");
            Assert.AreNotEqual(g.Id(), new CraftSetGear { baseId = "Iron Sword #2", jewels = { g.jewels[0] } }.Id());
        }

        [Test]
        public void Ids_AreEscaped_SoSpacesAndOddCharactersCannotForgeALine()
        {
            string text = Sword().Encode();
            StringAssert.Contains("base Iron%20Sword%20%232\n", text);
            Assert.AreEqual("caf%C3%A9", CraftSetGear.Escape("café"));
            var odd = new CraftSetGear { baseId = "a\nb", jewels = { new CraftFixedJewel { jewelId = "x y", site = "brow" } } };
            Assert.IsTrue(CraftSetGear.TryDecode(odd.Encode(), out CraftSetGear back, out string problem), problem);
            Assert.AreEqual("a\nb", back.baseId);
            Assert.AreEqual("x y", back.jewels[0].jewelId);
        }

        [Test]
        public void TextsADefinitionCouldNotHaveWritten_AreRefused()
        {
            string good = Sword().Encode();
            Assert.IsFalse(CraftSetGear.TryDecode(good.Replace("Iron%20", "%49ron%20"), out _, out _), "an escape of a plain letter is not the one text");
            Assert.IsFalse(CraftSetGear.TryDecode(good.Replace(" 910 ", " 0910 "), out _, out _), "a padded number");
            Assert.IsFalse(CraftSetGear.TryDecode(good.Replace(" 910 ", " 1001 "), out _, out _), "past whole");
            Assert.IsFalse(CraftSetGear.TryDecode(good.Replace("guard", "blade"), out _, out _), "no such place");
            Assert.IsFalse(CraftSetGear.TryDecode(good.Replace("guard", "pommel"), out _, out _), "two jewels on one place");
            Assert.IsFalse(CraftSetGear.TryDecode(good.TrimEnd('\n'), out _, out _), "every line ends");
            Assert.IsFalse(CraftSetGear.TryDecode("set 1\nbase sword\n", out _, out _), "no jewel");
            Assert.IsFalse(CraftSetGear.TryDecode("set 1\nbase set:0123456789abcdef0123456789abcdef\njewel j brow r 1000 0\n", out _, out _), "gear already set is named by its own gear");
            Assert.IsFalse(CraftSetGear.TryDecode(good.Replace(" s ", " x "), out _, out _), "no such method");
            Assert.IsFalse(CraftSetGear.TryDecode(null, out _, out _));
        }

        [Test]
        public void SetIds_AreRecognisedExactly()
        {
            Assert.IsTrue(CraftSetGear.IsSetId("set:0123456789abcdef0123456789abcdef"));
            Assert.IsFalse(CraftSetGear.IsSetId("set:0123456789ABCDEF0123456789abcdef"));
            Assert.IsFalse(CraftSetGear.IsSetId("set:0123456789abcdef"));
            Assert.IsFalse(CraftSetGear.IsSetId("box:0123456789abcdef0123456789abcdef"));
            Assert.IsFalse(CraftSetGear.IsSetId(null));
        }

        [Test]
        public void TheScreensView_ReadsBackExactly_AndShowsTheWork()
        {
            var w = Work(CraftGearMethod.Rivet, CraftGearMaterial.Leather);
            w.said = w.Strike(0, Force(0.6));
            CraftGearFixView v = w.View();
            Assert.AreEqual(-1, v.rivets[1], "rivet 2 not set yet");
            Assert.Greater(v.rivets[0], 0.85);
            Assert.IsFalse(v.holds);
            StringAssert.Contains("Rivet 2", v.why);
            string text = v.Encode();
            Assert.IsTrue(CraftGearFixView.TryDecode(text, out CraftGearFixView back));
            Assert.AreEqual(text, back.Encode(), "the same text again");
            Assert.AreEqual(v.gearId, back.gearId);
            Assert.AreEqual("pommel", back.site);
            Assert.AreEqual(CraftGearMaterial.Leather, back.material);
            Assert.AreEqual(w.said, back.said);
        }

        [Test]
        public void TextsAViewCouldNotHaveWritten_AreRefused()
        {
            var w = Work(CraftGearMethod.Solder);
            w.ApplyFlux(1);
            w.said = w.Heat(1.0);
            string good = w.View().Encode();
            Assert.IsTrue(CraftGearFixView.TryDecode(good, out _));
            Assert.IsFalse(CraftGearFixView.TryDecode(good.Replace("gearfix 1", "gearfix 2"), out _), "another version");
            Assert.IsFalse(CraftGearFixView.TryDecode(good.Replace(" pommel ", " nowhere "), out _), "no such place");
            Assert.IsFalse(CraftGearFixView.TryDecode(good + "\nmore", out _), "a line more");
            Assert.IsFalse(CraftGearFixView.TryDecode(good.Replace("\n- -", "\n1001 -"), out _), "past a whole");
            Assert.IsFalse(CraftGearFixView.TryDecode(good.Replace("\n- -", "\n0500 -"), out _), "a number written two ways");
            Assert.IsFalse(CraftGearFixView.TryDecode(new string('x', CraftGearFixView.MaxChars + 1), out _));
            Assert.IsFalse(CraftGearFixView.TryDecode(null, out _));
        }

        [Test]
        public void TheResult_KeepsWhatTheWorkDid_InThousandths()
        {
            var w = Work(CraftGearMethod.Rivet, toughness: 0.3);
            w.Strike(0, Force(0.8));
            w.Strike(1, Force(0.95));
            CraftFixedJewel j = w.Result();
            Assert.AreEqual("crafted:abc", j.jewelId);
            Assert.AreEqual("pommel", j.site);
            Assert.AreEqual(CraftSetGear.Milli(w.Fix) / 1000.0, j.fix, 1e-12);
            Assert.AreEqual(CraftSetGear.Milli(w.harm) / 1000.0, j.harm, 1e-12);
            Assert.Greater(j.harm, 0);
        }
    }
}
#endif
