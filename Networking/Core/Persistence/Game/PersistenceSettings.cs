using GameNet.Persistence;
using UnityEngine;

namespace GameNet
{
    public enum PersistenceBackend
    {
        /// <summary>Nothing to install: a log-structured file database in the game's data folder. For the quick local run in the editor, a LAN host, and small servers.</summary>
        LocalFile = 0,
        /// <summary>PostgreSQL through the Npgsql driver (put Npgsql in Assets/Plugins). For a real server, and for separate city / dungeon processes.</summary>
        PostgreSql = 1,
        /// <summary>SQLite through Microsoft.Data.Sqlite or Mono.Data.Sqlite (needs its DLL and native library in Assets/Plugins).</summary>
        Sqlite = 2,
    }

    /// <summary>
    /// Accounts, login and the lasting characters of a network session: which database, how players log in, how often characters are
    /// saved. Put the asset at <c>Resources/SimpleMovements/Settings/PersistenceSettings</c> (Tools ▸ SimpleMovements ▸ Network ▸ Persistence
    /// creates it). <b>Without the asset nothing changes</b>: the network game works exactly as before, with no accounts. With it, a
    /// host or a dedicated server opens the database, players log in and pick a character the server holds, and everything they
    /// own is saved by the server (inventory, progression, money, vitals, where they are) and handed over safely between the city, the
    /// world and the dungeons.
    /// <para>The defaults are made for running everything on ONE machine from the editor: the file database needs no setup, the host's own
    /// player logs in without a password, and its last character is entered at once. Switch to PostgreSQL and turn the dev login off
    /// for a real server.</para>
    /// </summary>
    [CreateAssetMenu(fileName = AssetName, menuName = "SimpleMovements/Networking/Persistence Settings", order = 11)]
    public class PersistenceSettings : ScriptableObject
    {
        public const string AssetName = "PersistenceSettings";

        [Header("Turn it on")]
        [Tooltip("Off = the network game as it was before accounts (no login, characters are the ones each machine picks). The command line option -nodb does the same for one run.")]
        public bool useDatabase = true;

        [Header("Database")]
        public PersistenceBackend backend = PersistenceBackend.LocalFile;

        [Tooltip("Local File / SQLite: the folder of the database. Empty = a 'Database' folder in the game's persistent data path (the same for the editor and builds on this machine, so a host in the editor and a dedicated server share it only if they run one at a time).")]
        public string folder = "";

        [Tooltip("PostgreSQL / SQLite connection string. Do NOT keep a password here (it ends up in builds): use the environment variable SM_DB_CONNECTION or the command line option -dbconn. Example: Host=127.0.0.1;Port=5432;Database=simplemovements;Username=sm;Password=...")]
        public string connectionString = "";

        [Tooltip("Create the tables when they are missing (safe to leave on: they are only made once). Off: run the schema script yourself (Tools > SimpleMovements > Network > Persistence > Copy Schema Script).")]
        public bool createSchema = true;

        [Tooltip("This server's name in the database. Leases are held under it, and a restart of the same name voids its earlier leases at once, so a crashed server's players can log in again immediately. Give every server process of one game its own (city-1, dungeons-1...). Empty = 'main'. Command line: -serverid.")]
        public string serverId = "";

        [Tooltip("Local File only: flush every commit to the disk itself before it is acknowledged. Off is faster; a power cut (not a crash of the game) may lose the last second of play.")]
        public bool flushToDisk = true;

        [Header("Accounts and login")]
        [Tooltip("Anyone may make an account on the login screen. Off: the login screen has no account creation and you make the accounts yourself (Tools > SimpleMovements > Network > Persistence > Create Account).")]
        public bool allowRegistration = true;

        [Tooltip("Making an account needs an invitation code (for a launch, a closed beta, or while a flood of strangers is making accounts). The codes are NOT stored here: set the environment variable SM_INVITE_CODES on the server to a comma-separated list (or make codes with InviteCodeBook.NewCode). With this on and no code set, nobody can register; people who already have an account log in as usual.")]
        public bool inviteCodeRequired;

        [Tooltip("Characters one account may have.")]
        [Range(1, 20)] public int maxCharactersPerAccount = 5;

        [Tooltip("PBKDF2 iterations for new password hashes (a hash made with fewer is upgraded the next time its owner logs in). Hashing runs off the main thread.")]
        [Min(1000)] public int passwordIterations = PasswordHasher.DefaultIterations;

        [Header("Game version check")]
        [Tooltip("Only a game of the SAME build as this server may log in (the build is Project Settings > Player > Version, Application.version). A player with an older game is told to update instead of playing with missing items and refused actions. Off by default, so a project runs with no setup. The dev login (the host's own client) is never checked.")]
        public bool onlySameBuild;

        [Tooltip("Other builds that may log in as well, separated by commas (\"1.4.0, 1.4.1\"): a release and its hotfixes during a rollout. Any build listed here turns the check on, even with the option above off. The environment variable SM_ACCEPTED_BUILDS adds builds the same way without rebuilding the server.")]
        public string acceptedBuilds = "";

        [Header("Staff and the server console")]
        [Tooltip("Accounts that may use the MODERATOR commands in the game, separated by commas: who is online, kick, a message to everyone, and bans of at most 7 days. Press F8 in the game to open the staff console. The environment variable SM_STAFF_ACCOUNTS adds accounts without rebuilding. Over the network, staff commands are taken only when the transport is declared encrypted (Security Settings) or the server was started with -allowstaffcommandsunencrypted.")]
        public string moderatorAccounts = "";

        [Tooltip("Accounts that may use EVERY command in the game, separated by commas: also permanent bans, lifting bans, ending all sessions of an account, saving everyone and restarting the server. The environment variable SM_ADMIN_ACCOUNTS adds accounts. Keep this list short.")]
        public string adminAccounts = "";

