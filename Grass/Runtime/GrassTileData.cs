using System;
using UnityEngine;

/// <summary>
/// The tufts of one 64 x 64 m square of a grass field, packed (see <see cref="GrassPacking"/>): 16 bytes each. A part of a
/// <see cref="GrassFieldData"/> asset, so undoing a brush stroke only brings back the squares it touched.
/// </summary>
[PreferBinarySerialization]
public sealed class GrassTileData : ScriptableObject
{
    [SerializeField] private int x, z;
    [SerializeField] private GrassCell[] cells = Array.Empty<GrassCell>();
    [SerializeField] private uint[] tufts = Array.Empty<uint>();
    [SerializeField, HideInInspector] private int stamp;

    /// <summary>Its place in the field, in tiles.</summary>
    public int X => x;
    public int Z => z;
    public GrassCell[] Cells => cells ?? Array.Empty<GrassCell>();
    /// <summary>Four numbers per tuft.</summary>
    public uint[] Packed => tufts ?? Array.Empty<uint>();
    public int Count => Packed.Length / GrassPacking.Stride;
    /// <summary>
    /// Stands for what is in it (0 or more): another number after a change, and the old one again after its undo. It is
    /// saved with the tufts, so nobody has to tell the field about an undo, or about a file that version control brought.
    /// </summary>
    public int Version => stamp;

    internal void Place(int tileX, int tileZ)
    {
        x = tileX;
        z = tileZ;
        name = "Tile " + tileX + ", " + tileZ;
    }

    /// <summary>Opens the tile for editing (see <see cref="GrassTile"/>); <see cref="Write"/> puts it back.</summary>
    public GrassTile Read() => GrassTile.Read(Cells, Packed);

    public void Write(GrassTile tile)
    {
        tile.Write(out GrassCell[] packedCells, out uint[] packedTufts);
        Put(packedCells, packedTufts, GrassTile.Stamp(packedCells, packedTufts));
    }

    /// <summary>Takes in a tile that was packed elsewhere, on a worker thread for instance, with its <see cref="GrassTile.Stamp"/>.</summary>
    internal void Put(GrassCell[] packedCells, uint[] packedTufts, int packedStamp)
    {
        cells = packedCells;
        tufts = packedTufts;
        stamp = packedStamp;
    }
}
