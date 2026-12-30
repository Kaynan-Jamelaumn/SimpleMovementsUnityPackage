#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System.Collections.Generic;
using GameNet;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Edit Mode tests for the weather itself (it fits the climate and the temperature), for storms that are the same on every machine, for
/// the sounds the game makes, and for what the player sees of the weather on the screen.
/// </summary>
public class WeatherSystemTests
{
    private readonly List<Object> made = new List<Object>();

    [TearDown]
    public void CleanUp()
    {
        foreach (Object o in made)
            if (o != null)
                Object.DestroyImmediate(o);
        made.Clear();
    }

    private GameObject Make(string name, params System.Type[] types)
    {
        var go = new GameObject(name, types);
        made.Add(go);
        return go;
    }

    // ------------------------------------------------------------------ the climate

    private static readonly (string name, float temperature, float moisture, float altitude)[] Lands =
    {
        ("Tundra", 0.08f, 0.35f, 5f), ("Mountain", 0.35f, 0.45f, 80f), ("Forest", 0.5f, 0.6f, 8f), ("Grassland", 0.55f, 0.45f, 4f),
        ("Swamp", 0.6f, 0.9f, 2f), ("Jungle", 0.85f, 0.85f, 8f), ("Desert", 0.85f, 0.1f, 8f),
    };

    private static IEnumerable<WeatherState> Days(int land, float seconds = 40f)
    {
        var model = new WeatherModel { Seed = 12345 };
        (string _, float temperature, float moisture, float altitude) = Lands[land];
        var climate = new WeatherClimate { Temperature = temperature, Moisture = moisture, Altitude = altitude, Flatness = 1f, Factors = WeatherFactors.Neutral };
        for (int place = 0; place < 8; place++)
            for (double t = 0; t < 2880; t += seconds)
                yield return model.Evaluate(place * 7919f % 40000f, place * 3571f % 40000f, t, climate, (float)((8.0 + t / 1440.0 * 24.0) % 24.0));
    }

    [Test]
    public void TemperaturesOfTheClimate()
    {
        Assert.AreEqual(0f, WeatherModel.Celsius(WeatherModel.FreezingClimate), 0.5f);
        Assert.AreEqual(WeatherModel.MildCelsius, WeatherModel.Celsius(WeatherModel.MildClimate), 0.5f);
        float before = float.MinValue;
        for (int i = 0; i <= 20; i++)
        {
            float here = WeatherModel.Celsius(i / 20f);
            Assert.Greater(here, before, "warmer climate, warmer air");
            before = here;
        }
        Assert.Less(WeatherModel.Celsius(0f), -15f);
        Assert.Greater(WeatherModel.Celsius(1f), 35f);
    }

    [Test]
    public void NoRainInTheFrostAndNoneInASandstorm()
    {
        for (int land = 0; land < Lands.Length; land++)
            foreach (WeatherState s in Days(land))
            {
                Assert.IsFalse(s.Rain > 0.1f && s.Temperature < -3f, $"{Lands[land].name}: rain at {s.Temperature:0.0} °C");
                Assert.IsFalse(s.Snow > 0.1f && s.Temperature > 6f, $"{Lands[land].name}: snow at {s.Temperature:0.0} °C");
                Assert.IsFalse(s.Dust > 0.35f && s.Rain > 0.1f, $"{Lands[land].name}: rain in a sandstorm");
                Assert.IsFalse(float.IsNaN(s.Temperature) || s.WindSpeed < 0f || s.WindSpeed > 45f, $"{Lands[land].name}: wind {s.WindSpeed}");
            }
    }

    [Test]
    public void EveryLandGetsItsOwnWeather()
    {
        float Share(int land, System.Func<WeatherState, bool> what)
        {
            int n = 0, all = 0;
            foreach (WeatherState s in Days(land))
            {
                all++;
                if (what(s))
                    n++;
            }
            return (float)n / all;
        }
        Assert.Greater(Share(0, s => s.Snow > 0.2f), 0.08f, "it snows in the tundra");
        Assert.AreEqual(0f, Share(0, s => s.Rain > 0.1f), "and never rains there");
        Assert.Greater(Share(5, s => s.Rain > 0.3f), 0.15f, "it rains a lot in the jungle");
        Assert.Greater(Share(6, s => s.Dust > 0.5f), 0.04f, "sandstorms in the desert");
        Assert.Less(Share(6, s => s.Rain > 0.3f), 0.08f, "hardly any rain there");
        Assert.AreEqual(0f, Share(6, s => s.Snow > 0.05f), "and no snow");
        Assert.Greater(Share(3, s => s.Thunder > 0.35f), 0.01f, "thunderstorms over the meadows");
    }

