using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// What House Model has to know of a house to rent it out (Editor/HousePlans.json, measured on the finished models): its homes, the
/// rooms with doors of their own, the doors that keep strangers out, where beds and chests stand or have room, and the ground
/// beside it that is free for a garden.
/// <para>All measures are metres in the house's own space, seen from the street: X to the right, Y up, Z to the back. Outlines are
/// rows of numbers: X, Z, X, Z...</para>
/// </summary>
public static class HousePlans
{
    [Serializable]
    public class Plan
    {
        public string id = "", title = "", about = "";
        /// <summary>The homes of a row: their name (a number follows) and description.</summary>
        public string homeTitle = "", homeAbout = "";
        /// <summary>How it is let unless one chooses otherwise: "whole", "homes" or "rooms".</summary>
        public string letAs = "whole";
        /// <summary>A house to live in (not a barn, a chapel, a market hall).</summary>
        public bool lives = true;
        /// <summary>How high above the ground its home begins (a tree house, a hall on posts).</summary>
        public float lift;
        /// <summary>How fine it is (1 = ordinary).</summary>
        public float quality = 1f;
        /// <summary>The box around what stands on the ground, and the one around everything seen from above (X, Z, X, Z).</summary>
        public float[] ground = new float[0], roof = new float[0];
        /// <summary>How far its walls reach at street level, with every wing, arcade and passage: an outline without hollows.</summary>
        public float[] walls = new float[0];
        public Home whole = new Home();
        /// <summary>The homes of a row, or none.</summary>
        public Home[] homes = new Home[0];
        /// <summary>Its outline with the rooms upstairs that stick out over the walls below (empty = the same as the house's).</summary>
        public float[] inn = new float[0];
        public Room[] rooms = new Room[0];
        /// <summary>Where an innkeeper stands: X, Y, Z and the direction they look in.</summary>
        public float[] keeper = new float[0];

        public Rect Ground => Rect.MinMaxRect(ground[0], ground[1], ground[2], ground[3]);
        public Rect Roof => Rect.MinMaxRect(roof[0], roof[1], roof[2], roof[3]);
    }

    /// <summary>A house, or one of a row, that one tenant has to themselves.</summary>
    [Serializable]
    public class Home
    {
        public float[] outline = new float[0];
        public int floors = 1;
        /// <summary>Metres from one floor to the next.</summary>
        public float storey = 3f;
        /// <summary>Its doors (paths below the house) and those that stay open to everyone (a town gate, a terrace).</summary>
        public string[] doors = new string[0], open = new string[0];
        public string[] windows = new string[0];
        public Spot[] beds = new Spot[0], chests = new Spot[0];
        /// <summary>Free ground for a garden: from and to along the house, and how far out it begins.</summary>
        public float[] back = new float[0], left = new float[0], right = new float[0];
    }

    /// <summary>A room with a door of its own.</summary>
    [Serializable]
    public class Room
    {
        public string name = "";
        /// <summary>The height of its floor.</summary>
        public float y;
        public float[] outline = new float[0];
        /// <summary>Square metres.</summary>
        public float size;
        public string[] doors = new string[0], windows = new string[0];
        public Spot[] beds = new Spot[0], chests = new Spot[0];
        /// <summary>A room to sleep in (not a library, not the only way to the attic).</summary>
        public bool sleep;
    }

    /// <summary>The place of a bed or a chest: the middle of its back on the floor, its back to the wall in the direction of <see cref="yaw"/>.</summary>
    [Serializable]
    public class Spot
    {
        public float x, y, z, yaw, w, d;
        /// <summary>One stands there already: it is part of the house's model.</summary>
        public bool made;
    }

    [Serializable]
    private class File
    {
        public Plan[] houses = new Plan[0];
    }

    private static Dictionary<string, Plan> plans;

    /// <summary>The house's plan, or null when it is none of the pack's.</summary>
    public static Plan Of(HouseModel house)
    {
        if (house == null) return null;
        if (plans == null)
        {
            TextAsset file = AssetDatabase.LoadAssetAtPath<TextAsset>(MedievalHousesSetup.Folder() + "/Editor/HousePlans.json");
            if (file == null) return null;
            plans = new Dictionary<string, Plan>();
            foreach (Plan plan in JsonUtility.FromJson<File>(file.text).houses) plans[plan.id] = plan;
        }
        return plans.TryGetValue(Id(house), out Plan found) ? found : null;
    }

    /// <summary>"MH05" - by the name of its walls' mesh: the house itself may have been given another name.</summary>
    private static string Id(HouseModel house)
    {
        Transform walls = house.transform.Find("Structure");
        Mesh mesh = walls != null && walls.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
        string name = mesh != null ? mesh.name : house.name;
        int end = name.IndexOf('_');
        return end > 0 ? name.Substring(0, end) : name;
    }

    /// <summary>The version whose doors and windows are part of the walls: nobody gets in.</summary>
    public static bool IsClosed(HouseModel house) => house.transform.Find("Doors") == null;

    /// <summary>The points of an outline.</summary>
    public static List<Vector2> Points(float[] outline)
    {
        var points = new List<Vector2>(outline.Length / 2);
        for (int i = 0; i + 1 < outline.Length; i += 2) points.Add(new Vector2(outline[i], outline[i + 1]));
        return points;
    }
}
