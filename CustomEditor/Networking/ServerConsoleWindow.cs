#if UNITY_EDITOR && FISHNET
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace GameNet.EditorTools
{
    /// <summary>
    /// Tools ▸ SimpleMovements ▸ Network ▸ Persistence ▸ Server Console: the operator's commands for the server running in Play Mode (a host or a server), the same ones a dedicated server reads
    /// from its terminal: help, players, status, kick, say, ban, unban, endsessions, save, stop, cancel. <see cref="ServerConsole"/> runs them; this window only types and shows.
    /// </summary>
    public class ServerConsoleWindow : EditorWindow
    {
        private const int MaxLines = 400;
        private const string InputName = "SM.ServerConsole.Input";

        private readonly List<string> lines = new List<string>();
        private string input = "";
        private Vector2 scroll;

        [MenuItem(SMMenu.Root + "Network/Persistence/Server Console (Play Mode)...", false, SMMenu.Network + 153)]
        public static void Open()
        {
            var window = GetWindow<ServerConsoleWindow>(false, "Server Console", true);
            window.minSize = new Vector2(420f, 240f);
            window.Show();
        }

        private void OnEnable() => ServerConsole.Output += OnOutput;

        private void OnDisable() => ServerConsole.Output -= OnOutput;

        private void OnOutput(string line)
        {
            lines.Add(line ?? "");
            if (lines.Count > MaxLines)
                lines.RemoveRange(0, lines.Count - MaxLines);
            scroll.y = float.MaxValue;
            Repaint();
        }

        private void OnGUI()
        {
            ServerConsole console = Application.isPlaying ? ServerConsole.Active : null;
            if (console == null)
                EditorGUILayout.HelpBox("Start a server or a host (Play) to use the console. The same commands work in the terminal of a dedicated server, and in the game for the accounts on the staff lists (Persistence Settings, F8).", MessageType.Info);
            else if (console.RestartSecondsLeft > 0)
                EditorGUILayout.HelpBox($"A restart is counting down: {Mathf.CeilToInt((float)console.RestartSecondsLeft)} s left ('cancel' calls it off).", MessageType.Warning);

            scroll = EditorGUILayout.BeginScrollView(scroll);
            foreach (string line in lines)
                EditorGUILayout.SelectableLabel(line, EditorStyles.label, GUILayout.Height(EditorGUIUtility.singleLineHeight));
            EditorGUILayout.EndScrollView();

            using (new EditorGUI.DisabledScope(console == null))
            {
                Event e = Event.current;
                bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && GUI.GetNameOfFocusedControl() == InputName;
                EditorGUILayout.BeginHorizontal();
                GUI.SetNextControlName(InputName);
                input = EditorGUILayout.TextField(input);
                bool run = GUILayout.Button("Run", GUILayout.Width(60f));
                EditorGUILayout.EndHorizontal();
                if ((run || enter) && console != null)
                {
                    if (enter)
                        e.Use();
                    string line = (input ?? "").Trim();
                    input = "";
                    if (line.Length > 0)
                    {
                        OnOutput("> " + line);
                        console.RunConsole(line); // the reply arrives through ServerConsole.Output
                    }
                    GUI.FocusControl(InputName);
                }
            }
            if (GUILayout.Button("Clear", GUILayout.Width(60f)))
                lines.Clear();
        }

        private void Update()
        {
            if (Application.isPlaying && ServerConsole.Active != null && ServerConsole.Active.RestartSecondsLeft > 0)
                Repaint(); // the countdown
        }
    }
}
#endif
