// What the grass's compute shader and its drawing shader share: the packed tufts and the numbers behind the levels of
// detail. The same formulas and layouts as GrassMath, GrassLodProfile and GrassPacking in C# (Scenery/Grass/Core), where they are
// explained and unit-tested: change both together. No include of a render pipeline here.
//
// Distances are "effective metres": metres on a 1080-line screen with a 60 degree field of view (see GrassMath).
#ifndef SIMPLEMOVEMENTS_GRASS_COMMON_INCLUDED
#define SIMPLEMOVEMENTS_GRASS_COMMON_INCLUDED

#define GRASS_CELL_SIZE 8.0
#define GRASS_RAMP 0.25
#define GRASS_TWO_PI 6.2831855
#define GRASS_TREAD_SPAN 64.0   // metres after which the map of trodden grass repeats (GrassTread.Span)
#define GRASS_TREAD_REACH 0.73  // a blade pushed over never gets farther aside than this share of its height

float4 _GrassTread;             // the map of trodden grass: xy the camera's x and z, z metres around it, w 1 = somebody is on the grass

// A cell of the field (GrassFieldBuffers fills it).
struct GrassCellData
{
    float3 origin;      // lowest corner in the field's space
    float rangeY;       // height range of its roots
    uint start;         // first tuft in the field's list
    uint count;
    uint2 unused;
};

// A type's levels of detail and lists (GrassView fills it).
struct GrassTypeData
{
    float4 switches;    // where level i hands over to the next (1e9: never)
    float4 morphs;      // where level i starts turning into the next one's shape
    float4 ends;        // thinning starts, smallest density, fade starts, fade ends
    float4 shadow;      // shadows start to shrink, shadows end, number of levels, 1 = a solid mesh (no blades to widen)
    float4 shape;       // height, radius (metres as modelled), factor on the width of the blades, how much it bends when trodden on (0..1)
    float4 windLow;     // xyz: the box the wind can move a point of a blade in, metres (see GrassWind.Reach)
    float4 windHigh;
    uint4 viewStart;    // where each level's list starts, and its room
    uint4 viewRoom;
    uint4 shadowStart;
    uint4 shadowRoom;
};

// A tuft to draw, as the culling writes it and the vertex shader reads it.
struct GrassDrawn
{
    float3 root;        // world space
    uint turn;          // yaw 16 | random 16
    uint size;          // height (half) | footprint (half): factors on the modelled size
    uint form;          // width of the blades (half) | morph 16
    uint normal;        // the ground's normal: x 16 | z 16, signed
    uint tint;          // red 8 | green 8 | blue 8, 128 = 1
};

// ------------------------------------------------------------------ levels of detail

float GrassCut(float mean)
{
    const float full = 1.0 - GRASS_RAMP;
    float q = 1.0 - GRASS_RAMP * min(mean, 1.0);
    float many = (q - sqrt(max(0.0, q * q - full * full))) / (full * full);
    float few = max(0.0, mean) / (1.0 - 0.5 * GRASS_RAMP);
    return mean <= 1.0 - 0.5 * GRASS_RAMP ? few : many;
}

float GrassPresence(float rank, float cut)
{
    return cut <= 0.0 ? 0.0 : saturate((cut - rank) / (GRASS_RAMP * cut));
}

// ends: thinning starts, smallest density, fade starts, fade ends.
float GrassDensity(float4 ends, float e)
{
    return max(ends.y, min(1.0, ends.x / max(e, 1e-3)));
}

// Fewer tufts stand farther apart: each one spreads over the ground of the ones that are gone.
float GrassSpread(float density)
{
    return min(2.0, sqrt(1.0 / density));
}

float GrassShare(float4 ends, float e)
{
    return GrassDensity(ends, e) * (1.0 - smoothstep(ends.z, ends.w, e));
}

float GrassShadow(float4 shadow, float e)
{
    return shadow.y > 0.0 ? 1.0 - smoothstep(shadow.x, shadow.y, e) : 0.0;
}

uint GrassLod(float4 switches, float e)
{
    float3 past = step(switches.xyz, e);
    return (uint)(past.x + past.y + past.z + 0.5);
}

float GrassMorph(float4 switches, float4 morphs, uint lod, float e)
{
    float from = morphs[lod], to = switches[lod];
    return saturate((e - from) / max(1e-4, to - from));
}

// ------------------------------------------------------------------ packed tufts

float3 GrassRoot(uint4 tuft, GrassCellData cell)
{
    return cell.origin + float3(tuft.x & 0xffff, tuft.y & 0xffff, tuft.x >> 16) * (1.0 / 65535.0)
        * float3(GRASS_CELL_SIZE, cell.rangeY, GRASS_CELL_SIZE);
}

float GrassYaw(uint4 tuft)
{
    return ((tuft.y >> 16) & 255) * (GRASS_TWO_PI / 256.0);
}

float GrassHeight(uint4 tuft)
{
    return (tuft.y >> 24) * (1.0 / 64.0);
}

float GrassWidth(uint4 tuft)
{
    return ((tuft.z >> 16) & 255) * (1.0 / 64.0);
}

float GrassRandom(uint4 tuft)
{
    return (tuft.z >> 24) * (1.0 / 255.0);
}

float GrassSigned(uint bits, uint sign)
{
    // The top bit of the value is its sign: -127..127 or -32767..32767.
    return bits >= sign ? (float)bits - 2.0 * sign : (float)bits;
}

float3 GrassUpright(float2 xz)
{
    return float3(xz.x, sqrt(saturate(1.0 - dot(xz, xz))), xz.y);
}

float3 GrassNormal(uint4 tuft)
{
    float2 xz = float2(GrassSigned(tuft.z & 255, 128), GrassSigned((tuft.z >> 8) & 255, 128)) * (1.0 / 127.0);
    return GrassUpright(clamp(xz, -1.0, 1.0));
}

// ------------------------------------------------------------------ tufts to draw

uint GrassPack16(float share)
{
    return (uint)(saturate(share) * 65535.0 + 0.5);
}

uint GrassPackSigned16(float share)
{
    return (uint)(int)round(clamp(share, -1.0, 1.0) * 32767.0) & 0xffff;
}

GrassDrawn GrassPack(float3 root, float yaw, float random, float height, float footprint, float width, float morph,
    float3 normal, uint tint)
{
    GrassDrawn d;
    d.root = root;
    d.turn = ((uint)round(frac(yaw / GRASS_TWO_PI) * 65536.0) & 0xffff) | (GrassPack16(random) << 16);
    d.size = f32tof16(height) | (f32tof16(footprint) << 16);
    d.form = f32tof16(width) | (GrassPack16(morph) << 16);
    d.normal = GrassPackSigned16(normal.x) | (GrassPackSigned16(normal.z) << 16);
    d.tint = tint & 0xffffff;
    return d;
}

#endif
