#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Small controls shared by the package's asset editors (drop tables, the dungeon's props, rooms and mobs): sections that
/// remember whether they are open, bars that show a share, chips to tick, notes with a button that puts things right, places
/// to drop assets on, long lists that draw only what is in view.
/// </summary>
public static class SMEditorGUI
{
    // ------------------------------------------------------------------ colours and styles

    public static readonly Color Good = new Color(0.35f, 0.75f, 0.42f);
    public static readonly Color Warn = new Color(0.93f, 0.66f, 0.2f);
    public static readonly Color Bad = new Color(0.9f, 0.38f, 0.33f);
    public static readonly Color Accent = new Color(0.28f, 0.52f, 0.86f);

    private static bool Dark => EditorGUIUtility.isProSkin;
    /// <summary>Behind a section's title.</summary>
    public static Color HeaderColor => Dark ? new Color(1f, 1f, 1f, 0.055f) : new Color(0f, 0f, 0f, 0.075f);
    /// <summary>Every other row of a list.</summary>
    public static Color StripeColor => Dark ? new Color(1f, 1f, 1f, 0.025f) : new Color(0f, 0f, 0f, 0.035f);
    public static Color SelectedColor => Dark ? new Color(0.24f, 0.42f, 0.7f, 0.65f) : new Color(0.35f, 0.58f, 0.92f, 0.5f);
    public static Color GrooveColor => Dark ? new Color(0f, 0f, 0f, 0.28f) : new Color(0f, 0f, 0f, 0.14f);
    public static Color LineColor => Dark ? new Color(0f, 0f, 0f, 0.35f) : new Color(0f, 0f, 0f, 0.18f);
    private static Color MutedText => Dark ? new Color(0.66f, 0.66f, 0.66f) : new Color(0.33f, 0.33f, 0.33f);

    private static GUIStyle muted, mutedLine, mutedRight, title, sectionTitle, barText, chip, chipOn, rowName, wrapped, dropZone, centred;

