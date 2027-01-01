using System;
using System.Collections.Generic;
using UnityEngine;
using static HarvestBuild;

/// <summary>
/// The built-in creatures and their anatomies: bear, wolf, deer, boar, rabbit and sheep (four-legged), a drake (four legs
/// and wings, scaled, fire-proof), a troll (two-legged, regenerating), an eagle (winged), a salmon (a fish), a giant
/// spider (a shell and eight legs) and a giant serpent - and the farm animals of Animal Husbandry (cow, horse, goat, pig,
/// chicken, duck: <c>HarvestDefaultsFarm.cs</c>). Each describes only its body - regions, tissues, weak points and what
/// it gives - and reuses every mechanic. A Harvest Database starts from these; copies are handed out, so nothing edits
/// the built-in content.
/// </summary>
public static partial class HarvestDefaults
{
    /// <summary>Every built-in anatomy (fresh copies).</summary>
    public static List<HarvestAnatomyData> Anatomies()
    {
        var all = new List<HarvestAnatomyData>
        {
            Bear(), Wolf(), Deer(), Boar(), Rabbit(), Sheep(), Drake(), Troll(), Eagle(), Salmon(), GiantSpider(), GiantSerpent(),
            Slime(), GiantTurtle(), Cerberus(), Hydra(),
            Cow(), Horse(), Goat(), Pig(), Chicken(), Duck(),
            Griffin(), Dragon(), GiantRat(), Monkey(), Crocodile(), Earthworm(), SandShark(),
            GoatDog(), CatMonkey(), CobraLizard(), DuckRabbit(), DragonMoose(), TurtleDuck(), Tigerdillo(), ScorpionLizard(), GreatSpider(),
            Skeleton(), ArmedSkeleton(), TwinSkeleton(), Dullahan(), Goblin(), Golem(), Treeman(), MushroomFolk(), Lizardman(), Mimic(),
            TigerSeal(), Deinosuchus(), Argentavis(), Sabertooth(), Mammoth(), SaberToothedSquirrel(), CrowGoat(), BatRat(),
        };
        all.AddRange(Bestiary());
        return all;
    }

    /// <summary>A built-in anatomy by id (a fresh copy), or null.</summary>
    public static HarvestAnatomyData Anatomy(string id)
    {
        foreach (HarvestAnatomyData a in Anatomies())
            if (string.Equals(a.id, id, StringComparison.OrdinalIgnoreCase))
                return a;
        return null;
    }

    private static readonly Color Ivory = new Color(0.93f, 0.9f, 0.8f), Horn = new Color(0.45f, 0.38f, 0.3f), Red = new Color(0.68f, 0.18f, 0.2f),
        Liver = new Color(0.42f, 0.14f, 0.14f), Sinew = new Color(0.88f, 0.84f, 0.72f), Fat = new Color(0.96f, 0.92f, 0.78f), Gut = new Color(0.86f, 0.62f, 0.6f),
        Bile = new Color(0.45f, 0.62f, 0.22f), Meat = new Color(0.72f, 0.24f, 0.22f), Venom = new Color(0.55f, 0.8f, 0.35f);

    // ================================================================== body plans
    /// <summary>The regions of a four-legged animal seen from the side (head to the right), opened along the belly.</summary>
    public static List<HarvestRegion> QuadrupedRegions(bool wings = false)
    {
        var l = new List<HarvestRegion>
        {
            Region("head", 1f, 0.3f, 0.9f, 0.2f, 0.15f).Pelt(0.36f, 0f, 0.28f, 0.13f).Band(0.45f, 1f, 0.86f, 1f).Weak(1.5f).React(HarvestRegionReaction.Stagger).Fiddly()
                .Parts("Head", "Skull", "Face", "Snout", "Jaw", "Eyes"),
            Region("neck", 1f, 0.8f, 0.5f, 0.4f, 0f).Pelt(0.3f, 0.11f, 0.4f, 0.11f).Band(0.55f, 1f, 0.76f, 0.87f).Weak(1.6f).Parts("Neck", "Throat"),
            Region("shoulder", 1f, 1.4f, 0.6f, 0.4f, 0.3f).Pelt(0.18f, 0.2f, 0.64f, 0.17f).Band(0.42f, 1f, 0.6f, 0.78f)
                .Parts("Shoulder", "Shoulders", "Forequarter", "UpperTorso"),
            Region("back", 1f, 1.6f, 0.6f, 0.5f, 0f).Pelt(0.38f, 0.34f, 0.24f, 0.36f).Band(0.78f, 1f, 0.24f, 0.62f).Parts("Back", "Spine", "Loin", "Torso"),
            Region("ribs", 1f, 1f, 0.7f, 0.1f, 1f).Pelt(0.16f, 0.36f, 0.68f, 0.3f).Band(0.55f, 0.8f, 0.42f, 0.62f).Weak(1.3f)
                .Parts("Ribs", "Chest", "Flank", "Body").Named("Ribs (the vitals)"),
            Region("belly", 1f, 0.8f, 0.2f, 0.1f, 1f).Pelt(0.05f, 0.36f, 0.9f, 0.34f).Band(0.36f, 0.56f, 0.24f, 0.62f).Mult(1.15f).Defense(-2f)
                .Parts("Belly", "Abdomen", "Stomach", "LowerTorso"),
            Region("haunch", 1f, 1.8f, 0.7f, 0.5f, 0.2f).Pelt(0.18f, 0.66f, 0.64f, 0.22f).Band(0.38f, 1f, 0.08f, 0.26f)
                .Parts("Haunch", "Rump", "Hips", "Pelvis", "Groin", "Hindquarter"),
            Leg("foreleg_l", BodySide.Left, true), Leg("foreleg_r", BodySide.Right, true), Leg("hindleg_l", BodySide.Left, false), Leg("hindleg_r", BodySide.Right, false),
            Region("tail", 1f, 0.1f, 0.3f, 0.3f, 0f).Pelt(0.4f, 0.86f, 0.2f, 0.14f).Band(0.5f, 0.92f, 0f, 0.1f).Mult(0.5f).Fiddly().Parts("Tail"),
        };
        if (wings)
        {
            l.Add(Region("wing_l", 0f, 0.3f, 0.6f, 0.7f, 0f).Band(0.75f, 1f, 0.35f, 0.65f).Side(BodySide.Left, 0.45f).Mult(0.7f).React(HarvestRegionReaction.Slow)
                .Parts("LeftWing", "Wings", "Wing"));
            l.Add(Region("wing_r", 0f, 0.3f, 0.6f, 0.7f, 0f).Band(0.75f, 1f, 0.35f, 0.65f).Side(BodySide.Right, 0.45f).Mult(0.7f).React(HarvestRegionReaction.Slow)
                .Parts("RightWing", "Wings", "Wing"));
        }
        return l;
    }

    private static HarvestRegion Leg(string id, BodySide side, bool front)
    {
        bool left = side == BodySide.Left;
        string s = left ? "Left" : "Right";
        HarvestRegion r = Region(id, 1f, 0.5f, 0.8f, 1f, 0f)
            .Band(0f, 0.45f, front ? 0.6f : 0.06f, front ? 0.82f : 0.3f).Side(side, 0f).Mult(0.8f).React(HarvestRegionReaction.Slow).Fiddly();
        if (front)
            r.Pelt(left ? 0f : 0.8f, 0.15f, 0.2f, 0.24f).Parts(s + "Foreleg", s + "FrontLeg", s + "Arm", s + "UpperArm", s + "Forearm", s + "Hand", s + "Paw", "Forelegs", "Legs");
        else
            r.Pelt(left ? 0f : 0.78f, 0.64f, 0.22f, 0.3f).Parts(s + "Hindleg", s + "HindLeg", s + "BackLeg", s + "Leg", s + "Thigh", s + "Shin", s + "Foot", "Hindlegs", "Legs");
        return r;
    }

    /// <summary>The regions of an upright, two-legged creature seen from the front.</summary>
    public static List<HarvestRegion> BipedRegions() => new List<HarvestRegion>
    {
        Region("head", 1f, 0.2f, 0.9f, 0.1f, 0.1f).Pelt(0.38f, 0f, 0.24f, 0.12f).Band(0.86f, 1f).Weak(1.6f).React(HarvestRegionReaction.Stagger).Fiddly()
            .Parts("Head", "Skull", "Face", "Jaw"),
        Region("neck", 1f, 0.6f, 0.4f, 0.4f, 0f).Pelt(0.38f, 0.1f, 0.24f, 0.08f).Band(0.8f, 0.87f).Weak(1.8f).Parts("Neck", "Throat"),
        Region("chest", 1f, 1.2f, 0.7f, 0.2f, 1f).Pelt(0.25f, 0.17f, 0.5f, 0.25f).Band(0.6f, 0.82f).Parts("Chest", "UpperTorso", "Torso", "Ribs", "Body", "Back"),
        Region("belly", 1f, 0.9f, 0.2f, 0.1f, 1f).Pelt(0.27f, 0.41f, 0.46f, 0.2f).Band(0.48f, 0.62f).Mult(1.1f).Parts("Belly", "Abdomen", "LowerTorso", "Stomach"),
        Region("pelvis", 1f, 1f, 0.7f, 0.4f, 0.3f).Pelt(0.28f, 0.6f, 0.44f, 0.12f).Band(0.42f, 0.5f).Parts("Pelvis", "Groin", "Hips"),
        Region("arm_l", 1f, 0.8f, 0.7f, 0.9f, 0f).Pelt(0f, 0.17f, 0.25f, 0.3f).Band(0.4f, 0.82f).Side(BodySide.Left, 0.65f).Mult(0.8f).Fiddly()
            .Parts("LeftArm", "LeftUpperArm", "LeftForearm", "LeftHand", "Arms"),
        Region("arm_r", 1f, 0.8f, 0.7f, 0.9f, 0f).Pelt(0.75f, 0.17f, 0.25f, 0.3f).Band(0.4f, 0.82f).Side(BodySide.Right, 0.65f).Mult(0.8f).Fiddly()
            .Parts("RightArm", "RightUpperArm", "RightForearm", "RightHand", "Arms"),
        Region("leg_l", 1f, 1.2f, 0.8f, 1f, 0f).Pelt(0.12f, 0.7f, 0.3f, 0.3f).Band(0f, 0.45f).Side(BodySide.Left, 0f).Mult(0.85f).React(HarvestRegionReaction.Slow).Fiddly()
            .Parts("LeftLeg", "LeftThigh", "LeftShin", "LeftFoot", "Legs"),
        Region("leg_r", 1f, 1.2f, 0.8f, 1f, 0f).Pelt(0.58f, 0.7f, 0.3f, 0.3f).Band(0f, 0.45f).Side(BodySide.Right, 0f).Mult(0.85f).React(HarvestRegionReaction.Slow).Fiddly()
            .Parts("RightLeg", "RightThigh", "RightShin", "RightFoot", "Legs"),
    };

