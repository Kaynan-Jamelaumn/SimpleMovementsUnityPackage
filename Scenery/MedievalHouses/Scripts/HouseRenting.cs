using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Remembers what House Model's "Renting" made on a house (Medieval Houses pack): the places that are let - a
/// <see cref="Property"/> for the house or for each home of a row, or an <see cref="Inn"/> with its rooms -, the locks it put on the
/// doors, and which door each window keeps to. It stands on the house's child "Renting", which holds all of it.
/// <para>It is made, fitted again and taken away with the buttons of House Model: nothing here is set by hand. The places themselves
/// are the project's own and can be changed in their inspectors.</para>
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")] // only House Model makes one
public class HouseRenting : MonoBehaviour
{
    /// <summary>What of a house is let.</summary>
    public enum Letting
    {
        WholeHouse,
        EachHome,
        RoomsByTheNight,
    }

    /// <summary>Where the garden lies, seen from the street.</summary>
    public enum GardenSide
    {
        None,
        Behind,
        Left,
        Right,
    }

    /// <summary>A house, or one home of a row, that is let as a property - and how it was last fitted to its surroundings.</summary>
    [Serializable]
    public class Home
    {
        public Property property;
        [Tooltip("Which home of the row (from 0); -1 = the whole house.")]
        public int number = -1;
        [Tooltip("The outlines as they were last fitted: a property whose own differ was changed by hand and is left alone.")]
        public List<Vector2> land = new List<Vector2>();
        public List<Vector2> house = new List<Vector2>();
        public SoilField garden;
        public Vector3 gardenAt;
        public Vector2 gardenSize;
    }

    /// <summary>A window and the lock it keeps to (none: anyone may open it).</summary>
    [Serializable]
    public struct Guarded
    {
        public HouseWindow window;
        public LockableDoor door;
    }

    public Letting letting;
    public GardenSide gardenSide;
    [Tooltip("Metres along the house and away from it.")]
    public Vector2Int gardenSize = new Vector2Int(8, 6);
    public List<Home> homes = new List<Home>();
    public Inn inn;
    public List<Guarded> windows = new List<Guarded>();
    [Tooltip("The locks it put on the house's doors (taken off again with the rest).")]
    public List<LockableDoor> locks = new List<LockableDoor>();
    [Tooltip("The objects it made. What else lies among them was put there by hand.")]
    public List<GameObject> made = new List<GameObject>();

    /// <summary>The house it stands on.</summary>
    public HouseModel House => GetComponentInParent<HouseModel>(true);

    /// <summary>
    /// Is the window one of this house's? Then <paramref name="door"/> is the lock that decides who may open it - its room's or its
    /// home's - or null when anyone may.
    /// </summary>
    public bool Guards(HouseWindow window, out LockableDoor door)
    {
        foreach (Guarded g in windows)
        {
            if (g.window != window) continue;
            door = g.door;
            return true;
        }
        door = null;
        return false;
    }
}
