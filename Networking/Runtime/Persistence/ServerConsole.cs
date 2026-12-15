#if FISHNET
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using GameNet.Persistence;
using HubWorld;
using UnityEngine;

namespace GameNet
{
    /// <summary>
    /// The operator's commands on a running server: the Unity side of <see cref="ServerCommandRunner"/>, which decides everything (parsing, who may do what, the text that is sent, the restart
    /// countdown) and is tested in a container. Lines come from:
    /// <list type="bullet">
    /// <item>the terminal of a dedicated server: its standard input, read on a background thread and run on the main thread (<see cref="PersistenceSettings.serverConsole"/>, <c>-noconsole</c>);</item>
    /// <item>the editor's Server Console window (Tools > SimpleMovements > Network > Persistence > Server Console);</item>
    /// <item>the host's own player, which counts as the console (that person runs the server process);</item>
    /// <item>players whose account is on a staff list (<see cref="PersistenceSettings.moderatorAccounts"/>, <see cref="PersistenceSettings.adminAccounts"/>, <c>SM_STAFF_ACCOUNTS</c>,
    /// <c>SM_ADMIN_ACCOUNTS</c>), through <see cref="NetLogin"/>; over the network only as <see cref="StaffCommandPolicy"/> allows.</item>
    /// </list>
    /// Made by <see cref="NetLogin"/> when the server starts, dropped when it stops. Staff lists are read once, at the start.
    /// </summary>
    public sealed class ServerConsole : IServerCommandHost
    {
        /// <summary>The console of the server that runs in this process, or null.</summary>
        public static ServerConsole Active { get; private set; }

        /// <summary>A reply line of a console command (the editor window shows them; they are in the server's log too).</summary>
        public static event Action<string> Output;

        /// <summary>Typed lines that wait for the main thread; more are dropped (a whole file pasted into the terminal must not stall the server).</summary>
        public const int MaxQueuedLines = 32;
        private const int LinesPerFrame = 4;

        private readonly NetLogin login;
        private readonly ServerCommandRunner runner;
        private readonly StaffList staff;
        private readonly bool transportEncrypted;
        private readonly bool insecureDev;
        private readonly bool plainTransportAccepted;
        private readonly List<OnlinePlayer> online = new List<OnlinePlayer>();

        // ONE terminal reader per process, whichever console is active (a server that is stopped and started again in the same process must not get a second reader taking turns with the first)
        private static readonly ConcurrentQueue<string> typed = new ConcurrentQueue<string>();
        private static int queued;
        private static Thread reader;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Active = null;
            Output = null;
        }

        private ServerConsole(NetLogin login)
        {
            this.login = login;
            runner = new ServerCommandRunner(this);
            PersistenceSettings settings = PersistenceSettings.Instance;
            var ignored = new List<string>();
            staff = StaffList.FromText(settings != null ? settings.moderatorAccounts : "", settings != null ? settings.adminAccounts : "",
                Environment.GetEnvironmentVariable("SM_STAFF_ACCOUNTS"), Environment.GetEnvironmentVariable("SM_ADMIN_ACCOUNTS"), ignored);
            foreach (string name in ignored)
                Debug.LogWarning($"[Operator] '{ServerCommandRunner.CleanText(name, 40)}' on a staff list is not a valid account name (or the list is full): ignored.");
            SecuritySettings security = SecuritySettings.Active;
            transportEncrypted = security != null && security.transportIsEncrypted;
            insecureDev = SecurityProfile.InsecureDevActive;
            plainTransportAccepted = SecurityProfile.HasFlag(StaffCommandPolicy.PlainTransportFlag);
            if (staff.Count > 0)
            {
                bool taken = StaffCommandPolicy.Refusal(false, transportEncrypted, insecureDev, plainTransportAccepted) == null;
                Debug.Log($"[Operator] {staff.Count} staff account(s). Staff commands over the network are " + (taken ? "taken." : "REFUSED: the transport is not declared encrypted (Security Settings) and the server was not started with " + StaffCommandPolicy.PlainTransportFlag + "."));
                if (taken && plainTransportAccepted && !transportEncrypted && !insecureDev)
                    Debug.LogWarning("[Security] RELAXED: staff commands are taken over a transport that is not encrypted (" + StaffCommandPolicy.PlainTransportFlag + "): a person on the network path of a staff member could inject a ban or a restart AS that staff member.");
            }
        }

        /// <summary>Starts the console of a server that just started (and the terminal reader on a dedicated server).</summary>
        internal static ServerConsole Start(NetLogin login)
        {
            if (Active != null)
                Active.Close();
            var console = new ServerConsole(login);
            Active = console;
            PersistenceSettings settings = PersistenceSettings.Instance;
            bool wanted = settings == null || settings.serverConsole;
            if (wanted && Application.isBatchMode && !Application.isEditor && !SecurityProfile.HasFlag("-noconsole"))
                console.StartReader();
            return console;
        }

        /// <summary>The server stopped: this console takes no more lines. (The terminal reader stays for the process, a background thread that never holds it: lines typed while no server runs wait, at most <see cref="MaxQueuedLines"/>.)</summary>
        internal void Close()
        {
            if (Active == this)
                Active = null;
        }

        private void StartReader()
        {
            if (reader == null)
            {
                reader = new Thread(ReadLines) { IsBackground = true, Name = "Server console" };
                reader.Start();
            }
            Debug.Log("[Operator] The server console is on: type 'help' in this terminal.");
        }

