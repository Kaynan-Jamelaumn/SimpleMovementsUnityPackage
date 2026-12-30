using UnityEngine;

/// <summary>
/// What lies under the open sky around the camera: for every half metre the height of the first thing a drop from above falls on - the
/// ground, a roof, a rock, water. The weather's shaders read it (_SMWeatherCover): rain ends there, splashes and hailstones are there, and
/// nothing falls below it. So houses, caves and bridges keep the weather out by themselves; all they need is a collider.
/// It moves along with the camera, a few rays a frame, and looks at everything again every few seconds (a door, a ship).
/// </summary>
internal sealed class WeatherCover
{
    /// <summary>Squares across (a power of two: the place of a square in the picture is its number in the world, wrapped round).</summary>
    internal const int Across = 128;
    /// <summary>Size of a square (m).</summary>
    internal const float Square = 0.5f;
    /// <summary>How far the map reaches from its middle (m).</summary>
    internal const float Reach = (Across / 2 - 2) * Square;
    /// <summary>Height where there is nothing, or nothing known.</summary>
    internal const float Nowhere = -10000f;

    private const float From = 160f, To = 140f; // m above and below the camera that are looked at
    private const int Solid = 0, Water = 1, Nothing = -1;
    private const int UsualRays = 96, MostRays = 900;
    private const int WaterLayer = 4;

    private static readonly int CoverId = Shader.PropertyToID("_SMWeatherCover"), AreaId = Shader.PropertyToID("_SMWeatherCoverArea"),
        SizeId = Shader.PropertyToID("_SMWeatherCoverSize");
    private static Vector2Int[] order; // the squares of the map, from its middle outwards
    private static int rim;            // where in it the outermost ones begin: what is new after a few steps

    private readonly Vector2[] there = new Vector2[Across * Across]; // height, what it is
    private readonly Vector2Int[] whose = new Vector2Int[Across * Across]; // the square of the world that is known there
    private readonly bool[] known = new bool[Across * Across];
    private Texture2D picture;
    private Vector2Int middle;
    private Vector3 eye;
    private int next, again; // next: all squares before this one are known
    private bool changed, started;

    /// <summary>Is what lies around the camera known already? Until then nothing should be judged by the map.</summary>
    public bool Ready => started && next > 1500;

    /// <summary>Moves the map to <paramref name="camera"/> and looks at some more squares.</summary>
    public void Update(Vector3 camera, LayerMask layers)
    {
        Order();
        eye = camera;
        var now = new Vector2Int(Mathf.FloorToInt(camera.x / Square), Mathf.FloorToInt(camera.z / Square));
        if (!started || now != middle)
        {
            // Far away at once (a journey, a respawn): everything is new, the middle first.
            bool far = !started || Mathf.Abs(now.x - middle.x) + Mathf.Abs(now.y - middle.y) > 8;
            next = far ? 0 : Mathf.Min(next, rim);
            middle = now;
            started = true;
        }

        PhysicsScene physics = ScenePhysics.At(camera);
        for (int rays = next < rim ? MostRays : UsualRays; next < order.Length && rays > 0; next++)
        {
            Vector2Int cell = middle + order[next];
            int i = PlaceOf(cell);
            if (known[i] && whose[i] == cell)
                continue;
            Look(physics, i, cell, layers);
            rays--;
        }
        // And some that are known once more.
        for (int k = 0; k < UsualRays / 2; k++)
        {
            again = again + 1 < order.Length ? again + 1 : 0;
            Vector2Int cell = middle + order[again];
            Look(physics, PlaceOf(cell), cell, layers);
        }
        Send();
    }

    // The place in the picture of a square of the world.
    private static int PlaceOf(Vector2Int cell) => (cell.y & (Across - 1)) * Across + (cell.x & (Across - 1));

    private void Look(PhysicsScene physics, int i, Vector2Int cell, LayerMask layers)
    {
        float x = (cell.x + 0.5f) * Square, z = (cell.y + 0.5f) * Square;
        float height = Nowhere, what = Nothing;
        var from = new Vector3(x, eye.y + From, z);
        float left = From + To;
        for (int tries = 0; tries < 4 && left > 0f; tries++)
        {
            if (!physics.Raycast(from, Vector3.down, out RaycastHit hit, left, layers, QueryTriggerInteraction.Ignore))
                break;
            if (IsCover(hit.collider))
            {
                height = hit.point.y;
                what = hit.collider.gameObject.layer == WaterLayer ? Water : Solid;
                break;
            }
            // A character, a barrel: rain falls on them too, but they are no roof. On, from just inside of it.
            float on = hit.distance + 0.05f;
            from.y -= on;
            left -= on;
        }
        if (LoadedTerrain.ChunkSpan > 0 && LoadedTerrain.WaterAt(x, z, out float surface) != WaterBodyType.None && surface > height && surface < eye.y + From)
        {
            height = surface;
            what = Water;
        }
        var now = new Vector2(height, what);
        if (known[i] && whose[i] == cell && there[i] == now)
            return;
        there[i] = now;
        whose[i] = cell;
        known[i] = true;
        changed = true;
    }

