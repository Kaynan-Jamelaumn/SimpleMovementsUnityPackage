#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using NUnit.Framework;

/// <summary>
/// How the sources of a character's sight add up (InjuryTypes.cs: <see cref="VisionEffect"/> and
/// <see cref="InjuryVision"/>): a hurt eye darkens only its side, every other part keeps the strongest of its sources,
/// the strongest colour blindness wins, a weakened source counts for less, and the descriptions shown in the trait
/// and injury panels say what the player will see.
/// </summary>
public class SightSourcesTests
{
    private const float Tol = 1e-5f;

    [Test]
    public void AHurtEyeDarkensOnlyItsSide()
    {
        var right = new InjuryVision();
        right.Include(new VisionEffect(0.7f), BodyPartSide.Right);
        Assert.AreEqual(0f, right.left, Tol);
        Assert.AreEqual(0.7f, right.right, Tol);

        var v = new InjuryVision();
        v.Include(new VisionEffect(0.8f), BodyPartSide.Left);
        Assert.AreEqual(0.8f, v.left, Tol);
        Assert.AreEqual(0f, v.right, Tol);
        v.Include(new VisionEffect(0.5f), BodyPartSide.Right);
        Assert.AreEqual(0.8f, v.left, Tol);
        Assert.AreEqual(0.5f, v.right, Tol);
        v.Include(new VisionEffect(0.6f), BodyPartSide.Center);
        Assert.AreEqual(0.8f, v.left, Tol, "the strongest stays");
        Assert.AreEqual(0.6f, v.right, Tol);
        Assert.IsFalse(v.Blind);
        var oneEye = new InjuryVision();
        oneEye.Include(new VisionEffect(1f), BodyPartSide.Left);
        Assert.IsFalse(oneEye.Blind, "one blind eye is not blindness");
        v.Include(new VisionEffect(1f), BodyPartSide.Center);
        Assert.IsTrue(v.Blind);
    }

    [Test]
    public void EveryOtherPartKeepsTheStrongestSource()
    {
        var v = new InjuryVision();
        v.Include(new VisionEffect { farBlur = 0.3f, glare = 0.6f, shake = 0.2f, floaters = 0.1f, aura = 0.4f }, BodyPartSide.Left);
        v.Include(new VisionEffect { farBlur = 0.5f, glare = 0.2f, spin = 0.7f, blinks = 0.3f, snow = 0.5f }, BodyPartSide.Center);
        Assert.AreEqual(0.5f, v.farBlur, Tol, "blur is not per eye: it is the whole view");
        Assert.AreEqual(0.6f, v.glare, Tol);
        Assert.AreEqual(0.2f, v.shake, Tol);
        Assert.AreEqual(0.7f, v.spin, Tol);
        Assert.AreEqual(0.3f, v.blinks, Tol);
        Assert.AreEqual(0.1f, v.floaters, Tol);
        Assert.AreEqual(0.5f, v.snow, Tol);
        Assert.AreEqual(0.4f, v.aura, Tol);
        Assert.AreEqual(0f, v.left, Tol);
        Assert.IsTrue(v.Any);
    }

    [Test]
    public void AWeakerSourceCountsForLessAndNothingCountsForNothing()
    {
        var v = new InjuryVision();
        var effect = new VisionEffect(1f, 0.4f) { farBlur = 0.8f, colourBlindness = ColourBlindness.GreenBlind, colourBlindDegree = 1f };
        v.Include(effect, BodyPartSide.Center, 0.5f);
        Assert.AreEqual(0.5f, v.left, Tol);
        Assert.AreEqual(0.2f, v.haze, Tol);
        Assert.AreEqual(0.4f, v.farBlur, Tol);
        Assert.AreEqual(ColourBlindness.GreenBlind, v.colourBlindness);
        Assert.AreEqual(0.5f, v.colourBlindDegree, Tol, "half strength: a colour weakness");

        var none = new InjuryVision();
        none.Include(effect, BodyPartSide.Center, 0f);
        none.Include(null, BodyPartSide.Center);
        Assert.IsFalse(none.Any);
        none.Include(effect, BodyPartSide.Center, 3f);
        Assert.AreEqual(1f, none.left, Tol, "a strength over 1 is 1");
    }

