using UnityEngine;
using UnityEngine.Rendering;

// WeatherSystem, part 2: what the weather looks and sounds like around the viewer - rain, snow, hail and sand (WeatherView; particle
// systems where that is not possible), fog, light, wind, sounds and the terrain's wet ground and snow. Everything is made at runtime
// and removed when disabled; the scene's own fog and light settings are captured first and restored exactly.
public partial class WeatherSystem
{
    private static readonly int WetnessId = Shader.PropertyToID("_SMWeatherWetness");
    private static readonly int SnowId = Shader.PropertyToID("_SMWeatherSnow");
    private static readonly int SnowCapsId = Shader.PropertyToID("_SMSnowCaps");
    private static readonly int SnowLineId = Shader.PropertyToID("_SMSnowLine");
    private static readonly int AreaId = Shader.PropertyToID("_SMWeatherArea");
    private static readonly int RainId = Shader.PropertyToID("_SMWeatherRain");
    private static readonly int SkyId = Shader.PropertyToID("_SMWeatherSky");

    private static readonly Color RainColor = new Color(0.78f, 0.83f, 0.9f, 0.32f);
    private static readonly Color SnowColor = new Color(1f, 1f, 1f, 0.9f);
    private static readonly Color HailColor = new Color(0.92f, 0.95f, 1f, 0.95f);
    private static readonly Color DustColor = new Color(0.78f, 0.63f, 0.43f, 0.3f);
    private static readonly Color MistColor = new Color(0.92f, 0.94f, 0.96f, 0.1f);
    private static readonly Color DebrisColor = new Color(0.45f, 0.4f, 0.28f, 0.9f);
    private static readonly Color FogGrey = new Color(0.62f, 0.66f, 0.7f);
    private static readonly Color FogWhite = new Color(0.72f, 0.76f, 0.82f);
    private static readonly Color FogSand = new Color(0.76f, 0.62f, 0.44f);
    private static readonly Color FogHeat = new Color(0.86f, 0.78f, 0.64f);

    // Effects (made on first use).
    private Transform effectsRoot;
    private WeatherView view;           // null: particle systems draw everything
    private WeatherCover cover;
    private bool viewTried;
    private ParticleSystem rainParticles, snowParticles, hailParticles, dustParticles, mistParticles, debrisParticles;
    private WindZone wind;
    private AudioSource rainAudio, windAudio, hailAudio, sandAudio, tornadoAudio, thunderAudio;
    private Material runtimeRain, runtimeSoft, runtimeLightning;
    private Texture2D streakTexture, dotTexture;

    // The scene's own settings, restored when the weather is disabled.
    private bool captured;
    private bool baseFog;
    private FogMode baseFogMode;
    private float baseFogDensity, baseFogStart, baseFogEnd;
    private Color baseFogColor;
    private AmbientMode baseAmbientMode;
    private float baseAmbientIntensity;
    private Color baseAmbientLight, baseAmbientSky, baseAmbientEquator, baseAmbientGround;
    private Light capturedSun;
    private float baseSunIntensity;
    private Color baseSunColor;
    private Color baseAmbient;          // about how bright the sky lights things, linear
    private float baseReflections;
    private float nextSunSearch;
    private bool weatherFogActive;

    // Where the camera is, and the light there.
    private float exposure = 1f, openAround = 1f, gust;
    private Color airLight = Color.white;
    private float skyLight = 1f, flashLight;
    private float hazeDensity, hazeHeight; // what the weather adds to the fog, and how high that reaches

    /// <summary>How much the camera is out in the weather: 1 = under the open sky, 0 = under a roof, in a cave (changes softly).</summary>
    public float Exposure => exposure;
    /// <summary>The gust that blows around the viewer right now: 0 = a lull, 1 = the height of a gust.</summary>
    public float Gust => gust;
    /// <summary>The wind around the viewer with its gusts (world units per second).</summary>
    public Vector3 GustyWind => current.Wind * (0.72f + 0.56f * gust) + (tornado != null && Viewer != null ? TornadoWind(Viewer.position, tornado.position, tornadoStrength) : Vector3.zero);
    /// <summary>The light in the air (linear): what a white flake looks like. Sky, sun, clouds, night and lightning are in it.</summary>
    internal Color AirLight => airLight;
    /// <summary>Is rain, snow and sand drawn by the graphics card (<see cref="WeatherView"/>), not by particle systems?</summary>
    public bool DrawsPieces => view != null;

    private void CaptureSceneSettings()
    {
        if (captured)
            return;
        baseFog = RenderSettings.fog;
        baseFogMode = RenderSettings.fogMode;
        baseFogDensity = RenderSettings.fogDensity;
        baseFogStart = RenderSettings.fogStartDistance;
        baseFogEnd = RenderSettings.fogEndDistance;
        baseFogColor = RenderSettings.fogColor;
        baseAmbientMode = RenderSettings.ambientMode;
        baseAmbientIntensity = RenderSettings.ambientIntensity;
        baseAmbientLight = RenderSettings.ambientLight;
        baseAmbientSky = RenderSettings.ambientSkyColor;
        baseAmbientEquator = RenderSettings.ambientEquatorColor;
        baseAmbientGround = RenderSettings.ambientGroundColor;
        baseReflections = RenderSettings.reflectionIntensity;
        CaptureSun();
        // A Day Night Cycle that already darkened this scene for the night hands over the scene's real (daytime) light.
        if (DayNightCycle.Instance != null)
            DayNightCycle.Instance.HandOverLight(capturedSun, ref baseSunIntensity, ref baseSunColor, ref baseAmbientIntensity,
                ref baseAmbientLight, ref baseAmbientSky, ref baseAmbientEquator, ref baseAmbientGround);
        baseAmbient = SkyBrightness();
        captured = true;
    }

