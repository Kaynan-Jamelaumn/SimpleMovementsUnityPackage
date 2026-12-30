using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// WeatherSystem, part 3: lightning and tornadoes. Where and when they are says WeatherEvents, the same on every machine; here they are
// shown, heard and felt.
public partial class WeatherSystem
{
    // ------------------------------------------------------------------ lightning
    private double strikesUntil = double.NaN; // weather time up to which strikes have been looked for
    private readonly List<WeatherEvents.Strike> strikes = new List<WeatherEvents.Strike>();
    private float flashTime = -1f;
    private float flashStrength, flashOwn;
    private Vector3 strikeAt; // in the clouds over the last strike
    private WeatherBolts bolts;
    private LineRenderer bolt; // without the Universal Render Pipeline
    private float boltUntil;
    private Light flashLamp;

    // A strike somebody called (see CallLightning).
    private uint calledNumber;
    private Vector3 calledAt;
    private double calledTime;
    private bool calledWaits;

    // ------------------------------------------------------------------ tornadoes
    private readonly WeatherEvents.Watch tornadoWatch = new WeatherEvents.Watch();
    private readonly List<WeatherEvents.Tornado> tornadoes = new List<WeatherEvents.Tornado>();
    private readonly List<Vector2> places = new List<Vector2>();
    private float tornadoLook;
    private Vector2 forcedAround;
    private double forcedSince;
    private Transform tornado;               // where the nearest one is, on machines that show it
    private WeatherFunnel funnel;
    private ParticleSystem tornadoFunnel, tornadoDebris; // without the Universal Render Pipeline
    private float tornadoStrength, tornadoForceTimer;
    private static readonly Collider[] TornadoHits = new Collider[64];
    private static readonly HashSet<Rigidbody> TornadoPushed = new HashSet<Rigidbody>();

    /// <summary>Where the nearest tornado is (its foot), when there is one around the viewer.</summary>
    public Vector3? TornadoPosition => tornado != null ? tornado.position : (Vector3?)null;

    /// <summary>
    /// Raised on every lightning strike around the viewer: where it struck (world position) and its distance to the viewer. On every
    /// machine that shows weather effects; the strikes are the same on all of them.
    /// </summary>
    public event System.Action<Vector3, float> LightningStruck;

    /// <summary>
    /// Raised when a strike was called and the air begins to crackle (<see cref="CallLightning"/>): where it will strike, and in how many
    /// seconds. On every machine.
    /// </summary>
    public event System.Action<Vector3, float> LightningComing;

    // The weather at any place and time, for WeatherEvents.
    private WeatherEvents.WeatherThere there;
    private WeatherEvents.WeatherThere There => there ??= (x, z, time) => forced ? forcedState : SampleWeather(new Vector3(x, 0f, z), time);

    private int StormSeed => terrainGenerator != null ? terrainGenerator.VoronoiSeed : 0;

    /// <summary>What storms do whether somebody looks or not: every frame, on every machine.</summary>
    private void UpdateStormRules(Vector3 viewerPosition, float dt)
    {
        if (calledWaits && weatherTime >= calledTime)
        {
            calledWaits = false;
            Struck(calledAt, viewerPosition);
        }
        tornadoLook -= dt;
        if (tornadoLook <= 0f)
        {
            tornadoLook = 0.5f;
            FindTornadoes(viewerPosition);
        }
        tornadoForceTimer -= dt;
        if (tornadoForce > 0f && tornadoForceTimer <= 0f && tornadoes.Count > 0)
        {
            tornadoForceTimer = 0.1f;
            for (int i = 0; i < tornadoes.Count; i++)
                if (tornadoes[i].At(weatherTime, out Vector2 at, out float strong))
                    PushRigidbodies(OnGround(at, viewerPosition.y), strong);
        }
    }

