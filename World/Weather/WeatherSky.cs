using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The sky of the weather over the scene's own skybox: clouds, a closed dark ceiling in a storm, lightning inside them, and the haze of rain,
/// fog, snow and sand up to the horizon (SimpleMovementsWeatherSky.shader). Drawn by the <see cref="WeatherView"/> for the same cameras.
/// </summary>
internal sealed class WeatherSky
{
    internal const string ShaderName = "Hidden/SimpleMovements/Weather Sky";

    private static readonly int CloudsId = Shader.PropertyToID("_Clouds"), DriftId = Shader.PropertyToID("_Drift"), LightId = Shader.PropertyToID("_CloudLight"),
        DarkId = Shader.PropertyToID("_CloudDark"), GlowId = Shader.PropertyToID("_SunGlow"), SunId = Shader.PropertyToID("_SunDirection"), HazeId = Shader.PropertyToID("_Haze"),
        HazeHeightId = Shader.PropertyToID("_HazeHeight"), FlashId = Shader.PropertyToID("_Flash");

    /// <summary>What the sky needs to know every frame. Colours are linear, with the light in them.</summary>
    internal struct Now
    {
        /// <summary>How much of the sky is covered (0-1), and how dark the clouds are (0-1).</summary>
        public float Cover, Storm;
        public Vector3 Air;
        public Color CloudLight, CloudDark, SunGlow;
        public Vector3 ToSun;
        /// <summary>Fog density the weather adds (exponential squared), and how high it reaches (m).</summary>
        public float HazeDensity, HazeHeight;
        /// <summary>Where the last lightning was, seen from the camera, and how bright it is right now.</summary>
        public Vector3 Flash;
        public float FlashLight;
    }

    private Material material;
    private Mesh ball;
    private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
    private Vector2 slow, quick;
    private bool shown;
    private float hazeDensity;

    internal bool Shown => shown;

    internal void Tick(in Now now, float dt)
    {
        shown = now.Cover > 0.02f || now.HazeDensity > 1e-5f || now.FlashLight > 0.01f;
        // The wind up there: stronger, and the frayed edges are carried along a little faster. The picture repeats, so whole numbers can go.
        Vector2 wind = new Vector2(now.Air.x, now.Air.z) * 1.3f + new Vector2(1.5f, 0.7f);
        slow -= wind * (dt * 0.00015f);
        quick -= wind * (dt * 0.00125f);
        slow = new Vector2(Mathf.Repeat(slow.x, 10f), Mathf.Repeat(slow.y, 10f)); // 1.9 times as far is a whole number then, too
        quick = new Vector2(Mathf.Repeat(quick.x, 1f), Mathf.Repeat(quick.y, 1f));
        if (!shown)
            return;
        float detail = GameSettings.WeatherQuality == 0 ? 0f : 1f;
        block.SetVector(CloudsId, new Vector4(now.Cover, now.Storm, detail, 1f - 0.75f * now.Storm));
        block.SetVector(DriftId, new Vector4(slow.x, slow.y, quick.x, quick.y));
        block.SetVector(LightId, now.CloudLight);
        block.SetVector(DarkId, now.CloudDark);
        block.SetVector(GlowId, now.SunGlow);
        block.SetVector(SunId, now.ToSun);
        hazeDensity = now.HazeDensity;
        block.SetFloat(HazeHeightId, now.HazeHeight);
        block.SetVector(FlashId, new Vector4(now.Flash.x, now.Flash.y, now.Flash.z, now.FlashLight));
    }

    internal void Draw(Camera camera)
    {
        if (!shown || WeatherNoise.Picture == null)
            return;
        if (material == null)
        {
            Shader shader = Shader.Find(ShaderName);
            if (shader == null || !shader.isSupported)
                return;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (ball == null)
            ball = Ball(32, 16);
        // The fog as it is now: others may have tinted it after the weather did (the city's cycle before a jump).
        Color fog = RenderSettings.fogColor.linear;
        block.SetVector(HazeId, new Vector4(fog.r, fog.g, fog.b, hazeDensity));
        Vector3 eye = camera.transform.position;
        Graphics.RenderMesh(new RenderParams(material)
        {
            camera = camera,
            matProps = block,
            worldBounds = new Bounds(eye, Vector3.one * 100f),
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
        }, ball, 0, Matrix4x4.identity);
    }

    internal void Delete()
    {
        WeatherView.Destroy(material);
        WeatherView.Destroy(ball);
        material = null;
        ball = null;
        shown = false;
    }

    private static Mesh Ball(int around, int up)
    {
        var points = new List<Vector3>((around + 1) * (up + 1));
        var triangles = new List<int>(around * up * 6);
        for (int y = 0; y <= up; y++)
            for (int x = 0; x <= around; x++)
            {
                float a = x * Mathf.PI * 2f / around, b = Mathf.PI * (y / (float)up - 0.5f);
                points.Add(new Vector3(Mathf.Cos(a) * Mathf.Cos(b), Mathf.Sin(b), Mathf.Sin(a) * Mathf.Cos(b)));
            }
        for (int y = 0; y < up; y++)
            for (int x = 0; x < around; x++)
            {
                int i = y * (around + 1) + x, j = i + around + 1;
                triangles.AddRange(new[] { i, j, i + 1, i + 1, j, j + 1 });
            }
        var mesh = new Mesh { name = "Weather Sky", hideFlags = HideFlags.HideAndDontSave };
        mesh.SetVertices(points);
        mesh.SetTriangles(triangles, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100f);
        return mesh;
    }
}