    [Test]
    public void GustsComeAndGoAndAreTheSameEverywhere()
    {
        var one = new WeatherModel { Seed = 7 };
        var other = new WeatherModel { Seed = 7 };
        int high = 0, low = 0;
        for (double t = 0; t < 600; t += 0.5)
        {
            float gust = one.Gust(1200f, -300f, t);
            Assert.AreEqual(gust, other.Gust(1200f, -300f, t));
            Assert.IsTrue(gust >= 0f && gust <= 1f);
            if (gust > 0.7f) high++;
            if (gust < 0.4f) low++;
        }
        Assert.Greater(high, 40);
        Assert.Greater(low, 200, "more lull than gust");
    }

    // ------------------------------------------------------------------ storms

    private static WeatherState Storm(float x, float z, double time) => new WeatherState { Thunder = 1f, Rain = 1f, Clouds = 1f, Tornado = 1f, Temperature = 20f };

    [Test]
    public void LightningIsTheSameHoweverOftenOneLooks()
    {
        var whole = new List<WeatherEvents.Strike>();
        var some = new List<WeatherEvents.Strike>();
        for (double t = 1000.0; t < 1300.0; t += 20.0)
        {
            WeatherEvents.Strikes(t, t + 20.0, 50f, 80f, 700f, 8f, 42, Storm, some);
            whole.AddRange(some);
        }
        Assert.IsTrue(whole.Count > 15 && whole.Count < 75, $"about 40 in five minutes, not {whole.Count}");
        var pieces = new HashSet<uint>();
        for (double t = 1000.0; t < 1300.0; t += 0.25)
        {
            WeatherEvents.Strikes(t, t + 0.25, 50f, 80f, 700f, 8f, 42, Storm, some);
            foreach (WeatherEvents.Strike s in some)
                Assert.IsTrue(pieces.Add(s.Id), "no strike twice");
        }
        Assert.AreEqual(whole.Count, pieces.Count);
        foreach (WeatherEvents.Strike s in whole)
        {
            Assert.IsTrue(pieces.Contains(s.Id));
            Assert.LessOrEqual(new Vector2(s.X - 50f, s.Z - 80f).magnitude, 700.5f);
        }

        // Somebody else, 300 metres away, sees the same strikes where both can see.
        var theirs = new List<WeatherEvents.Strike>();
        for (double t = 1000.0; t < 1300.0; t += 20.0)
        {
            WeatherEvents.Strikes(t, t + 20.0, 350f, 80f, 700f, 8f, 42, Storm, some);
            theirs.AddRange(some);
        }
        foreach (WeatherEvents.Strike s in whole)
            if (new Vector2(s.X - 350f, s.Z - 80f).magnitude < 699f)
                Assert.IsTrue(theirs.Exists(o => o.Id == s.Id && o.X == s.X && o.Z == s.Z && o.Time == s.Time));
    }

    [Test]
    public void NoLightningWithoutAThunderstorm()
    {
        var found = new List<WeatherEvents.Strike>();
        WeatherEvents.Strikes(0.0, 600.0, 0f, 0f, 700f, 8f, 42, (x, z, t) => new WeatherState { Rain = 1f, Clouds = 1f }, found);
        Assert.AreEqual(0, found.Count);
    }

    [Test]
    public void ATornadoIsTheSameForEverybody()
    {
        var mine = new WeatherEvents.Watch();
        var theirs = new WeatherEvents.Watch();
        var a = new List<WeatherEvents.Tornado>();
        var b = new List<WeatherEvents.Tornado>();
        int seen = 0;
        for (double t = 0; t < 4000 && seen < 5; t += 20)
        {
            a.Clear();
            b.Clear();
            mine.Around(0f, 0f, 1500f, t, 42, Storm, a);
            theirs.Around(200f, 100f, 1500f, t, 42, Storm, b);
            foreach (WeatherEvents.Tornado one in a)
            {
                if (!one.At(t, out Vector2 place, out float strength) || strength < 0.2f || (place - new Vector2(200f, 100f)).magnitude > 1200f)
                    continue;
                Assert.IsTrue(b.Exists(o => o.Id == one.Id && o.At(t, out Vector2 p, out float s) && p == place && s == strength));
                seen++;
            }
        }
        Assert.Greater(seen, 0, "in an everlasting storm there are some");
    }

