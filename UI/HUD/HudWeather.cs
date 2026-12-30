using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The weather panel of the HUD (top right): a picture and the name of the weather where the player is, the air temperature and what it
/// feels like (blue when the body is losing warmth, orange when it is too hot), which way the wind blows as seen from here and how
/// strong it is, whether the player is under a roof, the hour, and a line for what is coming: the forecast of the next minutes, a
/// tornado and where it is, lightning about to strike. Built by <b>Player HUD ▸ Build Weather UI</b> or when the game starts; every part
/// can be moved, restyled, replaced or left empty. Hidden where there is no weather (a dungeon, a scene without a Weather System).
/// </summary>
public class HudWeather : MonoBehaviour
{
    [Header("Parts")]
    public Image icon;
    public TextMeshProUGUI nameText;
    public TextMeshProUGUI temperatureText;
    [Tooltip("What the air feels like with the wind and the wet (shown when it differs from the air temperature).")]
    public TextMeshProUGUI feelsText;
    [Tooltip("Points where the wind blows to: up = away from you, down = into your face.")]
    public RectTransform windArrow;
    public TextMeshProUGUI windText;
    public Image shelterIcon;
    public TextMeshProUGUI shelterText;
    public TextMeshProUGUI clockText;
    [Tooltip("The line for the forecast and warnings; the panel is lower while it is empty.")]
    public TextMeshProUGUI nextText;
    [Tooltip("Lights up behind the picture in dangerous weather.")]
    public Image glow;

    [Header("What it shows")]
    [Tooltip("What the weather will be like in the next minutes.")]
    public bool showForecast = true;
    [Tooltip("The hour of the day, when the scene has a clock.")]
    public bool showClock = true;
    [Tooltip("Tell the player in the message line when dangerous weather begins.")]
    public bool announceDanger = true;
    [Tooltip("How far ahead the forecast looks (minutes).")]
    [Range(1f, 15f)] public float forecastMinutes = 6f;

    private const float Width = 296f, High = 112f, Low = 84f;
    private static readonly Color Cold = new Color(0.56f, 0.82f, 1f), Hot = new Color(1f, 0.62f, 0.32f), Safe = new Color(0.62f, 0.88f, 0.56f);

    private HudPalette palette = new HudPalette();
    private RectTransform rect;
    private Vector2 margin;
    private bool placed;
    private GameObject player;
    private InventoryManager inventory;
    private BodyHeatManager heat;
    private CombatEntity entity;
    private WeatherSystem listening;
    private PlayerWeatherEffects effects;

    private WeatherType shown, pending;
    private float pendingSince, nextTexts, nextForecast, arrowAngle, height = Low, strikeUntil, quietUntil;
    private bool any, shownNight, danger, outside = true;
    private float nextRealmLook;
    private Vector3 strikeAt;
    private string forecast = "";
    private int forecastSeverity;

    // ------------------------------------------------------------------ build

