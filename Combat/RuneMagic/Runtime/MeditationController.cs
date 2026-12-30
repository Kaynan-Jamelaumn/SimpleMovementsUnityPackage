using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>
    /// The rune user's Meditate input (design spec 15.1): press it to meditate (the efficient way to stabilize the soul),
    /// press it again, move, or get hit to stop. While meditating or performing a ritual the screen shows the soul and how
    /// fast it recovers; messages about the soul (a refused meditation, a finished ritual, a collapse) appear here too.
    /// Only the locally controlled player reads input; in a network session the request goes to the server.
    /// <para>Input: the Input System only - an assigned Input Action, else the action named in the Rune Magic Database
    /// (Settings ▸ Meditate Action, "Meditate") in the player's Input Actions asset. No key is fixed in code: bind the
    /// action in the Input Actions editor (players rebind it in Key Bindings). Players that are not rune users ignore it.</para>
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("SimpleMovements/Rune Magic/Meditation Controller")]
    public class MeditationController : MonoBehaviour
    {
        [Tooltip("Optional: the Meditate action of your Input Actions asset. Empty = the action named in the Rune Magic Database (Settings ▸ Meditate Action).")]
        [SerializeField] private InputActionReference meditateAction;
        [Tooltip("Show the soul while meditating and soul messages (local player).")]
        [SerializeField] private bool showScreen = true;
        [Tooltip("Seconds a soul message stays on screen.")]
        [SerializeField, Min(0.5f)] private float messageSeconds = 2.5f;

        private RuneSoul soul;
        private CombatEntity entity;
        private CombatInputBinding input;
        private float retryInputAt;
        private Canvas canvas;
        private CanvasGroup group, aura, cardGroup;
        private Image dim, vignette;
        private RectTransform card, soulRow, deepMark;
        private RuneMeter soulMeter;
        private TextMeshProUGUI text;
        private int seenMessage = -1;
        private string message;
        private float messageUntil;
        private float shown;
        private int fitMode;
        private float cardWidth;
        private string measured;
        private static string accentHex, mutedHex, faintHex, warnHex;

        private void OnDisable()
        {
            input?.Dispose();
            input = null;
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (canvas != null) Destroy(canvas.gameObject);
        }

        private bool IsLocal()
        {
            if (entity == null) entity = CombatEntity.Resolve(gameObject);
            if (entity == null) entity = GetComponentInParent<CombatEntity>();
            if (entity == null) return false;
            if (!GameNet.NetAuthority.IsNetworkedObject(entity.gameObject)) return GameNet.NetAuthority.HasLocalPlayer;
            return GameNet.NetAuthority.IsLocallyControlled(entity.gameObject);
        }

        private void Update()
        {
            if (soul == null) soul = RuneSoul.For(this);
            if (soul == null || !IsLocal())
                return;
            RuneSoulView v = soul.View;
            if (seenMessage < 0) seenMessage = v.messageSeq; // only messages from now on
            if (!v.runeUser)
            {
                if (canvas != null && canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false);
                return;
            }
            // The action may come later (the input actions are set up after this component): looked for again now and then.
            if (input != null && !input.HasAny && Time.unscaledTime >= retryInputAt)
            {
                input.Dispose();
                input = null;
            }
            if (input == null)
            {
                input = RuneMagicInput.Player(this, meditateAction, RuneMagicInput.MeditateAction, "Meditate");
                retryInputAt = Time.unscaledTime + 5f;
            }
            if (input != null && input.Pressed)
                Toggle();
            if (v.messageSeq != seenMessage)
            {
                seenMessage = v.messageSeq;
                if (!string.IsNullOrEmpty(v.message))
                {
                    message = v.message;
                    messageUntil = Time.unscaledTime + messageSeconds;
                }
            }
            if (showScreen) DrawScreen(v);
        }

        /// <summary>Starts meditating, or stops meditating / the ritual.</summary>
        public void Toggle()
        {
            if (soul != null)
                soul.RequestMeditation(!soul.View.IsChannelling);
        }

        private string KeyText => RuneMagicInput.KeyLabel(input != null ? input.ReadAction : null, RuneMagicInput.MeditateAction);

        private void DrawScreen(RuneSoulView v)
        {
            bool focused = v.IsChannelling;
            bool talking = Time.unscaledTime < messageUntil;
            if (!focused && !talking && (canvas == null || !canvas.gameObject.activeSelf))
                return;
            if (canvas == null) Build();
            canvas.gameObject.SetActive(true);
            shown = Mathf.MoveTowards(shown, focused ? 1f : 0f, Time.unscaledDeltaTime * 1.5f);
            group.alpha = 1f;
            // A warm dusk over the world while the soul has the focus: a light veil, darker towards the edges, and a rune circle
            // turning slowly behind the words, with a glow that breathes. All of it follows how far the player has settled in.
            dim.color = new Color(0.05f, 0.03f, 0.02f, 0.22f * shown);
            vignette.color = new Color(0.04f, 0.025f, 0.015f, 0.6f * shown);
            aura.alpha = shown;
            cardGroup.alpha = focused || talking ? 1f : shown;
            if (focused)
            {
                EnsureHex();
                string what = v.channel == SoulChannel.Ritual ? $"Ritual: {v.channelName} {v.channelProgress * 100f:0}%"
                    : v.channelProgress < 1f ? "Settling into meditation…" : "Meditating";
                string rate = v.recoveryPerMinute > 0f ? $"  (+{v.recoveryPerMinute:0.#}/min)" : "";
                string deep = v.deepDamage > 0.05f ? $"\n<size=70%><color={warnHex}>Deep damage {v.deepDamage:0.#} (needs specialized healing)</color></size>" : "";
                string line = talking ? $"\n<size=70%>{message}</size>" : "";
                text.text = $"<b><smallcaps><color={accentHex}>{what}</color></smallcaps></b>\n<size=75%><color={mutedHex}>Soul {v.integrity:0.#} / {v.maxIntegrity:0.#} · {v.conditionName}{rate}</color>   <color={faintHex}>[{KeyText}] Stop</color></size>{deep}{line}";
                ShowSoul(v);
                Fit(1);
            }
            else if (talking)
            {
                text.text = message;
                if (soulRow.gameObject.activeSelf) soulRow.gameObject.SetActive(false);
                Fit(2);
            }
            else if (shown <= 0f)
            {
                canvas.gameObject.SetActive(false);
                fitMode = 0;
            }
        }

        // The soul under the words: how full it is (red once collapsed), and the part deep damage has taken from the top.
        private void ShowSoul(RuneSoulView v)
        {
            if (!soulRow.gameObject.activeSelf) soulRow.gameObject.SetActive(true);
            float max = Mathf.Max(0.0001f, v.maxIntegrity);
            soulMeter.Value = v.maxIntegrity > 0f ? v.integrity / max : 0f;
            soulMeter.Color = v.collapseLocked ? RuneUI.Bad : RuneUI.Arcane;
            bool deep = v.deepDamage > 0.05f && v.maxIntegrity > 0f;
            if (deepMark.gameObject.activeSelf != deep) deepMark.gameObject.SetActive(deep);
            if (deep)
            {
                deepMark.anchorMin = new Vector2(Mathf.Clamp01(v.Ceiling / max), 0f);
                deepMark.anchorMax = Vector2.one;
            }
        }

        // The card hugs its words, between a minimum and a maximum width. It only grows while the same kind of text is shown, so
        // it does not twitch as the numbers in it change.
        private void Fit(int mode)
        {
            if (mode != fitMode)
            {
                fitMode = mode;
                cardWidth = 0f;
                measured = null;
            }
            if (measured == text.text) return;
            measured = text.text;
            float needed = text.GetPreferredValues(measured, 100000f, 100000f).x + 68f;
            cardWidth = Mathf.Clamp(Mathf.Max(cardWidth, needed), 420f, 900f);
            card.sizeDelta = new Vector2(cardWidth, card.sizeDelta.y);
        }

        private static void EnsureHex()
        {
            if (accentHex != null) return;
            accentHex = RuneUI.Hex(RuneUI.Accent);
            mutedHex = RuneUI.Hex(RuneUI.Muted);
            faintHex = RuneUI.Hex(RuneUI.Faint);
            warnHex = RuneUI.Hex(RuneUI.Warn);
        }

        private void Build()
        {
            canvas = UITheme.Canvas("Meditation Screen", 54, null);
            group = canvas.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            dim = RuneUI.Img("Dim", canvas.transform, null, Color.clear);
            InventoryUIFactory.Stretch(dim.rectTransform);
            vignette = RuneUI.Img("Vignette", canvas.transform, RuneUIArt.Vignette, Color.clear);
            InventoryUIFactory.Stretch(vignette.rectTransform);

            // Behind the words: the breathing glow, the rune circle and a few motes drifting up.
            RectTransform auraRect = UITheme.Area("Aura", canvas.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(-380f, 160f - 200f), new Vector2(380f, 160f + 200f));
            aura = auraRect.gameObject.AddComponent<CanvasGroup>();
            aura.alpha = 0f;
            aura.blocksRaycasts = false;
            aura.interactable = false;
            Image glow = RuneUI.Img("Breath", auraRect, HudStyle.Glow(), RuneUI.A(RuneUI.Arcane, 0.2f));
            UITheme.Place(glow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-280f, -280f), new Vector2(280f, 280f));
            RunePulse breath = glow.gameObject.AddComponent<RunePulse>();
            breath.target = glow;
            breath.low = 0.1f;
            breath.high = 0.28f;
            breath.seconds = 5f; // a slow breath
            breath.grow = 0.1f;
            Image circle = RuneUI.Img("Rune Circle", auraRect, RuneUIArt.RuneRing, RuneUI.A(RuneUI.Arcane, 0.22f));
            UITheme.Place(circle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-170f, -170f), new Vector2(170f, 170f));
            circle.gameObject.AddComponent<RuneSpin>().degreesPerSecond = 3f;
            RuneMotes motes = UITheme.Area("Motes", auraRect, Vector2.zero, Vector2.one).gameObject.AddComponent<RuneMotes>();
            motes.color = RuneUI.Energy;
            motes.maxAlpha = 0.35f;

            // The words on a warm card with a fine gold frame; the soul meter under them while meditating.
            Image body = RuneUI.Rounded("Card", canvas.transform, RuneUI.A(RuneUI.Base, 0.88f), RuneUI.RadiusWindow);
            card = body.rectTransform;
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            card.anchoredPosition = new Vector2(0f, 160f);
            card.sizeDelta = new Vector2(560f, 100f);
            cardGroup = card.gameObject.AddComponent<CanvasGroup>();
            cardGroup.blocksRaycasts = false;
            cardGroup.interactable = false;
            VerticalLayoutGroup layout = InventoryUIFactory.Vertical(card.gameObject, 0, 10f, false);
            layout.padding = new RectOffset(32, 32, 16, 18);
            card.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            Image frame = RuneUI.Img("Frame", card, RuneUIArt.Frame, RuneUI.A(RuneUI.Line, 0.35f), Image.Type.Sliced);
            InventoryUIFactory.Stretch(frame.rectTransform, 6f, 6f);
            frame.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            Image sheen = RuneUI.Img("Sheen", card, RuneUIArt.Sheen, RuneUI.A(RuneUI.Accent, 0.06f));
            UITheme.Place(sheen.rectTransform, new Vector2(0f, 0.5f), Vector2.one, new Vector2(3f, 0f), new Vector2(-3f, -3f));
            sheen.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            text = RuneUI.Label(card, "", 24f, RuneUI.Text, FontStyles.Normal, TextAlignmentOptions.Center);
            text.name = "Text";
            text.textWrappingMode = TextWrappingModes.Normal;
            text.lineSpacing = 4f;

            soulRow = UITheme.Row("Soul", card, 16f, 10f);
            HorizontalLayoutGroup sh = soulRow.GetComponent<HorizontalLayoutGroup>();
            sh.childForceExpandHeight = false;
            sh.childAlignment = TextAnchor.MiddleCenter;
            RuneUI.Icon(soulRow, RuneIcon.Soul, RuneUI.Arcane, 16f);
            soulMeter = RuneUI.Meter(soulRow, RuneUI.Arcane, 8f);
            Image deepPart = RuneUI.Rounded("Deep Damage", soulMeter.transform, RuneUI.A(RuneUI.Bad, 0.5f), 3);
            deepMark = deepPart.rectTransform;
            deepMark.offsetMin = deepMark.offsetMax = Vector2.zero;
            deepPart.gameObject.SetActive(false);
            soulRow.gameObject.SetActive(false);
        }
    }
}