    /// <summary>Small grey text that wraps: explanations.</summary>
    public static GUIStyle Muted => muted ??= new GUIStyle(EditorStyles.wordWrappedMiniLabel) { richText = true, normal = { textColor = MutedText } };
    /// <summary>Small grey text on one line, cut off where it ends.</summary>
    public static GUIStyle MutedLine => mutedLine ??= new GUIStyle(EditorStyles.miniLabel) { richText = true, alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, normal = { textColor = MutedText } };
    public static GUIStyle MutedRight => mutedRight ??= new GUIStyle(MutedLine) { alignment = TextAnchor.MiddleRight };
    public static GUIStyle Title => title ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 14, wordWrap = true };
    public static GUIStyle Wrapped => wrapped ??= new GUIStyle(EditorStyles.wordWrappedLabel) { richText = true };
    /// <summary>A row's name.</summary>
    public static GUIStyle RowName => rowName ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, richText = true };
    public static GUIStyle Centred => centred ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true, normal = { textColor = MutedText } };
    private static GUIStyle SectionTitle => sectionTitle ??= new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleLeft };
    private static GUIStyle BarText => barText ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
    private static GUIStyle Chip => chip ??= new GUIStyle(EditorStyles.miniButton) { fixedHeight = 0f, alignment = TextAnchor.MiddleCenter, margin = new RectOffset(0, 0, 0, 0) };
    private static GUIStyle ChipOn => chipOn ??= new GUIStyle(Chip) { fontStyle = FontStyle.Bold };
    public static GUIStyle DropStyle => dropZone ??= new GUIStyle(EditorStyles.helpBox) { alignment = TextAnchor.MiddleCenter, fontSize = 11, wordWrap = true, normal = { textColor = MutedText } };

    private static readonly GUIContent text = new GUIContent();

    /// <summary>A label for right now (the same object is used again by the next call).</summary>
    public static GUIContent Text(string label, string tooltip = null, Texture image = null)
    {
        text.text = label;
        text.tooltip = tooltip;
        text.image = image;
        return text;
    }

    private static readonly Dictionary<(Type, string), string> tooltips = new Dictionary<(Type, string), string>();

    /// <summary>What the [Tooltip] of a property's field says ("" = it has none).</summary>
    public static string TooltipOf(SerializedProperty property)
    {
        (Type type, string path) key = (property.serializedObject.targetObject.GetType(), property.propertyPath);
        if (tooltips.TryGetValue(key, out string said))
            return said;
        Type type = key.type;
        FieldInfo field = null;
        foreach (string part in key.path.Split('.'))
        {
            if (part == "Array")
                continue;
            if (part.StartsWith("data["))
            {
                type = type.IsArray ? type.GetElementType() : type.GetGenericArguments()[0];
                continue;
            }
            field = null;
            for (Type t = type; t != null && field == null; t = t.BaseType)
                field = t.GetField(part, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field == null)
                break;
            type = field.FieldType;
        }
        return tooltips[key] = field?.GetCustomAttribute<TooltipAttribute>()?.tooltip ?? "";
    }

    private static readonly Dictionary<string, Texture> icons = new Dictionary<string, Texture>();

    /// <summary>One of Unity's own icons (null when this version has none of that name).</summary>
    public static Texture UnityIcon(string name)
    {
        if (!icons.TryGetValue(name, out Texture icon) || icon == null)
            icons[name] = icon = EditorGUIUtility.FindTexture(name);
        return icon;
    }

    // ------------------------------------------------------------------ room to draw in

    private static float column;

    /// <summary>How much width there is: the inspector's, or that of the column being drawn (<see cref="Column"/>).</summary>
    public static float Width => column > 0f ? column : EditorGUIUtility.currentViewWidth - 40f;

    /// <summary>What is drawn until it is disposed stands in a column of a window, this wide.</summary>
    public readonly struct Column : IDisposable
    {
        private readonly float before, label;
        private readonly bool wide;

        public Column(float width)
        {
            before = column;
            label = EditorGUIUtility.labelWidth;
            wide = EditorGUIUtility.wideMode;
            column = Mathf.Max(60f, width);
            EditorGUIUtility.labelWidth = Mathf.Clamp(column * 0.4f, 100f, 200f);
            EditorGUIUtility.wideMode = column > 330f;
        }

        public void Dispose()
        {
            column = before;
            EditorGUIUtility.labelWidth = label;
            EditorGUIUtility.wideMode = wide;
        }
    }

    /// <summary>Cuts a row into pieces, from its left and from its right.</summary>
    public struct Row
    {
        public Rect rest;

        public Row(Rect r) => rest = r;

        public Rect Left(float width, float gap = 4f)
        {
            width = Mathf.Min(width, Mathf.Max(0f, rest.width));
            var r = new Rect(rest.x, rest.y, width, rest.height);
            rest.xMin = Mathf.Min(rest.xMax, rest.xMin + width + gap);
            return r;
        }

        public Rect Right(float width, float gap = 4f)
        {
            width = Mathf.Min(width, Mathf.Max(0f, rest.width));
            var r = new Rect(rest.xMax - width, rest.y, width, rest.height);
            rest.xMax = Mathf.Max(rest.xMin, rest.xMax - width - gap);
            return r;
        }
    }

    /// <summary>The middle of <paramref name="r"/>, this high (one line by default).</summary>
    public static Rect Middle(Rect r, float height = 18f) => new Rect(r.x, r.y + (r.height - height) * 0.5f, r.width, height);

    // ------------------------------------------------------------------ sections

    private const string OpenPrefs = "SimpleMovements.Open.";
    private static readonly Dictionary<string, bool> open = new Dictionary<string, bool>();

    public static bool IsOpen(string key, bool byDefault = true)
    {
        if (!open.TryGetValue(key, out bool is_))
            open[key] = is_ = EditorPrefs.GetBool(OpenPrefs + key, byDefault);
        return is_;
    }

    public static void SetOpen(string key, bool value)
    {
        open[key] = value;
        EditorPrefs.SetBool(OpenPrefs + key, value);
    }

    /// <summary>
    /// A section's title; click it to open or close the section. Returns whether its contents are to be drawn. The editor
    /// remembers it under <paramref name="key"/>. <paramref name="note"/> stands small at the right ("14 items").
    /// </summary>
    public static bool Section(string key, string sectionTitle, string note = null, bool openByDefault = true, string tooltip = null)
    {
        bool is_ = IsOpen(key, openByDefault);
        GUILayout.Space(3f);
        Rect r = EditorGUILayout.GetControlRect(false, 22f);
        Paint(r, HeaderColor);
        if (Event.current.type == EventType.Repaint)
            EditorStyles.foldout.Draw(new Rect(r.x + 5f, r.y + 3f, 14f, 16f), false, false, is_, false);
        var row = new Row(new Rect(r.x + 21f, r.y, r.width - 27f, r.height));
        if (!string.IsNullOrEmpty(note))
        {
            // (A long one is cut off at its end, not at its start.)
            float wide = MutedRight.CalcSize(Text(note)).x + 2f, room = Mathf.Max(0f, row.rest.width - SectionTitle.CalcSize(Text(sectionTitle)).x - 12f);
            GUI.Label(row.Right(Mathf.Min(wide, room)), Text(note, tooltip ?? (wide > room ? note : null)), wide > room ? MutedLine : MutedRight);
        }
        GUI.Label(row.rest, Text(sectionTitle, tooltip), SectionTitle);
        // (What is drawn in this pass stays as it was: IMGUI counts the controls of a pass. Where nothing can be changed one may look all the same.)
        bool enabled = GUI.enabled;
        GUI.enabled = true;
        if (GUI.Button(r, GUIContent.none, GUIStyle.none))
            SetOpen(key, !is_);
        GUI.enabled = enabled;
        return is_;
    }

    /// <summary>A thin line between two things.</summary>
    public static void Line(float space = 4f)
    {
        GUILayout.Space(space);
        Paint(EditorGUILayout.GetControlRect(false, 1f), LineColor);
        GUILayout.Space(space);
    }

    /// <summary>A coloured rectangle (nothing outside of a repaint).</summary>
    public static void Paint(Rect r, Color color)
    {
        if (Event.current.type == EventType.Repaint)
            EditorGUI.DrawRect(r, color);
    }

    // ------------------------------------------------------------------ notes

    private static Texture IconOf(MessageType type) =>
        type == MessageType.Error ? UnityIcon("console.erroricon.sml") : type == MessageType.Warning ? UnityIcon("console.warnicon.sml") : UnityIcon("console.infoicon.sml");

    /// <summary>Something to know, with the button that does something about it. Returns whether it was pressed.</summary>
    public static bool Note(string message, MessageType type, string button = null, string tooltip = null)
    {
        using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
        {
            if (type != MessageType.None)
                GUILayout.Label(Text("", null, IconOf(type)), GUILayout.Width(20f), GUILayout.Height(18f));
            GUILayout.Label(message, Wrapped, GUILayout.ExpandWidth(true));
            return button != null && GUILayout.Button(new GUIContent(button, tooltip), GUILayout.ExpandWidth(false), GUILayout.MinHeight(20f));
        }
    }

    /// <summary>A line of small grey text.</summary>
    public static void Explain(string message)
    {
        if (!string.IsNullOrEmpty(message))
            GUILayout.Label(message, Muted);
    }

    // ------------------------------------------------------------------ bars and chips

    /// <summary>A bar filled as far as <paramref name="part"/> (0-1), with a text on it.</summary>
    public static void Bar(Rect r, float part, string label, Color? color = null, string tooltip = null)
    {
        Paint(r, GrooveColor);
        float w = Mathf.Round(r.width * Mathf.Clamp01(part));
        if (w > 0f)
        {
            Color c = color ?? Accent;
            c.a *= 0.75f;
            Paint(new Rect(r.x, r.y, w, r.height), c);
        }
        GUI.Label(r, Text(label, tooltip), BarText);
    }

    /// <summary>"24 %", "0.3 %", "&lt; 0.1 %".</summary>
    public static string Percent(float part) =>
        part <= 0f ? "0 %" : part < 0.001f ? "< 0.1 %" : part < 0.0995f ? $"{part * 100f:0.#} %" : $"{part * 100f:0} %";

    private static readonly List<Rect> flow = new List<Rect>();
    private static readonly List<float> widths = new List<float>();

    /// <summary>
    /// Room for pieces of these widths, one after the other, in as many lines as they need. The list is used again by the
    /// next call.
    /// </summary>
    private static List<Rect> Flow(List<float> pieces, float height, float indent)
    {
        const float gap = 3f;
        float most = Mathf.Max(60f, Width - indent), x = 0f, y = 0f;
        flow.Clear();
        foreach (float w in pieces)
        {
            float wide = Mathf.Min(w, most);
            if (x > 0f && x + wide > most)
            {
                x = 0f;
                y += height + gap;
            }
            flow.Add(new Rect(x, y, wide, height));
            x += wide + gap;
        }
        Rect area = EditorGUILayout.GetControlRect(false, y + height);
        for (int i = 0; i < flow.Count; i++)
            flow[i] = new Rect(area.x + indent + flow[i].x, area.y + flow[i].y, flow[i].width, flow[i].height);
        return flow;
    }

    /// <summary>
    /// Things to tick, side by side in as many lines as they need. Returns the one that was clicked (-1 = none); the caller
    /// changes what it stands for.
    /// </summary>
    public static int Chips(IReadOnlyList<string> names, Func<int, bool> isOn, Func<int, string> tooltip = null, Func<int, Color> color = null, float indent = 0f)
    {
        widths.Clear();
        for (int i = 0; i < names.Count; i++)
            widths.Add(ChipOn.CalcSize(Text(names[i])).x + 6f);
        int clicked = -1;
        List<Rect> rects = Flow(widths, 20f, indent);
        for (int i = 0; i < names.Count; i++)
        {
            bool on = isOn(i);
            Rect r = rects[i];
            if (GUI.Toggle(r, on, Text(names[i], tooltip?.Invoke(i)), on ? ChipOn : Chip) != on)
                clicked = i;
            if (on)
                Paint(new Rect(r.x + 3f, r.yMax - 3f, r.width - 6f, 2f), color?.Invoke(i) ?? Accent);
        }
        return clicked;
    }

    /// <summary>
    /// Chosen things, each with a cross to take it out, and a button for more behind them. Returns the one to take out, -1 for
    /// none, or -2 when the button was pressed (<paramref name="addAt"/> says where it is, for a menu under it).
    /// </summary>
    public static int Chosen(IReadOnlyList<string> names, string add, out Rect addAt, string none = null, string addTooltip = null, float indent = 0f)
    {
        widths.Clear();
        if (names.Count == 0 && none != null)
            widths.Add(MutedLine.CalcSize(Text(none)).x + 6f);
        foreach (string n in names)
            widths.Add(Chip.CalcSize(Text(n)).x + 20f);
        widths.Add(Chip.CalcSize(Text(add)).x + 8f);
        List<Rect> rects = Flow(widths, 20f, indent);
        int at = 0, result = -1;
        if (names.Count == 0 && none != null)
            GUI.Label(rects[at++], none, MutedLine);
        for (int i = 0; i < names.Count; i++)
        {
            Rect r = rects[at++];
            GUI.Label(r, GUIContent.none, Chip);
            GUI.Label(new Rect(r.x + 5f, r.y, r.width - 22f, r.height), names[i], MutedOff);
            if (GUI.Button(new Rect(r.xMax - 18f, r.y + 1f, 17f, r.height - 2f), Text("×", "Take it out"), Cross))
                result = i;
        }
        addAt = rects[at];
        if (GUI.Button(addAt, Text(add, addTooltip), Chip))
            result = -2;
        return result;
    }

    private static GUIStyle mutedOff, cross;
    private static GUIStyle MutedOff => mutedOff ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
    /// <summary>The small cross that takes a thing out.</summary>
    public static GUIStyle Cross => cross ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 1), fontSize = 13, normal = { textColor = MutedText } };

    /// <summary>A small line of text that is cut off where there is no space for it, and says the rest in its tooltip.</summary>
    public static void Caption(string text) => GUI.Label(EditorGUILayout.GetControlRect(false, 15f), Text(text, text), MutedLine);

    // ------------------------------------------------------------------ the small fields of a table's rows

    /// <summary>A sign in the gap before a field.</summary>
    public static void Before(Rect field, string sign) => GUI.Label(new Rect(field.x - 11f, field.y, 11f, field.height), sign, Centred);

    /// <summary>What it says when the mouse rests on it.</summary>
    public static void Tip(Rect r, string tooltip) => GUI.Label(r, Text("", tooltip));

    /// <summary>A number that is not below 0.</summary>
    public static void Number(Rect r, SerializedProperty p, string tooltip)
    {
        r = Middle(r);
        EditorGUI.BeginChangeCheck();
        float v = EditorGUI.FloatField(r, p.floatValue);
        if (EditorGUI.EndChangeCheck())
            p.floatValue = Mathf.Max(0f, v);
        Tip(r, tooltip);
    }

    /// <summary>A whole number that is not below <paramref name="least"/>.</summary>
    public static void Whole(Rect r, SerializedProperty p, int least, string tooltip)
    {
        r = Middle(r);
        EditorGUI.BeginChangeCheck();
        int v = EditorGUI.IntField(r, p.intValue);
        if (EditorGUI.EndChangeCheck())
            p.intValue = Mathf.Max(least, v);
        Tip(r, tooltip);
    }

    /// <summary>A share (0-1), written in percent.</summary>
    public static void Part(Rect r, SerializedProperty p, string tooltip)
    {
        r = Middle(r);
        EditorGUI.BeginChangeCheck();
        string v = EditorGUI.DelayedTextField(r, $"{Mathf.Round(p.floatValue * 1000f) / 10f:0.#}%");
        if (EditorGUI.EndChangeCheck() && float.TryParse(v.Replace("%", "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out float percent))
            p.floatValue = Mathf.Clamp01(percent / 100f);
        Tip(r, tooltip);
    }

    /// <summary>The last of something (a tier, a floor): nothing or ∞ in the field stands for -1, no last one.</summary>
    public static void Last(Rect r, SerializedProperty p, int first, string tooltip)
    {
        r = Middle(r);
        EditorGUI.BeginChangeCheck();
        string v = EditorGUI.DelayedTextField(r, p.intValue < 0 ? "∞" : p.intValue.ToString());
        if (EditorGUI.EndChangeCheck())
            p.intValue = int.TryParse(v.Trim(), out int last) && last >= 0 ? Mathf.Max(first, last) : -1;
        Tip(r, tooltip);
    }

    // ------------------------------------------------------------------ dropping assets

    /// <summary>
    /// What was just dropped on <paramref name="r"/> of what <paramref name="takes"/> says yes to (folders: what is in them,
    /// looked for with <paramref name="filter"/>); null when nothing was. Shows that the place takes it while it is held above.
    /// </summary>
    public static List<T> Dropped<T>(Rect r, Func<T, bool> takes = null, string filter = null) where T : Object
    {
        Event e = Event.current;
        if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !r.Contains(e.mousePosition))
            return null;
        List<T> good = AssetsOf(DragAndDrop.objectReferences, takes, e.type == EventType.DragPerform ? 0 : 1, filter);
        if (good.Count == 0)
            return null;
        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        bool let = e.type == EventType.DragPerform;
        if (let)
            DragAndDrop.AcceptDrag();
        e.Use();
        return let ? good : null;
    }

    /// <summary>A place to drop assets on, with a text in it. See <see cref="Dropped{T}"/>.</summary>
    public static List<T> DropZone<T>(string label, float height = 34f, Func<T, bool> takes = null, string filter = null) where T : Object
    {
        Rect r = EditorGUILayout.GetControlRect(false, height);
        GUI.Label(r, label, DropStyle);
        return Dropped(r, takes, filter);
    }

    /// <summary>
    /// The <typeparamref name="T"/>s among <paramref name="objects"/>, and in the folders among them (at most
    /// <paramref name="most"/>, 0 = all). <paramref name="filter"/> is what is looked for in folders: by default "t:" and the
    /// type's name ("t:ItemSO t:ItemDropTable" = either).
    /// </summary>
    public static List<T> AssetsOf<T>(IEnumerable<Object> objects, Func<T, bool> takes = null, int most = 0, string filter = null) where T : Object
    {
        filter ??= typeof(T) == typeof(GameObject) ? "t:Prefab" : "t:" + typeof(T).Name;
        var found = new List<T>();
        bool Take(Object o)
        {
            if (o is T t && t != null && !found.Contains(t) && (takes == null || takes(t)))
                found.Add(t);
            return most > 0 && found.Count >= most;
        }
        foreach (Object o in objects ?? Enumerable.Empty<Object>())
        {
            if (o == null)
                continue;
            string path = AssetDatabase.GetAssetPath(o);
            if (string.IsNullOrEmpty(path) || !AssetDatabase.IsValidFolder(path))
            {
                if (Take(o))
                    break;
                continue;
            }
            foreach (string guid in AssetDatabase.FindAssets(filter, new[] { path }))
                if (Take(AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid))))
                    break;
        }
        return found;
    }

    /// <summary>Every <typeparamref name="T"/> asset of the project, by name.</summary>
    public static List<T> All<T>() where T : Object
    {
        var list = new List<T>();
        foreach (string guid in AssetDatabase.FindAssets("t:" + typeof(T).Name))
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
            if (a != null && !list.Contains(a))
                list.Add(a);
        }
        list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    // ------------------------------------------------------------------ assets

    /// <summary>Changes an asset so that it can be undone and is saved.</summary>
    public static void Change(Object asset, string what, Action change)
    {
        Undo.RecordObject(asset, what);
        change();
        EditorUtility.SetDirty(asset);
    }

    /// <summary>
    /// A field for an asset with a button beside it: New while it is empty (made by <paramref name="create"/>), Open when it is
    /// not.
    /// </summary>
    public static void AssetField(SerializedProperty property, GUIContent label, Func<Object> create, string createTooltip = "Makes a new one and puts it here.")
    {
        // (In a rectangle, so that a [Header] above the field is not drawn too.)
        var row = new Row(EditorGUILayout.GetControlRect());
        bool there = property.objectReferenceValue != null, button = !property.hasMultipleDifferentValues && (there || create != null);
        Rect at = button ? Middle(row.Right(46f)) : default;
        EditorGUI.ObjectField(row.rest, property, new GUIContent(label.text, string.IsNullOrEmpty(label.tooltip) ? TooltipOf(property) : label.tooltip));
        if (!button)
            return;
        if (there)
        {
            if (GUI.Button(at, Text("Open", "Shows it in the Inspector."), EditorStyles.miniButton))
                Show(property.objectReferenceValue);
        }
        else if (GUI.Button(at, Text("New", createTooltip), EditorStyles.miniButton))
        {
            Object made = create();
            if (made != null)
                property.objectReferenceValue = made;
        }
    }

    /// <summary>Selects an asset and points at it in the Project window.</summary>
    public static void Show(Object asset)
    {
        if (asset == null)
            return;
        Selection.activeObject = asset;
        EditorGUIUtility.PingObject(asset);
    }

    /// <summary>A sprite (an item's icon) in a rectangle; a dark square when there is none.</summary>
    public static void Icon(Rect r, Sprite sprite)
    {
        if (Event.current.type != EventType.Repaint)
            return;
        if (sprite == null)
        {
            EditorGUI.DrawRect(r, GrooveColor);
            return;
        }
        // (Its preview comes a moment later the first time; until then the texture it is on.)
        Texture2D picture = AssetPreview.GetAssetPreview(sprite);
        GUI.DrawTexture(r, picture != null ? picture : (Texture)sprite.texture, ScaleMode.ScaleToFit);
    }

    /// <summary>Up to four sprites in one square: what something is made of.</summary>
    public static void Icons(Rect r, IReadOnlyList<Sprite> sprites)
    {
        if (sprites.Count < 2)
        {
            Icon(r, sprites.Count > 0 ? sprites[0] : null);
            return;
        }
        Paint(r, GrooveColor);
        float half = Mathf.Floor(r.width * 0.5f);
        for (int i = 0; i < 4 && i < sprites.Count; i++)
            Icon(new Rect(r.x + (i % 2) * half, r.y + (i / 2) * half, half - 1f, half - 1f), sprites[i]);
    }

    /// <summary>Drags an asset out of a list: call it for the row's rectangle.</summary>
    public static void DragFrom(Rect r, Object asset)
    {
        Event e = Event.current;
        if (e.type != EventType.MouseDrag || asset == null || !r.Contains(e.mousePosition))
            return;
        DragAndDrop.PrepareStartDrag();
        DragAndDrop.objectReferences = new[] { asset };
        DragAndDrop.StartDrag(asset.name);
        e.Use();
    }
}

