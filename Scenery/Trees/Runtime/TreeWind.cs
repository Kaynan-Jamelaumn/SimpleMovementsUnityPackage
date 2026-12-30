using UnityEngine;

/// <summary>The wind all trees of the scene stand in: how it blows says the first Tree Field, or the Weather System.</summary>
internal static class TreeWind
{
    /// <summary>The strongest it gets, with the weather on top of a field's own setting.</summary>
    public const float Strongest = 4f;
    /// <summary>The weather's wind speed at which it blows as the field says (a calm day).</summary>
    private const float WeatherAverage = 3f;

    private static readonly int WindId = Shader.PropertyToID("_TreeWind"), GustsId = Shader.PropertyToID("_TreeGusts");

    private static TreeBreeze breeze = new TreeBreeze { DirectionX = 0.77f, DirectionZ = 0.64f, Strength = 1f, GustSize = 45f, Gusty = 0.5f };
    private static int frame = -1;
    private static float time;

    /// <summary>As of this frame.</summary>
    public static ref readonly TreeBreeze Breeze => ref breeze;

    /// <summary>It goes on once a frame, however many cameras look, and stops with the game when that is paused.</summary>
    public static void Blow(TreeField field)
    {
        float seconds;
        if (Application.isPlaying)
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            seconds = Time.deltaTime;
        }
        else
        {
            float now = Time.realtimeSinceStartup;
            seconds = Mathf.Clamp(now - time, 0f, 0.1f);
            time = now;
        }

        Vector2 to = field.WindDirection;
        float strength = field.WindStrength, speed = field.GustSpeed;
        WeatherSystem weather = field.FollowWeather ? WeatherSystem.Instance : null;
        if (weather != null)
        {
            WeatherState state = weather.Current;
            float share = Mathf.Max(0f, state.WindSpeed) / WeatherAverage;
            strength *= Mathf.Clamp(0.35f + 0.65f * share, 0.35f, 2.5f);
            speed *= Mathf.Clamp(0.5f + 0.5f * share, 0.5f, 3f);
            if (state.WindDirection.sqrMagnitude > 1e-6f) to = state.WindDirection;
        }
        to = to.sqrMagnitude > 1e-6f ? to.normalized : new Vector2(0.77f, 0.64f);
        breeze.DirectionX = to.x;
        breeze.DirectionZ = to.y;
        breeze.Strength = Application.isPlaying && GameSettings.Wind == 0 ? 0f : Mathf.Min(strength, Strongest); // 0: the player switched it off
        breeze.GustSize = field.GustSize;
        breeze.Gusty = field.Gustiness;
        breeze.Blow(seconds, speed);
        Shader.SetGlobalVector(WindId, new Vector4(breeze.DirectionX, breeze.DirectionZ, breeze.Strength, breeze.Time));
        Shader.SetGlobalVector(GustsId, new Vector4(breeze.TravelledX, breeze.TravelledZ, 6.2831853f / Mathf.Max(1f, breeze.GustSize), breeze.Gusty));
    }

    /// <summary>Nobody says how it blows any more: trees on ordinary objects go back to a wind of their own.</summary>
    public static void Forget()
    {
        frame = -1;
        Shader.SetGlobalVector(GustsId, Vector4.zero);
    }
}
