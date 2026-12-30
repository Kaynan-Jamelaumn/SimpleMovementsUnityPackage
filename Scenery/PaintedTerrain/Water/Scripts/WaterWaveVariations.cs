using UnityEngine;

/// <summary>
/// Gives one water its own waves: put it on a <see cref="WaterBasin"/>, or on any other object that is drawn with the
/// "SimpleMovements/Anime Water" shader. Every variation has its own checkbox and settings, and scripts can change them while the
/// game runs:
/// <code>
/// WaterWaveVariations waves = pond.GetComponent&lt;WaterWaveVariations&gt;();
/// waves.SetEnabled(WaveKind.Chop, false);
/// WaveVariation storm = waves.Get(WaveKind.WindWaves);
/// storm.height = 0.6f;
/// storm.direction = 120f;
/// waves.Set(WaveKind.WindWaves, storm);
/// waves.Strength = 2f;
/// </code>
/// In a running game changes come softly, within <see cref="FadeTime"/>. The material and other water that uses it stay as they are.
/// Without this component a water has the waves of its material.
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Water Wave Variations")]
[RequireComponent(typeof(Renderer))]
public sealed class WaterWaveVariations : MonoBehaviour
{
    [Tooltip("The waves that overlap. Each can be switched off and set by itself.")]
    [SerializeField] private WaveVariation[] variations = new WaveVariation[0];
    [Tooltip("Makes all waves of this water lower or higher. 0 = flat, 1 = as set below.")]
    [SerializeField, Range(0f, 3f)] private float strength = 1f;
    [Tooltip("Factor on the chaos of all variations. 0 = regular waves in straight rows, 1 = as set below, 2 = wild.")]
    [SerializeField, Range(0f, 2f)] private float chaos = 1f;
    [Tooltip("In a running game, changes take about this long (seconds).")]
    [SerializeField, Min(0f)] private float fadeTime = 1.5f;

    private static readonly int ChaosId = Shader.PropertyToID("_WaveChaos");
    private static MaterialPropertyBlock block;

    private readonly WaveVariation[] shown = new WaveVariation[WaveVariation.Count]; // what is drawn now, on the way to the settings
    private float shownStrength, shownChaos;
    private bool started, settled, othersUseTheBlock;
    private Renderer view;

    /// <summary>Factor on the height of all waves of this water, 0-3.</summary>
    public float Strength
    {
        get => strength;
        set { strength = Mathf.Clamp(value, 0f, 3f); Refresh(); }
    }

    /// <summary>Factor on the chaos of all variations: 0 regular, 1 as set, 2 wild.</summary>
    public float Chaos
    {
        get => chaos;
        set { chaos = Mathf.Clamp(value, 0f, 2f); Refresh(); }
    }

    /// <summary>How long changes take in a running game (seconds); 0 = at once.</summary>
    public float FadeTime
    {
        get => fadeTime;
        set => fadeTime = Mathf.Max(0f, value);
    }

    private Renderer View => view != null ? view : view = GetComponent<Renderer>();

    // ------------------------------------------------------------------------------------------------ for scripts

    public bool IsEnabled(WaveKind kind) => Get(kind).enabled;

    /// <summary>Switches one variation on or off.</summary>
    public void SetEnabled(WaveKind kind, bool on)
    {
        WaveVariation v = Get(kind);
        v.enabled = on;
        Set(kind, v);
    }

    /// <summary>Switches all of them on or off.</summary>
    public void SetAllEnabled(bool on)
    {
        for (int i = 0; i < WaveVariation.Count; i++)
            SetEnabled((WaveKind)i, on);
    }

    /// <summary>The settings of a variation (a copy: give it back with <see cref="Set"/>).</summary>
    public WaveVariation Get(WaveKind kind)
    {
        EnsureAll();
        return variations[(int)kind];
    }

    /// <summary>Changes a variation. Numbers outside their range are brought into it.</summary>
    public void Set(WaveKind kind, WaveVariation settings)
    {
        EnsureAll();
        settings = settings.Checked();
        if (variations[(int)kind].Equals(settings))
            return;
        variations[(int)kind] = settings;
        Refresh();
    }

    /// <summary>Takes over the waves of the water's material (or the standard ones if it has none).</summary>
    public void TakeFromMaterial()
    {
        Material material = View != null ? View.sharedMaterial : null;
        variations = WaveVariation.Defaults();
        chaos = 1f;
        if (WaveVariation.Has(material))
        {
            for (int i = 0; i < WaveVariation.Count; i++)
                variations[i] = WaveVariation.Read(material, (WaveKind)i);
            chaos = material.GetFloat(ChaosId);
        }
        strength = 1f;
        Refresh();
    }

    /// <summary>Shows the settings at once, without a fade.</summary>
    public void Snap()
    {
        EnsureAll();
        for (int i = 0; i < WaveVariation.Count; i++)
            shown[i] = Goal(i);
        shownStrength = strength;
        shownChaos = chaos;
        started = settled = true;
        Draw();
    }

