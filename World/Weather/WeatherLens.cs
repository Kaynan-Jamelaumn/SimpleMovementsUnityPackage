using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The weather on the glass of the player's camera: drops that run down, melting flakes, frost at the edges in the cold, sand, shimmering
/// heat, and the colours of the weather (SimpleMovementsWeatherLens.shader). Only in the player's own view, under the HUD, and only what the
/// camera is really exposed to: under a roof the glass dries, frost thaws. Drawn for the <see cref="WeatherView"/>.
/// </summary>
internal sealed class WeatherLens
{
    internal const string ShaderName = "Hidden/SimpleMovements/Weather Lens";
    /// <summary>The pass of the shader that bends the finished picture.</summary>
    private const int BendPass = 1;

    private static readonly int WaterId = Shader.PropertyToID("_Water"), EdgeId = Shader.PropertyToID("_Edge"), BlowId = Shader.PropertyToID("_Blow"), ClockId = Shader.PropertyToID("_Clock"),
        BrightId = Shader.PropertyToID("_Bright"), DarkId = Shader.PropertyToID("_Dark"), FrostColorId = Shader.PropertyToID("_FrostColor"), SandColorId = Shader.PropertyToID("_SandColor"),
        GradeId = Shader.PropertyToID("_Grade");

    /// <summary>What the lens needs to know every frame.</summary>
    internal struct Now
    {
        public WeatherState State;
        /// <summary>How much the camera is out in the weather (0-1).</summary>
        public float Exposure;
        /// <summary>The camera is under water: the glass is clean, and streaming wet when it comes out.</summary>
        public bool UnderWater;
        /// <summary>The wind with its gusts, and the camera's own right and up.</summary>
        public Vector3 Air, Right, Forward;
        /// <summary>How cold and how hot the player's body is (0 = comfortable, 1 = as bad as it gets).</summary>
        public float Freezing, Burning;
        public Color Light;
        public float Flash;
        /// <summary>The Weather System's Camera Effects (0 = none, 1 = as made).</summary>
        public float Strength;
    }

    // What is on the glass now; it comes quickly and goes slowly.
    internal float Drops, Running, Flakes, Frost, Sand, Heat, Flash;
    private float grey, cold, warm, clock, runClock;
    private bool wasUnder;
    private Vector2 blow = Vector2.right;
    private Color light = Color.white;

    private Material material;
    private Mesh screen;
    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    private bool shown;

    internal bool Shown => shown;

    internal void Tick(in Now now, float dt)
    {
        WeatherState s = now.State;
        float open = now.Exposure * now.Strength, up = now.Forward.y;
        clock = Mathf.Repeat(clock + dt, 3600f);
        // More hits the glass when one looks up into the rain, or against the wind.
        float against = Mathf.Clamp01(0.5f - 0.5f * Vector3.Dot(now.Air.normalized, now.Forward)) * Mathf.Clamp01(now.Air.magnitude / 14f);
        float hits = Mathf.Clamp01(0.62f + 0.75f * up + 0.35f * against);

        if (now.UnderWater)
        {
            Drops = Running = Flakes = Sand = 0f;
            wasUnder = true;
        }
        else if (wasUnder)
        {
            wasUnder = false;
            Drops = 0.85f * now.Strength;
            Running = now.Strength;
        }
        float rain = Mathf.Clamp01(Mathf.Max(s.Rain, 0.5f * s.Hail)) * hits * open;
        Toward(ref Drops, rain > 0.02f ? 0.25f + 0.75f * rain : 0f, 1.6f, 7f, dt);
        Toward(ref Running, Mathf.Clamp01((rain - 0.2f) * 1.35f), 3f, 5f, dt);
        // Running drops run faster in heavy rain.
        runClock = Mathf.Repeat(runClock + dt * (0.7f + 0.7f * rain), 3600f);
        Toward(ref Flakes, s.Snow * hits * open, 2f, 2.5f, dt);

        float blizzard = s.Snow * Mathf.Clamp01((s.WindSpeed - 9f) / 7f);
        float frosty = Mathf.Max(Mathf.Clamp01((-5f - s.Temperature) / 22f) * 0.75f, 0.85f * blizzard) * Mathf.Lerp(0.25f, 1f, now.Exposure);
        Toward(ref Frost, Mathf.Max(frosty, 0.95f * now.Freezing) * now.Strength, 9f, 12f, dt);
        Toward(ref Sand, s.Dust * open, 2.5f, 4f, dt);
        // The dance of hot air is motion on the screen, too.
        Toward(ref Heat, Mathf.Max(s.Heat * open, 0.8f * now.Burning * now.Strength) * GameSettings.MotionScale, 4f, 4f, dt);
        Flash = now.Flash * 0.1f * now.Strength * GameSettings.MotionScale;

        Toward(ref grey, Mathf.Clamp01(0.75f * s.Rain + 0.5f * s.Fog + 0.6f * s.Snow + 0.4f * s.Thunder) * now.Strength, 4f, 4f, dt);
        Toward(ref cold, Mathf.Clamp01(Mathf.Max(0.7f * s.Snow, Mathf.Max(0.45f * s.Rain, now.Freezing))) * now.Strength, 4f, 4f, dt);
        Toward(ref warm, Mathf.Clamp01(Mathf.Max(s.Dust, Mathf.Max(0.8f * s.Heat, now.Burning))) * now.Strength, 4f, 4f, dt);

        var across = new Vector2(Vector3.Dot(now.Air, now.Right), -Mathf.Max(0.5f, 0.08f * now.Air.magnitude));
        if (Mathf.Abs(across.x) < 2f)
            across.x = across.x < 0f ? -2f : 2f;
        blow = Vector2.Lerp(blow, across.normalized, 1f - Mathf.Exp(-dt * 1.5f));
        light = now.Light;
        shown = Mathf.Max(Drops, Mathf.Max(Running, Mathf.Max(Flakes, Mathf.Max(Frost, Mathf.Max(Sand, Mathf.Max(Heat, Flash * 8f)))))) > 0.01f || Mathf.Max(grey, Mathf.Max(cold, warm)) > 0.03f;
    }