    private void CaptureSun()
    {
        nextSunSearch = Time.unscaledTime + 2f;
        capturedSun = FindSun();
        if (capturedSun == null)
            return;
        baseSunIntensity = capturedSun.intensity;
        baseSunColor = capturedSun.color;
    }

    // How bright the sky lights things in the daytime (linear), whichever way the scene says it.
    private Color SkyBrightness()
    {
        Color sky;
        if (baseAmbientMode == AmbientMode.Skybox)
        {
            SphericalHarmonicsL2 probe = RenderSettings.ambientProbe;
            sky = new Color(probe[0, 0], probe[1, 0], probe[2, 0]) * Mathf.Max(0f, baseAmbientIntensity);
        }
        else if (baseAmbientMode == AmbientMode.Trilight)
            sky = (baseAmbientSky.linear + baseAmbientEquator.linear) * 0.5f;
        else
            sky = baseAmbientLight.linear;
        // Not worked out yet, or a scene without any: a bright, cloudy day.
        return sky.maxColorComponent > 0.02f ? sky : new Color(0.42f, 0.47f, 0.55f);
    }

    private void RestoreSceneSettings()
    {
        if (!captured)
            return;
        RestoreFog();
        RenderSettings.ambientIntensity = baseAmbientIntensity;
        RenderSettings.ambientLight = baseAmbientLight;
        RenderSettings.ambientSkyColor = baseAmbientSky;
        RenderSettings.ambientEquatorColor = baseAmbientEquator;
        RenderSettings.ambientGroundColor = baseAmbientGround;
        RenderSettings.reflectionIntensity = baseReflections;
        if (capturedSun != null)
        {
            capturedSun.intensity = baseSunIntensity;
            capturedSun.color = baseSunColor;
        }
        Shader.SetGlobalFloat(WetnessId, 0f);
        Shader.SetGlobalFloat(SnowId, 0f);
        Shader.SetGlobalFloat(SnowCapsId, 0f);
        Shader.SetGlobalVector(AreaId, Vector4.zero);
        Shader.SetGlobalFloat(RainId, 0f);
        Shader.SetGlobalVector(SkyId, Vector4.zero);
        captured = false;
    }

    private void RestoreFog()
    {
        RenderSettings.fog = baseFog;
        RenderSettings.fogMode = baseFogMode;
        RenderSettings.fogDensity = baseFogDensity;
        RenderSettings.fogStartDistance = baseFogStart;
        RenderSettings.fogEndDistance = baseFogEnd;
        RenderSettings.fogColor = baseFogColor;
        weatherFogActive = false;
    }

