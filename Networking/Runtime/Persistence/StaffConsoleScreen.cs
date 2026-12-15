#if FISHNET
using System.Collections.Generic;
using GameNet.Persistence;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The staff console in the game. <see cref="ToggleKey"/> (F8) opens it, but only for a player the server named as staff after the login (and for the host's own player, which counts as the
    /// server's console). Lines go to the server, which decides what the account may do (<see cref="ServerConsole"/>, <see cref="ServerCommandRunner"/>); the replies are shown here. While it is
    /// open the game's own controls are paused and the pointer is free. Escape or the key closes it.
    /// </summary>
    [DisallowMultipleComponent]
    public class StaffConsoleScreen : MonoBehaviour
    {
        /// <summary>The key that opens and closes the console.</summary>
        public static KeyCode ToggleKey = KeyCode.F8;

        private const int MaxLines = 200;
        private const string InputName = "SM.StaffConsole.Input";

        private static StaffConsoleScreen instance;

        private NetLogin login;
        private readonly List<string> lines = new List<string>();
        private string input = "";
        private bool open;
        private bool focusInput;
        private Vector2 scroll;
        private CursorLockMode previousLock;
        private bool previousVisible;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            ToggleKey = KeyCode.F8;
        }

        public static StaffConsoleScreen Show(NetLogin login)
        {
            if (instance == null)
            {
                var go = new GameObject("[Staff Console]");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<StaffConsoleScreen>();
            }
            instance.Bind(login);
            return instance;
        }

        private void Bind(NetLogin next)
        {
            if (login == next)
                return;
            if (login != null)
                login.StaffReplyReceived -= OnReply;
            login = next;
            if (login != null)
                login.StaffReplyReceived += OnReply;
        }

        private void OnReply(string text)
        {
            foreach (string line in (text ?? "").Split('\n'))
                Add(line);
        }

        private void Add(string line)
        {
            lines.Add(line ?? "");
            if (lines.Count > MaxLines)
                lines.RemoveRange(0, lines.Count - MaxLines);
            scroll.y = float.MaxValue; // follow the newest line
        }

        private void Update()
        {
            if (login == null || login.ClientStaffRole == StaffRole.None)
            {
                SetOpen(false); // logged out, or another server: no console
                return;
            }
            if (NetInput.KeyPressed(ToggleKey))
                SetOpen(!open);
        }

        private void SetOpen(bool on)
        {
            if (on == open)
                return;
            open = on;
            if (on)
            {
                InputBindingStore.BlockGameplayInput(this);
                previousLock = Cursor.lockState;
                previousVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                focusInput = true;
                if (lines.Count == 0)
                    Add("Staff console (" + login.ClientStaffRole + "). Type help for the commands; " + ToggleKey + " or Escape closes it.");
            }
            else
            {
                InputBindingStore.UnblockGameplayInput(this);
                Cursor.lockState = previousLock;
                Cursor.visible = previousVisible;
            }
        }

        private void OnDisable() => SetOpen(false);

        private void OnDestroy()
        {
            SetOpen(false);
            Bind(null);
            if (instance == this)
                instance = null;
        }

        private void OnGUI()
        {
            if (!open)
                return;
            Event e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                e.Use();
                SetOpen(false);
                return;
            }
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) && GUI.GetNameOfFocusedControl() == InputName)
            {
                e.Use();
                Send();
            }
            float width = Mathf.Min(760f, Screen.width - 32f);
            float height = Mathf.Min(380f, Screen.height * 0.55f);
            GUILayout.BeginArea(new Rect(16f, 16f, width, height), GUI.skin.box);
            GUILayout.Label("Staff console");
            scroll = GUILayout.BeginScrollView(scroll);
            foreach (string line in lines)
                GUILayout.Label(line);
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            GUI.SetNextControlName(InputName);
            input = GUILayout.TextField(input, ServerCommandRunner.MaxLineChars);
            if (GUILayout.Button("Send", GUILayout.Width(70f)))
                Send();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            if (focusInput)
            {
                GUI.FocusControl(InputName);
                focusInput = false;
            }
        }

        private void Send()
        {
            string line = (input ?? "").Trim();
            input = "";
            if (line.Length == 0 || login == null)
                return;
            Add("> " + line);
            login.SendStaffCommand(line);
        }
    }
}
#endif