    /// <summary>What storms look and sound like around the viewer.</summary>
    private void UpdateStorms(Vector3 viewerPosition, float dt)
    {
        ShowLightning(viewerPosition, dt);
        ShowTornado(viewerPosition, dt);
    }

    // ------------------------------------------------------------------ lightning

    private void ShowLightning(Vector3 viewerPosition, float dt)
    {
        if (bolt != null && Time.time >= boltUntil)
            bolt.enabled = false;
        bolts?.Tick(dt);

        // Everything that struck since the last frame. After a jump of the clock (a saved game, the server's time) from there on.
        if (double.IsNaN(strikesUntil) || weatherTime < strikesUntil || weatherTime - strikesUntil > 3.0)
            strikesUntil = weatherTime;
        if (current.Thunder < 0.02f && target.Thunder < WeatherEvents.LeastThunder)
        {
            strikesUntil = weatherTime;
            return;
        }
        WeatherEvents.Strikes(strikesUntil, weatherTime, viewerPosition.x, viewerPosition.z, 700f, maxLightningPerMinute, StormSeed, There, strikes);
        strikesUntil = weatherTime;
        for (int i = 0; i < strikes.Count; i++)
            Struck(OnGround(new Vector2(strikes[i].X, strikes[i].Z), viewerPosition.y), viewerPosition);
    }

    /// <summary>
    /// The strikes of the thunderstorm in a stretch of weather time near a place (of more than 20 seconds only the last 20): the same on
    /// every machine, also for a time still to come.
    /// </summary>
    public void FindStrikes(double from, double to, Vector3 near, float radius, List<WeatherEvents.Strike> found) =>
        WeatherEvents.Strikes(from, to, near.x, near.z, radius, maxLightningPerMinute, StormSeed, There, found);

    /// <summary>
    /// A lightning strike at <paramref name="ground"/> right now, chosen by the game: flash, bolt and thunder on this machine when it shows
    /// weather effects, and <see cref="LightningStruck"/>. On a server it is sent to all clients.
    /// </summary>
    public void StrikeLightningAt(Vector3 ground) => CallLightning(ground, 0f);

    /// <summary>
    /// Lightning will strike at <paramref name="ground"/> in <paramref name="seconds"/>: until then the air crackles there, a fair warning
    /// to run. Call it where the rules run (offline, or on the server: every client sees it too).
    /// </summary>
    public void CallLightning(Vector3 ground, float seconds)
    {
        calledNumber++;
        // With the weather's clock stopped the moment would never come: at once.
        Called(ground, weatherTimeScale < 0.01f ? weatherTime : weatherTime + Mathf.Max(0f, seconds) * weatherTimeScale);
    }

    private void Called(Vector3 ground, double when)
    {
        Transform follow = Viewer;
        Vector3 viewerPosition = follow != null ? follow.position : ground;
        if (calledWaits)
            Struck(calledAt, viewerPosition); // the one before
        calledAt = ground;
        calledTime = when;
        float left = (float)(when - weatherTime) / Mathf.Max(0.01f, weatherTimeScale);
        calledWaits = left > 0.02f;
        if (!calledWaits)
        {
            Struck(ground, viewerPosition);
            return;
        }
        if (captured)
        {
            Bolts?.Charge(ground, left);
            AudioClip crackle = builtInSounds ? WeatherSounds.Get(WeatherSounds.Kind.Crackle) : null;
            float away = Vector3.Distance(viewerPosition, ground);
            if (crackle != null && away < 45f)
                GameAudio.Play(crackle, ground, volume, 1f, AudioCategory.Ambient, 1f, 45f);
        }
        LightningComing?.Invoke(ground, left);
    }

    private WeatherBolts Bolts
    {
        get
        {
            if (bolts == null && view != null)
                bolts = new WeatherBolts(view);
            return bolts;
        }
    }

