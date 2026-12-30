// "Is everything the camera would see here nearer than this box?": the test the culling of the grass and of the trees share.
// GrassOcclusion (C#) builds the pyramid with SimpleMovementsGrassDepth.compute and binds it.
#ifndef SIMPLEMOVEMENTS_GRASS_HIDDEN_INCLUDED
#define SIMPLEMOVEMENTS_GRASS_HIDDEN_INCLUDED

Texture2D<float> _GrassPyramid;     // the farthest thing in every texel: 1 at the near plane, 0 at the far plane; first row at the bottom
float4x4 _GrassPyramidMatrix;       // world to the picture: x, y from -1 to 1 (up), z as in the pyramid
float4 _GrassPyramidSize;           // texels of the first level; number of levels; how much larger to make a box (metres)

// Everything the camera would see where this box is, is nearer than the box.
bool GrassHidden(float3 centre, float3 extent)
{
    extent += _GrassPyramidSize.w;
    float4 middle = mul(_GrassPyramidMatrix, float4(centre, 1.0));
    float4 x = mul(_GrassPyramidMatrix, float4(extent.x, 0.0, 0.0, 0.0));
    float4 y = mul(_GrassPyramidMatrix, float4(0.0, extent.y, 0.0, 0.0));
    float4 z = mul(_GrassPyramidMatrix, float4(0.0, 0.0, extent.z, 0.0));
    float3 low = 1e9, high = -1e9;
    float behind = 1e9;
    [unroll] for (uint i = 0; i < 8; i++)
    {
        float4 p = middle + ((i & 1) ? x : -x) + ((i & 2) ? y : -y) + ((i & 4) ? z : -z);
        behind = min(behind, p.w);
        float3 at = p.xyz / max(p.w, 1e-4);
        low = min(low, at);
        high = max(high, at);
    }
    if (behind < 0.01 || high.z >= 1.0) return false; // around the eye

    // One texel more on every side: edges in the pyramid are half a texel uncertain. What lies outside the picture is not seen.
    float2 from = saturate(low.xy * 0.5 + 0.5 - 1.0 / _GrassPyramidSize.xy), to = saturate(high.xy * 0.5 + 0.5 + 1.0 / _GrassPyramidSize.xy);
    // The level where the box is at most one texel wide: it touches two by two of them.
    float2 texels = (to - from) * _GrassPyramidSize.xy;
    int level = (int)min(ceil(log2(max(1.0, max(texels.x, texels.y)))), _GrassPyramidSize.z - 1.0);
    int2 size = max(1, (int2)_GrassPyramidSize.xy >> level);
    int2 a = min((int2)(from * size), size - 1), b = min((int2)(to * size), size - 1);
    float farthest = min(
        min(_GrassPyramid.Load(int3(a, level)), _GrassPyramid.Load(int3(b.x, a.y, level))),
        min(_GrassPyramid.Load(int3(a.x, b.y, level)), _GrassPyramid.Load(int3(b, level))));
    return high.z < farthest;
}

#endif
