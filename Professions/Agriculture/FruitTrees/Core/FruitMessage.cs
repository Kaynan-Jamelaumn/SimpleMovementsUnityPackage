using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// What was picked and shaken, packed for a network session: the server's farm clock, then a few bytes for every spot somebody
/// touched. All the rest a client works out by itself, so a wood full of fruit costs no traffic.
/// </summary>
public static class FruitMessage
{
    /// <summary>No message is longer; what does not fit goes into the next one.</summary>
    public const int MostBytes = 6000;
    private const byte Version = 1;
    private const int Head = 1 + 1 + 8 + 12 + 2, TreeBytes = 10, MarkBytes = 7;

    /// <summary>A tree and what was done to it.</summary>
    public struct Tree
    {
        public FruitPlace Place;
        public List<FruitMark> Marks;
    }

    /// <summary>A part of the scene a message tells everything about: a tree there that it does not name was not touched.</summary>
    public struct Area
    {
        public float X, Z, Radius;

        public bool Holds(in FruitPlace place)
        {
            float x = place.X * 0.1f - X, z = place.Z * 0.1f - Z;
            return x * x + z * z <= Radius * Radius;
        }
    }

    /// <summary>Packs the trees into as few messages as they fit in (at least one). <paramref name="area"/>: they are all there is in it.</summary>
    public static List<byte[]> Pack(double now, IReadOnlyList<Tree> trees, Area? area = null)
    {
        var messages = new List<byte[]>();
        int next = 0, count = trees?.Count ?? 0;
        do
        {
            // How many fit.
            int bytes = Head, end = next;
            while (end < count)
            {
                int more = TreeBytes + MarkBytes * Mathf.Min(255, trees[end].Marks?.Count ?? 0);
                if (end > next && bytes + more > MostBytes)
                    break;
                bytes += more;
                end++;
            }
            using (var stream = new MemoryStream(bytes))
            using (var to = new BinaryWriter(stream))
            {
                // (Only the first one clears the area: the others add to it.)
                bool whole = area.HasValue && next == 0;
                to.Write(Version);
                to.Write(whole);
                to.Write(now);
                if (whole)
                {
                    to.Write(area.Value.X);
                    to.Write(area.Value.Z);
                    to.Write(area.Value.Radius);
                }
                to.Write((ushort)(end - next));
                for (; next < end; next++)
                    WriteTree(to, trees[next], now);
                to.Flush();
                messages.Add(stream.ToArray());
            }
        }
        while (next < count);
        return messages;
    }

    private static void WriteTree(BinaryWriter to, in Tree tree, double now)
    {
        int marks = Mathf.Min(255, tree.Marks?.Count ?? 0);
        to.Write(tree.Place.X);
        to.Write(tree.Place.Z);
        to.Write((byte)tree.Place.Fruit);
        to.Write((byte)marks);
        for (int i = 0; i < marks; i++)
        {
            FruitMark m = tree.Marks[i];
            to.Write((ushort)((m.Spot & 0x7FFF) | (m.Deed == FruitDeed.Shaken ? 0x8000 : 0)));
            to.Write((float)(now - m.At));
            to.Write((byte)Mathf.RoundToInt(Mathf.Clamp01(m.Ripeness) * 200f));
        }
    }

    /// <summary>Reads a message about the trees of a scene. False when it is not one, or damaged.</summary>
    public static bool Read(byte[] message, string scene, out double now, out Area? area, List<Tree> into)
    {
        now = 0.0;
        area = null;
        if (message == null || message.Length < 12 || message.Length > MostBytes + TreeBytes + 255 * MarkBytes)
            return false;
        try
        {
            using (var from = new BinaryReader(new MemoryStream(message, false)))
            {
                if (from.ReadByte() != Version)
                    return false;
                bool whole = from.ReadBoolean();
                now = from.ReadDouble();
                if (double.IsNaN(now) || double.IsInfinity(now) || now < 0.0)
                    return false;
                if (whole)
                    area = new Area { X = from.ReadSingle(), Z = from.ReadSingle(), Radius = from.ReadSingle() };
                int trees = from.ReadUInt16();
                for (int t = 0; t < trees; t++)
                {
                    int x = from.ReadInt32(), z = from.ReadInt32();
                    var place = new FruitPlace(scene, x, z, (TreeFruit)from.ReadByte());
                    int count = from.ReadByte();
                    var marks = new List<FruitMark>(count);
                    for (int i = 0; i < count; i++)
                    {
                        ushort spot = from.ReadUInt16();
                        float ago = from.ReadSingle();
                        float ripeness = from.ReadByte() / 200f;
                        if (!float.IsNaN(ago) && !float.IsInfinity(ago))
                            marks.Add(new FruitMark(spot & 0x7FFF, (spot & 0x8000) != 0 ? FruitDeed.Shaken : FruitDeed.Picked, now - ago, ripeness));
                    }
                    into.Add(new Tree { Place = place, Marks = marks });
                }
            }
            return true;
        }
        catch (Exception)
        {
            into.Clear();
            return false;
        }
    }

    /// <summary>A client takes over what the server says: its clock, and what was done to the trees.</summary>
    public static bool Apply(byte[] message, string scene)
    {
        var trees = new List<Tree>();
        if (!Read(message, scene, out double now, out Area? area, trees))
            return false;
        FarmClock.FromServer(now);
        if (area.HasValue)
            FruitBook.ForgetArea(scene, area.Value, trees);
        foreach (Tree t in trees)
            FruitBook.Replace(t.Place, t.Marks);
        return true;
    }
}
