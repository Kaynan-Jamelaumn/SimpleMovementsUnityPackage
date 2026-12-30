using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>The water around a camera, for <see cref="UnderwaterView"/>.</summary>
internal struct WaterView
{
    /// <summary>The shader of the view below the surface.</summary>
    public Shader Shader;
    public Material Look;
    public WaterWaves.Settings Waves;
    /// <summary>Wave size of this water (0-1), and how much of its waves is left here (1 = all, 0 = calm: where another water begins).</summary>
    public float Size, Share;
    /// <summary>Metres between the points of the surface close to the camera.</summary>
    public float NearCell;
    /// <summary>World height of the still water, its depth here, and the world height of the deepest point of the bottom.</summary>
    public float Level, Depth, Deepest;
    /// <summary>Its place in the <see cref="WaterWaveTable"/>, and the layer to draw in.</summary>
    public int Slot, Layer;
}

/// <summary>Knows the water around a camera: a <see cref="WaterBasin"/>, or the generated terrain (<see cref="GeneratedWater"/>).</summary>
internal interface IWaterView
{
    /// <summary>The water that is over or under this place; false = none, or none that can be looked at from below.</summary>
    bool TryGetView(Vector3 eye, out WaterView water);
}

/// <summary>
/// The view below the surface of a <see cref="WaterBasin"/> and of the generated terrain's water: draws the "Underwater" shader over the picture of
/// every camera that is in the water, with the settings of the water's own material. Nothing to set up, and no cost while no camera is in water.
/// Beams at half the size, specks, bubbles and the wobble need URP's render graph: <see cref="WaterUrp"/> adds them.
/// </summary>
internal static class UnderwaterView
{
    private static readonly int LightBeams = Shader.PropertyToID("_LightBeams"), Wobble = Shader.PropertyToID("_UnderwaterWobble"),
        Specks = Shader.PropertyToID("_Specks"), Bubbles = Shader.PropertyToID("_Bubbles");
    private static readonly int[] Numbers =
    {
        Shader.PropertyToID("_UnderwaterRange"), Shader.PropertyToID("_WaveHeight"), Shader.PropertyToID("_WaveSpeed"), Shader.PropertyToID("_WaveSharpness"),
        Shader.PropertyToID("_WaveDirection"), Shader.PropertyToID("_DriftSpeed"), Shader.PropertyToID("_CausticsSize"), Shader.PropertyToID("_CausticsStrength"),
        Shader.PropertyToID("_CausticsDepth"), LightBeams, Shader.PropertyToID("_BeamShadows"),
        Shader.PropertyToID("_DepthLight"), Wobble, Specks, Bubbles,
    };
    private static readonly int ShallowColor = Shader.PropertyToID("_ShallowColor"), UnderwaterColor = Shader.PropertyToID("_UnderwaterColor"),
        CausticsMap = Shader.PropertyToID("_CausticsMap"), WaveChaos = Shader.PropertyToID("_WaveChaos"), Water = Shader.PropertyToID("_Water"), Waves = Shader.PropertyToID("_Waves"),
        Less = Shader.PropertyToID("_SMWaterLess"), BeamsSize = Shader.PropertyToID("_SMUnderwaterBeamsSize");

    private static readonly List<IWaterView> waters = new List<IWaterView>();
    private static Material material;
    private static Mesh screen, specks;
    private static MaterialPropertyBlock block;

    /// <summary>Starts or stops looking for cameras in this water.</summary>
    internal static void Listen(IWaterView water, bool on)
    {
        if (on == waters.Contains(water))
            return;
        if (on)
        {
            waters.Add(water);
            if (waters.Count == 1)
                RenderPipelineManager.beginCameraRendering += Draw;
            return;
        }
        waters.Remove(water);
        if (waters.Count == 0)
        {
            RenderPipelineManager.beginCameraRendering -= Draw;
            Delete(material);
            Delete(screen);
            Delete(specks);
        }
    }

    private static void Delete(Object made)
    {
        if (made == null)
            return;
        if (Application.isPlaying)
            Object.Destroy(made);
        else
            Object.DestroyImmediate(made);
    }

    private static void Draw(ScriptableRenderContext context, Camera camera)
    {
        if (!Wanted(camera))
            return;
        Vector3 eye = camera.transform.position;
        for (int i = 0; i < waters.Count; i++)
        {
            if (!waters[i].TryGetView(eye, out WaterView water))
                continue;
            // The glass of the camera reaches a little lower than the camera itself.
            float glass = camera.nearClipPlane * (1.2f + Mathf.Tan(Mathf.Clamp(camera.fieldOfView, 1f, 150f) * 0.5f * Mathf.Deg2Rad));
            if (eye.y > water.Level + WaterWaves.Highest(water.Waves, water.Size) + water.Waves.Swell + glass || eye.y < water.Level - water.Depth - 2f)
                continue;
            if (!WaterPipeline.IsOverlay(camera)) // the picture under it has the water already
                Draw(camera, eye, water);
            return;
        }
    }

    private static bool Wanted(Camera camera)
    {
        if (camera.cameraType == CameraType.Game)
            return true;
        #if UNITY_EDITOR
        // In the Scene view with its Fog switch: off to work under water without the haze.
        if (camera.cameraType == CameraType.SceneView)
            foreach (object o in UnityEditor.SceneView.sceneViews)
                if (o is UnityEditor.SceneView view && view.camera == camera)
                    return view.sceneViewState.fogEnabled;
        #endif
        return false;
    }

