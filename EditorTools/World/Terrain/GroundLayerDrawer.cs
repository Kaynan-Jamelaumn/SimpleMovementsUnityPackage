#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>Draws a <see cref="GroundLayer"/>: its picture, where it shows, and only the settings that count there.</summary>
[CustomPropertyDrawer(typeof(GroundLayer))]
public sealed class GroundLayerDrawer : PropertyDrawer
{
    private const float Line = 20f, Picture = 74f, Gap = 8f;

    private static readonly GUIContent[] Places =
    {
        new GUIContent("In Patches"), new GUIContent("On Slopes"), new GUIContent("High Up"), new GUIContent("Low Down"), new GUIContent("Near Water"),
    };

    private static GroundPlace PlaceOf(SerializedProperty layer) => (GroundPlace)layer.FindPropertyRelative("place").enumValueIndex;

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        int rows = PlaceOf(property) == GroundPlace.High || PlaceOf(property) == GroundPlace.Low ? 7 : 6;
        return Mathf.Max(Picture, rows * Line) + 4f;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        position = EditorGUI.IndentedRect(position);
        int indent = EditorGUI.indentLevel;
        float labels = EditorGUIUtility.labelWidth;
        EditorGUI.indentLevel = 0;

        SerializedProperty texture = property.FindPropertyRelative("texture"), place = property.FindPropertyRelative("place");
        var picture = new Rect(position.x, position.y + 2f, Picture, Picture);
        DrawPicture(picture, texture.objectReferenceValue as Texture2D);

        var row = new Rect(picture.xMax + Gap, position.y, position.xMax - picture.xMax - Gap, Line - 2f);
        EditorGUIUtility.labelWidth = Mathf.Min(108f, row.width * 0.36f);
        Rect Next()
        {
            Rect r = row;
            row.y += Line;
            return r;
        }
        void Field(string field, string name)
        {
            SerializedProperty p = property.FindPropertyRelative(field);
            EditorGUI.PropertyField(Next(), p, new GUIContent(name, p.tooltip));
        }

        EditorGUI.PropertyField(Next(), texture, new GUIContent("Texture", texture.tooltip));
        EditorGUI.BeginChangeCheck();
        int chosen = EditorGUI.Popup(Next(), new GUIContent("Shows", place.tooltip), place.enumValueIndex, Places);
        if (EditorGUI.EndChangeCheck() && chosen != place.enumValueIndex)
        {
            place.enumValueIndex = chosen;
            Usual(property, (GroundPlace)chosen);
        }
        switch (PlaceOf(property))
        {
            case GroundPlace.Patches:
                Field("amount", "Share");
                Field("size", "Patch Size");
                Field("softness", "Soft Edges");
                break;
            case GroundPlace.Slopes:
                Range(Next(), property, "Steepness (°)", 0f, 90f);
                Field("amount", "At Most");
                Field("size", "Tongues");
                break;
            case GroundPlace.High:
            case GroundPlace.Low:
                FromTo(Next(), property, PlaceOf(property) == GroundPlace.High ? "Begins / Full At" : "Full / Ends At");
                Field("amount", "At Most");
                Field("size", "Tongues");
                Field("softness", "Tongue Height");
                break;
            default:
                Range(Next(), property, "Wetness", 0f, 1f);
                Field("amount", "At Most");
                Field("size", "Tongues");
                break;
        }
        Field("scale", "Picture Size (x)");

        EditorGUIUtility.labelWidth = labels;
        EditorGUI.indentLevel = indent;
        EditorGUI.EndProperty();
    }

    private static void DrawPicture(Rect r, Texture2D texture)
    {
        SMEditorGUI.Paint(r, SMEditorGUI.GrooveColor);
        if (texture == null)
        {
            GUI.Label(r, SMEditorGUI.Text("no texture", "It shows once it has a texture."), SMEditorGUI.Centred);
            return;
        }
        if (Event.current.type == EventType.Repaint)
            GUI.DrawTextureWithTexCoords(r, texture, new Rect(0f, 0f, 0.6f, 0.6f), false);
        if (GUI.Button(r, SMEditorGUI.Text("", $"{texture.name}, {texture.width} x {texture.height}. Click to find it in the project."), GUIStyle.none))
            EditorGUIUtility.PingObject(texture);
    }

    /// <summary>Two numbers with a slider between them.</summary>
    private static void Range(Rect r, SerializedProperty layer, string name, float least, float most)
    {
        SerializedProperty from = layer.FindPropertyRelative("from"), to = layer.FindPropertyRelative("to");
        const float number = 44f;
        Rect at = EditorGUI.PrefixLabel(r, new GUIContent(name, from.tooltip));
        float a = from.floatValue, b = to.floatValue;
        EditorGUI.BeginChangeCheck();
        a = EditorGUI.FloatField(new Rect(at.x, at.y, number, at.height), a);
        EditorGUI.MinMaxSlider(new Rect(at.x + number + 5f, at.y, Mathf.Max(10f, at.width - 2f * number - 10f), at.height), ref a, ref b, least, most);
        b = EditorGUI.FloatField(new Rect(at.xMax - number, at.y, number, at.height), b);
        if (EditorGUI.EndChangeCheck())
        {
            float step = most > 10f ? 10f : 100f;
            from.floatValue = Mathf.Clamp(Mathf.Round(a * step) / step, least, most);
            to.floatValue = Mathf.Clamp(Mathf.Round(b * step) / step, from.floatValue, most);
        }
    }

    private static void FromTo(Rect r, SerializedProperty layer, string name)
    {
        SerializedProperty from = layer.FindPropertyRelative("from"), to = layer.FindPropertyRelative("to");
        Rect at = EditorGUI.PrefixLabel(r, new GUIContent(name, from.tooltip));
        float half = (at.width - 6f) * 0.5f;
        EditorGUI.PropertyField(new Rect(at.x, at.y, half, at.height), from, GUIContent.none);
        EditorGUI.PropertyField(new Rect(at.xMax - half, at.y, half, at.height), to, GUIContent.none);
    }

    /// <summary>The numbers a layer starts with where it was put now: degrees mean nothing by the water.</summary>
    private static void Usual(SerializedProperty layer, GroundPlace place)
    {
        GroundLayer usual = GroundPresets.Usual(place);
        layer.FindPropertyRelative("amount").floatValue = usual.amount;
        layer.FindPropertyRelative("size").floatValue = usual.size;
        layer.FindPropertyRelative("softness").floatValue = usual.softness;
        layer.FindPropertyRelative("from").floatValue = usual.from;
        layer.FindPropertyRelative("to").floatValue = usual.to;
    }
}

/// <summary>What ground layers start with.</summary>
public static class GroundPresets
{
    /// <summary>A layer with numbers that look right for a place, without a texture.</summary>
    public static GroundLayer Usual(GroundPlace place)
    {
        switch (place)
        {
            case GroundPlace.Patches: return GroundLayer.Patches(null, 0.3f, 16f);
            case GroundPlace.Slopes: return GroundLayer.At(place, null, 30f, 42f);
            case GroundPlace.High: return GroundLayer.At(place, null, 60f, 80f, 1f, 14f);
            case GroundPlace.Low: return GroundLayer.At(place, null, -2f, 1f, 1f, 8f);
            default: return GroundLayer.At(place, null, 0.35f, 0.75f);
        }
    }
}
#endif
