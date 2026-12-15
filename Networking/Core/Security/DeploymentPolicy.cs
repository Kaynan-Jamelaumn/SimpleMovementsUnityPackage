using System.Collections.Generic;

namespace GameNet.Security
{
    /// <summary>What a process knows about how it was started and configured: the facts <see cref="DeploymentPolicy"/> decides from. Plain data, so the decision is a pure function that is tested table-driven.</summary>
    public sealed class DeploymentFacts
    {
        /// <summary>Running inside the Unity editor.</summary>
        public bool IsEditor;
        /// <summary>A development build (the debug flag): handed to testers, often internet-reachable, so it is NOT trusted to relax security by itself.</summary>
        public bool IsDevelopmentBuild;
        /// <summary>A server with no local player (batch mode / server build): what faces the internet.</summary>
        public bool IsDedicatedServer;
        /// <summary>A player-hosted game: the server and a player in one process.</summary>
        public bool IsHost;
        /// <summary>The operator explicitly asked for the insecure development conveniences (-allowinsecuredev or SM_ALLOW_INSECURE_DEV=1). Only a development build looks at it.</summary>
        public bool InsecureDevRequested;

        /// <summary>Accounts and a database are configured for this process.</summary>
        public bool AccountsConfigured;
        /// <summary>The operator explicitly accepted that clients bring their own characters on a dedicated server (-allowunauthenticatedcharacters).</summary>
        public bool UnauthenticatedCharactersAcknowledged;

        public bool PepperPresent;
        /// <summary>The Security Settings ask for a pepper on dedicated servers (default true).</summary>
        public bool RequirePepperSetting = true;

        public bool DevLoginForAllRequested;
        public bool DevLoginForHostRequested;

        /// <summary>A server key is provided (environment or file); false = this process would have to make one.</summary>
        public bool ServerKeyProvided;
        /// <summary>The operator allows a new server key to be made (SM_CREATE_SERVER_KEY=1).</summary>
        public bool CreateServerKeyAllowed;

        /// <summary>The operator states that gameplay traffic is encrypted (a DTLS/TLS transport, a relay service, a VPN or tunnel): the Security Settings checkbox.</summary>
        public bool TransportEncryptedAsserted;
        /// <summary>The operator explicitly accepts unencrypted gameplay traffic (-allowunencryptedtransport).</summary>
        public bool UnencryptedTransportAcknowledged;
    }

    public sealed class DeploymentDecision
    {
        /// <summary>The insecure development conveniences may be active (the editor, or a development build that was explicitly allowed).</summary>
        public bool InsecureDevActive;
        /// <summary>No relaxation is allowed.</summary>
        public bool Production => !InsecureDevActive;
        public bool DevLoginForAllHonoured;
        public bool DevLoginForHostHonoured;
        public bool MayCreateServerKey;
        public bool PepperRequired;
        /// <summary>Why this process must NOT start (fail closed): each line says what to fix.</summary>
        public readonly List<string> Violations = new List<string>();
        /// <summary>Relaxations that are active (printed at start and by the setup check: an operator must be able to see every one).</summary>
        public readonly List<string> Relaxations = new List<string>();
        /// <summary>Settings that were asked for and ignored.</summary>
        public readonly List<string> Ignored = new List<string>();

        public bool CanStart => Violations.Count == 0;
    }

    /// <summary>
    /// One explicit deployment decision. A server that faces players (a dedicated build) starts only when it is configured safely and REFUSES otherwise, with a message that says what to fix; the editor and an
    /// explicitly allowed development build keep the zero-setup conveniences, and every convenience that is active is listed. Nothing is relaxed because a build happens to carry the debug flag.
    /// </summary>
    public static class DeploymentPolicy
    {
        public static DeploymentDecision Evaluate(DeploymentFacts f)
        {
            var d = new DeploymentDecision();
            d.InsecureDevActive = f.IsEditor || (f.IsDevelopmentBuild && f.InsecureDevRequested);
            bool strict = f.IsDedicatedServer && !d.InsecureDevActive;

            // dev login for everybody: only where a developer is clearly in control
            if (f.DevLoginForAllRequested)
            {
                if (d.InsecureDevActive)
                {
                    d.DevLoginForAllHonoured = true;
                    d.Relaxations.Add("Dev Login For All Connections is ON: anybody who can connect logs in as the dev account WITHOUT a password.");
                }
                else
                {
                    d.Ignored.Add("Dev Login For All Connections is set but ignored (it is only honoured in the editor, or in a development build started with -allowinsecuredev).");
                    if (strict)
                        d.Violations.Add("Dev Login For All Connections is ON in the Persistence Settings of a production server. Turn it off.");
                }
            }
            if (f.DevLoginForHostRequested && (f.IsEditor || f.IsHost || d.InsecureDevActive))
            {
                d.DevLoginForHostHonoured = true;
                d.Relaxations.Add("Dev Login For Host is ON: the host's own player logs in without a password.");
            }
            else if (f.DevLoginForHostRequested && f.IsDedicatedServer)
                d.Ignored.Add("Dev Login For Host is set but a dedicated server has no host player: ignored.");

            d.MayCreateServerKey = f.IsEditor || f.IsHost || f.CreateServerKeyAllowed || (f.IsDevelopmentBuild && f.InsecureDevRequested);
            d.PepperRequired = f.RequirePepperSetting && strict;

            if (strict)
            {
                if (!f.AccountsConfigured && !f.UnauthenticatedCharactersAcknowledged)
                    d.Violations.Add("A production server needs accounts (Persistence Settings turned on, and no -nodb): without them every client brings its own character, which anybody can edit. " +
                                     "Pass -allowunauthenticatedcharacters only if that is really what you want.");
                else if (!f.AccountsConfigured)
                    d.Relaxations.Add("Accounts are OFF (-allowunauthenticatedcharacters): clients bring their own characters.");
                if (f.AccountsConfigured && d.PepperRequired && !f.PepperPresent)
                    d.Violations.Add("A production server needs a password pepper (SM_PASSWORD_PEPPER): without it a stolen database lets an attacker test password guesses at full speed.");
                if (f.AccountsConfigured && !f.ServerKeyProvided && !d.MayCreateServerKey)
                    d.Violations.Add("A production server needs its identity key (SM_SERVER_KEY or SM_SERVER_KEY_FILE): clients refuse a server that cannot prove who it is. Make one with Tools > SimpleMovements > Network > Security > Generate Server Identity.");
                if (!f.TransportEncryptedAsserted)
                {
                    if (!f.UnencryptedTransportAcknowledged)
                        d.Violations.Add("Gameplay traffic would travel UNENCRYPTED: anybody on the path can read and inject game messages (trade confirmations, item moves) for a connected player. " +
                                         "Use an encrypting transport, a relay service or a VPN/tunnel and tick 'Transport Is Encrypted' in the Security Settings, or pass -allowunencryptedtransport to accept the risk (for example a closed LAN test).");
                    else
                        d.Relaxations.Add("Gameplay traffic is NOT encrypted (-allowunencryptedtransport): passwords are protected by the secure login channel, but a person on the network path could read gameplay traffic and inject game messages AS a connected player (the game server tells callers apart by their connection id alone, nothing binds a gameplay packet to the login): a plain UDP deployment can be hijacked on the path.");
                }
            }
            else if (!f.PepperPresent && f.AccountsConfigured)
                d.Relaxations.Add("No password pepper: stored password hashes are the weaker kind.");
            return d;
        }
    }
}
