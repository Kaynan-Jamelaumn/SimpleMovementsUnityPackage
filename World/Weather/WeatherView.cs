using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Draws the weather around the cameras of this machine: rain with its splashes, snow, hail that bounces, sand, mist, snow whirled up by
/// the wind, flying leaves and (from the storms) lightning and tornadoes. The <see cref="WeatherSystem"/> tells it once a frame how the
/// weather is (<see cref="Tick"/>); the pieces themselves are placed and moved by the graphics card (SimpleMovementsWeather.shader), so
/// ten thousand drops cost the game a few dozen numbers a frame. Nothing to set up. Needs the Universal Render Pipeline; without it the
/// Weather System falls back to particle systems.
/// </summary>
internal sealed class WeatherView
{
    internal const string ShaderName = "Hidden/SimpleMovements/Weather";
    /// <summary>Pieces in the mesh, the most one layer can show.</summary>
    internal const int Most = 16384;

    // The kinds of SimpleMovementsWeatherPieces.hlsl.
    internal const int Rain = 0, Splash = 1, Snow = 2, Hail = 3, Curtain = 4, Cloud = 5, Leaf = 6, Stream = 7, Bolt = 8, Funnel = 9, Whirl = 10, Skirt = 11, Bit = 12;

    private static readonly int BoxMinId = Shader.PropertyToID("_BoxMin"), BoxId = Shader.PropertyToID("_Box"), PhaseId = Shader.PropertyToID("_Phase"),
        ExtraId = Shader.PropertyToID("_Extra"), VelocityId = Shader.PropertyToID("_Velocity"), PassingId = Shader.PropertyToID("_Passing"),
        SizeId = Shader.PropertyToID("_Size"), FadeId = Shader.PropertyToID("_Fade"), ColorAId = Shader.PropertyToID("_ColorA"), ColorBId = Shader.PropertyToID("_ColorB");

    /// <summary>One kind of piece in one box around the camera.</summary>
    internal sealed class Layer
    {
        public string Name;
        public int Kind;
        /// <summary>Pieces with the player's Weather Effects on High, and how many of them are left on Medium and Low (0-1).</summary>
        public int Count;
        public float Medium = 0.6f, Low = 0.3f;
        public Vector3 Box;
        /// <summary>How far the box lies in front of the camera (1 = half its width), and above it (m).</summary>
        public float Ahead, Above;
        public Vector4 Size, Fade;

        // Now:
        public float Amount;
        public Vector3 Velocity;
        public float Wild;
        public Color A, B;
        public double MovedX, MovedY, MovedZ;
        public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();

        public void Move(Vector3 velocity, float dt)
        {
            Velocity = velocity;
            // Kept inside eight boxes: some pieces move eighths faster, and must not jump when it starts again.
            MovedX = Wrap(MovedX + velocity.x * (double)dt, Box.x * 8.0);
            MovedY = Wrap(MovedY + velocity.y * (double)dt, Box.y * 8.0);
            MovedZ = Wrap(MovedZ + velocity.z * (double)dt, Box.z * 8.0);
        }
    }

    /// <summary>What the view needs to know every frame.</summary>
    internal struct Now
    {
        public WeatherState State;
        /// <summary>The wind with its gusts (m/s).</summary>
        public Vector3 Air;
        /// <summary>The light in the air, linear: sky, sun and lightning.</summary>
        public Color Light;
        /// <summary>How green the land is (0 = bare or white, 1 = woods and meadows): whether there are leaves to blow about.</summary>
        public float Leaves;
        /// <summary>Snow on the ground (0-1): strong wind takes it up.</summary>
        public float SnowCover;
        /// <summary>How much sky there is around the camera (0-1): no far curtains deep inside a cave.</summary>
        public float OpenAround;
        /// <summary>0 = nothing, 1 = as made; from the Weather System's Max Particles.</summary>
        public float Density;
        /// <summary>Drawn by particle systems instead, because the Weather System has materials of its own for them.</summary>
        public bool OwnRain, OwnSnow, OwnDust;
    }

    private readonly Layer[] layers;
    private readonly Layer dropsNear, drops, rainCurtain, splashes, flakesNear, flakes, snowCurtain, stones, grainsNear, grains, dust, dustStreams, whirledSnow, snowStreams, mist, leaves;

    private Material material;
    private Mesh pieces;
    private int[] parts; // pieces in each part of the mesh
    private double time;
    private Vector3 cameraAt, cameraSpeed;
    private Camera watched;
    private bool listening;