    private void Struck(Vector3 ground, Vector3 viewerPosition)
    {
        float distance = Vector3.Distance(viewerPosition, ground);
        if (captured)
        {
            flashStrength = Mathf.Clamp01(1.4f / (1f + distance / 250f));
            flashTime = Time.time;
            flashOwn = Random.value;
            jolt = Mathf.Max(jolt, Mathf.Pow(Mathf.Clamp01(1f - distance / 90f), 2f));
            strikeAt = ground + Vector3.up * 220f;
            if (lightningBolts && !SuppressEffects)
            {
                if (Bolts != null)
                    Bolts.Strike(ground, distance);
                else
                    ShowBolt(ground);
            }
            Thunder(distance);
        }
        LightningStruck?.Invoke(ground, distance);
    }

    /// <summary>The current lightning flash (0-1): a bright flicker fading within half a second.</summary>
    private float LightningFlash()
    {
        if (flashTime < 0f)
            return 0f;
        float age = Time.time - flashTime;
        if (age > 0.6f)
        {
            flashTime = -1f;
            return 0f;
        }
        return flashStrength * WeatherBolts.Flicker(age, flashOwn);
    }

    /// <summary>Lightning lights up the land from where it is, not from the sun.</summary>
    private void UpdateFlashLamp(float flash, Vector3 eye)
    {
        bool on = lightingEffects && flash > 0.01f;
        if (flashLamp == null)
        {
            if (!on)
                return;
            var holder = new GameObject("Lightning Light") { hideFlags = HideFlags.DontSave };
            holder.transform.SetParent(effectsRoot, false);
            flashLamp = holder.AddComponent<Light>();
            flashLamp.type = LightType.Directional;
            flashLamp.shadows = LightShadows.None;
            flashLamp.color = new Color(0.78f, 0.85f, 1f);
        }
        if (flashLamp.gameObject.activeSelf != on)
            flashLamp.gameObject.SetActive(on);
        if (!on)
            return;
        Vector3 from = eye - strikeAt;
        from.y = Mathf.Min(from.y, -0.5f * new Vector2(from.x, from.z).magnitude);
        flashLamp.transform.rotation = Quaternion.LookRotation(from.sqrMagnitude > 1f ? from : Vector3.down);
        flashLamp.intensity = 1.7f * flash;
    }

    private void Thunder(float distance)
    {
        AudioClip clip = ThunderFor(distance);
        if (thunderAudio == null || clip == null)
            return;
        float loud = volume * Mathf.Clamp01(1.25f / (1f + distance / 350f)) * Mathf.Lerp(0.55f, 1f, exposure);
        StartCoroutine(ThunderAfter(clip, Mathf.Clamp(distance / 343f, 0.03f, 4f), loud));
    }

    private IEnumerator ThunderAfter(AudioClip clip, float delay, float loudness)
    {
        yield return new WaitForSeconds(delay);
        if (thunderAudio != null)
            GameAudio.PlayOn(thunderAudio, clip, loudness, AudioCategory.Ambient);
    }

