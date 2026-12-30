using System;
using System.Collections.Generic;
using ProceduralDungeon;
using UnityEngine;

namespace ProceduralCaves
{
    /// <summary>
    /// One kind of plant that grows in a cave: what is gathered from it, how deep and how often it grows, where, and how soon it
    /// comes back. The built-in ones (<see cref="CaveDefaults.Plants"/>) grow in caves and nowhere else.
    /// </summary>
    [Serializable]
    public class CavePlantEntry
    {
        [Tooltip("Label: lists, reports.")]
        public string name = "Glowcaps";
        [Tooltip("Off = it never grows (keeps the entry for later).")]
        public bool enabled = true;

        [Header("What It Is")]
        [Tooltip("The built-in plant. What is gathered from it is what grows on the model.")]
        public DungeonPrimitive model = DungeonPrimitive.Glowcaps;
        [Tooltip("OPTIONAL. Your own model instead. With a Loose Things component that says what grows on it, each plant is gathered by itself; without one the whole model is gathered, as Gives says.")]
        public GameObject prefab;
        [Tooltip("What your own model gives when it is gathered (it needs no Loose Things then).")]
        public Find gives = new Find("ingredient:glowcap_mushroom");
        [Tooltip("How many of it.")]
        public IntRange count = new IntRange(1, 2);

        [Header("How Deep and How Often")]
        [Tooltip("Cave depth range it grows in (see Cave Mining Stage > Depth: about 1 per floor down). 0-1 Shallow, 1-2.5 Medium, 2.5-4 Deep, 4+ Abyssal.")]
        public FloatRange depth = new FloatRange(0f, 3f);
        [Tooltip("Depth where it is most common (inside Depth). Near the edges of the range it is a quarter as common.")]
        public float peakDepth = 1f;
        [Tooltip("How common it is at its peak, against the other plants (2 = twice as often as one with 1).")]
        [Min(0f)] public float weight = 1f;
        [Tooltip("Only on levels of these kinds (Any = everywhere): glacier lichen grows on frozen ones.")]
        public FloorModifierMask levels = FloorModifierMask.Any;
        [Tooltip("How much more often it grows in a Crystal Grotto (1 = as anywhere).")]
        [Min(0f)] public float grottoAffinity = 1f;

        [Header("Where It Grows")]
        [Tooltip("On the floor (players walk through it) or out of a wall. A model stands on one or hangs on the other: choose what suits it.")]
        public CaveMount mount = CaveMount.Floor;
        [Tooltip("How many of them grow near each other.")]
        public IntRange patches = new IntRange(1, 2);
        [Tooltip("How far apart they spread (cells).")]
        [Min(1f)] public float spread = 4f;
        [Tooltip("Size (1 = as it is modelled).")]
        public FloatRange size = new FloatRange(0.9f, 1.15f);

        [Header("Growing Back")]
        [Tooltip("Minutes of play until what was gathered has grown again (0 = never).")]
        [Min(0f)] public float regrowMinutes = 30f;

        /// <summary>A copy (the defaults are copied into stages, never shared).</summary>
        public CavePlantEntry Clone()
        {
            var c = (CavePlantEntry)MemberwiseClone();
            c.gives = gives != null ? gives.Clone() : new Find();
            return c;
        }

        /// <summary>How often it grows at a depth, against the others: 0 outside its range, a quarter of its weight at the edges, all of it at its peak.</summary>
        public float WeightAt(float at, CaveChamber chamber, FloorModifier level)
        {
            if (!enabled || weight <= 0f || at < depth.min || at > depth.max || !levels.Allows(level))
                return 0f;
            return weight * CaveDepth.Suitability(depth, peakDepth, at) * (chamber == CaveChamber.Grotto ? grottoAffinity : 1f);
        }
    }

    /// <summary>What grows in a cave (a <see cref="CaveMiningStage"/>'s Plants).</summary>
    [Serializable]
    public class CavePlantSettings
    {
        [Tooltip("Plants grow in the cave, for players to gather.")]
        public bool enabled = true;
        [Tooltip("How many per 100 walkable cells of an ordinary chamber (a 64 x 64 level has some 1 200-1 800 walkable cells); each is a patch of a few plants.")]
        [Min(0f)] public float perHundredCells = 1.1f;
        [Tooltip("Plants in a crystal grotto, against an ordinary chamber of its size.")]
        [Min(0f)] public float grottoDensity = 1.8f;
        [Tooltip("Smallest distance between two of them (cells).")]
        [Min(1f)] public float spacing = 2.2f;
        [Tooltip("Most of them on one level.")]
        [Min(0)] public int maxPerLevel = 60;
        [Tooltip("Scales how long everything takes to grow back (1 = as each plant says; 0.5 = twice as fast; 0 = what is gathered never comes back).")]
        [Min(0f)] public float regrowScale = 1f;
        [Tooltip("The plants. None in the list = the built-in ones, which grow in caves and nowhere else.")]
        public List<CavePlantEntry> kinds = new List<CavePlantEntry>();
    }
}
