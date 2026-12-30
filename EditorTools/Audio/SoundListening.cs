#if UNITY_EDITOR
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Plays sounds in the Editor without Play mode, like the button of an audio clip's preview, and draws that button.</summary>
internal static class SoundListening
{
    private static readonly Type util = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
    private static AudioClip playing;
    private static double until;

    /// <summary>The clip that is heard now (null = none).</summary>
    public static AudioClip Playing => playing != null && EditorApplication.timeSinceStartup < until ? playing : null;

    public static void Play(AudioClip clip)
    {
        Stop();
        if (clip == null)
            return;
        Call("PlayPreviewClip", clip, 0, false);
        playing = clip;
        until = EditorApplication.timeSinceStartup + clip.length;
    }

    public static void Stop()
    {
        Call("StopAllPreviewClips");
        playing = null;
    }

    // (Unity keeps these to itself. Should they ever be gone, the button does nothing.)
    private static void Call(string name, params object[] arguments)
    {
        MethodInfo method = util?.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (method != null && method.GetParameters().Length == arguments.Length)
            method.Invoke(null, arguments);
    }

    /// <summary>A button that plays a clip, or stops it. <paramref name="next"/> gives the clip when it is pressed.</summary>
    public static void Button(Rect r, AudioClip first, Func<AudioClip> next = null, string tip = "Plays it here.")
    {
        AudioClip now = Playing;
        bool mine = now != null && (now == first || (next != null && last == next.Target && next.Target != null));
        using (new EditorGUI.DisabledScope(first == null))
            if (GUI.Button(r, SMEditorGUI.Text(mine ? "Stop" : "Play", mine ? "Stops it." : tip), EditorStyles.miniButton))
            {
                if (mine)
                    Stop();
                else
                {
                    last = next?.Target;
                    Play(next != null ? next() : first);
                }
            }
    }

    private static object last;

    /// <summary>Where the package keeps its soundscapes: an update may put these back.</summary>
    public const string OfThePackage = "/AudioSystem/Soundscapes/";

    /// <summary>The clip that says most about a soundscape: its music, else its air, else a sound from around.</summary>
    public static AudioClip ClipOf(Soundscape s)
    {
        if (s == null)
            return null;
        if (s.HasMusic)
            foreach (AudioClip clip in s.music)
                if (clip != null)
                    return clip;
        if (s.HasAmbience)
            return s.ambience != null ? s.ambience : s.alongWithIt;
        if (s.HasScattered)
            foreach (ScatteredSound around in s.scattered)
                if (around?.sound != null && around.sound.HasSound)
                    return around.sound.Pick();
        return null;
    }

