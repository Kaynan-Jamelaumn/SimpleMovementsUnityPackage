#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools ▸ SimpleMovements ▸ Scene ▸ Sounds: everything the package can sound like, to listen to - places, creatures, things and
/// steps - and the switches for what makes a sound by itself.
/// </summary>
internal sealed class SoundsWindow : EditorWindow
{
    private static readonly string[] tabs = { "Places", "Creatures", "Things", "Steps" };
    private static readonly (string field, string name)[] switches =
    {
        ("dungeons", "Dungeons"), ("world", "Open World"), ("creatures", "Creatures"), ("player", "The Player"),
        ("things", "Doors, Chests, Traps"), ("fightMusic", "Fight Music"), ("echo", "Echo"),
    };

    [SerializeField] private int tab;
    [SerializeField] private string search = "";
    private Vector2 scroll;
    private string tryName = "";

    [MenuItem(SMMenu.Root + "Scene/Sounds...", false, SMMenu.Scene + 19)]
    public static void Open()
    {
        var w = GetWindow<SoundsWindow>("Sounds");
        w.minSize = new Vector2(330f, 300f);
    }

    private void OnDisable() => SoundListening.Stop();

    private void OnInspectorUpdate() => Repaint();

    private void OnGUI()
    {
        SoundLibrary library = SoundLibrary.Instance;
        if (library == null)
        {
            EditorGUILayout.HelpBox("The Sound Library is missing (AudioSystem/Resources/SimpleMovements/Sound Library): nothing makes a sound by itself.", MessageType.Warning);
            return;
        }
        float width = position.width;
        using (new SMEditorGUI.Column(width - 20f))
        {
            GUILayout.Label("What Makes A Sound By Itself", EditorStyles.boldLabel);
            var so = new SerializedObject(library);
            int across = Mathf.Max(1, Mathf.FloorToInt((width - 20f) / 160f));
            for (int i = 0; i < switches.Length; i += across)
            {
                Rect r = EditorGUILayout.GetControlRect();
                for (int k = 0; k < across && i + k < switches.Length; k++)
                {
                    SerializedProperty p = so.FindProperty(switches[i + k].field);
                    p.boolValue = EditorGUI.ToggleLeft(new Rect(r.x + k * 160f, r.y, 156f, r.height), SMEditorGUI.Text(switches[i + k].name, p.tooltip), p.boolValue);
                }
            }
            so.ApplyModifiedProperties();
            GUILayout.Space(4f);
            var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 21f));
            Rect find = row.Right(Mathf.Clamp(width * 0.3f, 80f, 200f));
            tab = GUI.Toolbar(row.rest, tab, tabs, EditorStyles.miniButton);
            search = EditorGUI.TextField(find, search, EditorStyles.toolbarSearchField);
            if (tab == 1)
            {
                tryName = EditorGUILayout.TextField(SMEditorGUI.Text("Which For A Mob Called", "Type the name of a mob: the voice it gets by itself."), tryName);
                if (tryName.Length > 0)
                    SMEditorGUI.Explain(library.VoiceNamed(tryName) != null ? $"It sounds like a {library.VoiceNamed(tryName).name}." : "No voice has a word of it: a fighting mob gets Small, Beast or Giant by its size, a peaceful one is silent.");
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            using (new SMEditorGUI.Column(width - 36f))
                switch (tab)
                {
                    case 0:
                        foreach (Soundscape s in library.places)
                            if (s != null && Found(s.name))
                                Line(s, s.name, SoundListening.Describe(s), SoundListening.ClipOf(s));
                        break;
                    case 1:
                        foreach (CreatureVoice v in library.voices)
                            if (v != null && (Found(v.name) || Array.Exists(v.words, Found)))
                                Creature(v);
                        break;
                    case 2:
                        foreach (SoundLibrary.Thing t in library.thingSounds)
                            if (t != null && Found(t.what.ToString()))
                                Line(library, ObjectNames.NicifyVariableName(t.what.ToString()), $"{t.sound.clips.Length} takes, heard {t.sound.maxDistance:0} m", First(t.sound));
                        break;
                    default:
                        foreach (SoundLibrary.Steps s in library.steps)
                            if (s != null && Found(s.ground.ToString()))
                                Line(library, s.ground.ToString(), $"{s.sound.clips.Length} takes", First(s.sound));
                        break;
                }
            EditorGUILayout.EndScrollView();
        }
    }

    private bool Found(string name) => string.IsNullOrEmpty(search) || name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

    private static AudioClip First(SoundSet s) => s != null && s.HasSound ? Array.Find(s.clips, c => c != null) : null;

    private static void Line(UnityEngine.Object asset, string name, string says, AudioClip clip)
    {
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 32f));
        SoundListening.Button(SMEditorGUI.Middle(row.Left(42f)), clip);
        if (GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Open", "Shows it in the Inspector."), EditorStyles.miniButton))
            SMEditorGUI.Show(asset);
        GUI.Label(new Rect(row.rest.x, row.rest.y, row.rest.width, 17f), name, EditorStyles.boldLabel);
        GUI.Label(new Rect(row.rest.x, row.rest.y + 15f, row.rest.width, 15f), SMEditorGUI.Text(says, says), EditorStyles.miniLabel);
    }

    private static void Creature(CreatureVoice v)
    {
        var row = new SMEditorGUI.Row(EditorGUILayout.GetControlRect(false, 34f));
        if (GUI.Button(SMEditorGUI.Middle(row.Right(46f)), SMEditorGUI.Text("Open", "Shows it in the Inspector."), EditorStyles.miniButton))
            SMEditorGUI.Show(v);
        string words = string.Join(", ", v.words);
        GUI.Label(new Rect(row.rest.x, row.rest.y, row.rest.width, 17f), SMEditorGUI.Text($"{v.name}   ({words})", words), EditorStyles.boldLabel);
        float x = row.rest.x, wide = Mathf.Min(62f, row.rest.width / 5f - 2f);
        foreach ((string name, SoundSet sound) in new[] { ("Idle", v.idle), ("Alert", v.alert), ("Attack", v.attack), ("Hurt", v.hurt), ("Death", v.death) })
        {
            AudioClip clip = First(sound);
            using (new EditorGUI.DisabledScope(clip == null))
                if (GUI.Button(new Rect(x, row.rest.y + 17f, wide, 16f), name, EditorStyles.miniButton))
                    SoundListening.Play(sound.Pick());
            x += wide + 2f;
        }
    }
}
#endif
