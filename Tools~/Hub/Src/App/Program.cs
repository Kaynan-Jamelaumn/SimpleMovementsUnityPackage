using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using GameNet.Accounts;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;
using GameNet.Security;
using GameNet.Telemetry;

namespace GameNet.Hub.App
{
    /// <summary>
    /// <c>sm-hub</c>: the console program around <see cref="HubCore"/>. What it does today: reads a configuration, loads the secret files (the identity key, the cluster secret and the password PEPPER), parses the node allow-list, opens the database,
    /// checks the clock against the database's last-seen mark, checks that the pepper is the one the database was set up with, listens for node links, runs the ACCOUNT FRONT (the players' secure channel ends here: registration, login, the character list
    /// and the enter, relayed blind through the nodes) and prints a status line. What it does NOT do yet (see page 17 of the documentation): the redirect and takeover coordinator and the run orchestrator are not built, so those seams of the core
    /// are its refusing defaults (a redirect is refused; a character held by another node is not taken over: the player is told to try again).
    /// <para>Exit codes: 0 fine, 1 bad command line, 2 configuration or secret files, 6 database, 7 clock, 70 an unexpected error (no detail is printed: it could carry a secret).</para>
    /// </summary>
    internal static class Program
    {
        internal const int ExitOk = 0;
        internal const int ExitUsage = 1;
        internal const int ExitConfiguration = ClusterExitCodes.Configuration;
        internal const int ExitDatabase = 6;
        internal const int ExitClock = 7;
        internal const int ExitUnexpected = 70;
        internal const string Version = "0.1-stage2-preview";

        private const string Usage =
            "sm-hub " + Version + "\n" +
            "usage:\n" +
            "  sm-hub version\n" +
            "  sm-hub new-identity --out FILE                     make the hub's identity key (a private key; the file is owner-only) and print the public key to pin in the nodes\n" +
            "  sm-hub new-cluster-secret --out FILE [--kid k1]    make the cluster secret file the hub derives every node's secret from (owner-only)\n" +
            "  sm-hub new-pepper --out FILE                       make the password pepper file (owner-only): every password hash is made with it, so a lost pepper means nobody can log in: back it up apart from the database\n" +
            "  sm-hub mint-node --config FILE --node-id ID --role city|dungeon --serial N --out FILE\n" +
            "                                                     make the credentials file of one node (it holds the node's secret: owner-only)\n" +
            "  sm-hub post-restore --config FILE --confirm yes [--operator NAME]\n" +
            "                                                     after a database was restored from a backup: give it a new instance id, delete every resume token and log every account out (a restore brings back\n" +
            "                                                     every token, password and ban that was revoked after the backup). Stop every hub and node first; re-apply the resets and bans made after the backup before players are let in\n" +
            "  sm-hub check --config FILE                         read everything the hub needs and say what is wrong (opens the database, does not listen)\n" +
            "  sm-hub run --config FILE [--status-port N]         start the hub (Ctrl+C or SIGTERM stops it); --status-port serves /metrics, /healthz, /readyz, /status on 127.0.0.1\n";

        private static int Main(string[] args)
        {
            try
            {
                return Dispatch(args, Console.Out, Console.Error);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("sm-hub: an unexpected " + e.GetType().Name + " ended the program (nothing more is printed: it could hold a secret).");
                return ExitUnexpected;
            }
        }

