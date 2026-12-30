using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Who walks on the grass: once a frame it finds the players, creatures, NPCs, animals and <see cref="GrassBender"/>s near
/// the camera that stand on the ground, and presses them into the <see cref="GrassTread"/> map the grass is drawn with.
/// Works on every device; nothing is sent to the graphics card while nobody is on the grass.
/// </summary>
internal static class GrassTreading
{
    internal static readonly int TreadId = Shader.PropertyToID("_GrassTread");
    private static readonly int MapId = Shader.PropertyToID("_GrassTreadMap"), BaseId = Shader.PropertyToID("_GrassTreadBase");

    /// <summary>GRASS_TREAD_REACH in SimpleMovementsGrassCommon.hlsl.</summary>
    internal const float Reach = 0.73f;
    /// <summary>Lifted higher than this above the ground (metres), feet do not touch the grass: a jump, a bird.</summary>
    private const float Lift = 0.35f;
    /// <summary>Faster than this (metres per second) nobody walked there: it was put there.</summary>
    private const float Fastest = 90f;
    /// <summary>Seconds between two looks for animals and for who has a bender of its own.</summary>
    private const float LookEvery = 1f;

    /// <summary>One body and where it was in the frame before.</summary>
    private sealed class Walker
    {
        public Vector3 Before;
        public int Frame = -10;
        public bool HasBender;
        public float LookAgain;
    }

    private static readonly Dictionary<Component, Walker> walkers = new Dictionary<Component, Walker>(ReferenceComparer<Component>.Instance);
    private static readonly List<Component> gone = new List<Component>();
    private static readonly List<AnimalBody> animals = new List<AnimalBody>(), found = new List<AnimalBody>();
    private static readonly RaycastHit[] hits = new RaycastHit[8];

    private static GrassTread map;
    private static Texture2D texture;
    private static Vector3 middle;
    private static int frame = -1, cleaned;
    private static float nextAnimals;
    private static bool shown;

    /// <summary>What the shaders get as _GrassTread; w is 0 while nobody is on the grass.</summary>
    internal static Vector4 Tread { get; private set; }

    /// <summary>Forgets everything and gives the memory back.</summary>
    internal static void Release()
    {
        GrassType.Discard(texture);
        texture = null;
        map = null;
        walkers.Clear();
        animals.Clear();
        frame = -1;
        nextAnimals = 0f;
        shown = false;
        Tread = Vector4.zero;
        Shader.SetGlobalVector(TreadId, Vector4.zero);
    }

    /// <summary>Moves the map on, once a frame, before anything is drawn.</summary>
    internal static void Step(List<Camera> cameras)
    {
        // The player's Grass setting on Low: it does not bend under feet, so there is nothing to keep track of.
        if (!Application.isPlaying || GameSettings.GrassQuality == 0)
        {
            if (map != null) Release();
            return;
        }
        if (frame == Time.frameCount || !Aim(cameras)) return;
        frame = Time.frameCount;
        map ??= new GrassTread();
        if (!map.MoveTo(middle.x, middle.z)) return;

        float seconds = Time.deltaTime;
        if (seconds > 0f)
        {
            map.Advance(seconds);
            Gather(seconds);
        }
        Show();
        if (frame - cleaned > 300) Clean();
    }

    /// <summary>The camera of the game the map lies around. In the frames that only draw something else, the place before.</summary>
    private static bool Aim(List<Camera> cameras)
    {
        Camera best = GameCamera(cameras);
        if (best == null) return map != null;
        middle = best.transform.position;
        return true;
    }

    /// <summary>The camera the player looks through, or null when these cameras only draw something else.</summary>
    internal static Camera GameCamera(List<Camera> cameras)
    {
        Camera best = null;
        foreach (Camera cam in cameras)
        {
            if (cam == null || cam.cameraType != CameraType.Game || cam.targetTexture != null || GrassUrp.IsOverlay(cam)) continue;
            if (best == null || cam == Camera.main) best = cam;
        }
        return best;
    }

    private static void Show()
    {
        bool any = map.Awake > 0;
        if (any || shown)
        {
            if (texture == null)
                texture = new Texture2D(GrassTread.Size, GrassTread.Size, TextureFormat.RGBAHalf, false, true)
                {
                    name = "Trodden Grass", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
                };
            map.Fill(middle.y);
            texture.SetPixelData(map.Texels, 0);
            texture.Apply(false, false);
            Shader.SetGlobalTexture(MapId, texture);
            Shader.SetGlobalFloat(BaseId, middle.y);
        }
        shown = any;
        Tread = new Vector4(middle.x, middle.z, GrassTread.Range, any ? 1f : 0f);
        Shader.SetGlobalVector(TreadId, Tread);
    }

    // ================================================================== who is there

