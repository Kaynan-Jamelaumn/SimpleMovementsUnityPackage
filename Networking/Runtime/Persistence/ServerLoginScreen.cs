#if FISHNET
using System;
using GameNet.Persistence;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// What a player sees between connecting to a server that keeps accounts and entering the world: the login (account and password, or
    /// nothing at all for the dev login on the host's own machine), the list of the account's characters on the SERVER, and the character
    /// creation screen (the same one the offline start screens use; the server checks what it creates). Shown by <see cref="NetLogin"/> when the
    /// server says it keeps accounts; closes itself when this machine's player appears.
    /// </summary>
    [DisallowMultipleComponent]
    public class ServerLoginScreen : MonoBehaviour
    {
        private static ServerLoginScreen instance;

        private NetLogin login;
        private string account = "";
        private string password = "";
        private string confirm = "";
        private string inviteCode = "";
        private bool registering;
        private Vector2 scroll;
        private string armedDelete = "";
        private bool autoTried;
        private bool creatorOpen;
        private bool offeredCreator;
        private string localNote = "";
        private bool changingPassword;
        private string oldPassword = "";
        private string newPassword = "";
        private string newPassword2 = "";
        // "Stay logged in on this device": OFF at every start (a shared computer must never remember somebody by accident); the token is only stored after a login that succeeded
        private bool stayLoggedIn;
        private string pendingAccount;
        private bool loggingOutEverywhere;
        private string everywherePassword = "";
        private float leaveAtTime;
        private bool backFromWorld;

        private Canvas canvas;
        private CharacterPreviewStage stage;
        private CharacterCreatorPanel creator;

        private const string AccountPref = "SimpleMovements.LastAccount";

        public static ServerLoginScreen Show(NetLogin login)
        {
            if (instance != null)
            {
                instance.Bind(login);
                return instance;
            }
            var go = new GameObject("[Login Screen]");
            instance = go.AddComponent<ServerLoginScreen>();
            instance.Bind(login);
            return instance;
        }

        /// <summary>The player left the world for the character list: the list is shown as it is (the character played last is NOT entered again by itself).</summary>
        internal void BackFromWorld()
        {
            autoTried = true;
            backFromWorld = true;
            localNote = "";
        }

        private void Bind(NetLogin next)
        {
            if (login == next)
                return;
            if (login != null)
            {
                login.PasswordChangeFinished -= OnPasswordChanged;
                login.ServerKeyLearned -= OnKeyLearned;
                login.LogOutEverywhereFinished -= OnLoggedOutEverywhere;
            }
            login = next;
            if (login != null)
            {
                login.PasswordChangeFinished += OnPasswordChanged;
                login.ServerKeyLearned += OnKeyLearned;
                login.LogOutEverywhereFinished += OnLoggedOutEverywhere;
            }
        }

        private void OnLoggedOutEverywhere(bool ok, string message)
        {
            // only fixed sentences: what the server said is shown for a refusal (it is a short sentence for players), nothing about any token
            localNote = ok ? "Every other device and session of this account was logged out." : (string.IsNullOrEmpty(message) ? "That did not work. Check the password and try again." : message);
            if (ok)
                loggingOutEverywhere = false;
            everywherePassword = "";
        }

        private void OnPasswordChanged(bool ok, string message)
        {
            localNote = ok ? "Your password was changed." : (string.IsNullOrEmpty(message) ? "The password could not be changed." : message);
            if (ok)
            {
                changingPassword = false;
                oldPassword = newPassword = newPassword2 = "";
            }
        }

        private void OnKeyLearned(string fingerprint)
        {
            localNote = "First connection to this server: the game remembered its identity (" + fingerprint + "). If it ever changes, the game will refuse to log in. " +
                        "For a published game the server's key should be built in instead (Security Settings).";
        }

        private void Awake()
        {
            try
            {
                account = PlayerPrefs.GetString(AccountPref, "");
                // an older build stored whatever was typed in the field BEFORE the login was tried: a password typed into the name field must not come back on the screen (or sit in the registry / plist) for ever
                if (account.Length > 0 && !NameRules.IsValidAccountName(account.Trim(), out string ignored))
                {
                    account = "";
                    PlayerPrefs.DeleteKey(AccountPref);
                }
            }
            catch (Exception)
            {
                account = "";
            }
        }

        private void OnDestroy()
        {
            if (instance == this)
                instance = null;
            Bind(null);
            if (stage != null)
                Destroy(stage.gameObject);
            if (canvas != null)
                Destroy(canvas.gameObject);
        }

        private void Update()
        {
            if (login == null)
            {
                Destroy(gameObject);
                return;
            }
            if (leaveAtTime > 0f && Time.realtimeSinceStartup >= leaveAtTime)
            {
                // "Forget this device" ended the session: a moment later (the logout message must reach the server first) the player goes back to the menu
                leaveAtTime = 0f;
                if (NetBootstrap.Instance != null)
                    NetBootstrap.Instance.Disconnect();
                return;
            }
            // (at the list, a player object of this machine is the one that just left the world: its removal is still on its way)
            if (NetPlayer.Local != null && login.Phase != NetLogin.ClientPhase.LoggedIn)
            {
                login.NotifyInWorld();
                Destroy(gameObject);
                return;
            }
            if (login.Phase != NetLogin.ClientPhase.LoggedIn)
                return;
            if (backFromWorld && (Cursor.lockState != CursorLockMode.None || !Cursor.visible))
            {
                // back from the world: whatever the game's camera or a closing menu did to the cursor, the list needs it
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            if (pendingAccount != null)
            {
                try
                {
                    PlayerPrefs.SetString(AccountPref, pendingAccount);
                }
                catch (Exception)
                {
                }
                pendingAccount = null;
            }
            if (creatorOpen || login.Busy)
                return;
            // the quick way in: the character played last, with no list (a new account goes straight to creating its first one)
            if (login.Characters.Length > 0 && login.Info.autoEnter && !autoTried)
            {
                autoTried = true;
                login.RequestEnter(login.Characters[0].id);
            }
            else if (login.Characters.Length == 0 && !offeredCreator)
            {
                offeredCreator = true;
                OpenCreator();
            }
        }

        // ================================================================== the character creation screen
        private void OpenCreator()
        {
            if (CharacterCatalog.Instance == null)
            {
                localNote = "This build has no Character Catalog: characters cannot be made here.";
                return;
            }
            InventoryEventSystems.EnsureSingle();
            if (canvas == null)
                canvas = UITheme.Canvas("Login Screens", 310);
            if (stage == null)
                stage = CharacterPreviewStage.Create(CharacterPreviewStage.DefaultSource());
            if (creator == null)
            {
                creator = new CharacterCreatorPanel(canvas.transform, CharacterCatalog.Instance, stage);
                creator.Created += OnCreated;
                creator.Cancelled += OnCancelled;
            }
            creatorOpen = true;
            localNote = "";
            creator.Open();
        }

        private void OnCreated(CharacterSave save)
        {
            // The creation screen keeps a copy on this machine; the server's database is the truth, so the copy goes.
            CharacterSaveStore.Delete(save);
            creatorOpen = false;
            if (creator != null)
                creator.Close();
            if (login != null)
                login.RequestCreate(save);
        }

        private void OnCancelled()
        {
            creatorOpen = false;
            if (creator != null)
                creator.Close();
        }

        // ================================================================== the screens
        private void OnGUI()
        {
            if (login == null || creatorOpen || NetPlayer.Local != null)
                return;
            float scale = Mathf.Max(1f, Screen.height / 900f);
            Matrix4x4 saved = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float sw = Screen.width / scale, sh = Screen.height / scale;
            const float w = 460f;
            float h = login.Phase == NetLogin.ClientPhase.LoggedIn ? (changingPassword ? 640f : 560f) : 380f;
            if (login.Phase == NetLogin.ClientPhase.LoggedIn && login.CanRemember)
                h += loggingOutEverywhere ? 110f : 44f;
            if (login.Phase == NetLogin.ClientPhase.NeedLogin && login.CanRemember)
                h += 44f;
            h = Mathf.Min(h, sh - 20f);
            var rect = new Rect((sw - w) * 0.5f, (sh - h) * 0.5f, w, h);
            GUILayout.BeginArea(rect, GUI.skin.box);
            GUILayout.Space(8f);
            GUILayout.Label("<b>" + (string.IsNullOrEmpty(login.Info.serverName) ? "Server" : login.Info.serverName) + "</b>",
                new GUIStyle(GUI.skin.label) { richText = true, fontSize = 20, alignment = TextAnchor.MiddleCenter });
            GUILayout.Space(8f);
            switch (login.Phase)
            {
                case NetLogin.ClientPhase.Connecting:
                    GUILayout.Label("Connecting...");
                    break;
                case NetLogin.ClientPhase.Unavailable:
                    DrawUnavailable();
                    break;
                case NetLogin.ClientPhase.NeedLogin:
                    DrawLogin();
                    break;
                case NetLogin.ClientPhase.LoggedIn:
                    DrawCharacters();
                    break;
                case NetLogin.ClientPhase.Entering:
                    GUILayout.Label("Entering the world...");
                    break;
            }
            string note = !string.IsNullOrEmpty(localNote) ? localNote : login.Message;
            if (string.IsNullOrEmpty(note) && login.Phase == NetLogin.ClientPhase.NeedLogin && login.NeedsPassword)
                note = "Please sign in again."; // a refused remembered login: neutral, never says why
            if (!string.IsNullOrEmpty(note))
            {
                GUILayout.Space(6f);
                GUILayout.Label(note, new GUIStyle(GUI.skin.label) { wordWrap = true });
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Disconnect") && NetBootstrap.Instance != null)
                NetBootstrap.Instance.Disconnect();
            GUILayout.EndArea();
            GUI.matrix = saved;
        }

        private void DrawUnavailable()
        {
            // What the player is told: the reason the game itself gives (a changed server key, a tampered connection, a database that is down). Nothing is sent to this server.
            string reason = !string.IsNullOrEmpty(login.FailureReason) ? login.FailureReason : login.Message;
            GUILayout.Label(string.IsNullOrEmpty(reason) ? "This server's character database is not available, so nobody can log in right now." : reason,
                new GUIStyle(GUI.skin.label) { wordWrap = true });
        }

        private void DrawServerIdentity()
        {
            string fp = login.ServerFingerprint;
            if (string.IsNullOrEmpty(fp))
                return;
            GUILayout.Label("Secure connection · server identity " + fp, new GUIStyle(GUI.skin.label) { fontSize = 10, wordWrap = true });
        }

        private void DrawLogin()
        {
            if (login.Info.devLogin)
            {
                GUILayout.Label("Logging in on this machine...");
                return;
            }
            DrawServerIdentity();
            if (login.Resuming)
            {
                GUILayout.Label("Signing you in...");
                return;
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Account", GUILayout.Width(90f));
            GUI.SetNextControlName("account");
            account = GUILayout.TextField(account ?? "", 32);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Password", GUILayout.Width(90f));
            GUI.SetNextControlName("password");
            password = GUILayout.PasswordField(password ?? "", '*', 128);
            GUILayout.EndHorizontal();
            if (registering)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Repeat", GUILayout.Width(90f));
                confirm = GUILayout.PasswordField(confirm ?? "", '*', 128);
                GUILayout.EndHorizontal();
                if (login.Info.inviteRequired)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label("Invite code", GUILayout.Width(90f));
                    inviteCode = GUILayout.TextField(inviteCode ?? "", GameNet.Accounts.AccountLimits.InviteCodeText);
                    GUILayout.EndHorizontal();
                }
            }
            if (login.CanRemember)
            {
                stayLoggedIn = GUILayout.Toggle(stayLoggedIn, "Stay logged in on this device");
                GUILayout.Label("Only on a device that is yours.", new GUIStyle(GUI.skin.label) { fontSize = 10 });
            }
            GUILayout.Space(8f);
            bool enter = Event.current != null && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return;
            GUI.enabled = !login.Busy;
            if (!registering)
            {
                if (GUILayout.Button("Log in") || (enter && GUI.GetNameOfFocusedControl() == "password"))
                    Submit(false);
                if (login.Info.allowRegistration && GUILayout.Button("Make a new account"))
                {
                    registering = true;
                    localNote = "";
                }
            }
            else
            {
                if (GUILayout.Button("Create the account and log in") || (enter && GUI.GetNameOfFocusedControl() == "password"))
                {
                    if (password != confirm)
                        localNote = "The two passwords are not the same.";
                    else
                        Submit(true);
                }
                if (GUILayout.Button("Back"))
                {
                    registering = false;
                    localNote = "";
                }
            }
            GUI.enabled = true;
            if (login.Busy)
                GUILayout.Label("One moment...");
        }

        private void Submit(bool register)
        {
            localNote = "";
            // The account name is remembered only AFTER the login worked (and only if it looks like an account name and is not the password just typed): people type the password into the name field, and what is stored
            // here sits in plain text (the registry, a plist) and is shown unmasked at every start.
            string typed = (account ?? "").Trim();
            pendingAccount = NameRules.IsValidAccountName(typed, out string notAName) && !string.Equals(typed, password, StringComparison.Ordinal) ? typed : null;
            bool remember = stayLoggedIn && login.CanRemember;
            if (register)
                login.RequestRegister(account, password, inviteCode, remember);
            else
                login.RequestLogin(account, password, remember);
            password = "";
            confirm = "";
        }

        private void DrawCharacters()
        {
            GUILayout.Label($"Logged in as <b>{login.AccountName}</b>", new GUIStyle(GUI.skin.label) { richText = true });
            GUILayout.Space(4f);
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(300f));
            if (login.Characters.Length == 0)
                GUILayout.Label("No characters yet.");
            foreach (CharacterEntry c in login.Characters)
            {
                GUILayout.BeginHorizontal(GUI.skin.box);
                GUILayout.BeginVertical();
                GUILayout.Label("<b>" + c.name + "</b>", new GUIStyle(GUI.skin.label) { richText = true });
                GUILayout.Label(c.card + (c.online ? "   (online)" : "") + "   " + When(c.lastPlayedMs));
                GUILayout.EndVertical();
                GUI.enabled = !login.Busy && !c.online;
                if (GUILayout.Button("Play", GUILayout.Width(70f), GUILayout.Height(40f)))
                    login.RequestEnter(c.id);
                GUI.enabled = !login.Busy;
                if (GUILayout.Button(armedDelete == c.id ? "Sure?" : "Delete", GUILayout.Width(70f), GUILayout.Height(40f)))
                {
                    if (armedDelete == c.id)
                    {
                        login.RequestDelete(c.id);
                        armedDelete = "";
                    }
                    else
                        armedDelete = c.id;
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.Space(6f);
            GUI.enabled = !login.Busy;
            if (GUILayout.Button("+  New character", GUILayout.Height(34f)))
                OpenCreator();
            if (!changingPassword)
            {
                if (GUILayout.Button("Change password"))
                {
                    changingPassword = true;
                    localNote = "";
                }
            }
            else
                DrawChangePassword();
            if (login.CanRemember)
                DrawDeviceControls();
            GUI.enabled = true;
            DrawServerIdentity();
        }

        /// <summary>"Forget this device" (ends this session and revokes this device's stored login) and "Log out everywhere" (needs the password: it ends every session and remembered device of the account).</summary>
        private void DrawDeviceControls()
        {
            if (!loggingOutEverywhere)
            {
                GUILayout.BeginHorizontal();
                if (login.DeviceRemembered && GUILayout.Button("Forget this device"))
                {
                    if (login.RequestSignOut(true))
                        leaveAtTime = Time.realtimeSinceStartup + 1f;
                }
                if (GUILayout.Button("Log out everywhere"))
                {
                    loggingOutEverywhere = true;
                    everywherePassword = "";
                    localNote = "";
                }
                GUILayout.EndHorizontal();
                return;
            }
            GUILayout.BeginHorizontal();
            GUILayout.Label("Password", GUILayout.Width(90f));
            everywherePassword = GUILayout.PasswordField(everywherePassword ?? "", '*', 128);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Log out everywhere"))
            {
                if (string.IsNullOrEmpty(everywherePassword))
                    localNote = "Type your password to log out everywhere.";
                else if (login.RequestLogOutEverywhere(everywherePassword))
                    localNote = "";
                else
                    localNote = "That cannot be done right now.";
                everywherePassword = "";
            }
            if (GUILayout.Button("Cancel"))
            {
                loggingOutEverywhere = false;
                everywherePassword = "";
                localNote = "";
            }
            GUILayout.EndHorizontal();
        }

        private void DrawChangePassword()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Current", GUILayout.Width(90f));
            oldPassword = GUILayout.PasswordField(oldPassword ?? "", '*', 128);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("New", GUILayout.Width(90f));
            newPassword = GUILayout.PasswordField(newPassword ?? "", '*', 128);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Repeat", GUILayout.Width(90f));
            newPassword2 = GUILayout.PasswordField(newPassword2 ?? "", '*', 128);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Change it"))
            {
                if (newPassword != newPassword2)
                    localNote = "The two new passwords are not the same.";
                else if (login.RequestChangePassword(oldPassword, newPassword))
                    localNote = "";
                else
                    localNote = "That cannot be done right now.";
                oldPassword = newPassword = newPassword2 = "";
            }
            if (GUILayout.Button("Cancel"))
            {
                changingPassword = false;
                oldPassword = newPassword = newPassword2 = "";
                localNote = "";
            }
            GUILayout.EndHorizontal();
        }

        private static string When(long unixMs)
        {
            if (unixMs <= 0)
                return "";
            TimeSpan ago = DateTime.UtcNow - UnixTime.ToDateTime(unixMs);
            if (ago.TotalMinutes < 2) return "played just now";
            if (ago.TotalHours < 1) return $"played {(int)ago.TotalMinutes} minutes ago";
            if (ago.TotalDays < 1) return $"played {(int)ago.TotalHours} hours ago";
            return "played " + UnixTime.ToDateTime(unixMs).ToLocalTime().ToString("d MMM yyyy");
        }
    }
}
#endif
