using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// What injuries do to the local player's sight (Injury Settings ▸ Show Screen Effects):
/// <list type="bullet">
/// <item>the sight each injury stage takes (<see cref="InjuryController.Vision"/>: a hurt or blinded eye, a haze, blur,
/// tunnel vision, double vision, a dizzy sway, faded colours, glare...) goes to the <see cref="SightScreen"/>, which shows
/// it in the camera's picture and never over the interface;</item>
/// <item>losing a lot of blood closes the edges in by itself, redder the lower the health, with the heartbeat;</item>
/// <item>a short red flash at the edges when a new injury appears.</item>
/// </list>
/// Purely visual: the gameplay side is the injury stages' consequences. The blood and the flash are plain UI overlays
/// just above the sight (<see cref="ScreenOrder.Injuries"/>), still under the HUD and every window. Created by the
/// player's <see cref="InjuryController"/>, which works out the sight from each stage's Vision.
/// </summary>
public class InjuryScreenEffect : MonoBehaviour
{
    [SerializeField] private InjuryController injuries;
    [SerializeField] private Image tunnel;
    [SerializeField] private Image flash;

    private float flashShown, bloodShown;
    private int knownInjuries = -1;
    private bool submitted;

    private static readonly Color BloodDark = new Color(0.16f, 0.01f, 0.02f, 1f);
    private static readonly Color FlashColor = new Color(0.75f, 0.05f, 0.05f, 1f);

    public static InjuryScreenEffect Create(InjuryController owner)
    {
        if (owner == null)
            return null;
        Canvas canvas = UITheme.Canvas("Injury Screen", ScreenOrder.Injuries);
        GraphicRaycaster raycaster = canvas.GetComponent<GraphicRaycaster>();
        if (raycaster != null)
            raycaster.enabled = false;
        var fx = canvas.gameObject.AddComponent<InjuryScreenEffect>();
        fx.injuries = owner;
        fx.tunnel = HudStyle.Image("Blood Loss", canvas.transform, Clear(BloodDark), SightSprites.Vignette);
        HudStyle.Stretch(fx.tunnel.rectTransform);
        fx.flash = HudStyle.Image("Flash", canvas.transform, Clear(FlashColor), SightSprites.Vignette);
        HudStyle.Stretch(fx.flash.rectTransform);
        return fx;
    }

    private static Color Clear(Color c) => new Color(c.r, c.g, c.b, 0f);

    /// <summary>Redraws (called by the controller every frame).</summary>
    public void Tick()
    {
        if (injuries == null || tunnel == null)
            return;
        CombatEntity e = injuries.Entity;
        bool dead = e != null && e.IsDead;

        // The sight of the injuries: shown by the sight screen, in the camera's picture.
        InjuryVision v = dead ? default : injuries.Vision;
        if (v.Any)
        {
            SightScreen.SetSight(this, v);
            submitted = true;
        }
        else if (submitted)
        {
            SightScreen.ClearSight(this);
            submitted = false;
        }

        // Blood loss: the less health is left while bleeding, the more the edges close in.
        float blood = 0f;
        if (!dead && e != null && injuries.IsBleeding)
        {
            float heavy = Mathf.Clamp01(injuries.BleedingPerSecond / Mathf.Max(0.01f, injuries.Settings.bleeding.heavyBleedingPerSecond));
            blood = Mathf.InverseLerp(0.75f, 0.15f, e.HealthRatio) * Mathf.Lerp(0.6f, 1f, heavy);
        }

        // A new injury: a short red flash at the edges.
        int count = injuries.VisibleInjuryCount + injuries.LostCount;
        if (knownInjuries >= 0 && count > knownInjuries && !dead)
            flashShown = 1f;
        knownInjuries = count;

        float dt = Time.unscaledDeltaTime;
        bloodShown = Mathf.MoveTowards(bloodShown, blood, dt * 0.4f);
        flashShown = Mathf.MoveTowards(flashShown, 0f, dt * 1.6f);

        float heartbeat = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 5.2f);
        float edges = Mathf.Clamp01(bloodShown * heartbeat);
        Set(tunnel, BloodDark, edges);
        if (tunnel.enabled)
        {
            // The more it closes in, the further the dark reaches toward the middle.
            float reach = 1f + (1f - edges) * 0.35f;
            tunnel.rectTransform.localScale = new Vector3(reach, reach, 1f);
        }
        Set(flash, FlashColor, flashShown * 0.55f);
    }

    private static void Set(Image img, Color color, float alpha)
    {
        if (img == null)
            return;
        bool on = alpha > 0.004f;
        if (img.enabled != on)
            img.enabled = on;
        if (on)
            img.color = new Color(color.r, color.g, color.b, alpha);
    }

    private void OnDisable()
    {
        flashShown = bloodShown = 0f;
        knownInjuries = -1;
        Set(tunnel, BloodDark, 0f);
        Set(flash, FlashColor, 0f);
        if (submitted)
        {
            SightScreen.ClearSight(this);
            submitted = false;
        }
    }

    private void OnDestroy()
    {
        SightScreen.ClearSight(this);
    }
}