    public static HudWeather Build(Transform parent, PlayerHUD hud)
    {
        HudPalette p = hud.palette;
        Image frame = HudStyle.Frame("HUD Weather", parent, p, 16);
        var w = frame.gameObject.AddComponent<HudWeather>();
        HudStyle.Place(frame.rectTransform, Vector2.one, Vector2.one, new Vector2(-hud.margin.x, -hud.margin.x), new Vector2(Width, High));
        Transform t = frame.transform;
        var top = new Vector2(0f, 1f);

        w.glow = HudStyle.Image("Glow", t, Color.clear, HudStyle.Glow());
        HudStyle.Place(w.glow.rectTransform, top, new Vector2(0.5f, 0.5f), new Vector2(42f, -42f), new Vector2(104f, 104f));
        w.icon = HudStyle.Image("Icon", t, Color.white, WeatherIcons.For(WeatherType.Cloudy));
        HudStyle.Place(w.icon.rectTransform, top, top, new Vector2(12f, -11f), new Vector2(60f, 60f));
        w.icon.preserveAspect = true;

        w.nameText = Line("Name", "Cloudy", 18f, p.text, 84f, -10f, 130f, 24f, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        w.nameText.enableAutoSizing = true;
        w.nameText.fontSizeMin = 12f;
        w.nameText.fontSizeMax = 18f;
        w.temperatureText = Line("Temperature", "14°", 24f, p.text, 214f, -9f, 68f, 26f, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        w.feelsText = Line("Feels Like", "feels like 9°", 13f, p.muted, 84f, -33f, 130f, 18f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        w.clockText = Line("Clock", "14:20", 13f, p.muted, 214f, -34f, 68f, 18f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);

        Image arrow = HudStyle.Image("Wind", t, p.text, WeatherIcons.Arrow());
        HudStyle.Place(arrow.rectTransform, top, new Vector2(0.5f, 0.5f), new Vector2(93f, -65f), new Vector2(18f, 18f));
        w.windArrow = arrow.rectTransform;
        w.windText = Line("Wind Speed", "8 m/s", 13f, p.text, 108f, -56f, 74f, 18f, TextAlignmentOptions.MidlineLeft, FontStyles.Normal);
        w.shelterIcon = HudStyle.Image("Shelter", t, Safe, WeatherIcons.Roof());
        HudStyle.Place(w.shelterIcon.rectTransform, top, new Vector2(0.5f, 0.5f), new Vector2(214f, -65f), new Vector2(17f, 17f));
        w.shelterText = Line("Shelter Text", "Sheltered", 13f, Safe, 212f, -56f, 70f, 18f, TextAlignmentOptions.MidlineRight, FontStyles.Normal);
        w.nextText = Line("Coming", "Thunderstorm in 3 min", 14f, p.accent, 14f, -84f, 268f, 20f, TextAlignmentOptions.Midline, FontStyles.Bold);
        return w;

        TextMeshProUGUI Line(string name, string text, float size, Color color, float x, float y, float width, float lineHeight, TextAlignmentOptions align, FontStyles style)
        {
            TextMeshProUGUI line = HudStyle.Text(name, t, text, size, color, align, style);
            HudStyle.Place(line.rectTransform, top, top, new Vector2(x, y), new Vector2(width, lineHeight));
            return line;
        }
    }

    // ------------------------------------------------------------------ runtime

    /// <summary>Connects the panel to the player (the game started).</summary>
    public void Bind(PlayerHUD hud, GameObject playerRoot, InventoryManager playerInventory)
    {
        palette = hud.palette;
        player = playerRoot;
        inventory = playerInventory;
        heat = playerRoot != null ? playerRoot.GetComponentInChildren<BodyHeatManager>(true) : null;
        entity = playerRoot != null ? playerRoot.GetComponentInChildren<CombatEntity>(true) : null;
        rect = (RectTransform)transform;
        margin = hud.margin;
        // Where it was built it makes room for the city's timer above it; moved to another corner it stays there.
        placed = rect.anchorMin == Vector2.one && rect.anchorMax == Vector2.one && Mathf.Abs(rect.anchoredPosition.x + margin.x) < 1f && Mathf.Abs(rect.anchoredPosition.y + margin.x) < 1f;
        any = false;
        nextTexts = nextForecast = 0f;
    }

    private void OnDestroy() => Listen(null);

    private void Listen(WeatherSystem to)
    {
        if (listening == to)
            return;
        if (listening != null)
            listening.LightningComing -= OnLightningComing;
        listening = to;
        effects = to != null ? to.GetComponent<PlayerWeatherEffects>() : null;
        if (to != null)
            to.LightningComing += OnLightningComing;
    }

    private void OnLightningComing(Vector3 where, float seconds)
    {
        if (player == null || (where - player.transform.position).sqrMagnitude > 14f * 14f)
            return;
        strikeAt = where;
        strikeUntil = Time.time + seconds;
        nextTexts = 0f;
    }

    /// <summary>Called every frame by the Player HUD.</summary>
    public void Tick()
    {
        WeatherSystem w = WeatherSystem.Instance;
        bool show = w != null && w.isActiveAndEnabled && player != null && !ProceduralDungeon.DungeonSession.InDungeon;
        if (show && Time.unscaledTime >= nextRealmLook)
        {
            // On a host the world and its weather go on while this player is in the city.
            nextRealmLook = Time.unscaledTime + 0.5f;
            outside = MobRealms.IsInRealm(w.gameObject.scene, player);
        }
        show &= outside;
        Listen(show ? w : null);
        if (gameObject.activeSelf != show)
            gameObject.SetActive(show);
        if (!show)
        {
            any = false;
            return;
        }

        WeatherState now = w.Current;
        Follow(now.Type, w.Exposure < 0.4f);
        float dt = Time.unscaledDeltaTime;
        if (Time.unscaledTime >= nextTexts)
        {
            nextTexts = Time.unscaledTime + 0.25f;
            Texts(w, now);
        }

        if (windArrow != null)
        {
            Camera cam = Camera.main;
            Vector3 ahead = cam != null ? cam.transform.forward : player.transform.forward;
            float to = Vector2.SignedAngle(new Vector2(ahead.x, ahead.z), now.WindDirection);
            arrowAngle = Mathf.LerpAngle(arrowAngle, to, 1f - Mathf.Exp(-6f * dt));
            // In gusts it trembles.
            float shakes = Mathf.Clamp01((now.WindSpeed - 6f) / 14f) * w.Gust * 5f * GameSettings.MotionScale;
            windArrow.localRotation = Quaternion.Euler(0f, 0f, arrowAngle + shakes * Mathf.Sin(Time.unscaledTime * 23f));
        }
        int severity = WeatherText.Severity(shown);
        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (danger ? 7f : 3f));
        if (glow != null)
        {
            Color warn = palette.warning;
            warn.a = danger ? 0.3f + 0.35f * pulse : severity >= 3 ? 0.12f + 0.14f * pulse : 0f;
            glow.color = Color.Lerp(glow.color, warn, 1f - Mathf.Exp(-8f * dt));
        }
        if (nextText != null && danger)
            nextText.color = Color.Lerp(palette.warning, palette.text, pulse * 0.6f);

        // Lower while there is nothing in the last line.
        float wanted = nextText != null && nextText.text.Length > 0 ? High : Low;
        height = Mathf.MoveTowards(height, wanted, dt * 160f);
        if (placed)
        {
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, height);
            rect.anchoredPosition = new Vector2(-margin.x, -margin.x - HubWorld.HubWorldHud.CornerHeight);
        }
    }

    // The name and picture follow a moment later: between two kinds of weather they would flicker.
    private void Follow(WeatherType type, bool indoors)
    {
        if (type != pending)
        {
            pending = type;
            pendingSince = Time.time;
        }
        bool night = WorldTime.IsNight;
        bool changes = pending != shown && Time.time - pendingSince > 1.5f;
        if (any && !changes && night == shownNight)
            return;
        if (changes && any)
            Announce(pending, indoors);
        shown = any && !changes ? shown : pending;
        shownNight = night;
        any = true;
        nextTexts = nextForecast = 0f;
        if (icon != null)
            icon.sprite = WeatherIcons.For(shown, night);
    }

    private void Announce(WeatherType type, bool indoors)
    {
        string warning = indoors && type != WeatherType.Tornado ? "" : WeatherText.Warning(type); // under a roof there is nothing to run from
        // Not twice in a row when a storm comes and goes, and not to somebody who is in it already.
        if (!announceDanger || warning.Length == 0 || inventory == null || Time.time < quietUntil && WeatherText.Severity(type) <= WeatherText.Severity(shown))
            return;
        quietUntil = Time.time + 45f;
        inventory.ShowMessage(warning, InventoryFeedback.Kind.Warning);
    }

    private void Texts(WeatherSystem w, in WeatherState now)
    {
        Set(nameText, WeatherText.Name(now, shown, shownNight));

        if (effects == null)
            effects = w.GetComponent<PlayerWeatherEffects>();
        bool sheltered = w.Exposure < 0.4f;
        if (effects != null && entity != null && effects.TryGetPlayerWeather(entity, out _, out bool roofed))
            sheltered = roofed;
        float air = now.Temperature, felt = air;
        if (heat != null && heat.HasEnvironment)
            felt = heat.EnvironmentCelsius;
        else if (effects != null)
            felt = effects.FeltTemperature(now, sheltered, false);
        Set(temperatureText, $"{Mathf.RoundToInt(air)}°");
        bool differs = Mathf.Abs(felt - air) >= 1.5f;
        Set(feelsText, differs ? $"feels like {Mathf.RoundToInt(felt)}°" : "");
        if (temperatureText != null)
            temperatureText.color = Comfort(felt, palette.text);
        if (feelsText != null)
            feelsText.color = Comfort(felt, palette.muted);

        Set(windText, now.WindSpeed < 1.5f ? "calm" : $"{Mathf.RoundToInt(now.WindSpeed)} m/s");
        if (windArrow != null && windArrow.gameObject.activeSelf != now.WindSpeed >= 1.5f)
            windArrow.gameObject.SetActive(now.WindSpeed >= 1.5f);

        int severity = WeatherText.Severity(shown);
        bool open = !sheltered && severity >= 2;
        Set(shelterText, sheltered ? "Sheltered" : open ? "In the open" : "");
        if (shelterText != null)
            shelterText.color = sheltered ? Safe : palette.warning;
        if (shelterIcon != null && shelterIcon.gameObject.activeSelf != sheltered)
            shelterIcon.gameObject.SetActive(sheltered);

        float hour = showClock ? WorldTime.Hour : -1f;
        Set(clockText, hour >= 0f ? $"{Mathf.FloorToInt(hour):00}:{Mathf.FloorToInt(hour % 1f * 6f)}0" : "");
        Coming(w, now);
    }

    private Color Comfort(float celsius, Color usual)
    {
        float ideal = heat != null ? heat.IdealCelsius : 18f, range = heat != null ? heat.ToleranceCelsius : 8f;
        if (celsius < ideal - range)
            return Color.Lerp(usual, Cold, 0.45f + 0.55f * Mathf.Clamp01((ideal - range - celsius) / 10f));
        return celsius > ideal + range ? Color.Lerp(usual, Hot, 0.45f + 0.55f * Mathf.Clamp01((celsius - ideal - range) / 10f)) : usual;
    }

    // The last line: what is dangerous right now, else what is coming.
    private void Coming(WeatherSystem w, in WeatherState now)
    {
        danger = true;
        if (Time.time < strikeUntil && (strikeAt - player.transform.position).sqrMagnitude < 9f * 9f)
        {
            Set(nextText, "The air crackles! Get away!");
            return;
        }
        if (w.TornadoPosition.HasValue)
        {
            Vector3 to = w.TornadoPosition.Value - player.transform.position;
            to.y = 0f;
            float far = to.magnitude;
            if (far < 500f)
            {
                Set(nextText, $"Tornado {Mathf.Max(10, Mathf.RoundToInt(far / 10f) * 10)} m {Side(to)}");
                return;
            }
        }
        danger = false;
        if (showForecast && !w.IsForced && Time.unscaledTime >= nextForecast)
        {
            nextForecast = Time.unscaledTime + 4f;
            Forecast(w);
        }
        if (!showForecast || w.IsForced)
            forecast = "";
        Set(nextText, forecast);
        if (nextText != null)
            nextText.color = forecastSeverity >= 3 ? palette.warning : forecastSeverity >= 1 ? palette.accent : palette.muted;
    }

    // The weather is a function of place and time: a look ahead is always right (as long as the player stays about here).
    private void Forecast(WeatherSystem w)
    {
        forecast = "";
        forecastSeverity = 0;
        Vector3 here = player.transform.position;
        WeatherClimate climate = w.SampleClimate(here);
        int nowBad = WeatherText.Severity(shown);
        const float Step = 20f;
        int steps = Mathf.CeilToInt(forecastMinutes * 60f / Step), worst = nowBad;
        float better = -1f, worse = -1f;
        WeatherType comes = shown;
        float comesStrong = 0f;
        for (int i = 1; i <= steps; i++)
        {
            WeatherState then = w.Evaluate(here, w.WeatherTime + i * Step * w.WeatherTimeScale, climate);
            int bad = WeatherText.Severity(then.Type);
            if (bad > worst)
            {
                // The first thing that is worse than now - and what it grows into within a minute.
                if (worse < 0f)
                    worse = i * Step;
                if (i * Step - worse > 60f)
                    break;
                worst = bad;
                comes = then.Type;
                comesStrong = Mathf.Max(then.Rain, then.Snow);
            }
            if (better < 0f && worse < 0f && nowBad > 0 && bad == 0)
                better = i * Step;
        }
        if (worse > 0f)
        {
            forecastSeverity = worst;
            string name = comes == WeatherType.Rain && comesStrong > 0.75f ? "Heavy Rain" : comes == WeatherType.HeatWave ? "Heat Wave" : comes.ToString();
            forecast = $"{name} {WeatherText.In(worse)}";
        }
        else if (better > 0f)
            forecast = $"Clearing {WeatherText.In(better)}";
    }

    // Where something is, seen from the camera.
    private static string Side(Vector3 to)
    {
        Camera cam = Camera.main;
        if (cam == null)
            return "away";
        Vector3 ahead = cam.transform.forward;
        float angle = Vector2.SignedAngle(new Vector2(ahead.x, ahead.z), new Vector2(to.x, to.z));
        float off = Mathf.Abs(angle);
        return off < 40f ? "ahead" : off > 140f ? "behind you" : angle > 0f ? "to the left" : "to the right";
    }

    private static void Set(TextMeshProUGUI line, string text)
    {
        if (line != null && line.text != text)
            line.text = text;
    }
}