        internal static int Dispatch(string[] args, TextWriter output, TextWriter error)
        {
            if (args == null || args.Length == 0)
            {
                error.Write(Usage);
                return ExitUsage;
            }
            string verb = args[0];
            if (!TryOptions(args, out Dictionary<string, string> options, out string optionProblem))
            {
                error.WriteLine("sm-hub: " + optionProblem);
                error.Write(Usage);
                return ExitUsage;
            }
            switch (verb)
            {
                case "version":
                    output.WriteLine("sm-hub " + Version + " (node link role table version " + LinkAcl.Version.ToString(CultureInfo.InvariantCulture) + ", channel " + SecureChannelProtocol.Name + ")");
                    return ExitOk;
                case "new-identity":
                    return NewIdentity(Need(options, "out", error), output, error);
                case "new-cluster-secret":
                    return NewClusterSecret(Need(options, "out", error), options.TryGetValue("kid", out string kid) ? kid : "k1", output, error);
                case "new-pepper":
                    return NewPepper(Need(options, "out", error), output, error);
                case "mint-node":
                    return MintNode(options, output, error);
                case "post-restore":
                    return PostRestore(options, output, error);
                case "check":
                    return Check(Need(options, "config", error), output, error);
                case "run":
                    return RunHub(options, output, error);
                default:
                    error.WriteLine("sm-hub: unknown command '" + Clip(verb, 24) + "'");
                    error.Write(Usage);
                    return ExitUsage;
            }
        }

        // ------------------------------------------------------------------ command line
        private static bool TryOptions(string[] args, out Dictionary<string, string> options, out string problem)
        {
            options = new Dictionary<string, string>(StringComparer.Ordinal);
            problem = "";
            for (int i = 1; i < args.Length; i++)
            {
                string a = args[i];
                if (!a.StartsWith("--", StringComparison.Ordinal) || a.Length < 3)
                {
                    problem = "unexpected argument '" + Clip(a, 24) + "'";
                    return false;
                }
                string name = a.Substring(2);
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    problem = "--" + name + " needs a value";
                    return false;
                }
                if (options.ContainsKey(name))
                {
                    problem = "--" + name + " was given twice";
                    return false;
                }
                options[name] = args[++i];
            }
            return true;
        }

        private static string Need(Dictionary<string, string> options, string name, TextWriter error)
        {
            if (options.TryGetValue(name, out string value) && value.Length > 0)
                return value;
            error.WriteLine("sm-hub: --" + name + " is required");
            return null;
        }

        private static string Clip(string s, int n) => s == null ? "" : (s.Length <= n ? s : s.Substring(0, n)).Replace('\n', ' ').Replace('\r', ' ');

        // ------------------------------------------------------------------ key and secret files
        private static int NewIdentity(string path, TextWriter output, TextWriter error)
        {
            if (path == null)
                return ExitUsage;
            if (File.Exists(path))
            {
                error.WriteLine("sm-hub: " + path + " already exists: it is never overwritten (an identity key that is replaced locks every node out).");
                return ExitConfiguration;
            }
            ServerIdentity identity = ServerIdentity.Generate();
            FilePermissions.WriteSecretFile(path, "# sm-hub identity (PRIVATE key). Keep this file secret and backed up; never commit it.\n" + identity.ToPrivateText());
            output.WriteLine("wrote " + path + " (owner-only). The public key to pin in every node is:");
            output.WriteLine(identity.PublicKeyText);
            return ExitOk;
        }

        private static int NewClusterSecret(string path, string kid, TextWriter output, TextWriter error)
        {
            if (path == null)
                return ExitUsage;
            if (!NodeIds.IsKid(kid))
            {
                error.WriteLine("sm-hub: the key id must be 1 to 16 letters, digits, '.', '_' or '-'");
                return ExitUsage;
            }
            if (File.Exists(path))
            {
                error.WriteLine("sm-hub: " + path + " already exists: it is never overwritten (a changed cluster secret invalidates every node's credentials; rotate by adding a line, see the configuration notes).");
                return ExitConfiguration;
            }
            byte[] secret = SystemRandom.Bytes(NodeAuth.SecretSize);
            try
            {
                FilePermissions.WriteSecretFile(path, "# sm-hub cluster secrets: the first line is the current one (kid, then 64 hex digits), the optional second line the previous one during a rotation.\n" + kid + " " + Hex.Encode(secret) + "\n");
            }
            finally
            {
                Array.Clear(secret, 0, secret.Length);
            }
            output.WriteLine("wrote " + path + " (owner-only). Back it up apart from the database.");
            return ExitOk;
        }