    private Light FindSun()
    {
        if (sun != null)
            return sun;
        if (RenderSettings.sun != null)
            return RenderSettings.sun;
        Light brightest = null;
        foreach (Light light in UnityVersionCompat.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            if (light.type == LightType.Directional && light.gameObject.hideFlags == HideFlags.None && (brightest == null || light.intensity > brightest.intensity))
                brightest = light; // not the light of a lightning flash
        return brightest;
    }

    // ------------------------------------------------------------------ every frame

    private void UpdateEffects(Vector3 viewerPosition, float dt)
    {
        EnsureEffects();
        effectsRoot.position = viewerPosition;
        Camera main = Camera.main;
        UpdateExposure(main != null ? main.transform.position : viewerPosition, dt);
        gust = GustAt(viewerPosition);

        Vector3 eye = main != null ? main.transform.position : viewerPosition;
        UpdateLighting(eye);
        UpdateFog();
        UpdateSky(eye, dt);
        UpdatePieces(main, dt);
        UpdateBodies(eye, dt);
        UpdateLens(main, dt);
        UpdateShake(main, dt);
        UpdateParticleSystems();
        UpdateWindZone();
        UpdateAudio();
        UpdateGround(viewerPosition);
        UpdateStorms(viewerPosition, dt);
    }

    /// <summary>Under the open sky, or under a roof? By the map of what lies under the sky around the camera.</summary>
    private void UpdateExposure(Vector3 eye, float dt)
    {
        cover ??= new WeatherCover();
        cover.Update(eye, coverLayers);
        float here = 1f, around = 1f;
        if (SuppressEffects)
            here = around = 0f;
        else if (cover.Ready)
        {
            here = cover.Open(eye, 1.2f);
            around = cover.OpenAround(eye);
        }
        float step = 1f - Mathf.Exp(-dt * 3.5f);
        exposure = Mathf.Lerp(exposure, here, step);
        openAround = Mathf.Lerp(openAround, around, step);
    }

    /// <summary>How black the clouds are: a snow or rain sky is grey, a thunderstorm nearly night.</summary>
    private float StormDarkness => Mathf.Clamp01(Mathf.Max(current.Thunder, Mathf.Max(0.7f * current.Hail, Mathf.Max(0.5f * current.Rain * current.Rain, 0.42f * current.Snow))));

    private Color overcast = Color.grey; // the light of the clouds, as the water mirrors it

    /// <summary>Clouds and haze over the scene's skybox.</summary>
    private void UpdateSky(Vector3 eye, float dt)
    {
        float storm = StormDarkness;
        float day = lightingEffects ? Mathf.Lerp(0.045f, 1f, Mathf.Clamp01(Daylight)) : 1f;
        Color light = Color.Lerp(Color.white, TwilightTint, 0.8f) * day;
        Color bright = new Color(0.83f, 0.86f, 0.9f) * light * (1f - 0.55f * storm), dark = Color.Lerp(new Color(0.4f, 0.44f, 0.5f), new Color(0.075f, 0.09f, 0.115f), storm) * light;
        overcast = Color.Lerp(dark, bright, 0.5f) + new Color(0.78f, 0.85f, 1f) * (0.5f * flashLight);
        if (view == null)
            return;
        Transform sunAt = capturedSun != null ? capturedSun.transform : null;
        view.Sky.Tick(new WeatherSky.Now
        {
            Cover = skyEffects ? Mathf.Clamp01(current.Clouds * 1.05f - 0.05f) : 0f,
            Storm = storm,
            Air = current.Wind,
            CloudLight = bright,
            CloudDark = dark,
            SunGlow = capturedSun != null ? baseSunColor.linear * (baseSunIntensity * 0.6f) * light : Color.black,
            ToSun = sunAt != null ? -sunAt.forward : Vector3.up,
            HazeDensity = skyEffects ? hazeDensity : 0f,
            HazeHeight = hazeHeight,
            Flash = (strikeAt - eye).normalized,
            FlashLight = skyEffects ? flashLight * 1.6f : 0f,
        }, dt);
    }

    /// <summary>The gust at a place right now: 0 = a lull, 1 = the height of a gust. The same on every machine.</summary>
    public float GustAt(Vector3 worldPosition)
    {
        TerrainGenerator generator = Generator;
        float scale = generator != null && !Mathf.Approximately(generator.ScaleFactor, 0f) ? generator.ScaleFactor : 1f;
        return model.Gust(worldPosition.x / scale, worldPosition.z / scale, weatherTime);
    }

    private void UpdatePieces(Camera main, float dt)
    {
        if (view == null)
            return;
        bool show = !SuppressEffects;
        var now = new WeatherView.Now
        {
            State = show ? current : default,
            Air = show ? GustyWind : Vector3.zero,
            Light = airLight,
            Leaves = Mathf.SmoothStep(0f, 1f, (climateHere.Moisture - 0.28f) / 0.2f) * Mathf.SmoothStep(0f, 1f, (climateHere.Temperature - 0.28f) / 0.14f),
            SnowCover = snowCover,
            OpenAround = openAround,
            Density = maxParticles / 8000f,
            OwnRain = rainMaterial != null,
            OwnSnow = snowMaterial != null,
            OwnDust = dustMaterial != null,
        };
        view.Tick(now, main, dt);
    }

    private WeatherBodies bodies;

    /// <summary>What the weather does to the players around the camera: breath, dripping clothes, what their feet throw up.</summary>
    private void UpdateBodies(Vector3 eye, float dt)
    {
        if (view == null)
            return;
        bodies ??= new WeatherBodies(view);
        bool show = !SuppressEffects;
        bodies.Tick(new WeatherBodies.Now
        {
            State = show ? current : new WeatherState { Temperature = 18f },
            Air = show ? GustyWind : Vector3.zero,
            Light = airLight,
            SnowCover = snowCover,
            Wetness = groundWetness,
            Dust = Mathf.InverseLerp(0.4f, 0.15f, climateHere.Moisture),
            Cover = cover,
        }, eye, dt);
    }

    private float jolt;

    /// <summary>
    /// The storm buffets the camera: gusts lean against it, a tornado close by makes it tremble, a strike next to it jolts it. Only the
    /// picture moves, not the aim; less of it, or none, with the player's Reduce Camera Motion.
    /// </summary>
    private void UpdateShake(Camera main, float dt)
    {
        float scale = SuppressEffects || cameraEffects <= 0f || main == null || main.stereoEnabled ? 0f : cameraEffects * GameSettings.MotionScale;
        float gale = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(12f, 34f, GustyWind.magnitude)) * exposure * scale;
        float near = 0f;
        if (tornado != null && Viewer != null)
        {
            near = Mathf.Clamp01(1f - Vector3.Distance(tornado.position, Viewer.position) / 130f);
            near *= near * tornadoStrength * scale * Mathf.Lerp(0.5f, 1f, exposure);
        }
        float hit = jolt * scale;
        jolt *= Mathf.Exp(-dt * 5.5f);
        if (jolt < 0.01f)
            jolt = 0f;
        if (gale + near + hit < 0.004f)
        {
            SightCamera.Weather = Quaternion.identity;
            return;
        }
        float t = Time.time, lean = 0.75f * gale + 0.6f * near, tremble = 0.14f * gale * gale + 0.5f * near + 1.5f * hit;
        SightCamera.Weather = Quaternion.Euler(
            lean * 0.6f * Wave(t * 0.7f, 3.7f) + tremble * Wave(t * 11f, 9.1f),
            lean * Wave(t * 0.55f, 17.3f) + tremble * Wave(t * 9.5f, 23.9f),
            lean * 0.9f * Wave(t * 0.45f, 31.1f) + tremble * 0.6f * Wave(t * 8f, 41.7f));
    }

    private static float Wave(float at, float line) => Mathf.PerlinNoise(at, line) * 2f - 1f;

    private BodyHeatManager viewerHeat;
    private Transform viewerHeatOf;
    private float nextUnderLook;
    private bool under;