    /// <summary>Clouds and haze over the scene's skybox.</summary>
    internal readonly WeatherSky Sky = new WeatherSky();

    /// <summary>What the weather leaves on the glass of the player's camera.</summary>
    internal readonly WeatherLens Lens = new WeatherLens();

    /// <summary>Lightning and tornadoes add what they draw here, for every camera.</summary>
    internal readonly List<Action<Camera, Material>> Extras = new List<Action<Camera, Material>>();

    internal WeatherView()
    {
        layers = new[]
        {
            // Close by, few and clear; then the bulk; far away whole patches of rain on one square.
            dropsNear = new Layer { Name = "Drops close by", Kind = Rain, Count = 1700, Medium = 0.8f, Low = 0.5f, Box = new Vector3(12f, 8f, 12f), Ahead = 0.4f, Above = 0.5f, Size = new Vector4(0.004f, 1f / 34f, 1f, 0f), Fade = new Vector4(0.35f, 1.3f, 5f, 0f) },
            drops = new Layer { Name = "Drops", Kind = Rain, Count = 12288, Box = new Vector3(38f, 20f, 38f), Ahead = 0.45f, Above = 3f, Size = new Vector4(0.012f, 1f / 19f, 1f, 0f), Fade = new Vector4(2f, 5f, 5f, 0f) },
            rainCurtain = new Layer { Name = "Far rain", Kind = Curtain, Count = 1100, Medium = 0.7f, Low = 0.35f, Box = new Vector3(120f, 34f, 120f), Ahead = 0.35f, Above = 6f, Size = new Vector4(8f, 13f, 6f, 0f), Fade = new Vector4(13f, 25f, 4f, 0f) },
            splashes = new Layer { Name = "Splashes", Kind = Splash, Count = 3400, Medium = 0.6f, Low = 0.25f, Box = new Vector3(26f, 10f, 26f), Ahead = 0.4f, Size = new Vector4(0.045f, 0.3f, 1.1f, 0f), Fade = new Vector4(0.4f, 1.2f, 4f, 0f) },

            flakesNear = new Layer { Name = "Flakes close by", Kind = Snow, Count = 1500, Medium = 0.8f, Low = 0.5f, Box = new Vector3(11f, 8f, 11f), Ahead = 0.4f, Above = 0.5f, Size = new Vector4(0.0085f, 1f / 45f, 1f, 0.12f), Fade = new Vector4(0.3f, 1.4f, 5f, 0f) },
            flakes = new Layer { Name = "Flakes", Kind = Snow, Count = 12288, Box = new Vector3(42f, 22f, 42f), Ahead = 0.45f, Above = 3f, Size = new Vector4(0.02f, 1f / 45f, 1f, 0.3f), Fade = new Vector4(2f, 5f, 5f, 0f) },
            snowCurtain = new Layer { Name = "Far snow", Kind = Curtain, Count = 900, Medium = 0.7f, Low = 0.35f, Box = new Vector3(120f, 34f, 120f), Ahead = 0.35f, Above = 6f, Size = new Vector4(10f, 10f, 7f, 1f), Fade = new Vector4(13f, 25f, 4f, 0f) },

            stones = new Layer { Name = "Hailstones", Kind = Hail, Count = 2600, Medium = 0.7f, Low = 0.4f, Box = new Vector3(32f, 18f, 32f), Ahead = 0.4f, Above = 2f, Size = new Vector4(0.013f, 17f, 1.2f, 17f), Fade = new Vector4(0.4f, 1f, 5f, 0f) },

            grainsNear = new Layer { Name = "Sand close by", Kind = Rain, Count = 3200, Medium = 0.7f, Low = 0.4f, Box = new Vector3(13f, 7f, 13f), Ahead = 0.35f, Size = new Vector4(0.0035f, 1f / 50f, 0.9f, 0f), Fade = new Vector4(0.3f, 1f, 5f, 0f) },
            grains = new Layer { Name = "Sand", Kind = Rain, Count = 7000, Medium = 0.55f, Low = 0.25f, Box = new Vector3(42f, 13f, 42f), Ahead = 0.4f, Above = 2f, Size = new Vector4(0.010f, 1f / 40f, 0.9f, 0f), Fade = new Vector4(2f, 4f, 5f, 0f) },
            dust = new Layer { Name = "Clouds of sand", Kind = Cloud, Count = 420, Medium = 0.65f, Low = 0.4f, Box = new Vector3(120f, 24f, 120f), Ahead = 0.3f, Above = 4f, Size = new Vector4(9f, 0.6f, 0.3f, 0f), Fade = new Vector4(3f, 9f, 4f, 3f) },
            dustStreams = new Layer { Name = "Sand along the ground", Kind = Stream, Count = 900, Medium = 0.6f, Low = 0.3f, Box = new Vector3(54f, 10f, 54f), Ahead = 0.3f, Size = new Vector4(7f, 1.2f, 9f, 0.1f), Fade = new Vector4(0.8f, 2.5f, 4f, 0f) },

            whirledSnow = new Layer { Name = "Whirled up snow", Kind = Cloud, Count = 300, Medium = 0.65f, Low = 0.4f, Box = new Vector3(110f, 20f, 110f), Ahead = 0.3f, Above = 3f, Size = new Vector4(8f, 0.55f, 0.32f, 0f), Fade = new Vector4(3f, 9f, 4f, 3f) },
            snowStreams = new Layer { Name = "Snow along the ground", Kind = Stream, Count = 900, Medium = 0.6f, Low = 0.3f, Box = new Vector3(54f, 10f, 54f), Ahead = 0.3f, Size = new Vector4(7f, 1.2f, 9f, 0.1f), Fade = new Vector4(0.8f, 2.5f, 4f, 0f) },

            mist = new Layer { Name = "Mist", Kind = Cloud, Count = 150, Medium = 0.7f, Low = 0.45f, Box = new Vector3(58f, 10f, 58f), Ahead = 0.1f, Size = new Vector4(8f, 0.3f, 0.26f, 1f), Fade = new Vector4(1.5f, 6f, 3f, 1.6f) },
            leaves = new Layer { Name = "Leaves", Kind = Leaf, Count = 420, Medium = 0.7f, Low = 0.4f, Box = new Vector3(40f, 11f, 40f), Ahead = 0.4f, Above = 2.5f, Size = new Vector4(0.05f, 0f, 1.2f, 0f), Fade = new Vector4(0.6f, 1.5f, 5f, 0f) },
        };
    }

