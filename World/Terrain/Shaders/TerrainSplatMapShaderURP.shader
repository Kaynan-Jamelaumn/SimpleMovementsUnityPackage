Shader "Custom/TerrainSplatMapShaderURP"
{
    // Properties section defines the input textures used by the shader
    Properties
    {
        // _TextureArray is a 2D texture array containing the biome textures
        _TextureArray("Texture Array", 2DArray) = "" {}

        // _SplatMaps is a 2D texture array containing the splat maps for terrain blending
        _SplatMaps("Splat Maps", 2DArray) = "" {}

        // UV variation properties
        _UVRotationStrength("UV Rotation Strength", Range(0, 1)) = 1.0
        _UVScaleVariation("UV Scale Variation", Range(0.1, 3.0)) = 1.0
        _TextureBlendSharpness("Texture Blend Sharpness", Range(1, 10)) = 4.0
        _UVNoiseStrength("UV Noise Strength", Range(0, 1)) = 1.0
        _UVNoiseScale("UV Noise Scale", Range(0.001, 0.2)) = 0.015
        _NoiseSeedOffset("Noise Seed Offset", Float) = 0.0
    }

    // SubShader section defines how the shader is rendered in the pipeline
    SubShader
    {
        // Only used when the URP package is installed (otherwise Unity skips this SubShader instead of failing on the
        // URP include files below).
        PackageRequirements { "com.unity.render-pipelines.universal": "12.0" }

        // Tag for URP rendering pipeline. URP uses SubShaders tagged "UniversalPipeline" (the value URP's own shaders
        // use); the old value "UniversalRenderPipeline" doesn't match it.
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }

        // HLSL code block that includes necessary libraries and defines shader parameters
        // (inside the SubShader, so it is only compiled together with it)
        HLSLINCLUDE

        // Include necessary libraries for the URP pipeline and shader functionality
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"

        // Declare texture arrays and samplers for accessing textures in the shader
        TEXTURE2D_ARRAY(_TextureArray);
        SAMPLER(sampler_TextureArray);

        TEXTURE2D_ARRAY(_SplatMaps);
        SAMPLER(sampler_SplatMaps);

        // Constant buffer for material properties
        CBUFFER_START(UnityPerMaterial)
            // _TextureArrayLength is the number of textures in the texture array
            int _TextureArrayLength;
            // _SplatMapCount is the number of splat maps used for terrain blending
            int _SplatMapCount;
            // _BiomeCount is the number of biomes
            int _BiomeCount;
            // UV variation properties
            float _UVRotationStrength;
            float _UVScaleVariation;
            float _TextureBlendSharpness;
            float _UVNoiseStrength;
            float _UVNoiseScale;
            float _NoiseSeedOffset;
        CBUFFER_END

        // Hash-based pseudo-random 2D gradient noise. Deliberately NOT sin/cos-of-world-position:
        // that approach (the previous implementation) is exactly periodic with a short, fixed
        // wavelength, so it produces a perfectly regular repeating ripple/checkerboard pattern
        // across the entire world, in every chunk, at every seed - which is exactly what was
        // showing up as "the biome pattern repeats." This has no short exact period for any
        // practical world extent, so texture variation actually looks organic instead of tiled.
        float2 Hash22(float2 p)
        {
            p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
            return -1.0 + 2.0 * frac(sin(p) * 43758.5453123);
        }

        float ValueNoise(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);

            float a = dot(Hash22(i + float2(0.0, 0.0)), f - float2(0.0, 0.0));
            float b = dot(Hash22(i + float2(1.0, 0.0)), f - float2(1.0, 0.0));
            float c = dot(Hash22(i + float2(0.0, 1.0)), f - float2(0.0, 1.0));
            float d = dot(Hash22(i + float2(1.0, 1.0)), f - float2(1.0, 1.0));

            return saturate(lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y) * 0.5 + 0.5);
        }

        // Define input and output structures for the vertex and fragment shaders
        struct Attributes
        {
            float3 positionOS : POSITION; // Object-space position
            float2 uv : TEXCOORD0; // Texture coordinates (tiled, for detail textures)
            float2 uv2 : TEXCOORD1; // Dedicated splat-map UV: plain 0-1 across the chunk, never tiled
            float3 normalOS : NORMAL; // Object-space normal
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION; // Clip-space position
            float2 uv : TEXCOORD0; // Texture coordinates (tiled, for detail textures)
            float3 worldPos : TEXCOORD1; // World position for noise calculations
            float3 worldNormal : TEXCOORD2; // World normal
            float2 splatUV : TEXCOORD3; // Dedicated splat-map UV: plain 0-1 across the chunk, never tiled
        };

        // Vertex shader to transform object-space position to clip-space
        Varyings Vert(Attributes input)
        {
            Varyings output;
            output.positionCS = TransformObjectToHClip(input.positionOS);
            output.uv = input.uv;
            output.splatUV = input.uv2;
            output.worldPos = TransformObjectToWorld(input.positionOS);
            output.worldNormal = TransformObjectToWorldNormal(input.normalOS);
            return output;
        }

        // Function to generate per-pixel UV variations for natural texture variation.
        // Gated by strength (0 = fully disabled, matching EnableUVNoise off) and scale (bigger =
        // larger, slower-changing features), both of which are now actually wired from C#.
        float2 GenerateUVVariation(float2 baseUV, float3 worldPos, float strength, float scale)
        {
            float2 seededPos = worldPos.xz + _NoiseSeedOffset;
            float2 noiseCoord1 = seededPos * scale + baseUV * 2.0;
            float2 noiseCoord2 = seededPos * scale * 4.0 + baseUV * 0.5 + 91.7;

            float noise1 = ValueNoise(noiseCoord1);
            float noise2 = ValueNoise(noiseCoord2);

            float2 uvOffset = (noise1 * 0.3 + noise2 * 0.1 - 0.2) * 0.1 * strength;

            return baseUV + uvOffset;
        }

        // Function to apply subtle UV rotation based on world position
        float2 ApplyUVRotation(float2 uv, float3 worldPos, float strength)
        {
            // Generate rotation angle from non-periodic noise instead of raw sin/cos of world
            // position (which repeated with a short, fixed wavelength everywhere in the world).
            float angle = (ValueNoise(worldPos.xz * 0.01 + _NoiseSeedOffset + 7.0) - 0.5) * 2.0 * 3.14159 * 0.25 * strength;

            float cosA = cos(angle);
            float sinA = sin(angle);

            // Rotate around UV center (0.5, 0.5)
            float2 centeredUV = uv - 0.5;
            float2 rotatedUV = float2(
                centeredUV.x * cosA - centeredUV.y * sinA,
                centeredUV.x * sinA + centeredUV.y * cosA
            );

            return rotatedUV + 0.5;
        }

        // Function to apply dynamic UV scaling for texture size variation
        float2 ApplyUVScaling(float2 uv, float3 worldPos, float scaleVariation)
        {
            // Generate scale factor from non-periodic noise instead of raw sin/cos of world position
            float scaleNoise = ValueNoise(worldPos.xz * 0.005 + _NoiseSeedOffset + 33.3);
            float scaleFactor = lerp(1.0 / scaleVariation, scaleVariation, scaleNoise);

            return uv * scaleFactor;
        }

        // Fragment shader to calculate the final color based on the splat maps and texture array
        float4 Frag(Varyings input) : SV_Target
        {
            float4 color = float4(0, 0, 0, 0); // Initialize color to black
            int maxTextures = min(_TextureArrayLength, _SplatMapCount * 4); // Determine max number of textures to sample

            // Apply UV variations
            float2 baseUV = input.uv;
            float2 variationUV = GenerateUVVariation(baseUV, input.worldPos, _UVNoiseStrength, _UVNoiseScale);
            float2 rotatedUV = ApplyUVRotation(variationUV, input.worldPos, _UVRotationStrength);
            float2 scaledUV = ApplyUVScaling(rotatedUV, input.worldPos, _UVScaleVariation);

            // Secondary UV set for texture blending variation
            float2 secondaryUV = ApplyUVScaling(
                ApplyUVRotation(GenerateUVVariation(baseUV * 1.7, input.worldPos * 0.3, _UVNoiseStrength * 0.6, _UVNoiseScale),
                               input.worldPos * 0.7, _UVRotationStrength * 0.3),
                input.worldPos * 1.3, _UVScaleVariation * 0.7
            );

            // Flattened loop for better performance
            for (int textureIndex = 0; textureIndex < maxTextures; textureIndex++)
            {
                int splatMapIndex = textureIndex / 4; // Determine the splat map index
                int channelIndex = textureIndex % 4; // Determine the channel index

                // Sample the splat control and textures
                float splatControl = SAMPLE_TEXTURE2D_ARRAY(_SplatMaps, sampler_SplatMaps, input.splatUV, splatMapIndex)[channelIndex];

                if (splatControl > 0.01) // Skip if contribution is minimal
                {
                    // Sample primary texture with varied UVs
                    float4 primarySample = SAMPLE_TEXTURE2D_ARRAY(_TextureArray, sampler_TextureArray, scaledUV, textureIndex);

                    // Sample secondary texture for blending (reduces repetition)
                    float4 secondarySample = SAMPLE_TEXTURE2D_ARRAY(_TextureArray, sampler_TextureArray, secondaryUV, textureIndex);

                    // Blend textures based on noise for natural variation
                    float blendNoise = ValueNoise(input.worldPos.xz * 0.03 + _NoiseSeedOffset + 53.1);
                    blendNoise = pow(blendNoise, _TextureBlendSharpness); // Sharpen blend transitions

                    float4 blendedTexture = lerp(primarySample, secondarySample, blendNoise * 0.3);

                    // Accumulate color with enhanced blending
                    color += splatControl * blendedTexture;
                }
            }

            // Apply height-based color variation for additional visual interest
            float heightVariation = ValueNoise(float2(input.worldPos.y * 0.01 + _NoiseSeedOffset, 12.9)) * 0.2 + 0.8;
            color.rgb *= heightVariation;

            // Apply subtle normal-based shading variation
            float normalVariation = dot(input.worldNormal, float3(0, 1, 0)) * 0.1 + 0.9;
            color.rgb *= normalVariation;

            return saturate(color); // Ensure the final color is within valid range
        }
        ENDHLSL

        // Define the rendering pass
        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }

            // HLSL code block for the shader pass
            HLSLPROGRAM
            #pragma vertex Vert // Use the vertex shader defined above
            #pragma fragment Frag // Use the fragment shader defined above
            ENDHLSL
        }
    }

    // No fallback: if URP isn't available Unity shows its error shader (magenta). The old fallback name
    // "UniversalRenderPipeline/Unlit" doesn't exist (URP's is "Universal Render Pipeline/Unlit").
    Fallback Off
}