    /// <summary>The glass of the player's camera: what falls on it, and how the player's body feels.</summary>
    private void UpdateLens(Camera main, float dt)
    {
        if (view == null || main == null)
            return;
        Transform t = main.transform, follow = Viewer;
        if (viewerHeatOf != follow)
        {
            viewerHeatOf = follow;
            viewerHeat = follow != null ? follow.GetComponentInChildren<BodyHeatManager>() : null;
        }
        if (Time.unscaledTime >= nextUnderLook)
        {
            nextUnderLook = Time.unscaledTime + 0.1f;
            under = follow != null && WaterQuery.IsUnderwater(t.position, follow.gameObject);
        }
        float freezing = 0f, burning = 0f;
        if (viewerHeat != null)
        {
            // From the edge of the comfortable range to 16 degrees beyond it, where it gets deadly.
            float now = viewerHeat.CurrentCelsius, ideal = viewerHeat.IdealCelsius, range = viewerHeat.ToleranceCelsius;
            freezing = viewerHeat.ImmuneToCold ? 0f : Mathf.Clamp01((ideal - range - now) / 16f);
            burning = viewerHeat.ImmuneToHeat ? 0f : Mathf.Clamp01((now - ideal - range) / 16f);
        }
        view.Lens.Tick(new WeatherLens.Now
        {
            State = current,
            Exposure = SuppressEffects ? 0f : exposure,
            UnderWater = under,
            Air = GustyWind,
            Right = t.right,
            Forward = t.forward,
            Freezing = freezing,
            Burning = burning,
            Light = airLight,
            Flash = flashLight * exposure,
            Strength = cameraEffects,
        }, dt);
    }

    /// <summary>What particle systems draw: everything without the Universal Render Pipeline, and what has a material of its own.</summary>
    private void UpdateParticleSystems()
    {
        if (rainParticles == null && snowParticles == null && dustParticles == null)
            return;
        // Particle systems know no roofs: they stop where the viewer stands under one.
        float show = exposure;
        Vector3 windVector = GustyWind;
        float radius = Mathf.Max(5f, effectRadius);
        int budget = Mathf.Max(500, maxParticles);

        // Rain: streaks falling fast, slanted by the wind, from a box above (and upwind of) the viewer.
        UpdateFalling(rainParticles, current.Rain * show, budget * 0.45f, 1.25f, 16f, 18f, windVector * 0.8f, radius);
        // Snow: slow flakes drifting with the wind.
        UpdateFalling(snowParticles, current.Snow * show, budget * 0.3f, 7f, 1.6f, 11f, windVector * 0.9f, radius);
        // Hail: fast bright pellets that bounce.
        UpdateFalling(hailParticles, current.Hail * show, budget * 0.08f, 1.2f, 20f, 20f, windVector * 0.5f, radius * 0.7f);
        // Sand and dust: big soft clouds streaming with the wind.
        UpdateDrifting(dustParticles, current.Dust * show, budget * 0.08f, 3f, windVector, radius, 4f, 12f);
        // Mist: low, slow, soft patches over the ground.
        UpdateDrifting(mistParticles, Mathf.Max(current.Mist, 0.4f * current.Fog) * show, budget * 0.04f, 9f, windVector * 0.2f, radius * 1.4f, -1.5f, 2.5f);
        // Leaves and grit blown around in strong wind.
        float gusty = Mathf.Clamp01((windVector.magnitude - 8f) / 12f) * (1f - current.Snow) * show;
        UpdateDrifting(debrisParticles, gusty, budget * 0.03f, 3f, windVector * 1.1f, radius, 0f, 6f);
    }