    internal IReadOnlyList<Layer> Layers => layers;

    /// <summary>Can this machine draw the weather this way (the shader is there and made for the render pipeline in use)?</summary>
    internal static bool Possible
    {
        get
        {
            Shader shader = Shader.Find(ShaderName);
            return shader != null && shader.isSupported;
        }
    }

    // ------------------------------------------------------------------ once a frame

    private static readonly Color RainColor = new Color(0.86f, 0.91f, 0.97f), SnowColor = new Color(0.94f, 0.96f, 1f), IceColor = new Color(0.86f, 0.93f, 1f),
        SandColor = new Color(0.8f, 0.63f, 0.42f), SandDark = new Color(0.52f, 0.38f, 0.24f), MistColor = new Color(0.86f, 0.89f, 0.93f), MistDark = new Color(0.66f, 0.71f, 0.77f),
        SnowDark = new Color(0.7f, 0.76f, 0.84f), LeafGreen = new Color(0.45f, 0.52f, 0.2f), LeafBrown = new Color(0.68f, 0.43f, 0.18f);

    internal void Tick(in Now now, Camera main, float dt)
    {
        time = Wrap(time + dt, 36000.0);
        Watch(main, dt);

        WeatherState s = now.State;
        Vector3 air = now.Air;
        float speed = new Vector2(air.x, air.z).magnitude;
        float density = Mathf.Clamp(now.Density, 0.05f, 2f), around = Mathf.Clamp01(now.OpenAround);

        // Rain is thick quickly, and gets denser and longer from there.
        float rain = now.OwnRain ? 0f : Share(s.Rain, 0.7f);
        Vector3 fall = new Vector3(air.x * 0.75f, -Mathf.Lerp(7.5f, 9.5f, s.Rain), air.z * 0.75f);
        Set(dropsNear, rain, density, fall, RainColor, now.Light, 0.5f, dt);
        Set(drops, rain, density, fall, RainColor, now.Light, 0.46f, dt);
        Set(rainCurtain, rain * around, density, fall, RainColor, now.Light, Mathf.Lerp(0.18f, 0.46f, s.Rain), dt);
        Set(splashes, rain, density, fall, RainColor, now.Light, 0.8f, dt);

        // Flakes shine: light reaches them from all sides, and the sky behind them is grey.
        Color bright = now.Light * 1.75f;
        float snow = now.OwnSnow ? 0f : Share(s.Snow, 0.75f), storm = Mathf.Clamp01((speed - 8f) / 8f);
        Vector3 sink = new Vector3(air.x * 0.85f, -Mathf.Lerp(1.1f, 2.4f, storm), air.z * 0.85f);
        Set(flakesNear, snow, density, sink, SnowColor, bright, 0.9f, dt);
        Set(flakes, snow, density, sink, SnowColor, bright, 0.88f, dt);
        Set(snowCurtain, snow * around, density, sink, SnowColor, bright, Mathf.Lerp(0.3f, 0.65f, s.Snow), dt);

        float hail = now.OwnSnow ? 0f : Share(s.Hail, 0.8f);
        Set(stones, hail, density, new Vector3(air.x * 0.3f, -17f, air.z * 0.3f), IceColor, now.Light * 1.4f, 0.95f, dt);

        float sand = now.OwnDust ? 0f : s.Dust;
        Vector3 blown = new Vector3(air.x * 1.05f, -0.6f, air.z * 1.05f);
        grainsNear.Wild = 0.05f;
        grains.Wild = 0.25f;
        Set(grainsNear, Share(sand, 0.8f), density, blown, SandColor, now.Light * 1.5f, 0.6f, dt);
        Set(grains, Share(sand, 0.8f), density, blown, SandColor, now.Light * 1.45f, 0.5f, dt);
        Set(dust, Share(sand, 0.6f) * around, density, blown * 0.8f, SandColor, now.Light, Mathf.Lerp(0.25f, 0.62f, sand), dt, SandDark);
        // Sand runs along the ground before a storm is there, and wherever it is dry and windy.
        float dry = now.OwnDust ? 0f : Mathf.Clamp01((speed - 8f) / 8f) * Mathf.Clamp01((0.32f - s.Humidity) / 0.15f) * (1f - now.SnowCover);
        Set(dustStreams, Mathf.Max(Share(sand, 0.6f), 0.6f * dry), density, blown * 0.75f, SandColor, now.Light, 0.5f, dt);

        // A blizzard: the snow that lies there is taken up again.
        float whirled = now.OwnSnow ? 0f : storm * Mathf.Clamp01(s.Snow * 1.4f);
        Set(whirledSnow, whirled * around, density, new Vector3(air.x * 0.8f, -0.3f, air.z * 0.8f), SnowColor, now.Light * 1.5f, 0.42f, dt, SnowDark);
        Set(snowStreams, now.OwnSnow ? 0f : storm * Mathf.Max(Mathf.Clamp01(s.Snow * 1.4f), Mathf.Clamp01(now.SnowCover * 1.5f)), density, new Vector3(air.x * 0.75f, 0f, air.z * 0.75f), SnowColor, now.Light * 1.5f, 0.55f, dt);

        float low = now.OwnDust ? 0f : Mathf.Clamp01(Mathf.Max(s.Mist, 0.55f * s.Fog));
        Set(mist, low > 0.02f ? 0.35f + 0.65f * low : 0f, density, new Vector3(air.x * 0.25f, 0f, air.z * 0.25f), MistColor, now.Light, 0.3f * low, dt, MistDark);

        // Leaves in strong wind, where there are any.
        float gusty = now.OwnDust ? 0f : Mathf.Clamp01((speed - 7f) / 11f) * now.Leaves * (1f - Mathf.Clamp01(now.SnowCover * 1.5f)) * (1f - Mathf.Clamp01(s.Snow * 2f));
        leaves.Wild = 0.5f + 0.05f * speed;
        Set(leaves, gusty, density, new Vector3(air.x * 0.72f, -0.5f, air.z * 0.72f), LeafGreen, now.Light, 1f, dt, LeafBrown);

        Listen(true);
    }