    [Test]
    public void TheStrongestColourBlindnessWins()
    {
        var v = new InjuryVision();
        v.Include(new VisionEffect { colourBlindness = ColourBlindness.BlueBlind, colourBlindDegree = 0.4f }, BodyPartSide.Center);
        v.Include(new VisionEffect { colourBlindness = ColourBlindness.RedBlind, colourBlindDegree = 0.9f }, BodyPartSide.Center);
        v.Include(new VisionEffect { colourBlindness = ColourBlindness.GreenBlind, colourBlindDegree = 0.6f }, BodyPartSide.Center);
        Assert.AreEqual(ColourBlindness.RedBlind, v.colourBlindness);
        Assert.AreEqual(0.9f, v.colourBlindDegree, Tol);
        v.Include(new VisionEffect { colourBlindness = ColourBlindness.None, colourBlindDegree = 1f }, BodyPartSide.Center);
        Assert.AreEqual(ColourBlindness.RedBlind, v.colourBlindness, "normal colour vision does not cure it");

        var a = new InjuryVision { colourBlindness = ColourBlindness.NoColour, colourBlindDegree = 1f, glare = 0.2f };
        var b = new InjuryVision { colourBlindness = ColourBlindness.GreenBlind, colourBlindDegree = 0.5f, glare = 0.7f, left = 0.3f };
        b.Include(a);
        Assert.AreEqual(ColourBlindness.NoColour, b.colourBlindness);
        Assert.AreEqual(0.7f, b.glare, Tol);
        Assert.AreEqual(0.3f, b.left, Tol);
    }

    [Test]
    public void ColourBlindnessWithNoDegreeIsNotAnImpairment()
    {
        var v = new InjuryVision { colourBlindness = ColourBlindness.GreenBlind, colourBlindDegree = 0f };
        Assert.IsFalse(v.Any);
        v.colourBlindDegree = 0.5f;
        Assert.IsTrue(v.Any);
        Assert.IsFalse(new VisionEffect { colourBlindness = ColourBlindness.RedBlind, colourBlindDegree = 0f }.HasAny);
        Assert.IsTrue(new VisionEffect { colourBlindness = ColourBlindness.RedBlind }.HasExtras);
    }

    [Test]
    public void ScalingFadesEveryPart()
    {
        var v = new InjuryVision();
        v.Include(new VisionEffect(1f, 0.6f, 0.4f, 0.2f)
        {
            farBlur = 0.5f, nearBlur = 0.3f, doubleVision = 0.8f, colourLoss = 0.4f, colourBlindness = ColourBlindness.BlueBlind,
            yellowing = 0.5f, nausea = 0.5f, glare = 0.5f, blindSpot = 0.5f, floaters = 0.5f, snow = 0.5f, aura = 0.5f,
            blinks = 0.5f, squint = 0.5f, shake = 0.5f, spin = 0.5f,
        }, BodyPartSide.Center);
        InjuryVision half = v.Scaled(0.5f);
        Assert.AreEqual(0.5f, half.left, Tol);
        Assert.AreEqual(0.3f, half.haze, Tol);
        Assert.AreEqual(0.2f, half.tunnel, Tol);
        Assert.AreEqual(0.1f, half.sway, Tol);
        Assert.AreEqual(0.4f, half.doubleVision, Tol);
        Assert.AreEqual(0.5f, half.colourBlindDegree, Tol);
        Assert.AreEqual(0.25f, half.spin, Tol);
        Assert.AreEqual(0.25f, half.squint, Tol);
        Assert.AreEqual(ColourBlindness.BlueBlind, half.colourBlindness);
        Assert.IsFalse(v.Scaled(0f).Any, "scaled to nothing: nothing left");
        Assert.AreEqual(1f, v.Scaled(2f).left, Tol, "never more than it is");
        Assert.AreEqual(1f, v.left, Tol, "the original is untouched");
    }