    /// <summary>What there is to hear, in a few words: "music Crypt, air Crypt, 4 sounds from around, echo".</summary>
    public static string Describe(Soundscape s)
    {
        if (s == null)
            return "nothing";
        var says = new System.Collections.Generic.List<string>();
        if (s.silence)
            says.Add("no music");
        else if (s.HasMusic)
            says.Add("music");
        if (s.HasAmbience)
            says.Add((s.ambience != null ? s.ambience : s.alongWithIt).name.ToLowerInvariant() + " in the air");
        if (s.HasScattered)
            says.Add(string.Join(", ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(s.scattered, a => a?.sound != null && a.sound.HasSound), a => string.IsNullOrEmpty(a.name) ? "a sound" : a.name.ToLowerInvariant())));
        if (s.echo != SoundEcho.AsAround)
            says.Add(s.echo == SoundEcho.None ? "no echo" : "echo of a " + ObjectNames.NicifyVariableName(s.echo.ToString()).ToLowerInvariant());
        return says.Count == 0 ? "nothing yet" : string.Join(" · ", says);
    }

    /// <summary>
    /// A row for a soundscape: the field, a button to hear it, and one that makes an own one to change - a copy of what is heard now.
    /// </summary>
    /// <param name="otherwise">What is heard while the field is empty (null = nothing).</param>
    /// <param name="folderOf">The asset beside which a new one is put.</param>
    public static void Slot(SerializedProperty p, string label, string tip, Soundscape otherwise, UnityEngine.Object folderOf, string newName)
    {
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect());
        Rect make = SMEditorGUI.Middle(row.Right(46f)), hear = SMEditorGUI.Middle(row.Right(40f));
        EditorGUI.ObjectField(row.rest, p, SMEditorGUI.Text(label, tip));
        var own = p.objectReferenceValue as Soundscape;
        Button(hear, ClipOf(own != null ? own : otherwise));
        if (own != null)
        {
            if (GUI.Button(make, SMEditorGUI.Text("Open", "Shows it in the Inspector."), EditorStyles.miniButton))
                SMEditorGUI.Show(own);
        }
        else if (GUI.Button(make, SMEditorGUI.Text("Own", "Makes one of its own to change: a copy of what is heard now."), EditorStyles.miniButton))
            p.objectReferenceValue = Copy(otherwise, folderOf, newName);
        SMEditorGUI.Explain(own != null ? Describe(own) : otherwise != null ? $"{(AssetDatabase.GetAssetPath(otherwise).Contains(OfThePackage) ? "The package's" : "As")} \"{otherwise.name}\": {Describe(otherwise)}." : "Nothing of its own: what is heard around goes on.");
    }

    /// <summary>A soundscape as an asset of its own beside another asset, with everything that is in <paramref name="from"/>.</summary>
    public static Soundscape Copy(Soundscape from, UnityEngine.Object beside, string name)
    {
        var made = ScriptableObject.CreateInstance<Soundscape>();
        if (from != null)
            EditorUtility.CopySerialized(from, made);
        string path = beside != null ? AssetDatabase.GetAssetPath(beside) : null;
        string folder = string.IsNullOrEmpty(path) || !path.Contains("/") ? "Assets" : path.Substring(0, path.LastIndexOf('/'));
        path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{SMAssetsEditor.CleanFileName(name)}.asset");
        made.name = System.IO.Path.GetFileNameWithoutExtension(path);
        AssetDatabase.CreateAsset(made, path);
        return made;
    }
}

/// <summary>A sound with its takes: the usual fields, and a button to hear one.</summary>
[CustomPropertyDrawer(typeof(SoundSet))]
internal sealed class SoundSetDrawer : PropertyDrawer
{
    private static readonly string[] parts = { "clips", "volume", "pitch", "maxDistance" };

    public override float GetPropertyHeight(SerializedProperty p, GUIContent label)
    {
        float height = EditorGUIUtility.singleLineHeight;
        if (p.isExpanded)
            foreach (string part in parts)
                height += EditorGUI.GetPropertyHeight(p.FindPropertyRelative(part), true) + 2f;
        return height;
    }

    public override void OnGUI(Rect r, SerializedProperty p, GUIContent label)
    {
        float line = EditorGUIUtility.singleLineHeight;
        SerializedProperty clips = p.FindPropertyRelative("clips");
        var head = new Rect(r.x, r.y, r.width, line);
        int count = clips.arraySize;
        p.isExpanded = EditorGUI.Foldout(new Rect(head.x, head.y, head.width - 124f, line), p.isExpanded, label, true);
        GUI.Label(new Rect(head.xMax - 122f, head.y, 78f, line), count == 0 ? "empty" : count == 1 ? "1 clip" : count + " takes", EditorStyles.miniLabel);
        AudioClip first = count > 0 ? clips.GetArrayElementAtIndex(0).objectReferenceValue as AudioClip : null;
        SoundListening.Button(new Rect(head.xMax - 42f, head.y + 1f, 42f, line - 2f), first,
            count > 1 ? () => clips.GetArrayElementAtIndex(UnityEngine.Random.Range(0, clips.arraySize)).objectReferenceValue as AudioClip : (Func<AudioClip>)null);
        if (!p.isExpanded)
            return;
        float y = r.y + line + 2f;
        using (new EditorGUI.IndentLevelScope())
            foreach (string part in parts)
            {
                SerializedProperty child = p.FindPropertyRelative(part);
                float height = EditorGUI.GetPropertyHeight(child, true);
                EditorGUI.PropertyField(new Rect(r.x, y, r.width, height), child, true);
                y += height + 2f;
            }
    }
}

[CustomEditor(typeof(Soundscape)), CanEditMultipleObjects]
internal sealed class SoundscapeEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var s = (Soundscape)target;
        if (!serializedObject.isEditingMultipleObjects)
        {
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 20f));
            AudioClip music = null;
            if (s.HasMusic)
                foreach (AudioClip clip in s.music)
                    music = music != null ? music : clip;
            SoundListening.Button(SMEditorGUI.Middle(row.Left(42f)), music, null, "Plays its music.");
            GUI.Label(row.Left(40f), "Music", EditorStyles.miniLabel);
            SoundListening.Button(SMEditorGUI.Middle(row.Left(42f)), s.ambience != null ? s.ambience : s.alongWithIt, null, "Plays the sound of the air.");
            GUI.Label(row.Left(40f), "Air", EditorStyles.miniLabel);
            SMEditorGUI.Explain(SoundListening.Describe(s));
            if (AssetDatabase.GetAssetPath(s).Contains(SoundListening.OfThePackage))
                SMEditorGUI.Explain("It belongs to the package: an update may put it back. To change a sound for good, press Own where it is used (Dungeon Studio ▸ Sound, World Sounds).");
        }
        DrawDefaultInspector();
    }
}
#endif