    private static float Share(float amount, float power) => amount <= 0.012f ? 0f : Mathf.Pow(Mathf.Clamp01(amount), power);

    private static void Set(Layer layer, float amount, float density, Vector3 velocity, Color color, Color light, float covers, float dt, Color? other = null)
    {
        int quality = GameSettings.WeatherQuality;
        layer.Amount = amount * density * (quality >= 2 ? 1f : quality == 1 ? layer.Medium : layer.Low);
        layer.Move(velocity, dt);
        layer.A = Lit(color, light, covers);
        layer.B = Lit(other ?? color, light, covers);
    }

    /// <summary>A colour in the light that is there, as the shader wants it (not converted again).</summary>
    internal static Color Lit(Color color, Color light, float covers)
    {
        Color c = QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;
        return new Color(c.r * light.r, c.g * light.g, c.b * light.b, covers);
    }

    private static double Wrap(double value, double size) => size > 0.0 ? value - Math.Floor(value / size) * size : 0.0;

    private void Watch(Camera main, float dt)
    {
        if (main == null)
            return;
        Vector3 at = main.transform.position;
        if (watched != main || dt <= 1e-5f)
            cameraSpeed = Vector3.zero;
        else
        {
            Vector3 speed = (at - cameraAt) / dt;
            // Faster than anything that runs or rides: it was put somewhere else.
            if (speed.sqrMagnitude > 45f * 45f)
                speed = Vector3.zero;
            cameraSpeed = Vector3.Lerp(cameraSpeed, Vector3.ClampMagnitude(speed, 16f), 1f - Mathf.Exp(-10f * dt));
        }
        watched = main;
        cameraAt = at;
    }

