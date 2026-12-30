#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using ProceduralDungeon;
using ProceduralDungeon.EditorTools;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ProceduralCaves.EditorTools
{
    /// <summary>
    /// Where a depth lies on a line: every band (shallow, medium, deep, abyssal) gets the same room, so the first ones, where most
    /// caves are, can be read as well as the last.
    /// </summary>
    internal sealed class DepthScale
    {
        /// <summary>Where the bands begin, and the end of the last one.</summary>
        private readonly List<float> stops = new List<float> { 0f };
        private readonly CaveDepthSettings depths;

        public DepthScale(CaveDepthSettings depths, float end)
        {
            this.depths = depths;
            for (int i = 0; i < 3; i++)
                if (depths.bandStarts[i] > stops[stops.Count - 1] + 0.01f && depths.bandStarts[i] < end - 0.01f)
                    stops.Add(depths.bandStarts[i]);
            stops.Add(Mathf.Max(end, stops[stops.Count - 1] + 0.1f));
        }

        private int Bands => stops.Count - 1;
        public float End => stops[Bands];

        /// <summary>0 = at its left end, 1 = at its right end.</summary>
        public float At(float depth)
        {
            for (int i = 0; i < Bands; i++)
                if (depth <= stops[i + 1])
                    return (i + Mathf.Clamp01((depth - stops[i]) / (stops[i + 1] - stops[i]))) / Bands;
            return 1f;
        }

        public float DepthAt(float x)
        {
            x = Mathf.Clamp01(x) * Bands;
            int i = Mathf.Min(Bands - 1, Mathf.FloorToInt(x));
            return Mathf.Lerp(stops[i], stops[i + 1], x - i);
        }

        /// <summary>A line where each band begins.</summary>
        public void DrawLines(Rect r)
        {
            for (int i = 1; i < Bands; i++)
                SMEditorGUI.Paint(new Rect(Mathf.Round(r.x + r.width * i / Bands), r.y, 1f, r.height), new Color(0f, 0f, 0f, 0.5f));
        }

        /// <summary>The names of the bands; the one <paramref name="depth"/> is in stands out.</summary>
        public void DrawNames(Rect r, float depth)
        {
            for (int i = 0; i < Bands; i++)
            {
                CaveDepthBand band = depths.Band((stops[i] + stops[i + 1]) * 0.5f);
                var at = new Rect(r.x + r.width * i / Bands, r.y, r.width / Bands, r.height);
                if (depths.Band(depth) == band)
                    SMEditorGUI.Paint(at, SMEditorGUI.HeaderColor);
                GUI.Label(at, SMEditorGUI.Text(band.ToString(), $"{CaveWords.Meaning(band)} From depth {stops[i]:0.##} on."), SMEditorGUI.Centred);
            }
        }
    }

    /// <summary>
    /// What the rock of a cave holds how deep: a band of colour for each kind of deposit, as thick as its share of all deposits at
    /// that depth. A click in it chooses a depth, and the kind that was clicked.
    /// </summary>
    internal sealed class CaveDepthChart : IDisposable
    {
        private const int Columns = 256, Lines = 80;
        private static readonly int Hint = "CaveDepthChart".GetHashCode();
        /// <summary>(In the order of <see cref="CaveChamber"/>.)</summary>
        private static readonly string[] chambers = { "Ordinary Chambers", "Rich Veins", "Crystal Grottos", "Guarded Hoards" };

        private readonly Action repaint;
        private IReadOnlyList<CaveResourceEntry> entries = Array.Empty<CaveResourceEntry>();
        private CaveDepthSettings depths = new CaveDepthSettings();
        private CaveChamberSettings rooms = new CaveChamberSettings();
        private DepthScale scale;
        private readonly List<float> shares = new List<float>();
        private readonly List<int> order = new List<int>();
        private CaveChamber chamber;
        private Texture2D picture;
        private Color32[] pixels;
        private int shown;

        public CaveDepthChart(Action repaint) => this.repaint = repaint;

        public void Dispose()
        {
            if (picture != null)
                Object.DestroyImmediate(picture);
            picture = null;
        }

        /// <summary>The depth that is looked at.</summary>
        public float Depth { get; private set; } = 0.5f;
        /// <summary>Nothing is deeper.</summary>
        public float Bottom => BottomOf(depths);
        public CaveDepthSettings Depths => depths;

        public static float BottomOf(CaveDepthSettings d) => d.maxDepth > 0f ? d.maxDepth : 12f;

        /// <summary>What to show (looked at once for each pass, while things are laid out).</summary>
        public void Set(IReadOnlyList<CaveResourceEntry> all, CaveDepthSettings d, CaveChamberSettings c)
        {
            if (Event.current.type != EventType.Layout && scale != null)
                return;
            entries = all;
            depths = d;
            rooms = c;
            scale = new DepthScale(d, Bottom);
            Depth = Mathf.Clamp(Depth, 0f, Bottom);
            Count();
        }

        private void Count()
        {
            shares.Clear();
            Shares(Depth, chamber, shares);
        }

        /// <summary>The share of every kind at a depth; gives back whether there is anything at all.</summary>
        private bool Shares(float depth, CaveChamber of, List<float> into)
        {
            float sum = 0f, d = depth + rooms.DepthBonus(of);
            int first = into.Count;
            foreach (CaveResourceEntry e in entries)
            {
                float w = CaveDepth.Weight(e, d, of);
                into.Add(w);
                sum += w;
            }
            for (int i = first; i < into.Count && sum > 0f; i++)
                into[i] /= sum;
            return sum > 0f;
        }

        /// <summary>The share of a kind at the depth that is looked at.</summary>
        public float Share(int index) => index >= 0 && index < shares.Count ? shares[index] : 0f;

        private static readonly List<float> there = new List<float>();

        /// <summary>The share of a kind where it is found most, in ordinary chambers (in rich veins, when it is only in special ones).</summary>
        public float BestShare(int index)
        {
            CaveResourceEntry e = entries[index];
            there.Clear();
            CaveChamber of = e.specialChambersOnly ? CaveChamber.RichVein : CaveChamber.Ordinary;
            Shares(Mathf.Clamp(e.peakDepth, e.depth.min, e.depth.max) - rooms.DepthBonus(of), of, there);
            return there[index];
        }

        /// <summary>"at depth 1.5" and where that is.</summary>
        public string Place => $"at depth {Depth:0.##}" + (chamber == CaveChamber.Ordinary ? "" : ", in " + chambers[(int)chamber].ToLowerInvariant());

        // ------------------------------------------------------------------ drawing

        /// <summary>
        /// The chart, and below it the depth and the kind of chamber that are looked at. Gives back the kind of deposit that was
        /// clicked (-1 = none); <paramref name="chosen"/> stands out.
        /// </summary>
        public int Draw(int chosen, float height = 80f)
        {
            Rect area = EditorGUILayout.GetControlRect(false, height), names = EditorGUILayout.GetControlRect(false, 15f);
            int hit = Mouse(area);
            if (Event.current.type == EventType.Repaint)
            {
                Make(chosen);
                SMEditorGUI.Paint(area, SMEditorGUI.GrooveColor);
                GUI.DrawTexture(area, picture, ScaleMode.StretchToFill);
                scale.DrawLines(area);
                float x = Mathf.Round(area.x + area.width * scale.At(Depth));
                SMEditorGUI.Paint(new Rect(x - 2f, area.y, 4f, area.height), new Color(0f, 0f, 0f, 0.45f));
                SMEditorGUI.Paint(new Rect(x - 1f, area.y, 2f, area.height), Color.white);
            }
            SMEditorGUI.Tip(area, TipAt(area, Event.current.mousePosition));
            scale.DrawNames(names, Depth);

            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
            string where = $"{depths.Band(Depth)}{FloorOf(Depth)}";
            GUI.Label(row.Right(Mathf.Min(96f, SMEditorGUI.MutedLine.CalcSize(SMEditorGUI.Text(where)).x + 2f), 6f), SMEditorGUI.Text(where, "Of an ordinary cave of normal difficulty."), SMEditorGUI.MutedLine);
            EditorGUI.BeginChangeCheck();
            float d = EditorGUI.Slider(row.rest, SMEditorGUI.Text("At Depth", "The depth that is looked at: the shares below are for it. (A click in the picture chooses it too.)"), Depth, 0f, Bottom);
            if (EditorGUI.EndChangeCheck())
                Look(d);
            Rect r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("In", "The special chambers prefer other deposits, and count as deeper than they are."));
            int now = EditorGUI.Popup(r, (int)chamber, chambers);
            if (now != (int)chamber)
            {
                chamber = (CaveChamber)now;
                Count();
            }
            return hit;
        }

        private string FloorOf(float depth) => depths.perLevel <= 0.01f ? "" : $", floor {Mathf.FloorToInt(depth / depths.perLevel + 0.001f)}";

        private void Look(float depth)
        {
            Depth = Mathf.Clamp(Mathf.Round(depth * 20f) / 20f, 0f, Bottom);
            Count();
            repaint();
        }

        private int Mouse(Rect area)
        {
            int id = GUIUtility.GetControlID(Hint, FocusType.Passive, area);
            Event e = Event.current;
            int hit = -1;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && area.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    hit = IndexAt(area, e.mousePosition, out _);
                    Look(scale.DepthAt((e.mousePosition.x - area.x) / area.width));
                    e.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    Look(scale.DepthAt((e.mousePosition.x - area.x) / area.width));
                    e.Use();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
            }
            return hit;
        }

        /// <summary>The kind whose band is under the mouse, and its share there.</summary>
        private int IndexAt(Rect area, Vector2 mouse, out float share)
        {
            share = 0f;
            Sort();
            there.Clear();
            if (!Shares(scale.DepthAt((mouse.x - area.x) / area.width), chamber, there))
                return -1;
            float at = 1f - Mathf.Clamp01((mouse.y - area.y) / area.height), sum = 0f;
            foreach (int i in order)
            {
                sum += there[i];
                if (there[i] <= 0f || at > sum + 1e-4f)
                    continue;
                share = there[i];
                return i;
            }
            return -1;
        }

        private string TipAt(Rect area, Vector2 mouse)
        {
            if (!area.Contains(mouse))
                return "";
            int i = IndexAt(area, mouse, out float share);
            float d = scale.DepthAt((mouse.x - area.x) / area.width);
            return i < 0 ? $"Nothing is found at depth {d:0.0}." : $"{entries[i].name}: {SMEditorGUI.Percent(share)} of the deposits at depth {d:0.0}.";
        }

        /// <summary>What is found first lies at the bottom.</summary>
        private void Sort()
        {
            order.Clear();
            for (int i = 0; i < entries.Count; i++)
                if (entries[i] != null)
                    order.Add(i);
            order.Sort((a, b) => entries[a].peakDepth != entries[b].peakDepth ? entries[a].peakDepth.CompareTo(entries[b].peakDepth) : a.CompareTo(b));
        }

        /// <summary>A number that is another one when the picture would look different.</summary>
        private int LooksLike(int chosen)
        {
            int h = chosen * 397 + (int)chamber;
            void Mix(float v) => h = unchecked(h * 31 + v.GetHashCode());
            Mix(Bottom);
            Mix(rooms.DepthBonus(chamber));
            for (int i = 0; i < 3; i++)
                Mix(depths.bandStarts[i]);
            foreach (CaveResourceEntry e in entries)
            {
                if (e == null)
                    continue;
                Mix(e.enabled ? e.weight : -1f);
                Mix(e.specialChambersOnly ? 1f : 0f);
                Mix(e.depth.min);
                Mix(e.depth.max);
                Mix(e.peakDepth);
                Mix(chamber == CaveChamber.RichVein ? e.richVeinAffinity : chamber == CaveChamber.Grotto ? e.grottoAffinity : (int)e.rarity);
                Color c = CaveWords.ColorOf(e);
                Mix(c.r);
                Mix(c.g);
                Mix(c.b);
            }
            return h;
        }

        private void Make(int chosen)
        {
            int look = LooksLike(chosen);
            if (picture != null && look == shown)
                return;
            shown = look;
            if (picture == null)
                picture = new Texture2D(Columns, Lines, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            pixels ??= new Color32[Columns * Lines];
            Sort();
            var colors = new Color32[entries.Count];
            foreach (int i in order)
                colors[i] = CaveWords.ColorOf(entries[i]);
            for (int x = 0; x < Columns; x++)
            {
                there.Clear();
                bool any = Shares(scale.DepthAt((x + 0.5f) / Columns), chamber, there);
                int y = 0;
                float sum = 0f;
                if (any)
                    foreach (int i in order)
                    {
                        if (there[i] <= 0f)
                            continue;
                        sum += there[i];
                        int from = y, to = Mathf.Min(Lines, Mathf.RoundToInt(sum * Lines));
                        for (; y < to; y++)
                        {
                            Color32 c = colors[i];
                            // The chosen one in a white frame; the others with a dark line where the next begins.
                            if (i == chosen && (y < from + 2 || y >= to - 2))
                                c = new Color32(255, 255, 255, 255);
                            else if (y == to - 1 && to - from > 2)
                                c = new Color32((byte)(c.r * 0.55f), (byte)(c.g * 0.55f), (byte)(c.b * 0.55f), 255);
                            pixels[y * Columns + x] = c;
                        }
                    }
                // Nothing at all to be found there: red stripes.
                for (; y < Lines; y++)
                    pixels[y * Columns + x] = (x + y) / 5 % 2 == 0 ? new Color32(150, 50, 44, 255) : new Color32(70, 34, 32, 255);
            }
            picture.SetPixels32(pixels);
            picture.Apply(false);
        }

        // ------------------------------------------------------------------ what is there, as a list

        private readonly List<int> found = new List<int>();

        /// <summary>The kinds there are most of at the depth that is looked at.</summary>
        public void DrawFound(int most)
        {
            if (Event.current.type == EventType.Layout)
            {
                found.Clear();
                for (int i = 0; i < entries.Count; i++)
                    if (Share(i) > 0f)
                        found.Add(i);
                found.Sort((a, b) => Share(b).CompareTo(Share(a)));
            }
            if (found.Count == 0)
            {
                SMEditorGUI.Note($"Nothing is found {Place}.", MessageType.Warning);
                return;
            }
            for (int k = 0; k < found.Count && k < most; k++)
            {
                CaveResourceEntry e = entries[found[k]];
                Rect r = EditorGUILayout.GetControlRect(false, 24f);
                if (k % 2 == 0)
                    SMEditorGUI.Paint(r, SMEditorGUI.StripeColor);
                var row = new SMEditorGUI.Row(r);
                SMEditorGUI.Paint(row.Left(4f, 0f), CaveWords.ColorOf(e));
                PropPictures.Draw(SMEditorGUI.Middle(row.Left(24f, 6f), 24f), DepositPictures.Of(e));
                float share = Share(found[k]);
                SMEditorGUI.Bar(SMEditorGUI.Middle(row.Right(74f, 6f), 15f), share, SMEditorGUI.Percent(share), null, $"Its share of the deposits {Place}.");
                GUI.Label(row.rest, SMEditorGUI.Text(e.name, CaveWords.Sentence(e)), SMEditorGUI.RowName);
            }
            if (found.Count > most)
                SMEditorGUI.Explain($"And {found.Count - most} more, less often.");
        }
    }

    /// <summary>
    /// How deep one kind of deposit is found, as a hill: it begins and ends at the hill's feet, and is found most below its top. All
    /// three can be dragged.
    /// </summary>
    internal static class DepthTrack
    {
        private static readonly int Hint = "DepthTrack".GetHashCode();
        /// <summary>What is being dragged: where it begins, its top, where it ends.</summary>
        private static int held;

        public static void Draw(SerializedProperty entry, CaveDepthSettings depths, float bottom, Color color)
        {
            SerializedProperty min = entry.FindPropertyRelative("depth.min"), max = entry.FindPropertyRelative("depth.max"), peak = entry.FindPropertyRelative("peakDepth");
            Rect area = EditorGUILayout.GetControlRect(false, 44f), names = EditorGUILayout.GetControlRect(false, 15f);
            var scale = new DepthScale(depths, Mathf.Max(bottom, max.floatValue));
            float X(float depth) => area.x + area.width * scale.At(depth);

            int id = GUIUtility.GetControlID(Hint, FocusType.Passive, area);
            Event e = Event.current;
            float mouse = e.mousePosition.x;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown when e.button == 0 && area.Contains(e.mousePosition):
                    GUIUtility.hotControl = id;
                    GUIUtility.keyboardControl = 0;
                    held = Nearest(mouse, X(min.floatValue), X(peak.floatValue), X(max.floatValue));
                    Move();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    Move();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    e.Use();
                    break;
            }
            if (e.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(area, SMEditorGUI.GrooveColor);
                float from = X(min.floatValue), to = X(max.floatValue), light = color.r * 0.3f + color.g * 0.59f + color.b * 0.11f;
                if (light < 0.35f)
                    color = Color.Lerp(color, new Color(0.75f, 0.75f, 0.78f), 0.3f);   // (to be seen on the dark ground)
                var like = new CaveResourceEntry { depth = new FloatRange(min.floatValue, max.floatValue), peakDepth = peak.floatValue };
                for (float x = from; x < to; x += 2f)
                {
                    float h = CaveDepth.Suitability(like, scale.DepthAt((x + 1f - area.x) / area.width)) * (area.height - 6f);
                    EditorGUI.DrawRect(new Rect(x, area.yMax - h, Mathf.Min(2f, to - x), h), color);
                }
                scale.DrawLines(area);
                if (max.floatValue > bottom + 0.01f)
                    EditorGUI.DrawRect(new Rect(X(bottom), area.y, area.xMax - X(bottom), area.height), new Color(0f, 0f, 0f, 0.45f));
                Handle(from);
                Handle(to);
                float top = X(peak.floatValue);
                EditorGUI.DrawRect(new Rect(top - 5f, area.y + 1f, 10f, 9f), new Color(0f, 0f, 0f, 0.6f));
                EditorGUI.DrawRect(new Rect(top - 4f, area.y + 2f, 8f, 7f), Color.white);
            }
            SMEditorGUI.Tip(area, max.floatValue > bottom + 0.01f && mouse > X(bottom)
                ? $"No cave is deeper than {bottom:0.#} (the mining stage's Bottom)."
                : "Drag the ends to where it is found first and last, and the knob to where it is found most. At the ends it is a quarter as common.");
            EditorGUIUtility.AddCursorRect(area, MouseCursor.ResizeHorizontal);
            scale.DrawNames(names, peak.floatValue);

            var row = new SMEditorGUI.Row(EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), SMEditorGUI.Text("From", SMEditorGUI.TooltipOf(entry.FindPropertyRelative("depth")))));
            Rect a = row.Left(40f, 12f), b = row.Left(40f, 8f);
            SMEditorGUI.Before(b, "-");
            SMEditorGUI.Number(a, min, "The depth it is found first at.");
            SMEditorGUI.Number(b, max, "The depth it is found last at.");
            Rect most = row.Right(40f, 4f);
            GUI.Label(row.rest, "most at", SMEditorGUI.MutedRight);
            SMEditorGUI.Number(most, peak, SMEditorGUI.TooltipOf(peak));
            if (GUIUtility.keyboardControl == 0 && GUIUtility.hotControl == 0)
            {
                if (max.floatValue < min.floatValue)
                    max.floatValue = min.floatValue;
                if (peak.floatValue < min.floatValue || peak.floatValue > max.floatValue)
                    peak.floatValue = Mathf.Clamp(peak.floatValue, min.floatValue, max.floatValue);
            }

            void Handle(float x)
            {
                EditorGUI.DrawRect(new Rect(x - 2.5f, area.y, 5f, area.height), new Color(0f, 0f, 0f, 0.6f));
                EditorGUI.DrawRect(new Rect(x - 1.5f, area.y + 1f, 3f, area.height - 2f), Color.white);
            }

            void Move()
            {
                float d = Mathf.Round(scale.DepthAt((mouse - area.x) / area.width) * 10f) / 10f;
                if (held == 0)
                    min.floatValue = Mathf.Min(d, peak.floatValue);
                else if (held == 1)
                    peak.floatValue = Mathf.Clamp(d, min.floatValue, max.floatValue);
                else
                    max.floatValue = Mathf.Max(d, peak.floatValue);
                GUI.changed = true;
                e.Use();
            }
        }

        /// <summary>The nearest of the three. (Where they lie on one another it is the end on the mouse's side.)</summary>
        private static int Nearest(float mouse, float from, float top, float to) =>
            mouse < top ? (Mathf.Abs(mouse - from) <= top - mouse ? 0 : 1) : (Mathf.Abs(mouse - to) <= mouse - top ? 2 : 1);
    }
}
#endif