    [Test]
    public void TheOldFourFieldsAndTheNewOnesAreToldApart()
    {
        var old = new VisionEffect(0.5f, 0.2f, 0.1f, 0f);
        Assert.IsTrue(old.HasAny);
        Assert.IsFalse(old.HasExtras);
        var current = new VisionEffect(0.5f, 0.2f, 0.1f, 0f) { glare = 0.4f, tunnel = 0.1f };
        Assert.IsTrue(current.HasExtras);
        Assert.IsTrue(old.SameBasics(current));
        Assert.IsFalse(old.SameBasics(new VisionEffect(0.6f, 0.2f, 0.1f, 0f)));
        Assert.IsFalse(old.SameBasics(new VisionEffect(0.5f, 0.3f, 0.1f, 0f)));
        Assert.IsFalse(old.SameBasics(new VisionEffect(0.5f, 0.2f, 0.2f, 0f)));
        Assert.IsFalse(old.SameBasics(new VisionEffect(0.5f, 0.2f, 0.1f, 0.4f)));
        Assert.IsFalse(old.SameBasics(null));

        old.CopyExtrasFrom(new VisionEffect(1f, 0.9f, 0.9f, 0.9f) { glare = 0.4f, spin = 0.3f });
        Assert.AreEqual(0.4f, old.glare, Tol);
        Assert.AreEqual(0.3f, old.spin, Tol);
        Assert.AreEqual(0.5f, old.darkness, Tol, "the four of older versions stay");
        Assert.AreEqual(0.2f, old.haze, Tol);
        Assert.AreEqual(0.1f, old.tunnel, Tol);
        Assert.AreEqual(0f, old.sway, Tol);
        old.CopyExtrasFrom(null);
        Assert.AreEqual(0.4f, old.glare, Tol);

        VisionEffect copy = current.Clone();
        copy.glare = 0.9f;
        Assert.AreEqual(0.4f, current.glare, Tol, "a clone is a separate copy");
    }

    [Test]
    public void TheDescriptionSaysWhatThePlayerWillSee()
    {
        Assert.AreEqual("", new VisionEffect().Describe());
        Assert.AreEqual("blind", new VisionEffect(1f).Describe(BodyPartSide.Center, true));
        Assert.AreEqual("blind on that side", new VisionEffect(1f).Describe(BodyPartSide.Center, false));
        Assert.AreEqual("blind in the left eye", new VisionEffect(1f).Describe(BodyPartSide.Left, true));
        Assert.AreEqual("right sight 40% darker", new VisionEffect(0.4f).Describe(BodyPartSide.Right, false));
        Assert.AreEqual("blurred beyond 24 m", new VisionEffect { farBlur = 0.3f }.Describe());
        Assert.AreEqual("everything past arm's length blurred", new VisionEffect { farBlur = 0.85f }.Describe());
        Assert.AreEqual("green-blind (red and green alike)", new VisionEffect { colourBlindness = ColourBlindness.GreenBlind }.Describe());
        Assert.AreEqual("red-weak (red and green alike)", new VisionEffect { colourBlindness = ColourBlindness.RedBlind, colourBlindDegree = 0.5f }.Describe());
        Assert.AreEqual("blue-blind (blue and yellow mixed up)", new VisionEffect { colourBlindness = ColourBlindness.BlueBlind }.Describe());
        Assert.AreEqual("sees no colour", new VisionEffect { colourBlindness = ColourBlindness.NoColour }.Describe());
        string many = new VisionEffect { haze = 0.35f, yellowing = 0.55f, glare = 0.5f, farBlur = 0.25f, colourLoss = 0.2f }.Describe();
        StringAssert.Contains("hazy sight", many);
        StringAssert.Contains("yellowed sight", many);
        StringAssert.Contains("dazzled by light", many);
        StringAssert.Contains("faded colours", many);
        StringAssert.Contains("blurred beyond", many);
        StringAssert.Contains("shaking eyes", new VisionEffect { shake = 0.5f }.Describe());
        StringAssert.Contains("the world spins", new VisionEffect { spin = 0.5f }.Describe());
        StringAssert.Contains("a blind spot where you look", new VisionEffect { blindSpot = 0.7f }.Describe());
        StringAssert.Contains("twitching eyelids", new VisionEffect { blinks = 0.6f }.Describe());
    }
}
#endif