    // ------------------------------------------------------------------ for every camera

    private void Listen(bool on)
    {
        if (on == listening)
            return;
        listening = on;
        RenderPipelineManager.beginCameraRendering -= Draw;
        if (on)
            RenderPipelineManager.beginCameraRendering += Draw;
    }

    private void Draw(ScriptableRenderContext context, Camera camera)
    {
        if (Wanted(camera) && Prepare())
            DrawFor(camera);
    }

    /// <summary>The cameras that show the world on the screen, and the Scene view with its Fog switch on.</summary>
    internal static bool Wanted(Camera camera)
    {
        if (camera.cameraType == CameraType.Game)
            return camera.targetTexture == null && !WaterPipeline.IsOverlay(camera);
#if UNITY_EDITOR
        if (camera.cameraType == CameraType.SceneView)
            foreach (object o in UnityEditor.SceneView.sceneViews)
                if (o is UnityEditor.SceneView view && view.camera == camera)
                    return view.sceneViewState.fogEnabled;
#endif
        return false;
    }

    private bool Prepare()
    {
        if (material == null)
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null)
                return false;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (pieces == null)
            pieces = Pieces(out parts);
        return true;
    }

    private void DrawFor(Camera camera)
    {
        Transform t = camera.transform;
        Vector3 eye = t.position, ahead = t.forward;
        ahead.y = 0f;
        ahead = ahead.sqrMagnitude > 1e-4f ? ahead.normalized : Vector3.zero;
        bool noise = WeatherNoise.Picture != null;
        Sky.Draw(camera);
        foreach (Layer layer in layers)
        {
            float shown = layer.Count * layer.Amount;
            if (shown < 1f || !noise && (layer.Kind == Curtain || layer.Kind == Cloud || layer.Kind == Stream))
                continue;
            Vector3 corner = eye + ahead * (layer.Ahead * layer.Box.x * 0.5f) + Vector3.up * layer.Above - layer.Box * 0.5f;
            var phase = new Vector4(Phase(layer.MovedX, corner.x, layer.Box.x), Phase(layer.MovedY, corner.y, layer.Box.y), Phase(layer.MovedZ, corner.z, layer.Box.z), (float)time);
            if (layer.Kind == Splash || layer.Kind == Hail)
            {
                // These stay over the place where they land.
                phase.x = Phase(0.0, corner.x, layer.Box.x);
                phase.z = Phase(0.0, corner.z, layer.Box.z);
            }
            MaterialPropertyBlock block = layer.Block;
            block.SetVector(PhaseId, phase);
            block.SetVector(ExtraId, new Vector4((float)(layer.MovedX / (8.0 * layer.Box.x)), (float)(layer.MovedY / (8.0 * layer.Box.y)), (float)(layer.MovedZ / (8.0 * layer.Box.z)), 0f));
            block.SetVector(VelocityId, new Vector4(layer.Velocity.x, layer.Velocity.y, layer.Velocity.z, layer.Wild));
            block.SetVector(PassingId, camera == watched ? cameraSpeed : Vector3.zero);
            block.SetVector(SizeId, layer.Size);
            block.SetVector(FadeId, layer.Fade);
            block.SetVector(ColorAId, layer.A);
            block.SetVector(ColorBId, layer.B);
            Submit(camera, block, layer.Kind, corner, layer.Box, Mathf.Min(shown, Most), new Bounds(corner + layer.Box * 0.5f, layer.Box * 1.2f));
        }
        for (int i = 0; i < Extras.Count; i++)
            Extras[i](camera, material);
        Lens.Draw(camera);
    }

    // Where a piece with the place 0 is in the box now, as a share of it.
    private static float Phase(double moved, double corner, double box) => (float)Wrap((moved - corner) / box, 1.0);

    /// <summary>Draws <paramref name="shown"/> pieces of a kind (the block has everything else).</summary>
    internal void Submit(Camera camera, MaterialPropertyBlock block, int kind, Vector3 corner, Vector4 box, float shown, Bounds bounds)
    {
        if (!Prepare())
            return;
        int part = parts.Length - 1;
        while (part > 0 && parts[part] < shown)
            part--;
        block.SetVector(BoxMinId, new Vector4(corner.x, corner.y, corner.z, kind));
        block.SetVector(BoxId, new Vector4(box.x, box.y, box.z, shown / Most));
        Graphics.RenderMesh(Parameters(camera, block, bounds), pieces, part, Matrix4x4.identity);
    }

    /// <summary>Draws a mesh of its own (lightning, the funnel) with the weather's shader.</summary>
    internal void Submit(Camera camera, MaterialPropertyBlock block, int kind, Vector3 origin, Vector4 box, Mesh mesh, Bounds bounds)
    {
        if (!Prepare() || mesh == null)
            return;
        block.SetVector(BoxMinId, new Vector4(origin.x, origin.y, origin.z, kind));
        block.SetVector(BoxId, box);
        Graphics.RenderMesh(Parameters(camera, block, bounds), mesh, 0, Matrix4x4.identity);
    }

    private RenderParams Parameters(Camera camera, MaterialPropertyBlock block, Bounds bounds) => new RenderParams(material)
    {
        camera = camera,
        matProps = block,
        worldBounds = bounds,
        shadowCastingMode = ShadowCastingMode.Off,
        receiveShadows = false,
    };

    /// <summary>Seconds, as the shader's pieces count them.</summary>
    internal float Time => (float)time;

    internal void Delete()
    {
        Listen(false);
        Extras.Clear();
        Sky.Delete();
        Lens.Delete();
        Destroy(material);
        Destroy(pieces);
        material = null;
        pieces = null;
    }

    internal static void Destroy(UnityEngine.Object made)
    {
        if (made == null)
            return;
        if (Application.isPlaying)
            UnityEngine.Object.Destroy(made);
        else
            UnityEngine.Object.DestroyImmediate(made);
    }

    // One square for every piece, all corners at its random place: the shader puts them where they belong. The parts of the mesh are
    // the first 16384, 12288, 8192... squares, so what is not there does not cost anything either.
    internal static Mesh Pieces(out int[] parts)
    {
        var random = new System.Random(3);
        var places = new Vector3[Most * 4];
        var corners = new Vector4[Most * 4];
        var triangles = new int[Most * 6];
        for (int i = 0; i < Most; i++)
        {
            var place = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
            float own = (float)random.NextDouble(), number = (i + 0.5f) / Most;
            for (int c = 0; c < 4; c++)
            {
                places[i * 4 + c] = place;
                corners[i * 4 + c] = new Vector4((c & 1) * 2 - 1, (c >> 1) * 2 - 1, number, own);
            }
            int t = i * 6, v = i * 4;
            triangles[t] = v;
            triangles[t + 1] = v + 2;
            triangles[t + 2] = v + 1;
            triangles[t + 3] = v + 1;
            triangles[t + 4] = v + 2;
            triangles[t + 5] = v + 3;
        }
        var counts = new List<int>();
        for (int n = Most; n >= 128; n /= 2)
        {
            counts.Add(n);
            if (n > 256)
                counts.Add(n / 4 * 3);
        }
        parts = counts.ToArray();
        var mesh = new Mesh { name = "Weather Pieces", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32, vertices = places };
        mesh.SetUVs(0, corners);
        mesh.subMeshCount = parts.Length;
        mesh.SetIndexBufferParams(triangles.Length, IndexFormat.UInt32);
        mesh.SetIndexBufferData(triangles, 0, 0, triangles.Length);
        for (int p = 0; p < parts.Length; p++)
            mesh.SetSubMesh(p, new SubMeshDescriptor(0, parts[p] * 6), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
        mesh.UploadMeshData(true);
        return mesh;
    }
}
