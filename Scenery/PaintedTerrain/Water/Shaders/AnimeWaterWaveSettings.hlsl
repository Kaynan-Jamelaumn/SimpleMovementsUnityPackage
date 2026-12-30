// The wave settings of a water material, for its UnityPerMaterial buffer: put SM_WAVE_SETTINGS into it, and include
// AnimeWaterWaves.hlsl after it.
#ifndef SIMPLEMOVEMENTS_ANIME_WATER_WAVE_SETTINGS_INCLUDED
#define SIMPLEMOVEMENTS_ANIME_WATER_WAVE_SETTINGS_INCLUDED

// Every variation: A = on, height, length (shares of the main settings), direction (degrees off the main one)
//                  B = spread (degrees), speed, sharpness (shares), chaos (0-1). See WaveVariation.cs.
#define SM_WAVE_SETTINGS \
    float4 _Wave1A; float4 _Wave1B; \
    float4 _Wave2A; float4 _Wave2B; \
    float4 _Wave3A; float4 _Wave3B; \
    float4 _Wave4A; float4 _Wave4B; \
    float4 _Wave5A; float4 _Wave5B; \
    float4 _Wave6A; float4 _Wave6B; \
    float _WaveHeight; \
    float _WaveSpeed; \
    float _WaveSharpness; \
    float _WaveDirection; \
    float _WaveChaos;

// What the player's graphics settings leave out (GameSettings.cs), all 0 = nothing.
// x: 1 = medium water effects, 2 = low. y: 1 = three wave variations, 2 = two simple waves, 3 = none.
float4 _SMWaterLess;

// The waves of up to 8 waters, ready to be added up (WaterWaveTable.cs, which says what is in the rows).
#define SM_WAVE_SLOTS 8
#define SM_WAVE_ROWS 27
float4 _SMWaveTable[SM_WAVE_SLOTS * SM_WAVE_ROWS];

#endif
