using UnityEngine;

/// <summary>
/// Unity calls whose overloads differ between Unity versions, behind one call that compiles on every 6000.x and on
/// 7000.x and does on each version exactly what the project already did on Unity 6.4.
/// <list type="bullet">
/// <item><see cref="FindObjectsByType{T}(FindObjectsInactive)"/>: Unity 6.4 (6000.4) added
/// <c>Object.FindObjectsByType&lt;T&gt;(FindObjectsInactive)</c> and deprecated the overloads taking a
/// <see cref="FindObjectsSortMode"/> (the sort order relied on InstanceID). Unity 6000.0 - 6000.3 only have the
/// sort-mode overloads; there the same search runs with <see cref="FindObjectsSortMode.None"/>, which is what the new
/// overload does (unsorted).</item>
/// <item><see cref="HasObjectReferenceId"/> (editor): Unity 6.4 replaced
/// <c>SerializedProperty.objectReferenceInstanceIDValue</c> with <c>objectReferenceEntityIdValue</c> (the old one is a
/// compile error from 6.5).</item>
/// <item><see cref="IdKey"/> and <see cref="IdNumber"/>: <c>Object.GetInstanceID()</c> is obsolete from Unity 6.4 and a
/// compile error from 6.5; its replacement, <c>GetEntityId()</c>, is a 64-bit id from 6.7 that no longer fits an int.</item>
/// <item><see cref="RealtimeEmissionGI"/>: Unity 6.7 renamed <c>MaterialGlobalIlluminationFlags.RealtimeEmissive</c> to
/// <c>RealtimeIndirectEmission</c> (the same flag).</item>
/// </list>
/// Unity defines every UNITY_X_Y_OR_NEWER symbol up to its own version (7000.0 also defines UNITY_6000_4_OR_NEWER), so
/// each branch below is taken on that version and every later one.
/// </summary>
public static class UnityVersionCompat
{
    /// <summary>
    /// Every loaded object of type <typeparamref name="T"/> (no assets), unsorted; objects on inactive GameObjects only
    /// with <see cref="FindObjectsInactive.Include"/>. The same as <c>Object.FindObjectsByType&lt;T&gt;(findObjectsInactive)</c>
    /// on Unity 6.4 and later.
    /// </summary>
    public static T[] FindObjectsByType<T>(FindObjectsInactive findObjectsInactive) where T : Object
    {
#if UNITY_6000_4_OR_NEWER
        return Object.FindObjectsByType<T>(findObjectsInactive);
#else
        return Object.FindObjectsByType<T>(findObjectsInactive, FindObjectsSortMode.None);
#endif
    }

    /// <summary>
    /// A text naming <paramref name="o"/> for as long as it exists in this session, different for every object alive at
    /// the same time: its entity id on Unity 6.4 and later, its instance id before ("0" for null). These ids change
    /// every run: use it for keys that live in memory, never for anything saved. Main thread only (as GetInstanceID).
    /// </summary>
    public static string IdKey(Object o)
    {
        if (ReferenceEquals(o, null))
            return "0";
#if UNITY_6000_4_OR_NEWER
        return o.GetEntityId().ToString();
#else
        return o.GetInstanceID().ToString(System.Globalization.CultureInfo.InvariantCulture);
#endif
    }

    /// <summary>
    /// The same id as a number (0 for null; never 0 for an object): the whole 64-bit entity id on Unity 6.4 and later,
    /// the instance id before. In memory only, main thread only, like <see cref="IdKey"/>.
    /// </summary>
    public static long IdNumber(Object o)
    {
        if (ReferenceEquals(o, null))
            return 0;
#if UNITY_6000_4_OR_NEWER
        return unchecked((long)EntityId.ToULong(o.GetEntityId()));
#else
        return o.GetInstanceID();
#endif
    }

    /// <summary>The material flag for emission that lights its surroundings in realtime global illumination.</summary>
    public const MaterialGlobalIlluminationFlags RealtimeEmissionGI =
#if UNITY_6000_7_OR_NEWER
        MaterialGlobalIlluminationFlags.RealtimeIndirectEmission;
#else
        MaterialGlobalIlluminationFlags.RealtimeEmissive;
#endif

    private static Shader defaultLit;

    /// <summary>
    /// A lit shader for a material made in code when no template material is at hand: URP's Lit, HDRP's Lit, the
    /// Built-in pipeline's Standard (only Unity versions before 7000 have that pipeline), then Sprites/Default, and
    /// last Unity's error shader, so that <c>new Material(...)</c> always gets a shader.
    /// </summary>
    public static Shader DefaultLitShader
    {
        get
        {
            if (defaultLit == null)
            {
                defaultLit = Shader.Find("Universal Render Pipeline/Lit");
                if (defaultLit == null) defaultLit = Shader.Find("HDRP/Lit");
                if (defaultLit == null) defaultLit = Shader.Find("Standard");
                if (defaultLit == null) defaultLit = Shader.Find("Sprites/Default");
                if (defaultLit == null) defaultLit = Shader.Find("Hidden/InternalErrorShader");
            }
            return defaultLit;
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// True when an object reference property holds a reference id - also when the object it names is gone (a missing
    /// reference: <c>objectReferenceValue</c> is null but the id is not). The same as
    /// <c>property.objectReferenceEntityIdValue != default</c> on Unity 6.4 and later.
    /// </summary>
    public static bool HasObjectReferenceId(UnityEditor.SerializedProperty property)
    {
        if (property == null)
            return false;
#if UNITY_6000_4_OR_NEWER
        return property.objectReferenceEntityIdValue != default;
#else
        return property.objectReferenceInstanceIDValue != 0;
#endif
    }
#endif
}