    [Test]
    public void CalledLightningReachesTheClients()
    {
        var server = Make("Server").AddComponent<WeatherSystem>();
        var client = Make("Client").AddComponent<WeatherSystem>();
        int warnings = 0;
        Vector3 where = Vector3.zero;
        float left = 0f;
        client.LightningComing += (place, seconds) =>
        {
            warnings++;
            where = place;
            left = seconds;
        };
        server.WeatherTime = 100.0;
        server.CallLightning(new Vector3(9f, 0f, 9f), 1.5f);
        // Strikes from before somebody joined are over.
        client.ApplySyncState(server.CaptureSyncState(10.0), 10.0);
        Assert.AreEqual(0, warnings);

        WeatherSyncState before = server.CaptureSyncState(10.0);
        server.CallLightning(new Vector3(5f, 1f, 7f), 1.5f);
        WeatherSyncState now = server.CaptureSyncState(10.0);
        Assert.IsTrue(now.DiffersBeyondClock(before), "sent at once");
        client.ApplySyncState(now, 10.2);
        Assert.AreEqual(1, warnings);
        Assert.AreEqual(new Vector3(5f, 1f, 7f), where);
        Assert.AreEqual(1.3f, left, 0.05f, "what the message took on its way is gone");
        client.ApplySyncState(now, 10.4);
        Assert.AreEqual(1, warnings, "once");
    }

    // ------------------------------------------------------------------ the players

    [Test]
    public void AFireWarmsThoseNearIt()
    {
        var fire = Make("Fire").AddComponent<HeatSource>();
        fire.degrees = 40f;
        fire.fullWithin = 1f;
        fire.reach = 9f;
        Assert.AreEqual(40f, fire.GivenAt(new Vector3(0.5f, 0f, 0f)), 1e-3f);
        Assert.AreEqual(0f, fire.GivenAt(new Vector3(9f, 0f, 0f)), 1e-3f);
        float near = fire.GivenAt(new Vector3(3f, 0f, 0f)), far = fire.GivenAt(new Vector3(6f, 0f, 0f));
        Assert.IsTrue(near < 40f && far < near && far > 0f);
        Assert.AreEqual(-10f, HeatSource.Warm(new Vector3(500f, 0f, 0f), -10f), 1e-4f, "nothing far away from it");
    }

    [Test]
    public void ItFeelsColderInTheWindAndMilderUnderARoof()
    {
        var effects = Make("Effects").AddComponent<PlayerWeatherEffects>();
        var weather = new WeatherState { Temperature = 4f, WindSpeed = 12f };
        float open = effects.FeltTemperature(weather, false, false), roof = effects.FeltTemperature(weather, true, false);
        Assert.Less(open, 4f);
        Assert.Greater(roof, 4f);
        Assert.AreEqual(4f, effects.FeltTemperature(weather, false, true), 1e-4f, "no wind under water");
    }

    // ------------------------------------------------------------------ sounds

    [Test]
    public void SoundsAreAudibleAndDoNotClip()
    {
        foreach (WeatherSounds.Kind kind in System.Enum.GetValues(typeof(WeatherSounds.Kind)))
        {
            float[] sound = WeatherSounds.Make(kind);
            Assert.Greater(sound.Length, WeatherSounds.Rate / 10, kind.ToString());
            double sum = 0.0;
            foreach (float x in sound)
            {
                Assert.IsTrue(x >= -1f && x <= 1f, $"{kind}: {x}");
                sum += x * x;
            }
            Assert.Greater(System.Math.Sqrt(sum / sound.Length), 0.015, $"{kind} can be heard");
        }
    }

    // ------------------------------------------------------------------ on the screen

    [Test]
    public void EveryWeatherHasANameAndAPicture()
    {
        foreach (WeatherType type in System.Enum.GetValues(typeof(WeatherType)))
        {
            Assert.IsNotEmpty(WeatherText.Name(new WeatherState { Rain = 1f, Clouds = 1f }, type), type.ToString());
            Assert.IsNotNull(WeatherIcons.For(type), type.ToString());
            if (WeatherText.Severity(type) >= 2)
                Assert.IsNotEmpty(WeatherText.Warning(type), $"{type} is dangerous: the player is told");
        }
        foreach (ElementType element in System.Enum.GetValues(typeof(ElementType)))
            Assert.IsNotNull(WeatherIcons.For(element, true), element.ToString());
        Assert.AreEqual("soon", WeatherText.In(20f));
        Assert.AreEqual("in 3 min", WeatherText.In(180f));
    }