    private static void Draw(Camera camera, Vector3 eye, in WaterView water)
    {
        if (material == null || material.shader != water.Shader)
        {
            Delete(material);
            material = new Material(water.Shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (screen == null)
            screen = Grid(32, 18);
        if (block == null)
            block = new MaterialPropertyBlock();
        Material look = water.Look;
        WaterWaves.Settings waves = water.Waves;
        foreach (int id in Numbers)
            if (look.HasProperty(id))
                block.SetFloat(id, look.GetFloat(id));
        block.SetColor(ShallowColor, look.GetColor(ShallowColor));
        block.SetColor(UnderwaterColor, look.GetColor(UnderwaterColor));
        Texture caustics = look.GetTexture(CausticsMap);
        block.SetTexture(CausticsMap, caustics != null ? caustics : Texture2D.blackTexture);
        float size = water.Size;
        for (int i = 0; i < WaveVariation.Count; i++)
            WaveVariation.Write(block, (WaveKind)i, waves.Variations[i]);
        block.SetFloat(WaveChaos, waves.Chaos);
        block.SetVector(Water, new Vector4(water.Level, water.Deepest, WaterWaves.Share(waves, size, water.Depth) * water.Share, WaterWaves.Highest(waves, size) + waves.Swell));
        block.SetVector(Waves, new Vector4(waves.Length, water.NearCell, waves.Swell * Mathf.Clamp01(size * 2f) * water.Share, water.Slot));
        AddTheRest(camera, look);

        var parameters = new RenderParams(material)
        {
            camera = camera,
            layer = water.Layer,
            matProps = block,
            worldBounds = new Bounds(eye, Vector3.one * 20f),
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
        };
        Graphics.RenderMesh(parameters, screen, 0, Matrix4x4.Translate(eye));
    }

    // What needs more than a mesh over the screen, as far as the look and the player's Water Quality want it.
    private static void AddTheRest(Camera camera, Material look)
    {
        float less = Shader.GetGlobalVector(Less).x, bubbles = Number(look, Bubbles), dust = Number(look, Specks);
        var job = new WaterUrp.Job
        {
            Camera = camera, Material = material, Settings = block, Screen = screen,
            Beams = less < 0.5f && Number(look, LightBeams) > 0.001f && WaterPipeline.DepthReady,
            Specks = less < 1.5f && (bubbles > 0.001f || dust > 0.001f),
            Wobble = less < 1.5f && Number(look, Wobble) > 0.001f,
        };
        Shader.SetGlobalVector(BeamsSize, Vector4.zero); // until the small picture is drawn
        if (job.Specks)
            job.SpecksMesh = specks != null ? specks : specks = Squares(1400, 240);
        if (job.Beams || job.Specks || job.Wobble)
            WaterUrp.Request(job);
    }

    private static float Number(Material look, int id) => look.HasProperty(id) ? look.GetFloat(id) : 0f;

    // The whole screen, in squares: the shader works out the waterline at their corners.
    internal static Mesh Grid(int across, int up)
    {
        var points = new Vector3[(across + 1) * (up + 1)];
        var triangles = new int[across * up * 6];
        for (int y = 0, i = 0; y <= up; y++)
            for (int x = 0; x <= across; x++)
                points[i++] = new Vector3(x * 2f / across - 1f, y * 2f / up - 1f, 0f);
        for (int y = 0, i = 0; y < up; y++)
            for (int x = 0; x < across; x++)
            {
                int a = y * (across + 1) + x, b = a + across + 1;
                triangles[i++] = a;
                triangles[i++] = b;
                triangles[i++] = a + 1;
                triangles[i++] = a + 1;
                triangles[i++] = b;
                triangles[i++] = b + 1;
            }
        return new Mesh { name = "Underwater View", hideFlags = HideFlags.HideAndDontSave, vertices = points, triangles = triangles };
    }

    // One square for every speck and bubble, at a random place of a box. The shader moves them and turns them to the camera.
    internal static Mesh Squares(int dust, int bubbles)
    {
        int n = dust + bubbles;
        var random = new System.Random(5);
        var points = new Vector3[n * 4];
        var corners = new Vector4[n * 4];
        var triangles = new int[n * 6];
        var column = Vector3.zero;
        for (int i = 0; i < n; i++)
        {
            bool bubble = i >= dust;
            Vector3 p;
            if (bubble)
            {
                // Bubbles rise in loose strings of eight.
                if ((i - dust) % 8 == 0)
                    column = new Vector3(Next(), Next(), Next());
                p = column + new Vector3((Next() - 0.5f) * 0.04f, Next() * 0.35f, (Next() - 0.5f) * 0.04f);
            }
            else
                p = new Vector3(Next(), Next(), Next());
            float own = Next();
            for (int c = 0; c < 4; c++)
            {
                points[i * 4 + c] = p;
                corners[i * 4 + c] = new Vector4((c & 1) * 2 - 1, (c >> 1) * 2 - 1, bubble ? 1f : 0f, own);
            }
            int at = i * 6, v = i * 4;
            triangles[at] = v;
            triangles[at + 1] = v + 2;
            triangles[at + 2] = v + 1;
            triangles[at + 3] = v + 1;
            triangles[at + 4] = v + 2;
            triangles[at + 5] = v + 3;
        }
        var mesh = new Mesh { name = "Underwater Specks", hideFlags = HideFlags.HideAndDontSave, vertices = points };
        mesh.SetUVs(0, corners);
        mesh.triangles = triangles;
        return mesh;

        float Next() => (float)random.NextDouble();
    }
}