        private static int NewPepper(string path, TextWriter output, TextWriter error)
        {
            if (path == null)
                return ExitUsage;
            if (File.Exists(path))
            {
                error.WriteLine("sm-hub: " + path + " already exists: it is never overwritten (a different pepper would make every stored password unusable; a rotation ADDS a line: the new pepper first, the retired ones after it).");
                return ExitConfiguration;
            }
            byte[] pepper = SystemRandom.Bytes(32);
            try
            {
                string id = new StaticPepper(new[] { pepper }).CurrentId;
                FilePermissions.WriteSecretFile(path,
                    "# sm-hub password pepper: one base64 pepper per line, the current one first, the retired ones after it (a rotation adds a new first line and keeps the old ones).\n" +
                    "# LOSING THIS FILE MAKES EVERY PLAYER'S PASSWORD UNUSABLE. Back it up apart from the database (a copy kept next to the database protects nothing).\n" +
                    Convert.ToBase64String(pepper) + "\n");
                output.WriteLine("wrote " + path + " (owner-only), pepper id " + id + ". Back it up apart from the database: without it no player can log in.");
            }
            finally
            {
                Array.Clear(pepper, 0, pepper.Length);
            }
            return ExitOk;
        }

        private static int MintNode(Dictionary<string, string> options, TextWriter output, TextWriter error)
        {
            string config = Need(options, "config", error), id = Need(options, "node-id", error), roleText = Need(options, "role", error), serialText = Need(options, "serial", error), path = Need(options, "out", error);
            if (config == null || id == null || roleText == null || serialText == null || path == null)
                return ExitUsage;
            if (!NodeIds.IsNodeId(id) || !NodeRoles.TryParse(roleText, out NodeRole role) || role == NodeRole.None || !uint.TryParse(serialText, NumberStyles.None, CultureInfo.InvariantCulture, out uint serial))
            {
                error.WriteLine("sm-hub: the node id, role (city or dungeon) or serial is not valid");
                return ExitUsage;
            }
            if (File.Exists(path))
            {
                error.WriteLine("sm-hub: " + path + " already exists: it is never overwritten.");
                return ExitConfiguration;
            }
            HubConfigResult result = HubConfigLoader.LoadFile(config);
            if (!result.IsValid)
                return PrintProblems("configuration", result.Errors, error);
            if (!HubSecretsLoader.TryLoad(result.Config, out HubSecrets secrets, out string problem))
            {
                error.WriteLine("sm-hub: " + problem);
                return ExitConfiguration;
            }
            using (secrets)
            {
                byte[] nodeSecret = secrets.Cluster.DeriveNodeSecret(secrets.Cluster.CurrentKid, id, role, serial);
                try
                {
                    NodeCredentials credentials = NodeCredentials.Create(id, role, serial, secrets.Cluster.CurrentKid, nodeSecret);
                    FilePermissions.WriteSecretFile(path, "# credentials of node " + id + ": they hold the node's secret. Give this file to that node only.\n" + credentials.ToText() + "\n");
                    credentials.Dispose();
                }
                finally
                {
                    Array.Clear(nodeSecret, 0, nodeSecret.Length);
                }
            }
            output.WriteLine("wrote " + path + " (owner-only). The node must also be listed in the allow-list: node " + id + " role=" + NodeRoles.Name(role) + " serial=" + serial.ToString(CultureInfo.InvariantCulture) + " cidr=... advertise=host:port kid=" + "<the current kid>");
            return ExitOk;
        }

        // ------------------------------------------------------------------ check and run
        private sealed class Prepared : IDisposable
        {
            public HubConfig Config;
            public HubSecrets Secrets;
            public NodeAllowListHolder AllowList;
            public IHubDatabase Database;
            public ClockCheck Clock;

            public void Dispose()
            {
                (Database as IDisposable)?.Dispose();
                Secrets?.Dispose();
            }
        }

