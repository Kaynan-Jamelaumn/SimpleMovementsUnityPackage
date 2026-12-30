using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What is painted on a <see cref="GrassField"/>: the grass types it uses, and its tufts in tiles of 64 x 64 m. An asset of
/// its own, so the scene file stays small. The Grass Painter window fills it in.
/// </summary>
[PreferBinarySerialization]
public sealed class GrassFieldData : ScriptableObject
{
    [SerializeField] private List<GrassType> types = new List<GrassType>();
    [SerializeField] private List<GrassTileData> tiles = new List<GrassTileData>();

    public IReadOnlyList<GrassType> Types => types;
    public IReadOnlyList<GrassTileData> Tiles => tiles;

    /// <summary>All tufts.</summary>
    public int Count
    {
        get
        {
            int count = 0;
            foreach (GrassTileData tile in tiles)
                if (tile != null) count += tile.Count;
            return count;
        }
    }

    /// <summary>The number of a type in this field's cells, or -1.</summary>
    public int IndexOf(GrassType type) => type != null ? types.IndexOf(type) : -1;

    /// <summary>The number of a type, adding it when it is new. Numbers of other types never change.</summary>
    public int Add(GrassType type)
    {
        int at = IndexOf(type);
        if (at >= 0 || type == null) return at;
        types.Add(type);
        return types.Count - 1;
    }

    /// <summary>Puts another type in a type's place: its tufts change their shape and stay where they are.</summary>
    public void Replace(int index, GrassType with) => types[index] = with;

    public GrassTileData Find(int x, int z)
    {
        foreach (GrassTileData tile in tiles)
            if (tile != null && tile.X == x && tile.Z == z) return tile;
        return null;
    }

    /// <summary>The tile at this place, made when there is none. In the editor the caller adds a new one to the asset.</summary>
    public GrassTileData FindOrCreate(int x, int z, out bool created)
    {
        GrassTileData tile = Find(x, z);
        created = tile == null;
        if (!created) return tile;
        tile = CreateInstance<GrassTileData>();
        tile.Place(x, z);
        tiles.Add(tile);
        return tile;
    }

    /// <summary>Takes a tile out of the list (the asset it is in stays as it is).</summary>
    public void Remove(GrassTileData tile) => tiles.Remove(tile);
}