/// <summary>A scrolling list of rows of one height: only those in view are drawn, so it may be as long as it likes.</summary>
public sealed class SMListView
{
    public Vector2 scroll;
    public readonly float rowHeight;
    /// <summary>
    /// Is the mouse over the list? To be asked in a row before looking whether the mouse is in it: the last row may reach out
    /// of the list, under whatever is drawn below.
    /// </summary>
    public bool UnderMouse { get; private set; }

    public SMListView(float rowHeight) => this.rowHeight = rowHeight;

    /// <summary>Draws the rows that are in view.</summary>
    public void Draw(Rect area, int count, Action<int, Rect> row)
    {
        float width = area.width - (count * rowHeight > area.height ? 14f : 0f);
        UnderMouse = area.Contains(Event.current.mousePosition);
        scroll = GUI.BeginScrollView(area, scroll, new Rect(0f, 0f, width, count * rowHeight));
        int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / rowHeight)), last = Mathf.Min(count - 1, Mathf.FloorToInt((scroll.y + area.height) / rowHeight));
        for (int i = first; i <= last; i++)
            row(i, new Rect(0f, i * rowHeight, width, rowHeight));
        GUI.EndScrollView();
    }

    /// <summary>Scrolls so that this row can be seen.</summary>
    public void Reveal(int index, float height)
    {
        float top = index * rowHeight;
        if (top < scroll.y)
            scroll.y = top;
        else if (top + rowHeight > scroll.y + height)
            scroll.y = top + rowHeight - height;
    }
}
#endif