        // The background thread: reads the terminal and queues the lines. Nothing else here touches the game.
        private static void ReadLines()
        {
            try
            {
                while (true)
                {
                    string line = Console.In.ReadLine();
                    if (line == null)
                        return; // no terminal (a service manager gives /dev/null) or it was closed
                    if (Interlocked.Increment(ref queued) > MaxQueuedLines)
                    {
                        Interlocked.Decrement(ref queued);
                        continue;
                    }
                    typed.Enqueue(line);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Operator] The server console stopped reading the terminal: " + e.Message);
            }
        }

        /// <summary>Every frame on the server: runs lines typed in the terminal and advances a restart countdown.</summary>
        internal void Tick()
        {
            for (int i = 0; i < LinesPerFrame && typed.TryDequeue(out string line); i++)
            {
                Interlocked.Decrement(ref queued);
                RunConsole(line);
            }
            runner.Tick();
        }

        /// <summary>A restart is counting down (seconds left), for a status display.</summary>
        public double RestartSecondsLeft => runner.StopSecondsLeft;

        /// <summary>Runs a line as the server's console (the terminal, the editor window). The reply goes to the server's log and to <see cref="Output"/>.</summary>
        public List<string> RunConsole(string line)
        {
            List<string> reply = runner.Run(line, CommandSource.Console, StaffRole.None, "");
            foreach (string r in reply)
                Say(r);
            return reply;
        }

        /// <summary>The role <paramref name="account"/> has in the game. The host's own player counts as the console, so it is shown the admin's console.</summary>
        public StaffRole RoleFor(string account, bool hostsOwnClient) => hostsOwnClient ? StaffRole.Admin : staff.RoleOf(account);

        /// <summary>A command typed in the game by a connection that logged in as <paramref name="account"/>. The role comes from the server's own staff lists, never from the client.</summary>
        internal List<string> RunStaff(string account, bool hostsOwnClient, string line)
        {
            if (hostsOwnClient)
                return runner.Run(line, CommandSource.Console, StaffRole.None, "");
            StaffRole role = staff.RoleOf(account);
            if (role != StaffRole.None)
            {
                string refusal = StaffCommandPolicy.Refusal(false, transportEncrypted, insecureDev, plainTransportAccepted);
                if (refusal != null)
                {
                    Debug.LogWarning($"[Operator] A staff command of '{ServerCommandRunner.CleanText(account, NameRules.MaxAccountChars)}' was refused: the transport is not declared encrypted.");
                    return new List<string> { refusal };
                }
            }
            return runner.Run(line, CommandSource.Staff, role, account); // a player with no role is told "Unknown command." and nothing is logged
        }

        private static void Say(string line)
        {
            Debug.Log("[Console] " + line);
            try
            {
                Output?.Invoke(line);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        // ================================================================== IServerCommandHost
        public long NowMs => UnixTime.NowMs();

        public bool HasAccounts => PersistenceService.Accounts != null;

        public IReadOnlyList<OnlinePlayer> Online()
        {
            online.Clear();
            if (login != null)
                login.CollectOnline(online);
            return online;
        }

        public StaffRole RoleOf(string account) => staff.RoleOf(account);

        public bool Kick(OnlinePlayer target, string reason) => login != null && target != null && login.KickClient(target.ClientId, reason);

        public AccountResult Ban(string account, long untilMs, string reason, string operatorName)
        {
            AccountService accounts = PersistenceService.Accounts;
            return accounts == null ? AccountResult.Fail("This server keeps no accounts.") : Plain(accounts.BanByOperator(account, untilMs, reason, operatorName));
        }

        public AccountResult Unban(string account, string operatorName)
        {
            AccountService accounts = PersistenceService.Accounts;
            return accounts == null ? AccountResult.Fail("This server keeps no accounts.") : Plain(accounts.UnbanByOperator(account, operatorName));
        }

        public AccountResult EndSessions(string account, string reason)
        {
            AccountService accounts = PersistenceService.Accounts;
            return accounts == null ? AccountResult.Fail("This server keeps no accounts.") : Plain(accounts.EndSessionsByOperator(account, reason));
        }

        public void Broadcast(string text)
        {
            Debug.Log("[Operator] To everyone: " + text);
            HubWorldMessages.Broadcast(text, HubMessageKind.Banner); // the network relay of the hub world messages (NetHubWorld) sends it to every client
        }

        public int SaveAll()
        {
            int started = 0;
            foreach (PlayerPersistence p in new List<PlayerPersistence>(PlayerPersistence.All))
                if (p != null && p.SaveNow("operator") != null)
                    started++;
            return started;
        }

        public void Shutdown(string reason)
        {
            Debug.LogWarning("[Operator] Stopping the server: " + reason);
#if UNITY_EDITOR
            if (Application.isEditor)
            {
                UnityEditor.EditorApplication.isPlaying = false; // leaving Play Mode stores every player like quitting does
                return;
            }
#endif
            Application.Quit(0); // the persistence service stores every player and releases them before the process ends (PersistenceService.BeforeStop)
        }

        public void Log(string line) => Debug.Log(line);

        // A database error can name hosts and users: a staff member is told it is unavailable, the detail stays in the server's log.
        private static AccountResult Plain(AccountResult r)
        {
            if (r != null && !r.Ok && r.Message != null && r.Message.StartsWith("The account database is not available", StringComparison.Ordinal))
            {
                Debug.LogWarning("[Operator] " + r.Message);
                return AccountResult.Fail("The account database is not available right now.");
            }
            return r;
        }
    }
}
#endif