        [Tooltip("A dedicated server reads commands typed in its terminal (help, players, kick, say, ban, unban, save, stop, cancel). The replies go to the server's log. The command-line option -noconsole turns it off.")]
        public bool serverConsole = true;

        [Header("Quick local run")]
        [Tooltip("The player of a HOST (server and player in one window) logs in with no password, as the account below, so pressing Play is enough. Turn off for anything other people can join.")]
        public bool devLoginForHost = true;

        [Tooltip("The account the dev login uses (made on first use).")]
        public string devAccountName = "dev";

        [Tooltip("Also let clients that are NOT the host use the dev login. Only for testing with several windows on one machine (Run > Server And Two Clients). NEVER on a server other people can reach: it lets anyone in as the dev account.")]
        public bool devLoginForAllConnections;

        [Tooltip("After logging in, enter the character played last at once (no character list; an account with no character goes straight to making one). Turn it off to see the list at every login, to choose or make another character. A menu of your own can go back to the list with NetLogin.Instance.RequestLeave().")]
        public bool autoEnterLastCharacter = true;

        [Header("Saving")]
        [Tooltip("Seconds between full saves of every player (only what changed is written).")]
        [Min(5f)] public float autosaveSeconds = 30f;

        [Tooltip("A change of the inventory, the money or the level is saved after this many seconds (changes in between go together).")]
        [Min(0.25f)] public float changeSaveDelaySeconds = 2f;

        [Tooltip("Seconds a character's lease lives without a save or a heartbeat. Every save renews it. A server that cannot reach the database for most of this time freezes its players until it can again.")]
        [Min(10f)] public float leaseSeconds = 45f;

        [Tooltip("Seconds a hand-off between realms (city, world, dungeon) may stay unfinished before the character can be taken again.")]
        [Min(10f)] public float transferSeconds = 60f;

        [Tooltip("Seconds a character may take to load into the world before it is given up (the player is sent back to the login screen and nothing is saved over the stored character).")]
        [Min(5f)] public float restoreTimeoutSeconds = 30f;

        [Header("Leaving during a fight")]
        [Tooltip("A character whose player leaves the world, or whose connection drops, during a fight stays in the world until it has not fought for Fight Calm Seconds (Fight Max Stay Seconds at most), then it is saved and removed as usual: quitting does not end a fight that is being lost. A player who asked to leave and then lands a hit stays (the leave is called off). Off: characters leave at once.")]
        public bool stayDuringFights = true;

        [Tooltip("Seconds without hitting or being hit after which a character is out of the fight. A tuning value, not a measured one: choose what suits your game's fights.")]
        [Range(1f, 600f)] public float fightCalmSeconds = (float)CombatLogRule.DefaultCalmSeconds;

        [Tooltip("The longest a character stays in the world after its player asked to leave or its connection dropped, however long the fight goes on (somebody who keeps hitting a body cannot keep it in the world for ever). A tuning value, not a measured one.")]
        [Range(1f, 600f)] public float fightMaxStaySeconds = (float)CombatLogRule.DefaultMaxSeconds;

        /// <summary>The rule for leaving during a fight, from these settings.</summary>
        public CombatLogRule FightRule => new CombatLogRule(stayDuringFights, fightCalmSeconds, fightMaxStaySeconds);

        [Header("What is saved")]
        [Tooltip("Money lives in the character record (saved together with the inventory: a trade moves items and money in ONE transaction). Off: money stays in the world file as before (the Wallet Saves), which cannot be shared between server processes.")]
        public bool keepWalletInDatabase = true;

        [Tooltip("Crafting, alchemy, harvesting and agriculture knowledge and skills are saved with the character.")]
        public bool saveKnowledge = true;

        [Header("Safety")]
        [Tooltip("Workshops (crafting, alchemy) and farms keep their own files, and what moves between them and a character cannot yet be put in order with the character's record: a crash between the two writes could duplicate or lose an item. While this is OFF (the default) those flows are refused for characters kept in the database. Turn it on only if you accept that risk.")]
        public bool allowUnorderedFlows;

        [Header("Diagnostics")]
        [Tooltip("Write a line to the log for every save.")]
        public bool logSaves;

        private static PersistenceSettings instance;
        private static bool searched;

        /// <summary>The asset in Resources, or null (then there is no persistence).</summary>
        public static PersistenceSettings Instance
        {
            get
            {
                if (instance == null && !searched)
                {
                    searched = true;
                    instance = SMAssets.Load<PersistenceSettings>(SMAssets.Settings, AssetName);
                }
                return instance;
            }
        }

        /// <summary>Uses <paramref name="settings"/> instead of the asset (tests, tools).</summary>
        public static void Override(PersistenceSettings settings)
        {
            instance = settings;
            searched = true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            searched = false;
        }

        /// <summary>Is persistence configured in this project (an asset that is turned on)?</summary>
        public static bool IsConfigured => Instance != null && Instance.useDatabase;

        /// <summary>The folder of the local database.</summary>
        public string ResolveFolder() => !string.IsNullOrWhiteSpace(folder) ? folder.Trim() : System.IO.Path.Combine(Application.persistentDataPath, "Database");

        public PersistenceOptions ToOptions() => new PersistenceOptions
        {
            LeaseTtlMs = (long)(Mathf.Max(10f, leaseSeconds) * 1000f),
            TransferTtlMs = (long)(Mathf.Max(10f, transferSeconds) * 1000f),
            RenewIntervalMs = (long)(Mathf.Max(10f, leaseSeconds) * 1000f / 3f),
            RetryIntervalMs = 2000,
        };
    }
}