        private static int PrintProblems(string what, IReadOnlyList<string> problems, TextWriter error)
        {
            foreach (string p in problems)
                error.WriteLine("sm-hub: " + what + ": " + p);
            return ExitConfiguration;
        }

        private static int Prepare(string configPath, ILogSink sink, TextWriter output, TextWriter error, out Prepared prepared)
        {
            prepared = null;
            HubConfigResult result = HubConfigLoader.LoadFile(configPath);
            if (!result.IsValid)
                return PrintProblems("configuration", result.Errors, error);
            HubConfig config = result.Config;
            List<string> invalid = config.Validate();
            if (invalid.Count > 0)
                return PrintProblems("configuration", invalid, error);
            if (!HubSecretsLoader.TryLoad(config, out HubSecrets secrets, out string problem))
            {
                error.WriteLine("sm-hub: " + problem);
                return ExitConfiguration;
            }
            var p = new Prepared { Config = config, Secrets = secrets, AllowList = new NodeAllowListHolder() };
            try
            {
                if (!p.AllowList.TryLoadFile(config.AllowListPath, out IReadOnlyList<NodeAllowListError> listErrors))
                {
                    foreach (NodeAllowListError e in listErrors)
                        error.WriteLine("sm-hub: allow list line " + e.Line.ToString(CultureInfo.InvariantCulture) + ": " + e.Message);
                    p.Dispose();
                    return ExitConfiguration;
                }
                try
                {
                    p.Database = HubDatabases.Open(config, secrets, null, text => sink.Write(LogLevel.Info, "hub.db", text, new KeyValuePair<string, string>[0]));
                }
                catch (HubStartException e)
                {
                    error.WriteLine("sm-hub: " + e.Message);
                    p.Dispose();
                    return ExitDatabase;
                }
                catch (DbSchemaException e)
                {
                    error.WriteLine("sm-hub: the database is not ready: " + e.Message);
                    p.Dispose();
                    return ExitDatabase;
                }
                p.Clock = HubClock.CheckStart(p.Database, null, config.ClockToleranceMs);
                if (!p.Clock.Ok)
                {
                    error.WriteLine("sm-hub: " + p.Clock.Message);
                    p.Dispose();
                    return ExitClock;
                }
                string pepperProblem = PepperProblem(p);
                if (pepperProblem != null)
                {
                    error.WriteLine("sm-hub: " + pepperProblem);
                    p.Dispose();
                    return ExitConfiguration;
                }
            }
            catch
            {
                p.Dispose();
                throw;
            }
            prepared = p;
            return ExitOk;
        }

        /// <summary>
        /// READ ONLY: is the pepper this hub holds the one the database was set up with? The same rules the account service enforces when it starts (<c>AccountService.EnforcePepperState</c>), asked without changing anything, so that <c>check</c> says
        /// "wrong pepper" before a start would. Null = fine (or nothing recorded yet: the first start records it).
        /// </summary>
        private static string PepperProblem(Prepared p)
        {
            IPepperProvider pepper = p.Secrets.Pepper;
            PepperCheck stored;
            int min;
            try
            {
                stored = p.Database.GetPepperCheck();
                min = p.Database.GetMinScheme();
            }
            catch (DbUnavailableException)
            {
                return "the database could not be read to check the password pepper: try again";
            }
            if (!pepper.HasPepper)
                return stored != null || min >= PasswordHasher.RankPepper
                    ? "this database's password hashes are protected by a pepper (pepper id '" + (stored != null ? stored.PepperId : "?") + "') and this hub holds none: set pepper_file to the file the database was set up with. A hub without it would register new accounts with the weaker hash or answer every login as a wrong password."
                    : null;
            if (stored == null)
                return null; // the first start records it (and wraps every older hash with it)
            PepperCheck expected = AccountService.PepperCheckFor(pepper, stored.PepperId);
            if (expected == null)
                return "the pepper this hub holds is not the one the database was set up with (pepper id '" + stored.PepperId + "' is not among the pepper files): a rotation keeps the old pepper available";
            if (!stored.Matches(expected))
                return "the pepper check of the database does not match the pepper with id '" + stored.PepperId + "' this hub holds: the pepper file or the database is wrong";
            return null;
        }