    /// <summary>The waves as they are drawn at this moment. <paramref name="into"/> needs room for all of them.</summary>
    internal void ReadShown(WaveVariation[] into, out float chaosNow)
    {
        if (!started)
            Snap();
        for (int i = 0; i < WaveVariation.Count; i++)
            into[i] = Drawn(i);
        chaosNow = shownChaos;
    }

    // ------------------------------------------------------------------------------------------------ fading

    private void EnsureAll()
    {
        if (variations != null && variations.Length == WaveVariation.Count)
            return;
        WaveVariation[] had = variations;
        TakeFromMaterialWithoutDrawing();
        for (int i = 0; had != null && i < had.Length && i < variations.Length; i++)
            variations[i] = had[i];
    }

    private void TakeFromMaterialWithoutDrawing()
    {
        Material material = View != null ? View.sharedMaterial : null;
        variations = WaveVariation.Defaults();
        for (int i = 0; WaveVariation.Has(material) && i < WaveVariation.Count; i++)
            variations[i] = WaveVariation.Read(material, (WaveKind)i);
    }

    // A variation that is off is one without height.
    private WaveVariation Goal(int i)
    {
        WaveVariation v = variations[i].Checked();
        v.height = v.enabled ? v.height : 0f;
        v.enabled = true;
        return v;
    }

    private WaveVariation Drawn(int i)
    {
        WaveVariation v = shown[i];
        v.height *= shownStrength;
        v.enabled = v.height > 1e-4f;
        return v;
    }

    private void Refresh()
    {
        settled = false;
        if (!Application.isPlaying || !started || !isActiveAndEnabled || fadeTime <= 0f)
            Snap();
    }

    private void Update()
    {
        if (!settled && Application.isPlaying)
            Step(Time.deltaTime);
    }

    /// <summary>One frame of the way to the settings.</summary>
    internal void Step(float seconds)
    {
        if (!started || fadeTime <= 0f)
        {
            Snap();
            return;
        }
        float step = seconds / fadeTime;
        settled = true;
        for (int i = 0; i < WaveVariation.Count; i++)
        {
            WaveVariation goal = Goal(i), now = shown[i];
            // Another length, direction or speed would make waves jump that are in sight: let them fade out first.
            bool other = now.length != goal.length || now.direction != goal.direction || now.spread != goal.spread || now.speed != goal.speed;
            if (other && now.height <= 0f)
            {
                now = goal;
                now.height = 0f;
                other = false;
            }
            float pace = Mathf.Max(0.05f, Mathf.Max(now.height, variations[i].height));
            now.height = Mathf.MoveTowards(now.height, other ? 0f : goal.height, step * pace * (other ? 2f : 1f));
            now.sharpness = Mathf.MoveTowards(now.sharpness, goal.sharpness, step);
            now.chaos = Mathf.MoveTowards(now.chaos, goal.chaos, step);
            shown[i] = now;
            settled &= now.Equals(goal);
        }
        shownStrength = Mathf.MoveTowards(shownStrength, strength, step * Mathf.Max(1f, shownStrength));
        shownChaos = Mathf.MoveTowards(shownChaos, chaos, step);
        settled &= shownStrength == strength && shownChaos == chaos;
        Draw();
    }

    // ------------------------------------------------------------------------------------------------ drawing

    private void OnEnable()
    {
        othersUseTheBlock = View != null && View.HasPropertyBlock();
        started = false;
        Snap();
    }

    private void OnDisable()
    {
        started = false;
        if (View == null)
            return;
        if (!othersUseTheBlock)
        {
            View.SetPropertyBlock(null);
            return;
        }
        // Something else has its own values in the block: keep them, and put the material's waves in place of ours.
        Material material = View.sharedMaterial;
        if (!WaveVariation.Has(material))
            return;
        Begin();
        for (int i = 0; i < WaveVariation.Count; i++)
            WaveVariation.Write(block, (WaveKind)i, WaveVariation.Read(material, (WaveKind)i));
        block.SetFloat(ChaosId, material.GetFloat(ChaosId));
        View.SetPropertyBlock(block);
    }

    // Called by the Editor when the component is added: it starts with the waves the water had.
    private void Reset() => TakeFromMaterial();

    private void OnValidate()
    {
        if (isActiveAndEnabled)
            Refresh();
    }

    private void Begin()
    {
        if (block == null)
            block = new MaterialPropertyBlock();
        View.GetPropertyBlock(block);
    }

    private void Draw()
    {
        if (View == null || !isActiveAndEnabled)
            return;
        Begin();
        for (int i = 0; i < WaveVariation.Count; i++)
            WaveVariation.Write(block, (WaveKind)i, Drawn(i));
        block.SetFloat(ChaosId, shownChaos);
        View.SetPropertyBlock(block);
    }
}