    private void ShowBolt(Vector3 ground)
    {
        if (bolt == null)
        {
            EnsureEffects();
            var holder = new GameObject("Lightning Bolt") { hideFlags = HideFlags.DontSave };
            holder.transform.SetParent(effectsRoot, false);
            bolt = holder.AddComponent<LineRenderer>();
            bolt.useWorldSpace = true;
            bolt.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bolt.receiveShadows = false;
            bolt.numCapVertices = 2;
            if (lightningMaterial == null && runtimeLightning == null)
                runtimeLightning = MakeParticleMaterial(dotTexture, true);
            bolt.sharedMaterial = lightningMaterial != null ? lightningMaterial : runtimeLightning;
            bolt.startColor = new Color(0.9f, 0.93f, 1f, 1f);
            bolt.endColor = new Color(0.8f, 0.85f, 1f, 0.9f);
        }

        // A jagged path from the cloud base down to the ground, with a short side branch.
        const int Segments = 14;
        float top = ground.y + Random.Range(160f, 260f);
        var points = new Vector3[Segments + 1];
        Vector3 wander = Vector3.zero;
        for (int i = 0; i <= Segments; i++)
        {
            float t = i / (float)Segments;
            if (i > 0 && i < Segments)
                wander += new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)) * 9f;
            points[i] = new Vector3(ground.x, Mathf.Lerp(top, ground.y, t), ground.z) + wander * (1f - t * 0.6f);
        }
        points[Segments] = ground;
        bolt.positionCount = points.Length;
        bolt.SetPositions(points);
        bolt.widthMultiplier = Random.Range(1.2f, 2.5f);
        bolt.enabled = true;
        boltUntil = Time.time + Random.Range(0.12f, 0.25f);
    }

    /// <summary>The ground under a place: the terrain's own height where it is loaded, else what a ray finds, else the fallback.</summary>
    internal static Vector3 OnGround(Vector2 at, float fallback)
    {
        if (LoadedTerrain.ChunkSpan > 0 && LoadedTerrain.TryGetHeight(at.x, at.y, out float land))
        {
            if (LoadedTerrain.WaterAt(at.x, at.y, out float surface) != WaterBodyType.None && surface > land)
                land = surface;
            return new Vector3(at.x, land, at.y);
        }
        if (Physics.Raycast(new Vector3(at.x, fallback + 500f, at.y), Vector3.down, out RaycastHit hit, 1500f, ~0, QueryTriggerInteraction.Ignore))
            return hit.point;
        return new Vector3(at.x, fallback, at.y);
    }

    // ------------------------------------------------------------------ tornado

    // Around the viewer, and on the machine that runs the rules around every player.
    private void FindTornadoes(Vector3 viewerPosition)
    {
        tornadoes.Clear();
        if (!allowTornadoes && !forced)
            return;
        if (forced)
        {
            if (WeatherEvents.ForcedTornado(weatherTime, forcedSince, forcedAround, StormSeed, forcedState, out WeatherEvents.Tornado one))
                tornadoes.Add(one);
            return;
        }
        if (ClimateSampler() == null)
            return;
        places.Clear();
        places.Add(new Vector2(viewerPosition.x, viewerPosition.z));
        if (GameNet.NetAuthority.IsServer)
        {
            IReadOnlyList<CombatEntity> players = CombatEntity.Players;
            for (int i = 0; i < players.Count; i++)
                if (players[i] != null && MobRealms.IsInRealm(gameObject.scene, players[i].gameObject))
                {
                    Vector3 p = players[i].Position;
                    if ((new Vector2(p.x, p.z) - places[0]).sqrMagnitude > 200f * 200f)
                        places.Add(new Vector2(p.x, p.z));
                }
        }
        for (int i = 0; i < places.Count; i++)
            tornadoWatch.Around(places[i].x, places[i].y, 1100f, weatherTime, StormSeed, There, tornadoes);
    }

    /// <summary>
    /// The nearest tornado within <paramref name="radius"/> of a place: where its foot is, how strong it is (0-1) and how fast it moves.
    /// The same on every machine; on a server also around players far from the viewer.
    /// </summary>
    public bool TryGetTornado(Vector3 near, float radius, out Vector3 foot, out float strength, out Vector3 velocity)
    {
        foot = velocity = Vector3.zero;
        strength = 0f;
        float nearest = radius * radius;
        var here = new Vector2(near.x, near.z);
        bool found = false;
        for (int i = 0; i < tornadoes.Count; i++)
        {
            if (!tornadoes[i].At(weatherTime, out Vector2 at, out float strong) || strong < 0.05f)
                continue;
            float away = (at - here).sqrMagnitude;
            if (away > nearest)
                continue;
            nearest = away;
            found = true;
            strength = strong;
            foot = new Vector3(at.x, near.y, at.y);
            velocity = new Vector3(tornadoes[i].SpeedX, 0f, tornadoes[i].SpeedZ);
        }
        if (found)
            foot = OnGround(new Vector2(foot.x, foot.z), near.y);
        return found;
    }

    /// <summary>What a tornado adds to the wind at a place: round it, and in towards it (units per second).</summary>
    internal static Vector3 TornadoWind(Vector3 at, Vector3 foot, float strength)
    {
        Vector3 off = at - foot;
        off.y = 0f;
        float far = off.magnitude;
        if (far > 220f || strength <= 0f)
            return Vector3.zero;
        Vector3 inward = far > 0.1f ? -off / far : Vector3.forward, round = Vector3.Cross(Vector3.up, inward);
        float blows = 30f * strength * Mathf.Exp(-far * far / (75f * 75f));
        return round * blows + inward * (0.45f * blows);
    }

    private void ShowTornado(Vector3 viewerPosition, float dt)
    {
        bool found = TryGetTornado(viewerPosition, 1100f, out Vector3 foot, out tornadoStrength, out _) && !SuppressEffects;
        if (!found)
        {
            tornadoStrength = 0f;
            funnel?.Tick(Vector3.zero, 0f, Vector3.zero, airLight, Color.grey);
            if (tornado != null && (tornadoFunnel == null || tornadoFunnel.particleCount == 0 && tornadoDebris.particleCount == 0))
                DestroyTornado();
            else
                SetVortex(0f);
            return;
        }
        if (tornado == null)
        {
            tornado = new GameObject("Tornado") { hideFlags = HideFlags.DontSave }.transform;
            tornado.position = foot;
            if (view == null)
                MakeVortices();
        }
        // Its foot does not jump over every stone.
        foot.y = Mathf.Lerp(tornado.position.y, foot.y, 1f - Mathf.Exp(-3f * dt));
        tornado.position = foot;
        if (view != null)
        {
            funnel ??= new WeatherFunnel(view);
            // What it whirls up is what lies there: sand, earth, snow or water.
            Color ground = Color.Lerp(new Color(0.42f, 0.37f, 0.3f), new Color(0.8f, 0.64f, 0.44f), Mathf.Clamp01((0.35f - climateHere.Moisture) * 5f));
            ground = Color.Lerp(ground, new Color(0.86f, 0.89f, 0.94f), snowCover);
            Vector3 lean = new Vector3(current.WindDirection.x, 0f, current.WindDirection.y) * 46f;
            funnel.Tick(foot, tornadoStrength, lean, airLight, ground);
        }
        else
            SetVortex(tornadoStrength);
    }

    // The funnel out of particles, without the Universal Render Pipeline.
    private void MakeVortices()
    {
        Material soft = dustMaterial != null ? dustMaterial : runtimeSoft;
        // The funnel: particles rising in a spiral, widening as they climb.
        tornadoFunnel = MakeVortex("Funnel", soft, 2200, new Vector2(3.2f, 4.2f), 1.5f, new Vector2(2f, 3.5f), new Color(0.42f, 0.4f, 0.38f, 0.42f), 14f, 4f, 2.2f, 3f);
        // Debris and dust whirling around the base.
        tornadoDebris = MakeVortex("Debris", soft, 700, new Vector2(1.2f, 2.2f), 7f, new Vector2(0.3f, 1.4f), new Color(0.35f, 0.3f, 0.22f, 0.85f), 4f, 3f, 1f, 1f);
    }

    private void SetVortex(float strength)
    {
        SetEmission(tornadoFunnel, 350f * Mathf.Clamp01(strength * 1.5f));
        SetEmission(tornadoDebris, 120f * Mathf.Clamp01(strength * 1.5f));
    }

    private ParticleSystem MakeVortex(string name, Material material, int max, Vector2 lifetime, float radius, Vector2 size, Color color,
        float rise, float spin, float spread, float growth)
    {
        var holder = new GameObject(name) { hideFlags = HideFlags.DontSave };
        holder.SetActive(false);
        holder.transform.SetParent(tornado, false);
        // Local Z points up, so the circle lies on the ground and orbiting around Z spins around the vertical.
        holder.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        var system = holder.AddComponent<ParticleSystem>();

        var main = system.main;
        main.duration = 5f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 1f);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startColor = new ParticleSystem.MinMaxGradient(color);
        main.maxParticles = max;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;

        var emission = system.emission;
        emission.rateOverTime = new ParticleSystem.MinMaxCurve(0f);

        var shape = system.shape;
        shape.enabled = true;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius;

        var velocity = system.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.Local;
        // Unity needs the three axes (and the three orbital axes) in the same curve mode: two constants each.
        velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.y = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.z = new ParticleSystem.MinMaxCurve(rise * 0.8f, rise * 1.2f);
        velocity.orbitalX = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalY = new ParticleSystem.MinMaxCurve(0f, 0f);
        velocity.orbitalZ = new ParticleSystem.MinMaxCurve(spin * 0.8f, spin * 1.2f);
        velocity.radial = new ParticleSystem.MinMaxCurve(spread * 0.5f, spread);

        var sizeOverLifetime = system.sizeOverLifetime;
        sizeOverLifetime.enabled = true;
        sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, growth));

        FadeInOut(system);

        var renderer = holder.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.maxParticleSize = 3f;

        holder.SetActive(true);
        return system;
    }

    private static void SetEmission(ParticleSystem system, float rate)
    {
        if (system == null)
            return;
        var emission = system.emission;
        emission.rateOverTime = new ParticleSystem.MinMaxCurve(rate);
    }

    /// <summary>Swirls, pulls in and lifts rigidbodies near the tornado.</summary>
    private void PushRigidbodies(Vector3 center, float strength)
    {
        const float Radius = 35f;
        int count = Physics.OverlapSphereNonAlloc(center + Vector3.up * 10f, Radius, TornadoHits, ~0, QueryTriggerInteraction.Ignore);
        TornadoPushed.Clear();
        for (int i = 0; i < count; i++)
        {
            Rigidbody body = TornadoHits[i].attachedRigidbody;
            if (body == null || body.isKinematic || !TornadoPushed.Add(body)) // a body with several colliders only once
                continue;
            // In a network session a client never pushes an object whose physics the server decides.
            if (!GameNet.NetAuthority.RunsRules(body.gameObject))
                continue;
            Vector3 offset = body.worldCenterOfMass - center;
            Vector3 flat = new Vector3(offset.x, 0f, offset.z);
            float distance = flat.magnitude;
            if (distance > Radius)
                continue;
            float falloff = 1f - distance / Radius;
            Vector3 inward = distance > 0.01f ? -flat / distance : Vector3.zero;
            Vector3 around = Vector3.Cross(Vector3.up, inward);
            Vector3 force = (around * 1.2f + inward * 0.6f + Vector3.up * 0.9f) * (tornadoForce * strength * falloff);
            body.AddForce(force, ForceMode.Acceleration);
        }
    }

    private float TornadoLoudness()
    {
        if (tornado == null)
            return 0f;
        Transform follow = Viewer;
        float distance = follow != null ? Vector3.Distance(follow.position, tornado.position) : 500f;
        return tornadoStrength * Mathf.Clamp01(1.3f - distance / 600f);
    }

    private void DestroyTornado()
    {
        if (tornado != null)
            Destroy(tornado.gameObject);
        tornado = null;
        tornadoFunnel = tornadoDebris = null;
    }

    private void DestroyStorms()
    {
        DestroyTornado();
        funnel?.Delete();
        funnel = null;
        bolts?.Delete();
        bolts = null;
        flashLamp = null; // it goes with the effects
        if (bolt != null)
            Destroy(bolt.gameObject);
        bolt = null;
        strikesUntil = double.NaN;
        flashTime = -1f;
    }
}