    /// <summary>Precipitation falling from a box above the viewer, moved upwind so the wind blows it over the viewer.</summary>
    private void UpdateFalling(ParticleSystem system, float amount, float maxAlive, float lifetime, float fallSpeed, float height, Vector3 wind, float radius)
    {
        if (system == null)
            return;
        var emission = system.emission;
        emission.rateOverTime = amount > 0.01f ? amount * maxAlive / lifetime : 0f;
        if (amount <= 0.01f)
            return;

        float fallTime = height / Mathf.Max(0.1f, fallSpeed);
        var shape = system.shape;
        shape.position = new Vector3(-wind.x * fallTime * 0.5f, height, -wind.z * fallTime * 0.5f);
        shape.scale = new Vector3(radius * 2f, 0.5f, radius * 2f);
        var velocity = system.velocityOverLifetime;
        // Two constants on every axis, like the drifting effects (Unity needs the three axes in the same mode).
        velocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.9f, wind.x * 1.1f);
        velocity.y = new ParticleSystem.MinMaxCurve(-fallSpeed * 1.1f, -fallSpeed * 0.9f);
        velocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.9f, wind.z * 1.1f);
    }

    /// <summary>Particles drifting with the wind in a flat box around the viewer (dust, mist, debris).</summary>
    private void UpdateDrifting(ParticleSystem system, float amount, float maxAlive, float lifetime, Vector3 wind, float radius, float bottom, float top)
    {
        if (system == null)
            return;
        var emission = system.emission;
        emission.rateOverTime = amount > 0.01f ? amount * maxAlive / lifetime : 0f;
        if (amount <= 0.01f)
            return;

        var shape = system.shape;
        // Spawn upwind, so what drifts past the viewer came from somewhere.
        shape.position = new Vector3(-wind.x * lifetime * 0.4f, 0.5f * (bottom + top), -wind.z * lifetime * 0.4f);
        shape.scale = new Vector3(radius * 2f, Mathf.Max(0.5f, top - bottom), radius * 2f);
        var velocity = system.velocityOverLifetime;
        velocity.x = new ParticleSystem.MinMaxCurve(wind.x * 0.8f, wind.x * 1.2f);
        velocity.y = new ParticleSystem.MinMaxCurve(-0.2f, 0.3f);
        velocity.z = new ParticleSystem.MinMaxCurve(wind.z * 0.8f, wind.z * 1.2f);
    }

    private void UpdateFog()
    {
        hazeDensity = 0f;
        if (!fogEffects)
        {
            if (weatherFogActive)
                RestoreFog();
            return;
        }

        // What each kind of weather does to the view, as a share of the thickest fog there is.
        float blizzard = current.Snow * Mathf.Clamp01((current.WindSpeed - 9f) / 7f);
        float wGrey = current.Fog * current.Fog + 0.1f * current.Mist + 0.13f * current.Rain + 0.05f * current.Thunder;
        float wWhite = 0.16f * current.Snow + 0.5f * blizzard, wSand = 0.18f * current.Dust + 0.72f * current.Dust * current.Dust, wHeat = 0.015f * current.Heat;
        float total = wGrey + wWhite + wSand + wHeat, thick = Mathf.Clamp01(total);
        // The scene's own fog as an equivalent exponential-squared density.
        float sceneDensity = !baseFog ? 0f
            : baseFogMode == FogMode.Linear ? 2f / Mathf.Max(10f, baseFogEnd)
            : baseFogDensity;
        bool dark = baseFog && lightingEffects && skyLight < 0.97f; // fog that shines at night looks like snow
        if (thick < 0.003f && !dark)
        {
            if (weatherFogActive)
                RestoreFog();
            return;
        }

        // The haze's colour: grey fog and rain, white snow, sand, a warm haze in the heat - in the light there is.
        Color haze = total > 1e-4f ? (FogGrey * wGrey + FogWhite * wWhite + FogSand * wSand + FogHeat * wHeat) * (1f / total) : baseFogColor;
        hazeDensity = Mathf.Max(0.0005f, maxFogDensity) * thick;
        // Fog, sand and driven snow go up into the sky, the grey of rain only stands at the horizon.
        hazeHeight = total > 1e-4f ? (450f * current.Fog * current.Fog + 60f * (0.1f * current.Mist) + 120f * (0.13f * current.Rain + 0.05f * current.Thunder)
            + 70f * (0.16f * current.Snow) + 240f * (0.5f * blizzard) + 420f * wSand + 90f * wHeat) / total : 0f;
        float weather = sceneDensity + hazeDensity;
        Color color = Color.Lerp(baseFog ? baseFogColor : haze, haze, baseFog ? Mathf.Clamp01(2f * (weather - sceneDensity) / Mathf.Max(1e-5f, weather)) : 1f);
        if (lightingEffects)
        {
            Color lit = color.linear * (skyLight * (1f - 0.5f * StormDarkness)) * Color.Lerp(Color.white, TwilightTint, 0.5f);
            color = lit.gamma;
        }
        color.a = 1f;

        if (thick < 0.003f)
        {
            // Only darker: the scene's own fog as it is.
            RenderSettings.fog = baseFog;
            RenderSettings.fogMode = baseFogMode;
            RenderSettings.fogDensity = baseFogDensity;
        }
        else
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogDensity = weather;
        }
        RenderSettings.fogColor = color;
        weatherFogActive = true;
    }

    private void UpdateLighting(Vector3 eye)
    {
        // A sun that came later than the weather (a scene loaded on top).
        if (capturedSun == null && Time.unscaledTime >= nextSunSearch)
            CaptureSun();

        float flash = LightningFlash();
        float dim = Mathf.Clamp01(0.5f * current.Clouds + 0.2f * current.Thunder + 0.3f * current.Dust + 0.2f * current.Fog + 0.12f * current.Snow);
        float daylight = lightingEffects ? Mathf.Clamp01(Daylight) : 1f;
        // Night (Daylight from the Day Night Cycle) darkens the ambience down to Night Ambient.
        float ambient = Mathf.Lerp(Mathf.Clamp01(NightAmbient), 1f, daylight) * (1f - 0.42f * dim);
        skyLight = ambient + 0.55f * flash;
        flashLight = flash;

        Light light = capturedSun;
        Color sunNow = Color.black;
        if (light != null)
        {
            if (lightingEffects)
            {
                Color tint = Color.Lerp(Color.white, new Color(0.82f, 0.86f, 0.95f), current.Clouds);
                tint = Color.Lerp(tint, new Color(1f, 0.78f, 0.55f), current.Dust * 0.8f);
                tint = Color.Lerp(tint, new Color(1f, 0.92f, 0.8f), current.Heat * 0.6f);
                light.color = baseSunColor * tint * TwilightTint;
                light.intensity = baseSunIntensity * daylight * (1f - 0.78f * dim) * (1f + 0.15f * current.Heat);
            }
            sunNow = light.color.linear * (light.intensity * Mathf.Clamp01(0.15f - 1.6f * light.transform.forward.y));
        }
        airLight = baseAmbient * (skyLight * (1f + flash)) + sunNow * 0.32f + new Color(0.006f, 0.007f, 0.01f);

        UpdateFlashLamp(flash, eye);
        if (!lightingEffects)
            return;
        float all = ambient + 1.4f * flash;
        if (baseAmbientMode == AmbientMode.Skybox)
        {
            RenderSettings.ambientIntensity = baseAmbientIntensity * all;
        }
        else
        {
            RenderSettings.ambientLight = baseAmbientLight * all;
            RenderSettings.ambientSkyColor = baseAmbientSky * all;
            RenderSettings.ambientEquatorColor = baseAmbientEquator * all;
            RenderSettings.ambientGroundColor = baseAmbientGround * all;
        }
        // Water and metal mirror the sky the scene was made with: at night, and under clouds, there is less of it.
        RenderSettings.reflectionIntensity = Mathf.Clamp01(baseReflections * Mathf.Min(1f, all));
    }

    private void UpdateWindZone()
    {
        if (wind == null)
            return;
        wind.gameObject.SetActive(windZone);
        if (!windZone)
            return;
        Vector3 direction = new Vector3(current.WindDirection.x, 0f, current.WindDirection.y);
        if (direction.sqrMagnitude > 1e-6f)
            wind.transform.rotation = Quaternion.LookRotation(direction);
        wind.windMain = Mathf.Clamp(current.WindSpeed / 8f, 0f, 3f);
        wind.windTurbulence = Mathf.Clamp(0.1f + current.WindSpeed / 25f + current.Thunder * 0.5f, 0f, 2f);
        wind.windPulseMagnitude = 0.5f + 0.5f * Mathf.Clamp01(current.WindSpeed / 15f);
        wind.windPulseFrequency = 0.05f + current.WindSpeed * 0.01f;
    }

    private void UpdateAudio()
    {
        // Under a roof everything is quieter and duller; hail drums on it.
        float blows = GustyWind.magnitude;
        SetLoop(rainAudio, WeatherSounds.Kind.Rain, current.Rain * (1f - 0.3f * current.Hail), 0.5f, 1f);
        SetLoop(windAudio, WeatherSounds.Kind.Wind, Mathf.Clamp01((blows - 3f) / 18f), 0.3f, 0.86f + 0.012f * Mathf.Min(blows, 30f));
        SetLoop(hailAudio, WeatherSounds.Kind.Hail, current.Hail, 0.7f, 1f);
        SetLoop(sandAudio, WeatherSounds.Kind.Sand, current.Dust, 0.3f, 0.9f + 0.2f * gust);
        SetLoop(tornadoAudio, WeatherSounds.Kind.Tornado, TornadoLoudness(), 0.6f, 1f);
        if (current.Thunder > 0.1f && builtInSounds && (thunderClips == null || thunderClips.Length == 0))
            for (var kind = WeatherSounds.Kind.ThunderNear; kind <= WeatherSounds.Kind.Crackle; kind++)
                WeatherSounds.Get(kind); // there when lightning strikes
    }

    private void SetLoop(AudioSource source, WeatherSounds.Kind kind, float amount, float indoors, float pitch)
    {
        if (source == null)
            return;
        amount = Mathf.Clamp01(amount);
        if (source.clip == null)
        {
            if (amount < 0.01f)
                return;
            source.clip = WeatherSounds.Get(kind);
            if (source.clip == null)
                return; // still being made
        }
        float target = amount * volume * Mathf.Lerp(indoors, 1f, exposure);
        // The level the weather wants; GameAudio puts the ambient slider on top of it.
        float level = Mathf.MoveTowards(GameAudio.GetLevel(source), target, Time.deltaTime * 0.6f);
        GameAudio.SetLevel(source, level, AudioCategory.Ambient);
        source.pitch = pitch;
        if (source.TryGetComponent(out AudioLowPassFilter dull))
            dull.cutoffFrequency = Mathf.Lerp(650f, 22000f, exposure * exposure);
        if (level > 0.001f && !source.isPlaying)
        {
            // Not always from the start: rain and wind that began together would keep step.
            source.time = Random.value * source.clip.length * 0.95f;
            source.Play();
        }
        else if (level <= 0.001f && source.isPlaying)
            source.Stop();
    }

    /// <summary>A thunder clip for a strike that far away: one of the assigned ones, else a made one - a crack close by, a rumble from afar.</summary>
    private AudioClip ThunderFor(float distance)
    {
        if (thunderClips != null && thunderClips.Length > 0)
            return thunderClips[Random.Range(0, thunderClips.Length)];
        if (!builtInSounds)
            return null;
        bool one = Random.value < 0.5f;
        return WeatherSounds.Get(distance < 260f ? one ? WeatherSounds.Kind.ThunderNear : WeatherSounds.Kind.ThunderNear2 : one ? WeatherSounds.Kind.ThunderFar : WeatherSounds.Kind.ThunderFar2);
    }

    /// <summary>The terrain shader's wet ground, settled snow and snow caps (global shader values).</summary>
    private void UpdateGround(Vector3 viewerPosition)
    {
        float radius = Mathf.Max(0f, groundEffectRadius);
        Shader.SetGlobalVector(AreaId, radius > 0f
            ? new Vector4(viewerPosition.x, viewerPosition.z, radius, 1f / Mathf.Max(1f, 0.5f * radius))
            : Vector4.zero);
        Shader.SetGlobalFloat(WetnessId, groundEffects ? groundWetness : 0f);
        Shader.SetGlobalFloat(SnowId, groundEffects ? snowCover : 0f);
        Shader.SetGlobalFloat(RainId, groundEffects && !SuppressEffects ? current.Rain : 0f);
        // What the water mirrors instead of a blue sky.
        Color sky = overcast;
        sky.a = skyEffects && lightingEffects ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 0.95f, current.Clouds)) : 0f;
        Shader.SetGlobalVector(SkyId, sky);
        TerrainGenerator generator = terrainGenerator;
        bool caps = snowCaps && generator != null && generator.SnowLineHeight > 0f;
        Shader.SetGlobalFloat(SnowCapsId, caps ? 1f : 0f);
        if (caps)
            Shader.SetGlobalFloat(SnowLineId, generator.SeaLevel + generator.SnowLineHeight);
    }

    // ------------------------------------------------------------------ making the effects

    private void EnsureEffects()
    {
        if (effectsRoot != null)
            return;

        var root = new GameObject("Weather Effects") { hideFlags = HideFlags.DontSave };
        effectsRoot = root.transform;

        if (!viewTried)
        {
            viewTried = true;
            view = WeatherView.Possible ? new WeatherView() : null;
        }
        MakeParticleSystems(view == null || rainMaterial != null, view == null || snowMaterial != null, view == null || dustMaterial != null);

        var windObject = new GameObject("Weather Wind") { hideFlags = HideFlags.DontSave };
        windObject.transform.SetParent(effectsRoot, false);
        wind = windObject.AddComponent<WindZone>();
        wind.mode = WindZoneMode.Directional;

        rainAudio = MakeLoop("Rain Sound", rainLoop);
        windAudio = MakeLoop("Wind Sound", windLoop);
        hailAudio = MakeLoop("Hail Sound", hailLoop);
        sandAudio = MakeLoop("Sandstorm Sound", sandstormLoop);
        tornadoAudio = MakeLoop("Tornado Sound", tornadoLoop);
        if (thunderClips != null && thunderClips.Length > 0 || builtInSounds)
        {
            var holder = new GameObject("Thunder Sound") { hideFlags = HideFlags.DontSave };
            holder.transform.SetParent(effectsRoot, false);
            thunderAudio = holder.AddComponent<AudioSource>();
            thunderAudio.playOnAwake = false;
            thunderAudio.spatialBlend = 0f;
            // A loop starts silent and fades in; the thunder is one-shots, which a silent source would mute.
            GameAudio.SetLevel(thunderAudio, 1f, AudioCategory.Ambient);
        }
    }

    /// <summary>The particle systems that are needed: all of them without the Universal Render Pipeline, else those with a material of their own.</summary>
    private void MakeParticleSystems(bool rain, bool snow, bool dust)
    {
        if (!rain && !snow && !dust)
            return;
        streakTexture = MakeStreakTexture();
        dotTexture = MakeDotTexture();
        runtimeRain = rainMaterial != null || !rain ? null : MakeParticleMaterial(streakTexture, false);
        runtimeSoft = dustMaterial != null && snowMaterial != null ? null : MakeParticleMaterial(dotTexture, false);
        int budget = Mathf.Max(500, maxParticles);

        if (rain)
        {
            rainParticles = MakeParticles("Rain", rainMaterial != null ? rainMaterial : runtimeRain, Mathf.CeilToInt(budget * 0.45f), 1.25f, new Vector2(0.03f, 0.05f), RainColor, ParticleSystemRenderMode.Stretch);
            var rainRenderer = rainParticles.GetComponent<ParticleSystemRenderer>();
            rainRenderer.velocityScale = 0.06f;
            rainRenderer.lengthScale = 1f;
        }
        if (snow)
        {
            Material snowMat = snowMaterial != null ? snowMaterial : runtimeSoft;
            snowParticles = MakeParticles("Snow", snowMat, Mathf.CeilToInt(budget * 0.3f), 7f, new Vector2(0.06f, 0.16f), SnowColor, ParticleSystemRenderMode.Billboard);
            var snowNoise = snowParticles.noise;
            snowNoise.enabled = true;
            snowNoise.strength = new ParticleSystem.MinMaxCurve(0.6f);
            snowNoise.frequency = 0.35f;
            snowNoise.scrollSpeed = 0.2f;
            snowNoise.quality = ParticleSystemNoiseQuality.Low;

            hailParticles = MakeParticles("Hail", snowMat, Mathf.CeilToInt(budget * 0.08f), 1.2f, new Vector2(0.04f, 0.08f), HailColor, ParticleSystemRenderMode.Billboard);
            var hailCollision = hailParticles.collision;
            hailCollision.enabled = true;
            hailCollision.type = ParticleSystemCollisionType.World;
            hailCollision.mode = ParticleSystemCollisionMode.Collision3D;
            hailCollision.quality = ParticleSystemCollisionQuality.Low;
            hailCollision.bounce = new ParticleSystem.MinMaxCurve(0.35f);
            hailCollision.dampen = new ParticleSystem.MinMaxCurve(0.3f);
            hailCollision.lifetimeLoss = new ParticleSystem.MinMaxCurve(0.35f);
        }
        if (dust)
        {
            Material softMat = dustMaterial != null ? dustMaterial : runtimeSoft;
            dustParticles = MakeParticles("Dust", softMat, Mathf.CeilToInt(budget * 0.08f), 3f, new Vector2(4f, 10f), DustColor, ParticleSystemRenderMode.Billboard);
            FadeInOut(dustParticles);
            mistParticles = MakeParticles("Mist", softMat, Mathf.CeilToInt(budget * 0.04f), 9f, new Vector2(6f, 14f), MistColor, ParticleSystemRenderMode.Billboard);
            FadeInOut(mistParticles);
            debrisParticles = MakeParticles("Wind Debris", softMat, Mathf.CeilToInt(budget * 0.03f), 3f, new Vector2(0.06f, 0.14f), DebrisColor, ParticleSystemRenderMode.Billboard);
            var debrisNoise = debrisParticles.noise;
            debrisNoise.enabled = true;
            debrisNoise.strength = new ParticleSystem.MinMaxCurve(1.5f);
            debrisNoise.frequency = 0.8f;
            debrisNoise.quality = ParticleSystemNoiseQuality.Low;
            foreach (ParticleSystem big in new[] { dustParticles, mistParticles })
                big.GetComponent<ParticleSystemRenderer>().maxParticleSize = 3f;
        }
    }

    private void DestroyEffects()
    {
        DestroyStorms();
        bodies?.Delete();
        bodies = null;
        jolt = 0f;
        SightCamera.Weather = Quaternion.identity;
        view?.Delete();
        view = null;
        viewTried = false;
        cover?.Delete();
        cover = null;
        exposure = openAround = 1f;
        WeatherNoise.Delete();
        WeatherSounds.Delete();
        if (effectsRoot != null)
            Destroy(effectsRoot.gameObject);
        effectsRoot = null;
        rainParticles = snowParticles = hailParticles = dustParticles = mistParticles = debrisParticles = null;
        wind = null;
        rainAudio = windAudio = hailAudio = sandAudio = tornadoAudio = thunderAudio = null;
        foreach (Object asset in new Object[] { runtimeRain, runtimeSoft, runtimeLightning, streakTexture, dotTexture })
            if (asset != null)
                Destroy(asset);
        runtimeRain = runtimeSoft = runtimeLightning = null;
        streakTexture = dotTexture = null;
    }

    private ParticleSystem MakeParticles(string name, Material material, int max, float lifetime, Vector2 size, Color color, ParticleSystemRenderMode mode)
    {
        // Built inactive: a particle system's duration can only be set while it isn't playing.
        var holder = new GameObject(name) { hideFlags = HideFlags.DontSave };
        holder.SetActive(false);
        holder.transform.SetParent(effectsRoot, false);
        var system = holder.AddComponent<ParticleSystem>();

        var main = system.main;
        main.duration = 5f;
        main.loop = true;
        main.playOnAwake = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.85f, lifetime);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0f);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startColor = new ParticleSystem.MinMaxGradient(color);
        main.maxParticles = Mathf.Max(10, max);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;

        var emission = system.emission;
        emission.rateOverTime = new ParticleSystem.MinMaxCurve(0f);

        var shape = system.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(40f, 1f, 40f);

        var velocity = system.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        var renderer = holder.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = mode;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;

        holder.SetActive(true);
        return system;
    }

    /// <summary>Fades particles in and out over their life, so big soft ones never pop.</summary>
    private static void FadeInOut(ParticleSystem system)
    {
        var colorOverLifetime = system.colorOverLifetime;
        colorOverLifetime.enabled = true;
        var gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) });
        colorOverLifetime.color = new ParticleSystem.MinMaxGradient(gradient);
    }

    private AudioSource MakeLoop(string name, AudioClip clip)
    {
        if (clip == null && !builtInSounds)
            return null;
        var holder = new GameObject(name) { hideFlags = HideFlags.DontSave };
        holder.transform.SetParent(effectsRoot, false);
        var source = holder.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        holder.AddComponent<AudioLowPassFilter>().cutoffFrequency = 22000f;
        GameAudio.SetLevel(source, 0f, AudioCategory.Ambient);
        return source;
    }

    /// <summary>
    /// A transparent particle material for the current render pipeline (URP's particle shader, else the Built-in
    /// pipeline's), or null when none can be found (then assign materials in the inspector).
    /// </summary>
    internal static Material MakeParticleMaterial(Texture2D texture, bool additive)
    {
        Shader shader = null;
        if (GraphicsSettings.currentRenderPipeline != null)
            shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (shader == null)
            shader = Shader.Find("Particles/Standard Unlit");
        if (shader == null)
            shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        if (shader == null)
            shader = Shader.Find("Sprites/Default");
        if (shader == null)
            return null;

        var material = new Material(shader) { name = "Weather Particles (runtime)", hideFlags = HideFlags.DontSave };
        if (texture != null)
        {
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        }
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        if (material.HasProperty("_TintColor")) material.SetColor("_TintColor", new Color(0.5f, 0.5f, 0.5f, 0.5f));

        // Transparent, not writing depth; alpha blended (or additive for glows).
        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", additive ? 2f : 0f);
        material.SetFloat("_Mode", additive ? 4f : 2f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.EnableKeyword(additive ? "_ALPHAPREMULTIPLY_ON" : "_ALPHABLEND_ON");
        material.renderQueue = (int)RenderQueue.Transparent;
        return material;
    }

    /// <summary>A soft vertical streak (rain drops, stretched along their motion).</summary>
    private static Texture2D MakeStreakTexture()
    {
        const int W = 8, H = 32;
        var texture = new Texture2D(W, H, TextureFormat.RGBA32, false) { name = "Weather Streak", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        var pixels = new Color32[W * H];
        for (int y = 0; y < H; y++)
        {
            float v = (y + 0.5f) / H;
            float along = Mathf.Sin(v * Mathf.PI);
            for (int x = 0; x < W; x++)
            {
                float u = ((x + 0.5f) / W - 0.5f) * 2f;
                float a = Mathf.Clamp01(1f - u * u) * along;
                pixels[y * W + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return texture;
    }

    /// <summary>A soft round dot (snow, hail, dust, mist, debris).</summary>
    private static Texture2D MakeDotTexture()
    {
        const int N = 32;
        var texture = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "Weather Dot", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        var pixels = new Color32[N * N];
        for (int y = 0; y < N; y++)
        {
            for (int x = 0; x < N; x++)
            {
                float dx = (x + 0.5f) / N * 2f - 1f, dy = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a * (3f - 2f * a);
                pixels[y * N + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }
}