    /// <summary>Does it keep the weather off? Not what moves about by itself: characters, creatures, loose things.</summary>
    private static bool IsCover(Collider c)
    {
        if (c == null || c is CharacterController)
            return false;
        Rigidbody body = c.attachedRigidbody;
        return (body == null || body.isKinematic) && CombatEntity.Resolve(c) == null;
    }

    // ------------------------------------------------------------------ asking

    /// <summary>What lies under the open sky at a place. False where the map does not reach or nothing is known yet.</summary>
    public bool TryGet(float x, float z, out float height, out bool water)
    {
        var cell = new Vector2Int(Mathf.FloorToInt(x / Square), Mathf.FloorToInt(z / Square));
        int i = PlaceOf(cell);
        bool here = started && known[i] && whose[i] == cell;
        height = here ? there[i].x : Nowhere;
        water = here && there[i].y > 0.5f;
        return here;
    }

    /// <summary>
    /// How much open sky there is over a place: 1 = all of it, 0 = a roof reaches at least <paramref name="radius"/> metres in all
    /// directions. What is not known counts as open.
    /// </summary>
    public float Open(Vector3 at, float radius)
    {
        int reach = Mathf.Max(0, Mathf.CeilToInt(radius / Square)), all = 0, open = 0;
        var cell = new Vector2Int(Mathf.FloorToInt(at.x / Square), Mathf.FloorToInt(at.z / Square));
        for (int dz = -reach; dz <= reach; dz++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                if ((dx * dx + dz * dz) * Square * Square > (radius + 0.01f) * (radius + 0.01f))
                    continue;
                var other = new Vector2Int(cell.x + dx, cell.y + dz);
                int i = PlaceOf(other);
                all++;
                if (!started || !known[i] || whose[i] != other || there[i].x < at.y + 0.15f)
                    open++;
            }
        return all > 0 ? (float)open / all : 1f;
    }

    /// <summary>The same for the whole map in rough steps: 0 deep in a cave, near 1 in a house with a garden.</summary>
    public float OpenAround(Vector3 at)
    {
        int all = 0, open = 0;
        for (int dz = -52; dz <= 52; dz += 8)
            for (int dx = -52; dx <= 52; dx += 8)
            {
                var other = new Vector2Int(middle.x + dx, middle.y + dz);
                int i = PlaceOf(other);
                if (!started || !known[i] || whose[i] != other)
                    continue;
                all++;
                if (there[i].x < at.y + 4f)
                    open++;
            }
        return all > 8 ? (float)open / all : 1f;
    }

    // ------------------------------------------------------------------ to the shaders

    private void Send()
    {
        if (picture == null)
        {
            picture = new Texture2D(Across, Across, TextureFormat.RGFloat, false, true)
            {
                name = "Weather Cover",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave,
            };
            changed = true;
        }
        if (changed)
        {
            picture.SetPixelData(there, 0);
            picture.Apply(false, false);
            changed = false;
        }
        Shader.SetGlobalTexture(CoverId, picture);
        Shader.SetGlobalVector(AreaId, new Vector4((middle.x + 0.5f) * Square, (middle.y + 0.5f) * Square, Reach, 1f / Square));
        Shader.SetGlobalVector(SizeId, new Vector4(Across, 0f, 0f, 0f));
    }

    public void Delete()
    {
        Shader.SetGlobalVector(AreaId, Vector4.zero);
        Shader.SetGlobalTexture(CoverId, null);
        if (picture != null)
            Object.Destroy(picture);
        picture = null;
        started = false;
        System.Array.Clear(known, 0, known.Length);
        next = again = 0;
    }

    private static void Order()
    {
        if (order != null)
            return;
        var made = new Vector2Int[Across * Across];
        var far = new int[Across * Across];
        for (int i = 0; i < made.Length; i++)
        {
            made[i] = new Vector2Int(i % Across - Across / 2, i / Across - Across / 2);
            far[i] = made[i].x * made[i].x + made[i].y * made[i].y;
        }
        System.Array.Sort(far, made);
        const int Inner = Across / 2 - 10;
        rim = System.Array.FindIndex(far, f => f > Inner * Inner);
        order = made;
    }
}
