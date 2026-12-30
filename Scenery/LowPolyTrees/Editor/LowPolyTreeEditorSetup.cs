#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Where the low poly tree tools sit in this project: their menu, the folder they write to by default, how a folder is
/// made and where their guide is. The only file of the tools that knows where they were installed.
/// </summary>
public static class LowPolyTreeEditorSetup
{
    /// <summary>World ▸ Low Poly Trees.</summary>
    public const string Menu = SMMenu.LowPolyTrees;
    public const int MenuPriority = SMMenu.Order.LowPolyTrees;

    private const string ScriptTail = "/Editor/LowPolyTreeEditorSetup.cs";

    /// <summary>The tools' folder (the one holding Runtime and Editor), wherever it was put in the project.</summary>
    public static string Root
    {
        get
        {
            foreach (string guid in AssetDatabase.FindAssets("LowPolyTreeEditorSetup t:MonoScript"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid).Replace('\\', '/');
                if (path.EndsWith(ScriptTail, StringComparison.Ordinal))
                    return path.Substring(0, path.Length - ScriptTail.Length);
            }
            return "Assets/Scripts/Scenery/LowPolyTrees";
        }
    }

    /// <summary>The Generated folder next to the tools' scripts (Assets/LowPolyTrees/Generated where they were imported).</summary>
    public static string DefaultFolder => Root + "/Generated";

    /// <summary>Where the prefabs go by default and how they are used, for the Help dialog.</summary>
    public const string Where =
        "The prefabs go to the Generated folder next to the tools' scripts by default (the generator window can pick " +
        "another folder). Drag them into a scene or give them to your own placement tools.";

    /// <summary>Makes a project folder (and its parents) when missing; returns its path.</summary>
    public static string EnsureFolder(string folder)
    {
        folder = folder.Replace('\\', '/').TrimEnd('/');
        if (AssetDatabase.IsValidFolder(folder))
            return folder;
        int slash = folder.LastIndexOf('/');
        if (slash <= 0)
            throw new ArgumentException("Not a folder inside the project's Assets folder: " + folder);
        string parent = EnsureFolder(folder.Substring(0, slash));
        AssetDatabase.CreateFolder(parent, folder.Substring(slash + 1));
        return folder;
    }

    /// <summary>Opens the tools' guide (README.md in their folder).</summary>
    public static void OpenGuide()
    {
        string guide = Root + "/README.md";
        var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(guide);
        if (asset != null)
            AssetDatabase.OpenAsset(asset);
        else
            Debug.Log("Low Poly Trees: the guide is README.md in the tools' folder (" + Root + ").");
    }
}
#endif