    /// <summary>The regions of a bird seen from below, its wings spread.</summary>
    public static List<HarvestRegion> AvianRegions() => new List<HarvestRegion>
    {
        Region("head", 1f, 0.1f, 0.8f, 0.1f, 0.2f).Pelt(0.4f, 0f, 0.2f, 0.12f).Band(0.82f, 1f, 0.55f, 1f).Weak(1.6f).React(HarvestRegionReaction.Stagger).Fiddly()
            .Parts("Head", "Skull", "Beak", "Eyes"),
        Region("neck", 1f, 0.4f, 0.4f, 0.3f, 0f).Pelt(0.4f, 0.1f, 0.2f, 0.12f).Band(0.72f, 0.86f).Weak(1.4f).Parts("Neck", "Throat"),
        Region("breast", 1f, 2f, 0.5f, 0.2f, 1f).Pelt(0.3f, 0.22f, 0.4f, 0.3f).Band(0.45f, 0.76f).Parts("Breast", "Chest", "Torso", "Body", "UpperTorso"),
        Region("belly", 1f, 0.6f, 0.2f, 0.1f, 1f).Pelt(0.32f, 0.5f, 0.36f, 0.18f).Band(0.32f, 0.48f).Parts("Belly", "Abdomen", "LowerTorso"),
        Region("wing_l", 1f, 0.5f, 0.6f, 0.8f, 0f).Pelt(0f, 0.2f, 0.3f, 0.3f).Band(0.4f, 0.9f).Side(BodySide.Left, 0.55f).Mult(0.7f).React(HarvestRegionReaction.Slow).Fiddly()
            .Parts("LeftWing", "Wings", "Wing"),
        Region("wing_r", 1f, 0.5f, 0.6f, 0.8f, 0f).Pelt(0.7f, 0.2f, 0.3f, 0.3f).Band(0.4f, 0.9f).Side(BodySide.Right, 0.55f).Mult(0.7f).React(HarvestRegionReaction.Slow).Fiddly()
            .Parts("RightWing", "Wings", "Wing"),
        Region("tail", 1f, 0.1f, 0.3f, 0.2f, 0f).Pelt(0.38f, 0.68f, 0.24f, 0.32f).Band(0.2f, 0.5f, 0f, 0.3f).Mult(0.6f).Fiddly().Parts("Tail", "TailFeathers"),
        Region("leg_l", 0.5f, 0.4f, 0.7f, 0.8f, 0f).Pelt(0.28f, 0.66f, 0.1f, 0.2f).Band(0f, 0.32f).Side(BodySide.Left, 0f).React(HarvestRegionReaction.Slow).Fiddly()
            .Parts("LeftLeg", "LeftFoot", "Legs", "Talons"),
        Region("leg_r", 0.5f, 0.4f, 0.7f, 0.8f, 0f).Pelt(0.62f, 0.66f, 0.1f, 0.2f).Band(0f, 0.32f).Side(BodySide.Right, 0f).React(HarvestRegionReaction.Slow).Fiddly()
            .Parts("RightLeg", "RightFoot", "Legs", "Talons"),
    };

    /// <summary>The regions of a fish seen from the side (head to the right).</summary>
    public static List<HarvestRegion> FishRegions() => new List<HarvestRegion>
    {
        Region("head", 0.6f, 0.2f, 0.9f, 0f, 0.4f).Pelt(0.3f, 0f, 0.4f, 0.15f).Band(0f, 1f, 0.82f, 1f).Weak(1.5f).React(HarvestRegionReaction.Stagger).Fiddly()
            .Parts("Head", "Gills", "Skull"),
        Region("back", 1f, 2f, 0.6f, 0.2f, 0f).Pelt(0.3f, 0.15f, 0.4f, 0.65f).Band(0.5f, 1f, 0.15f, 0.82f).Parts("Back", "Body", "Torso", "UpperTorso", "Chest"),
        Region("belly", 1f, 1f, 0.4f, 0.1f, 1f).Pelt(0.08f, 0.15f, 0.84f, 0.65f).Band(0f, 0.5f, 0.15f, 0.82f).Mult(1.1f).Parts("Belly", "Abdomen", "LowerTorso", "Stomach"),
        Region("tail", 0.8f, 0.4f, 0.6f, 0.4f, 0f).Pelt(0.35f, 0.8f, 0.3f, 0.2f).Band(0f, 1f, 0f, 0.15f).Mult(0.7f).Fiddly().Parts("Tail", "TailFin"),
        Region("fins", 0f, 0f, 0.3f, 0.2f, 0f).Band(0.92f, 1f, 0.35f, 0.6f).Mult(0.5f).Parts("Fins", "Fin", "DorsalFin"),
    };

    /// <summary>The regions of a serpent seen from above.</summary>
    public static List<HarvestRegion> SerpentRegions() => new List<HarvestRegion>
    {
        Region("head", 1f, 0.1f, 0.9f, 0.1f, 0.4f).Pelt(0.2f, 0f, 0.6f, 0.08f).Band(0f, 1f, 0.9f, 1f).Weak(1.8f).React(HarvestRegionReaction.Stagger).Fiddly()
            .Parts("Head", "Skull", "Jaw", "Fangs"),
        Region("neck", 1f, 0.6f, 0.6f, 0.4f, 0.2f).Pelt(0.15f, 0.08f, 0.7f, 0.12f).Band(0f, 1f, 0.78f, 0.9f).Weak(1.4f).Parts("Neck", "Throat"),
        Region("body", 1f, 2f, 0.7f, 0.4f, 1f).Pelt(0.05f, 0.2f, 0.9f, 0.55f).Band(0f, 1f, 0.2f, 0.78f).Parts("Body", "Torso", "Belly", "Chest", "Back"),
        Region("tail", 1f, 0.5f, 0.5f, 0.3f, 0f).Pelt(0.25f, 0.75f, 0.5f, 0.25f).Band(0f, 1f, 0f, 0.2f).Mult(0.6f).Parts("Tail"),
    };

    /// <summary>The regions of a spider-like creature seen from above (no hide: its shell is plates).</summary>
    public static List<HarvestRegion> ArthropodRegions() => new List<HarvestRegion>
    {
        Region("head", 0f, 0.1f, 0f, 0f, 0.6f).Armor(0.4f).Band(0f, 1f, 0.82f, 1f).Weak(1.4f).React(HarvestRegionReaction.Stagger).Parts("Head", "Eyes", "Fangs", "Chelicerae"),
        Region("thorax", 0f, 0.6f, 0f, 0.2f, 0.6f).Armor(0.5f).Band(0.2f, 1f, 0.55f, 0.82f).Parts("Thorax", "Cephalothorax", "Body", "Torso", "Chest", "Back"),
        Region("abdomen", 0f, 1f, 0f, 0f, 1f).Armor(0.15f).Band(0.2f, 1f, 0f, 0.55f).Weak(1.3f).Parts("Abdomen", "Belly", "LowerTorso"),
        Region("legs_l", 0f, 0.4f, 0f, 0.8f, 0f).Armor(0.3f).Band(0f, 0.55f).Side(BodySide.Left, 0.5f).Mult(0.6f).React(HarvestRegionReaction.Slow).Parts("LeftLegs", "Legs", "LeftLeg"),
        Region("legs_r", 0f, 0.4f, 0f, 0.8f, 0f).Armor(0.3f).Band(0f, 0.55f).Side(BodySide.Right, 0.5f).Mult(0.6f).React(HarvestRegionReaction.Slow).Parts("RightLegs", "Legs", "RightLeg"),
    };

