using UnityEditor;
using UnityEngine;

/// <summary>Draws the settings of one wave variation, the same in a water material and in <see cref="WaterWaveVariations"/>.</summary>
internal static class WaveVariationGUI
{
    private static readonly string[] Titles = { "Main Swell", "Cross Swell", "Back Swell", "Wind Waves", "Chop", "Small Waves" };
    private static readonly string[] Tips =
    {
        "The long waves that go the main way.", "Long waves that cross them from the side.", "Waves that come back, as from a far shore.",
        "Shorter waves the wind drives.", "Short waves that run into each other.", "The smallest ones, from all sides."
    };
    private static readonly GUIContent Height = new GUIContent("Height", "As a share of the Wave Height."),
        Length = new GUIContent("Length", "From crest to crest, as a share of the Wave Length."),
        Direction = new GUIContent("Direction", "Where these waves go, in degrees off the main direction."),
        Spread = new GUIContent("Spread", "Every variation is two waves that go apart by this angle. At 180 they run against each other, and the water slaps up and down in place."),
        Speed = new GUIContent("Speed", "As a share of the Wave Speed. Long waves are faster than short ones by themselves."),
        Sharpness = new GUIContent("Sharpness", "How pointed the crests are, as a share of the Wave Sharpness."),
        Chaos = new GUIContent("Chaos", "0: straight, even waves. 1: bent crests, and waves that grow and fade from place to place.");

    private static bool IsOpen(int i) => SessionState.GetBool("SimpleMovements.Wave" + i, false);

    /// <summary>The line with the checkbox. Returns whether the settings below it are open.</summary>
    internal static bool Title(int i, bool on, bool mixed, out bool switched)
    {
        Rect line = EditorGUILayout.GetControlRect();
        var box = new Rect(line.x + 16f, line.y, 18f, line.height);
        var name = new Rect(line.x + 36f, line.y, line.width - 36f, line.height);
        bool open = IsOpen(i);
        bool now = EditorGUI.Foldout(new Rect(line.x + 12f, line.y, 4f, line.height), open, GUIContent.none);
        if (GUI.Button(name, new GUIContent(Titles[i], Tips[i]), on ? EditorStyles.boldLabel : EditorStyles.label))
            now = !open;
        if (now != open)
            SessionState.SetBool("SimpleMovements.Wave" + i, now);
        EditorGUI.showMixedValue = mixed;
        switched = EditorGUI.Toggle(box, on);
        EditorGUI.showMixedValue = false;
        return now;
    }

    /// <summary>The sliders. The numbers are the ones a material has: see WaveVariation.Pack.</summary>
    internal static void Sliders(ref Vector4 a, ref Vector4 b, bool mixed)
    {
        EditorGUI.showMixedValue = mixed;
        using (new EditorGUI.IndentLevelScope(2))
        {
            a.y = EditorGUILayout.Slider(Height, a.y, 0f, 2f);
            a.z = EditorGUILayout.Slider(Length, a.z, 0.05f, 3f);
            a.w = EditorGUILayout.Slider(Direction, a.w, -180f, 180f);
            b.x = EditorGUILayout.Slider(Spread, b.x, 0f, 180f);
            b.y = EditorGUILayout.Slider(Speed, b.y, 0f, 3f);
            b.z = EditorGUILayout.Slider(Sharpness, b.z, 0f, 2f);
            b.w = EditorGUILayout.Slider(Chaos, b.w, 0f, 1f);
        }
        EditorGUI.showMixedValue = false;
    }

    /// <summary>One variation of a component: the same lines, from its serialized fields.</summary>
    internal static void Fields(SerializedProperty variation, int i)
    {
        SerializedProperty enabled = variation.FindPropertyRelative("enabled");
        EditorGUI.BeginChangeCheck();
        bool open = Title(i, enabled.boolValue, enabled.hasMultipleDifferentValues, out bool on);
        if (EditorGUI.EndChangeCheck() && on != enabled.boolValue)
            enabled.boolValue = on;
        if (!open)
            return;
        using (new EditorGUI.IndentLevelScope(2))
        {
            Field(variation, "height", Height);
            Field(variation, "length", Length);
            Field(variation, "direction", Direction);
            Field(variation, "spread", Spread);
            Field(variation, "speed", Speed);
            Field(variation, "sharpness", Sharpness);
            Field(variation, "chaos", Chaos);
        }
    }

    private static void Field(SerializedProperty variation, string name, GUIContent label) =>
        EditorGUILayout.PropertyField(variation.FindPropertyRelative(name), label);
}
