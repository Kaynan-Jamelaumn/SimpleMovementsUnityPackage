// What the trees' compute shader and their drawing shader share. TreeStand and TreeFieldView (C#) fill these in: change both
// together. No include of a render pipeline here.
#ifndef SIMPLEMOVEMENTS_TREE_COMMON_INCLUDED
#define SIMPLEMOVEMENTS_TREE_COMMON_INCLUDED

// A tree of the field, 64 bytes.
struct TreePlaced
{
    float4 x, y, z;     // the rows of its matrix to the world
    uint tint;          // the colour its leaves are painted (sRGB; red in the lowest byte), highest byte: how much
    float random;       // a number of its own, 0..1
    float size;         // factor on the size of its kind
    float unused;
};

// A tree in a list of trees to draw, 16 bytes.
struct TreePicked
{
    uint tree;
    float fade;         // see TreeCuller.Seen
    uint list;
    float shake;        // 1: somebody has just hit it
};

// A list: one kind in one level of detail, 48 bytes.
struct TreeList
{
    uint start;         // where it starts, in the trees picked and in the trees drawn
    uint args;          // its first draw call, and how many it has (one per material)
    uint parts;
    uint unused;
    float4 centre;      // the box of the kind as modelled; w: how far the wind can move anything of it, metres
    float4 extents;
};

#endif