    // ================================================================== shared materials
    /// <summary>
    /// The meat of a four-legged animal, together about <paramref name="portions"/> portions from a typical adult, each worth
    /// <paramref name="value"/> × its cut: the haunch, the backstrap and the tenderloin under it, the shoulder, the ribs and the
    /// brisket, the neck, the shanks, the cheeks, the tail - and the trimmings, what is left on the bones once the main cuts are
    /// off. A cut a body is too small to give is left out (a wolf has no tenderloin worth taking).
    /// </summary>
    private static void QuadrupedMeat(HarvestAnatomyData a, string prefix, float portions, float value, float spoil = 45f)
    {
        // A cut of <share> of the portions that needs <needs> first, left out when it would come to less than <least> portions.
        void Piece(string id, string name, float share, float least, float difficulty, float worth, float hunger, string[] needs, params (string region, float weight)[] from)
        {
            float natural = portions * share;
            if (natural < least)
                return;
            float p = Math.Max(0.6f, natural);
            HarvestMaterial m = Material(id, $"{prefix} {name}", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut")
                .Yield(Math.Max(0.6f, p * 0.8f), Math.Max(1f, p * 1.2f)).Hard(difficulty).Needs(needs).Spoils(spoil)
                .Worth(value * worth, 1f, 5f).Food(hunger).Tint(Meat);
            foreach ((string region, float weight) in from) m.From(region, 1, weight);
            a.materials.Add(m);
        }
        string[] skinned = { HarvestMethods.Hide };
        Piece("haunch", "haunch", 0.28f, 0f, 0.4f, 1.1f, 28f, skinned, ("haunch", 1f), ("hindleg_l", 0.2f), ("hindleg_r", 0.2f));
        Piece("backstrap", "backstrap", 0.11f, 0f, 0.45f, 1.6f, 30f, skinned, ("back", 1f));
        Piece("shoulder", "shoulder", 0.2f, 0f, 0.4f, 1f, 26f, skinned, ("shoulder", 1f));
        Piece("ribs", "ribs", 0.07f, 0f, 0.35f, 0.9f, 24f, skinned, ("ribs", 1f));
        Piece("neck", "neck meat", 0.07f, 0f, 0.3f, 0.7f, 22f, skinned, ("neck", 1f));
        Piece("shank", "shanks", 0.07f, 0f, 0.35f, 0.6f, 20f, skinned, ("foreleg_l", 1f), ("foreleg_r", 1f), ("hindleg_l", 1f), ("hindleg_r", 1f));
        // The tenderloin lies inside, under the spine: the body has to be opened to reach it.
        Piece("tenderloin", "tenderloin", 0.04f, 0.3f, 0.5f, 2.4f, 34f, new[] { HarvestMethods.Hide, HarvestMethods.Cavity }, ("back", 1f));
        Piece("brisket", "brisket", 0.05f, 0.4f, 0.35f, 0.9f, 24f, skinned, ("ribs", 1f), ("shoulder", 0.3f));
        Piece("cheeks", "cheeks", 0.015f, 0.1f, 0.5f, 1.5f, 22f, skinned, ("head", 1f));
        Piece("tail_meat", "tail", 0.02f, 0.15f, 0.35f, 0.8f, 20f, skinned, ("tail", 1f));
        // What is left on the bones once the main cuts are off: mince and sausage meat.
        Piece("trimmings", "trimmings", 0.08f, 0.5f, 0.3f, 0.35f, 14f, new[] { HarvestMethods.Hide, "haunch", "backstrap", "shoulder" },
            ("haunch", 1f), ("shoulder", 1f), ("ribs", 1f), ("back", 1f), ("neck", 1f));
    }

    /// <summary>Sinew of the four legs (one each) and the long sinew along the back (the best bowstring).</summary>
    private static void QuadrupedTendons(HarvestAnatomyData a, string prefix, float value)
    {
        a.materials.Add(Material("leg_sinew", $"{prefix} leg sinew", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon")
            .From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r").Count().Hard(0.5f).Needs(HarvestMethods.Hide).Spoils(60f)
            .Worth(value, 0.1f, 7f).Tint(Sinew).Describe("A tendon from a leg: bindings, lashings, glue."));
        a.materials.Add(Material("back_sinew", $"{prefix} back sinew", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "sinew")
            .From("back").Count().Hard(0.6f).Needs(HarvestMethods.Hide).Spoils(60f)
            .Worth(value * 2f, 0.15f, 10f).Tint(Sinew).Describe("The long sinew along the spine: the finest bowstrings and sinew backing."));
        a.materials.Add(Material("achilles", $"{prefix} Achilles tendon", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon")
            .From("hindleg_l").From("hindleg_r").Count().Hard(0.6f).Needs(HarvestMethods.Hide).Spoils(60f)
            .Worth(value * 1.6f, 0.12f, 8f).Tint(Sinew).Describe("The thickest, strongest tendon in the body, off the back of the hock: heavy lashings, the toughest cordage."));
        a.materials.Add(Material("neck_ligament", $"{prefix} neck ligament", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "sinew")
            .From("neck").Count().Hard(0.55f).Needs(HarvestMethods.Hide).Spoils(60f)
            .Worth(value * 1.4f, 0.1f, 8f).Tint(Sinew).Describe("The elastic band along the neck that holds the head up: springy sinew for bows and slings."));
    }

    /// <summary>The skull, the long bones of the legs, the ribs, the spine and the pelvis.</summary>
    private static void QuadrupedBones(HarvestAnatomyData a, string prefix, float value)
    {
        a.materials.Add(Material("skull", $"{prefix} skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.55f)
            .Needs(HarvestMethods.Hide).Worth(value * 3f, 1f, 10f).Tint(Ivory).Describe("A trophy, a totem, a talisman."));
        a.materials.Add(Material("femur", $"{prefix} femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("hindleg_l").From("hindleg_r").Count()
            .Hard(0.45f).Needs(HarvestMethods.Hide).Worth(value * 1.2f, 0.6f, 7f).Tint(Ivory).Describe("A long, strong bone: handles, tools, bone armour."));
        a.materials.Add(Material("humerus", $"{prefix} humerus", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("foreleg_l").From("foreleg_r").Count()
            .Hard(0.45f).Needs(HarvestMethods.Hide).Worth(value, 0.5f, 7f).Tint(Ivory));
        a.materials.Add(Material("rib_bones", $"{prefix} rib bones", HarvestMaterialKind.Bone, HarvestMethod.Bones, "ribs").From("ribs").Count()
            .Hard(0.4f).Needs(HarvestMethods.Hide).Worth(value * 1.2f, 1f, 6f).Tint(Ivory).Describe("Curved bones: needles, awls, frames, hooks."));
        a.materials.Add(Material("vertebrae", $"{prefix} vertebrae", HarvestMaterialKind.Bone, HarvestMethod.Bones, "spine").From("back").Count()
            .Hard(0.5f).Needs(HarvestMethods.Hide).Worth(value, 1f, 6f).Tint(Ivory));
        a.materials.Add(Material("pelvis", $"{prefix} pelvis", HarvestMaterialKind.Bone, HarvestMethod.Bones, "pelvis").From("haunch").Count()
            .Hard(0.5f).Needs(HarvestMethods.Hide).Worth(value * 0.8f, 0.8f, 6f).Tint(Ivory));
        a.materials.Add(Material("marrow", $"{prefix} marrow", HarvestMaterialKind.Fat, HarvestMethod.Bones, "longbone")
            .From("hindleg_l").From("hindleg_r").From("foreleg_l").From("foreleg_r").Count().Hard(0.5f).Needs(HarvestMethods.Hide).Spoils(90f)
            .Worth(value * 1.4f, 0.15f, 6f).Food(14f).Tint(new Color(0.95f, 0.85f, 0.72f)).Alchemy("oil", 1f, 0.7f)
            .Describe("Soft marrow from the long bones, reached by sawing them open: roasted in the bone it is a delicacy, rendered it is the base of a fine salve. Take the meat off first."));
    }

    /// <summary>
    /// The organs of the chest and belly: heart and lungs (behind the ribs), liver with its gall bladder, kidneys, stomach
    /// and guts. The gall, the stomach and the guts soil what is around them when torn.
    /// </summary>
    private static void Organs(HarvestAnatomyData a, string prefix, float value, string chest = "ribs", string belly = "belly", float gallValue = 0f)
    {
        a.materials.Add(Material("heart", $"{prefix} heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From(chest).Count().Hard(0.5f)
            .Spoils(18f).Worth(value * 8f, 0.4f, 8f).Food(18f).Tint(Red).Alchemy("sanguine_sap", 2f, 0.7f).Describe("Strong medicine, they say, and a hunter's due."));
        a.materials.Add(Material("lungs", $"{prefix} lungs", HarvestMaterialKind.Organ, HarvestMethod.Organs, "lungs").From(chest).Count().Hard(0.45f)
            .Spoils(14f).Worth(value * 3f, 0.6f, 6f).Tint(new Color(0.85f, 0.5f, 0.55f)));
        a.materials.Add(Material("liver", $"{prefix} liver", HarvestMaterialKind.Organ, HarvestMethod.Organs, "liver").From(belly).Count().Hard(0.55f)
            .Spoils(15f).Worth(value * 6f, 0.8f, 8f).Food(22f).Tint(Liver).Alchemy("sanguine_sap", 1.5f, 0.6f).Describe("Rich food; mind the gall bladder lying against it."));
        a.materials.Add(Material("kidneys", $"{prefix} kidney", HarvestMaterialKind.Organ, HarvestMethod.Organs, "kidney").From(belly, 2).Count().Hard(0.5f)
            .Spoils(15f).Worth(value * 3f, 0.2f, 6f).Food(10f).Tint(new Color(0.5f, 0.16f, 0.16f)));
        a.materials.Add(Material("gallbladder", $"{prefix} gall bladder", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gall").From(belly).Count().Hard(0.75f)
            .Spoils(20f).Worth(gallValue > 0f ? gallValue : value * 4f, 0.1f, 10f).Hazard().Fragile().Tint(Bile).Alchemy("bitter_resin", 2f, 0.8f)
            .Describe("Bitter bile: alchemists pay for it whole. Torn, it spoils the liver beside it."));
        a.materials.Add(Material("stomach", $"{prefix} stomach", HarvestMaterialKind.Organ, HarvestMethod.Organs, "stomach").From(belly).Count().Hard(0.5f)
            .Spoils(12f).Worth(value * 2f, 1f, 5f).Hazard().Tint(Gut).Describe("Tripe, or a waterskin once cleaned."));
        a.materials.Add(Material("intestines", $"{prefix} intestines", HarvestMaterialKind.Organ, HarvestMethod.Organs, "intestines").From(belly).Count().Hard(0.45f)
            .Spoils(10f).Worth(value * 1.5f, 2f, 5f).Hazard().Tint(Gut).Describe("Casings and catgut. Taking them out guts the carcass: its meat keeps longer."));
        MoreOrgans(a, prefix, value, chest, belly);
    }

    /// <summary>
    /// The rest of a body's parts, from the worthless to the prized, so a player learns which are worth the trouble: the
    /// spleen (nobody wants it), the bladder (a waterproof pouch), the brain (enough to tan its own hide; it must be
    /// taken fresh), the eyes (cloud within minutes), the tongue and the sweetbread (delicacies), the blood (vials of it by the
    /// size of the body, before it clots), the suet (the hard fat round the kidneys) and the adrenal glands (hidden, fragile,
    /// and worth a lot to an alchemist).
    /// </summary>
    private static void MoreOrgans(HarvestAnatomyData a, string prefix, float value, string chest, string belly, string head = "head")
    {
        a.materials.Add(Material("spleen", $"{prefix} spleen", HarvestMaterialKind.Organ, HarvestMethod.Organs, "spleen").From(belly).Count().Hard(0.45f)
            .Spoils(15f).Worth(value * 0.05f, 0.3f, 3f).Uses(HarvestUse.None).Tint(new Color(0.38f, 0.12f, 0.2f))
            .Describe("Dark and spongy. Nobody has found a use for it."));
        a.materials.Add(Material("bladder", $"{prefix} bladder", HarvestMaterialKind.Organ, HarvestMethod.Organs, "bladder").From(belly).Count().Hard(0.55f)
            .Spoils(30f).Worth(value * 1f, 0.1f, 4f).Hazard().Uses(HarvestUse.Crafting).Tint(new Color(0.9f, 0.82f, 0.6f))
            .Describe("Cleaned and dried: a waterproof pouch, a float. Torn, it soils what is around it."));
        a.materials.Add(Material("brain", $"{prefix} brain", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From(head).Count().Hard(0.65f, 5)
            .Needs(HarvestMethods.Hide).Spoils(45f).Worth(value * 1.5f, 0.4f, 7f).Fragile().Uses(HarvestUse.Crafting | HarvestUse.Alchemy)
            .Alchemy("serene_essence", 0.6f, 0.6f).Tint(new Color(0.92f, 0.78f, 0.75f))
            .Describe("Every animal has just enough brain to tan its own hide. It turns to mush within the hour."));
        a.materials.Add(Material("eyes", $"{prefix} eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From(head, 2).Count().Hard(0.6f)
            .Spoils(60f).TakeWithin(20f).Worth(value * 0.6f, 0.02f, 4f).Fragile().Uses(HarvestUse.Alchemy)
            .Alchemy("serene_essence", 0.3f, 0.7f).Tint(new Color(0.25f, 0.2f, 0.18f)).Describe("They cloud within minutes of death."));
        a.materials.Add(Material("tongue", $"{prefix} tongue", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From(head).Count().Hard(0.4f)
            .Spoils(25f).Worth(value * 1.2f, 0.3f, 4f).Food(14f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(new Color(0.78f, 0.45f, 0.5f))
            .Describe("Slow-cooked, a delicacy."));
        a.materials.Add(Material("sweetbread", $"{prefix} sweetbread", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From(chest).Count().Hard(0.55f)
            .Spoils(15f).Worth(value * 2.5f, 0.2f, 5f).Food(16f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(new Color(0.95f, 0.85f, 0.8f))
            .Describe("A small pale gland by the heart. Cooks pay well for it."));
        // Blood is drawn off into vials soon after death, before it clots: a bigger body gives more vials (the square root of its
        // mass keeps a cow to a handful), a rabbit none worth drawing. Drawing most of it bleeds the carcass: its meat keeps longer.
        int vials = BloodVials(a);
        if (vials > 0)
            a.materials.Add(Material("blood", $"{prefix} blood", HarvestMaterialKind.Blood, HarvestMethod.Organs, "gland").From(chest, vials).Count().Hard(0.35f)
                .Spoils(20f).TakeWithin(10f).Container(Containers.Vial).Worth(value * 1f, 0.25f, 4f).Uses(HarvestUse.Alchemy | HarvestUse.Food)
                .Alchemy("sanguine_sap", 1f, 0.9f).Tint(new Color(0.5f, 0.05f, 0.08f))
                .Describe("Drawn off into vials before it clots, and the sooner the better: black pudding, or a base for blood draughts. Draw most of it and the carcass is bled, and its meat keeps longer."));
        // The hard fat round the kidneys: it renders cleaner and keeps far longer than the fat under the skin.
        float slabs = Math.Max(0.6f, (float)Math.Sqrt(a.mass) / 12f);
        a.materials.Add(Material("suet", $"{prefix} suet", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From(belly).From("back", 1, 0.5f)
            .Yield(slabs * 0.8f, slabs * 1.2f, "slab").Hard(0.35f).Needs(HarvestMethods.Hide, HarvestMethods.Cavity).Spoils(160f)
            .Worth(value * 1.4f, 0.6f, 4f).Food(10f).Tint(Fat).Alchemy("oil", 2f, 0.6f)
            .Describe("The hard white fat packed round the kidneys: puddings, pastry, candles. It keeps far longer than other fat."));
        a.materials.Add(Material("adrenals", $"{prefix} adrenal gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From(belly, 2).Count().Hard(0.75f, 10)
            .Rare(1f, 12).Spoils(20f).Worth(value * 7f, 0.01f, 10f, 2).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade)
            .Alchemy("berserker_essence", 0.6f, 0.7f).Tint(new Color(0.85f, 0.6f, 0.25f))
            .Describe("Two tiny glands on the kidneys, easy to miss: the fury of the fight, for an alchemist."));
    }

    /// <summary>How many vials of blood a body gives: about a third of the square root of its mass in kilos (a wolf 2, a deer 3, a bear 5, a cow 8; a rabbit none).</summary>
    public static int BloodVials(HarvestAnatomyData a) => a == null ? 0 : Math.Min(12, (int)Math.Round(Math.Sqrt(Math.Max(0f, a.mass)) / 3.0));

    // ================================================================== unusual bodies
    /// <summary>The regions of a shapeless creature (a slime, an ooze): its body, and the core floating in it (its weak point).</summary>
    public static List<HarvestRegion> AmorphousRegions() => new List<HarvestRegion>
    {
        Region("body", 0.6f, 1.6f, 0f, 0f, 0.4f).Pelt(0.1f, 0.1f, 0.8f, 0.8f).Band(0f, 1f)
            .Parts("Body", "Torso", "Chest", "Belly", "Back", "Head", "UpperTorso", "LowerTorso").Named("Body (the gel)"),
        Region("core", 0f, 0.2f, 0f, 0f, 1f).Band(0.35f, 0.65f, 0.35f, 0.65f).Weak(2.2f).React(HarvestRegionReaction.Stagger)
            .Parts("Core", "Nucleus", "Heart"),
    };

    /// <summary>The regions of a turtle seen from the side (head to the right): head, neck, the domed shell, the plastron under it, four legs, a tail.</summary>
    public static List<HarvestRegion> ShelledRegions() => new List<HarvestRegion>
    {
        Region("head", 1f, 0.2f, 0.9f, 0.1f, 0.1f).Pelt(0.4f, 0f, 0.2f, 0.15f).Band(0.3f, 0.75f, 0.9f, 1f).Weak(1.6f).React(HarvestRegionReaction.Stagger).Fiddly()
            .Parts("Head", "Skull", "Jaw", "Beak", "Eyes"),
        Region("neck", 1f, 0.6f, 0.5f, 0.4f, 0f).Pelt(0.38f, 0.15f, 0.24f, 0.15f).Band(0.3f, 0.6f, 0.8f, 0.92f).Weak(1.5f).Parts("Neck", "Throat"),
        Region("shell", 0f, 0.2f, 1f, 0f, 0f).Armor(0.9f).Defense(8f).Band(0.45f, 1f, 0.1f, 0.88f)
            .Parts("Shell", "Carapace", "Back", "Body", "Torso", "UpperTorso", "Chest").Named("Shell (the carapace)"),
        Region("plastron", 0f, 1.8f, 0.6f, 0.2f, 1f).Armor(0.6f).Band(0.25f, 0.45f, 0.15f, 0.85f)
            .Parts("Plastron", "Belly", "Abdomen", "LowerTorso", "Stomach").Named("Plastron (the belly shell)"),
        Region("foreleg_l", 1f, 0.6f, 0.6f, 0.8f, 0f).Pelt(0f, 0.3f, 0.3f, 0.2f).Band(0f, 0.33f, 0.6f, 0.82f).Side(BodySide.Left, 0f).Mult(0.7f)
            .React(HarvestRegionReaction.Slow).Fiddly().Parts("LeftForeleg", "LeftFrontLeg", "LeftArm", "Forelegs", "Legs"),
        Region("foreleg_r", 1f, 0.6f, 0.6f, 0.8f, 0f).Pelt(0.7f, 0.3f, 0.3f, 0.2f).Band(0f, 0.33f, 0.6f, 0.82f).Side(BodySide.Right, 0f).Mult(0.7f)
            .React(HarvestRegionReaction.Slow).Fiddly().Parts("RightForeleg", "RightFrontLeg", "RightArm", "Forelegs", "Legs"),
        Region("hindleg_l", 1f, 0.7f, 0.6f, 0.8f, 0f).Pelt(0f, 0.6f, 0.3f, 0.2f).Band(0f, 0.33f, 0.15f, 0.38f).Side(BodySide.Left, 0f).Mult(0.7f)
            .React(HarvestRegionReaction.Slow).Fiddly().Parts("LeftHindleg", "LeftHindLeg", "LeftLeg", "Hindlegs", "Legs"),
        Region("hindleg_r", 1f, 0.7f, 0.6f, 0.8f, 0f).Pelt(0.7f, 0.6f, 0.3f, 0.2f).Band(0f, 0.33f, 0.15f, 0.38f).Side(BodySide.Right, 0f).Mult(0.7f)
            .React(HarvestRegionReaction.Slow).Fiddly().Parts("RightHindleg", "RightHindLeg", "RightLeg", "Hindlegs", "Legs"),
        Region("tail", 1f, 0.1f, 0.3f, 0.2f, 0f).Pelt(0.42f, 0.85f, 0.16f, 0.15f).Band(0.28f, 0.42f, 0f, 0.15f).Mult(0.5f).Fiddly().Parts("Tail"),
    };

    /// <summary>
    /// <paramref name="count"/> - 1 more copies of region <paramref name="baseId"/>, drawn as copies of its slot ("head#2",
    /// "head#3"...) and hit as their own body parts (<paramref name="partPrefix"/>2, 3...). <paramref name="pivot"/>: what the
    /// copies turn about (zero = automatic). On the hide, the first and its copies share <paramref name="peltBand"/> side by side.
    /// </summary>
    private static void MoreOf(HarvestAnatomyData a, string baseId, int count, string partPrefix, Rect peltBand, Vector2 pivot = default)
    {
        HarvestRegion first = a.Region(baseId);
        if (first == null || count < 2)
            return;
        float w = peltBand.width / count;
        first.pelt = new Rect(peltBand.x, peltBand.y, w, peltBand.height);
        for (int n = 2; n <= count; n++)
        {
            HarvestRegion r = first.Clone();
            r.id = $"{baseId}_{n}";
            r.displayName = $"{first.Name} {n}";
            r.slot = $"{first.Slot}#{n}";
            r.copyPivot = pivot;
            r.bodyParts = new List<string> { partPrefix + n, $"{partPrefix}_{n}" };
            r.pelt = new Rect(peltBand.x + w * (n - 1), peltBand.y, w, peltBand.height);
            a.regions.Add(r);
        }
    }

    /// <summary>A slime: a sack of gel round a core. No bones, no meat: its membrane, its gel, its core - and now and then a pearl.</summary>
    public static HarvestAnatomyData Slime()
    {
        HarvestAnatomyData a = New("slime", "Slime", HarvestBodyPlan.Amorphous, 40f, 0.8f, 6, 6,
            "A quivering sack of gel round a glowing core. Strike the core.", "Slime", "Ooze", "Jelly", "Blob");
        a.hideColor = new Color(0.45f, 0.75f, 0.5f);
        a.hairColor = new Color(0.55f, 0.85f, 0.6f);
        a.meatColor = new Color(0.4f, 0.7f, 0.45f);
        a.regions = AmorphousRegions();
        a.materials.Add(Material("membrane", "Slime membrane", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("body").Yield(1f, 1f, "sheet").Hard(0.5f)
            .Spoils(240f).Worth(6f, 0.6f, 8f).PlainHide().Uses(HarvestUse.Crafting).Tint(new Color(0.6f, 0.9f, 0.65f))
            .Describe("A tough, clear film: waterproof patches, the panes of a lantern."));
        a.materials.Add(Material("gel", "Slime gel", HarvestMaterialKind.Other, HarvestMethod.Butchering, "fat").From("body").Yield(4f, 8f, "dollop").Hard(0.25f)
            .Needs(HarvestMethods.Hide).Spoils(180f).Worth(0.8f, 0.5f, 3f).Uses(HarvestUse.Alchemy | HarvestUse.Crafting).Alchemy("kelp_gel", 1.5f, 0.9f)
            .Tint(new Color(0.5f, 0.85f, 0.55f)).Describe("Scooped out once the membrane is off. Dries into a strong glue."));
        a.materials.Add(Material("core", "Slime core", HarvestMaterialKind.Essence, HarvestMethod.Organs, "gland").From("core").Count().Hard(0.6f)
            .Worth(25f, 0.3f, 12f, 2).Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("mana_essence", 2f, 0.6f).Tint(new Color(0.75f, 1f, 0.6f))
            .Describe("Still faintly glowing. Never rots."));
        a.materials.Add(Material("pearl", "Slime pearl", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("core").Count().Rare(0.05f, 15).Hard(0.5f)
            .Worth(90f, 0.02f, 15f, 3).Uses(HarvestUse.Trade).Tint(new Color(0.95f, 0.95f, 0.85f))
            .Describe("A smooth bead the core grows round whatever it cannot digest. Collectors pay well."));
        return a;
    }

    /// <summary>A giant turtle: a shell to cut away, horn scutes, meat and eggs under the plastron. Its skin is only on the neck and legs.</summary>
    public static HarvestAnatomyData GiantTurtle()
    {
        HarvestAnatomyData a = New("giant_turtle", "Giant turtle", HarvestBodyPlan.Shelled, 220f, 0.9f, 5, 18,
            "An armoured grazer: the plastron must come off before anything inside can be reached.", "Turtle", "Tortoise", "Terrapin");
        a.hideColor = new Color(0.45f, 0.5f, 0.35f);
        a.hairColor = new Color(0.38f, 0.42f, 0.3f);
        a.meatColor = new Color(0.62f, 0.32f, 0.28f);
        a.toughness = 1.2f;
        a.regions = ShelledRegions();
        a.materials.Add(Material("skin", "Turtle skin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("neck").From("foreleg_l", 1, 0.3f).From("foreleg_r", 1, 0.3f)
            .Yield(1f, 1f, "skin").Hard(0.6f).Spoils(150f).Worth(8f, 1f, 8f).Tannery("snake").Tint(new Color(0.45f, 0.5f, 0.35f))
            .Describe("Leathery and pebbled, off the neck and legs: a long strip of scaled leather."));
        a.materials.Add(Material("shell", "Turtle shell", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("shell").Count().Hard(0.7f, 5)
            .Worth(60f, 12f, 16f, 3).Uses(HarvestUse.Crafting | HarvestUse.Trophy | HarvestUse.Trade).Tint(new Color(0.5f, 0.45f, 0.3f))
            .Describe("The whole carapace: a shield, a cradle, a trophy."));
        a.materials.Add(Material("scutes", "Turtle scute", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("shell", 13).Count().Hard(0.45f)
            .Worth(4f, 0.05f, 4f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.6f, 0.45f, 0.25f))
            .Describe("Horn plates off the shell: tortoiseshell combs, inlay, spectacles."));
        a.materials.Add(Material("plastron", "Plastron", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("plastron").Count().Hard(0.65f)
            .Worth(25f, 6f, 10f, 2).Uses(HarvestUse.Crafting).Tint(new Color(0.85f, 0.78f, 0.55f)).Describe("The belly shell. Off it comes before anything inside."));
        a.materials.Add(Material("meat", "Turtle meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("plastron").From("hindleg_l", 1, 0.2f).From("hindleg_r", 1, 0.2f)
            .Yield(6f, 10f, "portion").Hard(0.4f).Needs("plastron").Spoils(40f).Worth(3f, 1f, 5f).Food(24f).Tint(a.meatColor).Describe("Seven kinds of meat in one, they say."));
        a.materials.Add(Material("fat", "Turtle fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("plastron").Yield(1f, 2f, "slab").Hard(0.3f)
            .Needs("plastron").Spoils(80f).Worth(2f, 0.8f, 3f).Food(10f).Tint(Fat).Alchemy("oil", 2f, 0.6f));
        a.materials.Add(Material("heart", "Turtle heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("plastron").Count().Hard(0.5f)
            .Needs("plastron").Spoils(25f).Worth(6f, 0.2f, 6f).Tint(Red).Alchemy("vital_essence", 1f, 0.5f).Describe("It beats long after death: slow, patient."));
        a.materials.Add(Material("liver", "Turtle liver", HarvestMaterialKind.Organ, HarvestMethod.Organs, "liver").From("plastron").Count().Hard(0.5f)
            .Needs("plastron").Spoils(18f).Worth(4f, 0.8f, 5f).Food(16f).Tint(Liver));
        a.materials.Add(Material("eggs", "Turtle egg", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("plastron", 6).Count().Rare(0.3f, 6).Hard(0.5f)
            .Needs("plastron").Spoils(120f).Worth(5f, 0.08f, 4f).Fragile().Food(8f).Uses(HarvestUse.Food | HarvestUse.Trade).Tint(new Color(0.95f, 0.93f, 0.85f))
            .Describe("A clutch of leathery eggs, ready to lay."));
        a.materials.Add(Material("beak", "Turtle beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.5f)
            .Worth(5f, 0.1f, 4f).Tint(new Color(0.3f, 0.28f, 0.22f)));
        return a;
    }

    /// <summary>A cerberus: a great black hound with three heads - three skulls, a dozen fangs, and a hellfire gland in each throat.</summary>
    public static HarvestAnatomyData Cerberus()
    {
        HarvestAnatomyData a = New("cerberus", "Cerberus", HarvestBodyPlan.Quadruped, 180f, 1.3f, 12, 16,
            "A three-headed hound from below. Each head breathes its own fire.", "Cerberus", "Hellhound");
        a.hideColor = new Color(0.16f, 0.13f, 0.12f);
        a.hairColor = new Color(0.1f, 0.08f, 0.08f);
        a.meatColor = new Color(0.55f, 0.18f, 0.15f);
        a.toughness = 1.2f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Fire, resist = 0.8f });
        a.regions = QuadrupedRegions();
        MoreOf(a, "head", 3, "Head", new Rect(0.08f, 0f, 0.84f, 0.13f));
        a.materials.Add(Material("pelt", "Cerberus pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.6f, 10).Spoils(140f)
            .Worth(70f, 10f, 20f, 3).Tannery("bear").Tint(a.hairColor).Describe("Coarse black fur that never quite cools."));
        QuadrupedMeat(a, "Cerberus", 20f, 2.5f);
        QuadrupedTendons(a, "Cerberus", 6f);
        QuadrupedBones(a, "Cerberus", 6f);
        a.Material("skull").From("head_2").From("head_3"); // three heads, three skulls
        Organs(a, "Cerberus", 3f, gallValue: 30f);
        Claws(a, "claws", "Cerberus claw", 5, 5, 8f, 0.5f);
        a.materials.Add(Material("fangs", "Cerberus fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).From("head_2", 4).From("head_3", 4)
            .Count().Hard(0.55f).Worth(10f, 0.04f, 6f, 2).Tint(Ivory));
        a.materials.Add(Material("hellfire_gland", "Hellfire gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("head").From("head_2").From("head_3")
            .Count().Hard(0.8f, 15).Spoils(40f).TakeWithin(25f).Worth(70f, 0.4f, 18f, 4).Fragile().Hazard().Uses(HarvestUse.Alchemy | HarvestUse.Trade)
            .Alchemy("ember_spirit", 2f, 0.8f).Tint(new Color(1f, 0.35f, 0.1f))
            .Describe("One in each throat. It goes cold within half an hour of death; burst, it burns what is around it."));
        return a;
    }

    /// <summary>A hydra: a scaled body with five necks, five heads, five venom glands - and a heart that will not stop trying to heal.</summary>
    public static HarvestAnatomyData Hydra()
    {
        HarvestAnatomyData a = New("hydra", "Hydra", HarvestBodyPlan.Quadruped, 900f, 2.4f, 10, 14,
            "A many-headed swamp wyrm. Cut a neck and two grow back - unless the stump is burned.", "Hydra");
        a.hideColor = new Color(0.25f, 0.35f, 0.3f);
        a.hairColor = new Color(0.2f, 0.3f, 0.26f);
        a.meatColor = new Color(0.5f, 0.25f, 0.22f);
        a.toughness = 1.3f;
        a.regeneration = 0.4f;
        a.regions = QuadrupedRegions();
        a.Region("neck").Weak(1.3f);
        // Five necks fanned from the shoulders, each with its head: necks and heads turn about the same point, so every
        // head stays on its own neck.
        var shoulder = new Vector2(0.78f, 0.66f);
        MoreOf(a, "neck", 5, "Neck", new Rect(0f, 0.11f, 1f, 0.11f), shoulder);
        MoreOf(a, "head", 5, "Head", new Rect(0f, 0f, 1f, 0.11f), shoulder);
        a.materials.Add(Material("hide", "Hydra hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.7f, 15).Spoils(200f)
            .Worth(90f, 25f, 24f, 3).Tannery("drake").Tint(a.hideColor).Describe("Scaled and slick: armour that sheds water and blades alike."));
        QuadrupedMeat(a, "Hydra", 40f, 1.8f);
        QuadrupedTendons(a, "Hydra", 8f);
        QuadrupedBones(a, "Hydra", 7f);
        a.Material("skull").From("head_2").From("head_3").From("head_4").From("head_5");
        Organs(a, "Hydra", 4f);
        a.materials.Add(Material("fangs", "Hydra fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 2).From("head_2", 2).From("head_3", 2)
            .From("head_4", 2).From("head_5", 2).Count().Hard(0.55f).Worth(14f, 0.06f, 7f, 2).Tint(Ivory));
        a.materials.Add(Material("venom_gland", "Hydra venom gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("head").From("head_2").From("head_3")
            .From("head_4").From("head_5").Count().Hard(0.7f, 10).Spoils(40f).Worth(30f, 0.1f, 12f, 3).Fragile().Hazard().Tint(Venom).Alchemy("venom", 2f, 0.8f)
            .Describe("One behind each set of fangs."));
        // Its heart is no ordinary one: it still tries to heal.
        HarvestMaterial heart = a.Material("heart").Hard(0.65f, 15).Spoils(90f).Worth(150f, 4f, 26f, 5).Uses(HarvestUse.Alchemy | HarvestUse.Trade)
            .Tint(new Color(0.35f, 0.5f, 0.3f)).Describe("It still tries to grow back what was cut away.");
        heart.alchemy.Clear();
        heart.Alchemy("restorative_essence", 3f, 0.5f);
        heart.edible = false;
        return a;
    }

    /// <summary>The containers built-in materials are taken into (Professions ▸ Harvesting ▸ Create Tools makes the items when the project has none).</summary>
    public static class Containers
    {
        public const string Vial = "Empty vial";
    }

    private static void Claws(HarvestAnatomyData a, string id, string name, int front, int hind, float value, float difficulty = 0.45f)
    {
        HarvestMaterial m = Material(id, name, HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").Count().Hard(difficulty).Worth(value, 0.03f, 4f).Tint(Horn);
        if (front > 0) m.From("foreleg_l", front).From("foreleg_r", front);
        if (hind > 0) m.From("hindleg_l", hind).From("hindleg_r", hind);
        a.materials.Add(m);
    }

    private static HarvestAnatomyData New(string id, string name, HarvestBodyPlan plan, float mass, float height, int peltW, int peltH, string description, params string[] mobTypes) =>
        new HarvestAnatomyData
        {
            id = id, displayName = name, plan = plan, mass = mass, referenceHeight = height, peltSize = new Vector2Int(peltW, peltH),
            description = description, mobTypes = new List<string>(mobTypes),
        };

    // ================================================================== four-legged animals
    public static HarvestAnatomyData Bear()
    {
        HarvestAnatomyData a = New("bear", "Bear", HarvestBodyPlan.Quadruped, 250f, 1.4f, 12, 16,
            "A heavy, thick-furred predator: a great pelt, fat, claws and the prized gall.", "Bear", "Grizzly");
        a.hideColor = new Color(0.45f, 0.32f, 0.22f);
        a.hairColor = new Color(0.28f, 0.19f, 0.12f);
        a.regions = QuadrupedRegions();
        a.Region("head").bonusDefense = 3f; // a thick skull
        a.materials.Add(Material("pelt", "Bear pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.55f).Spoils(120f)
            .Worth(45f, 9f, 16f, 2).Tannery("bear").Tint(new Color(0.35f, 0.24f, 0.15f)).Describe("A huge, very thick pelt: warm cloaks, rugs, heavy leather."));
        QuadrupedMeat(a, "Bear", 30f, 2.2f);
        a.materials.Add(Material("fat", "Bear fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly", 1, 1f).From("back", 1, 0.5f)
            .Yield(3f, 5f, "slab").Hard(0.3f).Needs(HarvestMethods.Hide).Spoils(80f).Worth(3f, 0.8f, 4f).Food(12f).Tint(Fat)
            .Alchemy("oil", 3f, 0.6f).Describe("Renders into tallow and oil: lamps, waterproofing, salves."));
        QuadrupedTendons(a, "Bear", 5f);
        QuadrupedBones(a, "Bear", 4f);
        Organs(a, "Bear", 2f, gallValue: 40f);
        Claws(a, "claws", "Bear claw", 5, 5, 5f, 0.5f);
        a.materials.Add(Material("fangs", "Bear fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.55f)
            .Worth(6f, 0.03f, 5f).Tint(Ivory));
        a.materials.Add(Material("bezoar", "Bezoar stone", HarvestMaterialKind.Other, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.12f, 15)
            .Hard(0.45f).Worth(60f, 0.1f, 15f, 3).Tint(new Color(0.6f, 0.55f, 0.4f)).Alchemy("antitoxin", 2f, 0.5f).Describe("A smooth stone from the stomach, said to draw out any poison."));
        return a;
    }

    public static HarvestAnatomyData Wolf()
    {
        HarvestAnatomyData a = New("wolf", "Wolf", HarvestBodyPlan.Quadruped, 45f, 0.85f, 8, 11,
            "A lean pack hunter: a thick winter pelt, fangs and claws.", "Wolf", "Warg", "Fox", "Hound", "Dog", "Coyote", "Jackal");
        a.hideColor = new Color(0.55f, 0.52f, 0.48f);
        a.hairColor = new Color(0.42f, 0.4f, 0.38f);
        a.regions = QuadrupedRegions();
        a.materials.Add(Material("pelt", "Wolf pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.45f).Spoils(120f)
            .Worth(20f, 3f, 12f).Tannery("wolf").Tint(new Color(0.5f, 0.48f, 0.45f)).Describe("A thick fur: hoods, cloaks, linings."));
        QuadrupedMeat(a, "Wolf", 5f, 1f);
        QuadrupedTendons(a, "Wolf", 3f);
        QuadrupedBones(a, "Wolf", 2f);
        Organs(a, "Wolf", 1f);
        Claws(a, "claws", "Wolf claw", 5, 4, 2f);
        a.materials.Add(Material("fangs", "Wolf fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.5f)
            .Worth(5f, 0.02f, 5f).Tint(Ivory).Describe("Necklaces, charms, arrowheads."));
        a.materials.Add(Material("musk_gland", "Scent gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("haunch").Count().Rare(0.35f, 10)
            .Hard(0.65f).Spoils(30f).Worth(20f, 0.05f, 12f, 2).Fragile().Tint(new Color(0.7f, 0.6f, 0.3f)).Alchemy("esters", 1.5f, 0.7f).Describe("Lures for traps, and a base for scents."));
        return a;
    }

    public static HarvestAnatomyData Deer()
    {
        HarvestAnatomyData a = New("deer", "Deer", HarvestBodyPlan.Quadruped, 80f, 1.1f, 8, 10,
            "A swift grazer: supple hide, lean venison, and a stag's antlers.", "Deer", "Stag", "Doe", "Elk", "Moose", "Reindeer");
        a.hideColor = new Color(0.62f, 0.45f, 0.3f);
        a.hairColor = new Color(0.55f, 0.38f, 0.22f);
        a.regions = QuadrupedRegions();
        a.materials.Add(Material("hide", "Deer hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.4f).Spoils(120f)
            .Worth(14f, 3f, 12f).Tannery("deer").Tint(new Color(0.6f, 0.43f, 0.28f)).Describe("Thin and supple: gloves, wraps, garments."));
        QuadrupedMeat(a, "Venison", 9f, 1.4f);
        QuadrupedTendons(a, "Deer", 3f);
        QuadrupedBones(a, "Deer", 2f);
        Organs(a, "Deer", 1f);
        a.materials.Add(Material("antlers", "Antler", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "antler").From("head", 2).Count().Rare(0.6f, 0)
            .Hard(0.45f).Worth(18f, 0.8f, 8f).Tint(new Color(0.7f, 0.6f, 0.45f)).Describe("Only stags carry them: handles, picks, glue, trophies."));
        a.materials.Add(Material("hooves", "Hoof", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "claw").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r")
            .Count().Hard(0.35f).Worth(1.5f, 0.1f, 3f).Tint(Horn).Describe("Boiled down for glue."));
        a.materials.Add(Material("musk_pod", "Musk pod", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.15f, 15)
            .Hard(0.7f).Spoils(40f).Worth(45f, 0.05f, 14f, 2).Fragile().Tint(new Color(0.55f, 0.4f, 0.25f)).Alchemy("esters", 2.5f, 0.7f).Describe("Perfumers pay dearly for it."));
        return a;
    }

    public static HarvestAnatomyData Boar()
    {
        HarvestAnatomyData a = New("boar", "Boar", HarvestBodyPlan.Quadruped, 90f, 0.9f, 9, 12,
            "A bristly, ill-tempered brute: tough hide, rich pork, tusks.", "Boar", "Pig", "Hog", "Swine", "Sow");
        a.hideColor = new Color(0.4f, 0.32f, 0.27f);
        a.hairColor = new Color(0.25f, 0.2f, 0.17f);
        a.toughness = 1.15f;
        a.regions = QuadrupedRegions();
        a.Region("shoulder").bonusDefense = 2f; // the shield of gristle over a boar's shoulders
        a.materials.Add(Material("hide", "Boar hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.5f).Spoils(120f)
            .Worth(12f, 4f, 12f).Tannery("boar").Tint(new Color(0.38f, 0.3f, 0.25f)).Describe("Tough and bristly: belts, soles, armour."));
        QuadrupedMeat(a, "Pork", 11f, 1.2f);
        a.materials.Add(Material("fat", "Lard", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly", 1, 1f).From("back", 1, 0.6f)
            .Yield(2f, 4f, "slab").Hard(0.3f).Needs(HarvestMethods.Hide).Spoils(80f).Worth(2.5f, 0.6f, 4f).Food(12f).Tint(Fat).Alchemy("oil", 2.5f, 0.6f));
        QuadrupedTendons(a, "Boar", 3f);
        QuadrupedBones(a, "Boar", 2f);
        Organs(a, "Boar", 1f);
        a.materials.Add(Material("tusks", "Boar tusk", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tusk").From("head", 2).Count().Hard(0.5f)
            .Worth(10f, 0.1f, 7f).Tint(Ivory).Describe("Hooked ivory: knives, pendants, trophies."));
        a.materials.Add(Material("hooves", "Hoof", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "claw").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r")
            .Count().Hard(0.35f).Worth(1.5f, 0.1f, 3f).Tint(Horn));
        return a;
    }

    public static HarvestAnatomyData Rabbit()
    {
        HarvestAnatomyData a = New("rabbit", "Rabbit", HarvestBodyPlan.Quadruped, 2f, 0.3f, 3, 4,
            "A small game animal: a soft pelt, a little meat, a lucky foot.", "Rabbit", "Hare", "Bunny");
        a.hideColor = new Color(0.7f, 0.62f, 0.52f);
        a.hairColor = new Color(0.62f, 0.55f, 0.46f);
        a.regions = QuadrupedRegions();
        a.materials.Add(Material("pelt", "Rabbit pelt", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "pelt").Hard(0.35f).Spoils(100f)
            .Worth(2f, 0.2f, 5f).Tannery("rabbit").Tint(new Color(0.66f, 0.58f, 0.48f)).Describe("Small and soft: linings, mittens."));
        a.materials.Add(Material("saddle", "Rabbit saddle", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("back").From("ribs", 1, 0.5f)
            .Yield(1f, 1f).Hard(0.3f).Needs(HarvestMethods.Hide).Spoils(45f).Worth(1.5f, 0.4f, 3f).Food(14f).Tint(Meat));
        a.materials.Add(Material("legs", "Rabbit legs", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("haunch").From("hindleg_l", 1, 0.5f).From("hindleg_r", 1, 0.5f)
            .Yield(1f, 2f).Hard(0.3f).Needs(HarvestMethods.Hide).Spoils(45f).Worth(1f, 0.3f, 3f).Food(12f).Tint(Meat));
        a.materials.Add(Material("foot", "Rabbit's foot", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "paw").From("foreleg_l").From("foreleg_r").From("hindleg_l").From("hindleg_r")
            .Count().Hard(0.3f).Worth(3f, 0.03f, 3f).Tint(new Color(0.75f, 0.7f, 0.62f)).Describe("For luck."));
        return a;
    }

    public static HarvestAnatomyData Sheep()
    {
        HarvestAnatomyData a = New("sheep", "Sheep", HarvestBodyPlan.Quadruped, 60f, 0.9f, 8, 10,
            "A woolly grazer: a fleece-covered skin, mutton, a ram's horns.", "Sheep", "Ram", "Lamb", "Ewe", "Goat");
        a.hideColor = new Color(0.82f, 0.78f, 0.7f);
        a.hairColor = new Color(0.9f, 0.88f, 0.82f);
        a.regions = QuadrupedRegions();
        a.materials.Add(Material("sheepskin", "Sheepskin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "skin").Hard(0.4f).Spoils(120f)
            .Worth(12f, 3f, 10f).Tannery("deer").Tint(new Color(0.88f, 0.85f, 0.78f)).Describe("The wool still on: rugs, saddle pads, warm linings."));
        QuadrupedMeat(a, "Mutton", 7f, 1f);
        QuadrupedTendons(a, "Sheep", 2f);
        QuadrupedBones(a, "Sheep", 1.5f);
        Organs(a, "Sheep", 0.8f);
        a.materials.Add(Material("horns", "Ram horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Rare(0.5f, 0)
            .Hard(0.45f).Worth(8f, 0.4f, 6f).Tint(new Color(0.65f, 0.58f, 0.45f)).Describe("Only rams carry them: cups, bows, horns to blow."));
        return a;
    }

    // ================================================================== creatures of legend
    public static HarvestAnatomyData Drake()
    {
        HarvestAnatomyData a = New("drake", "Drake", HarvestBodyPlan.Quadruped, 400f, 1.8f, 10, 14,
            "A wingless dragon's cousin in scales: fire-proof hide, scales, a fire gland - and, rarely, a heartstone.",
            "Drake", "Dragon", "Wyrmling");
        a.hideColor = new Color(0.3f, 0.38f, 0.26f);
        a.hairColor = new Color(0.22f, 0.3f, 0.2f);
        a.meatColor = new Color(0.6f, 0.2f, 0.18f);
        a.toughness = 1.3f;
        a.resistances.Add(new HarvestElementResistance { element = ElementType.Fire, resist = 0.9f });
        a.regions = QuadrupedRegions(true);
        foreach (string id in new[] { "back", "shoulder", "haunch", "tail", "neck", "head" }) a.Region(id).armor = 0.5f;
        a.Region("belly").armor = 0.1f;
        a.Region("belly").Weak(1.4f).Named("Belly (soft scales)");
        a.materials.Add(Material("hide", "Drake hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("back").Yield(1f, 1f, "hide").Hard(0.65f, 15).Spoils(240f)
            .Worth(150f, 14f, 30f, 4).Tannery("drake").Tint(new Color(0.3f, 0.4f, 0.27f)).Describe("Scaled and fire-proof by nature: the finest armour leather."));
        a.materials.Add(Material("scales", "Drake scale", HarvestMaterialKind.Scales, HarvestMethod.Trophies, "scale").From("back", 6).From("shoulder", 4).From("haunch", 4).From("tail", 3)
            .Count().Hard(0.5f).Worth(8f, 0.05f, 5f, 3).Tint(new Color(0.32f, 0.45f, 0.3f)).Describe("Loose scales for scale mail and shields."));
        a.materials.Add(Material("membrane", "Wing membrane", HarvestMaterialKind.Hide, HarvestMethod.Skinning, "membrane").From("wing_l").From("wing_r").Count()
            .Hard(0.7f, 10).Spoils(180f).Worth(30f, 1.5f, 14f, 3).Tint(new Color(0.45f, 0.35f, 0.3f)).Describe("Thin, tough, light: kites, sails, fine armour panels."));
        a.materials.Add(Material("meat", "Drake meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("haunch").From("back", 1, 0.8f).From("shoulder", 1, 0.8f)
            .Yield(10f, 16f).Hard(0.5f).Needs(HarvestMethods.Hide).Spoils(60f).Worth(5f, 1f, 6f, 2).Food(30f).Tint(a.meatColor).Describe("Tough and smoky; it warms you from inside."));
        QuadrupedTendons(a, "Drake", 12f);
        a.materials.Add(Material("skull", "Drake skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.6f)
            .Needs(HarvestMethods.Hide).Worth(60f, 4f, 16f, 3).Tint(Ivory));
        a.materials.Add(Material("femur", "Drake femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("hindleg_l").From("hindleg_r").Count()
            .Hard(0.55f).Needs(HarvestMethods.Hide).Worth(20f, 2f, 10f, 3).Tint(Ivory));
        a.materials.Add(Material("heart", "Drake heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("ribs").Count().Hard(0.55f)
            .Spoils(30f).Worth(50f, 2f, 14f, 3).Tint(Red).Alchemy("draconic_ichor", 2f, 0.6f).Describe("Still warm long after death."));
        a.materials.Add(Material("fire_gland", "Fire gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("belly").Count().Hard(0.8f, 20)
            .Spoils(40f).Worth(80f, 1f, 20f, 4).Fragile().Hazard().Tint(new Color(1f, 0.45f, 0.15f)).Alchemy("ember_spirit", 3f, 0.8f)
            .Describe("The sac of oil a drake breathes fire with. Burst, it burns what is around it."));
        a.materials.Add(Material("heartstone", "Heartstone", HarvestMaterialKind.Essence, HarvestMethod.Organs, "gland").From("ribs").Count().Rare(0.25f, 20)
            .Hard(0.6f).Worth(200f, 0.3f, 30f, 5).Rarity(HarvestRarity.Legendary).Tint(new Color(1f, 0.3f, 0.25f)).Alchemy("wyrmblood_essence", 2f, 0.4f).Describe("A crystal grown around an old drake's heart, glowing faintly."));
        a.materials.Add(Material("horns", "Drake horn", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "horn").From("head", 2).Count().Hard(0.55f)
            .Worth(30f, 1.5f, 12f, 3).Tint(new Color(0.3f, 0.26f, 0.22f)));
        a.materials.Add(Material("eyes", "Drake eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("head", 2).Count().Hard(0.7f, 10)
            .Spoils(90f).TakeWithin(30f).Worth(35f, 0.1f, 12f, 3).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade)
            .Alchemy("salamander_essence", 1f, 0.6f).Tint(new Color(0.95f, 0.65f, 0.15f)).Describe("Slit-pupilled, still warm. Fire-seers grind them."));
        Claws(a, "claws", "Drake claw", 4, 4, 12f, 0.55f);
        a.materials.Add(Material("fangs", "Drake fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 4).Count().Hard(0.6f)
            .Worth(15f, 0.1f, 8f, 3).Tint(Ivory));
        return a;
    }

    public static HarvestAnatomyData Troll()
    {
        HarvestAnatomyData a = New("troll", "Troll", HarvestBodyPlan.Biped, 300f, 2.6f, 12, 16,
            "A hulking regenerator: wounds close in the fight unless burned. Its heart keeps beating after death.", "Troll", "Ogre");
        a.hideColor = new Color(0.4f, 0.45f, 0.36f);
        a.hairColor = new Color(0.3f, 0.32f, 0.26f);
        a.meatColor = new Color(0.5f, 0.3f, 0.3f);
        a.toughness = 1.4f;
        a.regeneration = 0.5f;
        a.regions = BipedRegions();
        a.materials.Add(Material("hide", "Troll hide", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("chest").Yield(1f, 1f, "hide").Hard(0.6f, 10).Spoils(200f)
            .Worth(60f, 12f, 20f, 3).Tannery("troll").Tint(new Color(0.4f, 0.45f, 0.36f)).Describe("Thick as a door: heavy leather armour that shrugs off blows."));
        a.materials.Add(Material("flesh", "Troll flesh", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("leg_l").From("leg_r").From("chest", 1, 0.6f)
            .Yield(6f, 10f, "chunk").Hard(0.45f).Needs(HarvestMethods.Hide).Spoils(90f).Worth(4f, 1.5f, 6f, 2).Tint(a.meatColor).Alchemy("vital_essence", 0.5f, 0.3f)
            .Describe("Not food. Alchemists want it: it still tries to heal itself."));
        a.materials.Add(Material("fat", "Troll fat", HarvestMaterialKind.Fat, HarvestMethod.Butchering, "fat").From("belly").Yield(3f, 5f, "slab").Hard(0.3f)
            .Needs(HarvestMethods.Hide).Spoils(90f).Worth(3f, 1f, 4f).Tint(Fat).Alchemy("oil", 3f, 0.6f));
        a.materials.Add(Material("sinew", "Troll sinew", HarvestMaterialKind.Tendon, HarvestMethod.Tendons, "tendon").From("arm_l").From("arm_r").From("leg_l").From("leg_r")
            .Count().Hard(0.55f).Needs(HarvestMethods.Hide).Spoils(90f).Worth(10f, 0.3f, 9f, 2).Tint(Sinew).Describe("Thick, elastic: siege bows, crossbow prods."));
        a.materials.Add(Material("skull", "Troll skull", HarvestMaterialKind.Bone, HarvestMethod.Bones, "skull").From("head").Count().Hard(0.55f)
            .Needs(HarvestMethods.Hide).Worth(40f, 4f, 14f, 2).Tint(Ivory));
        a.materials.Add(Material("femur", "Troll femur", HarvestMaterialKind.Bone, HarvestMethod.Bones, "longbone").From("leg_l").From("leg_r").Count().Hard(0.5f)
            .Needs(HarvestMethods.Hide).Worth(15f, 3f, 10f, 2).Tint(Ivory).Describe("A club as it is."));
        a.materials.Add(Material("heart", "Regenerating heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("chest").Count().Hard(0.6f, 10)
            .Spoils(60f).Worth(120f, 3f, 24f, 4).Tint(new Color(0.55f, 0.15f, 0.25f)).Alchemy("vital_essence", 3f, 0.5f).Describe("It beats on its own. The base of every regeneration draught."));
        a.materials.Add(Material("liver", "Troll liver", HarvestMaterialKind.Organ, HarvestMethod.Organs, "liver").From("belly").Count().Hard(0.5f)
            .Spoils(30f).Worth(20f, 3f, 10f, 2).Tint(Liver));
        a.materials.Add(Material("tusks", "Troll tusk", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "tusk").From("head", 2).Count().Hard(0.5f)
            .Worth(12f, 0.3f, 8f, 2).Tint(Ivory));
        a.materials.Add(Material("claws", "Troll claw", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "claw").From("arm_l", 5).From("arm_r", 5).Count().Hard(0.45f)
            .Worth(6f, 0.05f, 5f, 2).Tint(Horn));
        a.materials.Add(Material("blood", "Troll blood", HarvestMaterialKind.Blood, HarvestMethod.Organs, "gland").From("chest", 4).Count().Hard(0.35f)
            .Spoils(60f).TakeWithin(30f).Container(Containers.Vial).Worth(1f, 0.25f, 5f, 2).Uses(HarvestUse.Trade)
            .Discovery(Discoveries.TrollRegeneration, 45f, HarvestUse.Alchemy).Alchemy("restorative_essence", 1.2f, 0.6f).Tint(new Color(0.3f, 0.4f, 0.25f))
            .Describe("Thick and greenish, and it will not clot. A curiosity - unless someone learns what it can do."));
        a.materials.Add(Material("spleen", "Troll spleen", HarvestMaterialKind.Organ, HarvestMethod.Organs, "spleen").From("belly").Count().Hard(0.45f)
            .Spoils(30f).Worth(0.2f, 1f, 3f).Uses(HarvestUse.None).Tint(new Color(0.3f, 0.2f, 0.2f)).Describe("Huge, and worth nothing."));
        return a;
    }

    public static HarvestAnatomyData Eagle()
    {
        HarvestAnatomyData a = New("eagle", "Eagle", HarvestBodyPlan.Avian, 6f, 0.8f, 8, 8,
            "A great bird of prey: flight feathers, talons, a beak - and eyes alchemists covet.", "Eagle", "Hawk", "Falcon", "Bird", "Vulture", "Owl", "Raven", "Griffon");
        a.hideColor = new Color(0.85f, 0.75f, 0.65f);
        a.hairColor = new Color(0.4f, 0.3f, 0.2f);
        a.regions = AvianRegions();
        a.materials.Add(Material("feathers", "Flight feather", HarvestMaterialKind.Feathers, HarvestMethod.Skinning, "feathers").From("wing_l").From("wing_r").From("tail", 1, 0.6f)
            .Yield(8f, 14f, "feather").Hard(0.4f).Worth(2f, 0.01f, 5f).Tint(new Color(0.42f, 0.32f, 0.22f)).Describe("Fletching for the finest arrows; quills."));
        a.materials.Add(Material("breast", "Bird breast", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("breast").Yield(1f, 2f).Hard(0.35f)
            .Needs(HarvestMethods.Hide).Spoils(40f).Worth(2f, 0.3f, 4f).Food(16f).Tint(Meat));
        a.materials.Add(Material("talons", "Talon", HarvestMaterialKind.Claw, HarvestMethod.Trophies, "talon").From("leg_l", 4).From("leg_r", 4).Count().Hard(0.45f)
            .Worth(6f, 0.01f, 4f, 2).Tint(new Color(0.2f, 0.18f, 0.16f)));
        a.materials.Add(Material("beak", "Beak", HarvestMaterialKind.Horn, HarvestMethod.Trophies, "beak").From("head").Count().Hard(0.45f)
            .Worth(10f, 0.05f, 6f, 2).Tint(new Color(0.85f, 0.7f, 0.25f)));
        a.materials.Add(Material("wishbone", "Wishbone", HarvestMaterialKind.Bone, HarvestMethod.Bones, "jaw").From("breast").Count().Hard(0.6f)
            .Needs(HarvestMethods.Hide).Worth(5f, 0.01f, 5f).Tint(Ivory).Describe("Fragile. Make a wish."));
        a.materials.Add(Material("eyes", "Eagle eye", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("head", 2).Count().Hard(0.7f, 5)
            .Spoils(20f).Worth(15f, 0.01f, 9f, 2).Fragile().Tint(new Color(0.95f, 0.75f, 0.2f)).Alchemy("zephyr_essence", 1f, 0.7f).Describe("Alchemists brew far sight from them."));
        a.materials.Add(Material("heart", "Bird heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("breast").Count().Hard(0.5f)
            .Spoils(18f).Worth(6f, 0.05f, 5f).Tint(Red));
        return a;
    }

    public static HarvestAnatomyData Salmon()
    {
        HarvestAnatomyData a = New("salmon", "Salmon", HarvestBodyPlan.Fish, 5f, 0.25f, 4, 10,
            "A river fish: two fillets, roe in season, scales.", "Fish", "Salmon", "Trout", "Carp", "Pike", "Bass", "Cod");
        a.hideColor = new Color(0.7f, 0.72f, 0.75f);
        a.hairColor = new Color(0.55f, 0.6f, 0.65f);
        a.meatColor = new Color(0.95f, 0.55f, 0.42f);
        a.regions = FishRegions();
        a.materials.Add(Material("scales", "Fish scales", HarvestMaterialKind.Scales, HarvestMethod.Skinning, "scale").From("back").From("belly", 1, 0.8f)
            .Yield(10f, 20f, "scale").Hard(0.3f).Worth(0.2f, 0.005f, 3f).Tint(new Color(0.8f, 0.85f, 0.9f)).Describe("Glue, sequins, alchemists' glitter."));
        a.materials.Add(Material("fillet", "Fish fillet", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("back").From("belly", 1, 0.6f)
            .Yield(2f, 2f, "fillet").Hard(0.5f).Spoils(30f).Worth(3f, 0.6f, 5f).Food(20f).Tint(a.meatColor).Describe("Follow the backbone with the knife; leave nothing on it."));
        a.materials.Add(Material("roe", "Roe", HarvestMaterialKind.Organ, HarvestMethod.Organs, "gland").From("belly").Count().Rare(0.5f, 0).Hard(0.6f)
            .Spoils(20f).Worth(8f, 0.2f, 6f).Fragile().Food(12f).Tint(new Color(1f, 0.45f, 0.25f)).Alchemy("albumen", 1.5f, 0.9f).Describe("A delicacy, and bait."));
        a.materials.Add(Material("bones", "Fish bones", HarvestMaterialKind.Bone, HarvestMethod.Bones, "spine").From("back").Count().Hard(0.35f)
            .Worth(1f, 0.05f, 3f).Tint(Ivory).Describe("Needles and glue."));
        a.materials.Add(Material("swim_bladder", "Swim bladder", HarvestMaterialKind.Organ, HarvestMethod.Organs, "bladder").From("belly").Count().Hard(0.45f)
            .Spoils(40f).Worth(3f, 0.02f, 4f).Uses(HarvestUse.Crafting | HarvestUse.Trade).Tint(new Color(0.95f, 0.92f, 0.85f))
            .Describe("A thin silvery bag. Boiled down, it makes the clearest glue there is."));
        return a;
    }

    public static HarvestAnatomyData GiantSpider()
    {
        HarvestAnatomyData a = New("giant_spider", "Giant spider", HarvestBodyPlan.Arthropod, 120f, 1.2f, 2, 2,
            "A hunting spider the size of a pony: venom, silk, chitin plates. No hide: its shell comes off plate by plate.",
            "Spider", "Arachnid", "Broodmother", "Crawler");
        a.hideColor = new Color(0.2f, 0.18f, 0.16f);
        a.meatColor = new Color(0.75f, 0.78f, 0.6f);
        a.regions = ArthropodRegions();
        a.materials.Add(Material("plates", "Chitin plate", HarvestMaterialKind.Chitin, HarvestMethod.Trophies, "plate").From("thorax", 4).From("abdomen", 6).From("head", 2)
            .Count().Hard(0.45f).Worth(6f, 0.3f, 5f, 2).Tint(new Color(0.22f, 0.2f, 0.2f)).Describe("Light, hard plates: shields, armour, bowls."));
        a.materials.Add(Material("fangs", "Spider fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 2).Count().Hard(0.55f)
            .Worth(20f, 0.1f, 8f, 3).Tint(new Color(0.15f, 0.12f, 0.12f)).Describe("Hollow: they still drip."));
        a.materials.Add(Material("venom_gland", "Venom gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("head", 2).Count().Hard(0.7f, 10)
            .Spoils(30f).Worth(35f, 0.1f, 14f, 3).Fragile().Tint(Venom).Alchemy("venom", 3f, 0.8f).Describe("Poisons, and their antidotes."));
        a.materials.Add(Material("silk_gland", "Silk gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("abdomen").Count().Hard(0.6f)
            .Spoils(45f).Worth(40f, 0.4f, 12f, 3).Fragile().Tint(new Color(0.9f, 0.9f, 0.85f)).Describe("Draw spider silk from it: the strongest thread there is."));
        a.materials.Add(Material("heart", "Spider heart", HarvestMaterialKind.Organ, HarvestMethod.Organs, "heart").From("abdomen").Count().Hard(0.55f)
            .Spoils(20f).Worth(12f, 0.3f, 6f, 2).Tint(new Color(0.4f, 0.55f, 0.5f)));
        a.materials.Add(Material("legs", "Spider leg meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("legs_l").From("legs_r")
            .Yield(2f, 4f).Hard(0.4f).Spoils(30f).Worth(2f, 0.5f, 4f).Food(14f).Tint(a.meatColor).Describe("Tastes like crab. Mostly."));
        a.materials.Add(Material("egg_sac", "Egg sac", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("abdomen").Count().Rare(0.3f, 10).Hard(0.65f)
            .Spoils(60f).Worth(60f, 1f, 16f, 3).Fragile().Hazard().Tint(new Color(0.85f, 0.85f, 0.7f)).Describe("Hundreds of eggs in silk. Break it and they spill everywhere."));
        a.materials.Add(Material("book_lungs", "Book lungs", HarvestMaterialKind.Organ, HarvestMethod.Organs, "lungs").From("abdomen").Count().Hard(0.5f)
            .Spoils(20f).Worth(0.3f, 0.2f, 3f).Uses(HarvestUse.None).Tint(new Color(0.75f, 0.7f, 0.6f))
            .Describe("Leaf upon leaf of grey tissue, like the pages of a wet book. Worthless - as far as anyone knows."));
        return a;
    }

    public static HarvestAnatomyData GiantSerpent()
    {
        HarvestAnatomyData a = New("giant_serpent", "Giant serpent", HarvestBodyPlan.Serpent, 60f, 0.4f, 5, 18,
            "A great snake: one long skin, venom, fangs.", "Snake", "Serpent", "Viper", "Python", "Cobra", "Asp");
        a.hideColor = new Color(0.45f, 0.5f, 0.3f);
        a.hairColor = new Color(0.3f, 0.36f, 0.2f);
        a.meatColor = new Color(0.85f, 0.75f, 0.7f);
        a.regions = SerpentRegions();
        a.materials.Add(Material("skin", "Snakeskin", HarvestMaterialKind.Hide, HarvestMethod.Skinning).From("body").Yield(1f, 1f, "skin").Hard(0.5f).Spoils(150f)
            .Worth(18f, 1.5f, 12f, 2).Tannery("snake").Tint(new Color(0.45f, 0.5f, 0.3f)).Describe("Thin, scaled, beautiful: belts, wraps, sheaths."));
        a.materials.Add(Material("meat", "Snake meat", HarvestMaterialKind.Meat, HarvestMethod.Butchering, "cut").From("body").Yield(3f, 6f).Hard(0.35f)
            .Needs(HarvestMethods.Hide).Spoils(40f).Worth(1.5f, 0.5f, 4f).Food(14f).Tint(a.meatColor));
        a.materials.Add(Material("venom_gland", "Venom gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "venom").From("head", 2).Count().Hard(0.7f, 5)
            .Spoils(30f).Worth(25f, 0.05f, 12f, 2).Fragile().Tint(Venom).Alchemy("venom", 2.5f, 0.8f));
        a.materials.Add(Material("fangs", "Serpent fang", HarvestMaterialKind.Tooth, HarvestMethod.Trophies, "fang").From("head", 2).Count().Hard(0.55f)
            .Worth(10f, 0.02f, 6f, 2).Tint(Ivory));
        a.materials.Add(Material("vertebrae", "Serpent vertebrae", HarvestMaterialKind.Bone, HarvestMethod.Bones, "spine").From("body").Count().Hard(0.45f)
            .Needs(HarvestMethods.Hide).Worth(6f, 0.5f, 6f).Tint(Ivory).Describe("Hundreds of small bones: beads, chimes, charms."));
        a.materials.Add(Material("musk_gland", "Serpent musk gland", HarvestMaterialKind.Gland, HarvestMethod.Organs, "gland").From("tail", 2).Count().Rare(0.4f, 8)
            .Hard(0.6f).Spoils(40f).Worth(18f, 0.03f, 10f, 2).Fragile().Uses(HarvestUse.Alchemy | HarvestUse.Trade).Alchemy("esters", 1f, 0.7f)
            .Tint(new Color(0.6f, 0.55f, 0.3f)).Describe("Two small sacs by the vent, sharp-smelling. Hunters use it to cover their scent."));
        return a;
    }

    /// <summary>The discoveries built-in materials name (HarvestDiscoveries.Unlock(key) from a recipe, a quest, a scholar).</summary>
    public static class Discoveries
    {
        /// <summary>Troll blood, a curiosity, becomes an alchemy ingredient worth 45 a vial (a regeneration tonic).</summary>
        public const string TrollRegeneration = "troll_regeneration";
    }
}
