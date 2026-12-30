// The steps between vertex and pixel of "SimpleMovements/Anime Water Tessellated": the graphics card cuts the triangles of the still
// water into smaller ones, the closer to the camera the smaller, and puts those onto the waves.
#ifndef SIMPLEMOVEMENTS_ANIME_WATER_TESSELLATION_INCLUDED
#define SIMPLEMOVEMENTS_ANIME_WATER_TESSELLATION_INCLUDED

struct TessPoint
{
    float4 positionOS : INTERNALTESSPOS;
    float4 color : COLOR;
    float2 current : TEXCOORD1;
    float4 basin : TEXCOORD2;
    #if UNITY_ANY_INSTANCING_ENABLED
    uint instanceID : CUSTOM_INSTANCE_ID; // SV_InstanceID is not allowed between these steps
    #endif
};

struct TessFactors
{
    float edge[3] : SV_TessFactor;
    float inside : SV_InsideTessFactor;
};

// Metres between the points that are wanted here. It goes by the distance alone, so neighbours agree along their common edge.
float WantedSpacing(float3 positionWS)
{
    return max(_TessSpacing, 0.02 * distance(positionWS, _WorldSpaceCameraPos));
}

float EdgeFactor(float3 a, float3 b)
{
    return clamp(distance(a, b) / WantedSpacing((a + b) * 0.5), 1.0, 48.0);
}

TessPoint TessVert(Attributes input)
{
    TessPoint output = (TessPoint)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_TRANSFER_INSTANCE_ID(input, output);
    output.positionOS = input.positionOS;
    output.color = input.color;
    output.current = input.current;
    output.basin = input.basin;
    return output;
}

Attributes AsInput(TessPoint p)
{
    Attributes input = (Attributes)0;
    UNITY_TRANSFER_INSTANCE_ID(p, input);
    input.positionOS = p.positionOS;
    input.color = p.color;
    input.current = p.current;
    input.basin = p.basin;
    return input;
}

TessFactors TessPatch(InputPatch<TessPoint, 3> patch)
{
    UNITY_SETUP_INSTANCE_ID(patch[0]);
    TessFactors f;
    float3 a = TransformObjectToWorld(patch[0].positionOS.xyz), b = TransformObjectToWorld(patch[1].positionOS.xyz), c = TransformObjectToWorld(patch[2].positionOS.xyz);
    f.edge[0] = f.edge[1] = f.edge[2] = f.inside = 1.0;
    [branch] if (High())
    {
        WaterPoint p = ReadPoint(AsInput(patch[0]), a);
        float3 middle = (a + b + c) / 3.0;
        float radius = max(distance(middle, a), max(distance(middle, b), distance(middle, c)));
        [branch] if (OutOfSight(middle, radius + Room(p, p.size)))
            f.edge[0] = f.edge[1] = f.edge[2] = f.inside = 0.0; // not drawn at all
        else
        {
            f.edge[0] = EdgeFactor(b, c);
            f.edge[1] = EdgeFactor(c, a);
            f.edge[2] = EdgeFactor(a, b);
            f.inside = (f.edge[0] + f.edge[1] + f.edge[2]) / 3.0;
        }
    }
    return f;
}

[domain("tri")]
[partitioning("fractional_odd")]
[outputtopology("triangle_cw")]
[outputcontrolpoints(3)]
[patchconstantfunc("TessPatch")]
TessPoint TessHull(InputPatch<TessPoint, 3> patch, uint i : SV_OutputControlPointID)
{
    return patch[i];
}

[domain("tri")]
Varyings TessDomain(TessFactors factors, OutputPatch<TessPoint, 3> patch, float3 at : SV_DomainLocation)
{
    UNITY_SETUP_INSTANCE_ID(patch[0]);
    Attributes input = AsInput(patch[0]);
    #define SM_BETWEEN(field) (patch[0].field * at.x + patch[1].field * at.y + patch[2].field * at.z)
    input.positionOS = SM_BETWEEN(positionOS);
    input.color = SM_BETWEEN(color);
    input.current = SM_BETWEEN(current);
    input.basin = float4(SM_BETWEEN(basin.xy), patch[0].basin.zw);
    float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
    WaterPoint p = ReadPoint(input, positionWS);
    [branch] if (High())
        p.cell = clamp(WantedSpacing(positionWS), p.cell / 48.0, p.cell); // finer: shorter waves can show
    return OnTheWaves(input, positionWS, p);
}

#endif