        private static string PepperState(Prepared p)
        {
            try
            {
                return p.Database.GetPepperCheck() == null ? "the database has none recorded yet (the first start records it and protects every older hash)" : "matches the database";
            }
            catch (DbUnavailableException)
            {
                return "not compared (the database could not be read)";
            }
        }

        private static void Doctor(Prepared p, TextWriter output)
        {
            output.WriteLine("configuration:");
            foreach (string line in p.Config.Describe().Split('\n'))
                if (line.Length > 0)
                    output.WriteLine("  " + line);
            output.WriteLine("identity public key (pin it in every node): " + p.Secrets.Identity.PublicKeyText);
            output.WriteLine("cluster secret: current key id " + p.Secrets.Cluster.CurrentKid + (p.Secrets.Cluster.PreviousKid != null ? ", previous " + p.Secrets.Cluster.PreviousKid : "") +
                             (p.Secrets.Cluster.PermissionsVerified ? "" : " (file permissions could not be checked on this system)"));
            output.WriteLine("allow list: " + p.AllowList.Current.Count.ToString(CultureInfo.InvariantCulture) + " node(s)");
            output.WriteLine("password pepper: " + (p.Secrets.Pepper.HasPepper ? "loaded (id " + p.Secrets.Pepper.CurrentId + "), " + PepperState(p) : "NONE (require_pepper = false: development only; every password hash this hub writes is weaker)"));
            output.WriteLine("player login: server name '" + p.Config.ServerName + "', registration " + (p.Config.AllowRegistration ? "open" : "closed (accounts are made by the operator)"));
            output.WriteLine("database: opened, schema ready, clock fine (last seen " + (p.Clock.LastSeenMs == 0 ? "never: a new database" : p.Clock.LastSeenMs.ToString(CultureInfo.InvariantCulture)) + ")");
        }

        private static int Check(string configPath, TextWriter output, TextWriter error)
        {
            if (configPath == null)
                return ExitUsage;
            int code = Prepare(configPath, new ConsoleLogSink(error, LogLevel.Warn), output, error, out Prepared p);
            if (code != ExitOk)
                return code;
            using (p)
            {
                Doctor(p, output);
                output.WriteLine("everything the hub needs is in place.");
                return ExitOk;
            }
        }

        /// <summary>
        /// The step that must follow a restore from a backup: <see cref="IHubDatabase.ChangeDbInstanceId"/> (a new instance id, so that processes that remember the old one are refused; every resume token deleted; every account's session generation raised,
        /// so a live session of the old database is not honoured). Audited under the operator's name. It does NOT undo anything the backup lacks: a password reset or a ban made after the backup is re-applied by the operator before players are let in.
        /// </summary>
        private static int PostRestore(Dictionary<string, string> options, TextWriter output, TextWriter error)
        {
            string configPath = Need(options, "config", error);
            if (configPath == null)
                return ExitUsage;
            string who = options.TryGetValue("operator", out string name) ? name : "sm-hub";
            if (who.Length == 0 || who.Length > 32 || !IsPlainOperatorName(who))
            {
                error.WriteLine("sm-hub: --operator must be 1 to 32 letters, digits, '.', '_' or '-'");
                return ExitUsage;
            }
            bool confirmed = options.TryGetValue("confirm", out string yes) && yes == "yes";
            int code = Prepare(configPath, new ConsoleLogSink(error, LogLevel.Warn), output, error, out Prepared p);
            if (code != ExitOk)
                return code;
            using (p)
            {
                if (!confirmed)
                {
                    output.WriteLine("post-restore would give the database a new instance id, delete EVERY resume token (every remembered device asks for the password again) and raise every account's session generation (every live session ends).");
                    output.WriteLine("It is for a database that was just restored from a backup, with every hub and node stopped. Run it again with --confirm yes to do it.");
                    return ExitUsage;
                }
                string id;
                try
                {
                    id = p.Database.ChangeDbInstanceId(who, UnixTime.NowMs());
                }
                catch (DbUnavailableException)
                {
                    error.WriteLine("sm-hub: the database could not be written: nothing was changed. Try again.");
                    return ExitDatabase;
                }
                output.WriteLine("done: the database's instance id is now " + id + " (audited as '" + who + "').");
                output.WriteLine("Every resume token was deleted and every account's session generation was raised. Re-apply the password resets and bans made after the backup BEFORE you start the hub and let players in.");
                return ExitOk;
            }
        }