    private static void Gather(float seconds)
    {
        IReadOnlyList<CombatEntity> entities = CombatEntity.All;
        for (int i = 0; i < entities.Count; i++)
        {
            CombatEntity body = entities[i];
            if (body != null && Near(body.transform.position, body.Radius)) Walk(body, body.BasePosition, body.Radius, seconds);
        }
        IReadOnlyList<NPC> people = NPC.All;
        for (int i = 0; i < people.Count; i++)
        {
            NPC body = people[i];
            if (body == null || !Near(body.transform.position, 1f)) continue;
            // One that can fight was in the list above.
            if (!body.TryGetComponent(out CombatEntity _)) Walk(body, body.transform.position, 0.35f, seconds);
        }
        if (Time.time >= nextAnimals) FindAnimals();
        foreach (AnimalBody body in animals)
            if (body != null && Near(body.transform.position, 1f)) Walk(body, body.transform.position, 0.4f, seconds);

        List<GrassBender> benders = GrassBender.All;
        for (int i = 0; i < benders.Count; i++)
        {
            GrassBender b = benders[i];
            if (b == null || !Near(b.transform.position, b.radius + b.length * 0.5f)) continue;
            Vector3 at = b.transform.position + Vector3.up * b.bottom, before = Before(Known(b), at, seconds);
            if (!OnGround(b.transform, ref at)) continue;
            Vector3 ahead = Flat(b.transform.forward) * Mathf.Max(0f, b.length * 0.5f - b.radius);
            Vector3 speed = (at - before) / seconds;
            // Where its front came along, and everything it covers now.
            Press(before + ahead, at + ahead, speed, b.radius, b.strength, seconds);
            if (ahead != Vector3.zero) Press(at - ahead, at + ahead, speed, b.radius, b.strength, seconds);
        }
    }

    private static void FindAnimals()
    {
        nextAnimals = Time.time + LookEvery;
        animals.Clear();
        IReadOnlyList<AnimalPen> pens = AnimalDirector.Pens;
        for (int i = 0; i < pens.Count; i++)
        {
            if (pens[i] == null || !Near(pens[i].transform.position, 40f)) continue;
            pens[i].GetComponentsInChildren(found);
            animals.AddRange(found);
        }
        found.Clear();
    }

    private static bool Near(Vector3 at, float size)
    {
        float x = at.x - middle.x, z = at.z - middle.z, reach = GrassTread.Range + size;
        return x * x + z * z < reach * reach;
    }

    private static void Walk(Component body, Vector3 feet, float radius, float seconds)
    {
        Walker w = Known(body);
        if (Time.time >= w.LookAgain)
        {
            w.LookAgain = Time.time + LookEvery;
            w.HasBender = body.GetComponentInChildren<GrassBender>(true) != null;
        }
        if (w.HasBender) return;
        Vector3 before = Before(w, feet, seconds);
        if (OnGround(body.transform, ref feet)) Press(before, feet, (feet - before) / seconds, radius, 1f, seconds);
    }

    private static Walker Known(Component body)
    {
        if (!walkers.TryGetValue(body, out Walker w)) walkers[body] = w = new Walker();
        return w;
    }

    /// <summary>Where it was in the frame before: here, when it was not there or cannot have come that far.</summary>
    private static Vector3 Before(Walker w, Vector3 at, float seconds)
    {
        Vector3 before = w.Frame == frame - 1 && (at - w.Before).sqrMagnitude < Fastest * Fastest * seconds * seconds ? w.Before : at;
        w.Before = at;
        w.Frame = frame;
        return before;
    }

    /// <summary>Is there ground right under these feet? Puts them on it.</summary>
    private static bool OnGround(Transform body, ref Vector3 feet)
    {
        const float above = 0.5f;
        int count = Physics.RaycastNonAlloc(feet + Vector3.up * above, Vector3.down, hits, above + Lift, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        bool any = false;
        float height = 0f;
        for (int i = 0; i < count; i++)
        {
            Transform on = hits[i].transform;
            if (on == null || on == body || on.IsChildOf(body)) continue;
            if (body.IsChildOf(on) && on.TryGetComponent(out CharacterController _)) continue; // its own, higher up
            if (!any || hits[i].point.y > height) height = hits[i].point.y;
            any = true;
        }
        if (any) feet.y = height;
        return any;
    }

    private static void Press(Vector3 from, Vector3 to, Vector3 speed, float radius, float strength, float seconds) =>
        map.Press(from.x, from.z, to.x, to.z, speed.x, speed.z, radius, to.y, strength, seconds);

    internal static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.normalized;
    }

    private static void Clean()
    {
        cleaned = frame;
        gone.Clear();
        foreach (KeyValuePair<Component, Walker> entry in walkers)
            if (entry.Key == null || frame - entry.Value.Frame > 300) gone.Add(entry.Key);
        foreach (Component body in gone) walkers.Remove(body);
    }
}