    private PlayerHUD Hud(out RectTransform root)
    {
        root = (RectTransform)Make("Canvas", typeof(RectTransform), typeof(Canvas)).transform;
        root.sizeDelta = new Vector2(1920f, 1080f);
        GameObject holder = Make("HUD");
        holder.SetActive(false);
        return holder.AddComponent<PlayerHUD>();
    }

    [Test]
    public void TheWeatherPanelHasAllItsPartsInTheCorner()
    {
        PlayerHUD hud = Hud(out RectTransform root);
        HudWeather panel = HudWeather.Build(root, hud);
        foreach (Object part in new Object[] { panel.icon, panel.nameText, panel.temperatureText, panel.feelsText, panel.windArrow, panel.windText, panel.shelterIcon, panel.shelterText, panel.clockText, panel.nextText, panel.glow })
            Assert.IsNotNull(part);
        var rect = (RectTransform)panel.transform;
        Assert.AreEqual(Vector2.one, rect.anchorMin);
        Assert.AreEqual(Vector2.one, rect.pivot);
        Assert.Less(rect.anchoredPosition.x, 0f);
        foreach (Graphic g in panel.GetComponentsInChildren<Graphic>(true))
            Assert.IsFalse(g.raycastTarget, $"{g.name} does not catch the mouse");
    }

    [Test]
    public void AShapeKeepsThePictureItWasGiven()
    {
        // The keeper of code-made pictures starts out as a rounded rectangle: circles, rings and glows were all drawn as one.
        PlayerHUD hud = Hud(out RectTransform root);
        Assert.AreEqual(HudStyle.Circle(), HudStyle.Image("Circle", root, Color.white, HudStyle.Circle()).sprite);
        Image ring = HudStyle.Image("Ring", root, Color.white, HudStyle.Ring());
        Assert.AreEqual(HudStyle.Ring(), ring.sprite);
        Assert.AreEqual(Image.Type.Simple, ring.type);
        ring.GetComponent<HudShape>().Apply();
        Assert.AreEqual(HudStyle.Ring(), ring.sprite, "also when it is put back after loading");
        Assert.IsNotNull(hud);
    }

    [Test]
    public void StatusesShowTheirNamesBadOnesFirst()
    {
        PlayerHUD hud = Hud(out RectTransform root);
        GameObject player = Make("Player");
        var timed = player.AddComponent<TimedStatModifiers>();
        timed.SetReplicatedView(new List<TimedStatModifiers.View>
        {
            new TimedStatModifiers.View { name = "Blessing", debuff = false, element = ElementType.Holy, duration = 60f, remaining = 50f },
            new TimedStatModifiers.View { name = "Soaked", debuff = true, element = ElementType.Water, duration = 20f, remaining = 12f },
            new TimedStatModifiers.View { name = "Frostbite", debuff = true, element = ElementType.Ice, duration = 8f, remaining = 6f },
        });
        HudStatusEffects strip = HudStatusEffects.Build(root, hud);
        strip.followStatusFrame = false;
        strip.Bind(hud, player, null);
        strip.Tick();
        var names = new List<string>();
        foreach (Transform label in strip.list)
            if (label.gameObject.activeSelf && label.Find("Name") != null)
                names.Add(label.Find("Name").GetComponent<TextMeshProUGUI>().text);
        CollectionAssert.AreEquivalent(new[] { "Soaked", "Frostbite", "Blessing" }, names);
        Assert.AreEqual("Blessing", names[2]);
    }

    [Test]
    public void ThePlayerChoosesHowMuchWeatherIsDrawn()
    {
        int before = GameSettings.WeatherQuality;
        try
        {
            GameSettings.SetWeatherQuality(0);
            Assert.AreEqual(0, GameSettings.WeatherQuality);
            GameSettings.SetWeatherQuality(9);
            Assert.AreEqual(2, GameSettings.WeatherQuality, "no more than High");
        }
        finally
        {
            GameSettings.SetWeatherQuality(before);
        }
    }
}
#endif