    // Moves a value to where it belongs: seconds for all the way up, and down.
    private static void Toward(ref float value, float target, float rise, float fall, float dt) =>
        value = Mathf.MoveTowards(value, Mathf.Clamp01(target), dt / (target > value ? rise : fall));

    internal void Draw(Camera camera)
    {
        if (!shown || !GameSettings.IsMainView(camera) || camera.stereoEnabled || WeatherNoise.Picture == null)
            return;
        if (material == null)
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null || !shader.isSupported)
                return;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (screen == null)
            screen = UnderwaterView.Grid(1, 1);

        block.SetVector(WaterId, new Vector4(Drops, Running, Flakes, 1f));
        block.SetVector(EdgeId, new Vector4(Frost, Sand, Heat, Flash));
        block.SetVector(BlowId, blow);
        block.SetVector(ClockId, new Vector4(clock, runClock, 0f, 0f));
        block.SetVector(BrightId, WeatherView.Lit(new Color(0.9f, 0.93f, 0.97f), light, 1f));
        block.SetVector(DarkId, WeatherView.Lit(new Color(0.36f, 0.38f, 0.37f), light, 1f));
        block.SetVector(FrostColorId, WeatherView.Lit(new Color(0.93f, 0.965f, 1f), light * 1.6f, 1f));
        block.SetVector(SandColorId, WeatherView.Lit(new Color(0.76f, 0.6f, 0.4f), light, 1f));
        Color tint = Color.Lerp(Color.white, new Color(0.93f, 0.985f, 1.06f), cold) * Color.Lerp(Color.white, new Color(1.07f, 1f, 0.9f), warm);
        block.SetVector(GradeId, new Vector4(tint.r, tint.g, tint.b, 1f - 0.24f * grey));

        // Into the finished picture, where URP's render graph allows it; else over it.
        if (WaterUrp.Request(new WaterUrp.Job { Camera = camera, Material = material, Settings = block, Screen = screen, Wobble = true, PicturePass = BendPass }))
            return;
        Vector3 eye = camera.transform.position;
        Graphics.RenderMesh(new RenderParams(material)
        {
            camera = camera,
            matProps = block,
            worldBounds = new Bounds(eye, Vector3.one * 20f),
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
        }, screen, 0, Matrix4x4.Translate(eye));
    }

    internal void Delete()
    {
        WeatherView.Destroy(material);
        WeatherView.Destroy(screen);
        material = null;
        screen = null;
        shown = false;
    }
}
