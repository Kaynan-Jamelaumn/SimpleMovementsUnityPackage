using UnityEngine;

/// <summary>What the weather is called on the screen, how bad each kind is, and what to do about it.</summary>
public static class WeatherText
{
    /// <summary>"Light Rain", "Heavy Snow", "Clear Night": the kind of weather that stands out, and how strong it is.</summary>
    public static string Name(in WeatherState s, WeatherType type, bool night = false)
    {
        switch (type)
        {
            case WeatherType.Clear: return s.Clouds > 0.25f ? "Partly Cloudy" : night ? "Clear Night" : "Clear Sky";
            case WeatherType.Cloudy: return s.Clouds > 0.9f ? "Overcast" : "Cloudy";
            case WeatherType.Windy: return s.WindSpeed > 17f ? "Gale" : "Windy";
            case WeatherType.Mist: return "Mist";
            case WeatherType.Fog: return s.Fog > 0.75f ? "Thick Fog" : "Fog";
            case WeatherType.Rain: return s.Rain < 0.4f ? "Light Rain" : s.Rain > 0.75f ? "Heavy Rain" : "Rain";
            case WeatherType.Thunderstorm: return s.Thunder > 0.75f ? "Heavy Storm" : "Thunderstorm";
            case WeatherType.Hail: return s.Hail > 0.75f ? "Heavy Hail" : "Hail";
            case WeatherType.Snow: return s.Snow < 0.4f ? "Light Snow" : s.Snow > 0.75f ? "Heavy Snow" : "Snow";
            case WeatherType.HeatWave: return "Heat Wave";
            default: return type.ToString(); // Blizzard, Sandstorm, Tornado
        }
    }

    /// <summary>How much it matters to somebody outside: 0 = pleasant, 1 = unpleasant, 2 = bad, 3 = dangerous, 4 = run.</summary>
    public static int Severity(WeatherType type)
    {
        switch (type)
        {
            case WeatherType.Tornado: return 4;
            case WeatherType.Blizzard:
            case WeatherType.Sandstorm:
            case WeatherType.Hail: return 3;
            case WeatherType.Thunderstorm:
            case WeatherType.HeatWave: return 2;
            case WeatherType.Rain:
            case WeatherType.Snow:
            case WeatherType.Fog: return 1;
            default: return 0;
        }
    }

    /// <summary>What to tell the player when dangerous weather begins ("" = nothing to say).</summary>
    public static string Warning(WeatherType type)
    {
        switch (type)
        {
            case WeatherType.Thunderstorm: return "Thunder rolls. Stay off open ground.";
            case WeatherType.Hail: return "Hail! Get under a roof.";
            case WeatherType.Blizzard: return "A blizzard! Find shelter before you freeze.";
            case WeatherType.Sandstorm: return "A sandstorm! Find shelter.";
            case WeatherType.HeatWave: return "The heat is scorching. Drink, and stay in the shade.";
            case WeatherType.Tornado: return "A tornado! Run sideways, out of its way.";
            default: return "";
        }
    }

    /// <summary>"in 3 min", "soon".</summary>
    public static string In(float seconds) => seconds < 50f ? "soon" : $"in {Mathf.Max(1, Mathf.RoundToInt(seconds / 60f))} min";
}
