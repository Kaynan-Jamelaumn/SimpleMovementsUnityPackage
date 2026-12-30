using UnityEditor;
using UnityEngine;

/// <summary>
/// The Inspector of the water materials: everything as Unity draws it, but the six wave variations as checkboxes with sliders in
/// place of the packed numbers the shader reads. Named in the shaders ("CustomEditor").
/// </summary>
public sealed class WaterMaterialGUI : ShaderGUI
{
    public override void OnGUI(MaterialEditor editor, MaterialProperty[] properties)
    {
        editor.SetDefaultGUIWidths();
        for (int i = 0; i < properties.Length; i++)
        {
            MaterialProperty p = properties[i];
            if (!IsVariation(p.name, out int variation, out bool first))
            {
                if (p.name != "_TessSpacing") // drawn with its checkbox
                    editor.ShaderProperty(p, p.displayName);
                if (p.name == "_Swell" && Tessellation(editor, properties))
                    return; // another shader: draw it anew
            }
            else if (first)
                Variation(editor, variation, p, FindProperty("_Wave" + (variation + 1) + "B", properties));
        }
        EditorGUILayout.Space();
        editor.RenderQueueField();
        editor.EnableInstancingField();
        editor.DoubleSidedGIField();
    }

    private static readonly GUIContent Finer = new GUIContent("Finer Waves Near The Camera", "Tessellation: the graphics card cuts the mesh into smaller triangles " +
        "near the camera, so short waves really move there. For giant lakes, whose mesh is coarse. Only with Water Quality High, and on hardware that can do it.");

    // A material with tessellation has another shader with the same settings. Returns true after changing it.
    private static bool Tessellation(MaterialEditor editor, MaterialProperty[] properties)
    {
        var look = (Material)editor.target;
        bool on = IsTessellated(look);
        EditorGUI.BeginChangeCheck();
        bool wanted = EditorGUILayout.Toggle(Finer, on);
        if (EditorGUI.EndChangeCheck() && wanted != on)
        {
            Shader other = Shader.Find(wanted ? WaterBasin.TessellatedShader : "SimpleMovements/Anime Water");
            if (other != null)
            {
                editor.SetShader(other); // with undo
                return true;
            }
        }
        if (on)
            using (new EditorGUI.IndentLevelScope())
                editor.ShaderProperty(FindProperty("_TessSpacing", properties), "Finest Spacing (m)");
        return false;
    }

    private static bool IsTessellated(Material look) => look.shader != null && look.shader.name == WaterBasin.TessellatedShader;

    // "_Wave1A" ... "_Wave6B"
    private static bool IsVariation(string name, out int variation, out bool first)
    {
        variation = name.Length == 7 && name.StartsWith("_Wave", System.StringComparison.Ordinal) ? name[5] - '1' : -1;
        first = variation >= 0 && name[6] == 'A';
        return variation >= 0 && variation < WaveVariation.Count && (first || name[6] == 'B');
    }

    private static void Variation(MaterialEditor editor, int i, MaterialProperty first, MaterialProperty second)
    {
        if (i == 0)
            EditorGUILayout.LabelField("Wave Variations", EditorStyles.boldLabel);
        Vector4 a = first.vectorValue, b = second.vectorValue;
        bool mixed = first.hasMixedValue || second.hasMixedValue;
        EditorGUI.BeginChangeCheck();
        bool open = WaveVariationGUI.Title(i, a.x > 0.5f, first.hasMixedValue, out bool on);
        if (open)
            WaveVariationGUI.Sliders(ref a, ref b, mixed);
        if (!EditorGUI.EndChangeCheck())
            return;
        a.x = on ? 1f : 0f;
        if (a == first.vectorValue && b == second.vectorValue) // only opened or closed
            return;
        editor.RegisterPropertyChangeUndo("Wave Variation");
        first.vectorValue = a;
        second.vectorValue = b;
    }
}