        private static bool IsPlainOperatorName(string s)
        {
            foreach (char c in s)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-'))
                    return false;
            return true;
        }

        private static int RunHub(Dictionary<string, string> options, TextWriter output, TextWriter error)
        {
            string configPath = Need(options, "config", error);
            if (configPath == null)
                return ExitUsage;
            int statusPort = 0;
            if (options.TryGetValue("status-port", out string portText) && (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out statusPort) || statusPort < 1 || statusPort > 65535))
            {
                error.WriteLine("sm-hub: --status-port must be 1 to 65535");
                return ExitUsage;
            }
            var sink = new ConsoleLogSink(output, LogLevel.Info);
            int code = Prepare(configPath, sink, output, error, out Prepared p);
            if (code != ExitOk)
                return code;
            using (p)
            {
                Doctor(p, output);
                TelemetryHost telemetry = null;
                try
                {
                    if (statusPort != 0)
                    {
                        telemetry = new TelemetryHost(new TelemetryOptions
                        {
                            LogSink = sink,
                            BuildId = Version,
                            Server = new StatusServerOptions { Enabled = true, BindAddress = "127.0.0.1", Port = statusPort },
                        });
                        telemetry.Start();
                    }
                    var services = new HubServices();
                    var accountSettings = new AccountSettings
                    {
                        ServerName = p.Config.ServerName,
                        AllowRegistration = p.Config.AllowRegistration,
                        AllowDevLoginForAll = false,
                        AllowDevLoginForHost = false,
                        // the game builds that may log in (empty: every build), as on a single server: SM_ACCEPTED_BUILDS="1.4.0,1.4.1" (see ClientBuildGate)
                        AcceptedClientBuilds = ClientBuildGate.ParseAccepted(Environment.GetEnvironmentVariable("SM_ACCEPTED_BUILDS")),
                    };
                    if (accountSettings.AcceptedClientBuilds.Count > 0)
                        output.WriteLine("Only these game builds may log in: " + string.Join(", ", accountSettings.AcceptedClientBuilds));
                    var coreOptions = new HubCoreOptions
                    {
                        Config = p.Config,
                        Database = p.Database,
                        OwnsDatabase = false,
                        Identity = p.Secrets.Identity,
                        Secrets = p.Secrets.Cluster,
                        AllowList = p.AllowList,
                        Accounts = accountSettings,
                        Pseudonyms = p.Secrets.Pseudonyms,
                        Services = services,
                        Metrics = telemetry != null ? telemetry.Metrics : null,
                        LogSink = sink,
                    };
                    using (var core = new HubCore(coreOptions))
                    {
                        AccountService accounts;
                        try
                        {
                            // the account service holds the pepper and the password rules; it refuses a pepper that is not the database's (nothing weaker is ever used)
                            accounts = new AccountService(p.Database, core.Clock, AccountPolicyDefaults.ForHashing(PasswordHasher.DefaultIterations, p.Secrets.Pepper, p.Config.RequirePepper));
                        }
                        catch (InvalidOperationException e)
                        {
                            error.WriteLine("sm-hub: " + e.Message);
                            return ExitConfiguration;
                        }
                        if (telemetry != null)
                            accounts.AttachTelemetry(telemetry.Metrics);
                        using (var front = new HubAccountFront(core.Context, accounts, p.Secrets.Identity, accountSettings, sink, telemetry != null ? telemetry.Metrics : null))
                        {
                            services.Clients = front;
                            core.Start();
                            output.WriteLine("sm-hub " + Version + " is listening on " + core.LocalEndPoint + " (the players' login is served by this hub, through the nodes). Stop it with Ctrl+C or SIGTERM.");
                            WaitForStop(core, output);
                        }
                    }
                }
                finally
                {
                    telemetry?.Stop();
                }
                output.WriteLine("stopped.");
                return ExitOk;
            }
        }

        /// <summary>Prints a status line every ten seconds until Ctrl+C or SIGTERM.</summary>
        private static void WaitForStop(HubCore core, TextWriter output)
        {
            var stop = new ManualResetEventSlim(false);
            ConsoleCancelEventHandler cancel = (s, e) =>
            {
                e.Cancel = true;
                stop.Set();
            };
            Console.CancelKeyPress += cancel;
            using (PosixSignalRegistration term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
            {
                context.Cancel = true;
                stop.Set();
            }))
            {
                while (!stop.Wait(10_000))
                    output.WriteLine(StatusLine(core));
            }
            Console.CancelKeyPress -= cancel;
            output.WriteLine("stopping: " + StatusLine(core));
        }

        internal static string StatusLine(HubCore core)
        {
            DatabaseServiceStats s = core.Database.Stats;
            var sb = new StringBuilder("status: nodes connected ");
            sb.Append(core.Registry.OpenSessionCount.ToString(CultureInfo.InvariantCulture));
            sb.Append(", frozen ").Append(core.Registry.FrozenCount.ToString(CultureInfo.InvariantCulture));
            sb.Append(", requests ").Append(s.Submitted.ToString(CultureInfo.InvariantCulture));
            sb.Append(" (executed ").Append(s.Executed.ToString(CultureInfo.InvariantCulture));
            sb.Append(", refused ").Append(s.Refused.ToString(CultureInfo.InvariantCulture));
            sb.Append(", busy ").Append(s.Busy.ToString(CultureInfo.InvariantCulture));
            sb.Append(", unavailable ").Append(s.Unavailable.ToString(CultureInfo.InvariantCulture));
            sb.Append(", unknown outcome ").Append(s.UnknownOutcomes.ToString(CultureInfo.InvariantCulture));
            sb.Append("), queued ").Append(s.QueueDepth.ToString(CultureInfo.InvariantCulture));
            sb.Append(", database breaker ").Append(core.Database.Breaker.IsOpen ? "OPEN" : "closed");
            return sb.ToString();
        }
    }

    /// <summary>One line per event on a writer: <c>time level category message key=value ...</c>. SMLog has already cleaned every field (control characters escaped, length bounded).</summary>
    internal sealed class ConsoleLogSink : ILogSink
    {
        private readonly TextWriter writer;
        private readonly LogLevel minimum;
        private readonly object gate = new object();

        public ConsoleLogSink(TextWriter writer, LogLevel minimum)
        {
            this.writer = writer;
            this.minimum = minimum;
        }

        public void Write(LogLevel level, string category, string message, IReadOnlyList<KeyValuePair<string, string>> fields)
        {
            if (level < minimum)
                return;
            try
            {
                var sb = new StringBuilder();
                sb.Append(DateTime.UtcNow.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append(' ').Append(level.ToString().ToLowerInvariant()).Append(' ').Append(category).Append(' ').Append(message);
                if (fields != null)
                    foreach (KeyValuePair<string, string> kv in fields)
                        sb.Append(' ').Append(kv.Key).Append('=').Append(kv.Value);
                lock (gate)
                    writer.WriteLine(ConsoleLine.Scrub(sb.ToString()));
            }
            catch (Exception)
            {
                // a log sink never throws
            }
        }
    }
}
