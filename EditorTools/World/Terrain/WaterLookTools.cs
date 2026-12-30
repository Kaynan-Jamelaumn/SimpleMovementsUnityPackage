#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// What the Terrain Generator's inspector uses of the water system's own editor tools. Those are in an Editor folder, which Unity
/// compiles after this class, so they hand themselves in when the editor starts: see WaterLookToolsSetup in Scenery/PaintedTerrain/Editor.
/// Without them (null) the inspector only shows the plain material fields.
/// </summary>
public static class WaterLookTools
{
    /// <summary>The ready-made looks of the water system (Scenery/PaintedTerrain/Water/Materials), by name.</summary>
    public static Func<Material[]> ReadyMade;
    /// <summary>The project is drawn with URP, which the looks are made for.</summary>
    public static Func<bool> UsesUrp;
    /// <summary>What the water wants and the project's URP assets have off, one line for each asset; empty = all is well.</summary>
    public static Func<List<string>> UrpProblems;
    /// <summary>Switches all of it on.</summary>
    public static Action SwitchOnUrp;
    /// <summary>Does a look have the effects below the surface, with all of them off?</summary>
    public static Func<Material, bool> IsPlainUnderwater;
    /// <summary>Switches them on, for all water with this look.</summary>
    public static Action<Material> SwitchOnUnderwater;
}
#endif
