using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace RuneMagic
{
    /// <summary>What a <see cref="RuneButton"/> is for, which sets its colours.</summary>
    public enum RuneButtonKind
    {
        /// <summary>The main action of a screen: honey gold (on a page: a dark ink stamp).</summary>
        Primary,
        /// <summary>A plain action: a card with a gold outline (on a page: an ink outline).</summary>
        Secondary,
        /// <summary>A small or rare action: text only until the pointer is on it.</summary>
        Quiet,
        /// <summary>An action that loses something (release, erase, dismiss).</summary>
        Danger,
        /// <summary>A row of a list or a choice: a card that lights up under the pointer and when chosen.</summary>
        Row,
        /// <summary>One of a set of tabs: a faint outline that fills warm and lights its outline when chosen.</summary>
        Tab,
        /// <summary>A light action beside others (a step, an amount): an outline only, filling under the pointer.</summary>
        Soft,
    }

    /// <summary>
    /// The Runebound windows' button: its fill, outline and label change colour smoothly with the pointer, it lifts a
    /// pixel under the pointer and sinks when pressed, it fades when it cannot be used, and it can be marked as the chosen
    /// one of a list (<see cref="Chosen"/>). Colours come from the palette (<see cref="RuneUI"/>) for a dark window or a
    /// parchment page (<see cref="onPaper"/>), or from colours of its own (<see cref="Paint"/>, <see cref="Tint"/>: a
    /// merchant skin's). Built by <see cref="RuneUI.Button"/>, <see cref="RuneUI.CompactButton"/> and
    /// <see cref="RuneUI.Row"/>; <see cref="UITheme.SetSelected"/> sets <see cref="Chosen"/> too.
    /// </summary>
    [AddComponentMenu("")]
    public class RuneButton : Button, IUIChoosable, IUITintable
    {
        public RuneButtonKind kind = RuneButtonKind.Secondary;
        public bool onPaper;
        public Image fill;
        public Image outline;
        public TMP_Text label;
        public Image icon;
        /// <summary>The content that lifts under the pointer (stretched over the button).</summary>
        public RectTransform face;

        // Colours of its own (Paint). The flag says whether they are used: Unity fills a serialized class that was null
        // with a blank one, so the colours alone cannot say it.
        [SerializeField] private bool painted;
        [SerializeField] private RuneButtonPaint paintColors;

        private bool chosen;
        private bool tinted;
        private Color tintColor;
        private SelectionState shown = SelectionState.Normal;
        private Coroutine tween;

        private const float TweenSeconds = 0.09f;

        /// <summary>Marks the button as the chosen one of its list (a row that is selected, a tab that is open).</summary>
        public bool Chosen
        {
            get => chosen;
            set
            {
                if (chosen == value) return;
                chosen = value;
                Restyle(true);
            }
        }

        /// <summary>The label's text (empty when the button has no label).</summary>
        public string Text
        {
            get => label != null ? label.text : "";
            set { if (label != null) label.text = value; }
        }

        /// <summary>Applies the colours for the current state at once (after changing <see cref="kind"/> or <see cref="onPaper"/>).</summary>
        public void Refresh() => Restyle(true);

        /// <summary>
        /// Colours of its own instead of the palette's for <see cref="kind"/> (a merchant skin's tab or button colours);
        /// null goes back to the palette. They are kept in a prefab made from the button.
        /// </summary>
        public RuneButtonPaint Paint
        {
            get => painted ? paintColors : null;
            set
            {
                painted = value != null;
                paintColors = value;
                tinted = false;
                Restyle(true);
            }
        }

        /// <summary>
        /// Paints the button <paramref name="color"/>: that fill, a dark or a cream label (whichever reads better on it),
        /// a lighter outline, and the usual changes with the pointer. A merchant skin's buy and sell colours use this.
        /// </summary>
        public void Tint(Color color)
        {
            if (tinted && painted && paintColors != null && tintColor == color)
                return;
            // What a see-through fill looks like on the card under it, to choose the label by.
            uint seen = RuneUI.U(color.a >= 1f ? color : Color.Lerp(RuneUI.Panel, color, color.a));
            Color label = RuneArtPixels.Contrast(RuneArtPixels.Tokens.PrimaryLabel, seen) >= RuneArtPixels.Contrast(RuneArtPixels.Tokens.Text, seen)
                ? RuneUI.C(RuneArtPixels.Tokens.PrimaryLabel)
                : RuneUI.Text;
            RuneButtonPaint p = RuneButtonPaint.Plain(color, label, RuneUI.A(Color.Lerp(color, Color.white, 0.4f), 0.55f));
            p.hoverVeil = 0.16f;
            Paint = p;
            tinted = true;
            tintColor = color;
        }

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            // A button keeps the keyboard selection after a click; looking "hovered" until the next click elsewhere reads as
            // stuck, so a selected button looks like a normal one.
            shown = state == SelectionState.Selected ? SelectionState.Normal : state;
            Restyle(instant);
        }

        private void Restyle(bool instant)
        {
            bool disabled = shown == SelectionState.Disabled, hover = shown == SelectionState.Highlighted, pressed = shown == SelectionState.Pressed;
            Color f, o, l;
            if (painted && paintColors != null)
                paintColors.Get(disabled, hover, pressed, chosen, out f, out o, out l);
            else
                RuneUI.ButtonColors(kind, onPaper, disabled, hover, pressed, chosen, out f, out o, out l);
            float lift = shown == SelectionState.Pressed ? -1f : shown == SelectionState.Highlighted ? 1f : 0f;
            if (tween != null)
            {
                StopCoroutine(tween);
                tween = null;
            }
            if (instant || !Application.isPlaying || !isActiveAndEnabled || GameSettings.ReduceMotion)
            {
                Apply(f, o, l, lift);
                return;
            }
            tween = StartCoroutine(Tween(f, o, l, lift));
        }

        private IEnumerator Tween(Color f, Color o, Color l, float lift)
        {
            Color f0 = fill != null ? fill.color : f, o0 = outline != null ? outline.color : o;
            Color l0 = label != null ? label.color : l;
            float lift0 = face != null ? face.offsetMin.y : lift;
            for (float t = 0f; t < TweenSeconds; t += Time.unscaledDeltaTime)
            {
                float k = Mathf.SmoothStep(0f, 1f, t / TweenSeconds);
                Apply(Color.Lerp(f0, f, k), Color.Lerp(o0, o, k), Color.Lerp(l0, l, k), Mathf.Lerp(lift0, lift, k));
                yield return null;
            }
            Apply(f, o, l, lift);
            tween = null;
        }

        private void Apply(Color f, Color o, Color l, float lift)
        {
            if (fill != null) fill.color = f;
            if (outline != null) outline.color = o;
            if (label != null) label.color = l;
            if (icon != null) icon.color = l;
            if (face != null)
            {
                face.offsetMin = new Vector2(face.offsetMin.x, lift);
                face.offsetMax = new Vector2(face.offsetMax.x, lift);
            }
        }
    }

    /// <summary>
    /// A <see cref="RuneButton"/>'s own colours instead of the palette's (<see cref="RuneButton.Paint"/>). The pointer,
    /// a press and being chosen change them the way the palette's change: a warm veil under the pointer, a darker one
    /// when pressed, the chosen colours for the chosen one, and a dull card with a faint label when the button cannot
    /// be used (the chosen one stays lit).
    /// </summary>
    [System.Serializable]
    public sealed class RuneButtonPaint
    {
        public Color fill, outline, label;
        /// <summary>The label under the pointer (a muted tab label lights up).</summary>
        public Color hoverLabel;
        public Color chosenFill, chosenOutline, chosenLabel;
        public Color disabledFill = RuneUI.C(RuneArtPixels.Tokens.Panel, 0.75f);
        public Color disabledOutline = RuneUI.C(RuneArtPixels.Tokens.Line, 0.12f);
        public Color disabledLabel = RuneUI.C(RuneArtPixels.Tokens.Faint);
        /// <summary>What lies over the fill under the pointer (a warm light), and how much of it.</summary>
        public Color veil = new Color(1f, 0.94f, 0.82f, 1f);
        public float hoverVeil = 0.1f;

        private static readonly Color Shade = new Color(0.05f, 0.03f, 0.02f, 1f);

        /// <summary>One fill, label and outline; chosen, it keeps them and lights its outline.</summary>
        public static RuneButtonPaint Plain(Color fill, Color label, Color outline) => new RuneButtonPaint
        {
            fill = fill,
            outline = outline,
            label = label,
            hoverLabel = label,
            chosenFill = fill,
            chosenOutline = RuneUI.A(outline, Mathf.Min(1f, outline.a + 0.35f)),
            chosenLabel = label,
        };

        /// <summary>The colours for a state of the button.</summary>
        public void Get(bool disabled, bool hover, bool pressed, bool chosen, out Color f, out Color o, out Color l)
        {
            if (disabled && !chosen)
            {
                f = disabledFill;
                o = disabledOutline;
                l = disabledLabel;
                return;
            }
            f = chosen ? chosenFill : fill;
            o = chosen ? chosenOutline : outline;
            l = chosen ? chosenLabel : label;
            if (disabled)
                return; // the chosen one that cannot be chosen again: lit, without the pointer's changes
            if (pressed)
            {
                f = Over(f, Shade, 0.24f);
                if (!chosen) l = hoverLabel;
            }
            else if (hover)
            {
                f = Over(f, veil, chosen ? hoverVeil * 0.7f : hoverVeil);
                o = RuneUI.A(o, Mathf.Min(1f, o.a + 0.35f));
                if (!chosen) l = hoverLabel;
            }
        }

        /// <summary><paramref name="veil"/> laid with <paramref name="alpha"/> over <paramref name="under"/>, which may be see-through.</summary>
        private static Color Over(Color under, Color veil, float alpha)
        {
            float outA = alpha + under.a * (1f - alpha);
            if (outA <= 0f)
                return new Color(veil.r, veil.g, veil.b, 0f);
            float k = alpha / outA;
            return new Color(Mathf.Lerp(under.r, veil.r, k), Mathf.Lerp(under.g, veil.g, k), Mathf.Lerp(under.b, veil.b, k), outA);
        }
    }
}
