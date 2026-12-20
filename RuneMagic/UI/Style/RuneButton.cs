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
    }

    /// <summary>
    /// The Runebound windows' button: its fill, outline and label change colour smoothly with the pointer, it lifts a
    /// pixel under the pointer and sinks when pressed, it fades when it cannot be used, and it can be marked as the chosen
    /// one of a list (<see cref="Chosen"/>). Colours come from the palette (<see cref="RuneUI"/>) for a dark window or a
    /// parchment page (<see cref="onPaper"/>). Built by <see cref="RuneUI.Button"/> and <see cref="RuneUI.Row"/>.
    /// </summary>
    [AddComponentMenu("")]
    public class RuneButton : Button
    {
        public RuneButtonKind kind = RuneButtonKind.Secondary;
        public bool onPaper;
        public Image fill;
        public Image outline;
        public TMP_Text label;
        public Image icon;
        /// <summary>The content that lifts under the pointer (stretched over the button).</summary>
        public RectTransform face;

        private bool chosen;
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

        protected override void DoStateTransition(SelectionState state, bool instant)
        {
            // A button keeps the keyboard selection after a click; looking "hovered" until the next click elsewhere reads as
            // stuck, so a selected button looks like a normal one.
            shown = state == SelectionState.Selected ? SelectionState.Normal : state;
            Restyle(instant);
        }

        private void Restyle(bool instant)
        {
            RuneUI.ButtonColors(kind, onPaper, shown == SelectionState.Disabled, shown == SelectionState.Highlighted,
                shown == SelectionState.Pressed, chosen, out Color f, out Color o, out Color l);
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
}
